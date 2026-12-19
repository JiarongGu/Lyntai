using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Forgetting;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Ranking;
using Lyntai.Storage.Sqlite;
using Lyntai.Tests.Memory.Corpus;
using Lyntai.Tests.Storage;

namespace Lyntai.Tests.Memory;

/// <summary>
/// <b>Objective (1): never lose an authoritative fact — measured end to end.</b>
///
/// <para>Design §5.7.0 orders the memory engine's goals lexicographically, and objective (1) is the only one
/// with NO acceptable failure rate. A corpus without <see cref="CorpusShape.AuthoritativeCount"/> holds zero
/// <see cref="MemoryGrade"/> references, so it measures only objectives (2) and (3): a null result on (1)
/// means "not exercised", never "kept". The store-level contract
/// facts cover ADMISSION — that <c>SeedAsync</c>'s grade carve-out puts an exact fact into the candidate set
/// — and say nothing about whether it survives ranking, the limit, and a corpus-long interference gap.</para>
///
/// <para><b>Why this is a guard rather than a sweep.</b> Objective (1) has no acceptable failure rate, so its
/// target is a constant, not a distribution: any miss is a defect. There is nothing to average and nothing
/// to compare arms on — which is exactly why it belongs in the test suite where a regression fails the build,
/// rather than in a bench command someone remembers to run.</para>
/// </summary>
public class MemoryAuthoritativeSurvivalTests
{
    private const int Seed = 12345;
    private const int QueryLimit = 10;

    private static GraphMemoryEngine NewEngine(TempDb db) =>
        new("authoritative", new SqliteMemoryGraphStore(db.Factory), seams: new GraphMemorySeams
            {
                AgePolicies = [new PerWriteAgePolicy()],
                Retrievability = new DsrRetrievability(),
                Ranking = new ReciprocalRankFusionPolicy(),
            });

    /// <summary><b>Every authoritative fact comes back, in every language, from a query that singles out
    /// none of them.</b>
    /// <para>The facts are written FIRST, so by the time the probe runs they are the oldest material in the
    /// corpus and have sat through every other write — an entry that "never decays" has to be shown not
    /// decaying, and burying it is how. The probe carries only the shared leading token every entry has, so
    /// the authoritative facts compete on exactly the same weak footing as ~260 others: under a limit of 10
    /// nothing but the grade carve-out can return them.</para></summary>
    [Theory]
    [MemberData(nameof(MemoryCorpusTests.Languages), MemberType = typeof(MemoryCorpusTests))]
    public async Task An_authoritative_fact_survives_the_whole_corpus(CorpusLanguage language)
    {
        var corpus = MemoryCorpus.Generate(
            CorpusShape.Default with { AuthoritativeCount = 3, Language = language }, Seed);

        using var db = new TempDb();
        var engine = NewEngine(db);
        var first = corpus.Steps.OfType<CorpusWrite>().First().Write;
        var byRef = new Dictionary<string, string>(StringComparer.Ordinal);
        var probes = new List<(IReadOnlyList<string> Relevant, List<string> Got)>();

        foreach (var step in corpus.Steps)
            switch (step)
            {
                case CorpusWrite w:
                    var memRef = (await engine.RememberAsync(w.Write)).Reference;
                    byRef[memRef.Id] = MemoryCorpusTestAccess.IdOf(w.Write.Content);
                    break;

                case CorpusQuery q:
                    var recall = await engine.RecallAsync(
                        new MemoryQuery(first.TaskKey, first.Scope, q.Text, Limit: QueryLimit));
                    var got = recall.Items
                        .Select(i => byRef.TryGetValue(i.Reference.Id, out var c) ? c : i.Reference.Id)
                        .ToList();
                    if (q.RelevantIds.Count > 0
                        && q.RelevantIds.All(id => id.StartsWith("authoritative", StringComparison.Ordinal)))
                        probes.Add((q.RelevantIds, got));
                    break;
            }

        Assert.NotEmpty(probes);
        foreach (var (relevant, got) in probes)
        {
            var lost = relevant.Except(got, StringComparer.Ordinal).ToList();
            Assert.True(lost.Count == 0,
                $"[{language}] objective (1) BROKEN — authoritative fact(s) {string.Join(", ", lost)} were " +
                $"not returned. This is the one promise with no acceptable failure rate. Returned: " +
                string.Join(", ", got));
        }
    }

