using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Season.Events;
using Xunit;
using Topic = KokoSim.Engine.Season.TraitTalkTopic;

namespace KokoSim.Engine.Tests.Season;

/// <summary>成績から見える特徴の会話（issue #3672）の、話題と選手の選び方。</summary>
public sealed class TraitTalkTests
{
    private static readonly TraitTalkCoefficients C = new();

    public static IEnumerable<object[]> AllTopics => TraitTalkModel.Topics.Select(t => new object[] { t.Topic });

    private static DevelopingPlayer Player(int id) => new() { Id = id, Name = "選手" + id, Grade = 2 };

    /// <summary>その話題の目印を、全国の真ん中から <paramref name="by"/> 倍だけ離した成績。</summary>
    private static IReadOnlyList<TraitTalkModel.Reading> Stats(Topic topic, double by, double sample = 1.0)
        => TraitTalkModel.Of(topic).Marks.Select(m =>
        {
            var n = C.Norms[m.MetricId];
            return new TraitTalkModel.Reading(m.MetricId, m.FastballOnly, n[0] + (m.High ? n[2] : -n[1]) * by, C.MinimumOf(m.MetricId) * sample);
        }).ToList();

    private static IReadOnlyList<Topic> Said(Dictionary<int, IReadOnlyList<TraitTalkModel.Reading>> readings, int id)
        => TraitTalkModel.Judge(readings, C).TryGetValue(id, out var t) ? t.Select(x => x.Topic.Topic).ToList() : Array.Empty<Topic>();

    [Theory]
    [MemberData(nameof(AllTopics))]
    public void EveryTopic_IsSaidOnlyWhenTheStatsStandOut_AndTheSampleIsEnough(Topic topic)
    {
        Assert.Contains(topic, Said(new() { [1] = Stats(topic, 1.5) }, 1));
        Assert.DoesNotContain(topic, Said(new() { [1] = Stats(topic, 0.5) }, 1));           // 並みの範囲
        Assert.DoesNotContain(topic, Said(new() { [1] = Stats(topic, -1.5) }, 1));          // 逆の側
        Assert.DoesNotContain(topic, Said(new() { [1] = Stats(topic, 1.5, sample: 0.9) }, 1));   // 分母が足りない
    }

    [Fact]
    public void WhatTheWholeTeamDoes_IsNotATrait()
    {
        // 5人とも全国では強い打球が多い。チームの中でも飛び抜けている1人だけを言う
        var team = Enumerable.Range(1, 5).ToDictionary(id => id, id => Stats(Topic.HitsHard, id == 5 ? 4.0 : 2.0));
        Assert.Empty(Said(team, 1));
        Assert.Contains(Topic.HitsHard, Said(team, 5));
    }

    [Fact]
    public void Minimums_AreAtLeastTheScreensOwn()
    {
        // 画面で「サンプル不足」の選手の話はしない
        var a = new AnalyticsCoefficients();
        foreach (var id in TraitTalkModel.Topics.SelectMany(t => t.Marks).Select(m => m.MetricId).Distinct())
        {
            Assert.True(C.Norms.ContainsKey(id), id);
            if (MetricCatalog.Default[id].Minimum is { } min) Assert.True(C.MinimumOf(id) >= min(a), $"{id}: {C.MinimumOf(id)} < {min(a)}");
        }
    }

    private static TraitTalkNotice? Choose(IReadOnlyList<DevelopingPlayer> roster, Dictionary<int, IReadOnlyList<TraitTalkModel.Reading>> stats, List<TraitTalkRecord> history, int year, int week)
    {
        var n = TraitTalkModel.Choose(roster, TraitTalkModel.Judge(stats, C), history, year, week, C);
        if (n is not null) history.Add(new TraitTalkRecord(n.Player.Id, n.Topic, year, week));
        return n;
    }

    [Fact]
    public void AtMostOnceAMonth_AndNeverTheSameStoryTwiceInAYear()
    {
        var roster = new[] { Player(1) }; var stats = new Dictionary<int, IReadOnlyList<TraitTalkModel.Reading>> { [1] = Stats(Topic.Whiffs, 2.0) }; var history = new List<TraitTalkRecord>();
        Assert.Equal(Topic.Whiffs, Choose(roster, stats, history, 1, 10)?.Topic);
        for (var w = 11; w < 50; w++) Assert.Null(Choose(roster, stats, history, 1, w));
        history.Clear(); history.Add(new TraitTalkRecord(99, Topic.HitsHard, 1, 30));
        Assert.Null(Choose(roster, stats, history, 1, 30 + C.GapWeeks - 1));
        Assert.NotNull(Choose(roster, stats, history, 1, 30 + C.GapWeeks));
    }

    [Fact]
    public void GroupsTakeTurns_AndGoodStoriesAlternateWithWeakPoints()
    {
        var topics = TraitTalkModel.Topics.Select(t => t.Topic).ToList();
        var roster = Enumerable.Range(1, topics.Count * 3).Select(Player).ToArray();
        var stats = roster.ToDictionary(p => p.Id, p => Stats(topics[p.Id % topics.Count], 2.0)); var history = new List<TraitTalkRecord>();
        for (var w = 0; w < 48; w += C.GapWeeks) Assert.NotNull(Choose(roster, stats, history, 1, w));
        int Count(TraitTalkGroup g) => history.Count(h => TraitTalkModel.Of(h.Topic).Group == g);
        Assert.Equal((6, 4, 2), (Count(TraitTalkGroup.Batting), Count(TraitTalkGroup.Pitching), Count(TraitTalkGroup.Fielding)));
        Assert.InRange(history.Count(h => TraitTalkModel.Of(h.Topic).Good), 5, 7);
        Assert.All(history.Zip(history.Skip(1)), x => Assert.NotEqual(x.First.Topic, x.Second.Topic));
    }

