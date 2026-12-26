using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>
/// 投げ方の癖（issue #1975・v59）のセーブ。v59 は自校・入部予定・スカウト候補・全国ロスター（圧縮形式）で往復する。
/// v58 以前（キーが無い）は <see cref="DeliveryQuirkSaveMigration"/> が生成と同じ分布から決定論的に埋める
/// （同じセーブは何度読んでも同じ値）。再現トークンの指紋にも入る（癖0の選手は従来の指紋のまま）。
/// </summary>
public sealed class DeliveryQuirkSaveTests
{
    private static readonly RosterCoefficients Rc = new();

    // 自校側（キー付き）: "quirk":[a,b,c,d]
    private static readonly Regex QuirkKey = new("\"quirk\":\\[[^\\]]*\\],?");
    // 全国ロスター（v61 以降・詰めたバイト列）は項目名の表に名前がある。知らない名前に替える＝その項目が無いセーブと同じに読む（PitcherSenseSaveMigrationTests と同じ作法）。
    private static readonly string[] CompactQuirkColumns = { "quirkTilt", "quirkHeight", "quirkSide", "quirkExtension" };

    /// <summary>v59 の JSON から癖を消し、版を v58 に戻す（v58 以前のセーブの形）。</summary>
    private static string AsLegacyV58(string json)
    {
        Assert.Contains("\"quirk\":", json);
        json = QuirkKey.Replace(json, "");
        foreach (var col in CompactQuirkColumns)
        {
            // 置き換えが実際に起きたことを先に確かめる（起きないと全国側が旧形にならず、移行を消しても緑になる）
            Assert.Contains($"\"{col}\"", json);
            json = json.Replace($"\"{col}\"", $"\"droppedForLegacyTest_{col}\"");
            Assert.DoesNotContain($"\"{col}\"", json);
        }
        Assert.DoesNotContain("\"quirk\"", json);
        return json.Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":58");
    }

    private static List<DevelopingPlayer> Roster()
        => ProspectGenerator.Intake(2, Rc, new Xoshiro256Random(31)).ToList();

    private static SaveState State(ulong masterSeed)
    {
        var nation = SaveTestFixtures.BuildNation();
        return new SaveState
        {
            MasterSeed = masterSeed,
            Roster = Roster(),
            Incoming = SaveTestFixtures.BuildIncomingClass(),
            Scouting = SaveTestFixtures.BuildScoutingState(),
            NationRosters = new List<AiSchoolRoster> { AiRosterFactory.Bootstrap(nation.Schools[0], 2, new AiRosterDeps()) },
        };
    }

    private static IEnumerable<DeliveryQuirk> OwnQuirks(SaveState s)
        => s.Roster.Concat(s.Incoming!.Players).Concat(s.Scouting!.Candidates.Select(c => c.Player)).Select(DeliveryQuirk.Of);

    private static IEnumerable<DeliveryQuirk> AiQuirks(SaveState s)
        => s.NationRosters.SelectMany(r => r.Players).Select(p => DeliveryQuirk.Of(p.Snapshot.Pitching));

    [Fact]
    public void CurrentVersion_IsAtLeastTheIntroducedVersion()
        => Assert.True(SaveCodec.CurrentVersion >= DeliveryQuirkSaveMigration.IntroducedVersion);

    [Fact]
    public void RoundTrip_KeepsQuirks_Everywhere()
    {
        var src = State(5);
        Assert.All(OwnQuirks(src), q => Assert.False(q.IsZero));
        Assert.All(AiQuirks(src), q => Assert.False(q.IsZero));

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(src), out var s, out var err), err);
        Assert.Equal(OwnQuirks(src), OwnQuirks(s));
        Assert.Equal(AiQuirks(src), AiQuirks(s));
    }

    [Fact]
    public void LegacySave_FillsQuirksDeterministically_ShapedLikeGeneration()
    {
        var src = State(12345);
        var json = AsLegacyV58(SaveCodec.Serialize(src));

        Assert.True(SaveCodec.TryDeserialize(json, out var a, out var e1), e1);
        // 全国ロスターの癖は旧形で消えているので、元の値とは別に埋め直される（全国側の移行を消すと元の値のまま／0 になり赤）
        Assert.NotEmpty(AiQuirks(src));
        Assert.NotEqual(AiQuirks(src), AiQuirks(a));
        Assert.True(SaveCodec.TryDeserialize(json, out var b, out var e2), e2);
        Assert.Equal(OwnQuirks(a), OwnQuirks(b));
        Assert.Equal(AiQuirks(a), AiQuirks(b));

        var all = OwnQuirks(a).Concat(AiQuirks(a)).ToList();
        Assert.All(all, q =>
        {
            Assert.False(q.IsZero);
            Assert.InRange(Math.Abs(q.ReleaseHeightOffsetM), 0, Rc.QuirkReleaseHeightClipM);
            Assert.InRange(Math.Abs(q.ReleaseSideOffsetM), 0, Rc.QuirkReleaseSideClipM);
            Assert.InRange(Math.Abs(q.SpinTiltQuirkDeg), 0, Rc.QuirkSpinTiltClipDeg);
            Assert.InRange(Math.Abs(q.ExtensionOffsetM), 0, Rc.QuirkExtensionClipM);
        });
        Assert.True(all.Select(q => q.ExtensionOffsetM).Distinct().Count() > Math.Min(60, all.Count / 4));

        // 移行後に v59 で保存し直すと、その値のまま往復する（次に読んでも同じ）。
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(a), out var c, out var e3), e3);
        Assert.Equal(OwnQuirks(a), OwnQuirks(c));
        Assert.Equal(AiQuirks(a), AiQuirks(c));
    }

    [Fact]
    public void LegacySave_DifferentMasterSeed_GivesDifferentQuirks()
    {
        var roster = Roster();
        string Legacy(ulong seed) => AsLegacyV58(SaveCodec.Serialize(new SaveState { MasterSeed = seed, Roster = roster }));
        Assert.True(SaveCodec.TryDeserialize(Legacy(1), out var a, out _));
        Assert.True(SaveCodec.TryDeserialize(Legacy(2), out var b, out _));
        Assert.NotEqual(a.Roster.Select(DeliveryQuirk.Of), b.Roster.Select(DeliveryQuirk.Of));
    }

    [Fact]
    public void LegacyPlayerJson_WithoutQuirk_ReadsAsZero()
    {
        // 注目試合の再生データ（PlayerSaves 経由）は移行しない＝記録した時点の癖0のまま読む。
        var p = new Player { Pitching = PitcherAttributes.LeagueAverage with { ExtensionOffsetM = 0.12, SpinTiltQuirkDeg = -3.5 } };
        var json = PlayerSaves.ToJson(p).ToString();
        var back = PlayerSaves.PlayerFromJson(JsonValue.Parse(json).AsObject());
        Assert.Equal(0.12, back.Pitching.ExtensionOffsetM);
        Assert.Equal(-3.5, back.Pitching.SpinTiltQuirkDeg);

        var legacy = PlayerSaves.PlayerFromJson(JsonValue.Parse(QuirkKey.Replace(json, "")).AsObject());
        Assert.True(DeliveryQuirk.Of(legacy.Pitching).IsZero);
    }

    // ── 再現トークンの指紋 ──

    [Fact]
    public void ReproFingerprint_IncludesQuirks_ButQuirklessFixturesAreUnchanged()
    {
        var away = GameResultDigestTeam("A");
        var home = GameResultDigestTeam("H");
        var ctx = new GameContext();
        var baseFp = ReproToken.Fingerprint(away, home, ctx);

        // 癖0を明示しても同じ（何も足さない）
        Team WithExt(Team t, double e)
        {
            var order = t.BattingOrder.ToList();
            order[t.PitcherSlot] = order[t.PitcherSlot] with { Pitching = order[t.PitcherSlot].Pitching with { ExtensionOffsetM = e } };
            return t with { BattingOrder = order };
        }
        Assert.Equal(baseFp, ReproToken.Fingerprint(WithExt(away, 0.0), home, ctx));
        var fp1 = ReproToken.Fingerprint(WithExt(away, 0.15), home, ctx);
        var fp2 = ReproToken.Fingerprint(WithExt(away, -0.15), home, ctx);
        Assert.NotEqual(baseFp, fp1);
        Assert.NotEqual(fp1, fp2);
    }

    private static Team GameResultDigestTeam(string name) => KokoSim.Engine.Tests.Match.Game.DeterminismCards.Team(name);
}
