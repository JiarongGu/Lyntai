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

        // each kind brings up to the limit, at most eight times it in all; the engine's own default caps the read at the limit
        Assert.Equal((null, null, 10, (int?)80), (request.IncludedKinds, request.ExcludedKinds, request.LimitPerKind, request.MaxNeighbours));
        Assert.Equal(10, KindWeightedTraversal.Default.Request([1, 2], 10).MaxNeighbours);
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
    public async Task A_heavy_kind_does_not_crowd_another_out_of_a_weighted_read()
    {
        // twelve heavy app links and one time neighbour: the store must hand the policy each kind's own share to weigh
        var engine = new GraphMemoryEngine("walk", new InMemoryMemoryGraphStore(), new GraphMemoryOptions { Hops = 1, DefaultLimit = 10 },
            new GraphMemorySeams { AgePolicies = [new PerWriteAgePolicy()], Linking = [new Lyntai.Memory.Linking.SequenceLinkingPolicy()] });
        var hub = (await engine.RememberAsync(new MemoryWrite("t", "s", "the hub"))).Reference;
        var next = (await engine.RememberAsync(new MemoryWrite("t", "s", "written right after"))).Reference;
        for (var i = 0; i < 12; i++)
            await engine.LinkAsync(hub, (await engine.RememberAsync(new MemoryWrite("t", "other", $"heavy {i}"))).Reference, "k", weight: 5);

        var expanded = await engine.ExpandAsync(new MemoryExpansion(hub) { Lens = MemoryLenses.Wander, Chosen = false });

        Assert.Equal(MemoryEdgeKinds.Precedes, expanded.Items.Single(i => i.Reference == next).Reach!.Kind);
    }

    [Fact]
    public async Task A_policy_sees_how_many_edges_of_its_kind_the_reached_entry_has()
    {
        var recording = new RecordingTraversal();
        var engine = Engine(recording);
        var (a, b, _) = await FanAsync(engine);
        var d = (await engine.RememberAsync(new MemoryWrite("t", "s", "delta"))).Reference;
        await engine.LinkAsync(b, d, "k");

        await engine.ExpandAsync(new MemoryExpansion(a) { Chosen = false });

        Assert.Equal(1, recording.Weighed.Single(e => e.To.ToString(System.Globalization.CultureInfo.InvariantCulture) == b.Id).ToKindDegree);
    }

    private sealed class RecordingTraversal : IMemoryTraversalPolicy
    {
        public List<MemoryTraversalEdge> Weighed { get; } = [];
        public GraphNeighbourRequest Request(IReadOnlyCollection<long> frontier, int limit) => new(frontier, limit);

        public double Weigh(in MemoryTraversalEdge edge)
        {
            Weighed.Add(edge);
            return edge.DecayedWeight;
        }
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
