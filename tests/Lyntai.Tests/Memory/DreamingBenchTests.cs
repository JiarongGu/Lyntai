using Lyntai.Tests.Memory.Corpus;

namespace Lyntai.Tests.Memory;

public class DreamingBenchTests
{
    [Fact]
    public void Repeats_pair_once_per_question_and_a_path_needs_an_ablation_loss()
    {
        var answer = new DreamTrial("q", 0, "blue", 200, 2, 100, true, ["refined-by"], true);
        var hit = new DreamGrade(1, 0, true);
        var miss = new DreamGrade(0, 1, false);
        Assert.Equal(5, answer.Density(hit));
        Assert.False(answer.UsefulPath(hit, hit));
        Assert.True(answer.UsefulPath(hit, miss));
        Assert.False((answer with { Paths = ["follows"] }).UsefulPath(hit, miss));
        Assert.False(answer.UsefulPath(new(0, 0, true), miss));
        var pairs = DreamTrial.Paired([(answer, hit), (answer with { Repeat = 1 }, miss)],
            [(answer with { Repeat = 1 }, miss), (answer, miss)]);
        Assert.Equal(2.5, Assert.Single(pairs));
        Assert.Throws<InvalidDataException>(() => DreamTrial.Paired([(answer, hit)], []));
    }
}
