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

    /// <summary>両校が3球目以降（投げ終えた球数が2以上）に毎球盗塁を試みる試合（盗塁死で終わる半回が普通の試合よりずっと多い）。</summary>
    private static MatchProgression Stealing(ulong seed) =>
        new(Slow("A") with { Tactics = new StealFromThirdPitch() }, Slow("H") with { Tactics = new StealFromThirdPitch() },
            new GameContext { CapturePitches = true }, seed);

    /// <summary>1球ずつ進めて見えた半回（＝1回ずつ止まるべき半回）。</summary>
    private static List<(int Inning, bool IsTop)> HalvesByPitch(MatchProgression prog)
    {
        var halves = new SortedSet<(int, bool)>(Comparer<(int Inning, bool IsTop)>.Create(
            (a, b) => a.Inning != b.Inning ? a.Inning.CompareTo(b.Inning) : b.IsTop.CompareTo(a.IsTop)));
        while (true)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r == AdvancePitchResult.PlateAppearance) halves.Add((prog.Current!.Inning, prog.Current.IsTop));
            else if (prog.CurrentAtBat is { } at) halves.Add((at.Inning, at.IsTop));
        }
        return new List<(int, bool)>(halves);
    }

    /// <summary>
    /// 止まるたびに「いま終わった半回」を集めると、1球ずつ進めて見えた半回と順番まで一致する（飛ばしも重なりも無い）。
    /// 窓で止まったら、終わったのはその窓の1つ前の半回。
    /// </summary>
    [Fact]
    public void StopsOncePerHalfInning()
    {
        var stoppedAtWindow = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var expected = HalvesByPitch(Stealing(seed));
            var prog = Stealing(seed);
            var ended = new List<(int Inning, bool IsTop)>();
            while (!prog.IsFinished)
            {
                Assert.True(ended.Count < 100, $"seed {seed}: 半回が進まない");
                var last = prog.Current;
                prog.AdvanceUntilInningEnd();
                if (prog.IsAtPitchWindow)
                {
                    stoppedAtWindow++;
                    var at = prog.CurrentAtBat!;
                    ended.Add(at.IsTop ? (at.Inning - 1, false) : (at.Inning, true));
                }
                else if (prog.Current is { } cur && !ReferenceEquals(cur, last)) ended.Add((cur.Inning, cur.IsTop));
                // 最後の半回が打席を確定せずに終わった・サヨナラで終わったときは、終局だけが返る（Current は消える）。
                else if (prog.IsFinished && ended.Count < expected.Count) ended.Add(expected[^1]);
            }
            Assert.Equal(expected, ended);
        }
        Assert.True(stoppedAtWindow > 0, "打席を確定せずに終わる半回が1つも無い（この検査の前提が崩れた）");
    }

    [Fact]
    public void SwitchingToAdvancePitchKeepsTheResult()
    {
        for (ulong seed = 1; seed <= 6; seed++)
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

    /// <summary>3球目以降に毎球盗塁を試みる采配（PitchNumber は投げ終えた球数＝初球の前は0なので、2以上は3球目から。盗塁死を打席の途中＝読み飛ばす窓の後ろで起こす）。</summary>
    private sealed class StealFromThirdPitch : ITacticsBrain, IPitchTacticsBrain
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

    /// <summary>
    /// 打席の頭から AdvanceUntilInningEnd で盗塁死の半回を越えて止まったとき、止まった窓の番号が
    /// AdvancePitch で同じ窓まで進めた場合と一致する（読み飛ばした窓も数える。保存→復元でも同じ局面）。
    /// </summary>
    [Fact]
    public void StoppedWindowIndexMatchesAdvancePitch()
    {
        var found = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var prog = Stealing(seed);
            var byPitch = Stealing(seed);
            while (!prog.IsFinished)
            {
                prog.AdvanceUntilInningEnd();
                if (!prog.IsAtPitchWindow || prog.CurrentAtBat is not { } at) continue;
                found++;
                // 同じ窓（回・表裏・確定打席数）まで AdvancePitch だけで進めた値と比べる。
                while (byPitch.AdvancePitch() != AdvancePitchResult.Finished
                       && !(byPitch.IsAtPitchWindow && byPitch.CurrentAtBat is { } b
                            && (b.Inning, b.IsTop) == (at.Inning, at.IsTop)
                            && byPitch.ConfirmedPlateAppearances == prog.ConfirmedPlateAppearances)) { }
                Assert.False(byPitch.IsFinished, $"seed {seed}: 1球ずつ進めると同じ窓に着かない");
                Assert.Equal(byPitch.PendingPitchIndex, prog.PendingPitchIndex);
                Assert.Equal(byPitch.Save().ConfirmedPitchesInCurrentPa, prog.Save().ConfirmedPitchesInCurrentPa);
            }
        }
        Assert.True(found > 0, "Pitch 窓で止まる場面が一度も無い");
    }

    // ── 高速試合モードを解いたときに、窓で選んでいた1手を残すか消すか（IsStillAtWindow）──

    /// <summary>2死一塁の最初の窓で止まり、その球で必ず盗塁死になる試合（＝打席を確定せずに半回が終わる）。</summary>
    private static MatchProgression AtWindowBeforeCaughtStealing()
    {
        var p = new MatchProgression(Slow("A"), Slow("H"),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL,
            new ScenarioStart { Inning = 3, IsTop = true, Outs = 2, OnFirst = true });
        p.ForceNext(ForcedOutcome.StealCaught);
        Assert.Equal(AdvancePitchResult.Pitch, p.AdvancePitch());
        return p;
    }

    /// <summary>窓で高速に入って何も進まないうちに戻した＝同じ球のまま（選んでいた1手を残す）。</summary>
    [Fact]
    public void StillAtWindow_WhenNothingMoved()
    {
        var prog = AtWindowBeforeCaughtStealing();
        Assert.True(prog.IsStillAtWindow(prog.Position));
    }

    /// <summary>
    /// 盗塁死で半回が終わって次の半回の窓に止まった: 窓には居るが、選んでいた1手は別の打者のもの
    /// （PR #2850 の差し戻し。IsAtPitchWindow だけで決めると、前の打者への1手が次の打者へ押し込まれる）。
    /// </summary>
    [Fact]
    public void NotStillAtWindow_WhenStoppedAtTheNextHalfsWindow()
    {
        var prog = AtWindowBeforeCaughtStealing();
        var from = prog.Position;
        prog.AdvanceUntilInningEnd();
        Assert.True(prog.IsAtPitchWindow, "次の半回の窓で止まっていない（前提が崩れた）");
        Assert.False(prog.CurrentAtBat!.IsTop, "次の半回へ進んでいない（前提が崩れた）");
        Assert.False(prog.IsStillAtWindow(from));

        // そのまま何半回か進めても、最初に控えた窓へ「戻った」ことにはならない。
        for (var i = 0; i < 4 && !prog.IsFinished; i++)
        {
            prog.AdvanceUntilInningEnd();
            Assert.False(prog.IsStillAtWindow(from));
        }
    }

    /// <summary>打席の境界で止まっている＝窓を控えた打席はもう終わっている（進んでいなくても残さない）。</summary>
    [Fact]
    public void NotStillAtWindow_AtPlateAppearanceBoundary()
    {
        var prog = New(1UL);
        Assert.False(prog.IsStillAtWindow(prog.Position));
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());
        var from = prog.Position;
        prog.Advance();
        Assert.False(prog.IsStillAtWindow(from));
        Assert.False(prog.IsStillAtWindow(prog.Position));
    }

    /// <summary>高速中にタイムで交代の下書きを取り消しても（先頭から再生し直す）、同じ窓に居る扱いのまま。</summary>
    [Fact]
    public void StillAtWindow_AfterCancellingASubstitutionDraft()
    {
        var bench = Pos(FieldPosition.LeftField) with { Name = "控え" };
        var prog = new MatchProgression(
            Slow("A") with { Reserves = TeamReserves.Merge(System.Array.Empty<Player>(), new[] { bench }) }, Slow("H"),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        do Assert.NotEqual(AdvancePitchResult.Finished, prog.AdvancePitch());
        while (prog.CurrentAtBat is not { IsTop: true, PitchNumberInPa: > 1 } || !prog.IsAtPitchWindow);   // 打席の途中の窓
        var from = prog.Position;
        prog.BeginSubstitutionDraft();
        Assert.True(prog.PinchHitUpcoming(offenseIsAway: true, 0), "代打が入らない（前提が崩れた）");
        prog.CancelSubstitutionDraft();
        Assert.True(prog.IsStillAtWindow(from));
    }

    /// <summary>
    /// 前へシークしてから AdvanceUntilInningEnd で流しても、残っていた決定が元の位置で当たる（issue #2519 と同じ約束）。
    /// </summary>
    [Fact]
    public void SeekBackThenAdvanceUntilInningEnd_AppliesRemainingForcedOutcome()
    {
        static GameResult Run(bool seek)
        {
            var prog = New(21UL);
            prog.AdvancePa(10);
            prog.ForceNext(ForcedOutcome.HomeRun);
            prog.AdvancePa(4);
            if (seek) prog.SeekTo(3);
            while (!prog.IsFinished) prog.AdvanceUntilInningEnd();
            return prog.BuildResult();
        }

        Assert.Equal(GameResultDigest.Sha256Of(Run(false)), GameResultDigest.Sha256Of(Run(true)));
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
