using System.Text.Json;
using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Seeding;
using Lyntai.Storage.InMemory;

namespace Lyntai.Tests.Memory;

/// <summary>The memory tools and the composer read through an optional lens, and render how an association was reached; with
/// no lens they answer as they always did. A lens name the engine does not hold is the caller's mistake, and surfaces.</summary>
public class MemoryToolsLensTests
{
    private static GraphMemoryEngine Engine(InMemoryMemoryGraphStore? store = null) =>
        new("tools", store ?? new InMemoryMemoryGraphStore(), new GraphMemoryOptions { Hops = 1 }, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Linking = [],
        });

    private static async Task<(GraphMemoryEngine Engine, MemoryRef A, MemoryRef B)> PairAsync(string? kind = "reminds-of")
    {
        var engine = Engine();
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"))).Reference;
        var b = (await engine.RememberAsync(new MemoryWrite("t", "s", "beta"))).Reference;
        await engine.LinkAsync(a, b, kind);
        return (engine, a, b);
    }

    private static JsonElement Item(string json, string headline) =>
        JsonDocument.Parse(json).RootElement.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("headline").GetString() == headline);

    [Fact]
    public async Task Without_a_lens_the_tools_answer_as_before()
    {
        var (engine, _, _) = await PairAsync();

        var own = await MemoryTools.Recall(engine, "tools", "t", "s").InvokeAsync("""{"query":"alpha"}""");
        var lookup = await MemoryTools.Recall(engine, "tools", "t", "s", MemoryLenses.Lookup).InvokeAsync("""{"query":"alpha"}""");

        Assert.Contains("beta", own, StringComparison.Ordinal);   // the engine's own read takes its hop
        Assert.DoesNotContain("beta", lookup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_expanded_neighbour_renders_its_reach()
    {
        var (engine, a, _) = await PairAsync();
        var (untyped, ua, _) = await PairAsync(kind: null);

        var json = await MemoryTools.Expand(engine, "tools", "t", "s").InvokeAsync($$"""{"ref":"{{MemoryTools.Format(a)}}"}""");
        var plain = await MemoryTools.Expand(untyped, "tools", "t", "s").InvokeAsync($$"""{"ref":"{{MemoryTools.Format(ua)}}"}""");

        var reach = Item(json, "beta").GetProperty("reach");
        Assert.Equal(1, reach.GetProperty("steps").GetInt32());
        Assert.Equal(MemoryTools.Format(a), reach.GetProperty("from").GetString());
        Assert.Equal("reminds-of", reach.GetProperty("via").GetString());
        Assert.Equal("untyped", Item(plain, "beta").GetProperty("reach").GetProperty("via").GetString());
        Assert.False(Item(json, "alpha").TryGetProperty("reach", out _));
    }

    [Fact]
    public async Task The_lookup_tool_reports_the_nearest_cosine()
    {
        var provider = new MapVectorProvider(new Dictionary<string, float[]>
        {
            ["where is the key"] = [1f, 0f, 0f],
            ["the key hangs by the door"] = [0.8f, 0.6f, 0f],
        });
        var vectors = new InMemoryVectorStore();
        var engine = new GraphMemoryEngine("tools", new InMemoryMemoryGraphStore(), new GraphMemoryOptions { Hops = 1 }, new GraphMemorySeams
        {
            Providers = [provider],
            Vectors = vectors,
            Linking = [],
            SeedSources = [new LexicalSeedSource(), new SemanticSeedSource([provider], vectors)],
        });
        await engine.RememberAsync(new MemoryWrite("t", "s", "the key hangs by the door"));

        var json = await MemoryTools.Lookup(engine, "tools", "t", "s").InvokeAsync("""{"query":"where is the key"}""");

        Assert.Equal(0.8, Item(json, "the key hangs by the door").GetProperty("cosine").GetDouble(), 2);
    }

    [Fact]
    public async Task The_composer_on_lookup_changes_nothing()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store);
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"))).Reference;
        var b = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha beta"))).Reference;
        var before = new StringWriter();
        await engine.ExportAsync("t", null, before);
        var composer = new EngineBackedPromptComposer(engine, new MemoryCompositionOptions(), MemoryLenses.Lookup);

        var prompt = await composer.ComposeAsync("base", "t", "s", "alpha");
        await composer.ComposeAsync("base", "t", "s", "alpha");

        var after = new StringWriter();
        await engine.ExportAsync("t", null, after);
        Assert.Contains("alpha", prompt, StringComparison.Ordinal);
        Assert.Equal(before.ToString(), after.ToString());
    }

    [Fact]
    public async Task The_composer_rethrows_an_unknown_lens()
    {
        var engine = Engine();
        await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"));
        var composer = new EngineBackedPromptComposer(engine, new MemoryCompositionOptions(), "nope");

        await Assert.ThrowsAsync<KeyNotFoundException>(() => composer.ComposeAsync("base", "t", "s", "alpha"));
    }
}
