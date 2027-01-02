using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Career;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Practice;
using KokoSim.Engine.Season;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace KokoSim.Config;

/// <summary>
/// data/coefficients.yaml をエンジンの設定オブジェクトへ変換した束。
/// 全セクションを YAML から読む。書かれていないセクション・鍵は C# 既定（`weather` だけは、無ければ null＝天候なし）。
/// </summary>
public sealed record CoefficientsBundle
{
    public required int Version { get; init; }
    public required Aerodynamics Aerodynamics { get; init; }
    public required MoundGeometry Mound { get; init; }
    public required PitchingCoefficients Pitching { get; init; }
    public BattingCoefficients Batting { get; init; } = new();
    public FieldingCoefficients Fielding { get; init; } = new();
    public BaserunningCoefficients Baserunning { get; init; } = new();
    public FatigueCoefficients Fatigue { get; init; } = new();
    /// <summary>試合ごとの天候（月別気温モデル, Issue #120/#803/#971）。null＝weather ブロック無し＝無効（従来挙動）。</summary>
    public MonthlyWeatherCoefficients? Weather { get; init; }
    /// <summary>試合ごとの風（issue #1614）。<see cref="GameContext.Weather"/>が有効な試合だけで実際に効く（WindModel参照）。</summary>
    public WindCoefficients Wind { get; init; } = new();
    public PitchRecoveryCoefficients PitchRecovery { get; init; } = new();
    public KokoSim.Engine.Players.FormCoefficients Form { get; init; } = new();
    public KokoSim.Engine.Players.SkillCoefficients Skills { get; init; } = new();
    public KokoSim.Engine.Players.PersonalityCoefficients Personalities { get; init; } = new();
    /// <summary>バッテリーの相性（設計書23 §2・issue #933）。</summary>
    public BatteryChemistryCoefficients BatteryChemistry { get; init; } = new();
    /// <summary>チームの結束（設計書23 §3・issue #934）。</summary>
    public CohesionCoefficients Cohesion { get; init; } = new();
    public PressureCoefficients Pressure { get; init; } = new();
    /// <summary>チームの勢い（issue #863）。<see cref="Team.MomentumLevel"/> が0のチームには恒等＝帯不変。</summary>
    public MomentumCoefficients Momentum { get; init; } = new();
    public TacticsCoefficients Tactics { get; init; } = new();
    public EnemyAiCoefficients EnemyAi { get; init; } = new();
    public InjuryCoefficients Injury { get; init; } = new();
    public MatchInjuryCoefficients MatchInjury { get; init; } = new();
    /// <summary>足つり（設計書03 §3.5・issue #3305）。</summary>
    public MatchCrampCoefficients Cramp { get; init; } = new();
    public GrowthEventCoefficients Growth { get; init; } = new();
    public InsightCoefficients Insight { get; init; } = new();
    /// <summary>特殊能力の後天習得・克服（設計書10 §3・issue #1471）。</summary>
    public SkillAcquisitionCoefficients SkillAcquisition { get; init; } = new();
    /// <summary>週次イベントの発火（設計書03 §5 / 04 §3.2・issue #609）。</summary>
    public KokoSim.Engine.Season.Events.EventCoefficients Events { get; init; } = new();
    /// <summary>入部予定者の事前開示（設計書04 §2.1 効果2・issue #587）。</summary>
    public ProspectScoutingCoefficients Scouting { get; init; } = new();
    /// <summary>スカウト（設計書04 §2・issue #867）。枠数自体は Contracts の scouting 段が持つ。</summary>
    public ScoutCoefficients Scout { get; init; } = new();
    public ManagerGrowthCoefficients ManagerGrowth { get; init; } = new();
    public TrainingCoefficients Training { get; init; } = new();
    public RosterCoefficients Roster { get; init; } = new();
    public PersistentRosterCoefficients PersistentRoster { get; init; } = new();
    public TeamStrengthCoefficients TeamStrength { get; init; } = new();
    /// <summary>始めるときの強さ（体験版だけ選べる・issue #2288）。</summary>
    public StartStrengthCoefficients StartStrength { get; init; } = new();
    public NationCoefficients Nation { get; init; } = new();
    public CareerCoefficients Career { get; init; } = new();
    public TournamentSchedule Tournament { get; init; } = new();
    /// <summary>記録室の規定打席・規定投球回（issue #600）。表示専用＝帯には効かない。</summary>
    public KokoSim.Engine.Stats.RecordsCoefficients Records { get; init; } = new();
    /// <summary>選手成績の詳細分析（設計書24・表示専用）。</summary>
    public KokoSim.Engine.Analytics.AnalyticsCoefficients Analytics { get; init; } = new();
    /// <summary>成績から見える特徴の会話（設計書03 §5.6b・issue #3672）。</summary>
    public TraitTalkCoefficients TraitTalk { get; init; } = new();
    public PracticeMatchCoefficients PracticeMatch { get; init; } = new();
    /// <summary>センバツの地区別一般選考枠（設計書05 §4）。</summary>
    public SenbatsuBerths SenbatsuBerths { get; init; } = new();
    /// <summary>コールドゲームの成立条件（設計書05 §1.3）。</summary>
    public MercyRuleCoefficients MercyRule { get; init; } = new();
    /// <summary>在フィールド野手の緊急登板 backfill 経路の判定（設計書11 §4・issue #209）。</summary>
    public ReliefBackfillCoefficients ReliefBackfill { get; init; } = new();
    /// <summary>施設カタログ（Issue #128）。未指定なら C# 既定（Unity実プレイと同値）。</summary>
    public FacilityCatalog Facilities { get; init; } = FacilityCatalog.Default;
    /// <summary>年契約カタログ（設計書04 §1.4a）。未指定なら C# 既定（Unity実プレイと同値）。</summary>
    public ContractCatalog Contracts { get; init; } = ContractCatalog.Default;
}

/// <summary>
/// data/coefficients.yaml のローダ。IO はこの層に隔離する（不変条件#3）。
/// </summary>
public static class CoefficientsLoader
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    public static CoefficientsBundle LoadFromFile(string path)
        => Parse(File.ReadAllText(path));

    public static CoefficientsBundle Parse(string yaml)
    {
        var dto = Deserializer.Deserialize<CoefficientsDto>(yaml)
            ?? throw new InvalidDataException("coefficients.yaml が空です。");
        return dto.ToBundle();
    }

    // --- YAML マッピング用 DTO（snake_case） ---

    private sealed class CoefficientsDto
    {
        public int Version { get; set; }
        public AeroDto? Aerodynamics { get; set; }
        public MoundDto? Mound { get; set; }
        public PitchingDto? Pitching { get; set; }
        public BattingDto? Batting { get; set; }
        public FieldingDto? Fielding { get; set; }
        public BaserunningDto? Baserunning { get; set; }
        public FatigueDto? Fatigue { get; set; }
        public AbilityEffectDto? AbilityEffect { get; set; }
        public MonthlyWeatherDto? Weather { get; set; }
        public WindDto? Wind { get; set; }
        public PitchRecoveryDto? PitchRecovery { get; set; }
        public FormDto? Form { get; set; }
        public SkillsDto? Skills { get; set; }
        public PersonalitiesDto? Personalities { get; set; }
        public BatteryChemistryDto? BatteryChemistry { get; set; }
        public CohesionDto? Cohesion { get; set; }
        public PressureDto? Pressure { get; set; }
        public MomentumDto? Momentum { get; set; }
        public TacticsDto? Tactics { get; set; }
        public EnemyAiDto? EnemyAi { get; set; }
        public InjuryDto? Injury { get; set; }
        public CrampDto? Cramp { get; set; }
        public GrowthDto? Growth { get; set; }
        public InsightDto? Insight { get; set; }
        public SkillAcquisitionDto? SkillAcquisition { get; set; }
        public ScoutingDto? Scouting { get; set; }
        public EventsDto? Events { get; set; }
        public ScoutDto? Scout { get; set; }
        public ManagerGrowthDto? ManagerGrowth { get; set; }
        public TrainingDto? Training { get; set; }
        public RosterDto? Roster { get; set; }
        public PersistentRosterDto? PersistentRoster { get; set; }
        public TeamStrengthDto? TeamStrength { get; set; }
        public StartStrengthDto? StartStrength { get; set; }
        public NationDto? Nation { get; set; }
        public CareerDto? Career { get; set; }
        public TournamentDto? Tournament { get; set; }
        public RecordsDto? Records { get; set; }
        public AnalyticsDto? Analytics { get; set; }
        public TraitTalkDto? TraitTalk { get; set; }
        public PracticeMatchDto? PracticeMatch { get; set; }
        public MercyRuleDto? MercyRule { get; set; }
        public SenbatsuBerthsDto? SenbatsuBerths { get; set; }
        public ReliefBackfillDto? ReliefBackfill { get; set; }
        public List<FacilityDefDto>? Facilities { get; set; }
        public List<ContractDefDto>? Contracts { get; set; }

        public CoefficientsBundle ToBundle()
        {
            // 表示→物理の効き（設計書21）: 正典は ability_effect: の1ブロック。解決式が手元の係数束から引けるよう
            // batting/fielding/baserunning の3ブロックへ同じ値を配る（食い違いは AbilityEffectConsistencyTests が検出）。
            var effect = AbilityEffect?.ToModel() ?? new KokoSim.Engine.Players.AbilityEffectCoefficients();
            var persistentRoster = PersistentRoster?.ToModel() ?? new PersistentRosterCoefficients();
            return new()
        {
            Version = Version,
            Aerodynamics = Aerodynamics?.ToModel() ?? new Aerodynamics(),
            Mound = Mound?.ToModel() ?? new MoundGeometry(),
            Pitching = Pitching?.ToModel() ?? new PitchingCoefficients(),
            Batting = (Batting?.ToModel() ?? new BattingCoefficients()) with { AbilityEffect = effect },
            Fielding = (Fielding?.ToModel() ?? new FieldingCoefficients()) with { AbilityEffect = effect },
            Baserunning = (Baserunning?.ToModel() ?? new BaserunningCoefficients()) with { AbilityEffect = effect },
            Fatigue = Fatigue?.ToModel() ?? new FatigueCoefficients(),
            Weather = Weather?.ToModel(),   // Issue #120/#803: weather ブロック無し＝null＝無効（従来挙動）
            Wind = Wind?.ToModel() ?? new WindCoefficients(),   // issue #1614: wind ブロック無し＝C#既定（Weatherが有効な試合だけで効く）
            PitchRecovery = PitchRecovery?.ToModel() ?? new PitchRecoveryCoefficients(),
            Form = Form?.ToModel() ?? new KokoSim.Engine.Players.FormCoefficients(),
            Skills = Skills?.ToModel() ?? new KokoSim.Engine.Players.SkillCoefficients(),
            Personalities = Personalities?.ToModel() ?? new KokoSim.Engine.Players.PersonalityCoefficients(),
            BatteryChemistry = BatteryChemistry?.ToModel() ?? new BatteryChemistryCoefficients(),
            Cohesion = Cohesion?.ToModel() ?? new CohesionCoefficients(),
            Pressure = Pressure?.ToModel() ?? new PressureCoefficients(),
            Momentum = Momentum?.ToModel() ?? new MomentumCoefficients(),
            Tactics = Tactics?.ToModel() ?? new TacticsCoefficients(),
            EnemyAi = EnemyAi?.ToModel() ?? new EnemyAiCoefficients(),
            Injury = Injury?.ToModel() ?? new InjuryCoefficients(),
            MatchInjury = Injury?.ToMatchModel() ?? new MatchInjuryCoefficients(),
            Cramp = Cramp?.ToModel() ?? new MatchCrampCoefficients(),
            Growth = Growth?.ToModel() ?? new GrowthEventCoefficients(),
            Insight = Insight?.ToModel() ?? new InsightCoefficients(),
            SkillAcquisition = SkillAcquisition?.ToModel() ?? new SkillAcquisitionCoefficients(),
            Scouting = Scouting?.ToModel() ?? new ProspectScoutingCoefficients(),
            Events = Events?.ToModel() ?? new KokoSim.Engine.Season.Events.EventCoefficients(),
            Scout = Scout?.ToModel() ?? new ScoutCoefficients(),
            ManagerGrowth = ManagerGrowth?.ToModel() ?? new ManagerGrowthCoefficients(),
            Training = Training?.ToModel() ?? new TrainingCoefficients(),
            // 怪物の係数（persistent_roster.phenom_*）は自校の生成（RosterCoefficients.Phenom）と AI校で1つを共有する（issue #1468・Q20 決定6）。
            Roster = (Roster?.ToModel() ?? new RosterCoefficients()) with { Phenom = persistentRoster.Phenom },
            PersistentRoster = persistentRoster,
            TeamStrength = TeamStrength?.ToModel() ?? new TeamStrengthCoefficients(),
            StartStrength = StartStrength?.ToModel() ?? new StartStrengthCoefficients(),
            Nation = Nation?.ToModel() ?? new NationCoefficients(),
            Career = Career?.ToModel() ?? new CareerCoefficients(),
            Tournament = Tournament?.ToModel() ?? new TournamentSchedule(),
            Records = Records?.ToModel() ?? new KokoSim.Engine.Stats.RecordsCoefficients(),
            Analytics = Analytics?.ToModel() ?? new KokoSim.Engine.Analytics.AnalyticsCoefficients(),
            TraitTalk = TraitTalk?.ToModel() ?? new TraitTalkCoefficients(),
            PracticeMatch = PracticeMatch?.ToModel() ?? new PracticeMatchCoefficients(),
            MercyRule = MercyRule?.ToModel() ?? new MercyRuleCoefficients(),
            SenbatsuBerths = SenbatsuBerths?.ToModel() ?? new SenbatsuBerths(),
            ReliefBackfill = ReliefBackfill?.ToModel() ?? new ReliefBackfillCoefficients(),
            Facilities = Facilities is null
                ? FacilityCatalog.Default
                : new FacilityCatalog { Facilities = Facilities.Select(f => f.ToModel()).ToList() },
            Contracts = Contracts is null
                ? ContractCatalog.Default
                : new ContractCatalog { Contracts = Contracts.Select(c => c.ToModel()).ToList() },
        };
        }
    }

    /// <summary>表示能力→物理層の効き（設計書21）。1ブロックで batting/fielding/baserunning へ配る。</summary>
    private sealed class AbilityEffectDto
    {
        private static readonly KokoSim.Engine.Players.AbilityEffectCoefficients D = new();
        public double Pivot { get; set; } = D.Pivot;
        public double BattingScale { get; set; } = D.BattingScale;
        public double FieldingScale { get; set; } = D.FieldingScale;
        public double ArmScale { get; set; } = D.ArmScale;
        public double RunningScale { get; set; } = D.RunningScale;
        public double PitchingScale { get; set; } = D.PitchingScale;
        public double OutfieldDefenseTopKnee { get; set; } = D.OutfieldDefenseTopKnee;
        public double OutfieldDefenseTopSlope { get; set; } = D.OutfieldDefenseTopSlope;
        public double Delta { get; set; } = D.Delta;

        public KokoSim.Engine.Players.AbilityEffectCoefficients ToModel()
        {
            // 物差しの下げ幅は試合の外（生成・育成・総合・セーブ）が定数 AbilityScale.Delta で読む＝YAML だけ変えると
            // 試合の物理だけがずれる（issue #1080）。片方だけ変えられないよう、定数と違う値は読み込みで弾く。
            if (Delta != KokoSim.Engine.Players.AbilityScale.Delta)
                throw new System.IO.InvalidDataException(
                    $"ability_effect.delta={Delta} は AbilityScale.Delta={KokoSim.Engine.Players.AbilityScale.Delta} と一致しなければならない（issue #1080）。");
            return ToModelUnchecked();
        }

        private KokoSim.Engine.Players.AbilityEffectCoefficients ToModelUnchecked() => new()
        {
            OutfieldDefenseTopKnee = OutfieldDefenseTopKnee,
            OutfieldDefenseTopSlope = OutfieldDefenseTopSlope,
            Pivot = Pivot,
            BattingScale = BattingScale,
            FieldingScale = FieldingScale,
            ArmScale = ArmScale,
            RunningScale = RunningScale,
            PitchingScale = PitchingScale,
            Delta = Delta,
        };
    }

    private sealed class ContractDefDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public List<ContractTierDto>? Tiers { get; set; }

        public ContractDef ToModel() => new()
        {
            Id = Id,
            Name = Name,
            Tiers = Tiers is null
                ? new[] { new ContractTier() }
                : Tiers.Select(t => t.ToModel()).ToList(),
        };
    }

    private sealed class ContractTierDto
    {
        public double AnnualCost { get; set; }
        public double ScoutTalentAdd { get; set; }
        public double CoachingBattingAdd { get; set; }
        public double CoachingPitchingAdd { get; set; }
        public double CoachingDefenseAdd { get; set; }
        public bool OutOfPrefectureOpponents { get; set; }
        public double ProspectDisclosure { get; set; }
        public int ScoutSlots { get; set; }

        public ContractTier ToModel() => new()
        {
            AnnualCost = AnnualCost,
            ScoutTalentAdd = ScoutTalentAdd,
            CoachingBattingAdd = CoachingBattingAdd,
            CoachingPitchingAdd = CoachingPitchingAdd,
            CoachingDefenseAdd = CoachingDefenseAdd,
            OutOfPrefectureOpponents = OutOfPrefectureOpponents,
            ProspectDisclosure = ProspectDisclosure,
            ScoutSlots = ScoutSlots,
        };
    }

    private sealed class FacilityDefDto
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>facility（既定） / equipment（練習道具） / gear（備品）。</summary>
        public string? Kind { get; set; }
        public List<FacilityTierDtoNew>? Tiers { get; set; }

        public FacilityDef ToModel() => new()
        {
            Id = Id,
            Name = Name,
            Kind = ParseKind(Kind),
            Tiers = Tiers is null
                ? new[] { new FacilityUpgrade() }
                : Tiers.Select(t => t.ToModel()).ToList(),
        };

        private static PurchaseKind ParseKind(string? s) => s switch
        {
            "equipment" => PurchaseKind.Equipment,
            "gear" => PurchaseKind.Gear,
            "facility" or null or "" => PurchaseKind.Facility,
            _ => throw new InvalidDataException($"施設の kind が未知: '{s}'（facility／equipment／gear）"),
        };
    }

    private sealed class FacilityTierDtoNew
    {
        private static readonly FacilityUpgrade D = new();

        public double Cost { get; set; }
        public double CoefAdd { get; set; }
        public int BudgetAdd { get; set; }
        // 倍率は既定1.0・加算は既定0（YAML に書かなければ「その段では効果なし」）。
        public double InjuryProbFactor { get; set; } = D.InjuryProbFactor;
        public double InjuryRecoveryFactor { get; set; } = D.InjuryRecoveryFactor;
        public double InsightProbFactor { get; set; } = D.InsightProbFactor;
        public double InsightAccuracyAdd { get; set; } = D.InsightAccuracyAdd;
        public double BattingFactor { get; set; } = D.BattingFactor;
        public double DefenseFactor { get; set; } = D.DefenseFactor;
        public double BaseRunningFactor { get; set; } = D.BaseRunningFactor;
        public double PitchingFactor { get; set; } = D.PitchingFactor;

        public FacilityUpgrade ToModel() => new()
        {
            Cost = Cost,
            CoefAdd = CoefAdd,
            BudgetAdd = BudgetAdd,
            InjuryProbFactor = InjuryProbFactor,
            InjuryRecoveryFactor = InjuryRecoveryFactor,
            InsightProbFactor = InsightProbFactor,
            InsightAccuracyAdd = InsightAccuracyAdd,
            BattingFactor = BattingFactor,
            DefenseFactor = DefenseFactor,
            BaseRunningFactor = BaseRunningFactor,
            PitchingFactor = PitchingFactor,
        };
    }

    private sealed class TournamentDto
    {
        private static readonly TournamentSchedule D = new();
        public int FirstRoundDay { get; set; } = D.FirstRoundDay;
        public int EarlyRoundSpreadDays { get; set; } = D.EarlyRoundSpreadDays;
        public int MiddleRoundSpreadDays { get; set; } = D.MiddleRoundSpreadDays;
        public int LateRoundSpreadDays { get; set; } = D.LateRoundSpreadDays;
        public int EarlyRoundsThreshold { get; set; } = D.EarlyRoundsThreshold;
        public int LateRoundsThreshold { get; set; } = D.LateRoundsThreshold;
        public int RestDaysAfterQuarterfinal { get; set; } = D.RestDaysAfterQuarterfinal;
        public int RestDaysAfterSemifinal { get; set; } = D.RestDaysAfterSemifinal;
        public int SummerRestDaysAfterFirstRound { get; set; } = D.SummerRestDaysAfterFirstRound;
        public int SummerRestDaysAfterSecondRound { get; set; } = D.SummerRestDaysAfterSecondRound;
        public int SummerLastDay { get; set; } = D.SummerLastDay;
        public int LeagueRoundSpreadDays { get; set; } = D.LeagueRoundSpreadDays;
        public int MaxGamesPerDay { get; set; } = D.MaxGamesPerDay;
        public int SpringOpenMonth { get; set; } = D.SpringOpenMonth;
        public int SpringOpenDay { get; set; } = D.SpringOpenDay;
        public int SpringRegionalOpenMonth { get; set; } = D.SpringRegionalOpenMonth;
        public int SpringRegionalOpenDay { get; set; } = D.SpringRegionalOpenDay;
        public int SummerOpenMonth { get; set; } = D.SummerOpenMonth;
        public int SummerOpenDay { get; set; } = D.SummerOpenDay;
        public int AutumnOpenMonth { get; set; } = D.AutumnOpenMonth;
        public int AutumnOpenDay { get; set; } = D.AutumnOpenDay;
        public int KoshienOpenMonth { get; set; } = D.KoshienOpenMonth;
        public int KoshienOpenDay { get; set; } = D.KoshienOpenDay;
        public int RegionalOpenMonth { get; set; } = D.RegionalOpenMonth;
        public int RegionalOpenDay { get; set; } = D.RegionalOpenDay;
        public int JinguOpenMonth { get; set; } = D.JinguOpenMonth;
        public int JinguOpenDay { get; set; } = D.JinguOpenDay;
        public int SenbatsuOpenMonth { get; set; } = D.SenbatsuOpenMonth;
        public int SenbatsuOpenDay { get; set; } = D.SenbatsuOpenDay;

        public TournamentSchedule ToModel() => new()
        {
            FirstRoundDay = FirstRoundDay,
            EarlyRoundSpreadDays = EarlyRoundSpreadDays,
            MiddleRoundSpreadDays = MiddleRoundSpreadDays,
            LateRoundSpreadDays = LateRoundSpreadDays,
            EarlyRoundsThreshold = EarlyRoundsThreshold,
            LateRoundsThreshold = LateRoundsThreshold,
            RestDaysAfterQuarterfinal = RestDaysAfterQuarterfinal,
            RestDaysAfterSemifinal = RestDaysAfterSemifinal,
            SummerRestDaysAfterFirstRound = SummerRestDaysAfterFirstRound,
            SummerRestDaysAfterSecondRound = SummerRestDaysAfterSecondRound,
            SummerLastDay = SummerLastDay,
            LeagueRoundSpreadDays = LeagueRoundSpreadDays,
            MaxGamesPerDay = MaxGamesPerDay,
            SpringOpenMonth = SpringOpenMonth,
            SpringOpenDay = SpringOpenDay,
            SpringRegionalOpenMonth = SpringRegionalOpenMonth,
            SpringRegionalOpenDay = SpringRegionalOpenDay,
            SummerOpenMonth = SummerOpenMonth,
            SummerOpenDay = SummerOpenDay,
            AutumnOpenMonth = AutumnOpenMonth,
            AutumnOpenDay = AutumnOpenDay,
            KoshienOpenMonth = KoshienOpenMonth,
            KoshienOpenDay = KoshienOpenDay,
            RegionalOpenMonth = RegionalOpenMonth,
            RegionalOpenDay = RegionalOpenDay,
            JinguOpenMonth = JinguOpenMonth,
            JinguOpenDay = JinguOpenDay,
            SenbatsuOpenMonth = SenbatsuOpenMonth,
            SenbatsuOpenDay = SenbatsuOpenDay,
        };
    }

    private sealed class SenbatsuBerthsDto
    {
        public Dictionary<string, int>? GeneralByRegion { get; set; }
        public int? KantoTokyoShared { get; set; }
        public CenturyBerthDto? Century { get; set; }

        public SenbatsuBerths ToModel()
        {
            var d = new SenbatsuBerths();
            return d with
            {
                GeneralByRegion = GeneralByRegion ?? d.GeneralByRegion,
                KantoTokyoShared = KantoTokyoShared ?? d.KantoTokyoShared,
                Century = Century?.ToModel() ?? d.Century,
            };
        }
    }

    private sealed class CenturyBerthDto
    {
        private static readonly CenturyBerthCoefficients D = new();
        public int Count { get; set; } = D.Count;
        public int LargePrefectureEntrantThreshold { get; set; } = D.LargePrefectureEntrantThreshold;
        public int RankThresholdLarge { get; set; } = D.RankThresholdLarge;
        public int RankThresholdSmall { get; set; } = D.RankThresholdSmall;
        public int MinYearsAway { get; set; } = D.MinYearsAway;
        public double BaseWeight { get; set; } = D.BaseWeight;
        public double PublicBonus { get; set; } = D.PublicBonus;
        public double YearsAwayWeight { get; set; } = D.YearsAwayWeight;
        public double MaxYearsAwayForWeight { get; set; } = D.MaxYearsAwayForWeight;
        public double NeverAppearedYearsEquivalent { get; set; } = D.NeverAppearedYearsEquivalent;
        public double RankWeight { get; set; } = D.RankWeight;

        public CenturyBerthCoefficients ToModel() => new()
        {
            Count = Count,
            LargePrefectureEntrantThreshold = LargePrefectureEntrantThreshold,
            RankThresholdLarge = RankThresholdLarge,
            RankThresholdSmall = RankThresholdSmall,
            MinYearsAway = MinYearsAway,
            BaseWeight = BaseWeight,
            PublicBonus = PublicBonus,
            YearsAwayWeight = YearsAwayWeight,
            MaxYearsAwayForWeight = MaxYearsAwayForWeight,
            NeverAppearedYearsEquivalent = NeverAppearedYearsEquivalent,
            RankWeight = RankWeight,
        };
    }

    private sealed class MercyRuleDto
    {
        private static readonly MercyRuleCoefficients D = new();
        public int EarlyInning { get; set; } = D.EarlyInning;
        public int EarlyDiff { get; set; } = D.EarlyDiff;
        public int LateInning { get; set; } = D.LateInning;
        public int LateDiff { get; set; } = D.LateDiff;

        public MercyRuleCoefficients ToModel() => new()
        {
            EarlyInning = EarlyInning,
            EarlyDiff = EarlyDiff,
            LateInning = LateInning,
            LateDiff = LateDiff,
        };
    }

    private sealed class ReliefBackfillDto
    {
        private static readonly ReliefBackfillCoefficients D = new();
        public double BaseFieldingMargin { get; set; } = D.BaseFieldingMargin;
        public double BattingRetentionWeight { get; set; } = D.BattingRetentionWeight;
        public double LeagueAverageBatting { get; set; } = D.LeagueAverageBatting;

        public ReliefBackfillCoefficients ToModel() => new()
        {
            BaseFieldingMargin = BaseFieldingMargin,
            BattingRetentionWeight = BattingRetentionWeight,
            LeagueAverageBatting = LeagueAverageBatting,
        };
    }

    private sealed class PracticeMatchDto
    {
        private static readonly PracticeMatchCoefficients D = new();
        public double Cost { get; set; } = D.Cost;
        public double BaseAccept { get; set; } = D.BaseAccept;
        public double TierGapPenalty { get; set; } = D.TierGapPenalty;
        public double FameWeight { get; set; } = D.FameWeight;
        public double MinAccept { get; set; } = D.MinAccept;
        public double MaxAccept { get; set; } = D.MaxAccept;
        public int PickCount { get; set; } = D.PickCount;
        public double PickMinAccept { get; set; } = D.PickMinAccept;
        public double PickLikelyAccept { get; set; } = D.PickLikelyAccept;
        public int MatchesPerWeek { get; set; } = D.MatchesPerWeek;

        public PracticeMatchCoefficients ToModel() => new()
        {
            Cost = Cost,
            BaseAccept = BaseAccept,
            TierGapPenalty = TierGapPenalty,
            FameWeight = FameWeight,
            MinAccept = MinAccept,
            MaxAccept = MaxAccept,
            PickCount = PickCount,
            PickMinAccept = PickMinAccept,
            PickLikelyAccept = PickLikelyAccept,
            MatchesPerWeek = MatchesPerWeek,
        };
    }

    private sealed class AeroDto
    {
        private static readonly Aerodynamics D = new();
        public double BallMassKg { get; set; } = D.BallMassKg;
        public double BallRadiusM { get; set; } = D.BallRadiusM;
        public double AirDensity { get; set; } = D.AirDensity;
        public double Gravity { get; set; } = D.Gravity;
        public double DragCoefficient { get; set; } = D.DragCoefficient;
        public double BattedBallDragScale { get; set; } = D.BattedBallDragScale;
        public double LiftCoefficientPerSpinFactor { get; set; } = D.LiftCoefficientPerSpinFactor;
        public double MaxLiftCoefficient { get; set; } = D.MaxLiftCoefficient;

        public Aerodynamics ToModel() => new()
        {
            BallMassKg = BallMassKg,
            BallRadiusM = BallRadiusM,
            AirDensity = AirDensity,
            Gravity = Gravity,
            DragCoefficient = DragCoefficient,
            BattedBallDragScale = BattedBallDragScale,
            LiftCoefficientPerSpinFactor = LiftCoefficientPerSpinFactor,
            MaxLiftCoefficient = MaxLiftCoefficient,
        };
    }

    private sealed class MoundDto
    {
        private static readonly MoundGeometry D = new();
        public double ReleaseToPlateDistanceM { get; set; } = D.ReleaseToPlateDistanceM;

        public MoundGeometry ToModel() => new()
        {
            ReleaseToPlateDistanceM = ReleaseToPlateDistanceM,
        };
    }

    private sealed class PitchingDto
    {
        private static readonly PitchingCoefficients D = new();
        public ControlToSigmaDto? ControlToSigma { get; set; }
        // 死球（HBP, design-14 未決F・2026-07-20）
        public double HbpBodyEdgeM { get; set; } = D.HbpBodyEdgeM;
        public double HbpBodyBottomM { get; set; } = D.HbpBodyBottomM;
        public double HbpBodyTopM { get; set; } = D.HbpBodyTopM;
        public double HbpDodgeProb { get; set; } = D.HbpDodgeProb;
        public double HangStartM { get; set; } = D.HangStartM;
        public double HangFullM { get; set; } = D.HangFullM;
        public double HangMinKeep { get; set; } = D.HangMinKeep;
        // 毎球の球速ばらつき（設計書02 §1.1d）
        public double VelocityDropMeanKmh { get; set; } = D.VelocityDropMeanKmh;
        public double VelocityDropSigmaKmh { get; set; } = D.VelocityDropSigmaKmh;
        public double VelocityDropMaxKmh { get; set; } = D.VelocityDropMaxKmh;
        public double VelocityDropMeanFloorKmh { get; set; } = D.VelocityDropMeanFloorKmh;
        public double VelocityDropSigmaExponent { get; set; } = D.VelocityDropSigmaExponent;
        public double SpeedSpreadRatioPerLv { get; set; } = D.SpeedSpreadRatioPerLv;
        public double SpeedSpreadMinRatio { get; set; } = D.SpeedSpreadMinRatio;
        public double SpeedSpreadMaxRatio { get; set; } = D.SpeedSpreadMaxRatio;
        // 配球（Phase 簡略）
        public double StraightShare { get; set; } = D.StraightShare;
        public List<double> CountStraightShift { get; set; } = D.CountStraightShift.ToList();
        public double CountLeanFullRankGap { get; set; } = D.CountLeanFullRankGap;
        public double CountLeanScale { get; set; } = D.CountLeanScale;
        public double CountLeanShift { get; set; } = D.CountLeanShift;
        public double SlowCurveShare { get; set; } = D.SlowCurveShare;
        public double SlowCurveOnlyShare { get; set; } = D.SlowCurveOnlyShare;
        public double CatcherLeadStuffPerPoint { get; set; } = D.CatcherLeadStuffPerPoint;
        public double LeadStraightShareMaxShift { get; set; } = D.LeadStraightShareMaxShift;
        public double LeadPitchWeightMaxExponent { get; set; } = D.LeadPitchWeightMaxExponent;
        public double PitcherSenseLeadWeight { get; set; } = D.PitcherSenseLeadWeight;
        // 回転数マッピング（設計書02 §2.1・issue #2250: 回転数は代表の球速に比例）
        public double SpinRpmPerKmh { get; set; } = D.SpinRpmPerKmh;
        /// <summary>ストレートの球威(Power-50)1あたりの回転数の割合（issue #2250）。</summary>
        public double SpinPowerRatioPerLevel { get; set; } = D.SpinPowerRatioPerLevel;
        /// <summary>ストレートの回転数の頭打ち（代表の球速の膝・幅、回転数の膝・幅。issue #2263）。</summary>
        public double SpinVelocityCapKneeKmh { get; set; } = D.SpinVelocityCapKneeKmh;
        public double SpinVelocityCapWidthKmh { get; set; } = D.SpinVelocityCapWidthKmh;
        public double FastballRpmCapKneeRpm { get; set; } = D.FastballRpmCapKneeRpm;
        public double FastballRpmCapWidthRpm { get; set; } = D.FastballRpmCapWidthRpm;
        /// <summary>キレ→ストレートからの回転の外れの伸び縮み（issue #911）。</summary>
        public double SharpnessDeviationPerLevel { get; set; } = D.SharpnessDeviationPerLevel;
        // 球種ごとの回転軸・実効回転数倍率（設計書02 §2.1・issue #835）
        public List<PitchAxisDto>? PitchAxis { get; set; }
        // 投手ギア（設計書02 §1.1f）
        public double GearPushVelocityBonusKmh { get; set; } = D.GearPushVelocityBonusKmh;
        public double GearPushStaminaFactor { get; set; } = D.GearPushStaminaFactor;
        public double GearCoastVelocityPenaltyKmh { get; set; } = D.GearCoastVelocityPenaltyKmh;
        public double GearCoastStaminaFactor { get; set; } = D.GearCoastStaminaFactor;
        // 投法（サイドスロー, 設計書02 §2.2・issue #1974）
        public double SidearmTiltShiftDeg { get; set; } = D.SidearmTiltShiftDeg;
        public double SidearmSliderRpmScale { get; set; } = D.SidearmSliderRpmScale;
        public double SidearmReleaseHeightM { get; set; } = D.SidearmReleaseHeightM;
        public double SidearmReleaseLateralM { get; set; } = D.SidearmReleaseLateralM;
        public double OverhandReleaseLateralM { get; set; } = D.OverhandReleaseLateralM;

        public PitchingCoefficients ToModel()
        {
            var s = ControlToSigma ?? new ControlToSigmaDto();
            return new PitchingCoefficients
            {
                ControlSigmaInterceptCm = s.InterceptCm,
                ControlSigmaSlopeCmPerPoint = s.SlopeCmPerPoint,
                ControlSigmaMinCm = s.MinSigmaCm,
                ControlSigmaExtraBelowCmPerPoint = s.ExtraBelowCmPerPoint,
                ControlSigmaExtraAboveCmPerPoint = s.ExtraAboveCmPerPoint,
                ControlShapeWideExponent = s.ShapeWideExponent,
                ControlShapeTallExponent = s.ShapeTallExponent,
                HbpBodyEdgeM = HbpBodyEdgeM,
                HbpBodyBottomM = HbpBodyBottomM,
                HbpBodyTopM = HbpBodyTopM,
                HbpDodgeProb = HbpDodgeProb,
                HangStartM = HangStartM,
                HangFullM = HangFullM,
                HangMinKeep = HangMinKeep,
                VelocityDropMeanKmh = VelocityDropMeanKmh,
                VelocityDropSigmaKmh = VelocityDropSigmaKmh,
                VelocityDropMaxKmh = VelocityDropMaxKmh,
                VelocityDropMeanFloorKmh = VelocityDropMeanFloorKmh,
                VelocityDropSigmaExponent = VelocityDropSigmaExponent,
                SpeedSpreadRatioPerLv = SpeedSpreadRatioPerLv,
                SpeedSpreadMinRatio = SpeedSpreadMinRatio,
                SpeedSpreadMaxRatio = SpeedSpreadMaxRatio,
                StraightShare = StraightShare,
                CountStraightShift = CountStraightShift,
                CountLeanFullRankGap = CountLeanFullRankGap,
                CountLeanScale = CountLeanScale,
                CountLeanShift = CountLeanShift,
                SlowCurveShare = SlowCurveShare,
                SlowCurveOnlyShare = SlowCurveOnlyShare,
                CatcherLeadStuffPerPoint = CatcherLeadStuffPerPoint,
                LeadStraightShareMaxShift = LeadStraightShareMaxShift,
                LeadPitchWeightMaxExponent = LeadPitchWeightMaxExponent,
                PitcherSenseLeadWeight = PitcherSenseLeadWeight,
                SpinRpmPerKmh = SpinRpmPerKmh,
                SpinPowerRatioPerLevel = SpinPowerRatioPerLevel,
                SpinVelocityCapKneeKmh = SpinVelocityCapKneeKmh,
                SpinVelocityCapWidthKmh = SpinVelocityCapWidthKmh,
                FastballRpmCapKneeRpm = FastballRpmCapKneeRpm,
                FastballRpmCapWidthRpm = FastballRpmCapWidthRpm,
                SharpnessDeviationPerLevel = SharpnessDeviationPerLevel,
                PitchAxis = PitchAxis is null ? D.PitchAxis : PitchAxis.Select(a => a.ToModel()).ToList(),
                GearPushVelocityBonusKmh = GearPushVelocityBonusKmh,
                GearPushStaminaFactor = GearPushStaminaFactor,
                GearCoastVelocityPenaltyKmh = GearCoastVelocityPenaltyKmh,
                GearCoastStaminaFactor = GearCoastStaminaFactor,
                SidearmTiltShiftDeg = SidearmTiltShiftDeg,
                SidearmSliderRpmScale = SidearmSliderRpmScale,
                SidearmReleaseHeightM = SidearmReleaseHeightM,
                SidearmReleaseLateralM = SidearmReleaseLateralM,
                OverhandReleaseLateralM = OverhandReleaseLateralM,
            };
        }
    }

    /// <summary>球種1つの回転軸・実効回転数倍率（設計書02 §2.1・issue #835）。</summary>
    private sealed class PitchAxisDto
    {
        public string Type { get; set; } = "fastball";
        public double TiltDeg { get; set; }
        public double RpmScale { get; set; } = 1.0;
        public double SpeedRatio { get; set; } = 1.0;

        public PitchAxisCoefficients ToModel() => new()
        {
            Type = ParseType(Type),
            TiltDeg = TiltDeg,
            RpmScale = RpmScale,
            SpeedRatio = SpeedRatio,
        };

        internal static PitchType ParseType(string s) => s switch
        {
            "fastball" => PitchType.Fastball,
            "two_seam" => PitchType.TwoSeam,
            "cutter" => PitchType.Cutter,
            "slider" => PitchType.Slider,
            "curve" => PitchType.Curve,
            "fork" => PitchType.Fork,
            "changeup" => PitchType.Changeup,
            "shuuto" => PitchType.Shuuto,
            "sinker" => PitchType.Sinker,
            "slow_curve" => PitchType.SlowCurve,
            "sweeper" => PitchType.Sweeper,
            _ => throw new InvalidDataException($"未知の球種: '{s}'"),
        };
    }

    private sealed class PitchFamiliarityTypeDto
    {
        public string Type { get; set; } = "fastball";
        public double WhiffScale { get; set; } = 1.0;
        public double QualityScale { get; set; } = 1.0;
        public bool IgnoreBreakDiscount { get; set; }

        public PitchFamiliarityTypeCoefficients ToModel() => new()
        {
            Type = PitchAxisDto.ParseType(Type),
            WhiffScale = WhiffScale,
            QualityScale = QualityScale,
            IgnoreBreakDiscount = IgnoreBreakDiscount,
        };
    }

    private sealed class ControlToSigmaDto
    {
        private static readonly PitchingCoefficients D = new();
        public double InterceptCm { get; set; } = D.ControlSigmaInterceptCm;
        public double SlopeCmPerPoint { get; set; } = D.ControlSigmaSlopeCmPerPoint;
        public double MinSigmaCm { get; set; } = D.ControlSigmaMinCm;
        public double ExtraBelowCmPerPoint { get; set; } = D.ControlSigmaExtraBelowCmPerPoint;
        public double ExtraAboveCmPerPoint { get; set; } = D.ControlSigmaExtraAboveCmPerPoint;
        public double ShapeWideExponent { get; set; } = D.ControlShapeWideExponent;
        public double ShapeTallExponent { get; set; } = D.ControlShapeTallExponent;
    }

    private sealed class BattingDto
    {
        private static readonly BattingCoefficients D = new();
        public double AimSigmaXM { get; set; } = D.AimSigmaXMeters;
        public double AimSigmaYM { get; set; } = D.AimSigmaYMeters;
        public double AimSpreadControlSlopePerPoint { get; set; } = D.AimSpreadControlSlopePerPoint;
        public double AimSpreadControlSlopeBelowPerPoint { get; set; } = D.AimSpreadControlSlopeBelowPerPoint;
        public double AimAttackShiftSigmaPerPoint { get; set; } = D.AimAttackShiftSigmaPerPoint;
        public double AimRideHeightShiftPerEffect { get; set; } = D.AimRideHeightShiftPerEffect;
        public double ZoneSwingBase { get; set; } = D.ZoneSwingBase;
        public double ChaseBase { get; set; } = D.ChaseBase;
        public double ChaseDisciplineSlope { get; set; } = D.ChaseDisciplineSlope;
        public double ZoneSwingDisciplineSlope { get; set; } = D.ZoneSwingDisciplineSlope;
        public double ChaseBreakSlope { get; set; } = D.ChaseBreakSlope;
        public double ChaseDistanceSlope { get; set; } = D.ChaseDistanceSlope;
        public double ZoneEdgeSwingPenalty { get; set; } = D.ZoneEdgeSwingPenalty;
        public double TwoStrikeSwingBoost { get; set; } = D.TwoStrikeSwingBoost;
        public double TwoStrikeZoneEdgePenalty { get; set; } = D.TwoStrikeZoneEdgePenalty;
        public double TwoStrikeZoneEdgeRef { get; set; } = D.TwoStrikeZoneEdgeRef;
        public double TwoStrikeMiddleBreakSlope { get; set; } = D.TwoStrikeMiddleBreakSlope;
        public double ThreeZeroSwingFactor { get; set; } = D.ThreeZeroSwingFactor;
        public double FirstPitchSwingFactor { get; set; } = D.FirstPitchSwingFactor;
        public double EarlyCountSwingFactor { get; set; } = D.EarlyCountSwingFactor;
        public double TwoStrikeFoulBonus { get; set; } = D.TwoStrikeFoulBonus;
        public double TwoStrikeFoulShareMax { get; set; } = D.TwoStrikeFoulShareMax;
        public double WhiffIntercept { get; set; } = D.WhiffIntercept;
        public double WhiffContactSlope { get; set; } = D.WhiffContactSlope;
        public double WhiffContactAboveSlope { get; set; } = D.WhiffContactAboveSlope;
        public double WhiffPowerAboveSlope { get; set; } = D.WhiffPowerAboveSlope;
        public double WhiffOutOfZonePenalty { get; set; } = D.WhiffOutOfZonePenalty;
        public double WhiffBreakSlope { get; set; } = D.WhiffBreakSlope;
        public double WhiffStuffSpreadSlope { get; set; } = D.WhiffStuffSpreadSlope;
        public double WhiffSharpnessSpreadSlope { get; set; } = D.WhiffSharpnessSpreadSlope;
        public double WhiffRideHeightSlope { get; set; } = D.WhiffRideHeightSlope;
        public double WhiffMatchupCap { get; set; } = D.WhiffMatchupCap;
        public double WhiffLogitCapKnee { get; set; } = D.WhiffLogitCapKnee;
        public double WhiffLogitCapWidth { get; set; } = D.WhiffLogitCapWidth;
        public double BreakDeceptionRefKmh { get; set; } = D.BreakDeceptionRefKmh;
        public double BreakDeceptionExponent { get; set; } = D.BreakDeceptionExponent;
        public double FamiliarityWhiffPerPa { get; set; } = D.FamiliarityWhiffPerPa;
        public double FamiliarityChasePerPa { get; set; } = D.FamiliarityChasePerPa;
        public int FamiliarityMaxPa { get; set; } = D.FamiliarityMaxPa;
        public double FamiliarityBreakDiscountPerM { get; set; } = D.FamiliarityBreakDiscountPerM;
        public double PitchFamiliarityDecay { get; set; } = D.PitchFamiliarityDecay;
        public double PitchFamiliarityBaselineLevel { get; set; } = D.PitchFamiliarityBaselineLevel;
        public double PitchFamiliarityRankDiscountPerPoint { get; set; } = D.PitchFamiliarityRankDiscountPerPoint;
        public double PitchFamiliarityWhiffPerLevel { get; set; } = D.PitchFamiliarityWhiffPerLevel;
        public double PitchFamiliarityQualityPerLevel { get; set; } = D.PitchFamiliarityQualityPerLevel;
        public List<PitchFamiliarityTypeDto>? PitchFamiliarityByType { get; set; }
        public double LeftInexperienceWhiffPerDeficit { get; set; } = D.LeftInexperienceWhiffPerDeficit;
        public double LeftInexperienceChasePerDeficit { get; set; } = D.LeftInexperienceChasePerDeficit;
        public double LeftExperienceFullPa { get; set; } = D.LeftExperienceFullPa;
        public double LeftExperienceOfficialPaWeight { get; set; } = D.LeftExperienceOfficialPaWeight;
        public double LeftExperiencePracticePaWeight { get; set; } = D.LeftExperiencePracticePaWeight;
        public double SidearmSameSideWhiffBonus { get; set; } = D.SidearmSameSideWhiffBonus;
        public double SidearmSameSideChaseBonus { get; set; } = D.SidearmSameSideChaseBonus;
        public double ArmDeceptionChasePerLevel { get; set; } = D.ArmDeceptionChasePerLevel;
        public double ArmDeceptionWhiffPerLevel { get; set; } = D.ArmDeceptionWhiffPerLevel;
        public double BatterCurveballAdjustmentChasePerLevel { get; set; } = D.BatterCurveballAdjustmentChasePerLevel;
        public double BatterCurveballAdjustmentWhiffPerLevel { get; set; } = D.BatterCurveballAdjustmentWhiffPerLevel;
        public double PitcherPlatoonWhiffPerLevel { get; set; } = D.PitcherPlatoonWhiffPerLevel;
        public double UmpireEdgeBandM { get; set; } = D.UmpireEdgeBandM;
        public double UmpireEdgeScaleM { get; set; } = D.UmpireEdgeScaleM;
        public double UmpireEdgeBiasTwoStrikes { get; set; } = D.UmpireEdgeBiasTwoStrikes;
        public double UmpireEdgeBiasOther { get; set; } = D.UmpireEdgeBiasOther;
        public double ReleaseHeightWhiffPerApproachDeg { get; set; } = D.ReleaseHeightWhiffPerApproachDeg;
        public double FoulShare { get; set; } = D.FoulShare;
        public double StuffBaseVelocityKmh { get; set; } = D.StuffBaseVelocityKmh;
        public double StuffPerKmh { get; set; } = D.StuffPerKmh;
        public double ExitVeloInterceptKmh { get; set; } = D.ExitVeloInterceptKmh;
        public double ExitVeloPerPower { get; set; } = D.ExitVeloPerPower;
        public double ExitVeloPowerBonusThreshold { get; set; } = D.ExitVeloPowerBonusThreshold;
        public double ExitVeloPowerBonusPerPower { get; set; } = D.ExitVeloPowerBonusPerPower;
        public double QualityMean { get; set; } = D.QualityMean;
        public double QualityContactSlope { get; set; } = D.QualityContactSlope;
        public double QualityContactAboveSlope { get; set; } = D.QualityContactAboveSlope;
        public double QualityPowerAboveSlope { get; set; } = D.QualityPowerAboveSlope;
        public double QualitySigma { get; set; } = D.QualitySigma;
        public double QualityMax { get; set; } = D.QualityMax;
        public double LaunchAngleAtLt1 { get; set; } = D.LaunchAngleAtLt1;
        public double LaunchAngleAtLt100 { get; set; } = D.LaunchAngleAtLt100;
        public double LaunchAngleSigma { get; set; } = D.LaunchAngleSigma;
        public double LaunchAngleUpperHardKnee { get; set; } = D.LaunchAngleUpperHardKnee;
        public double LaunchAngleUpperHardSlope { get; set; } = D.LaunchAngleUpperHardSlope;
        public double LaunchAngleUpperHardFloor { get; set; } = D.LaunchAngleUpperHardFloor;
        public double LaunchAngleSigmaPerContact { get; set; } = D.LaunchAngleSigmaPerContact;
        public double LaunchAngleSigmaContactFloor { get; set; } = D.LaunchAngleSigmaContactFloor;
        public double LaunchAnglePerVerticalBreakM { get; set; } = D.LaunchAnglePerVerticalBreakM;
        public double LaunchAngleBreakRefM { get; set; } = D.LaunchAngleBreakRefM;
        public double LaunchAnglePerRelativeDropM { get; set; } = D.LaunchAnglePerRelativeDropM;
        public double LaunchAnglePerPitchHeightEdgeDeg { get; set; } = D.LaunchAnglePerPitchHeightEdgeDeg;
        public double PitcherGroundballExitPerDeg { get; set; } = D.PitcherGroundballExitPerDeg;
        public double PitcherGroundballExitMaxLaunchDeg { get; set; } = D.PitcherGroundballExitMaxLaunchDeg;
        public double RelativeBreakWeight { get; set; } = D.RelativeBreakWeight;
        public double LateDropWhiffPerM { get; set; } = D.LateDropWhiffPerM;
        public double LateDropRefM { get; set; } = D.LateDropRefM;
        public double LateDropQualityPerM { get; set; } = D.LateDropQualityPerM;
        public double LateDropThresholdM { get; set; } = D.LateDropThresholdM;
        public double LateDropHorizontalWeight { get; set; } = D.LateDropHorizontalWeight;
        public double LateDropFlightTimeWindowS { get; set; } = D.LateDropFlightTimeWindowS;
        public double BearingSigma { get; set; } = D.BearingSigma;
        // ④タイミングのズレ →⑤打球方向（設計書01 §2④⑤, issue #262）
        public double TimingSigma { get; set; } = D.TimingSigma;
        public double TimingRefKmh { get; set; } = D.TimingRefKmh;
        public double TimingPerKmh { get; set; } = D.TimingPerKmh;
        public double SwingSpeedExitPerLv { get; set; } = D.SwingSpeedExitPerLv;
        public double SwingSpeedFastQualityPerLvKmh { get; set; } = D.SwingSpeedFastQualityPerLvKmh;
        public double SwingSpeedFastRefKmh { get; set; } = D.SwingSpeedFastRefKmh;
        public double AggressivenessZoneSwingPerLv { get; set; } = D.AggressivenessZoneSwingPerLv;
        public double AggressivenessFirstPitchFactorPerLv { get; set; } = D.AggressivenessFirstPitchFactorPerLv;
        public double SpeedChangeWhiffPerKmh { get; set; } = D.SpeedChangeWhiffPerKmh;
        public double SpeedChangeQualityPerKmh { get; set; } = D.SpeedChangeQualityPerKmh;
        public double SpeedChangeTimingPerKmh { get; set; } = D.SpeedChangeTimingPerKmh;
        public double SpeedChangeResiliencePerLv { get; set; } = D.SpeedChangeResiliencePerLv;
        public double SpeedChangeWhiffRefKmh { get; set; } = D.SpeedChangeWhiffRefKmh;
        public double SpeedChangeQualityRefKmh { get; set; } = D.SpeedChangeQualityRefKmh;
        public double SitFastballHitWhiff { get; set; } = D.SitFastballHitWhiff;
        public double SitFastballHitQuality { get; set; } = D.SitFastballHitQuality;
        public double SitFastballHitEye { get; set; } = D.SitFastballHitEye;
        public double SitFastballMissWhiff { get; set; } = D.SitFastballMissWhiff;
        public double SitFastballMissQuality { get; set; } = D.SitFastballMissQuality;
        public double SitFastballMissEye { get; set; } = D.SitFastballMissEye;
        public double SitBreakingHitWhiff { get; set; } = D.SitBreakingHitWhiff;
        public double SitBreakingHitQuality { get; set; } = D.SitBreakingHitQuality;
        public double SitBreakingHitEye { get; set; } = D.SitBreakingHitEye;
        public double SitBreakingMissWhiff { get; set; } = D.SitBreakingMissWhiff;
        public double SitBreakingMissQuality { get; set; } = D.SitBreakingMissQuality;
        public double SitBreakingMissEye { get; set; } = D.SitBreakingMissEye;
        public double TimingBreakRefM { get; set; } = D.TimingBreakRefM;
        public double TimingPerBreakM { get; set; } = D.TimingPerBreakM;
        public double TimingPerContact { get; set; } = D.TimingPerContact;
        public double BearingPullPerTiming { get; set; } = D.BearingPullPerTiming;
        public double BearingPullGroundDeg { get; set; } = D.BearingPullGroundDeg;
        public double BearingPullFlyDeg { get; set; } = D.BearingPullFlyDeg;
        public double BearingGroundAngleDeg { get; set; } = D.BearingGroundAngleDeg;
        public double BearingFlyAngleDeg { get; set; } = D.BearingFlyAngleDeg;
        public double BackspinFullRpm { get; set; } = D.BackspinFullRpm;
        public double BackspinLowRpm { get; set; } = D.BackspinLowRpm;
        public double BackspinLowAngleDeg { get; set; } = D.BackspinLowAngleDeg;
        public double BackspinFullAngleDeg { get; set; } = D.BackspinFullAngleDeg;
        public double MinQualityVeloFactor { get; set; } = D.MinQualityVeloFactor;
        public double MishitQualityThreshold { get; set; } = D.MishitQualityThreshold;
        public double MishitVeloFactorFloor { get; set; } = D.MishitVeloFactorFloor;
        public double PopupShare { get; set; } = D.PopupShare;
        public double PopupQualityMax { get; set; } = D.PopupQualityMax;
        public double PopupMinLaunchDeg { get; set; } = D.PopupMinLaunchDeg;
        public double PopupWeaknessWeight { get; set; } = D.PopupWeaknessWeight;
        public double PopupLaunchMeanDeg { get; set; } = D.PopupLaunchMeanDeg;
        public double PopupLaunchSigmaDeg { get; set; } = D.PopupLaunchSigmaDeg;
        public double PopupLaunchMinDeg { get; set; } = D.PopupLaunchMinDeg;
        public double PopupLaunchMaxDeg { get; set; } = D.PopupLaunchMaxDeg;
        public double PopupExitMeanKmh { get; set; } = D.PopupExitMeanKmh;
        public double PopupExitSigmaKmh { get; set; } = D.PopupExitSigmaKmh;
        public double PopupExitMinKmh { get; set; } = D.PopupExitMinKmh;
        public double ContactQualityVelocityRefKmh { get; set; } = D.ContactQualityVelocityRefKmh;
        public double ContactQualityPerKmh { get; set; } = D.ContactQualityPerKmh;
        public double ContactQualityPerControl { get; set; } = D.ContactQualityPerControl;
        public double ContactQualityBreakRefM { get; set; } = D.ContactQualityBreakRefM;
        public double ContactQualityPerBreakM { get; set; } = D.ContactQualityPerBreakM;
        public double ContactQualityEdgeRef { get; set; } = D.ContactQualityEdgeRef;
        public double ContactQualityPerEdge { get; set; } = D.ContactQualityPerEdge;

        public BattingCoefficients ToModel() => new()
        {
            AimSigmaXMeters = AimSigmaXM,
            AimSigmaYMeters = AimSigmaYM,
            AimSpreadControlSlopePerPoint = AimSpreadControlSlopePerPoint,
            AimSpreadControlSlopeBelowPerPoint = AimSpreadControlSlopeBelowPerPoint,
            AimAttackShiftSigmaPerPoint = AimAttackShiftSigmaPerPoint,
            AimRideHeightShiftPerEffect = AimRideHeightShiftPerEffect,
            ZoneSwingBase = ZoneSwingBase,
            ChaseBase = ChaseBase,
            ChaseDisciplineSlope = ChaseDisciplineSlope,
            ZoneSwingDisciplineSlope = ZoneSwingDisciplineSlope,
            ChaseBreakSlope = ChaseBreakSlope,
            ChaseDistanceSlope = ChaseDistanceSlope,
            ZoneEdgeSwingPenalty = ZoneEdgeSwingPenalty,
            TwoStrikeSwingBoost = TwoStrikeSwingBoost,
            TwoStrikeZoneEdgePenalty = TwoStrikeZoneEdgePenalty,
            TwoStrikeZoneEdgeRef = TwoStrikeZoneEdgeRef,
            TwoStrikeMiddleBreakSlope = TwoStrikeMiddleBreakSlope,
            ThreeZeroSwingFactor = ThreeZeroSwingFactor,
            FirstPitchSwingFactor = FirstPitchSwingFactor,
            EarlyCountSwingFactor = EarlyCountSwingFactor,
            TwoStrikeFoulBonus = TwoStrikeFoulBonus,
            TwoStrikeFoulShareMax = TwoStrikeFoulShareMax,
            WhiffIntercept = WhiffIntercept,
            WhiffContactSlope = WhiffContactSlope,
            WhiffContactAboveSlope = WhiffContactAboveSlope,
            WhiffPowerAboveSlope = WhiffPowerAboveSlope,
            WhiffOutOfZonePenalty = WhiffOutOfZonePenalty,
            WhiffBreakSlope = WhiffBreakSlope,
            WhiffStuffSpreadSlope = WhiffStuffSpreadSlope,
            WhiffSharpnessSpreadSlope = WhiffSharpnessSpreadSlope,
            WhiffRideHeightSlope = WhiffRideHeightSlope,
            WhiffMatchupCap = WhiffMatchupCap,
            WhiffLogitCapKnee = WhiffLogitCapKnee,
            WhiffLogitCapWidth = WhiffLogitCapWidth,
            BreakDeceptionRefKmh = BreakDeceptionRefKmh,
            BreakDeceptionExponent = BreakDeceptionExponent,
            FamiliarityWhiffPerPa = FamiliarityWhiffPerPa,
            FamiliarityChasePerPa = FamiliarityChasePerPa,
            FamiliarityMaxPa = FamiliarityMaxPa,
            FamiliarityBreakDiscountPerM = FamiliarityBreakDiscountPerM,
            PitchFamiliarityDecay = PitchFamiliarityDecay,
            PitchFamiliarityBaselineLevel = PitchFamiliarityBaselineLevel,
            PitchFamiliarityRankDiscountPerPoint = PitchFamiliarityRankDiscountPerPoint,
            PitchFamiliarityWhiffPerLevel = PitchFamiliarityWhiffPerLevel,
            PitchFamiliarityQualityPerLevel = PitchFamiliarityQualityPerLevel,
            PitchFamiliarityByType = PitchFamiliarityByType is null ? D.PitchFamiliarityByType : PitchFamiliarityByType.Select(f => f.ToModel()).ToList(),
            LeftInexperienceWhiffPerDeficit = LeftInexperienceWhiffPerDeficit,
            LeftInexperienceChasePerDeficit = LeftInexperienceChasePerDeficit,
            LeftExperienceFullPa = LeftExperienceFullPa,
            LeftExperienceOfficialPaWeight = LeftExperienceOfficialPaWeight,
            LeftExperiencePracticePaWeight = LeftExperiencePracticePaWeight,
            SidearmSameSideWhiffBonus = SidearmSameSideWhiffBonus,
            SidearmSameSideChaseBonus = SidearmSameSideChaseBonus,
            ArmDeceptionChasePerLevel = ArmDeceptionChasePerLevel,
            ArmDeceptionWhiffPerLevel = ArmDeceptionWhiffPerLevel,
            BatterCurveballAdjustmentChasePerLevel = BatterCurveballAdjustmentChasePerLevel,
            BatterCurveballAdjustmentWhiffPerLevel = BatterCurveballAdjustmentWhiffPerLevel,
            PitcherPlatoonWhiffPerLevel = PitcherPlatoonWhiffPerLevel,
            UmpireEdgeBandM = UmpireEdgeBandM,
            UmpireEdgeScaleM = UmpireEdgeScaleM,
            UmpireEdgeBiasTwoStrikes = UmpireEdgeBiasTwoStrikes,
            UmpireEdgeBiasOther = UmpireEdgeBiasOther,
            ReleaseHeightWhiffPerApproachDeg = ReleaseHeightWhiffPerApproachDeg,
            FoulShare = FoulShare,
            StuffBaseVelocityKmh = StuffBaseVelocityKmh,
            StuffPerKmh = StuffPerKmh,
            ExitVeloInterceptKmh = ExitVeloInterceptKmh,
            ExitVeloPerPower = ExitVeloPerPower,
            ExitVeloPowerBonusThreshold = ExitVeloPowerBonusThreshold,
            ExitVeloPowerBonusPerPower = ExitVeloPowerBonusPerPower,
            QualityMean = QualityMean,
            QualityContactSlope = QualityContactSlope,
            QualityContactAboveSlope = QualityContactAboveSlope,
            QualityPowerAboveSlope = QualityPowerAboveSlope,
            QualitySigma = QualitySigma,
            QualityMax = QualityMax,
            LaunchAngleAtLt1 = LaunchAngleAtLt1,
            LaunchAngleAtLt100 = LaunchAngleAtLt100,
            LaunchAngleSigma = LaunchAngleSigma,
            LaunchAngleUpperHardKnee = LaunchAngleUpperHardKnee,
            LaunchAngleUpperHardSlope = LaunchAngleUpperHardSlope,
            LaunchAngleUpperHardFloor = LaunchAngleUpperHardFloor,
            LaunchAngleSigmaPerContact = LaunchAngleSigmaPerContact,
            LaunchAngleSigmaContactFloor = LaunchAngleSigmaContactFloor,
            LaunchAnglePerVerticalBreakM = LaunchAnglePerVerticalBreakM,
            LaunchAngleBreakRefM = LaunchAngleBreakRefM,
            LaunchAnglePerRelativeDropM = LaunchAnglePerRelativeDropM,
            LaunchAnglePerPitchHeightEdgeDeg = LaunchAnglePerPitchHeightEdgeDeg,
            PitcherGroundballExitPerDeg = PitcherGroundballExitPerDeg,
            PitcherGroundballExitMaxLaunchDeg = PitcherGroundballExitMaxLaunchDeg,
            RelativeBreakWeight = RelativeBreakWeight,
            LateDropWhiffPerM = LateDropWhiffPerM,
            LateDropRefM = LateDropRefM,
            LateDropQualityPerM = LateDropQualityPerM,
            LateDropThresholdM = LateDropThresholdM,
            LateDropHorizontalWeight = LateDropHorizontalWeight,
            LateDropFlightTimeWindowS = LateDropFlightTimeWindowS,
            BearingSigma = BearingSigma,
            TimingSigma = TimingSigma,
            TimingRefKmh = TimingRefKmh,
            TimingPerKmh = TimingPerKmh,
            SwingSpeedExitPerLv = SwingSpeedExitPerLv,
            SwingSpeedFastQualityPerLvKmh = SwingSpeedFastQualityPerLvKmh,
            SwingSpeedFastRefKmh = SwingSpeedFastRefKmh,
            AggressivenessZoneSwingPerLv = AggressivenessZoneSwingPerLv,
            AggressivenessFirstPitchFactorPerLv = AggressivenessFirstPitchFactorPerLv,
            SpeedChangeWhiffPerKmh = SpeedChangeWhiffPerKmh,
            SpeedChangeQualityPerKmh = SpeedChangeQualityPerKmh,
            SpeedChangeTimingPerKmh = SpeedChangeTimingPerKmh,
            SpeedChangeResiliencePerLv = SpeedChangeResiliencePerLv,
            SpeedChangeWhiffRefKmh = SpeedChangeWhiffRefKmh,
            SpeedChangeQualityRefKmh = SpeedChangeQualityRefKmh,
            SitFastballHitWhiff = SitFastballHitWhiff,
            SitFastballHitQuality = SitFastballHitQuality,
            SitFastballHitEye = SitFastballHitEye,
            SitFastballMissWhiff = SitFastballMissWhiff,
            SitFastballMissQuality = SitFastballMissQuality,
            SitFastballMissEye = SitFastballMissEye,
            SitBreakingHitWhiff = SitBreakingHitWhiff,
            SitBreakingHitQuality = SitBreakingHitQuality,
            SitBreakingHitEye = SitBreakingHitEye,
            SitBreakingMissWhiff = SitBreakingMissWhiff,
            SitBreakingMissQuality = SitBreakingMissQuality,
            SitBreakingMissEye = SitBreakingMissEye,
            TimingBreakRefM = TimingBreakRefM,
            TimingPerBreakM = TimingPerBreakM,
            TimingPerContact = TimingPerContact,
            BearingPullPerTiming = BearingPullPerTiming,
            BearingPullGroundDeg = BearingPullGroundDeg,
            BearingPullFlyDeg = BearingPullFlyDeg,
            BearingGroundAngleDeg = BearingGroundAngleDeg,
            BearingFlyAngleDeg = BearingFlyAngleDeg,
            BackspinFullRpm = BackspinFullRpm,
            BackspinLowRpm = BackspinLowRpm,
            BackspinLowAngleDeg = BackspinLowAngleDeg,
            BackspinFullAngleDeg = BackspinFullAngleDeg,
            MinQualityVeloFactor = MinQualityVeloFactor,
            MishitQualityThreshold = MishitQualityThreshold,
            MishitVeloFactorFloor = MishitVeloFactorFloor,
            PopupShare = PopupShare,
            PopupQualityMax = PopupQualityMax,
            PopupMinLaunchDeg = PopupMinLaunchDeg,
            PopupWeaknessWeight = PopupWeaknessWeight,
            PopupLaunchMeanDeg = PopupLaunchMeanDeg,
            PopupLaunchSigmaDeg = PopupLaunchSigmaDeg,
            PopupLaunchMinDeg = PopupLaunchMinDeg,
            PopupLaunchMaxDeg = PopupLaunchMaxDeg,
            PopupExitMeanKmh = PopupExitMeanKmh,
            PopupExitSigmaKmh = PopupExitSigmaKmh,
            PopupExitMinKmh = PopupExitMinKmh,
            ContactQualityVelocityRefKmh = ContactQualityVelocityRefKmh,
            ContactQualityPerKmh = ContactQualityPerKmh,
            ContactQualityPerControl = ContactQualityPerControl,
            ContactQualityBreakRefM = ContactQualityBreakRefM,
            ContactQualityPerBreakM = ContactQualityPerBreakM,
            ContactQualityEdgeRef = ContactQualityEdgeRef,
            ContactQualityPerEdge = ContactQualityPerEdge,
        };
    }

    private sealed class FieldingDto
    {
        private static readonly FieldingCoefficients D = new();
        public double FlyApexThresholdM { get; set; } = D.FlyApexThresholdM;
        public double CatchReachFactor { get; set; } = D.CatchReachFactor;
        public double OutfieldCatchReachFactor { get; set; } = D.OutfieldCatchReachFactor;
        public double OutfielderPriorityBackM { get; set; } = D.OutfielderPriorityBackM;
        public double FlyMixupBaseProb { get; set; } = D.FlyMixupBaseProb;
        public double FlyMixupCatchingSlope { get; set; } = D.FlyMixupCatchingSlope;
        public double FlyMixupMinProb { get; set; } = D.FlyMixupMinProb;
        public double FlyMixupMaxProb { get; set; } = D.FlyMixupMaxProb;
        public double FlyMixupInfieldMult { get; set; } = D.FlyMixupInfieldMult;
        public double FlyMixupReachGapSeconds { get; set; } = D.FlyMixupReachGapSeconds;
        public double FlyMixupMinHangSeconds { get; set; } = D.FlyMixupMinHangSeconds;
        public double FlyMixupHesitateSeconds { get; set; } = D.FlyMixupHesitateSeconds;
        public double InfieldFlyMinHangSeconds { get; set; } = D.InfieldFlyMinHangSeconds;
        public double InfieldFlyMinMarginSeconds { get; set; } = D.InfieldFlyMinMarginSeconds;
        public double InfieldFlyMaxRunM { get; set; } = D.InfieldFlyMaxRunM;
        public double InfieldFlyCallDelaySeconds { get; set; } = D.InfieldFlyCallDelaySeconds;
        public double WallCatchZoneM { get; set; } = D.WallCatchZoneM;
        public double WallCatchPenaltySeconds { get; set; } = D.WallCatchPenaltySeconds;
        public double ThrowTransferSeconds { get; set; } = D.ThrowTransferSeconds;
        public double ThrowTransferFieldingSlope { get; set; } = D.ThrowTransferFieldingSlope;
        public double ThrowTransferFactorMin { get; set; } = D.ThrowTransferFactorMin;
        public double InfieldPlayOverheadSeconds { get; set; } = D.InfieldPlayOverheadSeconds;
        public double RunnerReactionSeconds { get; set; } = D.RunnerReactionSeconds;
        public double LeftBatterFirstStepBonusSeconds { get; set; } = D.LeftBatterFirstStepBonusSeconds;
        public double InfieldDepthM { get; set; } = D.InfieldDepthM;
        public double ForceOutMarginSeconds { get; set; } = D.ForceOutMarginSeconds;
        public double InfieldHandleJitterMeanSeconds { get; set; } = D.InfieldHandleJitterMeanSeconds;
        public double InfieldHandleJitterMaxFactor { get; set; } = D.InfieldHandleJitterMaxFactor;
        public double InfieldTransferFieldingSlope { get; set; } = D.InfieldTransferFieldingSlope;
        public double InfieldTransferFactorMin { get; set; } = D.InfieldTransferFactorMin;
        public double RunningThrowMinAdvanceM { get; set; } = D.RunningThrowMinAdvanceM;
        public double RunningThrowTransferFieldingSlope { get; set; } = D.RunningThrowTransferFieldingSlope;
        public double RunningThrowTransferFactorMin { get; set; } = D.RunningThrowTransferFactorMin;
        public double BareHandMaxBallSpeedMps { get; set; } = D.BareHandMaxBallSpeedMps;
        public double BareHandTransferSavingSeconds { get; set; } = D.BareHandTransferSavingSeconds;
        public double InfieldHandleJitterFieldingSlope { get; set; } = D.InfieldHandleJitterFieldingSlope;
        public double InfieldHandleJitterFactorMin { get; set; } = D.InfieldHandleJitterFactorMin;
        public double BobbleErrorMinJitterSeconds { get; set; } = D.BobbleErrorMinJitterSeconds;
        public double CatchCloseCallMarginSeconds { get; set; } = D.CatchCloseCallMarginSeconds;
        public double ErrorBaseProb { get; set; } = D.ErrorBaseProb;
        public double ErrorCatchingSlope { get; set; } = D.ErrorCatchingSlope;
        public double ErrorCatchingSlopeStrong { get; set; } = D.ErrorCatchingSlopeStrong;
        public double ErrorMinProb { get; set; } = D.ErrorMinProb;
        public double ErrorMaxProb { get; set; } = D.ErrorMaxProb;
        public double FlyErrorBaseProb { get; set; } = D.FlyErrorBaseProb;
        public double FlyErrorRoutineMarginSeconds { get; set; } = D.FlyErrorRoutineMarginSeconds;
        public double ThrowErrorBaseProb { get; set; } = D.ThrowErrorBaseProb;
        public double ThrowErrorAccuracySlope { get; set; } = D.ThrowErrorAccuracySlope;
        public double ThrowScatterLateralSecPerCm { get; set; } = D.ThrowScatterLateralSecPerCm;
        public double ThrowScatterHighSecPerCm { get; set; } = D.ThrowScatterHighSecPerCm;
        public double ThrowScatterShortHopSecPerCm { get; set; } = D.ThrowScatterShortHopSecPerCm;
        public double ThrowScatterCatchingReliefSlope { get; set; } = D.ThrowScatterCatchingReliefSlope;
        public double ThrowScatterCatchingReliefMinFactor { get; set; } = D.ThrowScatterCatchingReliefMinFactor;
        public double ReceiveErrorBaseProb { get; set; } = D.ReceiveErrorBaseProb;
        public double WildThrowScatterSigmaM { get; set; } = D.WildThrowScatterSigmaM;
        public double RecoveryReactionSeconds { get; set; } = D.RecoveryReactionSeconds;
        public double CatchFumbleScatterSigmaM { get; set; } = D.CatchFumbleScatterSigmaM;
        public double CatchFumblePickupSeconds { get; set; } = D.CatchFumblePickupSeconds;
        public double CatchErrorFieldingSlope { get; set; } = D.CatchErrorFieldingSlope;
        public double CatchErrorFieldingFactorMin { get; set; } = D.CatchErrorFieldingFactorMin;
        public double FoulFlyShare { get; set; } = D.FoulFlyShare;
        public double FoulFlyLaunchMeanDeg { get; set; } = D.FoulFlyLaunchMeanDeg;
        public double FoulFlyLaunchSigmaDeg { get; set; } = D.FoulFlyLaunchSigmaDeg;
        public double FoulFlyExitMeanKmh { get; set; } = D.FoulFlyExitMeanKmh;
        public double FoulFlyExitSigmaKmh { get; set; } = D.FoulFlyExitSigmaKmh;
        public double FoulFlyBearingMinDeg { get; set; } = D.FoulFlyBearingMinDeg;
        public double FoulFlyBearingMaxDeg { get; set; } = D.FoulFlyBearingMaxDeg;
        public double FoulViewChaseSeconds { get; set; } = D.FoulViewChaseSeconds;
        public double FoulViewPoleMarginDeg { get; set; } = D.FoulViewPoleMarginDeg;
        public double FoulViewLineDeg { get; set; } = D.FoulViewLineDeg;
        public double TunnelShareProb { get; set; } = D.TunnelShareProb;
        public double TunnelShareZeroLateralM { get; set; } = D.TunnelShareZeroLateralM;
        public double CatchReachFieldingSlope { get; set; } = D.CatchReachFieldingSlope;
        public double CatchReachCapSeconds { get; set; } = D.CatchReachCapSeconds;
        public double RollDecelMps2 { get; set; } = D.RollDecelMps2;
        public double OutfieldRollAirDragPerM { get; set; } = D.OutfieldRollAirDragPerM;
        public double RollRetentionFlat { get; set; } = D.RollRetentionFlat;
        public double RollRetentionSteep { get; set; } = D.RollRetentionSteep;
        public double FenceCaromSeconds { get; set; } = D.FenceCaromSeconds;
        public double FenceCaromRampSeconds { get; set; } = D.FenceCaromRampSeconds;
        public double FenceRestitution { get; set; } = D.FenceRestitution;
        public double OutfieldPickupSeconds { get; set; } = D.OutfieldPickupSeconds;
        public double OutfieldFumbleBaseProb { get; set; } = D.OutfieldFumbleBaseProb;
        public double OutfieldFumbleCatchingSlope { get; set; } = D.OutfieldFumbleCatchingSlope;
        public double OutfieldFumbleCatchingSlopeStrong { get; set; } = D.OutfieldFumbleCatchingSlopeStrong;
        public double OutfieldFumbleSpeedRefMps { get; set; } = D.OutfieldFumbleSpeedRefMps;
        public double OutfieldFumbleDelayMeanSeconds { get; set; } = D.OutfieldFumbleDelayMeanSeconds;
        public double OutfieldFumbleDelayMaxFactor { get; set; } = D.OutfieldFumbleDelayMaxFactor;
        public double ThrowDistanceDragPerM { get; set; } = D.ThrowDistanceDragPerM;
        public double RunningTopSpeedFactor { get; set; } = D.RunningTopSpeedFactor;
        public double BaseTurnSeconds { get; set; } = D.BaseTurnSeconds;
        public double ExtraBaseMarginSeconds { get; set; } = D.ExtraBaseMarginSeconds;
        public double SecondBaseMarginSeconds { get; set; } = D.SecondBaseMarginSeconds;
        public double AptitudeNeutral { get; set; } = D.AptitudeNeutral;
        public double AptitudeSlopePerPoint { get; set; } = D.AptitudeSlopePerPoint;
        public double AptitudeSlopeBelowNeutral { get; set; } = D.AptitudeSlopeBelowNeutral;
        public double AptitudeFactorMin { get; set; } = D.AptitudeFactorMin;
        public double AptitudeFactorMax { get; set; } = D.AptitudeFactorMax;
        // 打球のバウンド（Issue #63 / OPEN-QUESTIONS Q14）
        public double BounceRestitution { get; set; } = D.BounceRestitution;
        public double BounceFrictionMu { get; set; } = D.BounceFrictionMu;
        public double BounceRollingRetention { get; set; } = D.BounceRollingRetention;
        public double BounceMinLaunchMps { get; set; } = D.BounceMinLaunchMps;
        public double BouncerApexThresholdM { get; set; } = D.BouncerApexThresholdM;
        public double LinerApexRangeRatio { get; set; } = D.LinerApexRangeRatio;
        public double InfielderReachHeightM { get; set; } = D.InfielderReachHeightM;
        public double InfielderFieldingRadiusM { get; set; } = D.InfielderFieldingRadiusM;
        public double InfielderFieldingRadiusSlopeMPerPoint { get; set; } = D.InfielderFieldingRadiusSlopeMPerPoint;
        public double InfielderFieldingRadiusFloorM { get; set; } = D.InfielderFieldingRadiusFloorM;
        public double InfielderFieldingRadiusCapM { get; set; } = D.InfielderFieldingRadiusCapM;
        public double ThirdBaseLineSideReachCutM { get; set; } = D.ThirdBaseLineSideReachCutM;
        public double FirstBaseLineSideReachCutM { get; set; } = D.FirstBaseLineSideReachCutM;
        public double DiveGetUpSeconds { get; set; } = D.DiveGetUpSeconds;
        public double DiveKneelThrowMaxM { get; set; } = D.DiveKneelThrowMaxM;
        public double DiveStrongArmMps { get; set; } = D.DiveStrongArmMps;
        public double DiveMaxReachLeftM { get; set; } = D.DiveMaxReachLeftM;
        public double DiveMinRunMps { get; set; } = D.DiveMinRunMps;
        public double DiveMaxBallHeightM { get; set; } = D.DiveMaxBallHeightM;
        public double InfielderDiveReachM { get; set; } = D.InfielderDiveReachM;
        public double ChopperWaitFactor { get; set; } = D.ChopperWaitFactor;
        public double InfieldInterceptStepSeconds { get; set; } = D.InfieldInterceptStepSeconds;
        public double PitcherFieldingReactionPenaltySeconds { get; set; } = D.PitcherFieldingReactionPenaltySeconds;
        public double InfielderAccelMps2 { get; set; } = D.InfielderAccelMps2;
        public double InfielderLateralSpeedFactor { get; set; } = D.InfielderLateralSpeedFactor;
        public double OutfielderAccelMps2 { get; set; } = D.OutfielderAccelMps2;
        public double OutfielderRetrieveAccelMps2 { get; set; } = D.OutfielderRetrieveAccelMps2;
        public double OutfielderRetrieveTopSpeedFactor { get; set; } = D.OutfielderRetrieveTopSpeedFactor;
        public double OutfielderBackSpeedFactor { get; set; } = D.OutfielderBackSpeedFactor;
        public double FastGrounderReactionThresholdMps { get; set; } = D.FastGrounderReactionThresholdMps;
        public double FastGrounderReactionExtraSecPerMps { get; set; } = D.FastGrounderReactionExtraSecPerMps;
        public double FastGrounderReactionExtraMaxSeconds { get; set; } = D.FastGrounderReactionExtraMaxSeconds;
        public double SoftGrounderReadThresholdMps { get; set; } = D.SoftGrounderReadThresholdMps;
        public double SoftGrounderReadFullMps { get; set; } = D.SoftGrounderReadFullMps;
        public double SoftGrounderReadMaxSeconds { get; set; } = D.SoftGrounderReadMaxSeconds;
        public double SoftGrounderReadFadeFromMps { get; set; } = D.SoftGrounderReadFadeFromMps;
        public double SoftGrounderReadFadeOutMps { get; set; } = D.SoftGrounderReadFadeOutMps;
        public double ChargeSlowBallSpeedMps { get; set; } = D.ChargeSlowBallSpeedMps;
        public double ChargeMaxAdvanceCornerM { get; set; } = D.ChargeMaxAdvanceCornerM;
        public double ChargeMaxAdvanceMiddleM { get; set; } = D.ChargeMaxAdvanceMiddleM;
        public double ChargeThrowPenaltySeconds { get; set; } = D.ChargeThrowPenaltySeconds;
        public double ChargeThrowAccuracyPenalty { get; set; } = D.ChargeThrowAccuracyPenalty;
        public double ChargeThrowSpeedPenalty { get; set; } = D.ChargeThrowSpeedPenalty;
        public double AwayMomentumThrowSpeedPenalty { get; set; } = D.AwayMomentumThrowSpeedPenalty;
        public double InfieldThrowSpeedFactorMin { get; set; } = D.InfieldThrowSpeedFactorMin;
        public double InfieldThrowPostureFullDistanceM { get; set; } = D.InfieldThrowPostureFullDistanceM;
        public double IrregularBounceProb { get; set; } = D.IrregularBounceProb;
        public double IrregularBounceLateralDeg { get; set; } = D.IrregularBounceLateralDeg;
        public double IrregularBounceRestitutionSwing { get; set; } = D.IrregularBounceRestitutionSwing;
        public double ErrorIrregularBonus { get; set; } = D.ErrorIrregularBonus;
        public double CatchErrorLateralSlope { get; set; } = D.CatchErrorLateralSlope;
        public double CatchErrorLateralRefM { get; set; } = D.CatchErrorLateralRefM;
        public double CatchErrorSpeedSlope { get; set; } = D.CatchErrorSpeedSlope;
        public double CatchErrorSpeedRefMps { get; set; } = D.CatchErrorSpeedRefMps;
        public double CatchErrorRangeFactorMin { get; set; } = D.CatchErrorRangeFactorMin;
        public double CatchErrorRangeFactorMax { get; set; } = D.CatchErrorRangeFactorMax;
        public double LineDriveReachHeightM { get; set; } = D.LineDriveReachHeightM;
        public double LineDriveScanStepSeconds { get; set; } = D.LineDriveScanStepSeconds;
        public double InfieldDescendingCatchHeightM { get; set; } = D.InfieldDescendingCatchHeightM;

        public FieldingCoefficients ToModel() => new()
        {
            FlyApexThresholdM = FlyApexThresholdM,
            CatchReachFactor = CatchReachFactor,
            OutfieldCatchReachFactor = OutfieldCatchReachFactor,
            OutfielderPriorityBackM = OutfielderPriorityBackM,
            FlyMixupBaseProb = FlyMixupBaseProb,
            FlyMixupCatchingSlope = FlyMixupCatchingSlope,
            FlyMixupMinProb = FlyMixupMinProb,
            FlyMixupMaxProb = FlyMixupMaxProb,
            FlyMixupInfieldMult = FlyMixupInfieldMult,
            FlyMixupReachGapSeconds = FlyMixupReachGapSeconds,
            FlyMixupMinHangSeconds = FlyMixupMinHangSeconds,
            FlyMixupHesitateSeconds = FlyMixupHesitateSeconds,
            InfieldFlyMinHangSeconds = InfieldFlyMinHangSeconds,
            InfieldFlyMinMarginSeconds = InfieldFlyMinMarginSeconds,
            InfieldFlyMaxRunM = InfieldFlyMaxRunM,
            InfieldFlyCallDelaySeconds = InfieldFlyCallDelaySeconds,
            WallCatchZoneM = WallCatchZoneM,
            WallCatchPenaltySeconds = WallCatchPenaltySeconds,
            ThrowTransferSeconds = ThrowTransferSeconds,
            ThrowTransferFieldingSlope = ThrowTransferFieldingSlope,
            ThrowTransferFactorMin = ThrowTransferFactorMin,
            InfieldPlayOverheadSeconds = InfieldPlayOverheadSeconds,
            RunnerReactionSeconds = RunnerReactionSeconds,
            LeftBatterFirstStepBonusSeconds = LeftBatterFirstStepBonusSeconds,
            InfieldDepthM = InfieldDepthM,
            ForceOutMarginSeconds = ForceOutMarginSeconds,
            InfieldHandleJitterMeanSeconds = InfieldHandleJitterMeanSeconds,
            InfieldHandleJitterMaxFactor = InfieldHandleJitterMaxFactor,
            InfieldTransferFieldingSlope = InfieldTransferFieldingSlope,
            InfieldTransferFactorMin = InfieldTransferFactorMin,
            RunningThrowMinAdvanceM = RunningThrowMinAdvanceM,
            RunningThrowTransferFieldingSlope = RunningThrowTransferFieldingSlope,
            RunningThrowTransferFactorMin = RunningThrowTransferFactorMin,
            BareHandMaxBallSpeedMps = BareHandMaxBallSpeedMps,
            BareHandTransferSavingSeconds = BareHandTransferSavingSeconds,
            InfieldHandleJitterFieldingSlope = InfieldHandleJitterFieldingSlope,
            InfieldHandleJitterFactorMin = InfieldHandleJitterFactorMin,
            BobbleErrorMinJitterSeconds = BobbleErrorMinJitterSeconds,
            CatchCloseCallMarginSeconds = CatchCloseCallMarginSeconds,
            ErrorBaseProb = ErrorBaseProb,
            ErrorCatchingSlope = ErrorCatchingSlope,
            ErrorCatchingSlopeStrong = ErrorCatchingSlopeStrong,
            ErrorMinProb = ErrorMinProb,
            ErrorMaxProb = ErrorMaxProb,
            FlyErrorBaseProb = FlyErrorBaseProb,
            FlyErrorRoutineMarginSeconds = FlyErrorRoutineMarginSeconds,
            ThrowErrorBaseProb = ThrowErrorBaseProb,
            ThrowErrorAccuracySlope = ThrowErrorAccuracySlope,
            ThrowScatterLateralSecPerCm = ThrowScatterLateralSecPerCm,
            ThrowScatterHighSecPerCm = ThrowScatterHighSecPerCm,
            ThrowScatterShortHopSecPerCm = ThrowScatterShortHopSecPerCm,
            ThrowScatterCatchingReliefSlope = ThrowScatterCatchingReliefSlope,
            ThrowScatterCatchingReliefMinFactor = ThrowScatterCatchingReliefMinFactor,
            ReceiveErrorBaseProb = ReceiveErrorBaseProb,
            WildThrowScatterSigmaM = WildThrowScatterSigmaM,
            RecoveryReactionSeconds = RecoveryReactionSeconds,
            CatchFumbleScatterSigmaM = CatchFumbleScatterSigmaM,
            CatchFumblePickupSeconds = CatchFumblePickupSeconds,
            CatchErrorFieldingSlope = CatchErrorFieldingSlope,
            CatchErrorFieldingFactorMin = CatchErrorFieldingFactorMin,
            FoulFlyShare = FoulFlyShare,
            FoulFlyLaunchMeanDeg = FoulFlyLaunchMeanDeg,
            FoulFlyLaunchSigmaDeg = FoulFlyLaunchSigmaDeg,
            FoulFlyExitMeanKmh = FoulFlyExitMeanKmh,
            FoulFlyExitSigmaKmh = FoulFlyExitSigmaKmh,
            FoulFlyBearingMinDeg = FoulFlyBearingMinDeg,
            FoulFlyBearingMaxDeg = FoulFlyBearingMaxDeg,
            FoulViewChaseSeconds = FoulViewChaseSeconds,
            FoulViewPoleMarginDeg = FoulViewPoleMarginDeg,
            FoulViewLineDeg = FoulViewLineDeg,
            TunnelShareProb = TunnelShareProb,
            TunnelShareZeroLateralM = TunnelShareZeroLateralM,
            CatchReachFieldingSlope = CatchReachFieldingSlope,
            CatchReachCapSeconds = CatchReachCapSeconds,
            RollDecelMps2 = RollDecelMps2,
            OutfieldRollAirDragPerM = OutfieldRollAirDragPerM,
            RollRetentionFlat = RollRetentionFlat,
            RollRetentionSteep = RollRetentionSteep,
            FenceCaromSeconds = FenceCaromSeconds,
            FenceCaromRampSeconds = FenceCaromRampSeconds,
            FenceRestitution = FenceRestitution,
            OutfieldPickupSeconds = OutfieldPickupSeconds,
            OutfieldFumbleBaseProb = OutfieldFumbleBaseProb,
            OutfieldFumbleCatchingSlope = OutfieldFumbleCatchingSlope,
            OutfieldFumbleCatchingSlopeStrong = OutfieldFumbleCatchingSlopeStrong,
            OutfieldFumbleSpeedRefMps = OutfieldFumbleSpeedRefMps,
            OutfieldFumbleDelayMeanSeconds = OutfieldFumbleDelayMeanSeconds,
            OutfieldFumbleDelayMaxFactor = OutfieldFumbleDelayMaxFactor,
            ThrowDistanceDragPerM = ThrowDistanceDragPerM,
            RunningTopSpeedFactor = RunningTopSpeedFactor,
            BaseTurnSeconds = BaseTurnSeconds,
            ExtraBaseMarginSeconds = ExtraBaseMarginSeconds,
            SecondBaseMarginSeconds = SecondBaseMarginSeconds,
            AptitudeNeutral = AptitudeNeutral,
            AptitudeSlopePerPoint = AptitudeSlopePerPoint,
            AptitudeSlopeBelowNeutral = AptitudeSlopeBelowNeutral,
            AptitudeFactorMin = AptitudeFactorMin,
            AptitudeFactorMax = AptitudeFactorMax,
            BounceRestitution = BounceRestitution,
            BounceFrictionMu = BounceFrictionMu,
            BounceRollingRetention = BounceRollingRetention,
            BounceMinLaunchMps = BounceMinLaunchMps,
            BouncerApexThresholdM = BouncerApexThresholdM,
            LinerApexRangeRatio = LinerApexRangeRatio,
            InfielderReachHeightM = InfielderReachHeightM,
            InfielderFieldingRadiusM = InfielderFieldingRadiusM,
            InfielderFieldingRadiusSlopeMPerPoint = InfielderFieldingRadiusSlopeMPerPoint,
            InfielderFieldingRadiusFloorM = InfielderFieldingRadiusFloorM,
            InfielderFieldingRadiusCapM = InfielderFieldingRadiusCapM,
            ThirdBaseLineSideReachCutM = ThirdBaseLineSideReachCutM,
            FirstBaseLineSideReachCutM = FirstBaseLineSideReachCutM,
            DiveGetUpSeconds = DiveGetUpSeconds,
            DiveKneelThrowMaxM = DiveKneelThrowMaxM,
            DiveStrongArmMps = DiveStrongArmMps,
            DiveMaxReachLeftM = DiveMaxReachLeftM,
            DiveMinRunMps = DiveMinRunMps,
            DiveMaxBallHeightM = DiveMaxBallHeightM,
            InfielderDiveReachM = InfielderDiveReachM,
            ChopperWaitFactor = ChopperWaitFactor,
            InfieldInterceptStepSeconds = InfieldInterceptStepSeconds,
            PitcherFieldingReactionPenaltySeconds = PitcherFieldingReactionPenaltySeconds,
            InfielderAccelMps2 = InfielderAccelMps2,
            InfielderLateralSpeedFactor = InfielderLateralSpeedFactor,
            OutfielderAccelMps2 = OutfielderAccelMps2,
            OutfielderRetrieveAccelMps2 = OutfielderRetrieveAccelMps2,
            OutfielderRetrieveTopSpeedFactor = OutfielderRetrieveTopSpeedFactor,
            OutfielderBackSpeedFactor = OutfielderBackSpeedFactor,
            FastGrounderReactionThresholdMps = FastGrounderReactionThresholdMps,
            FastGrounderReactionExtraSecPerMps = FastGrounderReactionExtraSecPerMps,
            FastGrounderReactionExtraMaxSeconds = FastGrounderReactionExtraMaxSeconds,
            SoftGrounderReadThresholdMps = SoftGrounderReadThresholdMps,
            SoftGrounderReadFullMps = SoftGrounderReadFullMps,
            SoftGrounderReadMaxSeconds = SoftGrounderReadMaxSeconds,
            SoftGrounderReadFadeFromMps = SoftGrounderReadFadeFromMps,
            SoftGrounderReadFadeOutMps = SoftGrounderReadFadeOutMps,
            ChargeSlowBallSpeedMps = ChargeSlowBallSpeedMps,
            ChargeMaxAdvanceCornerM = ChargeMaxAdvanceCornerM,
            ChargeMaxAdvanceMiddleM = ChargeMaxAdvanceMiddleM,
            ChargeThrowPenaltySeconds = ChargeThrowPenaltySeconds,
            ChargeThrowAccuracyPenalty = ChargeThrowAccuracyPenalty,
            ChargeThrowSpeedPenalty = ChargeThrowSpeedPenalty,
            AwayMomentumThrowSpeedPenalty = AwayMomentumThrowSpeedPenalty,
            InfieldThrowSpeedFactorMin = InfieldThrowSpeedFactorMin,
            InfieldThrowPostureFullDistanceM = InfieldThrowPostureFullDistanceM,
            IrregularBounceProb = IrregularBounceProb,
            IrregularBounceLateralDeg = IrregularBounceLateralDeg,
            IrregularBounceRestitutionSwing = IrregularBounceRestitutionSwing,
            ErrorIrregularBonus = ErrorIrregularBonus,
            CatchErrorLateralSlope = CatchErrorLateralSlope,
            CatchErrorLateralRefM = CatchErrorLateralRefM,
            CatchErrorSpeedSlope = CatchErrorSpeedSlope,
            CatchErrorSpeedRefMps = CatchErrorSpeedRefMps,
            CatchErrorRangeFactorMin = CatchErrorRangeFactorMin,
            CatchErrorRangeFactorMax = CatchErrorRangeFactorMax,
            LineDriveReachHeightM = LineDriveReachHeightM,
            LineDriveScanStepSeconds = LineDriveScanStepSeconds,
            InfieldDescendingCatchHeightM = InfieldDescendingCatchHeightM,
        };
    }

    private sealed class BaserunningDto
    {
        private static readonly BaserunningCoefficients D = new();
        public double FirstToThirdOnSingle { get; set; } = D.FirstToThirdOnSingle;
        public double SecondToHomeOnSingle { get; set; } = D.SecondToHomeOnSingle;
        public double FirstToHomeOnDouble { get; set; } = D.FirstToHomeOnDouble;
        public double SpeedSlope { get; set; } = D.SpeedSlope;
        public double SacFlyScoreProb { get; set; } = D.SacFlyScoreProb;
        public double ProductiveOutAdvanceProb { get; set; } = D.ProductiveOutAdvanceProb;
        public double DoublePlayProb { get; set; } = D.DoublePlayProb;
        public double FieldersChoiceProb { get; set; } = D.FieldersChoiceProb;
        public double ErrorExtraAdvanceProb { get; set; } = D.ErrorExtraAdvanceProb;
        public double ErrorExtraAdvanceAccuracySlope { get; set; } = D.ErrorExtraAdvanceAccuracySlope;
        public double DropThirdStrikeReachProb { get; set; } = D.DropThirdStrikeReachProb;
        public double DropThirdStrikeCatchingSlope { get; set; } = D.DropThirdStrikeCatchingSlope;
        // 暴投・パスボール（design-14 P2-8, 設計書15 Phase D-3）
        public double WildPitchProb { get; set; } = D.WildPitchProb;
        public double WildPitchControlSlope { get; set; } = D.WildPitchControlSlope;
        public double PassedBallProb { get; set; } = D.PassedBallProb;
        public double PassedBallCatchingSlope { get; set; } = D.PassedBallCatchingSlope;
        // 暴投・捕逸・振り逃げの着弾コースゲート（issue #525）
        // YAML の鍵は battery_miss_low_y_m（単位付き）。DTO 名が BatteryMissLowY だと battery_miss_low_y に束縛され
        // 黙って既定が使われていた（CoefficientsYamlKeysAreBoundTests で検出・2026-08-18）。
        public double BatteryMissLowYM { get; set; } = D.BatteryMissLowY;
        public double BatteryMissOutsideM { get; set; } = D.BatteryMissOutsideM;
        // 盗塁（設計書02 §4.2）
        public double StealLeadDistanceM { get; set; } = D.StealLeadDistanceM;
        public double StealHeldAtFirstLeadReductionM { get; set; } = D.StealHeldAtFirstLeadReductionM;
        public double CatchThrowDistanceM { get; set; } = D.CatchThrowDistanceM;
        public double StealReactionIntercept { get; set; } = D.StealReactionIntercept;
        public double StealReactionSlope { get; set; } = D.StealReactionSlope;
        public double StealStartDelayFloorSeconds { get; set; } = D.StealStartDelayFloorSeconds;
        public double StealJumpCreditSeconds { get; set; } = D.StealJumpCreditSeconds;
        public double PitcherQuickSeconds { get; set; } = D.PitcherQuickSeconds;
        public double PopTransferSeconds { get; set; } = D.PopTransferSeconds;
        public double CatcherPopRiseSeconds { get; set; } = D.CatcherPopRiseSeconds;
        public double TransferFieldingSlope { get; set; } = D.TransferFieldingSlope;
        public double TransferFactorMin { get; set; } = D.TransferFactorMin;
        public double TagSeconds { get; set; } = D.TagSeconds;
        public double StealMarginScale { get; set; } = D.StealMarginScale;
        public double StealSuccessBias { get; set; } = D.StealSuccessBias;
        public double CatchThrowToThirdDistanceM { get; set; } = D.CatchThrowToThirdDistanceM;
        public double StealThirdLeadM { get; set; } = D.StealThirdLeadM;
        public double StealHomeDistanceM { get; set; } = D.StealHomeDistanceM;
        public double DoubleStealThirdBreakProb { get; set; } = D.DoubleStealThirdBreakProb;
        // 送球の逸れ（捕手の盗塁送球, issue #841）
        public double StealThrowMissAngleDeg { get; set; } = D.StealThrowMissAngleDeg;
        public double StealThrowScatterLateralSecPerCm { get; set; } = D.StealThrowScatterLateralSecPerCm;
        public double StealThrowScatterHighSecPerCm { get; set; } = D.StealThrowScatterHighSecPerCm;
        public double StealThrowScatterShortHopSecPerCm { get; set; } = D.StealThrowScatterShortHopSecPerCm;
        public double StealThrowScatterCatchingReliefSlope { get; set; } = D.StealThrowScatterCatchingReliefSlope;
        public double StealThrowScatterCatchingReliefMinFactor { get; set; } = D.StealThrowScatterCatchingReliefMinFactor;
        public double StealThrowWildThresholdCm { get; set; } = D.StealThrowWildThresholdCm;
        // バント（設計書02 §4.3）
        public double BuntBase { get; set; } = D.BuntBase;
        public double BuntSkillSlope { get; set; } = D.BuntSkillSlope;
        public double BuntVelocityRefKmh { get; set; } = D.BuntVelocityRefKmh;
        public double BuntVelocityPenaltyPerKmh { get; set; } = D.BuntVelocityPenaltyPerKmh;
        public double BuntMissShare { get; set; } = D.BuntMissShare;
        public double BuntFoulShare { get; set; } = D.BuntFoulShare;
        public double BuntFoulSkillSlope { get; set; } = D.BuntFoulSkillSlope;
        public double BuntFoulFloor { get; set; } = D.BuntFoulFloor;
        public double BuntPopShare { get; set; } = D.BuntPopShare;
        public double BuntMisrollFoulShare { get; set; } = D.BuntMisrollFoulShare;
        public double BuntBaseDistanceM { get; set; } = D.BuntBaseDistanceM;
        public double SacrificeBuntSquareDelaySeconds { get; set; } = D.SacrificeBuntSquareDelaySeconds;
        public double SafetyBuntSquareDelaySeconds { get; set; } = D.SafetyBuntSquareDelaySeconds;
        public double BuntInfieldHitTimeScale { get; set; } = D.BuntInfieldHitTimeScale;
        // バント: ボール球見送り（issue bunt-no-take-on-ball-pitches）
        public double BuntTakeBase { get; set; } = D.BuntTakeBase;
        public double BuntTakeDistanceSlope { get; set; } = D.BuntTakeDistanceSlope;
        public double BuntTakeDisciplineSlope { get; set; } = D.BuntTakeDisciplineSlope;
        public double BuntTakeCap { get; set; } = D.BuntTakeCap;
        // バント: コース補正・技術/球速/球威連動の失敗率（issue bunt-no-take-on-ball-pitches）
        public double BuntCourseSlope { get; set; } = D.BuntCourseSlope;
        public double BuntStuffRefValue { get; set; } = D.BuntStuffRefValue;
        public double BuntMissSkillSlope { get; set; } = D.BuntMissSkillSlope;
        public double BuntMissVelocitySlope { get; set; } = D.BuntMissVelocitySlope;
        public double BuntMissStuffSlope { get; set; } = D.BuntMissStuffSlope;
        public double BuntMissFloor { get; set; } = D.BuntMissFloor;
        public double BuntPopSkillSlope { get; set; } = D.BuntPopSkillSlope;
        public double BuntPopVelocitySlope { get; set; } = D.BuntPopVelocitySlope;
        public double BuntPopStuffSlope { get; set; } = D.BuntPopStuffSlope;
        public double BuntPopFloor { get; set; } = D.BuntPopFloor;
        // バント: 打球の物理レース（issue #1092）
        public double BuntLaunchQualitySkillSlope { get; set; } = D.BuntLaunchQualitySkillSlope;
        public double BuntLaunchQualityVelocitySlope { get; set; } = D.BuntLaunchQualityVelocitySlope;
        public double BuntLaunchQualityStuffSlope { get; set; } = D.BuntLaunchQualityStuffSlope;
        public double BuntLaunchBearingMinDeg { get; set; } = D.BuntLaunchBearingMinDeg;
        public double BuntLaunchBearingMaxDeg { get; set; } = D.BuntLaunchBearingMaxDeg;
        public double BuntLaunchSpeedMinMps { get; set; } = D.BuntLaunchSpeedMinMps;
        public double BuntLaunchSpeedMaxMps { get; set; } = D.BuntLaunchSpeedMaxMps;
        public double BuntLaunchFirstBaseLineBase { get; set; } = D.BuntLaunchFirstBaseLineBase;
        public double BuntLaunchLeftBatterFirstBaseLineBonus { get; set; } = D.BuntLaunchLeftBatterFirstBaseLineBonus;
        public double BuntPitcherChargeFactor { get; set; } = D.BuntPitcherChargeFactor;
        public double BuntCornerChargeTargetM { get; set; } = D.BuntCornerChargeTargetM;
        public double BuntCornerChargeMaxRunM { get; set; } = D.BuntCornerChargeMaxRunM;
        public double SqueezeHomeSuccessBias { get; set; } = D.SqueezeHomeSuccessBias;
        public double BuntCatcherFieldingReactionPenaltySeconds { get; set; } = D.BuntCatcherFieldingReactionPenaltySeconds;
        public double BuntBarehandPenaltySeconds { get; set; } = D.BuntBarehandPenaltySeconds;
        public double BuntForceOutLeadRunnerSafeThreshold { get; set; } = D.BuntForceOutLeadRunnerSafeThreshold;
        // バント: 小フライの処理野手代表値（issue bunt-no-take-on-ball-pitches。小フライ専用）
        public double BuntFielderThrowSpeedMps { get; set; } = D.BuntFielderThrowSpeedMps;
        public double BuntFielderFieldingLevel { get; set; } = D.BuntFielderFieldingLevel;
        public double BuntForceR1StartDelaySeconds { get; set; } = D.BuntForceR1StartDelaySeconds;
        public double BuntForceR2StartDelaySeconds { get; set; } = D.BuntForceR2StartDelaySeconds;
        public double BuntForceR3StartDelaySeconds { get; set; } = D.BuntForceR3StartDelaySeconds;
        public double BuntPopFieldedZM { get; set; } = D.BuntPopFieldedZM;
        public double BuntPopHangSeconds { get; set; } = D.BuntPopHangSeconds;
        // スクイズ: 三塁走者のスタート（issue bunt-no-take-on-ball-pitches）
        public double SqueezeThirdRunnerStartDelaySeconds { get; set; } = D.SqueezeThirdRunnerStartDelaySeconds;
        public double SqueezeHomeThrowSafeThreshold { get; set; } = D.SqueezeHomeThrowSafeThreshold;
        // 本塁クロスプレー（バックホーム憤死, 設計書12 §3, F2）
        public double HomeRunnerReactionIntercept { get; set; } = D.HomeRunnerReactionIntercept;
        public double HomeRunnerReactionSlope { get; set; } = D.HomeRunnerReactionSlope;
        public double HomeRunnerStartDelayFloorSeconds { get; set; } = D.HomeRunnerStartDelayFloorSeconds;
        public double HomeLeadDistanceM { get; set; } = D.HomeLeadDistanceM;
        public double RunnerTopSpeedFactor { get; set; } = D.RunnerTopSpeedFactor;
        public double RunnerBaseTurnSeconds { get; set; } = D.RunnerBaseTurnSeconds;
        public double OutfieldTransferSeconds { get; set; } = D.OutfieldTransferSeconds;
        public double HomeThrowHoldSeconds { get; set; } = D.HomeThrowHoldSeconds;
        public double GroundSingleSecondRunnerReadSeconds { get; set; } = D.GroundSingleSecondRunnerReadSeconds;
        public double GroundSingleSecondRunnerReadRightSeconds { get; set; } = D.GroundSingleSecondRunnerReadRightSeconds;
        public double RelayTransferSeconds { get; set; } = D.RelayTransferSeconds;
        public double RelayThrowSpeedMps { get; set; } = D.RelayThrowSpeedMps;
        public double CutoffFractionFromHome { get; set; } = D.CutoffFractionFromHome;
        public double HomeThrowDistanceDragPerM { get; set; } = D.HomeThrowDistanceDragPerM;
        // バックホーム悪送球（2026-08-30）
        public double RelayThrowErrorBaseProb { get; set; } = D.RelayThrowErrorBaseProb;
        public double WildThrowAccuracySlope { get; set; } = D.WildThrowAccuracySlope;
        public double ThirdThrowErrorBaseProb { get; set; } = D.ThirdThrowErrorBaseProb;
        public double DoublePlayPivotThrowErrorBaseProb { get; set; } = D.DoublePlayPivotThrowErrorBaseProb;
        public double DoubledOffThrowErrorBaseProb { get; set; } = D.DoubledOffThrowErrorBaseProb;
        public double BuntForceThrowErrorBaseProb { get; set; } = D.BuntForceThrowErrorBaseProb;
        public double WildThrowScatterSigmaM { get; set; } = D.WildThrowScatterSigmaM;
        public double RecoveryReactionSeconds { get; set; } = D.RecoveryReactionSeconds;
        public double RecoverySprintSpeedMps { get; set; } = D.RecoverySprintSpeedMps;
        // 送球の逸れの一般化（issue #858）
        public double ThrowScatterLateralSecPerCm { get; set; } = D.ThrowScatterLateralSecPerCm;
        public double ThrowScatterHighSecPerCm { get; set; } = D.ThrowScatterHighSecPerCm;
        public double ThrowScatterShortHopSecPerCm { get; set; } = D.ThrowScatterShortHopSecPerCm;
        public double ThrowScatterCatchingReliefSlope { get; set; } = D.ThrowScatterCatchingReliefSlope;
        public double ThrowScatterCatchingReliefMinFactor { get; set; } = D.ThrowScatterCatchingReliefMinFactor;
        public double HomeTagSeconds { get; set; } = D.HomeTagSeconds;
        public double HomeThrowMissAngleDeg { get; set; } = D.HomeThrowMissAngleDeg;
        public double HomeTagOnTargetSeconds { get; set; } = D.HomeTagOnTargetSeconds;
        public double HomeTagGloveReachM { get; set; } = D.HomeTagGloveReachM;
        public double HomeTagReachSeconds { get; set; } = D.HomeTagReachSeconds;
        public double HomeTagReturnMps { get; set; } = D.HomeTagReturnMps;
        public double HomeTagThirdSideFactor { get; set; } = D.HomeTagThirdSideFactor;
        public double HomeTagHighSecPerCm { get; set; } = D.HomeTagHighSecPerCm;
        public double HomeTagLowSecPerCm { get; set; } = D.HomeTagLowSecPerCm;
        public double HomeMarginScale { get; set; } = D.HomeMarginScale;
        public double HomeSuccessBias { get; set; } = D.HomeSuccessBias;
        public double OutfieldHomeSuccessBias { get; set; } = D.OutfieldHomeSuccessBias;
        public double HomeGrounderStartDelaySeconds { get; set; } = D.HomeGrounderStartDelaySeconds;
        public double HomeGrounderNormalDepthStartDelaySeconds { get; set; } = D.HomeGrounderNormalDepthStartDelaySeconds;
        public double NormalDepthHomeThrowMaxRunnerSuccess { get; set; } = D.NormalDepthHomeThrowMaxRunnerSuccess;
        // 本塁でのダブルタッチアウト（issue #984, OPEN-QUESTIONS Q27選択肢2）
        public double HomeDoubleTagSeconds { get; set; } = D.HomeDoubleTagSeconds;
        public double HomeDoubleTagSuccessBias { get; set; } = D.HomeDoubleTagSuccessBias;
        // 三塁への進塁レース（単打の一塁→三塁, Issue #89）
        public double ThirdTagSeconds { get; set; } = D.ThirdTagSeconds;
        public double ThirdMarginScale { get; set; } = D.ThirdMarginScale;
        public double ThirdSuccessBias { get; set; } = D.ThirdSuccessBias;
        public double OutfieldThirdSuccessBias { get; set; } = D.OutfieldThirdSuccessBias;
        public double FirstToThirdJumpSeconds { get; set; } = D.FirstToThirdJumpSeconds;
        // ゴロ凡打の進塁打レース（二塁→三塁, Issue #318）
        public double GrounderAdvanceStartDelaySeconds { get; set; } = D.GrounderAdvanceStartDelaySeconds;
        public double AdvanceTagSeconds { get; set; } = D.AdvanceTagSeconds;
        public double AdvanceMarginScale { get; set; } = D.AdvanceMarginScale;
        public double AdvanceSuccessBias { get; set; } = D.AdvanceSuccessBias;
        public double AdvanceRelayTransferSeconds { get; set; } = D.AdvanceRelayTransferSeconds;
        // 併殺の物理レース（内野ゴロ×一塁走者, Issue #369）
        public double DoublePlayR1StartDelaySeconds { get; set; } = D.DoublePlayR1StartDelaySeconds;
        public double SecondForceTagSeconds { get; set; } = D.SecondForceTagSeconds;
        public double SecondForceMarginScale { get; set; } = D.SecondForceMarginScale;
        public double SecondForceSuccessBias { get; set; } = D.SecondForceSuccessBias;
        public double DoublePlayForceMaxRunnerSuccess { get; set; } = D.DoublePlayForceMaxRunnerSuccess;
        public double DoublePlayAttemptMinRelaySuccess { get; set; } = D.DoublePlayAttemptMinRelaySuccess;
        public double DoublePlayForceOnlyMaxRunnerSuccess { get; set; } = D.DoublePlayForceOnlyMaxRunnerSuccess;
        public double DoublePlayRelayMaxLateSeconds { get; set; } = D.DoublePlayRelayMaxLateSeconds;
        public double DoublePlayPivotTransferSeconds { get; set; } = D.DoublePlayPivotTransferSeconds;
        public double DoublePlayPivotTransferFieldingSlope { get; set; } = D.DoublePlayPivotTransferFieldingSlope;
        public double DoublePlayPivotTransferFactorMin { get; set; } = D.DoublePlayPivotTransferFactorMin;
        public double DoublePlayRelayMarginScale { get; set; } = D.DoublePlayRelayMarginScale;
        public double DoublePlayRelayBias { get; set; } = D.DoublePlayRelayBias;
        // 併殺の代替ルート（三塁/本塁の自己フォース, Q31）
        public double ThirdForceTagSeconds { get; set; } = D.ThirdForceTagSeconds;
        public double ThirdForceMarginScale { get; set; } = D.ThirdForceMarginScale;
        public double ThirdForceSuccessBias { get; set; } = D.ThirdForceSuccessBias;
        public double HomeForceTagSeconds { get; set; } = D.HomeForceTagSeconds;
        public double HomeForceMarginScale { get; set; } = D.HomeForceMarginScale;
        public double HomeForceSuccessBias { get; set; } = D.HomeForceSuccessBias;
        public double DoublePlaySelfForceRelayTransferSeconds { get; set; } = D.DoublePlaySelfForceRelayTransferSeconds;
        public double SelfForceFielderSprintSpeedMps { get; set; } = D.SelfForceFielderSprintSpeedMps;
        public double StepThrowReleaseSeconds { get; set; } = D.StepThrowReleaseSeconds;
        public double StepThrowTurnBackReleaseSeconds { get; set; } = D.StepThrowTurnBackReleaseSeconds;
        public double StepThrowMinHoldSeconds { get; set; } = D.StepThrowMinHoldSeconds;
        public double SelfForceFielderAccelMps2 { get; set; } = D.SelfForceFielderAccelMps2;
        public double SelfForceRunUpRetention { get; set; } = D.SelfForceRunUpRetention;
        // 併殺の代替ルート（一塁手の自己フォース→二塁タッチ, issue 3-6-tag-double-play）
        public double FirstForceTagSeconds { get; set; } = D.FirstForceTagSeconds;
        public double FirstForceMarginScale { get; set; } = D.FirstForceMarginScale;
        public double FirstForceSuccessBias { get; set; } = D.FirstForceSuccessBias;
        public double SecondTagSeconds { get; set; } = D.SecondTagSeconds;
        public double SecondTagMarginScale { get; set; } = D.SecondTagMarginScale;
        public double SecondTagSuccessBias { get; set; } = D.SecondTagSuccessBias;
        // 犠飛のタッチアップ（Issue #90）
        public double TagUpMarginScale { get; set; } = D.TagUpMarginScale;
        public double TagUpSuccessBias { get; set; } = D.TagUpSuccessBias;
        public double TagUpOutfieldSuccessBias { get; set; } = D.TagUpOutfieldSuccessBias;
        // 犠飛以外のタッチアップ（一塁→二塁 / 二塁→三塁, design-14 P3-11）
        public double TagUpThirdSuccessBias { get; set; } = D.TagUpThirdSuccessBias;
        public double TagUpSecondSuccessBias { get; set; } = D.TagUpSecondSuccessBias;
        public double CloseCallMarginSeconds { get; set; } = D.CloseCallMarginSeconds;
        // ライナー併殺（設計書12 §4, G2）
        public double LinerBreakReactionSeconds { get; set; } = D.LinerBreakReactionSeconds;
        public double LinerCommitCapSeconds { get; set; } = D.LinerCommitCapSeconds;
        public double ContactPlayLinerMaxSeconds { get; set; } = D.ContactPlayLinerMaxSeconds;
        public double ContactPlayStartDelaySeconds { get; set; } = D.ContactPlayStartDelaySeconds;
        public double LinerReferenceSprintSpeedMps { get; set; } = D.LinerReferenceSprintSpeedMps;
        public double DoubledOffReverseSeconds { get; set; } = D.DoubledOffReverseSeconds;
        public double DoubledOffTransferSeconds { get; set; } = D.DoubledOffTransferSeconds;
        public double DoubledOffTagSeconds { get; set; } = D.DoubledOffTagSeconds;
        public double DoubledOffMarginScale { get; set; } = D.DoubledOffMarginScale;
        public double DoubledOffSuccessBias { get; set; } = D.DoubledOffSuccessBias;
        public double StealBreakExtraLeadM { get; set; } = D.StealBreakExtraLeadM;
        public double StealBreakGrounderStartDelaySeconds { get; set; } = D.StealBreakGrounderStartDelaySeconds;
        public double DoubledOffRetreatSpeedMps { get; set; } = D.DoubledOffRetreatSpeedMps;
        // フライの読み（issue #1130）
        public double FlyReadScaleSeconds { get; set; } = D.FlyReadScaleSeconds;
        public double FlyReadGoBiasSeconds { get; set; } = D.FlyReadGoBiasSeconds;
        public double FlyReadAbilitySlope { get; set; } = D.FlyReadAbilitySlope;
        public double FlyReadScaleMinFactor { get; set; } = D.FlyReadScaleMinFactor;
        public double FlyReadCertainProbability { get; set; } = D.FlyReadCertainProbability;
        public double FlyReadResumeSeconds { get; set; } = D.FlyReadResumeSeconds;
        public double FlyReadSureShare { get; set; } = D.FlyReadSureShare;
        public double FlyHalfwayRetreatSpeedMps { get; set; } = D.FlyHalfwayRetreatSpeedMps;
        public double FlyHalfwayLeadM { get; set; } = D.FlyHalfwayLeadM;
        public double FlyHalfwaySafetySeconds { get; set; } = D.FlyHalfwaySafetySeconds;
        public double FlyHalfwayMinRangeM { get; set; } = D.FlyHalfwayMinRangeM;
        public double OutfieldForceSecondMarginScale { get; set; } = D.OutfieldForceSecondMarginScale;
        public double OutfieldForceSecondSuccessBias { get; set; } = D.OutfieldForceSecondSuccessBias;
        public double OutfieldForceSecondMaxRunnerSuccess { get; set; } = D.OutfieldForceSecondMaxRunnerSuccess;
        // 守備の読み/ピッチアウト（設計書09 §1, 設計書12 §5, G3）
        public double StealExpectednessIntercept { get; set; } = D.StealExpectednessIntercept;
        public double StealExpectednessStealSlope { get; set; } = D.StealExpectednessStealSlope;
        public double GambleUnexpectednessReduction { get; set; } = D.GambleUnexpectednessReduction;
        public double StealReadIntercept { get; set; } = D.StealReadIntercept;
        public double StealReadCatcherLeadSlope { get; set; } = D.StealReadCatcherLeadSlope;
        public double StealReadPitcherSenseSlope { get; set; } = D.StealReadPitcherSenseSlope;
        public double MaxPitchoutProb { get; set; } = D.MaxPitchoutProb;
        public double PitchoutDefenseBonusSeconds { get; set; } = D.PitchoutDefenseBonusSeconds;
        public double GamblePitchoutExtraBonusSeconds { get; set; } = D.GamblePitchoutExtraBonusSeconds;
        public double GambleJumpBonusSeconds { get; set; } = D.GambleJumpBonusSeconds;
        public double StealGambleStartDelayFloorSeconds { get; set; } = D.StealGambleStartDelayFloorSeconds;

        public BaserunningCoefficients ToModel() => new()
        {
            FirstToThirdOnSingle = FirstToThirdOnSingle,
            SecondToHomeOnSingle = SecondToHomeOnSingle,
            FirstToHomeOnDouble = FirstToHomeOnDouble,
            SpeedSlope = SpeedSlope,
            SacFlyScoreProb = SacFlyScoreProb,
            ProductiveOutAdvanceProb = ProductiveOutAdvanceProb,
            DoublePlayProb = DoublePlayProb,
            FieldersChoiceProb = FieldersChoiceProb,
            ErrorExtraAdvanceProb = ErrorExtraAdvanceProb,
            ErrorExtraAdvanceAccuracySlope = ErrorExtraAdvanceAccuracySlope,
            DropThirdStrikeReachProb = DropThirdStrikeReachProb,
            DropThirdStrikeCatchingSlope = DropThirdStrikeCatchingSlope,
            WildPitchProb = WildPitchProb,
            WildPitchControlSlope = WildPitchControlSlope,
            PassedBallProb = PassedBallProb,
            PassedBallCatchingSlope = PassedBallCatchingSlope,
            BatteryMissLowY = BatteryMissLowYM,
            BatteryMissOutsideM = BatteryMissOutsideM,
            StealLeadDistanceM = StealLeadDistanceM,
            StealHeldAtFirstLeadReductionM = StealHeldAtFirstLeadReductionM,
            CatchThrowDistanceM = CatchThrowDistanceM,
            StealReactionIntercept = StealReactionIntercept,
            StealReactionSlope = StealReactionSlope,
            StealStartDelayFloorSeconds = StealStartDelayFloorSeconds,
            StealJumpCreditSeconds = StealJumpCreditSeconds,
            PitcherQuickSeconds = PitcherQuickSeconds,
            PopTransferSeconds = PopTransferSeconds,
            CatcherPopRiseSeconds = CatcherPopRiseSeconds,
            TransferFieldingSlope = TransferFieldingSlope,
            TransferFactorMin = TransferFactorMin,
            TagSeconds = TagSeconds,
            StealMarginScale = StealMarginScale,
            StealSuccessBias = StealSuccessBias,
            CatchThrowToThirdDistanceM = CatchThrowToThirdDistanceM,
            StealThirdLeadM = StealThirdLeadM,
            StealHomeDistanceM = StealHomeDistanceM,
            DoubleStealThirdBreakProb = DoubleStealThirdBreakProb,
            StealThrowMissAngleDeg = StealThrowMissAngleDeg,
            StealThrowScatterLateralSecPerCm = StealThrowScatterLateralSecPerCm,
            StealThrowScatterHighSecPerCm = StealThrowScatterHighSecPerCm,
            StealThrowScatterShortHopSecPerCm = StealThrowScatterShortHopSecPerCm,
            StealThrowScatterCatchingReliefSlope = StealThrowScatterCatchingReliefSlope,
            StealThrowScatterCatchingReliefMinFactor = StealThrowScatterCatchingReliefMinFactor,
            StealThrowWildThresholdCm = StealThrowWildThresholdCm,
            BuntBase = BuntBase,
            BuntSkillSlope = BuntSkillSlope,
            BuntVelocityRefKmh = BuntVelocityRefKmh,
            BuntVelocityPenaltyPerKmh = BuntVelocityPenaltyPerKmh,
            BuntMissShare = BuntMissShare,
            BuntFoulShare = BuntFoulShare,
            BuntFoulSkillSlope = BuntFoulSkillSlope,
            BuntFoulFloor = BuntFoulFloor,
            BuntPopShare = BuntPopShare,
            BuntMisrollFoulShare = BuntMisrollFoulShare,
            BuntBaseDistanceM = BuntBaseDistanceM,
            SacrificeBuntSquareDelaySeconds = SacrificeBuntSquareDelaySeconds,
            SafetyBuntSquareDelaySeconds = SafetyBuntSquareDelaySeconds,
            BuntInfieldHitTimeScale = BuntInfieldHitTimeScale,
            BuntTakeBase = BuntTakeBase,
            BuntTakeDistanceSlope = BuntTakeDistanceSlope,
            BuntTakeDisciplineSlope = BuntTakeDisciplineSlope,
            BuntTakeCap = BuntTakeCap,
            BuntCourseSlope = BuntCourseSlope,
            BuntStuffRefValue = BuntStuffRefValue,
            BuntMissSkillSlope = BuntMissSkillSlope,
            BuntMissVelocitySlope = BuntMissVelocitySlope,
            BuntMissStuffSlope = BuntMissStuffSlope,
            BuntMissFloor = BuntMissFloor,
            BuntPopSkillSlope = BuntPopSkillSlope,
            BuntPopVelocitySlope = BuntPopVelocitySlope,
            BuntPopStuffSlope = BuntPopStuffSlope,
            BuntPopFloor = BuntPopFloor,
            BuntLaunchQualitySkillSlope = BuntLaunchQualitySkillSlope,
            BuntLaunchQualityVelocitySlope = BuntLaunchQualityVelocitySlope,
            BuntLaunchQualityStuffSlope = BuntLaunchQualityStuffSlope,
            BuntLaunchBearingMinDeg = BuntLaunchBearingMinDeg,
            BuntLaunchBearingMaxDeg = BuntLaunchBearingMaxDeg,
            BuntLaunchSpeedMinMps = BuntLaunchSpeedMinMps,
            BuntLaunchSpeedMaxMps = BuntLaunchSpeedMaxMps,
            BuntLaunchFirstBaseLineBase = BuntLaunchFirstBaseLineBase,
            BuntLaunchLeftBatterFirstBaseLineBonus = BuntLaunchLeftBatterFirstBaseLineBonus,
            BuntPitcherChargeFactor = BuntPitcherChargeFactor,
            BuntCornerChargeTargetM = BuntCornerChargeTargetM,
            BuntCornerChargeMaxRunM = BuntCornerChargeMaxRunM,
            SqueezeHomeSuccessBias = SqueezeHomeSuccessBias,
            BuntCatcherFieldingReactionPenaltySeconds = BuntCatcherFieldingReactionPenaltySeconds,
            BuntBarehandPenaltySeconds = BuntBarehandPenaltySeconds,
            BuntForceOutLeadRunnerSafeThreshold = BuntForceOutLeadRunnerSafeThreshold,
            BuntFielderThrowSpeedMps = BuntFielderThrowSpeedMps,
            BuntFielderFieldingLevel = BuntFielderFieldingLevel,
            BuntForceR1StartDelaySeconds = BuntForceR1StartDelaySeconds,
            BuntForceR2StartDelaySeconds = BuntForceR2StartDelaySeconds,
            BuntForceR3StartDelaySeconds = BuntForceR3StartDelaySeconds,
            BuntPopFieldedZM = BuntPopFieldedZM,
            BuntPopHangSeconds = BuntPopHangSeconds,
            SqueezeThirdRunnerStartDelaySeconds = SqueezeThirdRunnerStartDelaySeconds,
            SqueezeHomeThrowSafeThreshold = SqueezeHomeThrowSafeThreshold,
            HomeRunnerReactionIntercept = HomeRunnerReactionIntercept,
            HomeRunnerReactionSlope = HomeRunnerReactionSlope,
            HomeRunnerStartDelayFloorSeconds = HomeRunnerStartDelayFloorSeconds,
            HomeLeadDistanceM = HomeLeadDistanceM,
            RunnerTopSpeedFactor = RunnerTopSpeedFactor,
            RunnerBaseTurnSeconds = RunnerBaseTurnSeconds,
            OutfieldTransferSeconds = OutfieldTransferSeconds,
            HomeThrowHoldSeconds = HomeThrowHoldSeconds,
            GroundSingleSecondRunnerReadSeconds = GroundSingleSecondRunnerReadSeconds,
            GroundSingleSecondRunnerReadRightSeconds = GroundSingleSecondRunnerReadRightSeconds,
            RelayTransferSeconds = RelayTransferSeconds,
            RelayThrowSpeedMps = RelayThrowSpeedMps,
            CutoffFractionFromHome = CutoffFractionFromHome,
            HomeThrowDistanceDragPerM = HomeThrowDistanceDragPerM,
            RelayThrowErrorBaseProb = RelayThrowErrorBaseProb,
            WildThrowAccuracySlope = WildThrowAccuracySlope,
            ThirdThrowErrorBaseProb = ThirdThrowErrorBaseProb,
            DoublePlayPivotThrowErrorBaseProb = DoublePlayPivotThrowErrorBaseProb,
            DoubledOffThrowErrorBaseProb = DoubledOffThrowErrorBaseProb,
            BuntForceThrowErrorBaseProb = BuntForceThrowErrorBaseProb,
            WildThrowScatterSigmaM = WildThrowScatterSigmaM,
            RecoveryReactionSeconds = RecoveryReactionSeconds,
            RecoverySprintSpeedMps = RecoverySprintSpeedMps,
            ThrowScatterLateralSecPerCm = ThrowScatterLateralSecPerCm,
            ThrowScatterHighSecPerCm = ThrowScatterHighSecPerCm,
            ThrowScatterShortHopSecPerCm = ThrowScatterShortHopSecPerCm,
            ThrowScatterCatchingReliefSlope = ThrowScatterCatchingReliefSlope,
            ThrowScatterCatchingReliefMinFactor = ThrowScatterCatchingReliefMinFactor,
            HomeTagSeconds = HomeTagSeconds,
            HomeThrowMissAngleDeg = HomeThrowMissAngleDeg,
            HomeTagOnTargetSeconds = HomeTagOnTargetSeconds,
            HomeTagGloveReachM = HomeTagGloveReachM,
            HomeTagReachSeconds = HomeTagReachSeconds,
            HomeTagReturnMps = HomeTagReturnMps,
            HomeTagThirdSideFactor = HomeTagThirdSideFactor,
            HomeTagHighSecPerCm = HomeTagHighSecPerCm,
            HomeTagLowSecPerCm = HomeTagLowSecPerCm,
            HomeMarginScale = HomeMarginScale,
            HomeSuccessBias = HomeSuccessBias,
            OutfieldHomeSuccessBias = OutfieldHomeSuccessBias,
            HomeGrounderStartDelaySeconds = HomeGrounderStartDelaySeconds,
            HomeGrounderNormalDepthStartDelaySeconds = HomeGrounderNormalDepthStartDelaySeconds,
            NormalDepthHomeThrowMaxRunnerSuccess = NormalDepthHomeThrowMaxRunnerSuccess,
            HomeDoubleTagSeconds = HomeDoubleTagSeconds,
            HomeDoubleTagSuccessBias = HomeDoubleTagSuccessBias,
            ThirdTagSeconds = ThirdTagSeconds,
            ThirdMarginScale = ThirdMarginScale,
            ThirdSuccessBias = ThirdSuccessBias,
            OutfieldThirdSuccessBias = OutfieldThirdSuccessBias,
            FirstToThirdJumpSeconds = FirstToThirdJumpSeconds,
            GrounderAdvanceStartDelaySeconds = GrounderAdvanceStartDelaySeconds,
            AdvanceTagSeconds = AdvanceTagSeconds,
            AdvanceMarginScale = AdvanceMarginScale,
            AdvanceSuccessBias = AdvanceSuccessBias,
            AdvanceRelayTransferSeconds = AdvanceRelayTransferSeconds,
            DoublePlayR1StartDelaySeconds = DoublePlayR1StartDelaySeconds,
            SecondForceTagSeconds = SecondForceTagSeconds,
            SecondForceMarginScale = SecondForceMarginScale,
            SecondForceSuccessBias = SecondForceSuccessBias,
            DoublePlayForceMaxRunnerSuccess = DoublePlayForceMaxRunnerSuccess,
            DoublePlayAttemptMinRelaySuccess = DoublePlayAttemptMinRelaySuccess,
            DoublePlayForceOnlyMaxRunnerSuccess = DoublePlayForceOnlyMaxRunnerSuccess,
            DoublePlayRelayMaxLateSeconds = DoublePlayRelayMaxLateSeconds,
            DoublePlayPivotTransferSeconds = DoublePlayPivotTransferSeconds,
            DoublePlayPivotTransferFieldingSlope = DoublePlayPivotTransferFieldingSlope,
            DoublePlayPivotTransferFactorMin = DoublePlayPivotTransferFactorMin,
            DoublePlayRelayMarginScale = DoublePlayRelayMarginScale,
            DoublePlayRelayBias = DoublePlayRelayBias,
            ThirdForceTagSeconds = ThirdForceTagSeconds,
            ThirdForceMarginScale = ThirdForceMarginScale,
            ThirdForceSuccessBias = ThirdForceSuccessBias,
            HomeForceTagSeconds = HomeForceTagSeconds,
            HomeForceMarginScale = HomeForceMarginScale,
            HomeForceSuccessBias = HomeForceSuccessBias,
            DoublePlaySelfForceRelayTransferSeconds = DoublePlaySelfForceRelayTransferSeconds,
            SelfForceFielderSprintSpeedMps = SelfForceFielderSprintSpeedMps,
            StepThrowReleaseSeconds = StepThrowReleaseSeconds,
            StepThrowTurnBackReleaseSeconds = StepThrowTurnBackReleaseSeconds,
            StepThrowMinHoldSeconds = StepThrowMinHoldSeconds,
            SelfForceFielderAccelMps2 = SelfForceFielderAccelMps2,
            SelfForceRunUpRetention = SelfForceRunUpRetention,
            FirstForceTagSeconds = FirstForceTagSeconds,
            FirstForceMarginScale = FirstForceMarginScale,
            FirstForceSuccessBias = FirstForceSuccessBias,
            SecondTagSeconds = SecondTagSeconds,
            SecondTagMarginScale = SecondTagMarginScale,
            SecondTagSuccessBias = SecondTagSuccessBias,
            TagUpMarginScale = TagUpMarginScale,
            TagUpSuccessBias = TagUpSuccessBias,
            TagUpOutfieldSuccessBias = TagUpOutfieldSuccessBias,
            TagUpThirdSuccessBias = TagUpThirdSuccessBias,
            TagUpSecondSuccessBias = TagUpSecondSuccessBias,
            CloseCallMarginSeconds = CloseCallMarginSeconds,
            LinerBreakReactionSeconds = LinerBreakReactionSeconds,
            LinerCommitCapSeconds = LinerCommitCapSeconds,
            ContactPlayLinerMaxSeconds = ContactPlayLinerMaxSeconds,
            ContactPlayStartDelaySeconds = ContactPlayStartDelaySeconds,
            LinerReferenceSprintSpeedMps = LinerReferenceSprintSpeedMps,
            DoubledOffReverseSeconds = DoubledOffReverseSeconds,
            DoubledOffTransferSeconds = DoubledOffTransferSeconds,
            DoubledOffTagSeconds = DoubledOffTagSeconds,
            DoubledOffMarginScale = DoubledOffMarginScale,
            DoubledOffSuccessBias = DoubledOffSuccessBias,
            StealBreakExtraLeadM = StealBreakExtraLeadM,
            StealBreakGrounderStartDelaySeconds = StealBreakGrounderStartDelaySeconds,
            DoubledOffRetreatSpeedMps = DoubledOffRetreatSpeedMps,
            FlyReadScaleSeconds = FlyReadScaleSeconds,
            FlyReadGoBiasSeconds = FlyReadGoBiasSeconds,
            FlyReadAbilitySlope = FlyReadAbilitySlope,
            FlyReadScaleMinFactor = FlyReadScaleMinFactor,
            FlyReadCertainProbability = FlyReadCertainProbability,
            FlyReadResumeSeconds = FlyReadResumeSeconds,
            FlyReadSureShare = FlyReadSureShare,
            FlyHalfwayRetreatSpeedMps = FlyHalfwayRetreatSpeedMps,
            FlyHalfwayLeadM = FlyHalfwayLeadM,
            FlyHalfwaySafetySeconds = FlyHalfwaySafetySeconds,
            FlyHalfwayMinRangeM = FlyHalfwayMinRangeM,
            OutfieldForceSecondMarginScale = OutfieldForceSecondMarginScale,
            OutfieldForceSecondSuccessBias = OutfieldForceSecondSuccessBias,
            OutfieldForceSecondMaxRunnerSuccess = OutfieldForceSecondMaxRunnerSuccess,
            StealExpectednessIntercept = StealExpectednessIntercept,
            StealExpectednessStealSlope = StealExpectednessStealSlope,
            GambleUnexpectednessReduction = GambleUnexpectednessReduction,
            StealReadIntercept = StealReadIntercept,
            StealReadCatcherLeadSlope = StealReadCatcherLeadSlope,
            StealReadPitcherSenseSlope = StealReadPitcherSenseSlope,
            MaxPitchoutProb = MaxPitchoutProb,
            PitchoutDefenseBonusSeconds = PitchoutDefenseBonusSeconds,
            GamblePitchoutExtraBonusSeconds = GamblePitchoutExtraBonusSeconds,
            GambleJumpBonusSeconds = GambleJumpBonusSeconds,
            StealGambleStartDelayFloorSeconds = StealGambleStartDelayFloorSeconds,
        };
    }

    private sealed class FatigueDto
    {
        private static readonly FatigueCoefficients D = new();
        public double VelocityDropPerOverPitch { get; set; } = D.VelocityDropPerOverPitch;
        public double ControlDropPerOverPitch { get; set; } = D.ControlDropPerOverPitch;
        public double RelievePitchMargin { get; set; } = D.RelievePitchMargin;
        public double OnsetRatio { get; set; } = D.OnsetRatio;
        public double VelocityDropAtGuidelineKmh { get; set; } = D.VelocityDropAtGuidelineKmh;
        public double ControlDropAtGuideline { get; set; } = D.ControlDropAtGuideline;
        public double SharpnessDropAtGuideline { get; set; } = D.SharpnessDropAtGuideline;
        public double SharpnessDropPerOverPitch { get; set; } = D.SharpnessDropPerOverPitch;
        public double StuffDropAtGuideline { get; set; } = D.StuffDropAtGuideline;
        public double StuffDropPerOverPitch { get; set; } = D.StuffDropPerOverPitch;
        // HardCapPitches はハードキャップ撤廃（issue #356）で撤去。

        public FatigueCoefficients ToModel() => new()
        {
            VelocityDropPerOverPitch = VelocityDropPerOverPitch,
            ControlDropPerOverPitch = ControlDropPerOverPitch,
            RelievePitchMargin = RelievePitchMargin,
            OnsetRatio = OnsetRatio,
            VelocityDropAtGuidelineKmh = VelocityDropAtGuidelineKmh,
            ControlDropAtGuideline = ControlDropAtGuideline,
            SharpnessDropAtGuideline = SharpnessDropAtGuideline,
            SharpnessDropPerOverPitch = SharpnessDropPerOverPitch,
            StuffDropAtGuideline = StuffDropAtGuideline,
            StuffDropPerOverPitch = StuffDropPerOverPitch,
        };
    }

    /// <summary>
    /// 天気係数1件ぶんの DTO（Issue #803）。省略したフィールドは既定（<see cref="WeatherCoefficients"/>
    /// の素の既定値＝8月）で埋める。<c>weather.base</c> が物理変換の定数を持つ。
    /// </summary>
    private sealed class WeatherDto
    {
        private static readonly WeatherCoefficients D = new();
        public bool Enabled { get; set; } = D.Enabled;
        public double MeanTemperatureC { get; set; } = D.MeanTemperatureC;
        public double TemperatureStdDevC { get; set; } = D.TemperatureStdDevC;
        public double MinTemperatureC { get; set; } = D.MinTemperatureC;
        public double MaxTemperatureC { get; set; } = D.MaxTemperatureC;
        public double BaselineTemperatureC { get; set; } = D.BaselineTemperatureC;
        public double DensityDamping { get; set; } = D.DensityDamping;
        public double FatiguePitchBaselineTemperatureC { get; set; } = D.FatiguePitchBaselineTemperatureC;
        public double FatiguePitchReferenceTemperatureC { get; set; } = D.FatiguePitchReferenceTemperatureC;
        public double FatiguePitchReferenceReductionFraction { get; set; } = D.FatiguePitchReferenceReductionFraction;
        public double RainProb { get; set; } = D.RainProb;
        public double CloudyProb { get; set; } = D.CloudyProb;
        public double RainTemperatureOffsetC { get; set; } = D.RainTemperatureOffsetC;
        public double CloudyTemperatureOffsetC { get; set; } = D.CloudyTemperatureOffsetC;

        public WeatherCoefficients ToModel() => new()
        {
            Enabled = Enabled,
            MeanTemperatureC = MeanTemperatureC,
            TemperatureStdDevC = TemperatureStdDevC,
            MinTemperatureC = MinTemperatureC,
            MaxTemperatureC = MaxTemperatureC,
            BaselineTemperatureC = BaselineTemperatureC,
            DensityDamping = DensityDamping,
            FatiguePitchBaselineTemperatureC = FatiguePitchBaselineTemperatureC,
            FatiguePitchReferenceTemperatureC = FatiguePitchReferenceTemperatureC,
            FatiguePitchReferenceReductionFraction = FatiguePitchReferenceReductionFraction,
            RainProb = RainProb,
            CloudyProb = CloudyProb,
            RainTemperatureOffsetC = RainTemperatureOffsetC,
            CloudyTemperatureOffsetC = CloudyTemperatureOffsetC,
        };
    }

    /// <summary>1か月ぶんの気温分布の DTO（Issue #971）。</summary>
    private sealed class WeatherMonthDto
    {
        public int Month { get; set; }
        public double MeanTemperatureC { get; set; }
        public double TemperatureStdDevC { get; set; }
        public double MinTemperatureC { get; set; }
        public double MaxTemperatureC { get; set; }
        public double RainProb { get; set; }

        public WeatherMonthProfile ToModel() => new(Month, MeanTemperatureC, TemperatureStdDevC, MinTemperatureC,
            MaxTemperatureC, RainProb);
    }

    /// <summary>
    /// 月別の天気係数（Issue #971・試合日の月で引く・地域差なし）。<c>base</c>／<c>months</c> を省略した場合は
    /// 既定（<see cref="WeatherModel"/> の静的な表）を使う＝<c>weather:</c> 自体を省略すれば従来通り null（無効）。
    /// </summary>
    private sealed class MonthlyWeatherDto
    {
        public WeatherDto? Base { get; set; }
        public List<WeatherMonthDto>? Months { get; set; }

        public MonthlyWeatherCoefficients ToModel() => new()
        {
            Base = Base?.ToModel() ?? WeatherModel.Base,
            Months = Months?.Select(m => m.ToModel()).ToArray() ?? WeatherModel.DefaultMonths,
        };
    }

    /// <summary>風係数の DTO（issue #1614）。省略したフィールドは既定（<see cref="WindCoefficients"/>の素の既定値）で埋める。</summary>
    private sealed class WindDto
    {
        private static readonly WindCoefficients D = new();
        public bool Enabled { get; set; } = D.Enabled;
        public double SpeedStdDevMps { get; set; } = D.SpeedStdDevMps;
        public double MaxSpeedMps { get; set; } = D.MaxSpeedMps;
        public double BiasBearingSpreadDeg { get; set; } = D.BiasBearingSpreadDeg;
        public double CalmBelowMps { get; set; } = D.CalmBelowMps;
        public double StrongFromMps { get; set; } = D.StrongFromMps;

        public WindCoefficients ToModel() => new()
        {
            Enabled = Enabled,
            SpeedStdDevMps = SpeedStdDevMps,
            MaxSpeedMps = MaxSpeedMps,
            BiasBearingSpreadDeg = BiasBearingSpreadDeg,
            CalmBelowMps = CalmBelowMps,
            StrongFromMps = StrongFromMps,
        };
    }

    private sealed class PitchRecoveryDto
    {
        private static readonly PitchRecoveryCoefficients D = new();
        public double FullRecoveryDays { get; set; } = D.FullRecoveryDays;
        public double ReferencePitches { get; set; } = D.ReferencePitches;
        public double MaxReductionFraction { get; set; } = D.MaxReductionFraction;

        public PitchRecoveryCoefficients ToModel() => new()
        {
            FullRecoveryDays = FullRecoveryDays,
            ReferencePitches = ReferencePitches,
            MaxReductionFraction = MaxReductionFraction,
        };
    }

    private sealed class FormDto
    {
        private static readonly KokoSim.Engine.Players.FormCoefficients D = new();
        public double ContactPerStep { get; set; } = D.ContactPerStep;
        public double PowerPerStep { get; set; } = D.PowerPerStep;
        public double ControlPerStep { get; set; } = D.ControlPerStep;
        public double VelocityPerStepKmh { get; set; } = D.VelocityPerStepKmh;
        public double SharpnessPerStep { get; set; } = D.SharpnessPerStep;
        public double DayFormBaseSigma { get; set; } = D.DayFormBaseSigma;
        public double DayFormClamp { get; set; } = D.DayFormClamp;
        public double DayFormSpikeProb { get; set; } = D.DayFormSpikeProb;
        public double DayFormSpikeMin { get; set; } = D.DayFormSpikeMin;
        public double DayFormSpikeMax { get; set; } = D.DayFormSpikeMax;
        public double UnderdogSurgeMaxProb { get; set; } = D.UnderdogSurgeMaxProb;
        public double UnderdogSurgeGapStart { get; set; } = D.UnderdogSurgeGapStart;
        public double UnderdogSurgeGapFull { get; set; } = D.UnderdogSurgeGapFull;
        public double UnderdogSurgeMin { get; set; } = D.UnderdogSurgeMin;
        public double UnderdogSurgeMax { get; set; } = D.UnderdogSurgeMax;
        public double ContactPerDayForm { get; set; } = D.ContactPerDayForm;
        public double PowerPerDayForm { get; set; } = D.PowerPerDayForm;
        public double ControlPerDayForm { get; set; } = D.ControlPerDayForm;
        public double VelocityPerDayFormKmh { get; set; } = D.VelocityPerDayFormKmh;
        public double VelocityFloorKmh { get; set; } = D.VelocityFloorKmh;
        public double SharpnessPerDayForm { get; set; } = D.SharpnessPerDayForm;
        public double WeeklyPersistence { get; set; } = D.WeeklyPersistence;
        public double WeeklySigma { get; set; } = D.WeeklySigma;
        public double ObserveSigmaBase { get; set; } = D.ObserveSigmaBase;
        public double ObserveSigmaPerTalentEye { get; set; } = D.ObserveSigmaPerTalentEye;
        public double ObserveSigmaMin { get; set; } = D.ObserveSigmaMin;
        public double MatchHitBonus { get; set; } = D.MatchHitBonus;
        public double MatchHomeRunBonus { get; set; } = D.MatchHomeRunBonus;
        public double MatchHitlessMinAtBats { get; set; } = D.MatchHitlessMinAtBats;
        public double MatchHitlessPenalty { get; set; } = D.MatchHitlessPenalty;
        public double MatchQualityStartMinOuts { get; set; } = D.MatchQualityStartMinOuts;
        public double MatchQualityStartMaxRuns { get; set; } = D.MatchQualityStartMaxRuns;
        public double MatchQualityStartBonus { get; set; } = D.MatchQualityStartBonus;
        public double MatchRockedRunsThreshold { get; set; } = D.MatchRockedRunsThreshold;
        public double MatchRockedPenalty { get; set; } = D.MatchRockedPenalty;
        public double MatchBlowoutLossMargin { get; set; } = D.MatchBlowoutLossMargin;
        public double MatchBlowoutLossPenalty { get; set; } = D.MatchBlowoutLossPenalty;

        public KokoSim.Engine.Players.FormCoefficients ToModel() => new()
        {
            ContactPerStep = ContactPerStep,
            PowerPerStep = PowerPerStep,
            ControlPerStep = ControlPerStep,
            VelocityPerStepKmh = VelocityPerStepKmh,
            SharpnessPerStep = SharpnessPerStep,
            DayFormBaseSigma = DayFormBaseSigma,
            DayFormClamp = DayFormClamp,
            DayFormSpikeProb = DayFormSpikeProb,
            DayFormSpikeMin = DayFormSpikeMin,
            DayFormSpikeMax = DayFormSpikeMax,
            UnderdogSurgeMaxProb = UnderdogSurgeMaxProb,
            UnderdogSurgeGapStart = UnderdogSurgeGapStart,
            UnderdogSurgeGapFull = UnderdogSurgeGapFull,
            UnderdogSurgeMin = UnderdogSurgeMin,
            UnderdogSurgeMax = UnderdogSurgeMax,
            ContactPerDayForm = ContactPerDayForm,
            PowerPerDayForm = PowerPerDayForm,
            ControlPerDayForm = ControlPerDayForm,
            VelocityPerDayFormKmh = VelocityPerDayFormKmh,
            VelocityFloorKmh = VelocityFloorKmh,
            SharpnessPerDayForm = SharpnessPerDayForm,
            WeeklyPersistence = WeeklyPersistence,
            WeeklySigma = WeeklySigma,
            ObserveSigmaBase = ObserveSigmaBase,
            ObserveSigmaPerTalentEye = ObserveSigmaPerTalentEye,
            ObserveSigmaMin = ObserveSigmaMin,
            MatchHitBonus = MatchHitBonus,
            MatchHomeRunBonus = MatchHomeRunBonus,
            MatchHitlessMinAtBats = MatchHitlessMinAtBats,
            MatchHitlessPenalty = MatchHitlessPenalty,
            MatchQualityStartMinOuts = MatchQualityStartMinOuts,
            MatchQualityStartMaxRuns = MatchQualityStartMaxRuns,
            MatchQualityStartBonus = MatchQualityStartBonus,
            MatchRockedRunsThreshold = MatchRockedRunsThreshold,
            MatchRockedPenalty = MatchRockedPenalty,
            MatchBlowoutLossMargin = MatchBlowoutLossMargin,
            MatchBlowoutLossPenalty = MatchBlowoutLossPenalty,
        };
    }

    private sealed class InjuryDto
    {
        private static readonly InjuryCoefficients D = new();
        public double WeeklyBaseProb { get; set; } = D.WeeklyBaseProb;
        public double ResistanceSlope { get; set; } = D.ResistanceSlope;
        public double MinorShare { get; set; } = D.MinorShare;
        public double ModerateShare { get; set; } = D.ModerateShare;
        public int MinorRecoveryWeeks { get; set; } = D.MinorRecoveryWeeks;
        public int ModerateRecoveryWeeks { get; set; } = D.ModerateRecoveryWeeks;
        public int SevereRecoveryWeeks { get; set; } = D.SevereRecoveryWeeks;
        public double MinorPerformanceFactor { get; set; } = D.MinorPerformanceFactor;
        public double ModeratePerformanceFactor { get; set; } = D.ModeratePerformanceFactor;
        public double SeverePerformanceFactor { get; set; } = D.SeverePerformanceFactor;
        public double PlayThroughWorsenProb { get; set; } = D.PlayThroughWorsenProb;
        public int WorsenExtraWeeks { get; set; } = D.WorsenExtraWeeks;
        public int PlayThroughExtraWeeks { get; set; } = D.PlayThroughExtraWeeks;
        public double MedicalRecoveryFactor { get; set; } = D.MedicalRecoveryFactor;

        // --- 試合中の場面駆動（同じ injury: ブロックから MatchInjuryCoefficients も組む） ---
        private static readonly MatchInjuryCoefficients M = new();
        public double MatchHitByPitchProb { get; set; } = M.HitByPitchProb;
        public double MatchHomeCollisionProb { get; set; } = M.HomeCollisionProb;
        public double MatchHomeCollisionCatcherShare { get; set; } = M.HomeCollisionCatcherShare;
        public double MatchFenceCrashProb { get; set; } = M.FenceCrashProb;
        public double MatchFenceCrashMarginM { get; set; } = M.FenceCrashMarginM;
        public double MatchSlidingProb { get; set; } = M.SlidingProb;
        public double MatchOveruseProb { get; set; } = M.OveruseProb;
        public double MatchOveruseOverPitches { get; set; } = M.OveruseOverPitches;

        /// <summary>怪我耐性の掛け方は週次と共通（resistance_slope を共有する）。</summary>
        public MatchInjuryCoefficients ToMatchModel() => new()
        {
            HitByPitchProb = MatchHitByPitchProb,
            HomeCollisionProb = MatchHomeCollisionProb,
            HomeCollisionCatcherShare = MatchHomeCollisionCatcherShare,
            FenceCrashProb = MatchFenceCrashProb,
            FenceCrashMarginM = MatchFenceCrashMarginM,
            SlidingProb = MatchSlidingProb,
            OveruseProb = MatchOveruseProb,
            OveruseOverPitches = MatchOveruseOverPitches,
            ResistanceSlope = ResistanceSlope,
            MinorPerformanceFactor = MinorPerformanceFactor,
            ModeratePerformanceFactor = ModeratePerformanceFactor,
            SeverePerformanceFactor = SeverePerformanceFactor,
        };

        public InjuryCoefficients ToModel() => new()
        {
            WeeklyBaseProb = WeeklyBaseProb,
            ResistanceSlope = ResistanceSlope,
            MinorShare = MinorShare,
            ModerateShare = ModerateShare,
            MinorRecoveryWeeks = MinorRecoveryWeeks,
            ModerateRecoveryWeeks = ModerateRecoveryWeeks,
            SevereRecoveryWeeks = SevereRecoveryWeeks,
            MinorPerformanceFactor = MinorPerformanceFactor,
            ModeratePerformanceFactor = ModeratePerformanceFactor,
            SeverePerformanceFactor = SeverePerformanceFactor,
            PlayThroughWorsenProb = PlayThroughWorsenProb,
            WorsenExtraWeeks = WorsenExtraWeeks,
            PlayThroughExtraWeeks = PlayThroughExtraWeeks,
            MedicalRecoveryFactor = MedicalRecoveryFactor,
        };
    }

    private sealed class CrampDto
    {
        private static readonly MatchCrampCoefficients D = new();
        public double HeatFromC { get; set; } = D.HeatFromC;
        public double HeatReferenceC { get; set; } = D.HeatReferenceC;
        public double HeatExponent { get; set; } = D.HeatExponent;
        public int FromInning { get; set; } = D.FromInning;
        public double LateSpanInnings { get; set; } = D.LateSpanInnings;
        public double MaxLateFactor { get; set; } = D.MaxLateFactor;
        public double PitcherProb { get; set; } = D.PitcherProb;
        public double BatterProb { get; set; } = D.BatterProb;
        public double FielderProb { get; set; } = D.FielderProb;
        public double MaxPitchLoad { get; set; } = D.MaxPitchLoad;
        public double StaminaSlopePerPitch { get; set; } = D.StaminaSlopePerPitch;
        public double StaminaReferencePitches { get; set; } = D.StaminaReferencePitches;
        public double MinStaminaFactor { get; set; } = D.MinStaminaFactor;
        public double MaxStaminaFactor { get; set; } = D.MaxStaminaFactor;
        public int ForcedOutCount { get; set; } = D.ForcedOutCount;
        public double PerformanceFactor { get; set; } = D.PerformanceFactor;

        public MatchCrampCoefficients ToModel() => new()
        {
            HeatFromC = HeatFromC,
            HeatReferenceC = HeatReferenceC,
            HeatExponent = HeatExponent,
            FromInning = FromInning,
            LateSpanInnings = LateSpanInnings,
            MaxLateFactor = MaxLateFactor,
            PitcherProb = PitcherProb,
            BatterProb = BatterProb,
            FielderProb = FielderProb,
            MaxPitchLoad = MaxPitchLoad,
            StaminaSlopePerPitch = StaminaSlopePerPitch,
            StaminaReferencePitches = StaminaReferencePitches,
            MinStaminaFactor = MinStaminaFactor,
            MaxStaminaFactor = MaxStaminaFactor,
            ForcedOutCount = ForcedOutCount,
            PerformanceFactor = PerformanceFactor,
        };
    }

    private sealed class GrowthDto
    {
        private static readonly GrowthEventCoefficients D = new();
        public double AwakeningWeeklyProb { get; set; } = D.AwakeningWeeklyProb;
        public double AwakeningGrowthThreshold { get; set; } = D.AwakeningGrowthThreshold;
        public double AwakeningConditionMin { get; set; } = D.AwakeningConditionMin;
        public int AwakeningGain { get; set; } = D.AwakeningGain;
        public double AwakeningConditionBoost { get; set; } = D.AwakeningConditionBoost;
        public double BreakthroughWeeklyProb { get; set; } = D.BreakthroughWeeklyProb;
        public int BreakthroughGain { get; set; } = D.BreakthroughGain;
        public double SlumpWeeklyProb { get; set; } = D.SlumpWeeklyProb;
        public double SlumpConditionMax { get; set; } = D.SlumpConditionMax;
        public int SlumpWeeksMin { get; set; } = D.SlumpWeeksMin;
        public int SlumpWeeksMax { get; set; } = D.SlumpWeeksMax;
        public double SlumpPerformanceFactor { get; set; } = D.SlumpPerformanceFactor;
        public double SlumpConditionDrop { get; set; } = D.SlumpConditionDrop;
        public int SlumpCoachingRecoveryWeeks { get; set; } = D.SlumpCoachingRecoveryWeeks;
        public int SlumpMatchRecoveryWeeks { get; set; } = D.SlumpMatchRecoveryWeeks;
        public double PlateauCapProximity { get; set; } = D.PlateauCapProximity;
        public double PlateauWeeklyProb { get; set; } = D.PlateauWeeklyProb;
        public double PlateauGrowthFactor { get; set; } = D.PlateauGrowthFactor;
        public double YipsWeeklyProb { get; set; } = D.YipsWeeklyProb;
        public int YipsAbilityDrop { get; set; } = D.YipsAbilityDrop;
        public double YipsOvercomeWeeklyProb { get; set; } = D.YipsOvercomeWeeklyProb;
        public double GrandAwakeningWeeklyProb { get; set; } = D.GrandAwakeningWeeklyProb;
        public double GrandAwakeningConditionMin { get; set; } = D.GrandAwakeningConditionMin;
        public int GrandAwakeningGain { get; set; } = D.GrandAwakeningGain;
        public int GrandAwakeningCapLift { get; set; } = D.GrandAwakeningCapLift;
        public double GrowthSurgeWeeklyProb { get; set; } = D.GrowthSurgeWeeklyProb;
        public double GrowthSurgeConditionMin { get; set; } = D.GrowthSurgeConditionMin;
        public double GrowthSurgeFactor { get; set; } = D.GrowthSurgeFactor;
        public double GrowthSurgeMax { get; set; } = D.GrowthSurgeMax;
        public int GrowthSurgeCapLift { get; set; } = D.GrowthSurgeCapLift;
        public double NewPitchWeeklyProb { get; set; } = D.NewPitchWeeklyProb;
        public int NewPitchMaxBreaking { get; set; } = D.NewPitchMaxBreaking;
        public int NewPitchOffset { get; set; } = D.NewPitchOffset;
        public int PitchRefineGain { get; set; } = D.PitchRefineGain;
        public double BigStageProbKoshien { get; set; } = D.BigStageProbKoshien;
        public double BigStageProbRegional { get; set; } = D.BigStageProbRegional;
        public double BigStageProbPrefectural { get; set; } = D.BigStageProbPrefectural;
        public double BigStageOppLower2 { get; set; } = D.BigStageOppLower2;
        public double BigStageOppLower1 { get; set; } = D.BigStageOppLower1;
        public double BigStageOppEven { get; set; } = D.BigStageOppEven;
        public double BigStageOppUpper1 { get; set; } = D.BigStageOppUpper1;
        public double BigStageOppUpper2 { get; set; } = D.BigStageOppUpper2;
        public int BigStageMentalGain { get; set; } = D.BigStageMentalGain;
        public int BigStageGain { get; set; } = D.BigStageGain;
        public int BigStageMinHits { get; set; } = D.BigStageMinHits;
        public int BigStageMinRbi { get; set; } = D.BigStageMinRbi;
        public int BigStageMinOuts { get; set; } = D.BigStageMinOuts;
        public int BigStageMaxRuns { get; set; } = D.BigStageMaxRuns;
        public int BigStageMinStrikeOuts { get; set; } = D.BigStageMinStrikeOuts;
        public double PracticeGraspProb { get; set; } = D.PracticeGraspProb;
        public int PracticeGraspGain { get; set; } = D.PracticeGraspGain;

        public GrowthEventCoefficients ToModel() => new()
        {
            AwakeningWeeklyProb = AwakeningWeeklyProb,
            AwakeningGrowthThreshold = AwakeningGrowthThreshold,
            AwakeningConditionMin = AwakeningConditionMin,
            AwakeningGain = AwakeningGain,
            AwakeningConditionBoost = AwakeningConditionBoost,
            BreakthroughWeeklyProb = BreakthroughWeeklyProb,
            BreakthroughGain = BreakthroughGain,
            SlumpWeeklyProb = SlumpWeeklyProb,
            SlumpConditionMax = SlumpConditionMax,
            SlumpWeeksMin = SlumpWeeksMin,
            SlumpWeeksMax = SlumpWeeksMax,
            SlumpPerformanceFactor = SlumpPerformanceFactor,
            SlumpConditionDrop = SlumpConditionDrop,
            SlumpCoachingRecoveryWeeks = SlumpCoachingRecoveryWeeks,
            SlumpMatchRecoveryWeeks = SlumpMatchRecoveryWeeks,
            PlateauCapProximity = PlateauCapProximity,
            PlateauWeeklyProb = PlateauWeeklyProb,
            PlateauGrowthFactor = PlateauGrowthFactor,
            YipsWeeklyProb = YipsWeeklyProb,
            YipsAbilityDrop = YipsAbilityDrop,
            YipsOvercomeWeeklyProb = YipsOvercomeWeeklyProb,
            GrandAwakeningWeeklyProb = GrandAwakeningWeeklyProb,
            GrandAwakeningConditionMin = GrandAwakeningConditionMin,
            GrandAwakeningGain = GrandAwakeningGain,
            GrandAwakeningCapLift = GrandAwakeningCapLift,
            GrowthSurgeWeeklyProb = GrowthSurgeWeeklyProb,
            GrowthSurgeConditionMin = GrowthSurgeConditionMin,
            GrowthSurgeFactor = GrowthSurgeFactor,
            GrowthSurgeMax = GrowthSurgeMax,
            GrowthSurgeCapLift = GrowthSurgeCapLift,
            NewPitchWeeklyProb = NewPitchWeeklyProb,
            NewPitchMaxBreaking = NewPitchMaxBreaking,
            NewPitchOffset = NewPitchOffset,
            PitchRefineGain = PitchRefineGain,
            BigStageProbKoshien = BigStageProbKoshien,
            BigStageProbRegional = BigStageProbRegional,
            BigStageProbPrefectural = BigStageProbPrefectural,
            BigStageOppLower2 = BigStageOppLower2,
            BigStageOppLower1 = BigStageOppLower1,
            BigStageOppEven = BigStageOppEven,
            BigStageOppUpper1 = BigStageOppUpper1,
            BigStageOppUpper2 = BigStageOppUpper2,
            BigStageMentalGain = BigStageMentalGain,
            BigStageGain = BigStageGain,
            BigStageMinHits = BigStageMinHits,
            BigStageMinRbi = BigStageMinRbi,
            BigStageMinOuts = BigStageMinOuts,
            BigStageMaxRuns = BigStageMaxRuns,
            BigStageMinStrikeOuts = BigStageMinStrikeOuts,
            PracticeGraspProb = PracticeGraspProb,
            PracticeGraspGain = PracticeGraspGain,
        };
    }

    private sealed class InsightDto
    {
        private static readonly InsightCoefficients D = new();
        public double BaseWeeklyProb { get; set; } = D.BaseWeeklyProb;
        public double ProbPerTalentEye { get; set; } = D.ProbPerTalentEye;
        public double AccuracyBase { get; set; } = D.AccuracyBase;
        public double AccuracyPerTalentEye { get; set; } = D.AccuracyPerTalentEye;
        public double AccuracyMax { get; set; } = D.AccuracyMax;
        public double NominatedProbFactor { get; set; } = D.NominatedProbFactor;
        public double NominatedAccuracyAdd { get; set; } = D.NominatedAccuracyAdd;
        public double RecentGrowthConditionMin { get; set; } = D.RecentGrowthConditionMin;
        public double RecentGrowthTopicProb { get; set; } = D.RecentGrowthTopicProb;
        public double PersonalityTopicProb { get; set; } = D.PersonalityTopicProb;
        public double GrowthTypeTopicProb { get; set; } = D.GrowthTypeTopicProb;
        public double PotentialTopicProb { get; set; } = D.PotentialTopicProb;
        public double InjuryResistanceTopicProb { get; set; } = D.InjuryResistanceTopicProb;
        public double HighGrowthDomainProb { get; set; } = D.HighGrowthDomainProb;
        public double HiddenSkillTopicProb { get; set; } = D.HiddenSkillTopicProb;
        public double PitcherSenseTopicProb { get; set; } = D.PitcherSenseTopicProb;
        public int PitcherSenseMisreadOffset { get; set; } = D.PitcherSenseMisreadOffset;
        public int HiddenWordSmallGain { get; set; } = D.HiddenWordSmallGain;
        public int HiddenWordBigGain { get; set; } = D.HiddenWordBigGain;
        public double HiddenWordSmallPerTalentEye { get; set; } = D.HiddenWordSmallPerTalentEye;
        public double HiddenWordBigPerTalentEye { get; set; } = D.HiddenWordBigPerTalentEye;
        public int HiddenWordNominatedSmallReduce { get; set; } = D.HiddenWordNominatedSmallReduce;
        public int HiddenWordNominatedBigReduce { get; set; } = D.HiddenWordNominatedBigReduce;
        public int HiddenWordSmallMin { get; set; } = D.HiddenWordSmallMin;
        public int HiddenWordCooldownWeeks { get; set; } = D.HiddenWordCooldownWeeks;
        public int HiddenWordFeedPerWeek { get; set; } = D.HiddenWordFeedPerWeek;
        public int HiddenWordNovelPerWeek { get; set; } = D.HiddenWordNovelPerWeek;
        public int HiddenWordEventBigGain { get; set; } = D.HiddenWordEventBigGain;
        public double AbilityGrowthAptitudeTopicProb { get; set; } = D.AbilityGrowthAptitudeTopicProb;
        public double AbilityGrowthAptitudeNotableMin { get; set; } = D.AbilityGrowthAptitudeNotableMin;
        public double PitcherTalentSenseMin { get; set; } = D.PitcherTalentSenseMin;
        public double PitcherTalentGapMin { get; set; } = D.PitcherTalentGapMin;
        public double PitcherTalentHintProb { get; set; } = D.PitcherTalentHintProb;
        public double PitcherTalentDiscoverProb { get; set; } = D.PitcherTalentDiscoverProb;
        public int PitcherTalentCapBonus { get; set; } = D.PitcherTalentCapBonus;

        public InsightCoefficients ToModel() => new()
        {
            BaseWeeklyProb = BaseWeeklyProb,
            ProbPerTalentEye = ProbPerTalentEye,
            AccuracyBase = AccuracyBase,
            AccuracyPerTalentEye = AccuracyPerTalentEye,
            AccuracyMax = AccuracyMax,
            NominatedProbFactor = NominatedProbFactor,
            NominatedAccuracyAdd = NominatedAccuracyAdd,
            RecentGrowthConditionMin = RecentGrowthConditionMin,
            RecentGrowthTopicProb = RecentGrowthTopicProb,
            PersonalityTopicProb = PersonalityTopicProb,
            GrowthTypeTopicProb = GrowthTypeTopicProb,
            PotentialTopicProb = PotentialTopicProb,
            InjuryResistanceTopicProb = InjuryResistanceTopicProb,
            HighGrowthDomainProb = HighGrowthDomainProb,
            HiddenSkillTopicProb = HiddenSkillTopicProb,
            PitcherSenseTopicProb = PitcherSenseTopicProb,
            PitcherSenseMisreadOffset = PitcherSenseMisreadOffset,
            HiddenWordSmallGain = HiddenWordSmallGain,
            HiddenWordBigGain = HiddenWordBigGain,
            HiddenWordSmallPerTalentEye = HiddenWordSmallPerTalentEye,
            HiddenWordBigPerTalentEye = HiddenWordBigPerTalentEye,
            HiddenWordNominatedSmallReduce = HiddenWordNominatedSmallReduce,
            HiddenWordNominatedBigReduce = HiddenWordNominatedBigReduce,
            HiddenWordSmallMin = HiddenWordSmallMin,
            HiddenWordCooldownWeeks = HiddenWordCooldownWeeks,
            HiddenWordFeedPerWeek = HiddenWordFeedPerWeek,
            HiddenWordNovelPerWeek = HiddenWordNovelPerWeek,
            HiddenWordEventBigGain = HiddenWordEventBigGain,
            AbilityGrowthAptitudeTopicProb = AbilityGrowthAptitudeTopicProb,
            AbilityGrowthAptitudeNotableMin = AbilityGrowthAptitudeNotableMin,
            PitcherTalentSenseMin = PitcherTalentSenseMin,
            PitcherTalentGapMin = PitcherTalentGapMin,
            PitcherTalentHintProb = PitcherTalentHintProb,
            PitcherTalentDiscoverProb = PitcherTalentDiscoverProb,
            PitcherTalentCapBonus = PitcherTalentCapBonus,
        };
    }

    private sealed class SkillAcquisitionDto
    {
        private static readonly SkillAcquisitionCoefficients D = new();
        public double AwakeningSkillProb { get; set; } = D.AwakeningSkillProb;
        public double GrandAwakeningSkillProb { get; set; } = D.GrandAwakeningSkillProb;
        public double MatchSkillProb { get; set; } = D.MatchSkillProb;
        public double MatchOvercomeProb { get; set; } = D.MatchOvercomeProb;
        public int MatchMinHits { get; set; } = D.MatchMinHits;
        public int MatchMinRbi { get; set; } = D.MatchMinRbi;
        public int MatchMinOuts { get; set; } = D.MatchMinOuts;
        public int MatchMaxRuns { get; set; } = D.MatchMaxRuns;
        public int MatchMinStrikeOuts { get; set; } = D.MatchMinStrikeOuts;
        public int ReliefMinOuts { get; set; } = D.ReliefMinOuts;
        public double GradeOvercomeProb { get; set; } = D.GradeOvercomeProb;
        public double GradeOvercomeDiligenceSpan { get; set; } = D.GradeOvercomeDiligenceSpan;
        public int MaxSkills { get; set; } = D.MaxSkills;

        public SkillAcquisitionCoefficients ToModel() => new()
        {
            AwakeningSkillProb = AwakeningSkillProb,
            GrandAwakeningSkillProb = GrandAwakeningSkillProb,
            MatchSkillProb = MatchSkillProb,
            MatchOvercomeProb = MatchOvercomeProb,
            MatchMinHits = MatchMinHits,
            MatchMinRbi = MatchMinRbi,
            MatchMinOuts = MatchMinOuts,
            MatchMaxRuns = MatchMaxRuns,
            MatchMinStrikeOuts = MatchMinStrikeOuts,
            ReliefMinOuts = ReliefMinOuts,
            GradeOvercomeProb = GradeOvercomeProb,
            GradeOvercomeDiligenceSpan = GradeOvercomeDiligenceSpan,
            MaxSkills = MaxSkills,
        };
    }

    private sealed class ScoutingDto
    {
        private static readonly ProspectScoutingCoefficients D = new();
        public double EstimateSdMax { get; set; } = D.EstimateSdMax;
        public double EstimateSdMin { get; set; } = D.EstimateSdMin;
        public double RevealMin { get; set; } = D.RevealMin;
        public double RevealMax { get; set; } = D.RevealMax;
        public double DisclosureTalentEyeBase { get; set; } = D.DisclosureTalentEyeBase;
        public double DisclosurePerTalentEye { get; set; } = D.DisclosurePerTalentEye;

        public ProspectScoutingCoefficients ToModel() => new()
        {
            EstimateSdMax = EstimateSdMax,
            EstimateSdMin = EstimateSdMin,
            RevealMin = RevealMin,
            RevealMax = RevealMax,
            DisclosureTalentEyeBase = DisclosureTalentEyeBase,
            DisclosurePerTalentEye = DisclosurePerTalentEye,
        };
    }

    private sealed class EventsDto
    {
        private static readonly KokoSim.Engine.Season.Events.EventCoefficients D = new();
        public double WeeklyFireProbability { get; set; } = D.WeeklyFireProbability;
        public int MaxRandomPerWeek { get; set; } = D.MaxRandomPerWeek;

        public KokoSim.Engine.Season.Events.EventCoefficients ToModel() => new()
        {
            WeeklyFireProbability = WeeklyFireProbability,
            MaxRandomPerWeek = MaxRandomPerWeek,
        };
    }

    private sealed class ScoutDto
    {
        private static readonly ScoutCoefficients D = new();
        public int CandidatesPerSlot { get; set; } = D.CandidatesPerSlot;
        public double CandidateTalentCenterAdd { get; set; } = D.CandidateTalentCenterAdd;
        public double FieldBiasOversample { get; set; } = D.FieldBiasOversample;
        public double FieldBiasJitterSd { get; set; } = D.FieldBiasJitterSd;
        public double OutOfPrefectureRatio { get; set; } = D.OutOfPrefectureRatio;
        public double BaseProbability { get; set; } = D.BaseProbability;
        public double ProbPerFame { get; set; } = D.ProbPerFame;
        public double ProbPerOpportunity { get; set; } = D.ProbPerOpportunity;
        public double ProbPerLocal { get; set; } = D.ProbPerLocal;
        public double ProbPerVisit { get; set; } = D.ProbPerVisit;
        public double VisitGainMax { get; set; } = D.VisitGainMax;
        public double ProbPerRivalTier { get; set; } = D.ProbPerRivalTier;
        public double ProbabilityMin { get; set; } = D.ProbabilityMin;
        public double ProbabilityMax { get; set; } = D.ProbabilityMax;
        public double PenaltySameRegion { get; set; } = D.PenaltySameRegion;
        public double PenaltyNeighborRegion { get; set; } = D.PenaltyNeighborRegion;
        public double PenaltyFar { get; set; } = D.PenaltyFar;
        public double ClosenessSameRegion { get; set; } = D.ClosenessSameRegion;
        public double ClosenessNeighborRegion { get; set; } = D.ClosenessNeighborRegion;
        public double RivalTierSameCutoff { get; set; } = D.RivalTierSameCutoff;
        public double RivalTierPlus1Cutoff { get; set; } = D.RivalTierPlus1Cutoff;
        public double RivalTierPlus2Cutoff { get; set; } = D.RivalTierPlus2Cutoff;
        public double RivalTierPlus3Cutoff { get; set; } = D.RivalTierPlus3Cutoff;
        public double BlurbHighMin { get; set; } = D.BlurbHighMin;
        public double BlurbMidMin { get; set; } = D.BlurbMidMin;
        public double DormDistanceRelief { get; set; } = D.DormDistanceRelief;
        public double VisitCostSamePrefecture { get; set; } = D.VisitCostSamePrefecture;
        public double VisitCostSameRegion { get; set; } = D.VisitCostSameRegion;
        public double VisitCostNeighborRegion { get; set; } = D.VisitCostNeighborRegion;
        public double VisitCostFar { get; set; } = D.VisitCostFar;
        public double RivalEventProb { get; set; } = D.RivalEventProb;
        public int RivalEventTierStep { get; set; } = D.RivalEventTierStep;
        public double PreferencePrestigeWeight { get; set; } = D.PreferencePrestigeWeight;
        public double PreferencePlayingTimeWeight { get; set; } = D.PreferencePlayingTimeWeight;
        public double PreferenceLocalWeight { get; set; } = D.PreferenceLocalWeight;
        public double ReportNoiseSdTier1 { get; set; } = D.ReportNoiseSdTier1;
        public double ReportNoiseSdTier2 { get; set; } = D.ReportNoiseSdTier2;
        public double ReportNoiseSdTier3 { get; set; } = D.ReportNoiseSdTier3;
        public double ResponseLukewarmMin { get; set; } = D.ResponseLukewarmMin;
        public double ResponseWarmMin { get; set; } = D.ResponseWarmMin;
        public double ResponseEagerMin { get; set; } = D.ResponseEagerMin;
        public double PromiseAskProb { get; set; } = D.PromiseAskProb;
        public double PromiseBonus { get; set; } = D.PromiseBonus;
        public double PromiseWeightFit { get; set; } = D.PromiseWeightFit;
        public double PromiseWeightNeutral { get; set; } = D.PromiseWeightNeutral;
        public int PromiseCaptainLeadershipMin { get; set; } = D.PromiseCaptainLeadershipMin;
        public double PromiseBrokenTrust { get; set; } = D.PromiseBrokenTrust;
        public double PromiseBrokenFame { get; set; } = D.PromiseBrokenFame;
        public double PromiseKeptTrust { get; set; } = D.PromiseKeptTrust;

        public ScoutCoefficients ToModel() => new()
        {
            CandidatesPerSlot = CandidatesPerSlot,
            CandidateTalentCenterAdd = CandidateTalentCenterAdd,
            FieldBiasOversample = FieldBiasOversample,
            FieldBiasJitterSd = FieldBiasJitterSd,
            OutOfPrefectureRatio = OutOfPrefectureRatio,
            BaseProbability = BaseProbability,
            ProbPerFame = ProbPerFame,
            ProbPerOpportunity = ProbPerOpportunity,
            ProbPerLocal = ProbPerLocal,
            ProbPerVisit = ProbPerVisit,
            VisitGainMax = VisitGainMax,
            ProbPerRivalTier = ProbPerRivalTier,
            ProbabilityMin = ProbabilityMin,
            ProbabilityMax = ProbabilityMax,
            PenaltySameRegion = PenaltySameRegion,
            PenaltyNeighborRegion = PenaltyNeighborRegion,
            PenaltyFar = PenaltyFar,
            ClosenessSameRegion = ClosenessSameRegion,
            ClosenessNeighborRegion = ClosenessNeighborRegion,
            RivalTierSameCutoff = RivalTierSameCutoff,
            RivalTierPlus1Cutoff = RivalTierPlus1Cutoff,
            RivalTierPlus2Cutoff = RivalTierPlus2Cutoff,
            RivalTierPlus3Cutoff = RivalTierPlus3Cutoff,
            BlurbHighMin = BlurbHighMin,
            BlurbMidMin = BlurbMidMin,
            DormDistanceRelief = DormDistanceRelief,
            VisitCostSamePrefecture = VisitCostSamePrefecture,
            VisitCostSameRegion = VisitCostSameRegion,
            VisitCostNeighborRegion = VisitCostNeighborRegion,
            VisitCostFar = VisitCostFar,
            RivalEventProb = RivalEventProb,
            RivalEventTierStep = RivalEventTierStep,
            PreferencePrestigeWeight = PreferencePrestigeWeight,
            PreferencePlayingTimeWeight = PreferencePlayingTimeWeight,
            PreferenceLocalWeight = PreferenceLocalWeight,
            ReportNoiseSdTier1 = ReportNoiseSdTier1,
            ReportNoiseSdTier2 = ReportNoiseSdTier2,
            ReportNoiseSdTier3 = ReportNoiseSdTier3,
            ResponseLukewarmMin = ResponseLukewarmMin,
            ResponseWarmMin = ResponseWarmMin,
            ResponseEagerMin = ResponseEagerMin,
            PromiseAskProb = PromiseAskProb,
            PromiseBonus = PromiseBonus,
            PromiseWeightFit = PromiseWeightFit,
            PromiseWeightNeutral = PromiseWeightNeutral,
            PromiseCaptainLeadershipMin = PromiseCaptainLeadershipMin,
            PromiseBrokenTrust = PromiseBrokenTrust,
            PromiseBrokenFame = PromiseBrokenFame,
            PromiseKeptTrust = PromiseKeptTrust,
        };
    }

    private sealed class ManagerGrowthDto
    {
        private static readonly ManagerGrowthCoefficients D = new();
        public double KoshienTacticalBoost { get; set; } = D.KoshienTacticalBoost;
        public double FamousRivalProb { get; set; } = D.FamousRivalProb;
        public double FamousRivalBoost { get; set; } = D.FamousRivalBoost;
        public double BigLossProb { get; set; } = D.BigLossProb;
        public double BigLossBoost { get; set; } = D.BigLossBoost;
        public double SeminarBoost { get; set; } = D.SeminarBoost;
        public double SeminarCost { get; set; } = D.SeminarCost;
        public double ProObVisitBaseProb { get; set; } = D.ProObVisitBaseProb;
        public double ProObVisitFameSlope { get; set; } = D.ProObVisitFameSlope;
        public double ProObVisitBoost { get; set; } = D.ProObVisitBoost;
        public double MentorProb { get; set; } = D.MentorProb;
        public int MentorYears { get; set; } = D.MentorYears;
        public double MentorAnnualBoost { get; set; } = D.MentorAnnualBoost;
        public double Cap { get; set; } = D.Cap;

        public ManagerGrowthCoefficients ToModel() => new()
        {
            KoshienTacticalBoost = KoshienTacticalBoost,
            FamousRivalProb = FamousRivalProb,
            FamousRivalBoost = FamousRivalBoost,
            BigLossProb = BigLossProb,
            BigLossBoost = BigLossBoost,
            SeminarBoost = SeminarBoost,
            SeminarCost = SeminarCost,
            ProObVisitBaseProb = ProObVisitBaseProb,
            ProObVisitFameSlope = ProObVisitFameSlope,
            ProObVisitBoost = ProObVisitBoost,
            MentorProb = MentorProb,
            MentorYears = MentorYears,
            MentorAnnualBoost = MentorAnnualBoost,
            Cap = Cap,
        };
    }

    private sealed class TrainingDto
    {
        private static readonly TrainingCoefficients D = new();
        public double BaseMainExp { get; set; } = D.BaseMainExp;
        public double SubFactor { get; set; } = D.SubFactor;
        public List<SubFactorOverrideDto>? SubFactorOverrides { get; set; }
        public double FacilityCoef { get; set; } = D.FacilityCoef;
        public double CoachingLevel { get; set; } = D.CoachingLevel;
        public double CoachingSlope { get; set; } = D.CoachingSlope;
        public int IndividualCoachingSlots { get; set; } = D.IndividualCoachingSlots;
        public double IndividualCoachingBaseMultiplier { get; set; } = D.IndividualCoachingBaseMultiplier;
        public double IndividualCoachingBonusScale { get; set; } = D.IndividualCoachingBonusScale;
        public double IndividualCoachingMentalExp { get; set; } = D.IndividualCoachingMentalExp;
        public List<FacilityTierDto>? FacilityTiers { get; set; }
        public double LevelUpBase { get; set; } = D.LevelUpBase;
        public double LevelUpGrowth { get; set; } = D.LevelUpGrowth;
        public double FocusBonusShare { get; set; } = D.FocusBonusShare;
        public double FocusBonusMultiplier { get; set; } = D.FocusBonusMultiplier;
        public double HiddenPitchControlExpFactor { get; set; } = D.HiddenPitchControlExpFactor;
        public double HiddenPitchControlMaxLv { get; set; } = D.HiddenPitchControlMaxLv;
        public double HiddenSwingSpeedExpFactor { get; set; } = D.HiddenSwingSpeedExpFactor;
        public double HiddenSwingSpeedMaxLv { get; set; } = D.HiddenSwingSpeedMaxLv;
        public double HiddenAggressivenessExpPerAppearance { get; set; } = D.HiddenAggressivenessExpPerAppearance;
        public double HiddenAggressivenessMaxLv { get; set; } = D.HiddenAggressivenessMaxLv;
        public double HiddenSpeedChangeExpPerAppearance { get; set; } = D.HiddenSpeedChangeExpPerAppearance;
        public double HiddenSpeedChangeMaxLv { get; set; } = D.HiddenSpeedChangeMaxLv;
        public double HiddenCurveballAdjustmentExpPerAppearance { get; set; } = D.HiddenCurveballAdjustmentExpPerAppearance;
        public double HiddenCurveballAdjustmentMaxLv { get; set; } = D.HiddenCurveballAdjustmentMaxLv;
        public double HiddenSpeedSpreadExpFactor { get; set; } = D.HiddenSpeedSpreadExpFactor;
        public double HiddenSpeedSpreadMaxLv { get; set; } = D.HiddenSpeedSpreadMaxLv;
        public double CapOverflowRate { get; set; } = D.CapOverflowRate;
        public double AptitudeRequiredExpFactor { get; set; } = D.AptitudeRequiredExpFactor;
        public double GroupDefenseFocusAptitudeWeight { get; set; } = D.GroupDefenseFocusAptitudeWeight;
        public double GroupDefenseOtherAptitudeWeight { get; set; } = D.GroupDefenseOtherAptitudeWeight;
        public TrainabilityDto? Trainability { get; set; }
        public double SummerCampMult { get; set; } = D.SummerCampMult;
        public double WinterCampMult { get; set; } = D.WinterCampMult;
        public double TournamentPracticeMult { get; set; } = D.TournamentPracticeMult;
        public int ReferenceWeekMinutes { get; set; } = D.ReferenceWeekMinutes;
        public int DefaultBudgetMinutes { get; set; } = D.DefaultBudgetMinutes;
        public double MatchMentalExp { get; set; } = D.MatchMentalExp;
        public double MatchLeadExp { get; set; } = D.MatchLeadExp;
        public double MatchAptitudeExpPerGame { get; set; } = D.MatchAptitudeExpPerGame;
        public double MatchAptitudePracticeWeight { get; set; } = D.MatchAptitudePracticeWeight;
        public double MatchBaserunningExp { get; set; } = D.MatchBaserunningExp;
        public double CaptainMatchGrowthFactor { get; set; } = D.CaptainMatchGrowthFactor;
        public double MatchSuccessBatExp { get; set; } = D.MatchSuccessBatExp;
        public double MatchSuccessPitchExp { get; set; } = D.MatchSuccessPitchExp;
        public double MatchSuccessFieldExp { get; set; } = D.MatchSuccessFieldExp;
        public int MatchSuccessMinHits { get; set; } = D.MatchSuccessMinHits;
        public int MatchSuccessMinRbi { get; set; } = D.MatchSuccessMinRbi;
        public int MatchSuccessMinOuts { get; set; } = D.MatchSuccessMinOuts;
        public int MatchSuccessMaxRuns { get; set; } = D.MatchSuccessMaxRuns;
        public int MatchSuccessMinStrikeOuts { get; set; } = D.MatchSuccessMinStrikeOuts;
        public int MatchSuccessMaxTeamErrors { get; set; } = D.MatchSuccessMaxTeamErrors;
        public double MatchSuccessMultPractice { get; set; } = D.MatchSuccessMultPractice;
        public double MatchSuccessMultPrefectural { get; set; } = D.MatchSuccessMultPrefectural;
        public double MatchSuccessMultRegional { get; set; } = D.MatchSuccessMultRegional;
        public double MatchSuccessMultKoshien { get; set; } = D.MatchSuccessMultKoshien;
        public double MvpHit { get; set; } = D.MvpHit;
        public double MvpExtraBaseHit { get; set; } = D.MvpExtraBaseHit;
        public double MvpHomeRun { get; set; } = D.MvpHomeRun;
        public double MvpRbi { get; set; } = D.MvpRbi;
        public double MvpRun { get; set; } = D.MvpRun;
        public double MvpStolenBase { get; set; } = D.MvpStolenBase;
        public double MvpInning { get; set; } = D.MvpInning;
        public double MvpStrikeOut { get; set; } = D.MvpStrikeOut;
        public double MvpRunAllowed { get; set; } = D.MvpRunAllowed;
        public double MvpCompleteGame { get; set; } = D.MvpCompleteGame;
        public double MvpShutout { get; set; } = D.MvpShutout;
        public double MvpWinningHit { get; set; } = D.MvpWinningHit;
        public double MvpComeback { get; set; } = D.MvpComeback;
        public double MvpTying { get; set; } = D.MvpTying;
        public double MvpWalkOff { get; set; } = D.MvpWalkOff;
        public double MvpCloser { get; set; } = D.MvpCloser;
        public int MvpCloserMaxLead { get; set; } = D.MvpCloserMaxLead;
        public double MvpRewardMult { get; set; } = D.MvpRewardMult;
        public double PitcherSenseGrowthNeutral { get; set; } = D.PitcherSenseGrowthNeutral;
        public double PitcherSenseGrowthSlope { get; set; } = D.PitcherSenseGrowthSlope;
        public double PitcherSenseGrowthMin { get; set; } = D.PitcherSenseGrowthMin;
        public double PitcherSenseGrowthMax { get; set; } = D.PitcherSenseGrowthMax;
        public double PitcherAwakenedGrowthFactor { get; set; } = D.PitcherAwakenedGrowthFactor;
        public double ScrimmageBattingPracticeWeight { get; set; } = D.ScrimmageBattingPracticeWeight;

        public TrainingCoefficients ToModel() => new()
        {
            BaseMainExp = BaseMainExp,
            SubFactor = SubFactor,
            SubFactorOverrides = SubFactorOverrides is null
                ? new TrainingCoefficients().SubFactorOverrides
                : SubFactorOverrides.Select(o => o.ToModel()).ToList(),
            FacilityCoef = FacilityCoef,
            CoachingLevel = CoachingLevel,
            CoachingSlope = CoachingSlope,
            IndividualCoachingSlots = IndividualCoachingSlots,
            IndividualCoachingBaseMultiplier = IndividualCoachingBaseMultiplier,
            IndividualCoachingBonusScale = IndividualCoachingBonusScale,
            IndividualCoachingMentalExp = IndividualCoachingMentalExp,
            FacilityTiers = FacilityTiers is null
                ? new TrainingCoefficients().FacilityTiers
                : FacilityTiers.Select(t => t.ToModel()).ToList(),
            LevelUpBase = LevelUpBase,
            LevelUpGrowth = LevelUpGrowth,
            FocusBonusShare = FocusBonusShare,
            FocusBonusMultiplier = FocusBonusMultiplier,
            HiddenPitchControlExpFactor = HiddenPitchControlExpFactor,
            HiddenPitchControlMaxLv = HiddenPitchControlMaxLv,
            HiddenSwingSpeedExpFactor = HiddenSwingSpeedExpFactor,
            HiddenSwingSpeedMaxLv = HiddenSwingSpeedMaxLv,
            HiddenAggressivenessExpPerAppearance = HiddenAggressivenessExpPerAppearance,
            HiddenAggressivenessMaxLv = HiddenAggressivenessMaxLv,
            HiddenSpeedChangeExpPerAppearance = HiddenSpeedChangeExpPerAppearance,
            HiddenSpeedChangeMaxLv = HiddenSpeedChangeMaxLv,
            HiddenCurveballAdjustmentExpPerAppearance = HiddenCurveballAdjustmentExpPerAppearance,
            HiddenCurveballAdjustmentMaxLv = HiddenCurveballAdjustmentMaxLv,
            HiddenSpeedSpreadExpFactor = HiddenSpeedSpreadExpFactor,
            HiddenSpeedSpreadMaxLv = HiddenSpeedSpreadMaxLv,
            CapOverflowRate = CapOverflowRate,
            AptitudeRequiredExpFactor = AptitudeRequiredExpFactor,
            GroupDefenseFocusAptitudeWeight = GroupDefenseFocusAptitudeWeight,
            GroupDefenseOtherAptitudeWeight = GroupDefenseOtherAptitudeWeight,
            Trainability = Trainability?.ToModel() ?? new TrainabilityCoefficients(),
            SummerCampMult = SummerCampMult,
            WinterCampMult = WinterCampMult,
            TournamentPracticeMult = TournamentPracticeMult,
            ReferenceWeekMinutes = ReferenceWeekMinutes,
            DefaultBudgetMinutes = DefaultBudgetMinutes,
            MatchMentalExp = MatchMentalExp,
            MatchLeadExp = MatchLeadExp,
            MatchAptitudeExpPerGame = MatchAptitudeExpPerGame,
            MatchAptitudePracticeWeight = MatchAptitudePracticeWeight,
            MatchBaserunningExp = MatchBaserunningExp,
            CaptainMatchGrowthFactor = CaptainMatchGrowthFactor,
            MatchSuccessBatExp = MatchSuccessBatExp,
            MatchSuccessPitchExp = MatchSuccessPitchExp,
            MatchSuccessFieldExp = MatchSuccessFieldExp,
            MatchSuccessMinHits = MatchSuccessMinHits,
            MatchSuccessMinRbi = MatchSuccessMinRbi,
            MatchSuccessMinOuts = MatchSuccessMinOuts,
            MatchSuccessMaxRuns = MatchSuccessMaxRuns,
            MatchSuccessMinStrikeOuts = MatchSuccessMinStrikeOuts,
            MatchSuccessMaxTeamErrors = MatchSuccessMaxTeamErrors,
            MatchSuccessMultPractice = MatchSuccessMultPractice,
            MatchSuccessMultPrefectural = MatchSuccessMultPrefectural,
            MatchSuccessMultRegional = MatchSuccessMultRegional,
            MatchSuccessMultKoshien = MatchSuccessMultKoshien,
            MvpHit = MvpHit,
            MvpExtraBaseHit = MvpExtraBaseHit,
            MvpHomeRun = MvpHomeRun,
            MvpRbi = MvpRbi,
            MvpRun = MvpRun,
            MvpStolenBase = MvpStolenBase,
            MvpInning = MvpInning,
            MvpStrikeOut = MvpStrikeOut,
            MvpRunAllowed = MvpRunAllowed,
            MvpCompleteGame = MvpCompleteGame,
            MvpShutout = MvpShutout,
            MvpWinningHit = MvpWinningHit,
            MvpComeback = MvpComeback,
            MvpTying = MvpTying,
            MvpWalkOff = MvpWalkOff,
            MvpCloser = MvpCloser,
            MvpCloserMaxLead = MvpCloserMaxLead,
            MvpRewardMult = MvpRewardMult,
            PitcherSenseGrowthNeutral = PitcherSenseGrowthNeutral,
            PitcherSenseGrowthSlope = PitcherSenseGrowthSlope,
            PitcherSenseGrowthMin = PitcherSenseGrowthMin,
            PitcherSenseGrowthMax = PitcherSenseGrowthMax,
            PitcherAwakenedGrowthFactor = PitcherAwakenedGrowthFactor,
            ScrimmageBattingPracticeWeight = ScrimmageBattingPracticeWeight,
        };
    }

    private sealed class SubFactorOverrideDto
    {
        public TrainingMenu Menu { get; set; }
        public AbilityKind Ability { get; set; }
        public double Factor { get; set; }

        public SubFactorOverride ToModel() => new() { Menu = Menu, Ability = Ability, Factor = Factor };
    }

    private sealed class FacilityTierDto
    {
        private static readonly FacilityTier D = new();
        public double Coef { get; set; } = D.Coef;
        public int BudgetMinutes { get; set; } = D.BudgetMinutes;

        public FacilityTier ToModel() => new() { Coef = Coef, BudgetMinutes = BudgetMinutes };
    }

    private sealed class TrainabilityDto
    {
        private static readonly TrainabilityCoefficients D = new();
        public double Contact { get; set; } = D.Contact;
        public double Power { get; set; } = D.Power;
        public double LaunchTendency { get; set; } = D.LaunchTendency;
        public double Discipline { get; set; } = D.Discipline;
        public double Speed { get; set; } = D.Speed;
        public double ArmStrength { get; set; } = D.ArmStrength;
        public double Fielding { get; set; } = D.Fielding;
        public double Catching { get; set; } = D.Catching;
        public double Velocity { get; set; } = D.Velocity;
        public double Control { get; set; } = D.Control;
        public double Stamina { get; set; } = D.Stamina;
        public double PitchRank { get; set; } = D.PitchRank;
        public double Stuff { get; set; } = D.Stuff;
        public double Bunt { get; set; } = D.Bunt;
        public double Steal { get; set; } = D.Steal;
        public double Baserunning { get; set; } = D.Baserunning;
        public double ThrowAccuracy { get; set; } = D.ThrowAccuracy;

        public TrainabilityCoefficients ToModel() => new()
        {
            Contact = Contact,
            Power = Power,
            LaunchTendency = LaunchTendency,
            Discipline = Discipline,
            Speed = Speed,
            ArmStrength = ArmStrength,
            Fielding = Fielding,
            Catching = Catching,
            Velocity = Velocity,
            Control = Control,
            Stamina = Stamina,
            PitchRank = PitchRank,
            Stuff = Stuff,
            Bunt = Bunt,
            Steal = Steal,
            Baserunning = Baserunning,
            ThrowAccuracy = ThrowAccuracy,
        };
    }

    private sealed class SkillsDto
    {
        private static readonly KokoSim.Engine.Players.SkillCoefficients D = new();
        public double SlowStarterBatContactPerPa { get; set; } = D.SlowStarterBatContactPerPa;
        public double SlowStarterBatMaxBonus { get; set; } = D.SlowStarterBatMaxBonus;
        public double OppositeFieldPullFactor { get; set; } = D.OppositeFieldPullFactor;
        public double OppositeFieldExitBonus { get; set; } = D.OppositeFieldExitBonus;
        public double OppositeFieldMinBearingDeg { get; set; } = D.OppositeFieldMinBearingDeg;
        public double TeamBattingBearingShiftDeg { get; set; } = D.TeamBattingBearingShiftDeg;
        public double TeamBattingLaunchShiftDeg { get; set; } = D.TeamBattingLaunchShiftDeg;
        public double TeamBattingQualityShift { get; set; } = D.TeamBattingQualityShift;
        public double GrinderFoulFactor { get; set; } = D.GrinderFoulFactor;
        public double StreakyVarianceFactor { get; set; } = D.StreakyVarianceFactor;
        public double SlowStarterPitchControlPerBf { get; set; } = D.SlowStarterPitchControlPerBf;
        public double SlowStarterPitchMaxBonus { get; set; } = D.SlowStarterPitchMaxBonus;
        public int SecondTimeThroughBattersFaced { get; set; } = D.SecondTimeThroughBattersFaced;
        public double SecondTimeThroughControlPenalty { get; set; } = D.SecondTimeThroughControlPenalty;
        public double SecondTimeThroughStuffPenalty { get; set; } = D.SecondTimeThroughStuffPenalty;
        public double EffectivelyWildControlPenalty { get; set; } = D.EffectivelyWildControlPenalty;
        public double EffectivelyWildStuffBonus { get; set; } = D.EffectivelyWildStuffBonus;
        public int ShakyStartInnings { get; set; } = D.ShakyStartInnings;
        public double ShakyStartControlPenalty { get; set; } = D.ShakyStartControlPenalty;
        public double ShakyStartStuffPenalty { get; set; } = D.ShakyStartStuffPenalty;
        public double QuickDeliverySeconds { get; set; } = D.QuickDeliverySeconds;
        public double SlowDeliverySeconds { get; set; } = D.SlowDeliverySeconds;
        public int FiremanBatters { get; set; } = D.FiremanBatters;
        public double FiremanControlBonus { get; set; } = D.FiremanControlBonus;
        public double FiremanStuffBonus { get; set; } = D.FiremanStuffBonus;
        public double FiremanReliefScoreBonus { get; set; } = D.FiremanReliefScoreBonus;
        public double ClutchFloorPerPressure { get; set; } = D.ClutchFloorPerPressure;
        public double ChokeNegativeAmplify { get; set; } = D.ChokeNegativeAmplify;
        public double ChokeCeilingPerPressure { get; set; } = D.ChokeCeilingPerPressure;
        public double SpiritualPillarCaptainFactor { get; set; } = D.SpiritualPillarCaptainFactor;
        public double MoodmakerMitigationBonus { get; set; } = D.MoodmakerMitigationBonus;
        public double PracticeLeaderExpFactor { get; set; } = D.PracticeLeaderExpFactor;
        public double RoleModelExpFactor { get; set; } = D.RoleModelExpFactor;
        public double DiligentExpFactor { get; set; } = D.DiligentExpFactor;
        public double LazyExpFactor { get; set; } = D.LazyExpFactor;
        public double DurableInjuryFactor { get; set; } = D.DurableInjuryFactor;
        public double InjuryProneInjuryFactor { get; set; } = D.InjuryProneInjuryFactor;
        public double SlowStarterStageSlope { get; set; } = D.SlowStarterStageSlope;
        public double SlowStarterPivotStage { get; set; } = D.SlowStarterPivotStage;
        public double MonsterContactBonus { get; set; } = D.MonsterContactBonus;
        public double MonsterPowerBonus { get; set; } = D.MonsterPowerBonus;
        public double MonsterControlBonus { get; set; } = D.MonsterControlBonus;
        public double MonsterStuffBonus { get; set; } = D.MonsterStuffBonus;
        public int MaxSkillsPerPlayer { get; set; } = D.MaxSkillsPerPlayer;
        public double CommonSkillProb { get; set; } = D.CommonSkillProb;
        public double PlaySkillProb { get; set; } = D.PlaySkillProb;
        public double HiddenShare { get; set; } = D.HiddenShare;
        public double MarqueeSkillProb { get; set; } = D.MarqueeSkillProb;
        public int PillarLeadershipThreshold { get; set; } = D.PillarLeadershipThreshold;
        public double PillarBonusProb { get; set; } = D.PillarBonusProb;

        public KokoSim.Engine.Players.SkillCoefficients ToModel() => new()
        {
            SlowStarterBatContactPerPa = SlowStarterBatContactPerPa,
            SlowStarterBatMaxBonus = SlowStarterBatMaxBonus,
            OppositeFieldPullFactor = OppositeFieldPullFactor,
            OppositeFieldExitBonus = OppositeFieldExitBonus,
            OppositeFieldMinBearingDeg = OppositeFieldMinBearingDeg,
            TeamBattingBearingShiftDeg = TeamBattingBearingShiftDeg,
            TeamBattingLaunchShiftDeg = TeamBattingLaunchShiftDeg,
            TeamBattingQualityShift = TeamBattingQualityShift,
            GrinderFoulFactor = GrinderFoulFactor,
            StreakyVarianceFactor = StreakyVarianceFactor,
            SlowStarterPitchControlPerBf = SlowStarterPitchControlPerBf,
            SlowStarterPitchMaxBonus = SlowStarterPitchMaxBonus,
            SecondTimeThroughBattersFaced = SecondTimeThroughBattersFaced,
            SecondTimeThroughControlPenalty = SecondTimeThroughControlPenalty,
            SecondTimeThroughStuffPenalty = SecondTimeThroughStuffPenalty,
            EffectivelyWildControlPenalty = EffectivelyWildControlPenalty,
            EffectivelyWildStuffBonus = EffectivelyWildStuffBonus,
            ShakyStartInnings = ShakyStartInnings,
            ShakyStartControlPenalty = ShakyStartControlPenalty,
            ShakyStartStuffPenalty = ShakyStartStuffPenalty,
            QuickDeliverySeconds = QuickDeliverySeconds,
            SlowDeliverySeconds = SlowDeliverySeconds,
            FiremanBatters = FiremanBatters,
            FiremanControlBonus = FiremanControlBonus,
            FiremanStuffBonus = FiremanStuffBonus,
            FiremanReliefScoreBonus = FiremanReliefScoreBonus,
            ClutchFloorPerPressure = ClutchFloorPerPressure,
            ChokeNegativeAmplify = ChokeNegativeAmplify,
            ChokeCeilingPerPressure = ChokeCeilingPerPressure,
            SpiritualPillarCaptainFactor = SpiritualPillarCaptainFactor,
            MoodmakerMitigationBonus = MoodmakerMitigationBonus,
            PracticeLeaderExpFactor = PracticeLeaderExpFactor,
            RoleModelExpFactor = RoleModelExpFactor,
            DiligentExpFactor = DiligentExpFactor,
            LazyExpFactor = LazyExpFactor,
            DurableInjuryFactor = DurableInjuryFactor,
            InjuryProneInjuryFactor = InjuryProneInjuryFactor,
            SlowStarterStageSlope = SlowStarterStageSlope,
            SlowStarterPivotStage = SlowStarterPivotStage,
            MonsterContactBonus = MonsterContactBonus,
            MonsterPowerBonus = MonsterPowerBonus,
            MonsterControlBonus = MonsterControlBonus,
            MonsterStuffBonus = MonsterStuffBonus,
            MaxSkillsPerPlayer = MaxSkillsPerPlayer,
            CommonSkillProb = CommonSkillProb,
            PlaySkillProb = PlaySkillProb,
            HiddenShare = HiddenShare,
            MarqueeSkillProb = MarqueeSkillProb,
            PillarLeadershipThreshold = PillarLeadershipThreshold,
            PillarBonusProb = PillarBonusProb,
        };
    }

    private sealed class PersonalitiesDto
    {
        private static readonly KokoSim.Engine.Players.PersonalityCoefficients D = new();
        public double AxisSd { get; set; } = D.AxisSd;
        public double FactorMin { get; set; } = D.FactorMin;
        public double FactorMax { get; set; } = D.FactorMax;
        public double SelfGrowthJitterSd { get; set; } = D.SelfGrowthJitterSd;
        public double ReceptivenessSlopeHigh { get; set; } = D.ReceptivenessSlopeHigh;
        public double ReceptivenessSlopeLow { get; set; } = D.ReceptivenessSlopeLow;
        public double DiligenceSlopeHigh { get; set; } = D.DiligenceSlopeHigh;
        public double DiligenceSlopeLow { get; set; } = D.DiligenceSlopeLow;
        public double BuntSlopeHigh { get; set; } = D.BuntSlopeHigh;
        public double BuntSlopeLow { get; set; } = D.BuntSlopeLow;
        public double ChanceSlopeHigh { get; set; } = D.ChanceSlopeHigh;
        public double ChanceSlopeLow { get; set; } = D.ChanceSlopeLow;
        public double MessengerSlope { get; set; } = D.MessengerSlope;
        public List<PersonalityProfileDto>? Profiles { get; set; }

        public KokoSim.Engine.Players.PersonalityCoefficients ToModel()
        {
            // profiles 未指定なら既定表を維持（部分上書きは全置換方式: 定義するなら全タイプ列挙する）。
            var profiles = Profiles is { Count: > 0 }
                ? Profiles.Select(x => x.ToModel()).ToList()
                : new KokoSim.Engine.Players.PersonalityCoefficients().Profiles;
            return new KokoSim.Engine.Players.PersonalityCoefficients
            {
                AxisSd = AxisSd,
                FactorMin = FactorMin,
                FactorMax = FactorMax,
                SelfGrowthJitterSd = SelfGrowthJitterSd,
                ReceptivenessSlopeHigh = ReceptivenessSlopeHigh,
                ReceptivenessSlopeLow = ReceptivenessSlopeLow,
                DiligenceSlopeHigh = DiligenceSlopeHigh,
                DiligenceSlopeLow = DiligenceSlopeLow,
                BuntSlopeHigh = BuntSlopeHigh,
                BuntSlopeLow = BuntSlopeLow,
                ChanceSlopeHigh = ChanceSlopeHigh,
                ChanceSlopeLow = ChanceSlopeLow,
                MessengerSlope = MessengerSlope,
                Profiles = profiles,
            };
        }
    }

    private sealed class PersonalityProfileDto
    {
        public string Type { get; set; } = "Normal";
        public double SpawnWeight { get; set; }
        public double LeadershipMeanOffset { get; set; }
        public int Receptiveness { get; set; } = 50;
        public int Diligence { get; set; } = 50;
        public int Selflessness { get; set; } = 50;

        public KokoSim.Engine.Players.PersonalityProfile ToModel() => new()
        {
            Type = Enum.TryParse<KokoSim.Engine.Players.Personality>(Type, ignoreCase: true, out var t)
                ? t : throw new InvalidDataException($"未知の性格タイプ: '{Type}'"),
            SpawnWeight = SpawnWeight,
            LeadershipMeanOffset = LeadershipMeanOffset,
            Receptiveness = Receptiveness,
            Diligence = Diligence,
            Selflessness = Selflessness,
        };
    }

    private sealed class PressureDto
    {
        private static readonly PressureCoefficients D = new();
        public int LateInningFrom { get; set; } = D.LateInningFrom;
        public int CloseScoreDiff { get; set; } = D.CloseScoreDiff;
        public int RispPoint { get; set; } = D.RispPoint;
        public int BasesLoadedPoint { get; set; } = D.BasesLoadedPoint;
        public int RetirementPoint { get; set; } = D.RetirementPoint;
        public int MaxIndex { get; set; } = D.MaxIndex;
        public double MultiplierSlope { get; set; } = D.MultiplierSlope;
        public double FatigueNegativeAmplify { get; set; } = D.FatigueNegativeAmplify;
        public double MoraleNeutral { get; set; } = D.MoraleNeutral;
        public double MoraleMitigation { get; set; } = D.MoraleMitigation;

        public PressureCoefficients ToModel() => new()
        {
            LateInningFrom = LateInningFrom,
            CloseScoreDiff = CloseScoreDiff,
            RispPoint = RispPoint,
            BasesLoadedPoint = BasesLoadedPoint,
            RetirementPoint = RetirementPoint,
            MaxIndex = MaxIndex,
            MultiplierSlope = MultiplierSlope,
            FatigueNegativeAmplify = FatigueNegativeAmplify,
            MoraleNeutral = MoraleNeutral,
            MoraleMitigation = MoraleMitigation,
        };
    }

    private sealed class BatteryChemistryDto
    {
        private static readonly BatteryChemistryCoefficients D = new();
        public double LeadershipWeight { get; set; } = D.LeadershipWeight;
        public double ReceptivenessWeight { get; set; } = D.ReceptivenessWeight;
        public double ClashWeight { get; set; } = D.ClashWeight;
        public double WifeRoleWeight { get; set; } = D.WifeRoleWeight;
        public double StartWeight { get; set; } = D.StartWeight;
        public double BondWeight { get; set; } = D.BondWeight;
        public double BondTauInnings { get; set; } = D.BondTauInnings;
        public double OfficialInningWeight { get; set; } = D.OfficialInningWeight;
        public double PracticeInningWeight { get; set; } = D.PracticeInningWeight;
        public double AiInningsPerYear { get; set; } = D.AiInningsPerYear;
        public double LeadFactorPerK { get; set; } = D.LeadFactorPerK;
        public double RattledRecoveryMinK { get; set; } = D.RattledRecoveryMinK;
        public double PinchControlPerK { get; set; } = D.PinchControlPerK;
        public int PinchPressureFrom { get; set; } = D.PinchPressureFrom;

        public BatteryChemistryCoefficients ToModel() => new()
        {
            LeadershipWeight = LeadershipWeight,
            ReceptivenessWeight = ReceptivenessWeight,
            ClashWeight = ClashWeight,
            WifeRoleWeight = WifeRoleWeight,
            StartWeight = StartWeight,
            BondWeight = BondWeight,
            BondTauInnings = BondTauInnings,
            OfficialInningWeight = OfficialInningWeight,
            PracticeInningWeight = PracticeInningWeight,
            AiInningsPerYear = AiInningsPerYear,
            LeadFactorPerK = LeadFactorPerK,
            RattledRecoveryMinK = RattledRecoveryMinK,
            PinchControlPerK = PinchControlPerK,
            PinchPressureFrom = PinchPressureFrom,
        };
    }

    private sealed class CohesionDto
    {
        private static readonly CohesionCoefficients D = new();
        public double CaptainPowerWeight { get; set; } = D.CaptainPowerWeight;
        public double CaptainPowerNeutral { get; set; } = D.CaptainPowerNeutral;
        public int LeaderThreshold { get; set; } = D.LeaderThreshold;
        public double LeaderShareWeight { get; set; } = D.LeaderShareWeight;
        public double LeaderShareNeutral { get; set; } = D.LeaderShareNeutral;
        public double SelfishShareWeight { get; set; } = D.SelfishShareWeight;
        public double SelfishShareNeutral { get; set; } = D.SelfishShareNeutral;
        public double LoneWolfShareWeight { get; set; } = D.LoneWolfShareWeight;
        public double LoneWolfShareNeutral { get; set; } = D.LoneWolfShareNeutral;
        public double SummerCampDelta { get; set; } = D.SummerCampDelta;
        public double WinterCampDelta { get; set; } = D.WinterCampDelta;
        public double ScoldImproveDelta { get; set; } = D.ScoldImproveDelta;
        public double ScoldWorsenDelta { get; set; } = D.ScoldWorsenDelta;
        public double ListenImproveDelta { get; set; } = D.ListenImproveDelta;
        public double ListenWorsenDelta { get; set; } = D.ListenWorsenDelta;
        public double CaptainImproveDeltaBase { get; set; } = D.CaptainImproveDeltaBase;
        public double CaptainImproveDeltaPerPower { get; set; } = D.CaptainImproveDeltaPerPower;
        public double CaptainWorsenDeltaBase { get; set; } = D.CaptainWorsenDeltaBase;
        public double CaptainWorsenDeltaPerPower { get; set; } = D.CaptainWorsenDeltaPerPower;
        public double WeeklyDecay { get; set; } = D.WeeklyDecay;
        public double HighThreshold { get; set; } = D.HighThreshold;
        public double LowThreshold { get; set; } = D.LowThreshold;
        public double MessengerPerCohesion { get; set; } = D.MessengerPerCohesion;
        public double ChoiceProbMin { get; set; } = D.ChoiceProbMin;
        public double ChoiceProbMax { get; set; } = D.ChoiceProbMax;
        public double ChoiceDiligenceWeight { get; set; } = D.ChoiceDiligenceWeight;
        public double ScoldBase { get; set; } = D.ScoldBase;
        public double ScoldReceptivenessWeight { get; set; } = D.ScoldReceptivenessWeight;
        public double ListenBase { get; set; } = D.ListenBase;
        public double ListenReceptivenessWeight { get; set; } = D.ListenReceptivenessWeight;
        public double ListenSelflessnessWeight { get; set; } = D.ListenSelflessnessWeight;
        public double CaptainBase { get; set; } = D.CaptainBase;
        public double CaptainPowerSlope { get; set; } = D.CaptainPowerSlope;
        public double ChoiceCaptainPowerScale { get; set; } = D.ChoiceCaptainPowerScale;
        public double CaptainSubjectLeadershipWeight { get; set; } = D.CaptainSubjectLeadershipWeight;
        public double ErrorStreakCap { get; set; } = D.ErrorStreakCap;
        public double ErrorStreakFloorU { get; set; } = D.ErrorStreakFloorU;
        public double TrainingPerCohesion { get; set; } = D.TrainingPerCohesion;
        public double FlyMixupPerCohesion { get; set; } = D.FlyMixupPerCohesion;
        public double EventWeightCap { get; set; } = D.EventWeightCap;
        public double EventWeightFloorU { get; set; } = D.EventWeightFloorU;

        public CohesionCoefficients ToModel() => new()
        {
            CaptainPowerWeight = CaptainPowerWeight,
            CaptainPowerNeutral = CaptainPowerNeutral,
            LeaderThreshold = LeaderThreshold,
            LeaderShareWeight = LeaderShareWeight,
            LeaderShareNeutral = LeaderShareNeutral,
            SelfishShareWeight = SelfishShareWeight,
            SelfishShareNeutral = SelfishShareNeutral,
            LoneWolfShareWeight = LoneWolfShareWeight,
            LoneWolfShareNeutral = LoneWolfShareNeutral,
            SummerCampDelta = SummerCampDelta,
            WinterCampDelta = WinterCampDelta,
            ScoldImproveDelta = ScoldImproveDelta,
            ScoldWorsenDelta = ScoldWorsenDelta,
            ListenImproveDelta = ListenImproveDelta,
            ListenWorsenDelta = ListenWorsenDelta,
            CaptainImproveDeltaBase = CaptainImproveDeltaBase,
            CaptainImproveDeltaPerPower = CaptainImproveDeltaPerPower,
            CaptainWorsenDeltaBase = CaptainWorsenDeltaBase,
            CaptainWorsenDeltaPerPower = CaptainWorsenDeltaPerPower,
            WeeklyDecay = WeeklyDecay,
            HighThreshold = HighThreshold,
            LowThreshold = LowThreshold,
            MessengerPerCohesion = MessengerPerCohesion,
            ChoiceProbMin = ChoiceProbMin,
            ChoiceProbMax = ChoiceProbMax,
            ChoiceDiligenceWeight = ChoiceDiligenceWeight,
            ScoldBase = ScoldBase,
            ScoldReceptivenessWeight = ScoldReceptivenessWeight,
            ListenBase = ListenBase,
            ListenReceptivenessWeight = ListenReceptivenessWeight,
            ListenSelflessnessWeight = ListenSelflessnessWeight,
            CaptainBase = CaptainBase,
            CaptainPowerSlope = CaptainPowerSlope,
            ChoiceCaptainPowerScale = ChoiceCaptainPowerScale,
            CaptainSubjectLeadershipWeight = CaptainSubjectLeadershipWeight,
            ErrorStreakCap = ErrorStreakCap,
            ErrorStreakFloorU = ErrorStreakFloorU,
            TrainingPerCohesion = TrainingPerCohesion,
            FlyMixupPerCohesion = FlyMixupPerCohesion,
            EventWeightCap = EventWeightCap,
            EventWeightFloorU = EventWeightFloorU,
        };
    }

    private sealed class MomentumDto
    {
        private static readonly MomentumCoefficients D = new();
        public int MaxLevel { get; set; } = D.MaxLevel;
        public int UpsetTierGap1Bonus { get; set; } = D.UpsetTierGap1Bonus;
        public int UpsetTierGap2Bonus { get; set; } = D.UpsetTierGap2Bonus;
        public int WalkoffBonus { get; set; } = D.WalkoffBonus;
        public int ComebackBonus { get; set; } = D.ComebackBonus;
        public int ComebackFromInning { get; set; } = D.ComebackFromInning;
        public int ComebackMinDeficit { get; set; } = D.ComebackMinDeficit;
        public double MultiplierPerLevel { get; set; } = D.MultiplierPerLevel;

        public MomentumCoefficients ToModel() => new()
        {
            MaxLevel = MaxLevel,
            UpsetTierGap1Bonus = UpsetTierGap1Bonus,
            UpsetTierGap2Bonus = UpsetTierGap2Bonus,
            WalkoffBonus = WalkoffBonus,
            ComebackBonus = ComebackBonus,
            ComebackFromInning = ComebackFromInning,
            ComebackMinDeficit = ComebackMinDeficit,
            MultiplierPerLevel = MultiplierPerLevel,
        };
    }

    private sealed class TacticsDto
    {
        private static readonly TacticsCoefficients D = new();
        // 攻撃サイン判断
        public double SacBuntProb { get; set; } = D.SacBuntProb;
        public double SacBuntTieBreakProb { get; set; } = D.SacBuntTieBreakProb;
        public double SacBuntOneOutFactor { get; set; } = D.SacBuntOneOutFactor;
        public double SacBuntMaxAboveLineupMean { get; set; } = D.SacBuntMaxAboveLineupMean;
        public int SacBuntMaxBehind { get; set; } = D.SacBuntMaxBehind;
        public int SacBuntMaxAhead { get; set; } = D.SacBuntMaxAhead;
        public double ContactPlayProb { get; set; } = D.ContactPlayProb;
        public int SqueezeFromInning { get; set; } = D.SqueezeFromInning;
        public double SqueezeProb { get; set; } = D.SqueezeProb;
        public double SqueezeVsInfieldInFactor { get; set; } = D.SqueezeVsInfieldInFactor;
        public double SqueezeVsInfieldDeepFactor { get; set; } = D.SqueezeVsInfieldDeepFactor;
        public int SqueezeMaxDiffAbs { get; set; } = D.SqueezeMaxDiffAbs;
        public int SqueezeMinBunt { get; set; } = D.SqueezeMinBunt;
        public double StealMinSuccess { get; set; } = D.StealMinSuccess;
        public double StealProb { get; set; } = D.StealProb;
        public double StealMinSuccessOneOutOffset { get; set; } = D.StealMinSuccessOneOutOffset;
        public double StealMinSuccessTwoOutOffset { get; set; } = D.StealMinSuccessTwoOutOffset;
        public double StealAttemptLogisticSteepness { get; set; } = D.StealAttemptLogisticSteepness;
        // 三盗・本盗（issue #67）
        public double StealThirdMinSuccess { get; set; } = D.StealThirdMinSuccess;
        public double StealThirdProb { get; set; } = D.StealThirdProb;
        public int StealThirdMaxOuts { get; set; } = D.StealThirdMaxOuts;
        public int StealThirdMaxDiffAbs { get; set; } = D.StealThirdMaxDiffAbs;
        public double DoubleStealMinSuccess { get; set; } = D.DoubleStealMinSuccess;
        public double DoubleStealProb { get; set; } = D.DoubleStealProb;
        public int DoubleStealMaxOuts { get; set; } = D.DoubleStealMaxOuts;
        public int DoubleStealMaxDiffAbs { get; set; } = D.DoubleStealMaxDiffAbs;
        public double HitAndRunProb { get; set; } = D.HitAndRunProb;
        public int HitAndRunMinContact { get; set; } = D.HitAndRunMinContact;
        public int HitAndRunMaxPower { get; set; } = D.HitAndRunMaxPower;
        public double GambleStartMaxSuccess { get; set; } = D.GambleStartMaxSuccess;
        public double GambleStartProb { get; set; } = D.GambleStartProb;
        public int TakeMaxControl { get; set; } = D.TakeMaxControl;
        public double TakeProb { get; set; } = D.TakeProb;
        public double SendHomeMinSuccess { get; set; } = D.SendHomeMinSuccess;
        public double SendHomeTwoOutRelax { get; set; } = D.SendHomeTwoOutRelax;
        public double SendHomeOnHitMinSuccess { get; set; } = D.SendHomeOnHitMinSuccess;
        public double SendHomeOnHitOneOutMinSuccess { get; set; } = D.SendHomeOnHitOneOutMinSuccess;
        public double SendHomeOnHitTwoOutMinSuccess { get; set; } = D.SendHomeOnHitTwoOutMinSuccess;
        public double SendHomeAggressionSpan { get; set; } = D.SendHomeAggressionSpan;
        // 三塁への送り判定（単打の一塁→三塁, Issue #89）
        public double SendThirdMinSuccess { get; set; } = D.SendThirdMinSuccess;
        public double SendFirstToThirdMinSuccess { get; set; } = D.SendFirstToThirdMinSuccess;
        public double SendThirdTwoOutRelax { get; set; } = D.SendThirdTwoOutRelax;
        public double SendThirdAggressionSpan { get; set; } = D.SendThirdAggressionSpan;
        // ゴロ凡打の進塁打の送り判定（二塁→三塁, Issue #318。アウト数を取らない＝2アウト緩和なし）
        public double SendAdvanceMinSuccess { get; set; } = D.SendAdvanceMinSuccess;
        public double SendAdvanceAggressionSpan { get; set; } = D.SendAdvanceAggressionSpan;
        // 犠飛以外のタッチアップの送り判定（design-14 P3-11）
        public double SendTagUpMinSuccess { get; set; } = D.SendTagUpMinSuccess;
        public double SendTagUpAggressionSpan { get; set; } = D.SendTagUpAggressionSpan;
        // 守備指示判断
        public double BuntShiftProb { get; set; } = D.BuntShiftProb;
        public int InfieldInFromInning { get; set; } = D.InfieldInFromInning;
        public int InfieldInMaxLead { get; set; } = D.InfieldInMaxLead;
        public int OutfieldDeepMinPower { get; set; } = D.OutfieldDeepMinPower;
        public double OutfieldDeepAboveLineupMean { get; set; } = D.OutfieldDeepAboveLineupMean;
        public int OutfieldInMaxPower { get; set; } = D.OutfieldInMaxPower;
        public int ControlFirstMaxControl { get; set; } = D.ControlFirstMaxControl;
        public int KeepLowMinPower { get; set; } = D.KeepLowMinPower;
        public int GearPushInningsLeft { get; set; } = D.GearPushInningsLeft;
        public int GearPushMaxDiffAbs { get; set; } = D.GearPushMaxDiffAbs;
        public int GearCoastMinLead { get; set; } = D.GearCoastMinLead;
        // 敬遠（design-14 P1-3）
        public int IntentionalWalkMinPower { get; set; } = D.IntentionalWalkMinPower;
        public int IntentionalWalkFromInning { get; set; } = D.IntentionalWalkFromInning;
        public int IntentionalWalkMaxDiffAbs { get; set; } = D.IntentionalWalkMaxDiffAbs;
        public double IntentionalWalkProb { get; set; } = D.IntentionalWalkProb;
        // 伝令判断
        public int DefenseTimeoutMinPressure { get; set; } = D.DefenseTimeoutMinPressure;
        public int OffenseTimeoutMinPressure { get; set; } = D.OffenseTimeoutMinPressure;
        public int OffenseTimeoutMaxMental { get; set; } = D.OffenseTimeoutMaxMental;
        // 選手交代判断（設計書09 §6, C-2）
        public int PinchHitFromInning { get; set; } = D.PinchHitFromInning;
        public int PinchHitContactCeiling { get; set; } = D.PinchHitContactCeiling;
        public int PinchHitImprovement { get; set; } = D.PinchHitImprovement;
        public int PinchHitMinDiff { get; set; } = D.PinchHitMinDiff;
        public int PinchHitMaxDiff { get; set; } = D.PinchHitMaxDiff;
        public double PinchHitPowerWeight { get; set; } = D.PinchHitPowerWeight;
        public double PinchHitPlatoonBonus { get; set; } = D.PinchHitPlatoonBonus;
        public int PinchHitRispCeilingBonus { get; set; } = D.PinchHitRispCeilingBonus;
        public int PinchRunFromInning { get; set; } = D.PinchRunFromInning;
        public int PinchRunSpeedCeiling { get; set; } = D.PinchRunSpeedCeiling;
        public int PinchRunImprovement { get; set; } = D.PinchRunImprovement;
        public int PinchRunMinDiff { get; set; } = D.PinchRunMinDiff;
        public int PinchRunMaxDiff { get; set; } = D.PinchRunMaxDiff;
        public int DefensiveSubFromInning { get; set; } = D.DefensiveSubFromInning;
        public int DefensiveSubMinLead { get; set; } = D.DefensiveSubMinLead;
        public int DefensiveSubFieldingCeiling { get; set; } = D.DefensiveSubFieldingCeiling;
        public int DefensiveSubImprovement { get; set; } = D.DefensiveSubImprovement;
        // サイン効果
        public double HitAndRunContactBoost { get; set; } = D.HitAndRunContactBoost;
        public double HitAndRunPowerPenalty { get; set; } = D.HitAndRunPowerPenalty;
        public double HitAndRunLaunchPenalty { get; set; } = D.HitAndRunLaunchPenalty;
        public double HitAndRunCaughtPenalty { get; set; } = D.HitAndRunCaughtPenalty;
        public double HitAndRunCaughtSafeMin { get; set; } = D.HitAndRunCaughtSafeMin;
        public double HitAndRunCaughtSafeMax { get; set; } = D.HitAndRunCaughtSafeMax;
        // 打撃姿勢（采配カードの拡充）
        public double GroundBallLaunchPenalty { get; set; } = D.GroundBallLaunchPenalty;
        public double GroundBallContactBoost { get; set; } = D.GroundBallContactBoost;
        public double GroundBallPowerPenalty { get; set; } = D.GroundBallPowerPenalty;
        public double SlugPowerBoost { get; set; } = D.SlugPowerBoost;
        public double SlugLaunchBoost { get; set; } = D.SlugLaunchBoost;
        public double SlugContactPenalty { get; set; } = D.SlugContactPenalty;
        public double WorkCountPitcherAimFactor { get; set; } = D.WorkCountPitcherAimFactor;
        public double WorkCountPitcherScatterFactor { get; set; } = D.WorkCountPitcherScatterFactor;
        public double WorkCountPitcherStraightShareDelta { get; set; } = D.WorkCountPitcherStraightShareDelta;
        public int TakeNoticeWindow { get; set; } = D.TakeNoticeWindow;
        public int TakeNoticeCount { get; set; } = D.TakeNoticeCount;
        public int AheadTakeNoticeWindow { get; set; } = D.AheadTakeNoticeWindow;
        public int AheadTakeNoticeCount { get; set; } = D.AheadTakeNoticeCount;
        public double AheadTakePitcherAimFactor { get; set; } = D.AheadTakePitcherAimFactor;
        public double AheadTakePitcherScatterFactor { get; set; } = D.AheadTakePitcherScatterFactor;
        public double AheadTakePitcherStraightShareDelta { get; set; } = D.AheadTakePitcherStraightShareDelta;
        public double AggressiveSwingLv { get; set; } = D.AggressiveSwingLv;
        public double AggressiveChaseFactor { get; set; } = D.AggressiveChaseFactor;
        public double SqueezeReadBase { get; set; } = D.SqueezeReadBase;
        public double SqueezeReadPerLead { get; set; } = D.SqueezeReadPerLead;
        public double SqueezeReadPitcherSenseSlope { get; set; } = D.SqueezeReadPitcherSenseSlope;
        public double SqueezeReadObviousBonus { get; set; } = D.SqueezeReadObviousBonus;
        public double SqueezeReadMax { get; set; } = D.SqueezeReadMax;
        // 陣形の初期守備位置
        public double InfieldInFactor { get; set; } = D.InfieldInFactor;
        public double InfieldDeepFactor { get; set; } = D.InfieldDeepFactor;
        public double OutfieldInFactor { get; set; } = D.OutfieldInFactor;
        public double OutfieldDeepFactor { get; set; } = D.OutfieldDeepFactor;
        public double BuntShiftCornerChargeFactor { get; set; } = D.BuntShiftCornerChargeFactor;
        // 走者状況の初期守備位置（issue #2122）
        public double FirstBaseHoldFoulOffsetM { get; set; } = D.FirstBaseHoldFoulOffsetM;
        public double FirstBaseHoldHomeOffsetM { get; set; } = D.FirstBaseHoldHomeOffsetM;
        public double DoublePlayLateralShiftM { get; set; } = D.DoublePlayLateralShiftM;
        public double DoublePlayForwardShiftM { get; set; } = D.DoublePlayForwardShiftM;
        public double SecondBasePickoffLateralShiftM { get; set; } = D.SecondBasePickoffLateralShiftM;
        public double DoublePlayShortstopLateralShiftM { get; set; } = D.DoublePlayShortstopLateralShiftM;
        public double DoublePlayShortstopForwardShiftM { get; set; } = D.DoublePlayShortstopForwardShiftM;
        public double ShortstopMaxLateralShiftTowardSecondM { get; set; } = D.ShortstopMaxLateralShiftTowardSecondM;
        public double SecondBaseCoverLeadSeconds { get; set; } = D.SecondBaseCoverLeadSeconds;
        public double LeftBatterSecondBaseShiftXM { get; set; } = D.LeftBatterSecondBaseShiftXM;
        public double LeftBatterSecondBaseShiftZM { get; set; } = D.LeftBatterSecondBaseShiftZM;
        public double LeftBatterShortstopShiftXM { get; set; } = D.LeftBatterShortstopShiftXM;
        public double LeftBatterShortstopShiftZM { get; set; } = D.LeftBatterShortstopShiftZM;
        public double LeftBatterThirdBaseShiftXM { get; set; } = D.LeftBatterThirdBaseShiftXM;
        public double LeftBatterThirdBaseShiftZM { get; set; } = D.LeftBatterThirdBaseShiftZM;
        // 配球方針の重み
        public double FastballHeavyShareDelta { get; set; } = D.FastballHeavyShareDelta;
        public double BreakingHeavyShareDelta { get; set; } = D.BreakingHeavyShareDelta;
        public double ControlFirstAimSigmaFactor { get; set; } = D.ControlFirstAimSigmaFactor;
        public double KeepLowAimYOffsetM { get; set; } = D.KeepLowAimYOffsetM;
        public double InsideAimXOffsetM { get; set; } = D.InsideAimXOffsetM;
        public double PitchAroundOvershootM { get; set; } = D.PitchAroundOvershootM;
        public double PitchAroundWeightLow { get; set; } = D.PitchAroundWeightLow;
        public double PitchAroundWeightOutside { get; set; } = D.PitchAroundWeightOutside;
        public double PitchAroundWeightHigh { get; set; } = D.PitchAroundWeightHigh;
        public double PitchAroundWeightInside { get; set; } = D.PitchAroundWeightInside;
        // 伝令効果・動揺・主将
        public double TimeoutMitigation { get; set; } = D.TimeoutMitigation;
        public int TimeoutDurationPa { get; set; } = D.TimeoutDurationPa;
        public double TimeoutCalmBase { get; set; } = D.TimeoutCalmBase;
        public double TimeoutCalmPerPressure { get; set; } = D.TimeoutCalmPerPressure;
        public double TimeoutSenseSlope { get; set; } = D.TimeoutSenseSlope;
        public int TimeoutSenseNeutral { get; set; } = D.TimeoutSenseNeutral;
        public double RattledControlPenalty { get; set; } = D.RattledControlPenalty;
        public double MessengerLeadershipSlope { get; set; } = D.MessengerLeadershipSlope;
        public int MessengerLeadershipNeutral { get; set; } = D.MessengerLeadershipNeutral;
        public double MessengerSeniorBonus { get; set; } = D.MessengerSeniorBonus;
        public double MessengerFreshmanPenalty { get; set; } = D.MessengerFreshmanPenalty;
        public double MessengerSameGradeBonus { get; set; } = D.MessengerSameGradeBonus;
        public double MessengerFactorMin { get; set; } = D.MessengerFactorMin;
        public double MessengerFactorMax { get; set; } = D.MessengerFactorMax;
        public int AiMessengerPickMinSense { get; set; } = D.AiMessengerPickMinSense;
        public double CaptainMessengerBonusPerPower { get; set; } = D.CaptainMessengerBonusPerPower;
        public double CaptainMessengerFactorMax { get; set; } = D.CaptainMessengerFactorMax;
        public int RattledConsecutiveBaserunners { get; set; } = D.RattledConsecutiveBaserunners;
        public double RattledNegativeAmplify { get; set; } = D.RattledNegativeAmplify;
        public int RattledThresholdMentalOffset { get; set; } = D.RattledThresholdMentalOffset;
        public int RattledRecoveryOuts { get; set; } = D.RattledRecoveryOuts;
        public double CaptainPresencePerPower { get; set; } = D.CaptainPresencePerPower;
        public double CaptainBenchFactor { get; set; } = D.CaptainBenchFactor;
        // 1球采配（設計書15 §2.3, Phase C）
        public double PitchTacticsTwoStrikeForceSwingProb { get; set; } = D.PitchTacticsTwoStrikeForceSwingProb;
        public int PitchTacticsTwoStrikeMinContact { get; set; } = D.PitchTacticsTwoStrikeMinContact;
        public double PitchTacticsThreeZeroTakeProb { get; set; } = D.PitchTacticsThreeZeroTakeProb;
        public int PitchTacticsThreeZeroSwingAwayMinPower { get; set; } = D.PitchTacticsThreeZeroSwingAwayMinPower;
        public int PitchTacticsThreeZeroSwingAwayFromInning { get; set; } = D.PitchTacticsThreeZeroSwingAwayFromInning;
        public int PitchTacticsThreeZeroSwingAwayMaxDiffAbs { get; set; } = D.PitchTacticsThreeZeroSwingAwayMaxDiffAbs;
        public double PitchTacticsPutAwayProb { get; set; } = D.PitchTacticsPutAwayProb;
        public double PitchTacticsInsideAttackProb { get; set; } = D.PitchTacticsInsideAttackProb;
        public int PitchTacticsControlFirstMinBalls { get; set; } = D.PitchTacticsControlFirstMinBalls;

        public TacticsCoefficients ToModel() => new()
        {
            SacBuntProb = SacBuntProb,
            SacBuntTieBreakProb = SacBuntTieBreakProb,
            SacBuntOneOutFactor = SacBuntOneOutFactor,
            SacBuntMaxAboveLineupMean = SacBuntMaxAboveLineupMean,
            SacBuntMaxBehind = SacBuntMaxBehind,
            SacBuntMaxAhead = SacBuntMaxAhead,
            ContactPlayProb = ContactPlayProb,
            SqueezeFromInning = SqueezeFromInning,
            SqueezeProb = SqueezeProb,
            SqueezeVsInfieldInFactor = SqueezeVsInfieldInFactor,
            SqueezeVsInfieldDeepFactor = SqueezeVsInfieldDeepFactor,
            SqueezeMaxDiffAbs = SqueezeMaxDiffAbs,
            SqueezeMinBunt = SqueezeMinBunt,
            StealMinSuccess = StealMinSuccess,
            StealProb = StealProb,
            StealMinSuccessOneOutOffset = StealMinSuccessOneOutOffset,
            StealMinSuccessTwoOutOffset = StealMinSuccessTwoOutOffset,
            StealAttemptLogisticSteepness = StealAttemptLogisticSteepness,
            StealThirdMinSuccess = StealThirdMinSuccess,
            StealThirdProb = StealThirdProb,
            StealThirdMaxOuts = StealThirdMaxOuts,
            StealThirdMaxDiffAbs = StealThirdMaxDiffAbs,
            DoubleStealMinSuccess = DoubleStealMinSuccess,
            DoubleStealProb = DoubleStealProb,
            DoubleStealMaxOuts = DoubleStealMaxOuts,
            DoubleStealMaxDiffAbs = DoubleStealMaxDiffAbs,
            HitAndRunProb = HitAndRunProb,
            HitAndRunMinContact = HitAndRunMinContact,
            HitAndRunMaxPower = HitAndRunMaxPower,
            GambleStartMaxSuccess = GambleStartMaxSuccess,
            GambleStartProb = GambleStartProb,
            TakeMaxControl = TakeMaxControl,
            TakeProb = TakeProb,
            SendHomeMinSuccess = SendHomeMinSuccess,
            SendHomeTwoOutRelax = SendHomeTwoOutRelax,
            SendHomeOnHitMinSuccess = SendHomeOnHitMinSuccess,
            SendHomeOnHitOneOutMinSuccess = SendHomeOnHitOneOutMinSuccess,
            SendHomeOnHitTwoOutMinSuccess = SendHomeOnHitTwoOutMinSuccess,
            SendHomeAggressionSpan = SendHomeAggressionSpan,
            SendThirdMinSuccess = SendThirdMinSuccess,
            SendFirstToThirdMinSuccess = SendFirstToThirdMinSuccess,
            SendThirdTwoOutRelax = SendThirdTwoOutRelax,
            SendThirdAggressionSpan = SendThirdAggressionSpan,
            SendAdvanceMinSuccess = SendAdvanceMinSuccess,
            SendAdvanceAggressionSpan = SendAdvanceAggressionSpan,
            SendTagUpMinSuccess = SendTagUpMinSuccess,
            SendTagUpAggressionSpan = SendTagUpAggressionSpan,
            BuntShiftProb = BuntShiftProb,
            InfieldInFromInning = InfieldInFromInning,
            InfieldInMaxLead = InfieldInMaxLead,
            OutfieldDeepMinPower = OutfieldDeepMinPower,
            OutfieldDeepAboveLineupMean = OutfieldDeepAboveLineupMean,
            OutfieldInMaxPower = OutfieldInMaxPower,
            ControlFirstMaxControl = ControlFirstMaxControl,
            KeepLowMinPower = KeepLowMinPower,
            GearPushInningsLeft = GearPushInningsLeft,
            GearPushMaxDiffAbs = GearPushMaxDiffAbs,
            GearCoastMinLead = GearCoastMinLead,
            IntentionalWalkMinPower = IntentionalWalkMinPower,
            IntentionalWalkFromInning = IntentionalWalkFromInning,
            IntentionalWalkMaxDiffAbs = IntentionalWalkMaxDiffAbs,
            IntentionalWalkProb = IntentionalWalkProb,
            DefenseTimeoutMinPressure = DefenseTimeoutMinPressure,
            OffenseTimeoutMinPressure = OffenseTimeoutMinPressure,
            OffenseTimeoutMaxMental = OffenseTimeoutMaxMental,
            PinchHitFromInning = PinchHitFromInning,
            PinchHitContactCeiling = PinchHitContactCeiling,
            PinchHitImprovement = PinchHitImprovement,
            PinchHitPowerWeight = PinchHitPowerWeight,
            PinchHitPlatoonBonus = PinchHitPlatoonBonus,
            PinchHitRispCeilingBonus = PinchHitRispCeilingBonus,
            PinchHitMinDiff = PinchHitMinDiff,
            PinchHitMaxDiff = PinchHitMaxDiff,
            PinchRunFromInning = PinchRunFromInning,
            PinchRunSpeedCeiling = PinchRunSpeedCeiling,
            PinchRunImprovement = PinchRunImprovement,
            PinchRunMinDiff = PinchRunMinDiff,
            PinchRunMaxDiff = PinchRunMaxDiff,
            DefensiveSubFromInning = DefensiveSubFromInning,
            DefensiveSubMinLead = DefensiveSubMinLead,
            DefensiveSubFieldingCeiling = DefensiveSubFieldingCeiling,
            DefensiveSubImprovement = DefensiveSubImprovement,
            HitAndRunContactBoost = HitAndRunContactBoost,
            HitAndRunPowerPenalty = HitAndRunPowerPenalty,
            HitAndRunLaunchPenalty = HitAndRunLaunchPenalty,
            HitAndRunCaughtPenalty = HitAndRunCaughtPenalty,
            HitAndRunCaughtSafeMin = HitAndRunCaughtSafeMin,
            HitAndRunCaughtSafeMax = HitAndRunCaughtSafeMax,
            GroundBallLaunchPenalty = GroundBallLaunchPenalty,
            GroundBallContactBoost = GroundBallContactBoost,
            GroundBallPowerPenalty = GroundBallPowerPenalty,
            SlugPowerBoost = SlugPowerBoost,
            SlugLaunchBoost = SlugLaunchBoost,
            SlugContactPenalty = SlugContactPenalty,
            WorkCountPitcherAimFactor = WorkCountPitcherAimFactor,
            WorkCountPitcherScatterFactor = WorkCountPitcherScatterFactor,
            WorkCountPitcherStraightShareDelta = WorkCountPitcherStraightShareDelta,
            TakeNoticeWindow = TakeNoticeWindow,
            TakeNoticeCount = TakeNoticeCount,
            AheadTakeNoticeWindow = AheadTakeNoticeWindow,
            AheadTakeNoticeCount = AheadTakeNoticeCount,
            AheadTakePitcherAimFactor = AheadTakePitcherAimFactor,
            AheadTakePitcherScatterFactor = AheadTakePitcherScatterFactor,
            AheadTakePitcherStraightShareDelta = AheadTakePitcherStraightShareDelta,
            AggressiveSwingLv = AggressiveSwingLv,
            AggressiveChaseFactor = AggressiveChaseFactor,
            SqueezeReadBase = SqueezeReadBase,
            SqueezeReadPerLead = SqueezeReadPerLead,
            SqueezeReadPitcherSenseSlope = SqueezeReadPitcherSenseSlope,
            SqueezeReadObviousBonus = SqueezeReadObviousBonus,
            SqueezeReadMax = SqueezeReadMax,
            InfieldInFactor = InfieldInFactor,
            InfieldDeepFactor = InfieldDeepFactor,
            OutfieldInFactor = OutfieldInFactor,
            OutfieldDeepFactor = OutfieldDeepFactor,
            BuntShiftCornerChargeFactor = BuntShiftCornerChargeFactor,
            FirstBaseHoldFoulOffsetM = FirstBaseHoldFoulOffsetM,
            FirstBaseHoldHomeOffsetM = FirstBaseHoldHomeOffsetM,
            DoublePlayLateralShiftM = DoublePlayLateralShiftM,
            DoublePlayForwardShiftM = DoublePlayForwardShiftM,
            SecondBasePickoffLateralShiftM = SecondBasePickoffLateralShiftM,
            DoublePlayShortstopLateralShiftM = DoublePlayShortstopLateralShiftM,
            DoublePlayShortstopForwardShiftM = DoublePlayShortstopForwardShiftM,
            ShortstopMaxLateralShiftTowardSecondM = ShortstopMaxLateralShiftTowardSecondM,
            SecondBaseCoverLeadSeconds = SecondBaseCoverLeadSeconds,
            LeftBatterSecondBaseShiftXM = LeftBatterSecondBaseShiftXM,
            LeftBatterSecondBaseShiftZM = LeftBatterSecondBaseShiftZM,
            LeftBatterShortstopShiftXM = LeftBatterShortstopShiftXM,
            LeftBatterShortstopShiftZM = LeftBatterShortstopShiftZM,
            LeftBatterThirdBaseShiftXM = LeftBatterThirdBaseShiftXM,
            LeftBatterThirdBaseShiftZM = LeftBatterThirdBaseShiftZM,
            FastballHeavyShareDelta = FastballHeavyShareDelta,
            BreakingHeavyShareDelta = BreakingHeavyShareDelta,
            ControlFirstAimSigmaFactor = ControlFirstAimSigmaFactor,
            KeepLowAimYOffsetM = KeepLowAimYOffsetM,
            InsideAimXOffsetM = InsideAimXOffsetM,
            PitchAroundOvershootM = PitchAroundOvershootM,
            PitchAroundWeightLow = PitchAroundWeightLow,
            PitchAroundWeightOutside = PitchAroundWeightOutside,
            PitchAroundWeightHigh = PitchAroundWeightHigh,
            PitchAroundWeightInside = PitchAroundWeightInside,
            TimeoutMitigation = TimeoutMitigation,
            TimeoutDurationPa = TimeoutDurationPa,
            TimeoutCalmBase = TimeoutCalmBase,
            TimeoutCalmPerPressure = TimeoutCalmPerPressure,
            TimeoutSenseSlope = TimeoutSenseSlope,
            TimeoutSenseNeutral = TimeoutSenseNeutral,
            RattledControlPenalty = RattledControlPenalty,
            MessengerLeadershipSlope = MessengerLeadershipSlope,
            MessengerLeadershipNeutral = MessengerLeadershipNeutral,
            MessengerSeniorBonus = MessengerSeniorBonus,
            MessengerFreshmanPenalty = MessengerFreshmanPenalty,
            MessengerSameGradeBonus = MessengerSameGradeBonus,
            MessengerFactorMin = MessengerFactorMin,
            MessengerFactorMax = MessengerFactorMax,
            AiMessengerPickMinSense = AiMessengerPickMinSense,
            CaptainMessengerBonusPerPower = CaptainMessengerBonusPerPower,
            CaptainMessengerFactorMax = CaptainMessengerFactorMax,
            RattledConsecutiveBaserunners = RattledConsecutiveBaserunners,
            RattledNegativeAmplify = RattledNegativeAmplify,
            RattledThresholdMentalOffset = RattledThresholdMentalOffset,
            RattledRecoveryOuts = RattledRecoveryOuts,
            CaptainPresencePerPower = CaptainPresencePerPower,
            CaptainBenchFactor = CaptainBenchFactor,
            PitchTacticsTwoStrikeForceSwingProb = PitchTacticsTwoStrikeForceSwingProb,
            PitchTacticsTwoStrikeMinContact = PitchTacticsTwoStrikeMinContact,
            PitchTacticsThreeZeroTakeProb = PitchTacticsThreeZeroTakeProb,
            PitchTacticsThreeZeroSwingAwayMinPower = PitchTacticsThreeZeroSwingAwayMinPower,
            PitchTacticsThreeZeroSwingAwayFromInning = PitchTacticsThreeZeroSwingAwayFromInning,
            PitchTacticsThreeZeroSwingAwayMaxDiffAbs = PitchTacticsThreeZeroSwingAwayMaxDiffAbs,
            PitchTacticsPutAwayProb = PitchTacticsPutAwayProb,
            PitchTacticsInsideAttackProb = PitchTacticsInsideAttackProb,
            PitchTacticsControlFirstMinBalls = PitchTacticsControlFirstMinBalls,
        };
    }

    private sealed class EnemyAiDto
    {
        private static readonly EnemyAiCoefficients D = new();
        public double OptimalBase { get; set; } = D.OptimalBase;
        public double OptimalPerSense { get; set; } = D.OptimalPerSense;
        public double OptimalFloor { get; set; } = D.OptimalFloor;
        public double OptimalCap { get; set; } = D.OptimalCap;
        public double RecklessOnMissProb { get; set; } = D.RecklessOnMissProb;
        public int SafetyBuntMinTier { get; set; } = D.SafetyBuntMinTier;
        public int StealMinTier { get; set; } = D.StealMinTier;
        public int StealThirdMinTier { get; set; } = D.StealThirdMinTier;
        public int GambleStartMinTier { get; set; } = D.GambleStartMinTier;
        public int SqueezeMinTier { get; set; } = D.SqueezeMinTier;
        public int HitAndRunMinTier { get; set; } = D.HitAndRunMinTier;
        public int DepthMinTier { get; set; } = D.DepthMinTier;
        public int BuntShiftMinTier { get; set; } = D.BuntShiftMinTier;
        public int AdvancedPolicyMinTier { get; set; } = D.AdvancedPolicyMinTier;
        public int InsidePolicyMinTier { get; set; } = D.InsidePolicyMinTier;
        public int GearMinTier { get; set; } = D.GearMinTier;
        public int TimeoutMinTier { get; set; } = D.TimeoutMinTier;
        public int PinchHitMinTier { get; set; } = D.PinchHitMinTier;
        public int PinchRunMinTier { get; set; } = D.PinchRunMinTier;
        public int DefensiveSubMinTier { get; set; } = D.DefensiveSubMinTier;
        public int PitchTacticsMinTier { get; set; } = D.PitchTacticsMinTier;
        public double SmallBallStealFactor { get; set; } = D.SmallBallStealFactor;
        public double SmallBallBuntFactor { get; set; } = D.SmallBallBuntFactor;
        public double SmallBallHitAndRunFactor { get; set; } = D.SmallBallHitAndRunFactor;
        public double SmallBallStealMinSuccessRelax { get; set; } = D.SmallBallStealMinSuccessRelax;
        public double SmallBallGambleStartFactor { get; set; } = D.SmallBallGambleStartFactor;
        public double PowerBuntFactor { get; set; } = D.PowerBuntFactor;
        public double PowerTakeFactor { get; set; } = D.PowerTakeFactor;
        public double PowerSqueezeFactor { get; set; } = D.PowerSqueezeFactor;
        public double DefensiveBuntFactor { get; set; } = D.DefensiveBuntFactor;
        public int DefensiveCoastLeadEarlier { get; set; } = D.DefensiveCoastLeadEarlier;
        public int DefensiveSubInningEarlier { get; set; } = D.DefensiveSubInningEarlier;
        public int SmallBallPinchRunInningEarlier { get; set; } = D.SmallBallPinchRunInningEarlier;
        public int TotalBaseballPinchHitInningEarlier { get; set; } = D.TotalBaseballPinchHitInningEarlier;
        public int TotalBaseballPinchHitCeilingRelax { get; set; } = D.TotalBaseballPinchHitCeilingRelax;
        public int TotalBaseballPinchHitImprovementRelax { get; set; } = D.TotalBaseballPinchHitImprovementRelax;
        public int TotalBaseballPinchRunInningEarlier { get; set; } = D.TotalBaseballPinchRunInningEarlier;
        public int TotalBaseballPinchRunSpeedCeilingRelax { get; set; } = D.TotalBaseballPinchRunSpeedCeilingRelax;
        public double AceDependentDefenseTimeoutKeepProb { get; set; } = D.AceDependentDefenseTimeoutKeepProb;
        // ④ 監督傾向層（issue #55）
        public double BuntHeavyBuntFactor { get; set; } = D.BuntHeavyBuntFactor;
        public double RunAndGunStealFactor { get; set; } = D.RunAndGunStealFactor;
        public double RunAndGunHitAndRunFactor { get; set; } = D.RunAndGunHitAndRunFactor;
        public double RunAndGunStealMinSuccessRelax { get; set; } = D.RunAndGunStealMinSuccessRelax;
        public double AceOveruseRelieveMarginFactor { get; set; } = D.AceOveruseRelieveMarginFactor;
        // AceOveruseHardCapAdd はハードキャップ撤廃（issue #356）で撤去。
        public double QuickHookRelieveMarginFactor { get; set; } = D.QuickHookRelieveMarginFactor;
        public int QuickHookDefensiveSubInningEarlier { get; set; } = D.QuickHookDefensiveSubInningEarlier;
        public int AggressivePinchHitInningEarlier { get; set; } = D.AggressivePinchHitInningEarlier;
        public int AggressivePinchHitCeilingRelax { get; set; } = D.AggressivePinchHitCeilingRelax;
        public int AggressivePinchHitImprovementRelax { get; set; } = D.AggressivePinchHitImprovementRelax;
        public double PromoterConditionWeight { get; set; } = D.PromoterConditionWeight;
        public int PromoterMinConditionStep { get; set; } = D.PromoterMinConditionStep;
        public double SqueezeLoverSqueezeFactor { get; set; } = D.SqueezeLoverSqueezeFactor;
        public int AggressiveGearPushInningsMore { get; set; } = D.AggressiveGearPushInningsMore;
        public int AggressiveGearPushDiffMore { get; set; } = D.AggressiveGearPushDiffMore;
        public int AggressiveGearCoastLeadLater { get; set; } = D.AggressiveGearCoastLeadLater;
        public double CautiousIntentionalWalkProb { get; set; } = D.CautiousIntentionalWalkProb;
        public int CautiousIntentionalWalkMinPowerRelax { get; set; } = D.CautiousIntentionalWalkMinPowerRelax;
        // ⑤ エース温存層（issue #42）
        public int AceRestMinTier { get; set; } = D.AceRestMinTier;
        public double AceRestBase { get; set; } = D.AceRestBase;
        public double AceRestTierGapWeight { get; set; } = D.AceRestTierGapWeight;
        public double AceRestRoundsRemainingWeight { get; set; } = D.AceRestRoundsRemainingWeight;
        public double AceRestFatigueWeight { get; set; } = D.AceRestFatigueWeight;
        public int AceRestFatigueWindowDays { get; set; } = D.AceRestFatigueWindowDays;
        public double AceRestFatigueReferencePitches { get; set; } = D.AceRestFatigueReferencePitches;
        public double AceRestFloor { get; set; } = D.AceRestFloor;
        public double AceRestCap { get; set; } = D.AceRestCap;
        public double AceRestAceDependentFactor { get; set; } = D.AceRestAceDependentFactor;
        public double AceRestDefensiveMindedFactor { get; set; } = D.AceRestDefensiveMindedFactor;
        public double AceRestTotalBaseballFactor { get; set; } = D.AceRestTotalBaseballFactor;
        // ⑥ 高度な継投層（issue #209）
        public int BlowupReliefMinTier { get; set; } = D.BlowupReliefMinTier;
        public int CloseLateReliefMinTier { get; set; } = D.CloseLateReliefMinTier;
        public int RattledReliefMinTier { get; set; } = D.RattledReliefMinTier;
        public int RattledReliefFromInning { get; set; } = D.RattledReliefFromInning;
        public int BlowupRunsInInning { get; set; } = D.BlowupRunsInInning;
        public int CloseLateFromInning { get; set; } = D.CloseLateFromInning;
        public int CloseLateMaxScoreDiff { get; set; } = D.CloseLateMaxScoreDiff;
        public double CloseLateReliefMarginFactor { get; set; } = D.CloseLateReliefMarginFactor;
        public int AceDependentReliefTierPenalty { get; set; } = D.AceDependentReliefTierPenalty;
        public int DefensiveMindedReliefTierBonus { get; set; } = D.DefensiveMindedReliefTierBonus;
        public double TotalBaseballReliefPitchesEarlier { get; set; } = D.TotalBaseballReliefPitchesEarlier;
        public int TotalBaseballReliefFromInning { get; set; } = D.TotalBaseballReliefFromInning;
        // ⑥b 相手校の代打・代走 baseline（issue #1046）
        public int AiPinchHitInningEarlier { get; set; } = D.AiPinchHitInningEarlier;
        public int AiPinchHitCeilingRelax { get; set; } = D.AiPinchHitCeilingRelax;
        public int AiPinchHitImprovementRelax { get; set; } = D.AiPinchHitImprovementRelax;
        public double AiPinchHitPowerWeight { get; set; } = D.AiPinchHitPowerWeight;
        public double AiPinchHitPlatoonBonus { get; set; } = D.AiPinchHitPlatoonBonus;
        public int AiPinchHitRispCeilingBonus { get; set; } = D.AiPinchHitRispCeilingBonus;
        public int AiPinchRunInningEarlier { get; set; } = D.AiPinchRunInningEarlier;
        public int AiPinchRunSpeedCeilingRelax { get; set; } = D.AiPinchRunSpeedCeilingRelax;
        public int AiPinchRunImprovementRelax { get; set; } = D.AiPinchRunImprovementRelax;
        public double AiInsideAttackProb { get; set; } = D.AiInsideAttackProb;
        public int TimeoutReserveMinTier { get; set; } = D.TimeoutReserveMinTier;
        public int TimeoutReserveKeep { get; set; } = D.TimeoutReserveKeep;
        public int TimeoutReserveFromInning { get; set; } = D.TimeoutReserveFromInning;
        public double ReadSensePerPoint { get; set; } = D.ReadSensePerPoint;
        public double ReadTierStep { get; set; } = D.ReadTierStep;
        public int ReadTierNeutral { get; set; } = D.ReadTierNeutral;
        public double ReadMultMin { get; set; } = D.ReadMultMin;
        public double ReadMultMax { get; set; } = D.ReadMultMax;
        // ⑦ 守備位置操作層（issue #255）
        public int DefenseSwapMinTier { get; set; } = D.DefenseSwapMinTier;
        public int DefenseSwapFromInning { get; set; } = D.DefenseSwapFromInning;
        public int DefenseSwapMaxScoreDiff { get; set; } = D.DefenseSwapMaxScoreDiff;
        public double DefenseSwapMinGain { get; set; } = D.DefenseSwapMinGain;
        public int DefensiveMindedSwapTierBonus { get; set; } = D.DefensiveMindedSwapTierBonus;
        public int AceDependentSwapTierPenalty { get; set; } = D.AceDependentSwapTierPenalty;
        public double DefenseWeightCatcher { get; set; } = D.DefenseWeightCatcher;
        public double DefenseWeightShortstop { get; set; } = D.DefenseWeightShortstop;
        public double DefenseWeightCenterField { get; set; } = D.DefenseWeightCenterField;
        public double DefenseWeightSecondBase { get; set; } = D.DefenseWeightSecondBase;
        public double DefenseWeightThirdBase { get; set; } = D.DefenseWeightThirdBase;
        public double DefenseWeightRightField { get; set; } = D.DefenseWeightRightField;
        public double DefenseWeightLeftField { get; set; } = D.DefenseWeightLeftField;
        public double DefenseWeightFirstBase { get; set; } = D.DefenseWeightFirstBase;
        public int DhReleaseMinTier { get; set; } = D.DhReleaseMinTier;
        public int DhReleaseFromInning { get; set; } = D.DhReleaseFromInning;
        public int DhReleaseMaxLead { get; set; } = D.DhReleaseMaxLead;
        public double DhReleaseMinGain { get; set; } = D.DhReleaseMinGain;
        public double DhReleaseBatCost { get; set; } = D.DhReleaseBatCost;
        public int ConvertReliefMinTier { get; set; } = D.ConvertReliefMinTier;
        public double ConvertReliefMinBatting { get; set; } = D.ConvertReliefMinBatting;

        public EnemyAiCoefficients ToModel() => new()
        {
            OptimalBase = OptimalBase,
            OptimalPerSense = OptimalPerSense,
            OptimalFloor = OptimalFloor,
            OptimalCap = OptimalCap,
            RecklessOnMissProb = RecklessOnMissProb,
            SafetyBuntMinTier = SafetyBuntMinTier,
            StealMinTier = StealMinTier,
            StealThirdMinTier = StealThirdMinTier,
            GambleStartMinTier = GambleStartMinTier,
            SqueezeMinTier = SqueezeMinTier,
            HitAndRunMinTier = HitAndRunMinTier,
            DepthMinTier = DepthMinTier,
            BuntShiftMinTier = BuntShiftMinTier,
            AdvancedPolicyMinTier = AdvancedPolicyMinTier,
            InsidePolicyMinTier = InsidePolicyMinTier,
            GearMinTier = GearMinTier,
            TimeoutMinTier = TimeoutMinTier,
            PinchHitMinTier = PinchHitMinTier,
            PinchRunMinTier = PinchRunMinTier,
            DefensiveSubMinTier = DefensiveSubMinTier,
            PitchTacticsMinTier = PitchTacticsMinTier,
            SmallBallStealFactor = SmallBallStealFactor,
            SmallBallBuntFactor = SmallBallBuntFactor,
            SmallBallHitAndRunFactor = SmallBallHitAndRunFactor,
            SmallBallStealMinSuccessRelax = SmallBallStealMinSuccessRelax,
            SmallBallGambleStartFactor = SmallBallGambleStartFactor,
            PowerBuntFactor = PowerBuntFactor,
            PowerTakeFactor = PowerTakeFactor,
            PowerSqueezeFactor = PowerSqueezeFactor,
            DefensiveBuntFactor = DefensiveBuntFactor,
            DefensiveCoastLeadEarlier = DefensiveCoastLeadEarlier,
            DefensiveSubInningEarlier = DefensiveSubInningEarlier,
            SmallBallPinchRunInningEarlier = SmallBallPinchRunInningEarlier,
            TotalBaseballPinchHitInningEarlier = TotalBaseballPinchHitInningEarlier,
            TotalBaseballPinchHitCeilingRelax = TotalBaseballPinchHitCeilingRelax,
            TotalBaseballPinchHitImprovementRelax = TotalBaseballPinchHitImprovementRelax,
            TotalBaseballPinchRunInningEarlier = TotalBaseballPinchRunInningEarlier,
            TotalBaseballPinchRunSpeedCeilingRelax = TotalBaseballPinchRunSpeedCeilingRelax,
            AceDependentDefenseTimeoutKeepProb = AceDependentDefenseTimeoutKeepProb,
            BuntHeavyBuntFactor = BuntHeavyBuntFactor,
            RunAndGunStealFactor = RunAndGunStealFactor,
            RunAndGunHitAndRunFactor = RunAndGunHitAndRunFactor,
            RunAndGunStealMinSuccessRelax = RunAndGunStealMinSuccessRelax,
            AceOveruseRelieveMarginFactor = AceOveruseRelieveMarginFactor,
            QuickHookRelieveMarginFactor = QuickHookRelieveMarginFactor,
            QuickHookDefensiveSubInningEarlier = QuickHookDefensiveSubInningEarlier,
            AggressivePinchHitInningEarlier = AggressivePinchHitInningEarlier,
            AggressivePinchHitCeilingRelax = AggressivePinchHitCeilingRelax,
            AggressivePinchHitImprovementRelax = AggressivePinchHitImprovementRelax,
            PromoterConditionWeight = PromoterConditionWeight,
            PromoterMinConditionStep = PromoterMinConditionStep,
            SqueezeLoverSqueezeFactor = SqueezeLoverSqueezeFactor,
            AggressiveGearPushInningsMore = AggressiveGearPushInningsMore,
            AggressiveGearPushDiffMore = AggressiveGearPushDiffMore,
            AggressiveGearCoastLeadLater = AggressiveGearCoastLeadLater,
            CautiousIntentionalWalkProb = CautiousIntentionalWalkProb,
            CautiousIntentionalWalkMinPowerRelax = CautiousIntentionalWalkMinPowerRelax,
            AceRestMinTier = AceRestMinTier,
            AceRestBase = AceRestBase,
            AceRestTierGapWeight = AceRestTierGapWeight,
            AceRestRoundsRemainingWeight = AceRestRoundsRemainingWeight,
            AceRestFatigueWeight = AceRestFatigueWeight,
            AceRestFatigueWindowDays = AceRestFatigueWindowDays,
            AceRestFatigueReferencePitches = AceRestFatigueReferencePitches,
            AceRestFloor = AceRestFloor,
            AceRestCap = AceRestCap,
            AceRestAceDependentFactor = AceRestAceDependentFactor,
            AceRestDefensiveMindedFactor = AceRestDefensiveMindedFactor,
            AceRestTotalBaseballFactor = AceRestTotalBaseballFactor,
            BlowupReliefMinTier = BlowupReliefMinTier,
            CloseLateReliefMinTier = CloseLateReliefMinTier,
            RattledReliefMinTier = RattledReliefMinTier,
            RattledReliefFromInning = RattledReliefFromInning,
            BlowupRunsInInning = BlowupRunsInInning,
            CloseLateFromInning = CloseLateFromInning,
            CloseLateMaxScoreDiff = CloseLateMaxScoreDiff,
            CloseLateReliefMarginFactor = CloseLateReliefMarginFactor,
            AceDependentReliefTierPenalty = AceDependentReliefTierPenalty,
            DefensiveMindedReliefTierBonus = DefensiveMindedReliefTierBonus,
            TotalBaseballReliefPitchesEarlier = TotalBaseballReliefPitchesEarlier,
            TotalBaseballReliefFromInning = TotalBaseballReliefFromInning,
            AiPinchHitInningEarlier = AiPinchHitInningEarlier,
            AiPinchHitCeilingRelax = AiPinchHitCeilingRelax,
            AiPinchHitImprovementRelax = AiPinchHitImprovementRelax,
            AiPinchHitPowerWeight = AiPinchHitPowerWeight,
            AiPinchHitPlatoonBonus = AiPinchHitPlatoonBonus,
            AiPinchHitRispCeilingBonus = AiPinchHitRispCeilingBonus,
            AiPinchRunInningEarlier = AiPinchRunInningEarlier,
            AiPinchRunSpeedCeilingRelax = AiPinchRunSpeedCeilingRelax,
            AiPinchRunImprovementRelax = AiPinchRunImprovementRelax,
            AiInsideAttackProb = AiInsideAttackProb,
            TimeoutReserveMinTier = TimeoutReserveMinTier,
            TimeoutReserveKeep = TimeoutReserveKeep,
            TimeoutReserveFromInning = TimeoutReserveFromInning,
            ReadSensePerPoint = ReadSensePerPoint,
            ReadTierStep = ReadTierStep,
            ReadTierNeutral = ReadTierNeutral,
            ReadMultMin = ReadMultMin,
            ReadMultMax = ReadMultMax,
            DefenseSwapMinTier = DefenseSwapMinTier,
            DefenseSwapFromInning = DefenseSwapFromInning,
            DefenseSwapMaxScoreDiff = DefenseSwapMaxScoreDiff,
            DefenseSwapMinGain = DefenseSwapMinGain,
            DefensiveMindedSwapTierBonus = DefensiveMindedSwapTierBonus,
            AceDependentSwapTierPenalty = AceDependentSwapTierPenalty,
            DefenseWeightCatcher = DefenseWeightCatcher,
            DefenseWeightShortstop = DefenseWeightShortstop,
            DefenseWeightCenterField = DefenseWeightCenterField,
            DefenseWeightSecondBase = DefenseWeightSecondBase,
            DefenseWeightThirdBase = DefenseWeightThirdBase,
            DefenseWeightRightField = DefenseWeightRightField,
            DefenseWeightLeftField = DefenseWeightLeftField,
            DefenseWeightFirstBase = DefenseWeightFirstBase,
            DhReleaseMinTier = DhReleaseMinTier,
            DhReleaseFromInning = DhReleaseFromInning,
            DhReleaseMaxLead = DhReleaseMaxLead,
            DhReleaseMinGain = DhReleaseMinGain,
            DhReleaseBatCost = DhReleaseBatCost,
            ConvertReliefMinTier = ConvertReliefMinTier,
            ConvertReliefMinBatting = ConvertReliefMinBatting,
        };
    }

    private sealed class RosterDto
    {
        private static readonly RosterCoefficients D = new();
        public double IntakeMean { get; set; } = D.IntakeMean;
        public double IntakeSd { get; set; } = D.IntakeSd;
        public int IntakeMin { get; set; } = D.IntakeMin;
        public int IntakeMax { get; set; } = D.IntakeMax;
        public double PitcherAptitudeBias { get; set; } = D.PitcherAptitudeBias;
        public double PitcherAptitudeWeightSpan { get; set; } = D.PitcherAptitudeWeightSpan;
        public double PitcherRoleGeta { get; set; } = D.PitcherRoleGeta;
        public double PitcherRoleHysteresisBand { get; set; } = D.PitcherRoleHysteresisBand;
        public double PitcherRoleStrengthSlope { get; set; } = D.PitcherRoleStrengthSlope;
        public double PitcherRoleStrengthReference { get; set; } = D.PitcherRoleStrengthReference;
        public double CatcherAptitudeFloor { get; set; } = D.CatcherAptitudeFloor;
        // 総合力（名声由来）
        public double TalentCenterDefault { get; set; } = D.TalentCenterDefault;
        public double IntakeDrop { get; set; } = D.IntakeDrop;
        public double TalentSd { get; set; } = D.TalentSd;
        public double TalentMin { get; set; } = D.TalentMin;
        public double TalentMax { get; set; } = D.TalentMax;
        // 名声→talentCenterフィードバック（Issue #127・#1031で写像を再校正）
        public double FameTalentCenterKnee { get; set; } = D.FameTalentCenterKnee;
        public double FameTalentCenterRampEnd { get; set; } = D.FameTalentCenterRampEnd;
        public double FameTalentCenterSpan { get; set; } = D.FameTalentCenterSpan;
        public double FameTalentCenterTau { get; set; } = D.FameTalentCenterTau;
        // ティア→能力の圧縮（issue #578・Q24 確定2）
        public double TierCompressionPivot { get; set; } = D.TierCompressionPivot;
        public double TierCompressionSlope { get; set; } = D.TierCompressionSlope;
        public double TierCompressionKnee { get; set; } = D.TierCompressionKnee;
        // 凸凹配分
        public double ConcentrationMean { get; set; } = D.ConcentrationMean;
        public double ConcentrationSd { get; set; } = D.ConcentrationSd;
        public int SpecialtyFloor { get; set; } = D.SpecialtyFloor;
        public double OffSpecialtyFactor { get; set; } = D.OffSpecialtyFactor;
        public int OffSpecialtyFloor { get; set; } = D.OffSpecialtyFloor;
        public double DualTalentCorr { get; set; } = D.DualTalentCorr;
        public double DualTalentGateZ { get; set; } = D.DualTalentGateZ;
        public double DualTalentRatioSlope { get; set; } = D.DualTalentRatioSlope;
        // 運動能力ベースライン（中心は名声に半連動, §1.1b-2）
        public double PhysicalMean { get; set; } = D.PhysicalMean;
        public double PhysicalSd { get; set; } = D.PhysicalSd;
        public double PhysicalTalentSlope { get; set; } = D.PhysicalTalentSlope;
        // スタミナLevel→目安投球数の変換（issue #408）
        public double StaminaPitchesIntercept { get; set; } = D.StaminaPitchesIntercept;
        public double StaminaPitchesPerLevel { get; set; } = D.StaminaPitchesPerLevel;
        // 精神力・統率傾向（設計書02 §3 / 09 §8）
        public double MentalMean { get; set; } = D.MentalMean;
        public double MentalSd { get; set; } = D.MentalSd;
        public double LeadershipMean { get; set; } = D.LeadershipMean;
        public double LeadershipSd { get; set; } = D.LeadershipSd;
        public double LeadMean { get; set; } = D.LeadMean;
        public double LeadSd { get; set; } = D.LeadSd;
        public double LeadMentalCorr { get; set; } = D.LeadMentalCorr;
        public double LeadCapMentalCorr { get; set; } = D.LeadCapMentalCorr;
        // AI校の精神力・統率・捕手リード（issue ai-school-mental-fixed-50）
        public double AiMentalStrengthSlope { get; set; } = D.AiMentalStrengthSlope;
        public double AiMentalPerGrade { get; set; } = D.AiMentalPerGrade;
        public double AiStyleMentalBonus { get; set; } = D.AiStyleMentalBonus;
        // AI校の打撃プロフィール（issue ai-roster-power-top-tier-all-sluggers）
        public double AiPowerSkew { get; set; } = D.AiPowerSkew;
        public double AiArmSd { get; set; } = D.AiArmSd;
        public double AiConcentration { get; set; } = D.AiConcentration;
        // AI校の上位集中＝スター型（issue prefecture-dominance-star）
        public double AiStarShare { get; set; } = D.AiStarShare;
        public double AiStarLiftPerPoint { get; set; } = D.AiStarLiftPerPoint;
        public int AiStarHitters { get; set; } = D.AiStarHitters;
        public int AiStarHittersPerCohort { get; set; } = D.AiStarHittersPerCohort;
        public int AiStarPitchersPerCohort { get; set; } = D.AiStarPitchersPerCohort;
        public double AiVelocityCapKnee { get; set; } = D.AiVelocityCapKnee;
        public double AiVelocityCapMidRaw { get; set; } = D.AiVelocityCapMidRaw;
        public double AiVelocityCapMidLevel { get; set; } = D.AiVelocityCapMidLevel;
        public double AiVelocityCapTopRaw { get; set; } = D.AiVelocityCapTopRaw;
        public double AiVelocityCapTopLevel { get; set; } = D.AiVelocityCapTopLevel;
        public double AiStarCastDrop { get; set; } = D.AiStarCastDrop;
        // AI校の打者能力の天井（issue #1066）
        public double AiBatterCapKnee { get; set; } = D.AiBatterCapKnee;
        public double AiBatterCapMidRaw { get; set; } = D.AiBatterCapMidRaw;
        public double AiBatterCapMidLevel { get; set; } = D.AiBatterCapMidLevel;
        public double AiBatterCapTopRaw { get; set; } = D.AiBatterCapTopRaw;
        public double AiBatterCapTopLevel { get; set; } = D.AiBatterCapTopLevel;
        // 投打の利き
        public double ThrowLeftProb { get; set; } = D.ThrowLeftProb;
        public double LeftThrowPitcherBonus { get; set; } = D.LeftThrowPitcherBonus;
        public double LeftThrowStrengthSlope { get; set; } = D.LeftThrowStrengthSlope;
        public double LeftThrowStrengthPivot { get; set; } = D.LeftThrowStrengthPivot;
        public double LeftThrowMax { get; set; } = D.LeftThrowMax;
        public double SwitchProb { get; set; } = D.SwitchProb;
        public double BatLeftGivenRightThrow { get; set; } = D.BatLeftGivenRightThrow;
        public double BatLeftTypeSlope { get; set; } = D.BatLeftTypeSlope;
        public double BatLeftGivenRightThrowMin { get; set; } = D.BatLeftGivenRightThrowMin;
        public double BatLeftGivenRightThrowMax { get; set; } = D.BatLeftGivenRightThrowMax;
        public double BatLeftGivenLeftThrow { get; set; } = D.BatLeftGivenLeftThrow;
        // 対左投手経験の初期値・AI近似（issue #1072）
        public double LeftExperienceInitialMeanPa { get; set; } = D.LeftExperienceInitialMeanPa;
        public double LeftExperienceInitialSpreadPa { get; set; } = D.LeftExperienceInitialSpreadPa;
        public double LeftExperienceAiPaPerYear { get; set; } = D.LeftExperienceAiPaPerYear;
        // 投手球速（地肩＋投手センス）
        public double PitcherSenseBonus { get; set; } = D.PitcherSenseBonus;
        public double NonPitcherSenseFactor { get; set; } = D.NonPitcherSenseFactor;
        public double PitcherSenseSd { get; set; } = D.PitcherSenseSd;
        public double PitcherSenseMean { get; set; } = D.PitcherSenseMean;
        public double PitcherSenseIndependentSd { get; set; } = D.PitcherSenseIndependentSd;
        public double VelocityArmWeight { get; set; } = D.VelocityArmWeight;
        public double VelocitySenseWeight { get; set; } = D.VelocitySenseWeight;
        // 伸びしろ
        public double GrowthMean { get; set; } = D.GrowthMean;
        public double GrowthSd { get; set; } = D.GrowthSd;
        public double GrowthMin { get; set; } = D.GrowthMin;
        public double GrowthMax { get; set; } = D.GrowthMax;
        public double LateGrowthBonus { get; set; } = D.LateGrowthBonus;
        // 才能上限
        public double CapGapMean { get; set; } = D.CapGapMean;
        public double MentalCapGapMean { get; set; } = D.MentalCapGapMean;
        public double CapGapSd { get; set; } = D.CapGapSd;
        public double LateCapBonus { get; set; } = D.LateCapBonus;
        public double SkillCapGapBonus { get; set; } = D.SkillCapGapBonus;
        // 成長タイプの分野別化（issue #866）
        public double GrowthDomainSameProb { get; set; } = D.GrowthDomainSameProb;
        public double GrowthTypeEarlyCutoff { get; set; } = D.GrowthTypeEarlyCutoff;
        public double GrowthTypeStandardCutoff { get; set; } = D.GrowthTypeStandardCutoff;
        // 能力ごとの伸びやすさ（得意分野・issue #2066）
        public double AbilityGrowthAptitudeMean { get; set; } = D.AbilityGrowthAptitudeMean;
        public double AbilityGrowthAptitudeSd { get; set; } = D.AbilityGrowthAptitudeSd;
        public double AbilityGrowthAptitudeMin { get; set; } = D.AbilityGrowthAptitudeMin;
        public double AbilityGrowthAptitudeMax { get; set; } = D.AbilityGrowthAptitudeMax;
        public double AbilityGrowthAptitudeLeanProb { get; set; } = D.AbilityGrowthAptitudeLeanProb;
        public double UntrainedArmToVelocityFactor { get; set; } = D.UntrainedArmToVelocityFactor;
        public double UntrainedVelocitySd { get; set; } = D.UntrainedVelocitySd;
        public double UntrainedControlBase { get; set; } = D.UntrainedControlBase;
        public double UntrainedControlSd { get; set; } = D.UntrainedControlSd;
        public double UntrainedStaminaBase { get; set; } = D.UntrainedStaminaBase;
        public double UntrainedStaminaSd { get; set; } = D.UntrainedStaminaSd;
        public double UntrainedPitchRankBase { get; set; } = D.UntrainedPitchRankBase;
        public double UntrainedPitchRankSd { get; set; } = D.UntrainedPitchRankSd;
        public double SpeedCapGapFactor { get; set; } = D.SpeedCapGapFactor;
        public double ProdigyProb { get; set; } = D.ProdigyProb;
        // 変化球レパートリー（設計書02 §2.2）
        public double PitcherSecondPitchProb { get; set; } = D.PitcherSecondPitchProb;
        public double PitcherThirdPitchProb { get; set; } = D.PitcherThirdPitchProb;
        public double FielderBreakingProb { get; set; } = D.FielderBreakingProb;
        public double PitchOffsetSd { get; set; } = D.PitchOffsetSd;
        public double ProspectSlowCurveWeight { get; set; } = D.ProspectSlowCurveWeight;
        public double ProspectSweeperWeight { get; set; } = D.ProspectSweeperWeight;
        // 守備位置適性の初期分布（設計書01 §1.1, 創発モデル）
        public double AptitudeBaseMean { get; set; } = D.AptitudeBaseMean;
        public double AptitudeBaseSd { get; set; } = D.AptitudeBaseSd;
        public double AptitudeGroupAffinitySd { get; set; } = D.AptitudeGroupAffinitySd;
        public double AptitudePositionNoiseSd { get; set; } = D.AptitudePositionNoiseSd;
        // 球質タイプ（本格派/技巧派/軟投派）: 出現割合と配分オフセット。自校・AI校で共有する。
        public double ArchetypePowerShare { get; set; } = AD.PowerShare;
        public double ArchetypeFinesseShare { get; set; } = AD.FinesseShare;
        public double ArchetypeSoftTossShare { get; set; } = AD.SoftTossShare;
        public double ArchetypeFlamethrowerShare { get; set; } = AD.FlamethrowerShare;
        public double ArchetypePinpointShare { get; set; } = AD.PinpointShare;
        public double ArchetypeBreakingBallArtistShare { get; set; } = AD.BreakingBallArtistShare;
        public double ArchetypePowerVelocity { get; set; } = AD.PowerVelocity;
        public double ArchetypePowerControl { get; set; } = AD.PowerControl;
        public double ArchetypePowerStamina { get; set; } = AD.PowerStamina;
        public double ArchetypePowerPitchRank { get; set; } = AD.PowerPitchRank;
        public double ArchetypeFinesseVelocity { get; set; } = AD.FinesseVelocity;
        public double ArchetypeFinesseControl { get; set; } = AD.FinesseControl;
        public double ArchetypeFinesseStamina { get; set; } = AD.FinesseStamina;
        public double ArchetypeFinessePitchRank { get; set; } = AD.FinessePitchRank;
        public double ArchetypeSoftTossVelocity { get; set; } = AD.SoftTossVelocity;
        public double ArchetypeSoftTossControl { get; set; } = AD.SoftTossControl;
        public double ArchetypeSoftTossStamina { get; set; } = AD.SoftTossStamina;
        public double ArchetypeSoftTossPitchRank { get; set; } = AD.SoftTossPitchRank;
        public double ArchetypeFlamethrowerVelocity { get; set; } = AD.FlamethrowerVelocity;
        public double ArchetypeFlamethrowerControl { get; set; } = AD.FlamethrowerControl;
        public double ArchetypeFlamethrowerControlFactor { get; set; } = AD.FlamethrowerControlFactor;
        public double ArchetypeFlamethrowerStamina { get; set; } = AD.FlamethrowerStamina;
        public double ArchetypeFlamethrowerPitchRank { get; set; } = AD.FlamethrowerPitchRank;
        public double ArchetypePinpointVelocity { get; set; } = AD.PinpointVelocity;
        public double ArchetypePinpointControl { get; set; } = AD.PinpointControl;
        public double ArchetypePinpointStamina { get; set; } = AD.PinpointStamina;
        public double ArchetypePinpointPitchRank { get; set; } = AD.PinpointPitchRank;
        public double ArchetypeBreakingBallArtistVelocity { get; set; } = AD.BreakingBallArtistVelocity;
        public double ArchetypeBreakingBallArtistControl { get; set; } = AD.BreakingBallArtistControl;
        public double ArchetypeBreakingBallArtistStamina { get; set; } = AD.BreakingBallArtistStamina;
        public double ArchetypeBreakingBallArtistPitchRank { get; set; } = AD.BreakingBallArtistPitchRank;
        // 投法（サイドスロー, 設計書02 §2.2・issue #1974）: 出現割合と球速への下げ幅。自校・AI校で共有する。
        public double SidearmShare { get; set; } = D.SidearmShare;
        public double SidearmVelocityLevelPenalty { get; set; } = D.SidearmVelocityLevelPenalty;
        // 投げ方の癖（issue #1975）: 投法の中心のまわりの個人差（σと打ち切り）。
        public double QuirkReleaseHeightSigmaM { get; set; } = D.QuirkReleaseHeightSigmaM;
        public double QuirkReleaseHeightClipM { get; set; } = D.QuirkReleaseHeightClipM;
        public double QuirkReleaseSideSigmaM { get; set; } = D.QuirkReleaseSideSigmaM;
        public double QuirkReleaseSideClipM { get; set; } = D.QuirkReleaseSideClipM;
        public double QuirkSpinTiltSigmaDeg { get; set; } = D.QuirkSpinTiltSigmaDeg;
        public double QuirkSpinTiltClipDeg { get; set; } = D.QuirkSpinTiltClipDeg;
        public double QuirkExtensionSigmaM { get; set; } = D.QuirkExtensionSigmaM;
        public double QuirkExtensionClipM { get; set; } = D.QuirkExtensionClipM;
        // 隠し能力（親 issue #2043）の生成のばらつき。打球方向のくせ（#2045）。
        public double PullTendencySigmaDeg { get; set; } = D.PullTendencySigmaDeg;
        public double PullTendencyClipDeg { get; set; } = D.PullTendencyClipDeg;
        // 球の重さ（#2055）。
        public double PitcherHeavyBallSigmaPct { get; set; } = D.PitcherHeavyBallSigmaPct;
        public double PitcherHeavyBallClipPct { get; set; } = D.PitcherHeavyBallClipPct;
        // ゴロ・フライを打たせる（#2056）。
        public double PitcherGroundballSigmaDeg { get; set; } = D.PitcherGroundballSigmaDeg;
        public double PitcherGroundballClipDeg { get; set; } = D.PitcherGroundballClipDeg;
        // 攻め・かわし（#2061）。
        public double PitcherAttackSigmaLv { get; set; } = D.PitcherAttackSigmaLv;
        public double PitcherAttackClipLv { get; set; } = D.PitcherAttackClipLv;
        // 腕の振り（#2062）。
        public double PitcherArmDeceptionSigmaLv { get; set; } = D.PitcherArmDeceptionSigmaLv;
        public double PitcherArmDeceptionClipLv { get; set; } = D.PitcherArmDeceptionClipLv;
        // 変化球対応（#2048）。
        public double BatterCurveballAdjustmentSigmaLv { get; set; } = D.BatterCurveballAdjustmentSigmaLv;
        public double BatterCurveballAdjustmentClipLv { get; set; } = D.BatterCurveballAdjustmentClipLv;
        // コースの得意（#2049）。
        public double BatterZoneSideSigma { get; set; } = D.BatterZoneSideSigma;
        public double BatterZoneSideClip { get; set; } = D.BatterZoneSideClip;
        public double BatterZoneHeightSigma { get; set; } = D.BatterZoneHeightSigma;
        public double BatterZoneHeightClip { get; set; } = D.BatterZoneHeightClip;
        public double BatterVerticalBreakingSigmaLv { get; set; } = D.BatterVerticalBreakingSigmaLv;
        public double BatterVerticalBreakingClipLv { get; set; } = D.BatterVerticalBreakingClipLv;
        // 左右対応（#2050）。
        public double BatterSameSidePitcherSigma { get; set; } = D.BatterSameSidePitcherSigma;
        public double BatterSameSidePitcherClip { get; set; } = D.BatterSameSidePitcherClip;
        // 左右の得意・苦手（投手・#2073）。
        public double PitcherPlatoonSigmaLv { get; set; } = D.PitcherPlatoonSigmaLv;
        public double PitcherPlatoonClipLv { get; set; } = D.PitcherPlatoonClipLv;
        // フレーミング（捕手・#2072）。
        public double CatcherFramingSigmaLogit { get; set; } = D.CatcherFramingSigmaLogit;
        public double CatcherFramingClipLogit { get; set; } = D.CatcherFramingClipLogit;
        // 回転効率（#2054）。
        public double PitcherSpinEfficiencySigmaPct { get; set; } = D.PitcherSpinEfficiencySigmaPct;
        public double PitcherSpinEfficiencyClipPct { get; set; } = D.PitcherSpinEfficiencyClipPct;
        // 制球の形（#2057）。
        public double PitcherControlShapeSigmaRatio { get; set; } = D.PitcherControlShapeSigmaRatio;
        public double PitcherControlShapeClipRatio { get; set; } = D.PitcherControlShapeClipRatio;
        // 球種ごとの制球（#2058）。
        public double PitcherPitchControlSigmaLv { get; set; } = D.PitcherPitchControlSigmaLv;
        public double PitcherPitchControlClipLv { get; set; } = D.PitcherPitchControlClipLv;
        // スイングスピード（#2044）。
        public double BatterSwingSpeedSigmaLv { get; set; } = D.BatterSwingSpeedSigmaLv;
        public double BatterSwingSpeedClipLv { get; set; } = D.BatterSwingSpeedClipLv;
        public double BatterAggressivenessSigmaLv { get; set; } = D.BatterAggressivenessSigmaLv;
        public double BatterAggressivenessClipLv { get; set; } = D.BatterAggressivenessClipLv;
        public double BatterSpeedChangeSigmaLv { get; set; } = D.BatterSpeedChangeSigmaLv;
        public double BatterSpeedChangeClipLv { get; set; } = D.BatterSpeedChangeClipLv;
        public double PitcherSpeedSpreadSigmaLv { get; set; } = D.PitcherSpeedSpreadSigmaLv;
        public double PitcherSpeedSpreadClipLv { get; set; } = D.PitcherSpeedSpreadClipLv;
        public double PitcherRecoverySigmaDays { get; set; } = D.PitcherRecoverySigmaDays;
        public double PitcherRecoveryClipDays { get; set; } = D.PitcherRecoveryClipDays;
        public double FieldingBreakdownSigmaLv { get; set; } = D.FieldingBreakdownSigmaLv;
        public double FieldingBreakdownClipLv { get; set; } = D.FieldingBreakdownClipLv;
        // 打者の型（issue #1066）: 出現割合と配分オフセット。AI校の永続ロスターだけが使う。
        public double BatterArchetypePowerHitterShare { get; set; } = BAD.PowerHitterShare;
        public double BatterArchetypeRawSluggerShare { get; set; } = BAD.RawSluggerShare;
        public double BatterArchetypeGapHitterShare { get; set; } = BAD.GapHitterShare;
        public double BatterArchetypeSpeedyContactShare { get; set; } = BAD.SpeedyContactShare;
        public double BatterArchetypeEyeHitterShare { get; set; } = BAD.EyeHitterShare;
        public double BatterArchetypeSmallBallShare { get; set; } = BAD.SmallBallShare;
        public double BatterArchetypeStealSpecialistShare { get; set; } = BAD.StealSpecialistShare;
        public double BatterArchetypeDefenseSpecialistShare { get; set; } = BAD.DefenseSpecialistShare;
        public double BatterArchetypeStrongArmShare { get; set; } = BAD.StrongArmShare;
        public double BatterArchetypeCerebralCatcherShare { get; set; } = BAD.CerebralCatcherShare;
        public double BatterArchetypeOneToolShare { get; set; } = BAD.OneToolShare;
        public double BatterArchetypePowerHitterPower { get; set; } = BAD.PowerHitterPower;
        public double BatterArchetypePowerHitterSpeed { get; set; } = BAD.PowerHitterSpeed;
        public double BatterArchetypePowerHitterFielding { get; set; } = BAD.PowerHitterFielding;
        public double BatterArchetypeRawSluggerPower { get; set; } = BAD.RawSluggerPower;
        public double BatterArchetypeRawSluggerContact { get; set; } = BAD.RawSluggerContact;
        public double BatterArchetypeRawSluggerDiscipline { get; set; } = BAD.RawSluggerDiscipline;
        public double BatterArchetypeGapHitterContact { get; set; } = BAD.GapHitterContact;
        public double BatterArchetypeGapHitterPower { get; set; } = BAD.GapHitterPower;
        public double BatterArchetypeGapHitterSpeed { get; set; } = BAD.GapHitterSpeed;
        public double BatterArchetypeGapHitterLaunch { get; set; } = BAD.GapHitterLaunch;
        public double BatterArchetypeSpeedyContactSpeed { get; set; } = BAD.SpeedyContactSpeed;
        public double BatterArchetypeSpeedyContactContact { get; set; } = BAD.SpeedyContactContact;
        public double BatterArchetypeSpeedyContactPower { get; set; } = BAD.SpeedyContactPower;
        public double BatterArchetypeEyeHitterDiscipline { get; set; } = BAD.EyeHitterDiscipline;
        public double BatterArchetypeEyeHitterContact { get; set; } = BAD.EyeHitterContact;
        public double BatterArchetypeEyeHitterPower { get; set; } = BAD.EyeHitterPower;
        public double BatterArchetypeSmallBallBunt { get; set; } = BAD.SmallBallBunt;
        public double BatterArchetypeSmallBallBaserunning { get; set; } = BAD.SmallBallBaserunning;
        public double BatterArchetypeSmallBallPower { get; set; } = BAD.SmallBallPower;
        public double BatterArchetypeStealSpecialistSpeed { get; set; } = BAD.StealSpecialistSpeed;
        public double BatterArchetypeStealSpecialistSteal { get; set; } = BAD.StealSpecialistSteal;
        public double BatterArchetypeStealSpecialistContact { get; set; } = BAD.StealSpecialistContact;
        public double BatterArchetypeStealSpecialistPower { get; set; } = BAD.StealSpecialistPower;
        public double BatterArchetypeStealSpecialistDiscipline { get; set; } = BAD.StealSpecialistDiscipline;
        public double BatterArchetypeDefenseSpecialistFielding { get; set; } = BAD.DefenseSpecialistFielding;
        public double BatterArchetypeDefenseSpecialistCatching { get; set; } = BAD.DefenseSpecialistCatching;
        public double BatterArchetypeDefenseSpecialistContact { get; set; } = BAD.DefenseSpecialistContact;
        public double BatterArchetypeDefenseSpecialistPower { get; set; } = BAD.DefenseSpecialistPower;
        public double BatterArchetypeDefenseSpecialistDiscipline { get; set; } = BAD.DefenseSpecialistDiscipline;
        public double BatterArchetypeStrongArmArmStrength { get; set; } = BAD.StrongArmArmStrength;
        public double BatterArchetypeStrongArmThrowAccuracy { get; set; } = BAD.StrongArmThrowAccuracy;
        public double BatterArchetypeStrongArmContact { get; set; } = BAD.StrongArmContact;
        public double BatterArchetypeCerebralCatcherLead { get; set; } = BAD.CerebralCatcherLead;
        public double BatterArchetypeCerebralCatcherCatching { get; set; } = BAD.CerebralCatcherCatching;
        public double BatterArchetypeCerebralCatcherSpeed { get; set; } = BAD.CerebralCatcherSpeed;
        public double BatterArchetypeOneToolFocusBonus { get; set; } = BAD.OneToolFocusBonus;
        public double BatterArchetypeOneToolOtherPenalty { get; set; } = BAD.OneToolOtherPenalty;
        public double BatterArchetypeGrowthWeightPerOffsetPoint { get; set; } = BAD.GrowthWeightPerOffsetPoint;
        public double BatterArchetypeGrowthWeightMin { get; set; } = BAD.GrowthWeightMin;
        public double BatterArchetypeGrowthWeightMax { get; set; } = BAD.GrowthWeightMax;
        public double BatterArchetypeIntensityPivot { get; set; } = BAD.IntensityPivot;
        public double BatterArchetypeIntensitySpan { get; set; } = BAD.IntensitySpan;
        public double BatterArchetypeIntensityMax { get; set; } = BAD.IntensityMax;
        public double BatterArchetypeIntensityAboveOneSlope { get; set; } = BAD.IntensityAboveOneSlope;
        public double BatterArchetypeGrowthSolveMaxG { get; set; } = BAD.GrowthSolveMaxG;
        // 打順編成＋DH使用判断（issue #54, 設計書11 §4）。自校・AI校で共有する。
        public double LineupLeadoffDisciplineWeight { get; set; } = LD.LeadoffDisciplineWeight;
        public double LineupLeadoffContactWeight { get; set; } = LD.LeadoffContactWeight;
        public double LineupLeadoffSpeedWeight { get; set; } = LD.LeadoffSpeedWeight;
        public double LineupSecondContactWeight { get; set; } = LD.SecondContactWeight;
        public double LineupSecondBuntWeight { get; set; } = LD.SecondBuntWeight;
        public double LineupOverallContactWeight { get; set; } = LD.OverallContactWeight;
        public double LineupOverallPowerWeight { get; set; } = LD.OverallPowerWeight;
        public double LineupDhPitcherBattingGap { get; set; } = LD.DhPitcherBattingGap;
        public double LineupPitcherBattingOrderGap { get; set; } = LD.PitcherBattingOrderGap;
        public double LineupSmallBallSpeedWeight { get; set; } = LD.SmallBallSpeedWeight;
        public double LineupPowerHittingContactWeight { get; set; } = LD.PowerHittingContactWeight;
        public double LineupPowerHittingPowerWeight { get; set; } = LD.PowerHittingPowerWeight;
        public double LineupHandBalanceBonus { get; set; } = LD.HandBalanceBonus;

        // 校風の型（能力配分の学校単位の偏り・issue #1691）。
        public double SchoolStyleSharpnessMin { get; set; } = SSD.SharpnessMin;
        public double SchoolStyleSharpnessMax { get; set; } = SSD.SharpnessMax;
        public double SchoolStylePowerHittingBatting { get; set; } = SSD.PowerHittingBatting;
        public double SchoolStylePowerHittingPitching { get; set; } = SSD.PowerHittingPitching;
        public double SchoolStylePowerHittingDefense { get; set; } = SSD.PowerHittingDefense;
        public double SchoolStyleDefensiveMindedPitching { get; set; } = SSD.DefensiveMindedPitching;
        public double SchoolStyleDefensiveMindedDefense { get; set; } = SSD.DefensiveMindedDefense;
        public double SchoolStyleDefensiveMindedBatting { get; set; } = SSD.DefensiveMindedBatting;
        public double SchoolStyleSmallBallMobility { get; set; } = SSD.SmallBallMobility;
        public double SchoolStyleSmallBallPower { get; set; } = SSD.SmallBallPower;
        public double SchoolStyleAceDependentAceBoost { get; set; } = SSD.AceDependentAceBoost;
        public double SchoolStyleAceDependentOthersPenalty { get; set; } = SSD.AceDependentOthersPenalty;

        private static readonly PitcherArchetypeCoefficients AD = new();
        private static readonly KokoSim.Engine.Players.BatterArchetypeCoefficients BAD = new();
        private static readonly LineupCoefficients LD = new();
        private static readonly KokoSim.Engine.Players.SchoolStyleCoefficients SSD = new();

        public RosterCoefficients ToModel() => new()
        {
            Archetypes = new PitcherArchetypeCoefficients
            {
                PowerShare = ArchetypePowerShare,
                FinesseShare = ArchetypeFinesseShare,
                SoftTossShare = ArchetypeSoftTossShare,
                FlamethrowerShare = ArchetypeFlamethrowerShare,
                PinpointShare = ArchetypePinpointShare,
                BreakingBallArtistShare = ArchetypeBreakingBallArtistShare,
                PowerVelocity = ArchetypePowerVelocity,
                PowerControl = ArchetypePowerControl,
                PowerStamina = ArchetypePowerStamina,
                PowerPitchRank = ArchetypePowerPitchRank,
                FinesseVelocity = ArchetypeFinesseVelocity,
                FinesseControl = ArchetypeFinesseControl,
                FinesseStamina = ArchetypeFinesseStamina,
                FinessePitchRank = ArchetypeFinessePitchRank,
                SoftTossVelocity = ArchetypeSoftTossVelocity,
                SoftTossControl = ArchetypeSoftTossControl,
                SoftTossStamina = ArchetypeSoftTossStamina,
                SoftTossPitchRank = ArchetypeSoftTossPitchRank,
                FlamethrowerVelocity = ArchetypeFlamethrowerVelocity,
                FlamethrowerControl = ArchetypeFlamethrowerControl,
                FlamethrowerControlFactor = ArchetypeFlamethrowerControlFactor,
                FlamethrowerStamina = ArchetypeFlamethrowerStamina,
                FlamethrowerPitchRank = ArchetypeFlamethrowerPitchRank,
                PinpointVelocity = ArchetypePinpointVelocity,
                PinpointControl = ArchetypePinpointControl,
                PinpointStamina = ArchetypePinpointStamina,
                PinpointPitchRank = ArchetypePinpointPitchRank,
                BreakingBallArtistVelocity = ArchetypeBreakingBallArtistVelocity,
                BreakingBallArtistControl = ArchetypeBreakingBallArtistControl,
                BreakingBallArtistStamina = ArchetypeBreakingBallArtistStamina,
                BreakingBallArtistPitchRank = ArchetypeBreakingBallArtistPitchRank,
            },
            SidearmShare = SidearmShare,
            SidearmVelocityLevelPenalty = SidearmVelocityLevelPenalty,
            QuirkReleaseHeightSigmaM = QuirkReleaseHeightSigmaM,
            QuirkReleaseHeightClipM = QuirkReleaseHeightClipM,
            QuirkReleaseSideSigmaM = QuirkReleaseSideSigmaM,
            QuirkReleaseSideClipM = QuirkReleaseSideClipM,
            QuirkSpinTiltSigmaDeg = QuirkSpinTiltSigmaDeg,
            QuirkSpinTiltClipDeg = QuirkSpinTiltClipDeg,
            QuirkExtensionSigmaM = QuirkExtensionSigmaM,
            QuirkExtensionClipM = QuirkExtensionClipM,
            PullTendencySigmaDeg = PullTendencySigmaDeg,
            PullTendencyClipDeg = PullTendencyClipDeg,
            PitcherHeavyBallSigmaPct = PitcherHeavyBallSigmaPct,
            PitcherHeavyBallClipPct = PitcherHeavyBallClipPct,
            PitcherGroundballSigmaDeg = PitcherGroundballSigmaDeg,
            PitcherGroundballClipDeg = PitcherGroundballClipDeg,
            PitcherAttackSigmaLv = PitcherAttackSigmaLv,
            PitcherAttackClipLv = PitcherAttackClipLv,
            PitcherArmDeceptionSigmaLv = PitcherArmDeceptionSigmaLv,
            PitcherArmDeceptionClipLv = PitcherArmDeceptionClipLv,
            BatterCurveballAdjustmentSigmaLv = BatterCurveballAdjustmentSigmaLv,
            BatterCurveballAdjustmentClipLv = BatterCurveballAdjustmentClipLv,
            BatterZoneSideSigma = BatterZoneSideSigma,
            BatterZoneSideClip = BatterZoneSideClip,
            BatterZoneHeightSigma = BatterZoneHeightSigma,
            BatterZoneHeightClip = BatterZoneHeightClip,
            BatterVerticalBreakingSigmaLv = BatterVerticalBreakingSigmaLv,
            BatterVerticalBreakingClipLv = BatterVerticalBreakingClipLv,
            BatterSameSidePitcherSigma = BatterSameSidePitcherSigma,
            BatterSameSidePitcherClip = BatterSameSidePitcherClip,
            PitcherPlatoonSigmaLv = PitcherPlatoonSigmaLv,
            PitcherPlatoonClipLv = PitcherPlatoonClipLv,
            CatcherFramingSigmaLogit = CatcherFramingSigmaLogit,
            CatcherFramingClipLogit = CatcherFramingClipLogit,
            PitcherSpinEfficiencySigmaPct = PitcherSpinEfficiencySigmaPct,
            PitcherSpinEfficiencyClipPct = PitcherSpinEfficiencyClipPct,
            PitcherControlShapeSigmaRatio = PitcherControlShapeSigmaRatio,
            PitcherControlShapeClipRatio = PitcherControlShapeClipRatio,
            PitcherPitchControlSigmaLv = PitcherPitchControlSigmaLv,
            PitcherPitchControlClipLv = PitcherPitchControlClipLv,
            BatterSwingSpeedSigmaLv = BatterSwingSpeedSigmaLv,
            BatterSwingSpeedClipLv = BatterSwingSpeedClipLv,
            BatterAggressivenessSigmaLv = BatterAggressivenessSigmaLv,
            BatterAggressivenessClipLv = BatterAggressivenessClipLv,
            BatterSpeedChangeSigmaLv = BatterSpeedChangeSigmaLv,
            BatterSpeedChangeClipLv = BatterSpeedChangeClipLv,
            PitcherSpeedSpreadSigmaLv = PitcherSpeedSpreadSigmaLv,
            PitcherSpeedSpreadClipLv = PitcherSpeedSpreadClipLv,
            PitcherRecoverySigmaDays = PitcherRecoverySigmaDays,
            PitcherRecoveryClipDays = PitcherRecoveryClipDays,
            FieldingBreakdownSigmaLv = FieldingBreakdownSigmaLv,
            FieldingBreakdownClipLv = FieldingBreakdownClipLv,
            BatterArchetypes = new KokoSim.Engine.Players.BatterArchetypeCoefficients
            {
                PowerHitterShare = BatterArchetypePowerHitterShare,
                RawSluggerShare = BatterArchetypeRawSluggerShare,
                GapHitterShare = BatterArchetypeGapHitterShare,
                SpeedyContactShare = BatterArchetypeSpeedyContactShare,
                EyeHitterShare = BatterArchetypeEyeHitterShare,
                SmallBallShare = BatterArchetypeSmallBallShare,
                StealSpecialistShare = BatterArchetypeStealSpecialistShare,
                DefenseSpecialistShare = BatterArchetypeDefenseSpecialistShare,
                StrongArmShare = BatterArchetypeStrongArmShare,
                CerebralCatcherShare = BatterArchetypeCerebralCatcherShare,
                OneToolShare = BatterArchetypeOneToolShare,
                PowerHitterPower = BatterArchetypePowerHitterPower,
                PowerHitterSpeed = BatterArchetypePowerHitterSpeed,
                PowerHitterFielding = BatterArchetypePowerHitterFielding,
                RawSluggerPower = BatterArchetypeRawSluggerPower,
                RawSluggerContact = BatterArchetypeRawSluggerContact,
                RawSluggerDiscipline = BatterArchetypeRawSluggerDiscipline,
                GapHitterContact = BatterArchetypeGapHitterContact,
                GapHitterPower = BatterArchetypeGapHitterPower,
                GapHitterSpeed = BatterArchetypeGapHitterSpeed,
                GapHitterLaunch = BatterArchetypeGapHitterLaunch,
                SpeedyContactSpeed = BatterArchetypeSpeedyContactSpeed,
                SpeedyContactContact = BatterArchetypeSpeedyContactContact,
                SpeedyContactPower = BatterArchetypeSpeedyContactPower,
                EyeHitterDiscipline = BatterArchetypeEyeHitterDiscipline,
                EyeHitterContact = BatterArchetypeEyeHitterContact,
                EyeHitterPower = BatterArchetypeEyeHitterPower,
                SmallBallBunt = BatterArchetypeSmallBallBunt,
                SmallBallBaserunning = BatterArchetypeSmallBallBaserunning,
                SmallBallPower = BatterArchetypeSmallBallPower,
                StealSpecialistSpeed = BatterArchetypeStealSpecialistSpeed,
                StealSpecialistSteal = BatterArchetypeStealSpecialistSteal,
                StealSpecialistContact = BatterArchetypeStealSpecialistContact,
                StealSpecialistPower = BatterArchetypeStealSpecialistPower,
                StealSpecialistDiscipline = BatterArchetypeStealSpecialistDiscipline,
                DefenseSpecialistFielding = BatterArchetypeDefenseSpecialistFielding,
                DefenseSpecialistCatching = BatterArchetypeDefenseSpecialistCatching,
                DefenseSpecialistContact = BatterArchetypeDefenseSpecialistContact,
                DefenseSpecialistPower = BatterArchetypeDefenseSpecialistPower,
                DefenseSpecialistDiscipline = BatterArchetypeDefenseSpecialistDiscipline,
                StrongArmArmStrength = BatterArchetypeStrongArmArmStrength,
                StrongArmThrowAccuracy = BatterArchetypeStrongArmThrowAccuracy,
                StrongArmContact = BatterArchetypeStrongArmContact,
                CerebralCatcherLead = BatterArchetypeCerebralCatcherLead,
                CerebralCatcherCatching = BatterArchetypeCerebralCatcherCatching,
                CerebralCatcherSpeed = BatterArchetypeCerebralCatcherSpeed,
                OneToolFocusBonus = BatterArchetypeOneToolFocusBonus,
                OneToolOtherPenalty = BatterArchetypeOneToolOtherPenalty,
                GrowthWeightPerOffsetPoint = BatterArchetypeGrowthWeightPerOffsetPoint,
                GrowthWeightMin = BatterArchetypeGrowthWeightMin,
                GrowthWeightMax = BatterArchetypeGrowthWeightMax,
                IntensityPivot = BatterArchetypeIntensityPivot,
                IntensitySpan = BatterArchetypeIntensitySpan,
                IntensityMax = BatterArchetypeIntensityMax,
                IntensityAboveOneSlope = BatterArchetypeIntensityAboveOneSlope,
                GrowthSolveMaxG = BatterArchetypeGrowthSolveMaxG,
            },
            Lineup = new LineupCoefficients
            {
                LeadoffDisciplineWeight = LineupLeadoffDisciplineWeight,
                LeadoffContactWeight = LineupLeadoffContactWeight,
                LeadoffSpeedWeight = LineupLeadoffSpeedWeight,
                SecondContactWeight = LineupSecondContactWeight,
                SecondBuntWeight = LineupSecondBuntWeight,
                OverallContactWeight = LineupOverallContactWeight,
                OverallPowerWeight = LineupOverallPowerWeight,
                DhPitcherBattingGap = LineupDhPitcherBattingGap,
                PitcherBattingOrderGap = LineupPitcherBattingOrderGap,
                SmallBallSpeedWeight = LineupSmallBallSpeedWeight,
                PowerHittingContactWeight = LineupPowerHittingContactWeight,
                PowerHittingPowerWeight = LineupPowerHittingPowerWeight,
                HandBalanceBonus = LineupHandBalanceBonus,
            },
            SchoolStyles = new KokoSim.Engine.Players.SchoolStyleCoefficients
            {
                SharpnessMin = SchoolStyleSharpnessMin,
                SharpnessMax = SchoolStyleSharpnessMax,
                PowerHittingBatting = SchoolStylePowerHittingBatting,
                PowerHittingPitching = SchoolStylePowerHittingPitching,
                PowerHittingDefense = SchoolStylePowerHittingDefense,
                DefensiveMindedPitching = SchoolStyleDefensiveMindedPitching,
                DefensiveMindedDefense = SchoolStyleDefensiveMindedDefense,
                DefensiveMindedBatting = SchoolStyleDefensiveMindedBatting,
                SmallBallMobility = SchoolStyleSmallBallMobility,
                SmallBallPower = SchoolStyleSmallBallPower,
                AceDependentAceBoost = SchoolStyleAceDependentAceBoost,
                AceDependentOthersPenalty = SchoolStyleAceDependentOthersPenalty,
            },
            IntakeMean = IntakeMean,
            IntakeSd = IntakeSd,
            IntakeMin = IntakeMin,
            IntakeMax = IntakeMax,
            PitcherAptitudeBias = PitcherAptitudeBias,
            PitcherAptitudeWeightSpan = PitcherAptitudeWeightSpan,
            PitcherRoleGeta = PitcherRoleGeta,
            PitcherRoleHysteresisBand = PitcherRoleHysteresisBand,
            PitcherRoleStrengthSlope = PitcherRoleStrengthSlope,
            PitcherRoleStrengthReference = PitcherRoleStrengthReference,
            CatcherAptitudeFloor = CatcherAptitudeFloor,
            TalentCenterDefault = TalentCenterDefault,
            IntakeDrop = IntakeDrop,
            TalentSd = TalentSd,
            TalentMin = TalentMin,
            TalentMax = TalentMax,
            FameTalentCenterKnee = FameTalentCenterKnee,
            FameTalentCenterRampEnd = FameTalentCenterRampEnd,
            FameTalentCenterSpan = FameTalentCenterSpan,
            FameTalentCenterTau = FameTalentCenterTau,
            TierCompressionPivot = TierCompressionPivot,
            TierCompressionSlope = TierCompressionSlope,
            TierCompressionKnee = TierCompressionKnee,
            ConcentrationMean = ConcentrationMean,
            ConcentrationSd = ConcentrationSd,
            SpecialtyFloor = SpecialtyFloor,
            OffSpecialtyFactor = OffSpecialtyFactor,
            OffSpecialtyFloor = OffSpecialtyFloor,
            DualTalentCorr = DualTalentCorr,
            DualTalentGateZ = DualTalentGateZ,
            DualTalentRatioSlope = DualTalentRatioSlope,
            PhysicalMean = PhysicalMean,
            PhysicalSd = PhysicalSd,
            PhysicalTalentSlope = PhysicalTalentSlope,
            StaminaPitchesIntercept = StaminaPitchesIntercept,
            StaminaPitchesPerLevel = StaminaPitchesPerLevel,
            MentalMean = MentalMean,
            MentalSd = MentalSd,
            LeadershipMean = LeadershipMean,
            LeadershipSd = LeadershipSd,
            LeadMean = LeadMean,
            LeadSd = LeadSd,
            LeadMentalCorr = LeadMentalCorr,
            LeadCapMentalCorr = LeadCapMentalCorr,
            AiMentalStrengthSlope = AiMentalStrengthSlope,
            AiMentalPerGrade = AiMentalPerGrade,
            AiStyleMentalBonus = AiStyleMentalBonus,
            AiPowerSkew = AiPowerSkew,
            AiArmSd = AiArmSd,
            AiConcentration = AiConcentration,
            AiStarShare = AiStarShare,
            AiStarLiftPerPoint = AiStarLiftPerPoint,
            AiStarHitters = AiStarHitters,
            AiStarHittersPerCohort = AiStarHittersPerCohort,
            AiVelocityCapKnee = AiVelocityCapKnee,
            AiVelocityCapMidRaw = AiVelocityCapMidRaw,
            AiVelocityCapMidLevel = AiVelocityCapMidLevel,
            AiVelocityCapTopRaw = AiVelocityCapTopRaw,
            AiVelocityCapTopLevel = AiVelocityCapTopLevel,
            AiStarPitchersPerCohort = AiStarPitchersPerCohort,
            AiStarCastDrop = AiStarCastDrop,
            AiBatterCapKnee = AiBatterCapKnee,
            AiBatterCapMidRaw = AiBatterCapMidRaw,
            AiBatterCapMidLevel = AiBatterCapMidLevel,
            AiBatterCapTopRaw = AiBatterCapTopRaw,
            AiBatterCapTopLevel = AiBatterCapTopLevel,
            ThrowLeftProb = ThrowLeftProb,
            LeftThrowPitcherBonus = LeftThrowPitcherBonus,
            LeftThrowStrengthSlope = LeftThrowStrengthSlope,
            LeftThrowStrengthPivot = LeftThrowStrengthPivot,
            LeftThrowMax = LeftThrowMax,
            SwitchProb = SwitchProb,
            BatLeftGivenRightThrow = BatLeftGivenRightThrow,
            BatLeftTypeSlope = BatLeftTypeSlope,
            BatLeftGivenRightThrowMin = BatLeftGivenRightThrowMin,
            BatLeftGivenRightThrowMax = BatLeftGivenRightThrowMax,
            BatLeftGivenLeftThrow = BatLeftGivenLeftThrow,
            LeftExperienceInitialMeanPa = LeftExperienceInitialMeanPa,
            LeftExperienceInitialSpreadPa = LeftExperienceInitialSpreadPa,
            LeftExperienceAiPaPerYear = LeftExperienceAiPaPerYear,
            PitcherSenseBonus = PitcherSenseBonus,
            NonPitcherSenseFactor = NonPitcherSenseFactor,
            PitcherSenseSd = PitcherSenseSd,
            PitcherSenseMean = PitcherSenseMean,
            PitcherSenseIndependentSd = PitcherSenseIndependentSd,
            VelocityArmWeight = VelocityArmWeight,
            VelocitySenseWeight = VelocitySenseWeight,
            GrowthMean = GrowthMean,
            GrowthSd = GrowthSd,
            GrowthMin = GrowthMin,
            GrowthMax = GrowthMax,
            LateGrowthBonus = LateGrowthBonus,
            CapGapMean = CapGapMean,
            MentalCapGapMean = MentalCapGapMean,
            CapGapSd = CapGapSd,
            LateCapBonus = LateCapBonus,
            SkillCapGapBonus = SkillCapGapBonus,
            GrowthDomainSameProb = GrowthDomainSameProb,
            GrowthTypeEarlyCutoff = GrowthTypeEarlyCutoff,
            GrowthTypeStandardCutoff = GrowthTypeStandardCutoff,
            AbilityGrowthAptitudeMean = AbilityGrowthAptitudeMean,
            AbilityGrowthAptitudeSd = AbilityGrowthAptitudeSd,
            AbilityGrowthAptitudeMin = AbilityGrowthAptitudeMin,
            AbilityGrowthAptitudeMax = AbilityGrowthAptitudeMax,
            AbilityGrowthAptitudeLeanProb = AbilityGrowthAptitudeLeanProb,
            UntrainedArmToVelocityFactor = UntrainedArmToVelocityFactor,
            UntrainedVelocitySd = UntrainedVelocitySd,
            UntrainedControlBase = UntrainedControlBase,
            UntrainedControlSd = UntrainedControlSd,
            UntrainedStaminaBase = UntrainedStaminaBase,
            UntrainedStaminaSd = UntrainedStaminaSd,
            UntrainedPitchRankBase = UntrainedPitchRankBase,
            UntrainedPitchRankSd = UntrainedPitchRankSd,
            SpeedCapGapFactor = SpeedCapGapFactor,
            ProdigyProb = ProdigyProb,
            PitcherSecondPitchProb = PitcherSecondPitchProb,
            PitcherThirdPitchProb = PitcherThirdPitchProb,
            FielderBreakingProb = FielderBreakingProb,
            PitchOffsetSd = PitchOffsetSd,
            ProspectSlowCurveWeight = ProspectSlowCurveWeight,
            ProspectSweeperWeight = ProspectSweeperWeight,
            AptitudeBaseMean = AptitudeBaseMean,
            AptitudeBaseSd = AptitudeBaseSd,
            AptitudeGroupAffinitySd = AptitudeGroupAffinitySd,
            AptitudePositionNoiseSd = AptitudePositionNoiseSd,
        };
    }

    private sealed class PersistentRosterDto
    {
        private static readonly PersistentRosterCoefficients D = new();
        private static readonly PhenomCoefficients PD = new();
        public int CohortSize { get; set; } = D.CohortSize;
        public int PitcherCountFloor { get; set; } = D.PitcherCountFloor;
        public double FieldSlotBattingWeight { get; set; } = D.FieldSlotBattingWeight;
        public double FieldSlotArmWeightCatcher { get; set; } = D.FieldSlotArmWeightCatcher;
        public double FieldSlotArmWeightFirstBase { get; set; } = D.FieldSlotArmWeightFirstBase;
        public double FieldSlotArmWeightSecondBase { get; set; } = D.FieldSlotArmWeightSecondBase;
        public double FieldSlotArmWeightThirdBase { get; set; } = D.FieldSlotArmWeightThirdBase;
        public double FieldSlotArmWeightShortstop { get; set; } = D.FieldSlotArmWeightShortstop;
        public double FieldSlotArmWeightLeftField { get; set; } = D.FieldSlotArmWeightLeftField;
        public double FieldSlotArmWeightCenterField { get; set; } = D.FieldSlotArmWeightCenterField;
        public double FieldSlotArmWeightRightField { get; set; } = D.FieldSlotArmWeightRightField;
        public double FreshmanGap { get; set; } = D.FreshmanGap;
        public double FameRecruitWeight { get; set; } = D.FameRecruitWeight;
        public double AnnualGrowth { get; set; } = D.AnnualGrowth;
        public double SeniorGrowthFactor { get; set; } = D.SeniorGrowthFactor;
        public double MaxResidualPerNode { get; set; } = D.MaxResidualPerNode;
        public double SummerNodeShare { get; set; } = D.SummerNodeShare;
        public double AutumnNodeShare { get; set; } = D.AutumnNodeShare;
        public double WinterNodeShare { get; set; } = D.WinterNodeShare;
        public double StaffDeepFromStrength { get; set; } = D.StaffDeepFromStrength;
        public double StaffOneManShare { get; set; } = D.StaffOneManShare;
        public double StaffTwinAcesShare { get; set; } = D.StaffTwinAcesShare;
        public double StaffOneManGapMin { get; set; } = D.StaffOneManGapMin;
        public double StaffOneManGapMax { get; set; } = D.StaffOneManGapMax;
        public double StaffStandardGapMin { get; set; } = D.StaffStandardGapMin;
        public double StaffStandardGapMax { get; set; } = D.StaffStandardGapMax;
        public double StaffTwinAcesGap { get; set; } = D.StaffTwinAcesGap;
        public double StaffTwinAcesWithin { get; set; } = D.StaffTwinAcesWithin;
        public double StaffAceShare { get; set; } = D.StaffAceShare;
        public double StaffOneManAceShare { get; set; } = D.StaffOneManAceShare;
        public double StaffAceGrowthFactor { get; set; } = D.StaffAceGrowthFactor;
        public double StaffOneManAceGrowthFactor { get; set; } = D.StaffOneManAceGrowthFactor;
        // 怪物（Phenom）
        public double PhenomSpikeRatePerSchoolYear { get; set; } = PD.SpikeRatePerSchoolYear;
        public double PhenomAllRoundRatePerSchoolYear { get; set; } = PD.AllRoundRatePerSchoolYear;
        public double PhenomAceWeight { get; set; } = PD.AceWeight;
        public double PhenomFinesseWeight { get; set; } = PD.FinesseWeight;
        public double PhenomSluggerWeight { get; set; } = PD.SluggerWeight;
        public double PhenomSpeedsterWeight { get; set; } = PD.SpeedsterWeight;
        public double PhenomStrongArmWeight { get; set; } = PD.StrongArmWeight;
        public int PhenomMainMin { get; set; } = PD.MainMin;
        public int PhenomMainMax { get; set; } = PD.MainMax;
        public int PhenomSupportMin { get; set; } = PD.SupportMin;
        public int PhenomSupportMax { get; set; } = PD.SupportMax;
        public int PhenomAllRoundMin { get; set; } = PD.AllRoundMin;
        public int PhenomAllRoundMax { get; set; } = PD.AllRoundMax;
        // 自校の怪物（issue #1468）: 型・帯はAI校と共有し、出る道の率だけ自校用（名声と無関係）。
        public double PhenomOwnIntakeRatePerYear { get; set; } = PD.OwnIntakeRatePerYear;
        public double PhenomScoutCandidateRate { get; set; } = PD.ScoutCandidateRate;

        public PersistentRosterCoefficients ToModel() => new()
        {
            CohortSize = CohortSize,
            PitcherCountFloor = PitcherCountFloor,
            FieldSlotBattingWeight = FieldSlotBattingWeight,
            FieldSlotArmWeightCatcher = FieldSlotArmWeightCatcher,
            FieldSlotArmWeightFirstBase = FieldSlotArmWeightFirstBase,
            FieldSlotArmWeightSecondBase = FieldSlotArmWeightSecondBase,
            FieldSlotArmWeightThirdBase = FieldSlotArmWeightThirdBase,
            FieldSlotArmWeightShortstop = FieldSlotArmWeightShortstop,
            FieldSlotArmWeightLeftField = FieldSlotArmWeightLeftField,
            FieldSlotArmWeightCenterField = FieldSlotArmWeightCenterField,
            FieldSlotArmWeightRightField = FieldSlotArmWeightRightField,
            FreshmanGap = FreshmanGap,
            FameRecruitWeight = FameRecruitWeight,
            AnnualGrowth = AnnualGrowth,
            SeniorGrowthFactor = SeniorGrowthFactor,
            MaxResidualPerNode = MaxResidualPerNode,
            SummerNodeShare = SummerNodeShare,
            AutumnNodeShare = AutumnNodeShare,
            WinterNodeShare = WinterNodeShare,
            StaffDeepFromStrength = StaffDeepFromStrength,
            StaffOneManShare = StaffOneManShare,
            StaffTwinAcesShare = StaffTwinAcesShare,
            StaffOneManGapMin = StaffOneManGapMin,
            StaffOneManGapMax = StaffOneManGapMax,
            StaffStandardGapMin = StaffStandardGapMin,
            StaffStandardGapMax = StaffStandardGapMax,
            StaffTwinAcesGap = StaffTwinAcesGap,
            StaffTwinAcesWithin = StaffTwinAcesWithin,
            StaffAceShare = StaffAceShare,
            StaffOneManAceShare = StaffOneManAceShare,
            StaffAceGrowthFactor = StaffAceGrowthFactor,
            StaffOneManAceGrowthFactor = StaffOneManAceGrowthFactor,
            Phenom = new PhenomCoefficients
            {
                SpikeRatePerSchoolYear = PhenomSpikeRatePerSchoolYear,
                AllRoundRatePerSchoolYear = PhenomAllRoundRatePerSchoolYear,
                AceWeight = PhenomAceWeight,
                FinesseWeight = PhenomFinesseWeight,
                SluggerWeight = PhenomSluggerWeight,
                SpeedsterWeight = PhenomSpeedsterWeight,
                StrongArmWeight = PhenomStrongArmWeight,
                MainMin = PhenomMainMin,
                MainMax = PhenomMainMax,
                SupportMin = PhenomSupportMin,
                SupportMax = PhenomSupportMax,
                AllRoundMin = PhenomAllRoundMin,
                AllRoundMax = PhenomAllRoundMax,
                OwnIntakeRatePerYear = PhenomOwnIntakeRatePerYear,
                ScoutCandidateRate = PhenomScoutCandidateRate,
            },
        };
    }

    private sealed class StartStrengthDto
    {
        private static readonly StartStrengthCoefficients D = new();
        public int SmallPrefectureMaxSchools { get; set; } = D.SmallPrefectureMaxSchools;
        public int LargePrefectureMinSchools { get; set; } = D.LargePrefectureMinSchools;
        public int HokkaidoRegionSize { get; set; } = D.HokkaidoRegionSize;
        public double MiddleTalentCenterSmall { get; set; } = D.MiddleTalentCenterSmall;
        public double MiddleTalentCenterMedium { get; set; } = D.MiddleTalentCenterMedium;
        public double MiddleTalentCenterLarge { get; set; } = D.MiddleTalentCenterLarge;
        public double StrongTalentCenterSmall { get; set; } = D.StrongTalentCenterSmall;
        public double StrongTalentCenterMedium { get; set; } = D.StrongTalentCenterMedium;
        public double StrongTalentCenterLarge { get; set; } = D.StrongTalentCenterLarge;
        public double MiddleFame { get; set; } = D.MiddleFame;
        public double StrongFame { get; set; } = D.StrongFame;

        public StartStrengthCoefficients ToModel() => new()
        {
            SmallPrefectureMaxSchools = SmallPrefectureMaxSchools,
            LargePrefectureMinSchools = LargePrefectureMinSchools,
            HokkaidoRegionSize = HokkaidoRegionSize,
            MiddleTalentCenterSmall = MiddleTalentCenterSmall,
            MiddleTalentCenterMedium = MiddleTalentCenterMedium,
            MiddleTalentCenterLarge = MiddleTalentCenterLarge,
            StrongTalentCenterSmall = StrongTalentCenterSmall,
            StrongTalentCenterMedium = StrongTalentCenterMedium,
            StrongTalentCenterLarge = StrongTalentCenterLarge,
            MiddleFame = MiddleFame,
            StrongFame = StrongFame,
        };
    }

    private sealed class TeamStrengthDto
    {
        private static readonly TeamStrengthCoefficients D = new();
        public double PitchingWeight { get; set; } = D.PitchingWeight;
        public double BattingWeight { get; set; } = D.BattingWeight;
        public double DefenseWeight { get; set; } = D.DefenseWeight;
        public double DepthWeight { get; set; } = D.DepthWeight;
        public double MobilityWeight { get; set; } = D.MobilityWeight;
        public double MentalWeight { get; set; } = D.MentalWeight;
        public double ContactWeight { get; set; } = D.ContactWeight;
        public double PowerWeight { get; set; } = D.PowerWeight;
        public double LaunchWeight { get; set; } = D.LaunchWeight;
        public double DisciplineWeight { get; set; } = D.DisciplineWeight;
        public double VelocityWeight { get; set; } = D.VelocityWeight;
        public double ControlWeight { get; set; } = D.ControlWeight;
        public double StaminaWeight { get; set; } = D.StaminaWeight;
        public double PitchRankWeight { get; set; } = D.PitchRankWeight;
        public double FieldingWeight { get; set; } = D.FieldingWeight;
        public double CatchingWeight { get; set; } = D.CatchingWeight;
        public double ArmWeight { get; set; } = D.ArmWeight;
        public double SpeedWeight { get; set; } = D.SpeedWeight;
        public double StealWeight { get; set; } = D.StealWeight;
        public double AceWeight { get; set; } = D.AceWeight;
        public double SecondPitcherWeight { get; set; } = D.SecondPitcherWeight;
        public double RestPitcherWeight { get; set; } = D.RestPitcherWeight;
        public double BenchBatterWeight { get; set; } = D.BenchBatterWeight;
        public double BackupPitcherWeight { get; set; } = D.BackupPitcherWeight;
        public int LineupSize { get; set; } = D.LineupSize;
        public int BenchSampleSize { get; set; } = D.BenchSampleSize;
        public double OverallScale { get; set; } = D.OverallScale;
        public double OverallOffset { get; set; } = D.OverallOffset;

        public TeamStrengthCoefficients ToModel() => new()
        {
            PitchingWeight = PitchingWeight,
            BattingWeight = BattingWeight,
            DefenseWeight = DefenseWeight,
            DepthWeight = DepthWeight,
            MobilityWeight = MobilityWeight,
            MentalWeight = MentalWeight,
            ContactWeight = ContactWeight,
            PowerWeight = PowerWeight,
            LaunchWeight = LaunchWeight,
            DisciplineWeight = DisciplineWeight,
            VelocityWeight = VelocityWeight,
            ControlWeight = ControlWeight,
            StaminaWeight = StaminaWeight,
            PitchRankWeight = PitchRankWeight,
            FieldingWeight = FieldingWeight,
            CatchingWeight = CatchingWeight,
            ArmWeight = ArmWeight,
            SpeedWeight = SpeedWeight,
            StealWeight = StealWeight,
            AceWeight = AceWeight,
            SecondPitcherWeight = SecondPitcherWeight,
            RestPitcherWeight = RestPitcherWeight,
            BenchBatterWeight = BenchBatterWeight,
            BackupPitcherWeight = BackupPitcherWeight,
            LineupSize = LineupSize,
            BenchSampleSize = BenchSampleSize,
            OverallScale = OverallScale,
            OverallOffset = OverallOffset,
        };
    }

    private sealed class NationDto
    {
        private static readonly NationCoefficients D = new();
        public double StrengthMean { get; set; } = D.StrengthMean;
        public double StrengthSd { get; set; } = D.StrengthSd;
        public double StrengthMin { get; set; } = D.StrengthMin;
        public double StrengthMax { get; set; } = D.StrengthMax;
        public double StoriedFameBonus { get; set; } = D.StoriedFameBonus;
        public double StoriedStrengthBonus { get; set; } = D.StoriedStrengthBonus;
        public double EmergingFamePenalty { get; set; } = D.EmergingFamePenalty;
        public double AggregateScale { get; set; } = D.AggregateScale;
        public double MeanReversion { get; set; } = D.MeanReversion;
        public double ChurnSd { get; set; } = D.ChurnSd;
        public double StrengthPerWin { get; set; } = D.StrengthPerWin;
        public double FameToStrength { get; set; } = D.FameToStrength;
        public double FameDecay { get; set; } = D.FameDecay;
        public double FameChampion { get; set; } = D.FameChampion;
        public double FamePerWin { get; set; } = D.FamePerWin;

        public NationCoefficients ToModel() => new()
        {
            StrengthMean = StrengthMean,
            StrengthSd = StrengthSd,
            StrengthMin = StrengthMin,
            StrengthMax = StrengthMax,
            StoriedFameBonus = StoriedFameBonus,
            StoriedStrengthBonus = StoriedStrengthBonus,
            EmergingFamePenalty = EmergingFamePenalty,
            AggregateScale = AggregateScale,
            MeanReversion = MeanReversion,
            ChurnSd = ChurnSd,
            StrengthPerWin = StrengthPerWin,
            FameToStrength = FameToStrength,
            FameDecay = FameDecay,
            FameChampion = FameChampion,
            FamePerWin = FamePerWin,
        };
    }

    private sealed class TraitTalkDto
    {
        private static readonly TraitTalkCoefficients D = new();
        public int GapWeeks { get; set; } = D.GapWeeks;
        public int RecentGameWeeks { get; set; } = D.RecentGameWeeks;
        public int SamePlayerGapWeeks { get; set; } = D.SamePlayerGapWeeks;
        public int AfterGrowthWordWeeks { get; set; } = D.AfterGrowthWordWeeks;
        public double Line { get; set; } = D.Line;
        public double PairLine { get; set; } = D.PairLine;
        public double BattingWeight { get; set; } = D.BattingWeight;
        public double PitchingWeight { get; set; } = D.PitchingWeight;
        public double FieldingWeight { get; set; } = D.FieldingWeight;
        public int TeamCompareMin { get; set; } = D.TeamCompareMin;
        public int MinimumAppearances { get; set; } = D.MinimumAppearances;
        public int MinimumPitches { get; set; } = D.MinimumPitches;
        public Dictionary<string, int>? Minimums { get; set; }
        public Dictionary<string, List<double>>? Norms { get; set; }

        public TraitTalkCoefficients ToModel() => new()
        {
            GapWeeks = GapWeeks,
            RecentGameWeeks = RecentGameWeeks,
            SamePlayerGapWeeks = SamePlayerGapWeeks,
            AfterGrowthWordWeeks = AfterGrowthWordWeeks,
            Line = Line,
            PairLine = PairLine,
            BattingWeight = BattingWeight,
            PitchingWeight = PitchingWeight,
            FieldingWeight = FieldingWeight,
            TeamCompareMin = TeamCompareMin,
            MinimumAppearances = MinimumAppearances,
            MinimumPitches = MinimumPitches,
            Minimums = Minimums ?? D.Minimums,
            Norms = Norms is null ? D.Norms : Norms.ToDictionary(x => x.Key, x => (IReadOnlyList<double>)x.Value.ToArray()),
        };
    }

    private sealed class AnalyticsDto
    {
        private static readonly KokoSim.Engine.Analytics.AnalyticsCoefficients D = new();
        public double HardMinRatio { get; set; } = D.HardMinRatio;
        public double SoftMaxRatio { get; set; } = D.SoftMaxRatio;
        public double HardHitMinKmh { get; set; } = D.HardHitMinKmh;
        public double StatcastHardHitKmh { get; set; } = D.StatcastHardHitKmh;
        public double BarrelMinKmh { get; set; } = D.BarrelMinKmh;
        public double BarrelLowBaseDeg { get; set; } = D.BarrelLowBaseDeg;
        public double BarrelLowPerKmh { get; set; } = D.BarrelLowPerKmh;
        public double BarrelLowFloorDeg { get; set; } = D.BarrelLowFloorDeg;
        public double BarrelHighBaseDeg { get; set; } = D.BarrelHighBaseDeg;
        public double BarrelHighPerKmh { get; set; } = D.BarrelHighPerKmh;
        public double BarrelHighCapDeg { get; set; } = D.BarrelHighCapDeg;
        public double SweetSpotMinDeg { get; set; } = D.SweetSpotMinDeg;
        public double SweetSpotMaxDeg { get; set; } = D.SweetSpotMaxDeg;
        public double CenterHalfWidthDeg { get; set; } = D.CenterHalfWidthDeg;
        public double VelocityBandMiddleMinKmh { get; set; } = D.VelocityBandMiddleMinKmh;
        public double VelocityBandFastMinKmh { get; set; } = D.VelocityBandFastMinKmh;
        public double LobHomeRunFactor { get; set; } = D.LobHomeRunFactor;
        public double FipHomeRun { get; set; } = D.FipHomeRun;
        public double FipWalk { get; set; } = D.FipWalk;
        public double FipStrikeOut { get; set; } = D.FipStrikeOut;
        public double FipConstant { get; set; } = D.FipConstant;
        public KokoSim.Engine.Nation.Tier StrongMinTier { get; set; } = D.StrongMinTier;
        public KokoSim.Engine.Nation.Tier WeakMaxTier { get; set; } = D.WeakMaxTier;
        public int CloseRunDiff { get; set; } = D.CloseRunDiff;
        public int LateInningFrom { get; set; } = D.LateInningFrom;
        public int RecentGames { get; set; } = D.RecentGames;
        public int SpringLastWeek { get; set; } = D.SpringLastWeek;
        public int SummerLastWeek { get; set; } = D.SummerLastWeek;
        public int AutumnLastWeek { get; set; } = D.AutumnLastWeek;
        public int MinPlateAppearances { get; set; } = D.MinPlateAppearances;
        public int MinBattedBalls { get; set; } = D.MinBattedBalls;
        public int MinFlyBalls { get; set; } = D.MinFlyBalls;
        public int MinPitches { get; set; } = D.MinPitches;
        public int MinSwings { get; set; } = D.MinSwings;
        public int MinBattersFaced { get; set; } = D.MinBattersFaced;
        public int MinPitchTypePitches { get; set; } = D.MinPitchTypePitches;
        public int MinOutOfZonePitches { get; set; } = D.MinOutOfZonePitches;
        public double HardPlayMarginSeconds { get; set; } = D.HardPlayMarginSeconds;
        public double StrongBallMinKmh { get; set; } = D.StrongBallMinKmh;
        public double HighFlyMinHangSeconds { get; set; } = D.HighFlyMinHangSeconds;
        public int MinFieldingPlays { get; set; } = D.MinFieldingPlays;
        public int MinDoublePlayChances { get; set; } = D.MinDoublePlayChances;
        public int MinStealAttempts { get; set; } = D.MinStealAttempts;
        public int MinEdgeTakes { get; set; } = D.MinEdgeTakes;
        public Dictionary<string, List<double>>? Quantiles { get; set; }

        public KokoSim.Engine.Analytics.AnalyticsCoefficients ToModel() => new()
        {
            HardMinRatio = HardMinRatio,
            SoftMaxRatio = SoftMaxRatio,
            HardHitMinKmh = HardHitMinKmh,
            StatcastHardHitKmh = StatcastHardHitKmh,
            BarrelMinKmh = BarrelMinKmh,
            BarrelLowBaseDeg = BarrelLowBaseDeg,
            BarrelLowPerKmh = BarrelLowPerKmh,
            BarrelLowFloorDeg = BarrelLowFloorDeg,
            BarrelHighBaseDeg = BarrelHighBaseDeg,
            BarrelHighPerKmh = BarrelHighPerKmh,
            BarrelHighCapDeg = BarrelHighCapDeg,
            SweetSpotMinDeg = SweetSpotMinDeg,
            SweetSpotMaxDeg = SweetSpotMaxDeg,
            CenterHalfWidthDeg = CenterHalfWidthDeg,
            VelocityBandMiddleMinKmh = VelocityBandMiddleMinKmh,
            VelocityBandFastMinKmh = VelocityBandFastMinKmh,
            LobHomeRunFactor = LobHomeRunFactor,
            FipHomeRun = FipHomeRun,
            FipWalk = FipWalk,
            FipStrikeOut = FipStrikeOut,
            FipConstant = FipConstant,
            StrongMinTier = StrongMinTier,
            WeakMaxTier = WeakMaxTier,
            CloseRunDiff = CloseRunDiff,
            LateInningFrom = LateInningFrom,
            RecentGames = RecentGames,
            SpringLastWeek = SpringLastWeek,
            SummerLastWeek = SummerLastWeek,
            AutumnLastWeek = AutumnLastWeek,
            MinPlateAppearances = MinPlateAppearances,
            MinBattedBalls = MinBattedBalls,
            MinFlyBalls = MinFlyBalls,
            MinPitches = MinPitches,
            MinSwings = MinSwings,
            MinBattersFaced = MinBattersFaced,
            MinPitchTypePitches = MinPitchTypePitches,
            MinOutOfZonePitches = MinOutOfZonePitches,
            HardPlayMarginSeconds = HardPlayMarginSeconds,
            StrongBallMinKmh = StrongBallMinKmh,
            HighFlyMinHangSeconds = HighFlyMinHangSeconds,
            MinFieldingPlays = MinFieldingPlays,
            MinDoublePlayChances = MinDoublePlayChances,
            MinStealAttempts = MinStealAttempts,
            MinEdgeTakes = MinEdgeTakes,
            Quantiles = Quantiles is null ? D.Quantiles : Quantiles.ToDictionary(x => x.Key, x => (IReadOnlyList<double>)x.Value.ToArray()),
        };
    }

    private sealed class RecordsDto
    {
        private static readonly KokoSim.Engine.Stats.RecordsCoefficients D = new();
        public double QualifiedPlateAppearancesPerGame { get; set; } = D.QualifiedPlateAppearancesPerGame;
        public double QualifiedOutsPerGame { get; set; } = D.QualifiedOutsPerGame;

        public KokoSim.Engine.Stats.RecordsCoefficients ToModel() => new()
        {
            QualifiedPlateAppearancesPerGame = QualifiedPlateAppearancesPerGame,
            QualifiedOutsPerGame = QualifiedOutsPerGame,
        };
    }

    private sealed class CareerDto
    {
        private static readonly CareerCoefficients D = new();
        public double CoachingGrowthPerYear { get; set; } = D.CoachingGrowthPerYear;
        public double CoachingGrowthPerWin { get; set; } = D.CoachingGrowthPerWin;
        public double CoachingGrowthPerNationalStageWin { get; set; } = D.CoachingGrowthPerNationalStageWin;
        public double CoachingGrowthPerUpsetFame { get; set; } = D.CoachingGrowthPerUpsetFame;
        public double CoachingCap { get; set; } = D.CoachingCap;
        public double CoachingToStrength { get; set; } = D.CoachingToStrength;
        public int FreeKoshienThreshold { get; set; } = D.FreeKoshienThreshold;
        public double FreeFameThreshold { get; set; } = D.FreeFameThreshold;
        public int MinTenureYears { get; set; } = D.MinTenureYears;
        public double RetainTrustThreshold { get; set; } = D.RetainTrustThreshold;
        public double RetainTrustSpread { get; set; } = D.RetainTrustSpread;
        public double RetainProbability { get; set; } = D.RetainProbability;
        public double FameKoshienAppearance { get; set; } = D.FameKoshienAppearance;
        public double FameNationalChampion { get; set; } = D.FameNationalChampion;
        public double FamePerWin { get; set; } = D.FamePerWin;
        public double FameSpringWinFactor { get; set; } = D.FameSpringWinFactor;
        public List<double> FamePlacingSummer { get; set; } = D.FamePlacingSummer.ToList();
        public List<double> FamePlacingAutumn { get; set; } = D.FamePlacingAutumn.ToList();
        public List<double> FamePlacingSpring { get; set; } = D.FamePlacingSpring.ToList();
        public List<double> FamePlacingRegional { get; set; } = D.FamePlacingRegional.ToList();
        public List<double> FamePlacingKoshien { get; set; } = D.FamePlacingKoshien.ToList();
        public double FameDecay { get; set; } = D.FameDecay;
        public double FameGainCeiling { get; set; } = D.FameGainCeiling;
        public double FameSeasonRiseCap { get; set; } = D.FameSeasonRiseCap;
        public double FameDecayHighThreshold { get; set; } = D.FameDecayHighThreshold;
        public double FameDecayHigh { get; set; } = D.FameDecayHigh;
        public double FameUpsetWinPerTier { get; set; } = D.FameUpsetWinPerTier;
        public double FameUpsetLossPerTier { get; set; } = D.FameUpsetLossPerTier;
        public double FameUpsetLossOneTier { get; set; } = D.FameUpsetLossOneTier;
        public double FameUpsetLossFameScale { get; set; } = D.FameUpsetLossFameScale;
        public double FameUpsetSeasonCap { get; set; } = D.FameUpsetSeasonCap;
        public double TrustReset { get; set; } = D.TrustReset;
        public double TrustPerWin { get; set; } = D.TrustPerWin;
        public double TrustKoshien { get; set; } = D.TrustKoshien;
        public double TrustPoorSeasonPenalty { get; set; } = D.TrustPoorSeasonPenalty;
        public double AnnualBudgetBase { get; set; } = D.AnnualBudgetBase;
        public double BudgetPerTrust { get; set; } = D.BudgetPerTrust;
        public double SummerCampCost { get; set; } = D.SummerCampCost;
        public double WinterCampCost { get; set; } = D.WinterCampCost;
        public double SummerCampIncomeRate { get; set; } = D.SummerCampIncomeRate;
        public double WinterCampIncomeRate { get; set; } = D.WinterCampIncomeRate;
        public double ScoutCost { get; set; } = D.ScoutCost;
        public double SchoolInvestment { get; set; } = D.SchoolInvestment;
        public double BoosterDonationPerFame { get; set; } = D.BoosterDonationPerFame;
        public double KoshienYearBonus { get; set; } = D.KoshienYearBonus;
        public double NationalTitleBonus { get; set; } = D.NationalTitleBonus;
        public double PrizePerOfficialWin { get; set; } = D.PrizePerOfficialWin;
        public double PrizePerNationalStageWin { get; set; } = D.PrizePerNationalStageWin;
        public double ProDonationFirstRound { get; set; } = D.ProDonationFirstRound;
        public double ProDonationUpperRound { get; set; } = D.ProDonationUpperRound;
        public double ProDonationMiddleRound { get; set; } = D.ProDonationMiddleRound;
        public double ProDonationLowerRound { get; set; } = D.ProDonationLowerRound;
        public double TransferFundsCarryOverRatio { get; set; } = D.TransferFundsCarryOverRatio;
        public double KoshienBerthDonationBase { get; set; } = D.KoshienBerthDonationBase;
        public double KoshienBerthDonationPerFame { get; set; } = D.KoshienBerthDonationPerFame;
        public double FamePerDraftPick { get; set; } = D.FamePerDraftPick;
        public double FameFirstRoundPick { get; set; } = D.FameFirstRoundPick;
        public double FameDraftSeasonCap { get; set; } = D.FameDraftSeasonCap;
        public double TrustPlayThroughWorsened { get; set; } = D.TrustPlayThroughWorsened;
        public double NewSchoolStrengthMean { get; set; } = D.NewSchoolStrengthMean;
        public double NewSchoolStrengthSd { get; set; } = D.NewSchoolStrengthSd;
        public double FreeChoiceSchoolStrength { get; set; } = D.FreeChoiceSchoolStrength;
        public List<double> ContractTargetStrengthSmall { get; set; } = D.ContractTargetStrengthSmall.ToList();
        public List<double> ContractTargetStrengthMedium { get; set; } = D.ContractTargetStrengthMedium.ToList();
        public List<double> ContractTargetStrengthLarge { get; set; } = D.ContractTargetStrengthLarge.ToList();
        public double ContractFundsMin { get; set; } = D.ContractFundsMin;
        public double ContractFundsMax { get; set; } = D.ContractFundsMax;
        public double ContractFundsStrengthMin { get; set; } = D.ContractFundsStrengthMin;
        public double ContractFundsStrengthMax { get; set; } = D.ContractFundsStrengthMax;
        public int ContractHitsNeeded { get; set; } = D.ContractHitsNeeded;
        public int ContractRenewTargetStep { get; set; } = D.ContractRenewTargetStep;
        public double ContractRenewFundsStep { get; set; } = D.ContractRenewFundsStep;
        public double ContractEndedFameLoss { get; set; } = D.ContractEndedFameLoss;
        public double ContractEndedStrengthGap { get; set; } = D.ContractEndedStrengthGap;
        public double ContractEndedStrengthSpread { get; set; } = D.ContractEndedStrengthSpread;
        public int ContractEndedPool { get; set; } = D.ContractEndedPool;
        public double FreeAgentOfferChance { get; set; } = D.FreeAgentOfferChance;
        public int FreeAgentOfferCount { get; set; } = D.FreeAgentOfferCount;
        public int FreeAgentOfferMaxCount { get; set; } = D.FreeAgentOfferMaxCount;
        public double FreeAgentOfferFameBase { get; set; } = D.FreeAgentOfferFameBase;
        public double FreeAgentOfferFameStep { get; set; } = D.FreeAgentOfferFameStep;
        public double FreeAgentOfferSpread { get; set; } = D.FreeAgentOfferSpread;
        public double FreeAgentOfferStrengthOffset { get; set; } = D.FreeAgentOfferStrengthOffset;
        public double FreeAgentOfferStrengthPerFame { get; set; } = D.FreeAgentOfferStrengthPerFame;
        public int FreeAgentOfferPool { get; set; } = D.FreeAgentOfferPool;

        public CareerCoefficients ToModel() => new()
        {
            CoachingGrowthPerYear = CoachingGrowthPerYear,
            CoachingGrowthPerWin = CoachingGrowthPerWin,
            CoachingGrowthPerNationalStageWin = CoachingGrowthPerNationalStageWin,
            CoachingGrowthPerUpsetFame = CoachingGrowthPerUpsetFame,
            CoachingCap = CoachingCap,
            CoachingToStrength = CoachingToStrength,
            FreeKoshienThreshold = FreeKoshienThreshold,
            FreeFameThreshold = FreeFameThreshold,
            MinTenureYears = MinTenureYears,
            RetainTrustThreshold = RetainTrustThreshold,
            RetainTrustSpread = RetainTrustSpread,
            RetainProbability = RetainProbability,
            FameKoshienAppearance = FameKoshienAppearance,
            FameNationalChampion = FameNationalChampion,
            FamePerWin = FamePerWin,
            FameSpringWinFactor = FameSpringWinFactor,
            FamePlacingSummer = FamePlacingSummer,
            FamePlacingAutumn = FamePlacingAutumn,
            FamePlacingSpring = FamePlacingSpring,
            FamePlacingRegional = FamePlacingRegional,
            FamePlacingKoshien = FamePlacingKoshien,
            FameDecay = FameDecay,
            FameGainCeiling = FameGainCeiling,
            FameSeasonRiseCap = FameSeasonRiseCap,
            FameDecayHighThreshold = FameDecayHighThreshold,
            FameDecayHigh = FameDecayHigh,
            FameUpsetWinPerTier = FameUpsetWinPerTier,
            FameUpsetLossPerTier = FameUpsetLossPerTier,
            FameUpsetLossOneTier = FameUpsetLossOneTier,
            FameUpsetLossFameScale = FameUpsetLossFameScale,
            FameUpsetSeasonCap = FameUpsetSeasonCap,
            TrustReset = TrustReset,
            TrustPerWin = TrustPerWin,
            TrustKoshien = TrustKoshien,
            TrustPoorSeasonPenalty = TrustPoorSeasonPenalty,
            AnnualBudgetBase = AnnualBudgetBase,
            BudgetPerTrust = BudgetPerTrust,
            SummerCampCost = SummerCampCost,
            WinterCampCost = WinterCampCost,
            SummerCampIncomeRate = SummerCampIncomeRate,
            WinterCampIncomeRate = WinterCampIncomeRate,
            ScoutCost = ScoutCost,
            SchoolInvestment = SchoolInvestment,
            BoosterDonationPerFame = BoosterDonationPerFame,
            KoshienYearBonus = KoshienYearBonus,
            NationalTitleBonus = NationalTitleBonus,
            PrizePerOfficialWin = PrizePerOfficialWin,
            PrizePerNationalStageWin = PrizePerNationalStageWin,
            ProDonationFirstRound = ProDonationFirstRound,
            ProDonationUpperRound = ProDonationUpperRound,
            ProDonationMiddleRound = ProDonationMiddleRound,
            ProDonationLowerRound = ProDonationLowerRound,
            TransferFundsCarryOverRatio = TransferFundsCarryOverRatio,
            KoshienBerthDonationBase = KoshienBerthDonationBase,
            KoshienBerthDonationPerFame = KoshienBerthDonationPerFame,
            FamePerDraftPick = FamePerDraftPick,
            FameFirstRoundPick = FameFirstRoundPick,
            FameDraftSeasonCap = FameDraftSeasonCap,
            TrustPlayThroughWorsened = TrustPlayThroughWorsened,
            NewSchoolStrengthMean = NewSchoolStrengthMean,
            NewSchoolStrengthSd = NewSchoolStrengthSd,
            FreeChoiceSchoolStrength = FreeChoiceSchoolStrength,
            ContractTargetStrengthSmall = ContractTargetStrengthSmall,
            ContractTargetStrengthMedium = ContractTargetStrengthMedium,
            ContractTargetStrengthLarge = ContractTargetStrengthLarge,
            ContractFundsMin = ContractFundsMin,
            ContractFundsMax = ContractFundsMax,
            ContractFundsStrengthMin = ContractFundsStrengthMin,
            ContractFundsStrengthMax = ContractFundsStrengthMax,
            ContractHitsNeeded = ContractHitsNeeded,
            ContractRenewTargetStep = ContractRenewTargetStep,
            ContractRenewFundsStep = ContractRenewFundsStep,
            ContractEndedFameLoss = ContractEndedFameLoss,
            ContractEndedStrengthGap = ContractEndedStrengthGap,
            ContractEndedStrengthSpread = ContractEndedStrengthSpread,
            ContractEndedPool = ContractEndedPool,
            FreeAgentOfferChance = FreeAgentOfferChance,
            FreeAgentOfferCount = FreeAgentOfferCount,
            FreeAgentOfferMaxCount = FreeAgentOfferMaxCount,
            FreeAgentOfferFameBase = FreeAgentOfferFameBase,
            FreeAgentOfferFameStep = FreeAgentOfferFameStep,
            FreeAgentOfferSpread = FreeAgentOfferSpread,
            FreeAgentOfferStrengthOffset = FreeAgentOfferStrengthOffset,
            FreeAgentOfferStrengthPerFame = FreeAgentOfferStrengthPerFame,
            FreeAgentOfferPool = FreeAgentOfferPool,
        };
    }
}
