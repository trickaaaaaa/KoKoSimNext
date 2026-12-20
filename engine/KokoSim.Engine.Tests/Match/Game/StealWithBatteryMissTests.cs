using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 盗塁した球が暴投・捕逸になったとき（issue #2421）。逸らした捕手は塁へ投げられない＝盗塁死も重盗も起きず、
/// 走者は盗塁の1つ＋後逸の1つ進む。絵は時間の戻らない1本にまとまる。
/// </summary>
public sealed class StealWithBatteryMissTests
{
    private const int Seeds = 60;

    public static IEnumerable<object[]> Cases() =>
        from caught in new[] { false, true }
        from outs in new[] { 0, 2 }
        from c in new[] { (First: true, Third: false), (First: true, Third: true), (First: false, Third: false) }
        select new object[] { c.First, c.Third, outs, caught };

    /// <param name="first">true＝一塁走者の二盗（<paramref name="third"/> なら一・三塁）、false＝二塁走者の三盗。</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public void MissedPitch_CancelsTheStealRace_AndRunnersMoveOnce(bool first, bool third, int outs, bool slowRunners)
    {
        var target = first ? StealTarget.Second : StealTarget.Third;
        var start = new ScenarioStart { Inning = 3, IsTop = true, Outs = outs, OnFirst = first, OnSecond = !first, OnThird = third };
        // 重盗を必ず仕掛けさせ、二重得点が無いことも見る。
        var ctx = new GameContext { CaptureTimelines = true, CapturePitches = true };
        ctx = ctx with { Baserunning = ctx.Baserunning with
        {
            DoubleStealThirdBreakProb = 1.0, WildPitchProb = 1.0, WildPitchControlSlope = 0.0, PassedBallProb = 0.0, BatteryMissLowY = 99.0,
        } };
        var seen = 0;
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            var prog = new MatchProgression(Team("A", slowRunners), Team("H", slowRunners), ctx, seed, start);
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, target);
            prog.AdvancePitch();
            if (prog.LastPitch is not { BatteryMissPlay: { } play } thrown || thrown.EndsPlateAppearance) continue;
            seen++;

            Assert.Null(thrown.StealPlay);
            Assert.Equal(outs, thrown.Outs);
            Assert.False(thrown.BaseFirst);
            Assert.False(thrown.BaseSecond);
            Assert.Equal(first, thrown.BaseThird);                          // 二盗→三塁、三盗→生還
            Assert.Equal(first && !third ? 0 : 1, thrown.AwayScore);        // 三塁走者（三盗なら本人）の1点だけ

            var log = Assert.Single(prog.BuildResult().StealLog);
            Assert.True(log.Success);
            Assert.Equal(target, log.Target);
            Assert.Equal(thrown.PitchNumberInPa, log.PitchNumber);          // 企図した球そのものの番号

            AssertOneContinuousPlay(play, first);
        }
        Assert.True(seen > 5, $"盗塁と後逸が重なった球が少なすぎる（{seen}件）");
    }

    private static void AssertOneContinuousPlay(PlaybackPlay play, bool stealOfSecond)
    {
        Assert.Equal("暴投・捕逸", play.Result);
        var ball = play.Ball.Cast<EndpointBallSegment>().ToList();
        Assert.Equal(BallSegmentKind.Pitch, ball[0].Kind);
        Assert.Equal(BallSegmentKind.Roll, ball[1].Kind);                   // 捕手に届いた球がそのまま転がる
        Assert.Equal(ball[0].T1, ball[1].T0, 6);
        for (var i = 1; i < ball.Count; i++) Assert.True(ball[i].T0 >= ball[i - 1].T1 - 1e-6, "球の時刻が戻っている");
        Assert.DoesNotContain(play.Judgements, j => j.Kind == JudgementKind.Out);

        // 盗塁した走者は投球と同時に走り、狙った塁で止まらずに次の塁まで行く。
        var stealer = play.Runners.Single(r => r.Label == (stealOfSecond ? "走二" : "走三"));
        Assert.Equal(2, stealer.Segs.Count);
        Assert.Equal(0.0, stealer.Segs[0].T0, 6);
        Assert.Equal(stealer.Segs[0].T1, stealer.Segs[1].T0, 6);
        Assert.True(stealer.Segs[1].T1 > stealer.Segs[1].T0);
        Assert.All(play.Runners, r => Assert.All(r.Segs, s => Assert.False(s.OutAtEnd)));

        // 走者が走り着くまで場面が続く（球が先に止まると画面が打席へ戻ってしまう）。
        var lastArrival = play.Runners.Max(r => r.Segs.Max(s => s.T1));
        Assert.True(ball.Max(b => b.T1) >= lastArrival - 1e-6, "走者が着く前に球が止まっている");
        Assert.True(CameraPlanBuilder.WideStartTime(play) > lastArrival, "走者が着く前に場面が閉じる");
        // 盗塁した走者の向かう塁へ、球が先に着いてセーフに見えることがない。
        var end = stealer.Segs[1];
        foreach (var t in ball.Where(b => b.Kind == BallSegmentKind.Throw))
            if (t.At(t.T1 - t.T0) is var p && System.Math.Abs(p.X - end.To.X) + System.Math.Abs(p.Y - end.To.Y) < 2.0)
                Assert.True(t.T1 > end.T1, $"球 {t.T1:F2}s が走者 {end.T1:F2}s より先に着いている");
    }

    /// <summary>盗塁で空いた一塁へ、打者は振り逃げできない（投球の時点で一塁が埋まっていた・2アウト前）。</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]   // 盗塁死で2アウトになっても、投球の時点は1アウト
    public void StealOnTheThirdStrike_DoesNotOpenFirstForTheBatter(int outs, bool slowRunners)
    {
        var ctx = new GameContext { CaptureTimelines = true, CapturePitches = true };
        ctx = ctx with { Baserunning = ctx.Baserunning with
        {
            DropThirdStrikeReachProb = 1.0, DropThirdStrikeCatchingSlope = 0.0, BatteryMissLowY = 99.0, WildPitchProb = 0.0, PassedBallProb = 0.0,
        } };
        var strikeouts = 0;
        for (ulong seed = 1; seed <= 600; seed++)
        {
            var prog = new MatchProgression(Team("A", slowRunners), Team("H", slowRunners), ctx, seed,
                new ScenarioStart { Inning = 3, IsTop = true, Outs = outs, OnFirst = true });
            AdvancePitchResult r;
            do
            {
                if (prog.CurrentAtBat is { Strikes: 2 }) prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Second);
                r = prog.AdvancePitch();
            } while (r == AdvancePitchResult.Pitch);
            if (prog.LastPitch is not { EndsPlateAppearance: true, StealPlay: not null } last
                || last.Pitch.Kind is not (PitchKind.SwingingStrike or PitchKind.CalledStrike)) continue;
            strikeouts++;
            Assert.Null(last.DropThirdStrikePlay);
        }
        Assert.True(strikeouts > 3, $"盗塁した球での三振が少なすぎる（{strikeouts}件）");
    }

    private static Team Team(string name, bool slow)
    {
        Player Pos(FieldPosition pos) => new()
        {
            Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
            Speed = slow ? 20 : 80, Steal = slow ? 20 : 80, ArmStrength = slow ? 80 : 30, Fielding = 50, Catching = 50,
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
