using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 自分で盗塁の指示を出した球は、2ストライクになるまで打者が見送る（issue #3523・オーナー指示 2026-12-30）。振ると約3回に1回は
/// ファウルか打球になり、指示した盗塁が取り消されていた。
/// </summary>
public sealed class StealSignTakesThePitchTests
{
    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 70, ArmStrength = 50, Fielding = 50, Catching = 50,
    };

    private static Team Team(string name) => new()
    {
        Name = name, PitcherSlot = 8,
        BattingOrder = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        },
    };

    /// <summary>窓ごとに両校へ指示を出しながら4試合回し、（投げる前の局面, 投げた球）を集める。</summary>
    private static List<(LiveAtBat Before, LivePitch Pitch)> Play(Action<MatchProgression, bool> order)
    {
        var list = new List<(LiveAtBat, LivePitch)>();
        foreach (var seed in new[] { 1UL, 2UL, 3UL, 42UL })
        {
            var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CaptureTimelines = true, CapturePitches = true }, seed);
            LiveAtBat? before = null; LivePitch? seen = null;
            while (true)
            {
                var r = prog.AdvancePitch();
                if (prog.LastPitch is { } lp && !ReferenceEquals(lp, seen) && before is not null) { seen = lp; list.Add((before, lp)); }
                if (r == AdvancePitchResult.Finished) break;
                if (r != AdvancePitchResult.Pitch) continue;
                before = prog.CurrentAtBat;
                order(prog, true); order(prog, false);
            }
        }
        return list;
    }

    /// <summary>塁の状況で決まる塁への盗塁（采配カードと同じ選び方）。</summary>
    private static void Steal(MatchProgression p, bool away)
    {
        var at = p.CurrentAtBat!;
        if (StealTargets.FromBases(at.BaseFirst, at.BaseSecond, at.BaseThird) is { } target) p.SetStealAttempt(away, StartType.Gamble, target);
    }

    private static bool Swung(LivePitch p) => p.Pitch.Kind is PitchKind.SwingingStrike or PitchKind.Foul or PitchKind.InPlay;

    private static bool Ran(LivePitch p) => p.RunnerStarted(1) || p.RunnerStarted(2);

    [Fact]
    public void WithFewerThanTwoStrikes_TheBatterAlwaysTakes()
    {
        var ran = Play(Steal).Where(x => Ran(x.Pitch)).ToList();
        var early = ran.Where(x => x.Before.Strikes < 2).ToList();
        Assert.True(early.Count >= 40, $"盗塁の球が {early.Count} 球しか無い");
        Assert.Contains(early, x => x.Pitch.RunnerStarted(2));   // 三盗・重盗も同じ
        Assert.DoesNotContain(early, x => Swung(x.Pitch));
    }

    /// <summary>2ストライクからは見送り三振をさせない（今までどおり自分で判断する）。</summary>
    [Fact]
    public void WithTwoStrikes_TheBatterDecidesForHimself()
    {
        // 2ストライクに追い込まれてから盗塁を出す
        var two = Play((p, away) => { if (p.CurrentAtBat!.Strikes == 2) Steal(p, away); }).Where(x => Ran(x.Pitch)).ToList();
        Assert.True(two.Count >= 10, $"2ストライクの盗塁の球が {two.Count} 球しか無い");
        Assert.Contains(two, x => Swung(x.Pitch));
    }

    /// <summary>同じ球に打ち方の指示も出していたら、そちらを優先する。</summary>
    [Theory]
    [InlineData(PitchBattingOverride.ForceSwing)]
    [InlineData(PitchBattingOverride.Bunt)]
    [InlineData(PitchBattingOverride.SafetyBunt)]
    public void AnotherSignOnTheSamePitch_Wins(PitchBattingOverride sign)
    {
        var early = Play((p, away) => { Steal(p, away); p.SetPitchBattingOverride(away, sign); })
            .Where(x => Ran(x.Pitch) && x.Before.Strikes < 2).ToList();
        Assert.Contains(early, x => Swung(x.Pitch));
    }

    /// <summary>打撃の構え（転がせ など）だけなら見送る。</summary>
    [Theory]
    [InlineData(BattingApproach.GroundBall)]
    [InlineData(BattingApproach.Slug)]
    [InlineData(BattingApproach.Aggressive)]
    public void ABattingStanceAlone_StillTakes(BattingApproach approach)
        => Assert.DoesNotContain(Play((p, away) => { p.SetBattingApproach(away, approach); Steal(p, away); }),
            x => Ran(x.Pitch) && x.Before.Strikes < 2 && Swung(x.Pitch));

    /// <summary>走る走者がいない球では、盗塁の指示が残っていても見送りを強制しない。</summary>
    [Fact]
    public void WhenNobodyRuns_TheBatterIsFreeToSwing()
        => Assert.Contains(Play((p, away) => p.SetStealAttempt(away, StartType.Gamble, StealTarget.Second)),
            x => !Ran(x.Pitch) && x.Before.Strikes < 2 && Swung(x.Pitch));
}
