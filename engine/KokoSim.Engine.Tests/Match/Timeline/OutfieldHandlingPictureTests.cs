using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 外野の処理の絵と判定の食い違い4つ（issue #2404・表示専用）。送球は捕った点から出る／フェンス際でも球に届いてから弾く／
/// トンネルで抜けた球を外野手が弾いたところも描く／「頭を越えた」はファンブルの遅れを数えない。
/// </summary>
public sealed class OutfieldHandlingPictureTests
{
    private readonly ITestOutputHelper _out;
    public OutfieldHandlingPictureTests(ITestOutputHelper output) => _out = output;

    private static readonly FieldGeometry Field = new();
    private const double ContactAt = TimelineBuilder.ContactAt;

    private static FieldingCoefficients Coeff(double fumbleDelay, double tunnel = 0.0) => new()
    {
        OutfieldFumbleBaseProb = fumbleDelay > 0.0 ? 1000.0 : 0.0, ErrorMinProb = 0.0, ErrorMaxProb = 1.0,
        ErrorBaseProb = tunnel, ThrowErrorBaseProb = 0.0, FlyErrorBaseProb = 0.0,
        OutfieldFumbleDelayMeanSeconds = 1000.0, OutfieldFumbleDelayMaxFactor = fumbleDelay / 1000.0,
    };

    private static FieldingPlay Hit(FieldingCoefficients c, double exit, double launch, double bearing, ulong seed = 777)
        => FieldingResolver.ResolveDetailed(
            new BattedBall { ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing },
            Field, new Aerodynamics(), BatterAttributes.LeagueAverage, Field.StandardAlignment(), c, new Xoshiro256Random(seed));

    private static PlayTimeline Build(FieldingPlay p) => TimelineBuilder.BuildBattedBall(
        p, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(p));

    private static double Dist(TimelinePoint a, TimelinePoint b)
        => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static IEnumerable<(FieldingPlay Play, string Where)> FenceHits(double fumbleDelay)
    {
        for (var bearing = -42.0; bearing <= 42.0; bearing += 4.0)
            foreach (var launch in new[] { 10.0, 14.0, 18.0, 22.0 })
                foreach (var exit in new[] { 40.0, 43.0, 45.0, 47.0 })
                {
                    var p = Hit(Coeff(fumbleDelay), exit, launch, bearing);
                    if (p.Carom is null || p.Result == BattedBallResult.HomeRun) continue;
                    yield return (p, $"遅れ{fumbleDelay} 方位{bearing} 角度{launch} 初速{exit}");
                }
    }

    /// <summary>① 跳ね返りを捕った点から投げる（二塁・三塁・本塁のどれへも）。到達の時刻は判定のまま。</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(1.2)]
    public void ThrowAfterCarom_StartsWhereTheBallWasPickedUp(double fumbleDelay)
    {
        var n = 0;
        foreach (var (p, where) in FenceHits(fumbleDelay))
        {
            var tl = Build(p);
            foreach (var thrown in new[]
                     {
                         TimelineBuilder.AppendOutfieldReturnThrow(tl, p, Field, "second", 0.0),
                         TimelineBuilder.AppendOutfieldReturnThrow(tl, p, Field, "third", 0.0),
                         TimelineBuilder.AppendBackHomeThrows(tl, p, Field, 20.0, runnerOut: false),
                     })
            {
                var th = thrown.Ball.First(b => b.Kind == BallSegmentKind.Throw);
                var held = thrown.Ball.Where(b => b.Kind is not (BallSegmentKind.Throw or BallSegmentKind.Pitch)).OrderBy(b => b.T1).Last();
                Assert.True(Dist(th.From, held.To) < 1e-6, $"{where}: 捕った点から {Dist(th.From, held.To):F2}m 離れて投げ始める");
                Assert.True(th.T0 >= held.T1 - 1e-6, $"{where}: 捕る前に投げた");
                n++;
            }
        }
        Assert.True(n > 30, $"前提: {n}本");
    }

    /// <summary>弾かない同じ打球で、捕る瞬間に体が球からどれだけ離れているか。</summary>
    private static double CleanGap(FieldingPlay p)
    {
        var tl = Build(p);
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var t = tl.Ball.Where(b => b.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce).Max(b => b.T1);
        var f = PlaybackEvaluator.FielderAt(play, p.FielderRole!.Value, t).Pos;
        var b = PlaybackEvaluator.BallAt(play, t)!.Value;
        return Dist(new TimelinePoint(f.X, f.Y), new TimelinePoint(b.X, b.Y));
    }

