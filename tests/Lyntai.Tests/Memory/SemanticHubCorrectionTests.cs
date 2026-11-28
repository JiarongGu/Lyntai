using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Seeding;
using Lyntai.Storage.InMemory;

namespace Lyntai.Tests.Memory;

/// <summary>The vector channel's opt-in hub correction (CSLS): a candidate close to the query AND to many other entries is a
/// hub, close to everything, so the channel ranks by <c>2·cos(q,x) − r(x) − r(q)</c>, r being the mean cosine to the k nearest.
/// Off, the channel ranks by cosine as it always did.</summary>
public class SemanticHubCorrectionTests
{
    private const string Query = "where is it";
    private const string Hub = "a hub close to everything";
    private const string Specific = "a specific entry";

    // the hub sits among three near-copies of itself; the specific entry has no near neighbour at all
    private static readonly Dictionary<string, float[]> Vectors = new()
    {
        [Query] = [1f, 0f, 0f],
        [Hub] = [0.81f, 0.586f, 0f],
        [Specific] = [0.8f, 0f, 0.6f],
        ["near copy one"] = [0.7f, 0.714f, 0f],
        ["near copy two"] = [0.75f, 0.661f, 0f],
        ["near copy three"] = [0.6f, 0.8f, 0f],
    };

    private static async Task<(IReadOnlyList<GraphNode> Seeded, InMemoryMemoryGraphStore Store)> SeedAsync(int? hubCorrection)
    {
        var store = new InMemoryMemoryGraphStore();
        var vectors = new InMemoryVectorStore();
        var provider = new MapVectorProvider(Vectors);
        var engine = new GraphMemoryEngine("hub", store, new GraphMemoryOptions { Hops = 0 }, new GraphMemorySeams
        {
            Providers = [provider],
            Vectors = vectors,
            Linking = [],
        });
        foreach (var text in new[] { Hub, Specific, "near copy one", "near copy two", "near copy three" })
            await engine.RememberAsync(new MemoryWrite("t", "s", text));

        var source = new SemanticSeedSource([provider], vectors, new SemanticSeedOptions { K = 10, HubCorrection = hubCorrection });
        var seeded = await source.SeedAsync(new MemorySeedRequest("hub", store, new MemoryQuery("t", "s", Query), 10), CancellationToken.None);
        return (seeded, store);
    }

    [Fact]
    public async Task Off_the_seed_orders_by_cosine_as_before()
    {
        var (seeded, _) = await SeedAsync(null);

        Assert.Equal(Hub, seeded[0].Content);
        Assert.Equal(Specific, seeded[1].Content);
    }

    [Fact]
    public async Task On_a_hub_falls_below_an_equally_close_specific_entry()
    {
        var (seeded, _) = await SeedAsync(2);

        Assert.Equal(Specific, seeded[0].Content);
        Assert.True(seeded.ToList().FindIndex(n => n.Content == Hub) > 0);
    }

    [Fact]
    public async Task On_the_relevance_is_the_corrected_score_and_off_it_is_the_cosine()
    {
        var (off, _) = await SeedAsync(null);
        var (on, _) = await SeedAsync(2);

        Assert.Equal(0.81, off.Single(n => n.Content == Hub).Relevance, 2);
        Assert.All(on, n => Assert.InRange(n.Relevance, 0, 1));
        Assert.True(on.Single(n => n.Content == Specific).Relevance > on.Single(n => n.Content == Hub).Relevance);
    }

    [Fact]
    public void On_without_a_readable_vector_store_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new SemanticSeedSource([new MapVectorProvider(Vectors)], new SearchOnlyVectors(),
            new SemanticSeedOptions { HubCorrection = 2 }));
    }

    private sealed class SearchOnlyVectors : IVectorStore
    {
        public Task UpsertAsync(string collection, string id, float[] vector, string payload, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<VectorMatch>> SearchAsync(string collection, float[] query, int k, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<VectorMatch>>([]);
        public Task DeleteAsync(string collection, string id, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveCollectionAsync(string collection, CancellationToken ct = default) => Task.CompletedTask;
    }
}
