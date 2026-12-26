using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using KokoSim.Engine.Tests.Saves;
using Xunit;

namespace KokoSim.Engine.Tests.Players;

/// <summary>
/// 隠し能力の定義表と入れ物（親 issue #2043・設計書25 §2.7）。本物の表には第1陣（#2045）以降の行が入っている。
/// 仕組みはテスト用の表（<see cref="TestCatalog"/>）で確かめ、本物の表に対しては「全行が生成・セーブ・写しを通る」形で見張る。
/// </summary>
public sealed class HiddenTraitTests
{
    private static readonly RosterCoefficients Rc = new();

    private static readonly HiddenTraitDefinition Phys = new(
        "test_pull_deg", "打者:テスト（°）", HiddenTraitRole.Batter, HiddenTraitKind.Physical, AbilityEntry.None, "°",
        0xAAA1UL, 0.01, _ => 4.0, _ => 8.0);

    private static readonly HiddenTraitDefinition Lv = new(
        "test_attack_lv", "投手:テスト（Lv）", HiddenTraitRole.Pitcher, HiddenTraitKind.Level, AbilityEntry.Pitching,
        AbilityCatalog.LvUnit, 0xAAA2UL, 1.0, _ => 10.0, _ => 20.0);

    private static readonly IReadOnlyList<HiddenTraitDefinition> TestCatalog = new[] { Phys, Lv };

    // ===== 入れ物 =====

    [Fact]
    public void Missing_ReadsAsNeutral()
    {
        Assert.Equal(0.0, HiddenTraits.Empty.Get(Phys));
        Assert.Equal(AbilityScale.AverageDisplay, HiddenTraits.Empty.Get(Lv));
        Assert.False(HiddenTraits.Empty.Has(Phys.Id));
    }

    [Fact]
    public void With_IsOrderIndependent_AndValueEqual()
    {
        var a = HiddenTraits.Empty.With("b", 2.0).With("a", 1.0);
        var b = HiddenTraits.Empty.With("a", 1.0).With("b", 2.0);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal("a=1;b=2;", a.ToFingerprint());
        Assert.NotEqual(a, b.With("b", 2.5));
        Assert.Same(a, a.With("a", 1.0));   // 同じ値なら写しを作らない
        Assert.Equal(HiddenTraits.Empty.With("b", 2.0), a.Without("a"));
        Assert.Same(HiddenTraits.Empty, HiddenTraits.Empty.With("x", 1).Without("x"));
        Assert.Throws<ArgumentException>(() => a.With("c", double.NaN));
    }

    [Fact]
    public void Player_WithHidden_WritesPlayerAndPitcherCopy_AndToBatterCarriesIt()
    {
        var h = HiddenTraits.Empty.With(Phys.Id, 3.25).With(Lv.Id, 60);
        var p = new Player().WithHidden(h);
        Assert.Equal(h, p.Hidden);
        Assert.Equal(h, p.Pitching.Hidden);
        Assert.Equal(h, p.ToBatter(AbilityEffectCoefficients.Identity).Hidden);
        Assert.Equal(new Player().WithHidden(h), p);   // 値の等価（record の等価に入る）
        Assert.NotEqual(new Player(), p);
    }

    // ===== 生成 =====

