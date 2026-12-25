using System;
using System.Collections.Generic;

namespace KokoSim.Engine.Season;

/// <summary>
/// 1週間の練習→能力成長（設計書02 §5.1）。
/// Δexp = 基礎値 × 施設係数 × (1+指導力×0.005) × 性格係数 × 成長段階係数 × 合宿倍率。
/// 必要exp(v→v+1) = LevelUpBase×LevelUpGrowth^v（既定 100×1.04^v）、才能上限で停止（練習で上限に届いた後の exp は
/// 同じ分野の次の長所へ回す・1メニューが週の6割以上なら exp に TrainingCoefficients.FocusBonusMultiplier を掛ける＝issue #2086・設計書02 §5.1c）。乱数を使わない決定論。
/// </summary>
public static class DevelopmentModel
{
    /// <summary>性格係数を渡さない呼び出しの自主成長（③勤勉さ）に使う既定の式（不変）。</summary>
    private static readonly Players.PersonalityCoefficients DefaultPersonalities = new();

    /// <summary>
    /// 1週間の練習を「練習時間配分（複数メニュー×分）」で適用する（設計書03 §3.1）。
    /// 各メニューの成長は common × (配分分 ÷ 基準週時間) に線形スケール。休養メニューは効果なし。
    /// 1メニューに基準週フル配分すると TrainWeek と厳密一致（後方互換）。乱数を使わない決定論。
    /// <para><paramref name="equipment"/>（練習道具・設計書04 §1.4 備品）は分野ごとの倍率で、
    /// 配分スケールと同じ位置に掛かる。null／全分野1.0 で従来と1ビット一致（不変条件#2）。</para>
    /// <para><paramref name="cohesionMultiplier"/>（チーム状態＝結束の効き先④・issue #1601・<see cref="Match.Game.Cohesion.TrainingMultiplier"/>）は
    /// 施設・道具・勤勉さと同じ「練習効率」の並びに掛かる。既定1.0＝従来と1ビット一致（不変条件#2）。自校だけが持つ
    /// （AI校には練習の週次処理が無い）。</para>
    /// <para><paramref name="assignedPosition"/>（issue #1636）はスタメンで就いている守備位置。守備練習（内野／外野／捕手）で
    /// 重く伸ばす位置を決める（<see cref="DefenseGroups.FocusPosition"/>）。null＝控え扱い（グループ内で一番得意な位置）。</para>
    /// </summary>
    public static void TrainWeekPlan(
        DevelopingPlayer p,
        IReadOnlyList<MenuAllocation> allocations,
        int referenceWeekMinutes,
        int stageIndex,
        double campMultiplier,
        GrowthStageTable stages,
        TrainingCoefficients c,
        Players.SkillCoefficients? skills = null,
        Players.PersonalityCoefficients? personalities = null,
        CoachingProfile? coaching = null,
        EquipmentBonus? equipment = null,
        IReadOnlyList<DevelopingPlayer>? roster = null,
        double cohesionMultiplier = 1.0,
        Match.Field.FieldPosition? assignedPosition = null)
    {
        ApplyIndividualCoachingTrust(p, c);
        // 怪我中は練習不可（設計書03 §3.5）: 全メニュー効果なし。
        if (p.Injury != Players.InjurySeverity.None) return;

        // ②素直さ（性格, 設計書01 §1.1）: 指導寄与を倍率補正。personalities=null または Normal は 1.0＝従来と一致。
        var receptivity = personalities?.CoachingReceptivity(p.Receptiveness) ?? 1.0;
        // ③勤勉さ＋隠れた個人差（Q47）→自主成長（設計書23 §1.2）。旧 PersonalityFactor。personalities=null でも既定の式で効く（従来どおり常時）。
        var selfGrowth = (personalities ?? DefaultPersonalities).SelfGrowthFactor(p.Diligence, p.SelfGrowthJitter);
        // 基準指導力（中立点）を common に焼き込む＝従来と同じ乗算列。分野別指導力（#115）は
        // 能力ごとに「中立点との比」を後段で掛ける（比＝1.0 のとき1ビット一致・不変条件#2）。
        var baselineFactor = 1.0 + c.CoachingLevel * c.CoachingSlope * receptivity;

        var skillExp = 1.0;
        if (skills is not null)
        {
            if (p.Skills.Has(Players.Skill.Diligent)) skillExp *= skills.DiligentExpFactor;
            if (p.Skills.Has(Players.Skill.Lazy)) skillExp *= skills.LazyExpFactor;
            skillExp *= TeamSkillExpFactor(p, roster, skills);
        }

        // 成長段階係数（設計書02 §5.2・issue #866）は能力の分野ごとに別のタイプで変わるので、
        // common からは外し能力ごとに掛ける（全分野が同じタイプなら従来と1ビット一致）。
        var common = c.BaseMainExp * c.FacilityCoef * baselineFactor
                     * selfGrowth * campMultiplier * skillExp * cohesionMultiplier;
        // 守備位置適性は守備・走塁分野（Defense 指導力）で駆動する（Fielding が代表）。
        var defenseAdj = CoachAdj(AbilityKind.Fielding, coaching, c, receptivity, baselineFactor);
        // スロースターター: 成長段階係数を後ろへ寄せる倍率。持たなければ 1.0＝従来と1ビット一致。
        var slowStarter = skills is not null && p.Skills.Has(Players.Skill.SlowStarter)
            ? skills.SlowStarterStageFactor(stageIndex) : 1.0;
        var defenseStage = stages.Coefficient(p.DefenseGrowthType ?? p.GrowthType, stageIndex) * slowStarter;

        var refMinutes = (double)referenceWeekMinutes;
        // 打ち込みボーナス（issue #2086・設計書02 §5.1c）の分母＝その週の配分の合計（休養を含む）。
        var totalMinutes = 0;
        foreach (var a in allocations) totalMinutes += Math.Max(0, a.Minutes);
        foreach (var (menu, minutes) in allocations)
        {
            if (minutes <= 0) continue;
            if (menu == TrainingMenu.Rest) continue;
            var focusBonus = FocusBonus(minutes, totalMinutes, c);

            var scale = minutes / refMinutes;
            // 練習道具（設計書04 §1.4 備品）はメニューの分野にだけ掛かる。未所持は 1.0＝従来一致。
            if (equipment is not null)
            {
                var field = TrainingFields.OfOrNull(menu);
                if (field.HasValue) scale *= equipment.For(field.Value);
            }
            var eff = TrainingMenus.Effects(menu);
            if (eff.Main is { } mainAbility)
            {
                var delta = common * scale * focusBonus * stages.Coefficient(p.GrowthTypeFor(mainAbility), stageIndex) * slowStarter
                    * CoachAdj(mainAbility, coaching, c, receptivity, baselineFactor)
                    * IndividualCoachingBonus(mainAbility, p, coaching, c, receptivity, baselineFactor);
                if (menu == TrainingMenu.BreakingBall && FocusedLearnedPitchIndex(p) is { } focusIdx)
                    // 鍛える球種を選んでいる（設計書03 §3.1・issue #2067）: 共有の PitchRank でなく、
                    // その球種のオフセットだけへexpを注ぐ＝選んだ球種だけが伸びる。未指定は下のELSEへ落ちて
                    // 従来どおり PitchRank を伸ばす（全球種に均等・今の動きと不変、オーナー決定 2026-12-05）。
                    ApplyLearnedPitchExp(p, focusIdx, delta, c);
                else if (mainAbility == AbilityKind.LaunchTendency)
                    ApplyLaunchTendencyExp(p, delta, eff.MainDirection, c);
                else
                    ApplyExp(p, mainAbility, delta, c, overflow: true);
                // 練習で伸びる隠し能力（issue #2058）: このメニューで伸びる行へ、主効果の exp の一部を注ぐ。
                ApplyHiddenTraitGrowth(p, menu, _ => delta, c);
            }
            else
            {
                // 主効果が隠し能力だけのメニュー（素振り＝スイングスピード・issue #2044）: 見える主効果と同じ式の exp を、
                // その行が借りる能力（成長タイプ・指導）で作って注ぐ。伸びる行が無いメニューは何もしない。
                ApplyHiddenTraitGrowth(p, menu, ability => common * scale * focusBonus
                    * stages.Coefficient(p.GrowthTypeFor(ability), stageIndex) * slowStarter
                    * CoachAdj(ability, coaching, c, receptivity, baselineFactor)
                    * IndividualCoachingBonus(ability, p, coaching, c, receptivity, baselineFactor), c);
            }
            foreach (var subAbility in eff.Subs)
            {
                var delta = common * scale * focusBonus * stages.Coefficient(p.GrowthTypeFor(subAbility), stageIndex) * slowStarter
                    * c.SubFactorFor(menu, subAbility) * CoachAdj(subAbility, coaching, c, receptivity, baselineFactor);
                if (subAbility == AbilityKind.LaunchTendency)
                    ApplyLaunchTendencyExp(p, delta, GrowthDirection.Up, c);
                else
                    ApplyExp(p, subAbility, delta, c, overflow: true);
            }
            // シート打撃（issue #2067）: 実戦形式の練習＝練習試合の出場の3割の実戦経験（MatchGrowthModel と同じ入口）。
            // 実戦経験は施設・指導・道具の倍率を通さない（試合の出場と同じ物差しにする）。入る先は積極性・緩急への強さ・変化球対応（HiddenTraitCatalog の Experience・実際に伸びる）。
            if (menu == TrainingMenu.ScrimmageBatting)
                MatchGrowthModel.ApplyBattingExperience(p,
                    MatchGrowthModel.ScrimmageBattingAppearances(minutes, referenceWeekMinutes, c),
                    stages.Coefficient(p.GrowthType, stageIndex) * slowStarter, c);
            // 守備位置適性は守備・走塁分野（Defense 指導力）で駆動する。守備練習はグループの位置が伸び、
            // 重く伸ばす位置（就いている位置／控えは一番得意な位置）だけ重みが大きい（issue #1636）。
            if (eff.AptitudeGroup is { } group)
            {
                var focus = DefenseGroups.FocusPosition(p, group, assignedPosition);
                foreach (var pos in DefenseGroups.Positions(group))
                {
                    var weight = pos == focus ? c.GroupDefenseFocusAptitudeWeight : c.GroupDefenseOtherAptitudeWeight;
                    ApplyAptitudeExp(p, pos, common * scale * defenseStage * weight * defenseAdj, c);
                }
            }
        }
    }

