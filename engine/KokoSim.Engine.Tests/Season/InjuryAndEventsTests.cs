using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 怪我システム（設計書03 §3.5）・選手成長イベント（§5.5）・気づきイベント（§5.6）・
/// 監督成長イベント（設計書04 §1.1b）。文脈条件（理不尽回避）と効き方の向きを検証する。
/// </summary>
public sealed class InjuryAndEventsTests
{
    private static readonly InjuryCoefficients Inj = new();

    private static DevelopingPlayer Guy(double resistance = 50)
    {
        var p = new DevelopingPlayer { InjuryResistance = resistance };
        // 投手役は能力からの導出（#1792）。野手として明示する。
        PitcherRoleResolver.SeedAptitudeForRole(p, false);
        return p;
    }

    // ===== 怪我（§3.5） =====

    [Fact]
    public void Injury_Resistance_LowersOccurrence()
    {
        int Count(double resistance, ulong seed)
        {
            var rng = new Xoshiro256Random(seed);
            var n = 0;
            for (var i = 0; i < 30000; i++)
            {
                if (InjuryModel.WeeklyCheck(Guy(resistance), rng, Inj)) n++;
            }
            return n;
        }
        Assert.True(Count(90, 2) < Count(10, 2), "怪我耐性が効いていない");
    }

    [Fact]
    public void Injury_RecoversStepwise_ToHealthy()
    {
        var p = Guy();
        p.Injury = InjurySeverity.Severe;
        p.InjuryWeeksRemaining = Inj.SevereRecoveryWeeks;

        var weeks = 0;
        while (p.Injury != InjurySeverity.None && weeks < 52)
        {
            InjuryModel.WeeklyRecover(p, Inj);
            weeks++;
        }
        // 重度→中度→軽度→完治（8+4+2=14週）。
        Assert.Equal(InjurySeverity.None, p.Injury);
        Assert.Equal(Inj.SevereRecoveryWeeks + Inj.ModerateRecoveryWeeks + Inj.MinorRecoveryWeeks, weeks);
    }

    [Theory]
    [InlineData(InjurySeverity.Minor, 1)]
    [InlineData(InjurySeverity.Minor, 2)]
    [InlineData(InjurySeverity.Moderate, 1)]
    [InlineData(InjurySeverity.Moderate, 4)]
    [InlineData(InjurySeverity.Severe, 1)]
    [InlineData(InjurySeverity.Severe, 8)]
    [InlineData(InjurySeverity.Severe, 14)]
    [InlineData(InjurySeverity.Severe, 30)]
    public void Injury_PlayThrough_Worsen_AlwaysExtendsMoreThanNotWorsening(InjurySeverity sev, int remaining)
    {
        // 悪化したら必ず今より延びる（固定の週数で上書きして縮めない）。悪化しないときの延びより大きい。issue #3001
        var worsen = new InjuryCoefficients { PlayThroughWorsenProb = 1.0 };
        var p = Guy();
        p.Injury = sev;
        p.InjuryWeeksRemaining = remaining;
        Assert.True(InjuryModel.PlayThrough(p, new Xoshiro256Random(9), worsen));
        var worsenGain = p.InjuryWeeksRemaining - remaining;

        var calm = new InjuryCoefficients { PlayThroughWorsenProb = 0.0 };
        var q = Guy();
        q.Injury = sev;
        q.InjuryWeeksRemaining = remaining;
        Assert.False(InjuryModel.PlayThrough(q, new Xoshiro256Random(9), calm));
        var calmGain = q.InjuryWeeksRemaining - remaining;

        Assert.True(worsenGain > 0, "悪化で全治が延びていない: " + remaining + "→" + p.InjuryWeeksRemaining);
        Assert.True(worsenGain > calmGain, "悪化の延び(" + worsenGain + ")が悪化しない延び(" + calmGain + ")以下");
    }

    [Fact]
    public void Injury_PlayThrough_CanWorsen_AndExtend()
    {
        var rng = new Xoshiro256Random(5);
        var worsened = 0;
        for (var i = 0; i < 2000; i++)
        {
            var p = Guy();
            p.Injury = InjurySeverity.Minor;
            p.InjuryWeeksRemaining = 2;
            if (InjuryModel.PlayThrough(p, rng, Inj))
            {
                worsened++;
                Assert.Equal(InjurySeverity.Moderate, p.Injury); // 軽度→中度
                Assert.True(p.InjuryWeeksRemaining > Inj.ModerateRecoveryWeeks, "離脱が延びていない");
            }
        }
        // 悪化確率 30% 前後（基本的には損な選択）。
        Assert.InRange(worsened / 2000.0, 0.24, 0.36);
    }

