using KokoSim.Engine.Match.Timeline.Playback;
using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit.Abstractions;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 落とした飛球（安打になった飛球）の処理野手が、落下点へ着くのを<b>着地より後</b>にする（issue #1075・表示専用）。
/// 判定は捕球に使える時間を割り引いている（catch_reach_factor・フェンス際の減点）が、絵は野手が全力で着く時刻を
/// そのまま使っていたので、遅れた球でも「落ちる前に落下点へ入っているのに安打」の絵になっていた。
/// </summary>
public sealed class MissedFlyChaseTests
{
    private readonly ITestOutputHelper _out;
    public MissedFlyChaseTests(ITestOutputHelper o) { _out = o; }

    private static readonly FieldGeometry Field = new();

    private const double Hang = 4.5;
    private static double LandAt => TimelineBuilder.ContactAt + Hang;

    private static FieldingPlay MissedFly(double margin, double rollSeconds = 1.6) =>
        FieldingPlayFixtures.OutfieldHit(
            FieldPosition.CenterField, landingX: 10, landingZ: 82,
            fieldedAtSeconds: Hang + rollSeconds, fieldedX: 14, fieldedZ: 76,
            hangTimeSeconds: Hang, apexHeightM: 25, isFly: true)
        with { CatchMarginSeconds = margin };

    private static PlayTimeline Build(FieldingPlay play) =>
        TimelineBuilder.BuildBattedBall(
            play, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

    private static FielderMove[] Legs(PlayTimeline tl, FieldPosition role) =>
        tl.Moves.Where(m => m.Role == role).OrderBy(m => m.T0).ToArray();

    [Theory]
    [InlineData(-0.15)]
    [InlineData(-0.40)]
        public void ChaserReachesTheLandingSpot_AfterTheBallLands(double margin)
    {
        var tl = Build(MissedFly(margin));
        var legs = Legs(tl, FieldPosition.CenterField);

        Assert.Equal(2, legs.Length);   // ①落下点へ追う ②着地後に拾う点へ向かい直す
        var chase = legs[0];
        Assert.True(chase.T1 > LandAt + 0.05, $"落下点への到着 {chase.T1:F2}s が着地 {LandAt:F2}s より後でない");
        Assert.InRange(chase.To.X, 8.0, 11.0);   // 落下点（10, 82）のそば（体の分だけ手前で止まる）
        Assert.InRange(chase.To.Z, 80.0, 83.0);
        Assert.True(legs[1].T0 >= chase.T1 - 1e-9);   // 重ならない
    }

    [Fact]
    public void ArrivalDelayFollowsTheJudgedLateness()
    {
        var small = Legs(Build(MissedFly(-0.20)), FieldPosition.CenterField)[0].T1 - LandAt;
        var large = Legs(Build(MissedFly(-0.60)), FieldPosition.CenterField)[0].T1 - LandAt;
        Assert.InRange(small, 0.15, 0.25);
        Assert.InRange(large, 0.55, 0.65);
        Assert.True(large > small);
    }

    [Fact]
    public void LargeLateness_StillEndsTheChaseBeforeThePickup()
    {
        // フェンス際の減点（最大3s）で遅れが長く、拾う時刻の手前で頭打ちになる
        var play = MissedFly(-2.9, rollSeconds: 1.0);
        var legs = Legs(Build(play), FieldPosition.CenterField);
        var fieldedAt = TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value;

        Assert.Equal(2, legs.Length);
        Assert.True(legs[0].T1 > LandAt);
        Assert.True(legs[0].T1 <= fieldedAt - 0.12 + 1e-9);
        Assert.Equal(fieldedAt, legs[1].T1, 6);   // 拾う時刻は判定どおり
    }

    [Fact]
    public void NoLegIsFasterThanTheFielderCanRun()
    {
        var tl = Build(MissedFly(-0.40));
        var cf = Field.StandardAlignment().First(f => f.Position == FieldPosition.CenterField);
        var cap = Math.Max(4.0, cf.Attributes.SprintSpeedMps) * 1.001;
        var prev = new TimelinePoint(cf.Location.X, cf.Location.Z);
        foreach (var leg in Legs(tl, FieldPosition.CenterField))
        {
            var d = Math.Sqrt(Math.Pow(leg.To.X - prev.X, 2) + Math.Pow(leg.To.Z - prev.Z, 2));
            Assert.True(d / (leg.T1 - leg.T0) <= cap, $"{leg.Task} が {d / (leg.T1 - leg.T0):F2} m/s（上限 {cap:F2}）");
            prev = leg.To;
        }
    }

    [Fact]
    public void NoMargin_KeepsTheSingleLegPicture()
    {
        var legs = Legs(Build(MissedFly(-0.4) with { CatchMarginSeconds = null }), FieldPosition.CenterField);
        Assert.Single(legs);
    }

    [Fact]
    public void CaughtFly_IsUntouchedByTheMargin()
    {
        var caught = FieldingPlayFixtures.CaughtFly(FieldPosition.CenterField, landingX: 10, landingZ: 82, hangTimeSeconds: Hang);
        var a = Build(caught with { CatchMarginSeconds = 0.3 });
        var b = Build(caught with { CatchMarginSeconds = -0.3 });   // アウトなら遅れは絵に出さない
        Assert.Equal(a.Moves, b.Moves);
    }

    [Fact]
    public void CruiseOut_StartsAtCruiseSpeedAndStopsAtTheEnd()
    {
        // 巡航のまま入って最後だけ減速する（issue #1084）＝RunIn の鏡。始点の速さ＝RunIn の終点の速さ
        const double h = 1e-5;
        var ease = (double u) => KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.MoveEase(u, MoveProfile.CruiseOut);
        Assert.Equal(0.0, ease(0), 9);
        Assert.Equal(1.0, ease(1), 9);
        var peak = KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.CruiseOut);
        Assert.Equal(peak, (ease(h) - ease(0)) / h, 3);
        Assert.Equal(0.0, (ease(1) - ease(1 - h)) / h, 3);
        for (var u = 0.0; u < 1.0; u += 0.01) Assert.True(ease(u + 0.01) >= ease(u));
    }

