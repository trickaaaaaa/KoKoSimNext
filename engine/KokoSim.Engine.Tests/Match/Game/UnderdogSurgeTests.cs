using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 格下の上振れ（issue #2185・2026-12-08 オーナー決定 V2）: 強さの差に比例した割合で、格下のチーム全員の当日の出来がそろって上がる。
/// 強い方は下げない・強さが無い試合（統計シム等）と差が小さい試合は今と同じ。
/// </summary>
public sealed class UnderdogSurgeTests
{
    private static Team TeamOf(string name, double? strength)
    {
        var order = new List<Player>
        {
            new() { Name = name + "C", Position = FieldPosition.Catcher }, new() { Name = name + "1", Position = FieldPosition.FirstBase },
            new() { Name = name + "2", Position = FieldPosition.SecondBase }, new() { Name = name + "3", Position = FieldPosition.ThirdBase },
            new() { Name = name + "S", Position = FieldPosition.Shortstop }, new() { Name = name + "L", Position = FieldPosition.LeftField },
            new() { Name = name + "F", Position = FieldPosition.CenterField }, new() { Name = name + "R", Position = FieldPosition.RightField },
            new() { Name = name + "P", Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8, SchoolStrength = strength,
            Reserves = new[] { new Player { Name = name + "B", Position = FieldPosition.LeftField } },
        };
    }

    private static Player[] Everyone(Team t) => t.BattingOrder.Concat(t.Reserves).ToArray();

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(2.9, 0.0)]
    [InlineData(3.0, 0.0)]
    [InlineData(9.0, 0.175)]
    [InlineData(15.0, 0.35)]
    [InlineData(40.0, 0.35)]
    public void Prob_IsZeroBelowStart_LinearUpToFull(double gap, double expected)
        => Assert.Equal(expected, FormModel.UnderdogSurgeProb(gap, new FormCoefficients()), 9);

    [Fact]
    public void Sample_IsZeroOrWithinMinMax()
    {
        var f = new FormCoefficients();
        var rng = new Xoshiro256Random(7);
        var hits = 0;
        for (var i = 0; i < 4000; i++)
        {
            var s = FormModel.SampleUnderdogSurge(20.0, rng, f);
            if (s == 0.0) continue;
            hits++;
            Assert.InRange(s, f.UnderdogSurgeMin, f.UnderdogSurgeMax);
        }
        Assert.InRange(hits / 4000.0, 0.31, 0.39);
    }

    /// <summary>強さが無い・差が小さい・同じ強さの試合は、強さの無い試合と当日の出来が1ビットも変わらない（本流の乱数も進めない）。</summary>
    [Theory]
    [InlineData(null, null)]
    [InlineData(50.0, null)]
    [InlineData(50.0, 52.0)]
    [InlineData(50.0, 50.0)]
    public void NoSurgeCases_MatchTheOldDayForm(double? awayStrength, double? homeStrength)
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var before = GameEngine.NewProgress(TeamOf("A", null), TeamOf("H", null), new GameContext(), new Xoshiro256Random(seed));
            var away = TeamOf("A", awayStrength);
            var home = TeamOf("H", homeStrength);
            var after = GameEngine.NewProgress(away, home, new GameContext(), new Xoshiro256Random(seed));
            foreach (var p in Everyone(away)) Assert.Equal(before.Away.DayFormOf(p), after.Away.DayFormOf(p));
            foreach (var p in Everyone(home)) Assert.Equal(before.Home.DayFormOf(p), after.Home.DayFormOf(p));
        }
    }

    /// <summary>差があれば、起きた試合で格下（ここでは後攻）の全員に同じ量が足され、強い方は1ビットも変わらない。</summary>
    [Fact]
    public void BigGap_RaisesEveryUnderdogEquallySometimes_FavoriteUntouched()
    {
        var surged = 0;
        const int n = 200;
        for (ulong seed = 1; seed <= n; seed++)
        {
            var before = GameEngine.NewProgress(TeamOf("A", null), TeamOf("H", null), new GameContext(), new Xoshiro256Random(seed));
            var away = TeamOf("A", 70.0);
            var home = TeamOf("H", 40.0);
            var after = GameEngine.NewProgress(away, home, new GameContext(), new Xoshiro256Random(seed));
            foreach (var p in Everyone(away)) Assert.Equal(before.Away.DayFormOf(p), after.Away.DayFormOf(p));
            var deltas = Everyone(home).Select(p => after.Home.DayFormOf(p) - before.Home.DayFormOf(p)).ToArray();
            if (deltas.All(d => d == 0.0)) continue;
            surged++;
            Assert.All(deltas, d => Assert.Equal(deltas[0], d, 9));
            Assert.InRange(deltas[0], 2.0, 3.0);
        }
        // 差30点＝最大の35%。200試合なら 70件前後。
        Assert.InRange(surged, 45, 95);
    }

    [Fact]
    public void ZeroMaxProb_DisablesSurge()
    {
        var ctx = new GameContext { Form = new FormCoefficients { UnderdogSurgeMaxProb = 0.0 } };
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var before = GameEngine.NewProgress(TeamOf("A", null), TeamOf("H", null), ctx, new Xoshiro256Random(seed));
            var away = TeamOf("A", 80.0);
            var home = TeamOf("H", 20.0);
            var after = GameEngine.NewProgress(away, home, ctx, new Xoshiro256Random(seed));
            foreach (var p in Everyone(home)) Assert.Equal(before.Home.DayFormOf(p), after.Home.DayFormOf(p));
        }
    }
}
