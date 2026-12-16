namespace Lyntai.Tests.Memory.Corpus;

internal sealed record DreamGrade(int Supported, int Unsupported, bool Correct);

internal sealed record DreamTrial(string Question, int Repeat, string Answer, int Tokens, int Calls, double Milliseconds,
    bool Lookup, string[] Paths, bool First)
{
    public string[] Reached { get; init; } = [];
    public string[] Hits { get; init; } = [];
    public string[] OriginalHits { get; init; } = [];
    public string[] LookupHits { get; init; } = [];
    public int Extras { get; init; }
    internal double Density(DreamGrade grade) => grade.Supported * 1000d / Tokens;
    internal bool UsedNewEdge => Paths.Any(k => k is "reminds-of" or "learns-from" or "groups" or "refined-by" or "builds-on");
    internal bool UsefulPath(DreamGrade grade, DreamGrade without) =>
        grade.Correct && grade.Supported > 0 && !without.Correct && UsedNewEdge;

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
