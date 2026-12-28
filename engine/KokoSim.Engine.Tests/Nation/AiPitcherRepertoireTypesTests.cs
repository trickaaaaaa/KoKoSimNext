using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 相手校の投手の持ち球（issue #3382）: 変化球は自校と同じ一覧から、自校の新入生と同じ重み
/// （スローカーブ・スイーパーはほかの半分・#3256）で重複なしに選ぶ。
/// 旧実装は全員が「ストレート＋スライダー＋フォーク」だった。球種の抽選は専用 Fork＝主RNGの消費列は不変。
/// </summary>
public sealed class AiPitcherRepertoireTypesTests
{
    private static Team TeamOf(int schoolId) =>
        StrengthTeamFactory.Create(50, "A", StrengthTeamFactory.SeedFor(schoolId, 1));

    // DH なしでは先発投手は打順の投手スロットにいる（DH 制なら StartingPitcher）。
    private static IReadOnlyList<PitchSlot> StarterRepertoire(Team t) =>
        (t.StartingPitcher ?? t.BattingOrder[t.PitcherSlot]).Pitching.Repertoire!;

    [Fact]
    public void BreakingTypes_AreAllNonFastballTypes_InDeclarationOrder()
    {
        var expected = Enum.GetValues(typeof(PitchType)).Cast<PitchType>().Where(t => t != PitchType.Fastball).ToArray();
        Assert.Equal(expected, PitchSlot.BreakingTypes);
    }

    [Fact]
    public void Starters_UseEveryBreakingType_AtTheSameRateAsOwnRecruits()
    {
        const int teams = 800;
        var c = new RosterCoefficients();
        var counts = PitchSlot.BreakingTypes.ToDictionary(t => t, _ => 0);
        for (var id = 0; id < teams; id++)
        {
            foreach (var s in StarterRepertoire(TeamOf(id)).Where(s => PitchSlot.IsBreaking(s.Type)))
            {
                counts[s.Type]++;
            }
        }

        Assert.Equal(teams * StrengthTeamFactory.AiBreakingPitchCount, counts.Values.Sum());
        Assert.Equal(2, StrengthTeamFactory.AiBreakingPitchCount);   // 下の期待値は「2つ選ぶ」ときの式
        var total = PitchSlot.BreakingTypes.Sum(c.ProspectPitchWeight);
        foreach (var (type, n) in counts)
        {
            // 重み付き・重複なしで2つ選ぶときに、その球種が入る確率（1つ目で当たる＋ほかの球種の次に当たる）
            var w = c.ProspectPitchWeight(type);
            var p = w / total + PitchSlot.BreakingTypes.Where(t => t != type)
                .Sum(t => c.ProspectPitchWeight(t) / total * (w / (total - c.ProspectPitchWeight(t))));
            // ふつうの球種 約177（σ≈12）・重み半分の2球種 約92（σ≈9）。±4σ を越えたら偏りとみなす
            var sd = Math.Sqrt(teams * p * (1 - p));
            Assert.True(Math.Abs(n - teams * p) < 4 * sd, $"{type}: {n}（期待 {teams * p:0}・σ {sd:0.0}）");
        }
    }

    [Fact]
    public void Repertoire_HasFastballFirst_AndNoDuplicateTypes()
    {
        var checkedCount = 0;
        for (var id = 0; id < 200; id++)
        {
            var t = TeamOf(id);
            foreach (var p in StrengthTeamFactory.AllPlayers(t))
            {
                var rep = p.Pitching.Repertoire;
                if (rep is null) continue;
                Assert.Equal(PitchType.Fastball, rep[0].Type);
                Assert.Equal(rep.Count, rep.Select(s => s.Type).Distinct().Count());
                checkedCount++;
            }
            Assert.Equal(1 + StrengthTeamFactory.AiBreakingPitchCount, StarterRepertoire(t).Count);
        }
        Assert.True(checkedCount >= 200, $"確かめた持ち球 {checkedCount} 件");
    }

    [Fact]
    public void SameSeed_GivesSameRepertoire()
    {
        for (var id = 0; id < 50; id++)
        {
            Assert.Equal(StarterRepertoire(TeamOf(id)), StarterRepertoire(TeamOf(id)));
        }
    }

    /// <summary>
    /// 主RNGの消費は旧実装（Grade を4回）と同じ・ランクも旧実装と同じ値＝球種以外の能力は1つも変わらない。
    /// </summary>
    [Fact]
    public void AiRepertoire_ConsumesMainRngLikeTheOldFixedRepertoire()
    {
        for (ulong seed = 1; seed <= 100; seed++)
        {
            const int rank = 55;
            var a = new Xoshiro256Random(seed);
            var b = new Xoshiro256Random(seed);
            var rep = StrengthTeamFactory.AiRepertoire(rank, new RosterCoefficients(), a, new Xoshiro256Random(seed ^ 0xABCDUL));

            // 旧実装: Slider(Power, Sharpness) → Fork(Power, Sharpness) の順に N(rank, 8) を丸めて [1,100]。
            int OldGrade() => (int)Math.Clamp(Math.Round(b.NextGaussian(rank, 8)), 1, AbilityScale.PhysMax100);
            var old = new[] { (OldGrade(), OldGrade()), (OldGrade(), OldGrade()) };

            Assert.Equal(rank, rep[0].Power);
            Assert.Equal(rank, rep[0].Sharpness);
            Assert.Equal(old[0], (rep[1].Power, rep[1].Sharpness));
            Assert.Equal(old[1], (rep[2].Power, rep[2].Sharpness));
            Assert.Equal(b.NextUInt64(), a.NextUInt64());   // 主RNGの位置が同じ
        }
    }
}
