using System;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Season;

/// <summary>
/// 習得済み変化球（設計書02 §2.2）。ランクは PitchRank レベルからのオフセットで持ち、
/// 育成で PitchRank が伸びれば全球種が底上げされる（投影時に絶対値へ変換）。
/// 球種ごとのキレ＝共有の PitchRank＋<see cref="SharpnessOffset"/>（生成・新球種・磨く）＋<see cref="FocusGain"/>（鍛えた分）。
/// </summary>
public sealed record LearnedPitch(PitchType Type, int PowerOffset, int SharpnessOffset)
{
    /// <summary>
    /// 「鍛える球種」（<see cref="DevelopingPlayer.BreakingBallFocus"/>・設計書03 §3.1・issue #2067）でこの球種を鍛えて
    /// 上がったキレの段数。生成・新球種・磨くのオフセット（<see cref="SharpnessOffset"/>）とは別に持ち、表示の球種ランク
    /// （<see cref="DevelopingPlayer.PitchRankShown"/>＝土台＋鍛えた分の平均）に使う。未指定なら0のまま＝今と同じ。
    /// </summary>
    public int FocusGain { get; init; }

    /// <summary><see cref="FocusGain"/> の次の段までの経験値の蓄積（<see cref="DevelopmentModel.ApplyLearnedPitchExp"/>）。</summary>
    public double FocusExp { get; init; }

    /// <summary>共有の PitchRank からのキレの差の合計（<see cref="SharpnessOffset"/>＋<see cref="FocusGain"/>）。</summary>
    public int TotalSharpnessOffset => SharpnessOffset + FocusGain;
}

/// <summary>
/// 育成中の選手（可変）。表示層能力の現在値・経験値・才能上限（隠し）・成長タイプを持つ。
/// 試合出場時は Players.Player へ投影する（Phase 2 資産の再利用）。
/// </summary>
public sealed class DevelopingPlayer
{
    private static readonly int Count = AbilityKinds.All.Length;
    private static readonly int PositionCount = Enum.GetValues(typeof(FieldPosition)).Length;

    private readonly int[] _level = new int[Count];
    private readonly double[] _exp = new double[Count];
    private readonly int[] _cap = new int[Count];
    // 能力ごとの伸びやすさ（得意分野・issue #2066・設計書02 §5.1b）。既定1.0＝個体差なし（旧セーブ相当）。
    // 分野の伸びしろ（PitchingGrowth 等）の<b>上に</b>さらに乗算する。見える・練習で伸びる能力だけに非1.0を振る。
    private readonly double[] _abilityGrowthAptitude = Enumerable.Repeat(1.0, Count).ToArray();
    // 守備位置適性（設計書01 §1.1）: 全9ポジション個別。練習・実戦で上昇。既定は中庸50。
    private readonly int[] _aptitude = Enumerable.Repeat(50, PositionCount).ToArray();
    private readonly double[] _aptitudeExp = new double[PositionCount];
    private readonly int[] _aptitudeCap = Enumerable.Repeat(99, PositionCount).ToArray();

    /// <summary>
    /// ロスター内で一意・安定な選手ID（成績集計の帰属キー）。ロスター構築時に一度だけ連番付与し以後不変
    /// （乱数なし・決定論、不変条件#2）。投影時に Player.SourceId → ボックススコア SourceId へ伝播し、
    /// 通算/今大会成績へ紐づく。既定0＝未割当（相手校の生成選手など集計対象外）。
    /// </summary>
    public int Id { get; set; }

    public string Name { get; set; } = "部員";   // 入部予定の自動の子は、スカウト入部との下の名前の重複で引き直す（issue #3001）
    public int Grade { get; set; } = 1;             // 学年 1〜3

    // 投手役はここには無い（#366b）。選手は「自分は投手だ」という状態を持たない＝必要な場所が
    // 能力から導出する（PitcherRoleResolver.LeansPitcher・issue #1792）。投手は配置であって属性ではない。

    /// <summary>
    /// 投手寄り判定の遊び（ヒステリシス）が参照する「前回の判定」（issue #1792・セーブ v54）。
    /// これ自体は選手の属性ではなく、<see cref="Season.PitcherRoleResolver.LeansPitcher(DevelopingPlayer, RosterCoefficients)"/>
    /// が判定するたびに書き直すキャッシュ。null＝まだ一度も判定していない（新規生成直後・旧セーブ）＝
    /// 次の判定は遊び無しの素の比較で決め、以後はその結果をここへ書き戻していく。
    /// </summary>
    public bool? PitcherRoleLastLeansPitcher { get; set; }

    /// <summary>
    /// 球質タイプ（試合層の <see cref="PitcherAttributes.Archetype"/> からの逆投影・issue #1302）。投手総合が型の上乗せを
    /// 差し引くための材料。生成時（<see cref="ProspectGenerator"/>）に自校の選手へも残す（issue #2535）。
    /// <see cref="Nation.ScoutedTeamProfile"/> も集計用に載せる。null＝型なし（旧セーブ）＝差し引かない。
    /// <b>型は明確な野手にも付く</b>（全員に抽選し、当てる量だけを wRole で薄める）＝「型がある＝投手」と読まないこと。
    /// 投手かどうかは <see cref="PitcherRoleResolver"/> に聞く。
    /// </summary>
    public PitcherArchetype? Archetype { get; set; }

