using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// リーグ戦の大会パンフレット（issue #783）。ブロックの対戦→星取表の行列化と、
/// 地区予選の展望に勝ち抜き戦の語（優勝・トーナメント・シード・短期決戦）が出ないこと。
/// </summary>
public sealed class LeagueCrossTableTests
{
    // 順位表の並び＝北都(1位)・桜丘(自校・2位)・湘南(3位)・海浜(4位)
    private static LeagueBlockView Block() => new(
        Block: 0,
        Standings: new List<LeagueStandingView>
        {
            new(1, 20, "北都", false, 2, 1, 5, 3, true),
            new(2, 10, "桜丘", true, 2, 1, 0, 3, true),
            new(3, 30, "湘南", false, 1, 2, -5, 3, false),
            new(4, 40, "海浜", false, 0, 0, 0, 0, false),
        },
        Games: new List<LeagueGameView>
        {
            new(0, 0, 0, 10, "桜丘", 20, "北都", true, 5, 3, false, true),    // 桜丘 5-3 北都
            new(0, 0, 0, 30, "湘南", 40, "海浜", false, 0, 0, false, false),  // 未消化
            new(1, 0, 1, 30, "湘南", 20, "北都", true, 0, 7, true, false),    // 北都 7-0 湘南（コールド）
            new(2, 0, 2, 10, "桜丘", 30, "湘南", true, 2, 4, false, true),    // 湘南 4-2 桜丘
        },
        IsManagerBlock: true);

    [Fact]
    public void RowsAndColumns_FollowStandingsOrder_WithDiagonalSelf()
    {
        var t = LeagueCrossTable.Build(Block());
        Assert.Equal(new[] { "北都", "桜丘", "湘南", "海浜" }, t.Rows.Select(r => r.SchoolName));
        for (var i = 0; i < t.Rows.Count; i++)
        {
            Assert.Equal(t.Rows.Count, t.Rows[i].Cells.Count);
            Assert.Equal(CrossCellKind.Self, t.Rows[i].Cells[i].Kind);
        }
        Assert.True(t.Started);
        Assert.True(t.IsManagerBlock);
    }

    [Fact]
    public void Result_IsSeenFromEachRow_WinnerGetsCircle_LoserGetsDot()
    {
        var t = LeagueCrossTable.Build(Block());
        var sakura = t.Rows[1];
        var hokuto = t.Rows[0];
        // 桜丘 5-3 北都: 桜丘の行の北都の列に ○5-3、北都の行の桜丘の列に ●3-5
        Assert.Equal(new CrossCell(CrossCellKind.Win, 5, 3), sakura.Cells[0]);
        Assert.Equal(new CrossCell(CrossCellKind.Loss, 3, 5), hokuto.Cells[1]);
        // 湘南 4-2 桜丘（A側が負け）
        Assert.Equal(new CrossCell(CrossCellKind.Loss, 2, 4), sakura.Cells[2]);
        Assert.Equal(new CrossCell(CrossCellKind.Win, 4, 2), t.Rows[2].Cells[1]);
    }

    [Fact]
    public void Mercy_IsMarkedOnBothSides_AndUnplayedStaysEmpty()
    {
        var t = LeagueCrossTable.Build(Block());
        Assert.Equal(new CrossCell(CrossCellKind.Win, 7, 0, Mercy: true), t.Rows[0].Cells[2]);
        Assert.Equal(new CrossCell(CrossCellKind.Loss, 0, 7, Mercy: true), t.Rows[2].Cells[0]);
        Assert.Equal(CrossCellKind.Unplayed, t.Rows[2].Cells[3].Kind);
        Assert.Equal(CrossCellKind.Unplayed, t.Rows[3].Cells[2].Kind);
        Assert.Equal(CrossCellKind.Unplayed, t.Rows[3].Cells[1].Kind);   // 試合が組まれていない対戦も空欄
    }

    [Fact]
    public void RightColumns_CopyTheStandings()
    {
        var r = LeagueCrossTable.Build(Block()).Rows[1];
        Assert.Equal((2, 1, 0, 2, true, true), (r.Wins, r.Losses, r.RunMargin, r.Rank, r.InQualifyingPlace, r.IsManager));
    }

    [Fact]
    public void NotStarted_WhenNoGameIsPlayed()
    {
        var b = Block() with { Games = Block().Games.Select(g => g with { Played = false }).ToList() };
        Assert.False(LeagueCrossTable.Build(b).Started);
    }

    // ---- 地区予選（リーグ戦）の展望の文言 ----

