using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>issue #2957: 打席の途中で継投したとき、交代までの球数・疲労・週の球数は前の投手へ確定する。</summary>
public class MidPaReliefPitchesTests
{
    private static Team MakeTeam()
    {
        var slots = new[]
        {
            FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
            FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
        };
        var order = slots.Select((pos, i) => new Player { Name = "A" + i, Position = pos, SourceId = 100 + i }).ToList();
        var pit = new PitcherAttributes { MaxVelocityKmh = 135, Control = 50, StaminaPitches = 140, PitchRank = 50 };
        order.Add(new Player { Name = "AP", Position = FieldPosition.Pitcher, SourceId = 109, Pitching = pit });
        var reliever = new Player { Name = "AR", Position = FieldPosition.Pitcher, SourceId = 110, Pitching = pit };
        return new Team { Name = "A", BattingOrder = order, PitcherSlot = 8, Reserves = TeamReserves.Merge(new[] { reliever }, System.Array.Empty<Player>()) };
    }

    [Fact]
    public void CommitMidPaPitches_GoesToOutgoing_AndNewPitcherStartsFromZero()
    {
        var state = new TeamState(MakeTeam());
        var starter = state.CurrentPitcher;
        state.AddPitches(10);
        Assert.True(state.ChangePitcherTo(state.AvailablePitcherCandidates[0]));
        var reliever = state.CurrentPitcher;
        Assert.Equal(0, state.PitchesThrown);
        var fatigueBefore = state.FatiguePitches;

        state.CommitMidPaPitches(starter, 6, 7.5);

        // 新投手の球数・疲労は動かない。前の投手は週の球数にも6球が載る（成績の行も同じ）。
        Assert.Equal(0, state.PitchesThrown);
        Assert.Equal(fatigueBefore, state.FatiguePitches);
        Assert.Equal(6, state.WeeklyPitchesFor(starter));
        Assert.Equal(0, state.WeeklyPitchesFor(reliever));
        Assert.Equal(6, state.TodayPitchingOf(starter)!.Pitches);
    }

    // 疲労（ギアの倍率込み）の分け方: 前の投手には交代までの倍率込みの値が載り、新投手は0のまま。
    [Fact]
    public void CommitMidPaPitches_SplitsGearWeightedFatigue_StarterGetsOwnShare()
    {
        var state = new TeamState(MakeTeam());
        var starter = state.CurrentPitcher;
        state.AddPitchesWithFatigue(10, 12.0);   // 打席前に投げた分（飛ばす気味の倍率込み）
        Assert.True(state.ChangePitcherTo(state.AvailablePitcherCandidates[0]));
        state.CommitMidPaPitches(starter, 6, 9.0);   // この打席で交代までに投げた6球（倍率1.5）
        Assert.Equal(0, state.PitchesThrown);
        Assert.Equal(0.0, state.FatiguePitches, 6);
        // 新投手の残りの球だけが新投手へ積まれる
        state.AddPitchesWithFatigue(3, 3.0);
        Assert.Equal(3, state.PitchesThrown);
        Assert.Equal(3.0, state.FatiguePitches, 6);
        Assert.Equal(6, state.WeeklyPitchesFor(starter));   // 登板記録に載るのはこの打席の6球（先の10球はテストでは記録していない）
    }

    // 前の投手が守備に回って再登板したとき、その打席の球数・疲労を含んだ値から始まる。
    [Fact]
    public void CommitMidPaPitches_ReturningPitcherResumesIncludingThatPaPitches()
    {
        var order = MakeTeam().BattingOrder.ToList();
        var swapIn = order[7] with { Pitching = new PitcherAttributes { MaxVelocityKmh = 130, Control = 50, StaminaPitches = 140, PitchRank = 50 } };
        order[7] = swapIn;
        var team = MakeTeam() with { BattingOrder = order };
        var state = new TeamState(team);
        state.NoteInning(5);
        var starter = state.CurrentPitcher;
        state.AddPitchesWithFatigue(10, 12.0);
        // 先発が右翼へ回り、右翼手がマウンドへ（投野交代）。打席の途中で起きた想定
        Assert.True(state.RelieveWith(state.CurrentLineup.First(p => p.Name == swapIn.Name), null, allowBenchBackfill: false));
        state.CommitMidPaPitches(starter, 6, 9.0);
        state.AddPitchesWithFatigue(2, 2.0);   // 右翼からの投手が残りの2球
        // 先発が戻る
        Assert.True(state.RelieveWith(state.CurrentLineup.First(p => p.Name == starter.Name), null, allowBenchBackfill: false));
        Assert.Equal(starter.Name, state.CurrentPitcher.Name);
        Assert.Equal(16, state.PitchesThrown);          // 10 + その打席の6
        Assert.Equal(21.0, state.FatiguePitches, 6);    // 12 + 9
    }

    // ===== エンジンを実際に進めて確かめる（交代の窓 → 束縛し直し → 打席の終わり）=====

