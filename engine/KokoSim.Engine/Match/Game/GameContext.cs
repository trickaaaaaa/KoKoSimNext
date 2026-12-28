using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;

namespace KokoSim.Engine.Match.Game;

/// <summary>試合の全係数・ルール一式（YAML駆動）。打席解決はこの共有係数＋守備陣で AtBatContext を都度作る。</summary>
public sealed record GameContext
{
    public Aerodynamics Aerodynamics { get; init; } = new();
    public MoundGeometry Mound { get; init; } = new();
    public StrikeZone StrikeZone { get; init; } = new();
    public FieldGeometry Field { get; init; } = new();
    public PitchingCoefficients Pitching { get; init; } = new();
    public BattingCoefficients Batting { get; init; } = new();
    public FieldingCoefficients Fielding { get; init; } = new();
    public BaserunningCoefficients Baserunning { get; init; } = new();
    public FatigueCoefficients Fatigue { get; init; } = new();
    public PitchRecoveryCoefficients PitchRecovery { get; init; } = new();

    /// <summary>
    /// 試合ごとの天候（気温）モデル（Issue #120, design-05 大会単位の味付け）。null または無効の間は
    /// 気温生成も派生も行わず従来挙動。有効時は <see cref="WeatherModel.ApplyForMatch"/> が試合開始時に一度だけ
    /// 専用Forkストリームで気温を引き、空気密度・投手消耗を派生させる（本体の乱数順・帯は不変）。
    /// </summary>
    public WeatherCoefficients? Weather { get; init; }

    /// <summary>
    /// その試合に実際に効いた天気（状態＋気温、Issue #803）。<see cref="WeatherModel.ApplyForMatch"/> が
    /// 専用Forkストリームで1回だけ抽選した結果をここへ写す（以降の再取得はこのコピーを読むだけ＝再抽選しない）。
    /// Weather が null／無効、またはまだ試合開始前（<see cref="WeatherModel.ApplyForMatch"/> 未適用）なら null。
    /// ホーム画面・試合中の電光掲示板はここか、同じFork鎖を試合前に覗く
    /// <see cref="KokoSim.Engine.Nation.Tournaments.ITournamentRunner.PeekNextMatchWeather"/> から読む＝UIで抽選し直さない。
    /// </summary>
    public WeatherSample? ResolvedWeather { get; init; }

    /// <summary>
    /// 試合ごとの風（issue #1614）の係数。<see cref="WindModel.ApplyForMatch"/> は <see cref="Weather"/> が
    /// 有効（かつ屋外）のときだけこの係数で風を引く＝天候と風は1つの「その日の天気」の有効フラグに相乗りする
    /// （<see cref="WindCoefficients"/> のドキュメント参照）。風だけ単独で切るには <c>Enabled=false</c> を渡す。
    /// </summary>
    public WindCoefficients Wind { get; init; } = new();

    /// <summary>
    /// その試合に実際に効いた風（issue #1614）。<see cref="WindModel.ApplyForMatch"/> が専用Forkストリームで
    /// 1回だけ抽選した結果をここへ写す（以降の再取得はこのコピーを読むだけ＝再抽選しない）。
    /// <see cref="Weather"/> が null／無効、<see cref="Wind"/> が無効、屋内、またはまだ試合開始前
    /// （<see cref="WindModel.ApplyForMatch"/> 未適用）なら null（＝表示側は風欄を隠す）。
    /// </summary>
    public WindSample? ResolvedWind { get; init; }

    /// <summary>
    /// その試合の球場名（issue #803・電光掲示板の球場表示）。甲子園・地方大会の汎用ティア球場は
    /// Shell 側（<see cref="Match.Field.Stadium"/>）の実体名をここへ写す。地区大会・神宮大会のように
    /// 球場割当が未配線の大会は null（＝推測で埋めない。表示側は球場欄を隠す）。
    /// </summary>
    public string? StadiumName { get; init; }

