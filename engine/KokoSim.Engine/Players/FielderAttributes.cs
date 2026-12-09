using System;

namespace KokoSim.Engine.Players;

/// <summary>
/// 守備・走塁に関わる表示層能力（1〜100）。設計書02 §1.2 の変換式で物理量へ落とす。
/// </summary>
public sealed record FielderAttributes
{
    /// <summary>走力: スプリント速度 6.0 + R×0.025 m/s。守備範囲にも寄与。</summary>
    public int Speed { get; init; } = 50;

    /// <summary>肩（地肩）: 送球速度 90 + A×0.5 km/h。送球の「速さ」のみ（精度は ThrowAccuracy に分離, §1.2）。</summary>
    public int ArmStrength { get; init; } = 50;

    /// <summary>送球精度: 送球の正確さ。低いと悪送球・逸れが発生し中継/カバー連携を誘発（設計書01 §1.2）。</summary>
    public int ThrowAccuracy { get; init; } = 50;

    /// <summary>
    /// 見える守備（実効値）。もたつき（ゴロのハンドルのばらつき）・お手玉（捕球エラーの手さばき）は、これを読む
    /// （<see cref="FieldingFactor"/>）。反応・走路・握り替えは内訳（<see cref="FirstStep"/>・<see cref="Route"/>・<see cref="Transfer"/>）を読む。
    /// </summary>
    public int Fielding { get; init; } = 50;

    private readonly int? _firstStep;
    private readonly int? _route;
    private readonly int? _transfer;

    /// <summary>守備の内訳・一歩目（実効値・issue #2071）。反応の遅れ（<see cref="ReactionDelaySeconds"/>）。未設定＝<see cref="Fielding"/>。</summary>
    public int FirstStep { get => _firstStep ?? Fielding; init => _firstStep = value; }

    /// <summary>守備の内訳・打球判断（実効値・issue #2071）。フライの走路取り・内野の横の守備範囲（<see cref="InfielderFieldingRadiusM"/>）。未設定＝<see cref="Fielding"/>。</summary>
    public int Route { get => _route ?? Fielding; init => _route = value; }

    /// <summary>守備の内訳・握り替え（実効値・issue #2071）。捕ってから投げるまで（<see cref="TransferFactor"/>）。未設定＝<see cref="Fielding"/>。</summary>
    public int Transfer { get => _transfer ?? Fielding; init => _transfer = value; }

    /// <summary>捕球: エラー率。</summary>
    public int Catching { get; init; } = 50;

    public static FielderAttributes LeagueAverage => new();

    /// <summary>スプリント速度[m/s]（設計書02 §1.2）。</summary>
    public double SprintSpeedMps => 6.0 + Speed * 0.025;

    /// <summary>送球速度[m/s]（設計書02 §1.2: 90 + A×0.5 km/h）。</summary>
    public double ThrowSpeedMps => (90.0 + ArmStrength * 0.5) / 3.6;

    /// <summary>打球反応遅延[s]（設計書02 §1.2）。守備の内訳の一歩目（<see cref="FirstStep"/>・issue #2071）で決まる。</summary>
    public double ReactionDelaySeconds => 0.60 - FirstStep * 0.004;

    /// <summary>
    /// 送球散布σ[cm]（設計書02 §1.2: 40 − Ac×0.36, 下限4cm）。
    /// 悪送球・逸れの大きさ。守備解決で中継/カバー連携・進塁を誘発する（2A では値のみ、適用は後続スライス）。
    /// </summary>
    public double ThrowScatterSigmaCm => Math.Max(4.0, 40.0 - ThrowAccuracy * 0.36);

    /// <summary>
    /// 送球トランスファー（捕球→送球の握り替え）倍率（設計書02 §1.2, Issue #36）。各トランスファー固定秒に
    /// 乗じる。守備(Fielding)50で×1.0＝現行固定値と恒等（帯不変, 不変条件#5。捕手 Lead と同方式）。守備が高い
    /// ほど短縮（速い＝倍率<1）、低いほど延長（遅い＝倍率>1）。傾き・下限倍率は YAML 駆動（不変条件#4）。
    /// </summary>
    /// <remarks>守備の内訳の握り替え（<see cref="Transfer"/>・issue #2071）で決まる。</remarks>
    public double TransferFactor(double slopePerPoint, double minFactor)
        => Math.Max(minFactor, 1.0 - (Transfer - 50) * slopePerPoint);

    /// <summary>
    /// 見える守備（<see cref="Fielding"/>）の倍率（<see cref="TransferFactor"/> と同じ形）。もたつき・お手玉のように内訳へ分けない手さばきに使う
    /// （issue #2071）。守備50で×1.0。
    /// </summary>
    public double FieldingFactor(double slopePerPoint, double minFactor)
        => Math.Max(minFactor, 1.0 - (Fielding - 50) * slopePerPoint);

    /// <summary>
    /// 内野手の横の守備範囲[m]（グラブ＋ダイビングで届く半径, issue #1661）。守備(Fielding)50で
    /// <paramref name="baseM"/> と恒等（帯不変, 不変条件#5）。守備が高いほど広がり（<paramref name="slopePerPoint"/>）、
    /// 低いほど狭まる。<paramref name="floorM"/>・<paramref name="capM"/> で頭打ちにする。
    /// 呼び出し側は <c>ToFielder(effect)</c> で実効値へ投影した後のインスタンスで呼ぶこと（不変条件#1）。
    /// </summary>
    /// <remarks>守備の内訳の打球判断（<see cref="Route"/>・issue #2071）で決まる。</remarks>
    public double InfielderFieldingRadiusM(double baseM, double slopePerPoint, double floorM, double capM)
        => Math.Clamp(baseM + (Route - 50) * slopePerPoint, floorM, capM);
}
