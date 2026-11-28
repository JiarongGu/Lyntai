using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Traversal;
using Lyntai.Storage.InMemory;

namespace Lyntai.Tests.Memory;

/// <summary>Traversal is a policy: which edge kinds a read asks the store for, and how it weighs what comes back. The
/// default asks every kind and weighs by the decayed edge weight alone, which is the order a walk always had.</summary>
public class MemoryTraversalTests
{
    private static GraphMemoryEngine Engine(IMemoryTraversalPolicy? traversal = null) =>
        new("walk", new InMemoryMemoryGraphStore(), seams: new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Traversal = traversal,
            Linking = TestLinking.WithoutSequence,   // the fan below is the only graph a traversal sees
        });

    private static async Task<(MemoryRef A, MemoryRef B, MemoryRef C)> FanAsync(GraphMemoryEngine engine)
    {
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"))).Reference;
        var b = (await engine.RememberAsync(new MemoryWrite("t", "s", "beta"))).Reference;
        var c = (await engine.RememberAsync(new MemoryWrite("t", "s", "gamma"))).Reference;
        await engine.LinkAsync(a, b, "k");
        await engine.LinkAsync(a, c, "j");
        return (a, b, c);
    }

    [Fact]
    public void The_default_traversal_asks_every_kind_and_weighs_by_decay_alone()
    {
        var traversal = new KindWeightedTraversal();

        var request = traversal.Request([1, 2], 10);

        Assert.Equal((null, null, 10, (int?)10), (request.IncludedKinds, request.ExcludedKinds, request.LimitPerKind, request.MaxNeighbours));
        Assert.Equal(0.25, traversal.Weigh(new MemoryTraversalEdge(1, 3, "any", RawWeight: 2, DecayedWeight: 0.25)));
    }

    [Fact]
    public async Task A_zero_weight_kind_is_never_walked()
    {
        var traversal = new KindWeightedTraversal(new Dictionary<string, double> { ["k"] = 0 });
        var engine = Engine(traversal);
        var (a, _, c) = await FanAsync(engine);

        var expanded = await engine.ExpandAsync(a);

        Assert.Equal(["k"], traversal.Request([1], 10).ExcludedKinds);
        Assert.Equal([a, c], expanded.Items.Select(i => i.Reference));
    }

    [Fact]
    public void With_other_kinds_off_only_the_listed_kinds_are_requested()
    {
        var request = new KindWeightedTraversal(new Dictionary<string, double> { ["j"] = 1, ["k"] = 0 }, otherKinds: 0)
            .Request([1], 10);

        Assert.Equal(["j"], request.IncludedKinds);
        Assert.Null(request.ExcludedKinds);
    }

    [Fact]
    public async Task A_weight_reorders_neighbours_across_kinds()
    {
        var engine = Engine(new KindWeightedTraversal(new Dictionary<string, double> { ["k"] = 1, ["j"] = 5 }));
        var (a, b, c) = await FanAsync(engine);

        var expanded = await engine.ExpandAsync(a);

        Assert.Equal([a, c, b], expanded.Items.Select(i => i.Reference));
    }

    [Fact]
    public async Task A_recall_hop_walks_through_the_policy_too()
    {
        var engine = Engine(new KindWeightedTraversal(new Dictionary<string, double> { ["k"] = 0 }));
        await FanAsync(engine);

        var recall = await engine.RecallAsync(new MemoryQuery("t", "s", "alpha"));

        Assert.Equal(["alpha", "gamma"], recall.Items.Select(i => i.Headline));
    }
}
