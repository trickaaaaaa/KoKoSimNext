using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 大敗した試合の振り返り（issue #3571）。オーナー決定「ちゃんと結果・事実に基づいていること」＝会話の数字が、試合の記録と必ず合うことを見る。
/// </summary>
public sealed class BlowoutReviewTests
{
    /// <summary>弱い学校と強い学校の試合から、大敗だけを集める（自校が先攻・後攻の両方）。</summary>
    private static readonly Lazy<IReadOnlyList<(GameResult Game, bool Away, BlowoutReview Review)>> Losses = new(() =>
    {
        var list = new List<(GameResult, bool, BlowoutReview)>(); var form = new FormCoefficients(); var none = Array.Empty<ManagerTrait>();
        for (var i = 0UL; i < 260 && list.Count < 90; i++)
        {
            var rng = new Xoshiro256Random(0xB10_0000UL + i * 7919UL); var away = i % 2 == 0;
            var own = StrengthTeamFactory.Create(38, "自", rng.Fork(1)) with { Tactics = EnemyAiFactory.BrainFor(new AiProfile(50, 2, SchoolStyle.Standard), none) };
            var foe = StrengthTeamFactory.Create(66, "相手", rng.Fork(2)) with { Tactics = EnemyAiFactory.BrainFor(new AiProfile(60, 4, SchoolStyle.Standard), none) };
            var g = GameEngine.Play(away ? own : foe, away ? foe : own, new GameContext { TieBreakEnabled = true, MercyRuleEnabled = i % 3 != 0 }, rng.Fork(3));
            if (MatchConditionModel.IsBlowoutLoss(g, away, form)) list.Add((g, away, BlowoutReview.Analyze(g, away)));
        }
        return list;
    });

    /// <summary>数が、戦績に残る別の数え方（スコアブックと同じボックススコア）と合う。</summary>
    [Fact]
    public void Numbers_MatchTheBoxScore()
    {
        Assert.True(Losses.Value.Count >= 60, $"大敗が少ない（{Losses.Value.Count}）");
        foreach (var (g, away, r) in Losses.Value)
        {
            var rec = MatchRecordFactory.From(g, new MatchRecord { ManagerIsAway = away }); var own = away ? rec.Away! : rec.Home!; var foe = away ? rec.Home! : rec.Away!;
            Assert.Equal((rec.OwnRuns, rec.OpponentRuns), (r.OwnRuns, r.OpponentRuns));
            Assert.Equal(foe.Hits, r.HitsAllowed);
            Assert.Equal(foe.Batting.Sum(b => b.WalksHbp), r.WalksAllowed);
            Assert.Equal(foe.Batting.Sum(b => b.HomeRuns), r.HomeRunsAllowed);
            Assert.Equal(foe.Batting.Sum(b => b.StolenBases), r.StolenBasesAllowed);
            Assert.Equal(own.Hits, r.Hits);
            Assert.Equal(own.Batting.Sum(b => b.StrikeOuts), r.StrikeOuts);
            Assert.Equal(own.Errors, r.Errors);
            Assert.Equal(foe.LineScore.Max(), r.WorstInningRuns);
            Assert.Equal(r.WorstInningRuns, foe.LineScore[r.WorstInning - 1]);
            Assert.True(r.CalledStrikeOuts + r.FastballSwingingStrikeOuts <= r.StrikeOuts);
            Assert.InRange(r.EarnedRuns, 0, r.OpponentRuns);
        }
    }