    [Fact]
    public void PickedUpShortlyAfterTheLanding_OneLegArrivesWhenTheBallIsPickedUp()
    {
        // 判定の拾う時刻が着地の少し後: 拾う時刻より後へは動かせないので、拾う時刻ちょうどに着かせる
        // （落ちる前に着いて待っている絵にしない）
        var play = MissedFly(-0.5, 0.1) with { FieldedX = 10, FieldedZ = 82 };
        var legs = Legs(Build(play), FieldPosition.CenterField);
        Assert.Single(legs);
        Assert.Equal(LandAt + 0.1, legs[0].T1, 6);
    }

    [Fact]
    public void PickedUpAtTheLanding_BallHopsPastTheGloveAndIsScoopedOnTheRun()
    {
        // 判定の拾う時刻が着地の瞬間（issue #1084）: 1本で着地ちょうどに着かせると「落下点で待って捕った」絵になる。
        // 球を落下点から野手の側へ1つ弾ませ、野手は減速せずに弾んだ先で掬い、勢いのまま落下点まで運んで止まる
        var play = MissedFly(-0.25, 0.0) with { FieldedX = 10, FieldedZ = 82 };
        var tl = Build(play);
        var legs = Legs(tl, FieldPosition.CenterField);

        Assert.Equal(2, legs.Length);
        var (scoop, carry) = (legs[0], legs[1]);
        Assert.Equal(MoveProfile.RunIn, scoop.Profile);     // 落下点の手前で緩めない
        Assert.Equal(MoveProfile.RunOut, carry.Profile);    // 掬った勢いのまま運んで止まる
        Assert.Equal(LandAt + 0.25, scoop.T1, 6);           // 掬うのは着地＋判定の遅れ
        Assert.Equal(carry.T0, scoop.T1, 6);
        Assert.Equal(10.0, carry.To.X, 6);                  // 止まるのは判定の拾う点＝送球の起点
        Assert.Equal(82.0, carry.To.Z, 6);
        Assert.True(carry.T1 <= LandAt + 0.6 + 1e-9, $"運び終わり {carry.T1:F2}s が遅い");

        // 球は着地の瞬間から掬う点まで1つ弾む
        var hop = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Bounce);
        Assert.Equal(LandAt, hop.T0, 6);
        Assert.Equal(scoop.T1, hop.T1, 6);
        Assert.Equal(scoop.To, hop.To);
        Assert.Equal(10.0, hop.From.X, 6);
        Assert.Equal(82.0, hop.From.Z, 6);
    }

    private static double FenceM => Field.FenceDistance(0.0);

    /// <summary>落下点がフェンスの <paramref name="beforeFenceM"/>[m] 手前の、中堅への落とした飛球。</summary>
    private static FieldingPlay MissedFlyAtWall(double margin, double beforeFenceM, double rollSeconds)
    {
        var z = FenceM - beforeFenceM;
        return FieldingPlayFixtures.OutfieldHit(
                FieldPosition.CenterField, landingX: 0, landingZ: z,
                fieldedAtSeconds: Hang + rollSeconds, fieldedX: 0, fieldedZ: z - 0.5,
                hangTimeSeconds: Hang, apexHeightM: 25, isFly: true)
            with { CatchMarginSeconds = margin };
    }

    private static PlayTimeline BuildWithCoeff(FieldingPlay play) =>
        TimelineBuilder.BuildBattedBall(
            play, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(play),
            fieldingCoeff: new FieldingCoefficients());

    [Fact]
    public void WallSeek_RunsThenSlowsLongBeforeTheWall()
    {
        // フェンス際（issue #1084）: 加速→等速→台形より長い減速で終点に止まる＝壁を探して減速する
        const double h = 1e-5;
        Func<double, double> ease = u => KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.MoveEase(u, MoveProfile.WallSeek);
        Func<double, double> trap = u => KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.MoveEase(u, MoveProfile.Trapezoid);
        var peak = KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.PeakSpeedFactor(MoveProfile.WallSeek);
        Assert.Equal(0.0, ease(0), 9);
        Assert.Equal(1.0, ease(1), 9);
        Assert.Equal(0.0, (ease(h) - ease(0)) / h, 3);        // 止まった所から走り出す
        Assert.Equal(0.0, (ease(1) - ease(1 - h)) / h, 3);    // 終点では止まる
        Assert.Equal(peak, (ease(0.5 + h) - ease(0.5)) / h, 3);
        for (var u = 0.0; u < 1.0; u += 0.01) Assert.True(ease(u + 0.01) >= ease(u));
        // 終点の手前0.25の所では台形より遅い（もう緩めている）
        Assert.True((ease(0.80 + h) - ease(0.80)) / h < (trap(0.80 + h) - trap(0.80)) / h * 0.9);
    }

    [Fact]
    public void NearTheWall_ChaserSlowsIntoTheWall_AndStillArrivesAfterTheLanding()
    {
        var tl = BuildWithCoeff(MissedFlyAtWall(-0.35, beforeFenceM: 2.0, rollSeconds: 0.9));
        var legs = Legs(tl, FieldPosition.CenterField);

        Assert.Equal(MoveProfile.WallSeek, legs[0].Profile);
        Assert.True(legs[0].T1 > LandAt, $"壁際への到着 {legs[0].T1:F2}s が着地 {LandAt:F2}s より前");
        Assert.DoesNotContain(tl.Moves, m => m.Profile == MoveProfile.RunIn);
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Bounce);   // 走りながら掬う絵は壁際では出さない
        Assert.True(legs[0].To.Z < FenceM);   // 壁へ入り込まない
    }

    [Fact]
    public void NearTheWall_PickedUpAtTheLanding_LeapsShortAndPicksUpTheRebound()
    {
        // 着地の瞬間に拾う打球は、壁際で減速して着くと「落下点で待って捕ったのに安打」の絵になる（issue #3651）。
        // 壁のすぐ前では走りながら掬わず、跳んで届かずに跳ね返りを拾う（くわしくは OutfieldEffortTests）。
        // 守備位置から壁際までは約35m＝滞空 5.4 秒の打球で見る
        const double hang = 5.4;
        var tl = BuildWithCoeff(MissedFlyAtWall(-0.25, beforeFenceM: 2.0, rollSeconds: 0.0) with { HangTimeSeconds = hang, FieldedAtSeconds = hang });
        var leg = Assert.Single(Legs(tl, FieldPosition.CenterField));
        Assert.NotEqual(MoveProfile.RunIn, leg.Profile);
        Assert.Equal(FieldPosition.CenterField, tl.WallLeapBy);
        var landAt = TimelineBuilder.ContactAt + hang;
        Assert.True(leg.T1 >= landAt + 0.24, $"壁際への到着 {leg.T1:F2}s が着地 {landAt:F2}s とほぼ同じ");
    }

    [Fact]
    public void AwayFromTheWall_DoesNotSeekTheWall()
    {
        // ゾーン（10m）の外は壁を探す減速にしない
        var tl = BuildWithCoeff(MissedFlyAtWall(-0.35, beforeFenceM: 14.0, rollSeconds: 0.9));
        Assert.DoesNotContain(tl.Moves, m => m.Profile == MoveProfile.WallSeek);
    }

    [Fact]
    public void NearTheWall_NoLegIsFasterThanTheFielderCanRun()
    {
        var tl = BuildWithCoeff(MissedFlyAtWall(-0.35, beforeFenceM: 2.0, rollSeconds: 0.9));
        var cf = Field.StandardAlignment().First(f => f.Position == FieldPosition.CenterField);
        var cap = Math.Max(4.0, cf.Attributes.SprintSpeedMps) * 1.001;
        var prev = new TimelinePoint(cf.Location.X, cf.Location.Z);
        foreach (var leg in Legs(tl, FieldPosition.CenterField))
        {
            var d = Math.Sqrt(Math.Pow(leg.To.X - prev.X, 2) + Math.Pow(leg.To.Z - prev.Z, 2));
            Assert.True(d / (leg.T1 - leg.T0) <= cap, $"{leg.Task} が {d / (leg.T1 - leg.T0):F2} m/s（上限 {cap:F2}）");
            prev = leg.To;
        }
    }

    [Fact]
    public void CaughtFlyAtTheWall_IsUntouched()
    {
        // 捕れた飛球（アウト）はフェンス際でも1ビットも変えない
        var caught = FieldingPlayFixtures.CaughtFly(FieldPosition.CenterField, landingX: 0, landingZ: FenceM - 2.0, hangTimeSeconds: Hang);
        var tl = BuildWithCoeff(caught);
        Assert.DoesNotContain(tl.Moves, m => m.Profile == MoveProfile.WallSeek);
    }

    /// <summary>
    /// 母集団（40試合）: 落とした外野フライの安打のうち、処理野手が落下点へ着く時刻が着地より後になる割合。
    /// 直す前は遅れ −0.15〜−0.45s の球のほとんどが「落ちる前に着いている」絵だった。
    /// </summary>
    /// <para>同じ母集団で、フライ安打のうち「届かない」絵がどれだけ出るかの表も出す（issue #1084）:
    /// 弾ませて走りながら掬う（engine の弾みの区間）／届かない芝居（3D が追う向きで収録を選ぶ。捕球余裕 −0.5〜0s で
    /// 弾みが無いもの）／芝居なし（抜けた当たり）。</para>
    [Fact]
    public void RealGames_MissedFlyHits_ChaserArrivesAfterTheLanding()
    {
        int n = 0, twoStage = 0, after = 0, tight = 0, tightAfter = 0;
        int flyHits = 0, hop = 0, missAct = 0;
        // 試合は全員50のチーム同士の共有の試合群（issue #2174 案4）から取る。
        foreach (var log in AllFiftyTimelineGames.Games(40))
        {
            foreach (var e in log)
            {
                var tl = e.Timeline;
                if (tl is null) continue;
                if (e.Result is not (PlateAppearanceResult.Single or PlateAppearanceResult.Double or PlateAppearanceResult.Triple)) continue;
                var flight = tl.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Flight);
                if (flight is null) continue;
                flyHits++;
                var hopped = tl.Ball.Any(b => b.Kind == BallSegmentKind.Bounce && Math.Abs(b.T0 - flight.T1) < 1e-6);
                // 落ちて一度弾んだところをすぐ拾う（着地から0.35秒以内）のも同じ「弾ませて掬う」芝居（issue #3680 で、落ちた瞬間に拾う打球の多くがこちらへ移った）
                var scooped = tl.Ball.Where(b => b.Kind is BallSegmentKind.Roll && b.T0 >= flight.T1 - 1e-6).Select(b => b.T1).DefaultIfEmpty(double.MaxValue).Min() - flight.T1 <= 0.35;
                if (hopped || scooped) hop++;
                if (tl.CatchMarginSeconds is not { } m || m >= 0) continue;
                if (!hopped && !scooped && m > -0.5) missAct++;
                var landAt = flight.T1;
                n++;
                var fielderRole = tl.Moves.FirstOrDefault(x => x.Task == FielderTask.FieldBall)?.Role;
                if (fielderRole is null) continue;
                var legs = tl.Moves.Where(x => x.Role == fielderRole && x.Task is FielderTask.FieldBall or FielderTask.Chase)
                    .OrderBy(x => x.T0).ToList();
                var chase = legs[0];
                if (legs.Count >= 2) twoStage++;
                if (chase.T1 >= landAt - 1e-6) after++;
                if (m > -0.5) { tight++; if (chase.T1 >= landAt - 1e-6) tightAfter++; }
            }
        }
        _out.WriteLine($"落球安打 {n} 件・2段 {twoStage}・着地後に着く {after}・際どい(−0.5s以内) {tight}／うち着地後 {tightAfter}");
        double Pct(int k) => 100.0 * k / Math.Max(1, flyHits);
        _out.WriteLine($"フライ安打 {flyHits} 件: 弾ませて掬う {hop}（{Pct(hop):F1}%）・届かない芝居 {missAct}（{Pct(missAct):F1}%）"
                       + $"・芝居なし {flyHits - hop - missAct}（{Pct(flyHits - hop - missAct):F1}%）");
        // 表（2026-11-17・40試合）の帯。どちらかが消えたら芝居が死んでいる／増えすぎたら安っぽい
        Assert.InRange(Pct(hop), 3.0, 40.0);
        Assert.InRange(Pct(missAct), 3.0, 40.0);
        Assert.True(n >= 100, $"落球安打が {n} 件しか採れていない＝テストが空回り");
        Assert.True(tight >= 50, $"際どい落球が {tight} 件しか採れていない");
        Assert.Equal(n, after);                   // 落とした飛球で、落ちる前に落下点へ着いて待っている絵は無い
        Assert.Equal(tight, tightAfter);
        Assert.True(twoStage >= 100, $"追う→拾う直しの2段が {twoStage} 件しか出ていない");
    }

    /// <summary>ヒットを拾う瞬間、外野手の体は球の所にある（issue #3680）。以前は落下点まで追ってから戻る途中で、球から数m離れて拾う絵が
    /// 1試合に約0.8本あった。お見合いだけは、止まった所から拾いに行くので除く。</summary>
    [Fact]
    public void RealGames_OutfielderIsAtTheBall_WhenHePicksItUp()
    {
        int n = 0; var far = new List<string>();
        foreach (var e in AllFiftyTimelineGames.Plays(150))
        {
            if (e.Timeline is not { } tl || e.ErrorKind is not null || e.MixupBy is not null) continue;
            if (e.FieldedBy is not (FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField)) continue;
            if (e.Result is not (PlateAppearanceResult.Single or PlateAppearanceResult.Double or PlateAppearanceResult.Triple)) continue;
            if (tl.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Throw) is not { } back) continue;
            if (tl.Ball.Where(b => b.T1 <= back.T0 + 1e-6 && b.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce or BallSegmentKind.Flight)
                    .OrderBy(b => b.T1).LastOrDefault() is not { } last) continue;
            n++;
            var at = PlaybackEvaluator.FielderAt(PlayTimelineAdapter.ToPlaybackPlay(tl), e.FieldedBy.Value, last.T1).Pos;
            var d = Math.Sqrt((at.X - last.To.X) * (at.X - last.To.X) + (at.Y - last.To.Z) * (at.Y - last.To.Z));
            if (d > 1.5) far.Add($"{tl.Result} {e.FieldedBy} {d:F1}m");
        }
        Assert.True(n >= 1500, $"ヒットが {n} 件しか採れていない");
        Assert.True(far.Count <= n / 500, $"{far.Count}/{n}件: " + string.Join(" / ", far.Take(6)));
    }
}
