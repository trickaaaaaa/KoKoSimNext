using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 一塁手の「止まって捕る・投げる」（issue #1853）。表示専用＝判定の秒は動かさない。
/// 3U（自分でベースを踏む）は捕球の直後に走り出さず短い間を置く。3-6-3 は捕球点で止まって二塁へ投げ、
/// 投げ終えてから一塁へ戻って（戻り切れなければ投手が一塁カバーに入って）転送を受ける。
/// </summary>
public sealed class FirstBasemanSettleTests
{
    private static readonly FieldGeometry Field = new();
    private readonly ITestOutputHelper _out;
    public FirstBasemanSettleTests(ITestOutputHelper output) => _out = output;

    private static FieldingPlay Unassisted(double x = 18.0, double z = 23.0)
        => FieldingPlayFixtures.InfieldGrounder(
            FieldPosition.FirstBase, fieldedX: x, fieldedZ: z,
            fieldedAtSeconds: 1.4, throwArriveSeconds: 2.1, unassistedPutout: true);

    private static PlayTimeline Build(FieldingPlay play, bool runnersOn)
        => TimelineBuilder.BuildBattedBall(
            play, Field.StandardAlignment(), Field, null, runnersOn, TimelineBuilder.DescribeResult(play));

    private static double Dist(TimelinePoint a, TimelinePoint b)
        => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static TimelinePoint FirstBasePt => new(Field.FirstBase.X, Field.FirstBase.Z);

    [Fact]
    public void Unassisted_StopsToGatherTheBall_BeforeCarryingItToTheBase()
    {
        var play = Unassisted();
        var tl = Build(play, runnersOn: false);
        var fieldedAt = TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value;

        var field = Assert.Single(tl.Moves, m => m.Role == FieldPosition.FirstBase && m.Task == FielderTask.FieldBall);
        var carryLeg = Assert.Single(tl.Moves, m => m.Role == FieldPosition.FirstBase && m.Task == FielderTask.CoverBase);
        // 運ぶ動きは捕球の時刻のあと「捕る間」を置いてから始まる（捕り終わりより前にも後にも走り出さない）
        Assert.True(field.T1 <= fieldedAt + 1e-9);
        Assert.True(carryLeg.T0 > fieldedAt + 0.05, $"捕る間が無い（捕球 {fieldedAt:F3}s → 運び始め {carryLeg.T0:F3}s）");
        Assert.True(carryLeg.T0 <= fieldedAt + 0.20 + 1e-9, $"捕る間が長すぎる（{carryLeg.T0 - fieldedAt:F3}s）");
        // 運び終わり（刺殺の時刻＝判定）は動かさない
        Assert.Equal(TimelineBuilder.ContactAt + play.ThrowArriveSeconds!.Value, carryLeg.T1, 6);
        // 球の運びも同じ時刻・体が止まった位置から始まる（体へ飛び移らない）
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
        Assert.Equal(carryLeg.T0, carry.T0, 6);
        Assert.Equal(field.To.X, carry.From.X, 6);
        Assert.Equal(field.To.Z, carry.From.Z, 6);
        Assert.Equal(carryLeg.T1, carry.T1, 6);
        // 間の分だけ脚を速めても、平均の走りは脚力（既定の野手）を超えない
        var speed = Dist(field.To, carryLeg.To) / (carryLeg.T1 - carryLeg.T0);
        Assert.True(speed <= new FielderAttributes().SprintSpeedMps + 1e-6, $"運ぶ脚が脚力を超えた {speed:F2} m/s");
    }

    [Fact]
    public void Unassisted_ShortSlack_ShrinksTheSettleInsteadOfBreakingLegSpeed()
    {
        // 刺殺までの時間がぎりぎり（脚力ちょうど）の当たりでは、間を詰めて脚力を守る＝判定を絵で覆さない
        var play = FieldingPlayFixtures.InfieldGrounder(
            FieldPosition.FirstBase, fieldedX: 13.0, fieldedZ: 17.0,
            fieldedAtSeconds: 1.4, throwArriveSeconds: 1.4 + 0.9, unassistedPutout: true);
        var tl = Build(play, runnersOn: false);
        var field = Assert.Single(tl.Moves, m => m.Role == FieldPosition.FirstBase && m.Task == FielderTask.FieldBall);
        var carryLeg = Assert.Single(tl.Moves, m => m.Role == FieldPosition.FirstBase && m.Task == FielderTask.CoverBase);
        var speed = Dist(field.To, carryLeg.To) / (carryLeg.T1 - carryLeg.T0);
        _out.WriteLine($"settle={carryLeg.T0 - field.T1:F3}s speed={speed:F2} m/s");
        Assert.True(speed <= new FielderAttributes().SprintSpeedMps + 1e-6, $"運ぶ脚が脚力を超えた {speed:F2} m/s");
        Assert.True(carryLeg.T0 >= field.T1 - 1e-9);
    }

