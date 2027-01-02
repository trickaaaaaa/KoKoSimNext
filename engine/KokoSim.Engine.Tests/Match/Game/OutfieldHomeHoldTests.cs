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
/// 移す前と同じ。内野の本塁（ゴロ・スクイズ）は従来どおり。犠飛のタッチアップも同じ作法で移した（issue #2225 案A'）。
/// 絵も判定と同じ持ち替えで描く。
/// </summary>
public sealed class OutfieldHomeHoldTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static readonly Vector3D Home = new(0, 0, 0);

    private static HomePlaySituation At(double distanceM, double fieldedAt = 3.0, int fielding = 50)
        => new(new Vector3D(0, 0, distanceM), fieldedAt, FielderAttributes.LeagueAverage.ThrowSpeedMps, fielding);

    /// <summary>外野からの返球の校正項から、本塁のアウトを増やすために引いた秒（2026-12-31 オーナー決定）。持ち替えの移し替えとは別。</summary>
    private const double MoreOutsSeconds = 0.20;
    /// <summary>外野手の脚と転がりを実際に近づけて拾うのが遅くなった分、走者へのおまけを減らした秒（issue #3680）。</summary>
    private const double SlowerPickupSeconds = 0.19;

    /// <summary>移す前の margin（外野手の持ち替え 0.60・校正項は内野と同じ値）。</summary>
    private static double MarginBefore(Player runner, int fromBase, HomePlaySituation s)
        => HomePlayResolver.DefenseTimeSeconds(s, Home, HomePlayResolver.ExpectedHomeTagSeconds(s, C), C)
           - HomePlayResolver.RunnerTimeSeconds(runner, fromBase, 4, Field, C) + C.HomeSuccessBias;

    [Fact]
    public void Coefficients_MoveExactlyTheHoldExtension()
        => Assert.Equal(C.HomeSuccessBias - (C.HomeThrowHoldSeconds - C.OutfieldTransferSeconds) - MoreOutsSeconds - SlowerPickupSeconds, C.OutfieldHomeSuccessBias, 12);

    [Theory]
    [InlineData(60.0, 2)]
    [InlineData(75.0, 2)]
    [InlineData(90.0, 1)]
    public void OutfieldHomeRace_MarginUnchanged_ReleaseLaterByTheExtension(double distanceM, int fromBase)
    {
        var runner = new Player();
        var s = At(distanceM);

        Assert.Equal(MarginBefore(runner, fromBase, s) - MoreOutsSeconds - SlowerPickupSeconds, HomePlayResolver.Margin(runner, fromBase, s, Field, C), 9);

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
        var expected = HomePlayResolver.DefenseTimeSeconds(s, Home, HomePlayResolver.ExpectedHomeTagSeconds(s, C), C, 0.2)
                       - HomePlayResolver.RunnerTimeSeconds(runner, 2, 4, Field, C) + C.HomeSuccessBias;
        Assert.Equal(expected, HomePlayResolver.Margin(runner, 2, s, Field, C, p, transferSecondsOverride: 0.2), 12);
    }

    [Fact]
    public void TagUpCoefficients_MoveExactlyTheHoldExtension()
        => Assert.Equal(C.TagUpSuccessBias - (C.HomeThrowHoldSeconds - C.OutfieldTransferSeconds) - MoreOutsSeconds, C.TagUpOutfieldSuccessBias, 12);

    /// <summary>移す前のタッチアップの margin（外野手の持ち替え 0.60・校正項 tag_up_success_bias）。</summary>
    private static double TagUpMarginBefore(Player runner, HomePlaySituation s)
        => HomePlayResolver.DefenseTimeSeconds(s, Home, HomePlayResolver.ExpectedHomeTagSeconds(s, C), C)
           - HomePlayResolver.TagUpRunnerTimeSeconds(runner, 3, 4, s, Field, C) + C.TagUpSuccessBias;

    /// <summary>犠飛のタッチアップ（外野で捕ったフライ）も持ち替えを延ばし、守備50なら margin は移す前と同じ（issue #2225 案A'）。</summary>
    [Theory]
    [InlineData(60.0)]
    [InlineData(80.0)]
    [InlineData(95.0)]
    public void TagUp_OutfieldFly_MarginUnchanged(double distanceM)
    {
        var p = HomePlayResolver.TagUpHomeParams(C);
        Assert.Equal(C.HomeThrowHoldSeconds, p.OutfieldHoldSeconds);
        var runner = new Player();
        var s = At(distanceM);
        Assert.Equal(TagUpMarginBefore(runner, s) - MoreOutsSeconds, HomePlayResolver.TagUpMargin(runner, 3, s, Field, C, p), 9);
    }

    /// <summary>内野で捕った球のタッチアップは持ち替えも校正項も従来どおり。</summary>
    [Fact]
    public void TagUp_InfieldCatch_IsUntouched()
    {
        var p = HomePlayResolver.TagUpHomeParams(C);
        var runner = new Player();
        var s = At(35.0, fieldedAt: 4.0);
        Assert.Equal(TagUpMarginBefore(runner, s), HomePlayResolver.TagUpMargin(runner, 3, s, Field, C, p), 12);
    }

    /// <summary>三塁・二塁へのタッチアップは本塁へ投げないので持ち替えを延ばさない。</summary>
    [Fact]
    public void TagUp_ToThirdOrSecond_DoesNotUseTheHomeHold()
    {
        Assert.Null(HomePlayResolver.TagUpThirdParams(Field, C).OutfieldHoldSeconds);
        Assert.Null(HomePlayResolver.TagUpSecondParams(Field, C).OutfieldHoldSeconds);
    }

    /// <summary>絵: 外野からの本塁送球（タッチアップも）は判定と同じ持ち替えのあとに投げ始める。</summary>
    [Fact]
    public void Picture_ReleasesAfterTheSameHoldAsTheVerdict()
    {
        var play = FieldingPlayFixtures.OutfieldHit(FieldPosition.CenterField, landingX: 0, landingZ: 60, fieldedAtSeconds: 3.2);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, Field.StandardAlignment(), Field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));

        double FirstThrowT0(BaserunningCoefficients c) => TimelineBuilder
            .AppendBackHomeThrows(baseTl, play, Field, homeArriveAnchor: 0.0, runnerOut: false, c)
            .Ball.Where(b => b.Kind == BallSegmentKind.Throw).Min(b => b.T0);

        // 持ち替えを従来の 0.60 秒に揃えた係数と比べ、延ばした秒だけ遅れて投げ始める
        var race = FirstThrowT0(C);
        var shortHold = FirstThrowT0(C with { HomeThrowHoldSeconds = C.OutfieldTransferSeconds });
        Assert.True(race - shortHold >= (C.HomeThrowHoldSeconds - C.OutfieldTransferSeconds) - 1e-9,
            $"本塁送球が持ち替えぶん遅れていない（既定 {race:F3} / 0.60秒 {shortHold:F3}）");
    }
}
