using Lyntai.Memory;
using Lyntai.Memory.Annotation;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Storage.InMemory;
using Lyntai.Tests.Fakes;

namespace Lyntai.Tests.Memory;

/// <summary>The kinds the engine writes read as verbs from source to target, the grammar <c>disputes</c> and
/// <c>amends</c> already had, and an app link may not take one of them.</summary>
public class MemoryEdgeKindTests
{
    private sealed class Answers(params string[] subjects) : IMemoryAnnotationPolicy
    {
        public Task<MemoryAnnotation> AnnotateAsync(MemoryAnnotationRequest request, CancellationToken ct = default) =>
            Task.FromResult(new MemoryAnnotation(subjects));
    }

    private static (GraphMemoryEngine Engine, InMemoryMemoryGraphStore Store) Build(GraphMemoryOptions? options = null,
        IMemoryAnnotationPolicy? annotator = null, bool vectors = false, double? linkFloor = null)
    {
        var store = new InMemoryMemoryGraphStore();
        return (new GraphMemoryEngine("kinds", store, options, seams: new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Annotation = annotator,
            Providers = vectors ? [new FakeVectorProvider()] : null,
            Vectors = vectors ? new InMemoryVectorStore() : null,
            Linking = TestLinking.SimilarAbove(linkFloor) ?? TestLinking.WithoutSequence,
        }), store);
    }

    private static async Task<string[]> KindsFromAsync(InMemoryMemoryGraphStore store, MemoryRef from) =>
        [.. (await store.NeighboursAsync("kinds", "t", [long.Parse(from.Id, System.Globalization.CultureInfo.InvariantCulture)], 10))
            .Select(n => n.Kind).Distinct().Order(StringComparer.Ordinal)];

    [Fact]
    public async Task A_recall_links_what_it_returned_together_as_recalled_with()
    {
        var (engine, store) = Build();
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "the deploy key rotates monthly"))).Reference;
        await engine.RememberAsync(new MemoryWrite("t", "s", "the deploy key lives in the vault"));

        await engine.RecallAsync(new MemoryQuery("t", "s", "deploy key"));

        Assert.Equal([MemoryEdgeKinds.RecalledWith], await KindsFromAsync(store, a));
    }

    [Fact]
    public async Task A_similarity_edge_is_written_as_resembles()
    {
        var (engine, store) = Build(vectors: true, linkFloor: 0.1);
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "you can cancel your subscription anytime"))).Reference;
        await engine.RememberAsync(new MemoryWrite("t", "s", "cancel your subscription from settings"));

        Assert.Equal([MemoryEdgeKinds.Resembles], await KindsFromAsync(store, a));
    }

    [Fact]
    public async Task A_subject_edge_is_written_as_shares_subject()
    {
        var (engine, store) = Build(annotator: new Answers("spouse"));
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "my spouse is Alice"))).Reference;
        await engine.RememberAsync(new MemoryWrite("t", "s", "she works at a hospital"));

        Assert.Equal([MemoryEdgeKinds.SharesSubject], await KindsFromAsync(store, a));
    }

    public static TheoryData<string> Reserved() =>
    [
        MemoryEdgeKinds.Resembles, MemoryEdgeKinds.SharesSubject, MemoryEdgeKinds.Precedes, MemoryEdgeKinds.Follows,
        MemoryEdgeKinds.PrecedesInThread, MemoryEdgeKinds.FollowsInThread, MemoryEdgeKinds.RecalledWith,
        MemoryEdgeKinds.Disputes, MemoryEdgeKinds.Amends,
    ];

    [Theory]
    [MemberData(nameof(Reserved))]
    public async Task Linking_with_a_reserved_kind_throws(string kind)
    {
        var (engine, _) = Build();
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"))).Reference;
        var b = (await engine.RememberAsync(new MemoryWrite("t", "s", "beta"))).Reference;

        var thrown = await Assert.ThrowsAsync<ArgumentException>(() => engine.LinkAsync(a, b, kind));
        Assert.Contains(kind, thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_untyped_or_own_kind_link_is_written()
    {
        var (engine, store) = Build();
        var a = (await engine.RememberAsync(new MemoryWrite("t", "s", "alpha"))).Reference;
        var b = (await engine.RememberAsync(new MemoryWrite("t", "s", "beta"))).Reference;

        await engine.LinkAsync(a, b);
        await engine.LinkAsync(a, b, "reminds-of");

        Assert.Equal([MemoryEdgeKinds.Untyped, "reminds-of"], await KindsFromAsync(store, a));
    }
}
