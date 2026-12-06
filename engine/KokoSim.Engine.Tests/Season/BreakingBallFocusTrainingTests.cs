using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 変化球練習の「鍛える球種」（設計書03 §3.1・issue #2067・2026-12-05/06 オーナー決定）。
/// 未指定（既定）は従来どおり共有の <see cref="AbilityKind.PitchRank"/> を伸ばす（全球種に均等＝1ビット一致）。
/// 選ぶと、未指定で全球種に配っていた量（習得済みの変化球の数の倍）をその球種の鍛えた分（<see cref="LearnedPitch.FocusGain"/>）へ
/// まとめて入れる。表示の球種ランクは土台＋鍛えた分の平均（<see cref="DevelopingPlayer.PitchRankShown"/>）。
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

    private static void TrainBreakingBall(DevelopingPlayer p, int weeks = 12, int minutes = Ref)
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var alloc = new[] { new MenuAllocation(TrainingMenu.BreakingBall, minutes) };
        for (var i = 0; i < weeks; i++)
            DevelopmentModel.TrainWeekPlan(p, alloc, Ref, 0, 1.0, stages, c);
    }

    [Fact]
    public void NoFocus_GrowsSharedPitchRank_NotAnyPitch()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10), new LearnedPitch(PitchType.Curve, 0, -5));
        var baseLevel = p.Level(AbilityKind.PitchRank);

        TrainBreakingBall(p);

        Assert.True(p.Level(AbilityKind.PitchRank) > baseLevel, "未指定なのに共有PitchRankが伸びていない");
        Assert.Equal(10, p.LearnedPitches[0].SharpnessOffset);
        Assert.Equal(-5, p.LearnedPitches[1].SharpnessOffset);
        Assert.All(p.LearnedPitches, lp => Assert.Equal(0, lp.FocusGain));
        Assert.All(p.LearnedPitches, lp => Assert.Equal(0.0, lp.FocusExp));
        // 鍛えていなければ表示の球種ランクは共有の PitchRank と1ビット一致（今と同じ）。
        Assert.Equal(p.Level(AbilityKind.PitchRank), p.PitchRankShown);
        Assert.Equal(p.Level(AbilityKind.PitchRank), p.ShownLevel(AbilityKind.PitchRank));
    }

    [Fact]
    public void Focus_GrowsOnlyTheChosenPitch()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10), new LearnedPitch(PitchType.Curve, 0, -5));
        p.BreakingBallFocus = PitchType.Slider;
        var baseLevel = p.Level(AbilityKind.PitchRank);

        TrainBreakingBall(p);

        Assert.Equal(baseLevel, p.Level(AbilityKind.PitchRank)); // 共有PitchRank（土台）は動かない
        Assert.True(p.LearnedPitches[0].FocusGain > 0, "選んだスライダーが伸びていない");
        Assert.Equal(10, p.LearnedPitches[0].SharpnessOffset);   // 生成・磨くのオフセットとは別に持つ
        Assert.Equal(0, p.LearnedPitches[1].FocusGain);          // カーブは伸びない
        Assert.Equal(0.0, p.LearnedPitches[1].FocusExp);
    }

    [Fact]
    public void Focus_PutsAllPitchesWorthOfExpIntoTheChosenOne()
    {
        // 量は習得済みの変化球の数の倍（2026-12-06 オーナー決定）。段が上がらない短い練習でexpの量を直接比べる。
        var one = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0));
        var three = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0), new LearnedPitch(PitchType.Curve, 0, 0),
            new LearnedPitch(PitchType.Fork, 0, 0));
        var shared = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0), new LearnedPitch(PitchType.Curve, 0, 0),
            new LearnedPitch(PitchType.Fork, 0, 0));
        one.BreakingBallFocus = PitchType.Slider;
        three.BreakingBallFocus = PitchType.Slider;

        TrainBreakingBall(one, weeks: 1, minutes: 10);
        TrainBreakingBall(three, weeks: 1, minutes: 10);
        TrainBreakingBall(shared, weeks: 1, minutes: 10);

        Assert.Equal(0, one.LearnedPitches[0].FocusGain);
        Assert.Equal(0, three.LearnedPitches[0].FocusGain);
        Assert.True(one.LearnedPitches[0].FocusExp > 0.0);
        // 1球種なら未指定の共有 PitchRank と同じ量、3球種ならその3倍。
        Assert.Equal(shared.Exp(AbilityKind.PitchRank), one.LearnedPitches[0].FocusExp);
        Assert.Equal(3.0 * one.LearnedPitches[0].FocusExp, three.LearnedPitches[0].FocusExp, 9);
    }

    [Fact]
    public void Focus_WithOnePitch_UsesTheSameMultipliersAsSharedPitchRank()
    {
        // 1球種なら未指定と同じ量＝伸びしろ・能力ごとの伸びやすさ #2066・trainability・投手センス・必要exp曲線が同じなら
        // 伸びた段数とexpの端数が一致する。表示の球種ランクも未指定と同じ値になる。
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
        Assert.Equal(sharedGain, focused.LearnedPitches[0].FocusGain);
        Assert.Equal(shared.Exp(AbilityKind.PitchRank), focused.LearnedPitches[0].FocusExp);
        Assert.Equal(shared.PitchRankShown, focused.PitchRankShown);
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
        Assert.True(a.FocusGain > b.FocusGain || (a.FocusGain == b.FocusGain && a.FocusExp > b.FocusExp),
            "キレが伸びやすい選手（#2066）で鍛える球種の伸びが速くなっていない");
    }

    [Fact]
    public void Focus_OnUnlearnedPitch_FallsBackToSharedPitchRank()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10));
        p.BreakingBallFocus = PitchType.Fork; // 未習得の球種を指している
        var baseLevel = p.Level(AbilityKind.PitchRank);

        TrainBreakingBall(p);

        Assert.True(p.Level(AbilityKind.PitchRank) > baseLevel, "未習得の球種を指しているのに共有PitchRankが伸びていない");
        Assert.Equal(0, p.LearnedPitches[0].FocusGain);
    }

    [Fact]
    public void Focus_OnFastball_FallsBackToSharedPitchRank()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10));
        p.BreakingBallFocus = PitchType.Fastball; // ストレートは LearnedPitches に無い
        var baseLevel = p.Level(AbilityKind.PitchRank);

        TrainBreakingBall(p);

        Assert.True(p.Level(AbilityKind.PitchRank) > baseLevel);
        Assert.Equal(0, p.LearnedPitches[0].FocusGain);
    }

    [Fact]
    public void Focus_StopsAtSharedTalentCap()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 10));
        p.BreakingBallFocus = PitchType.Slider;
        p.SetCap(AbilityKind.PitchRank, 40);
        p.SetLevel(AbilityKind.PitchRank, 30); // 30 + offset(10) = 40 == cap、既に到達済み

        TrainBreakingBall(p, weeks: 24);

        Assert.Equal(0, p.LearnedPitches[0].FocusGain);
        Assert.Equal(0.0, p.LearnedPitches[0].FocusExp);
    }

    /// <summary>
    /// 表示の球種ランク＝土台＋鍛えた分の平均（習得済みの変化球の数で割り切り捨て）。土台を下回らず、才能上限を超えない。
    /// </summary>
    [Fact]
    public void PitchRankShown_IsBasePlusMeanFocusGain_FlooredAndCapped()
    {
        var p = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0) { FocusGain = 7 },
            new LearnedPitch(PitchType.Curve, 0, 0) { FocusGain = 0 },
            new LearnedPitch(PitchType.Fork, 0, 0) { FocusGain = 1 });
        Assert.Equal(30 + 8 / 3, p.PitchRankShown);   // 平均 2.67 → 2
        Assert.Equal(p.PitchRankShown, p.ShownLevel(AbilityKind.PitchRank));
        Assert.Equal(p.Level(AbilityKind.Control), p.ShownLevel(AbilityKind.Control));

        p.SetCap(AbilityKind.PitchRank, 31);
        Assert.Equal(31, p.PitchRankShown);           // 才能上限で止まる

        var none = PitcherWith();
        Assert.Equal(30, none.PitchRankShown);         // 変化球なし＝土台そのまま
    }

    /// <summary>
    /// 表示・評価の集約（能力表・投手総合・大会展望・注目度）と球種ごとのキレ（球種チャート・試合の物理）の関係。
    /// 未指定なら全球種のキレが共有Lvと同じだけ上がり、試合用の <see cref="PitcherAttributes.PitchRank"/> は共有Lvのまま（今と同じ）。
    /// 鍛える球種を選ぶと共有Lvは動かず、その球種のキレだけが上がり、集約は土台＋鍛えた分の平均になる。
    /// </summary>
    [Fact]
    public void Projection_NoFocusUnchanged_FocusRaisesChosenPitchAndShownRank()
    {
        static IReadOnlyList<int> Sharpness(DevelopingPlayer p)
            => RosterTeamBuilder.BuildRepertoire(p, p.Level(AbilityKind.PitchRank), p.Level(AbilityKind.Stuff))
                .Skip(1).Select(s => s.Sharpness).ToList();

        var none = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 5), new LearnedPitch(PitchType.Curve, 0, 0));
        var focus = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 5), new LearnedPitch(PitchType.Curve, 0, 0));
        focus.BreakingBallFocus = PitchType.Curve;
        var before = Sharpness(none);

        TrainBreakingBall(none);
        TrainBreakingBall(focus);

        var gain = none.Level(AbilityKind.PitchRank) - 30;
        Assert.True(gain > 0);
        Assert.Equal(before.Select(s => s + gain), Sharpness(none));
        var nonePlayer = RosterTeamBuilder.ToPlayer(none, FieldPosition.Pitcher);
        Assert.Equal(none.Level(AbilityKind.PitchRank), nonePlayer.Pitching!.PitchRank);

        Assert.Equal(30, focus.Level(AbilityKind.PitchRank));
        var curveGain = focus.LearnedPitches[1].FocusGain;
        Assert.True(curveGain > gain, "2球種ぶんを1球種へ入れたのに、未指定の1段ぶんより伸びていない");
        var after = Sharpness(focus);
        Assert.Equal(before[0], after[0]);               // スライダーは動かない
        Assert.Equal(before[1] + curveGain, after[1]);   // カーブは鍛えた分だけ上がる
        Assert.Equal(30 + curveGain / 2, focus.PitchRankShown);
        var focusPlayer = RosterTeamBuilder.ToPlayer(focus, FieldPosition.Pitcher);
        Assert.Equal(focus.PitchRankShown, focusPlayer.Pitching!.PitchRank);
        Assert.Equal(after, focusPlayer.Pitching.Repertoire!.Skip(1).Select(s => s.Sharpness).ToList());
    }

    [Fact]
    public void Composite_ReadsShownPitchRank()
    {
        var c = new TeamStrengthCoefficients();
        var plain = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0), new LearnedPitch(PitchType.Curve, 0, 0));
        var trained = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0) { FocusGain = 8 },
            new LearnedPitch(PitchType.Curve, 0, 0));
        var shownEquivalent = PitcherWith(new LearnedPitch(PitchType.Slider, 0, 0), new LearnedPitch(PitchType.Curve, 0, 0));
        shownEquivalent.SetLevel(AbilityKind.PitchRank, 34);

        Assert.True(TeamStrengthProfile.PitcherComposite(trained, c) > TeamStrengthProfile.PitcherComposite(plain, c));
        Assert.Equal(TeamStrengthProfile.PitcherComposite(shownEquivalent, c),
            TeamStrengthProfile.PitcherComposite(trained, c));
    }

    [Fact]
    public void Clone_KeepsFocusAndPitchGains()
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

        Assert.Equal(0, p.LearnedPitches[0].FocusGain);
        Assert.Equal(0.0, p.LearnedPitches[0].FocusExp);
        // 投げ込みの主効果（制球）は通常どおり（1週なので段が上がらずexpが溜まるだけのこともある）。
        Assert.True(p.Level(AbilityKind.Control) > 30 || p.Exp(AbilityKind.Control) > 0.0);
    }
}
