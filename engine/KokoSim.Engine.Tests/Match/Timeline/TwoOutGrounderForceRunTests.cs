using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 2アウトの内野ゴロでは、フォースされた走者は戻れないのでスタートを切る（issue #625）。
///
/// <para>判定側（<c>BaserunningModel</c>）は3アウト目の凡打で進塁計算を打ち切る＝移動レッグが
/// 1件も積まれないため、表示側で拾わないと走者が塁に張り付いて見える。止める時刻は
/// <b>打者が一塁でアウトになる瞬間＝送球が一塁へ着いた時刻（打者の一塁到達より早い）</b>（監督決定 2026-08-13・案B＝走り切らせない）。</para>
///
/// <para>フォースの無い走者（走者二塁だけ・三塁だけ・一三塁の三塁走者）も、2アウトなら打った瞬間に走る
/// （issue #2245。#625 では静止にしていたが、2アウトの走者は無条件で走る）。0/1アウトは従来どおり静止（回帰）。
/// 表示専用の契約テスト（判定・乱数順には触れない）。</para>
/// </summary>
public sealed class TwoOutGrounderForceRunTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly BaserunningCoefficients Baserunning = new();

    /// <summary>遊撃ゴロ→一塁アウト。<c>IsFly=false</c>＝地面に落ちた打球（タッチアップ不要）。</summary>
    private static FieldingPlay GroundOut() => new()
    {
        Result = BattedBallResult.Out,
        LandingX = -12.0, LandingZ = 30.0, HangTimeSeconds = 0.6, ApexHeightM = 2.0,
        RangeM = 34.0, BearingDeg = -20.0, FielderRole = FieldPosition.Shortstop,
        FieldedAtSeconds = 1.5, BatterToFirstSeconds = 4.3, IsFly = false,
        FielderThrowSpeedMps = 33.0,
        ThrowArriveSeconds = 3.6,   // 内野ゴロは必ず送球の到達時刻を持つ（#315）。打者の到達 4.3 より十分早い
    };

    private static PlayTimeline GroundOutTimeline() => TimelineBuilder.BuildBattedBall(
        GroundOut(), Field.StandardAlignment(), Field, null, runnersOn: true,
        TimelineBuilder.DescribeResult(GroundOut()));

    private static PlaybackVec Vec(Vector3D p) => new(p.X, p.Z);

    private static double DistanceFrom(PlaybackVec p, Vector3D base3d)
    {
        var b = Vec(base3d);
        return Math.Sqrt(Math.Pow(p.X - b.X, 2) + Math.Pow(p.Y - b.Y, 2));
    }

    /// <summary>打者が一塁でアウトになる（＝3アウト目が成立する）時刻。送球が一塁へ着いた時刻で、走者を止める時刻と同じ源。</summary>
    private static double OutAtOf(PlayTimeline tl)
        => tl.Judgements.Single(j => j.Label == "打" && j.Kind == JudgementKind.Out).T;

    /// <summary>打者が一塁へ到達する時刻（アウトが決まる時刻より遅い）。</summary>
    private static double BatterArriveOf(PlayTimeline tl)
    {
        foreach (var r in tl.Runners)
            if (r.Label == "打") return r.T1;
        throw new Xunit.Sdk.XunitException("打者のレッグが無い");
    }

    /// <summary>
    /// アウトが決まった時刻で走者が止まる＝その時刻と打者の到達の時刻で位置が同じ。
    /// 打者の到達で止まる実装だと、アウトの時刻ではまだ走っていて位置がずれるので赤になる。
    /// </summary>
    private static void AssertFrozenAtOut(PlayTimeline tl, PlaybackRunner r, string label)
    {
        var outAt = OutAtOf(tl);
        var arrive = BatterArriveOf(tl);
        Assert.True(outAt < arrive - 0.3, $"前提: アウト({outAt})は打者の到達({arrive})より十分早い");
        var atOut = PlaybackEvaluator.RunnerAt(r, outAt)!.Value;
        var atArrive = PlaybackEvaluator.RunnerAt(r, arrive)!.Value;
        Assert.True(Math.Abs(atOut.X - atArrive.X) < 1e-3 && Math.Abs(atOut.Y - atArrive.Y) < 1e-3,
            $"{label}: アウトが決まった時刻で止まっていない（打者の到達まで走り続けている）");
    }

    private static PlayTimeline Build(bool first, bool second, bool third, int outsBefore,
        Player? f = null, Player? s = null, Player? t = null)
        => TimelineBuilder.AppendHeldRunners(
            GroundOutTimeline(), first, second, third, f, s, t,
            moves: new List<RunnerMove>(), Field, outsBefore, GroundOut(), Baserunning);

    /// <summary>本題: 2アウト・一塁のゴロアウトで、一塁走者が二塁方向へ動く。</summary>
    [Fact]
    public void TwoOuts_GroundOut_RunnerOnFirst_StartsAndStopsAtBatterOut()
    {
        var runner = new Player { Speed = 50 };
        var tl = Build(first: true, second: false, third: false, outsBefore: 2, f: runner);
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var r = Assert.Single(play.Runners, x => x.Label == "走一");

        // 投球開始時は一塁の上。接触までに二次リードぶんだけ前へ出る＝塁は離れない。
        Assert.True(DistanceFrom(PlaybackEvaluator.RunnerAt(r, 0.0)!.Value, Field.FirstBase) < 0.01,
            "投球開始時に一塁に居ない");
        var beforeContact = PlaybackEvaluator.RunnerAt(r, 0.5)!.Value;
        Assert.InRange(DistanceFrom(beforeContact, Field.FirstBase), 0.0, Baserunning.HomeLeadDistanceM + 1e-6);

        // 3アウト目（打者が一塁でアウト）の時点で一塁から動き出し、二塁へ寄っている。
        var outAt = OutAtOf(tl);
        var atOut = PlaybackEvaluator.RunnerAt(r, outAt)!.Value;
        Assert.True(DistanceFrom(atOut, Field.FirstBase) > 1.0, "2アウトのゴロで走者がスタートを切っていない");
        Assert.True(DistanceFrom(atOut, Field.SecondBase) < DistanceFrom(beforeContact, Field.SecondBase),
            "二塁へ近づいていない");

        // 案B: その瞬間で凍結する（走り切らせない・帰塁も描かない）。
        var end = PlaybackEvaluator.RunnerAt(r, tl.Duration)!.Value;
        Assert.Equal(atOut.X, end.X, 3);
        Assert.Equal(atOut.Y, end.Y, 3);
        AssertFrozenAtOut(tl, r, "走一");
    }

    /// <summary>
    /// 走者が塁から走り出し、打者が一塁でアウトになる時刻に次塁寄りの位置で止まる（案B＝走り切らせない）。
    /// </summary>
    private static void AssertStartsAndStopsAtBatterOut(
        PlayTimeline tl, string label, Vector3D fromBase, Vector3D nextBase)
    {
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var r = Assert.Single(play.Runners, x => x.Label == label);

        Assert.True(DistanceFrom(PlaybackEvaluator.RunnerAt(r, 0.0)!.Value, fromBase) < 0.01,
            $"{label}: 投球開始時に塁に居ない");
        var beforeContact = PlaybackEvaluator.RunnerAt(r, 0.5)!.Value;

        var outAt = OutAtOf(tl);
        var atOut = PlaybackEvaluator.RunnerAt(r, outAt)!.Value;
        Assert.True(DistanceFrom(atOut, fromBase) > 1.0, $"{label}: 2アウトのゴロでスタートを切っていない");
        Assert.True(DistanceFrom(atOut, nextBase) < DistanceFrom(beforeContact, nextBase),
            $"{label}: 次の塁へ近づいていない");

        var end = PlaybackEvaluator.RunnerAt(r, tl.Duration)!.Value;
        Assert.Equal(atOut.X, end.X, 3);
        Assert.Equal(atOut.Y, end.Y, 3);
        AssertFrozenAtOut(tl, r, label);
    }

    /// <summary>フォースの無い二塁走者（走者二塁だけ）も2アウトなら走る（issue #2245）。</summary>
    [Fact]
    public void TwoOuts_GroundOut_UnforcedRunnerOnSecond_StartsAndStopsAtBatterOut()
    {
        var tl = Build(first: false, second: true, third: false, outsBefore: 2, s: new Player { Speed = 50 });
        AssertStartsAndStopsAtBatterOut(tl, "走二", Field.SecondBase, Field.ThirdBase);
    }

    /// <summary>フォースの無い三塁走者（走者三塁だけ）も2アウトなら本塁へ走る（issue #2245）。</summary>
    [Fact]
    public void TwoOuts_GroundOut_UnforcedRunnerOnThird_StartsAndStopsAtBatterOut()
    {
        var tl = Build(first: false, second: false, third: true, outsBefore: 2, t: new Player { Speed = 50 });
        AssertStartsAndStopsAtBatterOut(tl, "走三", Field.ThirdBase, Vector3D.Zero);
    }

    /// <summary>一三塁の三塁走者（フォース無し）も一塁走者と一緒に走る（issue #2245）。</summary>
    [Fact]
    public void TwoOuts_GroundOut_FirstAndThird_BothRunnersStart()
    {
        var tl = Build(first: true, second: false, third: true, outsBefore: 2,
            f: new Player { Speed = 50 }, t: new Player { Speed = 50 });
        AssertStartsAndStopsAtBatterOut(tl, "走一", Field.FirstBase, Field.SecondBase);
        AssertStartsAndStopsAtBatterOut(tl, "走三", Field.ThirdBase, Vector3D.Zero);
    }

    /// <summary>一塁が埋まっていれば二塁走者もフォース＝動く（連なりが効いている）。</summary>
    [Fact]
    public void TwoOuts_GroundOut_ForcedRunnerOnSecond_Starts()
    {
        var tl = Build(first: true, second: true, third: false, outsBefore: 2,
            f: new Player { Speed = 50 }, s: new Player { Speed = 50 });
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var r = Assert.Single(play.Runners, x => x.Label == "走二");

        var atOut = PlaybackEvaluator.RunnerAt(r, OutAtOf(tl))!.Value;
        Assert.True(DistanceFrom(atOut, Field.SecondBase) > 1.0, "一・二塁で二塁走者が動いていない");
        AssertFrozenAtOut(tl, r, "走二");
    }

    /// <summary>0/1アウトのゴロは従来どおり静止（回帰）。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ZeroOrOneOut_GroundOut_RunnerOnFirst_StaysStatic(int outsBefore)
    {
        var tl = Build(first: true, second: false, third: false, outsBefore, f: new Player { Speed = 50 });
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var r = Assert.Single(play.Runners, x => x.Label == "走一");

        foreach (var t in new[] { 0.0, 0.5, BatterArriveOf(tl), tl.Duration })
            Assert.Equal(0.0, DistanceFrom(PlaybackEvaluator.RunnerAt(r, t)!.Value, Field.FirstBase), 3);
    }
}
