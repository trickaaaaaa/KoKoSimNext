using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;

namespace KokoSim.Engine.Match.Timeline.Playback;

/// <summary>
/// 1球とその直後のカウント（B/S）。<see cref="PitchType"/> / <see cref="VelocityKmh"/> は
/// 実1球記録（<see cref="PitchRecord"/>）由来の観測値で、**実記録がない合成列では null**（＝表示側は出さない）。
/// 表示専用の付帯情報で、判定・帯には一切関与しない。
/// <see cref="FoulFlight"/>（Issue #313）は実1球記録のファウルなら必ず非null（null は実記録の無い合成列だけ）。
/// 打球データ（<see cref="PitchRecord.BattedBall"/>）が無いファウルでは <c>DisplayFoulBall</c> が作った表示専用の打球（#2433）で、
/// 分析・判定には使わない。打球データの有無を見分けたいときは <see cref="PitchRecord.BattedBall"/> を見る。
/// <see cref="LocationX"/> / <see cref="LocationY"/> / <see cref="Trajectory"/>（Issue #332）も同様に
/// 実1球記録だけが非null。コースは <see cref="PitchRecord.LocationX"/> の写しで、判定に使われた実着弾位置
/// そのもの（合成列に架空のコースを作らせるのは禁止＝<see cref="PitchSequenceSynthesizer"/> のコメント参照）。
/// <see cref="Trajectory"/> は観測専用のフル弾道で、<c>CaptureTimeline</c> の試合だけ非null。
/// <see cref="AimX"/> / <see cref="AimY"/>（Issue #396）は <see cref="PitchRecord.AimX"/> / <see cref="PitchRecord.AimY"/>
/// の写し（狙い位置）。合成列・実記録がない球は同様に null＝架空の狙いを作らせない。
/// <see cref="BattingSign"/>（issue #490）はこの球に出ていた打者への1球指示（バント/セーフティバント/
/// スクイズ）。表示専用＝判定・帯には無関係。対決ビューが打者のバント構えを出すためだけの観測データで、
/// 合成列（実記録がない球）は null のまま。
/// <see cref="Pitchout"/>（issue #1472 ついで）は <see cref="PitchRecord.Pitchout"/> の写し＝外した球（ウエスト）。
/// <see cref="PitchType"/> は配球の乱数で決まった「本来投げるはずだった球種」のままなので、表示側はこちらを見て球種名を出さない。
/// </summary>
public readonly record struct PitchToken(
    PitchKind Kind,
    int BallsAfter,
    int StrikesAfter,
    Players.PitchType? PitchType = null,
    double? VelocityKmh = null,
    PlaybackPlay? FoulFlight = null,
    double? LocationX = null,
    double? LocationY = null,
    double? AimX = null,
    double? AimY = null,
    Pitching.PitchTrajectory? Trajectory = null,
    Tactics.PitchBattingOverride? BattingSign = null,
    bool Pitchout = false);

/// <summary>1打席の投球列（中継風カウント。実データ優先で、記録が無い打席だけ合成）。</summary>
public sealed record PitchSequence(IReadOnlyList<PitchToken> Pitches)
{
    public static readonly PitchSequence Empty = new(Array.Empty<PitchToken>());
}

