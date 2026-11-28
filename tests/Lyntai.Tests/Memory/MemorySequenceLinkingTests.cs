using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Linking;
using Lyntai.Memory.Traversal;
using Lyntai.Storage.InMemory;

namespace Lyntai.Tests.Memory;

/// <summary>A write is linked to the entry written just before it in its scope — that entry <c>precedes</c> it and it
/// <c>follows</c> that entry — without either edge counting toward how slowly an entry is forgotten. A write may also declare
/// links of its own, which hold the moment it is stored.</summary>
public class MemorySequenceLinkingTests
{
    private static GraphMemoryEngine Engine(InMemoryMemoryGraphStore store, IEnumerable<IMemoryLinkingPolicy>? linking = null) =>
        new("seq", store, new GraphMemoryOptions { Hops = 2 }, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Linking = linking,
        });

    private static async Task<MemoryRef> WriteAsync(GraphMemoryEngine engine, string text, string scope = "s") =>
        (await engine.RememberAsync(new MemoryWrite("t", scope, text))).Reference;

    private static long Id(MemoryRef reference) => long.Parse(reference.Id, System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<IReadOnlyList<GraphNeighbour>> EdgesFromAsync(InMemoryMemoryGraphStore store, MemoryRef from) =>
        await store.NeighboursAsync("seq", "t", new GraphNeighbourRequest([Id(from)], 50));

    [Fact]
    public async Task A_time_adjacent_stranger_is_one_expansion_away()
    {
        var engine = Engine(new InMemoryMemoryGraphStore());
        var a = await WriteAsync(engine, "the deploy key rotates on fridays");
        var b = await WriteAsync(engine, "lunch was pasta");

        var hit = await engine.RecallAsync(new MemoryQuery("t", "s", "deploy") { Lens = MemoryLenses.Wander });
        var expanded = await engine.ExpandAsync(new MemoryExpansion(hit.Items.Single().Reference) { Lens = MemoryLenses.Wander });

        Assert.Equal(a, hit.Items.Single().Reference);
        Assert.Equal(new MemoryReach(1, a, a, MemoryEdgeKinds.Precedes, 1), expanded.Items.Single(i => i.Reference == b).Reach);
    }

    [Fact]
    public async Task The_walk_reaches_the_next_by_precedes_and_the_previous_by_follows()
    {
        var forward = new KindWeightedTraversal(new Dictionary<string, double> { [MemoryEdgeKinds.Precedes] = 2, [MemoryEdgeKinds.Follows] = 1 });
        var lensed = new GraphMemoryEngine("seq", new InMemoryMemoryGraphStore(), new GraphMemoryOptions { Hops = 2 }, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Lenses = new Dictionary<string, MemoryLens> { ["forward"] = new() { Traversal = forward } },
        });
        var lensedRefs = new List<MemoryRef>();
        foreach (var text in new[] { "harbour fog", "ledger audit", "orchard frost", "lantern repair", "meadow survey" })
            lensedRefs.Add(await WriteAsync(lensed, text));

        var expanded = await lensed.ExpandAsync(new MemoryExpansion(lensedRefs[2]) { Lens = "forward" });

        Assert.Equal([lensedRefs[2], lensedRefs[3], lensedRefs[1]], expanded.Items.Select(i => i.Reference));
        Assert.Equal(MemoryEdgeKinds.Precedes, expanded.Items[1].Reach!.Kind);
        Assert.Equal(MemoryEdgeKinds.Follows, expanded.Items[2].Reach!.Kind);
    }

    [Fact]
    public async Task A_declared_link_bridges_two_unrelated_entries()
    {
        var store = new InMemoryMemoryGraphStore();
        // no sequence policy, so the declared link is the only edge between the two
        var engine = Engine(store, []);
        var x = await WriteAsync(engine, "the quarry flooded in spring", scope: "a");
        var y = (await engine.RememberAsync(new MemoryWrite("t", "b", "a thimble of saffron")
        {
            Links = [new MemoryDeclaredLink(x, "reminds-of", Symmetric: true)],
        })).Reference;

        var fromY = await engine.ExpandAsync(y);
        var fromX = await engine.ExpandAsync(x);

        Assert.Equal("reminds-of", fromY.Items.Single(i => i.Reference == x).Reach!.Kind);
        Assert.Contains(fromX.Items, i => i.Reference == y);
    }

    [Fact]
    public async Task A_refresh_writes_no_sequence_edge()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store);
        var p = await WriteAsync(engine, "first entry");
        var n = await WriteAsync(engine, "second entry");
        await WriteAsync(engine, "third entry");

        await WriteAsync(engine, "second entry");

        var follows = (await EdgesFromAsync(store, n)).Where(e => e.Kind == MemoryEdgeKinds.Follows).ToList();
        Assert.Equal(Id(p), Assert.Single(follows).Node.Id);
        Assert.Equal(1, follows[0].EdgeWeight);
        var precedes = (await EdgesFromAsync(store, p)).Where(e => e.Kind == MemoryEdgeKinds.Precedes).ToList();
        Assert.Equal(Id(n), Assert.Single(precedes).Node.Id);
    }

    [Fact]
    public async Task Sequence_edges_do_not_change_decay()
    {
        var withSequence = Engine(new InMemoryMemoryGraphStore());
        var without = Engine(new InMemoryMemoryGraphStore(), [new SimilarityLinkingPolicy(), new SubjectLinkingPolicy()]);
        var texts = new[] { "harbour fog", "ledger audit", "orchard frost" };
        var a = new List<MemoryRef>();
        var b = new List<MemoryRef>();
        foreach (var text in texts)
        {
            a.Add(await WriteAsync(withSequence, text));
            b.Add(await WriteAsync(without, text));
        }

        var sequenced = (await withSequence.ExpandAsync(new MemoryExpansion(a[1]) { Hops = 0, Chosen = false })).Items[0];
        var plain = (await without.ExpandAsync(new MemoryExpansion(b[1]) { Hops = 0, Chosen = false })).Items[0];

        Assert.Equal(plain.Retrievability, sequenced.Retrievability);
        Assert.Equal(plain.Degree, sequenced.Degree);
    }

    [Fact]
    public async Task A_declared_link_with_a_reserved_kind_throws()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store);
        var x = await WriteAsync(engine, "an entry");

        await Assert.ThrowsAsync<ArgumentException>(() => engine.RememberAsync(new MemoryWrite("t", "s", "another")
        {
            Links = [new MemoryDeclaredLink(x, MemoryEdgeKinds.Precedes)],
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => engine.RememberAsync(new MemoryWrite("other-task", "s", "elsewhere")
        {
            Links = [new MemoryDeclaredLink(x, "reminds-of")],
        }));
        // refused before anything was stored
        var recall = await engine.RecallAsync(new MemoryQuery("t", "s", "another", Limit: 10));
        Assert.DoesNotContain(recall.Items, i => i.Headline == "another");
    }

    [Fact]
    public async Task Two_racing_writes_each_follow_one_entry()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store);
        await WriteAsync(engine, "the entry before both");

        var written = await Task.WhenAll(WriteAsync(engine, "racing one"), WriteAsync(engine, "racing two"));

        foreach (var entry in written)
            Assert.Single(await EdgesFromAsync(store, entry), e => e.Kind == MemoryEdgeKinds.Follows);
    }
}
