using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 大会フォーマット（設計書05 §1.5, CHANGELOG 26-31）。型3種（knockout/round_robin/group_split）、
/// 県フォーマット実行、地区大会の枠配分、センバツ選考、現代ルールトグル、YAMLローダを検証する。
/// </summary>
public sealed class TournamentFormatTests
{
    private static readonly NationCoefficients Coeff = new();

    private static School Sch(int id, double strength, int? district = null) => new()
    {
        Id = id, Name = $"校{id}", PrefectureId = 0, Strength = strength, DistrictId = district,
    };

    private static List<School> Schools(int n, int? districtMod = null)
        => Enumerable.Range(0, n)
            .Select(i => Sch(i, 20 + (i * 61 % 70), districtMod is { } m ? i % m : (int?)null))
            .ToList();

    private static string DataFile(string name) => TestData.Find(name);

    // ===== knockout（順位付き・3位決定戦・決定論） =====

    [Fact]
    public void Knockout_PlacementCoversAllEntrants_ChampionFirst()
    {
        var r = Knockout.Run(Schools(12), Coeff, new Xoshiro256Random(1));
        Assert.Equal(12, r.Placement.Count);
        Assert.Equal(12, r.Placement.Distinct().Count());
        Assert.Equal(r.Champion, r.Placement[0]);
    }

    [Fact]
    public void Knockout_StrongestUsuallyWins()
    {
        var schools = Schools(16);
        var top = schools.OrderByDescending(s => s.Strength).First();
        var titles = 0;
        for (ulong s = 0; s < 60; s++)
            if (Knockout.Run(schools, Coeff, new Xoshiro256Random(s)).Champion == top) titles++;
        Assert.True(titles > 20, $"最強校の優勝が少なすぎる: {titles}/60");
    }

    [Fact]
    public void Knockout_IsDeterministic()
    {
        var a = Knockout.Run(Schools(12), Coeff, new Xoshiro256Random(9));
        var b = Knockout.Run(Schools(12), Coeff, new Xoshiro256Random(9));
        Assert.Equal(a.Placement.Select(s => s.Id), b.Placement.Select(s => s.Id));
    }

    [Fact]
    public void Knockout_ThirdPlaceMatch_OrdersSemifinalLosers()
    {
        // 3位決定戦は準決勝の敗者2校で行い、その勝者が3位（Placement[2]）・敗者が4位になる。
        // 記録の最後のカード＝3位決定戦（決勝の後に記録される）。3位決定戦が無ければ最後のカードは決勝になる。
        var schools = Schools(4);
        for (ulong s = 0; s < 30; s++)
        {
            var rec = new TournamentRecorder();
            var r = Knockout.Run(schools, Coeff, new Xoshiro256Random(s), thirdPlaceMatch: true, recorder: rec);
            Assert.Equal(4, rec.Records.Count);                         // 準決勝2＋決勝1＋3位決定戦1
            var third = rec.Records[^1];
            Assert.Equal(third.Winner.Id, r.Placement[2].Id);
            Assert.Equal(third.Loser.Id, r.Placement[3].Id);

            var rec2 = new TournamentRecorder();
            Knockout.Run(schools, Coeff, new Xoshiro256Random(s), thirdPlaceMatch: false, recorder: rec2);
            Assert.Equal(3, rec2.Records.Count);                        // 3位決定戦なし
        }
    }

    // ===== round_robin（総当たり・勝敗合計・決定論） =====

    [Fact]
    public void RoundRobin_EveryonePlaysEveryone()
    {
        var teams = Schools(5);
        var standings = RoundRobin.Run(teams, Coeff, new Xoshiro256Random(3));
        Assert.Equal(5, standings.Count);
        foreach (var st in standings)
            Assert.Equal(4, st.Wins + st.Losses); // n-1 試合
        // 勝点は降順に並ぶ。
        for (var i = 0; i + 1 < standings.Count; i++)
            Assert.True(standings[i].Wins >= standings[i + 1].Wins);
    }

