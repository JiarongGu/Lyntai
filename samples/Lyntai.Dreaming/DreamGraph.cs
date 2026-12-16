using System.Runtime.CompilerServices;
using Lyntai.Memory;
using Lyntai.Memory.Engines;

namespace Lyntai.Dreaming;

/// <summary>Items are the original reading. Additions are separately budgeted summaries or linked entries.</summary>
public sealed record DreamPage(MemoryRecall Original, IReadOnlyList<MemoryItem> Additions)
{
    public IReadOnlyList<MemoryItem> Items => Original.Items;
}

/// <summary>The original walk and the cumulative extra entries visible at this step.</summary>
public sealed record DreamStep(MemoryWalkStep Original, IReadOnlyList<MemoryItem> Additions)
{
    public IReadOnlyList<MemoryItem> Items => Original.Items;
}

internal sealed record DreamEdge(MemoryRef From, MemoryRef To, string Kind, MemoryItemRelation? Relation);

/// <summary>A point-in-time reading. Keep both indexes and their references local to this snapshot.</summary>
public sealed class DreamGraph
{
    private const int ExtraSlots = 2;
    private const int ExtraChars = 1600;
    private readonly GraphMemoryEngine _pages;
    private readonly ILookup<MemoryRef, DreamEdge> _edges;

    internal DreamGraph(GraphMemoryEngine originals, GraphMemoryEngine pages, ILookup<MemoryRef, DreamEdge> edges)
        => (Originals, _pages, _edges) = (originals, pages, edges);

    /// <summary>Use this graph directly for the original reading alone.</summary>
    public GraphMemoryEngine Originals { get; }

    public async Task<DreamPage> RecallAsync(MemoryQuery query, CancellationToken ct = default)
    {
        var original = await Originals.RecallAsync(query, ct);
        return new(original with { Items = WithRelations(original.Items) }, await PagesAsync(query, ct));
    }

    private async Task<IReadOnlyList<MemoryItem>> PagesAsync(MemoryQuery query, CancellationToken ct)
    {
        if (query.Limit <= 0) return [];
        return (await _pages.RecallAsync(query with { Limit = ExtraSlots, CharBudget = ExtraChars }, ct)).Items;
    }

    // A host assertion annotates co-visible endpoints. Storing it as another original edge would change the walk.
    private IReadOnlyList<MemoryItem> WithRelations(IReadOnlyList<MemoryItem> items)
    {
        var visible = items.Select(i => i.Reference).ToHashSet();
        return [.. items.Select(item =>
        {
            var relations = _edges[item.Reference].Where(e => e.Relation != null && visible.Contains(e.To))
                .Select(e => e.Relation!).ToArray();
            return relations.Length == 0 ? item : item with { Relations = [.. (item.Relations ?? []), .. relations] };
        })];
    }

    /// <summary>Open the named entry and follow up to two extra links one hop under wander.
    /// An opened summary itself is first in Additions and costs no neighbour slot.</summary>
    public async Task<DreamPage> ExpandAsync(MemoryExpansion request, CancellationToken ct = default)
    {
        var page = request.Reference.Engine == _pages.Name;
        var opened = await (page ? _pages : Originals).ExpandAsync(request, ct);
        var extra = new List<MemoryItem>();
        if (page) extra.AddRange(opened.Items);
        if (request.Lens == MemoryLenses.Wander && request.Hops > 0 && opened.Items.Count > 0)
        {
            var seen = opened.Items.Select(i => i.Reference).ToHashSet();
            extra.AddRange(await FollowAsync([opened.Items[0]], seen, request.Detail, request.TaskKey, ct));
        }
        return new(page ? MemoryRecall.Empty : opened with { Items = WithRelations(opened.Items) }, extra);
    }

    private async Task<List<MemoryItem>> FollowAsync(IEnumerable<MemoryItem> seeds, HashSet<MemoryRef> seen,
        MemoryDetail detail, string? task, CancellationToken ct)
    {
        var result = new List<MemoryItem>();
        var remaining = ExtraChars;
        foreach (var seed in seeds)
        foreach (var edge in _edges[seed.Reference])
        {
            if (!seen.Add(edge.To)) continue;
            var owner = edge.To.Engine == _pages.Name ? _pages : Originals;
            var read = await owner.ExpandAsync(new MemoryExpansion(edge.To)
                { TaskKey = task, Hops = 0, Chosen = false, Lens = MemoryLenses.Lookup }, ct);
            if (read.Items.FirstOrDefault() is not { } target) continue;
            if (detail != MemoryDetail.Full && target.Grade != MemoryGrade.Authoritative)
                target = target with { Content = null };
            var cost = (target.Content ?? target.Headline).Length;
            if (cost > remaining) continue;
            remaining -= cost;
            result.Add(target with
            {
                Reach = new((seed.Reach?.Steps ?? 0) + 1, seed.Reach?.Origin ?? seed.Reference,
                    seed.Reference, edge.Kind, 1),
            });
            if (result.Count == ExtraSlots) return result;
        }
        return result;
    }

    /// <summary>Keep the original selector, steps and MaxItems intact. Up to two hits and two more
    /// neighbours can also arrive, even if the original walk has already stopped.</summary>
    public async IAsyncEnumerable<DreamStep> WalkAsync(MemoryQuery query, MemoryWalkOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        options ??= new();
        var lens = options.Lens ?? query.Lens;
        var seeds = new List<MemoryItem>();
        if (options.SeedSelector is { } select)
            options = options with { SeedSelector = step => seeds = select(step).ToList() };
        await using var walk = Originals.WalkAsync(query, options, ct).GetAsyncEnumerator(ct);
        if (!await walk.MoveNextAsync()) yield break;
        var step = walk.Current;
        var extra = (await PagesAsync(query with { Lens = lens }, ct)).ToList();
        var seen = step.Items.Concat(extra).Select(i => i.Reference).ToHashSet();
        var frontier = extra.ToList();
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
