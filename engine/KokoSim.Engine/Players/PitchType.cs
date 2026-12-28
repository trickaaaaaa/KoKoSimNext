using System;
using System.Collections.Generic;
using System.Linq;

namespace KokoSim.Engine.Players;

/// <summary>
/// 全11球種（設計書02 §2.1）。物理層では球速比・回転数・回転軸で定義する。<b>新しい球種は末尾に足す</b>
/// （並びの番号を変えない。セーブは名前で読むが、番号で並べる表もある。issue #3256）。
/// </summary>
public enum PitchType
{
    Fastball,   // ストレート
    TwoSeam,    // ツーシーム
    Cutter,     // カットボール
    Slider,     // スライダー
    Curve,      // カーブ
    Fork,       // フォーク
    Changeup,   // チェンジアップ
    Shuuto,     // シュート
    Sinker,     // シンカー
    SlowCurve,  // スローカーブ（issue #3256: 混ぜると強く、続けると弱い）
    Sweeper,    // スイーパー（issue #3256: スライダーより大きく横へ曲がる）
}

/// <summary>
/// 変化球の2グループ（issue #2051・2026-12-09 オーナー決定）。縦＝縦に落ちる球（カーブ・フォーク・チェンジアップ・シンカー・スローカーブ）／
/// 横＝横に曲がる球（ツーシーム・カット・スライダー・シュート・スイーパー）。ストレートはどちらにも入れない。打者の苦手（隠し能力）と
/// 分析の切り口 G20 が同じ区分を読む。
/// </summary>
public enum PitchGroup { None, Vertical, Horizontal }

/// <summary>
/// 保有球種1つ（設計書02 §2.2）。ランクの内部は2軸（表示はランク1本に集約）:
/// ストレート: 球威(Power)→rpm→ホップ量 が有効軸。キレ(Sharpness)は将来拡張のために残す（未使用）。
/// 変化球: キレ(Sharpness)→rpm→変化量 が有効軸。球威(Power)は将来拡張のために残す（未使用）。
/// Issue #274 で2軸の役割分担を確定（design-02 §2.2 参照）。
/// </summary>
public sealed record PitchSlot
{
    public required PitchType Type { get; init; }

    /// <summary>球威（1〜100）。ストレートの有効軸（rpm → ホップ量）。変化球では未使用（フィールド保持のみ）。</summary>
    public required int Power { get; init; }

    /// <summary>キレ（1〜100）。変化球の有効軸（rpm → 変化量）。ストレートでは未使用（フィールド保持のみ）。</summary>
    public required int Sharpness { get; init; }

    /// <summary>
    /// 表示ランク（有効軸の値）。ストレートは球威(Power)、変化球はキレ(Sharpness)。
    /// Issue #274: 平均ではなく「その球種の質を担う軸そのもの」を使う。
    /// </summary>
    public int Rank => IsSpinByPower(Type) ? Power : Sharpness;

    /// <summary>rpm に使う軸が Power か（true=球威=ストレート系、false=キレ=変化球）。</summary>
    public static bool IsSpinByPower(PitchType type) => type == PitchType.Fastball;

    /// <summary>
    /// 変化球か（ストレート以外の10球種・ツーシームを含む）。分析の切り口 G16（対変化球）と、変化球だけに効く解決式の項
    /// （腕の振り・issue #2062）が同じ定義を読む＝指標と効きの対象がずれない。
    /// </summary>
    public static bool IsBreaking(PitchType type) => type != PitchType.Fastball;

    /// <summary>
    /// 変化球の一覧（<see cref="IsBreaking"/> の全球種・enum の宣言順）。自校の習得（ProspectGenerator）・成長イベント・
    /// 相手校の持ち球（StrengthTeamFactory・issue #3382）が同じ一覧を読む＝球種を足せば全員に出る（#3256）。
    /// 並び順は抽選の結果を決めるので、enum の宣言順（旧来の手書き配列と同じ並び）を保つ。
    /// </summary>
    public static readonly IReadOnlyList<PitchType> BreakingTypes =
        Enum.GetValues(typeof(PitchType)).Cast<PitchType>().Where(IsBreaking).ToArray();

    /// <summary>球種の変化球グループ（<see cref="PitchGroup"/>）。ストレートは <see cref="PitchGroup.None"/>。</summary>
    public static PitchGroup GroupOf(PitchType type) => type switch
    {
        PitchType.Curve or PitchType.Fork or PitchType.Changeup or PitchType.Sinker or PitchType.SlowCurve => PitchGroup.Vertical,
        PitchType.TwoSeam or PitchType.Cutter or PitchType.Slider or PitchType.Shuuto or PitchType.Sweeper => PitchGroup.Horizontal,
        _ => PitchGroup.None,
    };

    /// <summary>指定ランクのストレート（全投手必修・野手の既定レパートリー）。</summary>
    public static PitchSlot FastballOf(int rank) => new()
    {
        Type = PitchType.Fastball,
        Power = Math.Clamp(rank, 1, 100),
        Sharpness = Math.Clamp(rank, 1, 100),
    };
}
