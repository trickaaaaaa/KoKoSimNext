using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using KokoSim.Engine.Tests.Saves;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// スカウトや気づきで分かった隠しパラメータが、本人に残る（issue #3455）。
/// 入部前に分かった内容は正しい／気づきの見立ては読み違えも含む／抽選の列は動かさない。
/// </summary>
public sealed class HiddenReadingTests
{
    private static DevelopingPlayer Player(int id = 1, GrowthType growth = GrowthType.Late) => new()
    {
        Id = id, Name = "部員" + id, Grade = 1, GrowthType = growth,
        Leadership = 70, Receptiveness = 30, Diligence = 62, Selflessness = 20, InjuryResistance = 80,
    };

    private static ProspectReport Report(bool known) => new()
    {
        KnowsGrowthType = known, KnowsPotential = known, KnowsPersonality = known, KnowsInjuryResistance = known,
    };

    private static readonly PersonalityAxis[] Axes =
        { PersonalityAxis.Leadership, PersonalityAxis.Receptiveness, PersonalityAxis.Diligence, PersonalityAxis.Selflessness };

    // ===== 入部 =====

    [Fact]
    public void Joining_CarriesEachKnownItem_AndOnlyThose()
    {
        // 4項目を1つずつ・全部・なし
        var reports = new List<ProspectReport>
        {
            new() { KnowsGrowthType = true }, new() { KnowsPotential = true },
            new() { KnowsPersonality = true }, new() { KnowsInjuryResistance = true, Recruited = true },
            Report(true), Report(false),
        };
        var players = Enumerable.Range(1, reports.Count).Select(i => Player(i)).ToList();
        var cls = new IncomingClass { Players = players, Reports = reports };

        cls.MarkJoined(players);

        Assert.Equal(new[] { true, false, false, false, true, false }, players.Select(p => p.GrowthTypeKnown));
        Assert.Equal(new[] { false, true, false, false, true, false }, players.Select(p => p.PotentialKnown));
        Assert.Equal(new[] { false, false, true, false, true, false }, players.Select(p => p.PersonalityKnown));
        Assert.Equal(new[] { false, false, false, true, true, false }, players.Select(p => p.InjuryResistanceKnown));
        foreach (var p in players) Assert.Equal(p.PersonalityKnown, p.PersonalityReading.IsComplete);
    }

    [Fact]
    public void Joining_FillsThePersonalityAxesWithTheTruth()
    {
        var p = Player();
        ProspectScouting.CarryOver(Report(true), p);
        Assert.Equal(new bool?[] { true, false, true, false }, Axes.Select(a => p.PersonalityReading.SeenHigh(a)));
        Assert.Equal(p.Personality, p.PersonalityReading.KnownType);   // スカウト画面で見えていたタイプ名と同じ
    }

    // ===== 気づき =====

    // 話題を1つに絞った係数で、1人を気づきが出るまで回す
    private static InsightNotice NextNotice(DevelopingPlayer p, InsightCoefficients c, IRandomSource rng)
    {
        for (var w = 0; w < 10000; w++)
            foreach (var n in InsightModel.Week(new[] { p }, talentEye: 50, rng, c)) return n;
        throw new Xunit.Sdk.XunitException("気づきが出ない");
    }

