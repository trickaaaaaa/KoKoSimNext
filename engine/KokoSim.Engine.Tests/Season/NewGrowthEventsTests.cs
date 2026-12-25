using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// issue #694 で足した上昇イベント（分野別の覚醒・大覚醒・伸びしろアップ・新球種・大舞台）。
/// どれも「兆し」の上に起き、才能上限を超えず、表示用の通知には実際に動いた量が載る。
/// </summary>
public sealed class NewGrowthEventsTests
{
    /// <summary>全部の確率を0にした係数（テストごとに1つだけ開ける）。</summary>
    private static GrowthEventCoefficients None() => new()
    {
        AwakeningWeeklyProb = 0, BreakthroughWeeklyProb = 0, SlumpWeeklyProb = 0, PlateauWeeklyProb = 0,
        YipsWeeklyProb = 0, GrandAwakeningWeeklyProb = 0, GrowthSurgeWeeklyProb = 0, NewPitchWeeklyProb = 0,
    };

    private static DevelopingPlayer Fielder(int level = 40, int cap = 99)
    {
        var p = new DevelopingPlayer();
        PitcherRoleResolver.SeedAptitudeForRole(p, false);
        foreach (var k in AbilityKinds.All) { p.SetLevel(k, level); p.SetCap(k, cap); }
        return p;
    }

    private static DevelopingPlayer Pitcher()
    {
        var p = new DevelopingPlayer();
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        foreach (var k in AbilityKinds.All) { p.SetLevel(k, 40); p.SetCap(k, 99); }
        return p;
    }

