using System;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;

namespace KokoSim.Engine.Match.Game;

/// <summary>インフィールドフライの宣告と、その打球を捕ったか落としたか（issue #3531）。</summary>
public enum InfieldFlyCall { None, Caught, Dropped }

/// <summary>
/// インフィールドフライ（設計書14 P3-18・issue #3531）。0・1アウトで一二塁か満塁のとき、内野手が普通の守備で捕れるフェアのフライ
/// （ライナーとバントを除く）を上げたら、審判が宣告し、捕っても落としても打者はアウトになる。
///
/// <para>捕れば普通のフライと同じ。落ちたとき（お見合い・落球）だけ結果を読み替える: 打者は凡打のアウト、走者は押し出されず元の塁に残る。
/// 走者が自分の判断で先の塁を狙う場面は作らない（狙って間に合うのは約5万試合に1回・設計書14 P3-18）。刺殺は捕るはずだった野手に付き、落としただけでは失策にならない（規則 9.09(c)(1)）。
/// 「普通に捕れるか」は物理の余裕（<see cref="FieldingPlay.InfieldCatchMarginSeconds"/>）で決める。乱数は引かない。</para>
/// </summary>
internal static class InfieldFlyRule
{
    private const double Gravity = 9.81;

    /// <summary>この打球で宣告するか。<paramref name="outs"/>＝打球が飛んだ時のアウト数。</summary>
    public static bool Applies(FieldingPlay play, bool first, bool second, int outs, FieldingCoefficients c)
        => outs < 2 && first && second
           && play is { IsFly: true, FoulFly: false, Class: BattedBallClass.Fly, InfieldCatchMarginSeconds: { } margin }
           && play.HangTimeSeconds >= c.InfieldFlyMinHangSeconds
           && margin >= c.InfieldFlyMinMarginSeconds;

    /// <summary>宣告の時刻[s]（接触から）。打球が上がり切り、落ち始めたころ。捕る・落ちるより後にはしない。</summary>
    public static double CallAtSeconds(FieldingPlay play, FieldingCoefficients c)
    {
        var apexAt = play.HangTimeSeconds - Math.Sqrt(2.0 * Math.Max(0.0, play.ApexHeightM) / Gravity);
        return Math.Min(Math.Max(0.0, apexAt) + c.InfieldFlyCallDelaySeconds, play.HangTimeSeconds);
    }

    /// <summary>宣告を打席の結果に反映する。宣告しなければ元のまま返す。バントの打球には呼ばない（バントは除く）。</summary>
    public static AtBatResult Apply(AtBatResult res, bool first, bool second, int outs, FieldingCoefficients c)
    {
        if (res.BuntOutcome is not null || res.Squeeze is not null || res.Play is not { } play || !Applies(play, first, second, outs, c)) return res;
        var called = play with { InfieldFlyCallAtSeconds = CallAtSeconds(play, c), InfieldFlyDropped = play.Result != BattedBallResult.Out };
        if (!called.InfieldFlyDropped) return Redraw(res, called, called);
        // 絵は落ちた打球のまま描き、記録だけを「捕るはずだった野手の凡打」にする
        return Redraw(res with { Result = PlateAppearanceResult.InPlayOut }, called with
        {
            Result = BattedBallResult.Out, FielderRole = play.MixupBy ?? play.FielderRole, ErrorKind = null, ErrorFielderRole = null,
        }, called);
    }

    private static AtBatResult Redraw(AtBatResult res, FieldingPlay record, FieldingPlay drawn)
        => res with { Play = record, Timeline = res.RedrawTimeline?.Invoke(drawn) ?? res.Timeline };
}