    /// <summary>
    /// 打ち込みボーナスの倍率（issue #2086・設計書02 §5.1c）。このメニューの分（<paramref name="minutes"/>）が週の配分の合計
    /// （<paramref name="totalMinutes"/>）の <see cref="TrainingCoefficients.FocusBonusShare"/> 以上なら
    /// <see cref="TrainingCoefficients.FocusBonusMultiplier"/>、そうでなければ 1.0。
    /// </summary>
    internal static double FocusBonus(int minutes, int totalMinutes, TrainingCoefficients c)
        => c.FocusBonusShare > 0.0 && totalMinutes > 0 && minutes >= c.FocusBonusShare * totalMinutes - 1e-9
            ? c.FocusBonusMultiplier
            : 1.0;

    /// <summary>
    /// 分野別指導力による「中立点との比」（Issue #115）。coaching=null なら 1.0（1ビット一致）。
    /// 各能力の coachingFactor = 1 + 分野別指導力 × slope × 素直さ。中立点（CoachingLevel）と等しければ比=1.0。
    /// </summary>
    private static double CoachAdj(AbilityKind ability, CoachingProfile? coaching, TrainingCoefficients c,
        double receptivity, double baselineFactor)
    {
        if (coaching is null) return 1.0;
        var factor = 1.0 + coaching.LevelFor(ability) * c.CoachingSlope * receptivity;
        return factor / baselineFactor;
    }

