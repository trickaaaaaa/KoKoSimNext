using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>
/// セーブ DTO の往復と版チェック（issue #507 完了条件）。ひととおり埋めた <see cref="SaveState"/> を
/// 「直列化→復元→再直列化」して1文字も変わらない（＝往復が全単射）ことと、個々の可変値が正しく戻ることを固定する。
/// 版が違う/壊れたセーブは例外で落ちず false で弾くことも確かめる。
/// </summary>
public sealed class SaveCodecTests
{
    [Fact]
    public void Dto_Roundtrip_ReserializesIdentically()
    {
        var state = SaveTestFixtures.BuildRichState();
        var json1 = SaveCodec.Serialize(state);

        Assert.True(SaveCodec.TryDeserialize(json1, out var restored, out var err), err);
        var json2 = SaveCodec.Serialize(restored);

        Assert.Equal(json1, json2);
    }

    [Fact]
    public void Dto_Roundtrip_KeepsFreeManagerStatus()
    {
        // issue #777: フリー監督の身分がロードで教員へ戻ると、翌年またフリー化資格が出る。
        var state = SaveTestFixtures.BuildRichState();
        state.Manager.Status = KokoSim.Engine.Career.ManagerStatus.Free;
        state.Manager.FreeInviteDeclined = true;       // 断ったことを忘れると、次の年に「必ず来る初めての誘い」がまた出る（issue #3630）
        state.ManagerTransferTalked = true;            // 校長との会話を読み直しで二重に出さない
        state.Manager.Contract = new KokoSim.Engine.Career.ManagerContract   // 3年契約の途中（issue #3638）
        {
            YearsDone = 2, HitMask = 0b10, Target = KokoSim.Engine.Career.ContractTarget.Best8, AnnualFunds = 640, SummerCounted = true, LastYearKoshien = true,
        };

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Equal(KokoSim.Engine.Career.ManagerStatus.Free, s.Manager.Status);
        Assert.True(s.Manager.FreeInviteDeclined);
        Assert.True(s.ManagerTransferTalked);
        Assert.Equal(state.Manager.Contract, s.Manager.Contract);
    }

    /// <summary>3年契約が無かった前の版のセーブは、契約なしで読める（次の3月に今の学校で結ぶ・issue #3638）。</summary>
    [Fact]
    public void OldSave_WithoutTheContractKey_LoadsWithNoContract()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Manager.Status = KokoSim.Engine.Career.ManagerStatus.Free;
        state.Manager.Contract = null;
        var json = SaveCodec.Serialize(state);
        var cut = System.Text.RegularExpressions.Regex.Replace(json, "\"contract\"\\s*:\\s*null\\s*,", "");
        Assert.NotEqual(json, cut);