    private static List<School> Field()
    {
        var styles = new[] { SchoolStyle.PowerHitting, SchoolStyle.DefensiveMinded, SchoolStyle.AceDependent,
            SchoolStyle.SmallBall, SchoolStyle.Standard, SchoolStyle.TotalBaseball };
        var list = new List<School>();
        for (var i = 0; i < 24; i++)
            list.Add(new School { Id = i + 1, Name = $"第{i + 1}高校", PrefectureId = 0, Strength = 90 - i * 2.5, Style = styles[i % styles.Length] });
        return list;
    }

    [Theory]
    [InlineData(PreviewStage.DistrictLeague)]
    [InlineData(PreviewStage.SpringDistrictLeague)]
    public void DistrictLeaguePreview_NeverUsesKnockoutWords(PreviewStage stage)
    {
        var field = Field();
        var p = TournamentPreviewBuilder.Build("秋季横浜地区予選", field, berths: 2, nextStageName: "県大会",
            stage: stage);
        var texts = new List<string> { p.Title, p.Meta, p.Lead };
        texts.AddRange(p.Contenders.Select(c => c.Blurb));
        texts.AddRange(p.Contenders.Select(c => TournamentPreviewBuilder.MarkLabel(c.Mark, stage)));
        texts.AddRange(p.Contenders.Select(c => TournamentPreviewBuilder.SeedLabel(c.Seed, field.Count, stage)));
        texts.Add(TournamentPreviewBuilder.ContendersHeading(stage));
        // 出場校すべての校別寸評（パンフレットの登録メンバー表に載る）
        foreach (var s in field)
        {
            var r = TournamentPreviewBuilder.BuildRosterFor(s, field, berths: 2, stage: stage);
            texts.Add(r.TeamBlurb);
            texts.Add(r.SeedLabel);
        }
        foreach (var t in texts)
            foreach (var w in new[] { "優勝", "トーナメント", "シード", "短期決戦", "頂点" })
                Assert.False(t.Contains(w), $"「{w}」が出ている: {t}");
        Assert.Contains("各ブロックの上位2校", p.Lead);
        Assert.Contains("県大会", p.Meta);
        Assert.Equal("有力校", TournamentPreviewBuilder.ContendersHeading(stage));
        Assert.Equal("戦力評価3位", TournamentPreviewBuilder.SeedLabel(3, field.Count, stage));
    }

    /// <summary>春のリーグ戦のリードに、秋の「新チーム最初の公式戦」を出さない（issue #2600）。秋は従来どおり。</summary>
    [Fact]
    public void SpringLeagueLead_DoesNotTalkAboutTheNewTeam()
    {
        string Lead(PreviewStage stage) => TournamentPreviewBuilder.Build("横浜地区予選", Field(), berths: 2,
            nextStageName: "県大会", stage: stage).Lead;
        Assert.DoesNotContain("新チーム", Lead(PreviewStage.SpringDistrictLeague));
        Assert.StartsWith("新チーム最初の公式戦。", Lead(PreviewStage.DistrictLeague));
    }

    [Fact]
    public void OtherStages_KeepTheirWording()
    {
        // 既存の舞台は従来どおり（勝ち抜き戦の語のまま）
        Assert.Equal("優勝候補", TournamentPreviewBuilder.MarkLabel(ContenderMark.Favorite, PreviewStage.Autumn));
        Assert.Equal("第3シード", TournamentPreviewBuilder.SeedLabel(3, 64, PreviewStage.Autumn));
        Assert.Equal("優勝争いの構図", TournamentPreviewBuilder.ContendersHeading(PreviewStage.SummerPrefecture));
    }

    /// <summary>「第Nシード」は抽選のシード数までだけ。伏兵も同じ規則（issue #2549）。</summary>
    [Theory]
    [InlineData(200, 16)]
    [InlineData(64, 8)]
    [InlineData(16, 2)]
    public void SeedLabel_OnlyTheDrawnSeedsAreLabelled(int entrants, int seeds)
    {
        Assert.Equal(seeds, TournamentDraw.SeedCountFor(entrants));
        foreach (var stage in new[] { PreviewStage.Autumn, PreviewStage.SummerPrefecture, PreviewStage.Spring, PreviewStage.SpringDistrict })
        {
            Assert.Equal("第1シード", TournamentPreviewBuilder.SeedLabel(1, entrants, stage));
            Assert.Equal($"第{seeds}シード", TournamentPreviewBuilder.SeedLabel(seeds, entrants, stage));
            Assert.Equal("ノーシード", TournamentPreviewBuilder.SeedLabel(seeds + 1, entrants, stage));
            Assert.Equal("ノーシード", TournamentPreviewBuilder.SeedLabel(entrants, entrants, stage));
        }
    }

