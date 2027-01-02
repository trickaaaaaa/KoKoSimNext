using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.AtBat;

/// <summary>狙い球「直球狙え」「変化球狙え」と、配球のカウントの癖（issue #3683・設計書09 §1.1b・設計書02 §2.1b）。</summary>
public sealed class SitOnPitchTests
{
    private readonly ITestOutputHelper _out;
    public SitOnPitchTests(ITestOutputHelper output) => _out = output;

    private static readonly BattingCoefficients Bat = new();
    private static readonly PitchingCoefficients Pit = new();

    private static PitcherAttributes Pitcher(int fastball = 50, int breaking = 50) => PitcherAttributes.LeagueAverage with
    {
        Repertoire = new[]
        {
            new PitchSlot { Type = PitchType.Fastball, Power = fastball, Sharpness = fastball },
            new PitchSlot { Type = PitchType.Slider, Power = breaking, Sharpness = breaking },
            new PitchSlot { Type = PitchType.Curve, Power = breaking, Sharpness = breaking },
        },
    };

    private static PitchPlan Plan(PitchType type, PitcherAttributes pitcher)
    {
        for (ulong seed = 1; ; seed++)
        {
            var p = PitchSelection.Select(pitcher, new StrikeZone(), Bat, Pit, new Xoshiro256Random(seed));
            if (p.Type == type) return p with { SpeedChangeKmh = 7.0 };
        }
    }

    // ── 1球への効き ──

    [Fact]
    public void WithoutAnOrder_ThePitchIsUntouched()
    {
        var p = Plan(PitchType.Fastball, Pitcher());
        Assert.Same(p, SitOnPitch.Apply(p, PitchSit.None, Pitcher(), Bat, Pit));
        Assert.Equal(1.0, SitOnPitch.SwingFactor(0.0, inZone: true));
        Assert.Equal(1.0, SitOnPitch.SwingFactor(0.0, inZone: false));
    }

    [Theory]
    [InlineData(PitchSit.Fastball, PitchType.Fastball)]
    [InlineData(PitchSit.Breaking, PitchType.Slider)]
    [InlineData(PitchSit.Breaking, PitchType.Curve)]
    public void TheWaitedPitch_IsNotMistimed_AndIsSeenAndHitBetter(PitchSit sit, PitchType type)
    {
        var p = SitOnPitch.Apply(Plan(type, Pitcher()), sit, Pitcher(), Bat, Pit);
        Assert.Equal(0.0, p.SpeedChangeKmh);
        Assert.True(p.SitWhiffLogit < 0 && p.SitQualityShift > 0 && p.SitEye > 0);
        Assert.True(SitOnPitch.SwingFactor(p.SitEye, inZone: true) > 1.0 && SitOnPitch.SwingFactor(p.SitEye, inZone: false) < 1.0);
    }

    /// <summary>直球狙いは変化球に泳ぎ（速さの差が負）、変化球狙いは直球に差し込まれる（正）。差は、狙った球と来た球の速さの差そのもの。</summary>
    [Theory]
    [InlineData(PitchSit.Fastball, PitchType.Curve, -1)]
    [InlineData(PitchSit.Fastball, PitchType.Slider, -1)]
    [InlineData(PitchSit.Breaking, PitchType.Fastball, +1)]
    public void TheWrongPitch_IsMistimedByTheSpeedGap(PitchSit sit, PitchType type, int sign)
    {
        var plan = Plan(type, Pitcher());
        var p = SitOnPitch.Apply(plan, sit, Pitcher(), Bat, Pit);
        double Ratio(PitchType t) => Pit.AxisFor(t).SpeedRatio;
        var waited = plan.ReactionKmh / Ratio(type) * (sit == PitchSit.Fastball ? 1.0 : (Ratio(PitchType.Slider) + Ratio(PitchType.Curve)) / 2);
        Assert.Equal(plan.ReactionKmh - waited, p.SpeedChangeKmh, 9);
        Assert.Equal(sign, Math.Sign(p.SpeedChangeKmh));
        Assert.True(p.SitWhiffLogit > 0 && p.SitQualityShift < 0 && p.SitEye < 0);
        Assert.True(SitOnPitch.SwingFactor(p.SitEye, inZone: true) < 1.0 && SitOnPitch.SwingFactor(p.SitEye, inZone: false) > 1.0);
    }

    // ── 配球のカウントの癖 ──

    private static double StraightShare(PitcherAttributes pitcher, (int, int)? count, int n = 6000)
    {
        var rng = new Xoshiro256Random(3683);
        return Enumerable.Range(0, n).Count(_ => PitchSelection.Select(pitcher, new StrikeZone(), Bat, Pit, rng, count: count).Type == PitchType.Fastball) / (double)n;
    }

