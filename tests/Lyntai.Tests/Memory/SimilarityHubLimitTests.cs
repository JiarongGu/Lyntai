using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Linking;
using Lyntai.Storage.InMemory;

namespace Lyntai.Tests.Memory;

/// <summary>The similarity policy's opt-in hub limit: off, a write links to every neighbour above the floor; mutual nearest
/// links only a pair each in the other's top k; a cap on incoming edges stops an entry close to everything gaining more.</summary>
public class SimilarityHubLimitTests
{
    private static async Task<(GraphMemoryEngine Engine, InMemoryMemoryGraphStore Store, Dictionary<string, MemoryRef> Refs)> WriteAsync(
        MemoryHubLimit? limit, params (string Text, float[] Vector)[] entries)
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = new GraphMemoryEngine("hub", store, new GraphMemoryOptions { Hops = 0, SimilarityK = 6 }, new GraphMemorySeams
        {
            Providers = [new MapVectorProvider(entries.ToDictionary(e => e.Text, e => e.Vector))],
            Vectors = new InMemoryVectorStore(),
            Linking = [new SimilarityLinkingPolicy(new SimilarityLinkingOptions { MinSimilarity = 0.5, HubLimit = limit })],
        });
        var refs = new Dictionary<string, MemoryRef>();
        foreach (var (text, _) in entries) refs[text] = (await engine.RememberAsync(new MemoryWrite("t", "s", text))).Reference;
        return (engine, store, refs);
    }

    private static async Task<HashSet<string>> ResemblesAsync(InMemoryMemoryGraphStore store, Dictionary<string, MemoryRef> refs, string from)
    {
        var byId = refs.ToDictionary(r => long.Parse(r.Value.Id, System.Globalization.CultureInfo.InvariantCulture), r => r.Key);
        var edges = await store.NeighboursAsync("hub", "t",
            new GraphNeighbourRequest([long.Parse(refs[from].Id, System.Globalization.CultureInfo.InvariantCulture)], 50));
        return [.. edges.Where(e => e.Kind == MemoryEdgeKinds.Resembles).Select(e => byId[e.Node.Id])];
    }

    private static readonly (string, float[])[] Spokes =
    [
        ("hub", [1f, 0f, 0f, 0f]),
        ("one", [0.9f, 0.43f, 0f, 0f]),
        ("two", [0.9f, 0f, 0.43f, 0f]),
        ("three", [0.9f, 0f, 0f, 0.43f]),
        ("four", [0.9f, -0.43f, 0f, 0f]),
    ];

    [Fact]
    public async Task Off_links_as_before()
    {
        var (_, store, refs) = await WriteAsync(null, Spokes);

        Assert.Equal(["four", "one", "three", "two"], (await ResemblesAsync(store, refs, "hub")).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Max_incoming_stops_a_hub_gaining_edges_past_the_cap()
    {
        var (_, store, refs) = await WriteAsync(MemoryHubLimit.MaxIncoming(2), Spokes);

        Assert.Equal(2, (await ResemblesAsync(store, refs, "hub")).Count);
    }

    [Fact]
    public async Task Mutual_nearest_links_only_when_each_is_in_the_others_top_k()
    {
        // a and b are each other's nearest; c's nearest is a, but a's nearest is b, so c and a are not mutual
        var (_, store, refs) = await WriteAsync(MemoryHubLimit.MutualNearest(1),
            ("a", [1f, 0f, 0f]), ("b", [0.99f, 0.14f, 0f]), ("c", [0.8f, 0f, 0.6f]));

        Assert.Equal(["b"], await ResemblesAsync(store, refs, "a"));
        Assert.Empty(await ResemblesAsync(store, refs, "c"));
    }
}
