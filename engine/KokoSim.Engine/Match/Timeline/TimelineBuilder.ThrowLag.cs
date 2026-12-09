using System;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Timeline;

public static partial class TimelineBuilder
{
    /// <summary>「守備の低い選手」の握り替え・「肩の弱い選手」の球速を測る基準の物理能力値（issue #1854）。
    /// 判定に合わせる遅れを散らす先の上限＝この選手が普通に見せる範囲。</summary>
    private const int WeakFielderPhysical = 20;

    /// <summary>
    /// 判定に絵を合わせるために要る遅れ[s]を、どの区間へ最大いくつまで配れるか（issue #1854）。
    /// 区間は外野手の握り替え→1本目の送球→中継の握り替え→2本目の送球の順。
    /// </summary>
    internal readonly record struct VerdictLagCaps(
        double OutfieldHold, double Leg1Slowdown, double RelayHold, double Leg2Slowdown)
    {
        /// <summary>各区間の上限を <paramref name="k"/> 倍にする。</summary>
        public VerdictLagCaps Scaled(double k) =>
            new(OutfieldHold * k, Leg1Slowdown * k, RelayHold * k, Leg2Slowdown * k);

        /// <summary>上限の合計。直接返球は中継の2区間を数えない。</summary>
        public double Total(bool hasRelay) =>
            Math.Max(0.0, OutfieldHold) + Math.Max(0.0, Leg1Slowdown)
            + (hasRelay ? Math.Max(0.0, RelayHold) + Math.Max(0.0, Leg2Slowdown) : 0.0);
    }

    /// <summary>
    /// 本塁で刺すとき、捕手が球を持って待つ時間を散らす倍率（issue #1944）。「弱い選手が普通に見せる範囲」
    /// （<see cref="VerdictLagCapsFor"/> の上限）の何倍まで、外野手の握り替え・送球の球速・中継へ回すか。表示専用。
    /// </summary>
    internal const double TagWaitSpreadScale = 1.0;

    /// <summary>散らしたあとも捕手に残す待ち[s]の下限（issue #1944）。球が走者と同時に着く絵にしない。</summary>
    internal const double TagWaitMinSeconds = 0.3;

    /// <summary>
    /// 本塁で刺す送球の到達 <paramref name="arriveAt"/> を、走者の到達 <paramref name="runnerArriveAt"/> へ
    /// どれだけ後ろへずらすか（issue #1944）。捕手の待ちから <see cref="TagWaitMinSeconds"/> を残した分を、
    /// 区間の上限 <paramref name="caps"/> の合計まで。返した秒を到達へ足し、同じ上限で
    /// <see cref="PlanThrowChain"/> に配らせる。表示専用の純関数・乱数不使用。
    /// </summary>
    /// <paramref name="minWaitSeconds"/>＝捕手に残す待ちの下限（既定 <see cref="TagWaitMinSeconds"/>）。本塁はタッチの秒
    /// （<see cref="BaserunningCoefficients.HomeTagSeconds"/>）を下回らせない＝タッチが走者の到着までに済む（issue #1870 案C）。
    internal static double TagWaitSpread(double arriveAt, double runnerArriveAt, VerdictLagCaps caps, bool hasRelay,
        double minWaitSeconds = TagWaitMinSeconds)
    {
        var spare = runnerArriveAt - arriveAt - minWaitSeconds;
        return spare <= 0.0 ? 0.0 : Math.Min(spare, caps.Total(hasRelay));
    }

    /// <summary>
    /// <see cref="SplitVerdictLag"/> の結果。各区間へ足す秒と、どの区間の上限にも収まらず余った秒。
    /// 余りは中継があれば中継の内野手が、直接返球なら外野手が持つ（従来の絵と同じ吸収先）。
    /// </summary>
    internal readonly record struct VerdictLagShares(
        double OutfieldHold, double Leg1Slowdown, double RelayHold, double Leg2Slowdown, double Surplus)
    {
        /// <summary>中継が握り替え（物理の保持）に上乗せして持つ秒。直接返球なら 0。</summary>
        public double RelayExtraHold(bool hasRelay) => hasRelay ? RelayHold + Surplus : 0.0;
    }

