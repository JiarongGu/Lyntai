using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Forgetting;
using Lyntai.Memory.Interference;
using Lyntai.Memory.Ranking;
using Lyntai.Memory.Verification;
using Lyntai.Storage.Sqlite;
using Lyntai.Tests.Storage;

namespace Lyntai.Tests.Memory;

/// <summary>The one fixture <see cref="MemoryVerificationOrderingTests"/> and <see cref="MemoryVerdictFusionTests"/>
/// share: four entries one query matches, and a judge that endorses by headline.
/// <para><b>Each arm runs on its OWN database.</b> A recall reinforces what it returns and links what it
/// returns together, so running a baseline and then an arm against one store compares a cold graph with one
/// the baseline warmed.</para></summary>
internal static class VerdictOrderingFixture
{
    private const string Query = "deployment note";

    private static readonly string[] Facts =
    [
        "deployment note one covers response caching",
        "deployment note two covers index rebuilds",
        "deployment note three covers schema migrations",
        "deployment note four covers rollback drills",
    ];

    /// <summary>Endorses whichever candidates carry one of <paramref name="headlines"/> — keyed on the text rather
    /// than on an id, so a fixture states WHICH entry it is endorsing instead of a store-assigned number.
    /// </summary>
    internal sealed class Endorses(params string[] headlines) : IMemoryVerificationPolicy
    {
        public Task<MemoryVerification> VerifyAsync(MemoryVerificationRequest request,
            CancellationToken ct = default)
        {
            var hits = request.Candidates
                .Where(c => headlines.Contains(c.Headline, StringComparer.Ordinal))
                .Select(c => c.Id)
                .ToList();
            return Task.FromResult(hits.Count == 0
                ? MemoryVerification.NothingRelevant
                : new MemoryVerification(hits));
        }
    }

    internal static async Task<IReadOnlyList<string>> RecallAsync(
        TempDb db, IMemoryVerificationPolicy? verifier, int limit, GraphMemoryOptions? options = null) =>
        [.. (await RecallWholeAsync(db, verifier, limit, options)).Items.Select(i => i.Headline ?? string.Empty)];

    /// <summary>The same recall, returned whole, for what it says beside its items; <paramref name="exact"/> adds one authoritative
    /// fact, written last, and <paramref name="explain"/> asks for the candidates.</summary>
    internal static async Task<MemoryRecall> RecallWholeAsync(
        TempDb db, IMemoryVerificationPolicy? verifier, int limit, GraphMemoryOptions? options = null, string? exact = null,
        bool explain = false)
    {
        var engine = new GraphMemoryEngine("verify", new SqliteMemoryGraphStore(db.Factory), options: options, seams: new GraphMemorySeams
            {
                AgePolicies = [new PerWriteAgePolicy()],
                Retrievability = new DsrRetrievability(),
                Ranking = new ReciprocalRankFusionPolicy(),
                Verification = verifier,
            });

        foreach (var fact in Facts) await engine.RememberAsync(new MemoryWrite("t", "s", fact));
        if (exact is not null) await engine.RememberAsync(new MemoryWrite("t", "s", exact, Grade: MemoryGrade.Authoritative));

        return await engine.RecallAsync(new MemoryQuery("t", "s", Query, Limit: limit) { Explain = explain });
    }

    /// <summary>The baseline order, on a store no other arm has touched.</summary>
    internal static async Task<IReadOnlyList<string>> BaselineAsync()
    {
        using var db = new TempDb();
        return await RecallAsync(db, verifier: null, limit: 10);
    }
}

