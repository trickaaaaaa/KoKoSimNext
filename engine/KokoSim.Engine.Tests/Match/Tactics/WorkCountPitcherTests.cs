using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>待球策の打線には、相手バッテリーがストライクを置きにくる（issue #3687・設計書09 §1.1）。</summary>
public sealed class WorkCountPitcherTests
{
    private readonly ITestOutputHelper _out;
    public WorkCountPitcherTests(ITestOutputHelper output) => _out = output;

    private static readonly TacticsCoefficients C = new();

    private static Team Team(string name) => new()
    {
        Name = name, PitcherSlot = 8,
        BattingOrder = Enumerable.Range(1, 8).Select(i => new Player { Position = (FieldPosition)i })
            .Append(new Player { Position = FieldPosition.Pitcher, Name = name + "P", Pitching = Pitcher }).ToList(),
    };

    private static readonly PitcherAttributes Pitcher = PitcherAttributes.LeagueAverage with
    {
        Repertoire = new[] { PitchType.Fastball, PitchType.Slider, PitchType.Curve }.Select(t => new PitchSlot { Type = t, Power = 50, Sharpness = 50 }).ToArray(),
    };

    [Fact]
    public void ThePitcherAimsNearerTheMiddle_AndScattersLess()
    {
        var d = BattingApproachModel.PitcherAgainstWorkCount(PitchDirective.Identity, C);
        Assert.True(d.AimSigmaFactor < 1.0 && d.ScatterFactor < 1.0 && d.StraightShareDelta > 0.0);
        Assert.Null(PitchDirective.Identity.ScatterFactor);   // ふだんの球には掛けない
    }

    /// <summary>いつもの配球の方針は残したまま重ねる。際どい所を突くと決めている打席は変えない。</summary>
    [Fact]
    public void ItIsAddedToTheUsualPlan_ButNotWhenPitchingAround()
    {
        var breaking = C.DirectiveFor(PitchPolicy.BreakingHeavy, Handedness.Right);
        Assert.Equal(breaking.StraightShareDelta + C.WorkCountPitcherStraightShareDelta, BattingApproachModel.PitcherAgainstWorkCount(breaking, C).StraightShareDelta, 9);
        var around = PitchDirective.Identity with { Edge = C.EdgeAimFor(Handedness.Right) };
        Assert.Equal(around, BattingApproachModel.PitcherAgainstWorkCount(around, C));
    }

