using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Storage.InMemory;

namespace Lyntai.Tests.Memory;

/// <summary>An item reached by traversal says how far it is from the nearest direct hit, which hit that is, and the last edge
/// it came along; a direct hit carries no reach. The same rule holds in a recall, an expansion and a walk.</summary>
public class MemoryReachTests
{
    private static GraphMemoryEngine Engine(int hops = 2) =>
        new("reach", new InMemoryMemoryGraphStore(), new GraphMemoryOptions { Hops = hops }, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
        });

    private static async Task<MemoryRef> WriteAsync(GraphMemoryEngine engine, string text) =>
        (await engine.RememberAsync(new MemoryWrite("t", "s", text))).Reference;

    private static async Task<(MemoryRef A, MemoryRef B, MemoryRef C)> ChainAsync(GraphMemoryEngine engine)
    {
        var a = await WriteAsync(engine, "alpha");
        var b = await WriteAsync(engine, "beta");
        var c = await WriteAsync(engine, "gamma");
        await engine.LinkAsync(a, b, "reminds-of", weight: 2);
        await engine.LinkAsync(b, c, "leads-to", weight: 3);
        return (a, b, c);
    }

    [Fact]
    public async Task A_direct_hit_has_no_reach()
    {
        var engine = Engine();
        await ChainAsync(engine);

        var recall = await engine.RecallAsync(new MemoryQuery("t", "s", "alpha"));

        Assert.Null(recall.Items.Single(i => i.Headline == "alpha").Reach);
    }

    [Fact]
    public async Task A_recall_hop_candidate_reports_its_hop_and_last_edge()
    {
        var engine = Engine(hops: 2);
        var (a, b, _) = await ChainAsync(engine);

        var recall = await engine.RecallAsync(new MemoryQuery("t", "s", "alpha"));

        var reach = recall.Items.Single(i => i.Headline == "gamma").Reach;
        Assert.Equal(new MemoryReach(2, a, b, "leads-to", 3), reach);
        Assert.Equal(new MemoryReach(1, a, a, "reminds-of", 2), recall.Items.Single(i => i.Headline == "beta").Reach);
    }

    [Fact]
    public async Task An_expanded_neighbour_reports_the_entry_it_was_reached_from()
    {
        var engine = Engine(hops: 2);
        var (a, b, c) = await ChainAsync(engine);

        var expanded = await engine.ExpandAsync(a, hops: 2);

        Assert.Null(expanded.Items.Single(i => i.Reference == a).Reach);
        Assert.Equal(new MemoryReach(1, a, a, "reminds-of", 2), expanded.Items.Single(i => i.Reference == b).Reach);
        Assert.Equal(new MemoryReach(2, a, b, "leads-to", 3), expanded.Items.Single(i => i.Reference == c).Reach);
    }

    [Fact]
    public async Task A_walk_counts_steps_from_the_hit_across_expansions()
    {
        var engine = Engine(hops: 1);
        var (a, b, c) = await ChainAsync(engine);
        var d = await WriteAsync(engine, "delta");
        await engine.LinkAsync(c, d, "leads-to");

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "alpha"),
            new MemoryWalkOptions { Hops = 1, MaxItems = 10 }).ToListAsync();

        var held = steps[^1].Items.ToDictionary(i => i.Reference);
        Assert.Null(held[a].Reach);
        Assert.Equal(new MemoryReach(1, a, a, "reminds-of", 2), held[b].Reach);
        Assert.Equal(new MemoryReach(2, a, b, "leads-to", 3), held[c].Reach);
        Assert.Equal(new MemoryReach(3, a, c, "leads-to", 1), held[d].Reach);
    }

    [Fact]
    public async Task Of_two_paths_the_shorter_sets_the_steps()
    {
        var engine = Engine(hops: 2);
        var (a, _, c) = await ChainAsync(engine);
        // a diamond's short side, and a cycle back to the hit: neither may lengthen c's reach or give a its own
        await engine.LinkAsync(a, c, "leads-to");
        await engine.LinkAsync(c, a, "leads-to");

        var expanded = await engine.ExpandAsync(a, hops: 2);
        var recall = await engine.RecallAsync(new MemoryQuery("t", "s", "alpha"));

        Assert.Equal(new MemoryReach(1, a, a, "leads-to", 1), expanded.Items.Single(i => i.Reference == c).Reach);
        Assert.Equal(new MemoryReach(1, a, a, "leads-to", 1), recall.Items.Single(i => i.Reference == c).Reach);
        Assert.Null(recall.Items.Single(i => i.Reference == a).Reach);
    }

    [Fact]
    public async Task An_untyped_edge_reads_as_the_empty_kind()
    {
        var engine = Engine(hops: 1);
        var a = await WriteAsync(engine, "alpha");
        var b = await WriteAsync(engine, "beta");
        await engine.LinkAsync(a, b);

        var expanded = await engine.ExpandAsync(a);

        Assert.Equal(MemoryEdgeKinds.Untyped, expanded.Items.Single(i => i.Reference == b).Reach!.Kind);
    }

    [Fact]
    public async Task A_walk_upgrade_keeps_the_reach_it_arrived_with()
    {
        var engine = Engine(hops: 1);
        var (a, b, _) = await ChainAsync(engine);

        var steps = await engine.WalkAsync(new MemoryQuery("t", "s", "alpha"),
            new MemoryWalkOptions { Hops = 1, MaxItems = 10 }).ToListAsync();

        var held = steps[^1].Items.Single(i => i.Reference == b);
        Assert.NotNull(held.Content);
        Assert.Equal(new MemoryReach(1, a, a, "reminds-of", 2), held.Reach);
    }
}