    /// <summary>
    /// 個別指導の効果3「信頼関係」（issue #702・設計書03 §3.3）。指名中なら精神力へ週ぶんのexpを足す。
    /// メニュー・怪我・成長段階に関係なく一定（体でなく関係が育つ）。上限は <see cref="DevelopingPlayer.MentalCap"/>。
    /// 非指名は何もしない＝従来と1ビット一致。乱数は使わない。
    /// </summary>
    internal static void ApplyIndividualCoachingTrust(DevelopingPlayer p, TrainingCoefficients c)
    {
        if (!p.IndividualCoaching || c.IndividualCoachingMentalExp <= 0.0) return;
        p.Mental = MatchGrowthModel.GrowScalar(p.Mental, p.MentalCap, exp => p.MentalExp = exp, p.MentalExp,
            c.IndividualCoachingMentalExp, c);
    }

    /// <summary>
    /// 個別指導3枠の追加倍率（Issue #126・#693・OPEN-QUESTIONS Q7(a)）。<paramref name="p"/> が指名中
    /// （<see cref="DevelopingPlayer.IndividualCoaching"/>）のときだけ、その週の主効果expへ乗せる。
    /// 追加倍率 = 基礎倍率 + (coachingFactor比 − 1) × スケール（下限1.0）。
    /// coaching=null は中立点（比=1.0）扱い＝基礎倍率だけが掛かる。非指名なら 1.0＝従来一致。
    /// </summary>
    internal static double IndividualCoachingBonus(AbilityKind ability, DevelopingPlayer p,
        CoachingProfile? coaching, TrainingCoefficients c, double receptivity, double baselineFactor)
    {
        if (!p.IndividualCoaching) return 1.0;
        var ratio = CoachAdj(ability, coaching, c, receptivity, baselineFactor);
        return Math.Max(1.0, c.IndividualCoachingBaseMultiplier + (ratio - 1.0) * c.IndividualCoachingBonusScale);
    }

