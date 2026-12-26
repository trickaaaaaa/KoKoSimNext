using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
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
