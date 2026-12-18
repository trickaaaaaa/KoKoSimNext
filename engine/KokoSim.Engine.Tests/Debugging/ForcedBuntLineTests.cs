using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 強制発動のバント3種（issue #2304・#2368）の係数を直接固定する: 一塁線・三塁線のぎわへ方位と強さを張り付かせ、
/// 前の走者を必ず狙うバントは二塁の封殺まで届く。撮影レシピ（captures.yaml）が頼る形。
/// </summary>
public sealed class ForcedBuntLineTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly IReadOnlyList<Fielder> Fielders = Field.StandardAlignment();
    private static readonly FieldingCoefficients FieldingCoeff = new();

    private static IEnumerable<BuntResolver.BuntFielding> Rolls(ForcedOutcome forced, Handedness side)
    {
        var c = ForcedOutcomes.Apply(new BaserunningCoefficients(), forced);
        var batter = new Player { Bunt = 50 };
        for (ulong seed = 1; seed <= 40; seed++)
            yield return BuntResolver.RollFielding(batter, side, Fielders, FieldingCoeff, c, new Xoshiro256Random(seed));
    }

    [Theory]
    [InlineData(Handedness.Right)]
    [InlineData(Handedness.Left)]
    public void BuntFirstBaseLine_AlwaysGoesAlongTheFirstBaseLine(Handedness side)
    {
        foreach (var r in Rolls(ForcedOutcome.BuntFirstBaseLine, side))
        {
            Assert.Equal(30.0, r.LaunchBearingDeg, 6);   // +X＝一塁側
            Assert.Equal(7.5, r.LaunchSpeedMps, 6);
        }
    }

    [Theory]
    [InlineData(Handedness.Right)]
    [InlineData(Handedness.Left)]
    public void BuntThirdBaseLine_AlwaysGoesAlongTheThirdBaseLine(Handedness side)
    {
        foreach (var r in Rolls(ForcedOutcome.BuntThirdBaseLine, side))
        {
            Assert.Equal(-30.0, r.LaunchBearingDeg, 6);  // −X＝三塁側
            Assert.Equal(7.5, r.LaunchSpeedMps, 6);
        }
    }

    [Fact]
    public void BuntForceOutAtSecond_IsAStrongBuntAtThePitcher_AndReachesTheForceOut()
    {
        foreach (var r in Rolls(ForcedOutcome.BuntForceOutAtSecond, Handedness.Right))
        {
            Assert.Equal(10.0, r.LaunchSpeedMps, 6);
            Assert.Equal(4.0, System.Math.Abs(r.LaunchBearingDeg), 6);
        }

        var c = ForcedOutcomes.Apply(new BaserunningCoefficients(), ForcedOutcome.BuntForceOutAtSecond);
        var batter = new Player { Bunt = 70 };
        var rng = new Xoshiro256Random(5);
        var forceOuts = 0;
        for (var i = 0; i < 300; i++)
        {
            var result = BuntResolver.Resolve(batter, PitcherAttributes.LeagueAverage, 0.0, 0.0, false,
                new Player { Speed = 50 }, null, null, Field, Fielders, FieldingCoeff, c, rng);
            if (result == BuntResult.ForceOutAtSecond) forceOuts++;
        }
        Assert.True(forceOuts > 0, "前の走者を必ず狙う強制でも二塁の封殺が1度も出ない（撮影が空振りする）");
    }
}