    /// <summary>
    /// 先攻の打者が見送った球のストライク率（2ストライク前）。相手が気づかない設定より、待球策でも、毎球「待て」でも高くなる
    /// ＝どちらを出しっぱなしにしても、ストライクを置きにこられる。
    /// </summary>
    [Fact]
    public void WorkingTheCount_AndEndlessTakeOrders_AreBothChallenged()
    {
        double Rate(bool workCount, bool noticed)
        {
            var tactics = noticed ? C : C with { TakeNoticeCount = int.MaxValue, AheadTakeNoticeCount = int.MaxValue };
            int strikes = 0, n = 0;
            for (ulong seed = 1; seed <= 24; seed++)
            {
                var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CapturePitches = true, Tactics = tactics }, seed);
                if (workCount) prog.SetBattingApproach(offenseIsAway: true, BattingApproach.WorkCount);
                while (prog.AdvancePitch() is var r && r != AdvancePitchResult.Finished)
                    if (!workCount && r == AdvancePitchResult.Pitch && prog.CurrentAtBat!.IsTop && prog.CurrentAtBat.Strikes < 2)
                        prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.ForceTake);
                foreach (var p in prog.PlayLog.Where(e => e.IsTop && e.PitchLog is not null).SelectMany(e => e.PitchLog!))
                {
                    if (p.StrikesBefore >= 2 || p.Kind is not (PitchKind.Ball or PitchKind.CalledStrike)) continue;
                    n++; if (p.Kind == PitchKind.CalledStrike) strikes++;
                }
            }
            return (double)strikes / n;
        }
        double unnoticed = Rate(false, false), take = Rate(false, true), work = Rate(true, true);
        _out.WriteLine($"見送った球のストライク率: 気づかれない {unnoticed:P1}・毎球待て {take:P1}・待球策 {work:P1}");
        Assert.True(work > unnoticed + 0.02 && take > unnoticed + 0.02, $"気づかれない {unnoticed:P1}・毎球待て {take:P1}・待球策 {work:P1}");
    }

    /// <summary>打席の初球だけ「待て」を出すような普通の使い方では気づかれない＝気づかない設定と同じ試合になる。</summary>
    [Fact]
    public void TakingOnlyTheFirstPitch_IsNotNoticed()
    {
        for (ulong seed = 1; seed <= 6; seed++)
        {
            string Play(TacticsCoefficients tactics)
            {
                var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CapturePitches = true, Tactics = tactics }, seed);
                while (prog.AdvancePitch() is var r && r != AdvancePitchResult.Finished)
                    if (r == AdvancePitchResult.Pitch && prog.CurrentAtBat!.IsTop && prog.CurrentAtBat is { Balls: 0, Strikes: 0 })
                        prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.ForceTake);
                return GameResultDigest.Sha256Of(prog.BuildResult());
            }
            Assert.Equal(Play(C with { TakeNoticeCount = int.MaxValue }), Play(C));
        }
    }

    /// <summary>直近の球だけで決める: 続ければ気づかれ、普通に打たせる球が増えれば忘れられる。</summary>
    [Fact]
    public void TheBatteryNoticesARunOfTakes_AndForgetsItLater()
    {
        var m = new TakeOrderMemory();
        for (var i = 0; i < C.TakeNoticeCount; i++) { Assert.False(m.NoticedOverall(C)); m.Note(true, 0, 0, C); }
        Assert.True(m.NoticedOverall(C));
        for (var i = 0; i < C.TakeNoticeWindow; i++) m.Note(false, 0, 0, C);
        Assert.False(m.NoticedOverall(C));
    }

    // ── ボール先行での「待て」（issue #3694）──

    /// <summary>1つ先行と2つ以上の先行は別々に覚える。先行していないカウントは数えない。続ければ気づかれ、打たせれば忘れられる。</summary>
    [Fact]
    public void AheadCounts_AreRememberedInTwoGroups()
    {
        var m = new TakeOrderMemory();
        for (var i = 0; i < 10; i++) { m.Note(true, 0, 0, C); m.Note(true, 1, 1, C); m.Note(true, 0, 1, C); }
        Assert.False(m.NoticedWhenAhead(1, 0, C) || m.NoticedWhenAhead(2, 0, C) || m.NoticedWhenAhead(0, 0, C));
        foreach (var (b, k) in new[] { (2, 0), (3, 1), (3, 0) }) { Assert.False(m.NoticedWhenAhead(2, 0, C)); m.Note(true, b, k, C); }
        Assert.True(m.NoticedWhenAhead(2, 0, C) && m.NoticedWhenAhead(3, 0, C) && m.NoticedWhenAhead(3, 1, C));
        Assert.False(m.NoticedWhenAhead(1, 0, C) || m.NoticedWhenAhead(2, 1, C));
        for (var i = 0; i < C.AheadTakeNoticeWindow; i++) m.Note(false, 3, 1, C);
        Assert.False(m.NoticedWhenAhead(2, 0, C));
    }

    [Fact]
    public void AfterNoticingAheadTakes_ThePitcherThrowsFastballsNearerTheMiddle()
    {
        var work = BattingApproachModel.PitcherAgainstWorkCount(PitchDirective.Identity, C);
        var ahead = BattingApproachModel.PitcherAgainstAheadTakes(PitchDirective.Identity, C);
        Assert.True(ahead.AimSigmaFactor < work.AimSigmaFactor && ahead.ScatterFactor < work.ScatterFactor && ahead.StraightShareDelta > work.StraightShareDelta);
        var around = PitchDirective.Identity with { Edge = C.EdgeAimFor(Handedness.Right) };
        Assert.Equal(around, BattingApproachModel.PitcherAgainstAheadTakes(around, C));
    }

    /// <summary>
    /// ボール先行でいつも待つと、そのカウントの球にストライクと直球が増える。指示を出さなくなった球にも、忘れられるまでは同じ投げ方が来る
    /// ＝「直球狙え」に切り替える値打ちがある。先行していないカウントの球は変わらない。
    /// </summary>
    [Fact]
    public void AlwaysTakingWhenAhead_BringsStrikes_EvenOnThePitchesWithoutTheOrder()
    {
        (double Strike, double Fast, double OtherStrike, double FreeStrike) Rate(bool noticed)
        {
            var tactics = noticed ? C : C with { AheadTakeNoticeCount = int.MaxValue };
            int n = 0, strikes = 0, fast = 0, other = 0, otherStrikes = 0, free = 0, freeStrikes = 0;
            for (ulong seed = 1; seed <= 60; seed++)
            {
                var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CapturePitches = true, Tactics = tactics }, seed);
                var ahead = 0;
                while (prog.AdvancePitch() is var r && r != AdvancePitchResult.Finished)
                    if (r == AdvancePitchResult.Pitch && prog.CurrentAtBat is { IsTop: true, Strikes: < 2 } at && at.Balls > at.Strikes && ahead++ % 4 != 3)
                        prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.ForceTake);   // 4球に3球は待つ
                foreach (var p in prog.PlayLog.Where(e => e.IsTop && e.PitchLog is not null).SelectMany(e => e.PitchLog!).Where(p => p.StrikesBefore < 2))
                {
                    var inZone = new StrikeZone().Contains(p.LocationX, p.LocationY);
                    var ballsBefore = p.Kind == PitchKind.Ball ? p.BallsAfter - 1 : p.BallsAfter;
                    if (ballsBefore <= p.StrikesBefore) { other++; if (inZone) otherStrikes++; continue; }
                    n++; if (inZone) strikes++; if (p.PitchType == PitchType.Fastball) fast++;
                    if (!p.ForcedTake) { free++; if (inZone) freeStrikes++; }
                }
            }
            Assert.True(n > 800 && free > 150, $"{n}/{free}");
            return ((double)strikes / n, (double)fast / n, (double)otherStrikes / other, (double)freeStrikes / free);
        }
        var before = Rate(false); var after = Rate(true);
        _out.WriteLine($"気づかない {before}\n気づく {after}");
        Assert.True(after.Strike > before.Strike + 0.08 && after.Fast > before.Fast + 0.05);
        Assert.True(after.FreeStrike > before.FreeStrike + 0.05, "指示の無い球は、いつもどおりに投げている");
        Assert.InRange(after.OtherStrike - before.OtherStrike, -0.04, 0.04);
    }
}
