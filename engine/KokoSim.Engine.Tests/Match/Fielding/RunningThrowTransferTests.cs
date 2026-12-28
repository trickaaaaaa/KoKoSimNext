using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 走りながら一塁へ投げる場面（issue #3288）。三塁手・遊撃手がボテボテのゴロへ突っ込んで捕ったときだけ、
/// 守備の上手い選手ほど捕ってから投げるまでを詰める（オーナー承認 2026-12-26 の表）。
/// 守備力50以下・ほかの場面の秒は変えない。印（<see cref="FieldingPlay.RunningThrow"/>）は再生データまで届く。
/// </summary>
public sealed class RunningThrowTransferTests
{
    private readonly ITestOutputHelper _out;
    public RunningThrowTransferTests(ITestOutputHelper output) => _out = output;

    private static readonly AbilityEffectCoefficients Effect = new();
    private static readonly FieldGeometry Field = new();
    private static readonly Aerodynamics Aero = new();
    private static readonly FieldingCoefficients Coeff = new();

    /// <summary>走りながら投げる場面の専用倍率を切った係数（＝この issue の前と同じ握り替え）。</summary>
    private static readonly FieldingCoefficients Before = new()
    {
        RunningThrowTransferFieldingSlope = new FieldingCoefficients().InfieldTransferFieldingSlope,
        RunningThrowTransferFactorMin = new FieldingCoefficients().InfieldTransferFactorMin,
    };

    /// <summary>表示の守備力の野手（効きの入口を通した値・不変条件#1）。</summary>
    private static FielderAttributes Display(int fielding, FieldPosition pos = FieldPosition.Shortstop)
        => new Player { Name = "x", Position = pos, Fielding = fielding }.ToFielder(Effect);

    /// <summary>捕ってから投げるまでの平均[s]＝構え直し＋握り替え＋もたつきの平均（頭打ちつき指数分布の平均）。</summary>
    private static double MeanHold(FielderAttributes a, bool runningThrow)
    {
        var transfer = Coeff.ThrowTransferSeconds * FieldingResolver.TransferHandFactor(a, runningThrow, Coeff);
        var f = a.FieldingFactor(Coeff.InfieldHandleJitterFieldingSlope, Coeff.InfieldHandleJitterFactorMin);
        var m = Coeff.InfieldHandleJitterMeanSeconds * f;
        var cap = Coeff.InfieldHandleJitterMeanSeconds * Coeff.InfieldHandleJitterMaxFactor * Math.Max(1.0, f);
        var jitter = m * (1.0 - Math.Exp(-cap / m));   // E[min(X, cap)]・X は平均 m の指数分布
        return Coeff.InfieldPlayOverheadSeconds + transfer + jitter;
    }

    [Theory]
    [InlineData(20, 1.07)]
    [InlineData(50, 0.82)]
    [InlineData(70, 0.60)]
    [InlineData(80, 0.50)]
    [InlineData(90, 0.43)]
    [InlineData(99, 0.38)]
    public void MeanHold_MatchesApprovedTable(int display, double expected)
    {
        var hold = MeanHold(Display(display), runningThrow: true);
        _out.WriteLine(string.Format(CultureInfo.InvariantCulture, "守備{0}: {1:F3}s（表 {2:F2}）", display, hold, expected));
        Assert.InRange(hold, expected - 0.03, expected + 0.03);
    }

