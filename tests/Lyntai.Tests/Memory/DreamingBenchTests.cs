using Lyntai.Memory;
using Lyntai.Tests.Memory.Corpus;

namespace Lyntai.Tests.Memory;

public class DreamingBenchTests
{
    private static MemoryItem Line(string text, bool summary = false) =>
        new(new("graph", text), text, text, MemoryGrade.Associative, 1, 1, 0,
            summary ? new Dictionary<string, string> { ["dream.kind"] = "topic" } : null);

    [Fact]
    public async Task Reach_charges_each_opening_and_cannot_combine_incompatible_paths()
    {
        var left = Line("left", true);
        var right = Line("right", true);
        var start = new DreamContext([left, right]);
        Task<int> Count(string memory) => Task.FromResult(400 + (memory.Contains("witness") ? 100 : 0));
        Task<IReadOnlyList<MemoryItem>> Open(MemoryItem item) =>
            Task.FromResult<IReadOnlyList<MemoryItem>>([item, Line(item.Content + " witness")]);
        var options = await start.ReadingsAsync(Count, Open);
        Assert.Equal(3, options.Length);
        Assert.Equal(new[] { "left", "right" }, options[0]);
        Assert.Contains(options, x => x.Contains("left witness"));
        Assert.Contains(options, x => x.Contains("right witness"));
        Assert.DoesNotContain(options, x => x.Length > 3);
    }

    [Fact]
    public async Task A_citation_past_the_entry_or_token_limit_does_not_count()
    {
        var start = new DreamContext([Line("summary", true), Line("plain")]);
        var evidence = Enumerable.Range(1, 9).Select(n => Line("citation" + n)).ToArray();
        var options = await start.ReadingsAsync(_ => Task.FromResult(100), _ => Task.FromResult<IReadOnlyList<MemoryItem>>(evidence));
        Assert.Equal(10, options.Last().Length);
        Assert.DoesNotContain("citation9", options.Last());
        options = await start.ReadingsAsync(s => Task.FromResult(s.Contains("citation") ? 801 : 400),
            _ => Task.FromResult<IReadOnlyList<MemoryItem>>(evidence));
        Assert.Equal(new[] { "summary", "plain" }, Assert.Single(options));
    }

    [Fact]
    public void Reach_requires_a_valid_witness_in_one_reading_and_a_verdict_for_every_reading()
    {
        string[][] pages = [["first"], ["first", "source"]];
        Assert.Equal([false, true], DreamTrial.Reach(pages, [[1, 2], [0]]));
        Assert.Throws<InvalidDataException>(() => DreamTrial.Reach(pages, [[0, 2], [1]]));
        Assert.Throws<InvalidDataException>(() => DreamTrial.Reach(pages, [[0], [0, 1]]));
        Assert.Throws<InvalidDataException>(() => DreamTrial.Reach(pages, [[1, 1]]));
    }

    [Fact]
    public void Repeats_pair_once_per_question_and_a_path_needs_an_ablation_loss()
    {
        var answer = new DreamTrial("q", 0, "blue", 200, 2, 100, true, ["refined-by"], true);
        var hit = new DreamGrade(1, 0, true);
        var miss = new DreamGrade(0, 1, false);
        Assert.Equal(5, answer.Density(hit));
        Assert.False(answer.UsefulPath(hit, hit));
        Assert.True(answer.UsefulPath(hit, miss));
        Assert.False((answer with { Paths = ["groups", "learns-from"] }).UsefulPath(hit, miss));
        Assert.False((answer with { Paths = ["follows"] }).UsefulPath(hit, miss));
        Assert.False(answer.UsefulPath(new(0, 0, true), miss));
        var pairs = DreamTrial.Paired([(answer, hit), (answer with { Repeat = 1 }, miss)],
            [(answer with { Repeat = 1 }, miss), (answer, miss)]);
        Assert.Equal(2.5, Assert.Single(pairs));
        Assert.Throws<InvalidDataException>(() => DreamTrial.Paired([(answer, hit)], []));
    }
}
