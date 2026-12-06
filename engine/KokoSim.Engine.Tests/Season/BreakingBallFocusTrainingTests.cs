using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 変化球練習の「鍛える球種」（設計書03 §3.1・issue #2067・2026-12-05 オーナー決定）。
/// 未指定（既定）は従来どおり共有の <see cref="AbilityKind.PitchRank"/> を伸ばす（全球種に均等＝1ビット一致）。
/// 選択時はその球種のオフセット（<see cref="DevelopingPlayer.LearnedPitches"/> の SharpnessOffset）だけが伸びる。
/// </summary>
public sealed class BreakingBallFocusTrainingTests
{
    private const int Ref = 300;

    private static DevelopingPlayer PitcherWith(params LearnedPitch[] pitches)
    {
        var p = new DevelopingPlayer { Name = "投手" };
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        foreach (var k in AbilityKinds.All)
        {
            p.SetLevel(k, 30);
            p.SetCap(k, 99);
        }
        p.LearnedPitches.AddRange(pitches);
        return p;
    }

    private static void TrainBreakingBall(DevelopingPlayer p, int weeks = 12)
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var alloc = new[] { new MenuAllocation(TrainingMenu.BreakingBall, Ref) };
        for (var i = 0; i < weeks; i++)
            DevelopmentModel.TrainWeekPlan(p, alloc, Ref, 0, 1.0, stages, c);
    }

    [Fact]
    public void NoFocus_GrowsSharedPitchRank_NotAnyOffset()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10), new LearnedPitch(PitchType.Curve, 0, -5));
        var baseLevel = p.Level(AbilityKind.PitchRank);

        TrainBreakingBall(p);

        Assert.True(p.Level(AbilityKind.PitchRank) > baseLevel, "未指定なのに共有PitchRankが伸びていない");
        Assert.Equal(10, p.LearnedPitches[0].SharpnessOffset);
        Assert.Equal(-5, p.LearnedPitches[1].SharpnessOffset);
        Assert.Equal(0.0, p.LearnedPitches[0].SharpnessExp);
    }

    [Fact]
    public void NoFocus_MatchesLegacyExactly()
    {
        // BreakingBallFocus を一度も触らないプレイヤーは、この issue 以前と1ビット一致する
        // （不変条件#2・既存の ApplyExp(PitchRank) 経路がそのまま使われる）。
        var legacy = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10));
        var withFeatureUnused = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10));
        Assert.Null(withFeatureUnused.BreakingBallFocus);

        TrainBreakingBall(legacy);
        TrainBreakingBall(withFeatureUnused);

        Assert.Equal(legacy.Level(AbilityKind.PitchRank), withFeatureUnused.Level(AbilityKind.PitchRank));
        Assert.Equal(legacy.Exp(AbilityKind.PitchRank), withFeatureUnused.Exp(AbilityKind.PitchRank), 9);
    }

    [Fact]
    public void Focus_GrowsOnlyTheChosenPitch()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10), new LearnedPitch(PitchType.Curve, 0, -5));
        p.BreakingBallFocus = PitchType.Slider;
        var baseLevel = p.Level(AbilityKind.PitchRank);
        var curveOffset = p.LearnedPitches[1].SharpnessOffset;

        TrainBreakingBall(p);

        Assert.Equal(baseLevel, p.Level(AbilityKind.PitchRank)); // 共有PitchRankは動かない
        Assert.True(p.LearnedPitches[0].SharpnessOffset > 10, "選んだスライダーのオフセットが伸びていない");
        Assert.Equal(curveOffset, p.LearnedPitches[1].SharpnessOffset); // カーブは伸びない
    }

    [Fact]
    public void Focus_OnUnlearnedPitch_FallsBackToSharedPitchRank()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10));
        p.BreakingBallFocus = PitchType.Fork; // 未習得の球種を指している
        var baseLevel = p.Level(AbilityKind.PitchRank);

        TrainBreakingBall(p);

        Assert.True(p.Level(AbilityKind.PitchRank) > baseLevel, "未習得の球種を指しているのに共有PitchRankが伸びていない");
        Assert.Equal(10, p.LearnedPitches[0].SharpnessOffset);
    }

    [Fact]
    public void Focus_OnFastball_FallsBackToSharedPitchRank()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10));
        p.BreakingBallFocus = PitchType.Fastball; // ストレートは LearnedPitches に無い
        var baseLevel = p.Level(AbilityKind.PitchRank);

        TrainBreakingBall(p);

        Assert.True(p.Level(AbilityKind.PitchRank) > baseLevel);
    }

    [Fact]
    public void Focus_StopsAtSharedTalentCap()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10));
        p.BreakingBallFocus = PitchType.Slider;
        p.SetCap(AbilityKind.PitchRank, 40);
        p.SetLevel(AbilityKind.PitchRank, 30); // 30 + offset(10) = 40 == cap、既に到達済み

        TrainBreakingBall(p, weeks: 24);

        Assert.Equal(10, p.LearnedPitches[0].SharpnessOffset);
        Assert.Equal(0.0, p.LearnedPitches[0].SharpnessExp);
    }

    [Fact]
    public void Focus_UsesTheSameMultipliersAsSharedPitchRank()
    {
        // 鍛える球種の伸びは、未指定のとき共有 PitchRank が伸びる量と同じ式（伸びしろ・能力ごとの伸びやすさ #2066・
        // trainability・投手センス・必要exp曲線）。分配先が違うだけ＝同じ出発点なら伸びた段数とexpの端数が一致する。
        static DevelopingPlayer Make()
        {
            var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0));
            p.SetAbilityGrowthAptitude(AbilityKind.PitchRank, 1.12);
            p.PitcherSense = 70;
            p.PitchingGrowth = 1.3;
            return p;
        }
        var shared = Make();
        var focused = Make();
        focused.BreakingBallFocus = PitchType.Slider;

        TrainBreakingBall(shared, weeks: 20);
        TrainBreakingBall(focused, weeks: 20);

        var sharedGain = shared.Level(AbilityKind.PitchRank) - 30;
        Assert.True(sharedGain > 0);
        Assert.Equal(sharedGain, focused.LearnedPitches[0].SharpnessOffset);
        Assert.Equal(shared.Exp(AbilityKind.PitchRank), focused.LearnedPitches[0].SharpnessExp);
    }

    [Fact]
    public void Focus_AptitudeForPitchRank_SpeedsUpTheFocusedPitch()
    {
        var plain = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0));
        var apt = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0));
        apt.SetAbilityGrowthAptitude(AbilityKind.PitchRank, 1.15);
        plain.BreakingBallFocus = PitchType.Slider;
        apt.BreakingBallFocus = PitchType.Slider;

        TrainBreakingBall(plain, weeks: 30);
        TrainBreakingBall(apt, weeks: 30);

        var a = apt.LearnedPitches[0];
        var b = plain.LearnedPitches[0];
        Assert.True(a.SharpnessOffset > b.SharpnessOffset
                    || (a.SharpnessOffset == b.SharpnessOffset && a.SharpnessExp > b.SharpnessExp),
            "キレが伸びやすい選手（#2066）で鍛える球種の伸びが速くなっていない");
    }

    /// <summary>
    /// 表示・AI・帯が読む「球種ランク」は共有の <see cref="AbilityKind.PitchRank"/>（能力表・投手総合・AIの評価・注目度）。
    /// 球種ごとのキレは共有Lv＋オフセット（<see cref="RosterTeamBuilder.BuildRepertoire"/>・球種チャートと試合の物理）。
    /// 未指定なら全球種のキレが共有Lvと同じだけ上がり（＝今と同じ）、鍛える球種を選ぶと共有Lvは動かずその球種だけが上がる。
    /// </summary>
    [Fact]
    public void Repertoire_NoFocusRaisesEveryPitchEqually_FocusRaisesOnlyTheChosen()
    {
        static IReadOnlyList<int> Sharpness(DevelopingPlayer p)
            => RosterTeamBuilder.BuildRepertoire(p, p.Level(AbilityKind.PitchRank), p.Level(AbilityKind.Stuff))
                .Skip(1).Select(s => s.Sharpness).ToList();

        // 必要expはその球種のいまのランクで引く（弱い球種ほど速く上がる）ので、比べる球種はオフセット0にそろえる。
        var none = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 5), new LearnedPitch(PitchType.Curve, 0, 0));
        var focus = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 5), new LearnedPitch(PitchType.Curve, 0, 0));
        focus.BreakingBallFocus = PitchType.Curve;
        var before = Sharpness(none);

        TrainBreakingBall(none);
        TrainBreakingBall(focus);

        var gain = none.Level(AbilityKind.PitchRank) - 30;
        Assert.True(gain > 0);
        Assert.Equal(before.Select(s => s + gain), Sharpness(none));

        Assert.Equal(30, focus.Level(AbilityKind.PitchRank));
        var after = Sharpness(focus);
        Assert.Equal(before[0], after[0]);              // スライダーは動かない
        Assert.Equal(before[1] + gain, after[1]);       // カーブは未指定の共有Lvと同じだけ上がる
    }

    [Fact]
    public void Clone_KeepsFocusAndPitchExp()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0));
        p.BreakingBallFocus = PitchType.Slider;
        TrainBreakingBall(p, weeks: 3);
        var clone = p.Clone();
        Assert.Equal(PitchType.Slider, clone.BreakingBallFocus);
        Assert.Equal(p.LearnedPitches[0], clone.LearnedPitches[0]);
    }

    [Fact]
    public void OtherMenus_IgnoreBreakingBallFocus()
    {
        // 鍛える球種は BreakingBall メニューにしか効かない（他メニューの主効果処理に紛れ込まない）。
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10));
        p.BreakingBallFocus = PitchType.Slider;
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        DevelopmentModel.TrainWeekPlan(p, new[] { new MenuAllocation(TrainingMenu.Pitching, Ref) },
            Ref, 0, 1.0, stages, c);

        Assert.Equal(10, p.LearnedPitches[0].SharpnessOffset); // スライダーは動かない
        Assert.Equal(0.0, p.LearnedPitches[0].SharpnessExp);
        // 投げ込みの主効果（制球）は通常どおり（1週なので段が上がらずexpが溜まるだけのこともある）。
        Assert.True(p.Level(AbilityKind.Control) > 30 || p.Exp(AbilityKind.Control) > 0.0);
    }
}