    /// <summary>
    /// 型の上乗せを当てた割合＝生成時の投手らしさ wRole（0〜1・issue #2535）。上乗せは wRole で薄めて当てているので、
    /// 差し引くときも同じ割合で戻す。<see cref="Archetype"/> が null のときは使わない。既定は 1（全量）。
    /// </summary>
    public double ArchetypeWeight { get; set; } = 1.0;

    /// <summary>
    /// 校風の型による能力配分の上乗せ（試合層の <see cref="Players.Player.StyleOffset"/> からの逆投影・issue #1691）。
    /// 主にデバッグ・テストでの検証用（<see cref="Nation.TeamStrengthProfile"/> は差し引かない）。
    /// <see cref="Nation.ScoutedTeamProfile"/> が集計用に一時的に載せる。セーブには載せない（自校の選手は生成時に型を持たない）。
    /// </summary>
    public Players.SchoolStyleOffset StyleOffset { get; init; } = Players.SchoolStyleOffset.None;

    /// <summary>
    /// 投打の利き（設計書01 §1.1c）。既定は右。生成時は投手らしさ・能力が出てから判定するので set 可
    /// （issue #1475・<see cref="HandednessModel"/>）。生成後に書き換えるのは生成器だけ。
    /// </summary>
    public Handedness Throws { get; set; } = Handedness.Right;
    public Handedness Bats { get; set; } = Handedness.Right;

    /// <summary>
    /// 投法（設計書02 §2.2・issue #1974）。入部時に専用Forkで決まり固定（在学中は変わらない。<see cref="ProspectGenerator"/>）。
    /// 球質タイプ（<see cref="Archetype"/>）と違い試合層の物理（回転軸・見慣れなさ）へ恒久的に効くため、
    /// 自校の選手もここで持ち続け、試合投影時（<see cref="RosterTeamBuilder.ToPlayer"/>）にそのまま写す。
    /// 既定 Overhand＝旧セーブ相当（上手投げのまま）。
    /// </summary>
    public ThrowingStyle ThrowingStyle { get; set; } = ThrowingStyle.Overhand;

    /// <summary>
    /// 足の上げ方（表示専用・<see cref="Players.BatterLegLifts"/>）。入部時に決まり固定で、試合投影時（<see cref="RosterTeamBuilder.ToPlayer"/>）にそのまま写す。
    /// </summary>
    public Players.BatterLegLift LegLift { get; set; }

    /// <summary>
    /// 投げ方の癖（issue #1975）。投法（<see cref="ThrowingStyle"/>）と同じく入部時に決まり固定で、試合投影時
    /// （<see cref="RosterTeamBuilder.ToPlayer"/>）に <see cref="Players.PitcherAttributes"/> の同名の値へそのまま写す。
    /// 意味・符号は <see cref="Players.PitcherAttributes.SpinTiltQuirkDeg"/> ほか。既定0＝投法の中心どおり。入部時に決まり（ProspectGenerator）、セーブにも載る。
    /// </summary>
    public double SpinTiltQuirkDeg { get; set; }

    /// <inheritdoc cref="Players.PitcherAttributes.ReleaseHeightOffsetM"/>
    public double ReleaseHeightOffsetM { get; set; }

    /// <inheritdoc cref="Players.PitcherAttributes.ReleaseSideOffsetM"/>
    public double ReleaseSideOffsetM { get; set; }

    /// <inheritdoc cref="Players.PitcherAttributes.ExtensionOffsetM"/>
    public double ExtensionOffsetM { get; set; }

    /// <summary>
    /// 隠し能力（親 issue #2043・<see cref="Players.HiddenTraitCatalog"/>）。入部時に決まり、試合投影時
    /// （<see cref="RosterTeamBuilder.ToPlayer"/>）に <see cref="Players.Player.Hidden"/> と投手能力の写しへそのまま渡す。
    /// </summary>
    public Players.HiddenTraits Hidden { get; set; } = Players.HiddenTraits.Empty;

    /// <summary>
    /// 練習で伸びる隠し能力（<see cref="Players.HiddenTraitGrowth"/>・issue #2058）の、次の段までに貯めた exp（能力の Id → exp）。
    /// 値の入れ物は隠し能力と同じ型を借りる（持っていない Id は0）。セーブはキー付き（版数を上げない）。
    /// </summary>
    public Players.HiddenTraits HiddenExp { get; set; } = Players.HiddenTraits.Empty;

    /// <summary>
    /// 対左投手の経験（加重打席数。設計書02 §2.3「左のプレミア」・issue #1072）。入学時は個人差あり
    /// （<see cref="Season.ProspectGenerator.Intake"/> が中学での経験を独立Forkで抽選）。公式戦/練習試合で
    /// 左投手と対戦した打席ぶん、重み付き（公式戦1.0／練習試合0.5）で増える（<see cref="LeftExperienceGrowthModel"/>）。
    /// 試合投影時に <see cref="Players.Player.LeftExperiencePa"/> へそのまま写す。既定0＝未生成（旧セーブ相当）。
    /// </summary>
    public double LeftExperiencePa { get; set; }

    /// <summary>
    /// 習得済み変化球（ストレートは必修のため含めない, 設計書02 §2.2）。
    /// 投手1〜3球種／野手0〜1。習得イベントで後から増える。
    /// </summary>
    public List<LearnedPitch> LearnedPitches { get; } = new();