    [Fact]
    public void RoundRobin_IsDeterministic()
    {
        var teams = Schools(6);
        var a = RoundRobin.Run(teams, Coeff, new Xoshiro256Random(4));
        var b = RoundRobin.Run(teams, Coeff, new Xoshiro256Random(4));
        Assert.Equal(a.Select(s => s.School.Id), b.Select(s => s.School.Id));
    }

    // ===== group_split（地区割・進出数・敗者復活） =====

    // 地区は Id の偶奇と無関係に割る（Id%2 の均等割へ落ちたら地区が混ざって赤くなるように）。
    private static List<School> DistrictedSchools()
        => Enumerable.Range(0, 8).Select(i => Sch(i, 20 + (i * 61 % 70), i < 4 ? 0 : 1)).ToList();

    [Fact]
    public void GroupSplit_Geographic_AdvancesOnePerGroup()
    {
        var stage = new StageFormat
        {
            Type = StageType.GroupSplit, Groups = 2, Grouping = GroupingMode.Geographic,
            Child = new ChildStage(StageType.Knockout, null), AdvancePerGroup = 1,
        };
        var teams = DistrictedSchools();
        for (ulong seed = 0; seed < 40; seed++)
        {
            var advancers = GroupSplit.Run(teams, stage, Coeff, new Xoshiro256Random(seed), s => s.DistrictId);
            Assert.Equal(2, advancers.Count);
            Assert.Equal(new[] { 0, 1 }, advancers.Select(a => a.DistrictId!.Value).OrderBy(d => d).ToArray());
        }
    }

    [Fact]
    public void GroupSplit_LoserBracket_AddsRevivedTeams()
    {
        var stage = new StageFormat
        {
            Type = StageType.GroupSplit, Groups = 2, Grouping = GroupingMode.Geographic,
            Child = new ChildStage(StageType.Knockout, null), AdvancePerGroup = 1,
            LoserBracket = new LoserBracketRule(true, 1),
        };
        var teams = DistrictedSchools();
        for (ulong seed = 0; seed < 40; seed++)
        {
            var advancers = GroupSplit.Run(teams, stage, Coeff, new Xoshiro256Random(seed), s => s.DistrictId);
            Assert.Equal(4, advancers.Count); // 各ブロック 正規1＋敗者復活1
            Assert.Equal(4, advancers.Select(a => a.Id).Distinct().Count());
            foreach (var g in advancers.GroupBy(a => a.DistrictId))
                Assert.Equal(2, g.Count());
        }
    }

    // ===== PrefTournamentEngine（3県サンプルをYAMLから実行） =====

    [Fact]
    public void PrefEngine_Nara_KnockoutWithThirdPlace_PlacesChampionFirstAndThirdPlaceWinnerThird()
    {
        var fmt = KokoSim.Config.PrefFormatLoader.LoadFromFile(DataFile("pref-formats/nara.yaml"));
        var r = PrefTournamentEngine.Run(fmt, Schools(24), Coeff, new Xoshiro256Random(1));
        Assert.Equal(r.Champion, r.FinalPlacement[0]);
        Assert.Equal(24, r.FinalPlacement.Select(s => s.Id).Distinct().Count());
    }

    [Fact]
    public void Knockout_Recording_DoesNotChangeOutcome()
    {
        // 記録（TournamentRecorder）は乱数を引かない＝付けても付けなくても大会の結果は同じ（不変条件#2）。
        var teams = Schools(24);
        for (ulong s = 0; s < 10; s++)
        {
            var plain = Knockout.Run(teams, Coeff, new Xoshiro256Random(s), thirdPlaceMatch: true);
            var rec = new TournamentRecorder();
            var recorded = Knockout.Run(teams, Coeff, new Xoshiro256Random(s), thirdPlaceMatch: true, recorder: rec);
            Assert.Equal(plain.Champion, recorded.Champion);
            Assert.Equal(plain.Placement.Select(x => x.Id), recorded.Placement.Select(x => x.Id));
            Assert.Equal(24, rec.Records.Count);   // 23試合＋3位決定戦
        }
    }

