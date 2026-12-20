using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Tactics;

namespace KokoSim.Engine.Match.Fielding;

/// <summary>
/// 打球のデータを持たないファウル（接触の判定だけで決まるファウル・バントのファウル）に、<b>絵だけに使う打球</b>を作る
/// （issue #2433）。ファウルの約3分の2がこれで、対決ビューで打った所で球が消えていた。
///
/// <para>投球の記録（コース・球速・カウント）だけから決まる純関数＝試合の乱数を引かず、同じ球なら必ず同じ打球になる。
/// <see cref="PitchRecord.BattedBall"/> には書かない＝分析の指標・判定・ファウルフライには混ざらない。
/// ポール際の大ファウルや野手が追うフライに見えない向き・強さに限る（対決ビューのまま見せる）。</para>
/// </summary>
public static class DisplayFoulBall
{
    // 投球の高さで種類の割合を変える目安（ゾーンの下端〜上端[m]）。
    private const double LowM = 0.50, HighM = 1.05;

    public static BattedBall For(PitchRecord pitch)
    {
        var rng = new Xoshiro256Random(SeedOf(pitch));
        double Between(double a, double b) => a + (b - a) * rng.NextDouble();
        var side = rng.NextDouble() < 0.5 ? -1.0 : 1.0;
        var contact = MathUtil.Clamp(pitch.LocationY, 0.2, 1.6);
        BattedBall Ball(double mps, double launchDeg, double bearingAbsDeg) => new()
        {
            ExitVelocityMps = mps, LaunchAngleDeg = launchDeg, BearingDeg = side * bearingAbsDeg, ContactHeightM = contact,
        };

        // 速さは、打ち損じのファウルとして自然な範囲の遅め。対決ビューの画面は狭く、速い当たりは0.1秒ほどで外へ出て見えない。
        var pick = rng.NextDouble();
        if (pitch.Sign is PitchBattingOverride.Bunt or PitchBattingOverride.SafetyBunt or PitchBattingOverride.Squeeze)
            return pick < 0.6
                ? Ball(Between(8, 12), Between(-25, -10), Between(58, 80))     // 線の外へ弱く転がる
                : Ball(Between(9, 13), Between(50, 70), Between(120, 170));    // 後ろへ小さく上がる

        var high = MathUtil.Clamp((pitch.LocationY - LowM) / (HighM - LowM), 0.0, 1.0);
        var back = 0.25 + 0.35 * high;      // 高めほど下をこすって後ろ上へ
        var chop = 0.40 - 0.35 * high;      // 低めほど上を叩いて足元へ
        if (pick < back) return Ball(Between(18, 26), Between(25, 50), Between(125, 178));
        if (pick < back + chop) return Ball(Between(16, 24), Between(-25, -8), Between(55, 85));
        return Ball(Between(22, 30), Between(8, 22), Between(62, 105));        // 真横へ切れる低いライナー
    }

    private static ulong SeedOf(PitchRecord p)
    {
        var h = 0x2433UL;
        foreach (var v in new[] { p.LocationX, p.LocationY, p.AimX, p.AimY, p.VelocityKmh, p.BallsAfter * 4.0 + p.StrikesAfter })
            h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(v)) * 0x100000001B3UL;
        return h;
    }
}