    private static InsightCoefficients Only(InsightTopic topic, double accuracy) => new()
    {
        BaseWeeklyProb = 1.0, AccuracyBase = accuracy, AccuracyPerTalentEye = 0, AccuracyMax = 1.0,
        RecentGrowthTopicProb = 0, HiddenSkillTopicProb = 0, PitcherSenseTopicProb = 0, AbilityGrowthAptitudeTopicProb = 0,
        PersonalityTopicProb = topic == InsightTopic.Personality ? 1 : 0,
        GrowthTypeTopicProb = topic == InsightTopic.GrowthType ? 1 : 0,
        PotentialTopicProb = 0, InjuryResistanceTopicProb = 0,
    };

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.0)]   // 読み違えも、そのまま残す
    public void GrowthTypeInsight_IsKeptPerField_ExactlyAsAnnounced(double accuracy)
    {
        var p = Player();
        var rng = new Xoshiro256Random(5);
        var last = new Dictionary<string, string>();
        for (var i = 0; i < 40; i++)
        {
            var n = NextNotice(p, Only(InsightTopic.GrowthType, accuracy), rng);
            Assert.Equal(InsightTopic.GrowthType, n.Topic);
            last[n.GrowthField] = n.Domain;
            foreach (var kv in last)   // 新しい見立てで上書きし、ほかの分野は変えない
                Assert.Equal(kv.Value, GrowthTypeNames.DisplayName(p.GrowthTypeReading(kv.Key)!.Value));
        }
        Assert.Equal(3, last.Count);
        foreach (var f in last.Keys) Assert.Equal(accuracy > 0.5, p.GrowthTypeReading(f) == p.GrowthTypeForField(f));
        Assert.False(p.GrowthTypeKnown);   // 基本の型はスカウトでしか分からない
    }

    [Fact]
    public void GrowthTypeInsight_DoesNotTouchTheTypeKnownFromScouting()
    {
        var p = Player();
        ProspectScouting.CarryOver(Report(true), p);
        var rng = new Xoshiro256Random(6);
        for (var i = 0; i < 20; i++) NextNotice(p, Only(InsightTopic.GrowthType, 0.0), rng);
        Assert.True(p.GrowthTypeKnown);
        Assert.Equal(GrowthType.Late, p.GrowthType);
    }

    [Fact]
    public void MisreadPersonalityInsight_NeverOverwritesWhatScoutingFound_AndTheNoticeAgreesWithTheScreen()
    {
        var known = Player();
        ProspectScouting.CarryOver(Report(true), known);
        var truth = known.PersonalityReading;
        var rng = new Xoshiro256Random(7);
        for (var i = 0; i < 40; i++)
        {
            var n = NextNotice(known, Only(InsightTopic.Personality, accuracy: 0.0), rng);
            Assert.Equal(truth, known.PersonalityReading);
            Assert.Equal(Personalities.AxisSideName(n.PersonalityAxis, truth.SeenHigh(n.PersonalityAxis)!.Value), n.Domain);
            Assert.True(n.IsAccurate);
        }

        // 分かっていない選手は、今までどおり読み違える
        var unknown = Player();
        var m = NextNotice(unknown, Only(InsightTopic.Personality, accuracy: 0.0), new Xoshiro256Random(7));
        Assert.False(m.IsAccurate);
        Assert.NotEqual(truth.SeenHigh(m.PersonalityAxis), unknown.PersonalityReading.SeenHigh(m.PersonalityAxis));
    }

    /// <summary>
    /// 性格・成長タイプが分かっているかどうかで、抽選の列は変わらない（気づく週・話題・軸・分野が同じ）。
    /// 才能上限と故障耐性の話題（issue #3465）は、分かっている選手では次の話題へ進む決まりなので、確率0にして見る。
    /// </summary>
    [Fact]
    public void KnowingMore_DoesNotShiftTheDraws()
    {
        var c = new InsightCoefficients { BaseWeeklyProb = 0.3, PotentialTopicProb = 0, InjuryResistanceTopicProb = 0 };
        List<(int, InsightTopic, string, PersonalityAxis)> Run(bool known)
        {
            var roster = Enumerable.Range(1, 12).Select(i => Player(i, (GrowthType)(i % 3))).ToList();
            if (known) foreach (var p in roster) ProspectScouting.CarryOver(Report(true), p);
            var rng = new Xoshiro256Random(11);
            var list = new List<(int, InsightTopic, string, PersonalityAxis)>();
            for (var w = 0; w < 200; w++)
                foreach (var n in InsightModel.Week(roster, 20, rng, c)) list.Add((n.Player.Id, n.Topic, n.GrowthField, n.PersonalityAxis));
            return list;
        }
        var baseline = Run(known: false);
        Assert.Contains(baseline, n => n.Item2 == InsightTopic.Personality);
        Assert.Contains(baseline, n => n.Item2 == InsightTopic.GrowthType);
        Assert.Equal(baseline, Run(known: true));
    }

    // ===== 言葉 =====

    [Fact]
    public void Potential_IsTheAverageCap_AndFollowsLaterRises()
    {
        var p = Player();
        foreach (var k in AbilityKinds.All) p.SetCap(k, 55);
        Assert.Equal(Tier.D, HiddenParameters.Potential(p));
        foreach (var k in AbilityKinds.All) p.SetCap(k, 72);
        Assert.Equal(Tier.B, HiddenParameters.Potential(p));
    }

    [Theory]
    [InlineData(65, "強い")]
    [InlineData(64.9, "普通")]
    [InlineData(40, "普通")]
    [InlineData(39.9, "弱い")]
    public void InjuryResistance_InThreeWords(double value, string expected)
        => Assert.Equal(expected, HiddenParameters.InjuryResistanceName(value));

    // ===== セーブ =====

    [Fact]
    public void Save_KeepsEveryReading()
    {
        var p = Player();
        ProspectScouting.CarryOver(Report(true), p);
        p.SetGrowthTypeReading("pitching", GrowthType.Early);
        p.SetGrowthTypeReading("defense", GrowthType.Standard);
        var back = DevelopingPlayerSaves.FromJson(DevelopingPlayerSaves.ToJson(p));
        Assert.True(back.PotentialKnown && back.InjuryResistanceKnown && back.GrowthTypeKnown && back.PersonalityKnown);
        Assert.Equal(p.PersonalityReading, back.PersonalityReading);
        Assert.Equal(GrowthType.Early, back.GrowthTypeReading("pitching"));
        Assert.Null(back.GrowthTypeReading("batting"));
        Assert.Equal(GrowthType.Standard, back.GrowthTypeReading("defense"));
    }

    [Fact]
    public void OldSave_WithoutTheKeys_ReadsAsUnknown()
    {
        var p = Player();
        ProspectScouting.CarryOver(Report(true), p);
        p.SetGrowthTypeReading("batting", GrowthType.Early);
        var json = DevelopingPlayerSaves.ToJson(p);
        var old = new JsonObject();
        foreach (var key in json.Keys)
            if (!key.StartsWith("known") && !key.StartsWith("growthRead")) old.Add(key, json[key]);
        var back = DevelopingPlayerSaves.FromJson(old);
        Assert.False(back.PotentialKnown || back.InjuryResistanceKnown || back.GrowthTypeKnown || back.PersonalityKnown);
        Assert.Null(back.GrowthTypeReading("batting"));
    }

    /// <summary>古いセーブの1年生は、入部予定者の見立てが次の3月まで残っている＝そこから補う。</summary>
    [Fact]
    public void OldSave_FirstYears_GetWhatTheScoutsHadFound()
    {
        var joined = Player(id: 41);
        var senior = Player(id: 7);
        senior.Grade = 3;
        var cls = new IncomingClass { Players = new() { joined }, Reports = new() { Report(true) } };
        cls.Reports[0].PlayerId = 41;
        cls.Reports[0].Name = joined.Name;
        cls.CarryOverTo(new[] { senior, joined });
        Assert.False(joined.PotentialKnown, "まだ入部していない学年からは移さない");

        cls.Joined = true;
        cls.CarryOverTo(new[] { senior, joined });
        Assert.True(joined.PotentialKnown && joined.GrowthTypeKnown && joined.PersonalityKnown && joined.InjuryResistanceKnown);
        Assert.False(senior.PotentialKnown);

        var stranger = Player(id: 41);
        stranger.Name = "別の学校の41番";
        cls.CarryOverTo(new[] { stranger });
        Assert.False(stranger.PotentialKnown, "番号だけ同じ別人には移さない");
    }

    /// <summary>セーブ全体で: 本人が見立てを持つ前のセーブを読むと、1年生だけ下見の内容が戻る。</summary>
    [Fact]
    public void OldSaveFile_RestoresFirstYearsFromTheIncomingClass()
    {
        var state = SaveTestFixtures.BuildRichState();
        var p = state.Roster[0];
        state.Incoming = new IncomingClass { YearIndex = 1, Joined = true, Reports = new() { Report(true) } };
        state.Incoming.Reports[0].PlayerId = p.Id;
        state.Incoming.Reports[0].Name = p.Name;
        Assert.False(p.PotentialKnown);

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var back, out var err), err);

        Assert.True(back.Roster[0].PotentialKnown && back.Roster[0].PersonalityKnown);
        Assert.All(back.Roster.Skip(1), x => Assert.False(x.PotentialKnown));
    }
}
