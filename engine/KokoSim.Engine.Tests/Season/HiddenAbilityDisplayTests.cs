using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 弾道・選球眼を画面から消す（issue #1914・設計書24 §13）。表示だけを消し、値・総合ランクへの寄与は変えない。
/// 練習の伸びは言葉（<see cref="HiddenGrowthWordModel"/>）で数字なしに知らせる。
/// </summary>
public sealed class HiddenAbilityDisplayTests
{
    private static readonly TeamStrengthCoefficients Tsc = new();

    [Fact]
    public void HiddenAbilities_AreDiscipline_LaunchTendency_Stuff_AndBaserunning_Only()
    {
        Assert.Equal(
            new[] { AbilityKind.LaunchTendency, AbilityKind.Discipline, AbilityKind.Stuff, AbilityKind.Baserunning }.OrderBy(k => k),
            AbilityKinds.All.Where(AbilityKinds.IsHidden).OrderBy(k => k));
    }

    [Fact]
    public void HiddenAbilities_StillCountInStrengthComposite()
    {
        var a = new DevelopingPlayer();
        var b = new DevelopingPlayer();
        b.SetLevel(AbilityKind.Discipline, a.Level(AbilityKind.Discipline) + 20);
        Assert.True(PlayerStrengthProfile.Compute(b, Tsc).Batting > PlayerStrengthProfile.Compute(a, Tsc).Batting);

        var c = new DevelopingPlayer();
        c.SetLevel(AbilityKind.LaunchTendency, a.Level(AbilityKind.LaunchTendency) + 20);
        Assert.True(PlayerStrengthProfile.Compute(c, Tsc).Batting > PlayerStrengthProfile.Compute(a, Tsc).Batting);
    }
}
