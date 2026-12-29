using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Stats;
using Xunit;

namespace KokoSim.Engine.Tests.Stats;

/// <summary>公式戦の出場のしかた（打順・入り方・就いた位置）。issue #3454。</summary>
public sealed class GameAppearanceTests
{
    private const FieldPosition P = FieldPosition.Pitcher;
    private const FieldPosition Cf = FieldPosition.CenterField;
    private const FieldPosition Ss = FieldPosition.Shortstop;
    private const FieldPosition Third = FieldPosition.ThirdBase;
    private const FieldPosition Dh = FieldPosition.DesignatedHitter;

    private static MatchRecordBatter Bat(int order, string name, FieldPosition pos, BoxEntry entry = BoxEntry.Starter,
        params FieldPosition[] positions)
        => new(order, pos, entry, positions, name, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    private static MatchRecordPitcher Pit(string name, int outs = 3) => new(name, outs, 10, 1, 1, 0, 0);

    private static MatchRecordSide Side(MatchRecordBatter[] batting, MatchRecordPitcher[] pitching, params MatchRecordPaRow[] pas)
        => new(0, 0, 0, Array.Empty<int>(), batting, pitching, pas);

    private static void Expect(MatchRecordSide side, string name, int order, AppearanceEntry entry, params FieldPosition[] positions)
    {
        var a = GameAppearance.Find(side, name);
        Assert.NotNull(a);
        Assert.Equal(order, a!.Order);
        Assert.Equal(entry, a.Entry);
        Assert.Equal(positions, a.Positions);
    }

    [Fact]
    public void Starters_FirstOfTheirSlot()
    {
        var side = Side(
            new[] { Bat(5, "中堅", Cf, BoxEntry.Starter, Cf), Bat(9, "先発", P, BoxEntry.Starter, P) },
            new[] { Pit("先発", 27) });
        Expect(side, "中堅", 5, AppearanceEntry.Starter, Cf);
        Expect(side, "先発", 9, AppearanceEntry.Starter, P);
    }

    [Fact]
    public void Starter_KeepsStarter_WhenMovingBetweenMoundAndField()
    {
        // 野手で先発して途中から投げる（中→投）、投手で先発して野手へ回る（投→中）。どちらも途中出場ではない
        var side = Side(
            new[] { Bat(4, "二刀流", Cf, BoxEntry.Starter, Cf, P), Bat(9, "先発", P, BoxEntry.Starter, P, Cf) },
            new[] { Pit("先発", 15), Pit("二刀流", 12) });
        Expect(side, "二刀流", 4, AppearanceEntry.Starter, Cf, P);
        Expect(side, "先発", 9, AppearanceEntry.Starter, P, Cf);
    }

    [Fact]
    public void Relief_IsReadFromSlotAndOutingOrder_BecauseTheRowSaysStarter()
    {
        var side = Side(
            new[]
            {
                Bat(9, "先発", P, BoxEntry.Starter, P),
                Bat(9, "救援", P),                              // 並びを持たない行
                Bat(9, "投遊", P, BoxEntry.DefensiveSub, P, Ss),
            },
            new[] { Pit("先発", 9), Pit("救援", 9), Pit("投遊", 6) });
        Expect(side, "救援", 9, AppearanceEntry.Relief, P);
        Expect(side, "投遊", 9, AppearanceEntry.Relief, P, Ss);
    }

    [Fact]
    public void Relief_WithDesignatedHitter_HasNoOrder()
    {
        var side = Side(
            new[] { Bat(4, "指名", Dh, BoxEntry.Starter, Dh) },
            new[] { Pit("先発", 18), Pit("救援", 9) });
        Expect(side, "先発", 0, AppearanceEntry.Starter, P);
        Expect(side, "救援", 0, AppearanceEntry.Relief, P);
        Assert.Null(GameAppearance.Find(side, "救援")!.Batting);
    }

    /// <summary>DHのある試合の先発投手が、DH解除で途中から打順に入る（枠の2人目）。途中出場ではない。</summary>
    [Theory]
    [InlineData(BoxEntry.DefensiveSub)]
    [InlineData(BoxEntry.PinchHit)]
    public void StartingPitcher_WhoEntersTheOrderAfterTheDhIsLost_IsStillAStarter(BoxEntry entry)
    {
        var side = Side(
            new[] { Bat(4, "指名", Dh, BoxEntry.Starter, Dh), Bat(4, "先発", P, entry, P) },
            new[] { Pit("先発", 27) });
        Expect(side, "先発", 4, AppearanceEntry.Starter, P);
    }

    [Fact]
    public void PinchHitter_WithAndWithoutTakingTheField()
    {
        var side = Side(
            new[]
            {
                Bat(6, "先発", Third, BoxEntry.Starter, Third),
                Bat(6, "代打のみ", Third, BoxEntry.PinchHit),
                Bat(6, "代打から三塁", Third, BoxEntry.PinchHit, Third),
            },
            Array.Empty<MatchRecordPitcher>());
        Expect(side, "代打のみ", 6, AppearanceEntry.PinchHit);
        Expect(side, "代打から三塁", 6, AppearanceEntry.PinchHit, Third);
    }

    [Fact]
    public void PinchHitter_WhoThenPitches_StaysPinchHitter()
    {
        var side = Side(
            new[] { Bat(9, "先発", P, BoxEntry.Starter, P), Bat(9, "代打", P, BoxEntry.PinchHit, P) },
            new[] { Pit("先発", 18), Pit("代打", 9) });
        Expect(side, "代打", 9, AppearanceEntry.PinchHit, P);
    }

    [Fact]
    public void PinchRunner_AndDefensiveSubstitute()
    {
        var side = Side(
            new[]
            {
                Bat(2, "先発", Ss, BoxEntry.Starter, Ss),
                Bat(2, "代走", Ss, BoxEntry.PinchRun),
                Bat(2, "守備", Ss, BoxEntry.DefensiveSub, Ss, Third),
            },
            Array.Empty<MatchRecordPitcher>());
        Expect(side, "代走", 2, AppearanceEntry.PinchRun);
        Expect(side, "守備", 2, AppearanceEntry.Defense, Ss, Third);
    }

    [Fact]
    public void FielderWhoLaterPitches_AfterComingInOnDefense_IsDefense()
    {
        var side = Side(
            new[] { Bat(8, "先発", Cf, BoxEntry.Starter, Cf), Bat(8, "守備から登板", Cf, BoxEntry.DefensiveSub, Cf, P) },
            new[] { Pit("他", 18), Pit("守備から登板", 9) });
        Expect(side, "守備から登板", 8, AppearanceEntry.Defense, Cf, P);
    }

    [Fact]
    public void CarriesPlateAppearancesAndEveryOuting()
    {
        var cells = new List<MatchRecordPa> { new(1, PlateAppearanceResult.Single, false, false, false) };
        var side = Side(
            new[] { Bat(1, "投手", P, BoxEntry.Starter, P, Cf, P) },
            new[] { Pit("投手", 15), Pit("別", 3), Pit("投手", 9) },
            new MatchRecordPaRow(1, "投手", cells), new MatchRecordPaRow(2, "別", Array.Empty<MatchRecordPa>()));
        var a = GameAppearance.Find(side, "投手")!;
        Assert.Same(cells, a.PlateAppearances);
        Assert.Equal(new[] { 15, 9 }, new[] { a.Pitching[0].Outs, a.Pitching[1].Outs });
        Assert.Equal(AppearanceEntry.Starter, a.Entry);
    }

    [Fact]
    public void ReadsTheManagersSide_AndIsNullWhenAbsentOrWithoutDetail()
    {
        var own = Side(new[] { Bat(1, "自校", Cf, BoxEntry.Starter, Cf) }, Array.Empty<MatchRecordPitcher>());
        var opp = Side(new[] { Bat(1, "相手", Ss, BoxEntry.Starter, Ss) }, Array.Empty<MatchRecordPitcher>());
        var asHome = new MatchRecord { ManagerIsAway = false, Away = opp, Home = own };
        var asAway = new MatchRecord { ManagerIsAway = true, Away = own, Home = opp };
        Assert.NotNull(GameAppearance.Find(asHome, "自校"));
        Assert.NotNull(GameAppearance.Find(asAway, "自校"));
        Assert.Null(GameAppearance.Find(asHome, "相手"));
        Assert.Null(GameAppearance.Find(new MatchRecord(), "自校"));
    }

    /// <summary>実際に解いた試合の記録で成り立つこと: 先発は打順の9人＋（DHなら）先発投手、2番手以降の投手は先発かリリーフか守備・代打から。</summary>
    [Fact]
    public void RealGames_ClassifyEveryoneInTheBox()
    {
        var reliefs = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var away = StrengthTeamFactory.Create(52, "先攻校", rng);
            var home = StrengthTeamFactory.Create(48, "後攻校", rng);
            var rec = MatchRecordFactory.From(GameEngine.Play(away, home, new GameContext(), rng), new MatchRecord());
            foreach (var side in new[] { rec.Away!, rec.Home! })
            {
                var starters = 0;
                foreach (var b in side.Batting)
                {
                    var a = GameAppearance.Find(side, b.Name)!;
                    Assert.InRange(a.Order, 1, 9);
                    if (a.Entry == AppearanceEntry.Starter) starters++;
                    if (a.Entry != AppearanceEntry.PinchHit && a.Entry != AppearanceEntry.PinchRun) Assert.NotEmpty(a.Positions);
                }
                Assert.Equal(9, starters);
                for (var i = 0; i < side.Pitching.Count; i++)
                {
                    var a = GameAppearance.Find(side, side.Pitching[i].Name)!;
                    Assert.Contains(FieldPosition.Pitcher, a.Positions);
                    if (i == 0) Assert.Equal(AppearanceEntry.Starter, a.Entry);
                    if (a.Entry == AppearanceEntry.Relief) reliefs++;
                }
            }
        }
        Assert.True(reliefs > 0, "リリーフが1人も出ない＝見分けられていない");
    }
}
