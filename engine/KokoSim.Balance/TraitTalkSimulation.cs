using System.Globalization;
using System.Text;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Balance;

/// <summary>
/// 成績から見える特徴の会話（issue #3672）が、何年も続けたとき月に何回・どの話題で出て、どれだけ当たっているかを測る。
/// 自校を週ごとに育てながら、毎週Aチームと控え中心のBチームで1試合ずつ練習試合をさせ、毎週 <see cref="TraitTalkModel.Pick"/> を呼ぶ。
/// 「当たり」は、話に関係する能力が、同じ年の同じ強さの部員の真ん中より、話のとおりの側にあること（能力は確かめるだけで、選ぶ判定には使わない）。
/// </summary>
public static class TraitTalkSimulation
{
    private const int Years = 4;

    private sealed record Told(int School, int Year, int Week, TraitTalkTopic Topic, double Clarity, bool Right);

    /// <summary>話題と、確かめに使う能力（＋なら高い側・−なら低い側）。</summary>
    private static (Func<DevelopingPlayer, double> Of, int Side)[] Truth(TraitTalkTopic t)
    {
        static Func<DevelopingPlayer, double> A(AbilityKind k) => p => p.Level(k);
        return t switch
        {
            TraitTalkTopic.HardButLow => new[] { (A(AbilityKind.Power), 1), (A(AbilityKind.LaunchTendency), -1) },
            TraitTalkTopic.HighButWeak => new[] { (A(AbilityKind.LaunchTendency), 1), (A(AbilityKind.Power), -1) },
            TraitTalkTopic.HitsHard => new[] { (A(AbilityKind.Power), 1) },
            TraitTalkTopic.ChasesBalls => new[] { (A(AbilityKind.Discipline), -1) },
            TraitTalkTopic.LaysOffBalls => new[] { (A(AbilityKind.Discipline), 1) },
            TraitTalkTopic.Whiffs => new[] { (A(AbilityKind.Contact), -1) },
            TraitTalkTopic.MakesContact => new[] { (A(AbilityKind.Contact), 1) },
            TraitTalkTopic.MissesZone => new[] { (A(AbilityKind.Control), -1) },
            TraitTalkTopic.FillsZone => new[] { (A(AbilityKind.Control), 1) },
            TraitTalkTopic.MissesBats => new[] { (A(AbilityKind.Velocity), 1) },
            TraitTalkTopic.FastballGetsHit => new[] { (A(AbilityKind.Velocity), -1) },
            TraitTalkTopic.InfieldGems or TraitTalkTopic.OutfieldGems => new[] { (A(AbilityKind.Fielding), 1) },
            TraitTalkTopic.InfieldMisses or TraitTalkTopic.OutfieldMisses => new[] { (A(AbilityKind.Fielding), -1) },
            TraitTalkTopic.ThrowsOutRunners => new[] { ((Func<DevelopingPlayer, double>)(p => p.Level(AbilityKind.ArmStrength) + p.Level(AbilityKind.ThrowAccuracy)), 1) },
            _ => Array.Empty<(Func<DevelopingPlayer, double>, int)>(),   // ゴロ・強い打球を打たれる: 1つの能力では決まらない
        };
    }

    public static string Run(int schools, double strength, double opponent, ulong seed, TraitTalkCoefficients c)
    {
        var told = new List<Told>[schools];
        var people = new List<(int Year, DevelopingPlayer P)>[schools];   // 年ごとの部員の写し（真ん中を出すため）
        Parallel.For(0, schools, s => { told[s] = new(); people[s] = new(); One(s, strength, opponent, seed, c, told[s], people[s]); });

        var all = told.SelectMany(x => x).ToList(); var sb = new StringBuilder(); double years = schools * (Years - 1);
        L(sb, $"# 会話の回数と当たり（issue #3672）");
        L(sb, $"名声{strength:0}の自校 {schools} 校・相手の強さ{opponent:0}・{Years - 1}年ぶん（1年目は記録がたまるまでの助走で数えない）・シード {seed}。1年 {all.Count / years:0.0} 回。");
        L(sb, $"打撃 {100.0 * all.Count(x => TraitTalkModel.Of(x.Topic).Group == TraitTalkGroup.Batting) / all.Count:0}%・投球 {100.0 * all.Count(x => TraitTalkModel.Of(x.Topic).Group == TraitTalkGroup.Pitching) / all.Count:0}%・守備 {100.0 * all.Count(x => TraitTalkModel.Of(x.Topic).Group == TraitTalkGroup.Fielding) / all.Count:0}%／良い話 {100.0 * all.Count(x => TraitTalkModel.Of(x.Topic).Good) / all.Count:0}%");
        L(sb, $"");
        L(sb, $"| 話題 | 1年あたり | 当たり | はっきり度の平均 |"); L(sb, $"|---|---:|---:|---:|");
        foreach (var t in TraitTalkModel.Topics)
        {
            var w = all.Where(x => x.Topic == t.Topic).ToList(); var checks = Truth(t.Topic).Length > 0;
            L(sb, $"| {t.Topic} | {w.Count / years:0.00} | {(w.Count == 0 || !checks ? "-" : (100.0 * w.Count(x => x.Right) / w.Count).ToString("0", CultureInfo.InvariantCulture) + "%")} | {(w.Count == 0 ? 0 : w.Average(x => x.Clarity)):0.0} |");
        }
        return sb.ToString();
    }

