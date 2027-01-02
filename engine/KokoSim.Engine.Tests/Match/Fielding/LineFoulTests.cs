using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// ファウルの見せ方（issue #3675・表示専用）: 線から5度以内は守備ビューで行方まで見せ、バックネットに直接当たる球は網の裏から見せる。
/// </summary>
public class LineFoulTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly Aerodynamics Aero = new();
    private static readonly FieldingCoefficients Coeff = new();
    private static readonly IReadOnlyList<Fielder> Fielders = Field.StandardAlignment().ToArray();

    private static BattedBall Ball(double kmh, double launch, double bearing) => new() { ExitVelocityMps = kmh / 3.6, LaunchAngleDeg = launch, BearingDeg = bearing };

    private static PlayTimeline Build(BattedBall b, bool displayOnly = false, bool first = false, PitchStartRunners fullCount = default)
        => TimelineBuilder.BuildFoulFlight(b, Aero, Coeff, Field, first, false, false,
            displayOnly ? null : FoulView.Chase(b, Field, Aero, Fielders, Coeff) ?? FoulView.LineChase(b, Field, Aero, Fielders, Coeff), displayOnly, fullCount);

    private static PlayTimeline Forced(ForcedOutcome kind) => Build(ForcedFoulBall.For(kind, Field, Aero, Fielders, Coeff)!);

    [Theory]
    [InlineData(130, -3, -46.5, FoulViewKind.LineFoul)]
    [InlineData(130, -3, 49.5, FoulViewKind.LineFoul)]
    [InlineData(150, 5, 48, FoulViewKind.LineFoul)]     // 低いライナー
    [InlineData(130, -3, 51, FoulViewKind.None)]        // 5度より外は対決ビューのまま
    [InlineData(70, -8, 47, FoulViewKind.None)]         // ボテボテ
    [InlineData(133, 24, -47.5, FoulViewKind.ChasedFly)] // 外野の線ぎわへのフライ（間に合わなくても見せる）
    [InlineData(133, 24, -60, FoulViewKind.None)]
    public void FoulsWithinFiveDegreesOfTheLine_GoToTheFieldView(double kmh, double launch, double bearing, FoulViewKind expected)
        => Assert.Equal(expected, Build(Ball(kmh, launch, bearing)).FoulView);

    /// <summary>表示専用の打球（物理を持たないファウル）は、線ぎわの扱いにしない。</summary>
    [Fact]
    public void DisplayOnlyBalls_StayInTheDuelView() => Assert.Equal(FoulViewKind.None, Build(Ball(130, -3, -46.5), displayOnly: true).FoulView);

    [Theory]
    [InlineData(ForcedOutcome.LineFoulThird)]
    [InlineData(ForcedOutcome.LineFoulFirst)]
    public void TheCallComesAfterTheBallPassesTheBag_AndTheBallNeverTouchesFairGround(ForcedOutcome kind)
    {
        var t = Forced(kind); var play = PlayTimelineAdapter.ToPlaybackPlay(t);
        var passed = double.NaN;
        for (var s = TimelineBuilder.ContactAt; s < t.Duration; s += 0.01)
        {
            if (PlaybackEvaluator.BallAt(play, s) is not { } b) continue;
            Assert.True(Math.Abs(b.X) >= b.Y - 0.05, $"球がフェアの側を通った（{s:F2}秒 {b.X:F1},{b.Y:F1}）");
            if (double.IsNaN(passed) && Math.Sqrt(b.X * b.X + b.Y * b.Y) >= Field.BaseDistanceM) passed = s;
        }
        var call = Assert.Single(t.Judgements);
        Assert.Equal(JudgementKind.Foul, call.Kind);
        Assert.InRange(call.T - passed, 0.1, 0.4);
        // 守備ビューは最初の字幕の時刻から始まる＝当たった直後に1つ置く（判定まで飛ぶと、行方を見せずに「ファール」が出る）
        Assert.InRange(t.Captions[0].T - TimelineBuilder.ContactAt, 0.0, 0.05);
    }

    [Fact]
    public void TheCornerInfielderChases_ThenWalksBack_AtHumanSpeed()
    {
        var checkedBalls = 0;
        foreach (var bearing in new[] { -46.2, -47.5, -49.5, 46.2, 47.5, 49.5 })
            foreach (var kmh in new[] { 90, 110, 130, 150 })
            {
                var t = Build(Ball(kmh, -3, bearing)); if (t.FoulView != FoulViewKind.LineFoul) continue;
                checkedBalls++;
                var who = bearing < 0 ? FieldPosition.ThirdBase : FieldPosition.FirstBase;
                Assert.All(t.Moves, m => Assert.Equal(who, m.Role));
                var at = t.FielderStarts![who];
                foreach (var m in t.Moves)
                {
                    var d = Math.Sqrt(Math.Pow(m.To.X - at.X, 2) + Math.Pow(m.To.Z - at.Z, 2));
                    Assert.True(d / (m.T1 - m.T0) < 7.5, $"{kmh}km/h {bearing}度: 平均{d / (m.T1 - m.T0):F1}m/秒で走った");
                    Assert.True(m.T0 >= TimelineBuilder.ContactAt + 0.2, "打たれてすぐに動き出した");
                    at = m.To;
                }
                Assert.True(t.Moves.All(m => m.T1 <= t.Duration + 1e-9));
            }
        Assert.True(checkedBalls >= 16, $"調べられた打球が{checkedBalls}本しか無い");
    }

    /// <summary>低い打球は、ぎりぎり間に合わないときも「ファウルフライを追う」絵にしない（最初に弾んだ所へ走ってしまう）。</summary>
    [Fact]
    public void LowBallsAreNeverShownAsChasedFlies()
    {
        for (var bearing = 45.5; bearing <= 50; bearing += 0.5)
            for (var kmh = 80.0; kmh <= 160; kmh += 10)
                foreach (var side in new[] { -1, 1 }) Assert.Equal(FoulViewKind.LineFoul, Build(Ball(kmh, -4, side * bearing)).FoulView);
    }

    /// <summary>とても間に合わない外野手は、落ちた少し後で追うのをやめる（落下点まで走らせると、何秒も待たされる）。</summary>
    [Fact]
    public void AnOutfielderWhoIsFarTooLate_StopsSoonAfterTheBallLands()
    {
        var t = Forced(ForcedOutcome.LineFoulFly); Assert.Equal(FoulViewKind.ChasedFly, t.FoulView);
        var land = t.Ball.Single(b => b.Kind == BallSegmentKind.Flight); var move = Assert.Single(t.Moves);
        Assert.InRange(move.T1 - land.T1, 0.0, 0.5);
        Assert.True(Math.Abs(move.To.X - land.To.X) + Math.Abs(move.To.Z - land.To.Z) > 1.0, "落下点に着いてしまっている");
    }

    [Fact]
    public void ABallFouledStraightBack_StopsAtTheNet_AndDrops()
    {
        var t = Forced(ForcedOutcome.BackstopFoul); Assert.Equal(FoulViewKind.Backstop, t.FoulView);
        var hit = t.BackstopHit!.Value; var play = PlayTimelineAdapter.ToPlaybackPlay(t);
        Assert.Equal(Field.BackstopM, Math.Sqrt(hit.At.X * hit.At.X + hit.At.Z * hit.At.Z), 0.05);
        PlaybackBall At(double s) => PlaybackEvaluator.BallAt(play, s)!.Value;
        Assert.Equal(hit.HeightM, At(hit.T - 1e-6).H, 0.01); Assert.Equal(hit.HeightM, At(hit.T + 1e-6).H, 0.01);   // 当たる所で跳ばない
        Assert.True(At(hit.T + 0.3).H < hit.HeightM - 0.3, "網に当たっても落ちない");
        for (var s = hit.T; s < t.Duration; s += 0.02) Assert.True(Math.Sqrt(Math.Pow(At(s).X, 2) + Math.Pow(At(s).Y, 2)) <= Field.BackstopM + 0.05, "網を突き抜けた");
        Assert.Empty(t.Moves);   // 捕手は追わない（オーナー指摘 2027-01-02）
    }

    [Theory]
    [InlineData(83, 23, 172, FoulViewKind.Backstop)]
    [InlineData(83, 45, 172, FoulViewKind.None)]   // 網の上を越える
    [InlineData(83, 23, 130, FoulViewKind.None)]   // 横へそれる
    public void OnlyBallsThatHitTheNetDirectly_UseTheBackstopView(double kmh, double launch, double bearing, FoulViewKind expected)
    {
        Assert.Equal(expected, Build(Ball(kmh, launch, bearing)).FoulView);
        Assert.Equal(expected, Build(Ball(kmh, launch, bearing), displayOnly: true).FoulView);   // 物理を持たないファウルも同じに見せる
    }

    /// <summary>2アウト・フルカウントで走り出した走者は、この2種類のファウルでも止まって戻る（#3567 と同じ）。</summary>
    [Theory]
    [InlineData(ForcedOutcome.LineFoulThird)]
    [InlineData(ForcedOutcome.BackstopFoul)]
    public void RunnersGoingOnTheFullCount_StopAndWalkBack(ForcedOutcome kind)
    {
        var t = Build(ForcedFoulBall.For(kind, Field, Aero, Fielders, Coeff)!, first: true, fullCount: new PitchStartRunners(true, false, false));
        Assert.Contains(t.Runners, r => r.Label == "走一" && r.WalkBack);
        Assert.Single(Build(ForcedFoulBall.For(kind, Field, Aero, Fielders, Coeff)!, first: true).Runners, r => r.Label == "走一");
    }

    /// <summary>1試合に出る数（両チームの合計）。くどくならない範囲に収まっているか。</summary>
    [Fact]
    public void AGameShowsAFewOfEach()
    {
        const int games = 60; int line = 0, net = 0;
        for (var i = 0; i < games; i++)
        {
            var rng = new Xoshiro256Random(0x3675UL + (ulong)i); var ctx = new GameContext { CaptureTimelines = true, CapturePitches = true };
            var p = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng.Fork(1)), StrengthTeamFactory.Create(50, "B", rng.Fork(2)), ctx, rng.Fork(3));
            while (p.Advance())
                foreach (var q in p.PlayLog[^1].PitchLog ?? [])
                {
                    if (q.Kind != PitchKind.Foul) continue;
                    var view = PitchTokenFactory.From(q, ctx, false, false, false).FoulFlight!.FoulView;
                    if (view == FoulViewKind.LineFoul) line++; else if (view == FoulViewKind.Backstop) net++;
                }
        }
        Assert.InRange(line / (double)games, 0.8, 2.6);
        Assert.InRange(net / (double)games, 0.8, 2.6);
    }
}