    [Fact]
    public void Injury_Projection_LowersAbilities_AndCarriesSeverity()
    {
        var dp = Guy();
        // 能力は今の物差しで 60（issue #1080: 表示Lv＝−Δ）。怪我の係数は今の物差しで掛けてから表示へ下ろす。
        const int d = AbilityScale.Delta;
        dp.SetLevel(AbilityKind.Contact, 60 - d);
        dp.SetLevel(AbilityKind.Speed, 60 - d);
        dp.Injury = InjurySeverity.Severe;

        var player = RosterTeamBuilder.ToPlayer(dp, FieldPosition.CenterField);
        Assert.Equal(InjurySeverity.Severe, player.Injury); // 常に可視（采配判断用）
        Assert.Equal(42 - d, player.Contact); // 60 × 0.70
        Assert.Equal(42 - d, player.Speed);
    }

    [Fact]
    public void Injury_BlocksTraining()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var p = Guy();
        p.SetLevel(AbilityKind.Contact, 30);
        p.SetCap(AbilityKind.Contact, 99);
        p.Injury = InjurySeverity.Moderate;

        DevelopmentModel.TrainWeek(p, TrainingMenu.Batting, 0, 1.0, stages, c);
        Assert.Equal(30, p.Level(AbilityKind.Contact)); // 練習不可
    }

    // ===== 選手成長イベント（§5.5: 文脈必須＝理不尽回避） =====

    /// <summary>覚醒のみ確定発火（他イベントを混ぜず条件を分離検証する）。</summary>
    private static GrowthEventCoefficients Sure() => new()
    {
        AwakeningWeeklyProb = 1.0,
        BreakthroughWeeklyProb = 0,
        SlumpWeeklyProb = 0,
        PlateauWeeklyProb = 0,
        YipsWeeklyProb = 0,
    };

    [Fact]
    public void Awakening_RequiresGrowthAndCondition()
    {
        var rng = new Xoshiro256Random(1);
        // 兆しなし（伸びしろ低 or 不調）では発火しない。
        var dull = Guy();
        dull.BattingGrowth = 1.0;
        dull.ConditionValue = 0.5;
        Assert.Empty(GrowthEventModel.Week(new[] { dull }, rng, Sure()));

        var slumped = Guy();
        slumped.BattingGrowth = 1.4;
        slumped.ConditionValue = -0.5; // 不調
        Assert.DoesNotContain(GrowthEventModel.Week(new[] { slumped }, rng, Sure()),
            n => n.Type == GrowthEventType.Awakening);

        // 兆しあり（伸びしろ大＋好調）で発火し、能力が跳ねる。
        var star = Guy();
        star.BattingGrowth = 1.4;
        star.ConditionValue = 0.5;
        star.SetLevel(AbilityKind.Contact, 40);
        star.SetCap(AbilityKind.Contact, 99);
        star.SetLevel(AbilityKind.Power, 40);
        star.SetCap(AbilityKind.Power, 99);
        star.SetLevel(AbilityKind.Discipline, 40);
        star.SetCap(AbilityKind.Discipline, 99);
        var notices = GrowthEventModel.Week(new[] { star }, rng, Sure());
        Assert.Contains(notices, n => n.Type == GrowthEventType.Awakening);
    }

    [Fact]
    public void Slump_OnlyWhenOutOfForm_AndIsTemporary()
    {
        var rng = new Xoshiro256Random(2);
        var happy = Guy();
        happy.ConditionValue = 0.5;
        var c = new GrowthEventCoefficients { SlumpWeeklyProb = 1.0, AwakeningWeeklyProb = 0, BreakthroughWeeklyProb = 0, PlateauWeeklyProb = 0, YipsWeeklyProb = 0 };
        Assert.Empty(GrowthEventModel.Week(new[] { happy }, rng, c)); // 好調時は起きない（文脈）

        var low = Guy();
        low.ConditionValue = -0.5;
        var fired = GrowthEventModel.Week(new[] { low }, rng, c);
        Assert.Contains(fired, n => n.Type == GrowthEventType.Slump);
        Assert.True(low.SlumpWeeks > 0);

        // 投影で一時的な能力ダウン、期間経過で解ける。
        low.SetLevel(AbilityKind.Contact, 60);
        var during = RosterTeamBuilder.ToPlayer(low, FieldPosition.LeftField);
        Assert.True(during.Contact < 60);

        // 注入した係数が効く（new で既定を取らない・issue #1212）: 係数1.0＝スランプでも落ちない。
        var noDrop = RosterTeamBuilder.ToPlayer(low, FieldPosition.LeftField,
            growthCoeff: new GrowthEventCoefficients { SlumpPerformanceFactor = 1.0 });
        Assert.Equal(60, noDrop.Contact);
    }

    // ===== イベント→ConditionValueフィードバック（設計書02 §3.3「イベントで上下」, issue #46） =====

    [Fact]
    public void Awakening_BoostsConditionValue()
    {
        var rng = new Xoshiro256Random(21);
        var star = Guy();
        star.BattingGrowth = 1.4;
        star.ConditionValue = 0.5;
        foreach (var k in new[] { AbilityKind.Contact, AbilityKind.Power, AbilityKind.Discipline })
        {
            star.SetLevel(k, 40);
            star.SetCap(k, 99);
        }
        var before = star.ConditionValue;
        var notices = GrowthEventModel.Week(new[] { star }, rng, Sure());

        Assert.Contains(notices, n => n.Type == GrowthEventType.Awakening);
        Assert.True(star.ConditionValue > before, "覚醒発生で調子が上がっていない");
    }

    [Fact]
    public void Slump_LowersConditionValue()
    {
        var rng = new Xoshiro256Random(22);
        var c = new GrowthEventCoefficients { SlumpWeeklyProb = 1.0, AwakeningWeeklyProb = 0, BreakthroughWeeklyProb = 0, PlateauWeeklyProb = 0, YipsWeeklyProb = 0 };
        var low = Guy();
        low.ConditionValue = -0.5;
        var before = low.ConditionValue;

        var fired = GrowthEventModel.Week(new[] { low }, rng, c);

        Assert.Contains(fired, n => n.Type == GrowthEventType.Slump);
        Assert.True(low.ConditionValue < before, "スランプ発生で調子が下がっていない");
    }

    [Fact]
    public void EventConditionFeedback_ClampsToRange()
    {
        // 絶好調寄りから連発しても+1を超えない（既存の週次AR(1)クランプと同じ規約）。
        var rng = new Xoshiro256Random(23);
        var star = Guy();
        star.ConditionValue = 0.95;
        star.BattingGrowth = 1.4;
        foreach (var k in new[] { AbilityKind.Contact, AbilityKind.Power, AbilityKind.Discipline })
            star.SetCap(k, 99);
        GrowthEventModel.Week(new[] { star }, rng, Sure());
        Assert.InRange(star.ConditionValue, -1.0, 1.0);
    }

    [Fact]
    public void EventConditionFeedback_IsDeterministic()
    {
        var a = Guy();
        a.BattingGrowth = 1.4;
        a.ConditionValue = 0.5;
        var b = Guy();
        b.BattingGrowth = 1.4;
        b.ConditionValue = 0.5;
        foreach (var p in new[] { a, b })
            foreach (var k in new[] { AbilityKind.Contact, AbilityKind.Power, AbilityKind.Discipline })
            {
                p.SetLevel(k, 40);
                p.SetCap(k, 99);
            }

        GrowthEventModel.Week(new[] { a }, new Xoshiro256Random(24), Sure());
        GrowthEventModel.Week(new[] { b }, new Xoshiro256Random(24), Sure());

        Assert.Equal(a.ConditionValue, b.ConditionValue);
    }

    [Fact]
    public void Plateau_OnlyNearCap_AndPermanentlyLowersGrowth()
    {
        var rng = new Xoshiro256Random(3);
        var c = new GrowthEventCoefficients { PlateauWeeklyProb = 1.0, AwakeningWeeklyProb = 0, BreakthroughWeeklyProb = 0, SlumpWeeklyProb = 0, YipsWeeklyProb = 0 };

        // 上限まで余裕がある選手には起きない（「限界の顕在化」のみ）。
        var young = Guy();
        foreach (var k in AbilityKinds.All) { young.SetLevel(k, 30); young.SetCap(k, 70); }
        Assert.Empty(GrowthEventModel.Week(new[] { young }, rng, c));

        // 上限に迫った選手には起き、伸びしろが恒久的に下がる。
        var maxed = Guy();
        foreach (var k in AbilityKinds.All) { maxed.SetLevel(k, 68); maxed.SetCap(k, 70); }
        var before = maxed.BattingGrowth;
        var fired = GrowthEventModel.Week(new[] { maxed }, rng, c);
        Assert.Contains(fired, n => n.Type == GrowthEventType.Plateau);
        Assert.True(maxed.BattingGrowth < before);
        Assert.Equal(GrowthDomain.Batting, fired.First(n => n.Type == GrowthEventType.Plateau).Domain);
    }

    [Fact]
    public void Plateau_NoticeCarriesDomainThatWasLowered_Defense()
    {
        var c = new GrowthEventCoefficients { PlateauWeeklyProb = 1.0, AwakeningWeeklyProb = 0, BreakthroughWeeklyProb = 0, SlumpWeeklyProb = 0, YipsWeeklyProb = 0 };
        var p = Guy();
        foreach (var k in AbilityKinds.All) { p.SetLevel(k, 30); p.SetCap(k, 70); }
        foreach (var k in new[] { AbilityKind.Fielding, AbilityKind.Catching, AbilityKind.ThrowAccuracy }) { p.SetLevel(k, 69); p.SetCap(k, 70); }
        var before = p.DefenseGrowth;
        var fired = GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(3), c);
        var n = fired.Single(x => x.Type == GrowthEventType.Plateau);
        Assert.Equal(GrowthDomain.Defense, n.Domain);
        Assert.True(p.DefenseGrowth < before);
    }

    [Fact]
    public void Plateau_NoticeCarriesDomainThatWasLowered_Pitching()
    {
        var c = new GrowthEventCoefficients { PlateauWeeklyProb = 1.0, AwakeningWeeklyProb = 0, BreakthroughWeeklyProb = 0, SlumpWeeklyProb = 0, YipsWeeklyProb = 0 };
        var p = Guy();
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        foreach (var k in AbilityKinds.All) { p.SetLevel(k, 30); p.SetCap(k, 70); }
        foreach (var k in AbilityKinds.Pitching) { p.SetLevel(k, 69); p.SetCap(k, 70); }
        Assert.True(PitcherRoleResolver.LeansPitcher(p));
        var before = p.PitchingGrowth;
        var fired = GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(3), c);
        var n = fired.Single(x => x.Type == GrowthEventType.Plateau);
        Assert.Equal(GrowthDomain.Pitching, n.Domain);
        Assert.True(p.PitchingGrowth < before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Yips_OvercomeWeek_StillRecoversSlump(bool coaching)
    {
        // イップスを克服した週も、スランプの残り週は減る（自然回復1＋個別指導）。issue #3001
        var c = new GrowthEventCoefficients
        {
            YipsOvercomeWeeklyProb = 1.0, YipsWeeklyProb = 0, AwakeningWeeklyProb = 0, BreakthroughWeeklyProb = 0,
            SlumpWeeklyProb = 0, PlateauWeeklyProb = 0,
        };
        var p = Guy();
        p.SlumpWeeks = 10;
        p.HasYips = true;
        p.IndividualCoaching = coaching;
        var fired = GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(7), c);
        Assert.Contains(fired, n => n.Type == GrowthEventType.YipsOvercome);
        Assert.False(p.HasYips);
        var expected = 1 + (coaching ? c.SlumpCoachingRecoveryWeeks : 0);
        Assert.Equal(10 - expected, p.SlumpWeeks);
        if (coaching) Assert.True(c.SlumpCoachingRecoveryWeeks > 0);
    }

    [Fact]
    public void Yips_RequiresContext_AndCanBeOvercome()
    {
        var rng = new Xoshiro256Random(4);
        var c = new GrowthEventCoefficients { YipsWeeklyProb = 1.0, AwakeningWeeklyProb = 0, BreakthroughWeeklyProb = 0, SlumpWeeklyProb = 0, PlateauWeeklyProb = 0, YipsOvercomeWeeklyProb = 1.0 };

        // 好調（スランプでない）では起きない。
        var fine = Guy();
        Assert.Empty(GrowthEventModel.Week(new[] { fine }, rng, c));

        // スランプ中に発症 → 送球精度が落ちる。
        var tired = Guy();
        tired.SlumpWeeks = 3;
        tired.SetLevel(AbilityKind.ThrowAccuracy, 60);
        tired.SetCap(AbilityKind.ThrowAccuracy, 80);
        var fired = GrowthEventModel.Week(new[] { tired }, rng, c);
        Assert.Contains(fired, n => n.Type == GrowthEventType.Yips);
        Assert.True(tired.HasYips);
        Assert.Equal(55, tired.Level(AbilityKind.ThrowAccuracy));

        // 克服の道が残る（次週に判定→取り返す）。
        var overcome = GrowthEventModel.Week(new[] { tired }, rng, c);
        Assert.Contains(overcome, n => n.Type == GrowthEventType.YipsOvercome);
        Assert.False(tired.HasYips);
        Assert.Equal(60, tired.Level(AbilityKind.ThrowAccuracy));
    }

    [Fact]
    public void Yips_Overcome_NoticeCarriesActualRaisedAmount_WhenCapStopsIt()
    {
        // 才能上限の手前で克服すると、通知には下げた量でなく実際に上がった量が載る（issue #3012）
        var c = new GrowthEventCoefficients { YipsOvercomeWeeklyProb = 1.0, YipsWeeklyProb = 0, AwakeningWeeklyProb = 0, BreakthroughWeeklyProb = 0, SlumpWeeklyProb = 0, PlateauWeeklyProb = 0 };
        var p = Guy();
        p.HasYips = true;
        p.YipsAbility = AbilityKind.ThrowAccuracy;
        p.YipsDrop = 5;
        p.SetCap(AbilityKind.ThrowAccuracy, 40);
        p.SetLevel(AbilityKind.ThrowAccuracy, 38);
        var n = GrowthEventModel.Week(new[] { p }, new Xoshiro256Random(1), c).Single(x => x.Type == GrowthEventType.YipsOvercome);
        Assert.Equal(40, p.Level(AbilityKind.ThrowAccuracy));
        var g = Assert.Single(n.Gains);
        Assert.Equal(AbilityKind.ThrowAccuracy, g.Ability);
        Assert.Equal(2, g.Amount);

        // すでに上限なら 0＝Gains は空
        var q = Guy();
        q.HasYips = true;
        q.YipsAbility = AbilityKind.ThrowAccuracy;
        q.YipsDrop = 5;
        q.SetCap(AbilityKind.ThrowAccuracy, 40);
        q.SetLevel(AbilityKind.ThrowAccuracy, 40);
        var n2 = GrowthEventModel.Week(new[] { q }, new Xoshiro256Random(1), c).Single(x => x.Type == GrowthEventType.YipsOvercome);
        Assert.Empty(n2.Gains);
    }

    // ===== 気づきイベント（§5.6: 育成眼→頻度・精度） =====

    [Fact]
    public void Insight_HigherTalentEye_MoreFrequent_AndMoreAccurate()
    {
        var c = new InsightCoefficients();
        var roster = ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(9)).ToList();

        (int Count, double Accuracy) Collect(double eye, ulong seed)
        {
            var rng = new Xoshiro256Random(seed);
            var all = Enumerable.Range(0, 3000)
                .SelectMany(_ => InsightModel.Week(roster, eye, rng, c)).ToList();
            var acc = all.Count > 0 ? all.Count(n => n.IsAccurate) / (double)all.Count : 0;
            return (all.Count, acc);
        }

        var rookie = Collect(10, 7);
        var master = Collect(95, 7);
        Assert.True(master.Count > rookie.Count, $"育成眼で頻度が上がらない: {rookie.Count} vs {master.Count}");
        Assert.True(master.Accuracy > rookie.Accuracy, $"育成眼で精度が上がらない: {rookie.Accuracy:P0} vs {master.Accuracy:P0}");
        // 完全な答え合わせにはならない（外れが残る）。
        Assert.True(master.Accuracy < 1.0);
    }

    /// <summary>
    /// 成長タイプの気づきが実際に返ってくること（issue #614）。<see cref="InsightTopic.GrowthType"/> は
    /// 列挙子だけあって<b>一度も返されていなかった</b>（＝「大器晩成かもしれない」は実在しない気づきだった）。
    /// 列挙子の存在はテストにならないので、話題として出ることを測る。
    /// 分野別化（issue #866）: 示唆は pitching/batting/defense のいずれかの分野を名指しする
    /// （<see cref="InsightNotice.GrowthField"/>）ので、正解判定はその分野の成長タイプ
    /// （<see cref="DevelopingPlayer.GrowthTypeForField"/>）と比べる。
    /// </summary>
    [Fact]
    public void Insight_YieldsGrowthTypeTopic()
    {
        var c = new InsightCoefficients();
        var roster = ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(9)).ToList();
        var rng = new Xoshiro256Random(2026);

        var all = Enumerable.Range(0, 3000)
            .SelectMany(_ => InsightModel.Week(roster, talentEye: 60, rng, c)).ToList();

        var growthType = all.Where(n => n.Topic == InsightTopic.GrowthType).ToList();
        Assert.NotEmpty(growthType);
        // 示唆されたタイプは Domain に入る（表示名。空だと UI が「型かもしれない」になる）。
        Assert.All(growthType, n => Assert.False(string.IsNullOrEmpty(n.Domain)));
        // 分野は必ず3つのどれかを名指しする（基本タイプ全体への言及は無い）。
        Assert.All(growthType, n => Assert.Contains(n.GrowthField, new[] { "pitching", "batting", "defense" }));
        // 読み違えのときは本当のタイプと違うものが出る（当てにいく気づきにしない）。
        var wrong = growthType.Where(n => !n.IsAccurate).ToList();
        Assert.NotEmpty(wrong);
        Assert.All(wrong, n =>
            Assert.NotEqual(GrowthTypeNames.DisplayName(n.Player.GrowthTypeForField(n.GrowthField)), n.Domain));
        // 当たりのときは本当のタイプが出る。
        Assert.All(growthType.Where(n => n.IsAccurate), n =>
            Assert.Equal(GrowthTypeNames.DisplayName(n.Player.GrowthTypeForField(n.GrowthField)), n.Domain));
    }

    // ===== 監督成長イベント（設計書04 §1.1b） =====

    [Fact]
    public void ManagerGrowth_Koshien_BoostsTactics_BigLossNeedsContext()
    {
        var c = new ManagerGrowthCoefficients { FamousRivalProb = 0, ProObVisitBaseProb = 0, ProObVisitFameSlope = 0, MentorProb = 0, BigLossProb = 1.0 };

        // 甲子園経験: 采配が大きく伸びる（確定発火）。
        var m1 = new Manager { TacticalSense = 30 };
        var fired1 = ManagerGrowthEvents.Yearly(m1, reachedKoshien: true, wins: 3, new Xoshiro256Random(1), c);
        Assert.Contains(fired1, n => n.Type == ManagerGrowthEventType.KoshienExperience);
        Assert.Equal(35, m1.TacticalSense, 6);

        // 大敗の学び: 未勝利の年のみ（文脈）。勝った年には起きない。
        var m2 = new Manager();
        var winYear = ManagerGrowthEvents.Yearly(m2, reachedKoshien: false, wins: 2, new Xoshiro256Random(2), c);
        Assert.DoesNotContain(winYear, n => n.Type == ManagerGrowthEventType.LessonFromBigLoss);
        var lossYear = ManagerGrowthEvents.Yearly(m2, reachedKoshien: false, wins: 0, new Xoshiro256Random(2), c);
        Assert.Contains(lossYear, n => n.Type == ManagerGrowthEventType.LessonFromBigLoss);
    }

    // ===== 教え子（プロ入りした自分の教え子）の訪問は名鑑が空なら起こさない（issue #1615） =====

    private static ManagerGrowthCoefficients ProVisitOnly() => new()
    {
        FamousRivalProb = 0, MentorProb = 0, BigLossProb = 0,
        ProObVisitBaseProb = 1.0, ProObVisitFameSlope = 0,
    };

    [Fact]
    public void ManagerGrowth_ProVisit_NeedsAProProtege()
    {
        var c = ProVisitOnly();

        var none = new Manager { TalentEye = 30, TacticalSense = 30 };
        var firedNone = ManagerGrowthEvents.Yearly(none, false, 1, new Xoshiro256Random(5), c, hasProProtege: false);
        Assert.DoesNotContain(firedNone, n => n.Type == ManagerGrowthEventType.ProObVisit);
        Assert.Equal(30, none.TalentEye, 6);          // 効果も入らない
        Assert.Equal(30, none.TacticalSense, 6);

        var some = new Manager { TalentEye = 30, TacticalSense = 30 };
        var firedSome = ManagerGrowthEvents.Yearly(some, false, 1, new Xoshiro256Random(5), c, hasProProtege: true);
        Assert.Contains(firedSome, n => n.Type == ManagerGrowthEventType.ProObVisit);
        Assert.Equal(30 + c.ProObVisitBoost, some.TalentEye, 6);

        // 既定（名鑑を持たないキャリアシム）は従来どおり起こりうる＝帯不変。
        var legacy = new Manager { TalentEye = 30, TacticalSense = 30 };
        Assert.Contains(ManagerGrowthEvents.Yearly(legacy, false, 1, new Xoshiro256Random(5), c),
            n => n.Type == ManagerGrowthEventType.ProObVisit);
    }

    [Fact]
    public void ManagerGrowth_ProVisitSuppressed_DoesNotShiftTheOtherGrowthDraws()
    {
        // 教え子の訪問を止めても乱数は引いて捨てる＝同じ年の他の節目（名将・講習会・名伯楽）の抽選結果は動かない。
        var c = new ManagerGrowthCoefficients
        {
            FamousRivalProb = 0.5, MentorProb = 0.5, BigLossProb = 0.5,
            ProObVisitBaseProb = 0.5, ProObVisitFameSlope = 0,
        };

        for (ulong seed = 1; seed <= 40; seed++)
        {
            var withProtege = ManagerGrowthEvents.Yearly(
                new Manager { Funds = 100 }, false, 0, new Xoshiro256Random(seed), c, hasProProtege: true);
            var without = ManagerGrowthEvents.Yearly(
                new Manager { Funds = 100 }, false, 0, new Xoshiro256Random(seed), c, hasProProtege: false);

            Assert.Equal(
                withProtege.Where(n => n.Type != ManagerGrowthEventType.ProObVisit).Select(n => n.Type),
                without.Select(n => n.Type));
        }
    }

    [Fact]
    public void ManagerSeasonUpdate_PassesProProtegeThrough()
    {
        var c = ProVisitOnly();
        var none = ManagerSeasonUpdate.Apply(new Manager(), false, false, 2, new Xoshiro256Random(9),
            growthCoeff: c, hasProProtege: false);
        Assert.DoesNotContain(none, n => n.Type == ManagerGrowthEventType.ProObVisit);

        var some = ManagerSeasonUpdate.Apply(new Manager(), false, false, 2, new Xoshiro256Random(9),
            growthCoeff: c, hasProProtege: true);
        Assert.Contains(some, n => n.Type == ManagerGrowthEventType.ProObVisit);
    }

    [Fact]
    public void DraftHistory_PickVisitor_IsDeterministicAndNullWhenEmpty()
    {
        var history = new KokoSim.Engine.Career.Draft.DraftHistory();
        Assert.Null(history.PickVisitor(new Xoshiro256Random(1)));

        foreach (var (id, name) in new[] { (1, "甲"), (2, "乙"), (3, "丙") })
            history.Add(new KokoSim.Engine.Career.Draft.DraftRecord(
                2027, 2, id, name, 1, 1, KokoSim.Engine.Career.Draft.DraftRankBand.LowerRound, 80));

        for (ulong seed = 1; seed <= 20; seed++)
        {
            var a = history.PickVisitor(new Xoshiro256Random(seed));
            var b = history.PickVisitor(new Xoshiro256Random(seed));
            Assert.NotNull(a);
            Assert.Equal(a, b);
        }
    }

    // ===== Season 統合: 怪我の発生率を上げて10年回してもロスターが破綻しない（発生・回復そのものは上の個別テストが見る） =====

    [Fact]
    public void Season_TenYears_WithRaisedInjuryRate_RosterStaysInNormalBand()
    {
        var ctx = new SeasonContext
        {
            // 発生を観測しやすくする（既定は年間数件レベル）。
            Injury = new InjuryCoefficients { WeeklyBaseProb = 0.02 },
        };
        var summary = SeasonEngine.Run(10, ctx, new Xoshiro256Random(42));
        Assert.Equal(10, summary.Years.Count);
        // ロスターが定常帯に収まる（怪我・イベントで壊れていない）。
        Assert.InRange(summary.Years[^1].RosterCount, 22, 38);
    }
}
