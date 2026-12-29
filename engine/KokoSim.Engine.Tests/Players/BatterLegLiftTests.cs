using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Players;

/// <summary>
/// 打者の足の上げ方（<see cref="BatterLegLifts"/>・設計書18 §4.5-㊲・オーナー決定 2026-12-29）。
/// 打者のタイプに寄せる・例外も混ざる・入部から卒業まで変わらない。
/// </summary>
public sealed class BatterLegLiftTests
{
    private readonly ITestOutputHelper _out;
    public BatterLegLiftTests(ITestOutputHelper output) => _out = output;

    private static Dictionary<BatterLegLift, double> Share(IEnumerable<BatterLegLift> xs)
    {
        var l = xs.ToList();
        return Enum.GetValues(typeof(BatterLegLift)).Cast<BatterLegLift>().ToDictionary(k => k, k => l.Count(x => x == k) / (double)l.Count);
    }

    private static List<DevelopingPlayer> Freshmen(int classes = 40)
    {
        var all = new List<DevelopingPlayer>();
        for (var i = 0; i < classes; i++) all.AddRange(ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random((ulong)(700 + i))));
        return all;
    }

    [Fact]
    public void SluggersTendToLiftHigh_AndContactHittersTendToSlide_WithExceptions()
    {
        Dictionary<BatterLegLift, double> Of(BatterArchetype type) => Share(Enumerable.Range(1, 4000).Select(i =>
            BatterLegLifts.For(new Player { SourceId = i, Name = "選手" + i % 37, BatterArchetype = type })));
        var slugger = Of(BatterArchetype.PowerHitter);
        var contact = Of(BatterArchetype.SpeedyContact);
        var plain = Of(BatterArchetype.Balanced);

        Assert.InRange(slugger[BatterLegLift.High], 0.55, 0.65);
        Assert.InRange(contact[BatterLegLift.Slide], 0.45, 0.55);
        Assert.InRange(plain[BatterLegLift.Normal], 0.55, 0.65);
        // 逆の形の選手もいる
        Assert.InRange(slugger[BatterLegLift.Slide], 0.06, 0.14);
        Assert.InRange(contact[BatterLegLift.High], 0.06, 0.14);
    }

    [Fact]
    public void OwnFreshmen_LeanByPowerAndContact_AndAllThreeFormsAppear()
    {
        var all = Freshmen();
        var share = Share(all.Select(p => p.LegLift));
        _out.WriteLine(string.Join(" ", share.Select(kv => $"{kv.Key}={kv.Value:P0}")));
        foreach (var kv in share) Assert.InRange(kv.Value, 0.12, 0.65);

        int Gap(DevelopingPlayer p) => p.Level(AbilityKind.Power) - p.Level(AbilityKind.Contact);
        var power = Share(all.Where(p => Gap(p) >= BatterLegLifts.LeanGap).Select(p => p.LegLift));
        var contact = Share(all.Where(p => -Gap(p) >= BatterLegLifts.LeanGap).Select(p => p.LegLift));
        Assert.True(power[BatterLegLift.High] > contact[BatterLegLift.High] + 0.25);
        Assert.True(contact[BatterLegLift.Slide] > power[BatterLegLift.Slide] + 0.20);
    }

    [Fact]
    public void OwnPlayersForm_DoesNotChange_WhenAbilitiesGrow_OrThroughSaveAndClone()
    {
        foreach (var p in Freshmen(3))
        {
            var form = p.LegLift;
            Assert.Equal(form, DevelopingPlayerSaves.FromJson(DevelopingPlayerSaves.ToJson(p)).LegLift);
            var grown = p.Clone();
            grown.SetLevel(AbilityKind.Power, 95);
            grown.SetLevel(AbilityKind.Contact, 20);
            grown.Grade = 3;
            Assert.Equal(form, grown.LegLift);
            Assert.Equal(form, BatterLegLifts.For(RosterTeamBuilder.ToPlayer(grown, FieldPosition.LeftField)));
        }
    }

    [Fact]
    public void TheFormSurvives_TheManagersTransfer_BothWays()
    {
        foreach (var p in Freshmen(3))
        {
            var ai = TransferRosterConversion.ToAiPlayer(p, yearIndex: 3);
            Assert.Equal(p.LegLift, BatterLegLifts.For(ai.Snapshot));
            // 移った先で能力が伸びても、セーブを往復しても同じ
            Assert.Equal(p.LegLift, BatterLegLifts.For(ai.Snapshot with { Power = 95, Contact = 20 }));
            var saved = RosterBlobSaves.FromJson(RosterBlobSaves.ToJson(new[] { new AiSchoolRoster(1, new List<AiPlayer> { ai }, ai.Id + 1) }));
            Assert.Equal(p.LegLift, BatterLegLifts.For(saved[0].Players[0].Snapshot));
        }

        // 相手校の選手が自校へ来るとき
        for (var i = 1; i <= 60; i++)
        {
            var type = (BatterArchetype)(i % Enum.GetValues(typeof(BatterArchetype)).Length);
            var snap = new Player { SourceId = i, Name = "相手" + i, BatterArchetype = type };
            var ai = new AiPlayer(i, 1, new int[Enum.GetValues(typeof(FieldPosition)).Length], PhenomType.None, 1, snap);
            var dp = TransferRosterConversion.ToDevelopingPlayer(ai, new Xoshiro256Random((ulong)i), new RosterCoefficients(), new PersonalityCoefficients());
            Assert.Equal(BatterLegLifts.For(snap), dp.LegLift);
        }
    }

    [Fact]
    public void AnOpponentsForm_DependsOnTheTypeHeWasBornWith_NotOnGrowth()
    {
        for (var i = 1; i <= 200; i++)
        {
            var p = new Player { SourceId = i, Name = "相手" + i, BatterArchetype = BatterArchetype.EyeHitter, Power = 30, Contact = 50 };
            Assert.Equal(BatterLegLifts.For(p), BatterLegLifts.For(p with { Power = 90, Contact = 55, Grade = 3 }));
        }
    }

    [Fact]
    public void AnOldSaveWithoutTheKey_GetsAForm_AndKeepsIt()
    {
        var seen = new HashSet<BatterLegLift>();
        foreach (var p in Freshmen(3))
        {
            var old = JsonValue.Parse(DevelopingPlayerSaves.ToJson(p).ToString()!.Replace("\"legLift\"", "\"legLiftGone\"")).AsObject();
            Assert.False(old.Has("legLift"));
            var loaded = DevelopingPlayerSaves.FromJson(old);
            Assert.Equal(loaded.LegLift, DevelopingPlayerSaves.FromJson(old).LegLift);
            Assert.Equal(loaded.LegLift, DevelopingPlayerSaves.FromJson(DevelopingPlayerSaves.ToJson(loaded)).LegLift);
            seen.Add(loaded.LegLift);
        }
        Assert.Equal(3, seen.Count);
    }

    /// <summary>1試合を1球ずつ進め、采配窓の打席と確定した打席の両方に、その打者の形が載っていること（3D はここから引く）。</summary>
    [Fact]
    public void EveryPlateAppearance_CarriesTheBattersForm()
    {
        var forms = Enum.GetValues(typeof(BatterLegLift)).Cast<BatterLegLift>().ToArray();
        Team Side(string name, int from, bool own)
        {
            FieldPosition[] order =
            {
                FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop,
                FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField, FieldPosition.Pitcher,
            };
            return new Team
            {
                Name = name, PitcherSlot = 8,
                BattingOrder = order.Select((pos, i) => new Player
                {
                    Name = name + i, SourceId = from + i, Position = pos, LegLift = own ? forms[i % 3] : null,
                    BatterArchetype = own ? null : (BatterArchetype)(i % 12), Pitching = PitcherAttributes.LeagueAverage,
                }).ToList(),
            };
        }
        var own = Side("自", 1, own: true);
        var foe = Side("敵", 101, own: false);
        var want = own.BattingOrder.Concat(foe.BattingOrder).ToDictionary(p => p.SourceId!.Value, BatterLegLifts.For);
        Assert.Equal(3, want.Values.Distinct().Count());

        var prog = new MatchProgression(own, foe, new GameContext { CapturePitches = true }, 5UL);
        var windows = 0;
        AdvancePitchResult r;
        do
        {
            r = prog.AdvancePitch();
            if (r != AdvancePitchResult.Pitch) continue;
            var at = prog.CurrentAtBat!;
            Assert.Equal(want[at.BatterSourceId!.Value], at.BatterLegLift);
            windows++;
        } while (r != AdvancePitchResult.Finished);
        Assert.True(windows > 100);
        var log = prog.PlayLog;
        Assert.True(log.Count > 50);
        foreach (var e in log.Where(e => e.BatterSourceId is not null)) Assert.Equal(want[e.BatterSourceId!.Value], e.BatterLegLift);
    }
}