    /// <summary>
    /// 1メニューに基準週をフル配分する <see cref="TrainWeekPlan"/>（配分スケール1.0・道具なし）。
    /// 実装は <see cref="TrainWeekPlan"/> に一本化している。
    /// </summary>
    public static void TrainWeek(
        DevelopingPlayer p,
        TrainingMenu menu,
        int stageIndex,
        double campMultiplier,
        GrowthStageTable stages,
        TrainingCoefficients c,
        Players.SkillCoefficients? skills = null,
        Players.PersonalityCoefficients? personalities = null,
        CoachingProfile? coaching = null,
        IReadOnlyList<DevelopingPlayer>? roster = null,
        Match.Field.FieldPosition? assignedPosition = null)
        => TrainWeekPlan(p, new[] { new MenuAllocation(menu, 1) }, 1, stageIndex, campMultiplier, stages, c,
            skills, personalities, coaching, equipment: null, roster, assignedPosition: assignedPosition);

    /// <summary>
    /// チーム内スキル（練習リーダー/お手本, 設計書10）による週間経験値の加算倍率。1.0=効果なし。
    /// <paramref name="roster"/> が null/1人以下、または <paramref name="skills"/> が null なら 1.0（従来一致）。
    /// 練習リーダーは保有者（本人以外）がロスターに1人でも居れば加算。お手本は「自分より学年が上
    /// （先輩）」かつ「同ポジション（<see cref="BestFieldingPosition"/> が一致）」の保有者が居れば加算。
    /// いずれも複数人保有していても加算は1回だけ（同じ倍率を重ねがけしない）。
    /// 本人の除外は <see cref="DevelopingPlayer.Id"/> で行う（参照比較だと、練習計画プレビューが
    /// <see cref="DevelopingPlayer.Clone"/> した複製を <paramref name="p"/> に渡すため常に不一致になる）。
    /// </summary>
    public static double TeamSkillExpFactor(
        DevelopingPlayer p, IReadOnlyList<DevelopingPlayer>? roster, Players.SkillCoefficients? skills)
    {
        if (roster is null || roster.Count <= 1 || skills is null) return 1.0;

        var hasPracticeLeader = false;
        var hasRoleModel = false;
        Match.Field.FieldPosition? myBest = null;

        foreach (var other in roster)
        {
            if (other.Id == p.Id) continue;
            if (other.IsRetired) continue; // 引退者は効かない（実ゲームは現役のみを渡す・issue #2531）
            if (!hasPracticeLeader && other.Skills.Has(Players.Skill.PracticeLeader))
                hasPracticeLeader = true;
            if (!hasRoleModel && other.Grade > p.Grade && other.Skills.Has(Players.Skill.RoleModel))
            {
                myBest ??= BestFieldingPosition(p);
                if (BestFieldingPosition(other) == myBest) hasRoleModel = true;
            }
        }

        var factor = 1.0;
        if (hasPracticeLeader) factor *= skills.PracticeLeaderExpFactor;
        if (hasRoleModel) factor *= skills.RoleModelExpFactor;
        return factor;
    }

