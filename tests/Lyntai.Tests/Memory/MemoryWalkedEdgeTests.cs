using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Storage.InMemory;

namespace Lyntai.Tests.Memory;

/// <summary>Opt-in: a chosen expansion of an entry reached along an edge adds weight to that edge, so the associations a caller
/// follows grow and the ones it passes by do not. Off by default, and never for what a walk's own selector opened.</summary>
public class MemoryWalkedEdgeTests
{
    private const string Strengthen = "strengthen";

    private static async Task<(GraphMemoryEngine Engine, InMemoryMemoryGraphStore Store, MemoryRef A, MemoryRef B)> PairAsync()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = new GraphMemoryEngine("walked", store, new GraphMemoryOptions { Hops = 1 }, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Linking = [],
            Lenses = new Dictionary<string, MemoryLens>
            {
                [Strengthen] = new()
                {
                    RecallHops = 0,
                    Learning = new MemoryLearning(MemoryReinforcementActs.Expansion) { StrengthenWalkedEdge = true },
                },
            },
        });
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"))).Reference;
        var b = (await engine.RememberAsync(new MemoryWrite("t", "s", "beta"))).Reference;
        await engine.LinkAsync(a, b, "reminds-of");
        return (engine, store, a, b);
    }

    private static async Task<double> WeightAsync(InMemoryMemoryGraphStore store, MemoryRef from, MemoryRef to) =>
        (await store.NeighboursAsync("walked", "t", new GraphNeighbourRequest(
            [long.Parse(from.Id, System.Globalization.CultureInfo.InvariantCulture)], 10)))
        .Single(n => n.Node.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) == to.Id).EdgeWeight;

    private static async Task<MemoryItem> ReachedAsync(GraphMemoryEngine engine, MemoryRef a, MemoryRef b) =>
        (await engine.ExpandAsync(new MemoryExpansion(a) { Chosen = false })).Items.Single(i => i.Reference == b);

    [Fact]
    public async Task Off_an_expansion_strengthens_no_edge()
    {
        var (engine, store, a, b) = await PairAsync();
        var reached = await ReachedAsync(engine, a, b);

        await engine.ExpandAsync(new MemoryExpansion(b) { Via = reached.Reach });

        Assert.Equal(1, await WeightAsync(store, a, b));
    }

    [Fact]
    public async Task On_a_chosen_expansion_strengthens_the_edge_it_came_by()
    {
        var (engine, store, a, b) = await PairAsync();
        var reached = await ReachedAsync(engine, a, b);

        await engine.ExpandAsync(new MemoryExpansion(b) { Lens = Strengthen, Via = reached.Reach });

        Assert.Equal(2, await WeightAsync(store, a, b));
    }

    [Fact]
    public async Task Strengthening_keeps_whether_the_edge_connects()
    {
        // a sequence edge does not count toward forgetting; following it more often must not make it start to
        var store = new InMemoryMemoryGraphStore();
        var engine = new GraphMemoryEngine("walked", store, new GraphMemoryOptions { Hops = 1 }, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Linking = [new Lyntai.Memory.Linking.SequenceLinkingPolicy()],
            Lenses = new Dictionary<string, MemoryLens>
            {
                [Strengthen] = new()
                {
                    Traversal = new Lyntai.Memory.Traversal.KindWeightedTraversal(),
                    Learning = new MemoryLearning(MemoryReinforcementActs.Expansion) { StrengthenWalkedEdge = true },
                },
            },
        });
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"))).Reference;
        var b = (await engine.RememberAsync(new MemoryWrite("t", "s", "beta"))).Reference;
        var reached = (await engine.ExpandAsync(new MemoryExpansion(a) { Lens = Strengthen, Chosen = false }))
            .Items.Single(i => i.Reference == b);

        await engine.ExpandAsync(new MemoryExpansion(b) { Lens = Strengthen, Via = reached.Reach });

        Assert.Equal(Lyntai.Memory.MemoryEdgeKinds.Precedes, reached.Reach!.Kind);
        Assert.Equal(2, await WeightAsync(store, a, b));
        Assert.Equal(0, (await store.GetAsync("walked", long.Parse(a.Id, System.Globalization.CultureInfo.InvariantCulture)))!.Degree);
    }

    [Fact]
    public async Task A_default_selector_walk_strengthens_nothing()
    {
        var (engine, store, a, b) = await PairAsync();

        await engine.WalkAsync(new MemoryQuery("t", "s", "alpha"), new MemoryWalkOptions { Lens = Strengthen, MaxItems = 10 })
            .ToListAsync();
        Assert.Equal(1, await WeightAsync(store, a, b));

        // a caller's selector is a choice, so what it opens strengthens the edge it was reached by
        await engine.WalkAsync(new MemoryQuery("t", "s", "alpha"), new MemoryWalkOptions
        {
            Lens = Strengthen, MaxItems = 10, SeedSelector = s => s.NewItems,
        }).ToListAsync();
        Assert.Equal(2, await WeightAsync(store, a, b));
    }
}
