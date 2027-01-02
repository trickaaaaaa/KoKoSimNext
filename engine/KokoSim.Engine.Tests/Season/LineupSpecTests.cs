using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// スタメン仕様（LineupSpec）→試合用 Team 組立（RosterTeamBuilder.BuildFromLineup）の検証。
/// 打順・守備位置・DH・先発・主将の反映と、不正編成の弾きを確認する。
/// </summary>
public sealed class LineupSpecTests
{
    // 既定でベンチ入り（背番号あり）。ベンチ外を作るときだけ number: 0 を渡す。
    private static DevelopingPlayer Dp(int id, string name, bool pitcher = false, bool captain = false, int number = -1)
    {
        var p = new DevelopingPlayer
        {
            Id = id, Name = name, IsCaptain = captain,
            UniformNumber = number >= 0 ? number : Math.Clamp(id, 1, UniformNumberAssigner.BenchSize),
        };
        PitcherRoleResolver.SeedAptitudeForRole(p, pitcher);
        return p;
    }

    // 非DH: 8守備＋投手9番。守備位置を一意網羅。
    private static readonly FieldPosition[] EightFieldPos =
    {
        FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
        FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
    };

    private static List<LineupSlot> StandardOrder(out DevelopingPlayer pitcher, bool captainAtLeadoff = false)
    {
        var slots = new List<LineupSlot>(9);
        for (var i = 0; i < 8; i++)
            slots.Add(new LineupSlot(Dp(i + 1, $"野手{i + 1}", captain: captainAtLeadoff && i == 0), EightFieldPos[i]));
        pitcher = Dp(9, "投手", pitcher: true);
        slots.Add(new LineupSlot(pitcher, FieldPosition.Pitcher)); // 9番＝投手（PitcherSlot=8）
        return slots;
    }

    [Fact]
    public void BuildFromLineup_SamePlayerInTwoBattingSlots_Throws()
    {
        var order = StandardOrder(out _);
        order[3] = new LineupSlot(order[5].Player, FieldPosition.ThirdBase);
        Assert.Throws<ArgumentException>(() => RosterTeamBuilder.BuildFromLineup(new LineupSpec(order)));
    }

    [Fact]
    public void BuildFromLineup_StarterAlsoInOrderWithoutTwoWay_Throws()
    {
        var order = StandardOrder(out var pitcher);
        order[8] = new LineupSlot(Dp(10, "DH"), FieldPosition.DesignatedHitter);
        var spec = new LineupSpec(order, DhSlot: 8, StartingPitcher: order[2].Player);
        Assert.Throws<ArgumentException>(() => RosterTeamBuilder.BuildFromLineup(spec));
    }

    [Fact]
    public void BuildFromLineup_NonDh_HonorsOrderPositionsAndSourceId()
    {
        var order = StandardOrder(out _);
        var team = RosterTeamBuilder.BuildFromLineup(new LineupSpec(order));

        Assert.Equal(9, team.BattingOrder.Count);
        Assert.False(team.UsesDh);
        Assert.Equal(8, team.PitcherSlot);
        Assert.Equal(FieldPosition.Pitcher, team.BattingOrder[8].Position);
        Assert.Equal(FieldPosition.Catcher, team.BattingOrder[0].Position);
        // SourceId が投影で伝播（成績帰属の前提）。
        Assert.Equal(1, team.BattingOrder[0].SourceId);
        Assert.Equal(9, team.BattingOrder[8].SourceId);
        // 守備網羅が満たされているので TeamState 構築は例外を出さない。
        _ = new TeamState(team);
    }

    [Fact]
    public void BuildFromLineup_Captain_ProjectedToSameReference()
    {
        var order = StandardOrder(out _, captainAtLeadoff: true);
        var team = RosterTeamBuilder.BuildFromLineup(new LineupSpec(order));
        Assert.NotNull(team.Captain);
        Assert.Same(team.BattingOrder[0], team.Captain); // 在場の主将は打順の同一 Player 参照
    }

    [Fact]
    public void BuildFromLineup_Dh_HonorsDhSlotAndStartingPitcher()
    {
        // 8守備＋DH（3番）。投手は打順外。
        var slots = new List<LineupSlot>(9);
        var posCursor = 0;
        for (var i = 0; i < 9; i++)
        {
            if (i == 3) { slots.Add(new LineupSlot(Dp(100, "DH打者"), FieldPosition.FirstBase)); continue; } // DHの守備位置は表示用
            slots.Add(new LineupSlot(Dp(i + 1, $"野手{i + 1}"), EightFieldPos[posCursor++]));
        }
        var sp = Dp(200, "先発", pitcher: true);
        var team = RosterTeamBuilder.BuildFromLineup(new LineupSpec(slots, DhSlot: 3, StartingPitcher: sp));

        Assert.True(team.UsesDh);
        Assert.Equal(3, team.DhSlot);
        Assert.NotNull(team.StartingPitcher);
        Assert.Equal(200, team.StartingPitcher!.SourceId);
        Assert.Equal(100, team.BattingOrder[3].SourceId); // DHが打順に居る
        _ = new TeamState(team); // 守備網羅（8野手＋先発）で構築成立
    }

