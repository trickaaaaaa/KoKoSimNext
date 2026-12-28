using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 背番号割当（設計書06 §3.3b）の検証。自動割当が総合力上位20名へ一意な1〜20を振ること、
/// 自由割当が重複を退避すること、範囲ガード、決定論（同一ロスターで同結果）を確認する。
/// </summary>
public sealed class UniformNumberAssignerTests
{
    // 中核能力を一律 level で埋めた選手（AverageLevel を制御して順位を作る）。
    private static DevelopingPlayer Guy(string name, int level, bool pitcher = false)
    {
        var p = new DevelopingPlayer { Name = name };
        PitcherRoleResolver.SeedAptitudeForRole(p, pitcher);
        foreach (var k in AbilityKinds.All) { p.SetCap(k, 99); p.SetLevel(k, level); }
        return p;
    }

    // level 降順のロスター（25名）。index0 が最強。
    private static List<DevelopingPlayer> Roster(int count = 25)
        => Enumerable.Range(0, count).Select(i => Guy($"P{i:00}", 90 - i)).ToList();

    [Fact]
    public void AutoAssign_gives_unique_1to20_to_top20_and_zero_to_rest()
    {
        var roster = Roster(25);

        UniformNumberAssigner.AutoAssign(roster);

        // 上位20名（level 90..71）に 1..20 が昇順で付く（index順＝level降順）。
        for (var i = 0; i < 20; i++)
            Assert.Equal(i + 1, roster[i].UniformNumber);
        // 残り5名はベンチ外。
        for (var i = 20; i < 25; i++)
            Assert.Equal(0, roster[i].UniformNumber);

        Assert.True(UniformNumberAssigner.Validate(roster));
        // 1..20 が過不足なく一意に存在する。
        var assigned = roster.Select(p => p.UniformNumber).Where(n => n != 0).OrderBy(n => n);
        Assert.Equal(Enumerable.Range(1, 20), assigned);
    }

