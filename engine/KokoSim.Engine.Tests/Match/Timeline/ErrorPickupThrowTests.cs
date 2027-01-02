using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// こぼれ球を拾った後の送球（issue #809・表示専用）。
/// ・拾った時点でまだ走っている走者がいる → 最初の送球は先頭走者の向かう塁へ（投手ではない）。
///   セーフの走者なので、球は走者の到達より後に着く（判定と矛盾させない）
/// ・投手へ返すのは全走者が止まってから（受け手が持ち直した後）
/// ・全員止まっていれば従来どおり投手へ（投手不在なら二塁へ）
/// </summary>
public sealed class ErrorPickupThrowTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly TimelinePoint Mound = new(0, 18.44);

    private static PlayTimeline Build(FieldingPlay play)
        => TimelineBuilder.BuildBattedBall(
            play, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

    private static TimelinePoint Base(string name) => name switch
    {
        "first" => new TimelinePoint(Field.FirstBase.X, Field.FirstBase.Z),
        "second" => new TimelinePoint(Field.SecondBase.X, Field.SecondBase.Z),
        _ => new TimelinePoint(Field.ThirdBase.X, Field.ThirdBase.Z),
    };

    private static double Dist(TimelinePoint a, TimelinePoint b)
        => System.Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static FieldingPlay ShortstopBobble()
        => FieldingPlayFixtures.InfieldGrounder(FieldPosition.Shortstop, result: BattedBallResult.Error)
            with { ErrorKind = FieldingErrorKind.Catch };

    [Fact]
    public void BatterStillRunning_FirstThrowGoesToFirst_ThenBackToThePitcherAfterEveryoneStops()
    {
        var play = ShortstopBobble();
        var before = Build(play);
        var pick = before.ErrorPickupAt!.Value;
        var batterArrive = before.Runners.First(r => r.Label == "打").T1;
        Assert.True(batterArrive > pick, "前提: 拾った時点で打者はまだ一塁へ走っている");

        var tl = TimelineBuilder.AppendErrorReturnThrow(before, play, Field);
        var added = tl.Ball.Skip(before.Ball.Count).ToList();
        Assert.Equal(2, added.Count);

        var toFirst = added[0];
        Assert.Equal("first", toFirst.ToBase);
        Assert.Equal(FieldPosition.FirstBase, toFirst.ToRole);
        Assert.NotEqual(FieldPosition.Pitcher, toFirst.ToRole);
        Assert.True(toFirst.T0 >= pick, "拾う前に投げている");
        Assert.True(toFirst.T1 > batterArrive, "セーフの打者より先に球が着いている（判定と矛盾）");

        var back = added[1];
        Assert.Equal(FieldPosition.Pitcher, back.ToRole);
        Assert.True(Dist(back.To, Mound) < 1.0);
        Assert.Equal(0.0, Dist(back.From, Base("first")), 6);
        var allStopped = tl.Runners.Max(r => r.T1);
        Assert.True(back.T0 > allStopped, $"走者が止まる前（{allStopped:F2}s）に投手へ返している（{back.T0:F2}s）");
        Assert.True(back.T0 > toFirst.T1, "受け手が捕る前に投げ返している");
        Assert.True(tl.Duration >= back.T1);
    }

    /// <summary>先の塁へ走っている走者がいれば、その塁（いちばん先）へ投げる。</summary>
    [Fact]
    public void LeadRunnerHeadingToThird_FirstThrowGoesToThird()
    {
        var play = ShortstopBobble();
        var before = Build(play);
        var pick = before.ErrorPickupAt!.Value;
        var runner = new RunnerLeg
        {
            Label = "走1", T0 = TimelineBuilder.ContactAt + 0.1, T1 = pick + 1.5,
            From = Base("second"), To = Base("third"),
        };
        before = before with { Runners = before.Runners.Append(runner).ToList() };

        var tl = TimelineBuilder.AppendErrorReturnThrow(before, play, Field);
        var first = tl.Ball.Skip(before.Ball.Count).First();
        Assert.Equal("third", first.ToBase);
        Assert.True(first.T1 > runner.T1, "セーフの走者より先に球が着いている");
        var back = tl.Ball.Skip(before.Ball.Count).Last();
        Assert.True(back.T0 > tl.Runners.Max(r => r.T1), "走者が止まる前に投手へ返している");
    }

    /// <summary>
    /// 走者が着くのが遅いとき（球のほうが先に着いてしまう）、遅らせる分は<b>投げ始め</b>で取る。
    /// T0 を据え置いて T1 だけ遅らせると、遅れた分まで飛ぶ時間になり3Dの送球が高い山なりになる（issue #1748）。
    /// </summary>
    [Fact]
    public void LateLeadRunner_DelayGoesIntoTheRelease_NotIntoTheFlight()
    {
        var play = ShortstopBobble();
        var before = Build(play);
        var pick = before.ErrorPickupAt!.Value;
        var runner = new RunnerLeg
        {
            Label = "走1", T0 = TimelineBuilder.ContactAt + 0.1, T1 = pick + 5.0,
            From = Base("second"), To = Base("third"),
        };
        before = before with { Runners = before.Runners.Append(runner).ToList() };

        var tl = TimelineBuilder.AppendErrorReturnThrow(before, play, Field);
        var toThird = tl.Ball.Skip(before.Ball.Count).First();
        Assert.Equal("third", toThird.ToBase);

        var physicalFlight = Dist(toThird.From, toThird.To) / play.FielderThrowSpeedMps!.Value;
        Assert.Equal(physicalFlight, toThird.T1 - toThird.T0, 3);
        Assert.True(toThird.T1 > runner.T1, "セーフの走者より先に球が着いている");
        Assert.True(toThird.T0 > pick + 1.0, "遅れた分を投げ始めへ回していない（拾ってすぐ投げて浮かせている）");
        Assert.True(KokoSim.Engine.Match.Timeline.Playback.EndpointBallSegment.ThrowRiseM(toThird.T1 - toThird.T0) < 3.0, "送球の山が高すぎる");
    }

    /// <summary>
    /// 拾い直せず確定した捕球ミス（issue #1733）: 判定は「拾い直し＋握り替え・もたつき＋飛翔」でも一塁が間に合わないと決めている。
    /// 絵の先の塁への送球も、判定が払った手間ぶん構えてから投げる（拾った直後に投げて、一塁なら間に合って見える絵にしない）。
    /// </summary>
    [Fact]
    public void UnrecoveredCatchError_ThrowStartsAfterTheHandlingTheVerdictPaid()
    {
        const double handling = 1.1;
        var play = ShortstopBobble() with { CatchErrorHandlingSeconds = handling };
        var before = Build(play);
        var pick = before.ErrorPickupAt!.Value;
        var runner = new RunnerLeg
        {
            Label = "走1", T0 = TimelineBuilder.ContactAt + 0.1, T1 = pick + 1.5,
            From = Base("first"), To = Base("second"),
        };
        before = before with { Runners = before.Runners.Append(runner).ToList() };

        var tl = TimelineBuilder.AppendErrorReturnThrow(before, play, Field);
        var toLead = tl.Ball.Skip(before.Ball.Count).First();
        Assert.Equal("second", toLead.ToBase);
        Assert.True(toLead.T0 >= pick + handling - 1e-9, $"手間ぶん構えずに投げている（T0={toLead.T0:F2} < {pick + handling:F2}）");

        // 同じ手間のあとに一塁へ投げた場合の到達は、判定で「間に合わない」と決まった打者の到達より後になる
        var toFirstArrive = pick + handling + Dist(before.ErrorPickupPoint!.Value, Base("first")) / play.FielderThrowSpeedMps!.Value;
        var batterArrive = before.Runners.First(l => l.Label == "打").T1;
        Assert.True(toFirstArrive > batterArrive, $"前提: 手間ぶん払った一塁送球は打者の到達に間に合わない（送球{toFirstArrive:F2} 打者{batterArrive:F2}）");
    }

    /// <summary>手間が無い（判定がお手玉の回収レースを持たない失策）なら、判定の握り替えと同じ間を置いて投げる（0.25秒だと投げる動きが間に合わない・issue #3641）。</summary>
    [Fact]
    public void ErrorWithoutHandling_TakesAnOrdinaryTransfer()
    {
        var play = ShortstopBobble();
        var before = Build(play);
        var pick = before.ErrorPickupAt!.Value;
        var runner = new RunnerLeg
        {
            Label = "走1", T0 = TimelineBuilder.ContactAt + 0.1, T1 = pick + 0.3,
            From = Base("second"), To = Base("third"),
        };
        before = before with { Runners = before.Runners.Append(runner).ToList() };

        var tl = TimelineBuilder.AppendErrorReturnThrow(before, play, Field);
        var toThird = tl.Ball.Skip(before.Ball.Count).First();
        Assert.Equal(pick + new FieldingCoefficients().ThrowTransferSeconds, toThird.T0, 6);
    }

    /// <summary>拾った時点で全員止まっている → 従来どおり1本で投手へ返す。</summary>
    [Fact]
    public void EveryoneAlreadyStopped_SingleThrowToThePitcher()
    {
        var play = ShortstopBobble();
        var before = Build(play);
        var pick = before.ErrorPickupAt!.Value;
        // 打者が拾う前に一塁へ着いていた形（駆け抜けも含めて止まっている）
        before = before with
        {
            Runners = before.Runners.Select(r => r with { T0 = System.Math.Min(r.T0, pick - 1.0), T1 = System.Math.Min(r.T1, pick - 0.5) }).ToList(),
        };

        var tl = TimelineBuilder.AppendErrorReturnThrow(before, play, Field);
        var added = tl.Ball.Skip(before.Ball.Count).ToList();
        var only = Assert.Single(added);
        Assert.Equal(FieldPosition.Pitcher, only.ToRole);
        Assert.True(only.T0 >= pick);
    }
}
