namespace KokoSim.Engine.Season;

/// <summary>
/// 能力別 trainability（伸ばしやすさ）係数（Issue #114, 設計書02 §5.1）。
/// 能力の「素質の形（内在特性）」を表し、経験値加算時に <see cref="DevelopingPlayer.GrowthMultiplier"/>
/// （分野別の伸びしろ・個体差）とは別に乗算する。どの学校に行っても変わらない＝環境倍率（監督指導力・
/// 施設, #115）とは直交する。既定は data/coefficients.yaml training.trainability の校正値と一致させる
/// （issue #402: 実ゲームと sim の係数を揃え、CoefficientsDefaultsConsistencyTests で乖離を止める）。
///
/// 方針（会話 2026-07-22 で確定）:
/// ・足(Speed) のみ素質固定＝フラット（&lt;1.0でほぼ伸びない）。
/// ・技術で決まる能力（守備・捕球・選球眼・制球・キレ・バント・送球精度・ミート）は相対的に伸びやすい（&gt;1.0）。
/// ・球速(Velocity) は 1.0 固定。「入学時130→3年で150」の伸びは環境倍率が担う（#115）。素質と混ぜない。
/// ・弾道(LaunchTendency) は型属性だが issue #1166 で専用メニュー（FlyBallHitting/GroundBallHitting）から
///   両方向に少し動けるようにした。「そんなには伸びない」監督方針のため0.5に絞る（他の技術系より低い）。
///   1年ほぼ専念（42週・施設/指導力は中立点）した実測: 上げ+8 / 下げ−12（非対称は必要exp曲線を
///   上げ下げ対称に数える仕組み上の自然な結果＝低い方の必要expが小さいぶん下げが速い。DevelopmentModel.ApplyLaunchTendencyExp）。
///   値はたたき台（PRで監督に確認・要なら再校正）。
/// </summary>
public sealed record TrainabilityCoefficients
{
    // 既定は data/coefficients.yaml training.trainability の校正値と一致（issue #402）。
    // 未設定の能力（Velocity/Stamina/Power/ArmStrength/Steal/Baserunning）は1.0固定（弾道は LaunchTendency で別に設定）。
    public double Contact { get; init; } = 1.15;
    public double Power { get; init; } = 1.0;
    public double LaunchTendency { get; init; } = 0.5;
    public double Discipline { get; init; } = 1.20;
    public double Speed { get; init; } = 0.4;
    public double ArmStrength { get; init; } = 1.0;
    public double Fielding { get; init; } = 1.25;
    public double Catching { get; init; } = 1.25;
    public double Velocity { get; init; } = 1.0;
    public double Control { get; init; } = 1.20;
    public double Stamina { get; init; } = 1.0;
    public double PitchRank { get; init; } = 1.20;
    /// <summary>球威(Stuff)の trainability（Issue #274）。キレ(PitchRank 1.20)とは別の値で既定は 1.0（YAML の training.trainability.stuff と一致）。</summary>
    public double Stuff { get; init; } = 1.0;
    public double Bunt { get; init; } = 1.30;
    public double Steal { get; init; } = 1.0;
    public double Baserunning { get; init; } = 1.0;
    public double ThrowAccuracy { get; init; } = 1.25;

    /// <summary>能力に対応する trainability 係数（未定義の能力は1.0）。</summary>
    public double For(AbilityKind k) => k switch
    {
        AbilityKind.Contact => Contact,
        AbilityKind.Power => Power,
        AbilityKind.LaunchTendency => LaunchTendency,
        AbilityKind.Discipline => Discipline,
        AbilityKind.Speed => Speed,
        AbilityKind.ArmStrength => ArmStrength,
        AbilityKind.Fielding => Fielding,
        AbilityKind.Catching => Catching,
        AbilityKind.Velocity => Velocity,
        AbilityKind.Control => Control,
        AbilityKind.Stamina => Stamina,
        AbilityKind.PitchRank => PitchRank,
        AbilityKind.Stuff => Stuff,
        AbilityKind.Bunt => Bunt,
        AbilityKind.Steal => Steal,
        AbilityKind.Baserunning => Baserunning,
        AbilityKind.ThrowAccuracy => ThrowAccuracy,
        _ => 1.0,
    };
}
