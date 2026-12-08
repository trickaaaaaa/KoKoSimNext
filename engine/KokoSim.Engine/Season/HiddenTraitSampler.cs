using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Season;

/// <summary>
/// 隠し能力の生成（親 issue #2043・設計書25 §2.7）。定義表（<see cref="HiddenTraitCatalog"/>）の行ごとに、平均の値の
/// まわりの正規分布（σ）を ±打ち切りで切って引き（外は引き直す）、行の格子に丸める。
///
/// <para><b>乱数は呼び出し側が専用の Fork（<see cref="HiddenTraitCatalog.StreamSalt"/> を混ぜた streamId）で根を渡し、
/// ここで行ごとにさらに <see cref="HiddenTraitDefinition.StreamSalt"/> で Fork する</b>＝既存の生成の乱数列を1つも
/// 消費せず（不変条件#2）、行を足しても消してもほかの行の値は変わらない。全選手に振る（投手らしさで薄めない・
/// 理由は <see cref="DeliveryQuirks"/> と同じ）。</para>
/// </summary>
public static class HiddenTraitSampler
{
    /// <summary>打ち切りの外を引き直す最大回数（届いたら平均の値）。</summary>
    private const int MaxRedraws = 32;

    /// <summary>定義表の全行を引く。</summary>
    public static HiddenTraits Sample(IRandomSource root, RosterCoefficients c, IReadOnlyList<HiddenTraitDefinition>? catalog = null)
        => FillMissing(HiddenTraits.Empty, root, c, catalog);

    /// <summary>
    /// <paramref name="catalog"/> の行のうち持っていないものだけを引いて足す（読み込み後の埋めも使う）。持っている行は1つも変えない。
    /// 同じ根なら <see cref="Sample"/> と同じ値になる（行ごとの Fork が同じ）。
    /// </summary>
    public static HiddenTraits FillMissing(HiddenTraits t, IRandomSource root, RosterCoefficients c,
        IReadOnlyList<HiddenTraitDefinition>? catalog = null)
    {
        var defs = catalog ?? HiddenTraitCatalog.All;
        foreach (var d in defs)
        {
            if (t.Has(d.Id)) continue;
            t = d.ZeroSumGroup is { } g ? DrawGroup(t, g, defs, root, c) : t.With(d.Id, Draw(d, root.Fork(d.StreamSalt), c));
        }
        return t;
    }

    /// <summary>
    /// 平均0にそろえる組（守備の内訳 #2071）の持っていない行をまとめて引く。行ごとの Fork で打ち切り正規分布を引き、
    /// 組の合計（持っている行も含む）が0になるよう持っていない行の平均を引き、格子に丸めて端数を合計0に戻す
    /// （丸めのずれが大きい行から1段ずつ・同点は表の順）。
    /// </summary>
    private static HiddenTraits DrawGroup(HiddenTraits t, string group, IReadOnlyList<HiddenTraitDefinition> defs,
        IRandomSource root, RosterCoefficients c)
    {
        var missing = new List<HiddenTraitDefinition>();
        var present = 0.0;
        foreach (var d in defs)
        {
            if (d.ZeroSumGroup != group) continue;
            if (t.TryGet(d.Id, out var v)) present += v - d.Neutral;
            else missing.Add(d);
        }
        var raw = new double[missing.Count];
        for (var i = 0; i < raw.Length; i++)
            raw[i] = Truncated(root.Fork(missing[i].StreamSalt), missing[i].Sigma(c), missing[i].Clip(c));
        var shift = (present + Sum(raw)) / raw.Length;
        var step = missing[0].Step;
        var snapped = new double[raw.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            raw[i] -= shift;
            snapped[i] = Snap(raw[i], step);
        }
        // 丸めの端数で合計が present の打ち消しからずれたら、ずれの大きい行から1段ずつ戻す。
        var excess = (int)Math.Round((Sum(snapped) + present) / step);
        while (excess != 0)
        {
            var dir = Math.Sign(excess);
            var pick = -1;
            for (var i = 0; i < raw.Length; i++)
                if (pick < 0 || (snapped[i] - raw[i]) * dir > (snapped[pick] - raw[pick]) * dir) pick = i;
            snapped[pick] = Snap(snapped[pick] - dir * step, step);
            excess -= dir;
        }
        for (var i = 0; i < raw.Length; i++) t = t.With(missing[i].Id, Snap(missing[i].Neutral + snapped[i], step));
        return t;
    }

    private static double Sum(double[] xs)
    {
        var s = 0.0;
        foreach (var x in xs) s += x;
        return s;
    }

    /// <summary>1行を引く（打ち切り正規分布→格子に丸め→Lv は表示の 1〜99 に収める）。</summary>
    public static double Draw(HiddenTraitDefinition d, IRandomSource rng, RosterCoefficients c)
    {
        var offset = Truncated(rng, d.Sigma(c), d.Clip(c));
        var v = Snap(d.Neutral + offset, d.Step);
        return d.Kind == HiddenTraitKind.Level ? MathUtil.Clamp(v, AbilityScale.DisplayMin, 99) : v;
    }

    private static double Truncated(IRandomSource rng, double sigma, double clip)
    {
        if (sigma <= 0.0 || clip <= 0.0) return 0.0;
        for (var i = 0; i < MaxRedraws; i++)
        {
            var v = rng.NextGaussian(0.0, sigma);
            if (Math.Abs(v) <= clip) return v;
        }
        return 0.0;
    }

    /// <summary>格子に丸める（0.01 刻みなら小数2桁に揃え、浮動小数の端数を残さない）。</summary>
    internal static double Snap(double v, double step)
    {
        if (step <= 0.0) return v;
        var snapped = Math.Round(v / step, MidpointRounding.AwayFromZero) * step;
        return Math.Round(snapped, 10);
    }
}
