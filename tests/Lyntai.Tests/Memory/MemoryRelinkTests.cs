using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Linking;
using Lyntai.Storage.InMemory;
using Lyntai.Tests.Fakes;

namespace Lyntai.Tests.Memory;

/// <summary>Re-linking rewrites the edges a configuration's linking policies own, so a store matches the configuration it now
/// reads with: it removes those kinds and runs their policies over every entry again, from stored vectors, never touching an
/// entry, an app's link or a write's declared one.</summary>
public class MemoryRelinkTests
{
    private const string Name = "relink";

    private static GraphMemoryEngine Engine(InMemoryMemoryGraphStore store, IVectorStore? vectors,
        IEnumerable<IMemoryLinkingPolicy>? linking) =>
        new(Name, store, null, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Providers = vectors is null ? null : [new FakeVectorProvider()],
            Vectors = vectors,
            Linking = linking,
        });

    private static IMemoryLinkingPolicy Similar(double floor) =>
        new SimilarityLinkingPolicy(new SimilarityLinkingOptions { MinSimilarity = floor });

    private static long Id(MemoryRef reference) => long.Parse(reference.Id, System.Globalization.CultureInfo.InvariantCulture);

    // one entry at a time: a neighbour read leaves out what is already in its frontier
    private static async Task<List<(long From, string Kind, long To, double Weight)>> EdgesAsync(InMemoryMemoryGraphStore store,
        IEnumerable<MemoryRef> entries)
    {
        var edges = new List<(long From, string Kind, long To, double Weight)>();
        foreach (var entry in entries)
            edges.AddRange((await store.NeighboursAsync(Name, "t", new GraphNeighbourRequest([Id(entry)], 50)))
                .Select(e => (e.From, e.Kind, e.Node.Id, e.EdgeWeight)));
        return [.. edges.OrderBy(e => e.From).ThenBy(e => e.Kind, StringComparer.Ordinal).ThenBy(e => e.To)];
    }

    private static async Task<List<MemoryRef>> WriteAsync(GraphMemoryEngine engine, params string[] texts)
    {
        var refs = new List<MemoryRef>();
        foreach (var text in texts) refs.Add((await engine.RememberAsync(new MemoryWrite("t", "s", text))).Reference);
        return refs;
    }

    [Fact]
    public async Task Relinking_resembles_after_a_new_floor_rewrites_only_those_edges()
    {
        var store = new InMemoryMemoryGraphStore();
        var vectors = new InMemoryVectorStore();
        var refs = await WriteAsync(Engine(store, vectors, [Similar(0.1), new SequenceLinkingPolicy()]),
            "cancel your subscription anytime", "cancel your subscription from settings", "cancel the subscription today");
        var before = await EdgesAsync(store, refs);
        Assert.Contains(before, e => e.Kind == MemoryEdgeKinds.Resembles);

        var strict = Engine(store, vectors, [Similar(0.999), new SequenceLinkingPolicy()]);
        var written = await strict.RelinkAsync("t", null, [MemoryEdgeKinds.Resembles]);

        var after = await EdgesAsync(store, refs);
        Assert.Equal(0, written);
        Assert.DoesNotContain(after, e => e.Kind == MemoryEdgeKinds.Resembles);
        Assert.Equal(before.Where(e => e.Kind != MemoryEdgeKinds.Resembles), after);

        // and back: a looser floor rewrites them from the stored vectors, with no embed
        var loose = Engine(store, vectors, [Similar(0.1), new SequenceLinkingPolicy()]);
        Assert.True(await loose.RelinkAsync("t", null, [MemoryEdgeKinds.Resembles]) > 0);
        Assert.Equal(before, await EdgesAsync(store, refs));
    }

    [Fact]
    public async Task Relinking_adds_sequence_edges_to_entries_written_before_the_policy()
    {
        var store = new InMemoryMemoryGraphStore();
        var refs = await WriteAsync(Engine(store, null, []), "harbour fog", "ledger audit", "orchard frost");
        Assert.Empty(await EdgesAsync(store, refs));

        var written = await Engine(store, null, null).RelinkAsync("t", null, null);

        Assert.Equal(4, written);
        Assert.Equal(
        [
            (Id(refs[0]), MemoryEdgeKinds.Precedes, Id(refs[1]), 1.0),
            (Id(refs[1]), MemoryEdgeKinds.Follows, Id(refs[0]), 1.0),
            (Id(refs[1]), MemoryEdgeKinds.Precedes, Id(refs[2]), 1.0),
            (Id(refs[2]), MemoryEdgeKinds.Follows, Id(refs[1]), 1.0),
        ], await EdgesAsync(store, refs));
    }

    [Fact]
    public async Task Relinking_leaves_declared_links_and_entries_untouched()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store, null, null);
        var refs = await WriteAsync(engine, "harbour fog", "ledger audit");
        var declared = (await engine.RememberAsync(new MemoryWrite("t", "s", "orchard frost")
        {
            Links = [new MemoryDeclaredLink(refs[0], "reminds-of")],
        })).Reference;
        await engine.LinkAsync(refs[1], refs[0], "cites", weight: 3);
        refs.Add(declared);
        var nodes = await Task.WhenAll(refs.Select(r => store.GetAsync(Name, Id(r))));
        var before = await EdgesAsync(store, refs);

        await engine.RelinkAsync("t", null, null);

        var after = await EdgesAsync(store, refs);
        Assert.Contains(after, e => e is { Kind: "reminds-of", Weight: 1 });
        Assert.Contains(after, e => e is { Kind: "cites", Weight: 3 });
        Assert.Equal(before, after);
        var again = await Task.WhenAll(refs.Select(r => store.GetAsync(Name, Id(r))));
        Assert.Equal(nodes.Select(n => (n!.Content, n.RecallCount, n.Stability, n.Age)),
            again.Select(n => (n!.Content, n.RecallCount, n.Stability, n.Age)));
    }

    [Fact]
    public async Task A_scoped_relink_of_write_order_kinds_is_refused()
    {
        // a thread, and an unscoped write's predecessor, cross scopes: half a pair would be removed and never rewritten
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store, null, null);
        await WriteAsync(engine, "harbour fog", "ledger audit");

        await Assert.ThrowsAsync<ArgumentException>(() => engine.RelinkAsync("t", "s", [MemoryEdgeKinds.Precedes]));
        await Assert.ThrowsAsync<ArgumentException>(() => engine.RelinkAsync("t", "s", null));
        Assert.Equal(0, await engine.RelinkAsync("t", "s", [MemoryEdgeKinds.Resembles]));
    }

    [Fact]
    public async Task Relinking_without_readable_vectors_refuses_the_similarity_kind()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store, new WriteOnlyVectors(), null);
        await WriteAsync(engine, "cancel your subscription anytime", "cancel your subscription from settings");

        await Assert.ThrowsAsync<NotSupportedException>(() => engine.RelinkAsync("t", null, [MemoryEdgeKinds.Resembles]));
        Assert.Equal(2, await engine.RelinkAsync("t", null, [MemoryEdgeKinds.Precedes, MemoryEdgeKinds.Follows]));
        await Assert.ThrowsAsync<ArgumentException>(() => engine.RelinkAsync("t", null, ["reminds-of"]));
    }

    // Re-linking reads stored vectors and embeds nothing, so an engine with the index and no embedder rebuilds the edges, and refuses
    // the kind where the index cannot hand a vector back — rather than removing every edge and rebuilding none.
    [Fact]
    public async Task Relinking_without_an_embedder_rebuilds_the_similarity_edges_from_the_stored_vectors()
    {
        var store = new InMemoryMemoryGraphStore();
        var vectors = new InMemoryVectorStore();
        var refs = await WriteAsync(Engine(store, vectors, [Similar(0.1)]),
            "cancel your subscription anytime", "cancel your subscription from settings", "cancel the subscription today");
        var before = await EdgesAsync(store, refs);
        Assert.Contains(before, e => e.Kind == MemoryEdgeKinds.Resembles);
        GraphMemoryEngine Unembedded(IVectorStore index) => new(Name, store, null, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()], Vectors = index, Linking = [Similar(0.1)],
        });

        Assert.True(await Unembedded(vectors).RelinkAsync("t", null, [MemoryEdgeKinds.Resembles]) > 0);
        Assert.Equal(before, await EdgesAsync(store, refs));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Unembedded(new WriteOnlyVectors()).RelinkAsync("t", null, [MemoryEdgeKinds.Resembles]));
        Assert.Equal(before, await EdgesAsync(store, refs));
    }

    // The stored vectors are read before any edge is removed, so an index that fails on the read costs the call, never the edges.
    [Fact]
    public async Task A_vector_read_failing_during_a_relink_removes_no_edge()
    {
        var store = new InMemoryMemoryGraphStore();
        var vectors = new InMemoryVectorStore();
        var refs = await WriteAsync(Engine(store, vectors, [Similar(0.1), new SequenceLinkingPolicy()]),
            "cancel your subscription anytime", "cancel your subscription from settings", "cancel the subscription today");
        var before = await EdgesAsync(store, refs);
        var failing = new GraphMemoryEngine(Name, store, null, new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()], Vectors = new FailingReads(vectors),
            Linking = [Similar(0.1), new SequenceLinkingPolicy()],
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.RelinkAsync("t", null, null));

        Assert.Equal(before, await EdgesAsync(store, refs));
    }

    /// <summary>A readable vector store whose read-back fails, as an index that went away mid-pass does.</summary>
    private sealed class FailingReads(InMemoryVectorStore inner) : IReadableVectorStore
    {
        public Task UpsertAsync(string collection, string id, float[] vector, string payload, CancellationToken ct = default) =>
            inner.UpsertAsync(collection, id, vector, payload, ct);
        public Task<IReadOnlyList<VectorMatch>> SearchAsync(string collection, float[] query, int k, CancellationToken ct = default) =>
            inner.SearchAsync(collection, query, k, ct);
        public Task DeleteAsync(string collection, string id, CancellationToken ct = default) => inner.DeleteAsync(collection, id, ct);
        public Task RemoveCollectionAsync(string collection, CancellationToken ct = default) => inner.RemoveCollectionAsync(collection, ct);
        public Task<IReadOnlyList<VectorEntry>> GetAsync(string collection, IReadOnlyCollection<string> ids, CancellationToken ct = default) =>
            throw new InvalidOperationException("the index went away");
    }

    /// <summary>A vector store that indexes and searches but cannot hand a stored vector back.</summary>
    private sealed class WriteOnlyVectors : IVectorStore
    {
        private readonly InMemoryVectorStore _inner = new();
        public Task UpsertAsync(string collection, string id, float[] vector, string payload, CancellationToken ct = default) =>
            _inner.UpsertAsync(collection, id, vector, payload, ct);
        public Task<IReadOnlyList<VectorMatch>> SearchAsync(string collection, float[] query, int k, CancellationToken ct = default) =>
            _inner.SearchAsync(collection, query, k, ct);
        public Task DeleteAsync(string collection, string id, CancellationToken ct = default) => _inner.DeleteAsync(collection, id, ct);
        public Task RemoveCollectionAsync(string collection, CancellationToken ct = default) => _inner.RemoveCollectionAsync(collection, ct);
    }
}