    /// <summary>全校が抽選の大会・地区大会は「シード」の欄を出さない（issue #2549）。</summary>
    [Theory]
    [InlineData(PreviewStage.SummerKoshien)]
    [InlineData(PreviewStage.SenbatsuKoshien)]
    [InlineData(PreviewStage.Regional)]
    [InlineData(PreviewStage.SpringRegional)]
    [InlineData(PreviewStage.Jingu)]
    public void SeedLabel_EmptyWhereNoSeedColumn(PreviewStage stage)
        => Assert.Equal("", TournamentPreviewBuilder.SeedLabel(1, 49, stage));

    /// <summary>春を辞退した自校（春の順位なし＝最下位）は夏に「ノーシード」。</summary>
    [Fact]
    public void SeedLabel_SkippedSpringSchoolIsNoSeedInSummer()
    {
        var field = Field();
        var me = field[0];
        // 他校は春の順位あり・自校だけ春の順位なし
        var ranks = field.Where(s => s.Id != me.Id).Select((s, i) => (s.Id, i + 1)).ToDictionary(t => t.Id, t => t.Item2);
        var r = TournamentPreviewBuilder.BuildRosterFor(me, field, berths: 2, stage: PreviewStage.SummerPrefecture, springRanks: ranks);
        Assert.Equal("ノーシード", r.SeedLabel);

        // 対照: 同じ field で自校が春に優勝（順位0）していれば、春の順位が効いて「第1シード」になる
        var won = field.Where(s => s.Id != me.Id).Select((s, i) => (s.Id, i + 1)).ToDictionary(t => t.Id, t => t.Item2);
        won[me.Id] = 0;
        var r2 = TournamentPreviewBuilder.BuildRosterFor(me, field, berths: 2, stage: PreviewStage.SummerPrefecture, springRanks: won);
        Assert.Equal("第1シード", r2.SeedLabel);
    }

    // ---- 地区大会のシード欄（1位校のシードがある地区だけ・issue #2549） ----

    private static RegionalDrawPlan PlanOf(List<School> field, int prefCount, RegionalDrawRule rule, string? host)
    {
        // 校 i は県 (i % prefCount)・その県の中で (i / prefCount)+1 位
        var seeds = field.Select((s, i) => (s, i)).ToDictionary(t => t.s.Id, t => new RegionalSeed($"p{t.i % prefCount}", t.i / prefCount + 1));
        return new RegionalDrawPlan(rule, seeds, host);
    }

    [Fact]
    public void RegionalSeedLabels_ChampionsSeeded_OnlyTheFirstPlacedSchoolsGetASeed()
    {
        var field = Field();   // 24校＝不戦勝8枠・1位校3校（強さ順 1,2,3 番目＝Id 1,2,3）
        var labels = TournamentPreviewBuilder.RegionalSeedLabels(
            PlanOf(field, 3, new RegionalDrawRule { ChampionsSeeded = true }, null), field);
        Assert.Equal(new[] { 1, 2, 3 }, labels.Keys.OrderBy(k => k));
        Assert.Equal("第1シード", labels[1]);
        Assert.Equal("第3シード", labels[3]);
    }

    [Fact]
    public void RegionalSeedLabels_HostChampionSeeded_OnlyTheHostChampion()
    {
        var field = Field();
        var labels = TournamentPreviewBuilder.RegionalSeedLabels(
            PlanOf(field, 3, new RegionalDrawRule { HostChampionSeeded = true }, "p1"), field);
        Assert.Single(labels);
        Assert.Equal("第1シード", labels[2]);   // p1 の1位校＝Id 2
    }

    [Fact]
    public void RegionalSeedLabels_Empty_WhenNoSeedRuleOrNoByeOrNotDecidedByRule()
    {
        var field = Field();
        // 決まりが無い地区
        Assert.Empty(TournamentPreviewBuilder.RegionalSeedLabels(PlanOf(field, 3, RegionalDrawRule.Default, null), field));
        // 不戦勝の枠が無い（16校）
        var sixteen = field.Take(16).ToList();
        Assert.Empty(TournamentPreviewBuilder.RegionalSeedLabels(
            PlanOf(sixteen, 4, new RegionalDrawRule { ChampionsSeeded = true }, null), sixteen));
        // 1位校（12校）が不戦勝の枠（8）より多い＝誰が不戦勝になるかは抽選まで決まらない
        Assert.Empty(TournamentPreviewBuilder.RegionalSeedLabels(
            PlanOf(field, 12, new RegionalDrawRule { ChampionsSeeded = true }, null), field));
    }
}
