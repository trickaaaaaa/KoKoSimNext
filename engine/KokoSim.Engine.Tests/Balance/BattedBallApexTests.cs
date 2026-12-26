using KokoSim.Balance;
using KokoSim.Engine.Match.Fielding;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 打球の頂点（ApexHeightM）分布の回帰（issue #451・設計書01 §2⑥）。
/// 「フライがフライっぽく見えない＝エンジンが出す頂点が実物より低い」を是正した後、
/// 外野フライ（range≥70m）の頂点 p50 が実物オーダー（20m台）に入ることを固定する。
/// 3Dの絵は engine の ApexHeightM を忠実に写す（表示の誇張は不採用＝issue #451 C不採用）ので、
/// ここが緑＝絵のフライも高く上がる。
/// </summary>
public sealed class BattedBallApexTests
{
    private readonly ITestOutputHelper _out;

    public BattedBallApexTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// 捕られたファウルフライ（結果はアウト）は、フェアの内野フライ集計に混ざらず別の行に数える（issue #3035）。
    /// 直す前は FoulFlyOuts が無く、内野フライのアウトにファウルフライが混ざっていた。
    /// </summary>
    [Fact]
    public void FlyOutShape_CountsFoulFlyOutsSeparately_NotAsFairBattedBalls()
    {
        var p = AtBatSimulation.RunFlyOutShapeProfile(20000, 42UL, TestData.Find("coefficients.yaml"));
        _out.WriteLine(p.ToMarkdown());

        Assert.True(p.FoulFlyOuts >= 100, $"ファウルフライのアウトが少なすぎる: {p.FoulFlyOuts}");
        // フェアの内訳（アウトの種類の和）はフェア打球数を超えない。
        var fairOuts = p.InfieldFlyOuts + p.OutfieldFlyOuts + p.InfieldLinerOuts + p.OutfieldLinerOuts + p.GroundOuts;
        Assert.True(fairOuts <= p.BattedBalls);
        // 表に両方の行が出る。
        Assert.Contains("ファウルフライのアウト", p.ToMarkdown());
        Assert.Contains("外野ライナーのアウト", p.ToMarkdown());
    }

    /// <summary>
    /// 診断プローブの機構検証（軽量・非Heavy）。分類ごとの件数（ClassCounts）と距離帯ごとの
    /// フライ件数（FlyTotal）は別々に数えているので、取りこぼしがあればここで食い違う（issue #3069）。
    /// </summary>
    [Fact]
    public void ApexProfile_CountsAllClasses_AndFlyBandsMatchClassCount()
    {
        var p = AtBatSimulation.RunApexProfile(
            4000, 42UL, TestData.Find("coefficients.yaml"));
        _out.WriteLine(p.ToMarkdown());

        foreach (var c in new[] { BattedBallClass.Grounder, BattedBallClass.Bouncer, BattedBallClass.Liner, BattedBallClass.Fly })
            Assert.True(p.ClassCounts[(int)c] > 0, $"{c} が1件も観測されなかった");

        Assert.Equal(p.ClassCounts[(int)BattedBallClass.Fly], p.FlyTotal);
    }

    /// <summary>
    /// 外野フライ（range≥70m）の頂点 p50 が実物オーダー（20m台）に入る（issue #451 完了条件）。
    /// 母集団・解決経路は simulate と同一。data/coefficients.yaml を渡して回して固定する。
    /// </summary>
    [Theory]
    [Trait("Category", "Heavy")]
    [InlineData(42UL)]
    [InlineData(2024UL)]
    public void OutfieldFly_ApexP50_ReachesRealisticOrder(ulong seed)
    {
        var p = AtBatSimulation.RunApexProfile(
            30000, seed, TestData.Find("coefficients.yaml"));
        _out.WriteLine(p.ToMarkdown());

        const int Outfield = 2; // range≥70m
        var p50 = p.ApexQuantile(Outfield, 0.50);
        // 実測 p50=20.7m（seed 42/2024・30000打席）。上限30mは「高くなりすぎ」を見張る（issue #3069）
        Assert.True(p50 >= 20.0 && p50 <= 30.0,
            $"外野フライの頂点 p50 {p50:F1}m が実物オーダー（20〜30m）に入っていない（issue #451）");
    }
}
