using System.Runtime.CompilerServices;
using System.Text.Json;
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

internal sealed record DreamEdge(MemoryRef From, MemoryRef To, string Kind, MemoryItemRelation? Relation, string? Text = null)
{
    internal bool Citation => Kind is "learns-from" or "groups";
}

/// <summary>One direct association a dream drew from an entry, with the text the dream gave it.</summary>
public sealed record DreamAssociation(MemoryRef To, string Text);

/// <summary>A page that gives <paramref name="Count"/> of its places to another lens's ranking of the same query:
/// at its head when <paramref name="Lead"/>, else after the query's own lens has filled the rest. An entry both
/// rankings hold is shown once, in its first place; places one ranking leaves empty go to the other.</summary>
public sealed record DreamBlend(string Lens, int Count, bool Lead = false);

/// <summary>How a recall arranges its page. The default arranges nothing: the query's own ranking.</summary>
public sealed record DreamArrangement
{
    /// <summary>Places given to another lens's ranking, or null for none.</summary>
    public DreamBlend? Blend { get; init; }

    /// <summary>Leave out an original whose every source a refinement already on the page cites, and give its place
    /// to the next entry, so a page does not spend its places on what a refinement above already groups. The
    /// original stays one open away, among that refinement's citations. An authoritative original is never left out.</summary>
    public bool FoldCited { get; init; }

    /// <summary>Dates a source by its key, or null where the host knows no date. When set, the page is ordered by each
    /// entry's latest dated source, newest first, so the current state of a thing leads its earlier states; entries
    /// with equal dates keep their rank, and an entry with no dated source follows every dated one. A host passes the
    /// event date where it differs from when the source was written.</summary>
    public Func<string, DateTimeOffset?>? Dated { get; init; }
}

/// <summary>A point-in-time reading. Keep the index and its references local to this snapshot.</summary>
public sealed class DreamGraph
{
    private const int ExtraSlots = 2;
    private const int ExtraChars = 1600;
    internal const string OpenLens = "dream.open";
    private readonly ILookup<MemoryRef, DreamEdge> _edges;

    internal DreamGraph(GraphMemoryEngine index, ILookup<MemoryRef, DreamEdge> edges)
        => (Index, _edges) = (index, edges);

    /// <summary>The selected reading's index. Build DreamReading.Originals for an original-only search.</summary>
    public GraphMemoryEngine Index { get; }

    public async Task<DreamPage> RecallAsync(MemoryQuery query, CancellationToken ct = default)
    {
        var ranked = await Index.RecallAsync(query, ct);
        return new(ranked with { Items = WithRelations(ranked.Items) }, []);
    }

    /// <summary>Recall, then arrange the page (<see cref="DreamArrangement"/>). Null, or nothing to arrange, is
    /// <see cref="RecallAsync(MemoryQuery, CancellationToken)"/>. The page keeps the query's limit and its character
    /// budget, cut by the engine's rule, and Original keeps the query's own ranking and diagnostics.</summary>
    public async Task<DreamPage> RecallAsync(MemoryQuery query, DreamArrangement? arrangement, CancellationToken ct = default)
    {
        if (arrangement is null || (arrangement.Blend is null && !arrangement.FoldCited && arrangement.Dated is null))
            return await RecallAsync(query, ct);
        var own = await Index.RecallAsync(query, ct);
        IReadOnlyList<MemoryItem> other = arrangement.Blend is { } b ? (await Index.RecallAsync(query with { Lens = b.Lens }, ct)).Items : [];
        var limit = query.Limit ?? Math.Max(own.Items.Count, other.Count);
        IEnumerable<MemoryItem> order = own.Items;
        if (arrangement.Blend is { } blend)
        {
            var given = Math.Clamp(blend.Count, 0, limit);
            order = blend.Lead
                ? other.Take(given).Concat(own.Items).Concat(other.Skip(given))
                : own.Items.Take(limit - given).Concat(other).Concat(own.Items.Skip(limit - given));
        }
        // A folded place is refilled from the query's own ranking, read twice as deep.
        if (arrangement.FoldCited) order = order.Concat((await Index.RecallAsync(query with { Limit = limit * 2 }, ct)).Items);
        var seen = new HashSet<MemoryRef>();
        var page = new List<MemoryItem>();
        var spent = 0L;
        foreach (var item in order)
        {
            if (page.Count == limit) break;
            if (seen.Contains(item.Reference)) continue;
            if (arrangement.FoldCited && Cited(item, page)) continue;
            // The engine's cut: skip what does not fit, never an authoritative entry, always the first.
            var cost = Cost(item);
            if (query.CharBudget is { } budget && item.Grade != MemoryGrade.Authoritative && page.Count > 0 &&
                spent + cost > budget) continue;
            seen.Add(item.Reference);
            spent += cost;
            page.Add(item);
        }
        if (arrangement.Dated is { } dated)
            page = [.. page.OrderByDescending(item => Keys(item).Select(dated).Max())];
        return new(own with { Items = WithRelations(page) }, []);
    }

    private static string[] Keys(MemoryItem item) =>
        item.Metadata?.TryGetValue("sources", out var json) == true ? JsonSerializer.Deserialize<string[]>(json) ?? [] : [];

    private static bool Refinement(MemoryItem item) => item.Metadata?.ContainsKey("dream.kind") == true;

    private static bool Cited(MemoryItem item, List<MemoryItem> page)
    {
        if (Refinement(item) || item.Grade == MemoryGrade.Authoritative || Keys(item) is not { Length: > 0 } keys) return false;
        return page.Any(p => Refinement(p) && keys.All(Keys(p).Contains));
    }

    /// <summary>The direct associations of one entry in this reading, so a host can show them beside a hit
    /// without opening it. Empty when the reading leaves associations out.</summary>
    public IReadOnlyList<DreamAssociation> AssociationsOf(MemoryRef entry) =>
        [.. _edges[entry].Where(e => e.Kind == "reminds-of").Select(e => new DreamAssociation(e.To, e.Text ?? ""))];

    private static int Cost(MemoryItem item) =>
        item.Content?.Length ?? item.Headline.Length + (item.Span?.Text.Length ?? 0);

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
        var opened = await Index.ExpandAsync(request.Lens == MemoryLenses.Wander ? request with { Lens = OpenLens } : request, ct);
        if (request.Hops > 0 && opened.Items.FirstOrDefault() is { } seed && seed.Metadata?.ContainsKey("dream.kind") == true)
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
            var read = await Index.ExpandAsync(new MemoryExpansion(edge.To)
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
        public string Name => graph.Index.Name;
        public MemoryGrades Supported => MemoryGrades.None;
        public Task<MemoryWriteResult> RememberAsync(MemoryWrite write, CancellationToken ct) => throw new NotSupportedException();
        public async Task<MemoryRecall> RecallAsync(MemoryQuery query, CancellationToken ct) =>
            (await graph.RecallAsync(query, ct)).Original;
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
