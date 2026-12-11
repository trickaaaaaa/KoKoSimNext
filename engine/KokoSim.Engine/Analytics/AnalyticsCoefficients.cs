using System.Collections.Generic;
using KokoSim.Engine.Nation;

namespace KokoSim.Engine.Analytics;

/// <summary>
/// 選手成績の詳細分析の閾値・下限・定数（設計書24 §1.3・不変条件#4＝<c>data/coefficients.yaml</c> の <c>analytics:</c> と同値）。
/// 表示専用＝乱数も物理層も通らないので、値を変えても統計帯は動かない。比の線・FIP の定数・分位は校正（issue #1911）で決めた。
/// </summary>
public sealed class AnalyticsCoefficients
{
    // --- 打球の線（§3） ---
    /// <summary>Hard の下限（初速÷満初速）。実測の上位30%点。</summary>
    public double HardMinRatio { get; set; } = 0.85;
    /// <summary>Soft の上限（初速÷満初速。この値未満が Soft）。実測の下位20%点。</summary>
    public double SoftMaxRatio { get; set; } = 0.74;
    public double HardHitMinKmh { get; set; } = 145.0;
    /// <summary>Statcast の Hard-Hit（95mph）。参考値として別名で持つ。</summary>
    public double StatcastHardHitKmh { get; set; } = 152.9;
    public double BarrelMinKmh { get; set; } = 145.0;
    /// <summary>Barrel の角度の下限＝Base − PerKmh×(初速−BarrelMinKmh)、Floor で止める。</summary>
    public double BarrelLowBaseDeg { get; set; } = 24.0;
    public double BarrelLowPerKmh { get; set; } = 0.7;
    public double BarrelLowFloorDeg { get; set; } = 8.0;
    /// <summary>Barrel の角度の上限＝Base ＋ PerKmh×(初速−BarrelMinKmh)、Cap で止める。</summary>
    public double BarrelHighBaseDeg { get; set; } = 40.0;
    public double BarrelHighPerKmh { get; set; } = 0.5;
    public double BarrelHighCapDeg { get; set; } = 50.0;
    public double SweetSpotMinDeg { get; set; } = 8.0;
    public double SweetSpotMaxDeg { get; set; } = 24.0;
    /// <summary>センター方向とみなす方向の絶対値[°]。</summary>
    public double CenterHalfWidthDeg { get; set; } = 15.0;

    // --- 投手の係数（§5。係数はプロ野球の値・FIP の定数は防御率基準の実測） ---
    public double LobHomeRunFactor { get; set; } = 1.4;
    public double FipHomeRun { get; set; } = 13.0;
    public double FipWalk { get; set; } = 3.0;
    public double FipStrikeOut { get; set; } = 2.0;
    public double FipConstant { get; set; } = 3.50;

    // --- 切り口の線（§8） ---
    /// <summary>対強豪＝相手校のティアがこれ以上。</summary>
    public Tier StrongMinTier { get; set; } = Tier.B;
    /// <summary>対弱小＝相手校のティアがこれ以下。</summary>
    public Tier WeakMaxTier { get; set; } = Tier.E;
    public int CloseRunDiff { get; set; } = 2;
    public int LateInningFrom { get; set; } = 7;
    public int RecentGames { get; set; } = 10;
    /// <summary>年度別推移の期の境目（週・この週を含む）。春＝0〜、夏＝…〜、秋＝それ以降。</summary>
    public int SpringLastWeek { get; set; } = 12;
    public int SummerLastWeek { get; set; } = 17;
    public int AutumnLastWeek { get; set; } = 49;
    /// <summary>球速帯（G17）の真ん中の下限[km/h]。これ未満が遅い帯。平均的なチーム同士で全球の41%が遅い帯（2026-12-05）。</summary>
    public double VelocityBandMiddleMinKmh { get; set; } = 120.0;
    /// <summary>球速帯（G17）の速い帯の下限[km/h]。全球の18%・ストレートの32%が速い帯。</summary>
    public double VelocityBandFastMinKmh { get; set; } = 130.0;
    /// <summary>難しい打球（守備の H1〜H4）＝平均的な野手での余裕がこの秒以内（±・issue #2071・2026-12-08 オーナー承認）。</summary>
    public double HardPlayMarginSeconds { get; set; } = 0.3;
    /// <summary>強い打球（H3）の初速の下限[km/h]。</summary>
    public double StrongBallMinKmh { get; set; } = 150.0;
    /// <summary>高いフライ（H4）の滞空の下限[s]。</summary>
    public double HighFlyMinHangSeconds { get; set; } = 4.0;

