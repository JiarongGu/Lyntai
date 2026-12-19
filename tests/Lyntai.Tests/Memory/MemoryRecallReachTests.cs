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
    public async Task An_authoritative_entry_takes_recalled_together_edges()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = new GraphMemoryEngine("g", store);
        var exact = (await engine.RememberAsync(new MemoryWrite("t", "s", "the ferry leaves at nine",
            Grade: MemoryGrade.Authoritative))).Reference;
        var plain = (await engine.RememberAsync(new MemoryWrite("t", "s", "the ferry is painted blue"))).Reference;

        var recall = await engine.RecallAsync(new MemoryQuery("t", "s", "ferry"));
        Assert.Contains(recall.Items, i => i.Reference == exact);
        Assert.Contains(recall.Items, i => i.Reference == plain);

        var neighbours = await store.NeighboursAsync("g", "t",
            new GraphNeighbourRequest([long.Parse(exact.Id, CultureInfo.InvariantCulture)], 10));
        Assert.Contains(neighbours, n => n.Kind == MemoryEdgeKinds.RecalledWith
            && n.Node.Id == long.Parse(plain.Id, CultureInfo.InvariantCulture));
    }
}
