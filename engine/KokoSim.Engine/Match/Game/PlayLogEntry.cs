using System.Collections.Generic;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 1打席のプレー記録（テキスト速報用）。試合結果には影響しない観測データ。
/// </summary>
/// <param name="Inning">イニング（1始まり）。</param>
/// <param name="IsTop">表(先攻の攻撃)なら true、裏(後攻)なら false。</param>
/// <param name="BatterName">打者名。</param>
/// <param name="Result">打席結果。</param>
/// <param name="RunsScored">このプレーで入った得点。</param>
/// <param name="Timeline">プレーのタイムライン（CHANGELOG 32。GameContext.CaptureTimelines オン時のみ非null）。</param>
/// <param name="Pitches">この打席の投球数（中継風カウントの表示に使う。集計はPitchingLine側）。</param>
/// <param name="OutsBefore">決着した球の直前のアウト数（0-2。BSO表示用）。打席途中の盗塁や盗塁死を含む。
/// 決着した球の盗塁死が3アウト目になった四球だけは、その盗塁死を含めず2（<see cref="RunnerOutEndedHalf"/> が真・issue #3290）。</param>
/// <param name="BaseFirstBefore">決着した球の直前に一塁占有か（塁ダイヤ表示用。打席途中の盗塁・盗塁死を含む）。</param>
/// <param name="BaseSecondBefore">決着した球の直前に二塁占有か。</param>
/// <param name="BaseThirdBefore">決着した球の直前に三塁占有か。</param>
/// <param name="BaseFirstAfter">打席解決後に一塁占有か（結果で塁ダイヤを更新）。</param>
/// <param name="BaseSecondAfter">打席解決後に二塁占有か。</param>
/// <param name="BaseThirdAfter">打席解決後に三塁占有か。</param>
/// <param name="BatterOrder">この打者の打順（1-9。0=不明）。ライブ観戦のスタメン列ハイライト用。</param>
/// <param name="BatterSourceId">打者の選手ID（両校とも入る。校をまたいで一意ではないので校IDと組で使う）。通算成績・背番号の join キー。</param>
/// <param name="BatterBats">打者の左右打（マッチアップHUD表示用）。</param>
/// <param name="BatterPosition">打者の守備位置（スタメン列の相手校背番号フォールバック用）。</param>
/// <param name="PitcherSourceId">対戦投手の選手ID（両校とも入る。校をまたいで一意ではないので校IDと組で使う）。</param>
/// <param name="PitcherName">対戦投手名（マッチアップHUD表示用）。</param>
/// <param name="PitcherThrows">対戦投手の左右投（マッチアップHUD表示用）。</param>
/// <param name="PitchLog">この打席の1球ごとの実データ（設計書15 §4）。バント・スクイズを含む全経路で入る
/// （投球0の申告敬遠は空の列）。</param>
/// <param name="BatterConditionValue">打者の調子の真値（連続値・両校とも。相手校の観測誤認は Shell 側で計算, issue #47）。</param>
/// <param name="PitcherConditionValue">対戦投手の調子の真値（連続値・両校とも）。</param>
/// <param name="FieldedBy">打球を処理した野手の守備位置（<see cref="Fielding.FieldingPlay.FielderRole"/> の写し。
/// 三振/四球/死球/本塁打/バント経路は null）。本日成績の略記（右安・二ゴ等）の守備位置部に使う。
/// <b>失策では記録の帰属側</b>（<see cref="Fielding.FieldingPlay.ErrorFielderRole"/>）を優先する＝
/// トンネル（issue #632）は球を回収するのが外野手なので、そのままだと「左失」＝外野失策として
/// 記録にも Balance CLI の守備位置別内訳（#532 の外野失策シェア帯）にも乗ってしまう。</param>
/// <param name="BattedIsFly">空中捕球か（<see cref="Fielding.FieldingPlay.IsFly"/> の写し。Play が無い経路は false）。</param>
/// <param name="BattedClass">打球の4分類（ゴロ/バウンド/ライナー/フライ。<see cref="Fielding.FieldingPlay.Class"/> の写し）。</param>
/// <param name="BattedBearingDeg">打球方向[度]（<see cref="Fielding.FieldingPlay.BearingDeg"/> の写し。本塁打の左/中/右の導出用）。</param>
/// <param name="OutsThisPa">この打席で増えたアウト数（併殺の検出用）。</param>
/// <param name="IsSacFly">犠飛か（issue #68 のフライ捕球＋タッチアップ生還判定の写し）。</param>
/// <param name="IsSacBunt">送りバント/スクイズ成功か（<see cref="BuntResult.SacrificeSuccess"/>。封殺の悪送球で全員が生きたときも真。誰も進まない・2アウトからは偽）。</param>
/// <param name="ErrorKind">失策の種類（<see cref="Fielding.FieldingPlay.ErrorKind"/> の写し。issue #812）。フライ落球は
/// null（ReachedOnError かつ <paramref name="BattedIsFly"/>）。</param>
/// <param name="WildThrowScatterM">悪送球の逸れ幅[m]（<see cref="Fielding.FieldingPlay.WildThrowScatterM"/> の写し。issue #812）。</param>
/// <param name="ThrowRecovered">一塁送球が逸れたが拾い直してアウトにした打席か（issue #815/#812。頻度の観測用）。</param>
/// <param name="FenceCrossHeightM">本塁打の打球がフェンス上を通過した高さ[m]（<see cref="Fielding.FieldingPlay.FenceCrossHeightM"/> の写し。
/// 本塁打以外は null。issue #1014: フェンス際の本塁打の割合を Balance CLI で測る観測用）。</param>
/// <param name="IntentionalWalk">申告敬遠で終えた打席か（プレイヤー指示・AI とも）。表示専用＝投げていない打席の
/// 合成投球列を空にする（敬遠ボールを描かない）ための印。判定・乱数順・digest に影響しない。</param>
/// <remarks>
/// Timeline 以降の追加フィールドはすべて「観測データ」で試合結果に影響しない（判定・乱数順は不変）。
/// うち PitchLog は決定論ゲート GameResultDigest のハッシュ対象（設計書15 §3.2, Phase Bで再ベースライン済み。
/// Trajectory は含めない）。それ以外のフィールドはハッシュ対象外＝足しても SHA 不変。
/// FieldedBy 以降の打球観測フィールド（本日成績の略記列用）もこの規約に沿う＝既に確定した値を写すだけで、
/// ハッシュ対象外・判定/乱数順に一切影響しない。
/// </remarks>
public sealed record PlayLogEntry(
    int Inning, bool IsTop, string BatterName, PlateAppearanceResult Result, int RunsScored,
    PlayTimeline? Timeline = null,
    int Pitches = 0,
    int OutsBefore = 0,
    bool BaseFirstBefore = false, bool BaseSecondBefore = false, bool BaseThirdBefore = false,
    bool BaseFirstAfter = false, bool BaseSecondAfter = false, bool BaseThirdAfter = false,
    int BatterOrder = 0,
    int? BatterSourceId = null, Handedness BatterBats = Handedness.Right, FieldPosition BatterPosition = FieldPosition.Pitcher,
    int? PitcherSourceId = null, string? PitcherName = null, Handedness PitcherThrows = Handedness.Right,
    int BatterNumber = 0, int PitcherNumber = 0,
    IReadOnlyList<PitchRecord>? PitchLog = null,
    double BatterConditionValue = 0.0, double PitcherConditionValue = 0.0,
    FieldPosition? FieldedBy = null,
    bool BattedIsFly = false,
    BattedBallClass? BattedClass = null,
    double? BattedBearingDeg = null,
    int OutsThisPa = 0,
    bool IsSacFly = false,
    bool IsSacBunt = false,
    Fielding.FieldingErrorKind? ErrorKind = null,
    double? WildThrowScatterM = null,
    bool ThrowRecovered = false,
    double? FenceCrossHeightM = null,
    bool IntentionalWalk = false)
{
    // 分析用の写し（設計書24 §9・issue #1908）。既に確定した値だけ＝判定・乱数順・digest・再生の版に影響しない。
    // 打球の値は FieldingPlay が無い打席（三振・四死球・バント・スクイズ）では null。

    /// <summary>対戦投手の投法（3D の腕の振りの切り替え用・issue #1974）。写すだけ＝判定・乱数順・digest不変。</summary>
    public Players.ThrowingStyle PitcherStyle { get; init; }

    /// <summary>打者の足の上げ方（3D の表示専用）。写すだけ＝判定・乱数順・digest不変。</summary>
    public Players.BatterLegLift BatterLegLift { get; init; }

    /// <summary>打球の着地点（X=+一塁側, Z=センター方向）[m]。</summary>
    public double? LandingX { get; init; }
    public double? LandingZ { get; init; }
    /// <summary>打球の飛距離[m]。</summary>
    public double? RangeM { get; init; }
    /// <summary>滞空時間[s]。</summary>
    public double? HangTimeSeconds { get; init; }
    /// <summary>ファウルフライのアウトか。</summary>
    public bool FoulFly { get; init; }
    /// <summary>お見合いした2人（捕るはずだった野手と、もう1人）。null＝お見合いではない。</summary>
    public FieldPosition? MixupBy { get; init; }
    public FieldPosition? MixupWith { get; init; }
    /// <summary>インフィールドフライの宣告（issue #3531）。宣告していなければ <see cref="InfieldFlyCall.None"/>。</summary>
    public InfieldFlyCall InfieldFly { get; init; }
    /// <summary>送球か受け手のエラーで出塁した打席で、その送球が向かった塁（1〜4・issue #3568）。それ以外は null。</summary>
    public int? ErrorThrowBase { get; init; }
    /// <summary><see cref="FieldedBy"/> の守備位置に就いていた選手のID（失策では失策が付く側）。</summary>
    public int? FieldedBySourceId { get; init; }

    /// <summary>平均的な野手での余裕[s]と担当の守備位置・その位置の選手ID（<see cref="Fielding.FieldingPlay.AverageMarginSeconds"/> の写し・issue #2071）。</summary>
    public double? AverageMarginSeconds { get; init; }
    public FieldPosition? AverageResponsible { get; init; }
    public int? AverageResponsibleSourceId { get; init; }

    /// <summary>決着した球の直前の攻撃側／守備側の得点（この打席の得点 <see cref="RunsScored"/> を除いた値）。
    /// <see cref="OutsBefore"/>・塁の Before と同じ時点＝決着球と同時の暴投・重盗で先に入った点は含む。</summary>
    public int OffenseRunsBefore { get; init; }
    public int DefenseRunsBefore { get; init; }

    /// <summary>
    /// 四球で決着した球の盗塁死（一塁が空いた三盗死・issue #3064）が3アウト目になり、この打席の記録を最後に半回が終わったか。
    /// 走者のアウトは打席のアウト（<see cref="OutsThisPa"/>）に数えないので、「打席の後は3アウト」をこの印で伝える（issue #3290）。
    /// </summary>
    public bool RunnerOutEndedHalf { get; init; }

    /// <summary>この打席の打点。合計は <see cref="BattingLine.Rbi"/> と一致する。</summary>
    public int Rbi { get; init; }

    /// <summary>打席の途中の投手・打者の交代（プレイヤーの采配だけで起きる。ふつうは空）。</summary>
    public IReadOnlyList<MidPlateAppearanceChange> Changes { get; init; } = System.Array.Empty<MidPlateAppearanceChange>();

    /// <summary>
    /// この打席の走塁中に起きた悪送球の失策（issue #2327）。打者の記録（<see cref="Result"/>）とは別に、送球者に1つずつ付く。
    /// 合計は <see cref="ErrorKind"/> 由来の失策と合わせてボックススコアの失策と一致する。ふつうは空。
    /// </summary>
    public IReadOnlyList<ThrowErrorRecord> ThrowErrors { get; init; } = System.Array.Empty<ThrowErrorRecord>();
}

/// <summary>走塁中の悪送球の失策1つ（issue #2327）: 送球者の守備位置と選手ID。</summary>
public readonly record struct ThrowErrorRecord(FieldPosition Role, int? SourceId);
