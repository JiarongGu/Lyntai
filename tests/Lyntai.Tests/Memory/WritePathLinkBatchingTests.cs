using Lyntai.Memory;
using Lyntai.Memory.Annotation;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Tests.Fakes;

namespace Lyntai.Tests.Memory;

/// <summary>A write's links, of every policy together, reach the store as ONE batched call — the same round-trip claim a
/// recall's recalled-together edges make — never one call per edge or per policy.</summary>
public class WritePathLinkBatchingTests
{
    private sealed class OneSubject : IMemoryAnnotationPolicy
    {
        public Task<MemoryAnnotation> AnnotateAsync(MemoryAnnotationRequest request, CancellationToken ct = default) =>
            Task.FromResult(new MemoryAnnotation(["subscription"]));
    }

    [Fact]
    public async Task A_write_links_its_neighbours_in_one_call()
    {
        var store = new LinkCountingGraphStore();
        var engine = new GraphMemoryEngine("g", store, new GraphMemoryOptions(), seams: new GraphMemorySeams
            {
                AgePolicies = [new PerWriteAgePolicy()],
                Providers = [new FakeVectorProvider()],
                Vectors = new InMemoryVectorStore(),
                Annotation = new OneSubject(),
                Linking = TestLinking.SimilarAbove(0.1),
            });
        for (var i = 0; i < 3; i++)
            await engine.RememberAsync(new MemoryWrite("t", "s", $"cancel your subscription option {i}"));
        var before = (store.SingleLinks, store.BatchedLinks, store.EdgesWritten);

        await engine.RememberAsync(new MemoryWrite("t", "s", "cancel your subscription from settings"));

        Assert.Equal(before.SingleLinks, store.SingleLinks);
        Assert.Equal(before.BatchedLinks + 1, store.BatchedLinks);    // the similar and the subject links together
        Assert.True(store.EdgesWritten - before.EdgesWritten >= 2, "both kinds of link must have been written");
    }
}