    /// <summary>
    /// その試合の球場ID（<c>data/stadiums.yaml</c> の id。issue #905）。<b>観測専用</b>＝判定にも乱数にも使わない
    /// （判定は <see cref="Field"/> の寸法だけが決める）。3D 表示がどの球場の形を描くかを選ぶために Unity へ渡す。
    /// 球場割当が未配線の試合は null。
    /// </summary>
    public string? StadiumId { get; init; }

    public Players.FormCoefficients Form { get; init; } = new();
    public Players.SkillCoefficients Skills { get; init; } = new();
    public PressureCoefficients Pressure { get; init; } = new();

    /// <summary>チームの勢い（issue #863）の係数。<see cref="Team.MomentumLevel"/> が0のチームには恒等＝帯不変。</summary>
    public MomentumCoefficients Momentum { get; init; } = new();

    /// <summary>
    /// 試合中の受傷係数（設計書03 §3.5）。判定は Fork した専用ストリームで引くため、怪我が起きない試合は
    /// 値を変えても動かない。起きた試合は、能力の低下と強制交代で結果が変わる（issue #3305）。
    /// </summary>
    public MatchInjuryCoefficients MatchInjury { get; init; } = new();

    /// <summary>足つりの係数（設計書03 §3.5・issue #3305）。天候（気温）のない試合では起きない。</summary>
    public MatchCrampCoefficients Cramp { get; init; } = new();

    /// <summary>傷病カタログ（data/injuries.yaml）。空にすると試合中の受傷は一切起きない。</summary>
    public Players.InjuryCatalog InjuryCatalog { get; init; } = Players.InjuryCatalog.Default;

    /// <summary>大会段階のプレッシャー加点（練習試合0 / 予選+1 / 甲子園+2 / 決勝+3, 設計書02 §3.1）。</summary>
    public int PressureStageBonus { get; init; }
    /// <summary>負けたら引退（3年夏）のプレッシャー加点フラグ。</summary>
    public bool RetirementOnLine { get; init; }

    /// <summary>采配まわりの係数（設計書09, YAML駆動）。判断閾値と効果量の両方。</summary>
    public Tactics.TacticsCoefficients Tactics { get; init; } = new();

    /// <summary>性格の係数（設計書01 §1.1）。伝令の効き目に「素直さ」を使う（issue #714）。</summary>
    public Players.PersonalityCoefficients Personalities { get; init; } = new();
    /// <summary>バッテリーの相性（設計書23 §2・issue #933）。K=0 の組には恒等。</summary>
    public BatteryChemistryCoefficients Chemistry { get; init; } = new();
    /// <summary>チームの結束（設計書23 §3・issue #934）。U=50 のチームには恒等。</summary>
    public CohesionCoefficients Cohesion { get; init; } = new();

    /// <summary>在フィールド野手の緊急登板時の backfill 経路判定係数（issue #209 Phase C path②）。</summary>
    public ReliefBackfillCoefficients ReliefBackfill { get; init; } = new();

    // --- 試合ルール ---
    public int RegulationInnings { get; init; } = 9;
    public int MaxInnings { get; init; } = 15;         // 延長上限（無限ループ防止）
    public bool MercyRuleEnabled { get; init; } = false;
    /// <summary>コールドゲームの成立条件（<see cref="MercyRuleEnabled"/> が真のときだけ効く）。</summary>
    public MercyRuleCoefficients MercyRule { get; init; } = new();

    /// <summary>
    /// タイブレーク（設計書09 §7, 現代ルールトグル・年代連動は設計書05 §1.3）。
    /// 有効時、開始イニング以降は無死一・二塁＋継続打順で始まる。既定オフ＝従来挙動。
    /// </summary>
    public bool TieBreakEnabled { get; init; }
    public int TieBreakStartInning { get; init; } = 10;