    [Fact]
    public void AfterAGrowthWordOnTheSameThing_TheStatsStoryWaits()
    {
        var p = Player(1); p.HiddenWordMarks[AbilityKind.Discipline] = new HiddenWordMark(40, 20);
        var stats = new Dictionary<int, IReadOnlyList<TraitTalkModel.Reading>> { [1] = Stats(Topic.ChasesBalls, 2.0) };
        Assert.Null(Choose(new[] { p }, stats, new List<TraitTalkRecord>(), 1, 20 + C.AfterGrowthWordWeeks - 1));
        Assert.NotNull(Choose(new[] { p }, stats, new List<TraitTalkRecord>(), 1, 20 + C.AfterGrowthWordWeeks));
    }

    /// <summary>実際の試合の記録から選ぶ。能力の値をどう変えても、記録が同じなら同じ話になる＝根拠は成績だけ。</summary>
    [Fact]
    public void OnlyTheStatsDecide_NotTheAbilities()
    {
        var store = new AnalyticsEventStore(); var own = StrengthTeamFactory.Create(50, "自校", new Xoshiro256Random(3)); var ids = new Dictionary<KokoSim.Engine.Players.Player, int>(ReferenceEqualityComparer.Instance);
        KokoSim.Engine.Players.Player Id(KokoSim.Engine.Players.Player p) { if (!ids.TryGetValue(p, out var id)) ids[p] = id = ids.Count + 1; return p with { SourceId = id }; }
        own = own with { BattingOrder = own.BattingOrder.Select(Id).ToArray(), Reserves = own.Reserves.Select(Id).ToArray(), StartingPitcher = own.StartingPitcher is { } sp ? Id(sp) : null, Captain = null };
        for (var i = 0; i < 40; i++)
        {
            var r = GameEngine.Play(own, StrengthTeamFactory.Create(50, "相手", new Xoshiro256Random(900UL + (ulong)i)), new GameContext { CapturePitches = true }, new Xoshiro256Random(50UL + (ulong)i));
            store.Add(GameEventFactory.From(r, new GameEventHeader { Year = 1, Sequence = i, Kind = TournamentKind.Summer, OpponentId = 1, OpponentTier = Tier.D, ManagerIsAway = true }));
        }
        TraitTalkNotice? Pick(int level, int lastGame = 39)
        {
            var roster = Enumerable.Range(1, ids.Count).Select(Player).ToList();
            foreach (var p in roster) foreach (var k in HiddenGrowthWordModel.Abilities.Concat(new[] { AbilityKind.Contact, AbilityKind.Power, AbilityKind.Control })) p.SetLevel(k, level + p.Id % 7);
            return TraitTalkModel.Pick(roster, new MetricCalculator(store), new List<TraitTalkRecord>(), 1, 40, lastGame, C);
        }
        var a = Pick(20); var b = Pick(80); Assert.NotNull(a);
        Assert.Equal((a!.Player.Id, a.Topic, a.Clarity), (b!.Player.Id, b.Topic, b.Clarity));
        Assert.Null(Pick(50, lastGame: 40 - C.RecentGameWeeks - 1));   // 試合の無い時期には話さない
    }

    /// <summary>どの話題にも、会話が3通り以上あり、数字と能力の名前を言わず、監督は話さない。</summary>
    [Theory]
    [MemberData(nameof(AllTopics))]
    public void EveryTopic_HasThreeConversations_WithoutNumbersOrAbilityNames(Topic topic)
    {
        var table = EventTableParser.Parse(System.IO.File.ReadAllText(TestData.Find("events.yaml"))); var e = Assert.Single(table, x => x.Id == TraitTalkModel.EventId(topic));
        Assert.True(e.Variants.Count >= 3); Assert.Contains("{player}", e.Text);
        foreach (var line in e.Variants.SelectMany(v => v.Lines))
        {
            Assert.NotEqual(EventRoles.Manager, line.Who);
            Assert.DoesNotMatch("[0-9０-９%％]", line.Say);
            foreach (var word in new[] { "ミート", "パワー", "弾道", "選球眼", "球威", "制球", "走力", "守備力", "能力", "Lv", "ランク" }) Assert.DoesNotContain(word, line.Say);
        }
        Assert.Contains(e.Variants, v => v.Lines.All(l => l.Who != EventRoles.Captain));   // 主将が主役の週にも出せる
    }

    [Fact]
    public void Save_KeepsWhatWasSaid_AndOldSavesStartEmpty()
    {
        var talks = new List<TraitTalkRecord> { new(12, Topic.HardButLow, 2, 61), new(7, Topic.MissesZone, 2, 66) };
        var json = SaveCodec.Serialize(new SaveState { MasterSeed = 7, TraitTalks = talks });
        Assert.Equal(talks, Load(json).TraitTalks);
        var old = json.Replace("\"traitTalks\"", "\"traitTalksX\"");
        Assert.NotEqual(json, old);
        Assert.Empty(Load(old).TraitTalks);
    }

    private static SaveState Load(string json)
    {
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        return s!;
    }
}
