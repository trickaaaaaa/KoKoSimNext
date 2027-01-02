using System.Collections.Generic;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Tactics;

/// <summary>攻撃サイン（設計書09 §1）。1打席の作戦指示。既定は強攻。</summary>
public enum OffensiveSign
{
    Swing,          // 強攻
    Take,           // 待て（初球見送り）
    SacrificeBunt,  // 送りバント
    SafetyBunt,     // セーフティバント
    Squeeze,        // スクイズ
    Steal,          // 盗塁
    HitAndRun,      // エンドラン
    // バスターは作らない（2026-11-23 オーナー判断・issue #1473）。
}

/// <summary>
/// 打撃姿勢（2026-07-31・采配カードの拡充）。<see cref="OffensiveSign"/> が「この打席で何をするか」なのに対し、
/// こちらは「どう打ちにいくか」＝解除するまで続く構え。効果は毎球評価する（打席の途中で変えれば次の1球から効く）。
///
/// <para>効果は表示能力→物理層の変換の<b>前段</b>で実効能力へ載せる（エンドラン/バスターと同じ流儀＝
/// パイプライン不変・不変条件#1）。<see cref="WorkCount"/> だけは能力でなく、2ストライクまでの見送りに効く。既定 <see cref="Normal"/> は恒等＝
/// AI駆動のシムは一切変わらない（統計帯不変）。</para>
/// </summary>
public enum BattingApproach
{
    /// <summary>指示なし（従来の挙動と完全一致）。</summary>
    Normal,
    /// <summary>待球策: 2ストライクになるまで振らない（ゾーン内も見送る）。</summary>
    WorkCount,
    /// <summary>転がせ: ゴロ狙い（弾道↓・ミート↑・パワー↓）。</summary>
    GroundBall,
    /// <summary>長打狙い: 上げて飛ばす（パワー↑・弾道↑・ミート↓）。</summary>
    Slug,
    /// <summary>積極的に: 2ストライクになるまで、初球からどんどん振っていく（待球策の反対。issue #3683）。</summary>
    Aggressive,
}

/// <summary>
/// 狙い球（issue #3683・プレイヤーの「直球狙え」「変化球狙え」）。打撃姿勢と重ねて出せる。その打席の間だけ続き、2ストライクになると消える。
/// 効き目は <see cref="Batting.SitOnPitch"/>。采配AIは使わない（2027-01-02 オーナー決定）。
/// </summary>
public enum PitchSit
{
    /// <summary>指示なし（今までどおり）。</summary>
    None,
    /// <summary>直球狙え: ストレートだけを待つ。</summary>
    Fastball,
    /// <summary>変化球狙え: ストレート以外を待つ。</summary>
    Breaking,
}

/// <summary>
/// 走者のスタート種別（設計書12 §4, Q10決定）。OffensiveSignの拡張ではなく独立の軸として走者へ付与する
/// （攻撃サイン×守備状態×打球結果の掛け算に忠実であるため。サインの組み合わせ爆発を避ける）。
/// 効果は「実効スタート時刻の前倒し」と「戻れる/戻れないの reversibility」だけで表現する（二層構造）。
/// </summary>
public enum StartType
{
    /// <summary>通常: 反応後に判断して走る。打球が空中で捕られても余裕を持って塁へ戻れる。</summary>
    Normal,
    /// <summary>コンタクト（ゴロゴー/エンドラン）: 接触と同時に飛び出す＝戻れない前提のコミット。
    /// ゴロなら先の塁を陥れやすいが、打球が空中で捕られると塁へ戻れず併殺の危機（G2, ライナー併殺）。</summary>
    Contact,
    /// <summary>ギャンブル: 投球と同時（最高のスタート）。盗塁の好ジャンプ・単打で二塁から還れる一方、
    /// 守備に読まれると最も無防備（G3: 守備の読み/ピッチアウトと合わせて配線）。</summary>
    Gamble,
}

/// <summary>配球方針（設計書09 §2.2）。自動配球への重み付け。</summary>
public enum PitchPolicy
{
    Auto,           // おまかせ
    FastballHeavy,  // 直球中心
    BreakingHeavy,  // 変化球中心
    ControlFirst,   // コントロール重視（ゾーン内比率↑）
    KeepLow,        // 低め徹底
    InsideAttack,   // 強気の内角
}

/// <summary>守備陣形の深さ（設計書09 §2.1: 前進 / 普通 / 後退）。</summary>
public enum DefenseDepth
{
    In,
    Normal,
    Deep,
}