    [Fact]
    public void AutoAssign_gives_number_one_to_best_pitcher_not_best_overall()
    {
        // 総合力1位（P00）より、総合力の低い選手（P05）の方が投手能力が高い。背番号1＝試合で先発する投手なので、
        // 1番は投手能力の最上位（P05）へ。残りは従来どおり総合力順で2番から詰める。
        var roster = Roster(12);
        foreach (var k in new[] { AbilityKind.Velocity, AbilityKind.Control, AbilityKind.Stamina, AbilityKind.PitchRank })
            roster[5].SetLevel(k, 99);
        Assert.True(roster[0].AverageLevel() > roster[5].AverageLevel());

        UniformNumberAssigner.AutoAssign(roster);

        Assert.Equal(1, roster[5].UniformNumber);
        var others = roster.Where((_, i) => i != 5).Select(p => p.UniformNumber).ToList();
        Assert.Equal(Enumerable.Range(2, 11), others);   // 総合力順（index順）に 2..12
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void AutoAssign_ties_keep_roster_order_deterministically()
    {
        // 全員同 level（同点）。安定ソートで元の順＝index順に 1..20 が付く。
        var roster = Enumerable.Range(0, 22).Select(i => Guy($"P{i:00}", 50)).ToList();

        UniformNumberAssigner.AutoAssign(roster);

        for (var i = 0; i < 20; i++)
            Assert.Equal(i + 1, roster[i].UniformNumber);
        Assert.Equal(0, roster[20].UniformNumber);
        Assert.Equal(0, roster[21].UniformNumber);
    }

    // 全守備位置の適性を50（中庸）にそろえ、指定位置だけ本職（90）にする。
    private static void MakeNaturalAt(DevelopingPlayer p, FieldPosition pos)
    {
        foreach (var f in new[] { FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
                     FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField,
                     FieldPosition.CenterField, FieldPosition.RightField })
            p.SetAptitude(f, 50);
        p.SetAptitude(pos, 90);
    }

    [Fact]
    public void AutoAssign_puts_the_top8_into_the_numbers_that_maximize_fielding()
    {
        // 総合順 P00(=1番) / P01..P08 が 2〜9番の8人。P01 は遊撃が本職（既定なら2番＝捕手になる）。
        var roster = Roster(12);
        MakeNaturalAt(roster[1], FieldPosition.Shortstop);

        UniformNumberAssigner.AutoAssign(roster);

        Assert.Equal(6, roster[1].UniformNumber);   // 遊撃＝背番号6
        // 2〜9番に入る顔ぶれは総合の上位8人のまま。
        var field = roster.Where(p => p.UniformNumber is >= 2 and <= 9).Select(p => p.Name).OrderBy(n => n).ToList();
        Assert.Equal(Enumerable.Range(1, 8).Select(i => $"P{i:00}"), field);
        // 10番以降は総合順のまま。
        Assert.Equal(10, roster[9].UniformNumber);
        Assert.Equal(11, roster[10].UniformNumber);
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void AutoAssign_with_equal_aptitudes_keeps_the_overall_order_for_2_to_9()
    {
        var roster = Roster(12);
        UniformNumberAssigner.AutoAssign(roster);
        for (var i = 1; i <= 8; i++) Assert.Equal(i + 1, roster[i].UniformNumber);
    }

    [Fact]
    public void FillVacancies_gives_vacant_field_numbers_to_best_fielder_for_that_position()
    {
        var roster = Roster(14);
        UniformNumberAssigner.AutoAssign(roster);   // 1〜14
        // 6番（遊撃）と 3番（一塁）が空く。ベンチ外へ戻した2人に加え、控えに遊撃の本職を作る。
        var bench = Enumerable.Range(0, 3).Select(i => Guy($"B{i}", 40 - i)).ToList();
        MakeNaturalAt(bench[2], FieldPosition.Shortstop);   // 総合は最下位だが遊撃が本職
        MakeNaturalAt(bench[0], FieldPosition.FirstBase);
        foreach (var b in bench) b.SetLevel(AbilityKind.Fielding, 80);   // 守備力は同程度＝適性の差で決まる
        roster.AddRange(bench);
        var sixth = roster.First(p => p.UniformNumber == 6);
        var third = roster.First(p => p.UniformNumber == 3);
        sixth.UniformNumber = 0; third.UniformNumber = 0;
        // ベンチ外は sixth/third/B0/B1/B2。sixth/third は適性50なので遊撃・一塁の本職(B2/B0)が勝つ。

        UniformNumberAssigner.FillVacancies(roster);

        Assert.Equal(6, bench[2].UniformNumber);
        Assert.Equal(3, bench[0].UniformNumber);   // 一塁＝背番号3
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void FillVacancies_ties_go_to_roster_order_and_leave_assigned_numbers_alone()
    {
        var roster = Roster(12);
        UniformNumberAssigner.AutoAssign(roster);
        var keepers = roster.Where(p => p.UniformNumber is not (5 or 12)).ToDictionary(p => p, p => p.UniformNumber);
        var a = Guy("X1", 60); var b = Guy("X2", 60);   // 適性も総合も同じ
        roster.Add(a); roster.Add(b);
        roster.First(p => p.UniformNumber == 5).UniformNumber = 0;
        roster.First(p => p.UniformNumber == 12).UniformNumber = 0;
        var wasFive = roster.First(p => p.UniformNumber == 0 && p != a && p != b);

        UniformNumberAssigner.FillVacancies(roster);

        // 5番は同点なら元のロスター順で先に居る選手（wasFive）。
        Assert.Equal(5, wasFive.UniformNumber);
        foreach (var kv in keepers) Assert.Equal(kv.Value, kv.Key.UniformNumber);
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void Assign_evicts_the_previous_holder_of_the_same_number()
    {
        var roster = Roster(25);
        UniformNumberAssigner.AutoAssign(roster);
        var holder = roster[0];         // 現在の背番号1
        var challenger = roster[24];    // 現在のベンチ外
        Assert.Equal(1, holder.UniformNumber);
        Assert.Equal(0, challenger.UniformNumber);

        UniformNumberAssigner.Assign(roster, challenger, 1);

        Assert.Equal(1, challenger.UniformNumber);
        Assert.Equal(0, holder.UniformNumber);           // 前の1番はベンチ外へ退避
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void Assign_releases_players_own_previous_number()
    {
        var roster = Roster(25);
        UniformNumberAssigner.AutoAssign(roster);
        var player = roster[4];         // 現在の背番号5
        Assert.Equal(5, player.UniformNumber);

        // ベンチ外の背番号22...は無いので、いったん空いている番号を作る: 20番を別選手からClearして空ける。
        UniformNumberAssigner.Clear(roster[19]);          // 20番を解放
        UniformNumberAssigner.Assign(roster, player, 20);

        Assert.Equal(20, player.UniformNumber);
        // 元の5番は誰も持っていない（player が手放した）。
        Assert.DoesNotContain(roster, p => p.UniformNumber == 5);
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void Place_swaps_with_the_holder_of_the_target_number()
    {
        var roster = Roster(25);
        UniformNumberAssigner.AutoAssign(roster);
        var p = roster[4];   // 背番号5
        var q = roster[5];   // 背番号6
        Assert.Equal(5, p.UniformNumber);
        Assert.Equal(6, q.UniformNumber);

        UniformNumberAssigner.Place(roster, p, 6);

        Assert.Equal(6, p.UniformNumber);
        Assert.Equal(5, q.UniformNumber);   // 元6番は p の元5番へ交換（退避でなく入替）
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void Place_into_empty_number_moves_and_vacates_old()
    {
        var roster = Roster(25);
        UniformNumberAssigner.AutoAssign(roster);
        var p = roster[4];   // 背番号5
        UniformNumberAssigner.Clear(roster[14]);   // 15番を空ける

        UniformNumberAssigner.Place(roster, p, 15);

        Assert.Equal(15, p.UniformNumber);
        Assert.DoesNotContain(roster, x => x.UniformNumber == 5);   // 元5番は空く
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void SwapPlayers_exchanges_numbers_including_bench_out()
    {
        var roster = Roster(25);
        UniformNumberAssigner.AutoAssign(roster);
        var starter = roster[0];     // 背番号1
        var benchOut = roster[24];   // ベンチ外0
        Assert.Equal(1, starter.UniformNumber);
        Assert.Equal(0, benchOut.UniformNumber);

        UniformNumberAssigner.SwapPlayers(starter, benchOut);

        Assert.Equal(0, starter.UniformNumber);
        Assert.Equal(1, benchOut.UniformNumber);
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void Clear_sets_bench_out()
    {
        var roster = Roster(25);
        UniformNumberAssigner.AutoAssign(roster);
        var player = roster[3];
        Assert.NotEqual(0, player.UniformNumber);

        UniformNumberAssigner.Clear(player);

        Assert.Equal(0, player.UniformNumber);
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(21)]
    public void Assign_out_of_range_throws(int number)
    {
        var roster = Roster(25);
        Assert.Throws<ArgumentOutOfRangeException>(() => UniformNumberAssigner.Assign(roster, roster[0], number));
    }

    [Fact]
    public void Validate_detects_duplicate_numbers()
    {
        var roster = Roster(3);
        roster[0].UniformNumber = 7;
        roster[1].UniformNumber = 7;   // 重複
        roster[2].UniformNumber = 0;

        Assert.False(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void AutoAssign_is_deterministic_across_equal_rosters()
    {
        var a = Roster(25);
        var b = Roster(25);

        UniformNumberAssigner.AutoAssign(a);
        UniformNumberAssigner.AutoAssign(b);

        Assert.Equal(a.Select(p => p.UniformNumber), b.Select(p => p.UniformNumber));
    }

    [Fact]
    public void FillVacancies_FillsGapsWithBenchOutPlayersByLevelDescending_KeepsExistingAssignments()
    {
        var roster = Roster(25);
        UniformNumberAssigner.AutoAssign(roster);
        // 上位20名(index0..19)が1..20、下位5名(index20..24)がベンチ外。
        // 3つの穴を作る: 1番・10番・20番を持つ選手をベンチ外へ退避。
        UniformNumberAssigner.Clear(roster[0]);    // 1番が空く
        UniformNumberAssigner.Clear(roster[9]);    // 10番が空く
        UniformNumberAssigner.Clear(roster[19]);   // 20番が空く
        // ベンチ外は roster[0], roster[9], roster[19]（元1,10,20番）と roster[20..24]（level 70..66）。
        // level降順: roster[0](90) > roster[9](81) > roster[19](71) > roster[20](70) > ... > roster[24](66)。

        UniformNumberAssigner.FillVacancies(roster);

        // 空いた3枠(1,10,20)を level 上位3名で埋める＝小さい番号から強い順。
        Assert.Equal(1, roster[0].UniformNumber);
        Assert.Equal(10, roster[9].UniformNumber);
        Assert.Equal(20, roster[19].UniformNumber);
        // 既存の他の割当(2..9, 11..19)は一切変わっていない。
        for (var i = 1; i < 9; i++) Assert.Equal(i + 1, roster[i].UniformNumber);
        for (var i = 10; i < 19; i++) Assert.Equal(i + 1, roster[i].UniformNumber);
        // 埋めきれなかった下位2名(roster[23], roster[24])はベンチ外のまま。
        Assert.Equal(0, roster[23].UniformNumber);
        Assert.Equal(0, roster[24].UniformNumber);
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void FillVacancies_StopsWhenBenchOutIsExhausted_LeavesRemainingSlotsVacant()
    {
        // 空き番号は 2 つ（6 と 16）だが、ベンチ外の候補は1名だけ（16番の選手は部を去った）。
        var roster = Roster(20);
        UniformNumberAssigner.AutoAssign(roster);
        roster.RemoveAt(15);                      // 16番が空く（候補にはならない）
        UniformNumberAssigner.Clear(roster[5]);   // 6番が空く＝候補はこの1名だけ

        UniformNumberAssigner.FillVacancies(roster);

        // 候補が尽きた時点で止まる＝空き番号が余っても例外にならず、全員に重複なく番号がある。
        Assert.DoesNotContain(roster, p => p.UniformNumber == 0);
        Assert.Equal(6, roster[5].UniformNumber);   // 若い空き番号から埋まり、16番は余ったまま
        Assert.DoesNotContain(roster, p => p.UniformNumber == 16);
        Assert.Equal(roster.Count, roster.Select(p => p.UniformNumber).Distinct().Count());
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void FillVacancies_TiesKeepRosterOrderDeterministically()
    {
        // 18人に既存番号1..18を割当済み。残り4人は同levelでベンチ外。空き番号は19,20の2つだけ。
        var roster = new List<DevelopingPlayer>();
        for (var i = 0; i < 18; i++)
        {
            var p = Guy($"A{i:00}", 80);
            p.UniformNumber = i + 1;
            roster.Add(p);
        }
        for (var i = 0; i < 4; i++)
            roster.Add(Guy($"B{i:00}", 50));   // 同level・ベンチ外(既定0)

        UniformNumberAssigner.FillVacancies(roster);

        // 空き番号は19,20の2つ。同点は元のロスター順＝先頭2名(B00,B01)が小さい番号から埋める。
        Assert.Equal(19, roster[18].UniformNumber);
        Assert.Equal(20, roster[19].UniformNumber);
        Assert.Equal(0, roster[20].UniformNumber);
        Assert.Equal(0, roster[21].UniformNumber);
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void FillVacancies_NoVacancies_ChangesNothing()
    {
        var roster = Roster(20);
        UniformNumberAssigner.AutoAssign(roster);
        var before = roster.Select(p => p.UniformNumber).ToList();

        UniformNumberAssigner.FillVacancies(roster);

        Assert.Equal(before, roster.Select(p => p.UniformNumber));
    }

    [Fact]
    public void FillVacancies_NoBenchOutPlayers_ChangesNothing()
    {
        var roster = Roster(15);
        UniformNumberAssigner.AutoAssign(roster);   // 15人全員に1..15が付き、ベンチ外はいない
        var before = roster.Select(p => p.UniformNumber).ToList();

        UniformNumberAssigner.FillVacancies(roster);

        Assert.Equal(before, roster.Select(p => p.UniformNumber));
    }

    private static List<DevelopingPlayer> AceRetiredRoster(out DevelopingPlayer outfielder, out DevelopingPlayer juniorPitcher)
    {
        var roster = new List<DevelopingPlayer>();
        outfielder = Guy("OF", 60);          // ベンチ外で総合力最上位の野手
        juniorPitcher = Guy("P2", 40, pitcher: true);
        foreach (var k in new[] { AbilityKind.Velocity, AbilityKind.Control, AbilityKind.Stamina })
            juniorPitcher.SetLevel(k, 99);
        roster.Add(outfielder);
        roster.Add(juniorPitcher);
        juniorPitcher.UniformNumber = 12;
        for (var i = 0; i < 8; i++)
        {
            var p = Guy($"F{i}", 50);
            p.UniformNumber = i + 2;
            roster.Add(p);
        }
        return roster;
    }

    [Fact]
    public void FillVacancies_NewTeam_PromotesBestPitcherIncludingBenchNumbers()
    {
        var roster = AceRetiredRoster(out var of, out var pitcher);

        UniformNumberAssigner.FillVacancies(roster, promoteAceFromBench: true);

        Assert.Equal(1, pitcher.UniformNumber);
        Assert.NotEqual(1, of.UniformNumber);
        Assert.NotEqual(0, of.UniformNumber);   // 空いた12番へ詰まる
        Assert.True(UniformNumberAssigner.Validate(roster));
    }

    [Fact]
    public void FillVacancies_Default_GivesOneToBestPitcherAmongBenchOutOnly()
    {
        var roster = AceRetiredRoster(out var of, out var pitcher);

        UniformNumberAssigner.FillVacancies(roster);

        Assert.Equal(12, pitcher.UniformNumber);   // 付けた番号は動かさない
        Assert.Equal(1, of.UniformNumber);         // ベンチ外に投手が居ないので野手に付く
    }

    // 投手総合の数字だけなら野手のほうが高くても、投手と判定される選手を先に選ぶ（issue #2961 オーナー決定「投手らしい選手から選ぶ」）。
    [Fact]
    public void FillVacancies_NewTeam_PrefersPitcherRoleOverHigherCompositeFielder()
    {
        var ace = Guy("万能の野手", 80);
        var pitcher = Guy("控え投手", 50, pitcher: true);
        ace.UniformNumber = 8;
        pitcher.UniformNumber = 11;
        var roster = new List<DevelopingPlayer> { ace, pitcher, Guy("ベンチ外", 70) };

        UniformNumberAssigner.FillVacancies(roster, promoteAceFromBench: true);

        Assert.Equal(1, pitcher.UniformNumber);
        Assert.Equal(8, ace.UniformNumber);
        Assert.Equal(2, roster[2].UniformNumber);
    }

    [Fact]
    public void FillVacancies_Default_PicksPitcherFromBenchOut()
    {
        var fielder = Guy("野手", 80);
        var pitcher = Guy("投手", 50, pitcher: true);
        var roster = new List<DevelopingPlayer> { fielder, pitcher };

        UniformNumberAssigner.FillVacancies(roster);

        Assert.Equal(1, pitcher.UniformNumber);
        Assert.Equal(2, fielder.UniformNumber);
    }

    // 同点は元のロスター順（乱数なし）。並びを逆にすると、先頭に来た方が選ばれる。
    [Fact]
    public void FillVacancies_NumberOneTie_GoesToEarlierInRoster()
    {
        foreach (var reversed in new[] { false, true })
        {
            var roster = new List<DevelopingPlayer> { Guy("甲", 50, pitcher: true), Guy("乙", 50, pitcher: true) };
            roster[0].UniformNumber = 11;
            roster[1].UniformNumber = 12;
            if (reversed) roster.Reverse();

            UniformNumberAssigner.FillVacancies(roster, promoteAceFromBench: true);

            Assert.Equal(1, roster[0].UniformNumber);
            Assert.NotEqual(1, roster[1].UniformNumber);
        }
    }

    // 1番が空いていなければ、新チーム発足でも付いている番号は動かさない。
    [Fact]
    public void FillVacancies_NewTeam_KeepsExistingNumberOne()
    {
        var roster = AceRetiredRoster(out var of, out var pitcher);
        roster[2].UniformNumber = 1;   // もともと2番の野手をプレイヤーが1番にしている

        UniformNumberAssigner.FillVacancies(roster, promoteAceFromBench: true);

        Assert.Equal(1, roster[2].UniformNumber);
        Assert.Equal(12, pitcher.UniformNumber);
        Assert.Equal(2, of.UniformNumber);
    }
}