    // 右翼手も投げられるチーム＝先発が右翼へ回り、後で再登板できる。
    private static Team TwoWayTeam(string prefix, int idBase)
    {
        var baseTeam = MakeTeam();
        var arm = new PitcherAttributes { MaxVelocityKmh = 130, Control = 50, StaminaPitches = 140, PitchRank = 50 };
        Player Rename(Player p) => p with { Name = prefix + p.Name, SourceId = idBase + p.SourceId };
        var order = baseTeam.BattingOrder.Select(Rename).ToList();
        order[7] = order[7] with { Pitching = arm };
        return baseTeam with
        {
            Name = prefix, BattingOrder = order,
            Reserves = TeamReserves.Merge(new[] { Rename(new Player { Name = "AR", Position = FieldPosition.Pitcher, SourceId = 110, Pitching = arm }) }, System.Array.Empty<Player>()),
        };
    }

    private static (GameProgress P, IEnumerator<GameStep> Steps) Start(ulong seed, ScenarioStart? scenario = null)
    {
        var p = GameEngine.NewProgress(TwoWayTeam("V", 1000), TwoWayTeam("H", 2000),
            new GameContext { CapturePitches = true }, new Xoshiro256Random(seed), scenarioStart: scenario);
        return (p, GameEngine.Steps(p).GetEnumerator());
    }

    /// <summary>最初の打席の途中で、<paramref name="thrown"/> 球投げ終えた采配窓まで進める。先に打席が終わったら false。</summary>
    private static bool ToWindowAfter(GameProgress p, IEnumerator<GameStep> steps, int thrown)
    {
        while (steps.MoveNext())
        {
            if (steps.Current.Kind != GameStepKind.Pitch) return false;
            if (p.LiveAtBat!.PitchNumberInPa - 1 == thrown) return true;
        }
        return false;
    }

    private static Player OnField(TeamState team, int sourceId) => team.CurrentLineup.First(x => x.SourceId == sourceId);

    // 決着した打席: 交代までの「飛ばす」の球は前の投手へ1.6倍で、残りの「抑える」の球は新投手へ0.7倍で付く。
    // 前の投手は右翼へ回って残り、再登板するとその打席の球数・疲労を含んだ値から始まる。
    [Fact]
    public void Engine_ResolvedPa_SplitsPitchesAndGearFatigue_AndReturningStarterResumes()
    {
        const int thrown = 3;
        var checkedGames = 0;
        for (ulong seed = 1; seed <= 200 && checkedGames < 5; seed++)
        {
            var (p, steps) = Start(seed);
            var home = p.Home;
            home.SetStandingDefense(null, PitcherGear.Push, null, null);
            if (!ToWindowAfter(p, steps, thrown)) continue;
            var starter = home.CurrentPitcher;
            var fatigueBefore = home.FatiguePitches;
            Assert.Equal(0, home.PitchesThrown);

            Assert.True(home.RelieveWith(OnField(home, 2107), null, allowBenchBackfill: false));
            home.SetStandingDefense(null, PitcherGear.Coast, null, null);
            var reliever = home.CurrentPitcher;
            while (steps.MoveNext() && steps.Current.Kind == GameStepKind.Pitch) { }
            Assert.Equal(GameStepKind.PlateAppearance, steps.Current.Kind);

            var rest = p.Log[^1].Pitches - thrown;
            if (rest <= 0) continue;
            checkedGames++;
            var c = p.Ctx.Pitching;
            Assert.Equal(rest, home.PitchesThrown);
            Assert.Equal(rest * c.GearCoastStaminaFactor, home.FatiguePitches, 9);
            Assert.Equal(thrown, home.WeeklyPitchesFor(starter));
            Assert.Equal(rest, home.WeeklyPitchesFor(reliever));
            Assert.Equal(p.TotalPitches, home.TodayPitchingOf(starter)!.Pitches + home.TodayPitchingOf(reliever)!.Pitches);

            Assert.True(home.RelieveWith(OnField(home, 2109), null, allowBenchBackfill: false));
            Assert.Equal(starter.Name, home.CurrentPitcher.Name);
            Assert.Equal(thrown, home.PitchesThrown);
            Assert.Equal(fatigueBefore + thrown * c.GearPushStaminaFactor, home.FatiguePitches, 9);
        }
        Assert.True(checkedGames >= 5, $"打席の途中で替えて決着した試合が足りない（{checkedGames}）");
    }

    // 同じ打席の中で前の投手が戻っても、2人の球数・疲労は投げた分のまま。
    [Fact]
    public void Engine_StarterReturnsWithinSamePa_EachKeepsOwnPitches()
    {
        var checkedGames = 0;
        for (ulong seed = 1; seed <= 400 && checkedGames < 5; seed++)
        {
            var (p, steps) = Start(seed);
            var home = p.Home;
            home.SetStandingDefense(null, PitcherGear.Normal, null, null);
            if (!ToWindowAfter(p, steps, 2)) continue;
            var starter = home.CurrentPitcher;
            Assert.True(home.RelieveWith(OnField(home, 2107), null, allowBenchBackfill: false));
            var reliever = home.CurrentPitcher;
            if (!ToWindowAfter(p, steps, 3)) continue;
            Assert.True(home.RelieveWith(OnField(home, 2109), null, allowBenchBackfill: false));
            while (steps.MoveNext() && steps.Current.Kind == GameStepKind.Pitch) { }
            var total = p.Log[^1].Pitches;
            if (total <= 3) continue;
            checkedGames++;
            Assert.Equal(1, home.TodayPitchingOf(reliever)!.Pitches);
            Assert.Equal(total - 1, home.TodayPitchingOf(starter)!.Pitches);
            Assert.Equal(total - 1, home.PitchesThrown);
            Assert.Equal(total - 1, home.FatiguePitches, 9);
        }
        Assert.True(checkedGames >= 5, $"同じ打席で戻した試合が足りない（{checkedGames}）");
    }