    /// <summary>
    /// 1投手の球数上限（設計書05 §1.3, 現代ルール）。既定 int.MaxValue＝上限なし＝従来挙動。
    /// ModernRules.EffectiveWeeklyPitchLimit(year) を流し込む。週の持ち越し球数（GameEngine.Play の
    /// priorWeekPitches）＋当試合の球数がこの値に達した投手は、打者を打ち終えた時点で継投へ回す。
    /// 単一試合は上限に達しない（~150球）ため、実質は大会週をまたぐ持ち越しで効く。
    /// </summary>
    public int WeeklyPitchLimit { get; init; } = int.MaxValue;

    /// <summary>
    /// タイムライン出力（CHANGELOG 32）。既定オフ＝統計シムはゼロコスト・帯不変。
    /// UI再生（詳細/高速モードのリプレイ）時のみオンにする。
    /// </summary>
    public bool CaptureTimelines { get; init; }

    /// <summary>
    /// 1球ぶんの観測（設計書15 Phase D-1 のUI採用）。投げ終えた球と、その時点の局面・対戦を
    /// <see cref="GameProgress.LastPitch"/> へ書き出す。<b>打席が確定する前に</b>1球ずつ絵にするための供給口で、
    /// <see cref="Timeline.Playback.MatchProgression.AdvancePitch"/> と対で使う。
    ///
    /// <para>既定オフ＝統計シム・裏試合はゼロコスト。書き出しは既に解決済みの値の写しだけで、
    /// 乱数を1回も追加消費しない＝結果・digest・統計帯は不変（<see cref="CaptureTimelines"/> と同型のゲート）。</para>
    /// </summary>
    public bool CapturePitches { get; init; }

    /// <summary>
    /// 自校の投手交代をプレイヤーの采配権にするか（issue: 試合中に投手が勝手に交代される・2026-08-25）。
    /// 既定オフ＝裏試合・統計シム・既存テストは全部これ＝<see cref="GameEngine.MaybeChangePitcher"/> の
    /// 挙動もその帯も従来どおり変わらない。真のときだけ、<see cref="TeamState.Tactics"/> が null の自校に対して、
    /// 週間球数制限（<see cref="TeamState.CurrentPitcherAtWeeklyLimit"/>）到達時の自動交代を止め、
    /// <see cref="Timeline.Playback.MatchProgression.PendingForcedPitcherChange"/> でプレイヤーの人選待ちにする。
    /// 疲労トリガー（目安に過ぎない）は真偽どちらでも自動交代・通知の対象から外す。
    /// </summary>
    public bool PlayerControlsPitcherChanges { get; init; }

    /// <summary>守備陣形ルール表（CHANGELOG 33, data/defensive-formations.yaml から注入。null=既定表）。</summary>
    public Match.Timeline.FormationTable? Formations { get; init; }

    // ===== デバッグ観測（設計書17 §4.2, F1）。CaptureTimelines と同型のゲート。 =====
    // 既定 false＝統計シム・裏試合はゼロコスト。観測は乱数を1回も追加消費しないので帯も digest も不変。

    /// <summary>1球単位の構造化トレース（<see cref="Debugging.PitchTrace"/>）を出すか。既定オフ。</summary>
    public bool CaptureTrace { get; init; }

    /// <summary>観測の出口。engine は渡すだけで IO は持たない（不変条件#3）。null なら観測しない。</summary>
    public Debugging.IDebugTraceSink? TraceSink { get; init; }

    /// <summary>注入シナリオid（設計書17 §3.4）。非nullの試合は digest・統計集計の対象外。通常はnull。</summary>
    public string? ScenarioId { get; init; }

    /// <summary>トレースヘッダへ載せる母種（設計書17 §4.3 の <c>seed</c>）。観測専用＝試合の解決は読まない。null=載せない。</summary>
    public ulong? TraceSeed { get; init; }