    /// <summary>
    /// ② フェンス際のファンブルも、手の届くところ（3D が捕り手にする 2.5m 以内）まで来てから弾く（弾いた瞬間・拾い直しの両方）。
    /// 弾いてからの遅れがごく短いと、判定の投げ出しまでに脚が届かないことがある。そのときも、弾かない同じ打球の離れに、
    /// 拾い上げの 0.2 秒で走れる距離を足したより遠くならない。
    /// </summary>
    [Theory]
    [InlineData(0.05)]
    [InlineData(0.4)]
    [InlineData(1.2)]
    [InlineData(3.0)]
    public void FumbleAtTheFence_HappensWithinReach(double fumbleDelay)
    {
        var worst = 0.0;
        var n = 0;
        var late = 0;
        var clean = FenceHits(0.0).ToDictionary(x => x.Where[x.Where.IndexOf(' ')..], x => x.Play);
        foreach (var (p, where) in FenceHits(fumbleDelay))
        {
            if (p.ErrorKind != FieldingErrorKind.Fumble) continue;
            n++;
            var reach = 2.5;
            if (fumbleDelay < 1.0 && clean.TryGetValue(where[where.IndexOf(' ')..], out var c)) reach = Math.Max(reach, CleanGap(c) + 2.0);
            var tl = Build(p);
            var at = tl.OutfieldFumbleAt!.Value;
            var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
            foreach (var t in tl.Ball.Where(b => b.Kind == BallSegmentKind.Roll && b.T1 >= at - 1e-6).Select(b => b.T1))
            {
                var f = PlaybackEvaluator.FielderAt(play, p.FielderRole!.Value, t).Pos;
                var b = PlaybackEvaluator.BallAt(play, t)!.Value;
                var d = Dist(new TimelinePoint(f.X, f.Y), new TimelinePoint(b.X, b.Y));
                worst = Math.Max(worst, d);
                if (d > 2.5) late++;
                Assert.True(d <= reach, $"{where}: t={t:F2} に球から {d:F2}m");
            }
            // 「！」は弾いた瞬間に合わせる
            Assert.Equal(at, Assert.Single(tl.Judgements, j => j.Kind == JudgementKind.Error).T, 6);
        }
        _out.WriteLine($"遅れ{fumbleDelay}: {n}本・最大 {worst:F2}m・2.5m 超 {late}");
        Assert.True(n > 5, $"前提: {n}本");
    }

    /// <summary>③ トンネルで抜けた球を外野手が弾いたら、弾いたところも描く（失策の記録はトンネルの1つのまま）。</summary>
    [Fact]
    public void TunnelThenFumble_DrawsTheFumbleToo()
    {
        var n = 0;
        for (ulong seed = 1; seed <= 160; seed++)
            foreach (var bearing in new[] { -30.0, -24.0, -18.0, -12.0, 10.0, 16.0, 22.0, 28.0 })
            {
                var p = Hit(Coeff(1.2, tunnel: 1.0), 36.0 + seed % 8, -1.0, bearing, seed);
                if (p.ErrorKind != FieldingErrorKind.Tunnel || p.OutfieldFumbleAtSeconds is not { } fumbled) continue;
                n++;
                Assert.True(fumbled < p.FieldedAtSeconds!.Value);
                var tl = Build(p);
                var at = ContactAt + fumbled;
                Assert.Equal(at, tl.OutfieldFumbleAt!.Value, 6);
                Assert.True(PlayTimelineAdapter.ToPlaybackPlay(tl).Fumbled);
                var roll = tl.Ball.Where(b => b.Kind == BallSegmentKind.Roll && b.T0 < at - 1e-6).OrderBy(b => b.T1).Last();
                Assert.Equal(at, roll.T1, 6);   // 抜けた球は弾く時刻に外野手へ届く（拾い直しの時刻まで引き延ばさない）
                Assert.Contains(tl.Ball, b => b.FromRole == p.FielderRole && Math.Abs(b.T0 - at) < 1e-6);
                // 「エラー」は抜かれた内野手の1つだけ
                var err = Assert.Single(tl.Judgements, j => j.Kind == JudgementKind.Error);
                Assert.Equal(ContactAt + p.ErrorAtSeconds!.Value, err.T, 6);
            }
        Assert.True(n > 5, $"前提: {n}本");
    }

    /// <summary>④ 「頭を越えた」は球に追いついた時刻で見る＝ファンブルの遅れでは付かない。</summary>
    [Fact]
    public void FumbleDelay_DoesNotMakeItOverTheHead()
    {
        var fielders = Field.StandardAlignment();
        var n = 0;
        for (var bearing = -40.0; bearing <= 40.0; bearing += 5.0)
            for (var exit = 34.0; exit <= 46.0; exit += 1.0)
                foreach (var launch in new[] { 12.0, 16.0, 20.0, 24.0 })
                {
                    var clean = Hit(Coeff(0.0), exit, launch, bearing);
                    var fumbled = Hit(Coeff(3.0), exit, launch, bearing);
                    if (fumbled.ErrorKind != FieldingErrorKind.Fumble || !clean.Result.IsHitForTest() || !fumbled.Result.IsHitForTest()) continue;
                    n++;
                    Assert.Equal(TimelineBuilder.IsOverTheHead(clean, fielders), TimelineBuilder.IsOverTheHead(fumbled, fielders));
                }
        Assert.True(n > 20, $"前提: {n}本");
    }
}

internal static class BattedBallResultTestExtensions
{
    public static bool IsHitForTest(this BattedBallResult r)
        => r is BattedBallResult.Single or BattedBallResult.Double or BattedBallResult.Triple;
}