    private static PlayTimeline Dp363(FieldingPlay play, bool relayToFirst = true, bool batterOut = true)
    {
        var baseTl = Build(play, runnersOn: true);
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;
        return TimelineBuilder.AppendDoublePlayThrows(
            baseTl, play, Field, batterArrive, batterOut: batterOut, relayToFirst: relayToFirst);
    }

    private static TimelinePoint PositionAt(PlayTimeline tl, FieldPosition role, double t)
    {
        var pos = tl.FielderStarts is { } st && st.TryGetValue(role, out var s0) ? s0 : new TimelinePoint(0, 0);
        var legs = tl.Moves.Where(m => m.Role == role).OrderBy(m => m.T0).ToList();
        FielderMove? cur = null;
        foreach (var m in legs)
        {
            if (m.T0 > t) break;
            if (cur is not null) pos = cur.To;
            cur = m;
        }
        if (cur is null) return pos;
        if (t >= cur.T1 || cur.T1 <= cur.T0) return cur.To;
        var u = (t - cur.T0) / (cur.T1 - cur.T0);
        return new TimelinePoint(pos.X + (cur.To.X - pos.X) * u, pos.Z + (cur.To.Z - pos.Z) * u);
    }

    private static PlayTimeline HomeSafeFc(FieldingPlay play)
    {
        var baseTl = Build(play, runnersOn: true);
        return TimelineBuilder.AppendHomeSafeFieldersChoice(baseTl, play, Field, homeArriveAnchor: 4.8);
    }

    private static PlayTimeline HomeForceRelay(FieldingPlay play, bool throwToFirst)
    {
        var baseTl = Build(play, runnersOn: true);
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;
        var tl = TimelineBuilder.AppendBackHomeThrows(baseTl, play, Field, 4.8, runnerOut: true, forceAtHome: true);
        return TimelineBuilder.AppendHomeForceRelay(
            tl, Field, batterArrive, batterOut: true, throwToFirst: throwToFirst, play: play);
    }