    /// <summary>
    /// 鍛える球種（変化球練習＝<see cref="TrainingMenu.BreakingBall"/> の主効果が狙う球種。設計書03 §3.1・issue #2067）。
    /// null＝未指定（既定・旧セーブ相当）＝全球種に均等（今の動きと不変、オーナー決定 2026-12-05）。
    /// <see cref="LearnedPitches"/> に無い球種（未習得・ストレート）を指していても安全に無視され、
    /// 未指定と同じ動きへ落ちる（<see cref="DevelopmentModel"/>）。設定は練習画面のモーダルからできる。計画のコピー（`CopyPlanFrom`）は鍛える球種を写さない。
    /// </summary>
    public PitchType? BreakingBallFocus { get; set; }

    /// <summary>
    /// 表示の球種ランク（キレ）＝共有の <see cref="AbilityKind.PitchRank"/>（土台）＋球種ごとの鍛えた分（<see cref="LearnedPitch.FocusGain"/>）の
    /// 平均（習得済みの変化球の数で割り、端数は切り捨て）。能力表・投手総合・大会展望・ドラフトの注目度はこれを読む
    /// （設計書03 §3.1・issue #2067・2026-12-06 オーナー決定）。土台を下回らず、土台が才能上限より下なら才能上限を超えない。
    /// 鍛える球種を一度も使っていなければ鍛えた分は0＝<see cref="Level"/>(PitchRank) と1ビット一致。
    /// </summary>
    public int PitchRankShown
    {
        get
        {
            var baseLevel = Level(AbilityKind.PitchRank);
            if (LearnedPitches.Count == 0) return baseLevel;
            var gain = 0;
            foreach (var lp in LearnedPitches) gain += lp.FocusGain;
            if (gain <= 0) return baseLevel;
            return Math.Max(baseLevel, Math.Min(Cap(AbilityKind.PitchRank), baseLevel + gain / LearnedPitches.Count));
        }
    }

    /// <summary>
    /// 画面・評価に出す能力値。球種ランク（キレ）だけ <see cref="PitchRankShown"/>（土台＋鍛えた分の平均）で、ほかは <see cref="Level"/>。
    /// 育成（必要exp・才能上限の判定）は土台の <see cref="Level"/> を使う。
    /// </summary>
    public int ShownLevel(AbilityKind k) => k == AbilityKind.PitchRank ? PitchRankShown : Level(k);

    /// <summary>
    /// 基本タイプ（設計書02 §5.2・issue #866）。生成でまず引く1つのタイプ。スカウトが開示するのもこれ
    /// （スカウト画面は分野を出さない・2026-11-10 監督決定）。走力・精神力・捕手リード・走塁系
    /// （Speed/Bunt/Steal/Baserunning・Mental・Lead）など3分野に属さない能力は常にこれで伸びる時期が決まる。
    /// </summary>
    public GrowthType GrowthType { get; init; } = GrowthType.Standard;

    /// <summary>投球分野の成長タイプ（null=基本タイプ(<see cref="GrowthType"/>)に従う＝旧セーブ相当）。</summary>
    public GrowthType? PitchingGrowthType { get; init; }
    /// <summary>打撃分野の成長タイプ（スイング・選球眼・弾道。null=基本タイプに従う）。</summary>
    public GrowthType? BattingGrowthType { get; init; }
    /// <summary>守備分野の成長タイプ（null=基本タイプに従う）。</summary>
    public GrowthType? DefenseGrowthType { get; init; }

    /// <summary>
    /// 能力 <paramref name="k"/> が属する分野の成長タイプ（設計書02 §5.2・issue #866）。
    /// 分野別の型（上記3つ）が未設定（null＝旧セーブ）なら基本タイプへ落ちる＝旧セーブは全分野
    /// 「基本タイプ1つ」として読める（挙動不変）。走力・走塁系（分野外）は常に基本タイプ。
    /// </summary>
    public GrowthType GrowthTypeFor(AbilityKind k) => GrowthTypeOf(AbilityKinds.DomainOf(k));

    private GrowthType GrowthTypeOf(GrowthDomain d) => d switch
    {
        GrowthDomain.Pitching => PitchingGrowthType ?? GrowthType,
        GrowthDomain.Batting => BattingGrowthType ?? GrowthType,
        GrowthDomain.Defense => DefenseGrowthType ?? GrowthType,
        _ => GrowthType, // 走塁（Speed/Bunt/Steal/Baserunning）: 分野に属さない
    };

    /// <summary>気づき（InsightModel）の分野名文字列から成長タイプを引く（"pitching"/"batting"/"defense"、他は基本タイプ）。</summary>
    public GrowthType GrowthTypeForField(string field) => field switch
    {
        "pitching" => GrowthTypeOf(GrowthDomain.Pitching),
        "batting" => GrowthTypeOf(GrowthDomain.Batting),
        "defense" => GrowthTypeOf(GrowthDomain.Defense),
        _ => GrowthType,
    };

    // ===== 隠しパラメータの見立て（issue #3455）。選手画面の「隠しパラメータ（推定）」に出す =====

    /// <summary>
    /// 才能上限が分かっているか（スカウトの下見で判明した子）。値は持たない＝分かっている選手には<b>今の</b>上限を見せる
    /// （大覚醒や素質の見出しで後から上がる。<see cref="HiddenParameters.Potential"/>）。
    /// </summary>
    public bool PotentialKnown { get; set; }

    /// <summary>故障耐性が分かっているか（スカウトの下見で判明した子）。</summary>
    public bool InjuryResistanceKnown { get; set; }