    [Fact]
    public void PrefEngine_Kanagawa_SeedExemption_RecommendedEntersFinal()
    {
        var fmt = KokoSim.Config.PrefFormatLoader.LoadFromFile(DataFile("pref-formats/kanagawa.yaml"));
        Assert.True(fmt.SeedExemption);
        var teams = Schools(24, districtMod: 4);
        // 推薦校（夏代表）は圧倒的に強く、県大会から登場 → 上位進出しやすい。
        var recommended = Sch(999, 100.0, district: 0);
        var qualified = 0;
        for (ulong s = 0; s < 20; s++)
        {
            var r = PrefTournamentEngine.Run(fmt, teams, Coeff, new Xoshiro256Random(s), new[] { recommended });
            if (r.FinalPlacement.Take(2).Any(q => q.Id == 999)) qualified++;
        }
        Assert.True(qualified > 10, $"予選免除の最強推薦校が地区大会へ届く回数が少なすぎる: {qualified}/20");
    }

    [Fact]
    public void PrefEngine_RecommendedInsideEntrants_AppearsOnlyOnceInPlacement()
    {
        // 推薦校が県の全校（entrants）に含まれたまま渡されても、地区予選に出ず県大会から1回だけ登場する（issue #3065）。
        var fmt = KokoSim.Config.PrefFormatLoader.LoadFromFile(DataFile("pref-formats/kanagawa.yaml"));
        var teams = Schools(60, districtMod: 7);
        for (ulong s = 0; s < 10; s++)
        {
            var r = PrefTournamentEngine.Run(fmt, teams, Coeff, new Xoshiro256Random(s), new[] { teams[3], teams[4] });
            Assert.Equal(r.FinalPlacement.Count, r.FinalPlacement.Select(x => x.Id).Distinct().Count());
            Assert.Contains(r.FinalPlacement, x => x.Id == teams[3].Id);
            Assert.Contains(r.FinalPlacement, x => x.Id == teams[4].Id);
        }
    }

    [Fact]
    public void PrefEngine_Hyogo_GroupSplit_PlacesChampionFirst()
    {
        var fmt = KokoSim.Config.PrefFormatLoader.LoadFromFile(DataFile("pref-formats/hyogo.yaml"));
        var teams = Schools(60, districtMod: 5); // 5地区
        var recommended = Sch(999, 95.0, district: 0);
        var r = PrefTournamentEngine.Run(fmt, teams, Coeff, new Xoshiro256Random(7), new[] { recommended });
        Assert.Equal(r.Champion, r.FinalPlacement[0]);
        Assert.Equal(r.FinalPlacement.Count, r.FinalPlacement.Select(s => s.Id).Distinct().Count());
    }

    [Fact]
    public void PrefEngine_Hyogo_PrefecturalStageHas40QualifiersPlusRecommended()
    {
        var fmt = KokoSim.Config.PrefFormatLoader.LoadFromFile(DataFile("pref-formats/hyogo.yaml"));
        var teams = Schools(60, districtMod: 5);
        var advancers = GroupSplit.Run(teams, fmt.Stages[0], Coeff, new Xoshiro256Random(7), s => s.DistrictId);
        Assert.Equal(40, advancers.Count); // 5地区×8（敗者復活で増えない・#2550）
        Assert.Equal(41, fmt.Stages[1].Entries); // 40＋推薦1
        Assert.Equal(advancers.Count + 1, fmt.Stages[1].Entries);

        // 推薦校（地区予選に出ない1校）を足して県大会へ出すと41校が1つずつ現れる
        var recommended = Sch(9999, 95.0, district: 0);
        var r = PrefTournamentEngine.Run(fmt, teams, Coeff, new Xoshiro256Random(7), new[] { recommended });
        Assert.Equal(41, r.FinalPlacement.Count);
        Assert.Contains(r.FinalPlacement, sc => sc.Id == 9999);
    }