/// <summary>守備指示一式（設計書09 §2）。方針は常時設定・随時変更。</summary>
public sealed record DefensiveTactics
{
    public DefenseDepth Infield { get; init; } = DefenseDepth.Normal;
    public DefenseDepth Outfield { get; init; } = DefenseDepth.Normal;
    /// <summary>バントシフト（一・三塁手チャージ）。初期守備位置を差し替える＝効果は物理から出る。</summary>
    public bool BuntShift { get; init; }
    public PitchPolicy Policy { get; init; } = PitchPolicy.Auto;
    public PitcherGear Gear { get; init; } = PitcherGear.Normal;
    /// <summary>敬遠（design-14 P1-3）。真なら次打者と勝負するため、この打席は無条件四球（申告制＝投球数0）。</summary>
    public bool IntentionalWalk { get; init; }
    /// <summary>
    /// くさい所（issue #872）。真なら、この打席は甘い球を投げずゾーンの縁（際）を突く＝四球も辞さない勝負。
    /// 敬遠（勝負しない）と方針なし（普通に勝負）の間。<see cref="Policy"/> とは別の軸で重ねて使え、解除するまで続く構え（issue #1473）。
    /// </summary>
    public bool PitchAround { get; init; }

    /// <summary>指示なし（現状の試合挙動と完全一致）。</summary>
    public static DefensiveTactics Default { get; } = new();
}

/// <summary>
/// 采配判断に渡す試合状況のスナップショット。ScoreDiff は攻撃側から見た得失点差（正=リード）。
/// プレイヤーUI・敵AI（設計書11）・委任采配のすべてが同じ型を受け取る。
/// </summary>
public readonly record struct TacticsSituation(
    int Inning,
    int RegulationInnings,
    int Outs,
    int ScoreDiff,
    Player? OnFirst,
    Player? OnSecond,
    Player? OnThird,
    Player Batter,
    Player Pitcher,
    Player Catcher,
    int PressureIndex,
    bool PitcherRattled,
    int OffenseTimeoutsLeft,
    int DefenseTimeoutsLeft,
    bool TieBreak)
{
    /// <summary>
    /// 攻撃側の打順（いまの9人）のパワーの平均（表示能力）。敵AIの外野後退を「その打線の中で抜けた強打者」に絞る
    /// 相対基準に使う（issue #976 追補・<see cref="TacticsCoefficients.OutfieldDeepAboveLineupMean"/>）。0＝未設定（絶対基準だけ）。
    /// </summary>
    public double OffenseLineupMeanPower { get; init; }

    /// <summary>三塁走者が還れば守備側の負けが決まる場面か（issue #2435・規定最終回以降の裏・同点・三塁に走者・2アウト未満）。</summary>
    public bool RunFromThirdEndsGame { get; init; }

    /// <summary>
    /// 守備側のいまの内野の深さ（設計書12 §5.2・issue #1491）。守備の采配（常時方針込み）が打席頭で決まった後の値で、
    /// 攻撃側の判断（<see cref="TacticsCoefficients.SqueezeVsInfieldInFactor"/> 等）が読む。既定 Normal＝読みなし。
    /// </summary>
    public DefenseDepth OpponentInfield { get; init; } = DefenseDepth.Normal;

    // --- 盗塁の見込みを実際の判定と同じ条件で読むための守備側の情報（issue #2169・#2175）。
    //     GameEngine が守備の指示の後に埋める。既定は実際の判定の既定と同じ（一塁手はベースに付く・受け手は平均・読みの倍率1）。

    /// <summary>守備側の一塁手がベースに付いているか（issue #2122。バントシフトのときだけ付かない）。二盗の走者のリードが縮む。</summary>
    public bool OpponentFirstBaseHeld { get; init; } = true;

    /// <summary>二盗の送球を受ける守備側の遊撃手（送球の逸れの受け手）。null＝平均の受け手。</summary>
    public Player? OpponentSecondBaseCover { get; init; }

    /// <summary>三盗の送球を受ける守備側の三塁手。null＝平均の受け手。</summary>
    public Player? OpponentThirdBaseCover { get; init; }

    /// <summary>守備側がピッチアウトで盗塁を読む強さの倍率（<c>TeamState.ReadMultiplier</c>・AI の采配能力）。</summary>
    public double OpponentReadMultiplier { get; init; } = 1.0;
}

