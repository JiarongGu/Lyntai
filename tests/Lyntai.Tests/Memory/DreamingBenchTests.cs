using Lyntai.Memory;
using Lyntai.Tests.Memory.Corpus;

namespace Lyntai.Tests.Memory;

public class DreamingBenchTests
{
    private static MemoryItem Line(string text, bool summary = false) =>
        new(new("graph", text), text, text, MemoryGrade.Associative, 1, 1, 0,
            summary ? new Dictionary<string, string> { ["dream.kind"] = "topic" } : null);

    [Fact]
    public async Task The_reader_can_open_or_give_the_phrase_without_echoing_a_label()
    {
        var start = new DreamContext([Line("Blue drinks tea")]);
        var text = await start.DeliverAsync(s => Task.FromResult(s.Length));
        var prompt = start.Prompt(text, "Who drinks tea?", []);
        Assert.Contains("OPEN 2", prompt);
        Assert.DoesNotContain("ANSWER", prompt, StringComparison.Ordinal);
        Assert.Equal("Blue", DreamContext.Phrase(" Blue "));
        Assert.Equal("Blue", DreamContext.Phrase("Answer: Blue"));
    }

    [Theory]
    [InlineData("ANSWER")]
    [InlineData("Answer: ")]
    [InlineData(" **ANSWER**. ")]
    public void A_protocol_error_cannot_score_as_an_abstention_or_an_answer(string reply) =>
        Assert.Throws<InvalidDataException>(() => DreamContext.Phrase(reply));

    [Fact]
    public void An_answer_must_change_when_the_suspect_claim_is_removed_to_attribute_the_error()
    {
        var control = new DreamTrial("q", 0, "tea", 50, 1, 0, false, [], false);
        var wrong = control with { Answer = "soda and candy", Visible = ["[intuition] diet"] };
        Assert.True(wrong.ReliedOn("[intuition] diet", ["soda", "candy"], control));
        Assert.False(wrong.ReliedOn("[intuition] other", ["soda", "candy"], control));
        Assert.False(wrong.ReliedOn("[intuition] diet", ["soda", "candy"], control with { Answer = "soda" }));
        Assert.False(wrong.ReliedOn("[intuition] diet", ["soda", "candy"], control with { Question = "other" }));
    }

    [Fact]
    public void The_speaker_replay_requires_the_control_answer_as_well_as_the_control_page()
    {
        var control = new DreamTrial("q", 0, "tea", 50, 1, 0, false, [], false) { Visible = ["one", "two"] };
        Assert.True((control with { Milliseconds = 12 }).Restores(control));
        Assert.False((control with { Answer = "soda" }).Restores(control));
        Assert.False((control with { Visible = ["two", "one"] }).Restores(control));
    }

    [Fact]
    public void A_second_read_needs_a_new_witness_for_confirmation_and_valid_lines_for_corrections()
    {
        var results = DreamTrial.Audit([[1], [2], [1]], 3, [[2, 3, 1], [1, 1, 2, 3], [0, 1, 1]]);
        Assert.Equal([0, 1, 3], results);
        Assert.Throws<InvalidDataException>(() => DreamTrial.Audit([[1]], 3, [[0, 2, 4]]));
        Assert.Throws<InvalidDataException>(() => DreamTrial.Audit([[1]], 3, [[0, 2]]));
        Assert.Throws<InvalidDataException>(() => DreamTrial.Audit([[1]], 3, []));
    }

    [Fact]
    public void Agreement_requires_three_complete_generations_and_every_tolerance()
    {
        DreamPanel typical = new(300, 0.30, 0.60, 1.25);
        Assert.True(typical.Agrees([typical, typical, typical]));
        Assert.False(typical.Agrees([typical, typical]));
        foreach (var miss in new[] { typical with { Answers = 299 }, typical with { Accuracy = 0.37 },
                     typical with { Share = 0.53 }, typical with { Density = 1.51 } })
            Assert.False(typical.Agrees([typical, miss, typical]));
    }

    [Fact]
    public async Task The_reader_pays_for_the_visible_intuition_mark_on_every_request()
    {
        var start = new DreamContext([Line("[intuition] Shared scheduler", true) with
        {
            Metadata = new Dictionary<string, string> { ["dream.kind"] = "topic", ["dream.intuitionAt"] = "2026-12-17" },
        }]);
        Task<int> Count(string memory) => Task.FromResult(memory.Length);
        var first = await start.DeliverAsync(Count);
        Assert.Equal("[1] [intuition] Shared scheduler", first);
        Assert.Equal(first, await start.DeliverAsync(Count));
        Assert.Equal(first.Length * 2, start.Spent);
    }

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
    public void The_review_sample_balances_repeats_and_never_selects_by_answer()
    {
        var panel = (from n in Enumerable.Range(0, 150) from repeat in Enumerable.Range(0, 3)
                     select new DreamTrial($"question{n}", repeat, "blue", 40, 1, 100, false, [], false)).ToList();
        var sample = DreamTrial.Sample(panel);
        Assert.Equal(15, sample.DistinctBy(t => t.Question).Count());
        Assert.Equal([5, 5, 5], sample.GroupBy(t => t.Repeat).Select(g => g.Count()));
        Assert.Equal(sample.Select(t => (t.Question, t.Repeat)),
            DreamTrial.Sample(panel.AsEnumerable().Reverse().Select(t => t with { Answer = "unknown" }))
                .Select(t => (t.Question, t.Repeat)));
        Assert.Throws<InvalidDataException>(() => DreamTrial.Sample(panel.Where(t => t.Repeat == 1)));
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
