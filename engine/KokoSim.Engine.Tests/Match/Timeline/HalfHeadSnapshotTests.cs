using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Game;
using KokoSim.Engine.Match.Tactics;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 半回の頭の局面スナップショット（issue #2467）。タイブレークの先頭打者の1球目の前でも、塁上の走者へ代走を出せる。
/// </summary>
public sealed class HalfHeadSnapshotTests
{
    private static Player P(FieldPosition pos, string name) => new()
    {
        Position = pos, Name = name,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50,
    };

    private static Player Rp(string name) =>
        P(FieldPosition.Pitcher, name) with { Pitching = PitcherAttributes.LeagueAverage, Throws = Handedness.Right };

    private static Team Team(string n) => new()
    {
        Name = n,
        BattingOrder = new List<Player>
        {
            P(FieldPosition.Catcher, n + "捕"), P(FieldPosition.FirstBase, n + "一"),
            P(FieldPosition.SecondBase, n + "二"), P(FieldPosition.ThirdBase, n + "三"),
            P(FieldPosition.Shortstop, n + "遊"), P(FieldPosition.LeftField, n + "左"),
            P(FieldPosition.CenterField, n + "中"), P(FieldPosition.RightField, n + "右"),
            Rp(n + "先発P"),
        },
        PitcherSlot = 8,
        Reserves = TeamReserves.Merge(
            new[] { Rp(n + "二番手") },
            new[] { P(FieldPosition.FirstBase, n + "控1"), P(FieldPosition.SecondBase, n + "控2") }),
    };

    // 1回からタイブレーク＝最初の半回が無死一・二塁で始まる。
    private static GameContext Ctx() => new() { CaptureTimelines = true, CapturePitches = true, TieBreakEnabled = true, TieBreakStartInning = 1 };

    private static MatchProgression NewProg(ulong seed) => new(Team("A"), Team("H"), Ctx(), seed);

    private static void ToFirstWindow(MatchProgression prog)
    {
        var r = prog.AdvancePitch();
        Assert.Equal(AdvancePitchResult.Pitch, r);
        Assert.Equal(1, prog.CurrentAtBat!.PitchNumberInPa);
    }

    [Fact]
    public void TieBreakHead_OffersBothRunners_AndPinchRunSucceeds()
    {
        var prog = NewProg(5UL);
        ToFirstWindow(prog);
        var opt = prog.SubstitutionOptions(teamIsAway: true);
        Assert.True(opt.IsOffense);
        Assert.Equal(2, opt.Runners.Count);
        var choice = opt.Runners.First(r => r.BaseIndex == 1);
        var sub = opt.Reserves[0];
        Assert.True(prog.PinchRun(true, choice.BaseIndex, sub));
        var after = prog.SubstitutionOptions(teamIsAway: true);
        Assert.Contains(after.Runners, r => r.BaseIndex == 1 && r.Runner.Name == sub.Name);
    }

    [Fact]
    public void TieBreakHead_PinchRun_SaveLoadRoundTrip_Matches()
    {
        var prog = NewProg(5UL);
        ToFirstWindow(prog);
        var opt = prog.SubstitutionOptions(teamIsAway: true);
        Assert.True(prog.PinchRun(true, 1, opt.Reserves[0]));
        var save = prog.Save();
        var straight = GameResultDigest.Sha256Of(prog.FinishRemaining());

        var back = JsonSerializer.Deserialize<GameSaveState>(JsonSerializer.Serialize(save))!;
        var resumed = GameReplay.Restore(Team("A"), Team("H"), Ctx(), back);
        while (resumed.Steps.MoveNext()) { }
        Assert.Equal(straight, GameResultDigest.Sha256Of(GameEngine.BuildResult(resumed.Progress)));
    }

    [Fact]
    public void ScreenStillOnPreviousHalf_DoesNotOfferTheOpponentsTieBreakRunners()
    {
        // issue #2999: エンジンは次の半回（先攻のタイブレーク＝走者2人）へ進み、画面は後攻の攻撃の絵のまま。
        // 後攻の代走の対象に先攻の走者を並べない。
        var prog = NewProg(5UL);
        ToFirstWindow(prog);
        Assert.Equal(2, prog.SubstitutionOptions(teamIsAway: true).Runners.Count);
        var shown = prog.SubstitutionOptions(teamIsAway: false, shownOffenseIsTop: false);
        Assert.True(shown.IsOffense);
        Assert.Empty(shown.Runners);
    }

    [Fact]
    public void SeekTo_FirstPitchWindowOfHalf_MarksWindow_AndPitchInstructionSurvivesRestore()
    {
        // issue #2999: 半回の先頭打者の1球目の窓へシークしたら窓の印が立つ。境界（pitch=0）なら立たない。
        var prog = NewProg(5UL);
        prog.SeekTo(0, 1);
        Assert.True(prog.IsAtPitchWindow);
        prog.SeekTo(0, 0);
        Assert.False(prog.IsAtPitchWindow);

        prog.SeekTo(0, 1);
        prog.SetPitchBattingOverride(true, PitchBattingOverride.Bunt);
        var save = prog.Save();
        var straight = GameResultDigest.Sha256Of(prog.FinishRemaining());

        var back = JsonSerializer.Deserialize<GameSaveState>(JsonSerializer.Serialize(save))!;
        var resumed = GameReplay.Restore(Team("A"), Team("H"), Ctx(), back);
        while (resumed.Steps.MoveNext()) { }
        Assert.Equal(straight, GameResultDigest.Sha256Of(GameEngine.BuildResult(resumed.Progress)));
    }

    [Fact]
    public void NormalInningHead_KeepsOffenseAndSubstitutionInning()
    {
        var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CaptureTimelines = true, CapturePitches = true }, 5UL);
        ToFirstWindow(prog);
        Assert.True(prog.SubstitutionOptions(true).IsOffense);
        Assert.False(prog.SubstitutionOptions(false).IsOffense);
        Assert.Empty(prog.SubstitutionOptions(true).Runners);

        // 表の頭の窓で代打 → その回（1回表）の交代として記録される。
        var o = prog.SubstitutionOptions(true);
        Assert.True(prog.PinchHit(true, o.Reserves[0]));
        prog.AdvancePitch();
        var ev = prog.Substitutions.Last(s => s.TeamIsAway);
        Assert.Equal(1, ev.Inning);
        Assert.True(ev.IsTopHalf);
    }
}