    private static void One(int s, double strength, double opponent, ulong seed, TraitTalkCoefficients c, List<Told> told, List<(int, DevelopingPlayer)> people)
    {
        var ctx = SeasonContexts.Build(null); var rng = new Xoshiro256Random(seed * 7919UL + (ulong)s); var nextId = 1; var match = new GameContext { CapturePitches = true };
        var roster = new List<DevelopingPlayer>(); var store = new AnalyticsEventStore(); var history = new List<TraitTalkRecord>(); var insight = new InsightCoefficients(); int seq = 0, abs = 0, lastGame = -99;
        for (var year = 1; year <= Years + 2; year++)
        {
            var roll = RosterLifecycle.AdvanceYear(roster, year, ctx.Roster, rng, skills: ctx.Skills, personalities: ctx.Personalities, form: ctx.Form, talentCenter: ctx.Roster.TalentCenterFromFame(strength), nextId: nextId); nextId = roll.NextId;
            var (facilityCoef, budget) = ctx.ResolveFacility(); var training = ctx.Training with { FacilityCoef = facilityCoef };
            for (var week = 0; week < ctx.Calendar.WeeksPerYear; week++, abs++)
            {
                RosterLifecycle.OnWeekEntered(roster, week, ctx.Calendar); var camp = ctx.Calendar.CampMultiplier(week, ctx.Training);
                foreach (var p in roster)
                {
                    if (p.IsRetired || !ctx.Calendar.CanTrain(p.Grade, week)) continue;
                    DevelopmentModel.TrainWeekPlan(p, TrainingPresets.Resolve(p.Plan ?? TrainingPlan.Default, budget, p, null), training.ReferenceWeekMinutes, ctx.Calendar.StageIndex(p.Grade, week), camp, ctx.Stages, training, ctx.Skills, ctx.Personalities, ctx.Coaching, ctx.Equipment, roster);
                }
                if (year < 3) continue;   // 3学年がそろうまでは育てるだけ
                var active = RosterLifecycle.Active(roster).ToList(); HiddenGrowthWordModel.Week(active, 50, abs, insight);
                // 冬の対外試合禁止の間は試合をしない（12〜2月の約13週）
                if (week is < 36 or >= 48)
                {
                    lastGame = abs; var order = active.OrderByDescending(p => p.AverageLevel()).ToList(); var starters = order.Take(12).ToHashSet();
                    foreach (var side in new[] { order, order.Where(p => !starters.Contains(p)).ToList() })
                    {
                        if (side.Count < 11) continue; var g = rng.Fork(0x3672_0000UL ^ (ulong)(seq + 1)); var away = seq % 2 == 0;
                        var own = RosterTeamBuilder.Build(side, "自校"); var opp = StrengthTeamFactory.Create(opponent, "相手", g.Fork(1)) with { Tactics = new AiTacticsBrain(new AiProfile(TacticalSense: 50, TierRank: 3, SchoolStyle.TotalBaseball)) };
                        var r = GameEngine.Play(away ? own : opp, away ? opp : own, match, g.Fork(2));
                        store.Add(GameEventFactory.From(r, new GameEventHeader { Year = year, Sequence = seq++, Week = week, Kind = TournamentKind.Summer, IsOfficial = false, OpponentId = 1, OpponentTier = Tier.D, ManagerIsAway = away }));
                    }
                }
                if (TraitTalkModel.Pick(active, new MetricCalculator(store), history, year, abs, lastGame, c) is not { } n) continue;
                history.Add(new TraitTalkRecord(n.Player.Id, n.Topic, year, abs)); if (year < 4) continue;
                // 投球の話は投手どうし、難しい打球の話は同じ指標が出ている野手（＝内野どうし・外野どうし）、ほかは部員全体と比べる
                var calc = new MetricCalculator(store); var mark = TraitTalkModel.Of(n.Topic).Marks[0].MetricId;
                var peers = TraitTalkModel.Of(n.Topic).Group == TraitTalkGroup.Pitching ? active.Where(p => PitcherRoleResolver.LeansPitcher(p)).ToList()
                    : mark is "H1" or "H2" ? active.Where(p => calc.Evaluate(mark, new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, p.Id))).Denominator >= 15).ToList() : active;
                if (peers.Count < 3) peers = active;
                var right = Truth(n.Topic).All(k => { var m = peers.Select(k.Of).OrderBy(x => x).ToList()[peers.Count / 2]; return k.Side > 0 ? k.Of(n.Player) >= m : k.Of(n.Player) <= m; });
                lock (told) told.Add(new Told(s, year, week, n.Topic, n.Clarity, right));
            }
        }
    }

    private static void L(StringBuilder sb, FormattableString s) => sb.AppendLine(FormattableString.Invariant(s));
}
