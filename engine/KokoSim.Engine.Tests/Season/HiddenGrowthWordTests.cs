using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>見えない能力（選球眼・弾道・球威）の伸びの言葉（issue #2068）。印・閾値・間隔・枠・語彙の網羅。</summary>
public sealed class HiddenGrowthWordTests
{
    private static readonly InsightCoefficients C = new();

    private static DevelopingPlayer Player(int id)
        => new() { Id = id, Name = "選手" + id, Grade = 2 };

    private static int Raise(DevelopingPlayer p, AbilityKind k, int by)
    {
        p.SetLevel(k, p.Level(k) + by);
        return p.Level(k);
    }

    private static IReadOnlyList<HiddenGrowthWordNotice> Week(IReadOnlyList<DevelopingPlayer> roster, int week, double eye = 50)
        => HiddenGrowthWordModel.Week(roster, eye, week, C);

    [Fact]
    public void FirstWeek_OnlyPlacesTheMark_AndSaysNothing()
    {
        var p = Player(1);
        Assert.Empty(Week(new[] { p }, 10));
        Assert.Equal(HiddenGrowthWordModel.Abilities.Length, p.HiddenWordMarks.Count);
        Assert.Equal(p.Level(AbilityKind.Discipline), p.HiddenWordMarks[AbilityKind.Discipline].Level);
    }

    [Theory]
    [InlineData(4, null)]
    [InlineData(5, HiddenGrowthSize.Small)]
    [InlineData(9, HiddenGrowthSize.Small)]
    [InlineData(10, HiddenGrowthSize.Big)]
    public void Discipline_SaysSmallAtFive_AndBigAtTen(int gain, HiddenGrowthSize? expected)
    {
        var p = Player(1);
        Week(new[] { p }, 10);
        Raise(p, AbilityKind.Discipline, gain);
        var notices = Week(new[] { p }, 11);
        if (expected is null) { Assert.Empty(notices); return; }
        var n = Assert.Single(notices);
        Assert.Equal(HiddenGrowthKind.Discipline, n.Kind);
        Assert.Equal(expected, n.Size);
        Assert.Equal(expected == HiddenGrowthSize.Big, n.Novel);
    }

    [Fact]
    public void Launch_SaysBothDirections()
    {
        var up = Player(1);
        var down = Player(2);
        Week(new[] { up, down }, 10);
        Raise(up, AbilityKind.LaunchTendency, 6);
        Raise(down, AbilityKind.LaunchTendency, -6);
        var notices = Week(new[] { up, down }, 11);
        Assert.Equal(HiddenGrowthKind.LaunchUp, notices.Single(n => n.Player == up).Kind);
        Assert.Equal(HiddenGrowthKind.LaunchDown, notices.Single(n => n.Player == down).Kind);
    }

    [Fact]
    public void NonLaunch_NeverSaysDecline_AndNeverSaysStall()
    {
        var p = Player(1);
        Week(new[] { p }, 10);
        Raise(p, AbilityKind.Discipline, -8);
        Raise(p, AbilityKind.Stuff, -8);
        Assert.Empty(Week(new[] { p }, 11));
    }

    [Fact]
    public void Stuff_IsSpoken()
    {
        var p = Player(1);
        Week(new[] { p }, 10);
        Raise(p, AbilityKind.Stuff, 5);
        Assert.Equal(HiddenGrowthKind.Stuff, Assert.Single(Week(new[] { p }, 11)).Kind);
    }

    // 走塁は試合でだけ伸びる見えない能力（#3669）。盗塁は見える能力に戻したので、伸びても言葉にしない（「盗塁 +1」と出る）。
    [Fact]
    public void Baserunning_IsSpoken_AndStealIsNot()
    {
        var p = Player(1);
        Week(new[] { p }, 10);
        Raise(p, AbilityKind.Steal, 12);
        Assert.Empty(Week(new[] { p }, 11));
        Raise(p, AbilityKind.Baserunning, 5);
        Assert.Equal(HiddenGrowthKind.BaserunningUp, Assert.Single(Week(new[] { p }, 12)).Kind);
    }

    [Fact]
    public void AfterSpeaking_MarkMoves_AndSameAbilityWaitsFourWeeks()
    {
        var p = Player(1);
        Week(new[] { p }, 10);
        Raise(p, AbilityKind.Discipline, 5);
        Assert.Single(Week(new[] { p }, 11));
        Raise(p, AbilityKind.Discipline, 5);
        Assert.Empty(Week(new[] { p }, 12));
        Assert.Empty(Week(new[] { p }, 14));
        Assert.Single(Week(new[] { p }, 15));
    }

    [Fact]
    public void HigherTalentEye_NoticesSooner_NominatedSooner_BigAlwaysAboveSmall()
    {
        var (s50, b50) = HiddenGrowthWordModel.Thresholds(50, false, C);
        var (s90, b90) = HiddenGrowthWordModel.Thresholds(90, false, C);
        var (s20, b20) = HiddenGrowthWordModel.Thresholds(20, false, C);
        Assert.Equal((5, 10), (s50, b50));
        Assert.Equal((3, 7), (s90, b90));
        Assert.Equal((7, 12), (s20, b20));
        var (sn, bn) = HiddenGrowthWordModel.Thresholds(90, true, C);
        Assert.True(sn < s90 && bn < b90);
        foreach (var eye in new[] { 1.0, 50, 99 })
            foreach (var nom in new[] { false, true })
            {
                var (s, b) = HiddenGrowthWordModel.Thresholds(eye, nom, C);
                Assert.True(s >= C.HiddenWordSmallMin && b > s);
            }
    }

