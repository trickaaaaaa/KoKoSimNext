using System.Collections.Generic;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Tests.Debugging;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// issue #2517: 盗塁死などで打席を確定せずに終わった半回でも、AdvanceUntilInningEnd は半回ごとに止まる。
/// </summary>
public sealed class AdvanceUntilInningEndHalfTests
{
    private static MatchProgression New(ulong seed) =>
        new(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), seed);

    /// <summary>1球ずつ進めて見えた半回の数（＝止まるべき回数）。</summary>
    private static int HalvesByPitch(ulong seed)
    {
        var prog = New(seed);
        var halves = new HashSet<(int, bool)>();
        while (true)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r == AdvancePitchResult.PlateAppearance) halves.Add((prog.Current!.Inning, prog.Current.IsTop));
            else if (prog.CurrentAtBat is { } at) halves.Add((at.Inning, at.IsTop));
        }
        return halves.Count;
    }

    [Fact]
    public void StopsOncePerHalfInning()
    {
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var prog = New(seed);
            var calls = 0;
            while (!prog.IsFinished)
            {
                var moved = prog.AdvanceUntilInningEnd();
                // 最後の半回の裏が不要で試合が終わる場合の「何も進まない呼び出し」は数えない。
                if (moved > 0 || prog.IsAtPitchWindow) calls++;
                Assert.True(calls < 100);
            }
            Assert.Equal(HalvesByPitch(seed), calls);
        }
    }

    [Fact]
    public void SwitchingToAdvancePitchKeepsTheResult()
    {
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var full = GameResultDigest.Sha256Of(DeterminismCards.Run("avg", seed));
            var prog = New(seed);
            prog.AdvanceUntilInningEnd();
            prog.AdvanceUntilInningEnd();
            prog.AdvancePitch();
            prog.AdvanceUntilInningEnd();
            var result = prog.FinishRemaining();
            Assert.Equal(full, GameResultDigest.Sha256Of(result));
        }
    }

    /// <summary>2アウト一塁からの盗塁死で終わる半回: その場で止まり、次の半回の最初の窓を開く。</summary>
    [Fact]
    public void StopsAtTheNextHalfWhenCaughtStealingEndsIt()
    {
        var found = 0;
        for (ulong seed = 1; seed <= 80; seed++)
        {
            MatchProgression Make()
            {
                var p = new MatchProgression(Slow("A"), Slow("H"),
                    new GameContext { CaptureTimelines = true, CapturePitches = true }, seed,
                    new ScenarioStart { Inning = 3, IsTop = true, Outs = 2, OnFirst = true });
                Assert.Equal(AdvancePitchResult.Pitch, p.AdvancePitch());
                p.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Second);
                return p;
            }
            var byPitch = Make();
            byPitch.AdvancePitch();
            if (byPitch.LastPitch is not { Outs: 3 }) continue;
            found++;

            var prog = Make();
            prog.AdvanceUntilInningEnd();
            Assert.True(prog.IsAtPitchWindow, $"seed {seed}");
            Assert.Equal(3, prog.CurrentAtBat!.Inning);
            Assert.False(prog.CurrentAtBat.IsTop, $"seed {seed}: 3回表の終わりで止まっていない");
        }
        Assert.True(found > 0, "盗塁死が一度も起きない");
    }

    /// <summary>
    /// 打席の頭から AdvanceUntilInningEnd で盗塁死の半回を越えて止まったとき、止まった窓の番号が
    /// AdvancePitch で同じ窓まで進めた場合と一致する（読み飛ばした窓も数える。保存→復元でも同じ局面）。
    /// </summary>
    /// <summary>2球目以降に毎球盗塁を試みる采配（盗塁死を打席の途中＝読み飛ばす窓の後ろで起こす）。</summary>
    private sealed class StealFromSecondPitch : ITacticsBrain, IPitchTacticsBrain
    {
        private readonly StandardTacticsBrain _in = new();
        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => _in.CallOffense(s, rng);
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => _in.CallDefense(s, rng);
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => _in.CallOffenseTimeout(s, rng);
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => _in.CallDefenseTimeout(s, rng);
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => _in.CallPinchHit(s, rng);
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => _in.CallPinchRun(s, rng);
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => _in.CallDefensiveSub(s, rng);
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng) => _in.CallPitchingChange(s, rng);
        public PitchTacticsDirective? CallPitchAction(in PitchTacticsSituation s, IRandomSource rng) =>
            s.PitchNumber >= 2 ? new PitchTacticsDirective(StealAttempt: StartType.Normal) : null;
    }

    private static MatchProgression Make(ulong seed) =>
        new(Slow("A") with { Tactics = new StealFromSecondPitch() }, Slow("H"), new GameContext { CaptureTimelines = true, CapturePitches = true }, seed,
            new ScenarioStart { Inning = 3, IsTop = true, Outs = 2, OnFirst = true });

    [Fact]
    public void StoppedWindowIndexMatchesAdvancePitch()
    {
        var found = 0;
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var prog = Make(seed);
            var guard = 0;
            while (!prog.IsFinished && guard++ < 40)
            {
                prog.AdvanceUntilInningEnd();
                if (!prog.IsAtPitchWindow || prog.CurrentAtBat is not { } at) continue;
                found++;
                // 同じ窓（回・表裏・確定打席数）まで AdvancePitch だけで進めた値と比べる。
                var byPitch = Make(seed);
                var g2 = 0;
                while (g2++ < 2000 && byPitch.AdvancePitch() != AdvancePitchResult.Finished
                       && !(byPitch.IsAtPitchWindow && byPitch.CurrentAtBat is { } b
                            && (b.Inning, b.IsTop) == (at.Inning, at.IsTop)
                            && byPitch.Save().ConfirmedPlateAppearances == prog.Save().ConfirmedPlateAppearances)) { }
                Assert.Equal(byPitch.PendingPitchIndex, prog.PendingPitchIndex);
                Assert.Equal(byPitch.Save().ConfirmedPitchesInCurrentPa, prog.Save().ConfirmedPitchesInCurrentPa);
            }
        }
        Assert.True(found > 0, "Pitch 窓で止まる場面が一度も無い");
    }

    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 20, ArmStrength = 80, Fielding = 50, Catching = 50, Steal = 20,
    };

    private static Team Slow(string name)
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
