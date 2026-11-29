using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 強制発動 <see cref="ForcedOutcome.SqueezeHomeOut"/>／<see cref="ForcedOutcome.SqueezeHomeSafe"/>（issue #1841 の撮影レシピ用）:
/// 走者三塁のスクイズで、守備が必ず本塁へ投げ、本塁の勝負が決まった側へ寄る。絵は本塁の絵になる。
/// </summary>
public sealed class ForcedSqueezeHomeThrowTests
{
    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50, Bunt = 50,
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

    private static List<string> SqueezeResults(ForcedOutcome force)
    {
        var results = new List<string>();
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CaptureTimelines = true }, seed,
                new ScenarioStart { Inning = 5, IsTop = true, Outs = 1, OnThird = true });
            prog.ForceNext(force);
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.Squeeze);
            if (prog.AdvancePitch() != AdvancePitchResult.PlateAppearance) continue;   // ウエスト・空振り等は打席が続く
            if (prog.Current?.Play is { } play) results.Add(play.Result);
        }
        return results;
    }

    [Fact]
    public void SqueezeHomeOut_DrawsTheTouchOutAtHome()
    {
        var results = SqueezeResults(ForcedOutcome.SqueezeHomeOut);
        Assert.True(results.Count(r => r == "本塁タッチアウト") >= 20, string.Join(",", results));
        Assert.DoesNotContain(results, r => r.Contains("封殺") || r == "犠打成功");
    }

    [Fact]
    public void SqueezeHomeSafe_DrawsTheRunnerScoringPastTheThrow()
    {
        var results = SqueezeResults(ForcedOutcome.SqueezeHomeSafe);
        Assert.True(results.Count(r => r is "野選" or "内野安打") >= 20, string.Join(",", results));
        Assert.DoesNotContain(results, r => r.Contains("封殺") || r == "犠打成功" || r == "本塁タッチアウト");
    }
}
