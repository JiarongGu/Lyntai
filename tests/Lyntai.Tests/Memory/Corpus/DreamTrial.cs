using Lyntai.Memory;

namespace Lyntai.Tests.Memory.Corpus;

// The reader and the reachability check pay for exactly the same numbered blocks, including repeats.
internal sealed class DreamContext(IReadOnlyList<MemoryItem> initial)
{
    internal List<MemoryItem> Seen { get; } = [.. initial];
    internal HashSet<MemoryRef> Extras { get; } = [];
    internal int Spent { get; private set; }
    internal int Calls { get; private set; }
    internal bool CanOpen { get; private set; }

    internal void Append(IEnumerable<MemoryItem> incoming, bool extra)
    {
        foreach (var item in incoming)
        {
            if (!extra && Extras.Remove(item.Reference)) Seen.RemoveAll(s => s.Reference == item.Reference);
            if (Seen.Any(s => s.Reference == item.Reference)) continue;
            if (extra ? Extras.Count >= 4 : Seen.Count - Extras.Count >= 10) break;
            if (extra) Extras.Add(item.Reference);
            Seen.Add(item);
        }
    }

    internal async Task<string> DeliverAsync(Func<string, Task<int>> count)
    {
        string Label(MemoryItem item)
        {
            if (item.Metadata?.ContainsKey("dream.intuitionAt") == true) return "";
            if (item.Metadata?.ContainsKey("dream.kind") == true) return "(refinement) ";
            return Extras.Contains(item.Reference) ? "(linked original) " : "";
        }
        while (Seen.Count > 0)
        {
            var memory = string.Join('\n', Seen.Select((s, i) => $"[{i + 1}] {Label(s)}{s.Content}"));
            var tokens = await count(memory);
            if (tokens <= 0) throw new InvalidDataException("No memory delivered.");
            if (tokens + Spent <= 1200)
            {
                Spent += tokens;
                Calls++;
                CanOpen = Calls < 3 && Spent + tokens + 20 <= 1200 && Seen.Count - Extras.Count < 10;
                return memory;
            }
            var trim = Seen.FindLastIndex(i => Extras.Contains(i.Reference));
            if (trim < 0) trim = Seen.Count - 1;
            Extras.Remove(Seen[trim].Reference);
            Seen.RemoveAt(trim);
        }
        throw new InvalidDataException("No memory fits.");
    }

    internal async Task<string[][]> ReadingsAsync(Func<string, Task<int>> count,
        Func<MemoryItem, Task<IReadOnlyList<MemoryItem>>> citations)
    {
        var readings = new List<string[]>();
        async Task Visit(DreamContext path, MemoryRef? opened)
        {
            await path.DeliverAsync(count);
            var text = path.Seen.Select(i => i.Content!).ToArray();
            if (!readings.Any(r => r.SequenceEqual(text))) readings.Add(text);
            if (!path.CanOpen) return;
            foreach (var seed in path.Seen)
            {
                if (seed.Reference == opened || seed.Metadata?.ContainsKey("dream.kind") != true) continue;
                var next = new DreamContext(path.Seen) { Calls = path.Calls, Spent = path.Spent };
                next.Append(await citations(seed), false);
                if (next.Seen.Count > path.Seen.Count) await Visit(next, seed.Reference);
            }
        }
        await Visit(new(initial), null);
        return [.. readings];
    }
}

internal sealed record DreamGrade(int Supported, int Unsupported, bool Correct);

internal sealed record DreamTrial(string Question, int Repeat, string Answer, int Tokens, int Calls, double Milliseconds,
    bool Lookup, string[] Paths, bool First)
{
    public string[] Reached { get; init; } = [];
    public string[] Hits { get; init; } = [];
    public string[] LookupHits { get; init; } = [];
    public string[][] LookupReadings { get; init; } = [];
    public string[][] WanderReadings { get; init; } = [];
    public int Extras { get; init; }
    internal double Density(DreamGrade grade) => grade.Supported * 1000d / Tokens;

    internal static List<DreamTrial> Sample(IEnumerable<DreamTrial> combined)
    {
        var byQuestion = combined.ToLookup(t => t.Question);
        var questions = byQuestion.OrderBy(g => MemoryContentKey.Of(g.Key), StringComparer.Ordinal).Take(15).ToList();
        if (questions.Count != 15 || questions.Any(g => !g.Select(t => t.Repeat).Order().SequenceEqual([0, 1, 2])))
            throw new InvalidDataException("Incomplete review sample.");
        return [.. questions.Select((g, i) => g.Single(t => t.Repeat == i % 3))];
    }

    internal bool UsedNewEdge => Paths.Any(k => k is "reminds-of" or "refined-by" or "builds-on");
    internal bool UsefulPath(DreamGrade grade, DreamGrade without) =>
        grade.Correct && grade.Supported > 0 && !without.Correct && UsedNewEdge;

    internal static bool[] Reach(string[][] pages, int[][] scores)
    {
        var ordered = scores.OrderBy(s => s.FirstOrDefault()).ToArray();
        if (ordered.Length != pages.Length || ordered.Where((s, i) => s.Length == 0 || s[0] != i ||
                s.Skip(1).Any(line => line < 1 || line > pages[i].Length)).Any())
            throw new InvalidDataException("Missing reading or invalid witness.");
        return [.. ordered.Select(s => s.Length > 1)];
    }

    internal static double[] Paired(IEnumerable<(DreamTrial Trial, DreamGrade Grade)> arm,
        IEnumerable<(DreamTrial Trial, DreamGrade Grade)> control)
    {
        var matches = control.ToDictionary(p => (p.Trial.Question, p.Trial.Repeat), p => p.Trial.Density(p.Grade));
        var differences = new List<(string Question, double Delta)>();
        foreach (var (trial, grade) in arm)
        {
            if (!matches.Remove((trial.Question, trial.Repeat), out var basis)) throw new InvalidDataException("Missing pair.");
            differences.Add((trial.Question, trial.Density(grade) - basis));
        }
        if (matches.Count != 0) throw new InvalidDataException("Missing control.");
        return [.. differences.GroupBy(p => p.Question).Select(g => g.Average(p => p.Delta))];
    }
}