    [Fact]
    public void TheWordIsTheSame_RegardlessOfTalentEye()
    {
        foreach (var eye in new[] { 10.0, 50, 95 })
        {
            var p = Player(1);
            HiddenGrowthWordModel.Week(new[] { p }, eye, 10, C);
            Raise(p, AbilityKind.LaunchTendency, 12);
            var n = Assert.Single(HiddenGrowthWordModel.Week(new[] { p }, eye, 11, C));
            Assert.Equal(HiddenGrowthKind.LaunchUp, n.Kind);
        }
    }

    [Fact]
    public void WeeklyCaps_TwoFeedLines_OneNovel_OverflowCarriesToNextWeek()
    {
        var roster = Enumerable.Range(1, 4).Select(Player).ToList();
        Week(roster, 10);
        foreach (var p in roster) Raise(p, AbilityKind.Discipline, 12);
        var first = Week(roster, 11);
        Assert.Equal(2, first.Count);
        Assert.Equal(1, first.Count(n => n.Novel));
        var second = Week(roster, 12);
        Assert.Equal(2, second.Count);
        Assert.Equal(1, second.Count(n => n.Novel));
        Assert.Empty(first.Select(n => n.Player).Intersect(second.Select(n => n.Player)));
        Assert.Empty(Week(roster, 13));
    }

    [Fact]
    public void IsDeterministic_AndDoesNotDependOnRosterOrder()
    {
        List<(int, HiddenGrowthKind, HiddenGrowthSize)> Run(bool reverse)
        {
            var roster = Enumerable.Range(1, 5).Select(Player).ToList();
            Week(roster, 10);
            foreach (var p in roster) Raise(p, AbilityKind.Discipline, 5 + p.Id);
            if (reverse) roster.Reverse();
            return Week(roster, 11).Select(n => (n.Player.Id, n.Kind, n.Size)).ToList();
        }
        Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void OnEvent_SaysSmallOrBig_AndMovesTheMark()
    {
        var p = Player(1);
        Week(new[] { p }, 10);
        var d = Raise(p, AbilityKind.Discipline, 4);
        var l = Raise(p, AbilityKind.LaunchTendency, 10);
        var words = HiddenGrowthWordModel.OnEvent(p,
            new[] { new AbilityGain(AbilityKind.Discipline, 4), new AbilityGain(AbilityKind.LaunchTendency, 10), new AbilityGain(AbilityKind.Contact, 4) },
            11, C);
        Assert.Equal(new[] { (HiddenGrowthKind.Discipline, HiddenGrowthSize.Small), (HiddenGrowthKind.LaunchUp, HiddenGrowthSize.Big) }, words);
        Assert.Equal(new HiddenWordMark(d, 11), p.HiddenWordMarks[AbilityKind.Discipline]);
        Assert.Equal(new HiddenWordMark(l, 11), p.HiddenWordMarks[AbilityKind.LaunchTendency]);
        Assert.Empty(Week(new[] { p }, 12));   // 同じ出来事をもう一度言わない
    }

    [Fact]
    public void Marks_SurviveCloneAndSave()
    {
        var p = Player(1);
        Week(new[] { p }, 10);
        Raise(p, AbilityKind.Discipline, 5);
        Week(new[] { p }, 11);
        Assert.Equal(p.HiddenWordMarks, p.Clone().HiddenWordMarks);

        var restored = DevelopingPlayerSaves.FromJson(DevelopingPlayerSaves.ToJson(p));
        Assert.Equal(p.HiddenWordMarks.OrderBy(kv => (int)kv.Key), restored.HiddenWordMarks.OrderBy(kv => (int)kv.Key));
    }

    [Fact]
    public void OldSaveWithoutMarks_ReadsAsNoMarks()
    {
        var json = DevelopingPlayerSaves.ToJson(Player(1));
        Assert.False(json.Has("hiddenWordMarks"));
        Assert.Empty(DevelopingPlayerSaves.FromJson(json).HiddenWordMarks);
    }

    [Fact]
    public void Words_CoverEveryKindAndLine_AndHiddenGrowingAbilities()
    {
        var path = TestData.Find("hidden-growth-words.yaml");
        var words = HiddenGrowthWordsParser.Parse(File.ReadAllText(path));
        foreach (var kind in HiddenGrowthWordModel.Kinds)
            foreach (var line in System.Enum.GetValues(typeof(HiddenWordLine)).Cast<HiddenWordLine>())
            {
                var s = words.Line(kind, line);
                Assert.True(s.Length > 0, $"{HiddenGrowthWords.KeyOf(kind, line)} が data/hidden-growth-words.yaml に無い");
                Assert.DoesNotMatch(@"\d", s);   // 数字は出さない
                if (line is HiddenWordLine.FeedSmall or HiddenWordLine.ResultBig) Assert.Contains("{player}", s);
            }
        // 言葉を持つ能力＝台帳の Hidden のうち練習・覚醒で伸びるもの。新しい見えない能力を足したら語彙も足す。
        var growing = AbilityKinds.All.Where(AbilityKinds.IsHidden).ToHashSet();
        Assert.True(growing.SetEquals(HiddenGrowthWordModel.Abilities), "見えない能力に言葉の対象が足りない／余っている");
    }

    [Fact]
    public void Events_ExistForEveryKind()
    {
        var text = File.ReadAllText(TestData.Find("events.yaml"));
        foreach (var kind in HiddenGrowthWordModel.Kinds)
            Assert.Contains("id: hidden_growth_" + HiddenGrowthWordModel.KeyOf(kind).Replace('.', '_'), text);
    }

}