    /// <summary>
    /// 自校の試合の展開を読み直しごとに変える「ロードの塩」（issue #1855）。0＝混ぜない＝従来と1ビットも変わらない。
    /// 非0のとき <see cref="GameEngine.NewProgress"/> が、天候・風を引いた<b>後</b>に試合の乱数を <c>Fork(塩)</c> へ差し替える
    /// ＝試合前の画面に出ている天候・風・球場・先発は塩で変わらず、1球ごとの解決だけが変わる。
    /// 引くのは Shell（<c>GameSeed</c>）で、engine は値として受けるだけ（不変条件#2・#3）。注目試合の再生データにも残す。
    /// </summary>
    public ulong MatchSalt { get; init; }

    /// <summary>トレースヘッダへ載せる係数の識別子（設計書17 §4.3 の <c>coeff</c>。<see cref="Debugging.CoefficientFingerprint.Of"/>）。観測専用。</summary>
    public string? TraceCoefficientsId { get; init; }

    /// <summary>観測が実際に走るか（フラグとシンクの両方が揃ったときだけ）。</summary>
    public bool TracingEnabled => CaptureTrace && TraceSink is not null;

    /// <summary>
    /// 表示→物理の効き（設計書21）を打撃/守備/走塁の3ブロックへ同じ値で配った写し。正典は1つ（YAML <c>ability_effect:</c>）で
    /// 3ブロックが食い違うと「走者は寝ているのに野手は寝ていない」世界になるので、差し替えは必ずここを通す
    /// （テストで恒等 <see cref="Players.AbilityEffectCoefficients.Identity"/> に戻すときも同じ）。
    /// </summary>
    public GameContext WithAbilityEffect(Players.AbilityEffectCoefficients e) => this with
    {
        Batting = Batting with { AbilityEffect = e },
        Fielding = Fielding with { AbilityEffect = e },
        Baserunning = Baserunning with { AbilityEffect = e },
    };

    /// <summary>指定守備陣で打席解決用コンテキストを作る。gear/directive/take は采配（設計書09）、skills はスキル（設計書10）が設定する。</summary>
    public AtBatContext ToAtBatContext(IReadOnlyList<Fielder> fielders, bool runnersOn = false,
        PitcherGear gear = PitcherGear.Normal, Tactics.PitchDirective? directive = null,
        bool takeFirstPitch = false, SkillPlayMods? skills = null, double catcherLead = 50,
        bool intentionalWalk = false, double swingProbabilityFactor = 1.0, int familiarityPa = 0,
        Batting.PitchFamiliarityTracker? pitchFamiliarity = null,
        Players.Handedness pitcherThrows = Players.Handedness.Right,
        double leftExperienceDeficit = 0.0, int pitcherSense = 50, double sidearmUnfamiliarity = 0.0,
        double catcherFraming = 0.0, int? catcherSourceId = null) => new()
    {
        PitcherThrows = pitcherThrows,
        FamiliarityPa = familiarityPa,
        PitchFamiliarity = pitchFamiliarity,
        LeftExperienceDeficit = leftExperienceDeficit,
        SidearmUnfamiliarity = sidearmUnfamiliarity,
        Aerodynamics = Aerodynamics,
        Mound = Mound,
        StrikeZone = StrikeZone,
        Field = Field,
        Pitching = Pitching,
        Batting = Batting,
        Fielding = Fielding,
        Fielders = fielders,
        Gear = gear,
        Directive = directive,
        TakeFirstPitch = takeFirstPitch,
        SwingProbabilityFactor = swingProbabilityFactor,
        CatcherLead = catcherLead,
        CatcherFraming = catcherFraming,
        CatcherSourceId = catcherSourceId,
        PitcherSense = pitcherSense,
        Skills = skills ?? SkillPlayMods.None,
        CaptureTimeline = CaptureTimelines,
        CaptureTrace = TracingEnabled,
        Formations = Formations,
        RunnersOn = runnersOn,
        IntentionalWalk = intentionalWalk,
        Baserunning = Baserunning,
    };
}
