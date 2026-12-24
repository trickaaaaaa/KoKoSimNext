using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 成長イベントの年間発生回数（issue #694）。1校（SeasonEngine の自校ロスター）を40年回して、
/// 上昇イベントが「たまに起きる福音」の頻度に収まっていることを固定する。
/// 2026-10-28 実測（seed 7）: 覚醒 1.7／大覚醒 0.13／伸びしろアップ 0.97／新球種 1.6／開眼 4.5（回/年）。
/// 新球種/磨く（NewPitch/PitchRefined）は <see cref="PitcherRoleResolver.LeansPitcher(DevelopingPlayer)"/> が
/// true の選手にしか発火しない。issue #1792 で判定が能力ベースへ移り、この40年1校シムの該当人数が
/// わずかに減ったぶん実測が 0.8→0.725（回/年）に下がった＝下限だけ 0.8→0.65 に広げる（PR参照）。
/// </summary>
public sealed class GrowthEventRateTests
{
    [Fact]
    public void UpwardEvents_FireAtTheIntendedYearlyRates()
    {
        const int years = 40;
        // 大覚醒は年0.13回＝40年1校では1〜2回しか出ず乱数の流れが少し動くだけで下限を割る（issue #2530）。3シード分（120年）を合算する。
        // 実測（怪我中の除外前＝0.05／後＝0.042・計5〜6回）は元から下限際なので、下限は「たまに起きる」ぶんの0.02に下げる。
        ulong[] seeds = { 7, 8, 9 };
        var counts = new Dictionary<GrowthEventType, int>();
        var ctx = new SeasonContext
        {
            GrowthObserver = n => counts[n.Type] = counts.TryGetValue(n.Type, out var v) ? v + 1 : 1,
        };
        foreach (var seed in seeds) SeasonEngine.Run(years, ctx, new Xoshiro256Random(seed));

        double PerYear(params GrowthEventType[] types)
        {
            var sum = 0;
            foreach (var t in types) sum += counts.TryGetValue(t, out var v) ? v : 0;
            return sum / (double)(years * seeds.Length);
        }

        Assert.InRange(PerYear(GrowthEventType.Awakening), 1.0, 3.0);
        Assert.InRange(PerYear(GrowthEventType.GrandAwakening), 0.02, 0.3);
        Assert.InRange(PerYear(GrowthEventType.GrowthSurge), 0.5, 1.5);
        Assert.InRange(PerYear(GrowthEventType.NewPitch, GrowthEventType.PitchRefined), 0.65, 2.5);
    }
}
