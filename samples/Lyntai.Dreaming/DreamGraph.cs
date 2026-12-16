using System.Runtime.CompilerServices;
using Lyntai.Memory;
using Lyntai.Memory.Engines;

namespace Lyntai.Dreaming;

/// <summary>Items are the selected reading. Additions are separately budgeted associations.</summary>
public sealed record DreamPage(MemoryRecall Original, IReadOnlyList<MemoryItem> Additions)
{
    /// <summary>The visible page. On recall, Original retains the underlying search and its diagnostics.</summary>
    public IReadOnlyList<MemoryItem> Items { get; init; } = Original.Items;
}

/// <summary>The selected walk and the cumulative associations visible at this step.</summary>
public sealed record DreamStep(MemoryWalkStep Original, IReadOnlyList<MemoryItem> Additions)
{
    public IReadOnlyList<MemoryItem> Items => Original.Items;
}

internal sealed record DreamEdge(MemoryRef From, MemoryRef To, string Kind, MemoryItemRelation? Relation)
{
    internal bool Citation => Kind is "learns-from" or "groups";
}

/// <summary>A point-in-time reading. Keep both indexes and their references local to this snapshot.</summary>
public sealed class DreamGraph
{
    private const int ExtraSlots = 2;
    private const int ExtraChars = 1600;
    private static readonly GraphMemoryOptions Defaults = new();
    private readonly GraphMemoryEngine _pages;
    private readonly ILookup<MemoryRef, DreamEdge> _edges;

    internal DreamGraph(GraphMemoryEngine originals, GraphMemoryEngine pages, ILookup<MemoryRef, DreamEdge> edges)
        => (Originals, _pages, _edges) = (originals, pages, edges);

    /// <summary>Use this graph directly for the original reading alone.</summary>
    public GraphMemoryEngine Originals { get; }

    public async Task<DreamPage> RecallAsync(MemoryQuery query, CancellationToken ct = default)
    {
        var original = await Originals.RecallAsync(query, ct);
        var limit = query.Limit ?? Defaults.DefaultLimit;
        // Consider the normal candidate window before applying the page cut. A higher match may cite none of these hits.
        var pages = await _pages.RecallAsync(original.Items.Count == 0 ? query : query with
        {
            Limit = (int)Math.Min(int.MaxValue, (long)limit * Defaults.CandidateMultiplier), CharBudget = null,
        }, ct);
        var items = Substitute(original.Items, pages.Items, limit, query.CharBudget);
        return new(original, []) { Items = WithRelations(items) };
    }

    private static int Cost(MemoryItem item) =>
        item.Content?.Length ?? item.Headline.Length + (item.Span?.Text.Length ?? 0);

    private IReadOnlyList<MemoryItem> Substitute(IReadOnlyList<MemoryItem> originals, IReadOnlyList<MemoryItem> pages,
        int limit, int? charBudget)
    {
        if (pages.Count == 0) return originals;
        if (originals.Count == 0) return pages;
        var items = originals.ToList();
        var remaining = (long)(charBudget ?? int.MaxValue) - items.Sum(Cost);
        var hits = originals.Select(i => i.Reference).ToHashSet();
        var independent = new List<MemoryItem>();
        foreach (var page in pages)
        {
            var sources = _edges[page.Reference].Where(e => e.Citation).Select(e => e.To).ToHashSet();
            if (!sources.Overlaps(hits))
            {
                independent.Add(page);
                continue;
            }
            bool Covered(MemoryItem item) => item.Grade != MemoryGrade.Authoritative && sources.Contains(item.Reference);
            var at = items.FindIndex(Covered);
            if (at < 0) continue;
            // Reserve the cost of every unrelated hit before trading any of the covered ones.
            var delta = Cost(page) - items.Where(Covered).Sum(Cost);
            if (delta > remaining) continue;
            items.RemoveAll(Covered);
            items.Insert(at, page);
            remaining -= delta;
        }
        // A match on the new wording alone (including a destructive fold) can use a vacant slot.
        foreach (var page in independent)
        {
            if (items.Count >= limit) break;
            if (Cost(page) > remaining) continue;
            items.Add(page);
            remaining -= Cost(page);
        }
        return items;
    }

    // A host assertion annotates co-visible endpoints. Storing it as another original edge would change the walk.
    private IReadOnlyList<MemoryItem> WithRelations(IReadOnlyList<MemoryItem> items)
    {
        var visible = items.Select(i => i.Reference).ToHashSet();
        return [.. items.Select(item =>
        {
            var relations = _edges[item.Reference].Where(e => e.Relation != null && visible.Contains(e.To))
                .Select(e => e.Relation!).Except(item.Relations ?? []).ToArray();
            return relations.Length == 0 ? item : item with { Relations = [.. (item.Relations ?? []), .. relations] };
        })];
    }

