using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Tests.Saves;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 投げ方の癖（issue #1975 の2本目＝生成）: 自校の新入生・AI校の使い捨て生成・永続ロスターのすべてで
/// 4つが打ち切り正規分布で振られ、<b>既存の生成結果（癖以外）を1ビットも変えない</b>（専用 Fork・不変条件#2）。
/// </summary>
public sealed class DeliveryQuirkGenerationTests
{
    private static readonly RosterCoefficients Rc = new();

    /// <summary>癖を引かない係数（σ=0）。Truncated は乱数を引かずに0を返す＝「癖の生成が無かった世界」。</summary>
    private static readonly RosterCoefficients NoQuirk = new()
    {
        QuirkReleaseHeightSigmaM = 0, QuirkReleaseSideSigmaM = 0, QuirkSpinTiltSigmaDeg = 0, QuirkExtensionSigmaM = 0,
    };

    private static readonly Regex QuirkKey = new("\"quirk\":\\[[^\\]]*\\],?");

    private static string WithoutQuirk(string json) => QuirkKey.Replace(json, "");

    private static List<DevelopingPlayer> Intakes(RosterCoefficients c, int years = 12)
    {
        var all = new List<DevelopingPlayer>();
        for (var y = 1; y <= years; y++)
            all.AddRange(ProspectGenerator.Intake(y, c, new Xoshiro256Random(100UL + (ulong)y)));
        return all;
    }

    private static void AssertShape(IReadOnlyList<DeliveryQuirk> qs)
    {
        void One(Func<DeliveryQuirk, double> f, double sigma, double clip, string name)
        {
            var v = qs.Select(f).ToArray();
            Assert.All(v, x => Assert.InRange(Math.Abs(x), 0.0, clip));
            var mean = v.Average();
            var sd = Math.Sqrt(v.Select(x => (x - mean) * (x - mean)).Average());
            // 平均0（標準誤差の約4倍まで）・σ は打ち切りで少し縮む（±2σ打ち切りの理論値は約0.88σ）。
            Assert.True(Math.Abs(mean) < 4.0 * sigma / Math.Sqrt(v.Length), $"{name} の平均 {mean:F4} が0から離れている");
            Assert.InRange(sd, 0.78 * sigma, 0.98 * sigma);
            Assert.True(v.Distinct().Count() > Math.Min(60, v.Length / 4), $"{name} の値がばらけていない");
        }
        One(q => q.ReleaseHeightOffsetM, Rc.QuirkReleaseHeightSigmaM, Rc.QuirkReleaseHeightClipM, "高さ");
        One(q => q.ReleaseSideOffsetM, Rc.QuirkReleaseSideSigmaM, Rc.QuirkReleaseSideClipM, "横");
        One(q => q.SpinTiltQuirkDeg, Rc.QuirkSpinTiltSigmaDeg, Rc.QuirkSpinTiltClipDeg, "軸");
        One(q => q.ExtensionOffsetM, Rc.QuirkExtensionSigmaM, Rc.QuirkExtensionClipM, "エクステンション");
    }

    [Fact]
    public void Sample_IsTruncatedNormal_AroundZero_OnTheSaveGrid()
    {
        var root = new Xoshiro256Random(7);
        var qs = Enumerable.Range(0, 4000).Select(i => DeliveryQuirks.Sample(root.Fork((ulong)i), Rc)).ToList();
        AssertShape(qs);
        // 1mm・0.01° の格子（全国ロスターの圧縮セーブが整数で損失なく往復する前提）
        Assert.All(qs, q =>
        {
            Assert.Equal(Math.Round(q.ExtensionOffsetM * 1000), q.ExtensionOffsetM * 1000, 6);
            Assert.Equal(Math.Round(q.SpinTiltQuirkDeg * 100), q.SpinTiltQuirkDeg * 100, 6);
        });
    }

    [Fact]
    public void Sample_ZeroSigma_DrawsNothing()
    {
        var a = new Xoshiro256Random(9);
        var b = new Xoshiro256Random(9);
        Assert.True(DeliveryQuirks.Sample(a, NoQuirk).IsZero);
        Assert.Equal(b.NextUInt64(), a.NextUInt64());
    }

    // ── 自校の新入生（ProspectGenerator） ──

    [Fact]
    public void Prospects_AllPlayersGetQuirks_ShapedAsCoefficients()
    {
        var players = Intakes(Rc, years: 30);
        Assert.True(players.Count > 300, players.Count.ToString());
        AssertShape(players.Select(DeliveryQuirk.Of).ToList());
        // 投手役に読める選手も持っている（全員に振る）
        Assert.Contains(players, p => PitcherRoleResolver.LeansPitcher(p) && !DeliveryQuirk.Of(p).IsZero);
    }

