using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.AtBat;

/// <summary>
/// 打席解決に必要な環境・係数一式。係数群は KokoSim.Config が YAML から生成して注入する（不変条件#1/#4）。
/// </summary>
public sealed record AtBatContext
{
    /// <summary>
    /// 初球に指定の結果を起こす強制発動（issue #1074・#1591・#2327 の撮影用・デバッグ専用）。既定 None＝素通り。
    /// None 以外なら初球を必ず振る。打球が固定されるのは次の4つが扱う種類:
    /// <c>ForcedFoulBall</c>（ファウル5種）／<c>ForcedThroughInfieldBall</c>（内野を抜ける安打・外野手のファンブル・本塁と三塁への悪送球）／
    /// <c>ForcedSlowHandleGrounder</c>（もたつくゴロ・併殺コースのゴロ・拾い直しの悪送球）／<c>ForcedInfieldLineOutBall</c>（内野ライナー）。
    /// それ以外（<c>WildReturnThrow</c>）は振らせるだけ。
    /// </summary>
    public Debugging.ForcedOutcome ForcedFirstPitch { get; init; }
    // 既定値は共有の読み取り専用インスタンス（#2629）。呼び出し側が毎打席ぜんぶ上書きするので、
    // プロパティ初期化子で毎回 new すると捨てるだけの確保が打席ごとに出ていた。record は init 専用＝共有しても書き換わらない。
    private static readonly Aerodynamics DefaultAerodynamics = new();
    private static readonly MoundGeometry DefaultMound = new();
    private static readonly StrikeZone DefaultStrikeZone = new();
    private static readonly FieldGeometry DefaultField = new();
    private static readonly PitchingCoefficients DefaultPitching = new();
    private static readonly BattingCoefficients DefaultBatting = new();
    private static readonly FieldingCoefficients DefaultFielding = new();
    private static readonly BaserunningCoefficients DefaultBaserunning = new();
    private static readonly IReadOnlyList<Fielder> DefaultFielders = new FieldGeometry().StandardAlignment().ToArray();

    public Aerodynamics Aerodynamics { get; init; } = DefaultAerodynamics;
    public MoundGeometry Mound { get; init; } = DefaultMound;
    public StrikeZone StrikeZone { get; init; } = DefaultStrikeZone;
    public FieldGeometry Field { get; init; } = DefaultField;
    public PitchingCoefficients Pitching { get; init; } = DefaultPitching;
    public BattingCoefficients Batting { get; init; } = DefaultBatting;
    public FieldingCoefficients Fielding { get; init; } = DefaultFielding;
    /// <summary>バント（設計書15 Phase D-2b）等、走塁系の解決に使う係数。</summary>
    public BaserunningCoefficients Baserunning { get; init; } = DefaultBaserunning;

    /// <summary>守備配置（既定は league-average の標準配置）。</summary>
    public IReadOnlyList<Fielder> Fielders { get; init; } = DefaultFielders;

    /// <summary>投手ギア「飛ばす/流す」（設計書02 §1.1f）。采配（設計書09）が設定する。既定Normal。</summary>
    public PitcherGear Gear { get; init; } = PitcherGear.Normal;

    /// <summary>配球方針の重み（設計書09 §2.2）。null=おまかせ（従来と完全一致）。</summary>
    public Tactics.PitchDirective? Directive { get; init; }

    /// <summary>「待て」サイン（設計書09 §1）: 初球を必ず見送る。</summary>
    public bool TakeFirstPitch { get; init; }

    /// <summary>
    /// 打撃姿勢「待球策」（<see cref="Tactics.BattingApproach.WorkCount"/>）のスイング頻度倍率。
    /// 既定 1.0 は恒等。<see cref="Batting.BatterDecision"/> の確率にだけ掛かり、乱数の消費順は変えない
    /// （<c>Chance</c> は確率値によらず必ず1回引く）＝1.0 のあいだ結果はビット単位で従来どおり。
    /// </summary>
    public double SwingProbabilityFactor { get; init; } = 1.0;

    /// <summary>
    /// 敬遠（design-14 P1-3・設計書15 Phase D-2a）: 真なら最初の <see cref="AtBat.AtBatSession.ThrowNextPitch"/>
    /// で投球ループ自体をスキップし、投球数0・RNG非消費のまま四球確定する（2026年ベースライン＝常時申告制）。
    /// </summary>
    public bool IntentionalWalk { get; init; }

    /// <summary>守備側の捕手リード（設計書01 §2①）。試合エンジンが捕手から設定。既定50=平均で恒等。</summary>
    public double CatcherLead { get; init; } = 50;

