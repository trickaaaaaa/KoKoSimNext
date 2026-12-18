using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 外野への安打の本塁送り（issue #2333）: アウト数で閾値が変わる・ゴロの単打は0・1アウトの二塁走者が見極めてから走る。
/// </summary>
public sealed class HomeSendOnHitTests
{
    private static readonly TacticsCoefficients T = new();
    private static readonly BaserunningCoefficients B = new();

    [Fact]
    public void OnHitThreshold_IsStrictestWithNoOuts()
    {
        Assert.Equal(0.92, HomeSendDecision.SendOnHitThreshold(0, 0.5, T), 9);
        Assert.Equal(0.82, HomeSendDecision.SendOnHitThreshold(1, 0.5, T), 9);
        Assert.Equal(0.20, HomeSendDecision.SendOnHitThreshold(2, 0.5, T), 9);
    }

    [Fact]
    public void OtherHomeSends_KeepTheirThreshold()
    {
        // 内野ゴロの三塁走者・タッチアップは従来の閾値（0.50・2アウト 0.20）のまま
        Assert.Equal(0.50, HomeSendDecision.SendThreshold(0, 0.5, T), 9);
        Assert.Equal(0.50, HomeSendDecision.SendThreshold(1, 0.5, T), 9);
        Assert.Equal(0.20, HomeSendDecision.SendThreshold(2, 0.5, T), 9);
    }

    [Fact]
    public void AggressiveCoach_SendsMore()
    {
        Assert.True(HomeSendDecision.SendOnHitThreshold(0, 1.0, T) < HomeSendDecision.SendOnHitThreshold(0, 0.5, T));
        Assert.True(HomeSendDecision.SendOnHitThreshold(0, 0.0, T) > HomeSendDecision.SendOnHitThreshold(0, 0.5, T));
    }

    private static HomePlayContext Context(bool isFly, FieldPosition role, bool catchError = false)
        => new(new FieldGeometry(), new HomePlaySituation(new Vector3D(-20, 0, 60), 2.5, 32.0), T, 0.5,
            DefenseDepth.Normal, isFly, FielderRole: role, UnrecoveredCatchError: catchError);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void GroundSingle_SecondRunnerWaits_WithFewerThanTwoOuts(int outs)
    {
        Assert.Equal(B.GroundSingleSecondRunnerReadSeconds,
            BaserunningModel.GroundSingleReadSeconds(Context(false, FieldPosition.LeftField), outs, B));
        Assert.Equal(B.GroundSingleSecondRunnerReadSeconds,
            BaserunningModel.GroundSingleReadSeconds(Context(false, FieldPosition.CenterField), outs, B));
        Assert.Equal(B.GroundSingleSecondRunnerReadRightSeconds,
            BaserunningModel.GroundSingleReadSeconds(Context(false, FieldPosition.RightField), outs, B));
        Assert.True(B.GroundSingleSecondRunnerReadRightSeconds < B.GroundSingleSecondRunnerReadSeconds);
    }

    [Theory]
    [InlineData(FieldPosition.Shortstop)]
    [InlineData(FieldPosition.ThirdBase)]
    [InlineData(FieldPosition.SecondBase)]
    public void InfieldHit_WaitsLikeALeftOrCenterGrounder(FieldPosition role)
    {
        // 右翼以外はすべて同じ遅れ（内野安打も。内野の球も、抜けるかを見てから走る単純化・issue #2368 で固定）
        Assert.Equal(B.GroundSingleSecondRunnerReadSeconds,
            BaserunningModel.GroundSingleReadSeconds(Context(false, role), 0, B));
    }

    [Theory]
    [InlineData(FieldPosition.LeftField)]
    [InlineData(FieldPosition.RightField)]
    public void RunnerHeldAtThird_StartsAfterTheReadInThePicture(FieldPosition role)
    {
        // 止まる枝の絵にも見極めの遅れが乗る（設計書12 §3.11・issue #2368 指摘2）。閾値を越えられない采配＝必ず三塁で止まる
        var ctx = Context(false, role) with { Tactics = new TacticsCoefficients { SendHomeOnHitMinSuccess = 9.0 } };
        var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(new BaseState { Second = new Player() },
            PlateAppearanceResult.Single, new Player(), 0, B, new Xoshiro256Random(1), collectMoves: true, ctx);
        var m = moves.Single(x => x.FromBase == 2);
        Assert.Equal(3, m.ToBase);
        Assert.Equal(BaserunningModel.GroundSingleReadSeconds(ctx, 0, B), m.ExtraStartDelaySeconds, 9);
        Assert.True(m.ExtraStartDelaySeconds > 0);
    }

    [Fact]
    public void NoWait_WithTwoOuts_OnFlies_OnCatchErrors_OrWithoutPhysics()
    {
        Assert.Equal(0.0, BaserunningModel.GroundSingleReadSeconds(Context(false, FieldPosition.LeftField), 2, B));
        Assert.Equal(0.0, BaserunningModel.GroundSingleReadSeconds(Context(true, FieldPosition.LeftField), 0, B));
        Assert.Equal(0.0, BaserunningModel.GroundSingleReadSeconds(Context(false, FieldPosition.LeftField, catchError: true), 0, B));
        Assert.Equal(0.0, BaserunningModel.GroundSingleReadSeconds(null, 0, B));
    }
}
