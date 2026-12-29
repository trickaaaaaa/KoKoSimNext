using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Tactics;

/// <summary>
/// 打者の左右→内野の初期守備位置（設計書09 §2.1b・2026-12-29 オーナー決定）。標準の位置（<see cref="FieldGeometry"/>）は右打者のもので、
/// 左打者では二塁手が一塁側・前へ、遊撃手が二塁側へ、三塁手が線から離れて深く動く。守備指示（<see cref="AlignmentTactics"/>）と
/// 走者状況（<see cref="RunnerAlignment"/>）の<b>前</b>に重ねる純関数。効果は幾何（物理）からそのまま出る（不変条件#1）。
///
/// <list type="bullet">
/// <item>併殺態勢（走者一塁・2アウト未満）では動かさない＝打者の左右によらず同じ位置（オーナー決定）。</item>
/// <item>三塁手は、走者一塁・2アウト未満とバントシフトでは下げない（送りバントに備える）。</item>
/// </list>
/// </summary>
public static class BatterSideAlignment
{
    /// <summary>基準の配置に、左打者の寄せを重ねる。右打者なら入力をそのまま返す。</summary>
    /// <param name="fielders">基準の配置（9人・標準の位置）。</param>
    /// <param name="batterLeft">打者が左打席に立つか（両打ちは投手の利き腕で解決した後）。</param>
    /// <param name="onFirst">一塁に走者がいるか。</param>
    /// <param name="outs">現在のアウト数（0〜2）。</param>
    /// <param name="tactics">この球の守備指示。</param>
    /// <param name="c">寄せ量の係数。</param>
    public static IReadOnlyList<Fielder> Adjust(
        IReadOnlyList<Fielder> fielders, bool batterLeft, bool onFirst, int outs, DefensiveTactics tactics, TacticsCoefficients c)
    {
        if (!batterLeft) return fielders;
        var middle = !RunnerAlignment.IsDoublePlayDepth(onFirst, outs, tactics);
        var third = !tactics.BuntShift && !(onFirst && outs < 2);
        if (!middle && !third) return fielders;

        var list = new List<Fielder>(fielders.Count);
        foreach (var f in fielders)
        {
            var (x, z) = f.Position switch
            {
                FieldPosition.SecondBase when middle => (c.LeftBatterSecondBaseShiftXM, c.LeftBatterSecondBaseShiftZM),
                FieldPosition.Shortstop when middle => (c.LeftBatterShortstopShiftXM, c.LeftBatterShortstopShiftZM),
                FieldPosition.ThirdBase when third => (c.LeftBatterThirdBaseShiftXM, c.LeftBatterThirdBaseShiftZM),
                _ => (0.0, 0.0),
            };
            list.Add(x == 0.0 && z == 0.0 ? f : f with { Location = new Vector3D(f.Location.X + x, f.Location.Y, f.Location.Z + z) });
        }
        return list;
    }
}