    // issue #1245: DH打者は守備位置が投手で投影される（UI は DH 枠に Pitcher を渡す）。DH解除で守備に就くときは
    // 就く位置の適性で守備力を作り直す（投手適性のままにしない）。
    [Theory]
    [InlineData(FieldPosition.LeftField)]
    [InlineData(FieldPosition.Shortstop)]
    [InlineData(FieldPosition.Catcher)]
    public void ReleaseDh_ToField_RebuildsFieldingFromTargetPositionAptitude(FieldPosition target)
    {
        var slots = new List<LineupSlot>(9);
        var posCursor = 0;
        DevelopingPlayer? dh = null;
        for (var i = 0; i < 9; i++)
        {
            if (i == 3)
            {
                dh = Dp(100, "DH打者", pitcher: true);
                dh.SetLevel(AbilityKind.Fielding, 60);
                foreach (var pos in EightFieldPos) dh.SetAptitude(pos, 90);
                dh.SetAptitude(FieldPosition.Pitcher, 10);
                slots.Add(new LineupSlot(dh, FieldPosition.Pitcher)); // UI（ToLineupSpec）と同じ入力
                continue;
            }
            slots.Add(new LineupSlot(Dp(i + 1, $"野手{i + 1}"), EightFieldPos[posCursor++]));
        }
        var sp = Dp(200, "先発", pitcher: true);
        var team = RosterTeamBuilder.BuildFromLineup(new LineupSpec(slots, DhSlot: 3, StartingPitcher: sp));
        var state = new TeamState(team);

        Assert.True(state.ReleaseDh(target));

        var expected = EffectiveFielding.Rank(dh!, target, new Engine.Match.Fielding.FieldingCoefficients());
        var fielder = state.PlayerAtPosition(target)!;
        Assert.Equal(100, fielder.SourceId);
        Assert.Equal(expected, fielder.Fielding);
        Assert.True(expected > EffectiveFielding.Rank(dh!, FieldPosition.Pitcher, new Engine.Match.Fielding.FieldingCoefficients()));
    }

    // #2330 大谷ルール: DH の打順に先発投手その人が入っていれば、打順の DH と先発投手は同じ Player で、
    // TeamState が投手兼DHとして見分ける。
    [Fact]
    public void BuildFromLineup_TwoWay_DhSlotIsTheStartingPitcher()
    {
        var sp = Dp(200, "先発", pitcher: true);
        var slots = new List<LineupSlot>(9);
        var posCursor = 0;
        for (var i = 0; i < 9; i++)
        {
            if (i == 3) { slots.Add(new LineupSlot(sp, FieldPosition.Pitcher)); continue; }
            slots.Add(new LineupSlot(Dp(i + 1, $"野手{i + 1}"), EightFieldPos[posCursor++]));
        }
        var team = RosterTeamBuilder.BuildFromLineup(new LineupSpec(slots, DhSlot: 3, StartingPitcher: sp));

        Assert.Same(team.BattingOrder[3], team.StartingPitcher);
        Assert.Equal(FieldPosition.Pitcher, team.StartingPitcher!.Position);
        var state = new TeamState(team);
        Assert.True(state.IsTwoWay);
    }

    [Fact]
    public void BuildFromLineup_DhWithoutStartingPitcher_Throws()
    {
        var slots = Enumerable.Range(0, 9)
            .Select(i => new LineupSlot(Dp(i + 1, $"P{i}"), i < 8 ? EightFieldPos[i] : FieldPosition.FirstBase))
            .ToList();
        Assert.Throws<ArgumentException>(() => RosterTeamBuilder.BuildFromLineup(new LineupSpec(slots, DhSlot: 0)));
    }

    [Fact]
    public void BuildFromLineup_WrongCount_Throws()
    {
        var slots = new List<LineupSlot> { new(Dp(1, "A"), FieldPosition.Catcher) };
        Assert.Throws<ArgumentException>(() => RosterTeamBuilder.BuildFromLineup(new LineupSpec(slots)));
    }