    /// <summary>
    /// 気づきで見立てた才能上限のランク（読み違えもあり得る。null＝まだ分からない・issue #3465）。見立てなので、後から上限が
    /// 上がっても直さない（次の気づきで上書き）。<see cref="PotentialKnown"/> の選手には付かない。
    /// </summary>
    public Nation.Tier? PotentialReading { get; set; }

    /// <summary>気づきで見立てた故障耐性の段（読み違えもあり得る。null＝まだ分からない・issue #3465）。</summary>
    public InjuryResistanceLevel? InjuryResistanceReading { get; set; }

    /// <summary>基本の成長タイプ（<see cref="GrowthType"/>）が分かっているか（スカウトの下見で判明した子）。</summary>
    public bool GrowthTypeKnown { get; set; }

    /// <summary>
    /// 性格が入部前に分かっているか（スカウトの下見で判明した子）。このとき <see cref="PersonalityReading"/> は4軸とも本当の側で、
    /// 後から来る読み違えの気づきで変わらない（<see cref="InsightModel"/>）。
    /// </summary>
    public bool PersonalityKnown { get; set; }

    /// <summary>気づきで見立てた投球分野の成長タイプ（読み違えもあり得る。null＝まだ分からない）。</summary>
    public GrowthType? PitchingGrowthReading { get; set; }
    /// <summary>気づきで見立てた打撃分野の成長タイプ。</summary>
    public GrowthType? BattingGrowthReading { get; set; }
    /// <summary>気づきで見立てた守備分野の成長タイプ。</summary>
    public GrowthType? DefenseGrowthReading { get; set; }

    /// <summary>気づき（<see cref="InsightModel"/>）の分野名（"pitching"/"batting"/"defense"）から、成長タイプの見立てを引く。</summary>
    public GrowthType? GrowthTypeReading(string field) => field switch
    {
        "pitching" => PitchingGrowthReading,
        "batting" => BattingGrowthReading,
        "defense" => DefenseGrowthReading,
        _ => null,
    };

    /// <summary>成長タイプの見立てを、分野ごとに記録する（新しい見立てで上書き）。</summary>
    public void SetGrowthTypeReading(string field, GrowthType shown)
    {
        switch (field)
        {
            case "pitching": PitchingGrowthReading = shown; break;
            case "batting": BattingGrowthReading = shown; break;
            case "defense": DefenseGrowthReading = shown; break;
            default: throw new ArgumentOutOfRangeException(nameof(field), field, "成長タイプの分野ではない");
        }
    }

    /// <summary>性格の軸の値（①統率は <see cref="Leadership"/>）。</summary>
    public int PersonalityAxisValue(Players.PersonalityAxis axis) => axis switch
    {
        Players.PersonalityAxis.Leadership => Leadership,
        Players.PersonalityAxis.Receptiveness => Receptiveness,
        Players.PersonalityAxis.Diligence => Diligence,
        _ => Selflessness,
    };

    /// <summary>
    /// 逸材（隠しフラグ, Issue #114 / OPEN-QUESTIONS Q20）。素質固定能力（足）の才能上限圧縮・
    /// trainability 減衰を免除される稀な外れ値＝「規格外の俊足」等。生成時に低確率でロールする
    /// （既定 false・出現率は data 駆動の RosterCoefficients.ProdigyProb）。
    /// </summary>
    public bool IsProdigy { get; init; }

    /// <summary>
    /// 怪物（隠しフラグ・issue #1468・Q20）。自校は新入生にたまに混じるか、スカウトで口説いた中学生。
    /// AI校から転任で引き継いだ選手は AI 側の値を写す。None＝怪物でない（旧セーブ相当）。
    /// </summary>
    public PhenomType Phenom { get; set; } = PhenomType.None;

    /// <summary>精神力（設計書02 §3）。実戦出場でのみ成長する系（練習では伸びない, MatchGrowthModel）。</summary>
    public int Mental { get; set; } = AbilityScale.AverageDisplay;
    /// <summary>精神力の実戦経験値（設計書02 §5.3a, Q8）。必要expは能力値と同じ曲線。</summary>
    public double MentalExp { get; set; }
    /// <summary>精神力の隠し上限（Q8。生成時に才能ギャップ＋Late上振れで決まる）。</summary>
    public int MentalCap { get; set; } = 99;

    /// <summary>
    /// 捕手リード（配球の質, 設計書01 §2①）。天性（野球脳＝Mental相関）で素地が決まり、
    /// 捕手として実戦出場すると伸びる系（練習では伸びない, MatchGrowthModel）。捕手のみ意味を持つ。
    /// </summary>
    public int Lead { get; set; } = AbilityScale.AverageDisplay;
    /// <summary>捕手リードの実戦経験値（設計書02 §5.3a, Q8）。</summary>
    public double LeadExp { get; set; }
    /// <summary>捕手リードの隠し上限（Q8。野球脳と相関＋Late上振れ＝「名捕手の天井」）。</summary>
    public int LeadCap { get; set; } = 99;

