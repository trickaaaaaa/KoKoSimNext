using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>寸評の投手陣の厚みは、画面の投手総合と同じ物差し（型の上乗せを外した地力）で測る（issue #3000）。</summary>
public sealed class PreviewWriterStaffTests
{
    private static Player PitcherOf(PitcherArchetype type, double v, double ctl, double st, double rk)
    {
        var c = new PitcherArchetypeCoefficients();
        var (vv, cc, ss, rr) = PitcherArchetypes.Apply(type, v, ctl, st, rk, c);
        return new Player
        {
            Name = "投手", Position = FieldPosition.Pitcher,
            Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50, Speed = 50, ArmStrength = 50,
            ThrowAccuracy = 50, Fielding = 50, Catching = 50, Bunt = 50, Steal = 50, Baserunning = 50,
            Pitching = new PitcherAttributes
            {
                MaxVelocityKmh = PitcherAttributes.VelocityKmhFromLevel((int)System.Math.Round(vv)),
                Control = (int)System.Math.Round(cc),
                PitchRank = (int)System.Math.Round(rr),
                StaminaPitches = PitcherAttributes.StaminaPitchesFromLevel((int)System.Math.Round(ss)),
                Archetype = type,
                ArchetypeWeight = 1.0,
            },
        };
    }

    [Fact]
    public void PitcherStrength_SameBaseStrengthDifferentArchetype_IsEqual()
    {
        var power = PitcherOf(PitcherArchetype.Power, 57, 57, 57, 57);
        var finesse = PitcherOf(PitcherArchetype.Finesse, 57, 57, 57, 57);
        // 型の上乗せ込みの素の値は大きく離れる（修正前の差）が、地力は同じ。
        Assert.InRange(PreviewWriter.PitcherStrength(power) - PreviewWriter.PitcherStrength(finesse), -0.5, 0.5);   // 差し引き後の端数（整数への丸め）だけ
    }
}