    /// <summary>
    /// 最高適性の守備位置（指名打者を除く9分類。同値はenum順で先に来る方＝Pitcher優先）。
    /// ポジションは選手の固有属性ではなく試合ごとの配置（issue #93）なので、「お手本」の同ポジション判定に
    /// 使う簡易プロキシとしてこの値を用いる（実際のスタメン配置とは独立）。
    /// </summary>
    private static Match.Field.FieldPosition BestFieldingPosition(DevelopingPlayer p)
    {
        var best = Match.Field.FieldPosition.Pitcher;
        var bestValue = p.Aptitude(best);
        foreach (Match.Field.FieldPosition pos in Enum.GetValues(typeof(Match.Field.FieldPosition)))
        {
            if (pos == Match.Field.FieldPosition.DesignatedHitter) continue;
            var v = p.Aptitude(pos);
            if (v > bestValue) { bestValue = v; best = pos; }
        }
        return best;
    }

    /// <summary>
    /// 能力1つへ注ぐexpに、選手の個体差の倍率（分野の伸びしろ・能力ごとの伸びやすさ・trainability・投手センス）を掛けた値。
    /// <see cref="ApplyExp"/> と、鍛える球種の <see cref="ApplyLearnedPitchExp"/>（issue #2067）が同じ式を使うために切り出した
    /// （掛ける順は従来の <see cref="ApplyExp"/> と同じ＝浮動小数の結果も1ビット一致）。
    /// </summary>
    private static double ScaledExp(DevelopingPlayer p, AbilityKind ability, double delta, TrainingCoefficients c)
    {
        // 伸びしろ係数（分野別成長効率倍率, 設計書02 §5.1）× 能力別 trainability（伸ばしやすさ, Issue #114）。
        // trainability は能力の素質の形（内在特性）。逸材（IsProdigy）は素質固定の減衰（<1.0）を免除する
        // （＝規格外の俊足が稀に伸びる）。既定（全1.0）では従来と1ビットも変わらない（不変条件#2）。
        var trainability = c.Trainability.For(ability);
        if (p.IsProdigy) trainability = Math.Max(1.0, trainability);
        // 投手センス（issue #1472）: 投手系の能力だけ、打撃の才能とは独立に投手センスで伸びやすさが変わる。
        var sense = AbilityKinds.DomainOf(ability) == GrowthDomain.Pitching
            ? c.PitcherSenseGrowthFactor(p.PitcherSense, p.PitcherTalent == PitcherTalentStage.Discovered) : 1.0;
        // 能力ごとの伸びやすさ（得意分野・issue #2066・設計書02 §5.1b）。分野の伸びしろの上にさらに乗算する
        // 個体差（既定1.0＝無印・旧セーブ相当）。
        return delta * p.GrowthMultiplier(ability) * p.AbilityGrowthAptitude(ability) * trainability * sense;
    }

    // internal: 実戦成長（MatchGrowthModel, Q8）が走塁判断へ同じ式でexpを注ぐため。
    /// <param name="overflow">才能上限に届いた後の exp を次の長所へ回すか（練習だけ true・issue #2086・<see cref="TrainingCoefficients.CapOverflowRate"/>）。</param>
    internal static void ApplyExp(DevelopingPlayer p, AbilityKind ability, double delta, TrainingCoefficients c, bool overflow = false)
    {
        if (p.Level(ability) >= p.Cap(ability))
        {
            if (overflow) Overflow(p, ability, delta, c);
            return;
        }

        p.AddExp(ability, ScaledExp(p, ability, delta, c));
        while (p.Level(ability) < p.Cap(ability))
        {
            // 必要expは今の物差しのLvで引く（issue #1080）＝練習の伸びは物差しによらず同じ。
            var required = c.RequiredExp(Players.AbilityScale.Phys(p.Level(ability)));
            if (p.Exp(ability) < required) break;
            p.ConsumeExp(ability, required);
            p.IncrementLevel(ability);
        }

        // 上限到達時は余剰expを捨てる（練習なら次の長所へ回す・issue #2086）。
        if (p.Level(ability) >= p.Cap(ability))
        {
            var left = p.Exp(ability);
            p.ConsumeExp(ability, left);
            if (overflow && left > 0.0)
            {
                // 残りは個体差の倍率を掛けた後の値なので、掛ける前の値へ戻してから回す（回し先は回し先の倍率で掛け直す）。
                var unit = ScaledExp(p, ability, 1.0, c);
                if (unit > 0.0) Overflow(p, ability, left / unit, c);
            }
        }
    }

