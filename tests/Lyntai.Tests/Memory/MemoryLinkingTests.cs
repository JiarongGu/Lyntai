using Lyntai.Memory;
using Lyntai.Memory.Annotation;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Linking;
using Lyntai.Memory.Salience;
using Lyntai.Storage.InMemory;
using Lyntai.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace Lyntai.Tests.Memory;

/// <summary>Which edges a write makes is a set of linking policies, composed by union: each owns its edge kinds, the engine
/// writes their links in one batch, and a repeated write restamps its edges rather than thickening them. The engine keeps
/// the vector probe, the index, novelty and subject recording whatever the set holds.</summary>
public class MemoryLinkingTests
{
    private sealed class OneSubject : IMemoryAnnotationPolicy
    {
        public Task<MemoryAnnotation> AnnotateAsync(MemoryAnnotationRequest request, CancellationToken ct = default) =>
            Task.FromResult(new MemoryAnnotation(["subscription"]));
    }

    private static readonly IMemoryLinkingPolicy[] Both =
        [new SimilarityLinkingPolicy(new SimilarityLinkingOptions { MinSimilarity = 0.1 }), new SubjectLinkingPolicy()];

    private static GraphMemoryEngine Engine(InMemoryMemoryGraphStore store, IEnumerable<IMemoryLinkingPolicy>? linking,
        IEnumerable<IMemorySaliencePolicy>? salience = null) =>
        new("g", store, new GraphMemoryOptions(), new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Providers = [new FakeVectorProvider()],
            Vectors = new InMemoryVectorStore(),
            Annotation = new OneSubject(),
            Linking = linking,
            SaliencePolicies = salience,
        });

    private static long Id(MemoryRef reference) => long.Parse(reference.Id, System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<IReadOnlyList<GraphNeighbour>> EdgesFromAsync(InMemoryMemoryGraphStore store, MemoryRef from) =>
        await store.NeighboursAsync("g", "t", new GraphNeighbourRequest([Id(from)], 50));

    private static Task<MemoryWriteResult> WriteAsync(GraphMemoryEngine engine, string text) =>
        engine.RememberAsync(new MemoryWrite("t", "s", text));

    [Fact]
    public async Task Repeating_a_write_three_times_leaves_resembles_and_shares_subject_at_weight_one()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store, Both);
        var first = (await WriteAsync(engine, "cancel your subscription option one")).Reference;

        MemoryRef again = default!;
        for (var i = 0; i < 3; i++) again = (await WriteAsync(engine, "cancel your subscription from settings")).Reference;

        var edges = (await EdgesFromAsync(store, again)).Where(e => e.Node.Id == Id(first)).ToList();
        Assert.Equal([MemoryEdgeKinds.Resembles, MemoryEdgeKinds.SharesSubject], edges.Select(e => e.Kind).Order(StringComparer.Ordinal));
        Assert.All(edges, e => Assert.Equal(1, e.EdgeWeight));
    }

    [Fact]
    public async Task A_replaced_policy_is_the_only_writer_of_its_kinds()
    {
        var store = new InMemoryMemoryGraphStore();
        var anchor = new AnchorPolicy(MemoryEdgeKinds.Resembles);
        var engine = Engine(store, [anchor, new SubjectLinkingPolicy()]);
        anchor.To = Id((await WriteAsync(engine, "an anchor nothing resembles")).Reference);
        await WriteAsync(engine, "cancel your subscription option one");

        var last = (await WriteAsync(engine, "cancel your subscription from settings")).Reference;

        var resembles = (await EdgesFromAsync(store, last)).Where(e => e.Kind == MemoryEdgeKinds.Resembles).ToList();
        Assert.Equal(anchor.To, Assert.Single(resembles).Node.Id);
        Assert.Equal(7, resembles[0].EdgeWeight);
    }

    [Fact]
    public async Task Removing_the_similarity_policy_still_indexes_and_reports_novelty()
    {
        var store = new InMemoryMemoryGraphStore();
        var salience = new RecordingSalience();
        var engine = Engine(store, [new SubjectLinkingPolicy()], [salience]);
        await WriteAsync(engine, "cancel your subscription option one");

        var result = await WriteAsync(engine, "cancel your subscription from settings");

        Assert.True(result.Ran.HasFlag(MemorySources.Similarity), "the vector must still be indexed");
        Assert.True(salience.Last.ComparableCount > 0 && salience.Last.SimilarCount > 0, "novelty and the similar count must still be reported");
        Assert.DoesNotContain(await EdgesFromAsync(store, result.Reference), e => e.Kind == MemoryEdgeKinds.Resembles);
    }

    [Fact]
    public void Two_policies_claiming_one_kind_throw_at_build()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            Engine(new InMemoryMemoryGraphStore(), [new SimilarityLinkingPolicy(), new AnchorPolicy(MemoryEdgeKinds.Resembles)]));

        Assert.Contains(MemoryEdgeKinds.Resembles, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_kind_a_linking_policy_owns_is_refused_to_an_app_link()
    {
        // re-linking rewrites a policy's kinds, so an app's link on one would be deleted by it
        var engine = Engine(new InMemoryMemoryGraphStore(), [new AnchorPolicy("reminds-of")]);
        var a = (await WriteAsync(engine, "alpha")).Reference;
        var b = (await WriteAsync(engine, "beta")).Reference;

        await Assert.ThrowsAsync<ArgumentException>(() => engine.LinkAsync(a, b, "reminds-of"));
        await Assert.ThrowsAsync<ArgumentException>(() => engine.RememberAsync(new MemoryWrite("t", "s", "gamma")
        {
            Links = [new MemoryDeclaredLink(a, "reminds-of")],
        }));
    }

    [Theory]
    [InlineData("")]
    [InlineData(MemoryEdgeKinds.RecalledWith)]
    [InlineData(MemoryEdgeKinds.Disputes)]
    [InlineData(MemoryEdgeKinds.Amends)]
    public void A_policy_may_not_claim_a_kind_written_another_way(string kind)
    {
        Assert.Throws<ArgumentException>(() => Engine(new InMemoryMemoryGraphStore(), [new AnchorPolicy(kind)]));
    }

    [Fact]
    public async Task A_supersession_links_like_a_write()
    {
        var store = new InMemoryMemoryGraphStore();
        var recording = new AnchorPolicy("reminds-of");
        var engine = Engine(store, [recording]);
        var old = (await WriteAsync(engine, "the office is on floor two")).Reference;
        var revision = (await engine.ExpandAsync(old, 0)).Items[0].Revision!;

        await engine.SupersedeAsync(new MemorySupersession(new MemoryWrite("t", "s", "the office is on floor five"),
            [new MemorySupersededEntry(old, revision)], "moved"));

        Assert.Equal(2, recording.Asked.Count);
        Assert.Equal("the office is on floor five", recording.Asked[1].Write.Content);
        Assert.NotEqual(Id(old), recording.Asked[1].Id);
    }

    [Fact]
    public async Task An_empty_linking_choice_writes_no_edge()
    {
        var store = new InMemoryMemoryGraphStore();
        var engine = Engine(store, []);
        await WriteAsync(engine, "cancel your subscription option one");

        var result = await WriteAsync(engine, "cancel your subscription from settings");

        Assert.Empty(await EdgesFromAsync(store, result.Reference));
        Assert.True(result.Ran.HasFlag(MemorySources.Similarity));
        Assert.True(result.Ran.HasFlag(MemorySources.Annotation), "subjects are still recorded");
    }

    [Fact]
    public async Task A_write_links_in_one_batch_however_many_policies_link()
    {
        var store = new LinkCountingGraphStore();
        var engine = new GraphMemoryEngine("g", store, new GraphMemoryOptions(), new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()],
            Providers = [new FakeVectorProvider()],
            Vectors = new InMemoryVectorStore(),
            Annotation = new OneSubject(),
            Linking = Both,
        });
        for (var i = 0; i < 3; i++) await engine.RememberAsync(new MemoryWrite("t", "s", $"cancel your subscription option {i}"));
        var before = store.BatchedLinks;

        await engine.RememberAsync(new MemoryWrite("t", "s", "cancel your subscription from settings"));

        Assert.Equal(before + 1, store.BatchedLinks);
    }

    [Fact]
    public async Task UseGraph_chooses_its_linking_from_the_container()
    {
        var services = new ServiceCollection();
        services.AddLyntai(cfg => cfg
            .UseInMemoryStorage()
            .AddMemoryEngine("bare", e => e.UseGraph(linking: _ => []))
            .AddMemoryEngine("linked", e => e.UseGraph()));
        await using var sp = services.BuildServiceProvider();
        var factory = sp.GetRequiredService<IMemoryEngineFactory>();

        Assert.Equal([typeof(SimilarityLinkingPolicy), typeof(SubjectLinkingPolicy), typeof(SequenceLinkingPolicy),
            typeof(ThreadLinkingPolicy)],
            sp.GetServices<IMemoryLinkingPolicy>().Select(p => p.GetType()));
        Assert.NotNull(factory.Get("bare"));
        Assert.NotNull(factory.Get("linked"));
    }

    // a re-remember of an older entry is not among a subject's newest ids, so the one extra fetched for it must not become a link
    [Fact]
    public async Task Subject_linking_links_Links_others_when_the_written_entry_is_not_among_the_newest()
    {
        var reader = new SubjectReader([5, 4, 3, 2, 1]);
        var context = new MemoryLinkingContext("g", 1, new MemoryWrite("t", "s", "the oldest fact"), [], ["subscription"], reader);

        var links = await new SubjectLinkingPolicy(new SubjectLinkingOptions { Links = 2 }).LinksAsync(context, CancellationToken.None);

        Assert.Equal([5L, 4L], links.Select(l => l.To));
    }

    /// <summary>Answers every subject with the same ids, newest first, cut to the limit asked for.</summary>
    private sealed class SubjectReader(long[] newestFirst) : IMemoryLinkingReader
    {
        public Task<IReadOnlyList<long>> BySubjectAsync(string subject, int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<long>>([.. newestFirst.Take(limit)]);

        public Task<GraphNode?> PrecedingAsync(GraphPrecedingRequest request, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<GraphNeighbour>> NeighboursAsync(GraphNeighbourRequest request, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<VectorMatch>?> NearestAsync(long id, int k, CancellationToken ct) => throw new NotSupportedException();
    }

    /// <summary>Links every write to one entry with weight 7, under a kind of its choosing, and keeps what it was asked.</summary>
    private sealed class AnchorPolicy(string kind) : IMemoryLinkingPolicy
    {
        public long To { get; set; }
        public List<MemoryLinkingContext> Asked { get; } = [];
        public IReadOnlyCollection<string> EdgeKinds { get; } = [kind];

        public ValueTask<IReadOnlyList<MemoryLink>> LinksAsync(MemoryLinkingContext context, CancellationToken ct)
        {
            Asked.Add(context);
            return ValueTask.FromResult<IReadOnlyList<MemoryLink>>(
                To == 0 ? [] : [new MemoryLink(To, kind) { Weight = 7 }]);
        }
    }

    private sealed class RecordingSalience : IMemorySaliencePolicy
    {
        public SalienceContext Last { get; private set; }
        public MemorySalienceProvenance Provenance => (MemorySalienceProvenance)0x0100_0000;

        public MemorySignals Signals(MemoryWrite write, in SalienceContext context)
        {
            Last = context;
            return MemorySignals.Empty;
        }
    }
}
