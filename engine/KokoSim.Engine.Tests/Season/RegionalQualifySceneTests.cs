using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Season;
using KokoSim.Engine.Season.Events;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>秋の県大会 → 地区大会、地区優勝 → 神宮大会へ進むときの会話（issue #1846）。</summary>
public sealed class RegionalQualifySceneTests
{
    [Theory]
    [InlineData(false, 0, 2, false, null, RegionalQualifyKind.Direct)]          // 出場枠内
    [InlineData(false, 1, 2, false, null, RegionalQualifyKind.Direct)]          // 枠の最下位
    [InlineData(false, 2, 2, false, null, RegionalQualifyKind.None)]            // 枠外
    [InlineData(false, -1, 2, false, null, RegionalQualifyKind.None)]           // 順位に居ない
    [InlineData(true, 0, 1, false, null, RegionalQualifyKind.None)]             // 東京・北海道（県大会が地区大会を兼ねる）
    [InlineData(false, 2, 2, true, null, RegionalQualifyKind.PlayoffPending)]   // 近畿の決定戦に回る
    [InlineData(false, 2, 2, true, true, RegionalQualifyKind.PlayoffWon)]       // 決定戦に勝って地区大会へ
    [InlineData(false, 2, 2, true, false, RegionalQualifyKind.None)]            // 決定戦に負けた
    public void KindOf_FollowsPlacementAndRegionFormat(
        bool single, int rank, int berths, bool candidate, bool? won, RegionalQualifyKind expected)
        => Assert.Equal(expected, RegionalQualifyScene.KindOf(single, rank, berths, candidate, won));

    [Fact]
    public void EventIdOf_MapsEachKind_AndNoneHasNoScene()
    {
        Assert.Equal(RegionalQualifyScene.RegionalEventId, RegionalQualifyScene.EventIdOf(RegionalQualifyKind.Direct));
        Assert.Equal(RegionalQualifyScene.RegionalEventId, RegionalQualifyScene.EventIdOf(RegionalQualifyKind.PlayoffWon));
        Assert.Equal(RegionalQualifyScene.PlayoffEventId, RegionalQualifyScene.EventIdOf(RegionalQualifyKind.PlayoffPending));
        Assert.Null(RegionalQualifyScene.EventIdOf(RegionalQualifyKind.None));
    }

    [Fact]
    public void ResultLines_NameRankAndRegion()
    {
        Assert.Equal("県1位で秋季関東大会へ出場！",
            RegionalQualifyScene.RegionalResultLine(RegionalQualifyKind.Direct, "関東", 0));
        Assert.Equal("県3位で秋季近畿大会の出場校決定戦へ！",
            RegionalQualifyScene.RegionalResultLine(RegionalQualifyKind.PlayoffPending, "近畿", 2));
        Assert.Equal("出場校決定戦に勝ち、秋季近畿大会へ出場！",
            RegionalQualifyScene.RegionalResultLine(RegionalQualifyKind.PlayoffWon, "近畿", 2));
        Assert.Equal("", RegionalQualifyScene.RegionalResultLine(RegionalQualifyKind.None, "関東", 0));
        Assert.Equal("秋季九州大会を制し、明治神宮大会へ出場！",
            RegionalQualifyScene.JinguResultLine("九州", "明治神宮大会"));
    }

    [Theory]
    [InlineData(RegionalQualifyScene.RegionalEventId)]
    [InlineData(RegionalQualifyScene.PlayoffEventId)]
    [InlineData(RegionalQualifyScene.JinguEventId)]
    public void Events_ExistWithSeveralVariants_AndUseOnlyKnownKeys(string id)
    {
        var e = EventTableTests.RepositoryEvents().Single(x => x.Id == id);
        Assert.True(e.Variants.Count >= 2, $"{id}: 会話は2通り以上要る");
        var values = new Dictionary<string, string> { ["region"] = "関東" };
        foreach (var v in e.Variants)
        {
            Assert.Contains(v.Lines, l => l.Who == EventRoles.TeamManager);
            Assert.DoesNotContain(v.Lines, l => l.Who == EventRoles.Manager);
            foreach (var l in v.Lines)
                Assert.DoesNotContain("{", EventTextFormat.Apply(l.Say, values));
        }
        Assert.DoesNotContain("{", EventTextFormat.Apply(e.Text, values));
    }

    [Fact]
    public void RegionalEvents_ExplainWhyAndWhatItLeadsTo()
    {
        var said = string.Join("\n", EventTableTests.RepositoryEvents()
            .Single(x => x.Id == RegionalQualifyScene.RegionalEventId)
            .Variants.SelectMany(v => v.Lines).Select(l => l.Say));
        Assert.Contains("県大会", said);
        Assert.Contains("{senbatsu}", said);
        var playoff = string.Join("\n", EventTableTests.RepositoryEvents()
            .Single(x => x.Id == RegionalQualifyScene.PlayoffEventId)
            .Variants.SelectMany(v => v.Lines).Select(l => l.Say));
        Assert.Contains("決定戦", playoff);
    }
}
