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
    public double FipConstant { get; set; } = 3.22;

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
    /// 指標ごとの 10・25・50・75・90%点（平均的なチームの20試合。画面で比べる基準。issue #2538 で測り直した値＝別々の240チーム・4万8千試合・2027-01-02）。
    /// 能力で決まる分が0.10未満の指標と、測っていない指標は持たない＝基準を出さない。
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<double>> Quantiles { get; set; } = new Dictionary<string, IReadOnlyList<double>>
    {
        ["A12"] = new[] { 0.180, 0.224, 0.268, 0.313, 0.352 },
        ["A13"] = new[] { 0.265, 0.310, 0.355, 0.399, 0.439 },
        ["A14"] = new[] { 0.207, 0.265, 0.329, 0.396, 0.459 },
        ["A15"] = new[] { 0.485, 0.582, 0.685, 0.788, 0.885 },
        ["A17"] = new[] { 0.073, 0.098, 0.130, 0.166, 0.203 },
        ["A19"] = new[] { 0.000, 0.027, 0.056, 0.093, 0.132 },
        ["A22"] = new[] { 0.175, 0.220, 0.269, 0.317, 0.359 },
        ["B4"] = new[] { 0.117, 0.171, 0.231, 0.293, 0.346 },
        ["B5"] = new[] { 0.027, 0.051, 0.084, 0.122, 0.157 },
        ["B6"] = new[] { 0.239, 0.290, 0.347, 0.406, 0.463 },
        ["B7"] = new[] { 0.163, 0.206, 0.259, 0.315, 0.368 },
        ["B13"] = new[] { 125.50, 128.67, 131.80, 134.48, 136.77 },
        ["B14"] = new[] { 141.10, 152.80, 161.50, 168.13, 173.71 },
        ["B15"] = new[] { 8.82, 10.87, 13.10, 15.37, 17.43 },
        ["C3"] = new[] { 0.215, 0.245, 0.279, 0.314, 0.348 },
        ["C4"] = new[] { 0.776, 0.813, 0.848, 0.879, 0.905 },
        ["C5"] = new[] { 0.814, 0.850, 0.884, 0.913, 0.936 },
        ["C6"] = new[] { 0.680, 0.730, 0.783, 0.832, 0.872 },
        ["C7"] = new[] { 0.042, 0.054, 0.068, 0.085, 0.103 },
        ["D2"] = new[] { 1.91, 2.83, 3.84, 5.06, 6.57 },
        ["D8"] = new[] { 3.05, 4.03, 5.02, 6.14, 7.23 },
        ["D9"] = new[] { 0.074, 0.097, 0.122, 0.150, 0.178 },
        ["D10"] = new[] { 0.220, 0.248, 0.277, 0.306, 0.340 },
        ["D11"] = new[] { 0.207, 0.240, 0.274, 0.308, 0.343 },
        ["D12"] = new[] { 0.211, 0.243, 0.277, 0.312, 0.353 },
        ["D13"] = new[] { 6.99, 8.19, 9.52, 10.95, 12.78 },
        ["D14"] = new[] { 1.11, 1.28, 1.46, 1.68, 1.96 },
        ["D15"] = new[] { 1.81, 2.59, 3.55, 4.75, 6.09 },
        ["D17"] = new[] { 0.609, 0.659, 0.706, 0.755, 0.811 },
        ["D18"] = new[] { 3.03, 3.47, 4.00, 4.64, 5.40 },
        ["PC1"] = new[] { 0.396, 0.422, 0.448, 0.470, 0.491 },
        ["PC2"] = new[] { 0.567, 0.591, 0.611, 0.628, 0.644 },
        ["PC3"] = new[] { 0.237, 0.258, 0.278, 0.299, 0.319 },
        ["PC4"] = new[] { 0.791, 0.826, 0.861, 0.892, 0.914 },
        ["PC5"] = new[] { 0.829, 0.862, 0.892, 0.918, 0.939 },
        ["PC6"] = new[] { 0.687, 0.732, 0.783, 0.826, 0.859 },
        ["PC7"] = new[] { 0.037, 0.048, 0.062, 0.077, 0.093 },
        ["PC8"] = new[] { 0.524, 0.567, 0.607, 0.644, 0.676 },
        ["PC9"] = new[] { 0.445, 0.474, 0.507, 0.540, 0.574 },
        ["PB1"] = new[] { 0.238, 0.281, 0.331, 0.380, 0.432 },
        ["PB3"] = new[] { 0.125, 0.158, 0.195, 0.240, 0.286 },
        ["PB4"] = new[] { 0.166, 0.206, 0.247, 0.292, 0.335 },
        ["PB5"] = new[] { 0.052, 0.071, 0.093, 0.117, 0.144 },
        ["PB6"] = new[] { 0.261, 0.300, 0.341, 0.385, 0.429 },
        ["PB7"] = new[] { 0.193, 0.226, 0.260, 0.295, 0.332 },
        ["PB8"] = new[] { 0.330, 0.364, 0.395, 0.426, 0.462 },
        ["PB9"] = new[] { 0.040, 0.068, 0.098, 0.133, 0.170 },
        ["PB13"] = new[] { 127.64, 130.03, 132.61, 134.87, 136.87 },
        ["PB15"] = new[] { 9.97, 11.60, 13.23, 14.81, 16.31 },
        ["E1"] = new[] { 113.53, 116.84, 120.39, 124.01, 127.06 },
        ["E4"] = new[] { 20.95, 25.09, 29.74, 32.17, 33.72 },
        ["E5"] = new[] { -8.71, -4.06, 1.74, 6.76, 12.19 },
        ["E9"] = new[] { 33.77, 35.22, 37.08, 39.00, 40.97 },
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
