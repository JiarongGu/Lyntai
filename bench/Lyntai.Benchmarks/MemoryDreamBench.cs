using System.Diagnostics;
using System.Text.RegularExpressions;
using Lyntai.Dreaming;
using Lyntai.Inference;
using Lyntai.Memory;
using Lyntai.Memory.Engines;
using Lyntai.Storage;
using Lyntai.Storage.Sqlite;
using Lyntai.Tests.Memory.Corpus;
using Microsoft.Extensions.DependencyInjection;

namespace Lyntai.Benchmarks;

/// <summary>memory-corpus --dream [--fixes path] [--model-free | --dream-provider llama|codex-cli|claude-cli].
/// Set LYNTAI_LIVE_CHAT_MODEL for a CLI. Only original passages score.
/// The symptom is a proxy query held out of both graphs and all model windows.</summary>
internal static class MemoryDreamBench
{
    private const string TaskKey = "incidents", Scope = "records";
    private const int Page = 5;
    private sealed record Score(bool Lookup, int Other, int Returned, bool First, bool Third);

    internal static async Task<int> RunAsync(string[] args, string file, string? provider)
    {
        var model = !args.Contains("--model-free");
        if (args.Contains("--dream-provider") && provider is not ("llama" or "codex-cli" or "claude-cli"))
            throw new ArgumentException("--dream-provider needs llama, codex-cli or claude-cli.");
        provider ??= "llama";
        if (model && provider != "llama" && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SweepDoubles.ChatModelVariable)))
            throw new ArgumentException($"Set {SweepDoubles.ChatModelVariable} for {provider}.");

        var markdown = File.ReadAllText(file);
        // This log writes bold leads as paragraphs. The shared record reader takes field bullets.
        var normalized = Regex.Replace(markdown, @"(?m)^\*\*([^*\r\n]+?)\.\*\* ", "- **$1:** ");
        var records = RecordParser.Fixes(normalized)
            .Where(r => new[] { "symptom", "root", "fix" }.All(label => r.Sections.Any(s => s.Label == label)))
            .Take(48).Reverse().ToList();
        var questions = QuestionBuilder.Build(records, records.Count, seed: 1);
        if (questions.Count == 0) throw new InvalidDataException("No labelled symptoms.");
        var passages = new Dictionary<string, CorpusChunk>();
        using var original = new MemoryPolicySweep.SweepDb();
        using var source = Host(original);
        var chat = source.GetRequiredService<IConversationStore>();
        var notes = source.GetRequiredService<ICuratedMemoryStore>();
        await chat.CreateThreadAsync(TaskKey);
        foreach (var record in records)
        {
            foreach (var label in new[] { "root", "fix" })
            {
                var section = record.Sections.First(s => s.Label == label);
                var chunk = RecordChunker.Chunk([record with { Sections = [section] }], maxChars: 800).First();
                passages.Add(chunk.Text, chunk);
                if (label == "root") await chat.AppendMessageAsync(TaskKey, "incident", chunk.Text);
                else await notes.AddAsync("resolution", chunk.Text, taskKey: TaskKey, scope: Scope);
            }
        }

        var book = await source.GetRequiredService<DreamJournal>().CreateAsync(new(TaskKey, Scope, ThreadId: TaskKey));
        using var copy = original.Clone();
        using var target = Host(copy, model ? provider : null);
        var journal = target.GetRequiredService<DreamJournal>();
        Console.WriteLine($"memory-corpus --dream: {records.Count} fixes, {passages.Count} passages, {questions.Count} held-out symptoms");
        Console.WriteLine(model ? $"chat: {SweepDoubles.ChatModel} @ {(provider == "llama" ? SweepDoubles.ChatBaseUrl : provider)}" : "exact merges only");
        var clock = Stopwatch.StartNew();
        var plan = await journal.ProposeAsync(book, model ? new("dream", WindowSize: 12, MaxTokens: 1536) : null);
        clock.Stop();
        foreach (var call in plan.After.Calls)
            Console.WriteLine($"  {call.Provider}/{call.Model}: {call.Usage?.InputTokens} in, {call.Usage?.OutputTokens} out, {call.Issue ?? "ok"}");
        Console.WriteLine($"proposals in {clock.Elapsed.TotalSeconds:F1}s: {string.Join(", ", plan.After.Changes.GroupBy(c => c.Kind).Select(g => $"{g.Key}={g.Count()}"))}");
        if (model && !plan.After.Calls.Any(c => c.Provider != null && c.Status == DreamCallStatus.Readable))
            throw new InvalidOperationException("No model window yielded a readable result.");
        if (plan.After.SkippedSources != 0)
            throw new InvalidOperationException($"Incomplete coverage. Skipped {plan.After.SkippedSources} source passages.");

        // Approval here is only for an isolated, disposable copy.
        if (!plan.After.Changes.IsEmpty && !await journal.ApplyAsync(plan)) throw new InvalidOperationException("Stale plan.");
        var before = await source.GetRequiredService<DreamJournal>().ReadAsync(book);
        var after = await journal.ReadAsync(book);
        if (!before.Sources.SequenceEqual(after.Sources) || before.Sources.Length != passages.Count ||
            (after.Active is null) != plan.After.Changes.IsEmpty)
            throw new InvalidDataException("The paired sources or selected generation differ from the plan.");
        var a = await ProjectAsync(before, original);
        var b = await ProjectAsync(after, copy);
        var left = new List<Score>();
        var right = new List<Score>();
        var baseline = new BenchResults("dream", "evidence-hit", args);
        var dreamed = new BenchResults("dream", "evidence-hit", args);
        foreach (var q in questions)
        {
            var reverse = q.Id % 2 != 0;
            var first = await MeasureAsync(reverse ? b : a, q, passages);
            var second = await MeasureAsync(reverse ? a : b, q, passages);
            var (x, y) = reverse ? (second, first) : (first, second);
            if (x != await MeasureAsync(a, q, passages) || y != await MeasureAsync(b, q, passages))
                throw new InvalidDataException("A repeat moved. Do not pool repeated questions.");
            left.Add(x);
            right.Add(y);
            Record(baseline, q, x);
            Record(dreamed, q, y);
        }
        Print("before", left);
        Print("after", right);
        await baseline.WriteAsync("-before");
        await dreamed.WriteAsync("-after");
        return 0;
    }

    private static ServiceProvider Host(MemoryPolicySweep.SweepDb db, string? provider = null)
    {
        var services = new ServiceCollection();
        services.AddLyntai(b =>
        {
            b.UseSqliteStorage(db.Factory).AddDreaming(new(Grade: _ => MemoryGrade.Associative));
            if (provider is null) return;
            b.AddLlamaProvider(baseUrl: SweepDoubles.ChatBaseUrl, model: SweepDoubles.ChatModel)
                .AddCodexCliProvider()
                .AddClaudeCliProvider()
                .AddTextClient("dream", c => c.UseCandidates(new ProviderCandidate(provider, SweepDoubles.ChatModel)));
        });
        return services.BuildServiceProvider();
    }

    private static async Task<GraphMemoryEngine> ProjectAsync(DreamSnapshot snapshot, MemoryPolicySweep.SweepDb db)
    {
        // Use the same projection a host opens, with SQLite's FTS ranking in both arms.
        var working = await snapshot.BuildAsync();
        using var buffer = new StringWriter();
        await working.ExportAsync(TaskKey, Scope, buffer);
        var graph = new GraphMemoryEngine(working.Name, new SqliteMemoryGraphStore(db.Factory));
        var loaded = await graph.ImportAsync(TaskKey, Scope, new StringReader(buffer.ToString()));
        if (loaded.Imported != snapshot.Entries.Length || loaded.LinksDropped != 0)
            throw new InvalidDataException("Incomplete projection.");
        return graph;
    }

    private static async Task<Score> MeasureAsync(IMemoryEngine graph, CorpusQuestion question,
        Dictionary<string, CorpusChunk> passages)
    {
        var query = new MemoryQuery(TaskKey, Scope, question.Text, Limit: Page, CharBudget: 8000, Detail: MemoryDetail.Full);
        QuestionOutcome ScoreItems(IReadOnlyList<MemoryItem> items) =>
            RecallScoring.Score(question, [.. items.Select(i =>
                passages.GetValueOrDefault(i.Content!) ?? new CorpusChunk("", 0, 0, [], ""))]);

        var lookup = await graph.RecallAsync(query with { Lens = MemoryLenses.Lookup });
        if (lookup.Ran == MemorySources.None) throw new InvalidOperationException("Lookup unavailable.");
        var primary = ScoreItems(lookup.Items);
        bool first = false, last = false;
        var walk = new MemoryWalkOptions { Lens = MemoryLenses.Wander, SeedsPerStep = 3, Hops = 1, MaxItems = Page * 2 };
        await foreach (var step in graph.WalkAsync(query, walk))
        {
            if (step.Ran == MemorySources.None) throw new InvalidOperationException("Walk unavailable.");
            last = ScoreItems(step.Items).Hit(step.Items.Count);
            if (step.Number == 1) first = last;
            if (step.Number == 3) break;
        }
        return new(primary.Hit(Page), primary.PrimaryAtRank.Count(h => !h), lookup.Items.Count, first, last);
    }

    private static void Record(BenchResults rows, CorpusQuestion q, Score outcome)
    {
        var key = MemoryContentKey.Of(q.Text);
        rows.Add("lookup", key, outcome.Lookup);
        rows.Add("step1", key, outcome.First);
        rows.Add("step3", key, outcome.Third);
    }

    private static void Print(string name, List<Score> scores) =>
        Console.WriteLine($"{name} n={scores.Count} lookup={scores.Count(s => s.Lookup)} " +
            $"lookup non-gold={scores.Sum(s => s.Other)}/{scores.Sum(s => s.Returned)} " +
            $"walk step1={scores.Count(s => s.First)} step3={scores.Count(s => s.Third)}");
}
