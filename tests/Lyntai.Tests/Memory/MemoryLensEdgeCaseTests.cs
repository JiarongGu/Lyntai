using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Linking;
using Lyntai.Storage.InMemory;
using Lyntai.Storage.Sqlite;
using Lyntai.Tests.Storage;

namespace Lyntai.Tests.Memory;

/// <summary>The edges of the lens work a reasonable caller meets: a declared link holds or the write fails, a thread is read from
/// what is stored, racing writes each follow one entry on a real database, an empty lens name is refused through every door,
/// and data written before kinds were named is walked as untyped.</summary>
public sealed class MemoryLensEdgeCaseTests : IDisposable
{
    private readonly TempDb _db = new();

    public void Dispose() => _db.Dispose();

    private static long Id(MemoryRef reference) => long.Parse(reference.Id, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_declared_link_that_cannot_be_written_fails_the_write()
    {
        // only batched linking fails, so a write declaring nothing stands with its policies' links logged and lost
        var failing = new GraphMemoryEngine("edge", new TimingOutGraphStore(nameof(IMemoryGraphStore.LinkManyAsync)));
        var target = (await failing.RememberAsync(new MemoryWrite("t", "s", "the target"))).Reference;

        await Assert.ThrowsAnyAsync<Exception>(() => failing.RememberAsync(new MemoryWrite("t", "s", "declares a link")
        {
            Links = [new MemoryDeclaredLink(target, "reminds-of")],
        }));
    }

    [Fact]
    public async Task A_null_thread_value_joins_no_thread()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = new GraphMemoryEngine("edge", store, null, new GraphMemorySeams
        {
            Linking = [new ThreadLinkingPolicy(new ThreadLinkingOptions { Key = "thread" })],
        });
        await engine.RememberAsync(new MemoryWrite("t", "s", "one") { Metadata = new Dictionary<string, string> { ["thread"] = "a" } });

        var loose = (await engine.RememberAsync(new MemoryWrite("t", "s", "two")
        {
            Metadata = new Dictionary<string, string> { ["thread"] = null! },
        })).Reference;

        Assert.Empty(await store.NeighboursAsync("edge", "t", new GraphNeighbourRequest([Id(loose)], 10)));
    }

    [Fact]
    public async Task A_kept_metadata_bag_decides_the_thread()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = new GraphMemoryEngine("edge", store, null, new GraphMemorySeams
        {
            Linking = [new ThreadLinkingPolicy(new ThreadLinkingOptions { Key = "thread" })],
        });
        static Dictionary<string, string> Thread(string value) => new() { ["thread"] = value };
        var inA = (await engine.RememberAsync(new MemoryWrite("t", "s", "a one") { Metadata = Thread("a") })).Reference;
        await engine.RememberAsync(new MemoryWrite("t", "s", "b one") { Metadata = Thread("b") });
        var entry = (await engine.RememberAsync(new MemoryWrite("t", "s", "a two") { Metadata = Thread("a") })).Reference;

        // a refresh that keeps the stored bag stays in thread a, whatever this write's own metadata says
        await engine.RememberAsync(new MemoryWrite("t", "s", "a two") { Metadata = Thread("b"), KeepStoredMetadata = true });

        var follows = (await store.NeighboursAsync("edge", "t", new GraphNeighbourRequest([Id(entry)], 10)))
            .Where(n => n.Kind == MemoryEdgeKinds.FollowsInThread).Select(n => n.Node.Id).ToList();
        Assert.Equal([Id(inA)], follows);
    }

    [Fact]
    public async Task Two_racing_writes_each_follow_one_entry_on_a_database()
    {
        var store = new SqliteMemoryGraphStore(_db.Factory);
        var engine = new GraphMemoryEngine("edge", store, null, new GraphMemorySeams { Linking = [new SequenceLinkingPolicy()] });
        await engine.RememberAsync(new MemoryWrite("t", "s", "the entry before them"));

        var written = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            Task.Run(() => engine.RememberAsync(new MemoryWrite("t", "s", $"racing {i}")))));

        foreach (var entry in written)
            Assert.Single(await store.NeighboursAsync("edge", "t", new GraphNeighbourRequest([Id(entry.Reference)], 10)),
                n => n.Kind == MemoryEdgeKinds.Follows);
    }

    [Fact]
    public async Task An_empty_lens_name_is_refused_through_every_door()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = new GraphMemoryEngine("edge", store);
        var entry = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"))).Reference;
        var blend = new CompositeMemoryEngine("blend", [engine]);
        var query = new MemoryQuery("t", "s", "alpha") { Lens = "" };

        await Assert.ThrowsAsync<ArgumentException>(async () => await engine.WalkAsync(query).ToListAsync());
        await Assert.ThrowsAsync<ArgumentException>(() => blend.RecallAsync(query));
        await Assert.ThrowsAsync<ArgumentException>(() => blend.ExpandAsync(new MemoryExpansion(entry) { Lens = "" }));
        await Assert.ThrowsAsync<ArgumentException>(() => engine.ViewOf("t").RecallAsync(new MemoryViewQuery("alpha") { Lens = "" }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            new EngineBackedPromptComposer(engine, new MemoryCompositionOptions(), "").ComposeAsync("base", "t", "s", "alpha"));
    }

    [Fact]
    public async Task Wander_walks_an_untyped_edge_written_before_kinds_were_named()
    {
        var store = new SqliteMemoryGraphStore(_db.Factory);
        var engine = new GraphMemoryEngine("edge", store, new GraphMemoryOptions { Hops = 1 }, new GraphMemorySeams { Linking = [] });
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"))).Reference;
        var b = (await engine.RememberAsync(new MemoryWrite("t", "s", "beta"))).Reference;
        // as an older release wrote it: no kind, straight into the store, and no metadata on either entry
        await store.LinkAsync("edge", Id(a), Id(b), null, 1, false);

        var expanded = await engine.ExpandAsync(new MemoryExpansion(a) { Lens = MemoryLenses.Wander, Chosen = false });

        Assert.Equal(new MemoryReach(1, a, a, MemoryEdgeKinds.Untyped, 1), expanded.Items.Single(i => i.Reference == b).Reach);
    }
}