    /// <summary>
    /// 才能上限に届いた能力 <paramref name="from"/> に入る exp（個体差の倍率を掛ける前の値 <paramref name="delta"/>）×
    /// <see cref="TrainingCoefficients.CapOverflowRate"/> を、同じ分野で上限に届いていない能力のうち Lv の一番高いもの（次の長所）へ注ぐ
    /// （issue #2086・設計書02 §5.1c）。同じ Lv なら <see cref="AbilityKinds.All"/> の並びで先のもの。弾道（型）と走塁判断（実戦でしか伸びない）は
    /// 回し先にしない。回し先が上限に届いたら残りは捨てる（さらに回さない）。回し先が無ければ何もしない。乱数は使わない。
    /// </summary>
    internal static void Overflow(DevelopingPlayer p, AbilityKind from, double delta, TrainingCoefficients c)
    {
        if (c.CapOverflowRate <= 0.0 || delta <= 0.0) return;
        if (OverflowTarget(p, from) is not { } target) return;
        ApplyExp(p, target, delta * c.CapOverflowRate, c);
    }

    /// <summary>才能上限に届いた <paramref name="from"/> の exp の回し先（同じ分野・上限前・Lv が一番高い）。無ければ null。</summary>
    public static AbilityKind? OverflowTarget(DevelopingPlayer p, AbilityKind from)
    {
        var domain = AbilityKinds.DomainOf(from);
        AbilityKind? target = null;
        foreach (var k in AbilityKinds.All)
        {
            if (k == from || k == AbilityKind.LaunchTendency || k == AbilityKind.Baserunning) continue;
            if (AbilityKinds.DomainOf(k) != domain) continue;
            if (p.Level(k) >= p.Cap(k)) continue;
            if (target is null || p.Level(k) > p.Level(target.Value)) target = k;
        }
        return target;
    }

    /// <summary>
    /// 弾道(LaunchTendency)専用の経験値加算（設計書03 §3.1・issue #1166）。弾道はゴロ型〜フライ型の
    /// タイプ軸（優劣軸ではない, design-01 §1.2）なので、生成時に能力ごとに振られる才能上限
    /// （<see cref="DevelopingPlayer.Cap"/>）は見ない＝両方向とも表示レンジそのもの[1,99]を天井/床にする
    /// （フライ側だけ才能上限で止まり、ゴロ側は無制限というのは筋が通らないため・監督方針）。
    /// 必要expは上げ向きと対称（下げ向き v→v−1 の必要exp = <see cref="TrainingCoefficients.RequiredExp"/>(v−1)）。
    /// exp は方向に関係なく同じ蓄積（<see cref="DevelopingPlayer.Exp"/>）を使う＝方向を切り替えても
    /// 蓄積した「動かす圧力」自体は引き継ぐ（能力値アーキテクチャを増やさない最小実装）。乱数は使わない。
    /// </summary>
    internal static void ApplyLaunchTendencyExp(DevelopingPlayer p, double delta, GrowthDirection direction, TrainingCoefficients c)
    {
        const int Floor = 1;
        const int Ceiling = 99;
        const AbilityKind ability = AbilityKind.LaunchTendency;

        var scaled = delta * p.GrowthMultiplier(ability) * c.Trainability.LaunchTendency;

        if (direction == GrowthDirection.Up)
        {
            if (p.Level(ability) >= Ceiling) return;
            p.AddExp(ability, scaled);
            while (p.Level(ability) < Ceiling)
            {
                var required = c.RequiredExp(p.Level(ability));
                if (p.Exp(ability) < required) break;
                p.ConsumeExp(ability, required);
                p.IncrementLevel(ability);
            }
            if (p.Level(ability) >= Ceiling) p.ConsumeExp(ability, p.Exp(ability));
        }
        else
        {
            if (p.Level(ability) <= Floor) return;
            p.AddExp(ability, scaled);
            while (p.Level(ability) > Floor)
            {
                var required = c.RequiredExp(p.Level(ability) - 1);
                if (p.Exp(ability) < required) break;
                p.ConsumeExp(ability, required);
                p.DecrementLevel(ability);
            }
            if (p.Level(ability) <= Floor) p.ConsumeExp(ability, p.Exp(ability));
        }
    }