    private static void AssertUnresolvedSplit(GameProgress p, TeamState defense, Player starter, Player reliever, int thrown)
    {
        var rest = p.TotalPitches - thrown;
        Assert.True(rest > 0, "新投手が1球も投げていない");
        Assert.Equal(thrown, defense.TodayPitchingOf(starter)!.Pitches);
        Assert.Equal(rest, defense.TodayPitchingOf(reliever)!.Pitches);
        Assert.Equal(thrown, defense.WeeklyPitchesFor(starter));
        Assert.Equal(rest, defense.WeeklyPitchesFor(reliever));
        Assert.Equal(rest, defense.PitchesThrown);
        Assert.Equal(rest * p.Ctx.Pitching.GearCoastStaminaFactor, defense.FatiguePitches, 9);
        // 前の投手のスティントにも、交代までの「飛ばす」の疲労が載っている
        Assert.True(defense.RelieveWith(OnField(defense, starter.SourceId!.Value), null, allowBenchBackfill: false));
        Assert.Equal(thrown, defense.PitchesThrown);
        Assert.Equal(thrown * p.Ctx.Pitching.GearPushStaminaFactor, defense.FatiguePitches, 9);
    }

    // 未決着で終わる打席（サヨナラの暴投）: 打席の記録は残らないが、球数は投げた投手へ分かれる。
    [Fact]
    public void Engine_WalkoffWildPitchMidPa_SplitsPitches()
    {
        var scenario = new ScenarioStart { Inning = 9, IsTop = false, OnThird = true, AwayScore = 3, HomeScore = 3 };
        var checkedGames = 0;
        for (ulong seed = 1; seed <= 1000 && checkedGames < 5; seed++)
        {
            var (p, steps) = Start(seed, scenario);
            var away = p.Away;
            away.SetStandingDefense(null, PitcherGear.Push, null, null);
            p.ForceNext(ForcedOutcome.WildPitch);
            if (!ToWindowAfter(p, steps, 1)) continue;
            var starter = away.CurrentPitcher;
            Assert.True(away.RelieveWith(OnField(away, 1107), null, allowBenchBackfill: false));
            away.SetStandingDefense(null, PitcherGear.Coast, null, null);
            var reliever = away.CurrentPitcher;
            var resolved = false;
            while (!resolved && steps.MoveNext()) resolved = steps.Current.Kind == GameStepKind.PlateAppearance;
            if (resolved) continue;   // 打席が先に決着した
            checkedGames++;
            Assert.Equal(4, p.Home.Runs);
            Assert.Empty(p.Log);
            AssertUnresolvedSplit(p, away, starter, reliever, thrown: 1);
        }
        Assert.True(checkedGames >= 5, $"打席の途中のサヨナラが足りない（{checkedGames}）");
    }

    // 未決着で終わる打席（3アウト目の盗塁死）。
    [Fact]
    public void Engine_CaughtStealingEndsHalfMidPa_SplitsPitches()
    {
        var scenario = new ScenarioStart { Inning = 1, IsTop = true, Outs = 2, OnFirst = true };
        var checkedGames = 0;
        for (ulong seed = 1; seed <= 1000 && checkedGames < 5; seed++)
        {
            var (p, steps) = Start(seed, scenario);
            var home = p.Home;
            home.SetStandingDefense(null, PitcherGear.Push, null, null);
            if (!ToWindowAfter(p, steps, 2) || p.CurrentOuts > 2) continue;
            var starter = home.CurrentPitcher;
            Assert.True(home.RelieveWith(OnField(home, 2107), null, allowBenchBackfill: false));
            home.SetStandingDefense(null, PitcherGear.Coast, null, null);
            var reliever = home.CurrentPitcher;
            p.Away.SetPendingSteal(StartType.Normal, StealTarget.Second);
            var halfEnded = false;
            while (steps.MoveNext() && steps.Current.Kind == GameStepKind.Pitch)
                if (!steps.Current.IsTop) { halfEnded = true; break; }
            if (!halfEnded || p.Log.Count > 0) continue;   // セーフ・打席が先に決着した
            checkedGames++;
            AssertUnresolvedSplit(p, home, starter, reliever, thrown: 2);
        }
        Assert.True(checkedGames >= 5, $"盗塁死で終わった打席が足りない（{checkedGames}）");
    }
}
