using System.Diagnostics;
using System.Text;
using System.Text.Json;

using Lyntai.Inference;
using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Memory.Ranking;
using Lyntai.Memory.Seeding;
using Lyntai.Memory.Verification;
using Lyntai.Storage.Sqlite;

namespace Lyntai.Benchmarks;

/// <summary>
/// <b>LoCoMo, the benchmark this repository publishes no number against.</b> Every recall figure here is
/// measured on a synthetic corpus that calls itself "a comparison instrument, not a claim about your data",
/// so nothing this library reports can be ranked against Mem0, Zep or Letta in EITHER direction.
/// <para><b>What it does and does not buy, stated first.</b> The published LoCoMo scores are produced with a
/// frontier reader model; this runs whatever <c>SweepDoubles.ChatModel</c> resolves locally. An absolute
/// score from here is therefore NOT comparable to a published one, and the run says so in its own output.
/// What IS comparable is the arm difference: every arm answers the same questions with the same reader, so
/// the only thing varying is the memory layer.</para>
/// <para><b>The ablation is the point.</b> <c>vector</c> is the same vector backend and the same k with no graph,
/// no decay, no salience and no ranking policy — so <c>lyntai</c> minus <c>vector</c> is what this library
/// adds over plain similarity search. <c>full</c> puts the whole conversation in the prompt and is the
/// no-memory-needed ceiling. See <c>docs/memory-measurements.md</c> §5.</para>
/// </summary>
internal static class MemoryLocomoBench
{
    internal const string DataVariable = "LYNTAI_LOCOMO_PATH";

    /// <summary>Categories 1–4 are the 1540 questions the literature scores. 5 is LoCoMo's adversarial
    /// class and is excluded by the published protocol, so it is excluded here rather than quietly folded
    /// in — including it would make this number incomparable to the field's own for a second reason.</summary>
    private static readonly int[] ScoredCategories = [1, 2, 3, 4];

    private const int RecallLimit = 20;

    /// <summary>
    /// The multi-shot arm's name and shape. <b>A single top-k is not the mode this engine is built for.</b>
    /// Its entries are a MAP: <c>ExpandAsync</c> walks edges out from what a recall returned, and — in its
    /// own words — "expanding a node reinforces it … digging in one direction is exactly what should make
    /// that direction more retrievable next time". A one-shot benchmark cannot see any of that, so measuring
    /// only one-shot measures a vector index wearing a graph engine's name.
    /// <para><b>The budget and the size-matched control are what keep it honest.</b> Three shots return more
    /// text than one, and more context alone raises a reader's score, so the arm is capped at
    /// <see cref="ShotBudget"/> items and cosine is run at BOTH sizes. Beating <c>vector</c> while feeding
    /// twice its context proves nothing; beating <c>vector-40</c> is the claim.</para>
    /// </summary>
    private const string TwoShot = "lyntai-2shot";
    private const string ThreeShot = "lyntai-3shot";
    // Fused ranking's own three-shot walker (D103) — same walk shape as `ThreeShot`, joined to it in
    // `MultiShotArms` rather than given a parallel doc block, since that walk is what this one inherits.
    private const string FusedThreeShot = "lyntai-fused-3shot";

    /// <summary>The one-shot fused arm, and the REHYDRATED copy of it that isolates truncation.
    /// <para><c>lyntai-fused-full</c> reuses that arm's returned set UNCHANGED and swaps each item's
    /// headline for the whole turn behind it, so retrieval, ranking and slot count are identical and the
    /// only difference is how much of each found turn the reader sees. It therefore builds no engine and
    /// issues no second recall — see <c>docs/task-archive.md</c> Part 135 for why that isolation is the
    /// experiment: <c>evidence-hit@k</c> matches a <c>dia_id</c> that survives truncation, so the metric
    /// watching this stage cannot see the thing this arm varies.</para></summary>
    private const string FusedOneShot = "lyntai-fused";
    private const string FusedRehydrated = "lyntai-fused-full";

    /// <summary>The same thing as <see cref="FusedRehydrated"/> through the SHIPPED surface —
    /// <c>MemoryQuery.Detail = MemoryDetail.Full</c> (<b>D104</b>) instead of the harness swapping text in
    /// afterwards. Both arms run because their AGREEMENT is the check: the harness arm proved the effect and
    /// this one proves a consumer can actually reach it, and a gap between them would mean the library does
    /// not deliver what the isolation measured.</summary>
    private const string FusedApiDetail = "lyntai-fused-api";

    /// <summary>The three-shot walk at FULL detail — 40 items all carrying whole turns, which is the only
    /// arm that is size-matched to <c>vector-40</c> on BOTH axes (40 slots, ~7k chars).</summary>
    private const string FusedThreeShotFull = "lyntai-fused-3shot-full";

    /// <summary>Arms whose recall asks for whole entries. Kept as a set rather than a seventh field on the
    /// config tuple, which every one of ~20 config literals would have had to restate.</summary>
    private static readonly HashSet<string> FullDetailArms = [FusedApiDetail, FusedThreeShotFull];
    // Arms whose walk continues past step 1. Only `ThreeShot` also publishes its step-2 snapshot as
    // `TwoShot` — nothing in `arms` names a fused two-shot form, so a member added here need not.
    private static readonly HashSet<string> MultiShotArms = [ThreeShot, FusedThreeShot, FusedThreeShotFull];
    private const int ShotBudget = 2 * RecallLimit;
    /// <summary>How many of the previous shot's entries a shot buys the detail on. <b>It is a harness
    /// parameter, not a property of the engine</b>, and it binds hard: at 3 against a 20-entry first load,
    /// a two-shot arm upgrades 15% of what it holds and the rest stays a headline. Sweep it with
    /// <c>--seeds</c> before reading a multi-shot arm as the design's ceiling.</summary>
    private static int expandSeeds = 3;

    /// <summary>
    /// The largest context confirmed to reach this machine's reader INTACT, and the reason the
    /// <c>full</c> arm carries a warning rather than a crown.
    /// <para>Measured by needle probe rather than assumed: a passcode at the very top of the prompt was
    /// still recoverable at 85,508 characters and was not at 109,908, so somewhere between them the head is
    /// dropped. The <c>full</c> arm feeds ~107,000, which is inside that gap — <b>its score is a FLOOR, not
    /// the ceiling the arm is named for</b>, and reading it as "even the whole conversation does badly" is
    /// the wrong conclusion.</para>
    /// <para>It is a property of the DEPLOYMENT's reader, never of this library: the chat seam speaks
    /// OpenAI-shaped HTTP and cannot portably ask for a window, and a server may truncate silently. Set
    /// <c>LYNTAI_READER_WINDOW_CHARS</c> where a run has a bigger one.</para>
    /// </summary>
    private static int ReaderWindowChars =>
        int.TryParse(Environment.GetEnvironmentVariable("LYNTAI_READER_WINDOW_CHARS"), out var v) ? v : 85_000;
    private const int Seed = 12345;

    private static readonly string[] CategoryNames =
        ["", "multi-hop", "temporal", "open-domain", "single-hop", "adversarial(excluded)"];

    // `internal` rather than private, and the loader with them: `MemoryDecisionSweep` builds its trials from
    // this corpus, and a second loader would be a REPLICA of a shipped rule — the shape that has already
    // moved a published row by 4 points while looking entirely plausible (`pitfalls.md`).
    /// <param name="Id">The conversation id and the question's index in its <c>qa</c> array — stable across
    /// samples, which is what lets <see cref="BenchResults"/> pair two runs.</param>
    internal sealed record Question(string ConvId, string Text, string Gold, int Category,
        IReadOnlyList<string> Evidence, string Id);

    internal sealed record Turn(string Speaker, string Text, string Date, string DiaId);