    /// <summary>文に出てくる数字が、その試合の数と合う。決まり文句も、裏付けのある試合でだけ出る。</summary>
    [Fact]
    public void Sentences_SayOnlyWhatHappened()
    {
        var seen = new HashSet<string>();
        foreach (var (g, away, r) in Losses.Value)
        {
            var text = r.Fact1() + r.Fact2() + r.Voice();
            void When(string phrase, bool fact) { if (text.Contains(phrase)) { seen.Add(phrase); Assert.True(fact, $"事実と違う: {phrase}｜{text}"); } }
            int N(string pattern) { var m = Regex.Match(text, pattern); return m.Success ? int.Parse(m.Groups[1].Value) : -1; }
            void Same(string pattern, int want) { var n = N(pattern); if (n >= 0) { seen.Add(pattern); Assert.Equal(want, n); } }

            var foes = g.Log.Where(e => e.IsTop != away).ToList(); var mine = g.Log.Where(e => e.IsTop == away).ToList(); var worst = foes.Where(e => e.Inning == r.WorstInning).ToList();
            Same("打たれたヒットが([0-9]+)本", r.HitsAllowed); Same("四死球が([0-9]+)", r.WalksAllowed); Same("ヒットは([0-9]+)本、", r.Hits); Same("三振は([0-9]+)個", r.StrikeOuts);
            Same("失策が([0-9]+)", r.Errors); Same("盗塁も([0-9]+)", r.StolenBasesAllowed); Same("([0-9]+)失点のうち", r.OpponentRuns); Same("回の([0-9]+)点です", r.WorstInningRuns);
            Same("ランナーが二塁まで進んだのは、([0-9]+)イニング", mine.GroupBy(e => e.Inning).Count(x => x.Any(e => e.BaseSecondBefore || e.BaseThirdBefore || e.BaseSecondAfter || e.BaseThirdAfter || e.RunsScored > 0)));
            When("打者が一巡しました", worst.Count >= 9);
            When("先頭を歩かせた", worst[0].Result == PlateAppearanceResult.Walk);
            When("先頭への死球", worst[0].Result == PlateAppearanceResult.HitByPitch);
            When("先頭に打たれた", worst[0].Result.IsHit());
            When("先頭打者が塁に出た回は、一度もありません", mine.GroupBy(e => e.Inning).All(x => !(x.First().BaseFirstAfter || x.First().BaseSecondAfter || x.First().BaseThirdAfter || x.First().RunsScored > 0)));
            When("タイムを取らないまま", !g.TimeoutLog.Any(t => !t.IsOffense && t.TeamIsAway == away && t.Inning == r.WorstInning));
            When("タイムで集まった", g.TimeoutLog.Any(t => !t.IsOffense && t.TeamIsAway == away && t.Inning == r.WorstInning));
            When("まっすぐを空振りして", r.FastballSwingingStrikeOuts >= 3);
            When("三振は少なかった", r.StrikeOuts <= 4);
            Assert.DoesNotContain("null", text);
            Assert.DoesNotMatch("[1-9][0-9]つ", text);   // 「13つ」とは言わない
        }
        Assert.True(seen.Count >= 10, "見た言い回しが少ない: " + string.Join("／", seen));
    }

    /// <summary>いちばん悪かった分野を選ぶ。</summary>
    [Theory]
    [InlineData(2, 11, 10, 0, CoachingArea.Pitching)]
    [InlineData(0, 8, 7, 0, CoachingArea.Batting)]
    [InlineData(3, 12, 5, 4, CoachingArea.Defense)]
    public void Area_IsTheWorstPart(int own, int foe, int earned, int steals, CoachingArea want)
        => Assert.Equal(want, new BlowoutReview { OwnRuns = own, OpponentRuns = foe, EarnedRuns = earned, StolenBasesAllowed = steals }.Area);

    [Fact]
    public void Score_MentionsTheMercyRule()
    {
        Assert.Equal("2−11", new BlowoutReview { OwnRuns = 2, OpponentRuns = 11, Innings = 9 }.ScoreText());
        Assert.Equal("0−10の5回コールド", new BlowoutReview { OwnRuns = 0, OpponentRuns = 10, Innings = 5, MercyEnded = true }.ScoreText());
    }

    // ───────── 監督の成長と決算 ─────────

    [Fact]
    public void Lesson_RaisesOnlyTheGivenArea_AndReportsWhatMoved()
    {
        var c = new ManagerGrowthCoefficients();
        var m = new Manager { CoachingBatting = 20, CoachingPitching = 40, CoachingDefense = 30 };
        var n = ManagerGrowthEvents.LearnFromBigLoss(m, CoachingArea.Pitching, c);
        Assert.Equal((20.0, 43.0, 30.0), (m.CoachingBatting, m.CoachingPitching, m.CoachingDefense));
        Assert.Equal(new ManagerSkillChange(0, 3, 0, 0, 0), n.Moved);
        m.CoachingPitching = 98;
        Assert.Equal(1.0, ManagerGrowthEvents.LearnFromBigLoss(m, CoachingArea.Pitching, c).Moved.Pitching, 9);   // 上限の99で止まった分は言わない
    }

