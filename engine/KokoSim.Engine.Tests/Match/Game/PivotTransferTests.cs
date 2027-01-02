using System;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 併殺で二塁に入った野手が、受けてから一塁へ投げるまでの秒（オーナー指摘 2027-01-02「うまい内野手は、取ってからもっと素早く投げる」）。
/// うまさの効き方は内野ゴロ→一塁と同じ。うまい選手は日本のプロの試合（約0.6秒）まで速くなる。
/// </summary>
public sealed class PivotTransferTests
{
    private static readonly BaserunningCoefficients C = new();

    /// <summary>送球の経路の式を通した後の、受けてから投げるまでの秒。</summary>
    private static double Hold(int transfer)
    {
        var s = new HomePlaySituation(FieldGeometryOf().SecondBase, 0.0, 33.0, transfer);
        return HomePlayResolver.ResolveThrowPath(s, FieldGeometryOf().FirstBase, C, C.PivotTransferOverrideSeconds(transfer)).ReleaseAtSeconds;
    }

    private static FieldGeometry FieldGeometryOf() => new();

    [Fact]
    public void AnAverageFielder_TakesTheSameTimeAsBefore()
        => Assert.Equal(C.DoublePlayPivotTransferSeconds, Hold(50), 12);

    [Theory]
    [InlineData(40)]
    [InlineData(45)]
    [InlineData(55)]
    [InlineData(60)]
    public void HisHands_ScaleLikeTheInfieldGrounderThrow(int transfer)
    {
        var infield = new FieldingCoefficients();
        Assert.Equal(infield.InfieldTransferFieldingSlope, C.DoublePlayPivotTransferFieldingSlope, 12);
        Assert.Equal(C.DoublePlayPivotTransferSeconds * (1.0 - (transfer - 50) * infield.InfieldTransferFieldingSlope), Hold(transfer), 9);
    }

    [Fact]
    public void TheBestHands_StopAtAProsTurn()
    {
        // プロの試合の6-4-3・4-6-3を読むと、受けてから離すまで約0.6秒
        Assert.InRange(Hold(99), 0.57, 0.63);
        Assert.Equal(Hold(99), Hold(70), 9);
    }

    /// <summary>試合の中でも、二塁に入った選手がうまいほど速く投げる（判定と絵が同じ秒を使う）。一塁セーフに合わせて待つ場面を除くため、併殺だけを見る。</summary>
    [Fact]
    public void InGames_BetterMiddleInfieldersTurnItFaster()
    {
        double Median(double strength)
        {
            var holds = new System.Collections.Generic.List<double>();
            for (ulong g = 1; g <= 60; g++)
            {
                var rng = new Xoshiro256Random(64300 + g);
                var r = GameEngine.Play(StrengthTeamFactory.Create(strength, "A", rng), StrengthTeamFactory.Create(strength, "B", rng), new GameContext { CaptureTimelines = true }, rng);
                foreach (var tl in r.Log.Select(e => e.Timeline).Where(t => t is not null))
                {
                    var th = tl!.Ball.Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).ToList();
                    var k = th.FindIndex(x => x.ToBase == "second" && x.ToRole is FieldPosition.SecondBase or FieldPosition.Shortstop);
                    if (k < 0 || k + 1 >= th.Count || th[k + 1].ToBase != "first" || th[k + 1].FromRole != th[k].ToRole || tl.Judgements.Count(j => j.Kind == JudgementKind.Out) < 2) continue;
                    holds.Add(th[k + 1].T0 - th[k].T1);
                }
            }
            Assert.True(holds.Count >= 20, $"強さ{strength}の併殺が {holds.Count} 件（検査が空振り）");
            Assert.True(holds.Min() >= 0.44, $"受けてから投げるまで {holds.Min():F2} 秒＝持ち替えが見えない");
            holds.Sort(); return holds[holds.Count / 2];
        }
        double weak = Median(30), strong = Median(75);
        Assert.True(weak - strong > 0.15, $"弱い学校 {weak:F2} 秒・強い学校 {strong:F2} 秒");
    }
}