    /// <summary>
    /// 「鍛える球種」（<see cref="DevelopingPlayer.BreakingBallFocus"/>）が指す球種の、<see cref="DevelopingPlayer.LearnedPitches"/>
    /// 内のインデックス（設計書03 §3.1・issue #2067）。未指定／未習得の球種（ストレートを含む）を指しているときは
    /// null＝呼び手は従来どおりの共有 PitchRank 成長へ落ちる（安全な既定）。
    /// </summary>
    private static int? FocusedLearnedPitchIndex(DevelopingPlayer p)
    {
        if (p.BreakingBallFocus is not { } focus) return null;
        var idx = p.LearnedPitches.FindIndex(x => x.Type == focus);
        return idx >= 0 ? idx : null;
    }

    /// <summary>
    /// 変化球練習で鍛える球種を選んでいるとき（設計書03 §3.1・issue #2067）、共有の <see cref="AbilityKind.PitchRank"/> は
    /// 動かさず、<see cref="DevelopingPlayer.LearnedPitches"/>[<paramref name="index"/>] の鍛えた分（<see cref="LearnedPitch.FocusGain"/>）
    /// だけを伸ばす＝選んだ球種だけが上がる（他の球種・ストレートは底上げされない）。
    /// <para>量は<b>習得済みの変化球の数の倍</b>（2026-12-06 オーナー決定）: 未指定のとき全球種に配っていた量（共有の PitchRank が
    /// 1段上がる＝全球種が1段ずつ上がる）を、選んだ1球種にまとめて入れる。合計は未指定と同じで、表示の球種ランク
    /// （<see cref="DevelopingPlayer.PitchRankShown"/>＝土台＋鍛えた分の平均）も未指定とほぼ同じ速さで上がる。</para>
    /// 伸びしろ・能力ごとの伸びやすさ（#2066）・trainability・投手センスの倍率は <see cref="ApplyExp"/> の PitchRank と
    /// 同じもの（<see cref="ScaledExp"/>）を使う。才能上限も共有の <see cref="DevelopingPlayer.Cap"/>(PitchRank) を天井にする。
    /// 必要expは PitchRank と同じ曲線（<see cref="TrainingCoefficients.RequiredExp"/>）を、その球種のいまのランク
    /// （土台＋<see cref="LearnedPitch.TotalSharpnessOffset"/>）で引く。
    /// 未指定時（既定）はこのメソッド自体が呼ばれず、従来の <see cref="ApplyExp"/> が PitchRank を伸ばす（今の動きと1ビット一致）。
    /// </summary>
    internal static void ApplyLearnedPitchExp(DevelopingPlayer p, int index, double delta, TrainingCoefficients c)
    {
        var lp = p.LearnedPitches[index];
        var cap = p.Cap(AbilityKind.PitchRank);
        var baseLevel = p.Level(AbilityKind.PitchRank);
        if (baseLevel + lp.TotalSharpnessOffset >= cap) return;   // すでに共有の才能上限に達している

        var exp = lp.FocusExp + ScaledExp(p, AbilityKind.PitchRank, delta, c) * p.LearnedPitches.Count;
        var gain = lp.FocusGain;
        while (baseLevel + lp.SharpnessOffset + gain < cap)
        {
            // 必要expは PitchRank と同じ物差し（物理Lv）で引く（issue #1080・不変条件#1）。
            var required = c.RequiredExp(Players.AbilityScale.Phys(baseLevel + lp.SharpnessOffset + gain));
            if (exp < required) break;
            exp -= required;
            gain++;
        }

        if (baseLevel + lp.SharpnessOffset + gain >= cap) exp = 0.0;   // 上限到達時は余剰expを捨てる（ApplyExpと同じ扱い）
        p.LearnedPitches[index] = lp with { FocusGain = gain, FocusExp = exp };
    }

