using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 2アウト・フルカウントでは、詰まっている走者が投球と同時に自動で走る（issue #3567・オーナー指示 2026-12-31）。
/// </summary>
public sealed class FullCountStartTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();

    // ---- だれが・いつ走るか ----

    [Fact]
    public void OnlyForcedRunners_Go_OnlyWithTwoOutsAndAFullCount()
    {
        for (var bases = 0; bases < 8; bases++)
            for (var outs = 0; outs < 3; outs++)
                for (var balls = 0; balls < 4; balls++)
                    for (var strikes = 0; strikes < 3; strikes++)
                    {
                        bool f = (bases & 1) != 0, s = (bases & 2) != 0, t = (bases & 4) != 0;
                        var got = FullCountStart.Runners(outs, balls, strikes, f, s, t);
                        var on = outs == 2 && balls == 3 && strikes == 2;
                        Assert.Equal(on && f, got.First);
                        Assert.Equal(on && f && s, got.Second);
                        Assert.Equal(on && f && s && t, got.Third);
                    }
    }

    // ---- どれだけ早いか ----

    [Theory]
    [InlineData(20)]
    [InlineData(50)]
    [InlineData(90)]
    public void EarlyStart_ReachesSecondWhenAStealingRunnerWould(int speed)
    {
        var r = new Player { Speed = speed, Baserunning = speed, Steal = speed };
        var delay = FullCountStart.StartDelaySeconds(r, Field, C);
        Assert.InRange(delay, -1.6, -0.4);
        Assert.Equal(StealResolver.RunnerTimeSeconds(r, C) - C.PitcherQuickSeconds,
            HomePlayResolver.RunnerTimeSeconds(r, 1, 2, Field, C, delay), 9);
        // 投げ終わるまでが長い投手ほど、早く出られる
        Assert.True(FullCountStart.StartDelaySeconds(r, Field, C, pitcherQuickOffsetSeconds: 0.1) < delay);
    }

    // ---- 安打の進塁に効く ----

    private static HomePlayContext Hit(double x, double z, double fieldedAt) => new(Field,
        new HomePlaySituation(new Vector3D(x, 0, z), fieldedAt, new Player { ArmStrength = 50 }.ToFielder().ThrowSpeedMps),
        new TacticsCoefficients(), 0.5, DefenseDepth.Normal, IsFly: false);

    private static (int Scored, int AtThird, int Out) Play(PlateAppearanceResult result, HomePlayContext home, int from, bool early, int trials = 3000)
    {
        int scored = 0, third = 0, outs = 0; var rng = new Xoshiro256Random(77);
        for (var i = 0; i < trials; i++)
        {
            var me = new Player { Name = "走" };
            var bases = new BaseState { First = from == 1 ? me : new Player(), Second = from == 2 ? me : null };
            var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(bases, result, new Player(), 2, C, rng, collectMoves: true, home,
                pitchStart: early ? FullCountStart.Runners(2, 3, 2, true, from == 2, false) : default);
            var m = moves.Last(v => ReferenceEquals(v.Runner, me));
            if (m.Out) outs++; else if (m.ToBase == 4) scored++; else if (m.ToBase == 3) third++;
        }
        return (scored, third, outs);
    }

    [Fact]
    public void Single_RunnerOnFirst_ReachesThirdMoreOften()
    {
        var home = Hit(28, 66, 2.9);
        var normal = Play(PlateAppearanceResult.Single, home, 1, early: false);
        var early = Play(PlateAppearanceResult.Single, home, 1, early: true);
        Assert.True(early.AtThird > normal.AtThird + 300, $"三塁へ {normal.AtThird}→{early.AtThird}");
    }

    [Fact]
    public void Double_RunnerOnFirst_ScoresMoreOften()
    {
        var home = Hit(-30, 84, 4.6);
        var normal = Play(PlateAppearanceResult.Double, home, 1, early: false);
        var early = Play(PlateAppearanceResult.Double, home, 1, early: true);
        Assert.True(early.Scored > normal.Scored + 300, $"生還 {normal.Scored}→{early.Scored}");
    }

    [Fact]
    public void Single_RunnerOnSecond_ScoresMoreOften()
    {
        var home = Hit(0, 60, 2.4);
        var normal = Play(PlateAppearanceResult.Single, home, 2, early: false);
        var early = Play(PlateAppearanceResult.Single, home, 2, early: true);
        Assert.True(early.Scored > normal.Scored + 300, $"生還 {normal.Scored}→{early.Scored}");
    }

    /// <summary>どの当たりでも、絵の走者が同じだけ早く出る（判定に使った秒が走者の動きに載る）。</summary>
    [Theory]
    [InlineData(PlateAppearanceResult.Single)]
    [InlineData(PlateAppearanceResult.Double)]
    [InlineData(PlateAppearanceResult.Triple)]
    [InlineData(PlateAppearanceResult.HomeRun)]
    [InlineData(PlateAppearanceResult.ReachedOnError)]
    public void EveryRunnerMove_CarriesTheEarlyStart(PlateAppearanceResult result)
    {
        Player r1 = new() { Speed = 40 }, r2 = new() { Speed = 60 }, r3 = new() { Speed = 80 };
        for (var seed = 1UL; seed <= 60; seed++)
        {
            var bases = new BaseState { First = r1, Second = r2, Third = r3 };
            var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(bases, result, new Player(), 2, C, new Xoshiro256Random(seed),
                collectMoves: true, Hit(20, 62, 2.6), pitchStart: FullCountStart.Runners(2, 3, 2, true, true, true));
            foreach (var r in new[] { r1, r2, r3 })
            {
                var m = moves.First(v => ReferenceEquals(v.Runner, r));
                if (m.Out) Assert.True(m.ExtraStartDelaySeconds >= FullCountStart.StartDelaySeconds(r, Field, C) - 1e-9);   // 刺された走者は、送球に合わせた出遅れが足される
                else Assert.Equal(FullCountStart.StartDelaySeconds(r, Field, C), m.ExtraStartDelaySeconds, 9);
            }
        }
    }

    // ---- 絵 ----

    [Theory]
    [InlineData(50, 0.0)]
    [InlineData(99, 0.25)]   // 足が速く投手が遅い＝絵の頭より前に走り出している
    public void Timeline_RunnerIsAlreadyOnTheWayAtContact_AndArrivesOnTheSameClock(int speed, double quickOffset)
    {
        var r = new Player { Speed = speed, Baserunning = speed, Steal = speed };
        var delay = FullCountStart.StartDelaySeconds(r, Field, C, quickOffset);
        PlaybackRunner Draw(double d) => Assert.Single(PlayTimelineAdapter.ToPlaybackPlay(TimelineBuilder.AppendRunnerLegs(Empty(),
            new[] { new RunnerMove(r, 1, 3, false) { ExtraStartDelaySeconds = d } }, Field, C, new FieldingCoefficients())).Runners, x => x.Label == "走1");
        double FromFirst(PlaybackRunner p, double t) { var q = PlaybackEvaluator.RunnerAt(p, t)!.Value; return Math.Sqrt(Math.Pow(q.X - Field.FirstBase.X, 2) + Math.Pow(q.Y - Field.FirstBase.Z, 2)); }

        var early = Draw(delay); var normal = Draw(0.0);
        Assert.True(FromFirst(normal, TimelineBuilder.ContactAt) <= C.HomeLeadDistanceM + 1e-6);
        Assert.InRange(FromFirst(early, TimelineBuilder.ContactAt), 6.5, 16.0);
        var arrive = TimelineBuilder.ContactAt + HomePlayResolver.RunnerTimeSeconds(r, 1, 3, Field, C, delay);
        var end = PlaybackEvaluator.RunnerAt(early, arrive)!.Value;
        Assert.Equal(Field.ThirdBase.X, end.X, 3); Assert.Equal(Field.ThirdBase.Z, end.Y, 3);
        // 1コマで跳ばない
        for (var t = 0.0; t < arrive; t += 1.0 / 60)
        {
            var a = PlaybackEvaluator.RunnerAt(early, t)!.Value; var b = PlaybackEvaluator.RunnerAt(early, t + 1.0 / 60)!.Value;
            Assert.True(Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)) < 0.35, $"{t:F2}秒で跳んでいる");
        }
    }

    /// <summary>ファウルの再生では、走り出してから歩いて戻る（塁に立ったままだと「走った！」と食い違う）。走っていない走者は塁に立つ。</summary>
    [Fact]
    public void Foul_StartedRunnersGoAndWalkBack_OthersStayOnTheBase()
    {
        var ball = new BattedBall { ExitVelocityMps = 34.0, LaunchAngleDeg = 38.0, BearingDeg = 55.0 };
        var tl = TimelineBuilder.BuildFoulFlight(ball, new Aerodynamics(), new FieldingCoefficients(), Field, true, false, true,
            fullCount: FullCountStart.Runners(2, 3, 2, true, false, true), runners0: new TimelineBuilder.RunnersOnBase(new Player(), null, new Player()), baserunning: C);
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var first = Assert.Single(play.Runners, x => x.Label == "走一"); var third = Assert.Single(play.Runners, x => x.Label == "走三");
        double From(double t) { var q = PlaybackEvaluator.RunnerAt(first, t)!.Value; return Math.Sqrt(Math.Pow(q.X - Field.FirstBase.X, 2) + Math.Pow(q.Y - Field.FirstBase.Z, 2)); }
        Assert.Equal(C.HomeLeadDistanceM, From(0.0), 6);   // 投げる前にリードを取り終えている
        var far = Enumerable.Range(0, (int)(tl.Duration * 60)).Max(i => From(i / 60.0));
        Assert.InRange(far, 8.0, Field.BaseDistanceM + 0.01);
        Assert.True(From(tl.Duration) < far - 0.3, "ファウルのあと戻っていない");
        Assert.True(first.Segs[^1].WalkBack);
        var stay = PlaybackEvaluator.RunnerAt(third, tl.Duration)!.Value;
        Assert.Equal(Field.ThirdBase.X, stay.X, 6); Assert.Equal(Field.ThirdBase.Z, stay.Y, 6);
    }

    /// <summary>3アウト目のゴロでも、走っていた走者は先まで進んでいる（打った瞬間に走り出す走者より前にいる）。</summary>
    [Fact]
    public void FinalOut_StartedRunnersAreFurtherAlong()
    {
        Player r1 = new(), r2 = new(), r3 = new();
        var play = new FieldingPlay { Result = BattedBallResult.Out, IsFly = false, LandingX = -8, LandingZ = 40, ApexHeightM = 0.5, RangeM = 41, BearingDeg = -11, BatterToFirstSeconds = 4.3, HangTimeSeconds = 0.4, FieldedAtSeconds = 1.6 };
        var tl = Empty() with { Judgements = new[] { new JudgementEvent { Label = "打", T = 4.0, Kind = JudgementKind.Out } } };
        PlaybackPlay Draw(PitchStartRunners f) => PlayTimelineAdapter.ToPlaybackPlay(TimelineBuilder.AppendHeldRunners(tl, true, true, true, r1, r2, r3,
            Array.Empty<RunnerMove>(), Field, outsBefore: 2, play, C, endsInning: true, fullCount: f));
        var normal = Draw(default); var early = Draw(FullCountStart.Runners(2, 3, 2, true, true, true));
        foreach (var (label, from) in new[] { ("走一", Field.FirstBase), ("走二", Field.SecondBase), ("走三", Field.ThirdBase) })
        {
            double Gone(PlaybackPlay p) { var q = PlaybackEvaluator.RunnerAt(p.Runners.Single(x => x.Label == label), TimelineBuilder.ContactAt + 0.6)!.Value; return Math.Sqrt(Math.Pow(q.X - from.X, 2) + Math.Pow(q.Y - from.Z, 2)); }
            Assert.True(Gone(early) > Gone(normal) + 5.0, $"{label}: {Gone(normal):F1}m → {Gone(early):F1}m");
        }
    }

    private static PlayTimeline Empty() => new() { Result = "安打", ResolvedAt = 3.0, Ball = Array.Empty<BallSegment>(), Moves = Array.Empty<FielderMove>(), Runners = Array.Empty<RunnerLeg>(),
        Captions = Array.Empty<TimelineCaption>(), Judgements = Array.Empty<JudgementEvent>(), Duration = 8.0 };

    // ---- 試合の中で ----

    private static Player Pos(FieldPosition pos) => new() { Position = pos, Speed = 60 };

    private static Team Team(string name)
    {
        var order = new[] { FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop,
            FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField }.Select(Pos).ToList();
        order.Add(Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage });
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }

    /// <summary>試合を1球ずつ進め、「投げる前・投げた球・投げた後」を集める。</summary>
    private static IEnumerable<(LiveAtBat Before, LivePitch Pitch, LiveAtBat? After)> Pitches(int games)
    {
        for (var seed = 1UL; seed <= (ulong)games; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CaptureTimelines = true, CapturePitches = true }, seed);
            LiveAtBat? before = null; LivePitch? seen = null;
            while (true)
            {
                var r = prog.AdvancePitch(); var lp = prog.LastPitch; var isNew = lp is not null && !ReferenceEquals(lp, seen); seen = lp ?? seen;
                if (isNew && before is not null) yield return (before, lp!, r == AdvancePitchResult.Pitch ? prog.CurrentAtBat : null);
                if (r == AdvancePitchResult.Finished) break;
                if (r == AdvancePitchResult.Pitch) before = prog.CurrentAtBat;
            }
        }
    }

    [Fact]
    public void InGames_RunnersGoOnEveryFullCountPitch_AndComeBackOnFouls()
    {
        int full = 0, fouls = 0;
        foreach (var (b, p, after) in Pitches(40))
        {
            var want = FullCountStart.Runners(b.Outs, b.Balls, b.Strikes, b.BaseFirst, b.BaseSecond, b.BaseThird);
            Assert.Equal((want.First, want.Second, want.Third), (p.FullCountStarted.First, p.FullCountStarted.Second, p.FullCountStarted.Third));
            Assert.Equal(0, p.RunnersStarted);   // 「走った！」は出さない（采配を付けていない試合＝ほかに走る理由は無い）
            Assert.Null(p.StealPlay);
            if (!want.First) continue;
            full++;
            if (p.Pitch.Kind != PitchKind.Foul || after is null) continue;
            fouls++;
            Assert.Equal((b.BaseFirst, b.BaseSecond, b.BaseThird, b.Outs, b.AwayScore, b.HomeScore),
                (after.BaseFirst, after.BaseSecond, after.BaseThird, after.Outs, after.AwayScore, after.HomeScore));
        }
        Assert.True(full > 30, $"2アウト・フルカウントの球が少ない（{full}球）");
        Assert.True(fouls > 5, $"ファウルが少ない（{fouls}球）");
    }
}
