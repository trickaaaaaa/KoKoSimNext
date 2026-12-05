using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 投法（サイドスロー）のAI校生成（設計書02 §2.2・issue #1974）。<see cref="StrengthTeamFactory.CreatePlayer"/>
/// （使い捨て生成・永続ロスターの両経路で共有）での抽選・球速の下げ幅・主RNG非消費を検証する。
/// </summary>
public sealed class AiThrowingStyleTests
{
    private const int Teams = 500;
    private static readonly RosterCoefficients C = new();

    private static Player Starter(RosterCoefficients rc, int i)
        => StrengthTeamFactory.Create(55.0, "T" + i, new Xoshiro256Random(0x1974_0000UL + (ulong)i), rosterCoeff: rc)
            .BattingOrder.First(p => p.Position == FieldPosition.Pitcher);

    [Fact]
    public void ThrowingStyle_DefaultsToOverhand_WhenShareIsZero()
    {
        var rc = C with { SidearmShare = 0.0 };
        for (var i = 0; i < Teams; i++)
            Assert.Equal(ThrowingStyle.Overhand, Starter(rc, i).Pitching.Style);
    }

    [Fact]
    public void ThrowingStyle_HigherShare_ProducesMoreSidearm()
    {
        var low = C with { SidearmShare = 0.05 };
        var high = C with { SidearmShare = 0.60 };

        var lowCount = 0;
        var highCount = 0;
        for (var i = 0; i < Teams; i++)
        {
            if (Starter(low, i).Pitching.Style == ThrowingStyle.Sidearm) lowCount++;
            if (Starter(high, i).Pitching.Style == ThrowingStyle.Sidearm) highCount++;
        }
        Assert.True(highCount > lowCount,
            $"sidearm_share 0.60 の横手人数({highCount})は 0.05 の人数({lowCount})より多いはず");
    }

    [Fact]
    public void ThrowingStyle_DoesNotDisturb_OtherAbilityRolls()
    {
        // 専用Forkで抽選＝主RNG非消費（不変条件#2）。sidearm_share を変えても、球速以外の能力ロール列は
        // 1ビットも変わらない。
        for (var i = 0; i < 50; i++)
        {
            var a = Starter(C, i);
            var b = Starter(C with { SidearmShare = 0.0 }, i);
            Assert.Equal(a.Name, b.Name);
            Assert.Equal(a.Throws, b.Throws);
            Assert.Equal(a.Pitching.Control, b.Pitching.Control);
            Assert.Equal(a.Pitching.StaminaPitches, b.Pitching.StaminaPitches, 9);
            Assert.Equal(a.Pitching.PitchRank, b.Pitching.PitchRank);
            Assert.Equal(a.Pitching.Archetype, b.Pitching.Archetype);
            if (a.Pitching.Style != ThrowingStyle.Sidearm)
                Assert.Equal(a.Pitching.MaxVelocityKmh, b.Pitching.MaxVelocityKmh, 9);
            else
                Assert.True(a.Pitching.MaxVelocityKmh <= b.Pitching.MaxVelocityKmh);
        }
    }

    [Fact]
    public void Sidearm_HasLowerMaxVelocity_ThanOverhand_OnAverage()
    {
        var sidearmKmh = new System.Collections.Generic.List<double>();
        var overhandKmh = new System.Collections.Generic.List<double>();
        for (var i = 0; i < Teams; i++)
        {
            var p = Starter(C with { SidearmShare = 0.5 }, i);
            (p.Pitching.Style == ThrowingStyle.Sidearm ? sidearmKmh : overhandKmh).Add(p.Pitching.MaxVelocityKmh);
        }
        Assert.NotEmpty(sidearmKmh);
        Assert.NotEmpty(overhandKmh);
        Assert.True(sidearmKmh.Average() < overhandKmh.Average(),
            $"横手の最高球速平均({sidearmKmh.Average():F1}km/h)は上手({overhandKmh.Average():F1}km/h)より低いはず");
    }
}