    /// <summary><b>The control that stops the fact above passing for the wrong reason.</b> If the probe
    /// returned these entries because it MATCHED them rather than because they were graded, the test would be
    /// an ordinary keyword recall wearing objective (1)'s name. Writing the identical corpus with the grade
    /// removed must lose them.</summary>
    [Fact]
    public async Task The_same_facts_are_lost_without_the_grade()
    {
        var corpus = MemoryCorpus.Generate(CorpusShape.Default with { AuthoritativeCount = 3 }, Seed);

        using var db = new TempDb();
        var engine = NewEngine(db);
        var first = corpus.Steps.OfType<CorpusWrite>().First().Write;
        var byRef = new Dictionary<string, string>(StringComparer.Ordinal);
        List<string>? lastProbe = null;
        IReadOnlyList<string> relevant = [];

        foreach (var step in corpus.Steps)
            switch (step)
            {
                case CorpusWrite w:
                    // the ONE difference from the fact above: the grade is dropped
                    var plain = w.Write with { Grade = MemoryGrade.Inherit };
                    byRef[(await engine.RememberAsync(plain)).Reference.Id] =
                        MemoryCorpusTestAccess.IdOf(plain.Content);
                    break;

                case CorpusQuery q:
                    var recall = await engine.RecallAsync(
                        new MemoryQuery(first.TaskKey, first.Scope, q.Text, Limit: QueryLimit));
                    if (q.RelevantIds.Count > 0
                        && q.RelevantIds.All(id => id.StartsWith("authoritative", StringComparison.Ordinal)))
                    {
                        relevant = q.RelevantIds;
                        lastProbe = [.. recall.Items.Select(i =>
                            byRef.TryGetValue(i.Reference.Id, out var c) ? c : i.Reference.Id)];
                    }
                    break;
            }

        Assert.NotNull(lastProbe);
        Assert.NotEmpty(relevant);
        Assert.DoesNotContain(lastProbe, id => relevant.Contains(id, StringComparer.Ordinal));
    }

