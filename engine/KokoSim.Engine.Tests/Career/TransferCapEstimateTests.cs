using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Career;

/// <summary>
/// 転任先から引き継いだ部員の才能上限が、新入生と同じ式で推定されること（issue #3065・設計書04 §1.3）。
/// 怪物（逸材扱い）の足の圧縮免除・晩成の精神力／リードの上乗せ・リードの野球脳相関。
/// </summary>
public sealed class TransferCapEstimateTests
{
    private static AiPlayer Make(PhenomType phenom)
    {
        var dp = new DevelopingPlayer { Mental = 40, Lead = 40, Leadership = 50, Grade = 1, Phenom = phenom };
        PitcherRoleResolver.SeedAptitudeForRole(dp, false);
        foreach (var k in AbilityKinds.All) { dp.SetLevel(k, 40); dp.SetCap(k, 60); }
        return TransferRosterConversion.ToAiPlayer(dp, 1);
    }

    private static DevelopingPlayer Convert(AiPlayer ai, ulong seed)
        => TransferRosterConversion.ToDevelopingPlayer(
            ai, new Xoshiro256Random(seed), new RosterCoefficients(), new PersonalityCoefficients());

    [Fact]
    public void Phenom_SpeedCap_IsNotCompressed()
    {
        var normal = Make(PhenomType.None);
        var phenom = Make(PhenomType.Ace); // 剛腕＝走力が主軸でない型
        double gapNormal = 0, gapPhenom = 0;
        const int n = 300;
        for (ulong s = 1; s <= n; s++)
        {
            gapNormal += Convert(normal, s).Cap(AbilityKind.Speed) - 40;
            gapPhenom += Convert(phenom, s).Cap(AbilityKind.Speed) - 40;
        }
        // 圧縮（0.4倍）が掛かるかどうかの差。免除されると平均の伸びしろは約2.5倍になる。
        Assert.True(gapPhenom / n > gapNormal / n * 1.8, $"phenom {gapPhenom / n:F1} normal {gapNormal / n:F1}");
    }

    [Fact]
    public void Phenom_DoesNotChange_OtherCaps_NorTheRngOrder()
    {
        var normal = Make(PhenomType.None);
        var phenom = Make(PhenomType.Ace);
        for (ulong s = 1; s <= 30; s++)
        {
            var a = Convert(normal, s);
            var b = Convert(phenom, s);
            foreach (var k in AbilityKinds.All.Where(k => k != AbilityKind.Speed))
                Assert.Equal(a.Cap(k), b.Cap(k));
            Assert.Equal(a.MentalCap, b.MentalCap);
            Assert.Equal(a.LeadCap, b.LeadCap);
        }
    }

    [Fact]
    public void LateGrowth_AddsTheCapBonus_ToMentalAndLead()
    {
        var ai = Make(PhenomType.None);
        var late = new List<DevelopingPlayer>();
        var other = new List<DevelopingPlayer>();
        for (ulong s = 1; s <= 600; s++)
        {
            var p = Convert(ai, s);
            (p.GrowthType == GrowthType.Late ? late : other).Add(p);
        }
        Assert.True(late.Count > 20 && other.Count > 20);
        var bonus = new RosterCoefficients().LateCapBonus;
        Assert.True(late.Average(p => p.MentalCap) - other.Average(p => p.MentalCap) > bonus * 0.6);
        Assert.True(late.Average(p => p.LeadCap) - other.Average(p => p.LeadCap) > bonus * 0.6);
    }

    [Fact]
    public void LeadCap_FollowsMental_LikeNewcomers()
    {
        double Mean(int mental)
        {
            var dp = new DevelopingPlayer { Mental = mental, Lead = 40, Leadership = 50, Grade = 1 };
            PitcherRoleResolver.SeedAptitudeForRole(dp, false);
            foreach (var k in AbilityKinds.All) { dp.SetLevel(k, 40); dp.SetCap(k, 60); }
            dp.Mental = mental; // SetLevel で書き換わらないよう念のため
            var ai = TransferRosterConversion.ToAiPlayer(dp, 1);
            double sum = 0;
            for (ulong s = 1; s <= 300; s++) sum += Convert(ai, s).LeadCap;
            return sum / 300;
        }
        // 野球脳 +40 の差 × LeadCapMentalCorr(0.15) ≒ +6
        Assert.True(Mean(80) - Mean(40) > 4.0);
    }
}
