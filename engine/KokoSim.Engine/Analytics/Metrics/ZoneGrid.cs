using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Analytics.Metrics;

/// <summary>
/// ゾーンのマス割り（設計書24・issue #1968）。向きは捕手から見た向き＝エンジンの X と同じ（左＝三塁側＝−X）。
/// マスの番号は上の段の左から右へ、行ごとに数える（0 が左上）。
/// <list type="bullet">
/// <item>3×3: ストライクゾーンを縦横3等分した9マス。縁の線上の球（右端・下端も）は内側のマス。枠の外の球は X・Y をゾーンの範囲に丸めて、いちばん近いマスに数える</item>
/// <item>5×5: 3×3 の外側に同じ大きさのマスを1周足した25マス。縁の線上の球は四辺とも内側の3×3。外へ大きく外れた球は外枠に丸めて、外側1周のいちばん近いマスに数える</item>
/// </list>
/// </summary>
public static class ZoneGrid
{
    public const int InnerSize = 3;
    public const int OuterSize = 5;

    /// <summary>3×3 のマス（0〜8）。</summary>
    public static int Cell3(StrikeZone zone, double x, double y)
        => Cell(zone, x, y, InnerSize, ring: 0);

    /// <summary>5×5 のマス（0〜24）。真ん中の3×3（行・列 1〜3）がゾーン。</summary>
    public static int Cell5(StrikeZone zone, double x, double y)
        => Cell(zone, x, y, OuterSize, ring: 1);

    private static int Cell(StrikeZone zone, double x, double y, int size, int ring)
    {
        var w = 2.0 * zone.HalfWidthM / InnerSize;
        var h = (zone.TopM - zone.BottomM) / InnerSize;
        var left = -zone.HalfWidthM - ring * w;
        var top = zone.TopM + ring * h;
        // ゾーンの範囲の中（縁の線上を含む＝StrikeZone.Contains と同じ）は、軸ごとに内側の3マスへ入れる。
        // 5×5 では右端・下端の線上が外側のマスへ落ちるのを防ぐ（左端・上端は floor で内側に入る）。
        var col = x >= -zone.HalfWidthM && x <= zone.HalfWidthM
            ? ring + Clamp((int)Math.Floor((x + zone.HalfWidthM) / w), InnerSize)
            : Clamp((int)Math.Floor((x - left) / w), size);
        var row = y >= zone.BottomM && y <= zone.TopM
            ? ring + Clamp((int)Math.Floor((zone.TopM - y) / h), InnerSize)
            : Clamp((int)Math.Floor((top - y) / h), size);
        return row * size + col;
    }

    // 範囲の外へ出た球は端のマスに丸める。
    private static int Clamp(int i, int size) => i < 0 ? 0 : i >= size ? size - 1 : i;
}

/// <summary>ゾーン別打率と投球位置の集計（画面に計算を書かないため、ここだけで数える）。</summary>
public static class ZoneGridMetrics
{
    /// <summary>ゾーン別打率の値の ID（マスの番号を後ろに付ける: ZA0〜ZA8）。</summary>
    public const string BattingAverageId = "ZA";
    /// <summary>投球位置の値の ID（ZPL＝対左打者・ZPR＝対右打者。マスの番号を後ろに付ける: ZPL0〜ZPR24）。</summary>
    public const string PitchLocationId = "ZP";

    /// <summary>
    /// ゾーン別打率（3×3・9マス）。打数の打席を、決着した球（打席の最後の球）の着弾位置のマスに数える。
    /// 三振も打数に入れる。四球・死球・犠打・犠飛は打数でないので数えない。分母0は「なし」、20打数未満はサンプル不足。
    /// </summary>
    public static IReadOnlyList<MetricValue> BattingAverage(MetricInputs inputs)
    {
        var hits = new int[InnerCells];
        var atBats = new int[InnerCells];
        foreach (var pa in inputs.Pas)
        {
            if (!pa.IsAtBat || pa.Pitches.Count == 0) continue;
            var last = pa.Pitches[pa.Pitches.Count - 1];
            var cell = ZoneGrid.Cell3(inputs.Zone, last.LocationX, last.LocationY);
            atBats[cell]++;
            if (pa.Result is { } r && r.IsHit()) hits[cell]++;
        }
        var min = inputs.Coefficients.MinPlateAppearances;
        return Enumerable.Range(0, InnerCells)
            .Select(i => Rate(BattingAverageId + i, hits[i], atBats[i], atBats[i], min)).ToList();
    }

    /// <summary>
    /// 投球位置（5×5・25マス）。その打席側への投球（R4＝ピッチアウトとバントの構えを除く）のうち、そのマスに来た割合。
    /// 投球が0なら全マス「なし」。50球未満はサンプル不足（全マス同じ状態）。打席側は実際に立った側（R6）。
    /// </summary>
    public static IReadOnlyList<MetricValue> PitchLocation(MetricInputs inputs, Handedness batterSide)
    {
        var counts = new int[OuterCells];
        var total = 0;
        foreach (var p in inputs.Thrown)
        {
            if (p.BatterSide != batterSide) continue;
            counts[ZoneGrid.Cell5(inputs.Zone, p.LocationX, p.LocationY)]++;
            total++;
        }
        var id = PitchLocationId + (batterSide == Handedness.Left ? "L" : "R");
        var min = inputs.Coefficients.MinPitches;
        return Enumerable.Range(0, OuterCells).Select(i => Rate(id + i, counts[i], total, total, min)).ToList();
    }

    private const int InnerCells = ZoneGrid.InnerSize * ZoneGrid.InnerSize;
    private const int OuterCells = ZoneGrid.OuterSize * ZoneGrid.OuterSize;

    private static MetricValue Rate(string id, int num, int den, int sample, int min)
    {
        if (den == 0) return new MetricValue(id, null, num, den, MetricState.None);
        var state = sample < min ? MetricState.Insufficient : MetricState.Normal;
        return new MetricValue(id, (double)num / den, num, den, state);
    }
}
