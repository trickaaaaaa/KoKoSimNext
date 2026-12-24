using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 投手総合（TeamStrengthProfile.PitcherComposite）は球質タイプの上乗せを差し引いた地力で測る（issue #1302）。
/// 上乗せは試合の失点が型によらず揃うよう校正してあり合計は揃っていない（本格 +6・技巧 −2・軟投 −5）ので、
/// 差し引かないと同じ地力でも型で投手力ランクが動く。
/// </summary>
public sealed class TeamStrengthArchetypeNeutralityTests
{
    private static readonly TeamStrengthCoefficients C = new();
    private static readonly PitcherArchetypeCoefficients Ac = new();

    // 地力（型を当てる前）の4能力 → 型を当てた選手を作る。
    private static DevelopingPlayer Pitcher(PitcherArchetype? type, double v, double ctl, double st, double rk)
    {
        var (av, ac, ast, ar) = PitcherArchetypes.Apply(type, v, ctl, st, rk, Ac);
        var p = new DevelopingPlayer { Archetype = type };
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        p.SetLevel(AbilityKind.Velocity, (int)System.Math.Round(av));
        p.SetLevel(AbilityKind.Control, (int)System.Math.Round(ac));
        p.SetLevel(AbilityKind.Stamina, (int)System.Math.Round(ast));
        p.SetLevel(AbilityKind.PitchRank, (int)System.Math.Round(ar));
        return p;
    }

    [Theory]
    [InlineData(PitcherArchetype.Power)]
    [InlineData(PitcherArchetype.Finesse)]
    [InlineData(PitcherArchetype.SoftToss)]
    [InlineData(PitcherArchetype.Flamethrower)]
    [InlineData(PitcherArchetype.Pinpoint)]
    [InlineData(PitcherArchetype.BreakingBallArtist)]
    public void SameBaseStrength_GivesSamePitcherComposite_RegardlessOfArchetype(PitcherArchetype type)
    {
        var balanced = TeamStrengthProfile.PitcherComposite(Pitcher(PitcherArchetype.Balanced, 60, 60, 60, 60), C);
        var typed = TeamStrengthProfile.PitcherComposite(Pitcher(type, 60, 60, 60, 60), C);
        Assert.Equal(balanced, typed, 0.6); // 能力値の整数丸めぶんだけ許す
    }

    [Fact]
    public void NoArchetype_IsUnchanged()
    {
        var p = Pitcher(null, 60, 55, 50, 45);
        var expected = 60 * C.VelocityWeight + 55 * C.ControlWeight + 50 * C.StaminaWeight + 45 * C.PitchRankWeight;
        Assert.Equal(expected, TeamStrengthProfile.PitcherComposite(p, C), 1e-9);
    }

    // 自校の選手は上乗せを投手らしさ wRole で薄めて当てている（issue #2535）。同じ割合で戻せば型によらず揃う。
    private static DevelopingPlayer WeightedPitcher(PitcherArchetype type, double w, double v, double ctl, double st, double rk)
    {
        var f = 1.0 + (PitcherArchetypes.ControlFactor(type, Ac) - 1.0) * w;
        var (dv, dc, ds, dr) = PitcherArchetypes.Offsets(type, Ac);
        var p = new DevelopingPlayer { Archetype = type, ArchetypeWeight = w };
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        p.SetLevel(AbilityKind.Velocity, (int)System.Math.Round(v + dv * w));
        p.SetLevel(AbilityKind.Control, (int)System.Math.Round(ctl * f + dc * w));
        p.SetLevel(AbilityKind.Stamina, (int)System.Math.Round(st + ds * w));
        p.SetLevel(AbilityKind.PitchRank, (int)System.Math.Round(rk + dr * w));
        return p;
    }