/// <summary>
/// 投球列の合成器（設計 Group G, #4）。
///
/// 用途は、1球も投げずに確定した打席（申告敬遠・打席の頭で効かせたデバッグの強制発動）用。
/// 全打席（バント・スクイズ含む）に1球ごとの実データがあるので、それ以外では使わない（設計書15 §4）。
/// 決定論ゲートとバランス帯を壊さず中継風の B/S カウントを見せるため、**打席結果が確定した後**に、結果と整合する
/// 妥当な投球列を合成する。合成は専用の <see cref="Xoshiro256Random"/>（打席固有のハッシュ由来シード）だけを
/// 使い、メインの試合 RNG ストリームには一切触れない。総投球数と最終カウント（K=3ストライク／BB=4ボール／
/// インプレー=打った瞬間）は実データと整合し、途中の内訳は妥当だが架空。判定・帯には無関係。
///
/// 球種・球速（<see cref="PitchToken.PitchType"/> / <see cref="PitchToken.VelocityKmh"/>）は**載せない**（null のまま）。
/// 合成列は実際に投げられた球ではないため、それらしい球種・球速をでっち上げると
/// 「見えている情報＝実データ」という約束が崩れる。表示側は null を「球種・球速は出さない」として扱う。
/// </summary>
public static class PitchSequenceSynthesizer
{
    /// <summary>
    /// 結果 result・総投球数 pitchCount・独立シード seed から投球列を合成する。
    /// pitchCount は結果ごとの最小球数（K=3/BB=4/インプレー=1）を下限に丸める
    /// 途中で 3ストライク/4ボールに達しない。申告敬遠（<paramref name="intentionalWalk"/>）で1球も投げていない打席は
    /// 空の列（敬遠ボールを描かない＝打者がそのまま一塁へ歩く）。
    /// </summary>
    public static PitchSequence Synthesize(PlateAppearanceResult result, int pitchCount, ulong seed, bool intentionalWalk = false)
    {
        if (intentionalWalk && result == PlateAppearanceResult.Walk && pitchCount == 0)
            return PitchSequence.Empty;

        var min = result switch
        {
            PlateAppearanceResult.Strikeout => 3,
            PlateAppearanceResult.Walk => 4,
            _ => 1,
        };
        var n = Math.Max(pitchCount, min);

        var rng = new Xoshiro256Random(Mix(seed));

        // 中間（最後の1球を除く n-1 球）の内訳。ball≤3, strike≤2, foul は2ストライク時のみ（カウント不変）。
        int ballsInter, strikesInter, foulsInter;
        switch (result)
        {
            case PlateAppearanceResult.Strikeout:
                strikesInter = Math.Min(2, n - 1);
                var restK = (n - 1) - strikesInter;
                ballsInter = Math.Min(3, restK);
                foulsInter = restK - ballsInter;
                break;
            case PlateAppearanceResult.Walk:
                ballsInter = Math.Min(3, n - 1);
                var restW = (n - 1) - ballsInter;
                strikesInter = Math.Min(2, restW);
                foulsInter = restW - strikesInter;
                break;
            default: // インプレー（最後の球で打つ）
                var baseN = n - 1;
                ballsInter = Math.Min(3, baseN);
                var restP = baseN - ballsInter;
                strikesInter = Math.Min(2, restP);
                foulsInter = restP - strikesInter;
                break;
        }

        var tokens = new List<PitchToken>(n);
        int b = 0, s = 0;

        // ball と strike を交互っぽく並べる（fouls は 2ストライク到達後にまとめる）。
        int nb = ballsInter, ns = strikesInter;
        while (nb > 0 || ns > 0)
        {
            var pickBall = ns == 0 || (nb > 0 && (rng.NextUInt64() & 1UL) == 0);
            if (pickBall)
            {
                b++; nb--;
                tokens.Add(new PitchToken(PitchKind.Ball, b, s));
            }
            else
            {
                s++; ns--;
                var kind = (rng.NextUInt64() & 1UL) == 0 ? PitchKind.CalledStrike : PitchKind.SwingingStrike;
                tokens.Add(new PitchToken(kind, b, s));
            }
        }
        for (var i = 0; i < foulsInter; i++)
            tokens.Add(new PitchToken(PitchKind.Foul, b, s)); // s==2 のはず＝ファウルはカウント不変

        // 最後の1球（結果に整合する終端）。
        switch (result)
        {
            case PlateAppearanceResult.Strikeout:
                s = 3;
                tokens.Add(new PitchToken(
                    (rng.NextUInt64() & 1UL) == 0 ? PitchKind.CalledStrike : PitchKind.SwingingStrike, b, s));
                break;
            case PlateAppearanceResult.Walk:
                b = 4;
                tokens.Add(new PitchToken(PitchKind.Ball, b, s));
                break;
            case PlateAppearanceResult.HitByPitch:
                tokens.Add(new PitchToken(PitchKind.HitByPitch, b, s)); // 死球はカウント不変で打席終了
                break;
            default:
                tokens.Add(new PitchToken(PitchKind.InPlay, b, s));
                break;
        }

        return new PitchSequence(tokens);
    }

    /// <summary>打席固有の材料を1つの ulong シードへ混ぜる（メインRNGに触れない独立ストリーム用）。</summary>
    public static ulong SeedFrom(int paIndex, int inning, bool isTop, int pitchCount, PlateAppearanceResult result)
    {
        var x = (ulong)(uint)paIndex * 0x9E3779B1UL;
        x ^= (ulong)(uint)inning << 20;
        x ^= isTop ? 0x1UL : 0x2UL;
        x ^= (ulong)(uint)pitchCount << 32;
        x ^= (ulong)(uint)(int)result << 48;
        return x;
    }

    // splitmix64 finalizer（シード撹拌。メインRNGストリームとは独立）。
    private static ulong Mix(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }
}
