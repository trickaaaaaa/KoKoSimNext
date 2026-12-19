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
/// 外野手のファンブルの絵（issue #2393・表示専用）。遅れた回収時刻まで球を1本で転がしていたので、球がゆっくり届き、
/// 外野手は棒立ちで待ち、球に触る前に「！」が出ていた。球は弾いた時刻に回収点へ届き、こぼれ、拾い直しは
/// 判定の回収時刻（<c>FieldedAtSeconds</c>）に回収点で終わる。
/// </summary>
public sealed class OutfieldFumblePictureTests
{
    private readonly ITestOutputHelper _out;
    public OutfieldFumblePictureTests(ITestOutputHelper output) => _out = output;

    private static readonly FieldGeometry Field = new();
    private const double ContactAt = TimelineBuilder.ContactAt;

    /// <summary>必ず弾かせ、遅れを <paramref name="delay"/> 秒に固定する（平均を大きくして上限で頭打ちにする）。</summary>
    private static FieldingCoefficients AlwaysFumble(double delay) => new()
    {
        OutfieldFumbleBaseProb = 1000.0, ErrorMinProb = 0.0, ErrorMaxProb = 1.0, ErrorBaseProb = 0.0, ThrowErrorBaseProb = 0.0,
        FlyErrorBaseProb = 0.0, OutfieldFumbleDelayMeanSeconds = 1000.0, OutfieldFumbleDelayMaxFactor = delay / 1000.0,
    };

    private static FieldingPlay Hit(FieldingCoefficients c, double exit, double launch, double bearing)
        => FieldingResolver.ResolveDetailed(
            new BattedBall { ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing },
            Field, new Aerodynamics(), BatterAttributes.LeagueAverage, Field.StandardAlignment(), c, new Xoshiro256Random(777));

    private static PlayTimeline Build(FieldingPlay p) => TimelineBuilder.BuildBattedBall(
        p, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(p));

    /// <summary>ゴロ・落ちたフライ・フェンスまで届く打球 × 遅れの長さ。ファンブルになった打球だけ返す。</summary>
    private static IEnumerable<(FieldingPlay Play, double Delay, string Where, Func<FieldingPlay> Clean)> Fumbles(params double[] delays)
    {
        foreach (var delay in delays)
            foreach (var bearing in new[] { -40.0, -28.0, -14.0, 0.0, 14.0, 28.0, 40.0 })
                foreach (var launch in new[] { -2.0, 2.0, 8.0, 14.0, 20.0 })
                    foreach (var exit in new[] { 30.0, 36.0, 42.0, 47.0 })
                    {
                        var p = Hit(AlwaysFumble(delay), exit, launch, bearing);
                        if (p.ErrorKind != FieldingErrorKind.Fumble) continue;
                        yield return (p, delay, $"遅れ{delay} 方位{bearing} 角度{launch} 初速{exit}",
                            () => Hit(AlwaysFumble(delay) with { OutfieldFumbleBaseProb = 0.0 }, exit, launch, bearing));
                    }
    }

    private static double Dist(TimelinePoint a, TimelinePoint b)
        => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static readonly double[] Delays = { 0.01, 0.1, 0.4, 0.8, 1.2, 2.0, 3.6 };