    [Fact]
    public void Prospects_EverythingButQuirks_IsUnchanged()
    {
        var with = Intakes(Rc, years: 4);
        var without = Intakes(NoQuirk, years: 4);
        Assert.All(without, p => Assert.True(DeliveryQuirk.Of(p).IsZero));
        Assert.Equal(without.Count, with.Count);
        for (var i = 0; i < with.Count; i++)
            Assert.Equal(WithoutQuirk(DevelopingPlayerSaves.ToJson(without[i]).ToString()),
                WithoutQuirk(DevelopingPlayerSaves.ToJson(with[i]).ToString()));
    }

    [Fact]
    public void Prospects_SameSeed_SameQuirks()
    {
        var a = ProspectGenerator.Intake(3, Rc, new Xoshiro256Random(55));
        var b = ProspectGenerator.Intake(3, Rc, new Xoshiro256Random(55));
        Assert.Equal(a.Select(DeliveryQuirk.Of), b.Select(DeliveryQuirk.Of));
    }

    [Fact]
    public void Prospects_ProjectQuirksIntoMatchPlayer()
    {
        var p = ProspectGenerator.Intake(2, Rc, new Xoshiro256Random(8))[0];
        var player = RosterTeamBuilder.ToPlayer(p, FieldPosition.Pitcher);
        Assert.Equal(DeliveryQuirk.Of(p), DeliveryQuirk.Of(player.Pitching));
        Assert.False(DeliveryQuirk.Of(p).IsZero);
    }

    // ── AI校（使い捨て生成・永続ロスター） ──

    private static IEnumerable<Player> AllPlayers(Team t)
        => t.BattingOrder.Concat(t.Reserves).Concat(t.StartingPitcher is { } sp ? new[] { sp } : Array.Empty<Player>());

    private static string PlayerJson(Player p) => WithoutQuirk(PlayerSaves.ToJson(p).ToString());

    [Fact]
    public void StrengthTeamFactory_AllPlayersGetQuirks_EverythingElseUnchanged()
    {
        var quirks = new List<DeliveryQuirk>();
        for (var i = 0; i < 40; i++)
        {
            var with = StrengthTeamFactory.Create(40 + i, "校" + i, new Xoshiro256Random(500UL + (ulong)i), rosterCoeff: Rc);
            var without = StrengthTeamFactory.Create(40 + i, "校" + i, new Xoshiro256Random(500UL + (ulong)i), rosterCoeff: NoQuirk);
            var a = AllPlayers(with).ToList();
            var b = AllPlayers(without).ToList();
            Assert.Equal(b.Count, a.Count);
            for (var k = 0; k < a.Count; k++)
            {
                Assert.True(DeliveryQuirk.Of(b[k].Pitching).IsZero);
                Assert.Equal(PlayerJson(b[k]), PlayerJson(a[k]));
            }
            quirks.AddRange(a.Select(p => DeliveryQuirk.Of(p.Pitching)));
        }
        AssertShape(quirks);
    }

    [Fact]
    public void AiPersistentRoster_AllPlayersGetQuirks_EverythingElseUnchanged()
    {
        var nation = SaveTestFixtures.BuildNation();
        var withDeps = new AiRosterDeps { Roster = Rc };
        var withoutDeps = new AiRosterDeps { Roster = NoQuirk };
        var quirks = new List<DeliveryQuirk>();
        foreach (var school in nation.Schools.Take(12))
        {
            var a = AiRosterFactory.Bootstrap(school, 2, withDeps).Players;
            var b = AiRosterFactory.Bootstrap(school, 2, withoutDeps).Players;
            Assert.Equal(b.Count, a.Count);
            for (var k = 0; k < a.Count; k++)
            {
                Assert.Equal(b[k].Id, a[k].Id);
                Assert.Equal(PlayerJson(b[k].Snapshot), PlayerJson(a[k].Snapshot));
            }
            quirks.AddRange(a.Select(p => DeliveryQuirk.Of(p.Snapshot.Pitching)));
        }
        AssertShape(quirks);
    }

    // ── 転任（AI校 ⇔ 自校）で癖と投法を引き継ぐ ──

    [Fact]
    public void Transfer_KeepsQuirksAndStyle_BothWays()
    {
        var own = ProspectGenerator.Intake(2, Rc, new Xoshiro256Random(77))[0];
        own.ThrowingStyle = ThrowingStyle.Sidearm;
        var ai = TransferRosterConversion.ToAiPlayer(own, 3);
        Assert.Equal(DeliveryQuirk.Of(own), DeliveryQuirk.Of(ai.Snapshot.Pitching));

        var back = TransferRosterConversion.ToDevelopingPlayer(ai, new Xoshiro256Random(1), Rc, new PersonalityCoefficients());
        Assert.Equal(DeliveryQuirk.Of(own), DeliveryQuirk.Of(back));
        Assert.Equal(ThrowingStyle.Sidearm, back.ThrowingStyle);
    }
}