    public static async Task<int> RunAsync(string[] args)
    {
        var path = Environment.GetEnvironmentVariable(DataVariable)
            ?? Path.Combine("devtools", "_bench-data", "locomo10.json");
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"memory-locomo: dataset not found at '{path}'.");
            Console.Error.WriteLine("  Download it (2.8 MB, MIT) and re-run:");
            Console.Error.WriteLine("    curl -sSL -o devtools/_bench-data/locomo10.json \\");
            Console.Error.WriteLine("      https://raw.githubusercontent.com/snap-research/locomo/main/data/locomo10.json");
            Console.Error.WriteLine($"  Or point {DataVariable} at a copy.");
            return 1;
        }

        // `--verdict` needs a reader (it scores token-F1 over the QA arms); `--retrieval` needs none. Left
        // unchecked, the two together would drop `needsReader` to false while the verdict arms still expect
        // one, so refuse here — before spending a vector backend connection on a run that cannot proceed — rather
        // than let that surface later as a confusing failure.
        if (args.Contains("--verdict") && args.Contains("--retrieval"))
        {
            Console.Error.WriteLine("memory-locomo: --verdict and --retrieval are different studies - run "
                + "one or the other. --verdict needs a reader; --retrieval measures retrieval with none.");
            return 1;
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var vectorProvider = await SweepDoubles.TryRealVectorProviderAsync(http, "memory-locomo");
        if (vectorProvider is null) return 1;
        // The retrieval diagnostic needs no reader at all, so it does not demand one — a machine with an
        // vector backend but no chat model can still run the half that measures the memory layer.
        // `--shots` is the diagnostic for what this engine is actually FOR: a first load that is small and
        // only related, then expansion that buys the detail. It needs no reader — evidence-hit per shot is
        // the model-free form of "did shot 2 find the memory shot 1 only pointed at" — and it prices each
        // shot in items, characters and milliseconds, because a cheaper context is the point rather than a
        // side effect.
        var shotsOnly = args.Contains("--shots");
        // `--ranks` is the LoCoMo half of docs/task-archive.md Part 233. `ReciprocalRankFusionOptions.K` is
        // GLOBAL, and the LongMemEval ladder found K = 120 cuts `stale@k` by ~12 points there for nothing
        // measurable. But K selects a REGIME rather than a sharpness, and this is the opposite workload — a
        // SEARCH one that wants old material FOUND rather than suppressed — so the direction here is not
        // predictable from that class and has to be measured. Model-free, and scored offline from one
        // ingestion for the reason `RankLadder` gives.
        var ranksOnly = args.Contains("--ranks");
        // `--composition` is docs/task-archive.md Part 135: what the fused walk's context is MADE of, not how well it
        // scores. It asks two questions the QA table's `chars/q` column averages away — how many of the 40
        // items are still a headline rather than full content, and whether any two of them carry the same
        // text — and it asks them of `lyntai-fused-3shot` and the size-matched `vector-40` together, because
        // a corpus with near-duplicate turns reaches both arms and only a DIFFERENCE is walk-specific.
        // Model-free and retrieval-side: no reader answers anything here, so neither can be credited.
        var composition = args.Contains("--composition");
        // `--verdict` is docs/task-archive.md Part 235: `evidence-hit@k` reads the returned SET, and D105's
        // VerdictCombination also REORDERS it, so the metric that priced the option is structurally blind to
        // half of what it does. This is the reader's view of the same choice — token-F1 over
        // Partition against Fuse on ONE judge, with the unjudged base that makes the pair readable.
        // NOT D103's ranking fusion, which this file also contains: see the `+enginefuse` suffix.
        var verdictOnly = args.Contains("--verdict");
        var needsReader = !args.Contains("--retrieval") && !shotsOnly && !ranksOnly && !composition;
        // `--layers` (RecallLayers) rides the QA path: it needs the reader's answer as its third layer.
        if (args.Contains("--layers") && (!needsReader || verdictOnly))
        {
            Console.Error.WriteLine("memory-locomo: --layers needs the QA path (a reader) - drop the other mode flag.");
            return 1;
        }
        var chat = needsReader ? await SweepDoubles.TryRealChatAsync(http, "memory-locomo") : null;
        if (needsReader && chat is null) return 1;

        // The VERIFICATION judge is a different model role from the reader above, and it is wanted on the
        // model-free retrieval ladder where no reader is. D59 named a judge that PROMOTES before the cut as
        // this subsystem's fix and neither field benchmark had ever wired the seam; the ladder now prices it
        // against its own oracle ceiling.
        //
        // ADDITIVE and DISCLOSED, never a gate, for `--retrieval`: the mechanical arms are model-free and run
        // in full whether or not a judge answers, and a run that silently dropped the arm would read as
        // having measured it. `--verdict` is the opposite: two of its three arms ARE the judge under
        // Partition and under Fuse, so without one the study has nothing to compare — it refuses below rather
        // than silently running the base three times.
        var judgeChat = (args.Contains("--retrieval") || verdictOnly) && !args.Contains("--no-judge")
            ? await SweepDoubles.TryRealChatAsync(http, "memory-locomo judge")
            : null;
        if (verdictOnly && judgeChat is null)
        {
            if (args.Contains("--no-judge"))
                Console.Error.WriteLine("memory-locomo verdict: --no-judge leaves two of the three arms "
                    + "without a verifier - refusing rather than comparing nothing.");
            return 1;
        }

        // The CROSS-ENCODER arm. `docs/memory-measurements.md` §5 files a purpose-built reranker as the supported fix for
        // a gap the oracle says is ranking (+9.5 reachable) and a 4B LLM judge SPENDS (-10.5). It is a
        // separate process from the judge and the reader — one llama-server serves one model — so it gets
        // its own endpoint variable and its own reachability probe, and its absence prints a SKIPPED line
        // rather than quietly leaving the unjudged base in the table looking like a reranked result.
        var reranker = args.Contains("--retrieval") && !args.Contains("--no-rerank")
            ? new CrossEncoderReranker(http, CrossEncoderReranker.BaseUrl, CrossEncoderReranker.Model)
            : null;
        // IN PROCESS when a model directory is named — the arm llama.cpp cannot serve, because its
        // conversion zeroes the segment ids a BERT cross-encoder needs. Everything downstream is identical,
        // so the row this produces is comparable to the HTTP ones cell for cell.
        var local = reranker?.UseLocalOnnx();
        if (reranker is not null && local is not null)
        {
            Console.WriteLine($"memory-locomo rerank: {local}");
        }
        else if (reranker is not null && !await reranker.ReachableAsync())
        {
            Console.WriteLine($"  SKIPPED: no reranker answered at {CrossEncoderReranker.BaseUrl} "
                + $"({CrossEncoderReranker.Model}); the +rerank arm is absent from this run.");
            Console.WriteLine($"    llama-server -m <bge-reranker*.gguf> --reranking --port 8081, then set "
                + $"{CrossEncoderReranker.UrlVariable} — or point {CrossEncoderReranker.OnnxDirectoryVariable} "
                + "at an ONNX export and it runs with no server at all.");
            reranker = null;
        }
        else if (reranker is not null)
        {
            Console.WriteLine($"memory-locomo rerank: {CrossEncoderReranker.Model} at {CrossEncoderReranker.BaseUrl}"
                + SweepDoubles.StandardNote(CrossEncoderReranker.BaseUrl));
        }

        var take = ArgValue(args, "--n") is { } n && int.TryParse(n, out var parsed) ? parsed : 200;
        var wantFull = args.Contains("--full");
        // `--retrieval` is the MODEL-FREE diagnostic: does the recalled set contain the evidence turn
        // LoCoMo names? It separates a retrieval failure from a reading failure, which an accuracy table
        // conflates — and it does so with no reader and no judge, so neither can be blamed or credited.
        var retrievalOnly = args.Contains("--retrieval");
        var dump = args.Contains("--dump");
        // The judge doubles the model calls, and it is the half this run trusts least. `--no-judge` keeps
        // the model-free grades and drops it.
        var judged = !args.Contains("--no-judge");
        if (ArgValue(args, "--seeds") is { } sd && int.TryParse(sd, out var seedCount)) expandSeeds = seedCount;
        // `--expand-floor` is D98's `GraphMemoryOptions.ExpansionRetrievabilityFloor`, which ships at 0. It
        // gates a WALK, so unlike the K ladder it cannot be scored offline from one ingestion: the floor
        // changes which neighbours are FETCHED, and every later step reads a store the earlier ones moved.
        // One real run per value is therefore the only honest way to price it.
        var expandFloor = ArgValue(args, "--expand-floor") is { } ff && double.TryParse(ff, out var ef) ? ef : 0;
        var probed = false;
        // The QA arms are a DIFFERENT question from the retrieval ladder's, so they are a different list.
        // The ladder varies ranking knobs against a model-free metric; QA asks what a reader can do with
        // what came back, and its arms are the retrieval MODES — one shot, three shots, and cosine at both
        // sizes. Reusing the ladder here would spend five reader passes measuring ranking knobs.
        string[] arms = ranksOnly
            ? ["ranks"]
            : composition
            ? [FusedThreeShot, $"vector-{ShotBudget}"]
            : verdictOnly
                ? [VerdictBaseArmName, .. VerdictArms.Select(JudgeArmName)]
                : shotsOnly
            ? ["shot-1", "shot-2", "shot-3", "vector", $"vector-{ShotBudget}", "full"]
            : retrievalOnly
                ? [.. RetrievalArms(judgeChat is not null, reranker is not null), "vector", .. wantFull ? ["full"] : Array.Empty<string>()]
                : ["lyntai", FusedOneShot, FusedRehydrated, FusedApiDetail, FusedThreeShot,
                    FusedThreeShotFull, TwoShot, ThreeShot, "vector", $"vector-{ShotBudget}", "full"];

        // `--arms a,b,c` runs a SUBSET. The full QA set is eleven arms and a full-sample pass is hours of
        // reader time, so confirming ONE comparison at n = 1540 was unaffordable until this existed.
        // Unknown names are an ERROR rather than a silent no-op: a typo would otherwise quietly measure
        // fewer arms than asked for and still print a table.
        var armsFiltered = false;
        if (ArgValue(args, "--arms") is { } wanted)
        {
            var requested = wanted.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var unrecognised = requested.Where(a => !arms.Contains(a, StringComparer.Ordinal)).ToList();
            if (unrecognised.Count > 0)
            {
                Console.Error.WriteLine($"--arms: unknown arm(s) {string.Join(", ", unrecognised)}. "
                    + $"This mode runs: {string.Join(", ", arms)}");
                return 1;
            }
            arms = [.. arms.Where(a => requested.Contains(a, StringComparer.Ordinal))];
            armsFiltered = true;
        }

        // `--verdict`'s three names, checked the moment `arms` is final — before a single conversation is
        // loaded or a single model call spent answering or judging anything. A subset that keeps both judge
        // arms but drops the base still passes `AssertVerdictAuditsAgree` later (both judge arms ran), so
        // without this the run would silently diff the partition against itself: the base is what makes a
        // partition/fuse tie readable at all.
        if (verdictOnly)
        {
            var required = new[] { VerdictBaseArmName, JudgeArmName(VerdictArms[0]), JudgeArmName(VerdictArms[1]) };
            var missing = required.Where(name => !arms.Contains(name, StringComparer.Ordinal)).ToList();
            if (missing.Count > 0)
            {
                Console.Error.WriteLine("--verdict: arm(s) " + string.Join(", ", missing) + " are not in "
                    + "this run (dropped by --arms?). --verdict needs all three - base, partition and "
                    + "enginefuse - the base is what makes a partition/fuse tie readable at all.");
                return 1;
            }
        }

        var (conversations, questions) = Load(path);
        var sampled = Stratify(questions, take);

        PrintPreamble(chat?.Model ?? "(none - retrieval only)", vectorProvider,
            conversations.Count, questions.Count, sampled.Count, arms,
            retrievalOnly || shotsOnly || ranksOnly, composition);

        // Printed even at 0, so a run says which arm it is rather than leaving the reader to infer it from
        // the absence of a flag — the same reason the LongMemEval preamble prints its variant unconditionally.
        if (shotsOnly)
            Console.WriteLine($"Expansion floor: {expandFloor:F2}   "
                + "(GraphMemoryOptions.ExpansionRetrievabilityFloor, D98; ships at 0)\n");

        var stopwatch = Stopwatch.StartNew();
        var correct = new Dictionary<(string Arm, int Category), int>();
        var asked = new Dictionary<(string Arm, int Category), int>();
        var unknown = new Dictionary<string, int>();
        var returned = new Dictionary<string, int>();
        var f1 = new Dictionary<(string Arm, int Category), double>();
        var exact = new Dictionary<(string Arm, int Category), int>();
        var chars = new Dictionary<string, long>();
        // `--verdict`'s own record, kept separately from `f1` above: that dictionary sums by (arm, category)
        // and loses the per-question value the paired bound needs. Per arm, in QUESTION ORDER, so the three
        // arms can be paired element-wise - a paired difference is only valid if both arms answered the SAME
        // question at the same index.
        var verdictF1 = verdictOnly ? arms.ToDictionary(a => a, _ => new List<double>()) : null;
        var millis = new Dictionary<string, double>();
        // `--composition`'s tallies, keyed by arm and — for the walk — by `<arm> shot-N`, so a per-shot row
        // and the final row come out of one pass.
        // The rehydration arm's own CONTROL. An item whose `(dia_id)` did not resolve silently falls back to
        // its headline, which would make the arm quietly partial — and a partial rehydration reads as a weak
        // RESULT rather than as a broken arm, the direction that gets published.
        var rehydrated = 0;
        var rehydrateMisses = 0;

        var comp = new Dictionary<string, CompositionTally>();
        CompositionTally Tally(string key) =>
            comp.TryGetValue(key, out var t) ? t : comp[key] = new CompositionTally();

        // Swap each returned item's (possibly truncated) text for the WHOLE turn behind it, keyed on the
        // `(dia_id)` the harness embeds. That marker surviving truncation is the finding this arm tests
        // (`docs/task-archive.md` Part 135) and is also what makes the swap possible at all.
        List<string> Rehydrate(IReadOnlyList<string> pieces, IReadOnlyDictionary<string, string> whole)
        {
            var full = new List<string>(pieces.Count);
            foreach (var piece in pieces)
            {
                rehydrated++;
                // The turn is `[{date}] ({dia_id}) {speaker}: {text}` and no date here carries a paren, so
                // the FIRST parenthesised run is the id.
                var open = piece.IndexOf('(', StringComparison.Ordinal);
                var close = open >= 0 ? piece.IndexOf(')', open + 1) : -1;
                var id = close > open ? piece[(open + 1)..close] : null;
                if (id is not null && whole.TryGetValue(id, out var turn)) full.Add(turn);
                else { rehydrateMisses++; full.Add(piece); }
            }
            return full;
        }

        // One WALK STEP's composition. `UpgradedCount` is the number Part 135 exists to count: a headline
        // raised to full content is what a shot buys beyond discovering a new entry, and it is invisible in
        // an item count.
        void Compose(string key, MemoryWalkStep step)
        {
            var t = Tally(key);
            t.Questions++;
            t.Items += step.Items.Count;
            t.NewItems += step.NewItems.Count;
            t.Upgraded += step.UpgradedCount;
            foreach (var item in step.Items)
                if (item.Content is null) { t.HeadlineItems++; t.HeadlineChars += item.Headline.Length; }
                else { t.ContentItems++; t.ContentChars += item.Content.Length; }
            // Priced the QA path's own way — joined, separators included — so a shot row and the arm row
            // below are the same quantity, and shot 3 agreeing with the arm is a consistency check rather
            // than a coincidence.
            t.PromptChars += step.Items.Sum(i => (i.Content ?? i.Headline).Length)
                + Math.Max(0, step.Items.Count - 1);
        }

        // One arm's FINAL set — what a reader would actually be handed. `items` is null for the cosine arm,
        // whose pieces are whole turns by construction and so carry no headline half.
        void Record(string key, IReadOnlyList<string> pieces, IReadOnlyList<MemoryItem>? items)
        {
            var t = Tally(key);
            t.Questions++;
            t.Items += pieces.Count;
            // The QA table's own column, computed the QA path's own way, so the control below compares like
            // with like rather than a reconstruction of it.
            t.PromptChars += string.Join("\n", pieces).Length;
            if (items is null)
            {
                t.ContentItems += pieces.Count;
                t.ContentChars += pieces.Sum(p => p.Length);
            }
            else
                foreach (var item in items)
                    if (item.Content is null) { t.HeadlineItems++; t.HeadlineChars += item.Headline.Length; }
                    else { t.ContentItems++; t.ContentChars += item.Content.Length; }

            var (exact, contained, near) = Duplication(pieces);
            t.ExactPairs += exact;
            t.ContainedPairs += contained;
            t.NearPairs += near;
        }
        // `--dump`'s per-item record. Collected in memory rather than streamed: 100 questions x 8 arms is
        // 800 lines, and a writer held open across the run is one more thing to get wrong on a throw.
        var dumped = new List<string>();
        var results = new BenchResults("memory-locomo",
            retrievalOnly || shotsOnly ? "evidence-hit@k" : judged ? "judge" : "exact-match", args);
        var layers = args.Contains("--layers") ? new RecallLayers("memory-locomo-layers", args) : null;
        var candidateOf = new Dictionary<(string Arm, string Question), bool>();

        // ONE probe across every conversation, because the ladder's rates are over the whole sample. It is
        // installed as the shipped arm's ranking policy and delegates untouched, so it describes the run that
        // produced the published `lyntai` row rather than a reconstruction of it.
        var rankProbe = new EvidenceRankProbe(new ReciprocalRankFusionPolicy());

        // One audit per judge arm, each spanning every conversation for the same reason `rankProbe` does.
        // Deliberately NOT one shared instance: that would pool the depths' counters and report the mixture
        // as though it were a measurement, which is the "a name means two configurations" defect one level
        // down. Each wraps the SHIPPED judge, so every arm is still the seam a deployment switches on.
        var judgeAudits = new Dictionary<string, JudgeAudit>(StringComparer.Ordinal);
        var judgePolicies = new Dictionary<string, IMemoryVerificationPolicy>(StringComparer.Ordinal);
        var judgeFusions = new Dictionary<string, FusedVerdictVerifier>(StringComparer.Ordinal);
        var judgeCaps = new Dictionary<string, CappedVerdictVerifier>(StringComparer.Ordinal);
        if (judgeChat is not null)
            // `--verdict` needs only its OWN two arms, not the retrieval ladder's ten - the same
            // construction path serves both rather than a second copy of it.
            foreach (var spec in verdictOnly ? VerdictArms : JudgeArms)
            {
                // The audit sits INSIDE the fusion, so it records what the MODEL said rather than what the
                // fusion made of it — which also makes a fused arm's audit a cross-check against its
                // unfused twin at the same depth: same model, same prompts, so they must agree.
                var audit = new JudgeAudit(
                    new LlmMemoryVerificationPolicy(new SweepDoubles.BenchClientFactory(judgeChat, spec.Budget)));
                var name = JudgeArmName(spec);
                judgeAudits[name] = audit;
                if (!spec.Fuse)
                {
                    // `Top` on an UNFUSED arm is the endorsement CAP — the control that gives the LLM judge
                    // the same fixed-count rule the cross-encoder gets for free. Unset leaves the shipped
                    // partition exactly as it was, so no existing arm moves.
                    if (spec.Top is { } cap)
                    {
                        var capped = new CappedVerdictVerifier(audit, cap);
                        judgeCaps[name] = capped;
                        judgePolicies[name] = capped;
                    }
                    else judgePolicies[name] = audit;
                    continue;
                }

                var fused = new FusedVerdictVerifier(audit, RecallLimit, JudgeFusionWeight, spec.Top);
                judgePolicies[name] = fused;
                judgeFusions[name] = fused;
            }

        foreach (var (convId, turns) in conversations)
        {
            var mine = sampled.Where(q => q.ConvId == convId).ToList();
            if (mine.Count == 0) continue;

            // Per CONVERSATION, not once per run: a control that checks one of ten while reading as "the
            // clone works" is the partial scan this repository files under precision-without-provenance.
            var cloneChecked = false;

            // ONE PRISTINE STORE PER ARM, and this is a correctness requirement rather than tidiness.
            // A recall REINFORCES what it returns, so three arms sharing a store would each mutate the decay
            // state the next one reads. That is not hypothetical: it moved this table's own numbers between
            // runs (lyntai 10.0% -> 5.5%) when a fourth arm was added, with the seed and the data unchanged.
            // Turning reinforcement off would isolate them more cheaply, but it also measures a
            // configuration nobody ships and whose own doc calls it the worst arm for recall quality - so
            // the cost of a fresh ingestion per arm is paid instead. Embeddings are cached across arms, so
            // what is actually repeated is the SQLite and graph work.
            // EVERY ARM HERE KEEPS RETRIEVABILITY ON, and that is the point rather than an oversight.
            // `RetrievabilityWeight = 0` measures this engine with its defining feature switched off, so
            // any score it reaches says only that a disabled decay model behaves like a vector index.
            // Burying old unreinforced material is what this library is FOR (design §5.7.0); the defect
            // worth chasing is narrower — when a recall does spend its 20 slots, it should spend them on
            // the best 20 by its own objective.
            //
            // So each arm turns one knob that is arguably a MISALLOCATION rather than a philosophy:
            // `hop0` asks whether a graph-walk candidate should earn rank credit equal to a relevance
            // signal, and `sem80` whether 20 semantic seeds are simply outnumbered in a pool of
            // `RecallLimit x CandidateMultiplier` = 80 candidates competing for 20 places.
            // In QA mode the ladder is not the subject, so only the two engine-backed MODES are ingested —
            // and they get separate stores for the reason the paragraph above gives, which applies with
            // extra force here: ExpandAsync reinforces what it walks, so a three-shot arm sharing a store
            // would hand the one-shot arm a graph it had already dug through.

            // An arm is a `FieldArm` — pure configuration, shared with the LongMemEval bench through
            // `FieldArms` so a name denotes one config on both. Arms that cannot be written down as
            // constants (the verdict arms below) are built here instead.
            //
            // EVERY fused arm is `+sem+rel-only` under another name, and saying so once is the point: the
            // QA arms exist to carry the best mechanical retrieval arm to a reader, and `--composition`
            // explains one of those QA rows. Three copies of one literal is how those silently stop
            // matching, and then the composition table explains a number the QA table did not report.
            FieldArm Fused(string name) => FieldArms.Named("+sem+rel-only") with { Name = name };

            FieldArm[] configs = ranksOnly
                ? [FieldArms.Shipped() with { Ranking = rankProbe }]
                : composition
                ? [Fused(FusedThreeShot)]
                : verdictOnly
                // The base plus its two judge arms, named by `JudgeArmName` so this can never disagree
                // with `arms` above about what the study's three rows are called.
                ? [FieldArms.Named("+sem+rel-only"),
                    .. VerdictArms.Select(spec => FieldArms.Named("+sem+rel-only") with
                    {
                        Name = JudgeArmName(spec),
                        // Same inert-Options rule as the retrieval ladder's own judge slice (`Ladder()`
                        // below): null keeps the shipped default, and an arm that sets only
                        // VerdictCombination still inherits the shipped (DERIVED) VerificationDepth.
                        Options = spec.EngineFuse
                            ? new GraphMemoryOptions { VerdictCombination = MemoryVerdictCombination.Fuse }
                            : null,
                        Verification = judgePolicies[JudgeArmName(spec)],
                    })]
                : retrievalOnly
                ? Ladder()
                : shotsOnly
                    // The explicit options object is INERT at floor 0 — the engine's own fallback is
                    // `options ?? new GraphMemoryOptions()` — so an unswept run is byte-identical to one
                    // that never passed one, which archive Part 119 measured rather than assumed.
                    ? [FieldArms.Shipped() with
                        {
                            Name = ThreeShot,
                            Options = new GraphMemoryOptions { ExpansionRetrievabilityFloor = expandFloor },
                        }]
                    // PRE-REGISTERED, 2026-09-01, before the first QA run of the fused arm.
                    //
                    // The retrieval half moved the best mechanical arm 63.5% -> 83.0% (D103,
                    // docs/archive/memory-measurements-retired.md). This arm asks the only question that follows: does that
                    // reach the READER, or does a 28.5-point retrieval gain wash out in answering?
                    //
                    // Prediction: PARTIAL conversion. gemma3:4b is the bottleneck on multi-hop and
                    // open-domain, so a positive but sub-linear delta is expected.
                    //   positive, sub-linear  => retrieval reaches the reader; the ceiling is the reader.
                    //   positive, ~linear     => the reader was never the bottleneck; retrieval was.
                    //   flat                  => the reader cannot use the extra evidence, so
                    //                            retrieval gains stop at this tier and a better
                    //                            reader is the only way to bank them.
                    //   NEGATIVE              => treat as an INSTRUMENT problem to find, not a
                    //                            finding. Extra correct evidence cannot make a
                    //                            reader worse; a drop means the arm differs from
                    //                            `lyntai` in some way beyond its ranking config.
                    //
                    // ABSOLUTE VALUES ARE NOT COMPARABLE TO ANY PUBLISHED NUMBER. They are a
                    // property of a 4B local reader. Only the ARM DIFFERENCE transfers --
                    // docs/task-archive.md Part 233 says exactly this. Do not place either figure
                    // beside a third party's.

                    // PRE-REGISTERED, 2026-09-01, before the first run of the fused multi-shot arm.
                    //
                    // `lyntai-fused` converted the retrieval gain (+6.9 token-F1 at equal context)
                    // but sits at 29.1% against `vector`'s 45.7% while BEATING it on evidence-hit.
                    // It also answered "the excerpts contained none" 18 times against vector's 5,
                    // on better evidence. The hypothesis: the engine returns HEADLINES (D100) and
                    // the reader cannot answer from a pointer. Expansion is what fetches content.
                    //
                    // Prediction: a MODEST improvement over `lyntai-fused`, still well below
                    // `vector` at matched context. Grounds: multi-shot on the SHIPPED ranking
                    // bought only +2.7 token-F1 (22.2 -> 24.9) for 2.2x the context, so expansion
                    // is already measured as expensive and weak; better seeds should help it but
                    // are unlikely to change its character.
                    //   near `vector` at matched chars => the headline hypothesis is RIGHT and
                    //                                     expansion is the fix. Biggest result.
                    //   modest gain, still trailing    => headlines are part of it, not all of it.
                    //   flat                           => expansion does not fetch what the reader
                    //                                     needs; the gap is the headline CONTENT.
                    //   NEGATIVE                       => instrument problem to find, not a
                    //                                     finding. More evidence cannot hurt.
                    //
                    // Absolute values are a property of a 4B local reader. Only the arm DIFFERENCE
                    // transfers (docs/task-archive.md Part 233). Compare against `vector-40`, the
                    // size-matched control, not against `vector` alone.
                    : [FieldArms.Shipped(),
                        Fused(FusedOneShot),
                        // Same policy as `lyntai-fused`; the ONLY difference is that its recall asks for
                        // MemoryDetail.Full, so any gap against the rehydration arm is the library's.
                        Fused(FusedApiDetail),
                        Fused(FusedThreeShot),

                        // The ONLY arm size-matched to `vector-40` on BOTH axes -- 40 slots and ~7k chars --
                        // now that D104 lets a walk return whole entries. RAN 2026-09-02 at n=1540:
                        // 44.0% against `vector-40`'s 44.4% -- LEVEL (docs/task-archive.md Part 137).
                        //
                        // Its pre-registration held on both clauses: 40-45% and "NOT reaching 44.5". An
                        // n=200 pass read 44.8/43.9 and declared the second clause refuted; the full sample
                        // flipped the sign and retracted that. A +-1 point difference was never resolvable
                        // at 200 -- the two byte-identical-prompt arms differ by 0.4 there and 0.0 here.
                        Fused(FusedThreeShotFull),
                        FieldArms.Shipped() with { Name = ThreeShot }];

            // The ladder and the report list must name the same arms in the same order. They are kept as two
            // lists on purpose — each ladder entry carries the design argument for its own arm, and deriving
            // one from the other would strand those comments — so the agreement is ASSERTED instead. It is
            // checked before the `--arms` filter narrows anything, and it is what turns "added the arm in
            // one place" from a run that fails at the table into one that fails in the first second.
            if (retrievalOnly)
            {
                string[] built = [.. configs.Select(c => c.Name)];
                var expected = RetrievalArms(judgeChat is not null, reranker is not null);
                if (!built.SequenceEqual(expected, StringComparer.Ordinal))
                    throw new InvalidOperationException(
                        $"retrieval ladder and arm list disagree.{Environment.NewLine}"
                        + $"  ladder: {string.Join(", ", built)}{Environment.NewLine}"
                        + $"  arms:   {string.Join(", ", expected)}");
            }

            // Drop the CONFIGS no selected arm needs — that is where the cost is, since each one ingests its
            // own pristine store per conversation. It applies to the QA and RETRIEVAL paths, whose arm names
            // ARE config names; `--shots` and `--ranks` name steps and K values off ONE config, so the
            // mapping below does not hold there and they keep every config they build.
            //
            // The retrieval path was excluded until 2026-09-03, which cost the whole saving where it is
            // largest: a three-arm ladder still ingested all thirteen configs — `681 turns x 13 arm(s)` to
            // score three — and that ingestion, not the probing, is what a full-sample ladder spends its
            // hours on. `vector` and `full` are computed from a per-conversation index built before this
            // filter runs, so selecting them ALONE correctly leaves nothing to ingest.
            //
            // TWO arms do not own a config. `lyntai-fused-full` rehydrates `lyntai-fused`'s returned set, and
            // `lyntai-2shot` IS `lyntai-3shot`'s step-2 snapshot. Getting this wrong throws on a dictionary
            // lookup rather than quietly measuring less, but it is named because the next arm that borrows
            // another's recall will not be so lucky.
            if (armsFiltered && !shotsOnly && !ranksOnly && !composition)
            {
                static string ConfigFor(string arm) => arm switch
                {
                    FusedRehydrated => FusedOneShot,
                    TwoShot => ThreeShot,
                    _ => arm,
                };
                configs = [.. configs.Where(c => arms.Any(a => ConfigFor(a) == c.Name))];
            }

            // The ladder's model-free arms are `FieldArms` — see that type for why they are shared with the
            // LongMemEval bench rather than spelled out here. What stays local is what cannot be a constant
            // (the verdict arms, which need this run's own questions or a chat client) and the fusion pair
            // at the foot, whose `+fuse` needs seed wiring no field expresses.
            FieldArm[] Ladder() =>
            [
                FieldArms.Named("lyntai"),
                FieldArms.Named("+sem"),
                FieldArms.Named("+sem+hop0"),
                FieldArms.Named("+sem80"),
                FieldArms.Named("+sem80+hop0"),

                // Added 2026-08-31 to SPLIT the -26 gap against `vector`, which the ladder above could not:
                // every arm in it keeps RetrievabilityWeight at its shipped 1, so forgetting votes on the
                // ordering in all of them and none of them can say whether it is the deficit.
                //
                // `+forget0` removes exactly that vote. LoCoMo asks about months of history UNIFORMLY, so it
                // rewards a perfect archive and penalises forgetting BY CONSTRUCTION — this arm prices how
                // much of the gap is that construction rather than a ranking defect.
                FieldArms.Named("+forget0"),

                // The VERDICT arms, added 2026-08-31. D59 decomposed this subsystem's misses and found 100%
                // reachable-but-outranked and 0% unreachable, naming `IMemoryVerificationPolicy` — a judge
                // applied BEFORE the cut, so a buried answer is PROMOTED — as the fix. Neither field
                // benchmark had ever wired that seam: `grep -c` returned 0 in both, so every LoCoMo figure
                // on record was taken with the largest known lever switched off.
                //
                // `+oracle` is the CEILING, not a score. A perfect judge endorses exactly the evidence
                // LoCoMo names, so this measures whether the evidence is within `VerificationDepth` of the
                // candidate pool at all — D59's "reachable-but-outranked" question asked of THIS workload.
                // If a perfect judge cannot close the gap, no real model will, and that is worth knowing
                // before spending a model run. It is the same stance `memory-annotation` takes with a
                // perfect annotator.
                //
                // Built on `+forget0` rather than the defaults because that is the measured best engine
                // configuration (60.0% against 54.5%), so the judge is priced on top of what already works
                // rather than against a baseline we know is beaten.
                FieldArms.Named("+forget0") with
                {
                    Name = "+forget0+oracle",
                    Verification = new EvidenceOracleVerifier(EvidenceByQuery(mine, convId)),
                },

                // The FORMULA arms (2026-08-31): they test what makes the judge an add-on rather than a
                // rescue. `vector` is PURE tier-2 — one vector backend, cosine, no graph, no judge — and scores
                // 80.5%, above this engine WITH a perfect judge at 77.5%. A plain formula beating
                // formula-plus-oracle puts the deficit in the formula tier, which is the shape
                // `model-decoupling.md` warns about: a model becoming the floor rather than the ceiling.
                //
                // Two mechanisms are suspected and each arm isolates one.
                //   - the vector CHANNEL is not registered by default, so the shipped engine embeds every write and then
                //     retrieves lexically, consulting none of it on read. `+sem` was worth only 3 points
                //     before per-source fusion; it now reads 76.5% (`docs/DECISIONS.md` D103).
                //   - RRF fuses RANKS (D82, "ranks by COMPETITION"), so a cosine of 0.742 against 0.713
                //     collapses to "1st against 8th" and the size of the difference — the whole signal on a
                //     semantic-matching workload — is discarded by construction. That is what RRF IS, not a
                //     defect in it; the question is whether it is the right fuser HERE.
                //
                // `MultiplicativeRankingPolicy` preserves magnitude, ships, and `CLAUDE.md` calls it one
                // line to restore. It has never been run against this benchmark.
                // THE arm that isolates the mixed-scale hypothesis (2026-08-31). The pool holds cosine's
                // top-20 and every other vote is off, so relevance alone orders it — a combination the
                // measured arms leave untested (`+rel-only` has no semantic seeds at 60.0%, `+sem+hop0`
                // keeps retrievability at 31.5%, `+sem` has every weight on at 76.5%).
                //
                // Reaching ~80% means the other WEIGHTS diluted a good ordering. Staying near 60% means the
                // defect is RELEVANCE ITSELF — a lexical hit carries a rank POSITION and a semantic seed a
                // COSINE, and no weighting of one field repairs two scales sharing it. docs/task-archive.md Part 235.
                FieldArms.Named("+sem+rel-only"),

                // The judge on the arm that is actually GOOD, which no arm had paired (2026-09-03). Every
                // verdict arm above is built on `+forget0`, and the 2026-09-02 full-sample ladder made that
                // a comparison between two different things: the perfect judge scored 74.6% and
                // `+sem+rel-only` scored 82.6% carrying no judge at all. So "a formula beats
                // formula-plus-oracle" was measured across a seeding difference, not across the judge.
                //
                // This arm holds seeding fixed and adds the ceiling. What it decides is whether a REAL judge
                // is worth a model run: a large gain means promotion still has work to do on a
                // well-ranked pool, and no gain means the residual misses are not reachable-but-outranked at
                // all, so no judge quality reaches them and docs/task-archive.md Part 235's judge item
                // should close.
                FieldArms.Named("+sem+rel-only") with
                {
                    Name = "+sem+rel-only+oracle",
                    Verification = new EvidenceOracleVerifier(EvidenceByQuery(mine, convId)),
                },

                // THE CROSS-ENCODER, on the same arm as the oracle above so the three numbers are directly
                // comparable: unjudged, reranked, and the ceiling. A reranker endorses a FIXED top-`limit`,
                // so unlike the LLM judge it cannot promote a set larger than the page - the failure mode
                // that cost that judge 10.5 points is unreachable here by construction, and what is left is
                // purely the ORDER it puts the pool in.
                //
                // PRE-REGISTERED PREDICTION, written before the first run because this repository has
                // measured that doing so is what stops a plausible story replacing a result: the arm lands
                // between its own unjudged 83.0% and the oracle's 92.5%, and I expect 86-90% - most of the
                // reachable gap, since the evidence is provably in the pool and scoring pairs is exactly
                // what this model class is trained for. BELOW 83.0 refutes the design lead outright: it
                // would mean pairwise relevance scoring cannot recover reachable-but-outranked evidence
                // here, and that the lead read out of the IR literature does not transfer to a memory
                // store. Between 83.0 and 86.0 is a real but weak effect that no ONNX package would earn.
                .. reranker is null ? Array.Empty<FieldArm>() :
                [
                    FieldArms.Named("+sem+rel-only") with
                    {
                        Name = "+sem+rel-only+rerank",
                        Verification = new CrossEncoderVerifier(reranker, RecallLimit),
                    },

                    // THE PREDICTION ABOVE WAS REFUTED: the arm reads 78.0% against its own base of 85.5%,
                    // so a purpose-built cross-encoder SPENDS 7.5 points where the oracle offers +7.0. Its
                    // audit rules out a flat signal (16,002 pairs scored, 15,958 distinct), so it really did
                    // reorder and reordering lost. These two arms isolate the two candidate causes, because
                    // "cross-encoders do not work on a memory store" is not yet supported by that run.
                    //
                    // REPLACEMENT, not scoring. Endorsement PARTITIONS: the promoted set becomes the page,
                    // so the cross-encoder's order does not refine RRF's, it replaces it outright. D105
                    // measured exactly this for the LLM judge and found the partition was the whole harm -
                    // fusing removed all 10.5 points. This arm lets the reranker COMPETE on rank instead,
                    // which is what every other signal in this engine already does (D82, D103).
                    FieldArms.Named("+sem+rel-only") with
                    {
                        Name = "+sem+rel-only+rerank+fuse",
                        Verification = new FusedVerdictVerifier(
                            new CrossEncoderVerifier(reranker, RecallLimit),
                            RecallLimit, JudgeFusionWeight),
                    },

                    // TRUNCATION. `MemoryVerificationCandidate` carries the HEADLINE and never the content,
                    // and the shipped `HeadlineChars` is 120 - while LoCoMo's turns have a median of 133
                    // characters and 55.8% exceed 120. So the reranker was scoring a truncated turn on most
                    // candidates, which is a fair test of the SEAM and not of a cross-encoder. The pair
                    // below re-runs base and reranker with headlines long enough to hold the whole turn;
                    // the base is repeated at the same setting because raising it moves what recall returns
                    // and a reranked arm compared against a 120-char base would confound the two changes.
                    FieldArms.Named("+sem+rel-only") with
                    {
                        Name = "+sem+rel-only+hl512",
                        Options = (FieldArms.Named("+sem+rel-only").Options ?? new GraphMemoryOptions())
                            with { HeadlineChars = 512 },
                    },
                    FieldArms.Named("+sem+rel-only") with
                    {
                        Name = "+sem+rel-only+hl512+rerank",
                        Options = (FieldArms.Named("+sem+rel-only").Options ?? new GraphMemoryOptions())
                            with { HeadlineChars = 512 },
                        Verification = new CrossEncoderVerifier(reranker, RecallLimit),
                    },
                ],

                // CAN THE CEILING GO HIGHER? At the shipped defaults it cannot be asked, because the two
                // bounds coincide: `VerificationDepth` is `limit x 4` = 80 and the gathered pool is
                // `limit x CandidateMultiplier` = 80, so the oracle already sees EVERY candidate and 92.5%
                // is exactly "how much evidence reached the pool". Raising the depth alone finds nothing;
                // there is nothing below 80 to look at.
                //
                // So this widens BOTH. For an oracle the extra candidates are free - it never endorses junk,
                // which is why depth saturated for it (D59) while a real judge lost 10.5 points to the same
                // depth. A RISE means the residual evidence is reachable and the POOL is the binding
                // constraint; a FLAT line means it is not retrievable by these seed queries at all, which is
                // a different defect and one no judge can repair.
                //
                // It stays a CEILING either way: the same pool costs a real arm points, and the real judge
                // gets less selective as depth grows. Nothing here is a configuration to ship.
                // THE MISSING CELL IN D105. That decision kept `Partition` as the default while measuring
                // its cost only against a WEAK judge, where it loses 10.5 points and `Fuse` recovers them.
                // What `Fuse` costs a GOOD judge was never run — and it is the whole justification: the
                // partition promotes every endorsement ahead of the page, so for a judge that is always
                // right that is the maximal rescue, while fusion only lets an endorsement COMPETE.
                //   same score  => the partition buys nothing even at perfect judgement, and the default
                //                  rests on compatibility alone.
                //   oracle DROPS => the partition is genuinely right for a good judge, and the shipped
                //                  default is a bet on judge quality that a deployment should make knowingly.
                FieldArms.Named("+sem+rel-only") with
                {
                    Name = "+sem+rel-only+oracle+fuse",
                    Options = new GraphMemoryOptions { VerdictCombination = MemoryVerdictCombination.Fuse },
                    Verification = new EvidenceOracleVerifier(EvidenceByQuery(mine, convId)),
                },

                FieldArms.Named("+sem+rel-only") with
                {
                    Name = "+sem+rel-only+oracle+pool8",
                    Options = new GraphMemoryOptions { CandidateMultiplier = 8, VerificationDepth = 160 },
                    Verification = new EvidenceOracleVerifier(EvidenceByQuery(mine, convId)),
                },
                FieldArms.Named("+sem+rel-only") with
                {
                    Name = "+sem+rel-only+oracle+pool16",
                    Options = new GraphMemoryOptions { CandidateMultiplier = 16, VerificationDepth = 320 },
                    Verification = new EvidenceOracleVerifier(EvidenceByQuery(mine, convId)),
                },

                // The REAL judge, on the base that earns it, at three DEPTHS. `+oracle` above is the
                // ceiling; these are what a model reaches. Skipped when no chat model answers — a scripted
                // stand-in would measure the stand-in. Results and their limits: `docs/memory-measurements.md` §5.
                //
                // Depth is the axis because `DefaultVerificationDepthFactor = 4` was fitted under a PERFECT
                // judge (D59), for whom depth is free since an oracle never endorses junk. For a real judge
                // it is a precision trade, and the same model swings from level to −10.5 across it.
                //
                //   @20  a STRUCTURAL null control: depth is raised to the recall's own limit, so the
                //        verifier sees exactly the page being returned and can only reorder it. The metric
                //        CANNOT move — anything but the base is a harness defect, not a finding. Keep this
                //        arm; the ladder had no arm that could fail loudly until it existed.
                //   @40  under the 20-slot page, which is where promotion refines a ranking instead of
                //        replacing it wholesale.
                //   +fuse  the verdict COMPETES on rank instead of partitioning, which is how every other
                //        signal here is combined. If it recovers the depth-80 loss, the partition is the
                //        defect and depth was only what exposed it. See `FusedVerdictVerifier`.
                .. judgePolicies.Count == 0
                    ? Array.Empty<FieldArm>()
                    : [.. JudgeArms.Select(spec => FieldArms.Named("+sem+rel-only") with
                    {
                        Name = JudgeArmName(spec),
                        // Null keeps the shipped default; an explicit options object is otherwise inert, and
                        // a null VerificationDepth inside one is equally inert - so an arm that sets only
                        // VerdictCombination still inherits the shipped depth.
                        Options = spec.Depth is null && !spec.EngineFuse
                            ? null
                            : new GraphMemoryOptions
                            {
                                VerificationDepth = spec.Depth,
                                VerdictCombination = spec.EngineFuse
                                    ? MemoryVerdictCombination.Fuse
                                    : MemoryVerdictCombination.Partition,
                            },
                        Verification = judgePolicies[JudgeArmName(spec)],
                    })],

                FieldArms.Named("+sem+mult"),
                FieldArms.Named("+sem80+mult"),

                // The BRIDGE arm, and the one that decides where to look next. Relevance alone through the
                // engine's own pipeline (salience already ships at 0, D89), so it scores the same quantity
                // `vector` does and differs only in WHICH CANDIDATES reached the ranker.
                //   - lands near `vector`  => the pool is fine and the WEIGHTS carry the gap;
                //   - stays far below      => the pool/seeding is the deficit and no weight can fix it.
                // Part 113 established the pool CONTAINS the evidence; it did not establish at what depth,
                // and those two readings need different work.
                FieldArms.Named("+rel-only"),

                // The both-workloads pair. They are only interesting ACROSS the two benches — see
                // `FieldArms` for what they separate — so this is the half of their measurement that prices
                // what each costs in search.
                FieldArms.Named("+sem5"),
                FieldArms.Named("+sem+forget2"),

                // THE FRONTIER LADDER (2026-09-10). `+sem` and `+sem+forget2` are the only two rungs on the
                // weight, and two points cannot say whether the frontier BENDS. Interpolating them linearly
                // puts the pre-registered target (>=70 LoCoMo AND >=80 knowledge-update) out of reach — the
                // two windows are weight <= 1.93 and weight >= 2.19 — so these rungs exist to test the
                // linearity that argument assumes, not to propose a default from it.
                //
                // LoCoMo scores what is FOUND and is blind to what is BURIED (Part 140), so this half
                // measures the SEARCH axis only; the suppression axis is `memory-longmemeval`'s.
                FieldArms.Named("+sem+forget0.5"),
                FieldArms.Named("+sem+forget1.5"),
                FieldArms.Named("+sem+forget2.5"),
                FieldArms.Named("+sem+forget3"),

                // The PARITY arm. `+sem` and this differ in exactly one vote — forgetting's — so the pair
                // is the design's own acceptance test run on both workloads: with decay silent the engine
                // should reach a strong flat retriever (`vector`) here, and should lose the supersession
                // class on LongMemEval. Every other "decay off" arm confounds it: `+forget0` also drops the
                // semantic channel, `+sem+rel-only` also drops traversal.
                FieldArms.Named("+sem+forget0"),

                // PRE-REGISTERED, 2026-08-31, before the first run. Spec §2.5.
                //
                // The relevance term's magnitude now scales with how many sources matched a
                // candidate, so at RelevanceWeight 1 against RetrievabilityWeight 1 the effective
                // weight shifts toward relevance as sources are turned on. NOT pre-corrected.
                //
                //   `+sem+fuse` clears 63.5% and `+fuse` does NOT move
                //       => the gain is per-source fusion, which is the hypothesis.
                //   BOTH move
                //       => at least part of it is the weight shift, and the honest next step is
                //          a RelevanceWeight ladder rather than adopting anything.
                //   Neither moves
                //       => mixed scale was real (63.5% proved that) but repairing it is not
                //          sufficient, and the deficit is the POOL rather than the ordering.
                // LOCAL, not shared: a matched pair from one fusion experiment, and `+fuse` needs seed
                // wiring below (the lexical channel ALONE) that no `FieldArm` field expresses.
                new FieldArm("+sem+fuse", null, null, null, FieldArms.ShippedSemanticK),
                new FieldArm("+fuse", null, null, null, null),

                // THE POOL, widened at a fixed output — the SEARCH rung of a ladder already run on both
                // LongMemEval classes, where it is a ~1:1 suppression-for-coverage exchange (`docs/memory.md`
                // §5). Here it is not a third data point but a probe of THIS bench's own gap: **D59**
                // decomposed LoCoMo's misses as 100% reachable-but-outranked by replaying each query "wide
                // open", which lifted the LIMIT and so moved pool and output together. If the missed evidence
                // already sits inside the shipped 80-candidate pool these arms only add competitors and must
                // LOSE; if it sits outside, they surface it. `lyntai` above is the multiplier-4 control.
                FieldArms.Named("+pool8"),
                FieldArms.Named("+pool16"),
                FieldArms.Named("+pool32"),

                // The same knob on the arm a search deployment would actually run - see `FieldArms` for
                // why it is not assumed to behave like the shipped one.
                FieldArms.Named("+sem+rel-only+pool16"),
                FieldArms.Named("+sem+rel-only+pool32"),
            ];

            // The dia_id rides along in the CONTENT so an evidence hit is checkable without a model. It is
            // in the text every arm reads, so none is advantaged.
            var texts = turns.Select(t => $"[{t.Date}] ({t.DiaId}) {t.Speaker}: {t.Text}").ToList();
            var vectorIndex = new List<(string Text, float[] Vector)>();
            foreach (var text in texts) vectorIndex.Add((text, await vectorProvider.EmbedAsync(text)));

            // dia_id -> the WHOLE turn, for the rehydration arm. Built by INDEX against `texts` rather than
            // by projecting `turns` again, so the two can never disagree about what a turn's text is.
            var byDiaId = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < turns.Count; i++) byDiaId[turns[i].DiaId] = texts[i];

            // Warm the QUERY embeddings before anything is timed. The vector backend cache is shared across arms,
            // so whichever arm ran first would otherwise pay for every embed and the ms column would be
            // measuring arm ORDER rather than retrieval work.
            if (shotsOnly) foreach (var q in mine) await vectorProvider.EmbedAsync(q.Text);

            var recalled = new Dictionary<(string Arm, string Question), List<string>>();
            foreach (var (arm, options, ranking, verification, semanticK) in configs)
            {
                // INGESTED ONCE into a template nothing reads, then CLONED per question. A recall reinforces
                // what it returned and ExpandAsync reinforces what it walks, so questions sharing one store
                // are not independent trials — `shot-1` moved 30.0% to 28.0% between two runs differing only
                // in how much a LATER shot expanded. Copying a migrated file is what makes a per-question
                // store affordable where re-ingesting every question is not.
                using var template = new MemoryPolicySweep.SweepDb();
                var vectors = new InMemoryVectorStore();

                // null leaves the engine on its own default pair (lexical + subject), which is the shipped
                // wiring this benchmark measures; a width registers the vector channel BESIDE them. `+fuse`
                // is the exception: it isolates the lexical channel ALONE, so no candidate can ever carry
                // more than one source's rank and the per-source fusion under test has nothing to fuse.
                IMemorySeedSource[]? seeds = arm == "+fuse"
                    ? [new LexicalSeedSource()]
                    : semanticK is { } k
                        ? [new LexicalSeedSource(), new SubjectSeedSource(),
                            new SemanticSeedSource([vectorProvider], vectors, new SemanticSeedOptions { K = k })]
                        : null;

                var ingest = new GraphMemoryEngine("locomo", new SqliteMemoryGraphStore(template.Factory), options: options, seams: new GraphMemorySeams
                    {
                        Providers = [vectorProvider],
                        Vectors = vectors,
                        Ranking = ranking,
                        Verification = verification,
                        SeedSources = seeds,
                    });

                // entry id -> dia_id, so `--layers` can read an explained recall's candidates as evidence
                var idToDia = new Dictionary<string, string>(StringComparer.Ordinal);
                for (var i = 0; i < texts.Count; i++)
                    idToDia[(await ingest.RememberAsync(new MemoryWrite(convId, "session", texts[i]))).Reference.Id]
                        = turns[i].DiaId;

                // The vector store is deliberately SHARED across questions: RememberAsync is the only thing
                // that writes it, so it is read-only once ingestion is done, and re-embedding per question
                // would cost more than the rest of the study. The graph store is the one that mutates on
                // READ, and it is the one being cloned.
                GraphMemoryEngine Fresh(MemoryPolicySweep.SweepDb clone) =>
                    new("locomo", new SqliteMemoryGraphStore(clone.Factory), options: options, seams: new GraphMemorySeams
                        {
                            Providers = [vectorProvider],
                            Vectors = vectors,
                            Ranking = ranking,
                            Verification = verification,
                            SeedSources = seeds,
                        });

                // CONTROL, added for docs/task-archive.md Part 233: a semantic width of 20 moved
                // evidence-hit by 0.0 points and the read path looks correct on inspection, so the question
                // is whether the vectors are there and whether a search finds them. Reading it back from what
                // actually ran is the only way to tell a channel that does nothing from a channel that is
                // never reached.
                if (semanticK > 0 && !probed)
                {
                    probed = true;
                    // on its own clone: the probe issues a real recall, and a recall reinforces — running it
                    // against the template would hand every question below a store it had already read
                    using var probeDb = template.Clone();
                    var engine = Fresh(probeDb);
                    // The ENGINE's own spelling, not a copy of it. This control held `locomo|{conv}|session`
                    // after the address moved to a U+001F separator and reported vectors=0 over a fully
                    // populated store — a false zero that reads as a dead channel (docs/FIXES.md).
                    var collection = MemoryVectorCollection.For("locomo", convId, "session");
                    var probeVector = await vectorProvider.EmbedAsync(mine[0].Text);
                    var all = await vectors.SearchAsync(collection, probeVector, 100_000);
                    var topK = await vectors.SearchAsync(collection, probeVector, RecallLimit);
                    var collections = await vectors.ListCollectionsAsync(
                        MemoryVectorCollection.PrefixFor("locomo", convId));
                    Console.WriteLine($"  CONTROL {arm}/{convId}: collections={collections.Count} "
                        + $"[{string.Join(",", collections)}] vectors={all.Count} of {texts.Count} turns; "
                        + $"semantic top-{RecallLimit} returned {topK.Count}, "
                        + $"ids parse as long: {topK.Count(m => long.TryParse(m.Id, out _))}");

                    // The two RELEVANCE SCALES, side by side. D93 records that within one recall these are
                    // not commensurable — a lexical rank ramp, a real cosine on a semantic seed, a flat 1 on
                    // a graph walk — and that is the standing hypothesis for why seeding changes nothing:
                    // a cosine of 0.6 cannot outrank a rank-ramp 1.0 however much more relevant it is.
                    var probeRecall = await engine.RecallAsync(
                        new MemoryQuery(convId, "session", mine[0].Text, Limit: RecallLimit));
                    Console.WriteLine("    returned Relevance : "
                        + string.Join(", ", probeRecall.Items.Take(8).Select(i => i.Relevance.ToString("F3"))));
                    Console.WriteLine("    semantic  cosines  : "
                        + string.Join(", ", topK.Take(8).Select(m => m.Score.ToString("F3"))));
                }

                foreach (var q in mine)
                {
                    // A PRIVATE copy of the ingested store, so this question reads what ingestion left and
                    // not what the previous question reinforced. Cloned before the clock starts: the copy is
                    // harness cost and the ms column prices retrieval.
                    using var qdb = template.Clone();
                    var engine = Fresh(qdb);

                    // CONTROL, once per conversation: a clone that silently lost rows would present as a
                    // recall-quality regression rather than as a broken harness, which is the direction that
                    // gets published. Counted from the store, not assumed from the copy having succeeded.
                    if (!cloneChecked)
                    {
                        cloneChecked = true;
                        var present = await new SqliteMemoryGraphStore(qdb.Factory)
                            .SeedAsync("locomo", convId, "session", null, texts.Count + 16);
                        Console.WriteLine($"  CONTROL clone/{convId}: {present.Count} of {texts.Count} "
                            + "ingested turns present in the per-question copy");
                    }

                    // Handed to the audits the same way the K ladder hands it to the rank probe, so the
                    // judges' endorsements are scored against the SAME labels their own columns are.
                    foreach (var audit in judgeAudits.Values) audit.Evidence = q.Evidence;

                    // The K ladder needs ONE recall per question and nothing else: the probe observes the pool
                    // that recall produced and scores every K over it offline. Evidence is handed to the
                    // probe rather than checked here, so the metric sits beside the ranks it is scoring.
                    if (ranksOnly)
                    {
                        rankProbe.Evidence = q.Evidence;
                        await engine.RecallAsync(
                            new MemoryQuery(convId, "session", q.Text, Limit: RecallLimit));
                        continue;
                    }

                    var clock = Stopwatch.StartNew();

                    // Two shots and three come from ONE walk, because three is a strict superset of two.
                    // Snapshotting mid-walk keeps them exactly nested — any difference between the arms is
                    // the extra shot and nothing else — and costs one ingestion rather than two.
                    // MaxEntries is passed EXPLICITLY: the library derives twice what step 1 returned, which
                    // equals ShotBudget only when a question's recall fills its limit, so leaving it null
                    // would shrink the bound on short recalls and move published figures for no defect.
                    var walkOptions = new MemoryWalkOptions
                    {
                        SeedsPerStep = expandSeeds,
                        Hops = 1,
                        MaxItems = ShotBudget,
                    };

                    List<string> context = [];
                    var reached = 0;
                    MemoryWalkStep? last = null;

                    await foreach (var step in engine.WalkAsync(
                        new MemoryQuery(convId, "session", q.Text, Limit: RecallLimit,
                            Detail: FullDetailArms.Contains(arm) ? MemoryDetail.Full : MemoryDetail.Headline),
                        walkOptions))
                    {
                        context = [.. step.Items.Select(i => i.Content ?? i.Headline)];
                        last = step;
                        if (composition) Compose($"{arm} shot-{step.Number}", step);

                        // single-shot arms take step 1 and stop; MultiShotArms walks on
                        if (!MultiShotArms.Contains(arm))
                        {
                            recalled[(arm, q.Text)] = context;
                            break;
                        }

                        reached = step.Number;
                        Snapshot(step.Number, context);
                        if (!shotsOnly && step.Number == 2 && arm == ThreeShot)
                            recalled[(TwoShot, q.Text)] = context;
                        if (!shotsOnly && step.Number == 3)
                            recalled[(arm, q.Text)] = context;
                        if (step.Number >= 3) break;
                    }

                    // A walk ENDS when a step moves nothing, where the pre-surface loop ran shots 2 and 3
                    // unconditionally and re-snapshotted the unchanged context. Filling the gap keeps that:
                    // dropping a row would change the DENOMINATOR of every rate below rather than the
                    // retrieval, which is a harness difference wearing a result's clothes.
                    if (MultiShotArms.Contains(arm))
                        for (var shot = reached + 1; shot <= 3; shot++)
                        {
                            Snapshot(shot, context);
                            // Same reason as the row above, applied to composition: a shot that did not
                            // happen still holds what the last one left, and it moved nothing — so the held
                            // set repeats with the DELTAS zeroed rather than the row being dropped.
                            if (composition && last is not null)
                                Compose($"{arm} shot-{shot}",
                                    new MemoryWalkStep(shot, last.Items, [], 0, last.Ran));
                            if (!shotsOnly && shot == 2 && arm == ThreeShot)
                                recalled[(TwoShot, q.Text)] = context;
                            if (!shotsOnly && shot == 3)
                                recalled[(arm, q.Text)] = context;
                        }

                    // `--layers`: the same recall again on its own pristine clone, explained, for its candidate
                    // pool. A single-shot arm only — a walk's context is not one recall's pool.
                    if (layers is not null && !MultiShotArms.Contains(arm) && last is not null)
                    {
                        using var edb = template.Clone();
                        var explained = await Fresh(edb).RecallAsync(new MemoryQuery(convId, "session", q.Text,
                            Limit: RecallLimit,
                            Detail: FullDetailArms.Contains(arm) ? MemoryDetail.Full : MemoryDetail.Headline)
                        { Explain = true });
                        if (!explained.Items.Select(i => i.Reference.Id)
                                .SequenceEqual(last.Items.Select(i => i.Reference.Id)))
                            layers.Mismatched++;
                        var pool = (explained.Candidates ?? [])
                            .Select(c => idToDia.GetValueOrDefault(c.Reference.Id)).ToHashSet();
                        candidateOf[(arm, q.Text)] = q.Evidence.Any(pool.Contains);
                    }

                    // The FINAL set is what the reader was handed, so its duplication is the number Part 135
                    // asks for. Recorded under the arm's own name, beside the per-shot rows above.
                    if (composition) Record(arm, context, last?.Items);

                    // Each shot is priced where it happens: cumulative items, characters and elapsed time,
                    // plus whether the evidence has arrived YET. That last one is the model-free form of
                    // "shot 1 finds something related, shot 2 finds the thing".
                    void Snapshot(int shot, IReadOnlyList<string> body)
                    {
                        if (!shotsOnly) return;
                        var name = $"shot-{shot}";
                        recalled[(name, q.Text)] = [.. body];
                        if (q.Evidence.Count == 0) return;
                        var key = (name, q.Category);
                        asked[key] = asked.GetValueOrDefault(key) + 1;
                        returned[name] = returned.GetValueOrDefault(name) + body.Count;
                        chars[name] = chars.GetValueOrDefault(name) + body.Sum(b => b.Length);
                        millis[name] = millis.GetValueOrDefault(name) + clock.Elapsed.TotalMilliseconds;
                        var shotHit = q.Evidence.Any(e => body.Any(g => g.Contains($"({e})", StringComparison.Ordinal)));
                        if (shotHit) correct[key] = correct.GetValueOrDefault(key) + 1;
                        results.Add(name, q.Id, shotHit, latencyMs: clock.Elapsed.TotalMilliseconds);
                    }
                }
            }

            if (shotsOnly)
            {
                // The controls, priced the same way: cosine at both sizes, and the whole conversation. `full`
                // holds the evidence by construction, so its 100% is a definition rather than a result — it
                // is here for its COST columns, which are the point of the comparison.
                foreach (var q in mine.Where(q => q.Evidence.Count > 0))
                {
                    foreach (var (arm, k) in new[] { ("vector", RecallLimit), ($"vector-{ShotBudget}", ShotBudget) })
                    {
                        var clock = Stopwatch.StartNew();
                        var got = (await TopKAsync(vectorProvider, vectorIndex, q.Text, k)).ToList();
                        millis[arm] = millis.GetValueOrDefault(arm) + clock.Elapsed.TotalMilliseconds;
                        var key = (arm, q.Category);
                        asked[key] = asked.GetValueOrDefault(key) + 1;
                        returned[arm] = returned.GetValueOrDefault(arm) + got.Count;
                        chars[arm] = chars.GetValueOrDefault(arm) + got.Sum(g => g.Length);
                        var hit = q.Evidence.Any(e => got.Any(g => g.Contains($"({e})", StringComparison.Ordinal)));
                        if (hit) correct[key] = correct.GetValueOrDefault(key) + 1;
                        results.Add(arm, q.Id, hit, latencyMs: clock.Elapsed.TotalMilliseconds);
                    }

                    var fullKey = ("full", q.Category);
                    asked[fullKey] = asked.GetValueOrDefault(fullKey) + 1;
                    correct[fullKey] = correct.GetValueOrDefault(fullKey) + 1;
                    returned["full"] = returned.GetValueOrDefault("full") + texts.Count;
                    chars["full"] = chars.GetValueOrDefault("full") + texts.Sum(t => t.Length);
                }
                Console.WriteLine($"  {convId}: {turns.Count} turns ingested, "
                    + $"{mine.Count(q => q.Evidence.Count > 0)} question(s) walked");
                continue;
            }

            if (composition)
            {
                // The SIZE-MATCHED control, composed the same way. Its pieces are whole turns, so its
                // headline column is 0 by construction and its duplication is the CORPUS's own — which is
                // the entire reason it is measured rather than assumed: a LoCoMo conversation that repeats
                // itself would give the walk near-duplicate items through no fault of the walk.
                foreach (var q in mine)
                    Record($"vector-{ShotBudget}",
                        (await TopKAsync(vectorProvider, vectorIndex, q.Text, ShotBudget)).ToList(), null);

                Console.WriteLine($"  {convId}: {turns.Count} turns ingested, "
                    + $"{mine.Count} question(s) composed");
                continue;
            }

            if (ranksOnly)
            {
                // The probe accumulated everything while those recalls ran. There is no per-arm set to score
                // here, because this mode's "arms" are values of K rather than configurations — one recall
                // produces the pool, and every K is scored over it offline.
                Console.WriteLine($"  {convId}: {turns.Count} turns ingested, "
                    + $"{mine.Count(q => q.Evidence.Count > 0)} question(s) ranked");
                continue;
            }

            if (retrievalOnly)
            {
                foreach (var q in mine.Where(q => q.Evidence.Count > 0))
                {
                    var sets = configs.Select(c => (Arm: c.Name, Got: recalled[(c.Name, q.Text)]))
                        .Append((Arm: "vector",
                            Got: (await TopKAsync(vectorProvider, vectorIndex, q.Text, RecallLimit)).ToList()));

                    foreach (var (arm, got) in sets)
                    {
                        var key = (arm, q.Category);
                        asked[key] = asked.GetValueOrDefault(key) + 1;
                        returned[arm] = returned.GetValueOrDefault(arm) + got.Count;
                        var hit = q.Evidence.Any(e => got.Any(g => g.Contains($"({e})", StringComparison.Ordinal)));
                        if (hit) correct[key] = correct.GetValueOrDefault(key) + 1;
                        results.Add(arm, q.Id, hit);
                    }
                }
                Console.WriteLine($"  {convId}: {turns.Count} turns x {configs.Length} arm(s) ingested, "
                    + $"{mine.Count(q => q.Evidence.Count > 0)} question(s) probed");
                WarnIfPoolSwallowsStore(configs, turns.Count, convId);
                continue;
            }

            foreach (var q in mine)
            {
                foreach (var arm in arms)
                {
                    // Every `lyntai*` arm reads the set its own pristine-store engine already produced
                    // above, so the QA table and the retrieval table are scoring the SAME recalls rather
                    // than two independently-drawn ones.
                    IReadOnlyList<string> pieces = arm switch
                    {
                        "vector" => [.. await TopKAsync(vectorProvider, vectorIndex, q.Text, RecallLimit)],
                        _ when arm == $"vector-{ShotBudget}" =>
                            [.. await TopKAsync(vectorProvider, vectorIndex, q.Text, ShotBudget)],
                        "full" => texts,
                        // Reuses the one-shot fused arm's OWN returned set — not a second recall — so
                        // retrieval, ranking and slot count are held exactly and only the text differs.
                        _ when arm == FusedRehydrated =>
                            Rehydrate(recalled[(FusedOneShot, q.Text)], byDiaId),
                        _ => recalled[(arm, q.Text)],
                    };
                    var context = string.Join("\n", pieces);
                    returned[arm] = returned.GetValueOrDefault(arm) + pieces.Count;
                    void Layer(bool answered, double score)
                    {
                        if (layers is null || q.Evidence.Count == 0
                            || !candidateOf.TryGetValue((arm, q.Text), out var candidate)) return;
                        var ranked = q.Evidence.Any(e => pieces.Any(p => p.Contains($"({e})", StringComparison.Ordinal)));
                        layers.Add(arm, q.Id, candidate, ranked, answered, score);
                    }

                    var hypothesis = (await chat!.AskAsync(AnswerPrompt(context, q.Text), maxTokens: 48))?.Trim() ?? "";
                    var key = (arm, q.Category);
                    asked[key] = asked.GetValueOrDefault(key) + 1;
                    // What the arm SPENT. A three-shot arm returns more text than a one-shot one, and more
                    // context raises any reader's score, so an accuracy column read without this one cannot
                    // tell a better memory from a bigger one.
                    chars[arm] = chars.GetValueOrDefault(arm) + context.Length;
                    if (hypothesis.Length == 0 || hypothesis.StartsWith("unknown", StringComparison.OrdinalIgnoreCase))
                    {
                        unknown[arm] = unknown.GetValueOrDefault(arm) + 1;
                        // Dumped too: an "unknown" is the reader refusing, which is the case a calibration
                        // most wants to see, and omitting it would make the dump disagree with the table.
                        if (dump)
                            dumped.Add(JsonSerializer.Serialize(new
                            {
                                arm, question = q.Text, gold = q.Gold, answer = hypothesis,
                                unknown = true, f1 = 0.0, exact = false, judge = (bool?)null,
                            }));
                        // Same value the dump above records for this case, so the paired list and the dump
                        // cannot disagree about what an "unknown" scored.
                        verdictF1?[arm].Add(0.0);
                        results.Add(arm, q.Id, false, score: 0.0);
                        Layer(false, 0.0);
                        continue;
                    }

                    // The MODEL-FREE grade is primary and the judge sits beside it, not above it. A model is
                    // not better at exact comparison (`model-decoupling.md`), and this judge is the same 4B
                    // model that wrote the answer — so token-F1 against the gold string is the number to
                    // trust, and the judge's job is to catch a right answer worded differently.
                    var itemF1 = TokenF1(hypothesis, q.Gold);
                    var itemExact = Normalize(hypothesis).SequenceEqual(Normalize(q.Gold));
                    // The verdict is captured rather than tested inline, because `--dump` needs to record
                    // WHAT the judge said, not only that it agreed. Null means the judge never ran.
                    bool? verdict = judged ? await JudgeAsync(chat, q, hypothesis) : null;

                    f1[key] = f1.GetValueOrDefault(key) + itemF1;
                    if (itemExact) exact[key] = exact.GetValueOrDefault(key) + 1;
                    if (verdict is true) correct[key] = correct.GetValueOrDefault(key) + 1;
                    verdictF1?[arm].Add(itemF1);
                    results.Add(arm, q.Id, judged ? verdict is true : itemExact, score: itemF1);
                    Layer(judged ? verdict is true : itemExact, itemF1);
                    if (dump)
                        dumped.Add(JsonSerializer.Serialize(new
                        {
                            arm, question = q.Text, gold = q.Gold, answer = hypothesis,
                            unknown = false, f1 = itemF1, exact = itemExact, judge = verdict,
                        }));
                }
            }

            Console.WriteLine($"  {convId}: {turns.Count} turns ingested, {mine.Count} question(s) asked");
        }

        // Before any table: a failed control here must not be followed by a table that invites reading it
        // anyway (see AssertVerdictAuditsAgree).
        if (verdictOnly && !AssertVerdictAuditsAgree(judgeAudits[JudgeArmName(VerdictArms[0])],
                judgeAudits[JudgeArmName(VerdictArms[1])]))
            return 1;

        // The pairing IS the correctness risk: a paired difference is only valid if both arms answered the
        // SAME question at the same index. Counts are asserted equal before any subtraction, and this
        // refuses rather than truncating to the shortest - a silently truncated pairing would produce a
        // believable number from mismatched questions, which is the worst available failure.
        List<double>? fusedMinusPartition = null;
        List<double>? partitionMinusBase = null;
        if (verdictOnly)
        {
            // All three resolved by LITERAL NAME, never positionally: `--arms` narrows (and can reorder)
            // `arms` before `verdictF1` is built from it, so `arms[0]` is the base only when nothing was
            // dropped. The presence of all three is asserted above, right after `--arms` narrows `arms` -
            // before a model call - so these lookups cannot throw.
            var baseF1 = verdictF1![VerdictBaseArmName];
            var partitionF1 = verdictF1[JudgeArmName(VerdictArms[0])];
            var fusedF1 = verdictF1[JudgeArmName(VerdictArms[1])];
            if (baseF1.Count != partitionF1.Count || partitionF1.Count != fusedF1.Count)
            {
                Console.Error.WriteLine("--verdict: the three arms answered a different NUMBER of questions "
                    + $"(base {baseF1.Count}, partition {partitionF1.Count}, enginefuse {fusedF1.Count}) so "
                    + "they cannot be paired - refusing rather than truncating to the shortest.");
                return 1;
            }

            fusedMinusPartition = [.. fusedF1.Zip(partitionF1, (fused, partition) => fused - partition)];
            // The loss D105 says `+enginefuse` recovers, on THIS metric rather than the evidence-hit@k D105
            // was priced on - the reference the resolvable floor above is judged against.
            partitionMinusBase = [.. partitionF1.Zip(baseF1, (partition, @base) => partition - @base)];
        }

        if (ranksOnly) PrintRanks(rankProbe);
        else if (composition) PrintComposition(comp);
        else if (shotsOnly) PrintShots(arms, correct, asked, returned, chars, millis);
        else PrintResults(arms, correct, asked, unknown, returned, retrievalOnly, f1, exact, chars, judged);

        if (verdictOnly)
            PrintVerdictBound(arms, f1, correct, asked, judgeAudits, fusedMinusPartition!, partitionMinusBase!);

        // Printed here rather than through PrintResults, which already takes ten arguments and describes
        // every arm — this describes only the judge arms, and only those that ran.
        foreach (var (name, audit) in judgeAudits.OrderBy(a => a.Key, StringComparer.Ordinal))
            if (audit.Calls > 0)
            {
                PrintJudgeAudit(name, audit, judgeFusions.GetValueOrDefault(name));
                if (judgeCaps.TryGetValue(name, out var cap)) PrintJudgeCap(name, cap);
            }

        // The reranker's own control. It endorses a fixed count, so "how many it endorsed" says nothing -
        // what can go wrong is that it returns the SAME score for everything, which reorders nothing and
        // reads as a clean null result rather than as a broken instrument. Distinct scores is the column
        // that tells those apart, the same reason `memory-salience-weight` reports distinct salience values.
        if (reranker is not null)
        {
            var (calls, scored, distinct) = reranker.Audit;
            Console.WriteLine();
            Console.WriteLine("=== what the cross-encoder actually did ===");
            Console.WriteLine($"  calls {calls}   pairs scored {scored}   distinct scores {distinct}");
            if (calls > 0 && distinct <= 1)
                Console.WriteLine("  ! ONE distinct score across every pair - it discriminated nothing, so "
                    + "this arm's row is the instrument, not a result.");
            // The CONFOUND control, and only the in-process path can know it: every reranker measured here
            // over HTTP has an 8192-token window and a sub-100 MB BERT has 512, so a deficit cannot be told
            // from the model never having seen the evidence. Printed at zero too - a silent control is
            // indistinguishable from one that was never wired.
            if (CrossEncoderReranker.OnnxDirectory is { Length: > 0 })
                Console.WriteLine($"  pairs whose DOCUMENT did not fit the window: {reranker.Truncated} of "
                    + $"{scored}" + (scored > 0 ? $" ({100.0 * reranker.Truncated / scored:F1}%)" : ""));
        }

        await results.WriteAsync();
        if (layers is not null) await layers.PrintAsync();

        // `--dump` was parsed and read by NOTHING until 2026-09-01 — a flag the usage advertised and the
        // run silently ignored. It survived because `var dump = args.Contains(...)` assigns a method
        // result, and C# only warns on an unused CONSTANT. It writes the per-item record the aggregate
        // table cannot carry: the answer, the gold, and what the judge said about them. The judge here is
        // the same model that wrote the answer, so calibrating it against a stronger one needs the items.
        if (dump)
        {
            // Says so rather than writing an empty file: the QA path is the only one that produces an
            // answer to dump, so `--retrieval --dump` has nothing to record. Reporting that is the whole
            // lesson of the flag having been dead — a silent no-op reads exactly like a working one.
            if (dumped.Count == 0)
                Console.WriteLine("\n  --dump: nothing to write. Only the QA path produces answers; "
                    + "`--retrieval`, `--shots` and `--ranks` have no reader.");
            else
            {
                var dumpPath = Path.Combine("devtools", $"_locomo-dump-{DateTime.Now:HHmmss}.jsonl");
                await File.WriteAllLinesAsync(dumpPath, dumped);
                Console.WriteLine($"\n  --dump: {dumped.Count} item(s) → {dumpPath}");
            }
        }
        // Reported whenever the arm ran, and reported even at zero: a rehydration that silently fell back
        // to headlines would present as "full content did not help", which is the opposite conclusion.
        if (rehydrated > 0)
            Console.WriteLine($"\n  CONTROL {FusedRehydrated}: {rehydrated - rehydrateMisses} of {rehydrated} "
                + $"item(s) rehydrated to the whole turn"
                + (rehydrateMisses > 0
                    ? $" - {rehydrateMisses} MISS(ES); the arm is partial and its result is not readable."
                    : " - no misses, so the arm differs from its source ONLY in truncation."));

        Console.WriteLine();
        Console.WriteLine($"Wall clock: {stopwatch.Elapsed.TotalSeconds:F1}s   "
            + $"vector backend {vectorProvider.Misses} call(s), {vectorProvider.Hits} cache hit(s)"
            + $"{TruncationNote()}.");
        return 0;
    }

    /// <summary>Cosine top-k over the SAME vector backend — the naive-RAG arm, with no graph, decay, salience or
    /// ranking policy in the path. It is the ablation the arm table rests on, so it deliberately shares the
    /// vector backend instance rather than building a second one.</summary>
    private static async Task<IEnumerable<string>> TopKAsync(
        IModelProvider vectorProvider, List<(string Text, float[] Vector)> index, string query, int k)
    {
        var q = await vectorProvider.EmbedAsync(query);
        return index.Select(e => (e.Text, Score: Cosine(q, e.Vector)))
            .OrderByDescending(e => e.Score).Take(k).Select(e => e.Text);
    }

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return na == 0 || nb == 0 ? 0 : dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }

    internal static string AnswerPrompt(string context, string question) =>
        $"""
         Answer the question using ONLY the conversation excerpts below.
         Reply with the answer alone - a few words, no sentence, no explanation.
         If the excerpts do not contain the answer, reply exactly: unknown

         Excerpts:
         {context}

         Question: {question}
         Answer:
         """;

    /// <summary>SQuAD's answer normalization — lowercase, drop punctuation and the articles — so "The Bahamas"
    /// and "bahamas" are one string. It is what makes a model-free grade possible over a model's prose.</summary>
    internal static string[] Normalize(string s) =>
        new string([.. s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ')])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("a" or "an" or "the"))
            .ToArray();

    /// <summary>Token overlap F1 against the gold answer — the standard extractive-QA measure, and the one
    /// number here no model produced. It is reported as the PRIMARY grade for that reason: this machine's
    /// judge is the same small model that wrote the answer, and a self-grading reader is generous to its own
    /// phrasing.</summary>
    internal static double TokenF1(string hypothesis, string gold)
    {
        var h = Normalize(hypothesis);
        var g = Normalize(gold);
        if (h.Length == 0 || g.Length == 0) return h.Length == g.Length ? 1 : 0;

        var pool = g.ToList();
        var shared = h.Count(w => pool.Remove(w));
        if (shared == 0) return 0;
        double precision = (double)shared / h.Length, recall = (double)shared / g.Length;
        return 2 * precision * recall / (precision + recall);
    }

    /// <summary>Grades a hypothesis against the gold answer with the SAME model that answered. That is a
    /// known weakness and is disclosed in the preamble rather than hidden: a self-grading reader can be
    /// generous to its own phrasing. It is used because the alternative on this machine is no grader at all.
    /// </summary>
    private static Task<bool> JudgeAsync(SweepDoubles.OpenAiCompatibleChat chat, Question q, string hypothesis) =>
        JudgeAsync(chat, q.Text, q.Gold, hypothesis);

    internal static async Task<bool> JudgeAsync(SweepDoubles.OpenAiCompatibleChat chat, string question, string gold,
        string hypothesis)
    {
        var verdict = await chat.AskAsync(
            $"""
             Grade a short answer. Reply with exactly one word: YES or NO.

             Question: {question}
             Reference answer: {gold}
             Candidate answer: {hypothesis}

             Does the candidate state the same fact as the reference? YES or NO:
             """, maxTokens: 3);
        return verdict?.TrimStart().StartsWith("YES", StringComparison.OrdinalIgnoreCase) == true;
    }

    internal static (List<(string Id, List<Turn> Turns)>, List<Question>) Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var conversations = new List<(string, List<Turn>)>();
        var questions = new List<Question>();

        foreach (var sample in doc.RootElement.EnumerateArray())
        {
            var id = sample.GetProperty("sample_id").GetString()!;
            var conv = sample.GetProperty("conversation");
            var turns = new List<Turn>();

            foreach (var prop in conv.EnumerateObject())
            {
                if (!prop.Name.StartsWith("session_", StringComparison.Ordinal)
                    || prop.Name.EndsWith("date_time", StringComparison.Ordinal)
                    || prop.Value.ValueKind != JsonValueKind.Array) continue;

                var date = conv.TryGetProperty($"{prop.Name}_date_time", out var d) ? d.GetString() ?? "" : "";
                foreach (var t in prop.Value.EnumerateArray())
                    turns.Add(new Turn(t.GetProperty("speaker").GetString() ?? "",
                        t.GetProperty("text").GetString() ?? "", date,
                        t.TryGetProperty("dia_id", out var did) ? did.GetString() ?? "" : ""));
            }
            conversations.Add((id, turns));

            var qaIndex = -1;
            foreach (var qa in sample.GetProperty("qa").EnumerateArray())
            {
                qaIndex++;
                var category = qa.GetProperty("category").GetInt32();
                if (!ScoredCategories.Contains(category)) continue;
                if (!qa.TryGetProperty("answer", out var gold)) continue;
                var evidence = qa.TryGetProperty("evidence", out var ev) && ev.ValueKind == JsonValueKind.Array
                    ? ev.EnumerateArray().Select(e => e.ToString()).ToList()
                    : [];
                questions.Add(new Question(id, qa.GetProperty("question").GetString() ?? "",
                    gold.ToString(), category, evidence, $"{id}:{qaIndex}"));
            }
        }
        return (conversations, questions);
    }

    /// <summary>A seeded, category-STRATIFIED sample. Proportional rather than equal-per-category, so the
    /// mix matches the benchmark's own and the overall number means the same thing a full run's would.</summary>
    internal static List<Question> Stratify(List<Question> all, int take)
    {
        if (take >= all.Count) return all;
        var rng = new Random(Seed);
        var picked = new List<Question>();
        foreach (var group in all.GroupBy(q => q.Category).OrderBy(g => g.Key))
        {
            var want = (int)Math.Round(take * (double)group.Count() / all.Count);
            picked.AddRange(group.OrderBy(_ => rng.Next()).Take(Math.Max(1, want)));
        }
        return picked;
    }

    /// <summary>The truncation footer, empty when nothing was cut. A run that truncated and did not say so
    /// would be claiming to have embedded text it did not.</summary>
    private static string TruncationNote() =>
        SweepDoubles.OpenAiCompatibleVectorProvider.Truncated is var cut and > 0
            ? $", {cut} input(s) truncated to {SweepDoubles.OpenAiCompatibleVectorProvider.MaxInputChars} chars"
            : "";

    private static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static void PrintPreamble(string model, SweepDoubles.CachingVectorProvider vectorProvider,
        int conversations, int total, int sampled, IReadOnlyList<string> arms, bool retrievalOnly,
        bool composition)
    {
        // Its own header rather than the model-free one below: this mode computes no evidence-hit at all,
        // and a raw output whose banner names a metric it never measured is the provenance defect this
        // repository files under precision-without-provenance.
        if (composition)
        {
            Console.WriteLine("=== LoCoMo: what the returned CONTEXT is made of (task-archive Part 135) ===");
            Console.WriteLine();
            Console.WriteLine("NOT an accuracy measurement. No reader, no judge, and no evidence-hit column:");
            Console.WriteLine("this decomposes a cost the QA table already reported - headline text against");
            Console.WriteLine("expanded content, and whether any two returned items carry the same text.");
            Console.WriteLine();
            Console.WriteLine($"Conversations: {conversations}   Questions: {sampled} of {total}, seeded {Seed}");
            Console.WriteLine($"Arms: {string.Join(", ", arms)}   recall limit {RecallLimit}   "
                + $"seeds/step {expandSeeds}   vector backend {SweepDoubles.ServedOrRequestedModel}");
            Console.WriteLine();
            Console.WriteLine("`seeds/step` MUST match the run being explained - the QA table it decomposes was");
            Console.WriteLine("taken at 16, and this mode defaults to 3. The control at the foot checks it.");
            Console.WriteLine();
            return;
        }

        if (retrievalOnly)
        {
            Console.WriteLine("=== LoCoMo: evidence-hit@k, the MODEL-FREE half ===");
            Console.WriteLine();
            Console.WriteLine("Does the recalled set contain the evidence turn LoCoMo names for the question?");
            Console.WriteLine("SCORING is model-free - nothing reads or grades an answer - so a difference here");
            Console.WriteLine("is the MEMORY LAYER, which separates a retrieval failure from a reading failure.");
            Console.WriteLine("The `+oracle` and `+judge` arms are the exception and say so in their names: a");
            Console.WriteLine("verifier reorders their candidates before the cut, so they price PROMOTION.");
            Console.WriteLine();
            Console.WriteLine($"Conversations: {conversations}   Questions: {sampled} of {total}, seeded {Seed}");
            Console.WriteLine($"Arms: {string.Join(", ", arms)}   k = {RecallLimit}   vector backend {SweepDoubles.ServedOrRequestedModel}");
            Console.WriteLine();
            return;
        }

        Console.WriteLine("=== LoCoMo: the benchmark this repository had no number against ===");
        Console.WriteLine();
        Console.WriteLine("*** AN ABSOLUTE SCORE HERE IS NOT COMPARABLE TO A PUBLISHED ONE. *** Published");
        Console.WriteLine($"LoCoMo results are produced with a frontier reader; this ran {model} locally, and");
        Console.WriteLine("the reader sets the ceiling far more than the memory layer does. What IS comparable");
        Console.WriteLine("is the ARM DIFFERENCE: every arm answers the same questions with the same reader.");
        Console.WriteLine();
        Console.WriteLine($"Conversations: {conversations}   Scored categories: 1-4 (the published protocol)");
        Console.WriteLine($"Questions: {sampled} sampled from {total}, seeded {Seed}, stratified by category");
        Console.WriteLine($"Arms: {string.Join(", ", arms)}   recall limit {RecallLimit}   vector backend {SweepDoubles.ServedOrRequestedModel}");
        Console.WriteLine();
        Console.WriteLine("The grader is the SAME model that answered, which can be generous to its own");
        Console.WriteLine("phrasing. Stated rather than hidden; a second grader is the obvious next control.");
        Console.WriteLine();
    }

    /// <summary>Observes the candidate pool a recall saw and scores the K ladder over it, delegating the real
    /// ranking untouched — so the arm it sits in IS the shipped arm, and the numbers describe the run that
    /// produced the published `lyntai` row rather than a reconstruction of it.
    /// <para>The metric is LoCoMo's own: does the top-k hold a turn the dataset names as evidence? The dia id
    /// rides in the content, so no reader and no judge is involved.</para></summary>
    private sealed class EvidenceRankProbe(IMemoryRankingPolicy inner) : IMemoryRankingPolicy
    {
        private readonly List<int> _pools = [];

        internal IReadOnlyList<string> Evidence { get; set; } = [];

        internal int[] HitAtK { get; } = new int[RankLadder.K.Length];

        internal int Scored { get; private set; }

        internal int Unreachable { get; private set; }

        internal int Agreed { get; private set; }

        internal int Compared { get; private set; }

        internal int MedianPool => _pools.Count == 0 ? 0 : _pools.Order().ElementAt(_pools.Count / 2);

        public IReadOnlyList<RankedMemory> Rank(
            IReadOnlyList<MemoryCandidate> candidates, in MemoryRankingContext context)
        {
            var result = inner.Rank(candidates, context);
            if (Evidence.Count == 0) return result;

            var ladder = new RankLadder(candidates);
            _pools.Add(ladder.Pool.Count);
            Scored++;

            // Counted, not excluded. A question whose evidence never entered the pool is a SEEDING failure
            // rather than a fusion one — but dropping it would flatter every K by the same amount and break
            // the one thing that makes this table comparable to the published row, which is that the shipped
            // K reproduces it over the same denominator.
            if (!ladder.Pool.Any(Holds)) Unreachable++;

            for (var k = 0; k < RankLadder.K.Length; k++)
            {
                var top = ladder.TopAt(RankLadder.K[k], context.Limit);
                if (top.Any(Holds)) HitAtK[k]++;

                if (RankLadder.K[k] != RankLadder.Shipped) continue;
                Compared++;
                if (RankLadder.AgreesWithShipped(top, result, context.Limit)) Agreed++;
            }
            return result;
        }

        private bool Holds(MemoryCandidate c) =>
            Evidence.Any(e => c.Node.Content.Contains($"({e})", StringComparison.Ordinal));
    }

    /// <summary>The K ladder, and the two controls that decide whether it is a table about the formula this
    /// library actually runs.</summary>
    private static void PrintRanks(EvidenceRankProbe probe)
    {
        var scored = Math.Max(1, probe.Scored);
        Console.WriteLine();
        Console.WriteLine($"{"K",-8} {"evidence-hit",14}   (same pool, same ranks, scored offline)");
        Console.WriteLine(new string('-', 62));
        for (var k = 0; k < RankLadder.K.Length; k++)
            Console.WriteLine($"{RankLadder.K[k],-8:F0} {(double)probe.HitAtK[k] / scored,14:P1}"
                + (RankLadder.K[k] == RankLadder.Shipped ? "   <- shipped" : ""));

        Console.WriteLine();
        Console.WriteLine($"  CONTROL 1: the K={RankLadder.Shipped:F0} row reproduces the SHIPPED policy's own "
            + $"top-{RecallLimit} on {probe.Agreed}/{probe.Compared} recalls.");
        Console.WriteLine("  Anything below 100% means the replica is not the formula this library runs, and");
        Console.WriteLine("  the ladder above is a table about something else.");
        Console.WriteLine();
        Console.WriteLine("  CONTROL 2: that same row IS this run's `lyntai` arm, so it must match the");
        Console.WriteLine("  published retrieval figure for the same sample. If it does not, the ladder is not");
        Console.WriteLine("  comparable to the table it is meant to extend.");
        Console.WriteLine();
        Console.WriteLine($"  Scored {probe.Scored} question(s) carrying evidence; {probe.Unreachable} had no");
        Console.WriteLine("  evidence in the candidate pool at all. Those stay in the DENOMINATOR on purpose:");
        Console.WriteLine("  they are a seeding failure rather than a fusion one, and dropping them would");
        Console.WriteLine($"  flatter every K equally. Pool size (median): {probe.MedianPool}.");
    }

    /// <summary>What one arm's returned set is MADE of, accumulated across questions. Every field is a
    /// running total; the print divides by <see cref="Questions"/>.</summary>
    private sealed class CompositionTally
    {
        public long Questions;
        public long Items;
        public long NewItems;
        /// <summary>Headlines raised to full content — <see cref="MemoryWalkStep.UpgradedCount"/> summed.
        /// It is what a shot buys beyond DISCOVERING an entry, and an item count cannot see it.</summary>
        public long Upgraded;
        public long HeadlineItems;
        public long HeadlineChars;
        public long ContentItems;
        public long ContentChars;
        /// <summary>The QA path's own <c>chars/q</c>: the joined prompt context, separators included.</summary>
        public long PromptChars;
        public long ExactPairs;
        public long ContainedPairs;
        public long NearPairs;
    }

    /// <summary>Pairwise overlap WITHIN one returned set. Three nested counts: identical texts, one text
    /// contained in another (the shape a headline and a longer turn take), and near-duplicates by token
    /// Jaccard. Counted as PAIRS, so a set holding three copies of one turn reports 3 rather than 1.</summary>
    private static (int Exact, int Contained, int Near) Duplication(IReadOnlyList<string> pieces)
    {
        const double NearThreshold = 0.8;
        var tokens = pieces.Select(Tokens).ToList();
        int exact = 0, contained = 0, near = 0;
        for (var i = 0; i < pieces.Count; i++)
            for (var j = i + 1; j < pieces.Count; j++)
            {
                // Counted into all three so the columns NEST: an identical pair is also a contained one and
                // also a near one, and a reader comparing the columns should not have to add them back up.
                if (string.Equals(pieces[i], pieces[j], StringComparison.Ordinal))
                {
                    exact++; contained++; near++;
                    continue;
                }
                if (pieces[i].Contains(pieces[j], StringComparison.Ordinal)
                    || pieces[j].Contains(pieces[i], StringComparison.Ordinal)) contained++;
                if (Jaccard(tokens[i], tokens[j]) >= NearThreshold) near++;
            }
        return (exact, contained, near);
    }

    /// <summary>POSITIVE CONTROL for <see cref="Duplication"/>, printed rather than trusted. Both arms
    /// report ZERO duplication, and a counter that could only ever return zero would look exactly the same —
    /// so the function is run against a set whose answer is known, and the table is withheld if it disagrees.
    /// </summary>
    private static (bool Ok, string Detail) DuplicationSelfCheck()
    {
        const string sentence = "the quick brown fox jumps over the lazy dog";
        string[] probe =
        [
            sentence,
            sentence,                                       // exact
            "the quick brown fox jumps over the lazy",      // a prefix: contained, and Jaccard 7/8
            "unrelated text about submarines",
        ];
        var (exact, contained, near) = Duplication(probe);
        return (exact == 1 && contained == 3 && near == 3,
            $"exact {exact}/1, contained {contained}/3, near {near}/3");
    }

    private static HashSet<string> Tokens(string text) =>
        [.. text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.ToLowerInvariant())];

    private static double Jaccard(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        var intersection = a.Count <= b.Count ? a.Count(b.Contains) : b.Count(a.Contains);
        return (double)intersection / (a.Count + b.Count - intersection);
    }

    /// <summary>What the fused walk's context is MADE of (`docs/task-archive.md` Part 135). No accuracy column: this
    /// mode explains a cost the QA table already reported and makes no claim about what that cost buys.
    /// </summary>
    private static void PrintComposition(Dictionary<string, CompositionTally> comp)
    {
        Console.WriteLine();
        Console.WriteLine("=== What the returned context is MADE of (no model in the loop) ===");
        Console.WriteLine();
        Console.WriteLine("A recall returns HEADLINES and an expansion upgrades them to full content, so a");
        Console.WriteLine("multi-shot arm's chars/q is a MIXTURE. The `upgraded` column counts that raise");
        Console.WriteLine("directly rather than inferring it from mean lengths.");
        Console.WriteLine();
        Console.WriteLine($"{"",-24} {"",7} {"",5} {"",5} {"----- headline -----",22} "
            + $"{"----- content -----",22} {"",8}");
        Console.WriteLine($"{"Arm / shot",-24} {"items/q",7} {"new",5} {"upgr",5} "
            + $"{"n",6} {"chars",8} {"avg",6} {"n",6} {"chars",8} {"avg",6} {"chars/q",8}");
        Console.WriteLine(new string('-', 110));

        foreach (var (key, t) in comp.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            if (t.Questions == 0) continue;
            double Per(long v) => (double)v / t.Questions;
            // The two AVERAGES are the point of this table: a headline is capped at HeadlineChars while a
            // content item is a whole turn, so the arm's chars/item is a mixture of two populations and
            // only their separate means say which one moved.
            var headlineAvg = t.HeadlineItems > 0 ? (double)t.HeadlineChars / t.HeadlineItems : 0;
            var contentAvg = t.ContentItems > 0 ? (double)t.ContentChars / t.ContentItems : 0;
            Console.WriteLine($"{key,-24} {Per(t.Items),7:F1} {Per(t.NewItems),5:F1} {Per(t.Upgraded),5:F1} "
                + $"{Per(t.HeadlineItems),6:F1} {Per(t.HeadlineChars),8:F0} {headlineAvg,6:F1} "
                + $"{Per(t.ContentItems),6:F1} {Per(t.ContentChars),8:F0} {contentAvg,6:F1} "
                + $"{Per(t.PromptChars),8:F0}");
        }

        Console.WriteLine();
        Console.WriteLine("Duplication WITHIN one question's returned set, as pairs per question. The counts");
        Console.WriteLine("nest: every exact pair is also contained and also near.");
        Console.WriteLine();

        var (controlOk, controlDetail) = DuplicationSelfCheck();
        Console.WriteLine($"  POSITIVE CONTROL on a known-duplicate set: "
            + $"{(controlOk ? "PASS" : "FAIL")} - {controlDetail}");
        if (!controlOk)
        {
            // Refuses to print rather than printing zeroes, because a broken counter and a clean corpus
            // produce the same table and only this line can tell them apart.
            Console.WriteLine("  Table WITHHELD: the counter does not detect duplication it was handed, so");
            Console.WriteLine("  a zero below would say nothing about the arms.");
            return;
        }
        Console.WriteLine();

        Console.WriteLine($"{"Arm",-26} {"exact",8} {"contained",11} {"near>=0.8",11} {"% items near-dup",17}");
        Console.WriteLine(new string('-', 78));
        foreach (var (key, t) in comp.Where(e => !e.Key.Contains(" shot-", StringComparison.Ordinal))
            .OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            if (t.Questions == 0) continue;
            // A pair count over an item count is the share of slots that COULD be freed if one member of
            // every near pair were dropped — an upper bound on what deduplication is worth, not a defect.
            var share = t.Items > 0 ? 100.0 * t.NearPairs / t.Items : 0;
            Console.WriteLine($"{key,-26} {(double)t.ExactPairs / t.Questions,8:F2} "
                + $"{(double)t.ContainedPairs / t.Questions,11:F2} {(double)t.NearPairs / t.Questions,11:F2} "
                + $"{share,16:F1}%");
        }
        Console.WriteLine();
        Console.WriteLine("CONTROL: the `chars/q` and `items/q` on the two ARM rows above must reproduce the");
        Console.WriteLine("QA table this mode explains. A mode that quietly measured a different arm would");
        Console.WriteLine("still print a plausible composition, so compare them before reading anything else.");
    }

    /// <summary>What each shot BUYS against what it COSTS. The rate alone would say a bigger context is a
    /// better memory, so every accuracy column here has its price beside it and the last column divides one
    /// by the other.</summary>
    private static void PrintShots(IReadOnlyList<string> arms,
        Dictionary<(string, int), int> correct, Dictionary<(string, int), int> asked,
        Dictionary<string, int> returned, Dictionary<string, long> chars, Dictionary<string, double> millis)
    {
        Console.WriteLine();
        Console.WriteLine("=== What each SHOT buys, and what it costs (no model in the loop) ===");
        Console.WriteLine();
        Console.WriteLine("A recall returns HEADLINES - the engine withholds associative content until an");
        Console.WriteLine("expansion asks for it, which is what makes the first load cheap. So shot 1 is an");
        Console.WriteLine("index of what is related, and shots 2-3 buy the detail on whatever looked worth it.");
        Console.WriteLine();
        Console.WriteLine($"{"Arm",-12} {"evidence-hit",13} {"items/q",9} {"chars/q",9} {"ms/q",8} {"hit / 1k chars",15}");
        Console.WriteLine(new string('-', 70));

        foreach (var arm in arms)
        {
            var ask = ScoredCategories.Sum(c => asked.GetValueOrDefault((arm, c)));
            if (ask == 0) continue;
            var rate = (double)ScoredCategories.Sum(c => correct.GetValueOrDefault((arm, c))) / ask;
            var perQuestion = (double)chars.GetValueOrDefault(arm) / ask;
            Console.WriteLine($"{arm,-12} {rate,13:P1} "
                + $"{(double)returned.GetValueOrDefault(arm) / ask,9:F1} {perQuestion,9:F0} "
                + $"{(millis.TryGetValue(arm, out var ms) ? $"{ms / ask:F1}" : "-"),8} "
                + $"{(perQuestion > 0 ? rate / (perQuestion / 1000) : 0),15:F3}");
        }

        Console.WriteLine();
        Console.WriteLine("  'full' is 100% BY CONSTRUCTION - it holds every turn, so its hit rate is a");
        Console.WriteLine("  definition rather than a result. It is in the table for its cost columns, which");
        Console.WriteLine("  are what a design that refuses to blow up the context is measured against.");
        Console.WriteLine($"  `vector-{ShotBudget}` is the SIZE-MATCHED control: beating `vector` while feeding");
        Console.WriteLine("  twice its context proves nothing, so cosine is run at both sizes.");
        Console.WriteLine("  'ms/q' is memory-layer time only - no reader. Query embeddings are warmed before");
        Console.WriteLine("  any arm is timed, so this column is retrieval work rather than arm ORDER.");
    }

    /// <summary>What a real judge DID, beside what its arm scored — see <see cref="JudgeAudit"/> for why
    /// the score alone cannot say.</summary>
    private static void PrintJudgeAudit(string arm, JudgeAudit audit, FusedVerdictVerifier? fusion)
    {
        var judged = audit.Calls - audit.Declined;
        Console.WriteLine();
        Console.WriteLine($"=== what `{arm}`'s model actually endorsed ===");
        Console.WriteLine($"  calls {audit.Calls}   declined (fail-open, ranking untouched) {audit.Declined}"
            + $"   judged 'none relevant' {audit.EmptyVerdicts}");

        if (judged == 0)
        {
            Console.WriteLine("  Every call declined, so this arm IS its base and the column measures nothing.");
            return;
        }

        Console.WriteLine($"  shown/call {(double)audit.Shown / audit.Calls:F1}"
            + $"   endorsed/call {(double)audit.Endorsed / judged:F1}"
            + $"   evidence shown/call {(double)audit.ShownEvidence / judged:F2}");
        Console.WriteLine($"  precision {(audit.Endorsed == 0 ? "-" : $"{(double)audit.EndorsedEvidence / audit.Endorsed:P1}")}"
            + $"   recall {(audit.ShownEvidence == 0 ? "-" : $"{(double)audit.EndorsedEvidence / audit.ShownEvidence:P1}")}"
            + $"   ({audit.EndorsedEvidence} of {audit.Endorsed} endorsed were evidence, "
            + $"of {audit.ShownEvidence} shown)");
        Console.WriteLine();
        Console.WriteLine("  Precision is what the arm's score is made of: an endorsed candidate is promoted");
        Console.WriteLine("  ahead of the cut, so every non-evidence endorsement DISPLACES something the");
        Console.WriteLine("  ranking had put on the page. Recall says how much of the reachable evidence the");
        Console.WriteLine("  model found - the oracle's own column, scored on the same labels.");

        // DOES THE MODEL'S OWN ORDERING CARRY SIGNAL? It is asked for its picks best-first, and until this
        // profile existed nothing checked. Cumulative, because what a truncation would keep is a PREFIX.
        if (audit.Endorsed > 0)
        {
            Console.WriteLine();
            Console.Write("  precision by the model's own rank (cumulative):");
            int kept = 0, hit = 0;
            for (var i = 0; i < JudgeAudit.RankProfile; i++)
            {
                kept += audit.EndorsedAtRank[i];
                hit += audit.EvidenceAtRank[i];
                if (kept == 0) continue;
                var label = i == JudgeAudit.RankProfile - 1 ? "all" : $"top{i + 1}";
                Console.Write($"  {label} {(double)hit / kept:P1}");
            }
            Console.WriteLine();
            Console.WriteLine("    A flat row means the order is noise and no truncation of it can help.");
        }

        // THE HEADROOM, which every other column here is silent about: a verifier can only change a call
        // whose page held no evidence while something deeper did. On any other call the best it can do is
        // leave a correct page alone, so a judge scoring its base is not evidence that it judged badly.
        if (audit.Rescuable > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"  rescuable calls (page missed, evidence deeper): {audit.Rescuable} of "
                + $"{judged}   endorsed it anywhere {audit.RescuedAnywhere} "
                + $"({(double)audit.RescuedAnywhere / audit.Rescuable:P0})"
                + $"   in its own top 5 {audit.RescuedTop5} "
                + $"({(double)audit.RescuedTop5 / audit.Rescuable:P0})");
            Console.WriteLine("    This bounds what ANY promotion rule built on this judge could win.");
        }

        // THE CONTROL a fused arm needs, because it is compared against the partition and a fusion can be
        // arithmetically EQUAL to one. When it is, the arm is a duplicate of its unfused twin whatever it
        // scores - which is how the first attempt at this measured the partition and read as a result.
        if (fusion is not { Judged: > 0 }) return;

        var same = (double)fusion.SamePage / fusion.Judged;
        Console.WriteLine();
        Console.WriteLine($"  fusion vs the partition it replaces: same page on {fusion.SamePage}/{fusion.Judged}"
            + $" call(s) ({same:P0}), mean overlap {(double)fusion.Overlap / fusion.Judged:F1} of {RecallLimit}");
        if (fusion.SamePage == fusion.Judged)
            Console.WriteLine("    ! DEGENERATE - this arm returned the partition's page every time. Whatever it"
                + " scored is the partition's score, not a measurement of fusing.");
    }

    /// <summary>The cap's own control. A cap that never BOUND is the uncapped arm under another name, and a
    /// table reporting the two as different configurations would be reporting the sample, not the rule.
    /// </summary>
    private static void PrintJudgeCap(string arm, CappedVerdictVerifier cap)
    {
        if (cap.Judged == 0) return;

        Console.WriteLine($"  {arm} cap: bound on {cap.Capped}/{cap.Judged} judged call(s)"
            + $" ({(double)cap.Capped / cap.Judged:P0}), dropping {(double)cap.Dropped / cap.Judged:F1}"
            + " endorsement(s) per call");
        if (cap.Capped == 0)
            Console.WriteLine("    ! INERT - the judge never exceeded this cap, so this arm IS its uncapped"
                + " twin. Any score difference is the instrument, not the rule.");
    }

    /// <summary>The control this whole study rests on. `--verdict`'s two judge arms are shown the SAME
    /// candidates by the same model with the same prompts at the same derived depth; only how the verdict
    /// reaches the page differs. So their audits must be EQUAL — the file's own note at the fusion site says
    /// a fused arm's audit is a cross-check against its unfused twin.
    ///
    /// <para><b>A divergence is not a footnote.</b> It means the two arms are not the comparison the table
    /// claims, so no number in that table is readable. Prints what differed and returns false; the caller
    /// exits non-zero rather than publishing.</para></summary>
    private static bool AssertVerdictAuditsAgree(JudgeAudit partition, JudgeAudit fused)
    {
        (string Field, int A, int B)[] pairs =
        [
            ("Calls", partition.Calls, fused.Calls),
            ("Shown", partition.Shown, fused.Shown),
            ("Endorsed", partition.Endorsed, fused.Endorsed),
            ("Declined", partition.Declined, fused.Declined),
            ("EmptyVerdicts", partition.EmptyVerdicts, fused.EmptyVerdicts),
        ];

        var bad = pairs.Where(p => p.A != p.B).ToList();
        if (bad.Count == 0) return true;

        Console.Error.WriteLine("--verdict: the two judge arms DISAGREE on what the judge did, so they are");
        Console.Error.WriteLine("  not the same comparison and no number below is readable:");
        foreach (var p in bad)
            Console.Error.WriteLine($"    {p.Field}: partition {p.A} vs enginefuse {p.B}");
        return false;
    }

    private static void PrintResults(IReadOnlyList<string> arms,
        Dictionary<(string, int), int> correct, Dictionary<(string, int), int> asked,
        Dictionary<string, int> unknown, Dictionary<string, int> returned, bool retrievalOnly,
        Dictionary<(string, int), double> f1, Dictionary<(string, int), int> exact,
        Dictionary<string, long> chars, bool judged)
    {
        Console.WriteLine();
        Console.WriteLine(retrievalOnly
            ? "=== evidence-hit@k by arm and category (model-free SCORING) ==="
            : "=== token-F1 by arm and category (MODEL-FREE grading of a model's answer) ===");
        Console.Write($"{"Arm",-14}");
        foreach (var c in ScoredCategories) Console.Write($"  {CategoryNames[c],-14}");
        Console.WriteLine($"  {"overall",-10} {(retrievalOnly ? "items/q" : "unknown"),8}");
        Console.WriteLine(new string('-', 14 + (ScoredCategories.Length * 16) + 22));

        foreach (var arm in arms)
        {
            Console.Write($"{arm,-14}");
            double hit = 0;
            var ask = 0;
            foreach (var c in ScoredCategories)
            {
                var a = asked.GetValueOrDefault((arm, c));
                var k = retrievalOnly ? correct.GetValueOrDefault((arm, c)) : f1.GetValueOrDefault((arm, c));
                hit += k; ask += a;
                Console.Write($"  {(a == 0 ? "-" : retrievalOnly
                    ? $"{k / a:P1} ({k}/{a})" : $"{k / a:P1}"),-14}");
            }
            var trailer = retrievalOnly
                ? (ask == 0 ? "-" : $"{(double)returned.GetValueOrDefault(arm) / ask:F1}")
                : unknown.GetValueOrDefault(arm).ToString();
            Console.Write($"  {(ask == 0 ? "-" : $"{hit / ask:P1}"),-10} {trailer,8}");
            Console.WriteLine();
        }

        Console.WriteLine();
        if (retrievalOnly)
        {
            Console.WriteLine("  'items/q' is how many entries the arm actually RETURNED per question. An arm");
            Console.WriteLine("  well under k is not losing on ranking - it is being filtered before ranking,");
            Console.WriteLine("  which is a different defect and one this column exists to expose.");
            return;
        }

        // WHAT EACH ARM SPENT, beside what it scored. Without this a reader cannot tell a better memory from
        // a bigger one: three shots return more text than one, and more context lifts any reader.
        Console.WriteLine($"{"Arm",-14} {"token-F1",10} {"exact",10} {(judged ? "judge" : "judge(off)"),10} "
            + $"{"unknown",8} {"items/q",8} {"chars/q",9}");
        Console.WriteLine(new string('-', 76));
        foreach (var arm in arms)
        {
            var ask = ScoredCategories.Sum(c => asked.GetValueOrDefault((arm, c)));
            if (ask == 0) continue;
            var em = ScoredCategories.Sum(c => exact.GetValueOrDefault((arm, c)));
            var jd = ScoredCategories.Sum(c => correct.GetValueOrDefault((arm, c)));
            Console.WriteLine($"{arm,-14} "
                + $"{ScoredCategories.Sum(c => f1.GetValueOrDefault((arm, c))) / ask,10:P1} "
                + $"{(double)em / ask,10:P1} {(judged ? $"{(double)jd / ask:P1}" : "-"),10} "
                + $"{unknown.GetValueOrDefault(arm),8} "
                + $"{(double)returned.GetValueOrDefault(arm) / ask,8:F1} "
                + $"{(double)chars.GetValueOrDefault(arm) / ask,9:F0}");
        }

        Console.WriteLine();
        Console.WriteLine("  'token-F1' is the PRIMARY column and no model produced it - it is overlap against");
        Console.WriteLine("  the gold string. 'judge' is the same small model that wrote the answer, so it is");
        Console.WriteLine("  reported beside F1 rather than instead of it: a self-grader is generous to its own");
        Console.WriteLine("  phrasing, and the two disagreeing is information rather than a defect.");
        Console.WriteLine("  'unknown' counts answers where the reader said the excerpts contained none - a HIGH");
        Console.WriteLine("  count is a retrieval failure, not a reasoning one.");
        Console.WriteLine("  'chars/q' is the context each arm SPENT. Read every accuracy column against it;");
        Console.WriteLine($"  `vector-{ShotBudget}` exists so the multi-shot arms face a size-matched control.");

        // An arm whose context does not FIT is not a weak arm, and a table that cannot tell the difference
        // invites exactly the wrong conclusion — that retrieval barely matters because even the whole
        // conversation scored badly.
        var over = arms.Where(a =>
        {
            var ask = ScoredCategories.Sum(c => asked.GetValueOrDefault((a, c)));
            return ask > 0 && (double)chars.GetValueOrDefault(a) / ask > ReaderWindowChars;
        }).ToList();
        if (over.Count == 0) return;

        Console.WriteLine();
        Console.WriteLine($"  ! {string.Join(", ", over)} feeds more than this reader can hold "
            + $"({ReaderWindowChars} chars, measured by needle probe - see ReaderWindowChars).");
        Console.WriteLine("    The head of the prompt is dropped, so that row is a FLOOR and not a ceiling.");
        Console.WriteLine("    Do NOT read it as 'even full context does badly'.");
    }

    /// <summary>`--verdict`'s own report: the study's three-row table, then the paired bound that turns an
    /// expected TIE into a refutable result rather than a bare "we saw no difference".</summary>
    /// <param name="arms">The study's three arms, in order: base, partition, `+enginefuse`.</param>
    /// <param name="fusedMinusPartition">Per-question `+enginefuse` minus partition - the study's question.</param>
    /// <param name="partitionMinusBase">Per-question partition minus base - the loss D105 says `+enginefuse`
    /// recovers, on this metric rather than the evidence-hit@k D105 was priced on.</param>
    private static void PrintVerdictBound(IReadOnlyList<string> arms,
        Dictionary<(string, int), double> f1, Dictionary<(string, int), int> correct,
        Dictionary<(string, int), int> asked, Dictionary<string, JudgeAudit> judgeAudits,
        IReadOnlyList<double> fusedMinusPartition, IReadOnlyList<double> partitionMinusBase)
    {
        Console.WriteLine();
        Console.WriteLine("--verdict — what the VERDICT COMBINATION (D105) costs a reader. NOT D103's");
        Console.WriteLine("ranking fusion, which this bench also runs as the `lyntai-fused*` arms.");
        Console.WriteLine();
        Console.WriteLine($"{"arm",-36} {"token-F1",9} {"judge-graded",13} {"endorsed/recall",16}");

        var gaps = new List<(string Arm, double Gap)>();
        foreach (var arm in arms)
        {
            var ask = ScoredCategories.Sum(c => asked.GetValueOrDefault((arm, c)));
            var f1Mean = ask == 0 ? 0 : ScoredCategories.Sum(c => f1.GetValueOrDefault((arm, c))) / ask;
            var graded = ask == 0 ? 0 : (double)ScoredCategories.Sum(c => correct.GetValueOrDefault((arm, c))) / ask;
            // The base arm carries no verification policy, so it has no audit and the column reads "-"
            // rather than a fabricated zero.
            var judged = judgeAudits.TryGetValue(arm, out var audit) ? audit.Calls - audit.Declined : 0;
            var endorsedRecall = judged == 0 ? "-" : $"{(double)audit!.Endorsed / judged:F1}/{RecallLimit}";
            gaps.Add((arm, graded - f1Mean));
            Console.WriteLine($"{arm,-36} {f1Mean,9:P1} {graded,13:P1} {endorsedRecall,16}");
        }

        var (mean, low, high) = BenchStats.PairedMeanInterval(fusedMinusPartition);
        var (meanPb, lowPb, highPb) = BenchStats.PairedMeanInterval(partitionMinusBase);

        // DERIVED, never asserted: both the SIZE and the SIGN of the self-grading gap move with the sample,
        // so a fixed "generous by roughly N points" describes one run and then prints over every other one.
        // The COMMON-MODE claim is the load-bearing half - it is what licenses reading the differences at
        // all - so it stays, with the spread it rests on computed. Incident: `docs/FIXES.md`, 2026-09-11.
        var spread = gaps.Count == 0 ? 0 : gaps.Max(g => g.Gap) - gaps.Min(g => g.Gap);
        var largest = Math.Max(Math.Abs(mean), Math.Abs(meanPb));

        Console.WriteLine();
        Console.WriteLine("  'judge-graded' is the SAME model reading and grading its own answer, so it is not a");
        Console.WriteLine("  second opinion. Its gap to token-F1 is DERIVED from the rows above rather than");
        Console.WriteLine("  asserted, because both the SIZE and the SIGN of that gap move with the sample:");
        foreach (var (arm, gap) in gaps)
            Console.WriteLine($"    {arm,-36} {gap * 100,7:+0.0;-0.0;0.0} points");
        Console.WriteLine($"  The gap VARIES {spread * 100:F1} points across the arms against a largest arm difference");
        Console.WriteLine($"  of {largest * 100:F1} points, so it is COMMON-MODE to that extent and the differences below");
        Console.WriteLine("  survive it. A spread comparable to those differences would mean the opposite, which is");
        Console.WriteLine("  why this is computed rather than claimed.");

        Console.WriteLine();
        Console.WriteLine($"  enginefuse − partition: {mean:+0.0000;-0.0000;0.0000} token-F1, "
            + $"95% CI [{low:+0.0000;-0.0000;0.0000}, {high:+0.0000;-0.0000;0.0000}]");
        Console.WriteLine($"  => this run could not have resolved a difference smaller than "
            + $"{(high - low) / 2:F4} token-F1.");

        Console.WriteLine($"  partition − base: {meanPb:+0.0000;-0.0000;0.0000} token-F1, "
            + $"95% CI [{lowPb:+0.0000;-0.0000;0.0000}, {highPb:+0.0000;-0.0000;0.0000}]");
        Console.WriteLine($"  => this run could not have resolved a difference smaller than "
            + $"{(highPb - lowPb) / 2:F4} token-F1.");

        Console.WriteLine();
        Console.WriteLine("NOT measured here:");
        Console.WriteLine("  - COST. The judge and the reader share one model, which is the contention");
        Console.WriteLine("    priced in docs/memory-measurements.md section 5. It makes this run slow and");
        Console.WriteLine("    is not this study's subject.");
        Console.WriteLine("  - A SECOND READER. This run uses one. The widening ran separately, across three");
        Console.WriteLine("    reader sizes, as docs/task-archive.md Part 200.");
        Console.WriteLine("  - LONGMEMEVAL. LoCoMo only; the two workloads reward opposite things.");
        Console.WriteLine("  - ANY DEPTH BUT THE SHIPPED ONE, which is DERIVED (factor 4 x the recall limit).");
    }

    /// <summary>The judge ladder, as (depth, fuse, top, budget) tuples. <c>Depth</c> <c>null</c> is the
    /// SHIPPED default — 4 × the recall's limit — and keeps the unadorned arm name, so the 72.5% already on
    /// record still denotes the configuration that produced it. <c>Fuse</c> replaces the engine's partition
    /// with rank competition; see <see cref="FusedVerdictVerifier"/>.
    ///
    /// <para><b><c>Budget</c> states a NUMBER in the judge's prompt</b>, which today's shipped prompt does
    /// not: it says "Be selective" and names no count, and a model will not invent one. Both budget arms sit
    /// at the SHIPPED depth on purpose — depth 20 already fixes selectivity STRUCTURALLY by showing less, so
    /// the open question is whether shaping the INSTRUCTION fixes it at the depth a deployment actually
    /// gets. <c>budget20</c> is the caller's own limit, the number
    /// <c>MemoryVerificationRequest</c> cannot currently carry; <c>budget5</c> is a quarter of the page,
    /// where promotion must refine rather than replace.</para>
    ///
    /// <para><b><c>EngineFuse</c> drives the SHIPPED option</b>
    /// (<c>GraphMemoryOptions.VerdictCombination</c>, <b>D105</b>) instead of this file's
    /// <see cref="FusedVerdictVerifier"/>. The two must agree: <c>Fuse</c> proved the IDEA through a verifier
    /// that emits a fused page as its verdict, which is sound for a metric reading the returned SET but is
    /// not the engine's own path — the engine reorders and then applies its own cut. So this arm is the
    /// control that says the shipped code reproduces the proof, and an arm landing on the PARTITION's number
    /// means the option never reached this path.</para></summary>
    private static readonly (int? Depth, bool Fuse, int? Top, int? Budget, bool EngineFuse)[] JudgeArms =
    [
        (null, false, null, null, false), (40, false, null, null, false), (20, false, null, null, false),
        (null, true, null, null, false), (40, true, null, null, false), (null, true, 5, null, false),
        (null, false, null, RecallLimit, false), (null, false, null, 5, false),
        (null, false, null, null, true),
        // THE COUNT-RULE CONTROL, at the shipped depth of 80 so it is the incumbent arm plus one rule.
        // `+top20` caps the endorsement at the page size — the reranker's own rule — and `+top80` is its
        // NULL control: a cap that cannot bind at depth 80, so it must reproduce the uncapped arm exactly,
        // and any move there is the instrument rather than the rule.
        (null, false, RecallLimit, null, false), (null, false, 80, null, false),
    ];

    /// <summary>`--verdict`'s two judge arms: the shipped partition, and the same judge fused. Both leave
    /// Depth null so they inherit the DERIVED shipped depth, and differ in exactly one field — which is what
    /// makes their audits comparable at all.</summary>
    private static readonly (int? Depth, bool Fuse, int? Top, int? Budget, bool EngineFuse)[] VerdictArms =
    [
        (null, false, null, null, false),
        (null, false, null, null, true),
    ];

    /// <summary>`--verdict`'s unjudged base — the third name its differencing needs. One constant rather
    /// than a repeated literal, because the arms list and the differencing block must agree on it exactly
    /// and a typo in either copy would silently stop matching.</summary>
    private const string VerdictBaseArmName = "+sem+rel-only";

    /// <summary>The verdict's weight against the ranking's own rank term when fusing. 1 puts them on equal
    /// footing, which is where a first measurement belongs — it is not a tuned value.</summary>
    private const double JudgeFusionWeight = 1.0;

    /// <summary>One judge arm's name. The ladder and the report list below both derive from this, so unlike
    /// the rest of those lists they cannot disagree about a judge arm in the first place.</summary>
    /// <param name="arm">The arm's depth, how it fuses, any truncation and any prompt budget.</param>
    private static string JudgeArmName((int? Depth, bool Fuse, int? Top, int? Budget, bool EngineFuse) arm) =>
        $"+sem+rel-only+judge{(arm.Depth is { } d ? $"@{d}" : "")}{(arm.Fuse ? "+fuse" : "")}"
        + $"{(arm.Top is { } t ? $"+top{t}" : "")}{(arm.Budget is { } b ? $"+budget{b}" : "")}"
        + $"{(arm.EngineFuse ? "+enginefuse" : "")}";

    /// <summary>The retrieval ladder's arm names, in table order, defined ONCE.
    ///
    /// <para><b>Three lists used to carry these names</b> — this one, the <c>--arms</c> validation set, and
    /// the config ladder — and adding an arm to two of them fails a run before it starts while adding it to
    /// one measures fewer arms than asked for. Both happened on 2026-09-03, ten minutes apart, which is why
    /// the report list and the ladder now derive from this. <c>vector</c> and <c>full</c> are deliberately
    /// absent: they own no config and are computed from a per-conversation index.</para></summary>
    /// <param name="judged">Whether a chat model answered, which is the only thing that varies the set.</param>
    private static string[] RetrievalArms(bool judged, bool reranked = false) =>
    [
        "lyntai", "+sem", "+sem+hop0", "+sem80", "+sem80+hop0", "+forget0", "+forget0+oracle",
        "+sem+rel-only", "+sem+rel-only+oracle",
        // ORDER matters as much as membership: the ladder and this list are asserted equal element by
        // element, and the arm is built directly after `+sem+rel-only+oracle` above.
        .. reranked
            ? ["+sem+rel-only+rerank", "+sem+rel-only+rerank+fuse",
               "+sem+rel-only+hl512", "+sem+rel-only+hl512+rerank"]
            : Enumerable.Empty<string>(),
        "+sem+rel-only+oracle+fuse", "+sem+rel-only+oracle+pool8", "+sem+rel-only+oracle+pool16",
        .. judged ? JudgeArms.Select(JudgeArmName) : Enumerable.Empty<string>(),
        "+sem+mult", "+sem80+mult", "+rel-only",
        "+sem5", "+sem+forget2",
        "+sem+forget0.5", "+sem+forget1.5", "+sem+forget2.5", "+sem+forget3",
        "+sem+forget0", "+sem+fuse", "+fuse",
        "+pool8", "+pool16", "+pool32", "+sem+rel-only+pool16", "+sem+rel-only+pool32",
    ];

    /// <summary>Question text to the union of the evidence every question carrying that text declares.
    ///
    /// <para><b>Grouping is forced, not stylistic.</b> Text is the only key a verifier can join on —
    /// <c>MemoryVerificationRequest</c> carries the query and nothing else — and LoCoMo repeats 11 QA rows
    /// verbatim inside <c>conv-48</c>, so keying a dictionary directly THROWS on any sample large enough to
    /// draw both copies. It did at n = 1540; n = 200 never drew one, which is why every retrieval ladder on
    /// record is a 200-question run.</para>
    ///
    /// <para>The union is the honest resolution rather than first-wins: two questions sharing one text are
    /// indistinguishable to a judge shown only that text, so their combined evidence is what a perfect one
    /// could endorse. In this dataset the duplicates are EXACT — same evidence, same gold — so the union
    /// changes no score today, and the warning below is what says so if that ever stops being true.</para>
    /// </summary>
    private static Dictionary<string, HashSet<string>> EvidenceByQuery(
        IReadOnlyList<Question> questions, string convId)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var divergent = 0;

        foreach (var group in questions.GroupBy(q => q.Text, StringComparer.Ordinal))
        {
            var union = new HashSet<string>(StringComparer.Ordinal);
            var declared = 0;
            foreach (var q in group)
            {
                union.UnionWith(q.Evidence);
                declared++;
            }

            // A duplicate whose evidence is NOT identical makes the oracle generous to that question, which
            // is a real bias rather than a tidy-up — so it is reported instead of absorbed.
            if (declared > 1 && group.Any(q => !union.SetEquals(q.Evidence))) divergent++;
            map[group.Key] = union;
        }

        if (divergent > 0)
            Console.WriteLine($"  ! oracle/{convId}: {divergent} repeated question text(s) declare DIFFERENT "
                + "evidence; the oracle endorses the union, which is generous to those questions.");

        return map;
    }

    /// <summary>Warns when an arm's candidate POOL is as large as the store it draws from, because such an
    /// arm has stopped measuring retrieval.
    ///
    /// <para><b>Measured the expensive way, 2026-09-07.</b> An oracle arm at <c>CandidateMultiplier = 32</c>
    /// gathers <c>20 × 32 = 640</c> candidates from conversations of 369–689 turns — larger than the whole
    /// store for six of the ten — and scored a flawless <b>100.0% in every category</b>. A perfect judge
    /// handed the entire conversation cannot do anything else, so the number is a property of the FIXTURE
    /// and says nothing about how deep the evidence sits.</para>
    ///
    /// <para><b>The same defect, caught twice.</b> The LongMemEval bench grew a counter for it after a
    /// <c>fill</c> arm scored 90% on the oracle variant by returning most of a 25-turn store; that counter
    /// worked, and this bench simply did not have one. A degenerate arm does not fail — it publishes a
    /// table, and a perfect score is the least suspicious-looking output there is.</para></summary>
    private static void WarnIfPoolSwallowsStore(FieldArm[] configs, int turns, string convId)
    {
        foreach (var arm in configs)
        {
            var pool = RecallLimit * (arm.Options?.CandidateMultiplier
                ?? new GraphMemoryOptions().CandidateMultiplier);
            if (pool < turns) continue;

            Console.WriteLine($"    ! {convId}/{arm.Name}: pool {pool} >= store {turns} — this arm gathers "
                + "the WHOLE conversation, so it scores the fixture rather than retrieval.");
        }
    }

    /// <summary>
    /// A PERFECT judge: it endorses exactly the turns LoCoMo names as evidence, and nothing else.
    ///
    /// <para><b>It measures a CEILING, not a score</b>, and the distinction is the whole reason it runs
    /// first. <c>IMemoryVerificationPolicy</c> promotes endorsed candidates ahead of the caller's limit, so
    /// with a perfect judge this arm answers one question: <b>is the evidence inside
    /// <c>VerificationDepth</c> of the candidate pool at all?</b> That is D59's "reachable-but-outranked"
    /// decomposition asked of THIS workload. If a perfect judge cannot close the gap to <c>vector</c>, no
    /// real model will, and the model run is not worth spending — the same stance
    /// <c>memory-annotation</c> takes with a perfect annotator.</para>
    ///
    /// <para><b>What it therefore does NOT say:</b> nothing about any real judge's accuracy. A gap that
    /// closes here is an upper bound a model then has to earn.</para>
    /// </summary>
    /// <param name="evidenceByQuery">Question text to the dia_ids LoCoMo declares as its evidence.</param>
    private sealed class EvidenceOracleVerifier(IReadOnlyDictionary<string, HashSet<string>> evidenceByQuery)
        : IMemoryVerificationPolicy
    {
        public Task<MemoryVerification> VerifyAsync(MemoryVerificationRequest request,
            CancellationToken ct = default)
        {
            if (!evidenceByQuery.TryGetValue(request.Query, out var evidence))
                return Task.FromResult(MemoryVerification.NoOpinion);

            // The dia_id rides along in the CONTENT as "(dia_id)" — the same token the evidence-hit metric
            // matches on, so the oracle and the score agree about what evidence IS by construction.
            var ids = request.Candidates
                .Where(c => evidence.Any(e =>
                    c.Headline.Contains($"({e})", StringComparison.Ordinal)))
                .Select(c => c.Id)
                .ToList();

            // A genuine "none of these answered it" is a real verdict and must NOT be reported as
            // NoOpinion — the engine treats those differently, and collapsing them is the defect
            // MemoryVerification's own docs warn about.
            return Task.FromResult(new MemoryVerification(ids));
        }
    }

    /// <summary>Fuses a judge's verdict with the RANKING instead of letting it partition the page.
    ///
    /// <para><b>What it tests.</b> The engine promotes every endorsed candidate ahead of every unendorsed
    /// one, so an unendorsed candidate ranked 1st falls below an endorsed one ranked 80th, and a verdict
    /// bigger than the caller's limit replaces the page outright. Every OTHER signal in this engine is
    /// combined by rank COMPETITION instead (<b>D82</b>, <b>D103</b>) — this asks whether the verdict should
    /// be too.</para>
    ///
    /// <para><b>Why it needs no library change.</b> Evidence-hit@k reads the returned SET, and the engine's
    /// partition returns exactly the endorsed set once that set fills the limit. So emitting the fused
    /// top-<paramref name="limit"/> AS the verdict produces the page a fused engine would return. That holds
    /// for this metric only: the engine still orders the page its own way, so a reader-facing measurement
    /// would need the real thing.</para>
    ///
    /// <para>It also uses what the shipped path discards — <c>RelevantIds</c> is documented best-first and
    /// the prompt asks for it, but the engine reads membership alone.</para>
    ///
    /// <para><b>An unendorsed candidate is ranked LAST, never unranked</b>, and the first attempt at this
    /// got it wrong in a way worth keeping: giving them a zero judge term made the worst endorsed candidate
    /// outscore the best unendorsed one at every rank, so the fusion was arithmetically identical to the
    /// partition and re-measured it. <c>MemoryVerification.RelevantIds</c> says why — an unlisted id is
    /// judged NOT to have answered, which is a low rank rather than an absence. <see cref="SamePage"/> is
    /// the control that makes a repeat of that visible instead of publishable.</para></summary>
    /// <param name="inner">The judge whose verdict is being fused.</param>
    /// <param name="limit">The recall's limit — the page the fused ordering is cut to.</param>
    /// <param name="weight">The verdict's weight against the ranking's own position term.</param>
    /// <param name="top">Keep only the model's first <c>top</c> picks, dropping the tail of its own ordering;
    /// <c>null</c> keeps every endorsement. It is the cheapest way to spend a judge's ordering, and it is
    /// worth trying only where the per-rank profile shows that ordering carries signal.</param>
    private sealed class FusedVerdictVerifier(
        IMemoryVerificationPolicy inner, int limit, double weight, int? top = null)
        : IMemoryVerificationPolicy
    {
        /// <summary>The SHIPPED fusion constant, read rather than restated so the two cannot drift.</summary>
        private static readonly double K = new ReciprocalRankFusionOptions().K;

        /// <summary>Judged calls whose fused page is the SAME SET the engine's partition would have
        /// returned. All of them means this arm is a duplicate of its unfused twin, whatever it scores.
        /// </summary>
        internal int SamePage { get; private set; }

        internal int Judged { get; private set; }

        internal int Overlap { get; private set; }

        public async Task<MemoryVerification> VerifyAsync(MemoryVerificationRequest request,
            CancellationToken ct = default)
        {
            var verdict = await inner.VerifyAsync(request, ct).ConfigureAwait(false);
            if (!verdict.Judged || verdict.RelevantIds.Count == 0) return verdict;

            var kept = top is { } n ? verdict.RelevantIds.Take(n).ToList() : verdict.RelevantIds;
            var endorsed = kept.ToHashSet(StringComparer.Ordinal);

            // The verdict's implied FULL ordering — endorsed best-first, then the rest in the policy's
            // order. That is exactly the page the engine's partition builds, so fusing against it blends
            // the two rankings rather than letting either win outright.
            var partition = request.Candidates
                .Where(c => endorsed.Contains(c.Id))
                .Concat(request.Candidates.Where(c => !endorsed.Contains(c.Id)))
                .Select((c, i) => (c.Id, Rank: i + 1))
                .ToDictionary(x => x.Id, x => x.Rank, StringComparer.Ordinal);

            // Candidates arrive in the ranking's own order, so the index IS the policy's rank position.
            var fused = request.Candidates
                .Select((c, i) => (c.Id, Score: 1 / (K + i + 1) + weight / (K + partition[c.Id])))
                .OrderByDescending(x => x.Score)
                .Take(limit)
                .Select(x => x.Id)
                .ToList();

            var partitionPage = partition.Where(p => p.Value <= limit).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            Judged++;
            Overlap += fused.Count(partitionPage.Contains);
            if (partitionPage.SetEquals(fused)) SamePage++;

            return new MemoryVerification(fused);
        }
    }

    /// <summary>Caps a judge's endorsement to <paramref name="cap"/> candidates and still PARTITIONS —
    /// the control that separates the endorsement-COUNT rule from the model.
    ///
    /// <para><b>Why this arm exists.</b> The cross-encoder is worth +5.0 where the 4B judge SPENDS 10.5, and
    /// that gap has been read as architecture. It is not a clean reading: <see cref="CrossEncoderVerifier"/>
    /// endorses a FIXED count, so the failure that cost the judge its points — promoting a set larger than
    /// the page, which replaces the ranking instead of refining it — is unreachable for the reranker BY
    /// CONSTRUCTION. This file says so at the arm's own construction site. So the two arms differ in the
    /// count rule as well as the model, and nothing has held the rule fixed.</para>
    ///
    /// <para><b>What it keeps is the highest-RANKED endorsements, not the judge's own first picks</b>
    /// (which is what <see cref="FusedVerdictVerifier"/>'s <c>top</c> does). Candidates arrive in the
    /// engine's ranking order and the engine already preserves that order among promoted entries, so
    /// selecting by it changes the COUNT and nothing else. Taking the judge's own listing order instead
    /// would confound the cap with "trust the judge's ordering", which is a different question and one
    /// the fused arm already asks.</para>
    ///
    /// <para>A cap at or above the page size is a no-op, which is the null control: it reproduces the
    /// unfused arm exactly.</para></summary>
    /// <param name="inner">The judge whose endorsement is being capped.</param>
    /// <param name="cap">The most candidates it may endorse.</param>
    private sealed class CappedVerdictVerifier(IMemoryVerificationPolicy inner, int cap)
        : IMemoryVerificationPolicy
    {
        /// <summary>How many judged calls the cap actually BOUND on. Zero means the judge never exceeded it
        /// and this arm is its unfused twin wearing another name — the same "did the knob do anything"
        /// control <see cref="FusedVerdictVerifier.SamePage"/> carries.</summary>
        internal int Capped { get; private set; }

        internal int Judged { get; private set; }

        internal int Dropped { get; private set; }

        public async Task<MemoryVerification> VerifyAsync(MemoryVerificationRequest request,
            CancellationToken ct = default)
        {
            var verdict = await inner.VerifyAsync(request, ct).ConfigureAwait(false);
            if (!verdict.Judged || verdict.RelevantIds.Count == 0) return verdict;

            Judged++;
            if (verdict.RelevantIds.Count <= cap) return verdict;

            Capped++;
            Dropped += verdict.RelevantIds.Count - cap;

            var endorsed = verdict.RelevantIds.ToHashSet(StringComparer.Ordinal);
            var kept = request.Candidates
                .Where(c => endorsed.Contains(c.Id))
                .Take(cap)
                .Select(c => c.Id)
                .ToList();

            return new MemoryVerification(kept, Judged: true);
        }
    }

    /// <summary>Wraps a REAL judge and tallies what it endorsed, against LoCoMo's own evidence labels.
    ///
    /// <para><b>Why an evidence-hit column cannot explain a judge arm on its own.</b> Promotion moves
    /// endorsed candidates ahead of the cut, so an arm scoring BELOW its own base has two incompatible
    /// readings — the model endorsed the wrong turns, or it endorsed so many that the promoted block is a
    /// reshuffle of the pool — and the score is identical either way. Set size and precision separate
    /// them.</para>
    ///
    /// <para><b>The declined count is the CONTROL.</b> Fail-open returns
    /// <c>MemoryVerification.NoOpinion</c>, which leaves the ranking alone — so a judge that mostly declines
    /// scores its own base, and is indistinguishable from one that agreed with it in every other column.</para>
    ///
    /// <para>It delegates untouched, so the arm is still the seam a deployment switches on. One instance
    /// spans every conversation, because the rates are over the whole sample.</para></summary>
    /// <param name="inner">The judge being audited.</param>
    private sealed class JudgeAudit(IMemoryVerificationPolicy inner) : IMemoryVerificationPolicy
    {
        /// <summary>Judge-rank buckets in the per-rank profile; the last is "and beyond".</summary>
        internal const int RankProfile = 11;

        /// <summary>The current question's evidence, set by the caller exactly as
        /// <see cref="EvidenceRankProbe.Evidence"/> is.</summary>
        internal IReadOnlyList<string> Evidence { get; set; } = [];

        internal int Calls { get; private set; }

        internal int Declined { get; private set; }

        internal int EmptyVerdicts { get; private set; }

        internal int Shown { get; private set; }

        internal int ShownEvidence { get; private set; }

        internal int Endorsed { get; private set; }

        internal int EndorsedEvidence { get; private set; }

        /// <summary>Endorsements at each 1-based judge rank, last bucket being "and beyond" — the profile
        /// that says whether the model's own <b>best-first</b> ordering carries signal. If precision at its
        /// top pick is no better than at its tail, the ordering is noise and no truncation of it can help;
        /// if it is far better, the model knows more than its endorsement SET reports.</summary>
        internal int[] EndorsedAtRank { get; } = new int[RankProfile];

        internal int[] EvidenceAtRank { get; } = new int[RankProfile];

        /// <summary>Calls where the ranking's own page holds NO evidence but a deeper candidate does — the
        /// only calls a verifier can improve at all, since promotion cannot invent a candidate. Everything
        /// else it does is redundant with a page that already succeeded.</summary>
        internal int Rescuable { get; private set; }

        /// <summary>Of those, the ones whose deep evidence the model endorsed ANYWHERE...</summary>
        internal int RescuedAnywhere { get; private set; }

        /// <summary>...and the ones where it sits in the model's own first five picks, which is what a
        /// truncation could actually keep.</summary>
        internal int RescuedTop5 { get; private set; }

        public async Task<MemoryVerification> VerifyAsync(MemoryVerificationRequest request,
            CancellationToken ct = default)
        {
            var verdict = await inner.VerifyAsync(request, ct).ConfigureAwait(false);

            Calls++;
            Shown += request.Candidates.Count;

            // A declined call contributes to NO other counter: it endorses nothing, so folding it into the
            // recall denominator would report the model as having missed evidence it was never asked about.
            if (!verdict.Judged) { Declined++; return verdict; }
            if (verdict.RelevantIds.Count == 0) EmptyVerdicts++;

            // The same rule EvidenceOracleVerifier applies, so "is evidence" means one thing in both arms.
            bool IsEvidence(MemoryVerificationCandidate c) =>
                Evidence.Any(e => c.Headline.Contains($"({e})", StringComparison.Ordinal));

            var endorsed = verdict.RelevantIds.ToHashSet(StringComparer.Ordinal);
            ShownEvidence += request.Candidates.Count(IsEvidence);
            Endorsed += verdict.RelevantIds.Count;
            EndorsedEvidence += request.Candidates.Count(c => endorsed.Contains(c.Id) && IsEvidence(c));

            // CAN this call be improved at all? Only if the page the ranking would return holds no
            // evidence while something deeper does. Measured here rather than inferred, because it is the
            // denominator every "the judge adds nothing" claim actually needs.
            var pageHit = request.Candidates.Take(RecallLimit).Any(IsEvidence);
            var deep = request.Candidates.Skip(RecallLimit).Where(IsEvidence)
                .Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            if (!pageHit && deep.Count > 0)
            {
                Rescuable++;
                if (verdict.RelevantIds.Any(deep.Contains)) RescuedAnywhere++;
                if (verdict.RelevantIds.Take(5).Any(deep.Contains)) RescuedTop5++;
            }

            // The per-rank profile, keyed by the model's OWN order rather than the ranking's.
            var byId = request.Candidates.ToDictionary(c => c.Id, c => c, StringComparer.Ordinal);
            for (var i = 0; i < verdict.RelevantIds.Count; i++)
            {
                var bucket = Math.Min(i, RankProfile - 1);
                EndorsedAtRank[bucket]++;
                if (byId.TryGetValue(verdict.RelevantIds[i], out var c) && IsEvidence(c))
                    EvidenceAtRank[bucket]++;
            }

            return verdict;
        }
    }

}