    [Fact]
    public void BallReachesTheOutfielderWhenHeFumbles_AndIsPickedUpAtTheJudgedTime()
    {
        int n = 0, grounders = 0, flies = 0, caroms = 0;
        foreach (var (p, _, where, _) in Fumbles(Delays))
        {
            n++;
            if (p.Carom is not null) caroms++; else if (p.IsFly) flies++; else grounders++;
            var tl = Build(p);
            var fumbleAt = tl.OutfieldFumbleAt!.Value;
            var fieldedAt = ContactAt + p.FieldedAtSeconds!.Value;
            if (p.Carom is null) Assert.Equal(ContactAt + p.ErrorAtSeconds!.Value, fumbleAt, 6);
            else
            {
                // フェンス際は体が届いてから弾く＝判定の時刻より後ろへずれることがある（issue #2404）。拾い直しは投げ出しに間に合わせる
                Assert.True(fumbleAt >= ContactAt + p.ErrorAtSeconds!.Value - 1e-6, where);
                fieldedAt = Math.Max(fieldedAt, tl.Ball.Max(b => b.T1));
                Assert.True(fieldedAt <= ExtraBaseResolver.ReadySeconds(ContactAt + p.FieldedAtSeconds!.Value, p.FielderFielding, new FieldingCoefficients()) + 1e-6, where);
            }
            // 跳ね返りは弾いた瞬間に球が居る点で会う（絵だけの回収点・判定はフェンス際のまま）
            var meet = p.Carom is { } k
                ? new TimelinePoint(k.PositionAt(p.ErrorAtSeconds.Value).X, k.PositionAt(p.ErrorAtSeconds.Value).Z)
                : new TimelinePoint(p.FieldedX!.Value, p.FieldedZ!.Value);

            // 球の到着＝弾いた時刻（それより前に弾いた時刻をまたぐ区間は無い）
            var arrive = tl.Ball.Where(b => b.Kind != BallSegmentKind.Pitch && b.T0 < fumbleAt - 1e-6).ToList();
            Assert.True(Math.Abs(arrive.Max(b => b.T1) - fumbleAt) < 1e-6, $"{where}: 球の到着 {arrive.Max(b => b.T1):F2} ≠ 弾いた時刻 {fumbleAt:F2}");
            Assert.True(Dist(arrive.OrderBy(b => b.T1).Last().To, meet) < 1e-6, $"{where}: 届いた点が回収点でない");
            // 「！」の基準が球の到着より先に来ない
            var err = Assert.Single(tl.Judgements, j => j.Kind == JudgementKind.Error);
            Assert.True(err.T >= arrive.Max(b => b.T1) - 1e-6, $"{where}: 球が届く前に「！」");

            // こぼれた球は回収点から始まり、区間は途切れず、拾い直しは判定の回収時刻に回収点で終わる
            var after = tl.Ball.Where(b => b.T0 >= fumbleAt - 1e-6).OrderBy(b => b.T0).ToList();
            Assert.NotEmpty(after);
            Assert.Equal(p.FielderRole, after[0].FromRole);
            Assert.Equal(fumbleAt, after[0].T0, 6);
            var at = meet;
            foreach (var b in after)
            {
                Assert.True(Dist(b.From, at) < 1e-6, $"{where}: 球が飛ぶ");
                at = b.To;
            }
            Assert.Equal(fieldedAt, after[^1].T1, 6);
            Assert.True(Dist(at, meet) < 1e-6, $"{where}: 拾い直しが回収点で終わらない");
        }
        _out.WriteLine($"件数 {n}（ゴロ {grounders}・落ちたフライ {flies}・フェンス {caroms}）");
        Assert.True(grounders > 20 && flies > 20 && caroms > 5, $"前提: ゴロ{grounders} フライ{flies} フェンス{caroms}");
    }