    /// <summary>
    /// 判定に合わせる遅れ <paramref name="lag"/> を、各区間の上限に比例して配る（issue #1854・オーナー決定
    /// 「遅れを散らす」）。表示専用の純関数・乱数不使用。直接返球（<paramref name="hasRelay"/>=false）は
    /// 中継の2区間へ配らない。<paramref name="lag"/> ≦ 0 は何も配らない（呼び出し側が保持を縮める）。
    /// 上限の合計を超えた分は <see cref="VerdictLagShares.Surplus"/>。
    /// </summary>
    internal static VerdictLagShares SplitVerdictLag(double lag, VerdictLagCaps caps, bool hasRelay)
    {
        if (lag <= 0.0) return default;
        var outfield = Math.Max(0.0, caps.OutfieldHold);
        var leg1 = Math.Max(0.0, caps.Leg1Slowdown);
        var relay = hasRelay ? Math.Max(0.0, caps.RelayHold) : 0.0;
        var leg2 = hasRelay ? Math.Max(0.0, caps.Leg2Slowdown) : 0.0;
        var total = outfield + leg1 + relay + leg2;
        if (total <= 1e-9) return new VerdictLagShares(0, 0, 0, 0, lag);
        if (lag >= total) return new VerdictLagShares(outfield, leg1, relay, leg2, lag - total);
        var k = lag / total;
        return new VerdictLagShares(outfield * k, leg1 * k, relay * k, leg2 * k, 0.0);
    }

    /// <summary>
    /// 区間ごとの上限を組む。握り替えは「守備の低い選手」の長さまで、送球は「肩の弱い選手」の球速までの伸び。
    /// すでに弱い選手なら（基準より遅い）その分は 0＝それ以上は散らさない。
    /// </summary>
    internal static VerdictLagCaps VerdictLagCapsFor(
        int fielderFielding, double leg1DistanceM, double leg1Seconds, double leg2DistanceM, double leg2Seconds,
        double outfieldTransferSeconds, double relayTransferSeconds, BaserunningCoefficients c)
    {
        var weakFactor = new FielderAttributes { Fielding = WeakFielderPhysical }
            .TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);
        var factor = new FielderAttributes { Fielding = fielderFielding }
            .TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);
        var weakArm = new FielderAttributes { ArmStrength = WeakFielderPhysical }.ThrowSpeedMps;
        var spare = Math.Max(0.0, weakFactor - factor);
        return new VerdictLagCaps(
            OutfieldHold: outfieldTransferSeconds * spare,
            Leg1Slowdown: Math.Max(0.0, LegSeconds(leg1DistanceM, weakArm) - leg1Seconds),
            RelayHold: relayTransferSeconds * spare,
            Leg2Slowdown: Math.Max(0.0, LegSeconds(leg2DistanceM, weakArm) - leg2Seconds));
    }

    /// <summary>
    /// 送球連鎖の各区間の時刻（issue #1854）。<see cref="PlanThrowChain"/> が返す。
    /// 1本目は <c>Leg1T0→Leg1T1</c>、2本目（中継あり）は <c>Leg2T0→Leg2T1</c>。
    /// </summary>
    internal readonly record struct ThrowChainPlan(
        double Leg1T0, double Leg1T1, double Leg2T0, double Leg2T1, double RelayHeld, double RelayExtraHeld);

    /// <summary>
    /// 到達 <paramref name="arriveAt"/> から逆算して送球連鎖の時刻を組む。物理どおりの到達（投げ始め＋1本目＋
    /// 握り替え＋2本目）に対し判定合わせで遅れる分（<paramref name="arriveAt"/> − 物理の到達）を、
    /// <see cref="SplitVerdictLag"/> で外野手の握り替え・1本目の球速・中継の握り替え・2本目の球速へ配る。
    /// 前へ詰める側（アウト確定）は握り替えを縮める（<paramref name="physicalHold"/> を下限 0 まで）。
    /// 直接返球（<paramref name="hasRelay"/>=false）の <paramref name="physicalHold"/> は無視する。
    /// </summary>
    internal static ThrowChainPlan PlanThrowChain(
        double releaseAt, double arriveAt, double leg1Seconds, double leg2Seconds, double physicalHold,
        bool hasRelay, VerdictLagCaps caps)
    {
        var hold = hasRelay ? physicalHold : 0.0;
        var physicalArrive = releaseAt + leg1Seconds + hold + leg2Seconds;
        var lag = arriveAt - physicalArrive;
        var s = SplitVerdictLag(lag, caps, hasRelay);
        var leg1 = leg1Seconds + s.Leg1Slowdown;
        if (!hasRelay)
            return new ThrowChainPlan(arriveAt - leg1, arriveAt, arriveAt, arriveAt, 0.0, 0.0);

        var leg2 = leg2Seconds + s.Leg2Slowdown;
        var held = lag < 0.0 ? Math.Max(0.0, hold + lag) : hold + s.RelayExtraHold(true);
        var leg2T0 = arriveAt - leg2;
        var leg1T1 = leg2T0 - held;
        return new ThrowChainPlan(leg1T1 - leg1, leg1T1, leg2T0, arriveAt, held, Math.Max(0.0, held - hold));
    }
}