    /// <summary>
    /// 投手センス（隠し能力・設計書01 §1.3・issue #1472）。生成時に球速の土台とは別に独立に引いた値を持つ
    /// （<see cref="ProspectGenerator"/>・issue #1523）。効きは3つ: 配球の質・盗塁の読み（試合へ投影）／投手系能力の伸びやすさ
    /// （<see cref="DevelopmentModel"/>・打撃の才能とは独立）。練習では伸びない。表示Lv（物差し −Δ）で持つ。
    /// 選手画面の能力表には出さず、見極め（<see cref="InsightModel"/>）で推定が <see cref="PitcherSenseReading"/> に残る。
    /// </summary>
    public int PitcherSense { get; set; } = AbilityScale.AverageDisplay;

    /// <summary>
    /// 見極めで分かった投手センスの見立て（ランク表記のための表示Lv。読み違えもあり得る）。null＝まだ分からない。
    /// </summary>
    public int? PitcherSenseReading { get; set; }

    /// <summary>
    /// 投手の素質の見出しの段（issue #1523・<see cref="PitcherTalentModel"/>）。<see cref="PitcherTalentStage.Discovered"/>（見出された）に
    /// なると投手系の伸びの倍率が上がる（<see cref="TrainingCoefficients.PitcherAwakenedGrowthFactor"/>）。選手詳細には常時は出さない。
    /// </summary>
    public PitcherTalentStage PitcherTalent { get; set; }

    /// <summary>
    /// スカウトのとき交わした入部の条件（設計書04 §2.4。無ければ None）。本人について回り、
    /// 公式戦で破ると信頼度と名声が下がる。
    /// </summary>
    public ScoutPromiseKind Promise { get; set; }

    /// <summary><see cref="Promise"/> の状態（生きている／守り切った／破った）。</summary>
    public ScoutPromiseStatus PromiseStatus { get; set; }

    /// <summary>
    /// 最後に公式戦で登板した日の通し番号（<see cref="ScoutPromiseJudge.PitchDayStamp"/>。0＝まだ無い）。
    /// 「連投させない」の約束の判定に使う。
    /// </summary>
    public int LastOfficialPitchStamp { get; set; }

    /// <summary>統率傾向（性格の一部, CHANGELOG 22b）。主将選定の軸（設計書09 §8）。</summary>
    public int Leadership { get; init; } = 50;

    /// <summary>性格②素直さ（設計書23 §1.1。1〜99・50が中立）。個別指導・伝令の落ち着きの効き。</summary>
    public int Receptiveness { get; init; } = 50;

    /// <summary>性格③勤勉さ（設計書23 §1.1）。自主成長（<see cref="Players.PersonalityCoefficients.SelfGrowthFactor"/>）。</summary>
    public int Diligence { get; init; } = 50;

    /// <summary>性格④試合での姿勢（設計書23 §1.1。高い＝献身／低い＝目立ちたがり）。犠打・チャンス・伝令役の得意場面。</summary>
    public int Selflessness { get; init; } = 50;

    /// <summary>
    /// 自主成長の隠れた個人差（隠しパラメータ・画面に出さない。OPEN-QUESTIONS Q47）。勤勉さの効きに足す平均0の値で、
    /// 同じ性格タイプの中の自主成長のばらつきを旧 PersonalityFactor 相当（σ≈0.06）に保つ。既定0＝勤勉さの効きだけ。
    /// </summary>
    public double SelfGrowthJitter { get; init; }

    /// <summary>
    /// 性格タイプ（設計書23 §1.3）。4軸（①は <see cref="Leadership"/>）から導出するラベルで、別には保存しない。
    /// ②③④がすべて50（既定）なら Normal＝無補正。
    /// </summary>
    public Players.Personality Personality
        => Players.Personalities.Classify(Leadership, Receptiveness, Diligence, Selflessness);

    /// <summary>
    /// 見極めで開示された性格の軸（設計書23 §1.5・Q37）。軸ごとに「高い側と見えた／低い側と見えた／未開示」を持つ
    /// （誤認もあり得る＝本当の値とずれていてよい）。4軸そろうとタイプ名が判明する（<see cref="Players.PersonalityReading.KnownType"/>）。
    /// </summary>
    public Players.PersonalityReading PersonalityReading { get; set; }

    /// <summary>
    /// 主将か（設計書09 §8）。ロスター上で1名のみ true。年度替わりで3年生が抜けたら選び直す（CaptainSelector）。
    /// 試合編成時に Team.Captain へ投影され、在場×統率力でプレッシャー負補正を緩和する。
    /// </summary>
    public bool IsCaptain { get; set; }

    /// <summary>
    /// 引退済みか（設計書03 §2・issue #954: 自校の夏の敗退直後に3年生が引退する。統計シムと安全網の固定フックは第18週）。引退してもロスターからは除去せず
    /// このフラグを立てて残す（＝記録は残るが、練習・試合・選手一覧の対象から外れる）。
    /// 除去は年度替わり（4月）の卒業でまとめて行う。フラグ操作は <see cref="RosterLifecycle"/> に集約する。
    /// </summary>
    public bool IsRetired { get; set; }

    /// <summary>
    /// 背番号（設計書06 §3.3b: 1〜20＝ベンチ入り、0＝ベンチ外）。監督がメンバー設定画面で割り当てる。
    /// ロスター内で1〜20は一意（重複させない）。割当・検証は <see cref="UniformNumberAssigner"/> に集約する。
    /// 選抜（RosterTeamBuilder）とは独立に持つ純データで、乱数を含まない（不変条件#2）。
    /// </summary>
    public int UniformNumber { get; set; }