    [Fact]
    public void Awakening_RaisesTwoDifferentAbilitiesOfOneDomain_AndReportsTheRealGains()
    {
        var p = Fielder();
        p.BattingGrowth = 1.4; p.DefenseGrowth = 1.4;
        p.ConditionValue = 0.5;
        var c = None() with { AwakeningWeeklyProb = 1.0 };

        var n = Assert.Single(GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(3), c));
        Assert.Equal(GrowthEventType.Awakening, n.Type);
        Assert.NotNull(n.Domain);
        Assert.Equal(2, n.Gains.Count);
        Assert.NotEqual(n.Gains[0].Ability, n.Gains[1].Ability);
        var kinds = GrowthEventModel.KindsOf(n.Domain!.Value);
        foreach (var g in n.Gains)
        {
            Assert.Contains(g.Ability, kinds);
            Assert.Equal(c.AwakeningGain, g.Amount);
            Assert.Equal(40 + c.AwakeningGain, p.Level(g.Ability));
        }
    }

    [Fact]
    public void Awakening_PicksVariousDomains()
    {
        var c = None() with { AwakeningWeeklyProb = 1.0 };
        var seen = new System.Collections.Generic.HashSet<GrowthDomain>();
        for (ulong s = 1; s <= 40; s++)
        {
            var p = Fielder();
            p.BattingGrowth = 1.4; p.DefenseGrowth = 1.4;
            p.ConditionValue = 0.5;
            foreach (var n in GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(s), c)) seen.Add(n.Domain!.Value);
        }
        Assert.Contains(GrowthDomain.Batting, seen);
        Assert.Contains(GrowthDomain.Defense, seen);
        Assert.Contains(GrowthDomain.Running, seen);
        Assert.DoesNotContain(GrowthDomain.Pitching, seen);   // 投球の覚醒は投手寄りの選手だけ
    }

    [Fact]
    public void Awakening_AtCap_DoesNotFire()
    {
        var p = Fielder(level: 70, cap: 70);
        p.BattingGrowth = 1.4; p.DefenseGrowth = 1.4;
        p.ConditionValue = 0.5;
        Assert.Empty(GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(1), None() with { AwakeningWeeklyProb = 1.0 }));
        Assert.All(AbilityKinds.All, k => Assert.Equal(70, p.Level(k)));
    }

    [Fact]
    public void GrandAwakening_NeedsStrongForm_AndLiftsTheCapOfThatAbility()
    {
        var c = None() with { GrandAwakeningWeeklyProb = 1.0 };
        var lukewarm = Fielder(level: 60, cap: 62);
        lukewarm.BattingGrowth = 1.4;
        lukewarm.ConditionValue = 0.2;   // 好調が足りない
        Assert.Empty(GrowthEventModel.Week(new[] { lukewarm }, new Xoshiro256Random(1), c));

        var p = Fielder(level: 60, cap: 62);
        p.BattingGrowth = 1.4;
        p.ConditionValue = 0.6;
        var n = Assert.Single(GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(1), c));
        Assert.Equal(GrowthEventType.GrandAwakening, n.Type);
        var g = Assert.Single(n.Gains);
        Assert.Equal(62 + c.GrandAwakeningCapLift, p.Cap(g.Ability));
        Assert.Equal(p.Cap(g.Ability), p.Level(g.Ability));   // 上がった上限まで（+10 は上限で止まる）
        Assert.Equal(p.Level(g.Ability) - 60, g.Amount);
    }

    [Fact]
    public void GrowthSurge_RaisesGrowthAndCap_SoLaterTrainingGrowsFaster()
    {
        var c = None() with { GrowthSurgeWeeklyProb = 1.0 };
        var p = Fielder(cap: 80);
        p.ConditionValue = 0.5;
        var n = Assert.Single(GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(5), c));
        Assert.Equal(GrowthEventType.GrowthSurge, n.Type);
        Assert.Equal(c.GrowthSurgeCapLift, n.CapLift);
        foreach (var k in AbilityKinds.All) Assert.Equal(40, p.Level(k));   // その場では動かない

        // 同じ分野の練習で、伸びしろアップした選手のほうが伸びる。
        var plain = Fielder(cap: 80);
        var (ability, menu) = n.Domain == GrowthDomain.Defense
            ? (AbilityKind.Fielding, TrainingMenu.InfieldDefense)
            : (AbilityKind.Contact, TrainingMenu.Batting);
        var t = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        for (var i = 0; i < 60; i++)
        {
            DevelopmentModel.TrainWeek(p, menu, 1, 1.0, stages, t);
            DevelopmentModel.TrainWeek(plain, menu, 1, 1.0, stages, t);
        }
        Assert.True(p.Level(ability) > plain.Level(ability),
            $"伸びしろアップ後の練習で差が出ない（{p.Level(ability)} vs {plain.Level(ability)}）");
    }

    [Fact]
    public void GrowthSurge_StopsAtItsMax()
    {
        var c = None() with { GrowthSurgeWeeklyProb = 1.0 };
        var p = Fielder();
        p.BattingGrowth = 1.79; p.DefenseGrowth = 1.79;
        p.ConditionValue = 0.5;
        GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(9), c);
        Assert.True(p.BattingGrowth <= c.GrowthSurgeMax + 1e-9 && p.DefenseGrowth <= c.GrowthSurgeMax + 1e-9);
    }

    [Fact]
    public void NewPitch_OnlyPitchers_LearnUntilMax_ThenRefineTheWeakest()
    {
        var c = None() with { NewPitchWeeklyProb = 1.0 };
        Assert.Empty(GrowthEventModel.Week(new[] { Fielder() }, new Xoshiro256Random(1), c));

        var p = Pitcher();
        var rng = new Xoshiro256Random(2);
        for (var i = 0; i < c.NewPitchMaxBreaking; i++)
        {
            var n = Assert.Single(GrowthEventModel.Week(new[] { p }, rng, c));
            Assert.Equal(GrowthEventType.NewPitch, n.Type);
            Assert.Contains(p.LearnedPitches, lp => lp.Type == n.Pitch);
        }
        Assert.Equal(c.NewPitchMaxBreaking, p.LearnedPitches.Count);
        Assert.Equal(p.LearnedPitches.Count, p.LearnedPitches.Select(x => x.Type).Distinct().Count());

        var refined = Assert.Single(GrowthEventModel.Week(new[] { p }, rng, c));
        Assert.Equal(GrowthEventType.PitchRefined, refined.Type);
        Assert.Equal(c.NewPitchMaxBreaking, p.LearnedPitches.Count);
        var lp2 = p.LearnedPitches.Single(x => x.Type == refined.Pitch);
        Assert.Equal(c.NewPitchOffset + c.PitchRefineGain, lp2.SharpnessOffset);
        Assert.Equal(c.NewPitchOffset, lp2.PowerOffset);
    }

    [Theory]
    [InlineData(10, 0)]
    [InlineData(10, 3)]
    [InlineData(7, 4)]
    public void NewPitch_DoesNotLowerPitchRankShown(int gain0, int gain1)
    {
        var c = None() with { NewPitchWeeklyProb = 1.0 };
        var p = PitcherWith(
            new LearnedPitch(PitchType.Slider, 0, 0) { FocusGain = gain0 },
            new LearnedPitch(PitchType.Curve, 0, 0) { FocusGain = gain1 });
        var before = p.PitchRankShown;
        Assert.True(before > p.Level(AbilityKind.PitchRank));

        var n = Assert.Single(GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(3), c));
        Assert.Equal(GrowthEventType.NewPitch, n.Type);

        Assert.Equal(3, p.LearnedPitches.Count);
        Assert.True(p.PitchRankShown >= before, $"{before} -> {p.PitchRankShown}");
        Assert.Equal((gain0 + gain1) / 2, p.LearnedPitches.Single(x => x.Type == n.Pitch).FocusGain);
    }

    [Fact]
    public void NewPitch_WithoutFocusTraining_StartsAtZeroFocusGain()
    {
        var c = None() with { NewPitchWeeklyProb = 1.0 };
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0));
        GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(3), c);
        Assert.All(p.LearnedPitches, lp => Assert.Equal(0, lp.FocusGain));
        Assert.Equal(p.Level(AbilityKind.PitchRank), p.PitchRankShown);
    }

    private static DevelopingPlayer PitcherWith(params LearnedPitch[] pitches)
    {
        var p = Pitcher();
        p.LearnedPitches.Clear();
        p.LearnedPitches.AddRange(pitches);
        return p;
    }

    [Fact]
    public void NewPitch_Refine_PicksLowestTotalSharpness_EvenWhenAnotherPitchWasTrained()
    {
        var c = None() with { NewPitchWeeklyProb = 1.0, NewPitchMaxBreaking = 4 };
        var slider = new LearnedPitch(PitchType.Slider, -15, 5) { FocusGain = 12 };   // キレ +17
        var curve = new LearnedPitch(PitchType.Curve, 3, -8);                          // キレ -8
        var fork = new LearnedPitch(PitchType.Fork, 0, 0);
        var change = new LearnedPitch(PitchType.Changeup, 0, 0);
        var p = PitcherWith(slider, curve, fork, change);
        var n = Assert.Single(GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(3), c));
        Assert.Equal(GrowthEventType.PitchRefined, n.Type);
        Assert.Equal(PitchType.Curve, n.Pitch);
        var after = p.LearnedPitches.Single(x => x.Type == PitchType.Curve);
        Assert.Equal(-8 + c.PitchRefineGain, after.SharpnessOffset);
        Assert.Equal(3, after.PowerOffset);
    }

    [Fact]
    public void NewPitch_Refine_SkipsPitchesWithSharpnessAtMax_AndDoesNothingWhenAllAre()
    {
        var c = None() with { NewPitchWeeklyProb = 1.0, NewPitchMaxBreaking = 2 };
        var capped = new LearnedPitch(PitchType.Slider, 0, 20);
        var open = new LearnedPitch(PitchType.Curve, 0, 10);
        var p = PitcherWith(capped, open);
        var n = Assert.Single(GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(4), c));
        Assert.Equal(PitchType.Curve, n.Pitch);

        var all = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 20), new LearnedPitch(PitchType.Curve, 5, 20));
        Assert.Empty(GrowthEventModel.Week(new[] { all }, new Xoshiro256Random(5), c));
    }

    // ===== 練習計画に時間が入っている分野でだけ起きる（issue #1204） =====

    private static System.Func<DevelopingPlayer, System.Collections.Generic.IReadOnlyCollection<TrainingField>> Only(
        params TrainingField[] fields) => _ => fields;

    private static DevelopingPlayer SparklingPitcher()
    {
        var p = Pitcher();
        p.BattingGrowth = 1.4; p.DefenseGrowth = 1.4; p.PitchingGrowth = 1.4;
        p.ConditionValue = 0.9;
        return p;
    }

    [Fact]
    public void TrainedFields_AreTheFieldsWithAtLeastOneMinute_AndRestHasNone()
    {
        var alloc = new[]
        {
            new MenuAllocation(TrainingMenu.Batting, 60), new MenuAllocation(TrainingMenu.Strength, 30),
            new MenuAllocation(TrainingMenu.Bunt, 10), new MenuAllocation(TrainingMenu.Pitching, 0),
            new MenuAllocation(TrainingMenu.Rest, 100),
        };
        var f = TrainingFields.Trained(alloc);
        Assert.Equal(new[] { TrainingField.Batting, TrainingField.BaseRunning }, f.OrderBy(x => x).ToArray());
        Assert.Equal(TrainingField.Batting, TrainingFields.Of(GrowthDomain.Batting));
        Assert.Equal(TrainingField.Pitching, TrainingFields.Of(GrowthDomain.Pitching));
        Assert.Equal(TrainingField.Defense, TrainingFields.Of(GrowthDomain.Defense));
        Assert.Equal(TrainingField.BaseRunning, TrainingFields.Of(GrowthDomain.Running));
    }

    [Fact]
    public void Awakening_AndGrandAwakening_NeverPickADomainWithoutPractice()
    {
        var c = None() with { AwakeningWeeklyProb = 1.0, GrandAwakeningWeeklyProb = 1.0 };
        var seen = new System.Collections.Generic.HashSet<GrowthDomain>();
        for (ulong s = 1; s <= 60; s++)
        {
            var p = SparklingPitcher();
            foreach (var n in GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(s), c, Only(TrainingField.Batting, TrainingField.Defense)))
                seen.Add(n.Domain!.Value);
        }
        Assert.NotEmpty(seen);
        Assert.DoesNotContain(GrowthDomain.Pitching, seen);
        Assert.DoesNotContain(GrowthDomain.Running, seen);

        // 投球の練習をしている投手では、投球の覚醒も今どおり起きる。
        var pitchSeen = new System.Collections.Generic.HashSet<GrowthDomain>();
        for (ulong s = 1; s <= 60; s++)
            foreach (var n in GrowthEventModel.Week(new[] { SparklingPitcher() }, new Xoshiro256Random(s), c, Only(TrainingField.Pitching)))
                pitchSeen.Add(n.Domain!.Value);
        Assert.Equal(new[] { GrowthDomain.Pitching }, pitchSeen.ToArray());
    }

    [Fact]
    public void GrowthSurge_NeverPicksADomainWithoutPractice()
    {
        var c = None() with { GrowthSurgeWeeklyProb = 1.0 };
        var seen = new System.Collections.Generic.HashSet<GrowthDomain>();
        for (ulong s = 1; s <= 60; s++)
            foreach (var n in GrowthEventModel.Week(new[] { SparklingPitcher() }, new Xoshiro256Random(s), c, Only(TrainingField.Defense)))
                seen.Add(n.Domain!.Value);
        Assert.Equal(new[] { GrowthDomain.Defense }, seen.ToArray());

        // 走塁だけ練習している選手には、伸びしろアップの分野（打撃・守備・投球）が無い＝起きない。
        var p = SparklingPitcher();
        Assert.Empty(GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(1), c, Only(TrainingField.BaseRunning)));
        Assert.Equal(1.4, p.BattingGrowth);
    }

    [Fact]
    public void NewPitch_OnlyWhilePracticingPitching()
    {
        var c = None() with { NewPitchWeeklyProb = 1.0 };
        var p = Pitcher();
        for (ulong s = 1; s <= 20; s++)
            Assert.Empty(GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(s), c, Only(TrainingField.Batting, TrainingField.Defense)));
        Assert.Empty(p.LearnedPitches);

        var n = Assert.Single(GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(1), c, Only(TrainingField.Pitching)));
        Assert.Equal(GrowthEventType.NewPitch, n.Type);
    }

    [Fact]
    public void NoPractice_NoUpwardGrowthEvents_ButNullMeansUnrestricted()
    {
        var c = None() with { AwakeningWeeklyProb = 1.0, GrandAwakeningWeeklyProb = 1.0, GrowthSurgeWeeklyProb = 1.0, NewPitchWeeklyProb = 1.0 };
        Assert.Empty(GrowthEventModel.Week(new[] { SparklingPitcher() }, new Xoshiro256Random(1), c, Only()));
        Assert.NotEmpty(GrowthEventModel.Week(new[] { SparklingPitcher() }, new Xoshiro256Random(1), c));
    }

    private static GameResult Game(BattingLine[] batting, PitchingLine[] pitching) => new()
    {
        AwayName = "相手", HomeName = "自校", AwayRuns = 1, HomeRuns = 5,
        InningsPlayed = 9, TotalPitches = 250, PitcherChanges = 0,
        HomeBatting = batting, HomePitching = pitching,
    };

    [Fact]
    public void BigStage_OnlyForStandoutLines_AndRaisesMental()
    {
        var c = new GrowthEventCoefficients();
        var hero = Fielder(); hero.Id = 1;
        var quiet = Fielder(); quiet.Id = 2;
        var ace = Pitcher(); ace.Id = 3;
        var game = Game(
            new[]
            {
                new BattingLine(1, FieldPosition.CenterField, "英雄", 5, 5, 3, 1, 0, 0, 2, 0, 0, SourceId: 1),
                new BattingLine(2, FieldPosition.LeftField, "静か", 4, 4, 1, 0, 0, 0, 0, 0, 1, SourceId: 2),
            },
            new[] { new PitchingLine("エース", 27, 30, 4, 1, 8, 1, 110, SourceId: 3) });

        var notices = GrowthEventModel.BigStage(game, managerIsAway: false, new[] { hero, quiet, ace },
            prob: 1.0, new Xoshiro256Random(4), c);

        Assert.Equal(2, notices.Count);
        Assert.DoesNotContain(notices, n => n.Player == quiet);
        Assert.All(notices, n => Assert.Equal(GrowthEventType.BigStage, n.Type));
        Assert.Equal(GrowthDomain.Pitching, notices.Single(n => n.Player == ace).Domain);
        Assert.Equal(GrowthDomain.Batting, notices.Single(n => n.Player == hero).Domain);
        // 既定の精神力は表示 AverageDisplay（今の物差しの50・issue #1080）。
        Assert.Equal(KokoSim.Engine.Players.AbilityScale.AverageDisplay + c.BigStageMentalGain, hero.Mental);
        Assert.Equal(KokoSim.Engine.Players.AbilityScale.AverageDisplay, quiet.Mental);
    }

    [Fact]
    public void BigStage_ProbabilityFollowsTheTournament()
    {
        var c = new GrowthEventCoefficients();
        Assert.True(c.BigStageProb(TournamentKind.SummerKoshien) > c.BigStageProb(TournamentKind.Regional));
        Assert.True(c.BigStageProb(TournamentKind.Regional) > c.BigStageProb(TournamentKind.Summer));
        Assert.Equal(c.BigStageProb(TournamentKind.SummerKoshien), c.BigStageProb(TournamentKind.SenbatsuKoshien));

        var hero = Fielder(); hero.Id = 1;
        var game = Game(new[] { new BattingLine(1, FieldPosition.CenterField, "英雄", 5, 5, 4, 0, 0, 1, 4, 0, 0, SourceId: 1) },
            System.Array.Empty<PitchingLine>());
        Assert.Empty(GrowthEventModel.BigStage(game, false, new[] { hero }, prob: 0.0, new Xoshiro256Random(1), c));
    }
    [Fact]
    public void BigStageProb_RisesWithOpponentTier_AndNeverExceedsOne()
    {
        var c = new GrowthEventCoefficients();
        const double self = 55;   // D
        double P(double opp, TournamentKind k = TournamentKind.Summer) => GrowthEventModel.BigStageProb(k, self, opp, c);

        var lower2 = P(35);   // F
        var lower1 = P(45);   // E
        var even = P(55);     // D
        var upper1 = P(65);   // C
        var upper2 = P(75);   // B
        Assert.True(lower2 < lower1 && lower1 < even && even < upper1 && upper1 < upper2);
        Assert.Equal(c.BigStageProb(TournamentKind.Summer), even, 12);
        Assert.True(lower2 <= c.BigStageProb(TournamentKind.Summer) * c.BigStageOppLower2 + 1e-12);
        Assert.True(lower2 < 0.02);
        Assert.Equal(P(5), lower2, 12);    // 格下2段以上は同じ係数
        Assert.Equal(upper2, P(95), 12);   // 格上2段以上は同じ係数

        foreach (var k in new[] { TournamentKind.SummerKoshien, TournamentKind.Regional, TournamentKind.Summer })
        foreach (var opp in new[] { 5.0, 35, 55, 75, 95 })
            Assert.InRange(P(opp, k), 0.0, 1.0);
        Assert.Equal(1.0, GrowthEventModel.BigStageProb(
            TournamentKind.SummerKoshien, 55, 95, new GrowthEventCoefficients { BigStageProbKoshien = 0.9 }));
        Assert.Equal(0.0, P(95, TournamentKind.AutumnDistrict));
    }
}