    [Fact]
    public void FumblingOutfielder_IsAtTheBall_AndNeverOutrunsHisLegs()
    {
        var cap = new FielderAttributes().SprintSpeedMps / (1.0 - PlaybackEvaluator.MoveRampFraction) + 1e-3;
        foreach (var (p, _, where, cleanHit) in Fumbles(Delays))
        {
            var tl = Build(p);
            var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
            Assert.True(play.Fumbled, where);
            var role = p.FielderRole!.Value;
            Assert.Equal(role, PlaybackEvaluator.ErrorFielderFromBall(play, tl.OutfieldFumbleAt!.Value));

            // 弾く瞬間・拾い上げる瞬間に、球が手の届くところにある（3D は 2.5m 以内の野手だけを捕り手にする）。
            // フェンス際は弾かない同じ打球でも体が離れて着くことがある＝それより離れないことを見る
            var clean = cleanHit();
            var cleanAt = ContactAt + clean.FieldedAtSeconds!.Value;
            var cleanPlay = PlayTimelineAdapter.ToPlaybackPlay(Build(clean));
            var cf = PlaybackEvaluator.FielderAt(cleanPlay, role, cleanAt).Pos;
            var cb = PlaybackEvaluator.BallAt(cleanPlay, cleanAt)!.Value;
            var reach = Math.Max(2.5, Dist(new TimelinePoint(cf.X, cf.Y), new TimelinePoint(cb.X, cb.Y)) + 1e-6);
            foreach (var b in tl.Ball.Where(b => b.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce && b.T1 >= tl.OutfieldFumbleAt!.Value - 1e-6))
            {
                var f = PlaybackEvaluator.FielderAt(play, role, b.T1).Pos;
                var d = Dist(new TimelinePoint(f.X, f.Y), b.To);
                Assert.True(d <= reach, $"{where}: t={b.T1:F2} に球から {d:F2}m");
            }

            var legs = tl.Moves.Where(m => m.Role == role).OrderBy(m => m.T0).ToList();
            for (var i = 1; i < legs.Count; i++)
                Assert.True(legs[i].T0 >= legs[i - 1].T1 - 1e-9, $"{where}: 移動が重なる");
            const double dt = 1.0 / 120.0;
            foreach (var m in legs)
                for (var t = m.T0; t <= m.T1; t += dt)
                {
                    var a = PlaybackEvaluator.FielderAt(play, role, t).Pos;
                    var c = PlaybackEvaluator.FielderAt(play, role, t + dt).Pos;
                    var v = Dist(new TimelinePoint(a.X, a.Y), new TimelinePoint(c.X, c.Y)) / dt;
                    Assert.True(v <= cap, $"{where}: t={t:F2} に {v:F2} m/s（上限 {cap:F2}）");
                }
        }
    }

    /// <summary>遅れが長いときは棒立ちで待たず、こぼれた球を追って拾い、回収点へ戻る。短いときは足元へ落とすだけ。</summary>
    [Fact]
    public void LongDelay_ChasesTheSpilledBall_ShortDelay_DropsItAtHisFeet()
    {
        foreach (var (p, delay, where, _) in Fumbles(0.4, 2.0).Where(x => x.Play.Carom is null && !x.Play.ReachedFence))
        {
            var spill = Build(p).Ball.First(b => b.T0 >= ContactAt + p.ErrorAtSeconds!.Value - 1e-6);
            var d = Dist(spill.From, spill.To);
            if (delay > 1.0) Assert.True(d >= 1.5 - 1e-6, $"{where}: こぼれ {d:F2}m");
            else Assert.True(d < 1e-6, $"{where}: こぼれ {d:F2}m");
        }
    }

    /// <summary>返球は拾い直した点から出る（フェンスの跳ね返り以外は判定の回収点。跳ね返りは OutfieldHandlingPictureTests）。走者ありの「走りながら掬う」もファンブルには掛けない。</summary>
    [Theory]
    [InlineData(0.01)]
    [InlineData(0.4)]
    [InlineData(2.0)]
    public void ReturnThrow_StartsFromThePickupPoint_AfterThePickup(double delay)
    {
        var n = 0;
        foreach (var (p, _, where, _) in Fumbles(delay))
        {
            var tl = TimelineBuilder.AppendOutfieldReturnThrow(Build(p), p, Field, "second", 0.0, runThrough: true);
            var th = tl.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Throw);
            if (th is null) continue;
            n++;
            Assert.Equal(p.FielderRole, th.FromRole);
            if (p.Carom is null)
                Assert.True(Dist(th.From, new TimelinePoint(p.FieldedX!.Value, p.FieldedZ!.Value)) < 1e-6, $"{where}: 返球の起点が動いた");
            Assert.True(th.T0 >= ContactAt + p.FieldedAtSeconds!.Value - 1e-6, $"{where}: 拾う前に投げた");
        }
        Assert.True(n > 10);
    }
}
