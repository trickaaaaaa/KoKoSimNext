using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation.Roster;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// AI校の成長量の逆算（<see cref="AiRosterCycle.SolveG"/>）は、能力に乗る整数の量が同じ g を測り直さない（issue #3151）。
/// 毎回測る元の解き方と、返す g も当たっている量も1ビットも変わらない（不変条件#2）。
/// </summary>
public sealed class AiRosterGrowthSolveTests
{
    private static int Round(double v) => Math.Max(0, (int)Math.Round(v));

    /// <summary>2年は満額・3年は控えめ・1年は伸びない（実際の学年係数と同じ形）。</summary>
    private static (int, int, int) Levels(double g) => (0, Round(g), Round(0.7 * g));

    /// <summary>使い回しを入れる前の解き方（毎回当てて測る）。突き合わせ専用の写し。</summary>
    private static double SolveMeasuringEveryTime(Action<double> apply, Func<double> overall, double target, bool correction, double maxG)
    {
        double OverallAt(double g) { apply(g); return overall(); }

        var overallAtZero = 0.0;
        if (correction)
        {
            overallAtZero = OverallAt(0);
            if (overallAtZero >= target) return 0;
        }
        double lo = 0.0, hi = maxG;
        var overallAtHi = OverallAt(hi);
        if (overallAtHi < target)
        {
            if (!correction) return hi;
            var bestG = 0.0;
            var bestOverall = overallAtZero;
            for (var gi = 5.0; gi < hi; gi += 5.0)
            {
                var o = OverallAt(gi);
                if (o > bestOverall) { bestOverall = o; bestG = gi; }
            }
            if (overallAtHi > bestOverall) bestG = hi;
            apply(bestG);
            return bestG;
        }
        for (var i = 0; i < 26; i++)
        {
            var mid = (lo + hi) / 2;
            if (OverallAt(mid) < target) lo = mid; else hi = mid;
        }
        if (correction && lo > 0 && OverallAt(lo) < overallAtZero) { apply(0); return 0; }
        apply(lo);
        return lo;
    }

    /// <summary>おおむね右上がりで、ところどころ下がる（二刀流の選抜で選手層が崩れる谷）総合。量の組だけで決まる。</summary>
    private static Dictionary<(int, int, int), double> RandomOveralls(Random rng, double maxG)
    {
        var start = 30 + rng.NextDouble() * 40;
        var slope = rng.NextDouble() * 0.9;
        var noise = rng.Next(3) * 2.0;
        var table = new Dictionary<(int, int, int), double>();
        for (var g = 0.0; g <= maxG; g += 0.01)
            if (!table.ContainsKey(Levels(g)))
                table[Levels(g)] = start + slope * g + (rng.NextDouble() - 0.5) * noise;
        return table;
    }

    [Theory]
    [InlineData(false, 40.0)]
    [InlineData(false, 60.0)]
    [InlineData(true, 40.0)]
    [InlineData(true, 60.0)]
    public void SolveG_ReturnsTheSameGrowth_AsMeasuringEveryTime(bool correction, double maxG)
    {
        var rng = new Random(3151);
        var branches = new HashSet<string>();
        for (var trial = 0; trial < 500; trial++)
        {
            var overalls = RandomOveralls(rng, maxG);
            var target = 30 + rng.NextDouble() * 65;

            (int, int, int) applied = (-1, -1, -1), expectedApplied = (-1, -1, -1);
            var measured = 0;
            var expected = SolveMeasuringEveryTime(g => expectedApplied = Levels(g), () => overalls[expectedApplied], target, correction, maxG);
            var actual = AiRosterCycle.SolveG(Levels, g => applied = Levels(g), () => { measured++; return overalls[applied]; },
                target, correction, maxG);

            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
            Assert.Equal(expectedApplied, applied);   // 返す g の量が当たったまま終わる
            Assert.True(measured <= 14, $"測った回数が多い: {measured}");   // 毎回測ると 27〜29回
            branches.Add(actual == 0 ? "0" : actual >= maxG ? "上限" : "途中");
        }
        Assert.Equal(3, branches.Count);   // 伸ばさない・上限・途中の3通りとも通っている
    }
}
