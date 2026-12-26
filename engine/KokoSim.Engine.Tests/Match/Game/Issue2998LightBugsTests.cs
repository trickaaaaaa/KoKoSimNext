using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>全コードレビュー（2026-12-25）の軽い指摘 #2998 の再現テスト。</summary>
public sealed class Issue2998LightBugsTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();

    private static HomePlayContext Fly(double distanceM, double fieldedAt, int arm)
        => new(Field,
            new HomePlaySituation(new Vector3D(0, 0, distanceM), fieldedAt, new Player { ArmStrength = arm }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.9, DefenseDepth.Normal, IsFly: true);

    // ── 1. 二塁走者の三塁の勝負で送球を使ったら、一塁走者は勝負なしで二塁へ ──
    [Fact]
    public void FlyTagUp_R1R2_AfterThirdBaseThrow_FirstRunnerAdvancesWithoutAThrow()
    {
        var rng = new Xoshiro256Random(21);
        var checkedCases = 0;
        for (var i = 0; i < 6000; i++)
        {
            var r1 = new Player { Speed = 50 };
            var r2 = new Player { Speed = 50 };
            var bases = new BaseState { First = r1, Second = r2 };
            var (_, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: true, Fly(118, 4.6, 50));
            var m2 = moves.FirstOrDefault(m => ReferenceEquals(m.Runner, r2) && m is { FromBase: 2, ToBase: 3 });
            var m1 = moves.FirstOrDefault(m => ReferenceEquals(m.Runner, r1) && m is { FromBase: 1, ToBase: 2 });
            if (m2 is null || m2.Out || m1 is null) continue; // 二塁走者が三塁で勝負してセーフ、かつ一塁走者も走った場面だけ
            checkedCases++;
            Assert.False(m1.Out, "三塁へ投げた球で、同じ打球の一塁走者も二塁で刺された");
            Assert.Equal(0, extraOuts);
            Assert.Null(m1.ThrowScatter);
        }
        Assert.True(checkedCases >= 5, $"場面が少なすぎる: {checkedCases}");
    }

    // ── 2. 重盗で三塁走者が走っているなら、本塁を刺せる見込みを低く見積もり、併殺を取る ──
    [Fact]
    public void OneOut_InfieldIn_R1R3_ThirdRunnerOnTheSteal_PrefersTheDoublePlayOverAHopelessHomeThrow()
    {
        double DoublePlayRate(bool r3Running)
        {
            var rng = new Xoshiro256Random(2998);
            var home = new HomePlayContext(Field,
                new HomePlaySituation(new Vector3D(8, 0, 28), 1.3, new Player { ArmStrength = 50 }.ToFielder().ThrowSpeedMps),
                new TacticsCoefficients(), 0.5, DefenseDepth.In, IsFly: false, BatterToFirstSeconds: 4.3, FielderRole: FieldPosition.SecondBase);
            int dp = 0, n = 1500;
            for (var i = 0; i < n; i++)
            {
                var bases = new BaseState { First = new Player { Speed = 50 }, Third = new Player { Speed = 50 } };
                var (_, extra, _, safe, _, _) = BaserunningModel.ApplyDetailed(
                    bases, PlateAppearanceResult.InPlayOut, new Player { Speed = 50 }, 1, C, rng, collectMoves: true, home,
                    r3StealBreak: r3Running);
                if (1 + extra + (safe ? 0 : 1) >= 3) dp++;
            }
            return (double)dp / n;
        }
        var running = DoublePlayRate(true);
        var holding = DoublePlayRate(false);
        Assert.True(running > holding + 0.1, $"走っている三塁走者を刺せる前提で併殺を捨てている（走る {running:P0} / 走らない {holding:P0}）");
    }

    // ── 5. エンドラン空振りの二塁の判定も、一塁手がベースに付いている分（バントシフトのときだけ付かない）を入れる ──
    [Fact]
    public void HitAndRunSwingingMiss_HeldFirstBaseman_ChangesTheCaughtRate_ByBuntShift()
    {
        double CaughtRate(bool buntShift)
        {
            var ctx = new GameContext { CaptureTimelines = true, CapturePitches = true };
            ctx = ctx with { Baserunning = ctx.Baserunning with { StealHeldAtFirstLeadReductionM = 1.0 } };
            int caught = 0, tried = 0;
            for (ulong seed = 1; seed <= 1500; seed++)
            {
                var prog = new MatchProgression(SlowTeam("A", true), SlowTeam("H", true), ctx, seed,
                    new ScenarioStart { Inning = 3, IsTop = true, Outs = 0, OnFirst = true });
                if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
                prog.SetOffensiveSign(true, OffensiveSign.HitAndRun);
                prog.SetPitchDefenseOverride(true, null, null, buntShift: buntShift);
                prog.AdvancePitch();
                var lp = prog.LastPitch;
                if (lp is null || lp.Pitch.Kind != PitchKind.SwingingStrike || !lp.RunnerStarted(1)) continue;
                tried++;
                if (lp.Outs >= 1 && !lp.BaseFirst && !lp.BaseSecond) caught++;
            }
            Assert.True(tried >= 20, $"エンドランの空振りが少なすぎる（{tried}件）");
            return (double)caught / tried;
        }
        var held = CaughtRate(false);     // 一塁手がベースに付いている＝リードが縮む（今回 1m）→刺されやすい
        var shifted = CaughtRate(true);   // バントシフト＝付いていない
        Assert.True(held > shifted + 0.03, $"一塁手が付いていても二塁の判定が変わらない（付く {held:P0} / シフト {shifted:P0}）");
    }

    // ── 4. 申告敬遠で、重ねていた守備の1球指示は次の打者に持ち越さない ──
    [Fact]
    public void IntentionalWalk_DropsThePendingPitchDefenseOverride()
    {
        var prog = new MatchProgression(TraceTeam("A"), TraceTeam("H"), new GameContext(), 5UL);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());           // 先頭打者の頭の窓
        prog.SetPitchDefenseOverride(offenseIsAway: true, PitchPolicy.KeepLow, null, DefenseDepth.Deep, DefenseDepth.Deep, buntShift: true);
        Assert.True(prog.HasPendingPitchDefenseOverride(true));
        prog.SetIntentionalWalk(teamIsAway: false);
        Assert.Equal(AdvancePitchResult.PlateAppearance, prog.AdvancePitch()); // 敬遠で打席終了
        Assert.False(prog.HasPendingPitchDefenseOverride(true), "投げなかった球の守備指示が次の打者へ残っている");
    }

    // ── 6. 捕手が走者を刺した球では、振り逃げも暴投・捕逸も起きない ──
    private static GameContext BatteryCtx(double wildPitch)
    {
        var ctx = new GameContext { CaptureTimelines = true, CapturePitches = true };
        return ctx with { Baserunning = ctx.Baserunning with
        {
            DropThirdStrikeReachProb = 1.0, DropThirdStrikeCatchingSlope = 0.0, BatteryMissLowY = 99.0,
            WildPitchProb = wildPitch, WildPitchControlSlope = 0.0, PassedBallProb = 0.0,
        } };
    }

    private static Team SlowTeam(string name, bool even = false)
    {
        Player Pos(FieldPosition pos) => new()
        {
            Position = pos, Contact = 30, Power = 50, LaunchTendency = 50, Discipline = 50,
            Speed = even ? 50 : 20, ArmStrength = even ? 50 : 80, Fielding = 50, Catching = 50, Steal = even ? 50 : 20,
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

    private static bool EndedByStrikeout(LivePitch? lp)
        => lp is { EndsPlateAppearance: true } && lp.Pitch.Kind is PitchKind.SwingingStrike or PitchKind.CalledStrike;

    [Fact]
    public void StealOfThird_RunnerCaught_BatterCannotReachOnDroppedThirdStrike()
    {
        var caught = 0;
        for (ulong seed = 1; seed <= 1500; seed++)
        {
            var prog = new MatchProgression(SlowTeam("A"), SlowTeam("H"), BatteryCtx(0.0), seed,
                new ScenarioStart { Inning = 3, IsTop = true, Outs = 0, OnSecond = true });
            var stole = false;
            AdvancePitchResult r;
            do
            {
                if (stole) break;
                if (prog.CurrentAtBat is { Strikes: 2 }) { prog.SetStealAttempt(true, StartType.Normal, StealTarget.Third); stole = true; }
                r = prog.AdvancePitch();
            } while (r == AdvancePitchResult.Pitch);
            var lp = prog.LastPitch;
            if (!stole || !EndedByStrikeout(lp) || lp!.BaseSecond || lp.BaseThird) continue; // 走者が盗塁死になった三振だけ
            caught++;
            Assert.Null(lp.DropThirdStrikePlay);
            Assert.False(lp.BaseFirst, $"seed {seed}: 走者を刺した球で打者が振り逃げで生きた");
        }
        Assert.True(caught >= 2, $"三盗死の三振が少なすぎる（{caught}件）");
    }

    [Fact]
    public void SqueezeRundown_StrikeoutWithRunnerOnThirdOnly_BatterCannotReachOnDroppedThirdStrike()
    {
        var rundowns = 0;
        for (ulong seed = 1; seed <= 3000; seed++)
        {
            var prog = new MatchProgression(SlowTeam("A"), SlowTeam("H"), BatteryCtx(0.0), seed,
                new ScenarioStart { Inning = 3, IsTop = true, Outs = 1, OnThird = true });
            var squeezed = false;
            AdvancePitchResult r;
            do
            {
                if (squeezed) break;
                if (prog.CurrentAtBat is { Strikes: 2 }) { prog.SetPitchBattingOverride(true, PitchBattingOverride.Squeeze); squeezed = true; }
                r = prog.AdvancePitch();
            } while (r == AdvancePitchResult.Pitch);
            var lp = prog.LastPitch;
            if (!squeezed || !EndedByStrikeout(lp) || lp!.SqueezeRundownPlay is null) continue;
            rundowns++;
            Assert.Null(lp.DropThirdStrikePlay);
            Assert.False(lp.BaseFirst, $"seed {seed}: 挟殺の球で打者が振り逃げで生きた");
        }
        Assert.True(rundowns >= 1, "スクイズ空振りの挟殺が一度も起きない");
    }

    [Fact]
    public void StealPlusSqueeze_BatteryMissOnTheSamePitch_ThirdRunnerIsNotAlsoRundowned()
    {
        var misses = 0;
        for (ulong seed = 1; seed <= 3000; seed++)
        {
            var prog = new MatchProgression(SlowTeam("A"), SlowTeam("H"), BatteryCtx(1.0), seed,
                new ScenarioStart { Inning = 3, IsTop = true, Outs = 0, OnFirst = true, OnThird = true });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(true, StartType.Normal, StealTarget.Second);
            prog.SetPitchBattingOverride(true, PitchBattingOverride.Squeeze);
            prog.AdvancePitch();
            var lp = prog.LastPitch;
            if (lp?.BatteryMissPlay is null) continue;
            misses++;
            Assert.Null(lp.SqueezeRundownPlay);
        }
        Assert.True(misses >= 1, "盗塁の球の後逸が一度も起きない");
    }

    // ── 7. 高速モードの勝率バー: タイブレークの回の頭は無死一・二塁 ──
    [Fact]
    public void LiveWinProbability_TieBreak_NextHalfStartsWithRunnersOnFirstAndSecond()
    {
        // 9回表が3アウトで終わった直後（同点・延長10回からタイブレーク）。10回表の頭の表と同じ値になる。
        var last = new PlayLogEntry(9, false, "打者", PlateAppearanceResult.InPlayOut, 0, OutsBefore: 2, OutsThisPa: 1);
        var viaLog = LiveWinProbability.HomeWinProbability(last, 2, 2, 9, 0.5, tieBreakStartInning: 10);
        var direct = LiveWinProbability.HomeWinProbability(2, 2, 10, true, 0, true, true, false, 9, 0.5, 10);
        Assert.Equal(direct, viaLog, 9);
        Assert.Equal(0.5, viaLog, 6); // 10回表の頭・同点は50%
    }

    [Fact]
    public void LiveWinProbability_TieBreak_BottomStartMatchesDirectRunnersOn()
    {
        var last = new PlayLogEntry(10, true, "打者", PlateAppearanceResult.InPlayOut, 0, OutsBefore: 2, OutsThisPa: 1);
        var viaLog = LiveWinProbability.HomeWinProbability(last, 2, 1, 9, 0.5, tieBreakStartInning: 10);
        var direct = LiveWinProbability.HomeWinProbability(2, 1, 10, false, 0, true, true, false, 9, 0.5, 10);
        Assert.Equal(direct, viaLog, 9);
        Assert.True(viaLog > 0.5);
    }

    [Fact]
    public void LiveWinProbability_NoTieBreak_IsUnchanged()
    {
        var last = new PlayLogEntry(9, false, "打者", PlateAppearanceResult.InPlayOut, 0, OutsBefore: 2, OutsThisPa: 1);
        Assert.Equal(
            LiveWinProbability.HomeWinProbability(2, 2, 10, true, 0, false, false, false),
            LiveWinProbability.HomeWinProbability(last, 2, 2), 9);
    }

    // ── 9. 打者が生きてアウトが増えなかった打席は出塁として数える ──
    private static Team TeamWith(IReadOnlyList<Player>? reserves = null)
    {
        var order = new List<Player>();
        var positions = new[]
        {
            FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
            FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
        };
        for (var i = 0; i < positions.Length; i++)
            order.Add(new Player { Name = "野手" + i, SourceId = 100 + i, Position = positions[i] });
        order.Add(new Player { Name = "先発", SourceId = 1, Position = FieldPosition.Pitcher });
        return new Team
        {
            Name = "A", BattingOrder = order, PitcherSlot = 8,
            Reserves = reserves ?? System.Array.Empty<Player>(),
        };
    }

    [Theory]
    [InlineData(PlateAppearanceResult.InPlayOut)]
    [InlineData(PlateAppearanceResult.Strikeout)]
    public void Rattled_BatterReachedWithoutAnOut_KeepsTheConsecutiveRunners(PlateAppearanceResult r)
    {
        var st = new TeamState(TeamWith());
        st.NotePitchingResult(PlateAppearanceResult.Single, 4, 0, 3);
        st.NotePitchingResult(PlateAppearanceResult.Walk, 4, 0, 3);
        st.NotePitchingResult(r, 4, 0, 3);   // 野選の全員セーフ・振り逃げ＝アウトは増えていない
        Assert.False(st.PitcherRattled);
        st.NotePitchingResult(PlateAppearanceResult.Single, 4, 0, 3);
        Assert.True(st.PitcherRattled, "4人続けて塁に出たのに動揺しない");
    }

    [Fact]
    public void Rattled_OutRecordedInThePa_BreaksTheStreak()
    {
        var st = new TeamState(TeamWith());
        st.NotePitchingResult(PlateAppearanceResult.Single, 4, 0, 3);
        st.NotePitchingResult(PlateAppearanceResult.Walk, 4, 0, 3);
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 4, 1, 3);
        st.NotePitchingResult(PlateAppearanceResult.Single, 4, 0, 3);
        Assert.False(st.PitcherRattled);
    }

    // ── 8. 登板順は実際に投げた投手の並びから出す ──
    [Fact]
    public void ReliefOrder_PinchHitForStarterThenRelieve_ReliefIsSecond()
    {
        var reliever = new Player { Name = "救援", SourceId = 2, Position = FieldPosition.Pitcher };
        var pinch = new Player { Name = "代打", SourceId = 3, Position = FieldPosition.Pitcher };
        var st = new TeamState(TeamWith(new[] { reliever, pinch }));
        Assert.Equal(1, st.LivePitcherLine().ReliefOrder);
        st.RecordPitching(st.CurrentPitcher, PlateAppearanceResult.Single, 0, 0, 5);
        Assert.Equal(1, st.LivePitcherLine().ReliefOrder);
        Assert.All(st.LiveReservePitchers(), x => Assert.Equal(2, x.ReliefOrder));

        st.RecordPitching(st.CurrentPitcher, PlateAppearanceResult.InPlayOut, 0, 1, 5);
        for (var i = 0; i < 8; i++) st.NextBatter();            // 先発の打順の手前まで
        Assert.True(st.PinchHitNext(pinch));                    // 先発に代打
        Assert.True(st.TakeMoundFromPinchHitter());             // 次の守りの頭でマウンドへ（1球も投げない）
        Assert.Equal(2, st.LivePitcherLine().ReliefOrder);      // 先発の次＝2番手
        Assert.True(st.ChangePitcherTo(reliever));
        Assert.Equal(2, st.LivePitcherLine().ReliefOrder);      // 実際に投げた投手の人数＋1（代打の選手は未登板）
    }

    [Fact]
    public void ReliefOrder_StarterMovedToFieldAndBack_StaysFirst_OrdinaryReliefCountsUp()
    {
        var r2 = new Player { Name = "救援2", SourceId = 2, Position = FieldPosition.Pitcher };
        var r3 = new Player { Name = "救援3", SourceId = 3, Position = FieldPosition.Pitcher };
        var st = new TeamState(TeamWith(new[] { r2, r3 }));
        st.RecordPitching(st.CurrentPitcher, PlateAppearanceResult.Single, 0, 0, 5);
        Assert.True(st.ChangePitcherTo(r2));
        st.RecordPitching(st.CurrentPitcher, PlateAppearanceResult.Single, 0, 0, 5);
        Assert.Equal(2, st.LivePitcherLine().ReliefOrder);
        Assert.True(st.ChangePitcherTo(r3));
        st.RecordPitching(st.CurrentPitcher, PlateAppearanceResult.Single, 0, 0, 5);
        Assert.Equal(3, st.LivePitcherLine().ReliefOrder);
    }

    // ── 3. トレースの打席の rbi は打点（ボックススコアと一致） ──
    [Fact]
    public void Trace_PlateAppearanceRbi_MatchesBoxScoreRbi()
    {
        var mismatches = new List<ulong>();
        var gamesWithRunsNotRbi = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var sink = new KokoSim.Engine.Tests.Debugging.RecordingTraceSink();
            var result = GameEngine.Play(TraceTeam("A"), TraceTeam("H"),
                new GameContext { CaptureTrace = true, TraceSink = sink }, new Xoshiro256Random(seed));
            var traceRbi = sink.PlateAppearances.Sum(t => t.Rbi);
            var boxRbi = result.AwayBatting.Sum(b => b.Rbi) + result.HomeBatting.Sum(b => b.Rbi);
            if (traceRbi != boxRbi) mismatches.Add(seed);
            if (result.Log.Sum(e => e.RunsScored) != boxRbi) gamesWithRunsNotRbi++;
        }
        Assert.True(gamesWithRunsNotRbi >= 3, $"得点≠打点の試合が少なすぎて検査にならない: {gamesWithRunsNotRbi}");
        Assert.True(mismatches.Count == 0, "トレースの rbi がボックススコアの打点とずれる: " + string.Join(",", mismatches));
    }

    private static Team TraceTeam(string name)
    {
        var order = new List<Player>();
        foreach (var pos in new[]
        {
            FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
            FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
        })
            order.Add(new Player { Name = name + pos, Position = pos });
        order.Add(new Player { Name = name + "P", Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage });
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }
}
