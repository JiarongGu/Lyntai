using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Seeding;
using Lyntai.Memory.Traversal;
using Lyntai.Storage.InMemory;
using Lyntai.Storage.Sqlite;
using Lyntai.Tests.Storage;

namespace Lyntai.Tests.Memory;

/// <summary>A recall, an expansion and a walk read through a lens chosen per call. <c>lookup</c> is the library: its channels
/// only, no hops, ranked without retrievability, and it changes nothing it reads. <c>wander</c> walks every kind but
/// <c>resembles</c> and learns only from an expansion a caller chose. No lens is the engine's own read.</summary>
public class MemoryLensTests
{
    private const string Name = "lens";
    private static readonly DateTimeOffset Now = new(2026, 7, 1, 0, 0, 0, TimeSpan.Zero);

    private static GraphMemoryEngine Engine(IMemoryGraphStore store, GraphMemoryOptions? options = null,
        IReadOnlyDictionary<string, MemoryLens>? lenses = null, IEnumerable<IMemorySeedSource>? seeds = null) =>
        new(Name, store, options ?? new GraphMemoryOptions { Hops = 2 }, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Clock = () => Now,
            Lenses = lenses,
            SeedSources = seeds,
            Linking = TestLinking.WithoutSequence,   // each test builds the graph it reads; write order adds none
        });

    private static async Task<MemoryRef> WriteAsync(GraphMemoryEngine engine, string text) =>
        (await engine.RememberAsync(new MemoryWrite("t", "s", text))).Reference;

    private static async Task<(MemoryRef A, MemoryRef B, MemoryRef C)> ChainAsync(GraphMemoryEngine engine)
    {
        var a = await WriteAsync(engine, "alpha");
        var b = await WriteAsync(engine, "beta");
        var c = await WriteAsync(engine, "gamma");
        await engine.LinkAsync(a, b, "reminds-of");
        await engine.LinkAsync(b, c, "leads-to");
        return (a, b, c);
    }

    private static MemoryQuery Ask(string text, string? lens = null, int? limit = null) =>
        new("t", "s", text, limit) { Lens = lens };

    /// <summary>Everything a read could change: each entry's recall count, stability and ages, every edge, and the review log.</summary>
    private static async Task<string> SnapshotAsync(GraphMemoryEngine engine, InMemoryMemoryGraphStore store)
    {
        var text = new StringWriter();
        await engine.ExportAsync("t", null, text);
        return $"{text}\nreviews: {(await store.ReviewsAsync(Name)).Count}";
    }

    private static async Task<(int, double, double, double)> StateAsync(InMemoryMemoryGraphStore store, MemoryRef entry)
    {
        var node = await store.GetAsync(Name, long.Parse(entry.Id, System.Globalization.CultureInfo.InvariantCulture));
        return (node!.RecallCount, node.Stability, node.Age, node.OrdinalAge);
    }

    [Fact]
    public async Task Lookup_says_nothing_for_an_unrelated_query()
    {
        var store = new InMemoryMemoryGraphStore();
        var everything = new EverythingSource();
        var engine = Engine(store, seeds: [new LexicalSeedSource(), everything]);
        everything.Entries.Add(await WriteAsync(engine, "alpha"));
        everything.Entries.Add(await WriteAsync(engine, "beta"));

        var own = await engine.RecallAsync(Ask("zulu"));
        var lookup = await engine.RecallAsync(Ask("zulu", MemoryLenses.Lookup));

        Assert.NotEmpty(own.Items);
        Assert.Empty(lookup.Items);
    }

    [Fact]
    public async Task Lookup_changes_nothing_it_reads()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store, new GraphMemoryOptions { Hops = 2, CoRecallCap = 5 });
        var (a, _, _) = await ChainAsync(engine);
        await WriteAsync(engine, "alpha again");
        var before = await SnapshotAsync(engine, store);

        for (var i = 0; i < 5; i++)
        {
            await engine.RecallAsync(Ask("alpha", MemoryLenses.Lookup));
            await engine.ExpandAsync(new MemoryExpansion(a) { Lens = MemoryLenses.Lookup });
        }

        Assert.Equal(before, await SnapshotAsync(engine, store));
        // the snapshot sees a read that does learn, so its silence above is the lens's
        await engine.RecallAsync(Ask("alpha"));
        Assert.NotEqual(before, await SnapshotAsync(engine, store));
    }

    [Fact]
    public async Task Lookup_ignores_the_graph()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store);
        string[] words = ["harbour", "ledger", "orchard", "lantern", "meadow", "quarry", "saddle", "thimble"];
        var entries = new List<MemoryRef>();
        foreach (var word in words) entries.Add(await WriteAsync(engine, $"alpha {word}"));
        foreach (var word in words) entries.Add(await WriteAsync(engine, $"other {word}"));

        // the query matches two entries, so a page of five has room for anything the graph would bring
        async Task<string> PageAsync(string? lens) => string.Join("|", (await engine.RecallAsync(Ask("harbour", lens, 5)))
            .Items.Select(i => $"{i.Reference.Id}:{i.Headline}:{i.Content}:{i.Relevance}"));
        var before = await PageAsync(MemoryLenses.Lookup);
        var ownBefore = await PageAsync(null);

        // fifty edges, each to a different entry than its source
        for (var i = 0; i < 50; i++)
            await engine.LinkAsync(entries[i % 16], entries[(i + 1 + i / 16) % 16], i % 2 == 0 ? "k" : "j", weight: 1 + i % 4);

        Assert.Equal(before, await PageAsync(MemoryLenses.Lookup));
        Assert.NotEqual(ownBefore, await PageAsync(null));
    }

    [Fact]
    public async Task Lookup_is_no_worse_than_its_seeds_on_a_single_fact()
    {
        // a store that scores its text matches: the shared core gives every match one relevance, so it has no order to keep
        using var db = new TempDb();
        var store = new SqliteMemoryGraphStore(db.Factory);
        var engine = Engine(store, new GraphMemoryOptions { Hops = 2, CoRecallCap = 5 });
        var answer = await WriteAsync(engine, "the boiler code is 4471");
        var room = await WriteAsync(engine, "the boiler room schedule");
        var review = await WriteAsync(engine, "the code review rota");
        var hub = await WriteAsync(engine, "a hub everything links to");
        foreach (var other in new[] { room, review }) await engine.LinkAsync(other, hub, "k", weight: 5);
        // the distractors are the well-worn ones: recalled again and again, which the engine's own read rewards
        for (var i = 0; i < 6; i++) await engine.RecallAsync(Ask("boiler room schedule code review rota"));

        var lookup = await engine.RecallAsync(Ask("boiler code 4471", MemoryLenses.Lookup));
        var own = await engine.RecallAsync(Ask("boiler code 4471"));

        // the entry holding every cue word leads, and nothing the channels did not match is let in
        Assert.Equal(answer, lookup.Items[0].Reference);
        Assert.DoesNotContain(hub, lookup.Items.Select(i => i.Reference));
        Assert.Contains(hub, own.Items.Select(i => i.Reference));
    }

    [Fact]
    public async Task Only_a_chosen_expansion_learns()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store);
        var (a, b, c) = await ChainAsync(engine);
        var before = (A: await StateAsync(store, a), B: await StateAsync(store, b), C: await StateAsync(store, c));

        await engine.RecallAsync(Ask("alpha", MemoryLenses.Wander));
        await engine.WalkAsync(Ask("alpha"), new MemoryWalkOptions { Lens = MemoryLenses.Wander, MaxItems = 10 }).ToListAsync();

        Assert.Equal(before, (await StateAsync(store, a), await StateAsync(store, b), await StateAsync(store, c)));

        await engine.ExpandAsync(new MemoryExpansion(b) { Lens = MemoryLenses.Wander });

        Assert.NotEqual(before.B, await StateAsync(store, b));
        Assert.Equal(before.A, await StateAsync(store, a));
        Assert.Equal(before.C, await StateAsync(store, c));

        // a walk whose caller picks what to open is a choice too
        await engine.WalkAsync(Ask("alpha"), new MemoryWalkOptions
        {
            Lens = MemoryLenses.Wander, MaxItems = 10, SeedSelector = s => s.NewItems.Where(i => i.Reference == a),
        }).ToListAsync();

        Assert.NotEqual(before.A, await StateAsync(store, a));
    }

    [Fact]
    public async Task A_builtin_lens_never_learns_past_the_engine()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store, new GraphMemoryOptions { Hops = 2, ReinforceOn = MemoryReinforcementActs.None },
            new Dictionary<string, MemoryLens> { ["mine"] = new() { Learning = new MemoryLearning(MemoryReinforcementActs.Expansion) } });
        var (a, b, _) = await ChainAsync(engine);
        var before = (await StateAsync(store, a), await StateAsync(store, b));

        await engine.ExpandAsync(new MemoryExpansion(a) { Lens = MemoryLenses.Wander });

        Assert.Equal(before, (await StateAsync(store, a), await StateAsync(store, b)));

        // a lens the caller registered states its own learning, and that wins
        await engine.ExpandAsync(new MemoryExpansion(b) { Lens = "mine" });

        Assert.NotEqual(before.Item2, await StateAsync(store, b));
    }

    [Fact]
    public async Task An_unknown_lens_throws_through_recall_walk_blend_and_view()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store);
        var (a, _, _) = await ChainAsync(engine);
        var blend = new CompositeMemoryEngine("blend", [engine]);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => engine.RecallAsync(Ask("alpha", "nope")));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => engine.RecallAsync(Ask("alpha", "Wander")));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => engine.ExpandAsync(new MemoryExpansion(a) { Lens = "nope" }));
        await Assert.ThrowsAsync<KeyNotFoundException>(async () =>
            await engine.WalkAsync(Ask("alpha"), new MemoryWalkOptions { Lens = "nope" }).ToListAsync());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => blend.RecallAsync(Ask("alpha", "nope")));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => blend.ExpandAsync(new MemoryExpansion(a) { Lens = "nope" }));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            engine.ViewOf("t").RecallAsync(new MemoryViewQuery("alpha") { Lens = "nope" }));
    }

    [Fact]
    public async Task A_blend_expands_a_viewed_entry_through_the_lens()
    {
        var store = new InMemoryMemoryGraphStore();
        var owner = Engine(store);
        var (a, _, _) = await ChainAsync(owner);
        var blend = new CompositeMemoryEngine("reader", [new GraphMemoryEngine("reader/graph", store)]) { Views = [owner.ViewOf("t")] };

        var lookup = await blend.ExpandAsync(new MemoryExpansion(a) { Lens = MemoryLenses.Lookup });

        Assert.Equal([a], lookup.Items.Select(i => i.Reference));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => blend.ExpandAsync(new MemoryExpansion(a) { Lens = "nope" }));
    }

    [Fact]
    public async Task An_empty_lens_name_throws()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store);
        var a = await WriteAsync(engine, "alpha");

        await Assert.ThrowsAsync<ArgumentException>(() => engine.RecallAsync(Ask("alpha", "")));
        await Assert.ThrowsAsync<ArgumentException>(() => engine.ExpandAsync(new MemoryExpansion(a) { Lens = " " }));
    }

    [Fact]
    public async Task A_caller_lens_of_a_builtin_name_wins()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store, lenses: new Dictionary<string, MemoryLens> { [MemoryLenses.Lookup] = new() { RecallHops = 1 } });
        await ChainAsync(engine);

        var plain = Engine(new InMemoryMemoryGraphStore());
        await ChainAsync(plain);

        var recall = await engine.RecallAsync(Ask("alpha", MemoryLenses.Lookup));
        var builtin = await plain.RecallAsync(Ask("alpha", MemoryLenses.Lookup));

        Assert.Contains(recall.Items, i => i.Headline == "beta");
        Assert.DoesNotContain(builtin.Items, i => i.Headline == "beta");
    }

    [Fact]
    public async Task A_lens_can_leave_out_recalled_with_edges()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store, new GraphMemoryOptions { Hops = 1, CoRecallCap = 5 }, new Dictionary<string, MemoryLens>
        {
            ["no-recall"] = new() { Traversal = new KindWeightedTraversal(new Dictionary<string, double> { [MemoryEdgeKinds.RecalledWith] = 0 }) },
        });
        var a = await WriteAsync(engine, "alpha one");
        var b = await WriteAsync(engine, "alpha two");
        await engine.RecallAsync(Ask("alpha"));

        var own = await engine.ExpandAsync(new MemoryExpansion(a) { Chosen = false });
        var lensed = await engine.ExpandAsync(new MemoryExpansion(a) { Lens = "no-recall", Chosen = false });

        Assert.Equal(MemoryEdgeKinds.RecalledWith, own.Items.Single(i => i.Reference == b).Reach!.Kind);
        Assert.Equal([a], lensed.Items.Select(i => i.Reference));
    }

    /// <summary>A channel that offers every entry it was given for any query, as an associative channel might.</summary>
    private sealed class EverythingSource : IMemorySeedSource
    {
        public List<MemoryRef> Entries { get; } = [];
        public string Name => "everything";
        public MemorySeedKind Kind => MemorySeedKind.Subject;

        public async Task<IReadOnlyList<GraphNode>> SeedAsync(MemorySeedRequest request, CancellationToken ct)
        {
            var nodes = new List<GraphNode>();
            foreach (var entry in Entries)
                if (await request.Store.GetAsync(request.Engine, long.Parse(entry.Id, System.Globalization.CultureInfo.InvariantCulture), ct) is { } node)
                    nodes.Add(node with { Relevance = 1, Matched = true });
            return nodes;
        }
    }
}