        Assert.True(SaveCodec.TryDeserialize(cut, out var s, out var err), err);
        Assert.Equal(KokoSim.Engine.Career.ManagerStatus.Free, s.Manager.Status);
        Assert.Null(s.Manager.Contract);
    }

    [Fact]
    public void Dto_Roundtrip_RestoresMutableValues()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        // 母種シード（2^53超）・暦
        Assert.Equal(0xDEADBEEFCAFEF00DUL, s.MasterSeed);
        Assert.Equal(7, s.Week);
        Assert.Equal(2, s.YearIndex);

        // 自校ロスター（分数の経験値・習得球種・スキル・引退・背番号）
        Assert.Equal(state.Roster.Count, s.Roster.Count);
        Assert.Equal(12.5, s.Roster[0].Exp(AbilityKind.Contact), 6);
        Assert.Equal(3.5, s.Roster[0].AptitudeExp(KokoSim.Engine.Match.Field.FieldPosition.SecondBase), 6);
        Assert.Contains(s.Roster[3].LearnedPitches, lp => lp.Type == PitchType.Slider && lp.SharpnessOffset == 5);
        Assert.True(s.Roster[4].Skills.Has(Skill.Monster));
        Assert.True(s.Roster[4].Skills.IsHidden(Skill.Monster));
        Assert.True(s.Roster[6].IsRetired);
        Assert.Equal(18, s.Roster[7].UniformNumber);
        Assert.Equal(InjurySite.Elbow, s.Roster[1].InjurySite);

        // 監督メタ・施設・年契約（財布は部費1つ・issue #1082）
        Assert.Equal(137.5, s.Manager.Funds, 6);
        Assert.Equal("テスト監督", s.Manager.Name);
        Assert.Equal(2, s.Facilities.LevelOf("lighting"));
        Assert.Equal(3, s.Contracts.LevelOf("scouting"));
        Assert.Equal(1, s.Contracts.LevelOf("coach_pitching"));
        Assert.Equal(0, s.Contracts.LevelOf("expedition"));
        // 解約の予約（issue #1298）: 段は年度末まで残り、予約もそのまま往復する。
        Assert.Equal(1, s.Contracts.LevelOf("coach_batting"));
        Assert.Equal(0, s.Contracts.ScheduledLevelOf("coach_batting"));
        Assert.Null(s.Contracts.ScheduledLevelOf("coach_pitching"));
        Assert.Equal(1, s.ManagerLastGrownYear);
        // 番狂わせ名声デルタの持ち越し（v12）: 試合ごとの値と並びがそのまま往復すること。
        Assert.Equal(new[] { 6.0, -3.5, 0.0 }, s.ManagerPendingUpsetDeltas);
        // 練習試合の最終消化週（v36・issue #1114）が往復すること。
        Assert.Equal(23, s.PracticeLastPlayedWeek);

        // 成績（private set の集計器＋球種別内訳が復元されている）
        var p1 = s.Stats.Career.Get(1);
        Assert.NotNull(p1);
        Assert.Equal(2, p1!.Batting.Hits);
        Assert.Equal(8, p1.Pitching.StrikeOuts);
        Assert.Equal(3, p1.Pitching.BattingAgainstByPitch[PitchType.Slider].AtBats);
        Assert.Equal(1, s.Stats.Career.Get(2)!.Fielding.Errors);

        // 戦績
        Assert.Equal(2, s.Records.For(100).OfficialWins);
        Assert.Equal(1, s.Records.For(100).SummerAppearances);

        // 全国 materialize 済みロスター・新チーム・チームカラー
        Assert.Equal(state.NationRosters.Count, s.NationRosters.Count);
        Assert.True(s.NewTeamPending);
        Assert.Equal(2, s.NewTeamRetiredNames.Count);

        // 監督オファー待ち（v18）: 種別・候補（地区なし/地区ありの両方）が往復すること。
        Assert.True(s.ManagerTransferPending);
        Assert.Equal((int)KokoSim.Engine.Career.TransferEventKind.FreeAgentOffer, s.ManagerTransferKind);
        Assert.Equal(2, s.ManagerTransferCandidates.Count);
        Assert.Equal(1200, s.ManagerTransferCandidates[0].SchoolId);
        Assert.Null(s.ManagerTransferCandidates[0].DistrictId);
        Assert.Equal(2, s.ManagerTransferCandidates[1].DistrictId);
        Assert.Equal(47.25, s.ManagerTransferCandidates[1].Strength, 6);
        Assert.NotNull(s.TeamColorOverride);
        Assert.True(s.TeamColorOverride!.Stripe.On);
        Assert.Equal(state.TeamColorOverride!.Shirt, s.TeamColorOverride.Shirt);
        // ヘルメット（v48・issue #1620）は帽子クラウンと別の色で往復すること。
        Assert.Equal(state.TeamColorOverride.Helmet, s.TeamColorOverride.Helmet);
        Assert.NotEqual(s.TeamColorOverride.CapCrown, s.TeamColorOverride.Helmet);
    }

    [Fact]
    public void TeamColors_OldSaveWithoutHelmet_ReadsAsCapCrown()
    {
        var state = new SaveState
        {
            TeamColorOverride = new KokoSim.Engine.Nation.TeamColors(
                new KokoSim.Engine.Nation.RgbColor(1, 2, 3), new KokoSim.Engine.Nation.RgbColor(4, 5, 6), new KokoSim.Engine.Nation.RgbColor(7, 8, 9), new KokoSim.Engine.Nation.RgbColor(10, 11, 12),
                new KokoSim.Engine.Nation.RgbColor(0x14, 0x23, 0x1B), new KokoSim.Engine.Nation.RgbColor(0, 0, 0), new KokoSim.Engine.Nation.RgbColor(0xAA, 0xBB, 0xCC),
                KokoSim.Engine.Nation.TeamColors.DefaultShoes, new KokoSim.Engine.Nation.TeamStripe(false, new KokoSim.Engine.Nation.RgbColor(1, 2, 3), 40.0)),
        };
        var json = SaveCodec.Serialize(state);
        Assert.Contains("\"helmet\":\"#AABBCC\"", json);

        // helmet キーだけ取り除いた旧セーブ（v47）を作る。
        var stripped = System.Text.RegularExpressions.Regex.Replace(json, "\"helmet\":\"[^\"]*\",?", "")
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":47");
        Assert.DoesNotContain("helmet", stripped);

        Assert.True(SaveCodec.TryDeserialize(stripped, out var s, out var err), err);
        Assert.Equal(new KokoSim.Engine.Nation.RgbColor(0x14, 0x23, 0x1B), s.TeamColorOverride!.Helmet);
    }

    [Fact]
    public void NationRoster_FullSnapshot_Roundtrips()
    {
        // AI選手の能力スナップショット（Player＋PitcherAttributes＋レパートリー）まで往復することを確かめる。
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out _));

        // 全校・全選手で（issue #1992・位置固定配列へ圧縮した後も）1人も欠けず一致することを固定する。
        Assert.Equal(state.NationRosters.Count, s.NationRosters.Count);
        for (var ri = 0; ri < state.NationRosters.Count; ri++)
        {
            var ra = state.NationRosters[ri];
            var rb = s.NationRosters[ri];
            Assert.Equal(ra.Players.Count, rb.Players.Count);
            for (var pi = 0; pi < ra.Players.Count; pi++)
                AssertAiPlayerEqual(ra.Players[pi], rb.Players[pi]);
        }
    }

    /// <summary>
    /// issue #1992: 圧縮形式（位置固定配列）へ変える前の形（キー付きオブジェクト・v57以前）の
    /// nationRosters が新しいビルドでも読めること（セーブ版を上げた完了条件「古い版からの移し替え」）。
    /// </summary>
    [Fact]
    public void NationRoster_LegacyKeyedSnapshotFormat_StillLoads()
    {
        var state = SaveTestFixtures.BuildRichState();
        var root = JsonValue.Parse(SaveCodec.Serialize(state)).AsObject();

        var legacyRosters = new JsonArray();
        foreach (var r in state.NationRosters)
        {
            var players = new JsonArray();
            foreach (var p in r.Players) players.Add(SaveTestFixtures.LegacyAiPlayerToJson(p));
            legacyRosters.Add(new JsonObject()
                .Add("schoolId", r.SchoolId).Add("nextPlayerId", r.NextPlayerId).Add("players", players));
        }
        root.Add("nationRosters", legacyRosters);
        root.Add("version", 57);

        Assert.True(SaveCodec.TryDeserialize(root.ToString(), out var s, out var err), err);
        Assert.Equal(state.NationRosters.Count, s.NationRosters.Count);
        for (var ri = 0; ri < state.NationRosters.Count; ri++)
        {
            var ra = state.NationRosters[ri];
            var rb = s.NationRosters[ri];
            Assert.Equal(ra.Players.Count, rb.Players.Count);
            for (var pi = 0; pi < ra.Players.Count; pi++)
                AssertAiPlayerEqual(ra.Players[pi], rb.Players[pi]);
        }
    }

    /// <summary>AiPlayer のうち、下に並べた項目（適性・予算・能力スナップショットの主な項目）だけを比べる共通アサート。隠し能力（<c>HiddenTraits Hidden</c>）・投げ方の癖・球質タイプの割合は並べていない。全体の比較は <c>RosterBlobSavesTests</c>。</summary>
    private static void AssertAiPlayerEqual(KokoSim.Engine.Nation.Roster.AiPlayer a, KokoSim.Engine.Nation.Roster.AiPlayer b)
    {
        Assert.Equal(a.Id, b.Id);
        Assert.Equal(a.EnrollmentYearIndex, b.EnrollmentYearIndex);
        Assert.Equal(a.Aptitudes, b.Aptitudes);
        Assert.Equal(a.Phenom, b.Phenom);
        Assert.Equal(a.Grade, b.Grade);
        Assert.Equal(a.PendingBudget, b.PendingBudget, 9);
        Assert.Equal(a.PendingPitchBudget, b.PendingPitchBudget, 9);

        var pa = a.Snapshot;
        var pb = b.Snapshot;
        Assert.Equal(pa.Name, pb.Name);
        Assert.Equal(pa.SourceId, pb.SourceId);
        Assert.Equal(pa.Grade, pb.Grade);
        Assert.Equal(pa.Throws, pb.Throws);
        Assert.Equal(pa.Bats, pb.Bats);
        Assert.Equal(pa.Contact, pb.Contact);
        Assert.Equal(pa.Power, pb.Power);
        Assert.Equal(pa.LaunchTendency, pb.LaunchTendency);
        Assert.Equal(pa.Discipline, pb.Discipline);
        Assert.Equal(pa.Speed, pb.Speed);
        Assert.Equal(pa.ArmStrength, pb.ArmStrength);
        Assert.Equal(pa.ThrowAccuracy, pb.ThrowAccuracy);
        Assert.Equal(pa.Fielding, pb.Fielding);
        Assert.Equal(pa.Catching, pb.Catching);
        Assert.Equal(pa.Lead, pb.Lead);
        Assert.Equal(pa.PitcherSense, pb.PitcherSense);
        Assert.Equal(pa.Bunt, pb.Bunt);
        Assert.Equal(pa.Steal, pb.Steal);
        Assert.Equal(pa.Baserunning, pb.Baserunning);
        Assert.Equal(pa.Mental, pb.Mental);
        Assert.Equal(pa.Leadership, pb.Leadership);
        Assert.Equal(pa.Receptiveness, pb.Receptiveness);
        Assert.Equal(pa.Diligence, pb.Diligence);
        Assert.Equal(pa.Selflessness, pb.Selflessness);
        Assert.Equal(pa.SelfGrowthJitter, pb.SelfGrowthJitter, 9);
        Assert.Equal(pa.BuntSuccessBonus, pb.BuntSuccessBonus, 9);
        Assert.Equal(pa.ChanceHitFactor, pb.ChanceHitFactor, 9);
        Assert.Equal(pa.Skills.Visible, pb.Skills.Visible);
        Assert.Equal(pa.Skills.Hidden, pb.Skills.Hidden);
        Assert.Equal(pa.BatterArchetype, pb.BatterArchetype);
        Assert.Equal(pa.BatterArchetypeFocus, pb.BatterArchetypeFocus);
        Assert.Equal(pa.BatterArchetypeIntensity, pb.BatterArchetypeIntensity, 9);
        Assert.Equal(pa.Condition, pb.Condition);
        Assert.Equal(pa.ConditionValue, pb.ConditionValue, 9);
        Assert.Equal(pa.Injury, pb.Injury);
        Assert.Equal(pa.InjuryResistance, pb.InjuryResistance, 9);

        var ia = pa.Pitching;
        var ib = pb.Pitching;
        Assert.Equal(ia.MaxVelocityKmh, ib.MaxVelocityKmh, 6);
        Assert.Equal(ia.Control, ib.Control);
        Assert.Equal(ia.StaminaPitches, ib.StaminaPitches, 6);
        Assert.Equal(ia.PitchRank, ib.PitchRank);
        Assert.Equal(ia.Style, ib.Style);
        Assert.Equal(ia.Archetype, ib.Archetype);
        if (ia.Repertoire is null) { Assert.Null(ib.Repertoire); return; }
        Assert.NotNull(ib.Repertoire);
        Assert.Equal(ia.Repertoire.Count, ib.Repertoire!.Count);
        for (var i = 0; i < ia.Repertoire.Count; i++)
        {
            Assert.Equal(ia.Repertoire[i].Type, ib.Repertoire[i].Type);
            Assert.Equal(ia.Repertoire[i].Power, ib.Repertoire[i].Power);
            Assert.Equal(ia.Repertoire[i].Sharpness, ib.Repertoire[i].Sharpness);
        }
    }

    // ===== 母種を混ぜない旧い乱数の作り方（issue #1228） =====

    [Fact]
    public void LegacyFixedSeeds_Roundtrips_AndMissingKeyMeansLegacy()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.LegacyFixedSeeds = false;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var fresh, out var err), err);
        Assert.False(fresh.LegacyFixedSeeds);

        state.LegacyFixedSeeds = true;
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var legacy, out err), err);
        Assert.True(legacy.LegacyFixedSeeds);

        // キーが無い（母種を混ぜる前のセーブ）＝旧い作り方。
        var stripped = json.Replace("\"legacyFixedSeeds\":true,", "");
        Assert.DoesNotContain("legacyFixedSeeds", stripped);
        Assert.True(SaveCodec.TryDeserialize(stripped, out var old, out err), err);
        Assert.True(old.LegacyFixedSeeds);
    }

    // ===== 版チェック（例外で落ちない） =====

    [Fact]
    public void NewerVersion_IsRejected_WithoutThrowing()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        // 版番号は上がる（issue #565 で 1→2）。リテラルで書くと版を上げた瞬間に置換が空振りして
        // **テストが黙って無効化される**（実測: v2 化で ok=true になり素通りした）ので現行版から作る。
        var future = json.Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":999");
        Assert.Contains("999", future);

        var ok = SaveCodec.TryDeserialize(future, out _, out var err);
        Assert.False(ok);
        Assert.Contains("未対応の版", err);
    }

    [Theory]
    [InlineData("これはJSONではない")]
    [InlineData("{\"foo\":1}")]          // version が無い
    [InlineData("{\"version\":\"x\"}")]  // version が数値でない
    [InlineData("")]                       // 空
    [InlineData("{\"version\":1}")]       // version はあるが中身が欠ける
    public void BrokenOrIncompleteSave_IsRejected_WithoutThrowing(string bad)
    {
        var ok = SaveCodec.TryDeserialize(bad, out var s, out var err);
        Assert.False(ok);
        Assert.NotEqual("", err);
        Assert.NotNull(s);   // 失敗時も空の DTO を返す（null を返さない）
    }

    // ===== 大会モードの保存分（issue #565 F1） =====

    // v1（大会中は保存できなかった版）のセーブは tournament を持たない。読めて、通常モード扱いになること。
    [Fact]
    public void V1Save_WithoutTournament_StillLoads_AsNormalMode()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        // v1 のセーブを作る＝版を1へ落とし、v2 で増えた項目を落とす。
        var v1 = json
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":1")
            .Replace(",\"tournament\":null", "");
        Assert.DoesNotContain("\"tournament\"", v1);

        Assert.True(SaveCodec.TryDeserialize(v1, out var s, out var err), err);
        Assert.Null(s.Tournament);
        Assert.Equal(7, s.Week);        // 他の項目は素通りで読めている
    }

    // ===== 財布2つ・年契約の追加分（設計書04 §1.4a） =====

    // v2（財布が1つ・年契約が無かった版）のセーブは facilityFund / contracts を持たない。
    // 読めて、部費はそのまま・スカウト網Lv1（＝従来のスカウト費と同額・同効果）で始まること。
    [Fact]
    public void V2Save_WithoutFacilityFundAndContracts_StillLoads_WithSafeDefaults()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var v2 = json
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":2");
        // contracts ブロックは丸ごと落とす（値は fixture 由来で固定）。
        var start = v2.IndexOf(",\"contracts\":{", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "contracts ブロックが見つからない");
        var end = v2.IndexOf("}}", start, System.StringComparison.Ordinal) + 2;
        v2 = v2.Remove(start, end - start);
        Assert.DoesNotContain("\"facilityFund\"", v2);
        Assert.DoesNotContain("\"contracts\"", v2);

        Assert.True(SaveCodec.TryDeserialize(v2, out var s, out var err), err);
        Assert.Equal(1, s.Contracts.LevelOf("scouting"));
        Assert.Equal(0, s.Contracts.LevelOf("coach_pitching"));
        Assert.Equal(137.5, s.Manager.Funds, 6);   // 他の項目は素通りで読めている
        Assert.Equal(2, s.Facilities.LevelOf("lighting"));
    }

    // v34 以前のセーブは財布が2つ（部費 funds ＋施設基金 facilityFund）。読むと施設基金は部費へ足される（issue #1082）。
    [Fact]
    public void V34Save_FacilityFund_IsMergedIntoFunds()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        Assert.DoesNotContain("\"facilityFund\"", json);   // 今の版はもう書かない
        var v34 = json
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":34")
            .Replace("\"funds\":137.5", "\"funds\":137.5,\"facilityFund\":8642.5");
        Assert.Contains("\"facilityFund\":8642.5", v34);

        Assert.True(SaveCodec.TryDeserialize(v34, out var s, out var err), err);
        Assert.Equal(137.5 + 8642.5, s.Manager.Funds, 6);

        // 移行後に保存し直しても二重には足されない（今の版として読む）
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(s), out var again, out err), err);
        Assert.Equal(137.5 + 8642.5, again.Manager.Funds, 6);
    }

    // ===== 自校の同定（新設校スタート・issue #585） =====

    // 校名・本拠県・県内地区が往復すること。
    [Fact]
    public void SchoolIdentity_RoundTrips()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal("北嶺", s.SchoolName);
        Assert.Equal(27, s.PrefectureId);
        Assert.Equal(3, s.DistrictId);
    }

    // 地区を持たない県（DistrictId=null）も往復すること（null が 0 に化けない）。
    [Fact]
    public void SchoolIdentity_NullDistrict_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.DistrictId = null;
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Null(s.DistrictId);
    }

    // 契約したことがある印（v46・issue #1594）。段が0へ戻った契約の印が往復し、段>0は段から導ける。
    [Fact]
    public void EverContracted_RoundTrips_ForLevelZeroContract()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Contracts.SetLevel("expedition", 1);
        state.Contracts.SetLevel("expedition", 0);
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.True(s.Contracts.HasEverContracted("expedition"));
        Assert.Equal(0, s.Contracts.LevelOf("expedition"));
        Assert.True(s.Contracts.HasEverContracted("scouting"));    // 段>0
    }

    [Fact]
    public void NeverContracted_StaysNeverContracted_AfterRoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Contracts = KokoSim.Engine.Career.ContractSet.Initial();
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.False(s.Contracts.HasEverContracted("scouting"));
    }

    // v45 以前のセーブ（印を持たない）: 契約中の学校は「契約したことがある」として読める（入口は今までどおり出る）。
    [Fact]
    public void V45Save_WithoutEverContractedMark_ReadsActiveContractAsContracted()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var v45 = json.Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":45");
        Assert.True(SaveCodec.TryDeserialize(v45, out var s, out var err), err);
        Assert.True(s.Contracts.HasEverContracted("scouting"));
        Assert.Equal(KokoSim.Engine.Season.ScoutMilestone.ChooseField,
            KokoSim.Engine.Season.ScoutMilestones.AfterNewTeamStarted(
                new KokoSim.Engine.Season.SeasonCalendar(), week: 18, yearIndex: 2, list: null,
                s.Contracts.HasEverContracted("scouting")));
    }

    // v3（自校が神奈川の桜丘固定だった版）のセーブは schoolName/prefectureId/districtId を持たない。
    // 読めて、当時の固定値（桜丘・神奈川13・地区なし）で補われること。
    [Fact]
    public void V3Save_WithoutSchoolIdentity_StillLoads_AsSakuragaokaInKanagawa()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());

        // 自校の同定「だけ」を切り取る。文字列置換で消すと、同じキー名を持つ入れ子
        // （勧誘の中学生も prefectureId を持つ・issue #588）まで巻き添えにするので、
        // トップレベルの区間（schoolName の手前 〜 incoming の手前）を位置で切る。
        var start = json.IndexOf(",\"schoolName\":", System.StringComparison.Ordinal);
        var end = json.IndexOf(",\"incoming\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "自校の同定が想定の位置に直列化されていない");
        var v3 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":3");
        Assert.DoesNotContain("\"schoolName\"", v3);
        Assert.DoesNotContain("\"districtId\"", v3);

        Assert.True(SaveCodec.TryDeserialize(v3, out var s, out var err), err);
        Assert.Equal("桜丘", s.SchoolName);
        Assert.Equal(13, s.PrefectureId);
        Assert.Null(s.DistrictId);
        Assert.Equal(7, s.Week);        // 他の項目は素通りで読めている
    }

    // ===== 入部予定者（3月確定→4月仮入部・issue #587） =====

    // 確定済み（未合流）の予定者が、選手の実体と見立ての両方で往復すること。
    [Fact]
    public void IncomingClass_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);

        var a = state.Incoming!;
        var b = s.Incoming;
        Assert.NotNull(b);
        Assert.Equal(a.YearIndex, b!.YearIndex);
        Assert.Equal(a.Disclosure, b.Disclosure, 9);
        Assert.False(b.Joined);
        Assert.Equal(a.Players.Count, b.Players.Count);
        Assert.Equal(a.Reports.Count, b.Reports.Count);
        Assert.Equal(a.Players.Select(p => p.Name), b.Players.Select(p => p.Name));
        Assert.Equal(a.Players.Select(p => p.Level(AbilityKind.Contact)), b.Players.Select(p => p.Level(AbilityKind.Contact)));
        for (var i = 0; i < a.Reports.Count; i++)
        {
            Assert.Equal(a.Reports[i].Name, b.Reports[i].Name);
            Assert.Equal(a.Reports[i].Batting, b.Reports[i].Batting, 9);
            Assert.Equal(a.Reports[i].Pitching, b.Reports[i].Pitching, 9);
            Assert.Equal(a.Reports[i].UnknownCount, b.Reports[i].UnknownCount);
            Assert.Equal(a.Reports[i].Recruited, b.Reports[i].Recruited);
        }
    }

    // 能動勧誘で獲った子は印が付いて往復すること（受動枠と混ざっても区別が残る・issue #588）。
    [Fact]
    public void IncomingClass_RecruitedFlag_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Incoming!.Reports[0].Recruited = true;

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.True(s.Incoming!.Reports[0].Recruited);
        Assert.False(s.Incoming.Reports[1].Recruited);
    }

    // 合流済みの学年は選手の実体を持たず（ロスター側にしか居ない）、見立てだけが残ること。
    [Fact]
    public void IncomingClass_AfterJoin_KeepsOnlyReports()
    {
        var state = SaveTestFixtures.BuildRichState();
        var incoming = state.Incoming!;
        var joined = incoming.Players.ToList();
        for (var i = 0; i < joined.Count; i++) joined[i].Id = 900 + i;
        incoming.MarkJoined(joined);

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.NotNull(s.Incoming);
        Assert.True(s.Incoming!.Joined);
        Assert.Empty(s.Incoming.Players);
        Assert.Equal(joined.Count, s.Incoming.Reports.Count);
        Assert.Equal(900, s.Incoming.Reports[0].PlayerId);
    }

    // 予定者を持たない進行（3月をまだ跨いでいない）も往復すること。
    [Fact]
    public void IncomingClass_Null_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Incoming = null;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Null(s.Incoming);
    }

    // v4（入部予定者が無かった版）のセーブは incoming を持たない。読めて null で補われること
    // ＝4月に進めると RosterLifecycle.AdvanceYear の従来経路（その場生成）へ落ちる。
    [Fact]
    public void V4Save_WithoutIncoming_StillLoads()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"incoming\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "incoming が直列化されていない");
        var end = json.IndexOf(",\"tournament\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "tournament が incoming の後に居ない");
        var v4 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":4");
        Assert.DoesNotContain("\"incoming\"", v4);

        Assert.True(SaveCodec.TryDeserialize(v4, out var s, out var err), err);
        Assert.Null(s.Incoming);
        Assert.Equal("北嶺", s.SchoolName);   // 他の項目は素通りで読めている
    }

    // ===== 旧版・異常値でも読める（issue #1225） =====

    // v5 の入部予定者の見立てには recruited（v6 で追加）が無い。Has 分岐なしで読むと全体が失敗した。
    [Fact]
    public void V5Save_IncomingReportsWithoutRecruited_StillLoads()
    {
        var root = Parse(SaveCodec.Serialize(SaveTestFixtures.BuildRichState()));
        var reports = root.Obj("incoming").Arr("reports");
        Assert.True(reports.Count > 0, "見立てが無いと検証にならない");
        var stripped = new JsonArray();
        foreach (var r in reports.Items) stripped.Add(Without(r.AsObject(), "recruited"));
        root.Obj("incoming").Add("reports", stripped);
        root.Add("version", 5);
        Assert.DoesNotContain("\"recruited\"", root.ToString());

        Assert.True(SaveCodec.TryDeserialize(root.ToString(), out var s, out var err), err);
        Assert.NotNull(s.Incoming);
        Assert.Equal(reports.Count, s.Incoming!.Reports.Count);
        Assert.All(s.Incoming.Reports, r => Assert.False(r.Recruited));
    }

    // NaN/∞ の double は null で書かれる。読むとき InvalidCast でセーブ全体が失敗していた。
    [Fact]
    public void NonFiniteDouble_DoesNotBreakTheWholeSave()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Manager.Funds = double.NaN;
        var json = SaveCodec.Serialize(state);
        Assert.Contains("\"funds\":null", json);

        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(0.0, s.Manager.Funds);
        Assert.Equal(state.Roster.Count, s.Roster.Count);   // 他の項目は無傷
    }

    [Fact]
    public void NonFiniteExp_InRosterPlayer_DoesNotBreakTheWholeSave()
    {
        var state = SaveTestFixtures.BuildRichState();
        var root = Parse(SaveCodec.Serialize(state));
        var first = root.Arr("roster").Items[0].AsObject();
        var exp = new JsonArray();
        foreach (var _ in first.Arr("exp").Items) exp.Add(JsonNull.Instance);
        first.Add("exp", exp);

        Assert.True(SaveCodec.TryDeserialize(root.ToString(), out var s, out var err), err);
        Assert.Equal(state.Roster.Count, s.Roster.Count);
    }

    // 能力・守備位置の列挙を末尾に足すと、旧セーブの配列は新しい列挙より短い。位置で読んで長さを見ないと全滅した。
    [Fact]
    public void RosterPlayer_WithShorterAbilityAndAptitudeArrays_StillLoads()
    {
        var state = SaveTestFixtures.BuildRichState();
        var root = Parse(SaveCodec.Serialize(state));
        var first = root.Arr("roster").Items[0].AsObject();
        foreach (var key in new[] { "level", "exp", "cap", "apt", "aptExp", "aptCap" })
            first.Add(key, Truncated(first.Arr(key), first.Arr(key).Count - 2));

        Assert.True(SaveCodec.TryDeserialize(root.ToString(), out var s, out var err), err);
        var firstKind = AbilityKinds.All[0];
        Assert.Equal(state.Roster[0].Level(firstKind), s.Roster[0].Level(firstKind));   // 残っている列は正しく戻る
        Assert.Equal(state.Roster.Count, s.Roster.Count);
    }

    private static JsonObject Parse(string json) => JsonValue.Parse(json).AsObject();

    private static JsonObject Without(JsonObject o, string drop)
    {
        var copy = new JsonObject();
        foreach (var k in o.Keys)
            if (k != drop) copy.Add(k, o[k]);
        return copy;
    }

    private static JsonArray Truncated(JsonArray a, int n)
    {
        var copy = new JsonArray();
        for (var i = 0; i < n; i++) copy.Add(a[i]);
        return copy;
    }

    // ===== スカウト（issue #867） =====

    // 候補リスト・訪問回数・競合校の格・勧誘対象・進路希望・見立てが往復すること。
    [Fact]
    public void ScoutingState_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        var a = state.Scouting!;
        var b = s.Scouting;
        Assert.NotNull(b);
        Assert.Equal(a.YearIndex, b!.YearIndex);
        Assert.Equal(a.Field, b.Field);
        Assert.Equal(a.Slots, b.Slots);
        Assert.Equal(a.Resolved, b.Resolved);
        Assert.Equal(a.Candidates.Count, b.Candidates.Count);
        Assert.Equal(a.TargetedCount, b.TargetedCount);
        for (var i = 0; i < a.Candidates.Count; i++)
        {
            Assert.Equal(a.Candidates[i].Player.Name, b.Candidates[i].Player.Name);
            Assert.Equal(a.Candidates[i].PrefectureId, b.Candidates[i].PrefectureId);
            Assert.Equal(a.Candidates[i].Distance, b.Candidates[i].Distance);
            Assert.Equal(a.Candidates[i].RivalTier, b.Candidates[i].RivalTier);
            Assert.Equal(a.Candidates[i].Visits, b.Candidates[i].Visits);
            Assert.Equal(a.Candidates[i].Targeted, b.Candidates[i].Targeted);
            Assert.Equal(a.Candidates[i].Preference, b.Candidates[i].Preference);
            Assert.Equal(a.Candidates[i].Report.Tier, b.Candidates[i].Report.Tier);
            Assert.Equal(a.Candidates[i].Report.BlurbAxis, b.Candidates[i].Report.BlurbAxis);
            Assert.Equal(a.Candidates[i].Report.Batting, b.Candidates[i].Report.Batting, 9);
        }
    }

    // 探す分野の選択が往復すること（issue #867）。
    [Fact]
    public void ScoutFieldSelection_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.ScoutFieldSelection = KokoSim.Engine.Season.ScoutField.Pitching;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Equal(KokoSim.Engine.Season.ScoutField.Pitching, s.ScoutFieldSelection);
    }

    // 試合ごとの乱数の連番が往復すること。キーが無い旧セーブは 0（issue #1249）。
    [Fact]
    public void MatchStreamSeqs_RoundTrip_AndDefaultToZero()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.MatchInjurySeq = 7;
        state.BigStageSeq = 3;
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(7, s.MatchInjurySeq);
        Assert.Equal(3, s.BigStageSeq);

        var stripped = json.Replace("\"matchInjurySeq\"", "\"x1\"").Replace("\"bigStageSeq\"", "\"x2\"");
        Assert.True(SaveCodec.TryDeserialize(stripped, out var old, out err), err);
        Assert.Equal(0, old.MatchInjurySeq);
        Assert.Equal(0, old.BigStageSeq);
    }

    // 新設校として始まったか（OB の有無の判定材料）が往復すること。キーが無い旧セーブは false＝OB が居る扱い（issue #1615）。
    [Fact]
    public void SchoolFoundedNew_RoundTrips_AndDefaultsToFalse()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.SchoolFoundedNew = true;
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.True(s.SchoolFoundedNew);

        var stripped = json.Replace("\"schoolFoundedNew\"", "\"x1\"");
        Assert.True(SaveCodec.TryDeserialize(stripped, out var old, out err), err);
        Assert.False(old.SchoolFoundedNew);
    }

    // 転任した年の乱数の塩が往復すること（落とすと、転任後のロードで4月の結果が変わる）。キーが無い旧セーブは塩なし（issue #2542）。
    [Fact]
    public void TransferSalt_RoundTrips_AndDefaultsToNone()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.TransferSaltYear = 4;
        state.TransferSalt = 0xFEDC_BA98_7654_3210UL;   // long に収まらない値も欠けないこと
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(4, s.TransferSaltYear);
        Assert.Equal(0xFEDC_BA98_7654_3210UL, s.TransferSalt);

        var stripped = json.Replace("\"transferSaltYear\"", "\"x1\"").Replace("\"transferSalt\"", "\"x2\"");
        Assert.True(SaveCodec.TryDeserialize(stripped, out var old, out err), err);
        Assert.Equal(0, old.TransferSaltYear);
        Assert.Equal(0UL, old.TransferSalt);
    }

    // スカウトを持たない進行（未契約／秋を跨いでいない）も往復すること。
    [Fact]
    public void ScoutingState_Null_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Scouting = null;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Null(s.Scouting);
    }

    // v25（スカウトが無かった版）のセーブは scouting を持たない。読めて null で補われること。
    //
    // 注意: 契約段の辞書（contracts）もキー "scouting"（年契約「スカウト網」のID）を持つため、
    // トップレベルの "scouting" キーを検索するときは値が常にオブジェクト（{）で始まることを使って
    // 区別する（","scouting":3" のような契約段の数値とは衝突しない）。
    [Fact]
    public void V25Save_WithoutScouting_StillLoads()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"scouting\":{", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "scouting が直列化されていない");
        var end = json.IndexOf(",\"draft\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "draft が scouting の後に居ない");
        var v25 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":25");
        Assert.DoesNotContain(",\"scouting\":{", v25);   // 契約段の "scouting":3 は残ってよい

        Assert.True(SaveCodec.TryDeserialize(v25, out var s, out var err), err);
        Assert.Null(s.Scouting);
        Assert.NotNull(s.Incoming);   // 他の項目は素通りで読めている
    }

    // v11（番狂わせデルタの持ち越しが無かった版）のセーブは managerPendingUpsetDeltas を持たない。
    // 読めて空で補われること（今年度ぶんは順当扱い＝名声は勝数と甲子園だけで動く）。
    [Fact]
    public void V11Save_WithoutPendingUpsetDeltas_StillLoads_AsEmpty()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"managerPendingUpsetDeltas\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "managerPendingUpsetDeltas が直列化されていない");
        var end = json.IndexOf(",\"nationRosters\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "nationRosters が managerPendingUpsetDeltas の後に居ない");
        var v11 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":11");
        Assert.DoesNotContain("\"managerPendingUpsetDeltas\"", v11);

        Assert.True(SaveCodec.TryDeserialize(v11, out var s, out var err), err);
        Assert.Empty(s.ManagerPendingUpsetDeltas);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    // v35 以前のセーブは practiceLastPlayedWeek を持たない。読めて「記録なし」になること（issue #1114）。
    [Fact]
    public void V35Save_WithoutPracticeLastPlayedWeek_StillLoads_AsNull()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        Assert.Contains("\"practiceLastPlayedWeek\":23", json);
        var v35 = json
            .Replace(",\"practiceLastPlayedWeek\":23", "")
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":35");
        Assert.DoesNotContain("practiceLastPlayedWeek", v35);

        Assert.True(SaveCodec.TryDeserialize(v35, out var s, out var err), err);
        Assert.Null(s.PracticeLastPlayedWeek);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    // v36 以前は夏の出場年を年度（YearIndex）、春の出場年を「年度の暦年」（センバツの実開催暦年より1年早い）で
    // 積んでいた（issue #1218）。v37 で両方を実開催の暦年へ揃える。
    [Fact]
    public void V36Save_MixedKoshienYears_AreMigratedToCalendarYear()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        Assert.Contains("\"lastSummer\":2027", json);
        Assert.Contains("\"lastSpring\":null", json);
        var v36 = json
            .Replace("\"lastSummer\":2027", "\"lastSummer\":2")      // 2年度目の夏（旧: YearIndex）
            .Replace("\"lastSpring\":null", "\"lastSpring\":2027")   // 2年度目の春＝実際は2028年3月のセンバツ（旧: 1年早く 2027 で記録）
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":36");

        Assert.True(SaveCodec.TryDeserialize(v36, out var s, out var err), err);
        var r = s.Records.For(100);
        Assert.Equal(2027, r.LastSummerYear);
        Assert.Equal(2028, r.LastSpringYear);
    }

    // 暦年で入っている夏（v37 以降の値）は二重に変換しない。
    [Fact]
    public void CurrentSave_CalendarKoshienYears_RoundTripUnchanged()
    {
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(SaveTestFixtures.BuildRichState()), out var s, out var err), err);
        Assert.Equal(2027, s.Records.For(100).LastSummerYear);
    }

    // ===== マネージャー（NPC）の入れ替わり（issue #1430・v39） =====

    [Fact]
    public void TeamManagerState_RoundTrips()
    {
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(SaveTestFixtures.BuildRichState()), out var s, out var err), err);
        Assert.Equal(6, s.Manager.TeamManagerPortrait);
        Assert.Equal(2, s.Manager.TeamManagerGrade);
        Assert.Equal(9, s.Manager.OutgoingTeamManagerPortrait);
    }

    // v38 以前のセーブはマネージャー（NPC）という状態を持たない。読み込み時に「転任で既存の学校に赴任したとき」
    // と同じ扱い（2年か3年を無作為に1人）で埋まること（design-04 §1.3a）。母種から Fork した専用ストリームで
    // 引くので、同じセーブを何度読んでも同じ人になる（不変条件#2）。
    [Fact]
    public void V38Save_WithoutTeamManagerState_GetsOneAssigned_Deterministically()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        Assert.Contains("\"teamManagerPortrait\":6", json);
        var v38 = json
            .Replace(",\"teamManagerPortrait\":6", "")
            .Replace(",\"teamManagerGrade\":2", "")
            .Replace(",\"teamManagerOutgoingPortrait\":9", "")
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":38");
        Assert.DoesNotContain("teamManagerPortrait", v38);

        Assert.True(SaveCodec.TryDeserialize(v38, out var s1, out var err1), err1);
        Assert.True(s1.Manager.TeamManagerGrade == 2 || s1.Manager.TeamManagerGrade == 3);
        Assert.InRange(s1.Manager.TeamManagerPortrait, 1, KokoSim.Engine.Career.TeamManagerLifecycle.PortraitCount);

        // 同じ旧セーブをもう一度読んでも同じ人になる（決定論）。
        Assert.True(SaveCodec.TryDeserialize(v38, out var s2, out var err2), err2);
        Assert.Equal(s1.Manager.TeamManagerGrade, s2.Manager.TeamManagerGrade);
        Assert.Equal(s1.Manager.TeamManagerPortrait, s2.Manager.TeamManagerPortrait);
    }

    // 練習試合を一度もしていないセーブも往復できる（null のまま）。
    [Fact]
    public void PracticeLastPlayedWeek_Null_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.PracticeLastPlayedWeek = null;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Null(s.PracticeLastPlayedWeek);
    }

    // ===== 前回スタメンの記憶（issue lineup-carry-over-previous-game・v14） =====

    [Fact]
    public void LastLineup_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.NotNull(s.LastLineup);
        Assert.Equal(state.LastLineup!.PlayerIds, s.LastLineup!.PlayerIds);
        Assert.Equal(state.LastLineup.Positions, s.LastLineup.Positions);
        Assert.Equal(1, s.LastLineup.StartingPitcherId);
        Assert.True(s.LastLineup.UsesDh);
        Assert.Equal(4, s.LastLineup.DhSlot);
    }

    // 練習試合のBチームの記憶と、その週の試合数（issue #3662・v67）。
    [Fact]
    public void PracticeBTeamLineup_AndMatchesThisWeek_RoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Equal(state.LastPracticeBLineup!.PlayerIds, s.LastPracticeBLineup!.PlayerIds);
        Assert.Equal(state.LastPracticeBLineup.Positions, s.LastPracticeBLineup.Positions);
        Assert.Null(s.LastPracticeBLineup.StartingPitcherId);
        Assert.NotEqual(s.LastLineup!.PlayerIds, s.LastPracticeBLineup.PlayerIds);
        Assert.Equal(2, s.PracticePlayedInLastWeek);
    }

    // v66 以前は週に1回＝消化済みの週があれば1試合。Bチームの記憶は無い。
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void V66Save_WithoutPracticeBTeam_StillLoads(bool playedOnce, int expected)
    {
        var state = SaveTestFixtures.BuildRichState();
        if (!playedOnce) state.PracticeLastPlayedWeek = null;
        state.LastPracticeBLineup = null;
        var json = SaveCodec.Serialize(state);
        var v66 = json.Replace(",\"practicePlayedInLastWeek\":2", "").Replace(",\"lastPracticeBLineup\":null", "")
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":66");
        Assert.DoesNotContain("practicePlayedInLastWeek", v66);
        Assert.DoesNotContain("lastPracticeBLineup", v66);

        Assert.True(SaveCodec.TryDeserialize(v66, out var s, out var err), err);
        Assert.Equal(expected, s.PracticePlayedInLastWeek);
        Assert.Null(s.LastPracticeBLineup);
        Assert.NotNull(s.LastLineup);   // 公式戦の記憶はそのまま
    }

    [Fact]
    public void LastLineup_Null_RoundTripsAsNull()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.LastLineup = null;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Null(s.LastLineup);
    }

    [Fact]
    public void V13Save_WithoutLastLineup_StillLoads_AsNull()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"lastLineup\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "lastLineup が直列化されていない");
        var end = json.LastIndexOf('}');
        var v13 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":13");
        Assert.DoesNotContain("\"lastLineup\"", v13);

        Assert.True(SaveCodec.TryDeserialize(v13, out var s, out var err), err);
        Assert.Null(s.LastLineup);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    // ===== センバツ選考発表待ち（設計書05 §1.5b・v16） =====

    [Fact]
    public void PendingSenbatsuField_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.PendingSenbatsuFieldIds = new List<int> { -1, 100, 200, 300 };
        state.PendingSenbatsuJinguRegion = "kanto";
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Equal(new List<int> { -1, 100, 200, 300 }, s.PendingSenbatsuFieldIds);
        Assert.Equal("kanto", s.PendingSenbatsuJinguRegion);
    }

    [Fact]
    public void V15Save_WithoutSenbatsuFields_StillLoads_AsEmpty()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"senbatsu\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "senbatsu が直列化されていない");
        var end = json.IndexOf(",\"lastLineup\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "lastLineup が senbatsu 系の後に居ない");
        var v15 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":15");
        Assert.DoesNotContain("\"senbatsu\"", v15);
        Assert.DoesNotContain("\"pendingSenbatsuFieldIds\"", v15);

        Assert.True(SaveCodec.TryDeserialize(v15, out var s, out var err), err);
        Assert.Null(s.Senbatsu);
        Assert.Empty(s.PendingSenbatsuFieldIds);
        Assert.Equal("", s.PendingSenbatsuJinguRegion);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    // ===== センバツ: 21世紀枠で選ばれた校（issue #1937） =====

    [Fact]
    public void SenbatsuCenturyIds_RoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.SenbatsuCenturyIds = new List<int> { 120, -1 };
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Equal(new List<int> { 120, -1 }, s.SenbatsuCenturyIds);
    }

    /// <summary>センバツ出場校の秋の順位（issue #3428）は往復し、項目の無い古いセーブは空で読める。</summary>
    [Fact]
    public void SenbatsuPlacings_RoundTrip_AndAreOptional()
    {
        var state = SaveTestFixtures.BuildRichState();
        var placings = new List<KokoSim.Engine.Nation.Tournaments.SchoolPlacing> { new(120, 1, 16), new(-1, 6, 60) };
        state.SenbatsuPlacings = placings;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Equal(placings, s.SenbatsuPlacings);

        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        const string key = ",\"senbatsuPlacings\":[]";
        Assert.Contains(key, json);
        Assert.True(SaveCodec.TryDeserialize(json.Replace(key, ""), out var old, out err), err);
        Assert.Empty(old.SenbatsuPlacings);
        Assert.Equal(1, old.ManagerLastGrownYear);
    }

    [Fact]
    public void SaveWithoutSenbatsuCenturyIds_StillLoads_AsEmpty()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        const string key = ",\"senbatsuCenturyIds\":[]";
        Assert.Contains(key, json);
        var stripped = json.Replace(key, "");
        Assert.DoesNotContain("\"senbatsuCenturyIds\"", stripped);

        Assert.True(SaveCodec.TryDeserialize(stripped, out var s, out var err), err);
        Assert.Empty(s.SenbatsuCenturyIds);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    // ===== センバツ: 自校が21世紀枠で選ばれたか（issue #2182） =====

    [Fact]
    public void PendingSenbatsuManagerIsCentury_RoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.PendingSenbatsuManagerIsCentury = true;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.True(s.PendingSenbatsuManagerIsCentury);
    }

    [Fact]
    public void SaveWithoutPendingSenbatsuManagerIsCentury_StillLoads_AsFalse()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.PendingSenbatsuManagerIsCentury = true;
        var json = SaveCodec.Serialize(state);
        const string key = ",\"pendingSenbatsuManagerIsCentury\":true";
        Assert.Contains(key, json);
        var stripped = json.Replace(key, "");
        Assert.DoesNotContain("\"pendingSenbatsuManagerIsCentury\"", stripped);

        Assert.True(SaveCodec.TryDeserialize(stripped, out var s, out var err), err);
        Assert.False(s.PendingSenbatsuManagerIsCentury);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    // ===== センバツ: 発表済み・開幕週待ちの控え（issue #1864） =====

    [Fact]
    public void PendingSenbatsuOpeningField_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.PendingSenbatsuOpeningFieldIds = new List<int> { -1, 100, 200, 300 };
        state.PendingSenbatsuOpeningTitle = "2027年 第99回選抜高等学校野球大会";
        state.PendingSenbatsuOpeningYearIndex = 2;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Equal(new List<int> { -1, 100, 200, 300 }, s.PendingSenbatsuOpeningFieldIds);
        Assert.Equal("2027年 第99回選抜高等学校野球大会", s.PendingSenbatsuOpeningTitle);
        Assert.Equal(2, s.PendingSenbatsuOpeningYearIndex);
    }

    [Fact]
    public void SaveWithoutPendingSenbatsuOpeningFields_StillLoads_AsEmpty()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"pendingSenbatsuOpeningFieldIds\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "pendingSenbatsuOpeningFieldIds が直列化されていない");
        var end = json.IndexOf(",\"lastPrefChampionId\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "lastPrefChampionId が開幕待ち系の後に居ない");
        var stripped = json.Remove(start, end - start);
        Assert.DoesNotContain("\"pendingSenbatsuOpeningFieldIds\"", stripped);

        Assert.True(SaveCodec.TryDeserialize(stripped, out var s, out var err), err);
        Assert.Empty(s.PendingSenbatsuOpeningFieldIds);
        Assert.Equal("", s.PendingSenbatsuOpeningTitle);
        Assert.Equal(0, s.PendingSenbatsuOpeningYearIndex);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    // ===== 地区大会・神宮大会: 開幕週待ちの控え（issue #1847・v56） =====

    [Fact]
    public void PendingRegionalAndJinguOpeningField_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.PendingRegionalOpeningFieldIds = new List<int> { -1, 100, 200 };
        state.PendingRegionalOpeningTitle = "2027年 秋季関東大会";
        state.PendingRegionalOpeningYearIndex = 2;
        state.PendingJinguOpeningFieldIds = new List<int> { -1, 400, 500 };
        state.PendingJinguOpeningTitle = "2027年 明治神宮野球大会";
        state.PendingJinguOpeningYearIndex = 2;
        state.PendingJinguOpeningMyRegionPlacementIds = new List<int> { -1, 600 };
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Equal(new List<int> { -1, 100, 200 }, s.PendingRegionalOpeningFieldIds);
        Assert.Equal("2027年 秋季関東大会", s.PendingRegionalOpeningTitle);
        Assert.Equal(2, s.PendingRegionalOpeningYearIndex);
        Assert.Equal(new List<int> { -1, 400, 500 }, s.PendingJinguOpeningFieldIds);
        Assert.Equal("2027年 明治神宮野球大会", s.PendingJinguOpeningTitle);
        Assert.Equal(2, s.PendingJinguOpeningYearIndex);
        Assert.Equal(new List<int> { -1, 600 }, s.PendingJinguOpeningMyRegionPlacementIds);
    }

    [Fact]
    public void V55Save_WithoutPendingRegionalJinguOpeningFields_MigratesToEmpty()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"pendingRegionalOpeningFieldIds\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "pendingRegionalOpeningFieldIds が直列化されていない");
        var end = json.IndexOf(",\"lastPrefChampionId\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "lastPrefChampionId が開幕待ち系の後に居ない");
        var v55 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":55");
        Assert.DoesNotContain("\"pendingRegionalOpeningFieldIds\"", v55);
        Assert.DoesNotContain("\"pendingJinguOpeningFieldIds\"", v55);

        Assert.True(SaveCodec.TryDeserialize(v55, out var s, out var err), err);
        Assert.Empty(s.PendingRegionalOpeningFieldIds);
        Assert.Equal("", s.PendingRegionalOpeningTitle);
        Assert.Equal(0, s.PendingRegionalOpeningYearIndex);
        Assert.Empty(s.PendingJinguOpeningFieldIds);
        Assert.Equal("", s.PendingJinguOpeningTitle);
        Assert.Equal(0, s.PendingJinguOpeningYearIndex);
        Assert.Empty(s.PendingJinguOpeningMyRegionPlacementIds);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    // ===== 春季地区大会: 開幕週待ちの控え（issue #2300・版数は上げない） =====

    [Fact]
    public void PendingSpringRegionalOpeningField_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.PendingSpringRegionalOpeningFieldIds = new List<int> { -1, 100, 200 };
        state.PendingSpringRegionalOpeningTitle = "2026年 春季近畿大会";
        state.PendingSpringRegionalOpeningYearIndex = 1;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Equal(new List<int> { -1, 100, 200 }, s.PendingSpringRegionalOpeningFieldIds);
        Assert.Equal("2026年 春季近畿大会", s.PendingSpringRegionalOpeningTitle);
        Assert.Equal(1, s.PendingSpringRegionalOpeningYearIndex);
    }

    [Fact]
    public void SaveWithoutPendingSpringRegionalOpeningFields_ReadsAsNoPending()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"pendingSpringRegionalOpeningFieldIds\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "pendingSpringRegionalOpeningFieldIds が直列化されていない");
        var end = json.IndexOf(",\"lastPrefChampionId\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "lastPrefChampionId が春の開幕待ちの後に居ない");
        var old = json.Remove(start, end - start);
        Assert.DoesNotContain("\"pendingSpringRegionalOpeningTitle\"", old);

        Assert.True(SaveCodec.TryDeserialize(old, out var s, out var err), err);
        Assert.Empty(s.PendingSpringRegionalOpeningFieldIds);
        Assert.Equal("", s.PendingSpringRegionalOpeningTitle);
        Assert.Equal(0, s.PendingSpringRegionalOpeningYearIndex);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    // ===== 会話で決まった合宿費（issue #2294・版数は上げない） =====

    [Fact]
    public void FixedCampCosts_RoundTrip_AndOldSavesReadZero()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.SummerCampCostFixed = 64;
        state.WinterCampCostFixed = 83;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Equal(64, s.SummerCampCostFixed, 9);
        Assert.Equal(83, s.WinterCampCostFixed, 9);

        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState())
            .Replace(",\"summerCampCostFixed\":0", "").Replace(",\"winterCampCostFixed\":0", "");
        Assert.DoesNotContain("CampCostFixed", json);
        Assert.True(SaveCodec.TryDeserialize(json, out var old, out var err2), err2);
        Assert.Equal(0, old.SummerCampCostFixed, 9);
        Assert.Equal(0, old.WinterCampCostFixed, 9);
    }

    [Fact]
    public void AutumnLossMarginsAndMatches_RoundTrip_AndOldSavesReadEmpty()
    {
        var match = new KokoSim.Engine.Nation.Tournaments.BracketMatch("決勝", 1, "甲", "乙", 400, 500, 3, 1, false, true);
        var state = SaveTestFixtures.BuildRichState();
        state.LastAutumnLossMargins = new Dictionary<int, int> { [400] = 2, [-1] = 7 };
        state.LastRegionalLossMargins = new Dictionary<int, int> { [500] = 1 };
        state.LastAutumnMatches = new() { match };
        state.LastRegionalMatches = new() { match };
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(state.LastAutumnLossMargins, s.LastAutumnLossMargins);
        Assert.Equal(state.LastRegionalLossMargins, s.LastRegionalLossMargins);
        Assert.Equal(new[] { match }, s.LastAutumnMatches);
        Assert.Equal(new[] { match }, s.LastRegionalMatches);

        var start = json.IndexOf(",\"lastAutumnLossMargins\":", System.StringComparison.Ordinal);
        var end = json.IndexOf(",\"lastSummerPlacementIds\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var old = json.Remove(start, end - start).Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":55");
        Assert.True(SaveCodec.TryDeserialize(old, out var o, out err), err);
        Assert.Empty(o.LastAutumnLossMargins);
        Assert.Empty(o.LastRegionalLossMargins);
        Assert.Empty(o.LastAutumnMatches);
        Assert.Empty(o.LastRegionalMatches);
    }

    // ===== 大会連鎖の中継値（設計書05 §1.1a/§1.5b・v19） =====

    [Fact]
    public void TournamentChainRelayValues_RoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.LastPrefChampionId = -1;
        state.LastAutumnPlacementIds = new List<int> { -1, 3848, 3867, 3851 };
        state.LastRegionalChampionId = 3848;
        state.LastRegionalPlacementIds = new List<int> { 3848, -1 };
        state.LastJinguChampionId = 4200;
        state.LastDistrictChampionId = -1;
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Equal(-1, s.LastPrefChampionId);
        Assert.Equal(new List<int> { -1, 3848, 3867, 3851 }, s.LastAutumnPlacementIds);
        Assert.Equal(3848, s.LastRegionalChampionId);
        Assert.Equal(new List<int> { 3848, -1 }, s.LastRegionalPlacementIds);
        Assert.Equal(4200, s.LastJinguChampionId);
        Assert.Equal(-1, s.LastDistrictChampionId);
    }

    /// <summary>未確定（null）と「0件の順位」を取り違えない＝<c>MyRegionPlacementIds</c> の
    /// フォールバック（地区の順位が無ければ県の順位を使う）は null 判定で書かれている。</summary>
    [Fact]
    public void TournamentChainRelayValues_Unset_RoundTripsAsNullAndEmpty()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Null(s.LastPrefChampionId);
        Assert.Empty(s.LastAutumnPlacementIds);
        Assert.Null(s.LastRegionalChampionId);
        Assert.Empty(s.LastRegionalPlacementIds);
        Assert.Null(s.LastJinguChampionId);
        Assert.Null(s.LastDistrictChampionId);
    }

    [Fact]
    public void V18Save_WithoutChainRelayValues_StillLoads_AsUnset()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.LastAutumnPlacementIds = new List<int> { -1, 3848 };
        var json = SaveCodec.Serialize(state);
        var start = json.IndexOf(",\"lastPrefChampionId\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "lastPrefChampionId が直列化されていない");
        var end = json.IndexOf(",\"lastLineup\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "lastLineup が連鎖中継値の後に居ない");
        var v18 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":18");
        Assert.DoesNotContain("\"lastAutumnPlacementIds\"", v18);

        Assert.True(SaveCodec.TryDeserialize(v18, out var s, out var err), err);
        Assert.Null(s.LastPrefChampionId);
        Assert.Empty(s.LastAutumnPlacementIds);
        Assert.Null(s.LastRegionalChampionId);
        Assert.Empty(s.LastRegionalPlacementIds);
        Assert.Null(s.LastJinguChampionId);
        Assert.Null(s.LastDistrictChampionId);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    [Fact]
    public void DistrictQualifierIds_RoundTrip_AndV21SaveLoadsAsEmpty()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.LastDistrictChampionId = 3848;
        state.LastDistrictQualifierIds = new List<int> { 3848, -1, 3867 };
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(new List<int> { 3848, -1, 3867 }, s.LastDistrictQualifierIds);

        // v21 以前＝キーが無い。空で読める（DistrictEntry は空なら優勝校1校だけへ戻す）。
        var v21 = json.Replace(",\"lastDistrictQualifierIds\":[3848,-1,3867]", "")
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":21");
        Assert.DoesNotContain("lastDistrictQualifierIds", v21);
        Assert.True(SaveCodec.TryDeserialize(v21, out var old, out var err2), err2);
        Assert.Empty(old.LastDistrictQualifierIds);
        Assert.Equal(3848, old.LastDistrictChampionId);
    }

    [Fact]
    public void V19Save_WithoutDistrictChampionId_StillLoads_AsUnset()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.LastPrefChampionId = -1;
        state.LastDistrictChampionId = 3848;
        var json = SaveCodec.Serialize(state)
            .Replace(",\"lastDistrictChampionId\":3848", "")
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":19");
        Assert.DoesNotContain("\"lastDistrictChampionId\"", json);

        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(-1, s.LastPrefChampionId);   // 他の連鎖中継値は素通りで読めている
        Assert.Null(s.LastDistrictChampionId);
    }

    // ===== センバツの地区大会成績（設計書05 §1.5b・v17） =====

    [Fact]
    public void RegionalQualifierStats_RoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        // 自校ぶん（PlayerStatStore）と他校ぶん（NationTournamentStats）の両方に実測を入れる
        // （SchoolStatsLookup が校IDで振り分ける対の構造＝PrefQualifier と同じ形）。
        // 自校は「今大会成績を地区大会スコープへ焼き取る」経路で積む（BuildRichState が既に
        // CurrentTournament へ1試合分積んでいる＝SnapshotPrefQualifier と対の作法）。
        state.Stats.SnapshotRegionalQualifier();
        // SyntheticGame() は away 側だけ埋める合成ボックススコア＝schoolIsAway: true で畳む
        // （BuildRichState 内の他の畳み込みと同じ作法。BuildManagerRoster の管理ロスターとは無関係の
        // 別校=400として積む）。
        state.TournamentStats.FoldRegionalQualifier(400, SaveTestFixtures.SyntheticGame(), schoolIsAway: true);

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.True(s.Stats.RegionalQualifier.Players.Count > 0);
        var restoredBook = s.TournamentStats.RegionalQualifierForSchool(400);
        Assert.NotNull(restoredBook);
        Assert.True(restoredBook!.Players.Count > 0);
    }

    [Fact]
    public void V16Save_WithoutRegionalQualifierStats_StillLoads_AsEmpty()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"nationRegionalQualifierStats\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "nationRegionalQualifierStats が直列化されていない");
        var end = json.IndexOf(",\"nationSchools\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "nationSchools が nationRegionalQualifierStats の後に居ない");
        var v16 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":16");
        Assert.DoesNotContain("\"nationRegionalQualifierStats\"", v16);

        Assert.True(SaveCodec.TryDeserialize(v16, out var s, out var err), err);
        Assert.Empty(s.TournamentStats.RegionalQualifierSchools);
        Assert.Empty(s.Stats.RegionalQualifier.Players);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    // ===== 秋の県大会の道のり（issue #1850・版は上げずに足したキー） =====

    [Fact]
    public void AutumnQualifierStats_RoundTrip_KeepsYearAndMarkers()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.TournamentStats.BeginAutumnQualifier(3);
        state.TournamentStats.FoldAutumnQualifier(400, SaveTestFixtures.SyntheticGame(), schoolIsAway: true);

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Equal(3, s.TournamentStats.AutumnQualifierYear);
        Assert.True(s.TournamentStats.AutumnQualifierForSchool(400)!.Players.Count > 0);
        Assert.True(s.TournamentStats.CareerForSchool(400)!.Players.Count > 0);   // 通算にも積まれている（ロードで増減しない）
    }

    [Fact]
    public void SaveWithoutAutumnQualifierStats_StillLoads_AsNotYetReplayed()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"nationAutumnQualifierStats\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "nationAutumnQualifierStats が直列化されていない");
        var end = json.IndexOf(",\"nationSchools\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "nationSchools が nationAutumnQualifierStats の後に居ない");
        var old = json.Remove(start, end - start);
        Assert.DoesNotContain("\"nationAutumnQualifierStats\"", old);

        Assert.True(SaveCodec.TryDeserialize(old, out var s, out var err), err);
        Assert.Empty(s.TournamentStats.AutumnQualifierSchools);
        Assert.Equal(0, s.TournamentStats.AutumnQualifierYear);
    }

    // ===== 教え子名鑑（issue #586） =====

    // 過年度の指名確定（年・当時の背番号・順位・バンド・注目度）が往復すること。
    [Fact]
    public void DraftHistory_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        var a = state.Draft.Records;
        var b = s.Draft.Records;
        Assert.Equal(a.Count, b.Count);
        Assert.NotEmpty(b);
        for (var i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i].Year, b[i].Year);
            Assert.Equal(a[i].YearIndex, b[i].YearIndex);
            Assert.Equal(a[i].PlayerId, b[i].PlayerId);
            Assert.Equal(a[i].Name, b[i].Name);
            Assert.Equal(a[i].UniformNumber, b[i].UniformNumber);
            Assert.Equal(a[i].Round, b[i].Round);
            Assert.Equal(a[i].Band, b[i].Band);
            Assert.Equal(a[i].Notability, b[i].Notability, 9);
        }
    }

    // 指名がまだ一度も出ていない進行（新規ゲーム）も往復すること。
    [Fact]
    public void DraftHistory_Empty_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Draft = new KokoSim.Engine.Career.Draft.DraftHistory();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Empty(s.Draft.Records);
    }

    // v6（教え子名鑑が無かった版）のセーブは draft を持たない。読めて空で補われること。
    [Fact]
    public void V6Save_WithoutDraft_StillLoads()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"draft\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "draft が直列化されていない");
        var end = json.IndexOf(",\"tournament\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "tournament が draft の後に居ない");
        var v6 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":6");
        Assert.DoesNotContain("\"draft\"", v6);

        Assert.True(SaveCodec.TryDeserialize(v6, out var s, out var err), err);
        Assert.Empty(s.Draft.Records);
        Assert.NotNull(s.Scouting);   // 他の項目は素通りで読めている
    }

    // 歴代大会結果（issue #600・v8）が往復すること。年度別の情報は累計へ畳むと復元できない＝焼く必要がある。
    [Fact]
    public void TournamentHistory_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        var a = state.TournamentHistory.Entries;
        var b = s.TournamentHistory.Entries;
        Assert.Equal(a.Count, b.Count);
        Assert.NotEmpty(b);
        for (var i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i].Year, b[i].Year);
            Assert.Equal(a[i].Kind, b[i].Kind);
            Assert.Equal(a[i].ReachedRoundName, b[i].ReachedRoundName);
            Assert.Equal(a[i].ManagerIsChampion, b[i].ManagerIsChampion);
            Assert.Equal(a[i].ChampionId, b[i].ChampionId);
            Assert.Equal(a[i].ChampionName, b[i].ChampionName);
            Assert.Equal(a[i].PrefectureId, b[i].PrefectureId);
        }
    }

    // issue #1112: 当時の本拠県（pref）が無い旧セーブでも読める。県は0（不明）で補われ、
    // 歴代大会結果タブはそこだけ「いまの本拠県」へフォールバックする（SaveCodec.CurrentVersion は
    // 上げない＝Has() 分岐で素通りに読めるので移行ブロックが要らない。他の optional フィールドと同じ作法）。
    [Fact]
    public void OldSave_WithoutPrefectureId_StillLoads_WithUnknownPrefecture()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        Assert.Contains("\"pref\":", json);
        var stripped = System.Text.RegularExpressions.Regex.Replace(json, ",\"pref\":\\d+", "");
        Assert.DoesNotContain("\"pref\"", stripped);

        Assert.True(SaveCodec.TryDeserialize(stripped, out var s, out var err), err);
        Assert.NotEmpty(s.TournamentHistory.Entries);
        Assert.All(s.TournamentHistory.Entries, e => Assert.Equal(KokoSim.Engine.Nation.TournamentHistoryEntry.UnknownPrefecture, e.PrefectureId));
    }

    // 全国の学校別成績（issue #634・v9）が2スコープとも往復すること。通算は大会をまたいで積むので、
    // ここが落ちると相手校のHUDに出す「通算」がロードのたびに消える。
    [Fact]
    public void NationStats_BothScopes_RoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        // 素材は先攻(200)側だけ打撃行を持つ合成試合を2試合ぶん（間に StartTournament）。
        // ＝今大会は1試合ぶん・通算は2試合ぶんで、スコープが混ざっていれば必ず食い違う。
        const int awayId = 200;
        Assert.Equal(3, Hits(state.TournamentStats.ForSchool(awayId)));
        Assert.Equal(6, Hits(state.TournamentStats.CareerForSchool(awayId)));

        Assert.Equal(3, Hits(s.TournamentStats.ForSchool(awayId)));
        Assert.Equal(6, Hits(s.TournamentStats.CareerForSchool(awayId)));
        Assert.Equal(
            new List<int>(state.TournamentStats.CareerSchools).Count,
            new List<int>(s.TournamentStats.CareerSchools).Count);
    }

    // v8 のセーブ（通算スコープが無い）が読めること。今大会ぶんは無傷で残り、通算は空から積み直す。
    [Fact]
    public void V8Save_WithoutNationCareerStats_StillLoads()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"nationCareerStats\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "nationCareerStats が直列化されていない");
        var end = json.IndexOf(",\"sessionYear\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "sessionYear が nationCareerStats の後に居ない");
        var v8 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":8");
        Assert.DoesNotContain("\"nationCareerStats\"", v8);

        Assert.True(SaveCodec.TryDeserialize(v8, out var s, out var err), err);
        Assert.Empty(s.TournamentStats.CareerSchools);
        Assert.NotEmpty(s.TournamentStats.Schools);   // 今大会ぶんは素通りで読めている
    }

    private static int Hits(KokoSim.Engine.Stats.StatBook? book)
    {
        var hits = 0;
        if (book != null)
            foreach (var kv in book.Players) hits += kv.Value.Batting.Hits;
        return hits;
    }

    // まだ1つも大会を終えていない進行（新規ゲーム）も往復すること。
    [Fact]
    public void TournamentHistory_Empty_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.TournamentHistory = new KokoSim.Engine.Nation.TournamentHistory();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Empty(s.TournamentHistory.Entries);
    }

    // issue #1112: 転任で退任した学校ぶんの個人成績（PlayerStatStore.ClosedSchools）が往復すること。
    // 今の赴任先ぶん（Career）と前任校ぶん（ClosedSchools）が別々に残ることも併せて測る。
    [Fact]
    public void ClosedSchools_RoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        var stats = new KokoSim.Engine.Stats.PlayerStatStore();
        stats.StartTournament();
        stats.FoldGame(SaveTestFixtures.SyntheticGame(), managerIsAway: true, isOfficial: true);
        var info = new Dictionary<int, (int Grade, int UniformNumber)>();
        var n = 1;
        foreach (var id in stats.CurrentTournament.Players.Keys) info[id] = (2, n++);
        stats.ArchiveCurrentTournament(KokoSim.Engine.Stats.TournamentSlot.SummerPref, info, year: 2);
        stats.CloseForTransfer("前任校", startYearIndex: 1, endYearIndex: 2);
        stats.StartTournament();
        stats.FoldGame(SaveTestFixtures.SyntheticGame(), managerIsAway: true, isOfficial: true);
        state.Stats = stats;

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Single(s.Stats.ClosedSchools);
        var closed = s.Stats.ClosedSchools[0];
        Assert.Equal("前任校", closed.SchoolName);
        Assert.Equal(1, closed.StartYearIndex);
        Assert.Equal(2, closed.EndYearIndex);
        Assert.NotEmpty(closed.Career.Players);
        Assert.NotEmpty(s.Stats.Career.Players); // 今の赴任先ぶんも別に積まれている
        // 退任校の大会別アーカイブ（成績・背番号・年度）も往復する。
        Assert.NotEmpty(closed.Archive.Keys);
        foreach (var key in closed.Archive.Keys)
            foreach (var kv in closed.Archive.Slot(key)!)
            {
                var before = stats.ClosedSchools[0].Archive.Get(key, kv.Key)!;
                Assert.Equal(2, kv.Value.Year);
                Assert.Equal(before.UniformNumber, kv.Value.UniformNumber);
                Assert.True(kv.Value.UniformNumber > 0);
                Assert.Equal(before.Batting.Hits, kv.Value.Batting.Hits);
                Assert.Equal(before.Batting.AtBats, kv.Value.Batting.AtBats);
                Assert.Equal(before.Pitching.Outs, kv.Value.Pitching.Outs);
            }
    }

    // 旧セーブ（closedSchools が無い）も読めること。転任の区切りをまだ記録していないだけで、
    // いま Career/Archive に乗っている成績はそのまま「今の赴任先」のものとして読める。
    [Fact]
    public void OldSave_WithoutClosedSchools_StillLoads()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        Assert.Contains("\"closedSchools\":", json);
        var stripped = System.Text.RegularExpressions.Regex.Replace(json, ",\"closedSchools\":\\[\\]", "");
        Assert.DoesNotContain("\"closedSchools\"", stripped);

        Assert.True(SaveCodec.TryDeserialize(stripped, out var s, out var err), err);
        Assert.Empty(s.Stats.ClosedSchools);
        Assert.NotEmpty(s.Stats.Career.Players);   // 他の項目は素通りで読めている
    }

    // 大会別アーカイブの年度（issue #600・v8）が往復すること。学年キーは年を持たないので、
    // ここが落ちるとシーズン記録の「（2027）」が出せなくなる。
    [Fact]
    public void ArchivedYear_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        var key = new KokoSim.Engine.Stats.TournamentArchiveKey(3, KokoSim.Engine.Stats.TournamentSlot.SummerPref);
        var before = state.Stats.Archive.Slot(key);
        var after = s.Stats.Archive.Slot(key);
        Assert.NotNull(before);
        Assert.NotNull(after);
        foreach (var kv in before!)
        {
            var back = after![kv.Key];
            Assert.Equal(kv.Value.Year, back.Year);
            Assert.Equal(kv.Value.UniformNumber, back.UniformNumber);
        }
        Assert.Contains(before, kv => kv.Value.Year == 2);   // 年が焼かれていること自体も測る
    }

    // v7（歴代大会結果が無かった版）のセーブは tournamentHistory を持たない。読めて空で補われること。
    [Fact]
    public void V7Save_WithoutTournamentHistory_StillLoads()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"tournamentHistory\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "tournamentHistory が直列化されていない");
        var end = json.IndexOf(",\"tournament\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "tournament が tournamentHistory の後に居ない");
        var v7 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":7");
        Assert.DoesNotContain("\"tournamentHistory\"", v7);

        Assert.True(SaveCodec.TryDeserialize(v7, out var s, out var err), err);
        Assert.Empty(s.TournamentHistory.Entries);
        Assert.NotEmpty(s.Draft.Records);   // 他の項目は素通りで読めている
    }

    // 週次イベントの発火状態（issue #609・v9）が往復すること。
    [Fact]
    public void EventSchedulerState_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.NotNull(s.Events);
        Assert.Equal(state.Events!.AbsoluteWeek, s.Events!.AbsoluteWeek);
        Assert.Equal(state.Events.LastFiredWeeks.Count, s.Events.LastFiredWeeks.Count);
        foreach (var kv in state.Events.LastFiredWeeks) Assert.Equal(kv.Value, s.Events.LastFiredWeeks[kv.Key]);
        Assert.Equal(state.Events.AnnualFlags.Count, s.Events.AnnualFlags.Count);
        foreach (var f in state.Events.AnnualFlags) Assert.Contains(f, s.Events.AnnualFlags);
    }

    /// <summary>
    /// クールダウンがロードで明けないこと（issue #609 の本題）。状態を載せ忘れると、
    /// 直前に見たイベントが開き直した直後にもう一度出る＝往復の値比較だけでは気づけないので、
    /// <b>復元したスケジューラが実際に発火を止める</b>ところまで測る。
    /// </summary>
    [Fact]
    public void EventSchedulerState_KeepsCooldownsAcrossLoad()
    {
        var table = new[]
        {
            new KokoSim.Engine.Season.Events.GameEvent
            {
                Id = "injury", Kind = KokoSim.Engine.Season.Events.EventKind.Random, Weight = 1.0,
                CooldownWeeks = 12, Text = "故障した。",
            },
        };

        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        // 毎週必ず抽選を通す（既定0.5だと乱数しだいで「何も出ない」だけで緑になる）。
        var coeff = new KokoSim.Engine.Season.Events.EventCoefficients { WeeklyFireProbability = 1.0 };

        // 対照: 復元していない新しいスケジューラなら、同じシードで発火する。
        var fresh = new KokoSim.Engine.Season.Events.EventScheduler(table, coeff);
        Assert.NotEmpty(fresh.Week(week: 20, rng: new KokoSim.Engine.Core.Xoshiro256Random(1)));

        var scheduler = new KokoSim.Engine.Season.Events.EventScheduler(table, coeff);
        s.Events!.RestoreInto(scheduler);

        // 通算37週で最終発火31週・クールダウン12週。Week は先に通算週を進めるので、
        // 38〜42週目（1〜5回目）はまだ明けていない。43週目（6回目）で明ける。
        for (var i = 0; i < 5; i++)
        {
            Assert.Empty(scheduler.Week(week: 20, rng: new KokoSim.Engine.Core.Xoshiro256Random(1)));
        }
        Assert.NotEmpty(scheduler.Week(week: 20, rng: new KokoSim.Engine.Core.Xoshiro256Random(1)));
    }

    // v8（イベント状態が無かった版）のセーブは events を持たない。読めて null で補われること。
    [Fact]
    public void V8Save_WithoutEventState_StillLoads()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"events\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "events が直列化されていない");
        var end = json.IndexOf(",\"tournament\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "tournament が events の後に居ない");
        var v8 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":8");
        Assert.DoesNotContain("\"events\"", v8);

        Assert.True(SaveCodec.TryDeserialize(v8, out var s, out var err), err);
        Assert.Null(s.Events);              // 一度も発火していない＝まっさらで正しい
        Assert.NotEmpty(s.TournamentHistory.Entries);   // 他の項目は素通りで読めている
    }

    // 練習効率の補正（issue #615・v10）が往復すること。
    [Fact]
    public void TrainingBoosts_RoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        Assert.Equal(state.TrainingBoosts.Count, s.TrainingBoosts.Count);
        for (var i = 0; i < state.TrainingBoosts.Count; i++)
        {
            Assert.Equal(state.TrainingBoosts[i].Source, s.TrainingBoosts[i].Source);
            Assert.Equal(state.TrainingBoosts[i].Mult, s.TrainingBoosts[i].Mult, 6);
            Assert.Equal(state.TrainingBoosts[i].WeeksLeft, s.TrainingBoosts[i].WeeksLeft);
            Assert.Equal(state.TrainingBoosts[i].PlayerId, s.TrainingBoosts[i].PlayerId);
        }
    }

    // v9（補正が無かった版）のセーブは trainingBoosts を持たない。読めて空で補われること。
    [Fact]
    public void V9Save_WithoutTrainingBoosts_StillLoads()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var start = json.IndexOf(",\"trainingBoosts\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "trainingBoosts が直列化されていない");
        var end = json.IndexOf(",\"tournament\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "tournament が trainingBoosts の後に居ない");
        var v9 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":9");

        Assert.True(SaveCodec.TryDeserialize(v9, out var s, out var err), err);
        Assert.Empty(s.TrainingBoosts);
        Assert.NotNull(s.Events);   // 他の項目は素通りで読めている
    }

    // 大会中のセーブが往復すること（ブラケット・乱数状態・球数台帳・出場校）。
    [Fact]
    public void TournamentState_RoundTrips()
    {
        var s = SaveTestFixtures.BuildRichState();
        s.Tournament = SaveTestFixtures.BuildTournamentState();

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(s), out var back, out var err), err);

        var a = s.Tournament!;
        var b = back.Tournament;
        Assert.NotNull(b);
        Assert.Equal(a.Kind, b!.Kind);
        Assert.Equal(a.Title, b.Title);
        Assert.Equal(a.TournamentDay, b.TournamentDay);
        Assert.Equal(a.BannerPending, b.BannerPending);
        Assert.Equal(a.FieldSchoolIds, b.FieldSchoolIds);

        var ra = a.Runner;
        var rb = b.Runner;
        Assert.Equal(ra.Title, rb.Title);
        Assert.Equal(ra.PlayerActive, rb.PlayerActive);
        Assert.Equal(ra.IsChampion, rb.IsChampion);
        Assert.Equal(ra.ChampionName, rb.ChampionName);
        Assert.Equal(ra.RoundIndex, rb.RoundIndex);
        Assert.Equal(ra.RngState, rb.RngState);
        Assert.Equal(ra.Current, rb.Current);
        Assert.Equal(ra.Cards, rb.Cards);
        Assert.Equal(ra.Matches, rb.Matches);
        Assert.Equal(ra.PitchLedger, rb.PitchLedger);
        Assert.Equal(ra.RoundEntrants.Count, rb.RoundEntrants.Count);
        for (var i = 0; i < ra.RoundEntrants.Count; i++)
            Assert.Equal(ra.RoundEntrants[i], rb.RoundEntrants[i]);
    }

    // 不戦勝の空き枠は null で往復すること（0 や -1 の番兵に潰れない＝自校 Id=-1 と衝突しない）。
    [Fact]
    public void TournamentState_KeepsByeSlotsAsNull()
    {
        var s = SaveTestFixtures.BuildRichState();
        s.Tournament = SaveTestFixtures.BuildTournamentState();
        s.Tournament.Runner.Current = new List<int?> { -1, null, 100, null };

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(s), out var back, out var err), err);
        Assert.Equal(new List<int?> { -1, null, 100, null }, back.Tournament!.Runner.Current);
    }

    [Fact]
    public void PeekHeader_ReadsWeekAndYear_OrNullWhenUnreadable()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        var header = SaveCodec.PeekHeader(json);

        Assert.NotNull(header);
        Assert.Equal(SaveCodec.CurrentVersion, header!.Value.Version);
        Assert.Equal(7, header.Value.Week);
        Assert.Equal(2, header.Value.YearIndex);

        Assert.Null(SaveCodec.PeekHeader("壊れた"));
        Assert.Null(SaveCodec.PeekHeader(""));
    }

    /// <summary>
    /// issue #624: スロット一覧が「実行中の自校名」でなく<b>そのセーブの校名</b>を出せるよう、
    /// ヘッダが <c>schoolName</c> を運ぶ。v4（issue #585）から本体に書かれている項目を覗くだけ＝
    /// スキーマ版は上げない。
    /// </summary>
    [Fact]
    public void PeekHeader_ReadsSchoolName()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        Assert.Equal("北嶺", SaveCodec.PeekHeader(json)!.Value.SchoolName);
    }

    /// <summary>
    /// 校名が無い（v3以前）・型が違う・null のセーブでも<b>例外にならず null を返す</b>。
    /// 既定（桜丘）はヘッダで埋めない＝「読めなかった」と「桜丘という校名だった」を潰さないため。
    /// </summary>
    [Theory]
    [InlineData("{\"version\":8,\"week\":3,\"yearIndex\":1}")]                        // 項目ごと無い（v3以前相当）
    [InlineData("{\"version\":8,\"week\":3,\"yearIndex\":1,\"schoolName\":null}")]    // null
    [InlineData("{\"version\":8,\"week\":3,\"yearIndex\":1,\"schoolName\":42}")]      // 文字列でない
    public void PeekHeader_MissingSchoolName_IsNullNotThrow(string json)
    {
        var header = SaveCodec.PeekHeader(json);

        Assert.NotNull(header);
        Assert.Equal(3, header!.Value.Week);   // 他の項目は読めている（丸ごと失敗にしていない）
        Assert.Null(header.Value.SchoolName);
    }

    // ===== 一覧のカード用の概要（セーブデータ画面のリデザイン） =====

    /// <summary>概要は見出しの流し読みで取り出せ、往復でも残る。県の番号も見出しで読める。</summary>
    [Fact]
    public void PeekHeader_ReadsSummaryAndPrefecture()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Summary = new SaveSummary("地区予選", 63, 214, 138, 3, 5);
        var json = SaveCodec.Serialize(state);

        var header = SaveCodec.PeekHeader(json)!.Value;
        Assert.Equal(state.PrefectureId, header.PrefectureId);
        Assert.Equal(state.Summary, header.Summary);

        Assert.True(SaveCodec.TryDeserialize(json, out var back, out var err), err);
        Assert.Equal(state.Summary, back.Summary);
    }

    /// <summary>概要を書く前のセーブ・項目が欠けたセーブは、例外にならず概要だけ null になる（一覧は「—」）。</summary>
    [Theory]
    [InlineData("{\"version\":8,\"week\":3,\"yearIndex\":1}")]
    [InlineData("{\"version\":8,\"week\":3,\"yearIndex\":1,\"summaryPhase\":\"夏の大会前\",\"summaryOverall\":31}")]
    [InlineData("{\"version\":8,\"week\":3,\"yearIndex\":1,\"summaryPhase\":null,\"summaryOverall\":\"x\",\"summaryWins\":0,\"summaryLosses\":0,\"summarySpringApp\":0,\"summarySummerApp\":0}")]
    public void PeekHeader_MissingSummary_IsNullNotThrow(string json)
    {
        var header = SaveCodec.PeekHeader(json);

        Assert.NotNull(header);
        Assert.Equal(3, header!.Value.Week);
        Assert.Null(header.Value.Summary);
        Assert.Null(header.Value.PrefectureId);
    }

    /// <summary>スクールカラーは概要と一緒に往復し、見出しの流し読みでも読める。</summary>
    [Fact]
    public void Summary_ColorRoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Summary = new SaveSummary("秋の大会", 63, 68, 28, 0, 0) { Color = "#7A1F2B" };
        var json = SaveCodec.Serialize(state);

        Assert.Equal("#7A1F2B", SaveCodec.PeekHeader(json)!.Value.Summary!.Color);
        Assert.True(SaveCodec.TryDeserialize(json, out var back, out var err), err);
        Assert.Equal(state.Summary, back.Summary);
    }

    /// <summary>色が無い・形が違うセーブは、色だけ null で概要そのものは読める（画面は炭色）。</summary>
    [Theory]
    [InlineData("")]
    [InlineData(",\"summaryColor\":\"red\"")]
    [InlineData(",\"summaryColor\":42")]
    public void PeekHeader_MissingColor_KeepsSummary(string colorPart)
    {
        var json = "{\"version\":8,\"week\":3,\"yearIndex\":1,\"summaryPhase\":\"夏の大会前\",\"summaryOverall\":31,"
                   + "\"summaryWins\":1,\"summaryLosses\":2,\"summarySpringApp\":0,\"summarySummerApp\":0" + colorPart + "}";

        var sum = SaveCodec.PeekHeader(json)!.Value.Summary;
        Assert.NotNull(sum);
        Assert.Equal(31, sum!.Overall);
        Assert.Null(sum.Color);
    }

    /// <summary>概要を持たない状態を書き出しても概要の項目は出ず、読み戻すと null のまま。</summary>
    [Fact]
    public void Summary_AbsentWhenNotSet()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());

        Assert.DoesNotContain("summaryPhase", json);
        Assert.Null(SaveCodec.PeekHeader(json)!.Value.Summary);
        Assert.True(SaveCodec.TryDeserialize(json, out var back, out var err), err);
        Assert.Null(back.Summary);
    }

    // ===== 見出しの流し読み（issue #660） =====

    /// <summary>従来の見出し読み（DOM へ丸ごとパース）。流し読み版がこれと同じ答えを返すことの基準。</summary>
    private static SaveHeader? PeekHeaderViaDom(string text)
    {
        try
        {
            var root = KokoSim.Engine.Saves.Json.JsonValue.Parse(text).AsObject();
            if (!root.Has("version")) return null;
            return new SaveHeader(root.Int("version"), root.Int("week"), root.Int("yearIndex"),
                root.Has("schoolName") ? root.Str("schoolName") : null)
            {
                // 県の番号は見出しに足した項目（セーブデータ画面のカード用）。概要はこれらのケースには無い＝null。
                PrefectureId = root.Has("prefectureId") ? root.Int("prefectureId") : (int?)null,
            };
        }
        catch (Exception) { return null; }
    }

    public static IEnumerable<object[]> HeaderCases()
    {
        var rich = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        yield return new object[] { "rich", rich };
        // 後半が壊れたセーブは一覧でも「壊れている」に落ちること（途中で読み打ち切らない）
        yield return new object[] { "rich-truncated", rich.Substring(0, rich.Length * 2 / 3) };
        yield return new object[] { "rich-trailing", rich + "x" };
        yield return new object[] { "rich-last-brace-missing", rich.Substring(0, rich.Length - 1) };
        yield return new object[] { "nested-escapes",
            "{\"a\":[{\"b\":\"x\\\"y\\u0041\\\\\"},[],{},[[1,-2.5e3]],{\"c\":{\"d\":null}}],\"version\":3,\"week\":1,"
            + "\"yearIndex\":2,\"z\":true,\"schoolName\":\"桜\\n丘\\u3042\"}" };
        yield return new object[] { "mismatched-bracket", "{\"version\":1,\"week\":1,\"yearIndex\":1,\"a\":[1}}" };
        yield return new object[] { "unclosed-string", "{\"version\":1,\"week\":1,\"yearIndex\":1,\"a\":\"abc}" };
        yield return new object[] { "bad-literal", "{\"version\":1,\"week\":1,\"yearIndex\":1,\"a\":tru}" };
        yield return new object[] { "missing-comma", "{\"version\":1 \"week\":1,\"yearIndex\":1}" };
        yield return new object[] { "duplicate-key-last-wins", "{\"version\":1,\"week\":1,\"yearIndex\":1,\"week\":9}" };
        yield return new object[] { "version-float", "{\"version\":1.5,\"week\":1,\"yearIndex\":1}" };
        yield return new object[] { "version-string", "{\"version\":\"1\",\"week\":1,\"yearIndex\":1}" };
        yield return new object[] { "week-missing", "{\"version\":1,\"yearIndex\":1}" };
        yield return new object[] { "root-array", "[1,2]" };
        yield return new object[] { "empty-object", "{}" };
        yield return new object[] { "whitespace", " \n{ \"version\" : 2 ,\t\"week\":4,\r\n\"yearIndex\":3 } \n" };
    }

    [Theory]
    [MemberData(nameof(HeaderCases))]
    public void PeekHeader_Streaming_MatchesDomParse(string name, string json)
    {
        _ = name;
        Assert.Equal(PeekHeaderViaDom(json), SaveCodec.PeekHeader(json));
        using var reader = new System.IO.StringReader(json);
        Assert.Equal(PeekHeaderViaDom(json), SaveCodec.PeekHeader(reader));
    }

    /// <summary>流し読みは読み取りバッファ（64K字）の境目をまたいでも同じに読める。</summary>
    [Fact]
    public void PeekHeader_Streaming_SurvivesBufferBoundaries()
    {
        var filler = new System.Text.StringBuilder();
        for (var i = 0; i < 30000; i++) filler.Append("{\"k\":\"v\\\"").Append(i).Append("\"},");
        var json = "{\"version\":5,\"big\":[" + filler + "1],\"week\":12,\"yearIndex\":4,\"schoolName\":\"境目\"}";
        Assert.True(json.Length > 3 * 65536);
        var h = SaveCodec.PeekHeader(json);
        Assert.Equal(new SaveHeader(5, 12, 4, "境目"), h);
    }

    // ===== 勝敗投手の概念撤去（issue remove-pitcher-win-loss-concept・2026-08-29） =====

    /// <summary>
    /// 新規セーブは投手成績に "w"/"l" キーを含まないこと（撤去の確認）。
    /// </summary>
    [Fact]
    public void NewSave_PitchingJson_HasNoWinLossKeys()
    {
        var json = SaveCodec.Serialize(SaveTestFixtures.BuildRichState());
        Assert.DoesNotContain("\"w\":", json);
        Assert.DoesNotContain("\"l\":", json);
    }

    /// <summary>
    /// 旧セーブ（投手成績に "w"/"l" が残っている）も読めること。版は上げていない＝キーが余分にあるだけで、
    /// <see cref="Saves.StatsSaves.RestorePitchingInto"/> が読まずに無視する（`SaveCodec.Migrate` 側の対応は不要）。
    /// </summary>
    [Fact]
    public void OldSave_WithPitchingWinLossKeys_StillLoads()
    {
        var state = SaveTestFixtures.BuildRichState();
        var json = SaveCodec.Serialize(state);

        // "pit":{ の直後に旧セーブ由来の "w"/"l" を挿し込む（他のキーの値には触れない＝安全な注入）。
        var pitMarker = "\"pit\":{";
        var start = json.IndexOf(pitMarker, System.StringComparison.Ordinal);
        Assert.True(start >= 0, "投手成績（pit）が直列化されていない");
        var insertAt = start + pitMarker.Length;
        var withWinLoss = json.Substring(0, insertAt) + "\"w\":2,\"l\":1," + json.Substring(insertAt);

        Assert.Contains("\"w\":2", withWinLoss);
        Assert.Contains("\"l\":1", withWinLoss);
        Assert.True(SaveCodec.TryDeserialize(withWinLoss, out var restored, out var err), err);

        // w/l 以外の投手成績はそのまま復元される（余分なキーが無視されただけ）ことを確認する。
        var expectedOuts = state.Stats.Career.Players.Values.First(p => p.Pitching.Games > 0).Pitching.Outs;
        var restoredOuts = restored.Stats.Career.Players.Values.First(p => p.Pitching.Games > 0).Pitching.Outs;
        Assert.Equal(expectedOuts, restoredOuts);
    }

    // ===== チームの勢い（issue #863・v24） =====

    [Fact]
    public void MomentumLevel_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.MomentumLevel = 2;
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(2, s.MomentumLevel);
    }

    [Fact]
    public void V23Save_WithoutMomentumLevel_StillLoads_AsZero()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.MomentumLevel = 3;
        var json = SaveCodec.Serialize(state)
            .Replace(",\"momentumLevel\":3", "")
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":23");
        Assert.DoesNotContain("\"momentumLevel\"", json);

        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(0, s.MomentumLevel);
    }

    // ===== 束7: 大会報奨の基準・プロ入りの名声・取材のプレッシャー（issue #1469 #1270 #1467） =====

    [Fact]
    public void EconomyBundle7Fields_RoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.ManagerGrownKoshienWinsBaseline = 4;
        state.ManagerPendingDraftFame = 6.0;
        state.PendingMatchPressure = 1;
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(4, s.ManagerGrownKoshienWinsBaseline);
        Assert.Equal(6.0, s.ManagerPendingDraftFame);
        Assert.Equal(1, s.PendingMatchPressure);
    }

    /// <summary>キーを持たない旧セーブも読める（基準は null＝次の総括で今の通算を採る・保留は0）。</summary>
    [Fact]
    public void SaveWithoutEconomyBundle7Keys_StillLoads()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.ManagerGrownKoshienWinsBaseline = 4;
        state.ManagerPendingDraftFame = 6.0;
        state.PendingMatchPressure = 1;
        var json = SaveCodec.Serialize(state)
            .Replace(",\"managerGrownKoshienWinsBaseline\":4", "")
            .Replace(",\"managerPendingDraftFame\":6", "")
            .Replace(",\"pendingMatchPressure\":1", "");
        Assert.DoesNotContain("managerGrownKoshienWinsBaseline", json);
        Assert.DoesNotContain("managerPendingDraftFame", json);
        Assert.DoesNotContain("pendingMatchPressure", json);

        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Null(s.ManagerGrownKoshienWinsBaseline);
        Assert.Equal(0.0, s.ManagerPendingDraftFame);
        Assert.Equal(0, s.PendingMatchPressure);
    }

    // ===== 指名を確定した最後の年度（issue #1731） =====

    [Fact]
    public void DraftNominatedYearIndex_RoundTrips_AndOldSavesLoadAsZero()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.DraftNominatedYearIndex = 3;
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(3, s.DraftNominatedYearIndex);

        var old = json.Replace(",\"draftNominatedYearIndex\":3", "");
        Assert.DoesNotContain("draftNominatedYearIndex", old);
        Assert.True(SaveCodec.TryDeserialize(old, out var s2, out var err2), err2);
        Assert.Equal(0, s2.DraftNominatedYearIndex);
    }

    // ===== 成長タイプの分野別化（issue #866・v25） =====

    [Fact]
    public void GrowthDomainTypes_RoundTrip()
    {
        var state = SaveTestFixtures.BuildRichState();
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);

        for (var i = 0; i < state.Roster.Count; i++)
        {
            Assert.Equal(state.Roster[i].PitchingGrowthType, s.Roster[i].PitchingGrowthType);
            Assert.Equal(state.Roster[i].BattingGrowthType, s.Roster[i].BattingGrowthType);
            Assert.Equal(state.Roster[i].DefenseGrowthType, s.Roster[i].DefenseGrowthType);
        }
    }

    /// <summary>
    /// 旧セーブ（v24以前）には部員ごとの分野別キーが無い。null＝基本タイプに従う、として読める
    /// （挙動不変）こと。新規追加3キーは安全な既定（null）が決まっているので Migrate では補わず、
    /// DevelopingPlayerSaves.FromJson の Has 分岐で読む（他の v24以前キーと同じ作法）。
    /// </summary>
    [Fact]
    public void V24Save_WithoutGrowthDomainTypes_StillLoads_AsNull_FollowingBaseType()
    {
        var state = SaveTestFixtures.BuildRichState();
        var json = SaveCodec.Serialize(state);
        json = Regex.Replace(json, "\"pitchingGrowthType\":(\"[A-Za-z]+\"|null),", "");
        json = Regex.Replace(json, "\"battingGrowthType\":(\"[A-Za-z]+\"|null),", "");
        json = Regex.Replace(json, "\"defenseGrowthType\":(\"[A-Za-z]+\"|null),", "");
        json = json.Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":24");
        Assert.DoesNotContain("pitchingGrowthType", json);
        Assert.DoesNotContain("battingGrowthType", json);
        Assert.DoesNotContain("defenseGrowthType", json);

        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(state.Roster.Count, s.Roster.Count);
        foreach (var p in s.Roster)
        {
            Assert.Null(p.PitchingGrowthType);
            Assert.Null(p.BattingGrowthType);
            Assert.Null(p.DefenseGrowthType);
            // GrowthTypeFor は null を基本タイプへ落とす＝旧セーブは「全分野＝基本タイプ1つ」で読める。
            foreach (var k in AbilityKinds.All)
                Assert.Equal(p.GrowthType, p.GrowthTypeFor(k));
        }
    }

    /// <summary>
    /// 背番号決定待ち（issue #954・v33）と新チームを発足させた年度が往復すること。
    /// 旧セーブ（v32以前）は背番号決定待ちなし。発足年度は「第18週を過ぎていればその年度」で補う
    /// （第18週の固定フックは通過済み＝二度と発足させない側に倒す）。
    /// </summary>
    [Fact]
    public void UniformNumberPending_RoundTrips_AndV32SaveMigrates()
    {
        var state = SaveTestFixtures.BuildRichState();
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.True(s.UniformNumberPending);
        Assert.Equal(2, s.NewTeamStartedYear);

        var cal = new SeasonCalendar();
        foreach (var (week, expected) in new[] { (cal.SummerRetireWeek, 0), (cal.SummerRetireWeek + 1, state.YearIndex) })
        {
            var v32 = Regex.Replace(json, "\"uniformNumberPending\":(true|false),", "");
            v32 = Regex.Replace(v32, "\"newTeamStartedYear\":-?[0-9]+,", "");
            v32 = new Regex("\"week\":[0-9]+,").Replace(v32, $"\"week\":{week},", 1);   // 先頭の暦の週だけ
            v32 = v32.Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":32");
            Assert.DoesNotContain("uniformNumberPending", v32);
            Assert.DoesNotContain("newTeamStartedYear", v32);

            Assert.True(SaveCodec.TryDeserialize(v32, out var old, out var err2), err2);
            Assert.False(old.UniformNumberPending);
            Assert.Equal(expected, old.NewTeamStartedYear);
        }
    }

    // ===== 対左投手経験（設計書02 §2.3「左のプレミア」・issue #1072） =====

    [Fact]
    public void LeftExperiencePa_RoundTrips()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Roster[0].LeftExperiencePa = 37.5;
        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);

        for (var i = 0; i < state.Roster.Count; i++)
            Assert.Equal(state.Roster[i].LeftExperiencePa, s.Roster[i].LeftExperiencePa, 9);
    }

    /// <summary>
    /// 旧セーブ（部員ごとの leftExpPa キーが無い）は0（蓄積なしから）で読める（他の新規追加キーと同じ
    /// Has 分岐の作法。<see cref="SaveCodec.CurrentVersion"/> は動かさない）。
    /// </summary>
    [Fact]
    public void OldSave_WithoutLeftExpPa_StillLoads_AsZero()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Roster[0].LeftExperiencePa = 42.0;
        var json = Regex.Replace(SaveCodec.Serialize(state), "\"leftExpPa\":-?[0-9.eE+]+,", "");
        Assert.DoesNotContain("leftExpPa", json);

        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(state.Roster.Count, s.Roster.Count);
        foreach (var p in s.Roster) Assert.Equal(0.0, p.LeftExperiencePa);
    }
}
