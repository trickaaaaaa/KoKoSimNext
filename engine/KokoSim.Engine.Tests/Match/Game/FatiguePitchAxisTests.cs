using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 疲れでキレ・球威も落ちる（issue #2153・2026-12-08 オーナー決定 B）。球速・制球と同じ曲線で、変化球はキレ（Sharpness）、
/// ストレートは球威（Power）だけを下げる（もう片方の軸は動かさない）。疲れの出始め・係数0は球種表を変えない。
/// </summary>
public sealed class FatiguePitchAxisTests
{
    private static readonly FatigueCoefficients C = new();

    [Fact]
    public void Defaults_AreTheOwnersStartingValues()
    {
        // 2026-12-08 オーナー決定 B: キレは制球と同じ（目安で −5・超過1球 −0.12）、球威はその半分から。
        Assert.Equal(5.0, C.SharpnessDropAtGuideline);
        Assert.Equal(0.12, C.SharpnessDropPerOverPitch);
        Assert.Equal(2.5, C.StuffDropAtGuideline);
        Assert.Equal(0.06, C.StuffDropPerOverPitch);
    }
    private const double Stamina = 100.0;

    private static PitcherAttributes Pitcher() => new()
    {
        MaxVelocityKmh = 140, Control = 60, StaminaPitches = Stamina, PitchRank = 60,
        Repertoire = new[]
        {
            new PitchSlot { Type = PitchType.Fastball, Power = 60, Sharpness = 55 },
            new PitchSlot { Type = PitchType.Slider, Power = 45, Sharpness = 70 },
            new PitchSlot { Type = PitchType.Fork, Power = 40, Sharpness = 50 },
        },
    };

    [Fact]
    public void Drops_FollowTheSameCurveAsVelocityAndControl()
    {
        Assert.Equal((0.0, 0.0), PitchingFatigue.PitchAxisDrops(Stamina * C.OnsetRatio, Stamina, C));
        var (s, p) = PitchingFatigue.PitchAxisDrops(Stamina, Stamina, C);
        Assert.Equal(5.0, s, 9);
        Assert.Equal(2.5, p, 9);
        (s, p) = PitchingFatigue.PitchAxisDrops(Stamina + 25, Stamina, C);
        Assert.Equal(5.0 + 25 * 0.12, s, 9);
        Assert.Equal(2.5 + 25 * 0.06, p, 9);
        // 目安の手前は球速・制球と同じ二次の立ち上がり（比が同じ）。
        var (v, _) = PitchingFatigue.Drops(Stamina * 0.9, Stamina, C);
        (s, _) = PitchingFatigue.PitchAxisDrops(Stamina * 0.9, Stamina, C);
        Assert.Equal(v / C.VelocityDropAtGuidelineKmh, s / C.SharpnessDropAtGuideline, 9);
    }

    [Fact]
    public void Effective_LowersOnlyTheActiveAxisOfEachPitch()
    {
        var tired = PitchingFatigue.Effective(Pitcher(), Stamina + 25, C);   // キレ −8・球威 −4
        var rep = tired.Repertoire!;
        Assert.Equal(56, rep[0].Power);       // ストレート: 球威だけ
        Assert.Equal(55, rep[0].Sharpness);
        Assert.Equal(62, rep[1].Sharpness);   // 変化球: キレだけ
        Assert.Equal(45, rep[1].Power);
        Assert.Equal(42, rep[2].Sharpness);
        Assert.Equal(40, rep[2].Power);
        Assert.Equal(56, tired.PitchRank);    // 球種表が無いときの土台（ストレート）
    }

    [Fact]
    public void ZeroCoefficients_AndFreshPitcher_KeepTheRepertoireAsIs()
    {
        var p = Pitcher();
        var off = C with
        {
            SharpnessDropAtGuideline = 0.0, SharpnessDropPerOverPitch = 0.0, StuffDropAtGuideline = 0.0, StuffDropPerOverPitch = 0.0,
        };
        Assert.Same(p.Repertoire, PitchingFatigue.Effective(p, Stamina + 25, off).Repertoire);
        Assert.Equal(p.PitchRank, PitchingFatigue.Effective(p, Stamina + 25, off).PitchRank);
        Assert.Same(p, PitchingFatigue.Effective(p, Stamina * C.OnsetRatio, C));
        // 出始めのわずかな低下は四捨五入で0＝球種表は同じ参照。
        Assert.Same(p.Repertoire, PitchingFatigue.Effective(p, Stamina * C.OnsetRatio + 1, C).Repertoire);
    }

    [Fact]
    public void Axis_StaysWithinOneToHundred()
    {
        var weak = Pitcher() with { Repertoire = new[] { new PitchSlot { Type = PitchType.Curve, Power = 1, Sharpness = 3 } } };
        Assert.Equal(1, PitchingFatigue.Effective(weak, Stamina + 200, C).Repertoire![0].Sharpness);
    }
}
