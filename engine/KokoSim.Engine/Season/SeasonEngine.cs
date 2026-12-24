using KokoSim.Engine.Core;
using KokoSim.Engine.Season.Events;

namespace KokoSim.Engine.Season;

/// <summary>シーズンループの全設定（YAML駆動 ＋ イベント定義）。</summary>
public sealed record SeasonContext
{
    public SeasonCalendar Calendar { get; init; } = new();
    public GrowthStageTable Stages { get; init; } = new();
    public TrainingCoefficients Training { get; init; } = new();
    public RosterCoefficients Roster { get; init; } = new();
    public Players.FormCoefficients Form { get; init; } = new();
    /// <summary>成長イベントの観測口（issue #694。発生回数の計測・テスト用）。null＝観測しない（結果は不変）。</summary>
    public Action<GrowthNotice>? GrowthObserver { get; init; }
    public Players.SkillCoefficients Skills { get; init; } = new();
    public Players.PersonalityCoefficients Personalities { get; init; } = new();
    public InjuryCoefficients Injury { get; init; } = new();
    /// <summary>傷病カタログ（data/injuries.yaml）。種類→部位→段階の一貫抽選に使う（設計書03 §3.5）。</summary>
    public Players.InjuryCatalog InjuryCatalog { get; init; } = Players.InjuryCatalog.Default;
    public GrowthEventCoefficients Growth { get; init; } = new();
    /// <summary>特殊能力の後天習得・克服（設計書10 §3・issue #1471）。覚醒と年度替わりの克服をシムでも回す（実戦の道は試合が無いので回らない）。</summary>
    public SkillAcquisitionCoefficients SkillAcquisition { get; init; } = new();
    /// <summary>スキル変化の観測口（issue #1471・計測/テスト用）。null＝観測しない（結果は不変）。</summary>
    public Action<SkillChangeNotice>? SkillObserver { get; init; }
    public IReadOnlyList<GameEvent> Events { get; init; } = Array.Empty<GameEvent>();

    /// <summary>
    /// 年度替わり（昇級・卒業・新入生）の直後の観測口（issue #2065・育成の形の検査）。新入生の入学時の能力を写し、
    /// 練習計画（<see cref="DevelopingPlayer.Plan"/>）を外から当てるのに使う。null＝観測しない（結果は不変）。
    /// </summary>
    public Action<int, YearRollover>? YearStarted { get; init; }

    /// <summary>1年の週ループを終えた直後の観測口（issue #2065）。卒業直前の能力を写すのに使う。null＝観測しない（結果は不変）。</summary>
    public Action<int, IReadOnlyList<DevelopingPlayer>>? YearEnded { get; init; }

    /// <summary>
    /// 練習の伸びに掛けるチーム状態（結束）の倍率（効き先④・issue #1601・<see cref="Match.Game.Cohesion.TrainingMultiplier"/>で算出）。
    /// 既定1.0＝従来と1ビット一致（不変条件#2）。このヘッドレスシムは複数年の自校ロスターの伸びを測る用途（ability-sweep等）
    /// なので、U=15/50/85 を振った比較はこの値を差し替えて呼び直す。
    /// </summary>
    public double CohesionTrainingMultiplier { get; init; } = 1.0;

    /// <summary>
    /// 選択肢つき選手間イベント（kind: Choice）の抽選重みに掛けるチーム状態（結束）の倍率
    /// （効き先⑤・issue #1601・<see cref="Match.Game.Cohesion.EventWeightMultiplier"/>で算出）。
    /// 既定1.0＝従来と1ビット一致（不変条件#2）。<see cref="CohesionTrainingMultiplier"/> と同じ使い方
    /// （U=15/50/85 を振った比較はこの値を差し替えて呼び直す）。
    /// </summary>
    public double CohesionEventWeightMultiplier { get; init; } = 1.0;

    /// <summary>
    /// 週あたり練習時間[分]（施設供給, 設計書03 §3.1/§4）。null = 施設レベル（<see cref="FacilityLevel"/>）から解決、
    /// それも無ければ Training.DefaultBudgetMinutes を使う。将来 School/施設Lv から算出して注入する口。
    /// </summary>
    public int? BudgetMinutes { get; init; }