    // --- 下限（R2。分母がこれ未満なら「サンプル不足」） ---
    /// <summary>打数・打席系。</summary>
    public int MinPlateAppearances { get; set; } = 20;
    /// <summary>打球系。</summary>
    public int MinBattedBalls { get; set; } = 15;
    /// <summary>フライを分母にする指標（IFFB%）。</summary>
    public int MinFlyBalls { get; set; } = 10;
    /// <summary>投球系。</summary>
    public int MinPitches { get; set; } = 50;
    /// <summary>スイングを分母にする指標（Contact%）。</summary>
    public int MinSwings { get; set; } = 30;
    /// <summary>投手の対戦打者系。</summary>
    public int MinBattersFaced { get; set; } = 20;
    /// <summary>球種別。</summary>
    public int MinPitchTypePitches { get; set; } = 20;
    /// <summary>ゾーン外の投球を分母にする指標（E12 縦外れ率・issue #2057・2026-12-06 オーナー承認）。</summary>
    public int MinOutOfZonePitches { get; set; } = 100;
    /// <summary>守備の打球を分母にする指標（H1〜H4・H6）。</summary>
    public int MinFieldingPlays { get; set; } = 20;
    /// <summary>併殺の機会（H5）。</summary>
    public int MinDoublePlayChances { get; set; } = 10;
    /// <summary>盗塁の企図（H7・捕手）。</summary>
    public int MinStealAttempts { get; set; } = 5;
    /// <summary>縁の見逃し（H8・捕手・issue #2072）。正捕手で1シーズン約80球の目安から仮に置いた。</summary>
    public int MinEdgeTakes { get; set; } = 50;