    [Fact]
    public void AheadInTheCount_TheBatterSeesMoreFastballs_AndBehindFewer()
    {
        double usual = StraightShare(Pitcher(), null), b20 = StraightShare(Pitcher(), (2, 0)), b31 = StraightShare(Pitcher(), (3, 1)), b01 = StraightShare(Pitcher(), (0, 1));
        _out.WriteLine($"癖なし {usual:P0}・2-0 {b20:P0}・3-1 {b31:P0}・0-1 {b01:P0}");
        Assert.InRange(usual, 0.52, 0.58);   // カウントを渡さない呼び出しは今までどおり
        Assert.True(b20 > usual + 0.15 && b31 > usual + 0.15 && b01 < usual - 0.02);
    }

    [Fact]
    public void ABreakingBallPitcher_StillMixesThemWhenBehind_AndAFastballPitcherDoesNot()
    {
        double soft = StraightShare(Pitcher(35, 65), (3, 1)), hard = StraightShare(Pitcher(65, 35), (3, 1)), even = StraightShare(Pitcher(), (3, 1));
        _out.WriteLine($"3-1の直球: 変化球型 {soft:P0}・ふつう {even:P0}・直球型 {hard:P0}");
        Assert.True(soft < even - 0.05 && hard > even + 0.03);
        Assert.Equal(0.0, PitchSelection.CountStraightShift(PitcherAttributes.LeagueAverage with { Repertoire = new[] { new PitchSlot { Type = PitchType.Fastball, Power = 80, Sharpness = 50 } } }, 3, 1, Pit));
    }

    // ── 試合の中での寿命・再生 ──

    private static Player Pos(FieldPosition pos) => new() { Position = pos };

    private static Team Team(string name) => new()
    {
        Name = name, PitcherSlot = 8,
        BattingOrder = Enumerable.Range(1, 8).Select(i => Pos((FieldPosition)i))
            .Append(Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = Pitcher() }).ToList(),
    };

    private static readonly GameContext Ctx = new() { CapturePitches = true };
    private static MatchProgression Game(ulong seed) => new(Team("A"), Team("H"), Ctx, seed);

    /// <summary>球が進んでも続き、2ストライクになった次の窓では消えていて、打席が終わっても次の打者へ持ち越さない。</summary>
    [Fact]
    public void LastsUntilTwoStrikes_OrTheEndOfThePlateAppearance()
    {
        int kept = 0, droppedByStrikes = 0, droppedByEnd = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var prog = Game(seed);
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetPitchSit(offenseIsAway: true, PitchSit.Fastball);
            while (true)
            {
                var r = prog.AdvancePitch();
                if (prog.PlayLog.Count > 0) { Assert.Equal(PitchSit.None, prog.PitchSitOf(true)); droppedByEnd++; break; }
                if (r != AdvancePitchResult.Pitch) continue;
                if (prog.CurrentAtBat!.Strikes >= 2) { Assert.Equal(PitchSit.None, prog.PitchSitOf(true)); droppedByStrikes++; break; }
                Assert.Equal(PitchSit.Fastball, prog.PitchSitOf(true)); kept++;
            }
        }
        Assert.True(kept > 10 && droppedByStrikes > 5 && droppedByEnd > 5, $"{kept}/{droppedByStrikes}/{droppedByEnd}");
    }

    /// <summary>指示で試合が変わり、保存から再生しても同じ。解いた指示は、出さなかったのと1ビットも変わらない。</summary>
    [Fact]
    public void ChangesTheGame_ReplaysTheSame_AndACancelledOrderDoesNothing()
    {
        string Play(ulong seed, PitchSit sit, bool cancel, out GameSaveState save)
        {
            var prog = Game(seed);
            while (prog.AdvancePitch() is var r && r != AdvancePitchResult.Finished)
            {
                if (r != AdvancePitchResult.Pitch || sit == PitchSit.None || !prog.CurrentAtBat!.IsTop || prog.CurrentAtBat.Strikes >= 2) continue;
                if (prog.PitchSitOf(true) != sit) prog.SetPitchSit(true, sit);
                if (cancel) prog.SetPitchSit(true, PitchSit.None);
            }
            save = prog.Save();
            return GameResultDigest.Sha256Of(prog.BuildResult());
        }
        foreach (var sit in new[] { PitchSit.Fastball, PitchSit.Breaking })
            for (ulong seed = 1; seed <= 3; seed++)
            {
                var plain = Play(seed, PitchSit.None, false, out _);
                Assert.Equal(plain, Play(seed, sit, cancel: true, out _));
                var with = Play(seed, sit, false, out var save);
                Assert.NotEqual(plain, with);
                Assert.Contains(save.Decisions, d => d.Kind == GameDecisionKind.PitchSit && d.Sit == sit);
                var resumed = GameReplay.Restore(Team("A"), Team("H"), Ctx, save);
                while (resumed.Steps.MoveNext()) { }
                Assert.Equal(with, GameResultDigest.Sha256Of(GameEngine.BuildResult(resumed.Progress)));
            }
    }
}