/// <summary>
/// 選手交代の判断に渡す状況（設計書09 §6）。ScoreDiff は判断するチーム視点の得失点差（正=リード）。
/// 攻撃側=代打（UpcomingBatter）/代走（塁上走者）、守備側=守備固め（Lineup から選ぶ）。
/// Lineup は現在の打順9人、Reserves は起用できる控え1本（いずれも交代反映済み）。
/// </summary>
public readonly record struct SubstitutionSituation(
    int Inning,
    int RegulationInnings,
    int Outs,
    int ScoreDiff,
    Player? OnFirst,
    Player? OnSecond,
    Player? OnThird,
    Player UpcomingBatter,
    bool UpcomingBatterIsPitcher,
    IReadOnlyList<Player> Lineup,
    IReadOnlyList<Player> Reserves)
{
    /// <summary>対戦投手の利き腕（左右の相性＝プラトーン判断用, 設計書11 §4）。null＝不明でプラトーン無効
    /// （＝既定係数の StandardTacticsBrain は読まない＝恒等）。</summary>
    public Players.Handedness? PitcherThrows { get; init; }

    /// <summary>Lineup と同じ添字で「守備交代の対象にできる枠か」（投手枠・DH枠は false）。null＝全枠可（テスト用の素組み）。</summary>
    public IReadOnlyList<bool>? DefenseSlotSwappable { get; init; }

    /// <summary>
    /// いま打順に入っている DH の選手（DH 制でなければ null）。DH は守備に就かないので、代打・代走で入る控えを
    /// 守備位置（左投げの制約など）で絞らない／投手枠から入った DH にも代走を出せるようにする判断用。
    /// </summary>
    public Player? DhPlayer { get; init; }

    /// <summary>得点圏（二塁 or 三塁に走者）か＝代打の「場面」入力（設計書11 §4）。</summary>
    public bool RunnerInScoringPosition => OnSecond is not null || OnThird is not null;
}

/// <summary>
/// 継投判断に渡す状況（issue #209, 設計書11 §4）。守備側（＝投げている側）視点で組む。
/// <see cref="FatigueTriggered"/>／<see cref="AtWeeklyLimit"/> は試合エンジンが従来と同じ式で
/// 事前計算した「基本トリガー」で、<see cref="StandardTacticsBrain"/> はこれをそのまま尊重して
/// 従来挙動と1ビットも変わらない（恒等）。高度トリガー（崩れ・僅差終盤・動揺）用に生の球数・
/// 得失点差・イニング内失点も併せて渡す（<see cref="AiTacticsBrain"/> のみが参照）。
/// </summary>
public readonly record struct PitchingChangeSituation(
    int Inning,
    int RegulationInnings,
    int Outs,
    int DefenseScoreDiff,        // 守備側視点の得失点差（正=リード）
    int RunsAllowedThisInning,   // 当該半イニングの失点（崩れ検知）
    bool PitcherRattled,         // 連続出塁による動揺（設計書09）
    bool FatigueTriggered,       // PitchingFatigue.ShouldRelieve の結果（目安投球数＋疲労margin。ハードキャップ撤廃, issue #356）
    bool AtWeeklyLimit,          // 週間球数制限に到達
    double FatiguePitches,       // ギア重み込みの実効消費球数
    double StaminaTarget,        // 現投手の目安投球数（StaminaPitches）
    double RelieveMargin,        // 継投しきい値の余白（FatigueCoefficients.RelievePitchMargin）
    bool ReliefAvailable,        // 交代できる控え投手がいるか
    IReadOnlyList<Player> ReliefCandidates,  // 継投人選の候補（控え全員。issue #209 Phase B / #381）
    // --- コンバート継投（issue #255 B-1, 設計書09 §6.2）の判断に使う。既定 null＝従来の呼び出しと同じ ---
    Player? CurrentPitcher = null,               // 現投手（守備へ回す候補。打力を見る）
    IReadOnlyList<Player>? DefenseLineup = null, // 打順スロット順の現ラインナップ（Position つき）
    IReadOnlyList<bool>? SwappableSlots = null,  // 各スロットが守備位置を動かせるか（投手・DHは false）
    bool UsesDh = false,                         // DH制か（コンバート継投は非DHのみ＝「打順に残す」判断）
    bool PitcherChangedThisInning = false,       // この回にもう投手が替わっているか（高度トリガーで連続して替えない・issue #1742）
    bool PitcherIsStarter = true);               // 現投手が先発か（動揺の継投の歯止めは先発だけに掛ける・issue #2370）

