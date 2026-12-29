using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Tactics;

/// <summary>
/// 走者状況（一塁・二塁の占有、アウト数）→初期守備位置の変換（issue #2122・設計書09 §2.1 追補）。
/// <see cref="AlignmentTactics.Adjust"/>（守備指示）の<b>後</b>に重ねる純関数。効果は幾何（物理）から
/// そのまま出る（不変条件#1）＝「走者一塁では一二塁間をゴロが抜けやすい」「併殺態勢だと二遊間は抜けにくいが
/// 三遊間・一二塁間は広い」を式を足さずに出す。
///
/// <para>2026-12-06 オーナー決定（issue #2122）:</para>
/// <list type="bullet">
/// <item>一塁手のベース付き: 走者一塁・<b>二塁が空きのときだけ</b>（一塁・一三塁で付く。一二塁・満塁は定位置）。
/// アウト数・点差・打者の左右では外さない。</item>
/// <item>併殺態勢: 走者一塁・2アウト未満でいつも（一塁・一二塁・一三塁・満塁）。二塁手・遊撃手が二塁へ寄る。位置は打者の左右によらない
/// （2026-12-29 オーナー決定。<see cref="BatterSideAlignment"/> はこのとき二遊間を動かさない）。</item>
/// <item>二塁走者へのけん制位置: 遊撃手だけが二塁寄りに立つ（走者二塁のとき）。</item>
/// <item>守備指示との重ね方: 指示（内野前進・後退・バントシフト）を優先し、併殺態勢・二塁けん制はそのときだけ退く。
/// 一塁手のベース付きは続ける（バントシフトで一塁手がチャージするときだけチャージが勝つ）。</item>
/// </list>
/// </summary>
public static class RunnerAlignment
{
    /// <summary>一塁・二塁ベースの対角成分 [m]（本塁からの座標）。塁間は全球場共通
    /// （<see cref="FieldGeometry.StandardBaseDistanceM"/>）なので定数として扱って差し支えない。</summary>
    private static readonly double Diag = FieldGeometry.StandardBaseDistanceM * Math.Sqrt(0.5);

    /// <summary>一塁ベースの座標（本塁原点。<see cref="FieldGeometry.FirstBase"/> と同じ式）。
    /// 標準守備位置（線際・深め）とは別物＝ベースに付くときはここへ立つ。</summary>
    private static readonly Vector3D FirstBasePoint = new(Diag, 0, Diag);

    private static bool ManualInfield(DefensiveTactics tactics) => tactics.Infield != DefenseDepth.Normal || tactics.BuntShift;

    /// <summary>二遊間が併殺態勢を取るか（走者一塁・2アウト未満で、内野の深さ指示もバントシフトも無い）。</summary>
    public static bool IsDoublePlayDepth(bool onFirst, int outs, DefensiveTactics tactics)
        => !ManualInfield(tactics) && onFirst && outs < 2;

    /// <summary>
    /// 守備指示適用後の配置（<paramref name="fielders"/>）に、走者状況を重ねる。塁状況・アウト数・守備指示が
    /// どれも無風（走者なし、または条件に当たらない）なら入力をそのまま返す。
    /// </summary>
    /// <param name="fielders"><see cref="AlignmentTactics.Adjust"/> 済みの配置（9人）。</param>
    /// <param name="onFirst">一塁に走者がいるか。</param>
    /// <param name="onSecond">二塁に走者がいるか。</param>
    /// <param name="outs">現在のアウト数（0〜2）。</param>
    /// <param name="tactics">この球の守備指示（内野前進・後退・バントシフト）。</param>
    /// <param name="c">寄せ量の係数。</param>
    public static IReadOnlyList<Fielder> Adjust(
        IReadOnlyList<Fielder> fielders, bool onFirst, bool onSecond, int outs,
        DefensiveTactics tactics, TacticsCoefficients c)
    {
        // 一塁手のベース付き: 二塁が空きのときだけ（一塁・一三塁）。バントシフトのチャージにだけ負ける。
        var firstBaseHeld = onFirst && !onSecond && !tactics.BuntShift;
        // 内野の深さ指示（前進/後退）かバントシフトが出ていれば、併殺態勢・二塁けん制は退く
        // （守備指示を優先・ベース付きは残す、2026-12-06 オーナー決定）。
        var manualInfieldActive = ManualInfield(tactics);
        var doublePlayActive = IsDoublePlayDepth(onFirst, outs, tactics);
        var pickoffLeanActive = !manualInfieldActive && onSecond;

        if (!firstBaseHeld && !doublePlayActive && !pickoffLeanActive) return fielders;

        var list = new List<Fielder>(fielders.Count);
        foreach (var f in fielders)
        {
            switch (f.Position)
            {
                case FieldPosition.FirstBase when firstBaseHeld:
                    list.Add(f with
                    {
                        Location = new Vector3D(
                            FirstBasePoint.X + c.FirstBaseHoldFoulOffsetM,
                            f.Location.Y,
                            FirstBasePoint.Z - c.FirstBaseHoldHomeOffsetM),
                    });
                    break;
                case FieldPosition.SecondBase when doublePlayActive:
                    list.Add(f with
                    {
                        Location = new Vector3D(
                            f.Location.X - c.DoublePlayLateralShiftM,
                            f.Location.Y,
                            f.Location.Z - c.DoublePlayForwardShiftM),
                    });
                    break;
                case FieldPosition.Shortstop when doublePlayActive || pickoffLeanActive:
                {
                    // 併殺態勢＋二塁けん制が重なる場面（例: 一二塁）は寄りを足すが、二塁ベースへ
                    // 寄りすぎないよう合計に上限を置く（実装メモ, issue #2122）。
                    var lateral = (doublePlayActive ? c.DoublePlayShortstopLateralShiftM : 0.0)
                                  + (pickoffLeanActive ? c.SecondBasePickoffLateralShiftM : 0.0);
                    lateral = Math.Min(lateral, c.ShortstopMaxLateralShiftTowardSecondM);
                    var forward = doublePlayActive ? c.DoublePlayShortstopForwardShiftM : 0.0;
                    list.Add(f with
                    {
                        Location = new Vector3D(f.Location.X + lateral, f.Location.Y, f.Location.Z - forward),
                    });
                    break;
                }
                default:
                    list.Add(f);
                    break;
            }
        }
        return list;
    }
}