    [Fact]
    public void Sample_IsDeterministic_WithinClip_AndOnTheGrid()
    {
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var t = HiddenTraitSampler.Sample(new Xoshiro256Random(seed), Rc, TestCatalog);
            Assert.Equal(t, HiddenTraitSampler.Sample(new Xoshiro256Random(seed), Rc, TestCatalog));
            Assert.Equal(2, t.Count);
            var pull = t.Get(Phys);
            Assert.InRange(pull, -8.0, 8.0);
            Assert.Equal(Math.Round(pull, 2), pull);
            var lv = t.Get(Lv);
            Assert.InRange(lv, AbilityScale.AverageDisplay - 20, AbilityScale.AverageDisplay + 20);
            Assert.Equal(Math.Round(lv), lv);
        }
    }

    [Fact]
    public void Sample_RowsAreIndependent_AddingOrReorderingRowsKeepsOtherValues()
    {
        for (ulong seed = 1; seed <= 50; seed++)
        {
            var only = HiddenTraitSampler.Sample(new Xoshiro256Random(seed), Rc, new[] { Phys });
            var both = HiddenTraitSampler.Sample(new Xoshiro256Random(seed), Rc, new[] { Lv, Phys });
            Assert.Equal(only.Get(Phys), both.Get(Phys));
        }
    }

    [Fact]
    public void Sample_DoesNotConsumeTheParentStream()
    {
        var used = new Xoshiro256Random(7);
        HiddenTraitSampler.Sample(used, Rc, TestCatalog);
        Assert.Equal(new Xoshiro256Random(7).NextDouble(), used.NextDouble());
    }

    [Fact]
    public void Sample_SpreadMatchesSigma_AndLevelStaysOnTheScale()
    {
        var values = Enumerable.Range(1, 4000)
            .Select(i => HiddenTraitSampler.Sample(new Xoshiro256Random((ulong)i), Rc, new[] { Phys }).Get(Phys)).ToArray();
        var mean = values.Average();
        var sd = Math.Sqrt(values.Select(v => (v - mean) * (v - mean)).Average());
        Assert.InRange(mean, -0.2, 0.2);
        Assert.InRange(sd, 3.3, 4.0);   // ±2σ で打ち切った正規分布の sd は σ×0.88

        var wide = Lv with { Sigma = _ => 200.0, Clip = _ => 400.0 };
        for (ulong seed = 1; seed <= 200; seed++)
            Assert.InRange(HiddenTraitSampler.Sample(new Xoshiro256Random(seed), Rc, new[] { wide }).Get(wide), 1, 99);
    }

    [Fact]
    public void Generators_GiveEveryRowOfTheCatalog()
    {
        // 本物の表の全行を生成が振っているか。行の足し忘れ・写し忘れを見張る。
        var ids = HiddenTraitCatalog.All.Select(d => d.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        foreach (var dp in ProspectGenerator.Intake(1, Rc, new Xoshiro256Random(11)))
        {
            Assert.Equal(ids, dp.Hidden.Entries.Select(e => e.Key).ToArray());
            var p = RosterTeamBuilder.ToPlayer(dp, FieldPosition.Pitcher);
            Assert.Equal(dp.Hidden, p.Hidden);
            Assert.Equal(dp.Hidden, p.Pitching.Hidden);
        }
        var school = SaveTestFixtures.BuildNation().Schools[0];
        foreach (var ai in AiRosterFactory.Bootstrap(school, 1, new AiRosterDeps()).Players)
        {
            Assert.Equal(ids, ai.Snapshot.Hidden.Entries.Select(e => e.Key).ToArray());
            Assert.Equal(ai.Snapshot.Hidden, ai.Snapshot.Pitching.Hidden);
        }
    }

    // ===== 写し =====

    [Fact]
    public void Projection_Clone_AndTransfer_CarryTheValues()
    {
        var h = HiddenTraits.Empty.With(Phys.Id, -2.5).With(Lv.Id, 55);
        var dp = ProspectGenerator.Intake(1, Rc, new Xoshiro256Random(3)).First();
        dp.Hidden = h;

        Assert.Equal(h, dp.Clone().Hidden);
        var p = RosterTeamBuilder.ToPlayer(dp, FieldPosition.Shortstop);
        Assert.Equal(h, p.Hidden);
        Assert.Equal(h, p.Pitching.Hidden);

        var ai = TransferRosterConversion.ToAiPlayer(dp, 1);
        Assert.Equal(h, ai.Snapshot.Hidden);
        var back = TransferRosterConversion.ToDevelopingPlayer(ai, new Xoshiro256Random(5), Rc, new PersonalityCoefficients());
        Assert.Equal(h, back.Hidden);
    }

    // ===== セーブ =====

    [Fact]
    public void PlayerSave_RoundTripsBothCopies_AndWritesNothingWhenEmpty()
    {
        var h = HiddenTraits.Empty.With(Phys.Id, 1.23).With(Lv.Id, 61).With("x", 0.1 + 0.2);
        var p = new Player { Name = "甲" }.WithHidden(h);
        var back = PlayerSaves.PlayerFromJson(JsonValue.Parse(PlayerSaves.ToJson(p).ToString()).AsObject());
        Assert.Equal(h, back.Hidden);
        Assert.Equal(h, back.Pitching.Hidden);
        Assert.Equal(p, back);

        var plain = PlayerSaves.ToJson(new Player { Name = "乙" }).ToString();
        Assert.DoesNotContain("\"hiddenTraits\"", plain);
        Assert.Same(HiddenTraits.Empty, PlayerSaves.PlayerFromJson(JsonValue.Parse(plain).AsObject()).Hidden);
    }

    [Fact]
    public void DevelopingPlayerSave_RoundTrips()
    {
        var dp = ProspectGenerator.Intake(1, Rc, new Xoshiro256Random(9)).First();
        dp.Hidden = HiddenTraits.Empty.With(Phys.Id, -7.99).With(Lv.Id, 33);
        var back = DevelopingPlayerSaves.FromJson(JsonValue.Parse(DevelopingPlayerSaves.ToJson(dp).ToString()).AsObject());
        Assert.Equal(dp.Hidden, back.Hidden);
    }

    [Fact]
    public void AiRosterSave_WritesOneHeaderPerSchool_AndRoundTrips()
    {
        var school = SaveTestFixtures.BuildNation().Schools[0];
        var roster = AiRosterFactory.Bootstrap(school, 1, new AiRosterDeps());
        // 生成は本物の表の行を振る（#2045 から）。ここはテスト用の表だけで見るので、いったん全員から外す。
        foreach (var p in roster.Players) p.Snapshot = p.Snapshot.WithHidden(HiddenTraits.Empty);
        var plainJson = AiRosterSaves.SchoolRosterToJson(roster).ToString();
        Assert.DoesNotContain("\"hk\"", plainJson);

        // 1人目は2つ、2人目は1つ（欠けは null で書く）、残りは持たない。
        var players = roster.Players.ToList();
        players[0].Snapshot = players[0].Snapshot.WithHidden(HiddenTraits.Empty.With(Phys.Id, 2.5).With(Lv.Id, 47));
        players[1].Snapshot = players[1].Snapshot.WithHidden(HiddenTraits.Empty.With(Lv.Id, 52));
        var json = AiRosterSaves.SchoolRosterToJson(roster);
        var text = json.ToString();
        Assert.Contains($"\"hk\":[\"{Lv.Id}\",\"{Phys.Id}\"]", text);

        var back = AiRosterSaves.SchoolRosterFromJson(JsonValue.Parse(text).AsObject());
        for (var i = 0; i < players.Count; i++)
        {
            var want = i switch
            {
                0 => players[0].Snapshot.Hidden,
                1 => players[1].Snapshot.Hidden,
                _ => HiddenTraits.Empty,
            };
            Assert.Equal(want, back.Players[i].Snapshot.Hidden);
            Assert.Equal(want, back.Players[i].Snapshot.Pitching.Hidden);
        }
    }

    [Fact]
    public void SaveCodec_RoundTrip_KeepsValues_EvenForRowsNotInTheCatalog()
    {
        var s = SaveState(42);
        s.Roster[0].Hidden = HiddenTraits.Empty.With("manual", 1.5);
        var back = RoundTrip(s);
        Assert.Equal(s.Roster[0].Hidden, back.Roster[0].Hidden);
        Assert.Equal(s.Roster[1].Hidden, back.Roster[1].Hidden);
    }

    // ===== 読み込み後の埋め =====

    [Fact]
    public void Fill_OldSave_GivesEveryRowToEveryone_Deterministically()
    {
        var a = SaveState(77);
        var b = SaveState(77);
        HiddenTraitSaveFill.Apply(a, Array.Empty<string>(), TestCatalog, Rc);
        HiddenTraitSaveFill.Apply(b, Array.Empty<string>(), TestCatalog, Rc);

        // 生成で本物の表の行（#2045 から）も持っているので、数ではなくテスト用の表の行を持つかで見る。
        foreach (var (pa, pb) in Own(a).Zip(Own(b), (x, y) => (x, y)))
        {
            Assert.All(TestCatalog, d => Assert.True(pa.Hidden.Has(d.Id)));
            Assert.Equal(pa.Hidden, pb.Hidden);
        }
        foreach (var ai in a.NationRosters.SelectMany(r => r.Players))
        {
            Assert.All(TestCatalog, d => Assert.True(ai.Snapshot.Hidden.Has(d.Id)));
            Assert.Equal(ai.Snapshot.Hidden, ai.Snapshot.Pitching.Hidden);
        }
        // 選手ごとに違う値（同じ乱数列を全員に配っていない）
        Assert.True(a.Roster.Select(p => p.Hidden.Get(Phys)).Distinct().Count() > 3);
        // マスターシードが違えば違う値
        var c = SaveState(78);
        HiddenTraitSaveFill.Apply(c, Array.Empty<string>(), TestCatalog, Rc);
        Assert.NotEqual(Own(a).Select(p => p.Hidden.Get(Phys)), Own(c).Select(p => p.Hidden.Get(Phys)));
    }

    [Fact]
    public void Fill_OnlyRowsUnknownAtWriteTime_AndDropsRemovedRows()
    {
        var s = SaveState(5);
        var manual = HiddenTraits.Empty.With("removed_trait", 9.0);   // Phys も Lv も持たない手作りの選手
        s.Roster[0].Hidden = manual;

        // 書いた時点で Phys と removed_trait を知っていた → Phys は埋めない・Lv だけ埋める・removed_trait は捨てる
        HiddenTraitSaveFill.Apply(s, new[] { Phys.Id, "removed_trait" }, TestCatalog, Rc);
        Assert.False(s.Roster[0].Hidden.Has(Phys.Id));
        Assert.True(s.Roster[0].Hidden.Has(Lv.Id));
        Assert.False(s.Roster[0].Hidden.Has("removed_trait"));

        // 全部知っていた → 何もしない
        var t = SaveState(5);
        t.Roster[0].Hidden = manual;
        HiddenTraitSaveFill.Apply(t, new[] { Phys.Id, Lv.Id }, TestCatalog, Rc);
        Assert.Same(manual, t.Roster[0].Hidden);
    }

    [Fact]
    public void Fill_GivesTheSameValueWhicheverOtherRowsAreMissing()
    {
        var a = SaveState(3);
        var b = SaveState(3);
        HiddenTraitSaveFill.Apply(a, Array.Empty<string>(), TestCatalog, Rc);
        HiddenTraitSaveFill.Apply(b, new[] { Lv.Id }, TestCatalog, Rc);
        Assert.Equal(Own(a).Select(p => p.Hidden.Get(Phys)), Own(b).Select(p => p.Hidden.Get(Phys)));
    }

    // ===== 指紋・台帳 =====

    [Fact]
    public void Fingerprint_UnchangedWithoutHidden_ChangedWithIt()
    {
        var plain = ReproToken.Fingerprint(Team(), Team(), new GameContext());
        Assert.DoesNotContain("|h:", plain);
        var with = ReproToken.Fingerprint(Team(p => p.WithHidden(HiddenTraits.Empty.With(Phys.Id, 1))), Team(), new GameContext());
        Assert.NotEqual(plain, with);
    }

    [Fact]
    public void ToAbility_SweepsSigmaUnitsOrLevels_IntoBothCopies()
    {
        var phys = HiddenTraitCatalog.ToAbility(Phys);
        Assert.Equal(AbilityVisibility.Hidden, phys.Visibility);
        Assert.Equal(AbilityEntry.None, phys.Entry);
        Assert.Equal(AbilityScope.AllPlayers, phys.Scope);
        Assert.Equal(new[] { "HiddenTraits.test_pull_deg" }, phys.Covers);
        var p = phys.Apply(new Player(), 2);
        Assert.Equal(8.0, p.Hidden.Get(Phys));
        Assert.Equal(8.0, p.Pitching.Hidden.Get(Phys));

        var lv = HiddenTraitCatalog.ToAbility(Lv);
        Assert.Equal(AbilityScope.Pitchers, lv.Scope);
        Assert.Equal(AbilityEntry.Pitching, lv.Entry);
        Assert.Equal(AbilityCatalog.HighLevel - AbilityScale.Delta, lv.Apply(new Player(), lv.High).Pitching.Hidden.Get(Lv));
    }

    [Fact]
    public void Catalog_RowsAreWellFormed_AndListedInTheAbilityCatalog()
    {
        var rows = HiddenTraitCatalog.All;
        Assert.Equal(rows.Count, rows.Select(d => d.Id).Distinct().Count());
        Assert.Equal(rows.Count, rows.Select(d => d.StreamSalt).Distinct().Count());
        foreach (var d in rows)
        {
            Assert.NotEqual(DeliveryQuirks.StreamSalt, d.StreamSalt);
            Assert.NotEqual(HiddenTraitCatalog.StreamSalt, d.StreamSalt);
            Assert.True(d.Step > 0, $"{d.Id}: Step が正でない");
            Assert.True(d.Sigma(Rc) > 0 && d.Clip(Rc) > 0, $"{d.Id}: σ・打ち切りが正でない");
            Assert.Equal(d.Kind == HiddenTraitKind.Physical, d.Entry == AbilityEntry.None);
            Assert.Contains(AbilityCatalog.All, a => a.Id == d.Id && a.Covers.Contains(HiddenTraitCatalog.CoverName(d)));
        }
    }

    // ===== 道具 =====

    private static SaveState SaveState(ulong masterSeed) => new()
    {
        MasterSeed = masterSeed,
        Roster = WithIds(ProspectGenerator.Intake(2, Rc, new Xoshiro256Random(31))),
        Incoming = SaveTestFixtures.BuildIncomingClass(),
        Scouting = SaveTestFixtures.BuildScoutingState(),
        NationRosters = new List<AiSchoolRoster>
        {
            AiRosterFactory.Bootstrap(SaveTestFixtures.BuildNation().Schools[0], 2, new AiRosterDeps()),
        },
    };

    /// <summary>部員に ID を振る（実際のセーブと同じく選手ごとに違う ID＝埋めの乱数が選手ごとに分かれる）。</summary>
    private static List<DevelopingPlayer> WithIds(IEnumerable<DevelopingPlayer> players)
    {
        var list = players.ToList();
        for (var i = 0; i < list.Count; i++) list[i].Id = 100 + i;
        return list;
    }

        private static SaveState RoundTrip(SaveState s)
    {
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(s), out var back, out var error), error);
        return back;
    }

    private static IEnumerable<DevelopingPlayer> Own(SaveState s)
        => s.Roster.Concat(s.Incoming!.Players).Concat(s.Scouting!.Candidates.Select(c => c.Player));

    private static Team Team(Func<Player, Player>? edit = null)
    {
        Player Pos(FieldPosition pos) => new() { Position = pos, Name = pos.ToString() };
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Pitching = PitcherAttributes.LeagueAverage },
        };
        if (edit is not null) order[0] = edit(order[0]);
        return new Team { Name = "A", BattingOrder = order, PitcherSlot = 8 };
    }
}