    /// <summary>年度末の節目は、それぞれが動かした量だけを持つ（自然な伸び・名声・部費は入らない）。</summary>
    [Fact]
    public void YearlyNotices_CarryOnlyTheirOwnChange()
    {
        var c = new ManagerGrowthCoefficients { FamousRivalProb = 1, ProObVisitBaseProb = 1, MentorProb = 1, BigLossProb = 1 };
        var m = new Manager { Fame = 50, Funds = 500 };
        var before = (m.CoachingBatting + m.CoachingPitching + m.CoachingDefense, m.TacticalSense, m.TalentEye);
        var fired = ManagerGrowthEvents.Yearly(m, reachedKoshien: true, wins: 5, new Xoshiro256Random(3), c, hadBlowoutLoss: true, attendSeminar: true);
        Assert.Equal(6, fired.Count);
        Assert.All(fired, n => Assert.NotEqual(default, n.Moved));
        Assert.Equal(5.0, fired.Single(n => n.Type == ManagerGrowthEventType.KoshienExperience).Moved.Tactical, 9);
        Assert.Equal(m.CoachingBatting + m.CoachingPitching + m.CoachingDefense - before.Item1, fired.Sum(n => n.Moved.Batting + n.Moved.Pitching + n.Moved.Defense), 9);
        Assert.Equal(m.TacticalSense - before.TacticalSense, fired.Sum(n => n.Moved.Tactical), 9);
        Assert.Equal(m.TalentEye - before.TalentEye, fired.Sum(n => n.Moved.TalentEye), 9);
    }

    [Theory]
    [InlineData(60, false, false)]
    [InlineData(60, true, true)]
    [InlineData(0, false, false)]   // 足りなくて0で止まる年
    public void Settlement_AddsUp(double funds, bool koshien, bool champion)
    {
        YearSettlement? s = null; var m = new Manager { Funds = funds, Fame = 5, Trust = 30 };
        ManagerSeasonUpdate.Apply(m, koshien, champion, wins: 4, new Xoshiro256Random(1), attendSeminar: false, nationalStageWins: koshien ? 3 : 0,
            contracts: ContractCatalog.Default.Aggregate(ContractSet.Initial()), settled: x => s = x);
        Assert.NotNull(s);
        Assert.Equal(funds, s!.Before, 9); Assert.Equal(m.Funds, s.After, 9);
        Assert.Equal(Math.Max(0.0, s.Before + s.Income - s.Expense), s.After, 9);
        Assert.Equal(koshien, s.KoshienBonus > 0); Assert.Equal(champion, s.TitleBonus > 0);
        Assert.True(s.Camps > 0 && s.Prize > 0 && s.SchoolBudget > 0);
    }

    /// <summary>会話の順番は、どの話でも「報告 → 選手の一言 → 監督の方針」（一言は報告の中身を受けて話すので、先に出すと何のことか分からない）。</summary>
    [Theory]
    [InlineData("mgr_big_loss_pitching")]
    [InlineData("mgr_big_loss_batting")]
    [InlineData("mgr_big_loss_defense")]
    public void TheVoiceComesAfterTheReport_AndBeforeTheManager(string id)
    {
        var e = KokoSim.Engine.Season.Events.EventTableParser.Parse(System.IO.File.ReadAllText(TestData.Find("events.yaml"))).Single(x => x.Id == id);
        Assert.True(e.Variants.Count >= 3);
        foreach (var lines in e.Variants.Select(v => v.Lines.Select(l => l.Say).ToList()))
        {
            var game = lines.FindIndex(s => s.StartsWith("{loss_game}"));
            var fact = lines.IndexOf("{loss_fact1}");
            var voice = lines.IndexOf("{loss_voice}");
            var lesson = lines.FindIndex(s => s.Contains("{lesson}"));
            Assert.True(game >= 0 && game < fact && fact < lesson, string.Join("／", lines));
            if (voice >= 0) Assert.True(fact < voice && voice < lesson, string.Join("／", lines));
        }
    }
}
