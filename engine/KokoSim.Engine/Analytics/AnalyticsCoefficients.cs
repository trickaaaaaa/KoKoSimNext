using KokoSim.Engine.Nation;

namespace KokoSim.Engine.Analytics;

/// <summary>
/// 選手成績の詳細分析の閾値・下限・定数（設計書24 §1.3・不変条件#4＝<c>data/coefficients.yaml</c> の <c>analytics:</c> と同値）。
/// 表示専用＝乱数も物理層も通らないので、値を変えても統計帯は動かない。「仮」は校正（issue #1911）で確定する。
/// </summary>
public sealed class AnalyticsCoefficients
{
    // --- 打球の線（§3） ---
    /// <summary>Hard の下限（初速÷満初速）。仮。</summary>
    public double HardMinRatio { get; set; } = 0.85;
    /// <summary>Soft の上限（初速÷満初速。この値未満が Soft）。仮。</summary>
    public double SoftMaxRatio { get; set; } = 0.70;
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
    public double SquaredUpRatio { get; set; } = 0.80;

    // --- 投手の係数（§5。仮＝プロ野球の値。FIP の定数は1000試合の失点基準） ---
    public double LobHomeRunFactor { get; set; } = 1.4;
    public double FipHomeRun { get; set; } = 13.0;
    public double FipWalk { get; set; } = 3.0;
    public double FipStrikeOut { get; set; } = 2.0;
    public double FipConstant { get; set; } = 4.96;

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

    /// <summary>Barrel か（設計書24 §3）。線の上は含む。</summary>
    public bool IsBarrel(double exitKmh, double launchDeg)
    {
        if (exitKmh < BarrelMinKmh) return false;
        var over = exitKmh - BarrelMinKmh;
        return launchDeg >= System.Math.Max(BarrelLowFloorDeg, BarrelLowBaseDeg - BarrelLowPerKmh * over)
               && launchDeg <= System.Math.Min(BarrelHighCapDeg, BarrelHighBaseDeg + BarrelHighPerKmh * over);
    }
}