    [Theory]
    [InlineData(PitcherArchetype.Flamethrower, 1.0)]
    [InlineData(PitcherArchetype.Flamethrower, 0.6)]
    [InlineData(PitcherArchetype.Pinpoint, 0.6)]
    [InlineData(PitcherArchetype.SoftToss, 0.3)]
    public void OwnSchoolPitcher_SameBaseStrength_GivesSameComposite_WhenWeighted(PitcherArchetype type, double w)
    {
        var balanced = TeamStrengthProfile.PitcherComposite(Pitcher(PitcherArchetype.Balanced, 60, 60, 60, 60), C);
        var typed = TeamStrengthProfile.PitcherComposite(WeightedPitcher(type, w, 60, 60, 60, 60), C);
        Assert.Equal(balanced, typed, 0.6);
    }

    [Fact]
    public void Archetype_SurvivesSaveRoundTrip_AndOldSaveReadsAsNone()
    {
        var p = WeightedPitcher(PitcherArchetype.Flamethrower, 0.7, 60, 60, 60, 60);
        var json = global::KokoSim.Engine.Saves.DevelopingPlayerSaves.ToJson(p);
        var back = global::KokoSim.Engine.Saves.DevelopingPlayerSaves.FromJson(json);
        Assert.Equal(PitcherArchetype.Flamethrower, back.Archetype);
        Assert.Equal(0.7, back.ArchetypeWeight, 1e-9);

        var old = global::KokoSim.Engine.Saves.DevelopingPlayerSaves.ToJson(new DevelopingPlayer());
        var oldBack = global::KokoSim.Engine.Saves.DevelopingPlayerSaves.FromJson(old);
        Assert.Null(oldBack.Archetype);
        Assert.Equal(1.0, oldBack.ArchetypeWeight, 1e-9);
    }

    // 転任（自校→AI校→自校）の往復でも型と割合を落とさない（#2535）。
    [Fact]
    public void Transfer_RoundTrip_KeepsArchetypeAndWeight()
    {
        var dp = WeightedPitcher(PitcherArchetype.Pinpoint, 0.6, 60, 60, 60, 60);
        var ai = global::KokoSim.Engine.Career.TransferRosterConversion.ToAiPlayer(dp, 3);
        Assert.Equal(PitcherArchetype.Pinpoint, ai.Snapshot.Pitching.Archetype);
        Assert.Equal(0.6, ai.Snapshot.Pitching.ArchetypeWeight, 1e-9);
        var back = global::KokoSim.Engine.Career.TransferRosterConversion.ToDevelopingPlayer(
            ai, new KokoSim.Engine.Core.Xoshiro256Random(5), new RosterCoefficients(), new PersonalityCoefficients());
        Assert.Equal(PitcherArchetype.Pinpoint, back.Archetype);
        Assert.Equal(0.6, back.ArchetypeWeight, 1e-9);
    }

    // 実際の生成（Intake）の経路: 丸め・床・頭打ちを通った型つきの選手で、型の上乗せぶんが割合どおりに差し引かれる。
    [Fact]
    public void Intake_TypedPitchers_CarryWeightInRange()
    {
        var typed = 0;
        for (var year = 1; year <= 6; year++)
            foreach (var p in ProspectGenerator.Intake(year, new RosterCoefficients(), new KokoSim.Engine.Core.Xoshiro256Random((ulong)year)))
            {
                if (p.Archetype is null) continue;
                typed++;
                Assert.InRange(p.ArchetypeWeight, 0.0, 1.0);
            }
        Assert.True(typed > 0);
    }

    [Fact]
    public void LeansPitcherShare_BarelyMoves_WhenArchetypeIsSubtracted()
    {
        int with = 0, without = 0, n = 0, diff = 0;
        for (var year = 1; year <= 40; year++)
            foreach (var p in ProspectGenerator.Intake(year, new RosterCoefficients(), new KokoSim.Engine.Core.Xoshiro256Random((ulong)(1000 + year))))
            {
                var a = PitcherRoleResolver.LeansPitcher(p);
                var q = p.Clone(); q.Archetype = null;
                var b = PitcherRoleResolver.LeansPitcher(q);
                n++; if (a) with++; if (b) without++; if (a != b) diff++;
            }
        // 測定（#2535・411人）: 差し引く 135人／差し引かない 135人・判定が変わった人 0。投手寄りの割合は大きく動かない。
        Assert.True(diff <= n * 0.03, $"判定が変わった人 {diff}/{n}");
    }
}