/// <summary>
/// <b>What a verdict does to the RESULT when <c>VerificationFilters</c> is false</b> — which is the default,
/// and the setting that option's own docs recommend.
///
/// <para>A benchmarked judge that changes nothing invites reading the code as saying a verdict cannot reach
/// the ranking at all. That reading is reachable from the source and wrong, which is why these are FACTS
/// rather than a paragraph: a verdict promotes every endorsed
/// candidate to the front of the ordinary set BEFORE the caller's limit is applied, so it can move a result
/// and can rescue one that never fitted on the page. What <c>VerificationFilters</c> adds on top is
/// REMOVAL.</para>
/// </summary>
public class MemoryVerificationOrderingTests
{
    private static Task<IReadOnlyList<string>> RecallAsync(TempDb db, IMemoryVerificationPolicy? verifier,
        int limit) => VerdictOrderingFixture.RecallAsync(db, verifier, limit);

    private static Task<IReadOnlyList<string>> BaselineAsync() => VerdictOrderingFixture.BaselineAsync();

    private static VerdictOrderingFixture.Endorses Endorses(string headline) => new(headline);

    /// <summary><b>A verdict moves a result with filtering OFF.</b> Endorsing the third-ranked entry alone
    /// brings it to the front of the same page — no option was set, and nothing was removed.</summary>
    [Fact]
    public async Task An_endorsed_candidate_leads_the_page_with_filtering_off()
    {
        var baseline = await BaselineAsync();
        Assert.Equal(4, baseline.Count);

        using var db = new TempDb();
        var judged = await RecallAsync(db, Endorses(baseline[2]), limit: 10);

        Assert.Equal(baseline[2], judged[0]);
        Assert.Equal(baseline.Count, judged.Count);                       // promoted, never filtered
        Assert.Equal([baseline[0], baseline[1], baseline[3]], judged.Skip(1));  // the rest keep their order
    }

    /// <summary><b>…and it can rescue one that never fitted on the page.</b> The promotion happens before the
    /// caller's limit is applied and the judge is shown <c>VerificationDepth</c> candidates, so the
    /// LAST-ranked entry reaches a page of two. This is the effect the option is worth having for, and it is
    /// invisible to a benchmark that only compares the entries already returned.</summary>
    [Fact]
    public async Task An_endorsed_candidate_below_the_limit_is_rescued_onto_the_page()
    {
        var baseline = await BaselineAsync();

        using var db = new TempDb();
        var judged = await RecallAsync(db, Endorses(baseline[3]), limit: 2);

        Assert.Equal(2, judged.Count);
        Assert.Equal(baseline[3], judged[0]);
    }

    /// <summary><b>A benchmark's null result, reproduced deterministically.</b> A judge that endorses what
    /// already leads changes nothing at all — which is what a good judge does on a corpus the lexical ranker
    /// already answers, and is NOT evidence that a verdict cannot move a result. Without this fact the two
    /// above read as "verification always reorders", which would be another wrong reading.</summary>
    [Fact]
    public async Task A_judge_that_endorses_what_already_leads_returns_an_identical_page()
    {
        var baseline = await BaselineAsync();

        using var db = new TempDb();
        var judged = await RecallAsync(db, Endorses(baseline[0]), limit: 10);

        Assert.Equal(baseline, judged);
    }

    /// <summary><b>A judge that rejects every candidate says so, even when it left nothing to return.</b> With
    /// filtering ON the page is emptied, and `Answered` is the only thing that tells that from a recall no judge
    /// looked at.</summary>
    [Fact]
    public async Task A_filtering_judge_that_rejects_everything_answers_false_with_no_items()
    {
        using var db = new TempDb();
        var engine = new GraphMemoryEngine("verify", new SqliteMemoryGraphStore(db.Factory),
            options: new GraphMemoryOptions { VerificationFilters = true }, seams: new GraphMemorySeams
            {
                AgePolicies = [new PerWriteAgePolicy()],
                Retrievability = new DsrRetrievability(),
                Ranking = new ReciprocalRankFusionPolicy(),
                Verification = new VerdictOrderingFixture.Endorses("no entry carries this headline"),
            });
        await engine.RememberAsync(new MemoryWrite("t", "s", "deployment note one covers response caching"));

        var recall = await engine.RecallAsync(new MemoryQuery("t", "s", "deployment note", Limit: 10));

        Assert.Empty(recall.Items);
        Assert.False(recall.Answered);
    }
}