    /// <summary>Open the named entry. A refinement leads directly to its sources under either lens.
    /// Wander also follows up to two separately budgeted associations.</summary>
    public async Task<DreamPage> ExpandAsync(MemoryExpansion request, CancellationToken ct = default)
    {
        var opened = await OpenAsync(request, ct);
        var extra = request.Lens == MemoryLenses.Wander && request.Hops > 0 && opened.Items.Count > 0
            ? await FollowAsync([opened.Items[0]], opened.Items.Select(i => i.Reference).ToHashSet(), request.Detail, request.TaskKey, ct)
            : [];
        return new(opened, extra);
    }

    private async Task<MemoryRecall> OpenAsync(MemoryExpansion request, CancellationToken ct)
    {
        var page = request.Reference.Engine == _pages.Name;
        var opened = await (page ? _pages : Originals).ExpandAsync(request, ct);
        if (page && request.Hops > 0 && opened.Items.FirstOrDefault() is { } seed)
        {
            var cited = await FollowAsync([seed], [seed.Reference], request.Detail, request.TaskKey, ct,
                citations: true, budget: (long)(request.CharBudget ?? int.MaxValue) - Cost(seed));
            opened = opened with { Items = [seed, .. cited] };
        }
        return opened with { Items = WithRelations(opened.Items) };
    }

    private async Task<List<MemoryItem>> FollowAsync(IEnumerable<MemoryItem> seeds, HashSet<MemoryRef> seen,
        MemoryDetail detail, string? task, CancellationToken ct, bool citations = false, long budget = ExtraChars)
    {
        var result = new List<MemoryItem>();
        foreach (var seed in seeds)
        foreach (var edge in _edges[seed.Reference])
        {
            if (edge.Citation != citations || !seen.Add(edge.To)) continue;
            var owner = edge.To.Engine == _pages.Name ? _pages : Originals;
            var read = await owner.ExpandAsync(new MemoryExpansion(edge.To)
                { TaskKey = task, Hops = 0, Chosen = false, Lens = MemoryLenses.Lookup }, ct);
            if (read.Items.FirstOrDefault() is not { } target) continue;
            if (detail != MemoryDetail.Full && target.Grade != MemoryGrade.Authoritative)
                target = target with { Content = null };
            var cost = Cost(target);
            if (cost > budget && !(citations && target.Grade == MemoryGrade.Authoritative)) continue;
            budget -= cost;
            result.Add(target with
            {
                Reach = new((seed.Reach?.Steps ?? 0) + 1, seed.Reach?.Origin ?? seed.Reference,
                    seed.Reference, edge.Kind, 1),
            });
            if (!citations && result.Count == ExtraSlots) return result;
        }
        return result;
    }

    // Let MemoryWalk apply selectors, upgrades, edge shares and MaxItems to what the caller actually sees.
    private sealed class Reading(DreamGraph graph, string task) : IMemoryEngine, IExpandableMemory
    {
        public string Name => graph.Originals.Name;
        public MemoryGrades Supported => MemoryGrades.None;
        public Task<MemoryWriteResult> RememberAsync(MemoryWrite write, CancellationToken ct) => throw new NotSupportedException();
        public async Task<MemoryRecall> RecallAsync(MemoryQuery query, CancellationToken ct)
        {
            var page = await graph.RecallAsync(query, ct);
            return page.Original with { Items = page.Items };
        }
        public Task<MemoryRecall> ExpandAsync(MemoryExpansion expansion, CancellationToken ct) =>
            graph.OpenAsync(expansion with { TaskKey = task }, ct);
    }

    /// <summary>Refinements and their sources share MaxItems. Wander can also follow two associations.</summary>
    public async IAsyncEnumerable<DreamStep> WalkAsync(MemoryQuery query, MemoryWalkOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        options ??= new();
        var lens = options.Lens ?? query.Lens;
        var seeds = new List<MemoryItem>();
        if (options.SeedSelector is { } select)
            options = options with { SeedSelector = step => seeds = select(step).ToList() };
        await using var walk = new Reading(this, query.TaskKey).WalkAsync(query, options, ct).GetAsyncEnumerator(ct);
        if (!await walk.MoveNextAsync()) yield break;
        var step = walk.Current;
        var extra = new List<MemoryItem>();
        var seen = step.Items.Select(i => i.Reference).ToHashSet();
        var frontier = new List<MemoryItem>();
        var added = 0;
        var running = true;
        while (true)
        {
            yield return new(step with { Items = WithRelations(step.Items) }, [.. extra]);
            seeds = options.SeedSelector == null ? [.. step.NewItems.Take(options.SeedsPerStep)] : [];
            running = running && await walk.MoveNextAsync();
            if (running)
            {
                step = walk.Current;
                seen.UnionWith(step.NewItems.Select(i => i.Reference));
                extra.RemoveAll(x => step.NewItems.Any(i => i.Reference == x.Reference));
            }
            else step = step with { Number = step.Number + 1, NewItems = [], UpgradedCount = 0 };
            frontier = lens == MemoryLenses.Wander && options.Hops > 0 && added < ExtraSlots
                ? await FollowAsync(seeds.Concat(frontier), seen, query.Detail, query.TaskKey, ct) : [];
            if (!running && frontier.Count == 0) yield break;
            extra.AddRange(frontier.Take(ExtraSlots - added));
            added += frontier.Count;
        }
    }
}
