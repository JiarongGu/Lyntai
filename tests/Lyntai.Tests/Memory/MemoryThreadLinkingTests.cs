using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Linking;
using Lyntai.Storage.InMemory;
using Lyntai.Storage.Sqlite;
using Lyntai.Tests.Storage;

namespace Lyntai.Tests.Memory;

/// <summary>With a metadata key named, a write is linked to the entry written just before it carrying the same value under
/// that key, in the same task: a thread runs through interleaved writes. With no key, or on an entry without it, nothing is
/// linked. The store read it rests on is pinned on every backend by the graph store contract.</summary>
public sealed class MemoryThreadLinkingTests : IDisposable
{
    private readonly List<IDisposable> _owned = [];

    public void Dispose()
    {
        foreach (var owned in _owned) owned.Dispose();
    }

    private IMemoryGraphStore Store(string backend)
    {
        if (backend == "memory") return new InMemoryMemoryGraphStore();
        var db = new TempDb();
        _owned.Add(db);
        return new SqliteMemoryGraphStore(db.Factory);
    }

    private static GraphMemoryEngine Engine(IMemoryGraphStore store, ThreadLinkingOptions? options) =>
        new("thread", store, null, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Linking = [new ThreadLinkingPolicy(options)],
        });

    private static async Task<MemoryRef> WriteAsync(GraphMemoryEngine engine, string text, string? thread) =>
        (await engine.RememberAsync(new MemoryWrite("t", "s", text)
        {
            Metadata = thread is null ? null : new Dictionary<string, string> { ["thread"] = thread },
        })).Reference;

    private static long Id(MemoryRef reference) => long.Parse(reference.Id, System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<List<(string Kind, long To)>> EdgesAsync(IMemoryGraphStore store, MemoryRef from) =>
        [.. (await store.NeighboursAsync("thread", "t", new GraphNeighbourRequest([Id(from)], 50)))
            .Select(e => (e.Kind, e.Node.Id)).OrderBy(e => e.Kind, StringComparer.Ordinal)];

    [Theory]
    [InlineData("memory")]
    [InlineData("sqlite")]
    public async Task Each_thread_reaches_its_own_predecessor(string backend)
    {
        var store = Store(backend);
        var engine = Engine(store, new ThreadLinkingOptions { Key = "thread" });
        var a1 = await WriteAsync(engine, "a one", "a");
        var b1 = await WriteAsync(engine, "b one", "b");
        var a2 = await WriteAsync(engine, "a two", "a");
        var b2 = await WriteAsync(engine, "b two", "b");
        var a3 = await WriteAsync(engine, "a three", "a");

        Assert.Equal([(MemoryEdgeKinds.FollowsInThread, Id(a2))], await EdgesAsync(store, a3));
        Assert.Equal([(MemoryEdgeKinds.FollowsInThread, Id(a1)), (MemoryEdgeKinds.PrecedesInThread, Id(a3))], await EdgesAsync(store, a2));
        Assert.Equal([(MemoryEdgeKinds.FollowsInThread, Id(b1))], await EdgesAsync(store, b2));
    }

    [Theory]
    [InlineData("memory")]
    [InlineData("sqlite")]
    public async Task Without_a_key_the_thread_policy_writes_nothing(string backend)
    {
        var store = Store(backend);
        var engine = Engine(store, null);
        await WriteAsync(engine, "a one", "a");

        var second = await WriteAsync(engine, "a two", "a");

        Assert.Empty(await EdgesAsync(store, second));
    }

    [Theory]
    [InlineData("memory")]
    [InlineData("sqlite")]
    public async Task An_entry_without_the_key_joins_no_thread(string backend)
    {
        var store = Store(backend);
        var engine = Engine(store, new ThreadLinkingOptions { Key = "thread" });
        var a1 = await WriteAsync(engine, "a one", "a");
        var loose = await WriteAsync(engine, "no thread at all", null);
        var a2 = await WriteAsync(engine, "a two", "a");

        Assert.Empty(await EdgesAsync(store, loose));
        Assert.Equal([(MemoryEdgeKinds.FollowsInThread, Id(a1))], await EdgesAsync(store, a2));
    }
}