    // issue #724: スタメン確定の後で背番号を外す・部員から外れると、保存済みのスタメンはもう使えない。
    [Fact]
    public void IsStillRegistrable_TrueWhenEveryoneIsStillBenchIn()
    {
        var order = StandardOrder(out _);
        var reserve = Dp(12, "控え");
        var spec = new LineupSpec(order, Reserves: new List<DevelopingPlayer> { reserve });
        var active = order.Select(s => s.Player).Append(reserve).ToList();
        Assert.True(RosterTeamBuilder.IsStillRegistrable(spec, active));
    }

    [Fact]
    public void IsStillRegistrable_FalseAfterNumberIsRemoved()
    {
        var order = StandardOrder(out _);
        var reserve = Dp(12, "控え");
        var spec = new LineupSpec(order, Reserves: new List<DevelopingPlayer> { reserve });
        var active = order.Select(s => s.Player).Append(reserve).ToList();

        reserve.UniformNumber = 0;   // メンバー設定でベンチ外へ
        Assert.False(RosterTeamBuilder.IsStillRegistrable(spec, active));
        Assert.Throws<ArgumentException>(() => RosterTeamBuilder.BuildFromLineup(spec));   // 使うと例外になる組み合わせ
    }

    // 練習試合のBチーム（issue #3662）: 背番号の無い部員も、決めたとおりの打順・守備位置・控えで出られる。
    [Fact]
    public void UnregisteredPlayers_CanPlay_WhenTheSpecAllowsThem()
    {
        var order = StandardOrder(out _);
        order[2] = order[2] with { Player = Dp(30, "ベンチ外の先発", number: 0) };
        var reserve = Dp(31, "ベンチ外の控え", number: 0);
        var spec = new LineupSpec(order, Reserves: new List<DevelopingPlayer> { reserve }) { AllowsUnregistered = true };
        var active = order.Select(s => s.Player).Append(reserve).ToList();

        Assert.True(RosterTeamBuilder.IsStillRegistrable(spec, active));
        var team = RosterTeamBuilder.BuildFromLineup(spec);
        Assert.Equal(30, team.BattingOrder[2].SourceId);
        Assert.Equal(order[2].Position, team.BattingOrder[2].Position);
        Assert.Equal(31, Assert.Single(team.Reserves).SourceId);

        Assert.False(RosterTeamBuilder.IsStillRegistrable(spec, active.Skip(1)));   // 引退・卒業した選手が居れば使わない
        Assert.False(RosterTeamBuilder.IsStillRegistrable(spec with { AllowsUnregistered = false }, active));
    }

    [Fact]
    public void IsStillRegistrable_FalseWhenAPlayerLeftTheClub()
    {
        var order = StandardOrder(out _);
        var spec = new LineupSpec(order);
        var active = order.Select(s => s.Player).Skip(1).ToList();   // 1番打者が引退・卒業
        Assert.False(RosterTeamBuilder.IsStillRegistrable(spec, active));
    }

    [Fact]
    public void BuildFromLineup_BenchOutInBattingOrder_Throws()
    {
        var order = StandardOrder(out _);
        // 3番をベンチ外（背番号0）の選手に差し替える。
        order[2] = order[2] with { Player = Dp(30, "ベンチ外", number: 0) };
        var ex = Assert.Throws<ArgumentException>(() => RosterTeamBuilder.BuildFromLineup(new LineupSpec(order)));
        Assert.Contains("ベンチ外", ex.Message);
    }

    [Fact]
    public void BuildFromLineup_BenchOutOnReserves_Throws()
    {
        var order = StandardOrder(out _);
        Assert.Throws<ArgumentException>(() => RosterTeamBuilder.BuildFromLineup(
            new LineupSpec(order, Reserves: new List<DevelopingPlayer> { Dp(31, "控え外", number: 0) })));
        Assert.Throws<ArgumentException>(() => RosterTeamBuilder.BuildFromLineup(
            new LineupSpec(order, Reserves: new List<DevelopingPlayer> { Dp(32, "投手外", pitcher: true, number: 0) })));
    }

    [Fact]
    public void BuildFromLineup_BenchOutStartingPitcher_Throws()
    {
        // DH制：先発投手だけベンチ外。
        var slots = new List<LineupSlot>(9);
        var posCursor = 0;
        for (var i = 0; i < 9; i++)
        {
            if (i == 3) { slots.Add(new LineupSlot(Dp(10, "DH打者"), FieldPosition.FirstBase)); continue; }
            slots.Add(new LineupSlot(Dp(i + 1, $"野手{i + 1}"), EightFieldPos[posCursor++]));
        }
        var sp = Dp(33, "先発", pitcher: true, number: 0);
        Assert.Throws<ArgumentException>(() => RosterTeamBuilder.BuildFromLineup(
            new LineupSpec(slots, DhSlot: 3, StartingPitcher: sp)));
    }