    /// <summary>
    /// 監督の分野別指導力（Issue #115・設計書04 §1）。null＝基準指導力（Training.CoachingLevel）を全分野に適用＝
    /// 従来のシムと1ビット一致（不変条件#2）。CoachingProfile.FromManager で監督メタから注入する。
    /// </summary>
    public CoachingProfile? Coaching { get; init; }

    /// <summary>
    /// 学校の施設レベル（Issue #115・設計書03 §4 / 04）。0＝施設なし（現状の 1.0 / 300分）で従来一致。
    /// Training.FacilityTiers を index として引き、施設係数と週練習時間を決める。
    /// 資金・名声からレベルを上げる接続は将来（OPEN-QUESTIONS Q6）。ここは注入口のみ。
    /// </summary>
    public int FacilityLevel { get; init; }

    /// <summary>
    /// 多軸の施設保有状態（Issue #128）。null＝未注入で従来の単一軸（<see cref="FacilityLevel"/>）にフォールバック。
    /// 注入時は <see cref="FacilityCatalog"/> と突き合わせ、全系統の効果を基準へ加算する。
    /// 全系統Lv0で加算0＝従来と1ビット一致（不変条件#2）。
    /// </summary>
    public FacilitySet? Facilities { get; init; }

    /// <summary>施設カタログ（Issue #128）。<see cref="Facilities"/> 注入時に効果・上限の参照に使う。</summary>
    public FacilityCatalog FacilityCatalog { get; init; } = FacilityCatalog.Default;

    /// <summary>
    /// 練習道具による分野別の成長倍率（設計書04 §1.4 備品）。null＝道具なしで従来と1ビット一致（不変条件#2）。
    /// 施設係数が全メニュー一律なのに対し、こちらは振っているメニューの分野にだけ効く。
    /// <see cref="Facilities"/> 注入時は <see cref="ResolveEffects"/> が返す値を使うのが正規経路で、
    /// ここは道具だけを単体で注入したいテスト・実験用の口。
    /// </summary>
    public EquipmentBonus? Equipment { get; init; }

    /// <summary>
    /// 施設・道具・備品の効果を全軸まとめて解決する。<see cref="Facilities"/> 未注入なら
    /// <see cref="FacilityEffects.None"/>（全倍率1.0・全加算0）＝従来と1ビット一致（不変条件#2）。
    /// </summary>
    public FacilityEffects ResolveEffects()
        => Facilities is null ? FacilityEffects.None : FacilityCatalog.AggregateEffects(Facilities);

    /// <summary>
    /// 監督の名声（Fame, 0-100, Issue #127・設計書04 §2.1）。null＝名声フィードバックoff＝新入生の総合力中心は
    /// 従来どおり Roster.TalentCenterDefault（不変条件#2）。注入時は Roster.TalentCenterFromFame で
    /// 新入生の質へ反映する（勝つ→名声→良い新入生、の正フィードバック。上振れは頭打ちで暴走を防ぐ）。
    /// </summary>
    public double? Fame { get; init; }

    /// <summary>
    /// 施設 → (施設係数, 週練習時間[分]) の解決。
    /// <see cref="Facilities"/> 注入時は多軸（Issue #128）を基準へ加算。未注入時は単一軸（Issue #115）に従い、
    /// どちらも施設0で Training の既定値（1.0 / 300分）と1ビット一致する。
    /// </summary>
    public (double FacilityCoef, int BudgetMinutes) ResolveFacility()
    {
        var defaultBudget = BudgetMinutes ?? Training.DefaultBudgetMinutes;

        // 多軸（Issue #128）: 各系統の効果を基準へ加算。BudgetMinutes 明示注入時はそれを基準にする。
        if (Facilities is not null)
        {
            var (coefAdd, budgetAdd) = FacilityCatalog.Aggregate(Facilities);
            return (Training.FacilityCoef + coefAdd, defaultBudget + budgetAdd);
        }

        // 単一軸（Issue #115・後方互換）。
        var tiers = Training.FacilityTiers;
        if (FacilityLevel <= 0 || tiers.Count == 0)
            return (Training.FacilityCoef, defaultBudget);

        var idx = Math.Min(FacilityLevel, tiers.Count - 1);
        var tier = tiers[idx];
        // BudgetMinutes を明示注入した場合はそれを優先（施設係数のみ施設レベルから）。
        return (tier.Coef, BudgetMinutes ?? tier.BudgetMinutes);
    }
}

