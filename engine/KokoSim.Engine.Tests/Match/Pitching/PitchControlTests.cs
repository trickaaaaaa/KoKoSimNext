using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 球種ごとの制球（投手の隠し能力・issue #2058・2026-12-07 オーナー決定）。変化球8種が平均0の差分[表示Lv]を持ち
/// （ストレートは基準0）、その球種の球だけ σ を出す前の制球に足す（A-1）。変化球練習で鍛える球種に選ぶと副効果で伸びる。
/// </summary>
public sealed class PitchControlTests
{
    [Fact]
    public void TenBreakingBalls_HaveARow_FastballDoesNot()
    {
        Assert.Equal(10, HiddenTraitCatalog.PitchControls.Count);   // #3256 でスローカーブ・スイーパーを足して8→10
        Assert.Null(HiddenTraitCatalog.PitchControlOf(PitchType.Fastball));
        foreach (var t in System.Enum.GetValues<PitchType>().Where(t => t != PitchType.Fastball))
        {
            var d = HiddenTraitCatalog.PitchControlOf(t);
            Assert.NotNull(d);
            Assert.Equal(t, d!.Pitch);
            Assert.Contains(d, HiddenTraitCatalog.All);
            Assert.Equal(0.0, d.Neutral);
            Assert.NotNull(d.Growth);
        }
        // 生成の乱数の目印は行ごとに違う（足してもほかの能力の値が動かない）。
        Assert.Equal(HiddenTraitCatalog.All.Count, HiddenTraitCatalog.All.Select(d => d.StreamSalt).Distinct().Count());
    }

    [Fact]
    public void PitchControl_ZeroOffset_IsTheSameControl()
    {
        Assert.Equal(37, ControlScatter.PitchControl(37, 0.0));
        Assert.Equal(45, ControlScatter.PitchControl(37, 8.0));
        Assert.Equal(29, ControlScatter.PitchControl(37, -8.0));
        Assert.Equal(1, ControlScatter.PitchControl(5, -16.0));   // 1 を下回らない
    }

    [Fact]
    public void BetterPitchControl_ScattersLess()
    {
        var c = new PitchingCoefficients();
        Assert.True(c.ControlSigmaMeters(ControlScatter.PitchControl(50, 16), ControlScatter.PitchControl(50, 16))
                    < c.ControlSigmaMeters(50, 50));
        Assert.True(c.ControlSigmaMeters(ControlScatter.PitchControl(50, -16), ControlScatter.PitchControl(50, -16))
                    > c.ControlSigmaMeters(50, 50));
    }

    [Fact]
    public void Generation_GivesEveryPitcherAllEightRows_WithinTheClip()
    {
        var roster = ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(2058)).ToList();
        var clip = new RosterCoefficients().PitcherPitchControlClipLv;
        var values = roster.SelectMany(p => HiddenTraitCatalog.PitchControls.Select(d =>
        {
            Assert.True(p.Hidden.Has(d.Id), $"{d.Id} が生成されていない");
            return p.Hidden.Get(d);
        })).ToList();
        Assert.All(values, v => Assert.InRange(v, -clip, clip));
        Assert.All(values, v => Assert.Equal(System.Math.Round(v), v));   // 格子は1Lv
        Assert.Contains(values, v => v != 0.0);
    }

    // ── 育ち方（変化球練習で鍛える球種の副効果） ──

    private const int Ref = 300;

    private static DevelopingPlayer Pitcher()
    {
        var p = new DevelopingPlayer { Name = "投手" };
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        foreach (var k in AbilityKinds.All)
        {
            p.SetLevel(k, 30);
            p.SetCap(k, 99);
        }
        p.LearnedPitches.Add(new LearnedPitch(PitchType.Slider, 0, 0));
        p.LearnedPitches.Add(new LearnedPitch(PitchType.Curve, 0, 0));
        return p;
    }

    private static void Train(DevelopingPlayer p, int weeks, TrainingMenu menu = TrainingMenu.BreakingBall, TrainingCoefficients? c = null)
    {
        c ??= new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var alloc = new[] { new MenuAllocation(menu, Ref) };
        for (var i = 0; i < weeks; i++)
            DevelopmentModel.TrainWeekPlan(p, alloc, Ref, 0, 1.0, stages, c);
    }

    private static double Offset(DevelopingPlayer p, PitchType t) => p.Hidden.Get(HiddenTraitCatalog.PitchControlOf(t)!);

    [Fact]
    public void Focus_GrowsOnlyTheChosenPitchControl()
    {
        var p = Pitcher();
        p.BreakingBallFocus = PitchType.Slider;
        var control = p.Level(AbilityKind.Control);

        Train(p, 24);

        Assert.True(Offset(p, PitchType.Slider) > 0, "鍛えたスライダーの制球が伸びていない");
        Assert.Equal(0.0, Offset(p, PitchType.Curve));
        Assert.Equal(control, p.Level(AbilityKind.Control));   // 制球そのものは変化球練習で動かない
    }

    [Fact]
    public void NoFocus_OrOtherMenu_DoesNotGrowPitchControl()
    {
        var even = Pitcher();
        Train(even, 24);
        Assert.All(HiddenTraitCatalog.PitchControls, d => Assert.Equal(0.0, even.Hidden.Get(d)));
        Assert.Equal(0, even.HiddenExp.Count);

        var control = Pitcher();
        control.BreakingBallFocus = PitchType.Slider;
        Train(control, 24, TrainingMenu.Pitching);
        Assert.Equal(0.0, Offset(control, PitchType.Slider));
    }

    [Fact]
    public void Growth_IsSmallerThanTheSharpnessOfTheSamePitch_AndStopsAtTheMax()
    {
        var p = Pitcher();
        p.BreakingBallFocus = PitchType.Slider;
        Train(p, 24);
        Assert.True(Offset(p, PitchType.Slider) < p.LearnedPitches[0].FocusGain, "副効果がキレの伸びより大きい");

        var c = new TrainingCoefficients();
        var top = Pitcher();
        top.BreakingBallFocus = PitchType.Slider;
        top.Hidden = top.Hidden.With(HiddenTraitCatalog.PitchControlOf(PitchType.Slider)!.Id, c.HiddenPitchControlMaxLv - 1);
        Train(top, 200, c: c);
        Assert.Equal(c.HiddenPitchControlMaxLv, Offset(top, PitchType.Slider));
    }

    [Fact]
    public void HiddenExp_RoundTripsThroughTheSave()
    {
        var roster = ProspectGenerator.Intake(2, new RosterCoefficients(), new Xoshiro256Random(41)).ToList();
        roster[0].HiddenExp = roster[0].HiddenExp.With(HiddenTraitCatalog.PitchControlOf(PitchType.Fork)!.Id, 12.5);
        var json = SaveCodec.Serialize(new SaveState { MasterSeed = 7, Roster = roster });
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(roster[0].HiddenExp, s.Roster[0].HiddenExp);
        Assert.Equal(0, s.Roster[1].HiddenExp.Count);
    }
}