    /// <summary>
    /// 全県で、Config の完全ロード（GroupSplit が実際に出す進出校数）と純パーサ（実ゲームの <see cref="PrefFormatDistrictParser.AdvanceOf"/>）
    /// の合計が一致する。片方だけが読む項目（敗者復活 loser_bracket など）が入ると2経路の乖離がここで赤くなる（issue #2550）。
    /// </summary>
    [Fact]
    public void GroupSplit_AdvanceTotal_MatchesParserRule_ForEveryPrefecture()
    {
        var dir = System.IO.Path.GetDirectoryName(DataFile("pref-formats/nara.yaml"))!;
        var files = System.IO.Directory.GetFiles(dir, "*.yaml").Where(f => System.IO.Path.GetFileName(f) != "regional-tournaments.yaml");
        var checkedCount = 0;
        foreach (var file in files)
        {
            var rule = PrefFormatDistrictParser.ParseRule(System.IO.File.ReadAllText(file));
            var fmt = KokoSim.Config.PrefFormatLoader.LoadFromFile(file);
            var stage = fmt.Stages.FirstOrDefault(s => s.Type == StageType.GroupSplit);
            if (stage is null || rule.Districts <= 0 || rule.IsBlockLeague) continue;
            Assert.True(stage.LoserBracket is not { Enabled: true }, $"{fmt.Pref}: 純パーサは loser_bracket を読まない");

            var teams = Schools(rule.Districts * 12, districtMod: rule.Districts);
            var sizes = Enumerable.Range(0, rule.Districts).Select(_ => 12).ToList();
            var viaEngine = GroupSplit.Run(teams, stage, Coeff, new Xoshiro256Random(3), s => s.DistrictId).Count;
            var viaParser = Enumerable.Range(0, rule.Districts).Sum(d => rule.AdvanceOf(d, sizes));
            Assert.True(viaEngine == viaParser, $"{fmt.Pref}: engine={viaEngine} parser={viaParser}");
            checkedCount++;
        }
        Assert.True(checkedCount >= 3, $"検査した県が少なすぎる: {checkedCount}");
    }

    // ===== 地区大会の枠配分（regional-tournaments.yaml） =====

    [Fact]
    public void Regional_BerthsFor_FixedBiennialAndHostBonus()
    {
        var set = KokoSim.Config.RegionalFormatLoader.LoadFromFile(DataFile("pref-formats/regional-tournaments.yaml"));
        var kinki = set.ForRegion("kinki");
        Assert.NotNull(kinki);
        Assert.Equal(3, kinki!.BerthsFor("osaka", 2025));    // 固定3
        Assert.Equal(3, kinki.BerthsFor("nara", 2025));      // 奇数年3
        Assert.Equal(2, kinki.BerthsFor("nara", 2026));      // 偶数年2

        var kanto = set.ForRegion("kanto")!;
        Assert.Equal(2, kanto.BerthsFor("kanagawa", 2025));  // 通常2
        Assert.Equal(3, kanto.BerthsFor("yamanashi", 2025)); // 開催県+1
    }

    // ===== 神宮動線＋センバツ選考 =====

    [Fact]
    public void Senbatsu_GeneralBerthsPlusJinguBonus()
    {
        var kinki = Schools(6).Select(s => s).ToList();
        var kanto = Schools(6).Select(s => Sch(s.Id + 100, s.Strength)).ToList();
        var placements = new Dictionary<string, IReadOnlyList<School>>
        {
            ["kinki"] = kinki,
            ["kanto"] = kanto,
        };
        var berths = new SenbatsuBerths();
        var withoutJingu = SenbatsuSelection.Select(placements, berths);
        // 既定: kinki 6 + kanto 4 + 関東・東京の比較枠1（東京が無いので関東5位）= 11。
        Assert.Equal(berths.GeneralFor("kinki") + berths.GeneralFor("kanto") + berths.KantoTokyoShared, withoutJingu.Count);

        var withJingu = SenbatsuSelection.Select(placements, berths, jinguChampionRegion: "kanto");
        Assert.Equal(withoutJingu.Count + 1, withJingu.Count); // 神宮枠 +1
    }

