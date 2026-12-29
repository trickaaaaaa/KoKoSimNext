using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>気づきで才能上限と故障耐性が分かる（issue #3465）。</summary>
public sealed class InsightHiddenTopicTests
{
    private static DevelopingPlayer Player(int cap = 62, double injury = 50, int id = 1)
    {
        var p = new DevelopingPlayer
        {
            Id = id, Name = "部員" + id, Grade = 1, InjuryResistance = injury,
            Leadership = 70, Receptiveness = 30, Diligence = 62, Selflessness = 20,
        };
        foreach (var k in AbilityKinds.All) p.SetCap(k, cap);
        return p;
    }

    // 毎週気づきが出て、2つの新しい話題のどちらかだけになる係数
    private static InsightCoefficients Only(bool potential, double accuracy) => new()
    {
        BaseWeeklyProb = 1.0, AccuracyBase = accuracy, AccuracyPerTalentEye = 0, AccuracyMax = 1.0,
        RecentGrowthTopicProb = 0, HiddenSkillTopicProb = 0, PersonalityTopicProb = 0, PitcherSenseTopicProb = 0,
        AbilityGrowthAptitudeTopicProb = 0, GrowthTypeTopicProb = 0,
        PotentialTopicProb = potential ? 1 : 0, InjuryResistanceTopicProb = potential ? 0 : 1,
    };

    private static List<InsightNotice> Run(DevelopingPlayer p, InsightCoefficients c, int weeks, ulong seed = 3)
    {
        var rng = new Xoshiro256Random(seed);
        return Enumerable.Range(0, weeks).SelectMany(_ => InsightModel.Week(new[] { p }, 50, rng, c)).ToList();
    }

    [Fact]
    public void Potential_WhenRight_IsTheCurrentRank_AndStaysOnThePlayer()
    {
        var p = Player(cap: 62);
        Assert.Null(p.PotentialReading);
        var n = Assert.Single(Run(p, Only(potential: true, accuracy: 1.0), weeks: 1));
        Assert.Equal(InsightTopic.Potential, n.Topic);
        Assert.Equal(Tier.C, n.PotentialReading);
        Assert.Equal(Tier.C, p.PotentialReading);
        Assert.False(p.PotentialKnown, "見立ては、下見で分かった（正しい）とは別に持つ");
    }

    [Theory]
    [InlineData(62, new[] { Tier.D, Tier.B })]
    [InlineData(10, new[] { Tier.F })]   // いちばん下は上へ
    [InlineData(95, new[] { Tier.A })]   // いちばん上は下へ
    public void Potential_WhenMisread_IsOneRankOff(int cap, Tier[] expected)
    {
        var p = Player(cap);
        var seen = new HashSet<Tier>();
        foreach (var n in Run(p, Only(potential: true, accuracy: 0.0), weeks: 60)) seen.Add(n.PotentialReading!.Value);
        Assert.Equal(expected.OrderBy(t => t), seen.OrderBy(t => t));
    }

    [Theory]
    [InlineData(80, InjuryResistanceLevel.Strong)]
    [InlineData(50, InjuryResistanceLevel.Normal)]
    [InlineData(20, InjuryResistanceLevel.Weak)]
    public void InjuryResistance_RightAndMisread(double value, InjuryResistanceLevel truth)
    {
        var p = Player(injury: value);
        var right = Assert.Single(Run(p, Only(potential: false, accuracy: 1.0), weeks: 1));
        Assert.Equal(InsightTopic.InjuryResistance, right.Topic);
        Assert.Equal((truth, truth), (right.InjuryResistanceReading!.Value, p.InjuryResistanceReading!.Value));

        var wrong = Run(p, Only(potential: false, accuracy: 0.0), weeks: 60).Select(n => n.InjuryResistanceReading!.Value).ToHashSet();
        Assert.Equal(2, wrong.Count);
        Assert.DoesNotContain(truth, wrong);
    }

    [Fact]
    public void NewestReadingWins()
    {
        var p = Player();
        foreach (var n in Run(p, Only(potential: true, accuracy: 0.5), weeks: 30).TakeLast(1)) Assert.Equal(n.PotentialReading, p.PotentialReading);
        foreach (var n in Run(p, Only(potential: false, accuracy: 0.5), weeks: 30).TakeLast(1)) Assert.Equal(n.InjuryResistanceReading, p.InjuryResistanceReading);
    }

    /// <summary>下見で分かっている項目は話題にしない（分かっていることに気づきを使わない・読み違えで上書きもしない）。</summary>
    [Fact]
    public void KnownFromScouting_IsNeverATopic()
    {
        var p = Player();
        p.PotentialKnown = p.InjuryResistanceKnown = true;
        foreach (var potential in new[] { true, false })
            Assert.All(Run(p, Only(potential, accuracy: 0.0), weeks: 60),
                n => Assert.True(n.Topic is InsightTopic.HighGrowthDomain or InsightTopic.LowGrowthDomain, n.Topic.ToString()));
        Assert.Null(p.PotentialReading);
        Assert.Null(p.InjuryResistanceReading);
    }

    /// <summary>枠は「伸びしろの高低」からもらう＝それより前の話題の出やすさは変わらない（数万回の割合で見る）。</summary>
    [Fact]
    public void OtherTopics_KeepTheirShare()
    {
        Dictionary<InsightTopic, double> Shares(InsightCoefficients c)
        {
            var roster = Enumerable.Range(1, 40).Select(i => Player(40 + i, 20 + i * 1.5, i)).ToList();
            var rng = new Xoshiro256Random(21);
            var all = Enumerable.Range(0, 1500).SelectMany(_ => InsightModel.Week(roster, 50, rng, c)).ToList();
            Assert.True(all.Count > 50000, "数が足りない");
            return all.GroupBy(n => n.Topic).ToDictionary(g => g.Key, g => g.Count() / (double)all.Count);
        }
        var now = new InsightCoefficients { BaseWeeklyProb = 1.0 };
        var after = Shares(now);
        var before = Shares(now with { PotentialTopicProb = 0, InjuryResistanceTopicProb = 0 });
        foreach (var t in new[] { InsightTopic.Personality, InsightTopic.PitcherSense, InsightTopic.GrowthType })
            Assert.InRange(after[t], before[t] - 0.01, before[t] + 0.01);

        var domains = before[InsightTopic.HighGrowthDomain] + before[InsightTopic.LowGrowthDomain];
        Assert.InRange(after[InsightTopic.Potential], domains * 0.35 - 0.01, domains * 0.35 + 0.01);
        Assert.InRange(after[InsightTopic.InjuryResistance], domains * 0.65 * 0.35 - 0.01, domains * 0.65 * 0.35 + 0.01);
    }

    [Fact]
    public void Save_KeepsTheReadings_AndOldSavesReadAsUnknown()
    {
        var p = Player();
        p.PotentialReading = Tier.B;
        p.InjuryResistanceReading = InjuryResistanceLevel.Weak;
        var json = DevelopingPlayerSaves.ToJson(p);
        var back = DevelopingPlayerSaves.FromJson(json);
        Assert.Equal((Tier.B, InjuryResistanceLevel.Weak), (back.PotentialReading!.Value, back.InjuryResistanceReading!.Value));

        var old = new KokoSim.Engine.Saves.Json.JsonObject();
        foreach (var key in json.Keys) if (key != "potentialRead" && key != "injuryResRead") old.Add(key, json[key]);
        Assert.Equal(json.Count - 2, old.Count);
        var unknown = DevelopingPlayerSaves.FromJson(old);
        Assert.Null(unknown.PotentialReading);
        Assert.Null(unknown.InjuryResistanceReading);
    }
}