    /// <summary>
    /// 成長推移（設計書06 §3.2・issue #1027）。毎月の頭の全能力レベル。記録は <see cref="AbilityHistory"/> だけが行い、
    /// 自校の部員にしか付かない（AI校の選手は空のまま）。観測だけで乱数・能力には触れない。
    /// </summary>
    public List<AbilitySample> History { get; } = new();

    /// <summary>
    /// 見えない能力（選球眼・弾道・球威）の伸びを前に言葉にしたときの値と通算週（issue #2068・<see cref="HiddenGrowthWordModel"/>）。
    /// 次の言葉は、ここからの伸びで決まる。無い能力は最初の判定で今の値を置く（そのときは言葉にしない）。
    /// 自校の部員にしか付かない（AI校の選手は空のまま）。
    /// </summary>
    public Dictionary<AbilityKind, HiddenWordMark> HiddenWordMarks { get; } = new();

    /// <summary>特殊能力（設計書10）。生成時保有＋後天取得。set 可（習得・気づきイベント）。</summary>
    public Players.SkillSet Skills { get; set; } = Players.SkillSet.Empty;

    // 伸びしろ（隠し・分野別成長効率倍率, 設計書01 §1.1 / 02 §5.1）。現在値と独立。既定1.0で中立。
    // set 可: 伸び悩みイベント（設計書03 §5.5）が恒久的に下げることがある。
    public double PitchingGrowth { get; set; } = 1.0;
    public double BattingGrowth { get; set; } = 1.0;
    public double DefenseGrowth { get; set; } = 1.0;

    /// <summary>練習計画（設計書03 §3.1）。null = お任せ（全員バランス型の <see cref="TrainingPlan.Default"/>）。UIから設定・コピー。</summary>
    public TrainingPlan? Plan { get; set; }

    /// <summary>
    /// 練習を委任しているか（issue #2583・オーナー決定 2026-12-23＝セーブに残す）。委任の間はバランス型で練習し、
    /// 画面からは配分を変えられない。切り替えは <see cref="DelegatePlan"/>／<see cref="TakeBackPlan"/>。
    /// </summary>
    public bool PlanDelegated { get; set; }

    /// <summary>委任する前の配分（null＝お任せだった）。委任を外したら、ここへ戻す。委任していない間は null。</summary>
    public TrainingPlan? PlanBeforeDelegation { get; set; }

    /// <summary>練習を委任する。今の配分を控えてバランス型にする。もう委任していれば何もしない（控えを上書きしない）。</summary>
    public void DelegatePlan()
    {
        if (PlanDelegated) return;
        PlanBeforeDelegation = Plan;
        Plan = new TrainingPlan { Preset = TrainingPreset.Balanced };   // ゲームの判定で選ばない（issue #680）
        PlanDelegated = true;
    }

    /// <summary>委任を外し、委任する前の配分へ戻す。委任していなければ何もしない。</summary>
    public void TakeBackPlan()
    {
        if (!PlanDelegated) return;
        Plan = PlanBeforeDelegation;
        PlanBeforeDelegation = null;
        PlanDelegated = false;
    }

    /// <summary>個別指導3枠に指名中か（設計書06 §3.3・Issue #126）。true の週は主効果expへ分野別指導力
    /// 由来の追加倍率が乗る（DevelopmentModel.TrainWeek/TrainWeekPlan）。既定false=従来一致。</summary>
    public bool IndividualCoaching { get; set; }

    /// <summary>調子の内部連続値（-1〜+1, 設計書02 §3.3）。週次更新。表示・投影は FormModel.Quantize で5段階化。</summary>
    public double ConditionValue { get; set; }

    /// <summary>
    /// 直近の週の波（<see cref="Players.FormModel.NextWeeklyCondition"/>）を足す<b>前</b>の調子（issue #1855）。
    /// セーブを読み直すたびに今週の波だけを引き直すための材料。null＝記録なし（古いセーブ・波の前に加入した選手）＝引き直さない。
    /// </summary>
    public double? ConditionBeforeWave { get; set; }

    /// <summary>直近の週の波を足した<b>直後</b>の調子（issue #1855）。以降の上下（試合の結果・イベント）は <see cref="ConditionValue"/> との差で測る。</summary>
    public double ConditionAfterWave { get; set; }

    // --- 怪我（設計書03 §3.5: 段階制・常に可視） ---
    public InjurySeverity Injury { get; set; } = InjurySeverity.None;
    public InjurySite InjurySite { get; set; }
    /// <summary>傷病の種類（表示名は data/injuries.yaml。None=種類なしの旧データ）。</summary>
    public InjuryType InjuryType { get; set; } = InjuryType.None;
    public int InjuryWeeksRemaining { get; set; }
    /// <summary>怪我耐性（隠し, 1〜100。高いほど発生しにくい）。</summary>
    public double InjuryResistance { get; init; } = 50.0;

    // --- 成長イベント状態（設計書03 §5.5） ---
    /// <summary>スランプ残り週（>0 の間は一時的な能力ダウン。立て直せる）。</summary>
    public int SlumpWeeks { get; set; }
    /// <summary>イップス（送球/制球の不調, 恒久寄り。克服イベントで解消）。</summary>
    public bool HasYips { get; set; }
    /// <summary>発症時に下げた能力（克服で同じ能力を戻す。null＝発症の記録なし＝旧セーブ）。</summary>
    public AbilityKind? YipsAbility { get; set; }
    /// <summary>発症時に実際に下がった量（下限1で5未満のこともある）。克服ではこの量だけ戻す。</summary>
    public int YipsDrop { get; set; }

