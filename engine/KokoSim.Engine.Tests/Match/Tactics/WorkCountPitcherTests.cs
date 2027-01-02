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
            .Append(new Player { Position = FieldPosition.Pitcher, Name = name + "P", Pitching = PitcherAttributes.LeagueAverage }).ToList(),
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
            var tactics = noticed ? C : C with { TakeNoticeCount = int.MaxValue };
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
        var t = new TeamState(Team("A"));
        for (var i = 0; i < C.TakeNoticeCount; i++) { Assert.False(t.TakeOrdersNoticed(C.TakeNoticeCount)); t.NoteTakeOrder(true, C.TakeNoticeWindow); }
        Assert.True(t.TakeOrdersNoticed(C.TakeNoticeCount));
        for (var i = 0; i < C.TakeNoticeWindow; i++) t.NoteTakeOrder(false, C.TakeNoticeWindow);
        Assert.False(t.TakeOrdersNoticed(C.TakeNoticeCount));
    }
}
