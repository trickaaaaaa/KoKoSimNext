using System;
using System.Collections.Generic;

namespace KokoSim.Engine.Analytics.Events;

/// <summary>
/// 保存する桁への丸め（設計書24 §10.3）。<b>積むときに丸める</b>＝保存して読み直しても指標が1つも変わらない。
/// セーブ（AnalyticsSaves）はここと同じ物差しの整数で焼く。
/// </summary>
public static class GameEventRounding
{
    /// <summary>
    /// 球の位置と変化量は mm（ゾーンの縁は 21.6cm。cm に丸めると 1cm 刻みで縁がずれ、縁の球の内外が入れ替わる）。
    /// mm に丸めた球は縁の線上に来ることがある。線上は <c>StrikeZone.Contains</c> が内側に数える。
    /// </summary>
    internal const double Fine = 1000.0;
    /// <summary>着地点・飛距離は cm。滞空は 0.01 秒。</summary>
    internal const double Cm = 100.0;
    /// <summary>球速・初速は 0.1km/h、角度は 0.1 度。</summary>
    internal const double Tenth = 10.0;

    /// <summary>NaN・無限大・int に収まらない値は 0（JSON の小数と同じ扱い・#1225。セーブを読めなくしない・#3002-6）。</summary>
    internal static int ToInt(double v, double scale)
    {
        var x = Math.Round(v * scale, MidpointRounding.AwayFromZero);
        if (double.IsNaN(x) || x < int.MinValue + 1.0 || x > int.MaxValue) return 0;
        return (int)x;
    }
    internal static double ToDouble(int n, double scale) => n / scale;

    private static double R(double v, double scale) => ToDouble(ToInt(v, scale), scale);
    private static double? R(double? v, double scale) => v is { } x ? R(x, scale) : (double?)null;

    public static GameEventLog Round(GameEventLog g)
    {
        var pas = new List<PlateAppearanceEvent>(g.PlateAppearances.Count);
        foreach (var pa in g.PlateAppearances)
        {
            var pitches = new List<PitchEvent>(pa.Pitches.Count);
            foreach (var p in pa.Pitches)
                pitches.Add(p with
                {
                    LocationX = R(p.LocationX, Fine), LocationY = R(p.LocationY, Fine),
                    AimX = R(p.AimX, Fine), AimY = R(p.AimY, Fine), VelocityKmh = R(p.VelocityKmh, Tenth),
                    VerticalBreakM = R(p.VerticalBreakM, Fine), HorizontalBreakM = R(p.HorizontalBreakM, Fine),
                    EdgeStrikeProbability = R(p.EdgeStrikeProbability, Fine),
                });
            pas.Add(pa with
            {
                Pitches = pitches,
                BattedBall = pa.BattedBall is not { } b ? null : b with
                {
                    ExitVelocityKmh = R(b.ExitVelocityKmh, Tenth), LaunchAngleDeg = R(b.LaunchAngleDeg, Tenth),
                    BearingDeg = R(b.BearingDeg, Tenth), MaxExitVelocityKmh = R(b.MaxExitVelocityKmh, Tenth),
                    ContactQuality = R(b.ContactQuality, Fine), PitchX = R(b.PitchX, Fine), PitchY = R(b.PitchY, Fine),
                    LandingX = R(b.LandingX, Cm), LandingZ = R(b.LandingZ, Cm), RangeM = R(b.RangeM, Cm),
                    HangTimeSeconds = R(b.HangTimeSeconds, Cm),
                    AverageMarginSeconds = R(b.AverageMarginSeconds, Fine),
                },
            });
        }
        var spins = new List<PitchSpinLine>(g.Header.Spins.Count);
        foreach (var s in g.Header.Spins) spins.Add(s with { Rpm = R(s.Rpm, 1.0) });
        var releases = new List<PitcherReleaseLine>(g.Header.Releases.Count);
        foreach (var l in g.Header.Releases)
            releases.Add(l with
            {
                FastballClockDeg = R(l.FastballClockDeg, Cm), ExtensionM = R(l.ExtensionM, Fine),
                HeightM = R(l.HeightM, Fine), SideM = R(l.SideM, Fine),
            });
        return g with { Header = g.Header with { Spins = spins, Releases = releases }, PlateAppearances = pas };
    }
}