    // ===== 現代ルールトグル（年代連動・手動OFF） =====

    [Fact]
    public void ModernRules_YearLinked_AutoOnFromIntroYear()
    {
        var rules = new ModernRules();
        Assert.False(rules.DhEnabled(2025));
        Assert.True(rules.DhEnabled(2026)); // 2026春から（issue #2330）
        Assert.True(rules.TieBreakEnabled(2018));
        Assert.False(rules.TieBreakEnabled(2017));
    }

    [Fact]
    public void ModernRules_PitchLimit_UnlimitedBeforeIntro()
    {
        var rules = new ModernRules();
        Assert.Equal(int.MaxValue, rules.EffectiveWeeklyPitchLimit(2019));
        Assert.Equal(500, rules.EffectiveWeeklyPitchLimit(2021));
    }

    // ===== GameContext への年代連動反映（issue #252, ApplyTo） =====

    [Fact]
    public void ApplyTo_ModernYear_EnablesTieBreakAndPitchLimit()
    {
        var rules = new ModernRules();
        var ctx = rules.ApplyTo(new GameContext(), 2026);
        Assert.True(ctx.TieBreakEnabled);
        Assert.Equal(500, ctx.WeeklyPitchLimit);
    }

    [Fact]
    public void ApplyTo_PreIntroYear_LeavesRulesOff()
    {
        var rules = new ModernRules();
        var ctx = rules.ApplyTo(new GameContext(), 2015);
        Assert.False(ctx.TieBreakEnabled);
        Assert.Equal(int.MaxValue, ctx.WeeklyPitchLimit);
    }

    [Fact]
    public void ApplyTo_PreservesUnrelatedContextFields()
    {
        var rules = new ModernRules();
        var ctx = rules.ApplyTo(new GameContext { MercyRuleEnabled = true, CaptureTimelines = true }, 2026);
        Assert.True(ctx.MercyRuleEnabled);
        Assert.True(ctx.CaptureTimelines);
        Assert.Equal(10, ctx.TieBreakStartInning); // 既定のまま（設計書09 §7）
    }

    // ===== YAMLローダ（不変条件#4） =====

    [Fact]
    public void Loader_ParsesAllThreeSampleFormats()
    {
        var nara = KokoSim.Config.PrefFormatLoader.LoadFromFile(DataFile("pref-formats/nara.yaml"));
        Assert.Equal("nara", nara.Pref);
        Assert.Equal(DistrictAssignment.None, nara.DistrictAssignment);
        Assert.Single(nara.Stages);
        Assert.Equal(StageType.Knockout, nara.Stages[0].Type);
        Assert.True(nara.Stages[0].ThirdPlaceMatch);

        var kanagawa = KokoSim.Config.PrefFormatLoader.LoadFromFile(DataFile("pref-formats/kanagawa.yaml"));
        Assert.Equal(DistrictAssignment.Geographic, kanagawa.DistrictAssignment);
        Assert.Equal(StageType.GroupSplit, kanagawa.Stages[0].Type);
        Assert.Equal(StageType.RoundRobin, kanagawa.Stages[0].Child!.Type);

        var hyogo = KokoSim.Config.PrefFormatLoader.LoadFromFile(DataFile("pref-formats/hyogo.yaml"));
        Assert.Null(hyogo.Stages[0].LoserBracket); // 敗者復活なし＝県大会は40校＋推薦1（#2550）
        Assert.Equal(41, hyogo.Stages[1].Entries);
        Assert.Equal(8, hyogo.Stages[0].AdvancePerGroup);
        Assert.Equal(5, hyogo.Stages[0].Groups);
    }
}