    public int Level(AbilityKind k) => _level[(int)k];
    public int Cap(AbilityKind k) => _cap[(int)k];
    public double Exp(AbilityKind k) => _exp[(int)k];

    public void SetLevel(AbilityKind k, int value) => _level[(int)k] = value;
    public void SetCap(AbilityKind k, int value) => _cap[(int)k] = value;

    /// <summary>
    /// 才能上限を上げる。スタミナは上限なし（#356）＝99で切らず 上限＋量、ほかは min(99, 上限＋量)。
    /// 今の上限を下回らない（上げるイベントで下がらない）。戻り値＝実際に上がった量。
    /// </summary>
    public int RaiseCap(AbilityKind k, int amount)
    {
        var before = _cap[(int)k];
        var after = before + amount;
        if (k != AbilityKind.Stamina) after = System.Math.Min(99, after);
        if (after <= before) return 0;
        _cap[(int)k] = after;
        return after - before;
    }
    public void AddExp(AbilityKind k, double value) => _exp[(int)k] += value;
    public void ConsumeExp(AbilityKind k, double value) => _exp[(int)k] -= value;
    public void IncrementLevel(AbilityKind k) => _level[(int)k]++;
    /// <summary>弾道(LaunchTendency)専用の下げ向き成長（issue #1166）が使う。他の能力は呼ばない。</summary>
    public void DecrementLevel(AbilityKind k) => _level[(int)k]--;

    public int Aptitude(FieldPosition pos) => _aptitude[(int)pos];
    public void SetAptitude(FieldPosition pos, int value) => _aptitude[(int)pos] = value;

    // 守備位置適性の育成（練習でポジション別に上昇, 設計書03 §3.1）。レベル制と同じ必要exp曲線を使う。
    public double AptitudeExp(FieldPosition pos) => _aptitudeExp[(int)pos];
    public int AptitudeCap(FieldPosition pos) => _aptitudeCap[(int)pos];
    public void SetAptitudeCap(FieldPosition pos, int value) => _aptitudeCap[(int)pos] = value;
    public void AddAptitudeExp(FieldPosition pos, double value) => _aptitudeExp[(int)pos] += value;
    public void ConsumeAptitudeExp(FieldPosition pos, double value) => _aptitudeExp[(int)pos] -= value;
    public void IncrementAptitude(FieldPosition pos) => _aptitude[(int)pos]++;

    /// <summary>能力が属する分野の伸びしろ倍率（設計書02 §5.1: 経験値式に乗算）。</summary>
    public double GrowthMultiplier(AbilityKind k) => GrowthOf(AbilityKinds.DomainOf(k));

    /// <summary>分野の伸びしろ倍率。走塁は打撃分野の伸びしろに紐づく（2Bで細分化可）。</summary>
    public double GrowthOf(GrowthDomain d) => d switch
    {
        GrowthDomain.Pitching => PitchingGrowth,
        GrowthDomain.Defense => DefenseGrowth,
        _ => BattingGrowth,
    };

    /// <summary>
    /// 能力ごとの伸びやすさ倍率（得意分野・issue #2066・設計書02 §5.1b）。分野の伸びしろ（<see cref="GrowthMultiplier"/>）の
    /// 上にさらに乗算する個体差で、既定1.0＝無印（旧セーブ相当）。生成時（<see cref="ProspectGenerator"/>）に
    /// 見える・練習で伸びる能力だけへ振る＝隠し能力・弾道は常に1.0のまま。
    /// </summary>
    public double AbilityGrowthAptitude(AbilityKind k) => _abilityGrowthAptitude[(int)k];

    /// <summary>生成器のみが呼ぶ想定（<see cref="AbilityGrowthAptitude"/> 参照）。</summary>
    public void SetAbilityGrowthAptitude(AbilityKind k, double value) => _abilityGrowthAptitude[(int)k] = value;

    // 育成曲線の観測＝強さに使う「優劣が意味を持つ中核能力」。
    // 選球眼は選球練習（PlateDiscipline）で伸びるが、型属性として平均には入れない扱いのまま（OPEN-QUESTIONS Q4）。
    // 弾道は issue #1166 で専用メニューから少し動けるようになったが、ゴロ型〜フライ型のタイプ軸で
    // 優劣軸ではない（design-01 §1.2）ため、伸びるかどうかに関わらずそもそも「強さ」の平均には含めない。
    private static readonly AbilityKind[] BatterCore =
    {
        AbilityKind.Contact, AbilityKind.Power, AbilityKind.Speed,
        AbilityKind.ArmStrength, AbilityKind.Fielding, AbilityKind.Catching,
    };

    /// <summary>
    /// 中核能力の平均レベル。育成曲線の観測に使う。どの能力群を中核とみなすかは
    /// 能力からの導出で決める（#366b: 選手が役割を覚えていない・#1792）。
    /// </summary>
    public double AverageLevel() => AverageLevel(0);