    /// <summary><b>An entry promoted, or ended, after the derivable prune read the scope is not removed.</b> That path picks
    /// what to delete from a scan the engine evaluates, so a write landing between the scan and the delete must be seen.</summary>
    [Fact]
    public async Task An_entry_promoted_or_ended_after_the_derivable_prune_read_the_scope_survives_it()
    {
        var store = new ChangingAfterScanStore();
        var engine = new GraphMemoryEngine("e", store, seams: new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()], Clock = () => DateTimeOffset.UtcNow.AddDays(1),
        });
        await engine.RememberAsync(new MemoryWrite("t", "s", "the vault code is 4711"));
        await engine.RememberAsync(new MemoryWrite("t", "s", "the office is on floor 3"));
        await engine.RememberAsync(new MemoryWrite("t", "s", "lunch was soup"));
        store.AfterScan = async inner =>
        {
            var vault = store.Written.Single(w => w.Content.StartsWith("the vault", StringComparison.Ordinal));
            await inner.UpsertAsync(vault with { Grade = MemoryGrade.Authoritative, GradeStated = true });
            var office = (await inner.SeedAsync("e", "t", "s", null, 5)).Single(n => n.Content.StartsWith("the office", StringComparison.Ordinal));
            await ((ITemporalMemoryGraphStore)inner).SupersedeAsync("e", [new GraphSupersession(office.Id, null, DateTimeOffset.UtcNow)]);
        };

        var removed = await engine.PruneAsync("t", "s", minRetrievability: 0, olderThan: TimeSpan.Zero);

        Assert.Equal(1, removed);
        Assert.Equal(["the office is on floor 3", "the vault code is 4711"],
            (await store.SeedAsync("e", "t", "s", null, 10)).Select(n => n.Content).Order(StringComparer.Ordinal));
    }

    /// <summary><b>An entry promoted while a later one is judged is not removed.</b> Each entry is re-read and deleted together, so a
    /// write landing after an entry's own re-read meets either the entry still standing or none at all, never a delete still to come.</summary>
    [Fact]
    public async Task An_entry_promoted_while_a_later_entry_is_judged_survives_the_derivable_prune()
    {
        var store = new ChangingAfterScanStore();
        var engine = new GraphMemoryEngine("e", store, seams: new GraphMemorySeams
        {
            AgePolicies = [new PerWriteAgePolicy()], Clock = () => DateTimeOffset.UtcNow.AddDays(1),
        });
        await engine.RememberAsync(new MemoryWrite("t", "s", "the vault code is 4711"));
        await engine.RememberAsync(new MemoryWrite("t", "s", "lunch was soup"));
        long? first = null;
        store.OnGet = async (inner, id) =>
        {
            if (first is null) { first = id; return; }
            var promoted = store.ById[first.Value];
            await inner.UpsertAsync(promoted with { Grade = MemoryGrade.Authoritative, GradeStated = true });
            store.OnGet = null;
        };

        await engine.PruneAsync("t", "s", minRetrievability: 0, olderThan: TimeSpan.Zero);

        var left = Assert.Single(await store.SeedAsync("e", "t", "s", null, 10));
        Assert.Equal(MemoryGrade.Authoritative, left.Grade);
    }

    /// <summary><b>A write landing between the derivable prune's judgement of an entry and its delete keeps the entry</b>, on a store
    /// that deletes conditionally (<c>docs/DECISIONS.md</c> D410): a touch and an identical re-remember move no revision, yet each
    /// resets what the prune judged.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_write_between_the_derivable_prune_judgement_and_its_delete_keeps_the_entry(bool touch)
    {
        var store = new WriteAfterJudgementStore();
        var engine = new GraphMemoryEngine("e", store, seams: new GraphMemorySeams { AgePolicies = [new PerWriteAgePolicy()] });
        var used = await engine.RememberAsync(new MemoryWrite("t", "s", "the vault code is 4711"));
        await engine.RememberAsync(new MemoryWrite("t", "s", "lunch was soup"));
        await engine.RememberAsync(new MemoryWrite("t", "s", "the office is on floor 3"));
        var target = long.Parse(used.Reference.Id, System.Globalization.CultureInfo.InvariantCulture);
        store.AfterGet = async (inner, id) =>
        {
            if (id != target) return;
            store.AfterGet = null;
            if (touch) await inner.TouchAsync("e", [new GraphTouch(id, 7)]);
            else await inner.UpsertAsync(store.Written[0]);
        };

        await engine.PruneAsync("t", "s", minRetrievability: 1);

        Assert.Contains("the vault code is 4711", (await store.SeedAsync("e", "t", "s", null, 10)).Select(n => n.Content));
        Assert.DoesNotContain("lunch was soup", (await store.SeedAsync("e", "t", "s", null, 10)).Select(n => n.Content));
    }

    /// <summary>A store that deletes conditionally and runs <see cref="AfterGet"/> once an id read has returned: a write landing after
    /// the prune re-read the entry and before it deleted it.</summary>
    private sealed class WriteAfterJudgementStore : DelegatingGraphStore, IConditionalDeleteMemoryGraphStore
    {
        public List<GraphNodeWrite> Written { get; } = [];

        public Func<IMemoryGraphStore, long, Task>? AfterGet { get; set; }

        public override Task<long> UpsertAsync(GraphNodeWrite write, CancellationToken ct = default)
        {
            Written.Add(write);
            return base.UpsertAsync(write, ct);
        }

        public override async Task<GraphNode?> GetAsync(string engine, long id, CancellationToken ct = default)
        {
            var read = await base.GetAsync(engine, id, ct);
            if (AfterGet is { } write) await write(Inner, id);
            return read;
        }

        public Task<IReadOnlyList<long>> DeleteIfUnchangedAsync(string engine, IReadOnlyCollection<GraphNode> judged,
            CancellationToken ct = default) =>
            ((IConditionalDeleteMemoryGraphStore)Inner).DeleteIfUnchangedAsync(engine, judged, ct);
    }

    /// <summary>An in-process store that records each write and runs <see cref="AfterScan"/> once, after the first full-scope read.</summary>
    private sealed class ChangingAfterScanStore : DelegatingGraphStore
    {
        public List<GraphNodeWrite> Written { get; } = [];

        public Func<IMemoryGraphStore, Task>? AfterScan { get; set; }

        public Dictionary<long, GraphNodeWrite> ById { get; } = [];

        /// <summary>Runs before each id read, with the real store and the id.</summary>
        public Func<IMemoryGraphStore, long, Task>? OnGet { get; set; }

        public override async Task<long> UpsertAsync(GraphNodeWrite write, CancellationToken ct = default)
        {
            Written.Add(write);
            var id = await base.UpsertAsync(write, ct);
            ById[id] = write;
            return id;
        }

        public override async Task<GraphNode?> GetAsync(string engine, long id, CancellationToken ct = default)
        {
            if (OnGet is { } change) await change(Inner, id);
            return await base.GetAsync(engine, id, ct);
        }

        public override async Task<IReadOnlyList<GraphNode>> SeedAsync(string engine, string taskKey, string? scope, string? query,
            int limit, CancellationToken ct = default)
        {
            var read = await base.SeedAsync(engine, taskKey, scope, query, limit, ct);
            if (query is null && limit == int.MaxValue && AfterScan is { } change)
            {
                AfterScan = null;
                await change(Inner);
            }
            return read;
        }
    }
}