    /// <summary>
    /// 練習で伸びる隠し能力（<see cref="Players.HiddenTraitGrowth"/>・issue #2058 で土台）。<paramref name="menu"/> で伸びる行へ、
    /// 主効果の exp（個体差の倍率を掛ける前・<paramref name="deltaFor"/> にその行が借りる能力を渡して得る。見える主効果のあるメニューは
    /// その exp・主効果が隠し能力だけのメニューは借りる能力で作った exp）×割合を、その行が借りる能力の個体差の倍率で掛けて注ぐ。
    /// 必要expは Lv の能力ならその値・Lv の差分なら借りる能力の Lv＋差分の物差しで引き、段（<see cref="Players.HiddenTraitDefinition.Step"/>）ずつ上げる。
    /// 上限に届いたら余りは捨てる。鍛える球種だけの行（球種ごとの制球）は、鍛える球種にその球種を選んだ週だけ。乱数は使わない。
    /// 伸びる行が無いメニューは何もしない＝従来と1ビット一致。
    /// </summary>
    internal static void ApplyHiddenTraitGrowth(DevelopingPlayer p, TrainingMenu menu, Func<AbilityKind, double> deltaFor, TrainingCoefficients c)
    {
        foreach (var d in Players.HiddenTraitCatalog.All)
        {
            if (d.Growth is not { } g || g.Menu != menu) continue;
            var delta = deltaFor(g.ExpAs);
            if (delta <= 0.0) continue;
            if (g.FocusedPitchOnly && (p.BreakingBallFocus is not { } focus || !System.Linq.Enumerable.Contains(d.TargetPitches, focus) || FocusedLearnedPitchIndex(p) is null)) continue;
            var factor = g.Factor(c);
            if (factor <= 0.0) continue;
            AddHiddenTraitExp(p, d, ScaledExp(p, g.ExpAs, delta * factor, c),
                d.Kind == Players.HiddenTraitKind.Level ? _ => 0.0 : _ => p.Level(g.ExpAs), g.Max(c), c);
        }
    }

    /// <summary>
    /// 隠し能力1行へ exp を注いで段ずつ上げる（練習 <see cref="ApplyHiddenTraitGrowth"/>・実戦 <see cref="MatchGrowthModel.ApplyBattingExperience"/> が共有）。
    /// 必要expは今の物差し（物理Lv）で、値＋<paramref name="levelBase"/>（Lv の能力は0・Lv の差分は借りる能力の Lv）の段で引く。
    /// 上限に届いたら余りは捨てる。乱数は使わない。上限に届いている・注ぐ exp が0以下なら何もしない。
    /// </summary>
    internal static void AddHiddenTraitExp(DevelopingPlayer p, Players.HiddenTraitDefinition d, double addExp,
        Func<double, double> levelBase, double max, TrainingCoefficients c)
    {
        var value = p.Hidden.Get(d);
        if (addExp <= 0.0 || value >= max) return;
        var exp = (p.HiddenExp.TryGet(d.Id, out var held) ? held : 0.0) + addExp;
        while (value < max)
        {
            var level = levelBase(value) + value;
            // 必要expは今の物差し（物理Lv）で引く（issue #1080・ApplyExp と同じ）。
            var required = c.RequiredExp(Players.AbilityScale.Phys((int)Math.Round(level, MidpointRounding.AwayFromZero)));
            if (exp < required) break;
            exp -= required;
            value = Math.Min(max, value + d.Step);
        }
        if (value >= max) exp = 0.0;
        p.Hidden = p.Hidden.With(d.Id, value);
        p.HiddenExp = p.HiddenExp.With(d.Id, exp);
    }

    /// <summary>守備位置適性の育成（能力値と同じ必要exp曲線＋守備分野の伸びしろ）。設計書01 §1.1 / 03 §3.1。</summary>
    // internal: 実戦で守った位置の適性（MatchGrowthModel・issue #1636）が同じ式でexpを注ぐため。
    internal static void ApplyAptitudeExp(DevelopingPlayer p, Match.Field.FieldPosition pos, double delta, TrainingCoefficients c)
    {
        if (p.Aptitude(pos) >= p.AptitudeCap(pos)) return;

        p.AddAptitudeExp(pos, delta * p.DefenseGrowth);
        while (p.Aptitude(pos) < p.AptitudeCap(pos))
        {
            // 適性は能力レベルより緩い必要exp（ユーティリティを現実的な年数で作れるように・守備適性 未決1）。
            var required = c.RequiredExp(p.Aptitude(pos)) * c.AptitudeRequiredExpFactor;
            if (p.AptitudeExp(pos) < required) break;
            p.ConsumeAptitudeExp(pos, required);
            p.IncrementAptitude(pos);
        }

        if (p.Aptitude(pos) >= p.AptitudeCap(pos))
        {
            p.ConsumeAptitudeExp(pos, p.AptitudeExp(pos));
        }
    }
}
