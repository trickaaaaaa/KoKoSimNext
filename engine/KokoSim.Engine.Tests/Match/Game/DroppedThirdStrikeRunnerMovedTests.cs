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
/// issue #2469: 投球の時点で一塁が埋まっていて2アウト未満なら、エンドラン・スクイズで走者が動いても三振の打者はアウト
/// （規則 5.05(a)(2)）。憤死・挟殺と同じ球で暴投・捕逸は起こさない。
/// </summary>
public sealed class DroppedThirdStrikeRunnerMovedTests
{
    private static GameContext Ctx(double wildPitch)
    {
        var ctx = new GameContext { CaptureTimelines = true, CapturePitches = true };
        return ctx with { Baserunning = ctx.Baserunning with
        {
            DropThirdStrikeReachProb = 1.0, DropThirdStrikeCatchingSlope = 0.0, BatteryMissLowY = 99.0,
            WildPitchProb = wildPitch, WildPitchControlSlope = 0.0, PassedBallProb = 0.0,
        } };
    }

    private static bool IsStrikeoutPitch(LivePitch? lp)
        => lp is { EndsPlateAppearance: true } && lp.Pitch.Kind is PitchKind.SwingingStrike or PitchKind.CalledStrike;

    /// <summary>1アウト一塁・2ストライクからエンドラン。空振り三振では走者がアウトでもセーフでも打者は振り逃げできない。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HitAndRun_StrikeoutWithRunnerMoved_BatterIsOut(bool slowRunners)
    {
        var strikeouts = 0;
        for (ulong seed = 1; seed <= 600; seed++)
        {
            var prog = new MatchProgression(Team("A", slowRunners), Team("H", slowRunners), Ctx(0.0), seed,
                new ScenarioStart { Inning = 3, IsTop = true, Outs = 1, OnFirst = true });
            AdvancePitchResult r;
            do
            {
                if (prog.CurrentAtBat is { Strikes: 2 }) prog.SetOffensiveSign(true, OffensiveSign.HitAndRun);
                r = prog.AdvancePitch();
            } while (r == AdvancePitchResult.Pitch);
            if (!IsStrikeoutPitch(prog.LastPitch) || prog.LastPitch!.Pitch.Kind != PitchKind.SwingingStrike
                || !prog.LastPitch.RunnerStarted(1)) continue;
            strikeouts++;
            Assert.Null(prog.LastPitch.DropThirdStrikePlay);
            Assert.False(prog.LastPitch.BaseFirst, $"seed {seed}: 打者が一塁に生きている");
        }
        Assert.True(strikeouts > 3, $"エンドランの空振り三振が少なすぎる（{strikeouts}件）");
    }

    /// <summary>1アウト一・三塁・2ストライクからスクイズ。三振では振り逃げできない。</summary>
    [Fact]
    public void Squeeze_StrikeoutWithRunnerMoved_BatterIsOut()
    {
        var strikeouts = 0;
        for (ulong seed = 1; seed <= 800; seed++)
        {
            var prog = new MatchProgression(Team("A", false), Team("H", false), Ctx(0.0), seed,
                new ScenarioStart { Inning = 3, IsTop = true, Outs = 1, OnFirst = true, OnThird = true });
            // スクイズを出した最初の球で三振になった場合だけ見る（その球で走者が動いて一塁が空いたあとの球は、実際に振り逃げできる）。
            var squeezed = false;
            AdvancePitchResult r;
            do
            {
                if (squeezed) break;
                if (prog.CurrentAtBat is { Strikes: 2 }) { prog.SetPitchBattingOverride(true, PitchBattingOverride.Squeeze); squeezed = true; }
                r = prog.AdvancePitch();
            } while (r == AdvancePitchResult.Pitch);
            if (!squeezed || !IsStrikeoutPitch(prog.LastPitch)) continue;
            strikeouts++;
            Assert.Null(prog.LastPitch!.DropThirdStrikePlay);
        }
        Assert.True(strikeouts > 3, $"スクイズの三振が少なすぎる（{strikeouts}件）");
    }

    /// <summary>エンドランで走者が憤死した球では、暴投・捕逸を起こさない（常に暴投する設定でも）。</summary>
    [Fact]
    public void HitAndRun_RunnerCaught_NoBatteryMissOnTheSamePitch()
    {
        var caught = 0;
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var prog = new MatchProgression(Team("A", true), Team("H", true), Ctx(1.0), seed,
                new ScenarioStart { Inning = 3, IsTop = true, Outs = 0, OnFirst = true, OnThird = true });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetOffensiveSign(true, OffensiveSign.HitAndRun);
            prog.AdvancePitch();
            var lp = prog.LastPitch;
            if (lp is null || lp.Pitch.Kind != PitchKind.SwingingStrike || lp.Outs < 1) continue;
            caught++;
            Assert.Null(lp.BatteryMissPlay);
            Assert.True(lp.BaseThird, $"seed {seed}: 憤死の球で三塁走者が暴投で動いている");
        }
        Assert.True(caught > 0, "エンドランの憤死が一度も起きない");
    }

    /// <summary>2ストライクからのバント・セーフティバント・スクイズのファウル（スリーバント失敗）は、振り逃げにならず打者アウト（issue #2955）。</summary>
    [Theory]
    [InlineData(PitchBattingOverride.Bunt)]
    [InlineData(PitchBattingOverride.SafetyBunt)]
    [InlineData(PitchBattingOverride.Squeeze)]
    public void ThreeBuntFoul_BatterIsOut_NoDroppedThirdStrike(PitchBattingOverride sign)
    {
        var fouls = 0;
        for (ulong seed = 1; seed <= 1500; seed++)
        {
            var prog = new MatchProgression(Team("A", false), Team("H", false), Ctx(0.0), seed,
                new ScenarioStart { Inning = 3, IsTop = true, Outs = 1, OnThird = true });
            var bunted = false;
            AdvancePitchResult r;
            do
            {
                if (prog.CurrentAtBat is { Strikes: 2 }) { prog.SetPitchBattingOverride(true, sign); bunted = true; }
                r = prog.AdvancePitch();
                if (bunted) break;
            } while (r == AdvancePitchResult.Pitch);
            if (!bunted || r == AdvancePitchResult.Pitch || prog.LastPitch is not { } lp || lp.Pitch.Kind != PitchKind.Foul) continue;
            fouls++;
            Assert.Null(lp.DropThirdStrikePlay);
            Assert.False(lp.BaseFirst, $"seed {seed}: 打者が一塁に生きている");
            Assert.True(lp.BaseThird, $"seed {seed}: 三塁走者が動いている");
        }
        Assert.True(fouls > 0, "スリーバント失敗が一度も起きない");
    }

    private static Team Team(string name, bool slow)
    {
        Player Pos(FieldPosition pos) => new()
        {
            Position = pos, Contact = 30, Power = 50, LaunchTendency = 50, Discipline = 50,
            Speed = slow ? 20 : 60, ArmStrength = slow ? 80 : 50, Fielding = 50, Catching = 50, Steal = slow ? 20 : 50,
        };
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
