using System.Globalization;
using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Storage.InMemory;

namespace Lyntai.Tests.Memory;

/// <summary>What a graph recall reaches past its seeds: a query's scope narrows the SEEDS and a hop follows an edge
/// anywhere inside the task (<c>docs/DECISIONS.md</c> D405), and an authoritative entry takes recalled-together edges
/// like any other (D406). Both are stated in <c>docs/memory.md</c>; these pin the code they describe.</summary>
public class MemoryRecallReachTests
{
    [Fact]
    public async Task A_scoped_recall_returns_another_scope_s_entry_one_hop_from_its_seed()
    {
        var engine = new GraphMemoryEngine("g", new InMemoryMemoryGraphStore());
        await engine.RememberAsync(new MemoryWrite("t", "a", "the ferry timetable for the harbour"));
        var other = (await engine.RememberAsync(new MemoryWrite("t", "b", "the ferry ticket office"))).Reference;

        // control: before any edge joins them, the scope names the only seed and nothing else is reached
        var before = await engine.RecallAsync(new MemoryQuery("t", "a", "ferry"));
        Assert.DoesNotContain(before.Items, i => i.Reference == other);

        // a scopeless recall returns both, and links what it returned across the two scopes
        var both = await engine.RecallAsync(new MemoryQuery("t", null, "ferry"));
        Assert.Equal(2, both.Items.Count);

        var after = await engine.RecallAsync(new MemoryQuery("t", "a", "ferry"));
        var reached = Assert.Single(after.Items, i => i.Reference == other);
        Assert.NotNull(reached.Reach);
        Assert.Equal(MemoryEdgeKinds.RecalledWith, reached.Reach.Kind);
    }

    [Fact]
    public async Task An_authoritative_entry_takes_recalled_together_edges_and_an_expansion_walks_them()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = new GraphMemoryEngine("g", store);
        var exact = (await engine.RememberAsync(new MemoryWrite("t", "s", "the ferry leaves at nine",
            Grade: MemoryGrade.Authoritative))).Reference;
        var plain = (await engine.RememberAsync(new MemoryWrite("t", "s", "the ferry is painted blue"))).Reference;

        // control: before a recall links them, the exact fact has no neighbour to walk to
        Assert.DoesNotContain((await engine.ExpandAsync(new MemoryExpansion(exact))).Items, i => i.Reference == plain);

        var recall = await engine.RecallAsync(new MemoryQuery("t", "s", "ferry"));
        Assert.Contains(recall.Items, i => i.Reference == exact);
        Assert.Contains(recall.Items, i => i.Reference == plain);

        Assert.Contains(await Neighbours(store, exact), n => n.Kind == MemoryEdgeKinds.RecalledWith && n.Node.Id == Id(plain));
        var reached = Assert.Single((await engine.ExpandAsync(new MemoryExpansion(exact))).Items, i => i.Reference == plain);
        Assert.Equal(MemoryEdgeKinds.RecalledWith, reached.Reach?.Kind);
    }

    [Fact]
    public async Task Under_a_judge_only_what_it_endorsed_is_linked_and_a_reserved_authoritative_entry_takes_none()
    {
        var store = new InMemoryMemoryGraphStore();
        var judge = new OracleVerifier();
        var engine = new GraphMemoryEngine("g", store, seams: new GraphMemorySeams { Verification = judge });
        var exact = (await engine.RememberAsync(new MemoryWrite("t", "s", "the ferry leaves at nine",
            Grade: MemoryGrade.Authoritative))).Reference;
        var blue = (await engine.RememberAsync(new MemoryWrite("t", "s", "the ferry is painted blue"))).Reference;
        var quay = (await engine.RememberAsync(new MemoryWrite("t", "s", "the ferry docks at the north quay"))).Reference;
        judge.Teach("ferry", [blue.Id, quay.Id]);

        var recall = await engine.RecallAsync(new MemoryQuery("t", "s", "ferry"));
        Assert.Equal(3, recall.Items.Count);

        // the two the judge endorsed are linked; the exact fact, reserved out of what the judge was shown, is not
        Assert.Contains(await Neighbours(store, blue), n => n.Kind == MemoryEdgeKinds.RecalledWith && n.Node.Id == Id(quay));
        Assert.DoesNotContain(await Neighbours(store, exact), n => n.Kind == MemoryEdgeKinds.RecalledWith);
    }

    private static long Id(MemoryRef reference) => long.Parse(reference.Id, CultureInfo.InvariantCulture);

    private static Task<IReadOnlyList<GraphNeighbour>> Neighbours(InMemoryMemoryGraphStore store, MemoryRef reference) =>
        store.NeighboursAsync("g", "t", new GraphNeighbourRequest([Id(reference)], 10));
}
