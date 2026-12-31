using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// issue #1841: スクイズで守備が本塁へ投げたとき、絵は判定どおり本塁の勝負（送球・タッチ・アウト／セーフ）を描く。
/// 一塁へは投げない・「封殺」の言葉を出さない・走者の出足は判定の SqueezeThirdRunnerStartDelaySeconds。
/// </summary>
public sealed class SqueezeHomeThrowTimelineTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static readonly IReadOnlyList<Fielder> Fielders = Field.StandardAlignment();

    private static BuntResolver.BuntFielding PitcherFielding() => new(
        FieldPosition.Pitcher,
        new HomePlaySituation(new Vector3D(-4, 0, 8), 0.9, C.BuntFielderThrowSpeedMps),
        LaunchSpeedMps: 4.0, LaunchBearingDeg: -8.0);

    private static PlayTimeline Build(BuntResult result, Player runner, bool scored, BuntResolver.BuntFielding? fielding = null)
        => TimelineBuilder.BuildBunt(
            new Player { Name = "打者", Speed = 60, Bunt = 70 }, Fielders, result,
            null, null, runner, null, null, scored ? null : runner, C, Field, isSqueeze: true,
            fielding: fielding ?? PitcherFielding(), homeThrow: true);

    private static BallSegment HomeThrow(PlayTimeline tl) =>
        tl.Ball.Single(b => b.Kind is BallSegmentKind.Throw or BallSegmentKind.Carry && b.ToBase == "home");

    [Theory]
    [InlineData(BuntResult.FieldersChoice, "野選")]
    [InlineData(BuntResult.InfieldHit, "内野安打")]
    public void HomeThrow_Safe_ThrowsHomeNotFirst_RunnerArrivesBeforeTheBall(BuntResult result, string word)
    {
        var runner = new Player { Name = "三塁走者", Speed = 40, Baserunning = 40 };
        var tl = Build(result, runner, scored: true);

        var home = HomeThrow(tl);
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        var leg = tl.Runners.Single(r => r.Label == "走3");
        Assert.True(Near(leg.To, new TimelinePoint(0, 0)), "三塁走者が本塁へ向かっていない");
        Assert.False(leg.OutAtEnd);
        Assert.False(leg.Force, "本塁のタッチプレーなのにフォース扱い");
        Assert.True(leg.T1 < home.T1, "セーフなのに送球が走者より先に本塁へ着いている");
        Assert.Equal(word, tl.Result);
        Assert.DoesNotContain(tl.Judgements, j => j.Kind == JudgementKind.Out);
        Assert.DoesNotContain("封殺", tl.Result);
        Assert.DoesNotContain(tl.Captions, cap => cap.Text.Contains("封殺"));
        Assert.Contains(tl.Captions, cap => cap.Text.Contains("生還") && cap.Text.Contains(word));
        // 打者走者は一塁へ走って生きる。
        var batterLeg = tl.Runners.Single(r => r.Label == "打");
        Assert.False(batterLeg.OutAtEnd);
        Assert.True(Near(batterLeg.To, new TimelinePoint(Field.FirstBase.X, Field.FirstBase.Z)));
    }

    [Fact]
    public void HomeThrow_Out_TagsAtHome_BallArrivesBeforeTheRunner_NoForceWording()
    {
        var runner = new Player { Name = "三塁走者", Speed = 40, Baserunning = 40 };
        var tl = Build(BuntResult.ForceOutAtHome, runner, scored: false);

        var home = HomeThrow(tl);
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        var leg = tl.Runners.Single(r => r.Label == "走3");
        Assert.True(leg.OutAtEnd);
        Assert.False(leg.Force, "三塁だけのスクイズはフォースではなくタッチプレー");
        Assert.True(home.T1 < leg.T1, "アウトなのに走者のほうが送球より先に本塁へ着いている");
        Assert.Contains(tl.Judgements, j => j.Label == "走3" && j.Kind == JudgementKind.Out);
        Assert.DoesNotContain("封殺", tl.Result);
        Assert.DoesNotContain(tl.Captions, cap => cap.Text.Contains("封殺"));
        Assert.Contains(tl.Captions, cap => cap.Text.Contains("タッチアウト"));
        Assert.Equal(leg.T1, tl.ResolvedAt);
    }

    /// <summary>
    /// スクイズのタッチプレーは、判定が使ったタッチの秒を送球に載せる＝守備ビューが本塁のクロスプレーの芝居とカメラで見せる印（issue #3537）。
    /// 満塁の封殺は踏むだけなので載せない。
    /// </summary>
    [Fact]
    public void HomeThrow_CarriesTheTagSeconds_ButTheForceOutDoesNot()
    {
        var runner = new Player { Name = "三塁走者", Speed = 40, Baserunning = 40 };
        Assert.Equal(C.HomeTagSeconds, HomeThrow(Build(BuntResult.ForceOutAtHome, runner, scored: false)).TagSeconds);
        Assert.Equal(C.HomeTagSeconds, HomeThrow(Build(BuntResult.FieldersChoice, runner, scored: true)).TagSeconds);
        var force = TimelineBuilder.BuildBunt(
            new Player { Name = "打者", Speed = 60, Bunt = 70 }, Fielders, BuntResult.ForceOutAtHome,
            new Player(), new Player(), runner, null, null, null, C, Field, fielding: PitcherFielding());
        Assert.Null(HomeThrow(force).TagSeconds);
    }

    [Fact]
    public void HomeThrow_RunnerStartsWithTheJudgementsSqueezeDelay_NotTheForceBuntDelay()
    {
        // 判定（SqueezeResolver）は SqueezeThirdRunnerStartDelaySeconds で走者の秒を引く。絵も同じ秒で出す
        // （満塁封殺の BuntForceR3StartDelaySeconds を使うと、同じ走者でも到達が 0.10s ずれる）。
        var runner = new Player { Name = "三塁走者", Speed = 40, Baserunning = 40 };
        var tl = Build(BuntResult.FieldersChoice, runner, scored: true);
        var leg = tl.Runners.Single(r => r.Label == "走3");
        var expected = TimelineBuilder.ContactAt
            + HomePlayResolver.RunnerTimeSeconds(runner, 3, 4, Field, C, C.SqueezeThirdRunnerStartDelaySeconds);
        Assert.Equal(expected, leg.T1, 6);
    }

    [Fact]
    public void HomeThrow_CatcherFielded_CarriesTheBallToThePlate()
    {
        var runner = new Player { Name = "三塁走者", Speed = 40, Baserunning = 40 };
        var catcherFielding = new BuntResolver.BuntFielding(
            FieldPosition.Catcher,
            new HomePlaySituation(new Vector3D(0, 0, 1.5), 0.6, C.BuntFielderThrowSpeedMps),
            LaunchSpeedMps: 3.0, LaunchBearingDeg: 0.0);
        var tl = Build(BuntResult.ForceOutAtHome, runner, scored: false, catcherFielding);

        Assert.Contains(tl.Ball, b => b.Kind == BallSegmentKind.Carry && b.ToBase == "home");
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Single(tl.Runners, r => r.Label == "走3" && r.OutAtEnd && !r.Force);
    }

    [Fact]
    public void FullBasesForceAtHome_StillDrawsTheForceOut()
    {
        // 満塁の本当の封殺（homeThrow=false の ForceOutAtHome）の絵は今のまま。
        var r3 = new Player { Name = "三塁走者", Speed = 40, Baserunning = 40 };
        var tl = TimelineBuilder.BuildBunt(
            new Player { Name = "打者", Speed = 60, Bunt = 70 }, Fielders, BuntResult.ForceOutAtHome,
            new Player(), new Player(), r3, null, null, null, C, Field, fielding: PitcherFielding());
        Assert.Equal("本塁封殺", tl.Result);
        Assert.Single(tl.Runners, r => r.Label == "走3" && r.OutAtEnd && r.Force);
        Assert.Contains(tl.Captions, cap => cap.Text.Contains("封殺"));
    }

    [Theory]
    [InlineData(BuntResult.ForceOutAtSecond, "二塁封殺")]
    [InlineData(BuntResult.ForceOutAtThird, "三塁封殺")]
    [InlineData(BuntResult.ForceOutAtHome, "本塁封殺")]
    public void BuntForceOut_ResultName_IsTheBaseWhereTheRunnerWasForced(BuntResult result, string word)
    {
        // issue #2999: 結果名は走者の元の塁でなく、封殺した塁で呼ぶ（BuntResult の列挙の説明と同じ）。
        var r1 = new Player { Name = "一塁走者", Speed = 40, Baserunning = 40 };
        var r2 = new Player { Name = "二塁走者", Speed = 40, Baserunning = 40 };
        var r3 = new Player { Name = "三塁走者", Speed = 40, Baserunning = 40 };
        var tl = TimelineBuilder.BuildBunt(
            new Player { Name = "打者", Speed = 60, Bunt = 70 }, Fielders, result,
            r1, result == BuntResult.ForceOutAtSecond ? null : r2, result == BuntResult.ForceOutAtHome ? r3 : null,
            null, null, null, C, Field, fielding: PitcherFielding());
        Assert.Equal(word, tl.Result);
    }

    /// <summary>判定（SqueezeResolver）が本塁へ投げた全打球で、絵が判定の勝敗どおりになる（判定＝絵）。</summary>
    [Fact]
    public void ResolvedSqueezes_WhenThrewHome_PictureAgreesWithTheVerdict()
    {
        var rng = new Xoshiro256Random(1841);
        var fieldingCoeff = new FieldingCoefficients();
        var sawOut = false;
        var sawSafe = false;
        var sawFirstThrowWhenNotHome = false;
        for (var i = 0; i < 12000 && !(sawOut && sawSafe && sawFirstThrowWhenNotHome); i++)
        {
            var runner = new Player { Name = "三塁走者", Baserunning = 1, Speed = 1 };
            var batter = new Player { Name = "打者", Bunt = 70, Speed = 50 };
            var o = SqueezeResolver.Resolve(batter, runner, PitcherAttributes.LeagueAverage, 0.0, 0.0,
                null, null, Field, Fielders, fieldingCoeff, 0.0, C, rng);
            if (o.BuntFielding is null) continue;
            var scored = !o.RunnerOut;
            var tl = TimelineBuilder.BuildBunt(
                batter, Fielders, o.Bunt, null, null, runner, null, null, scored ? null : runner, C, Field,
                isSqueeze: true, fielding: o.BuntFielding, homeThrow: o.ThrewHome);
            if (!o.ThrewHome)
            {
                if (o.Bunt is BuntResult.SacrificeSuccess or BuntResult.InfieldHit)
                {
                    Assert.DoesNotContain(tl.Ball, b => b.ToBase == "home");
                    sawFirstThrowWhenNotHome = true;
                }
                continue;
            }

            Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
            Assert.DoesNotContain("封殺", tl.Result);
            var leg = tl.Runners.Single(r => r.Label == "走3");
            var home = HomeThrow(tl);
            if (o.RunnerOut)
            {
                Assert.True(leg.OutAtEnd);
                Assert.True(home.T1 < leg.T1);
                sawOut = true;
            }
            else
            {
                Assert.False(leg.OutAtEnd);
                Assert.True(leg.T1 < home.T1);
                sawSafe = true;
            }
        }
        Assert.True(sawOut, "本塁でアウトの場面が出なかった");
        Assert.True(sawSafe, "本塁へ投げてセーフの場面が出なかった");
        Assert.True(sawFirstThrowWhenNotHome, "一塁側の処理の場面が出なかった");
    }

    private static bool Near(TimelinePoint a, TimelinePoint b) =>
        System.Math.Abs(a.X - b.X) < 0.05 && System.Math.Abs(a.Z - b.Z) < 0.05;
}