    /// <summary>
    /// 指標ごとの 10・25・50・75・90%点（平均的なチームの20試合。画面で比べる基準。issue #1911 の8000試合で測った値）。
    /// 能力で決まる分が0.10未満の指標と、測っていない指標は持たない＝基準を出さない。
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<double>> Quantiles { get; set; } = new Dictionary<string, IReadOnlyList<double>>
    {
        ["A12"] = new[] { 0.182, 0.221, 0.262, 0.304, 0.343 },
        ["A13"] = new[] { 0.249, 0.288, 0.329, 0.371, 0.409 },
        ["A14"] = new[] { 0.217, 0.273, 0.337, 0.405, 0.470 },
        ["A15"] = new[] { 0.473, 0.566, 0.667, 0.770, 0.870 },
        ["A17"] = new[] { 0.082, 0.107, 0.136, 0.165, 0.200 },
        ["A19"] = new[] { 0.013, 0.039, 0.072, 0.111, 0.154 },
        ["A20"] = new[] { 0.220, 0.260, 0.306, 0.351, 0.390 },
        ["A22"] = new[] { 0.179, 0.220, 0.263, 0.308, 0.348 },
        ["A25"] = new[] { 0.400, 0.500, 0.600, 0.700, 0.800 },
        ["B4"] = new[] { 0.086, 0.130, 0.181, 0.231, 0.279 },
        ["B5"] = new[] { 0.000, 0.014, 0.036, 0.063, 0.092 },
        ["B6"] = new[] { 0.210, 0.253, 0.308, 0.364, 0.419 },
        ["B7"] = new[] { 0.130, 0.171, 0.218, 0.266, 0.316 },
        ["B8"] = new[] { 0.367, 0.417, 0.470, 0.521, 0.565 },
        ["B13"] = new[] { 125.00, 127.70, 130.20, 132.40, 134.40 },
        ["B14"] = new[] { 138.90, 149.80, 158.80, 164.80, 168.10 },
        ["B15"] = new[] { 8.90, 10.90, 13.00, 15.20, 17.30 },
        ["B16"] = new[] { 0.313, 0.360, 0.412, 0.463, 0.508 },
        ["C3"] = new[] { 0.272, 0.300, 0.333, 0.366, 0.397 },
        ["C4"] = new[] { 0.784, 0.815, 0.844, 0.871, 0.893 },
        ["C5"] = new[] { 0.829, 0.859, 0.887, 0.912, 0.934 },
        ["C6"] = new[] { 0.683, 0.727, 0.774, 0.818, 0.854 },
        ["C7"] = new[] { 0.049, 0.060, 0.073, 0.088, 0.103 },
        ["D2"] = new[] { 1.86, 2.74, 3.63, 4.66, 6.05 },
        ["D8"] = new[] { 3.38, 4.27, 5.29, 6.16, 7.07 },
        ["D9"] = new[] { 0.083, 0.106, 0.130, 0.153, 0.175 },
        ["D10"] = new[] { 0.222, 0.246, 0.269, 0.293, 0.329 },
        ["D13"] = new[] { 7.32, 8.49, 9.68, 10.86, 12.70 },
        ["D14"] = new[] { 1.13, 1.28, 1.44, 1.64, 1.91 },
        ["D15"] = new[] { 1.99, 2.62, 3.22, 4.15, 5.40 },
        ["D17"] = new[] { 0.588, 0.643, 0.692, 0.736, 0.789 },
        ["D18"] = new[] { 3.10, 3.38, 3.72, 4.16, 4.74 },
        ["PC1"] = new[] { 0.420, 0.448, 0.471, 0.485, 0.499 },
        ["PC2"] = new[] { 0.563, 0.589, 0.607, 0.622, 0.637 },
        ["PC4"] = new[] { 0.801, 0.826, 0.852, 0.877, 0.899 },
        ["PC5"] = new[] { 0.848, 0.870, 0.892, 0.912, 0.931 },
        ["PC6"] = new[] { 0.705, 0.744, 0.782, 0.815, 0.847 },
        ["PC7"] = new[] { 0.046, 0.057, 0.068, 0.081, 0.093 },
        ["PC8"] = new[] { 0.543, 0.592, 0.627, 0.655, 0.676 },
        ["PC9"] = new[] { 0.431, 0.466, 0.497, 0.516, 0.530 },
        ["PB1"] = new[] { 0.300, 0.336, 0.371, 0.407, 0.450 },
        ["PB3"] = new[] { 0.108, 0.137, 0.163, 0.186, 0.215 },
        ["PB4"] = new[] { 0.169, 0.198, 0.227, 0.254, 0.294 },
        ["PB5"] = new[] { 0.024, 0.038, 0.050, 0.063, 0.083 },
        ["PB6"] = new[] { 0.241, 0.272, 0.300, 0.327, 0.356 },
        ["PB7"] = new[] { 0.159, 0.184, 0.205, 0.229, 0.259 },
        ["PB13"] = new[] { 129.70, 131.20, 132.70, 134.00, 135.60 },
        ["PB15"] = new[] { 10.70, 11.80, 12.70, 13.80, 15.00 },
        ["E1"] = new[] { 115.20, 117.80, 121.50, 124.00, 126.20 },
        ["E4"] = new[] { 30.70, 32.00, 33.40, 35.40, 37.30 },
        ["E5"] = new[] { -9.30, -8.50, -7.70, -6.90, -5.70 },
        ["E9"] = new[] { 37.80, 38.90, 40.00, 41.40, 43.20 },
    };

    /// <summary>Barrel か（設計書24 §3）。線の上は含む。</summary>
    public bool IsBarrel(double exitKmh, double launchDeg)
    {
        if (exitKmh < BarrelMinKmh) return false;
        var over = exitKmh - BarrelMinKmh;
        return launchDeg >= System.Math.Max(BarrelLowFloorDeg, BarrelLowBaseDeg - BarrelLowPerKmh * over)
               && launchDeg <= System.Math.Min(BarrelHighCapDeg, BarrelHighBaseDeg + BarrelHighPerKmh * over);
    }
}