    /// <summary>
    /// 中核能力の平均レベル（各能力に <paramref name="delta"/> を足してから平均）。チーム総合は今の物差し
    /// （表示Lv＋Δ・issue #1080）で測るので Δ を渡す。並べ替えだけの用途は 0 のままで同じ並び。
    /// </summary>
    public double AverageLevel(int delta)
    {
        // CurrentRole（再評価・上書きをしない読み取り専用, issue #1792）: ここは「今の役割を読むだけ」の側
        // （PitcherRoleResolver.CurrentRole のコメント参照）。LeansPitcher を呼ぶと、既にチーム編成等が
        // 決めた役割を能力の遊びの帯で勝手に上書きし、同じチームを集計するだけの TeamStrengthProfile と食い違う。
        var kinds = PitcherRoleResolver.CurrentRole(this) ? AbilityKinds.Pitching : BatterCore;
        var sum = 0.0;
        foreach (var k in kinds) sum += _level[(int)k] + delta;
        return sum / kinds.Length;
    }

    /// <summary>
    /// 可変状態の完全複製（Issue #223）。非破壊ドライラン（練習プレビュー等）用に、レベル/経験値/
    /// 才能上限・守備適性＋適性exp・精神力/リード系・習得球種・隠し属性を丸ごと複製する。
    /// 乱数は使わない（決定論、不変条件#2）。複製後にクローンへ加えた変更は元の選手に影響しない。
    /// </summary>
    public DevelopingPlayer Clone()
    {
        var clone = new DevelopingPlayer
        {
            Id = Id,
            Name = Name,
            Grade = Grade,
            Throws = Throws,
            Bats = Bats,
            ThrowingStyle = ThrowingStyle,
            LegLift = LegLift,
            SpinTiltQuirkDeg = SpinTiltQuirkDeg,
            ReleaseHeightOffsetM = ReleaseHeightOffsetM,
            ReleaseSideOffsetM = ReleaseSideOffsetM,
            ExtensionOffsetM = ExtensionOffsetM,
            Hidden = Hidden,
            HiddenExp = HiddenExp,
            LeftExperiencePa = LeftExperiencePa,
            Archetype = Archetype,
            ArchetypeWeight = ArchetypeWeight,
            StyleOffset = StyleOffset,
            GrowthType = GrowthType,
            PitchingGrowthType = PitchingGrowthType,
            BattingGrowthType = BattingGrowthType,
            DefenseGrowthType = DefenseGrowthType,
            IsProdigy = IsProdigy,
            Phenom = Phenom,
            Mental = Mental,
            MentalExp = MentalExp,
            MentalCap = MentalCap,
            Lead = Lead,
            LeadExp = LeadExp,
            LeadCap = LeadCap,
            PitcherSense = PitcherSense,
            PitcherSenseReading = PitcherSenseReading,
            PitcherTalent = PitcherTalent,
            Promise = Promise,
            PromiseStatus = PromiseStatus,
            LastOfficialPitchStamp = LastOfficialPitchStamp,
            Leadership = Leadership,
            Receptiveness = Receptiveness,
            Diligence = Diligence,
            Selflessness = Selflessness,
            SelfGrowthJitter = SelfGrowthJitter,
            PersonalityReading = PersonalityReading,
            PersonalityKnown = PersonalityKnown,
            PotentialKnown = PotentialKnown,
            InjuryResistanceKnown = InjuryResistanceKnown,
            GrowthTypeKnown = GrowthTypeKnown,
            PotentialReading = PotentialReading,
            InjuryResistanceReading = InjuryResistanceReading,
            PitchingGrowthReading = PitchingGrowthReading,
            BattingGrowthReading = BattingGrowthReading,
            DefenseGrowthReading = DefenseGrowthReading,
            IsCaptain = IsCaptain,
            IsRetired = IsRetired,
            UniformNumber = UniformNumber,
            Skills = Skills,
            PitchingGrowth = PitchingGrowth,
            BattingGrowth = BattingGrowth,
            DefenseGrowth = DefenseGrowth,
            Plan = Plan,
            PlanDelegated = PlanDelegated,
            PlanBeforeDelegation = PlanBeforeDelegation,
            IndividualCoaching = IndividualCoaching,
            ConditionValue = ConditionValue,
            ConditionBeforeWave = ConditionBeforeWave,
            ConditionAfterWave = ConditionAfterWave,
            Injury = Injury,
            InjurySite = InjurySite,
            InjuryType = InjuryType,
            InjuryWeeksRemaining = InjuryWeeksRemaining,
            InjuryResistance = InjuryResistance,
            SlumpWeeks = SlumpWeeks,
            HasYips = HasYips,
            YipsAbility = YipsAbility,
            YipsDrop = YipsDrop,
            PitcherRoleLastLeansPitcher = PitcherRoleLastLeansPitcher,
            BreakingBallFocus = BreakingBallFocus,
        };
        // 投手役は能力からの導出なので複製しない（#377）。能力は下でコピーし、判定のヒステリシスの前回値
        // （PitcherRoleLastLeansPitcher）も上で写すため結果は一致する。
        for (var i = 0; i < Count; i++)
        {
            clone._level[i] = _level[i];
            clone._exp[i] = _exp[i];
            clone._cap[i] = _cap[i];
            clone._abilityGrowthAptitude[i] = _abilityGrowthAptitude[i];
        }
        for (var i = 0; i < PositionCount; i++)
        {
            clone._aptitude[i] = _aptitude[i];
            clone._aptitudeExp[i] = _aptitudeExp[i];
            clone._aptitudeCap[i] = _aptitudeCap[i];
        }
        clone.LearnedPitches.AddRange(LearnedPitches);
        clone.History.AddRange(History);   // 点は不変 record なので浅い複製で足りる
        foreach (var kv in HiddenWordMarks) clone.HiddenWordMarks[kv.Key] = kv.Value;

        return clone;
    }
}
