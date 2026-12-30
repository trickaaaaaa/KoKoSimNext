using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>選手の体つき（表示専用・設計書18 §3.5.1c）。</summary>
public sealed class BodyBuildTests
{
    private readonly ITestOutputHelper _out;
    public BodyBuildTests(ITestOutputHelper o) { _out = o; }

    /// <summary>全国の先発9人で、がっしりが3割・細身が7割ほど（オーナー決定 2026-12-30）。強い学校ほど多い。</summary>
    [Fact]
    public void AboutThreeInTenStarters_AreSolid()
    {
        var nation = NationGenerator.Generate(new SchoolNameVocab(), new NationCoefficients(), new Xoshiro256Random(2026));
        var deps = new AiRosterDeps(); var all = new List<int>(); var byTier = new Dictionary<Tier, List<int>>();
        foreach (var school in nation.Schools.Take(600))
        {
            var team = AiTeamBuilder.Build(AiRosterFactory.Bootstrap(school, 3, deps), school, 3, deps);
            if (!byTier.TryGetValue(school.Tier, out var l)) byTier[school.Tier] = l = new List<int>();
            foreach (var slot in team.BattingOrder) { all.Add(slot.Power); l.Add(slot.Power); }
        }
        all.Sort();
        foreach (var q in new[] { .1, .3, .5, .6, .65, .7, .75, .8, .9 }) _out.WriteLine($"p{q * 100:F0} = {all[(int)(q * all.Count)]}");
        foreach (var kv in byTier.OrderByDescending(k => k.Value.Average())) _out.WriteLine($"{kv.Key}: n={kv.Value.Count} がっしり {kv.Value.Average(p => BodyBuild.Of(p)):P0}");
        var share = all.Average(p => BodyBuild.Of(p)); _out.WriteLine($"全国 {share:P1}（はっきり細身 {all.Count(p => BodyBuild.Of(p) < 0.25) / (double)all.Count:P0}・中間 {all.Count(p => BodyBuild.Of(p) is >= 0.25 and <= 0.75) / (double)all.Count:P0}・はっきりがっしり {all.Count(p => BodyBuild.Of(p) > 0.75) / (double)all.Count:P0}）");
        Assert.InRange(share, 0.26, 0.34);
    }

    /// <summary>役者の身元に体つきが載り、控え・退いた選手も名簿から引ける。</summary>
    [Fact]
    public void Roster_AnswersForSubstitutesToo()
    {
        static Player P(FieldPosition pos, string name, int power, int? id = null) => new() { Position = pos, Name = name, Power = power, SourceId = id };
        var order = new[] { FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField, FieldPosition.Pitcher }
            .Select((pos, i) => P(pos, "選手" + i, i == 1 ? 80 : 10, i + 1)).ToList();
        var team = new TeamState(new Team { Name = "テスト校", BattingOrder = order, PitcherSlot = 8, Reserves = new List<Player> { P(FieldPosition.RightField, "代打", 90, 20), P(FieldPosition.LeftField, "番号なし", 70) } });
        Assert.Equal(1.0, DuelPlayerIdentity.Of(order[1])!.Value.Build); Assert.Equal(0.0, DuelPlayerIdentity.Of(order[0])!.Value.Build);
        Assert.Equal("代打", team.FindOnRoster(20, "違う名前")!.Name);
        Assert.Equal(70, team.FindOnRoster(null, "番号なし")!.Power);
        Assert.Null(team.FindOnRoster(99, "いない"));
        Assert.True(team.DefensiveSub(order[7], team.AvailableReserves[0])); Assert.Equal("選手7", team.FindOnRoster(8, "選手7")!.Name);
    }

    [Fact]
    public void GrowsSolid_LittleByLittle()
    {
        Assert.Equal(0.0, BodyBuild.Of(1)); Assert.Equal(1.0, BodyBuild.Of(100));
        for (int p = 1; p <= 100; p++) { Assert.True(BodyBuild.Of(p) >= BodyBuild.Of(p - 1)); Assert.True(BodyBuild.Of(p) - BodyBuild.Of(p - 1) < 0.2, $"パワー {p} で急に変わる"); }
    }
}
