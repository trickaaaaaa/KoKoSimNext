using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;

namespace KokoSim.Engine.Match.Timeline;

/// <summary>
/// 投手・捕手が処理するゴロとバントの、走り出し・着き方・投げるまでの間（設計書18 §4.5-54・表示専用）。
///
/// <para>判定は「投手は投げ終わり、捕手はしゃがんだ所から」の出遅れ（<see cref="BuntResolver.RolePenaltySeconds"/>・
/// <see cref="FieldingCoefficients.PitcherFieldingReactionPenaltySeconds"/>）を数えているのに、絵は抜かしていた。
/// ゴロは先に着いて棒立ちになり、バントは当たった瞬間から捕る時刻まで引き伸ばした小走りになっていた。処理点・処理時刻・結果は変えない。</para>
/// </summary>
public static partial class TimelineBuilder
{
    /// <summary>走り出しを遅らせてよいのは、最高速が脚力のこの割合に収まるまで。</summary>
    private const double BatteryRunShare = 0.85;
    /// <summary>これより遅い平均の速さでは走らない[m/s]。早く着いたら、球の前で構えて待つ。</summary>
    private const double BatteryMinPaceMps = 4.0;
    /// <summary>ゴロを捕る投手が、球より先に着いて構えておく間[s]。</summary>
    private const double PitcherSetSeconds = 0.20;
    /// <summary>余裕のある送球は、打者よりこの秒数だけ先に着けばよい。そのぶん一塁へ踏み出してから投げる（延ばすのは上限まで）[s]。</summary>
    private const double EasyThrowLeadSeconds = 0.75, EasyThrowMaxHoldSeconds = 0.35;

    /// <summary>
    /// ゴロを捕る投手の走り出しを、投げ終わりの分だけ遅らせる秒数（判定の出遅れ <paramref name="max"/> まで）。球までが遠いとっさのゴロでは、
    /// 人の速さで着ける所まで遅れを削る。投手は投げ終わりで前へ出ているので、そこからの距離でも見る。
    /// </summary>
    private static double PitcherLateStart(TimelinePoint from, TimelinePoint to, double secondsToBall, double sprint, double max)
    {
        var dist = Math.Max(Distance(from, to), Distance(new TimelinePoint(from.X, from.Z * PitcherLandingFactor), to));
        var need = dist * Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.Trapezoid) / (BatteryRunShare * sprint);
        return Math.Clamp(secondsToBall - PitcherSetSeconds - need, 0.0, max);
    }

    /// <summary>投げ終わった投手の立ち位置（マウンドの距離に対する割合）。バントの <see cref="BaserunningCoefficients.BuntPitcherChargeFactor"/> の既定と同じ。</summary>
    private const double PitcherLandingFactor = 0.90;

    /// <summary>ゴロを捕る投手の走る速さ[m/s]。球より <see cref="PitcherSetSeconds"/> 早く着く速さ（遅すぎず、脚力を超えない）。</summary>
    private static double PitcherGrounderPace(double dist, double secondsToBall, double sprint)
        => secondsToBall <= PitcherSetSeconds + 1e-6
            ? sprint
            : Math.Min(sprint, Math.Max(Math.Min(sprint, BatteryMinPaceMps), dist / (secondsToBall - PitcherSetSeconds)));

    /// <summary>余裕のあるアウトで、投げるのを遅らせてよい秒数。際どいときは 0。</summary>
    private static double EasyThrowHoldSeconds(FieldPosition? by, double throwArrive, double batterArrive)
        => by is FieldPosition.Pitcher or FieldPosition.Catcher
            ? Math.Clamp(batterArrive - EasyThrowLeadSeconds - throwArrive, 0.0, EasyThrowMaxHoldSeconds)
            : 0.0;

    /// <summary>
    /// バントを処理する野手の走り。投手・捕手は判定と同じ出遅れの後に走り出し、拾う手間の分だけ先に着く（間に合わないときは走り出しを早める）。
    /// 一塁手・三塁手は当たる前から前へ詰めているので、当たった瞬間から続けて走る。
    /// </summary>
    private static FielderMove BuntFieldLeg(
        FieldPosition role, IReadOnlyList<Fielder> charged, TimelinePoint to, double fieldAt, BaserunningCoefficients c, FieldingCoefficients fc)
    {
        double t0 = ContactAt, t1 = fieldAt;
        if (role is FieldPosition.Pitcher or FieldPosition.Catcher && Find(charged, role) is { } who)
        {
            var dist = Distance(new TimelinePoint(who.Location.X, who.Location.Z), to);
            var sprint = Math.Max(4.0, who.Attributes.SprintSpeedMps);
            t1 = Math.Max(ContactAt + MinFieldLegSeconds, fieldAt - c.BuntBarehandPenaltySeconds);
            var latest = t1 - dist * Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.Trapezoid) / (BatteryRunShare * sprint);
            var ready = ContactAt + who.Attributes.ReactionDelaySeconds + BuntResolver.RolePenaltySeconds(role, fc, c);
            t0 = Math.Max(ContactAt, Math.Min(Math.Min(ready, latest), t1 - MinFieldLegSeconds));
            t1 = Math.Min(t1, t0 + Math.Max(MinFieldLegSeconds, dist / BatteryMinPaceMps));
        }
        return new FielderMove { Role = role, T0 = t0, T1 = t1, To = to, Task = FielderTask.FieldBall };
    }
}
