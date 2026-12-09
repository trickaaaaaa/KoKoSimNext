using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Tests.Match.Fielding;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 外野からの本塁送球の持ち替え（issue #1870 案A・2026-12-09 オーナー決定）。外野で処理した球の本塁レースだけ、
/// 外野手の捕球→送球を <see cref="BaserunningCoefficients.HomeThrowHoldSeconds"/>（1.00秒）にして、延ばした秒を
/// 外野専用の校正項 <see cref="BaserunningCoefficients.OutfieldHomeSuccessBias"/> で引く。守備50なら判定の margin は
/// 移す前と同じ。内野の本塁（ゴロ・スクイズ）とタッチアップは従来どおり。絵も判定と同じ持ち替えで描く。
/// </summary>
public sealed class OutfieldHomeHoldTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static readonly Vector3D Home = new(0, 0, 0);

    private static HomePlaySituation At(double distanceM, double fieldedAt = 3.0, int fielding = 50)
        => new(new Vector3D(0, 0, distanceM), fieldedAt, FielderAttributes.LeagueAverage.ThrowSpeedMps, fielding);

    /// <summary>移す前の margin（外野手の持ち替え 0.60・校正項 1.41）。</summary>
    private static double MarginBefore(Player runner, int fromBase, HomePlaySituation s)
        => HomePlayResolver.DefenseTimeSeconds(s, Home, C.HomeTagSeconds, C)
           - HomePlayResolver.RunnerTimeSeconds(runner, fromBase, 4, Field, C) + C.HomeSuccessBias;

    [Fact]
    public void Coefficients_MoveExactlyTheHoldExtension()
        => Assert.Equal(C.HomeSuccessBias - (C.HomeThrowHoldSeconds - C.OutfieldTransferSeconds), C.OutfieldHomeSuccessBias, 12);

    [Theory]
    [InlineData(60.0, 2)]
    [InlineData(75.0, 2)]
    [InlineData(90.0, 1)]
    public void OutfieldHomeRace_MarginUnchanged_ReleaseLaterByTheExtension(double distanceM, int fromBase)
    {
        var runner = new Player();
        var s = At(distanceM);

        Assert.Equal(MarginBefore(runner, fromBase, s), HomePlayResolver.Margin(runner, fromBase, s, Field, C), 9);

        var before = HomePlayResolver.ResolveThrowPath(s, Home, C);
        var hold = HomePlayResolver.OutfieldHomeHoldSeconds(s, C);
        Assert.Equal(C.HomeThrowHoldSeconds, hold);
        var after = HomePlayResolver.ResolveThrowPath(s, Home, C, hold);
        Assert.Equal(C.HomeThrowHoldSeconds - C.OutfieldTransferSeconds, after.ReleaseAtSeconds - before.ReleaseAtSeconds, 9);
    }

    /// <summary>内野で処理した球（ゴロの本塁・スクイズ）は持ち替えも校正項も従来どおり。</summary>
    [Fact]
    public void InfieldHomePlay_IsUntouched()
    {
        var runner = new Player();
        var s = At(30.0, fieldedAt: 1.2);
        Assert.Null(HomePlayResolver.OutfieldHomeHoldSeconds(s, C));
        Assert.Equal(MarginBefore(runner, 3, s), HomePlayResolver.Margin(runner, 3, s, Field, C), 12);
    }

    /// <summary>握り替えの差し替え（内野の転送）がある場面は外野の持ち替えを使わない。</summary>
    [Fact]
    public void TransferOverride_KeepsTheSharedBias()
    {
        var runner = new Player();
        var s = At(70.0);
        var p = HomePlayResolver.HomeParams(C);
        var expected = HomePlayResolver.DefenseTimeSeconds(s, Home, p.TagSeconds, C, 0.2)
                       - HomePlayResolver.RunnerTimeSeconds(runner, 2, 4, Field, C) + C.HomeSuccessBias;
        Assert.Equal(expected, HomePlayResolver.Margin(runner, 2, s, Field, C, p, transferSecondsOverride: 0.2), 12);
    }

    /// <summary>タッチアップの本塁送球は持ち替えを延ばさない（タッチアップの校正項は別 issue）。</summary>
    [Fact]
    public void TagUp_IsUntouched()
    {
        var p = HomePlayResolver.TagUpHomeParams(C);
        Assert.Null(p.OutfieldHoldSeconds);
        var runner = new Player();
        var s = At(80.0);
        var expected = HomePlayResolver.DefenseTimeSeconds(s, Home, p.TagSeconds, C)
                       - HomePlayResolver.TagUpRunnerTimeSeconds(runner, 3, 4, s, Field, C) + C.TagUpSuccessBias;
        Assert.Equal(expected, HomePlayResolver.TagUpMargin(runner, 3, s, Field, C, p), 12);
    }

    /// <summary>絵: 外野の本塁送球は判定と同じ持ち替えのあとに投げ始める。タッチアップは従来の持ち替えで投げる。</summary>
    [Fact]
    public void Picture_ReleasesAfterTheSameHoldAsTheVerdict()
    {
        var play = FieldingPlayFixtures.OutfieldHit(FieldPosition.CenterField, landingX: 0, landingZ: 60, fieldedAtSeconds: 3.2);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, Field.StandardAlignment(), Field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        double FirstThrowT0(bool tagUp) => TimelineBuilder
            .AppendBackHomeThrows(baseTl, play, Field, homeArriveAnchor: 0.0, runnerOut: false, tagUp: tagUp)
            .Ball.Where(b => b.Kind == BallSegmentKind.Throw).Min(b => b.T0);

        var race = FirstThrowT0(tagUp: false);
        var tagUp = FirstThrowT0(tagUp: true);
        Assert.True(race - tagUp >= (C.HomeThrowHoldSeconds - C.OutfieldTransferSeconds) - 1e-9,
            $"本塁レースの送球が持ち替えぶん遅れていない（レース {race:F3} / タッチアップ {tagUp:F3}）");
    }
}
