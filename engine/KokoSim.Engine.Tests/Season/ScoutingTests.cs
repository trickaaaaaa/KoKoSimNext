using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// スカウト（設計書04 §2・issue #867）。枠数は年契約「スカウト網」の段から、候補生成・入部成否の
/// 単調性、受動枠を1ビットも動かさないこと、を固定する。旧 <c>RecruitingTests</c>（issue #588）を置き換える。
/// </summary>
public sealed class ScoutingTests
{
    private static readonly RosterCoefficients Roster = new();
    private static readonly ScoutCoefficients C = new();
    private static readonly TeamStrengthCoefficients Strength = new();
    private static readonly ContractCatalog Contracts = ContractCatalog.Default;

    // ── 枠の解禁（スカウト網の契約段） ──────────────────────────────

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 4)]
    public void SlotsForLevel_MatchesContractTiers(int level, int expectedSlots)
        => Assert.Equal(expectedSlots, ScoutModel.SlotsForLevel(level, Contracts));

    // ── 距離 ────────────────────────────────────────────────

    [Theory]
    [InlineData(13, 13, RecruitDistance.SamePrefecture)]  // 神奈川 → 神奈川
    [InlineData(13, 12, RecruitDistance.SameRegion)]      // 神奈川 → 東京（関東）
    [InlineData(13, 21, RecruitDistance.NeighborRegion)]  // 神奈川 → 静岡（中部＝関東の隣）
    [InlineData(13, 46, RecruitDistance.Far)]             // 神奈川 → 沖縄（九州）
    [InlineData(0, 13, RecruitDistance.NeighborRegion)]   // 北海道 → 神奈川（北海道東北の隣＝関東）
    [InlineData(0, 46, RecruitDistance.Far)]              // 北海道 → 沖縄
    public void Distance_UsesRegionBands(int from, int to, RecruitDistance expected)
        => Assert.Equal(expected, PrefectureRegions.DistanceBetween(from, to));

    [Theory]
    // 各地方の最初と最後の県Id（境界）。JIS順0基点。
    [InlineData(0, JapanRegion.HokkaidoTohoku)] [InlineData(6, JapanRegion.HokkaidoTohoku)]
    [InlineData(7, JapanRegion.Kanto)] [InlineData(13, JapanRegion.Kanto)]
    [InlineData(14, JapanRegion.Chubu)] [InlineData(22, JapanRegion.Chubu)]
    [InlineData(23, JapanRegion.Kinki)] [InlineData(29, JapanRegion.Kinki)]
    [InlineData(30, JapanRegion.Chugoku)] [InlineData(34, JapanRegion.Chugoku)]
    [InlineData(35, JapanRegion.Shikoku)] [InlineData(38, JapanRegion.Shikoku)]
    [InlineData(39, JapanRegion.Kyushu)] [InlineData(46, JapanRegion.Kyushu)]
    public void RegionOf_BoundaryPrefectures_BelongToTheirRegion(int id, JapanRegion expected)
        => Assert.Equal(expected, PrefectureRegions.RegionOf(id));

    [Fact]
    public void EveryPrefectureHasRegion()
    {
        // 全県が7地方のどれかに入り、各地方が少なくとも1県を持つ。
        var regions = Enumerable.Range(0, PrefectureNames.Japanese.Count).Select(PrefectureRegions.RegionOf).ToList();
        Assert.All(regions, r => Assert.True(System.Enum.IsDefined(typeof(JapanRegion), r)));
        Assert.Equal(System.Enum.GetValues(typeof(JapanRegion)).Length, regions.Distinct().Count());
    }

    // ── 候補リストの生成 ────────────────────────────────────────

    [Fact]
    public void BuildCandidates_IsDeterministic()
    {
        var a = Build(seed: 800001, level: 2, field: ScoutField.Omakase);
        var b = Build(seed: 800001, level: 2, field: ScoutField.Omakase);
        Assert.Equal(a.Candidates.Select(Key), b.Candidates.Select(Key));
    }

    [Fact]
    public void BuildCandidates_NoSlots_WhenUncontracted()
    {
        var state = Build(seed: 800002, level: 0, field: ScoutField.Omakase);
        Assert.Equal(0, state.Slots);
        Assert.Empty(state.Candidates);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 4)]
    public void BuildCandidates_SizeIsSlotsTimesCandidatesPerSlot(int level, int slots)
    {
        var state = Build(seed: 800003, level: level, field: ScoutField.Omakase);
        Assert.Equal(slots, state.Slots);
        Assert.Equal(slots * C.CandidatesPerSlot, state.Candidates.Count);
    }

    /// <summary>投球を選ぶと、候補群の投手力（平均）がおまかせより高くなる（ラベルは一切付けない）。</summary>
    [Fact]
    public void BuildCandidates_FieldBiasSkewsTowardChosenAxis()
    {
        double AvgPitching(ScoutField field)
        {
            var total = 0.0;
            var n = 0;
            for (var s = 0; s < 20; s++)
            {
                var state = Build(900000 + s, level: 3, field: field);
                foreach (var c in state.Candidates)
                {
                    total += PlayerStrengthProfile.Compute(c.Player, Strength).Pitching;
                    n++;
                }
            }
            return total / n;
        }

        var pitching = AvgPitching(ScoutField.Pitching);
        var omakase = AvgPitching(ScoutField.Omakase);
        Assert.True(pitching > omakase, $"投球傾き {pitching:F1} がおまかせ {omakase:F1} を上回っていない");
    }

    /// <summary>候補に守備位置・投手適性のラベルは一切出ない（CLAUDE.md「守備位置はゲームが提示しない」）。
    /// 候補が持つのは <see cref="DevelopingPlayer"/> そのもの（受動枠と同じ型）だけで、スカウト専用の
    /// ポジション/役割フィールドは <see cref="ScoutCandidate"/> に存在しない（コンパイル時に保証）。</summary>
    [Fact]
    public void BuildCandidates_CarriesNoPositionLabel()
    {
        var state = Build(800004, level: 3, field: ScoutField.Pitching);
        Assert.NotEmpty(state.Candidates);
        // ScoutCandidate / ScoutReport のプロパティ名を見ても「投手/野手」ラベルが無いことを確認する。
        var candidateProps = typeof(ScoutCandidate).GetProperties().Select(p => p.Name);
        var reportProps = typeof(ScoutReport).GetProperties().Select(p => p.Name);
        foreach (var name in candidateProps.Concat(reportProps))
        {
            Assert.DoesNotContain("Pitcher", name);
            Assert.DoesNotContain("Position", name);
        }
    }

    // ── 見立ての段ゲート ────────────────────────────────────────

    [Fact]
    public void Report_Tier1_OnlyBlurb()
    {
        var state = Build(800005, level: 1, field: ScoutField.Omakase);
        foreach (var c in state.Candidates)
        {
            Assert.Equal(1, c.Report.Tier);
            Assert.NotEmpty(c.Report.BlurbAxis);
            Assert.Equal(0.0, c.Report.Batting);
            Assert.Equal(0.0, c.Report.Contact);
        }
    }

    [Fact]
    public void Report_Tier2_HasCategoryRanksButNoIndividualAbility()
    {
        var state = Build(800006, level: 2, field: ScoutField.Omakase);
        foreach (var c in state.Candidates)
        {
            Assert.Equal(2, c.Report.Tier);
            Assert.True(c.Report.Batting > 0 || c.Report.Mobility > 0 || c.Report.Defense > 0 || c.Report.Pitching > 0);
            Assert.Equal(0.0, c.Report.Contact);
            Assert.Equal(0.0, c.Report.Velocity);
        }
    }

    [Fact]
    public void Report_Tier3_HasIndividualAbilities()
    {
        var state = Build(800007, level: 3, field: ScoutField.Omakase);
        foreach (var c in state.Candidates)
        {
            Assert.Equal(3, c.Report.Tier);
            Assert.True(c.Report.Contact > 0);
            Assert.True(c.Report.Velocity > 0);
        }
    }

    /// <summary>段が低いほど寸評・ランクの見立てノイズが大きい（当たりにくい）。</summary>
    [Fact]
    public void ReportNoise_ShrinksAsTierRises()
        => Assert.True(C.ReportNoiseSdTier1 > C.ReportNoiseSdTier2 && C.ReportNoiseSdTier2 > C.ReportNoiseSdTier3);

    // ── 入部成否の単調性 ───────────────────────────────────────

    [Fact]
    public void SuccessProbability_Prestige_RisesWithFame()
    {
        var p = Candidate(RecruitDistance.SameRegion, Tier.C, CareerPathPreference.Prestige);
        var low = ScoutModel.SuccessProbability(p, 0, Tier.C, hasDorm: true, opportunity: 0.5, C);
        var high = ScoutModel.SuccessProbability(p, 90, Tier.C, hasDorm: true, opportunity: 0.5, C);
        Assert.True(low < high, $"{low:F3} / {high:F3}");
    }

    [Fact]
    public void SuccessProbability_PlayingTime_RisesWithOpportunity()
    {
        var p = Candidate(RecruitDistance.SameRegion, Tier.C, CareerPathPreference.PlayingTime);
        var low = ScoutModel.SuccessProbability(p, 50, Tier.C, hasDorm: true, opportunity: 0.0, C);
        var high = ScoutModel.SuccessProbability(p, 50, Tier.C, hasDorm: true, opportunity: 1.0, C);
        Assert.True(low < high, $"{low:F3} / {high:F3}");
    }

    [Fact]
    public void SuccessProbability_Local_FallsWithDistanceMoreThanOthers()
    {
        double Delta(CareerPathPreference pref) =>
            ScoutModel.SuccessProbability(Candidate(RecruitDistance.SamePrefecture, Tier.C, pref), 50, Tier.C, false, 0.5, C)
            - ScoutModel.SuccessProbability(Candidate(RecruitDistance.Far, Tier.C, pref), 50, Tier.C, false, 0.5, C);

        var localDelta = Delta(CareerPathPreference.Local);
        var prestigeDelta = Delta(CareerPathPreference.Prestige);
        Assert.True(localDelta > prestigeDelta, $"地元志向の距離影響 {localDelta:F3} が他 {prestigeDelta:F3} より大きくない");
    }

    [Fact]
    public void Dorm_ReducesDistancePenaltyOnly()
    {
        var far = Candidate(RecruitDistance.Far, Tier.C, CareerPathPreference.Local);
        Assert.True(
            ScoutModel.SuccessProbability(far, 50, Tier.C, true, 0.5, C)
            > ScoutModel.SuccessProbability(far, 50, Tier.C, false, 0.5, C));

        var home = Candidate(RecruitDistance.SamePrefecture, Tier.C, CareerPathPreference.Local);
        Assert.Equal(
            ScoutModel.SuccessProbability(home, 50, Tier.C, false, 0.5, C),
            ScoutModel.SuccessProbability(home, 50, Tier.C, true, 0.5, C), 9);
    }

    [Fact]
    public void Probability_FallsWithStrongerRivalOnly()
    {
        var baseline = ScoutModel.SuccessProbability(
            Candidate(RecruitDistance.SamePrefecture, Tier.C, CareerPathPreference.Prestige), 50, Tier.C, false, 0.5, C);

        Assert.True(ScoutModel.SuccessProbability(
            Candidate(RecruitDistance.SamePrefecture, Tier.A, CareerPathPreference.Prestige), 50, Tier.C, false, 0.5, C) < baseline);
        Assert.Equal(baseline, ScoutModel.SuccessProbability(
            Candidate(RecruitDistance.SamePrefecture, Tier.F, CareerPathPreference.Prestige), 50, Tier.C, false, 0.5, C), 9);
    }

    [Fact]
    public void Probability_RisesWithVisits_ThenSaturates()
    {
        var prev = -1.0;
        var saturated = false;
        for (var visits = 0; visits <= 12; visits++)
        {
            var p = Candidate(RecruitDistance.SamePrefecture, Tier.C, CareerPathPreference.Prestige);
            p.Visits = visits;
            var prob = ScoutModel.SuccessProbability(p, 50, Tier.C, false, 0.5, C);
            Assert.True(prob >= prev, "訪問を増やして下がった");
            if (visits > 0 && System.Math.Abs(prob - prev) < 1e-12) saturated = true;
            prev = prob;
            Assert.InRange(prob, C.ProbabilityMin, C.ProbabilityMax);
        }
        Assert.True(saturated, "訪問の上積みが頭打ちになっていない");
    }

    // ── 訪問の手応え（設計書04 §2.4「訪問の手応え」） ─────────────────

    [Theory]
    [InlineData(0.02, VisitResponse.Cold)]
    [InlineData(0.24, VisitResponse.Cold)]
    [InlineData(0.25, VisitResponse.Lukewarm)]
    [InlineData(0.44, VisitResponse.Lukewarm)]
    [InlineData(0.45, VisitResponse.Warm)]
    [InlineData(0.64, VisitResponse.Warm)]
    [InlineData(0.65, VisitResponse.Eager)]
    [InlineData(0.92, VisitResponse.Eager)]
    public void ResponseOf_BandsTheProbabilityIntoFourSteps(double probability, VisitResponse expected)
        => Assert.Equal(expected, ScoutModel.ResponseOf(probability, C));

    [Fact]
    public void Candidate_HasNoResponse_UntilVisited()
        => Assert.All(Build(800021, level: 3, field: ScoutField.Omakase).Candidates,
            c => Assert.Equal(VisitResponse.None, c.Response));

    [Fact]
    public void UpdateResponse_MatchesTheProbabilityAtThatMoment_AndIsStored()
    {
        var roster = new List<DevelopingPlayer>();
        var p = Candidate(RecruitDistance.SamePrefecture, Tier.C, CareerPathPreference.Prestige);
        p.Visits = 1;

        var got = ScoutModel.UpdateResponse(p, fame: 50, Tier.C, hasDorm: false, roster, Strength, C);

        var prob = ScoutModel.SuccessProbability(
            p, 50, Tier.C, false, ScoutModel.OpportunityScore(p.Player, roster, Strength), C);
        Assert.Equal(ScoutModel.ResponseOf(prob, C), got);
        Assert.Equal(got, p.Response);
        Assert.NotEqual(VisitResponse.None, got);
    }

    [Fact]
    public void UpdateResponse_NeverGetsWorseWithMoreVisits_WhenRivalStaysPut()
    {
        var roster = new List<DevelopingPlayer>();
        var p = Candidate(RecruitDistance.Far, Tier.C, CareerPathPreference.Prestige);
        var prev = VisitResponse.None;
        for (var visits = 1; visits <= 6; visits++)
        {
            p.Visits = visits;
            var r = ScoutModel.UpdateResponse(p, 30, Tier.C, false, roster, Strength, C);
            Assert.True(r >= prev, $"訪問{visits}回目で手応えが下がった: {prev} → {r}");
            prev = r;
        }
    }

    [Fact]
    public void Response_SurvivesSaveLoad_AndOldSavesReadAsNone()
    {
        var s = Build(800022, level: 2, field: ScoutField.Omakase);
        s.Candidates[0].Response = VisitResponse.Warm;

        var json = KokoSim.Engine.Saves.ScoutingSaves.ToJson(s);
        var back = KokoSim.Engine.Saves.ScoutingSaves.FromJson(json)!;
        Assert.Equal(VisitResponse.Warm, back.Candidates[0].Response);
        Assert.Equal(VisitResponse.None, back.Candidates[1].Response);

        // 手応えを持たない旧セーブ（項目なし）は「まだ無い」で読む。
        var text = json.ToString()!.Replace("\"response\":\"Warm\",", "").Replace("\"response\":\"None\",", "");
        Assert.DoesNotContain("response", text);
        var old = KokoSim.Engine.Saves.ScoutingSaves.FromJson(KokoSim.Engine.Saves.Json.JsonParser.Parse(text))!;
        Assert.Equal(VisitResponse.None, old.Candidates[0].Response);
    }

    // 盗塁の見立てを持たない旧セーブ（#3669 より前は走塁を見立てていた）は、走塁の見立てのずれを盗塁に当てて読む。
    [Fact]
    public void StealReading_SurvivesSaveLoad_AndOldSavesCarryOverTheReadingError()
    {
        var s = Build(800022, level: 3, field: ScoutField.Omakase);
        var json = KokoSim.Engine.Saves.ScoutingSaves.ToJson(s);
        var back = KokoSim.Engine.Saves.ScoutingSaves.FromJson(json)!;
        Assert.All(s.Candidates.Zip(back.Candidates), x => Assert.Equal(x.First.Report.Steal, x.Second.Report.Steal, 6));

        var text = json.ToString()!.Replace("\"steal\":", "\"baserunning\":");
        Assert.DoesNotContain("\"steal\"", text);
        var old = KokoSim.Engine.Saves.ScoutingSaves.FromJson(KokoSim.Engine.Saves.Json.JsonParser.Parse(text))!;
        Assert.NotEmpty(old.Candidates);
        foreach (var (now, read) in s.Candidates.Zip(old.Candidates))
        {
            var error = now.Report.Steal - now.Player.Level(AbilityKind.Baserunning);   // 旧セーブの「走塁の見立て」として置いた値のずれ
            Assert.Equal(Math.Clamp(now.Player.Level(AbilityKind.Steal) + error, 1.0, 99.0), read.Report.Steal, 6);
        }
    }

    // ── 訪問（issue #1249） ─────────────────────────────────────

    private const ulong SeedBase = 0x5589_0000UL;

    [Fact]
    public void TryVisit_NotEnoughFunds_ChangesNothing()
    {
        var list = Build(800010, level: 2, field: ScoutField.Omakase);
        var before = list.TargetedCount;

        var outcome = ScoutModel.TryVisit(list, 0, inSeason: true, funds: 0.0, C, SeedBase, out var cost);

        Assert.Equal(ScoutVisitOutcome.NotEnoughFunds, outcome);
        Assert.Equal(0.0, cost);
        Assert.False(list.Candidates[0].Targeted);
        Assert.Equal(0, list.Candidates[0].Visits);
        Assert.Equal(before, list.TargetedCount);
    }

    [Fact]
    public void TryVisit_NotEnoughFunds_DoesNotConsumeSlot()
    {
        var list = Build(800011, level: 1, field: ScoutField.Omakase);
        for (var i = 0; i < list.Candidates.Count; i++)
            ScoutModel.TryVisit(list, i, true, 0.0, C, SeedBase, out _);

        Assert.Equal(0, list.TargetedCount);
        var ok = ScoutModel.TryVisit(list, 0, true, 1000.0, C, SeedBase, out var cost);
        Assert.NotEqual(ScoutVisitOutcome.SlotsFull, ok);
        Assert.True(cost > 0.0);
        Assert.True(list.Candidates[0].Targeted);
    }

    [Fact]
    public void TryVisit_SlotsFull_AndOutOfSeason_AndResolved_ChangeNothing()
    {
        var list = Build(800012, level: 1, field: ScoutField.Omakase);
        for (var i = 0; i < list.Slots; i++)
            ScoutModel.TryVisit(list, i, true, 1000.0, C, SeedBase, out _);
        var extra = list.Slots;
        Assert.Equal(ScoutVisitOutcome.SlotsFull,
            ScoutModel.TryVisit(list, extra, true, 1000.0, C, SeedBase, out _));
        Assert.False(list.Candidates[extra].Targeted);

        Assert.Equal(ScoutVisitOutcome.OutOfSeason,
            ScoutModel.TryVisit(list, 0, false, 1000.0, C, SeedBase, out _));

        list.Resolved = true;
        var visits = list.Candidates[0].Visits;
        Assert.Equal(ScoutVisitOutcome.OutOfSeason,
            ScoutModel.TryVisit(list, 0, true, 1000.0, C, SeedBase, out _));
        Assert.Equal(visits, list.Candidates[0].Visits);
    }

    [Fact]
    public void VisitStreamKey_DiffersByYearCandidateAndVisitCount()
    {
        var keys = new HashSet<ulong>();
        for (var year = 1; year <= 6; year++)
        for (var idx = 0; idx < 12; idx++)
        for (var v = 0; v < 8; v++)
            Assert.True(keys.Add(ScoutModel.VisitStreamKey(year, idx, v)), $"衝突 {year}/{idx}/{v}");
    }

    [Fact]
    public void TryVisit_Rival_DependsOnYear_NotOnVisitOrder()
    {
        // 同じ「k回目の訪問」でも年度が違えば抽選が変わる（年度が式に無いと毎年同じ結果になる）。
        string Pattern(int year)
        {
            var list = Build(800013, level: 3, field: ScoutField.Omakase);
            list.YearIndex = year;
            var sb = new System.Text.StringBuilder();
            for (var i = 0; i < 40; i++)
            {
                var o = ScoutModel.TryVisit(list, i % list.Slots, true, 1e9, C, SeedBase, out _);
                sb.Append(o == ScoutVisitOutcome.VisitedWithRivalMove ? '1' : '0');
            }
            return sb.ToString();
        }
        Assert.NotEqual(Pattern(2), Pattern(3));

        // 訪問の順番を入れ替えても、各候補の n 回目の結果は変わらない。
        var a = Build(800014, level: 3, field: ScoutField.Omakase);
        var b = Build(800014, level: 3, field: ScoutField.Omakase);
        for (var round = 0; round < 3; round++)
            for (var i = 0; i < a.Slots; i++) ScoutModel.TryVisit(a, i, true, 1e9, C, SeedBase, out _);
        for (var i = a.Slots - 1; i >= 0; i--)
            for (var round = 0; round < 3; round++) ScoutModel.TryVisit(b, i, true, 1e9, C, SeedBase, out _);
        for (var i = 0; i < a.Slots; i++)
            Assert.Equal(a.Candidates[i].RivalTier, b.Candidates[i].RivalTier);
    }

    [Fact]
    public void TryVisit_SaveLoadMidway_GivesSameResultAsUninterrupted()
    {
        var a = Build(800015, level: 3, field: ScoutField.Omakase);
        for (var i = 0; i < 10; i++) ScoutModel.TryVisit(a, 0, true, 1e9, C, SeedBase, out _);

        var b = Build(800015, level: 3, field: ScoutField.Omakase);
        for (var i = 0; i < 4; i++) ScoutModel.TryVisit(b, 0, true, 1e9, C, SeedBase, out _);
        // セーブ→ロードを模す（状態は JSON で往復・訪問カウンタ以外に持ち越すものは無い）。
        var json = KokoSim.Engine.Saves.ScoutingSaves.ToJson(b);
        b = KokoSim.Engine.Saves.ScoutingSaves.FromJson(json)!;
        for (var i = 0; i < 6; i++) ScoutModel.TryVisit(b, 0, true, 1e9, C, SeedBase, out _);

        Assert.Equal(a.Candidates[0].RivalTier, b.Candidates[0].RivalTier);
        Assert.Equal(a.Candidates[0].Visits, b.Candidates[0].Visits);
    }

    [Fact]
    public void StreamKey_DoesNotCollideAcrossWeeksEvenWithLargeSeq()
    {
        var keys = new HashSet<ulong>();
        for (var year = 1; year <= 3; year++)
        for (var week = 1; week <= 52; week++)
        for (var seq = 1; seq <= 300; seq += 7)
            Assert.True(keys.Add(StreamKey.Of(year, week, seq)));
    }

    [Fact]
    public void Visit_IncrementsAndCanRaiseRival()
    {
        var list = Build(800008, level: 3, field: ScoutField.Omakase);
        var p = list.Candidates[0];
        var startRank = ScoutModel.TierRank(p.RivalTier);
        var rng = new Xoshiro256Random(999);

        var raised = 0;
        for (var i = 0; i < 50; i++) if (ScoutModel.Visit(p, C, rng)) raised++;

        Assert.Equal(50, p.Visits);
        Assert.True(raised > 0, "50回訪問して争奪戦が一度も起きない");
        Assert.True(ScoutModel.TierRank(p.RivalTier) >= startRank);
        Assert.True(ScoutModel.TierRank(p.RivalTier) <= ScoutModel.TierRank(Tier.S));
    }

    [Fact]
    public void Resolve_OnlyTargeted_AndIsIdempotent()
    {
        var roster = new List<DevelopingPlayer> { new() };

        // 勝つ候補が出るシードを探す（勝ちが0件だと Assert.All も2回目の空確認も空集合で通ってしまう）。
        for (ulong seed = 555; seed < 555 + 200; seed++)
        {
            var state = Build(800009, level: 3, field: ScoutField.Omakase);
            state.Candidates[0].Targeted = true;
            state.Candidates[1].Targeted = true;
            foreach (var c in state.Candidates.Where(c => c.Targeted)) c.Visits = 3;

            var won = ScoutModel.Resolve(state, 60, Tier.C, true, roster, Strength, C, new Xoshiro256Random(seed));
            if (won.Count == 0) continue;

            Assert.True(state.Resolved);
            foreach (var c in state.Candidates) Assert.Equal(c.Targeted, c.Decided);
            Assert.All(won, c => Assert.True(c.Targeted && c.Succeeded));

            var again = ScoutModel.Resolve(state, 60, Tier.C, true, roster, Strength, C, new Xoshiro256Random(1));
            Assert.Empty(again);
            return;
        }
        Assert.Fail("200シード回しても勝つ候補が出ない＝冪等性を検査できない");
    }

    [Fact]
    public void OpportunityScore_HigherWhenRosterIsWeaker()
    {
        var candidate = Build(800010, level: 3, field: ScoutField.Batting).Candidates[0].Player;

        var weakRoster = new List<DevelopingPlayer> { WeakPlayer(), WeakPlayer() };
        var strongRoster = new List<DevelopingPlayer> { StrongPlayer(), StrongPlayer() };

        var weak = ScoutModel.OpportunityScore(candidate, weakRoster, Strength);
        var strong = ScoutModel.OpportunityScore(candidate, strongRoster, Strength);
        Assert.True(weak > strong, $"弱いロスターの方が空きが大きくない: weak={weak:F2} strong={strong:F2}");
    }

    /// <summary>
    /// 受動枠の新入生は同じシードで同じ顔ぶれになる（不変条件#2）。スカウトは自前の乱数源を受け取る作りで
    /// 受動枠の乱数と共有しない（構造で隔離）ので、ここは「スカウトを挟んでも受動枠が同じ」ことの決定論だけを見る。
    /// </summary>
    [Fact]
    public void PassiveIntake_IsDeterministic_EvenWithScoutingInBetween()
    {
        const ulong master = 20261109UL;

        IReadOnlyList<DevelopingPlayer> Intake() =>
            ProspectGenerator.Intake(2, Roster, new Xoshiro256Random(master ^ 0x5535_0002UL));

        var before = Intake().Select(p => p.Name).ToList();

        for (var i = 0; i < 5; i++)
        {
            var state = ScoutModel.BuildCandidates(
                2, ScoutField.Batting, level: 3, slots: 4, homePrefectureId: 13, homeTier: Tier.C,
                talentCenter: Roster.TalentCenterDefault, contractQualityAdd: 6, roster: Roster, c: C,
                strengthCoeff: Strength, rng: new Xoshiro256Random(master ^ (0x5588_0000UL ^ (ulong)i)));
            foreach (var c in state.Candidates) ScoutModel.Visit(c, C, new Xoshiro256Random((ulong)i));
        }

        Assert.Equal(before, Intake().Select(p => p.Name).ToList());
    }

    // ── 補助 ────────────────────────────────────────────────

    private static string Given(string name) => name.Substring(name.LastIndexOf('　') + 1);

    [Theory]
    [InlineData(11)]
    [InlineData(22)]
    [InlineData(33)]
    [InlineData(44)]
    public void BuildCandidates_AvoidsGivenNamesOfExistingMembers(int seed)
    {
        // 在籍部員の下の名前を避けて候補を作る（苗字は被ってよい）。能力は変わらない。issue #3001
        var plain = Build(seed, level: 3, ScoutField.Omakase);
        var existing = plain.Candidates.Select(c => c.Player.Name).ToList();   // 候補と同じ名前の部員がいる最悪の場合
        var avoided = ScoutModel.BuildCandidates(
            yearIndex: 2, field: ScoutField.Omakase, level: 3, slots: ScoutModel.SlotsForLevel(3, Contracts),
            homePrefectureId: 13, homeTier: Tier.C, talentCenter: Roster.TalentCenterDefault,
            contractQualityAdd: 6, roster: Roster, c: C, strengthCoeff: Strength,
            rng: new Xoshiro256Random((ulong)seed), existingNames: existing);

        var taken = new HashSet<string>(existing.Select(Given));
        Assert.All(avoided.Candidates, c => Assert.DoesNotContain(Given(c.Player.Name), taken));
        Assert.Equal(plain.Candidates.Count, avoided.Candidates.Count);
        for (var i = 0; i < plain.Candidates.Count; i++)
            Assert.Equal(plain.Candidates[i].Player.Level(AbilityKind.Contact), avoided.Candidates[i].Player.Level(AbilityKind.Contact));
    }

    [Fact]
    public void AvoidGivenNameClashes_RedrawsOnlyAutoKids_AndKeepsScoutedNames()
    {
        var vocab = new PlayerNameVocab();
        var players = ProspectGenerator.Intake(2, Roster, new Xoshiro256Random(5), fixedCount: 6).ToList();
        // 自動の子4人＋スカウトで入る子2人。自動の1人目はスカウトの子と、2人目は在籍部員と下の名前が同じ。
        players[0].Name = "甲　" + Given(players[4].Name);
        var existing = new[] { "乙　" + Given(players[1].Name) };
        var before = players.Select(p => p.Name).ToList();

        ProspectGenerator.AvoidGivenNameClashes(players, null, fixedFrom: 4, existing, new Xoshiro256Random(77), vocab);

        Assert.Equal(before[4], players[4].Name);
        Assert.Equal(before[5], players[5].Name);
        var given = players.Select(p => Given(p.Name)).ToList();
        Assert.Equal(given.Count, given.Distinct().Count());
        Assert.DoesNotContain(Given(existing[0]), given);
        Assert.NotEqual(before[0], players[0].Name);
        Assert.NotEqual(before[1], players[1].Name);
        Assert.Equal(before[2], players[2].Name);
        Assert.Equal(before[3], players[3].Name);
    }

    [Fact]
    public void AvoidGivenNameClashes_NoDuplicatesAmongAutoKids_ManySeeds()
    {
        var vocab = new PlayerNameVocab();
        for (var seed = 1; seed <= 200; seed++)
        {
            var players = ProspectGenerator.Intake(2, Roster, new Xoshiro256Random((ulong)seed), fixedCount: 8).ToList();
            // 2人目（自動）をスカウトの子と同じ名前にして引き直させ、残る1人目と被らないことを見る
            players[1].Name = "甲　" + Given(players[6].Name);
            var existing = new[] { "乙　" + Given(players[2].Name) };

            ProspectGenerator.AvoidGivenNameClashes(players, null, fixedFrom: 6, existing, new Xoshiro256Random((ulong)seed + 1000), vocab);

            var given = players.Select(p => Given(p.Name)).ToList();
            Assert.Equal(given.Count, given.Distinct().Count());
            Assert.DoesNotContain(Given(existing[0]), given);
        }
    }

    private static ScoutingState Build(int seed, int level, ScoutField field) => ScoutModel.BuildCandidates(
        yearIndex: 2, field: field, level: level, slots: ScoutModel.SlotsForLevel(level, Contracts),
        homePrefectureId: 13, homeTier: Tier.C, talentCenter: Roster.TalentCenterDefault,
        contractQualityAdd: level switch { 2 => 3, 3 => 6, _ => 0 }, roster: Roster, c: C,
        strengthCoeff: Strength, rng: new Xoshiro256Random((ulong)seed));

    private static ScoutCandidate Candidate(RecruitDistance d, Tier rival, CareerPathPreference pref)
        => new() { Distance = d, RivalTier = rival, Preference = pref };

    private static string Key(ScoutCandidate p)
        => p.Player.Name + ":" + p.PrefectureId + ":" + p.Distance + ":" + p.RivalTier + ":" + p.Preference;

    private static DevelopingPlayer WeakPlayer()
    {
        var p = new DevelopingPlayer { Name = "弱" };
        foreach (var k in AbilityKinds.All) p.SetLevel(k, 20);
        return p;
    }

    private static DevelopingPlayer StrongPlayer()
    {
        var p = new DevelopingPlayer { Name = "強" };
        foreach (var k in AbilityKinds.All) p.SetLevel(k, 90);
        return p;
    }
}
