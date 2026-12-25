using KokoSim.Balance;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 春季大会の出場/辞退の比較測定（issue #1820・Balance CLI <c>spring-choice</c>）の骨組みの検査。
/// 数字の大きさは見ない（測定の結果は issue に貼る）。2条件の違いが「春に出るか」だけになっていること・決定論・対の差の計算を固定する。
/// </summary>
public class SpringChoiceSimulationTests
{
    private static readonly SpringChoiceSimulation.Options Small = new()
    {
        Years = 1, Careers = 1, Prefectures = new[] { "tottori" }, Seed = 7,
    };

    private static readonly Lazy<IReadOnlyList<SpringChoiceSimulation.CareerRun>> Runs =
        new(() => SpringChoiceSimulation.Run(Small));

    [Fact]
    public void DeclineArm_PlaysNoSpringAndIsUnseeded_EnterArmPlaysSpring()
    {
        var enter = Runs.Value.Single(r => r.Arm == SpringChoiceSimulation.Arm.Enter).Years[0];
        var decline = Runs.Value.Single(r => r.Arm == SpringChoiceSimulation.Arm.Decline).Years[0];
        var size = Runs.Value[0].FieldSize;

        Assert.True(enter.SpringGames >= 1);
        Assert.Equal(0, decline.SpringGames);
        Assert.False(decline.SpringRegional);
        // 辞退した自校は春の順位を持たない＝夏のシード序列の最後尾（SeedRanking）
        Assert.Equal(size, decline.SummerSeedRank);
        Assert.False(decline.SummerSeeded);
        // 春の大会に出た分だけ練習の週（倍率込み）が減る
        Assert.True(enter.PracticeWeeks < decline.PracticeWeeks);
    }

    [Fact]
    public void SameOptions_GiveSameResult()
    {
        var again = SpringChoiceSimulation.Run(Small);
        Assert.Equal(Runs.Value.Count, again.Count);
        for (var i = 0; i < again.Count; i++)
            Assert.Equal(Runs.Value[i].Years, again[i].Years);
    }

    [Fact]
    public void PrefectureWithSpringDistrictQualifier_IsRejected()
        => Assert.ThrowsAny<ArgumentException>(() => SpringChoiceSimulation.Run(Small with { Prefectures = new[] { "kanagawa" } }));

    [Fact]
    public void Paired_TakesMeanAndStdErrOfPairDifferences()
    {
        static SpringChoiceSimulation.CareerRun R(int career, SpringChoiceSimulation.Arm arm, double fame)
            => new("x", 10, career, arm, new[] { new SpringChoiceSimulation.YearRow { FameEnd = fame } });
        var runs = new[]
        {
            R(0, SpringChoiceSimulation.Arm.Enter, 12), R(0, SpringChoiceSimulation.Arm.Decline, 10),
            R(1, SpringChoiceSimulation.Arm.Enter, 14), R(1, SpringChoiceSimulation.Arm.Decline, 10),
        };
        var d = SpringChoiceSimulation.Paired(runs, r => r.Years[0].FameEnd);
        Assert.Equal(13, d.Enter, 9);
        Assert.Equal(10, d.Decline, 9);
        Assert.Equal(3, d.Diff, 9);
        // 差 2,4 → 標本標準偏差 √2 → 標準誤差 √2/√2 = 1
        Assert.Equal(1, d.StdErr, 9);
        Assert.Equal(2, d.N);
    }
}