/// <summary>
/// 守備位置の入替（コンバート）の判断に渡す状況（issue #255, 設計書09 §2.3 / 設計書11）。守備側視点。
/// イニング頭に1回だけ問い合わせる。入替は<b>交代回数を消費しない</b>ので、控えの有無に関係なく成立しうる。
/// <see cref="Lineup"/> は打順スロット順（<c>Player.Position</c> が現在の守備位置）、
/// <see cref="Swappable"/> は同じ添字で「そのスロットを動かせるか」（投手枠・DH枠は false）。
/// <see cref="StandardTacticsBrain"/> は常に null を返す＝従来挙動と1ビットも変わらない（恒等）。
/// </summary>
public readonly record struct DefenseSwapSituation(
    int Inning,
    int RegulationInnings,
    int ScoreDiff,                   // 守備側視点の得失点差（正=リード）
    IReadOnlyList<Player> Lineup,
    IReadOnlyList<bool> Swappable);

/// <summary>
/// DH解除の判断材料（守備側, イニング頭。設計書09 §6, issue #1492）。<see cref="Lineup"/> は打順スロット順の9人、
/// <see cref="Swappable"/> は同じ添字で「守備位置に就いている野手枠か」（DH枠は false）、<see cref="DhSlot"/> がDHの打順スロット。
/// DHが野手の守備位置へ就くと、その野手が退場して<see cref="Pitcher"/>がその打順スロットで打席に立つ（DHは消滅）。
/// <see cref="StandardTacticsBrain"/> は常に null を返す＝従来挙動と1ビットも変わらない（恒等）。
/// </summary>
public readonly record struct DhReleaseSituation(
    int Inning,
    int RegulationInnings,
    int ScoreDiff,                   // 守備側視点の得失点差（正=リード）
    IReadOnlyList<Player> Lineup,
    IReadOnlyList<bool> Swappable,
    int DhSlot,
    Player Pitcher);

/// <summary>継投が発火した理由（テスト・観測用。挙動には影響しない）。</summary>
public enum PitchingChangeReason
{
    Fatigue,      // 疲労球数（従来トリガー）
    WeeklyLimit,  // 週間球数制限（従来トリガー）
    Blowup,       // 崩れ（イニング内の大量失点）
    CloseLate,    // 僅差終盤（点差×イニング）
    Rattled,      // 動揺（連続出塁）
}

/// <summary>
/// 継投判断の結果（issue #209）。null=続投。<see cref="Reliever"/> が非null なら engine はその投手を指名して
/// 交代する（横断ランキング人選＝Phase B）。null なら engine 既定＝名簿順で最初の投手枠の控えで交代する
/// （<see cref="StandardTacticsBrain"/>／無指示は常に null を返す＝従来挙動と1ビットも変わらない＝帯不変）。
/// </summary>
/// <para>
/// <see cref="ConvertTo"/> が非null なら「コンバート継投」（issue #255 B-1, 設計書09 §6.2）＝現投手をその守備位置へ
/// 回し、<see cref="Reliever"/> を登板させる（押し出された野手が退場＝交代1回消費）。null なら通常の継投。
/// コンバートには人選が要るので <see cref="Reliever"/> と対で返すこと（片方だけなら engine は通常継投に落とす）。
/// </para>
public readonly record struct PitchingChangeDecision(
    PitchingChangeReason Reason,
    Player? Reliever = null,
    Field.FieldPosition? ConvertTo = null);

/// <summary>
/// 配球方針が自動配球（PitchSelection）へ与える重み（設計書09 §2.2）。
/// 全て0/1.0なら恒等＝おまかせ。効果はゾーン内比率・狙い位置という物理入力に出る（二層構造の維持）。
/// </summary>
public readonly record struct PitchDirective(
    double StraightShareDelta,
    double AimXOffsetM,
    double AimYOffsetM,
    double AimSigmaFactor)
{
    public static PitchDirective Identity => new(0.0, 0.0, 0.0, 1.0);

    /// <summary>null＝ゾーン中心を狙う（従来）。値があれば縁を狙う（くさい所, issue #872）。</summary>
    public PitchEdgeAim? Edge { get; init; }

    /// <summary>狙いからの散らばりの倍率（null＝掛けない）。力を抜いてストライクを置きにいく球で 1 より小さくなる（issue #3687）。</summary>
    public double? ScatterFactor { get; init; }
}

/// <summary>
/// 縁を狙う配球（くさい所, issue #872）。縁を重みつきで1本選び、その縁の上をわずかに外へ狙う。
/// 重みは 低め／外角／高め／内角。外角は打者の利きで符号が変わる（<see cref="OutsideSignX"/>：+1＝+X側が外角）。
/// </summary>
public readonly record struct PitchEdgeAim(
    double OvershootM,
    double WeightLow,
    double WeightOutside,
    double WeightHigh,
    double WeightInside,
    double OutsideSignX);
