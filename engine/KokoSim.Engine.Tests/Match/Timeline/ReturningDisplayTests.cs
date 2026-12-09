using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 帰塁の表示専用フラグ（issue #524）。<see cref="RunnerLeg.Returning"/> が盗塁
/// （<see cref="TimelineBuilder.BuildSteal"/>）では既定の false のままであることを担保する。
/// 判定・帯には一切影響しない表示専用の契約テスト。
/// </summary>
public sealed class ReturningDisplayTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();

    [Fact]
    public void StealTimeline_CaughtStealing_IsNotReturning()
    {
        var runner = new Player { Speed = 80, Steal = 75 };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 60 };
        var tl = TimelineBuilder.BuildSteal(runner, catcher, StealResult.CaughtStealing, C, Field);
        var leg = Assert.Single(tl.Runners);
        Assert.False(leg.Returning, "盗塁死は進塁レッグ（帰塁ではない）のはず");
    }

    [Fact]
    public void StealTimeline_Safe_IsNotReturning()
    {
        var runner = new Player { Speed = 80, Steal = 75 };
        var catcher = new Player { Position = FieldPosition.Catcher, ArmStrength = 60 };
        var tl = TimelineBuilder.BuildSteal(runner, catcher, StealResult.Safe, C, Field);
        var leg = Assert.Single(tl.Runners);
        Assert.False(leg.Returning, "盗塁成功は進塁レッグ（帰塁ではない）のはず");
    }
}