    /// <summary>
    /// 守備側の捕手のフレーミング[logit]（隠し能力・issue #2072・<see cref="Players.HiddenTraitCatalog.CatcherFraming"/>）。
    /// 際どい球の見送りがストライクと判定される対数オッズに足す（<see cref="UmpireCall"/>）。試合エンジンが捕手から設定。
    /// 既定0＝平均の捕手（帯の判定はするが、ずらさない）。
    /// </summary>
    public double CatcherFraming { get; init; }

    /// <summary>守備側の捕手の選手ID（分析の記録で「この球を受けた捕手」を引く・issue #2072）。観測専用＝判定には使わない。null＝無し。</summary>
    public int? CatcherSourceId { get; init; }

    /// <summary>
    /// 投げている投手の投手センス（効き Pitching 通し済み・issue #1472）。配球の選び分けに足す。既定50=平均で恒等。
    /// </summary>
    public int PitcherSense { get; init; } = 50;

    /// <summary>
    /// 打者の「慣れ」（設計書02 §2.3b・issue times-through-order-familiarity）: この打者が<b>この試合で</b>この投手と
    /// 既に対戦した打席数。試合エンジンが <see cref="Game.TeamState.PriorPlateAppearancesAgainst"/> から設定
    /// （継投でその投手に対して0へ戻る）。既定 0＝慣れ無し＝1打席シム・従来と1ビットも変わらない。
    /// </summary>
    public int FamiliarityPa { get; init; }

    /// <summary>
    /// 球種の慣れ（設計書02 §2.3b 案A・issue #836）: この打者×この投手の試合内の球種ごとの見慣れ度蓄積。
    /// 試合エンジンが <see cref="Game.TeamState.PitchFamiliarityTrackerFor"/> から設定（継投で新しいインスタンス＝0から）。
    /// 既定 null＝未配線＝効き0（<see cref="Batting.ContactModel.PitchFamiliarityEffect"/>）。参照型なので
    /// <see cref="AtBat.AtBatSession"/> が毎球 <see cref="Batting.PitchFamiliarityTracker.Advance"/> で更新する。
    /// </summary>
    public Batting.PitchFamiliarityTracker? PitchFamiliarity { get; init; }

    /// <summary>
    /// 対左投手の経験不足（設計書02 §2.3「左のプレミア」・issue #1072、<see cref="Batting.ContactModel.LeftExperienceDeficit"/>
    /// が返す [0,1]）。試合エンジンが対戦投手が左投げのときだけ打者の <see cref="Players.Player.LeftExperiencePa"/> から
    /// 計算して渡す（右投手のときは常に0）。既定0＝恒等＝この値を渡さない既存の呼び出し・統計シムは1ビットも変わらない。
    /// </summary>
    public double LeftExperienceDeficit { get; init; }

    /// <summary>
    /// 横手の見慣れなさ（設計書02 §2.2・issue #1974、常に0か1）。試合エンジンが「対戦投手が横手(Sidearm)×
    /// 打者と同じ側」のときだけ1を渡す（それ以外は常に0＝恒等）。対左経験（上）と違い蓄積値を持たない
    /// 固定の不利（<see cref="Batting.ContactModel"/>・<see cref="Batting.BatterDecision"/>）。
    /// </summary>
    public double SidearmUnfamiliarity { get; init; }

    /// <summary>スキルによる1打席の挙動補正（設計書10）。既定は無効果（スキルなしと同一）。</summary>
    public SkillPlayMods Skills { get; init; } = SkillPlayMods.None;

    /// <summary>タイムライン出力（CHANGELOG 32）。既定オフ＝統計シムはゼロコスト。UI再生時のみオン。</summary>
    public bool CaptureTimeline { get; init; }

    /// <summary>
    /// 1球の構造化トレース（設計書17 §4, F1）。既定オフ＝統計シムはゼロコスト。
    /// オンでも新たな抽選は一切せず、解決済みの値と純関数の値を写すだけ＝乱数消費は不変。
    /// </summary>
    public bool CaptureTrace { get; init; }

    /// <summary>守備陣形ルール表（CHANGELOG 33）。null なら既定表。</summary>
    public Match.Timeline.FormationTable? Formations { get; init; }

    /// <summary>
    /// 対戦投手の投げ手。変化球の横の曲がる向きだけに効く（<see cref="Pitching.PitchSpinModel.ForThrower"/>）。
    /// 変化の向きだけでなく、スイッチ打者の打席側（<c>EffectiveBats</c>）・打者と投手の左右の対応（<c>SameSidePitcher</c>）・
    /// 投手の左右の得意（<c>PitcherPlatoon</c>）にも効くので、左投手を相手にするときは必ず渡す（渡さないと右投手として解く）。既定は右（<see cref="Players.Player.Throws"/> の既定と同じ）。
    /// </summary>
    public Handedness PitcherThrows { get; init; } = Handedness.Right;

    /// <summary>塁上に走者がいるか（陣形ルールのキー）。試合エンジンが打席ごとに設定。</summary>
    public bool RunnersOn { get; init; }
}
