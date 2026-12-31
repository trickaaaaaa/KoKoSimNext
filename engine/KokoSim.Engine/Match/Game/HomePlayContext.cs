using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Tactics;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 本塁クロスプレー（バックホーム憤死, 設計書12 §3, F2）を走塁解決に注入する束（1打球ぶん）。
/// これを <see cref="BaserunningModel.ApplyDetailed"/> に渡すと、本塁生還の各判定が確率テーブルから
/// 「送り判定(<see cref="HomeSendDecision"/>)＋時間の勝負(<see cref="HomePlayResolver"/>)」へ切り替わる。
/// null を渡せば従来の確率テーブルにフォールバック（既存テスト・決定論を保存）。
/// </summary>
/// <param name="Field">球場幾何（塁間・本塁位置）。</param>
/// <param name="Situation">この打球の外野処理点・時刻・処理野手の肩。</param>
/// <param name="Tactics">送り判定の采配閾値。</param>
/// <param name="Aggression">三塁コーチの積極性（0=超慎重, 0.5=中立, 1=超積極）。
/// 三層（校風/ティア/采配）写像は残Q10。現状は中立固定で配線する。</param>
/// <param name="InfieldDepth">守備側の内野深さ（設計書12 §4/§5, G1）。前進=本塁で刺す/後退=献上を
/// ゴロ凡打の三塁走者判定へ反映する（深さの相互参照）。</param>
/// <param name="IsFly">この打球がフライか。ゴロ(false)は G1 の守備深さ駆動の本塁レース、フライ(true)は
/// 捕球時刻を起点とする犠飛タッチアップの物理レース（Issue #90, 設計書12 §3.5）へ分岐する。</param>
/// <param name="ThrowArriveSeconds">一塁送球がベースに到達した時刻[s]（内野ゴロのみ・接触基準）。ゴロ凡打の
/// 進塁打（二塁→三塁, Issue #318）の分岐C（守備が一塁を取ってから三塁へ転送する経路 P_relay）の起点。
/// null＝一塁送球が無い経路（転送起点が組めない＝分岐Cは無血進塁へフォールバック）。</param>
/// <param name="BatterToFirstSeconds">打者走者の一塁到達時刻[s]（内野ゴロのみ・接触基準）。守備解決が
/// 出塁/凡打を決めたのと同じ正典値（<see cref="Fielding.FieldingPlay.BatterToFirstSeconds"/>）。併殺の二段目＝
/// 二塁→一塁の転送送球 vs 打者走者の秒勝負（Issue #369）に使う。null＝内野ゴロでない/幾何が組めない経路
/// ＝物理レースは組めず従来の確率テーブル（<see cref="BaserunningCoefficients.DoublePlayProb"/>）へフォールバック。</param>
/// <param name="DoublePlayPivotArmMps">併殺の二塁→一塁転送を投げる野手（二塁カバーに実際に入った
/// 遊撃手/二塁手）の送球速度[m/s]（<c>FielderAttributes.ThrowSpeedMps</c>）。null＝呼び出し側が未対応
/// （単体テスト等）＝ <see cref="BaserunningCoefficients.RelayThrowSpeedMps"/>（カットマン用の共通定数の
/// 流用）へフォールバック。issue double-play-throw-pace-and-second-out-call ⑦（二塁手の地肩が併殺成立率に
/// 無効だった）の是正。</param>
/// <param name="FielderRole">この打球を処理した野手の守備位置（Q31）。併殺の代替ルート（三塁手が自打球→
/// 三塁を自分で踏んでフォース／捕手・投手が自打球→本塁を自分で踏んでフォース）を検討してよいかの
/// ゲートに使う。null＝呼び出し側が未対応（単体テスト等）＝ゲート不成立＝従来どおり常に二塁封殺
/// （帯不変）。</param>
/// <param name="SelfForceSprintSpeedMps">自己フォース（Q31）で <see cref="FielderRole"/> の野手自身が対象塁へ
/// 走り込む脚力[m/s]（<c>FielderAttributes.SprintSpeedMps</c>＝その野手の Speed 由来）。送球（肩）でなく
/// 自分の脚で運ぶ動きなので<see cref="Situation"/>.OutfielderThrowSpeedMps とは別軸。null＝呼び出し側が未対応
/// （単体テスト等）＝<see cref="BaserunningCoefficients.SelfForceFielderSprintSpeedMps"/>（league average）へ
/// フォールバック（issue #1273: 旧実装は送球速度で計算しており、野手が塁へ走る時間がほぼゼロだった）。</param>
/// <param name="UnrecoveredCatchError">この打球が「拾い直せずに失策のまま確定した捕球ミス」か（issue #903）。
/// true のとき <see cref="Situation"/> の時計は拾い直しを終えた時刻（<see cref="Fielding.FieldingPlay.CatchErrorReadyAtSeconds"/>）
/// から始まっており、非フォースの二塁走者は三塁を狙うかを拾い直した野手との時間勝負で決める
/// （<see cref="BaserunningModel.ApplyDetailed"/> の ReachedOnError）。false＝従来どおり（二塁走者は自動で三塁へ）。</param>
/// <param name="FlyRead">フライ（フェアの飛球・ライナー）の読みの材料（issue #1130）。2アウト未満なら、塁上の走者は
/// これを見て打った瞬間に走るか待つかを決める（<see cref="FlyReadModel"/>）。null＝フライでない／単体テスト等
/// ＝読みなし（従来どおり全員が打った瞬間に走る）。</param>
/// <param name="RelayRole">外野からの送球で中継に入る野手（issue #2359）。絵の陣形と同じ表
/// （<see cref="Timeline.FormationTable.CutoffRoleAt"/>）から呼び出し側が引く。中継の送球が逸れたときの失策はこの野手に付く。
/// null＝呼び出し側が未対応（単体テスト等）＝処理野手から近似（左翼の打球は遊撃手・中堅と右翼は二塁手）。</param>
/// <param name="DoublePlayPivotThrowAccuracy">併殺の転送（二塁→一塁）を投げる野手の送球精度（issue #2360）。逸れと悪送球はこの精度で引く。
/// null＝呼び出し側が未対応（単体テスト等）＝リーグ平均50。</param>
/// <param name="DoublePlayPivotTransfer">併殺の転送（二塁→一塁）の握り替えを決める守備の内訳・握り替え（<c>FielderAttributes.Transfer</c>・issue #2616）。
/// 二塁に入って受けて投げる野手の値（打球を処理した野手の値ではない）。null＝呼び出し側が未対応（単体テスト等）＝処理野手の値（従来どおり）。</param>
/// <param name="RunEndsGame">三塁走者が還ると守備側の負けが決まる場面か（issue #2435・規定最終回以降の裏・同点・三塁に走者・2アウト未満）。
/// 内野ゴロは併殺や一塁より先に本塁で勝負する。判定は試合側（<see cref="GameEngine"/>）の1か所だけ。</param>
/// <param name="FielderRunVelocity">処理野手が捕った瞬間に走っていた速度[m/s]（<see cref="Fielding.FieldingPlay.RunVelocityAfterCatch"/>）。
/// 自分でベースを踏む一段目は、このうち塁へ向かう成分の勢いを持って走り出す。既定（0）＝止まって捕った＝従来どおり。</param>
/// <param name="SelfForceRelayWild">自分で塁を踏んだ後の一塁への送球が逸れると、もう決まっている（issue #3568。
/// 打球の処理で引いた送球のエラーを、その送球へ当てる）。</param>
public readonly record struct HomePlayContext(
    FieldGeometry Field,
    HomePlaySituation Situation,
    TacticsCoefficients Tactics,
    double Aggression,
    DefenseDepth InfieldDepth,
    bool IsFly,
    double? ThrowArriveSeconds = null,
    double? BatterToFirstSeconds = null,
    double? DoublePlayPivotArmMps = null,
    FieldPosition? FielderRole = null,
    bool UnrecoveredCatchError = false,
    FlyReadSituation? FlyRead = null,
    double? SelfForceSprintSpeedMps = null,
    FieldPosition? RelayRole = null,
    int? DoublePlayPivotThrowAccuracy = null,
    bool RunEndsGame = false,
    int? DoublePlayPivotTransfer = null,
    Vector3D FielderRunVelocity = default,
    bool SelfForceRelayWild = false);