    [Fact]
    public void MeanHold_ShorterForBetterFielders()
    {
        var holds = new[] { 50, 70, 80, 90, 99 }.Select(d => MeanHold(Display(d), runningThrow: true)).ToArray();
        for (var i = 1; i < holds.Length; i++)
            Assert.True(holds[i] < holds[i - 1], $"守備が高いのに短くならない: {string.Join(" / ", holds.Select(h => h.ToString("F3", CultureInfo.InvariantCulture)))}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(43)]   // 効き後でちょうど50
    public void FiftyOrBelow_RunningThrowKeepsOldFactor(int display)
    {
        var a = Display(display);
        Assert.True(a.Transfer <= 50, $"テスト前提: 効き後の握り替え {a.Transfer} が50以下でない");
        Assert.Equal(a.TransferFactor(Coeff.InfieldTransferFieldingSlope, Coeff.InfieldTransferFactorMin),
            FieldingResolver.TransferHandFactor(a, runningThrow: true, Coeff), 12);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(90)]
    [InlineData(99)]
    public void OtherPlays_KeepOldFactor(int display)
    {
        var a = Display(display);
        Assert.Equal(a.TransferFactor(Coeff.InfieldTransferFieldingSlope, Coeff.InfieldTransferFactorMin),
            FieldingResolver.TransferHandFactor(a, runningThrow: false, Coeff), 12);
    }

    [Fact]
    public void OnlyThirdAndShortChargingFarEnough()
    {
        var min = Coeff.RunningThrowMinAdvanceM;
        Assert.True(FieldingResolver.IsRunningThrow(FieldPosition.ThirdBase, min, Coeff));
        Assert.True(FieldingResolver.IsRunningThrow(FieldPosition.Shortstop, min + 3.0, Coeff));
        Assert.False(FieldingResolver.IsRunningThrow(FieldPosition.Shortstop, min - 0.01, Coeff));
        foreach (var pos in new[] { FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase })
            Assert.False(FieldingResolver.IsRunningThrow(pos, 10.0, Coeff));
    }

    private static IReadOnlyList<Fielder> Alignment(int display)
    {
        var f = new List<Fielder>();
        foreach (var x in Field.StandardAlignment())
            f.Add(x with { Attributes = Display(display, x.Position) });
        return f;
    }

    /// <summary>三遊間〜三塁線の緩いゴロを打球の速さ・方向・シードで総当たりする（同じ打球を2つの係数で解く）。</summary>
    private static IEnumerable<(FieldingPlay Now, FieldingPlay Before)> SlowGrounders(int display)
    {
        var fielders = Alignment(display);
        for (var ev = 10.0; ev <= 26.0; ev += 2.0)
        for (var bearing = -40.0; bearing <= -8.0; bearing += 4.0)
        for (ulong s = 1; s <= 6; s++)
        {
            var ball = new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = -6.0, BearingDeg = bearing };
            var seed = s * 7919 + (ulong)(ev * 100) + (ulong)((bearing + 90) * 10);
            yield return (
                FieldingResolver.ResolveDetailed(ball, Field, Aero, BatterAttributes.LeagueAverage, fielders, Coeff, new Xoshiro256Random(seed)),
                FieldingResolver.ResolveDetailed(ball, Field, Aero, BatterAttributes.LeagueAverage, fielders, Before, new Xoshiro256Random(seed)));
        }
    }

    [Fact]
    public void RunningThrow_GoodFielderThrowArrivesEarlier_ByTransferOnly()
    {
        var a = Display(90);
        var saved = Coeff.ThrowTransferSeconds
                    * (a.TransferFactor(Coeff.InfieldTransferFieldingSlope, Coeff.InfieldTransferFactorMin)
                       - FieldingResolver.TransferHandFactor(a, runningThrow: true, Coeff));
        var running = 0;
        var other = 0;
        foreach (var (now, before) in SlowGrounders(90))
        {
            // 捕球の時刻・点は同じ（乱数を引く回数と順番も同じ）
            Assert.Equal(before.FieldedAtSeconds, now.FieldedAtSeconds);
            Assert.Equal(before.FieldedX, now.FieldedX);
            Assert.Equal(before.RunningThrow, now.RunningThrow);
            if (now.ThrowArriveSeconds is not { } arrive || before.ThrowArriveSeconds is not { } arriveBefore) continue;
            if (now.RunningThrow)
            {
                Assert.Contains(now.FielderRole, new FieldPosition?[] { FieldPosition.ThirdBase, FieldPosition.Shortstop });
                // 早まるのは握り替えの分だけ（送球の飛ぶ時間＝送球の速さは変わらない）
                Assert.Equal(saved, arriveBefore - arrive, 9);
                Assert.Equal(before.FirstThrowSpeedMps, now.FirstThrowSpeedMps);
                running++;
            }
            else
            {
                Assert.Equal(arriveBefore, arrive);
                other++;
            }
        }
        _out.WriteLine($"走りながら投げた {running} 件・ほか {other} 件（早まり {saved:F3}s）");
        Assert.True(saved > 0.10, $"守備90の早まり {saved:F3}s が小さい");
        Assert.True(running >= 20, $"走りながら投げる場面が {running} 件しか見つからない");
        Assert.True(other >= 20, $"対象外の場面が {other} 件しか見つからない");
    }

    [Fact]
    public void FiftyOrBelow_RunningThrowSecondsUnchanged()
    {
        var running = 0;
        foreach (var (now, before) in SlowGrounders(43))
        {
            Assert.Equal(before.ThrowArriveSeconds, now.ThrowArriveSeconds);
            Assert.Equal(before.Result, now.Result);
            if (now.RunningThrow) running++;
        }
        Assert.True(running >= 20, $"走りながら投げる場面が {running} 件しか見つからない");
    }

    [Fact]
    public void RunningThrow_ReachesPlaybackWithEngineTimes()
    {
        var checkedPlays = 0;
        foreach (var (play, _) in SlowGrounders(90))
        {
            if (!play.RunningThrow || play.Result != BattedBallResult.Out || play.ErrorKind is not null) continue;
            // 逸れた送球・弾いた球を拾い直してアウト（#815/#817）は送球の絵が別＝走りながら投げる絵の対象外
            if (play.RecoveredThrowScatterM is not null || play.RecoveredCatchScatterM is not null) continue;
            var tl = TimelineBuilder.BuildBattedBall(play, Alignment(90), Field, null, runnersOn: false,
                TimelineBuilder.DescribeResult(play));
            Assert.Equal(play.FielderRole, tl.RunningThrowBy);
            var pb = PlayTimelineAdapter.ToPlaybackPlay(tl);
            Assert.Equal(play.FielderRole, pb.RunningThrowBy);
            var thr = tl.Ball.First(b => b.Kind == BallSegmentKind.Throw);
            Assert.Equal("first", thr.ToBase);
            Assert.Equal(play.FielderRole, thr.FromRole);
            checkedPlays++;
        }
        Assert.True(checkedPlays >= 10, $"確かめた場面が {checkedPlays} 件しかない");
    }

    [Fact]
    public void NotRunningThrow_PlaybackHasNoMark()
    {
        var checkedPlays = 0;
        foreach (var (play, _) in SlowGrounders(90))
        {
            if (play.RunningThrow || play.ThroughInfield || play.FielderRole is null || play.IsFly) continue;
            var tl = TimelineBuilder.BuildBattedBall(play, Alignment(90), Field, null, runnersOn: false,
                TimelineBuilder.DescribeResult(play));
            Assert.Null(PlayTimelineAdapter.ToPlaybackPlay(tl).RunningThrowBy);
            checkedPlays++;
        }
        Assert.True(checkedPlays >= 10, $"確かめた場面が {checkedPlays} 件しかない");
    }
}
