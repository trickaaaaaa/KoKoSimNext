using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// AI校の投手の成長が球種表（Repertoire）にも乗ること（issue #2958）。
/// 試合の回転は球種表の球威・キレだけから出るので、PitchRank だけ伸ばすと上級生の球が入学時のままになっていた。
/// </summary>
public sealed class AiPitcherRepertoireGrowthTests
{
    private static Player Pitcher(PitcherAttributes a) => new()
    {
        Name = "投手", Position = FieldPosition.Pitcher,
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50, Speed = 50, ArmStrength = 50,
        ThrowAccuracy = 50, Fielding = 50, Catching = 50, Bunt = 50, Steal = 50, Baserunning = 50,
        Pitching = a,
    };

    private static PitcherAttributes Attrs(System.Collections.Generic.IReadOnlyList<PitchSlot>? rep) => new()
    {
        MaxVelocityKmh = PitcherAttributes.VelocityKmhFromLevel(50), Control = 50, PitchRank = 45,
        StaminaPitches = PitcherAttributes.StaminaPitchesFromLevel(50),
        Repertoire = rep,
    };

    [Fact]
    public void BumpTo_LiftsEveryRepertoireSlot_ByThePitchRankGrowth()
    {
        var rc = new RosterCoefficients();
        var p = Pitcher(Attrs(new[]
        {
            new PitchSlot { Type = PitchType.Fastball, Power = 45, Sharpness = 45 },
            new PitchSlot { Type = PitchType.Slider, Power = 40, Sharpness = 48 },
            new PitchSlot { Type = PitchType.Fork, Power = 42, Sharpness = 38 },
        }));

        var grown = AiRosterCycle.BumpTo(p, 12, rc);

        var delta = grown.Pitching.PitchRank - p.Pitching.PitchRank;
        Assert.True(delta > 0);
        foreach (var (before, after) in p.Pitching.Repertoire!.Zip(grown.Pitching.Repertoire!))
        {
            Assert.Equal(before.Type, after.Type);
            Assert.Equal(before.Power + delta, after.Power);
            Assert.Equal(before.Sharpness + delta, after.Sharpness);
        }
    }

    [Fact]
    public void BumpTo_WithoutRepertoire_KeepsItEmpty()
    {
        var rc = new RosterCoefficients();
        var grown = AiRosterCycle.BumpTo(Pitcher(Attrs(null)), 12, rc);
        Assert.Null(grown.Pitching.Repertoire);
        // 球種表なし＝EffectiveRepertoire は伸びた PitchRank からストレートを作る（従来どおり）。
        Assert.Equal(grown.Pitching.PitchRank, grown.Pitching.EffectiveRepertoire.Single().Power);
    }

    [Fact]
    public void BumpTo_RepertoireStopsAtCeiling_AndNeverDrops()
    {
        var rc = new RosterCoefficients();
        var p = Pitcher(Attrs(new[]
        {
            new PitchSlot { Type = PitchType.Fastball, Power = 45, Sharpness = 45 },
            new PitchSlot { Type = PitchType.Slider, Power = 98, Sharpness = 99 },
        }));
        var grown = AiRosterCycle.BumpTo(p, 30, rc);
        var slider = grown.Pitching.Repertoire![1];
        Assert.Equal(99, slider.Sharpness);
        Assert.InRange(slider.Power, 98, 99);
    }

    [Theory]
    [InlineData(45)]
    [InlineData(75)]
    public void Bootstrap_UpperClassPitchers_KeepRepertoireAlignedWithPitchRank(double strength)
    {
        // 上級生（成長を当てた投手）の球種表と PitchRank の差は1年生と同じ程度＝成長が球種表にも乗っている。
        // 修正前は上級生ほど「球種表 − PitchRank」が成長量だけ負へずれた。
        var deps = new AiRosterDeps();
        double MeanGap(int grade) => Enumerable.Range(1, 40)
            .SelectMany(id => AiRosterFactory.Bootstrap(
                    new School { Id = id, Name = "架空", PrefectureId = 13, Strength = strength, Fame = 45 }, 1, deps)
                .Players)
            .Where(x => x.Grade == grade && !x.Phenom.IsPhenom() && x.Snapshot.Pitching.Repertoire is { Count: > 0 })
            .SelectMany(x => x.Snapshot.Pitching.Repertoire!.Select(s => (double)s.Rank - x.Snapshot.Pitching.PitchRank))
            .Average();

        var g1 = MeanGap(1);
        Assert.InRange(MeanGap(3) - g1, -1.5, 1.5);
        Assert.InRange(MeanGap(2) - g1, -1.5, 1.5);
    }
}