    /// <summary>issue #2622: 一塁手が処理した本塁送球は、リリースまで捕球点で動かない（一塁へ走りながら投げない）。</summary>
    [Theory]
    [InlineData("safe")]
    [InlineData("homeToFirst")]
    [InlineData("homeOnly")]
    public void HomeThrow_FirstBasemanStandsStill_UntilRelease(string kind)
    {
        var play = Unassisted(x: 14.0, z: 12.0);
        var tl = kind switch
        {
            "safe" => HomeSafeFc(play),
            "homeToFirst" => HomeForceRelay(play, throwToFirst: true),
            _ => HomeForceRelay(play, throwToFirst: false),
        };
        var fieldedAt = TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value;
        var toHome = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw && b.FromRole == FieldPosition.FirstBase)
            .OrderBy(b => b.T0).First();
        var atCatch = PositionAt(tl, FieldPosition.FirstBase, fieldedAt);
        foreach (var f in new[] { 0.25, 0.5, 0.75, 1.0 })
        {
            var t = fieldedAt + (toHome.T0 - fieldedAt) * f;
            var p = PositionAt(tl, FieldPosition.FirstBase, t);
            Assert.True(Dist(atCatch, p) < 1e-6, $"{kind}: リリース前（t={t:F2}）に一塁手が動いている {Dist(atCatch, p):F2}m");
        }
    }

    [Fact]
    public void Dp363_FirstBasemanStandsStill_UntilTheBallLeavesHisHand()
    {
        var play = Unassisted();
        var tl = Dp363(play);
        var fieldedAt = TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value;
        var toSecond = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second");
        Assert.Equal(FieldPosition.FirstBase, toSecond.FromRole);

        var atCatch = PositionAt(tl, FieldPosition.FirstBase, fieldedAt);
        foreach (var f in new[] { 0.25, 0.5, 0.75, 1.0 })
        {
            var t = fieldedAt + (toSecond.T0 - fieldedAt) * f;
            var p = PositionAt(tl, FieldPosition.FirstBase, t);
            Assert.True(Dist(atCatch, p) < 1e-6, $"リリース前（t={t:F2}）に一塁手が動いている {Dist(atCatch, p):F2}m");
        }
        // 運ぶ（3U）レッグは残らない
        Assert.DoesNotContain(tl.Moves, m => m.Role == FieldPosition.FirstBase && m.Task == FielderTask.CoverBase && m.T0 < toSecond.T0);
    }

    [Fact]
    public void Dp363_FirstBasemanReturnsAfterThrow_AndIsAtFirstWhenTheRelayArrives()
    {
        var play = Unassisted();
        var tl = Dp363(play);
        var toSecond = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second");
        var relay = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        _out.WriteLine($"release={toSecond.T0:F2} relayArrive={relay.T1:F2} receiver={relay.ToRole}");
        Assert.Equal(FieldPosition.FirstBase, relay.ToRole);

        var leg = Assert.Single(tl.Moves, m => m.Role == FieldPosition.FirstBase && m.Task == FielderTask.CoverBase);
        Assert.True(leg.T0 >= toSecond.T0 - 1e-9, "リリースの前に一塁へ走り出している");
        var at = PositionAt(tl, FieldPosition.FirstBase, relay.T1);
        Assert.True(Dist(at, FirstBasePt) < 0.5, $"転送の到達時に受け手が一塁に居ない（{Dist(at, FirstBasePt):F2}m 手前）");
        var speed = Dist(PositionAt(tl, FieldPosition.FirstBase, toSecond.T0), leg.To) / (leg.T1 - leg.T0);
        Assert.True(speed <= new FielderAttributes().SprintSpeedMps + 1e-6, $"戻る脚が脚力を超えた {speed:F2} m/s");
    }

    [Fact]
    public void Dp363_FirstBasemanTooFarToGetBack_PitcherCoversFirstAndReceives()
    {
        // 一塁手が一二塁間の深い位置で捕った（戻っても転送に間に合わない）→投手が一塁カバーに入って受ける
        var play = FieldingPlayFixtures.InfieldGrounder(
            FieldPosition.FirstBase, fieldedX: -6.0, fieldedZ: 8.0,
            fieldedAtSeconds: 1.2, throwArriveSeconds: 2.6, batterToFirstSeconds: 3.3, unassistedPutout: true);
        var tl = Dp363(play);
        var relay = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        _out.WriteLine($"receiver={relay.ToRole} relayArrive={relay.T1:F2}");
        Assert.Equal(FieldPosition.Pitcher, relay.ToRole);
        var at = PositionAt(tl, FieldPosition.Pitcher, relay.T1);
        Assert.True(Dist(at, FirstBasePt) < 4.5, $"転送の到達時に投手が一塁カバーに居ない（{Dist(at, FirstBasePt):F2}m）");
    }

    [Fact]
    public void Dp363_ForceOnlyAtSecond_FirstBasemanStillWaitsForTheThrow()
    {
        var play = Unassisted();
        var tl = Dp363(play, relayToFirst: false);
        var fieldedAt = TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value;
        var toSecond = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second");
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        var atCatch = PositionAt(tl, FieldPosition.FirstBase, fieldedAt);
        var beforeRelease = PositionAt(tl, FieldPosition.FirstBase, toSecond.T0);
        Assert.True(Dist(atCatch, beforeRelease) < 1e-6, "リリースの前に一塁手が動いている");
    }

    [Fact]
    public void Dp363_FieldersChoice_FirstBasemanDoesNotRunBeforeThrowing()
    {
        var play = Unassisted();
        var tl = Dp363(play, batterOut: false);
        var fieldedAt = TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value;
        var toSecond = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second");
        var atCatch = PositionAt(tl, FieldPosition.FirstBase, fieldedAt);
        var beforeRelease = PositionAt(tl, FieldPosition.FirstBase, toSecond.T0);
        Assert.True(Dist(atCatch, beforeRelease) < 1e-6, "リリースの前に一塁手が動いている");
    }
}