    [Fact]
    public void BuildFromLineup_AllBenchEntered_Succeeds()
    {
        var order = StandardOrder(out _);
        var team = RosterTeamBuilder.BuildFromLineup(new LineupSpec(
            order,
            Reserves: new List<DevelopingPlayer> { Dp(11, "控え投手", pitcher: true), Dp(12, "控え野手") }));
        Assert.Equal(2, team.Reserves.Count);   // 控えは1本の名簿（投手・野手を分けない, issue #381）
    }

    [Fact]
    public void BuildFromLineup_DuplicatePosition_Throws()
    {
        var order = StandardOrder(out _);
        // 2番の守備位置を捕手に変えて重複させる（捕手が2人・守備網羅が崩れる）。
        order[1] = order[1] with { Position = FieldPosition.Catcher };
        Assert.Throws<ArgumentException>(() => RosterTeamBuilder.BuildFromLineup(new LineupSpec(order)));
    }
}

/// <summary>issue #667: 登録メンバーだけで20人を組む <see cref="RosterTeamBuilder.BuildRegistered"/>。</summary>
public sealed class BuildRegisteredTests
{
    private static List<DevelopingPlayer> Roster(int total, int benchIn, bool personalityByBench = false)
    {
        var list = new List<DevelopingPlayer>();
        for (var i = 1; i <= total; i++)
        {
            var p = new DevelopingPlayer
            {
                Id = i, Name = $"部員{i}", Grade = 1 + i % 3,
                UniformNumber = i <= benchIn ? i : 0,
                Leadership = personalityByBench ? (i <= benchIn ? 40 : 90) : 50,
                Selflessness = personalityByBench ? (i <= benchIn ? 60 : 10) : 50,
            };
            PitcherRoleResolver.SeedAptitudeForRole(p, pitcher: i % 5 == 0);
            list.Add(p);
        }
        return list;
    }

    [Fact]
    public void BenchOutNeverAppears_AndAllBenchInAreListed()
    {
        var team = RosterTeamBuilder.BuildRegistered(Roster(total: 40, benchIn: 20), "自校");

        var all = team.BattingOrder.Concat(team.Reserves).ToList();
        Assert.Equal(20, all.Count);
        Assert.DoesNotContain(all, p => p.UniformNumber < 1);
        Assert.Equal(20, all.Select(p => p.UniformNumber).Distinct().Count());
    }

    [Fact]
    public void BenchOutCaptain_IsNotCaptain_AndBenchInCaptain_Is()
    {
        var outRoster = Roster(total: 40, benchIn: 20);
        outRoster[30].IsCaptain = true;   // 背番号0
        Assert.Null(RosterTeamBuilder.BuildRegistered(outRoster, "自校").Captain);

        var inRoster = Roster(total: 40, benchIn: 20);
        inRoster[3].IsCaptain = true;
        Assert.NotNull(RosterTeamBuilder.BuildRegistered(inRoster, "自校").Captain);
    }

    /// <summary>issue #2960: 未確定（BuildRegistered）と確定（BuildFromLineup）で、結束の計算対象（20人）が同じ＝同じ値。</summary>
    [Fact]
    public void Cohesion_UnsetAndConfirmedLineup_AreEqual()
    {
        // ベンチ入りは中庸、ベンチ外は統率が高く献身が低い（旧経路＝全員から能力順に選ぶと混ざって値がずれる）。
        var roster = Roster(total: 40, benchIn: 20, personalityByBench: true);
        var c = new CohesionCoefficients();

        var unset = RosterTeamBuilder.BuildRegistered(roster, "自校");
        Assert.Equal(20, unset.BattingOrder.Concat(unset.Reserves).Count());

        // 未確定の並びをそのままスタメンとして確定したチーム（打順9人＋控えは残りのベンチ入り）。
        var byId = roster.ToDictionary(p => p.Id);
        var slots = unset.BattingOrder.Select(p => new LineupSlot(byId[p.SourceId!.Value], p.Position)).ToList();
        var reserves = unset.Reserves.Select(p => byId[p.SourceId!.Value]).ToList();
        var confirmed = RosterTeamBuilder.BuildFromLineup(
            new LineupSpec(slots, unset.PitcherSlot, Reserves: reserves, Name: "自校"));

        Assert.Equal(Cohesion.ForTeam(confirmed, c), Cohesion.ForTeam(unset, c), 9);
    }

    [Fact]
    public void FewerThanNineBenchIn_FallsBackToWholeRoster()
    {
        var team = RosterTeamBuilder.BuildRegistered(Roster(total: 30, benchIn: 5), "自校");
        Assert.Equal(9, team.BattingOrder.Count);   // 組めないまま落ちない
    }
}
