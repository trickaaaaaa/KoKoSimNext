using System.Collections.Generic;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 2アウト一・三塁で盗塁とスクイズを同じ球に予約しても、半回のアウトは3で止まる（issue #2954）。
/// 二盗死が3アウト目になった球で、三塁走者の挟殺が4アウト目を数えていた。
/// </summary>
public sealed class StealPlusSqueezeOutsCapTests
{
    [Fact]
    public void TwoOutsFirstAndThird_StealPlusSqueeze_OutsNeverExceedThree()
    {
        var start = new ScenarioStart { Inning = 3, IsTop = true, Outs = 2, OnFirst = true, OnThird = true };
        var thirdOutSeen = 0;
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"),
                new GameContext { CaptureTimelines = true, CapturePitches = true }, seed, start);
            var armed = false;
            while (prog.AdvancePitch() == AdvancePitchResult.Pitch)
            {
                if (prog.LastPitch is { } lp)
                {
                    Assert.True(lp.Outs <= 3, $"seed {seed}: outs={lp.Outs}");
                    if (lp.Outs == 3) thirdOutSeen++;
                }
                var ab = prog.CurrentAtBat!;
                if (ab.IsTop != start.IsTop || ab.Inning != start.Inning) break;
                if (!armed)
                {
                    prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Second);
                    prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.Squeeze);
                    armed = true;
                }
            }
        }
        Assert.True(thirdOutSeen > 0, "3アウト目の球が一度も起きない");
    }

    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 20, ArmStrength = 80, Fielding = 50, Catching = 50, Steal = 20, Lead = 90,
    };

    private static Team Team(string name)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }
}
