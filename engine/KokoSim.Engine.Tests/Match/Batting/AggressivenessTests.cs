using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 積極性（打者の隠し能力・issue #2046・2026-12-07 オーナー決定）。ゾーン内・2ストライク前だけ効く: A＝0〜1ストライクのゾーン内の
/// スイング確率に足す・B＝初球の様子見を弱める。ボール球を振る率（選球眼）と2ストライク後には効かない。生まれつき大きめ（σ20）で、
/// 打席に立った実戦経験（公式戦・練習試合・シート打撃）で少しだけ伸びる。
/// </summary>
public sealed class AggressivenessTests
{
    private static readonly BattingCoefficients C = new();

    private static BatterAttributes Batter(int aggressiveness)
        => BatterAttributes.LeagueAverage with
        {
            Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.Aggressiveness.Id, aggressiveness),
        };

    private static double P(int aggressiveness, bool inZone, int strikes, int balls)
    {
        var b = Batter(aggressiveness);
        return BatterDecision.SwingProbability(inZone, inZone ? 0.0 : 0.05, 0.3, b, C, strikes: strikes, balls: balls,
            aggressivenessLv: Aggressiveness.EffectLv(b, C.AbilityEffect));
    }

    [Fact]
    public void Average_ChangesNothing()
    {
        Assert.Equal(0.0, Aggressiveness.EffectLv(Batter(AbilityScale.AverageDisplay), C.AbilityEffect));
        Assert.Equal(0.0, Aggressiveness.EffectLv(BatterAttributes.LeagueAverage, C.AbilityEffect));   // 持っていない打者
        Assert.Equal(0.0, Aggressiveness.ZoneSwingShift(0.0, C));
        Assert.Equal(C.FirstPitchSwingFactor, Aggressiveness.FirstPitchFactor(0.0, C));
        var b = BatterAttributes.LeagueAverage;
        foreach (var (z, s, bl) in new[] { (true, 0, 0), (true, 1, 1), (true, 2, 1), (false, 0, 0) })
            Assert.Equal(BatterDecision.SwingProbability(z, z ? 0.0 : 0.05, 0.3, b, C, strikes: s, balls: bl),
                BatterDecision.SwingProbability(z, z ? 0.0 : 0.05, 0.3, b, C, strikes: s, balls: bl, aggressivenessLv: 0.0));
    }

    [Fact]
    public void Aggressive_SwingsMoreAtStrikes_BeforeTwoStrikes()
    {
        Assert.True(P(80, true, 0, 0) > P(50, true, 0, 0));   // 初球（A＋B）
        Assert.True(P(80, true, 1, 0) > P(50, true, 1, 0));   // 0〜1ストライク（A）
        Assert.True(P(20, true, 0, 0) < P(50, true, 0, 0));
        // 初球は A に加えて B も効く＝初球のほうが差が大きい。
        Assert.True(P(80, true, 0, 0) - P(20, true, 0, 0) > P(80, true, 1, 0) - P(20, true, 1, 0));
    }

    [Fact]
    public void BallsAndTwoStrikes_AreUntouched()
    {
        foreach (var lv in new[] { 20, 80 })
        {
            Assert.Equal(P(50, false, 0, 0), P(lv, false, 0, 0));   // ボール球は選球眼の担当
            Assert.Equal(P(50, false, 1, 1), P(lv, false, 1, 1));
            Assert.Equal(P(50, true, 2, 0), P(lv, true, 2, 0));     // 追い込まれたら誰でも当てに行く
            Assert.Equal(P(50, true, 2, 3), P(lv, true, 2, 3));
        }
    }

    [Fact]
    public void FirstPitchFactor_StaysWithinZeroAndOne()
    {
        Assert.InRange(Aggressiveness.FirstPitchFactor(1000, C), 0.0, 1.0);
        Assert.InRange(Aggressiveness.FirstPitchFactor(-1000, C), 0.0, 1.0);
    }

    [Fact]
    public void FirstPitchSwinger_IsGone()
        => Assert.DoesNotContain("FirstPitchSwinger", System.Enum.GetNames(typeof(Skill)));

    [Fact]
    public void Generation_GivesEveryPlayerAnAggressiveness_WithinTheClip()
    {
        var roster = ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(2046)).ToList();
        var clip = new RosterCoefficients().BatterAggressivenessClipLv;
        var values = roster.Select(p =>
        {
            Assert.True(p.Hidden.Has(HiddenTraitCatalog.Aggressiveness.Id));
            return p.Hidden.Get(HiddenTraitCatalog.Aggressiveness);
        }).ToList();
        Assert.All(values, v => Assert.InRange(v, AbilityScale.AverageDisplay - clip, AbilityScale.AverageDisplay + clip));
        Assert.Contains(values, v => v != AbilityScale.AverageDisplay);
    }

    // ── 育ち方（打席に立った実戦経験） ──

    private static DevelopingPlayer Fielder(int aggressiveness)
    {
        var p = new DevelopingPlayer { Name = "野手" };
        foreach (var k in AbilityKinds.All)
        {
            p.SetLevel(k, 50);
            p.SetCap(k, 99);
        }
        p.Hidden = p.Hidden.With(HiddenTraitCatalog.Aggressiveness.Id, aggressiveness);
        return p;
    }

    [Fact]
    public void BattingExperience_GrowsAggressiveness_Slowly()
    {
        var c = new TrainingCoefficients();
        var p = Fielder(50);
        for (var i = 0; i < 120; i++) MatchGrowthModel.ApplyBattingExperience(p, 1.0, 1.0, c);   // 3年のレギュラーほど
        var grown = p.Hidden.Get(HiddenTraitCatalog.Aggressiveness) - 50;
        Assert.InRange(grown, 2, 10);
    }

    [Fact]
    public void ScrimmageBatting_GrowsAggressiveness_ButLessThanGames()
    {
        var c = new TrainingCoefficients();
        var game = Fielder(50);
        var sheet = Fielder(50);
        for (var i = 0; i < 60; i++)
        {
            MatchGrowthModel.ApplyBattingExperience(game, 1.0, 1.0, c);
            MatchGrowthModel.ApplyBattingExperience(sheet, MatchGrowthModel.ScrimmageBattingAppearances(300, 300, c), 1.0, c);
        }
        Assert.True(sheet.HiddenExp.Count > 0 || sheet.Hidden.Get(HiddenTraitCatalog.Aggressiveness) > 50, "シート打撃で exp が入っていない");
        Assert.True(game.Hidden.Get(HiddenTraitCatalog.Aggressiveness) > sheet.Hidden.Get(HiddenTraitCatalog.Aggressiveness),
            "シート打撃が試合と同じだけ伸びている（出場の換算が効いていない）");
    }

    [Fact]
    public void ScrimmageBatting_ExperienceRatio_IsThePracticeWeight()
    {
        // 能力が上がらない回数（3回）だけ入れ、貯まった経験値の比が出場の換算（0.3）になること。
        var c = new TrainingCoefficients();
        var game = Fielder(50);
        var sheet = Fielder(50);
        var weight = MatchGrowthModel.ScrimmageBattingAppearances(300, 300, c);
        Assert.Equal(c.ScrimmageBattingPracticeWeight, weight, 6);
        for (var i = 0; i < 3; i++)
        {
            MatchGrowthModel.ApplyBattingExperience(game, 1.0, 1.0, c);
            MatchGrowthModel.ApplyBattingExperience(sheet, weight, 1.0, c);
        }
        var id = HiddenTraitCatalog.Aggressiveness;
        Assert.Equal(50, game.Hidden.Get(id));
        Assert.Equal(50, sheet.Hidden.Get(id));
        Assert.True(game.HiddenExp.TryGet(id.Id, out var g) && g > 0);
        Assert.True(sheet.HiddenExp.TryGet(id.Id, out var s));
        Assert.Equal(c.ScrimmageBattingPracticeWeight, s / g, 6);
    }

    [Fact]
    public void BattingExperience_StopsAtTheMax()
    {
        var c = new TrainingCoefficients();
        var p = Fielder((int)c.HiddenAggressivenessMaxLv - 1);
        for (var i = 0; i < 5000; i++) MatchGrowthModel.ApplyBattingExperience(p, 1.0, 1.0, c);
        Assert.Equal(c.HiddenAggressivenessMaxLv, p.Hidden.Get(HiddenTraitCatalog.Aggressiveness));
    }

    [Fact]
    public void ExtremeHigh_IsTheExperienceMax()
    {
        var a = AbilityCatalog.Get(HiddenTraitCatalog.Aggressiveness.Id);
        Assert.Equal(AbilityScale.Phys(new TrainingCoefficients().HiddenAggressivenessMaxLv), a.ExtremeHigh);
    }
}