/// <summary>1年の記録。</summary>
public sealed record YearSnapshot(
    int Year, int RosterCount, double AvgLevelRegulars, double GraduatingAvgLevel, int EventsFired);

/// <summary>複数年キャリアの記録。</summary>
public sealed record CareerSummary(IReadOnlyList<YearSnapshot> Years)
{
    public int TotalEventsFired
    {
        get
        {
            var sum = 0;
            foreach (var y in Years) sum += y.EventsFired;
            return sum;
        }
    }
}

/// <summary>
/// シーズンループ（設計書03）。週ターンで練習→育成を回し、年度替わりで昇級・卒業・新入生を処理する。
/// 決定論（注入乱数）。DoD: 10年自動プレイが無エラー完走し、育成曲線が設計通り。
/// </summary>
public static class SeasonEngine
{
    public static CareerSummary Run(int years, SeasonContext ctx, IRandomSource rng)
    {
        var roster = new List<DevelopingPlayer>();
        var scheduler = new EventScheduler(ctx.Events) { ChoiceWeightMultiplier = ctx.CohesionEventWeightMultiplier };
        var snapshots = new List<YearSnapshot>(years);
        // 新入生へ安定IDを振る（実ゲームの RosterService と同じ採番）。Id=0 のままだと練習リーダー/お手本の
        // 「本人を除く」判定（DevelopmentModel.TeamSkillExpFactor）が全員を本人扱いにして倍率が常に1.0になる（issue #1222）。
        var nextId = 1;

        for (var year = 1; year <= years; year++)
        {
            // 年度替わり（4月）: 昇級 → 卒業 → 新入生 → 主将確定。ロジックの実体は RosterLifecycle.AdvanceYear へ
            // 集約し（issue #535: Unity の週ループと二重実装にしない）、ここは切り出し前と1ビット一致で呼ぶだけ。
            // 名声由来のtalentCenter（Issue #127）。未注入(null)なら従来どおり既定値を使う（不変条件#2）。
            var talentCenter = ctx.Fame is { } fame ? ctx.Roster.TalentCenterFromFame(fame) : (double?)null;
            var rollover = RosterLifecycle.AdvanceYear(roster, year, ctx.Roster, rng,
                skills: ctx.Skills, personalities: ctx.Personalities, form: ctx.Form, talentCenter: talentCenter,
                nextId: nextId);
            nextId = rollover.NextId;
            // 体質の負スキルの克服（issue #1471）。年度ごとの独立ストリーム＝root rng の列は動かない（Fork は状態を進めない）。
            var overcome = SkillAcquisitionModel.OnYearAdvanced(roster, rng.Fork(0x5C12_0000UL ^ (ulong)year), ctx.SkillAcquisition);
            if (ctx.SkillObserver is { } so) foreach (var n in overcome) so(n);
            ctx.YearStarted?.Invoke(year, rollover);
            var gradAvg = rollover.Graduated.Count > 0 ? rollover.Graduated.Average(p => p.AverageLevel()) : 0;

            scheduler.ResetAnnualFlags();
            var eventsFired = 0;

            // 施設レベル→施設係数・週練習時間（Issue #115）。レベル0で従来と1ビット一致。
            var (facilityCoef, budget) = ctx.ResolveFacility();
            var training = ctx.Training with { FacilityCoef = facilityCoef };
            // 施設・道具・医務室の効果（実ゲームの TrainingWeek.Effects と同じ集約）。道具は明示注入（テスト・実験用）が優先。
            var effects = ctx.ResolveEffects();
            var equipment = ctx.Equipment ?? (ctx.Facilities is null ? null : effects.Equipment);
            var injuryOnset = ctx.Injury with { MedicalRecoveryFactor = effects.InjuryRecoveryFactor };
            for (var week = 0; week < ctx.Calendar.WeeksPerYear; week++)
            {
                // 引退週フック（設計書03 §2 / 09 §8）: 夏の3年引退の翌週＝新チーム発足。3年を引退フラグ扱いに
                // （ロスターには残す。除去は年度替わりの卒業）し、新チームの最上級生から暫定主将を立てる。
                // 以降は指名ウィンドウ中だけプレイヤーが差し替える。
                RosterLifecycle.OnWeekEntered(roster, week, ctx.Calendar);

                var campMult = ctx.Calendar.CampMultiplier(week, ctx.Training);
                // 練習の時点で練習できた選手（怪我の週次処理より前に控える。成長イベントはこれを見る・issue #2530）。
                var trainable = TrainingFields.SnapshotTrainable(roster, ctx.Calendar, week);
                foreach (var p in roster)
                {
                    if (p.IsRetired || !ctx.Calendar.CanTrain(p.Grade, week)) continue;
                    // 選手ごとの練習計画（未設定はお任せ）を実効配分へ解決して1週ぶん適用（設計書03 §3.1）。
                    var plan = p.Plan ?? TrainingPlan.Default;
                    var alloc = TrainingPresets.Resolve(plan, budget, p, null); // 位置は控え扱い（スタメンを持たない）
                    var stage = ctx.Calendar.StageIndex(p.Grade, week);
                    DevelopmentModel.TrainWeekPlan(
                        p, alloc, training.ReferenceWeekMinutes,
                        stage, campMult, ctx.Stages, training, ctx.Skills, ctx.Personalities, ctx.Coaching,
                        equipment, roster, ctx.CohesionTrainingMultiplier);
                }

                // 調子の週次更新（設計書02 §3.3: 数週間続く波）。
                // 独立ストリーム(Fork)で更新し、イベント抽選(root rng)の乱数列を乱さない（決定論の後方互換）。
                // 引退した3年（ロスターには残る）は実ゲームの Roster（現役のみ）に居ないので回さない（issue #1222）。
                var active = roster.Where(p => !p.IsRetired).ToList();
                var formRng = rng.Fork(0xF0F0_0000UL ^ (ulong)(year * 100 + week));
                foreach (var p in active)
                {
                    p.ConditionValue = Players.FormModel.NextWeeklyCondition(p.ConditionValue, formRng, ctx.Form);
                }

                // 怪我の週次処理（設計書03 §3.5: 発生判定→回復進行）。独立ストリーム。
                var injuryRng = rng.Fork(0x1213_0000UL ^ (ulong)(year * 100 + week));
                foreach (var p in active)
                {
                    if (p.Injury == Players.InjurySeverity.None)
                    {
                        InjuryModel.WeeklyCheck(p, injuryRng, injuryOnset, ctx.Skills, ctx.InjuryCatalog,
                            effects.InjuryProbFactor);
                    }
                    else
                    {
                        InjuryModel.WeeklyRecover(p, injuryOnset, ctx.InjuryCatalog);
                    }
                }

                // 選手成長イベント（設計書03 §5.5: 覚醒/開眼/スランプ/伸び悩み/イップス）。独立ストリーム。
                var growthRng = rng.Fork(0x6707_0000UL ^ (ulong)(year * 100 + week));
                var growthNotices = GrowthEventModel.Week(active, growthRng, ctx.Growth, p =>
                    trainable.Contains(p)
                        ? TrainingFields.Trained(TrainingPresets.Resolve(p.Plan ?? TrainingPlan.Default, budget))
                        : System.Array.Empty<TrainingField>(),
                    p => ctx.Calendar.CanTrain(p.Grade, week)
                        ? TrainingPresets.RestShare(p.Plan ?? TrainingPlan.Default, budget)
                        : 0.0);
                if (ctx.GrowthObserver is { } observe) foreach (var n in growthNotices) observe(n);
                // 覚醒で有益スキル（issue #1471）。独立ストリーム。
                var skillNotices = SkillAcquisitionModel.OnGrowthEvents(growthNotices,
                    rng.Fork(0x5C11_0000UL ^ (ulong)(year * 100 + week)), ctx.SkillAcquisition);
                if (ctx.SkillObserver is { } observeSkill) foreach (var n in skillNotices) observeSkill(n);

                eventsFired += scheduler.Week(week, rng).Count;
            }

            ctx.YearEnded?.Invoke(year, roster);

            var regulars = roster.Where(p => p.Grade >= 2).ToList();
            var regAvg = regulars.Count > 0 ? regulars.Average(p => p.AverageLevel()) : 0;
            snapshots.Add(new YearSnapshot(year, roster.Count, regAvg, gradAvg, eventsFired));
        }

        return new CareerSummary(snapshots);
    }
}
