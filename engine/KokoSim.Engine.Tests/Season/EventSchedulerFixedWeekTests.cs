using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Season.Events;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>固定イベントだけを発火する入口（issue #2495）。抽選と乱数を進めず、クールダウン・年次フラグを守る。</summary>
public sealed class EventSchedulerFixedWeekTests
{
    private static List<GameEvent> Events() => new()
    {
        new GameEvent { Id = "camp", Kind = EventKind.Fixed, CalendarWeek = 18, CooldownWeeks = 10 },
        new GameEvent { Id = "grad", Kind = EventKind.Fixed, CalendarWeek = 49, CooldownWeeks = 10, SetsAnnualFlag = "g" },
        new GameEvent { Id = "grad2", Kind = EventKind.Fixed, CalendarWeek = 49, CooldownWeeks = 0, RequiresNotAnnualFlag = "g" },
        new GameEvent { Id = "r", Kind = EventKind.Random, Weight = 1.0, CooldownWeeks = 0 },
    };

    [Fact]
    public void FixesOnlyFixedEventsOfThatWeek_WithoutDrawingOrAdvancingRng()
    {
        var s = new EventScheduler(Events(), new EventCoefficients { WeeklyFireProbability = 1.0, MaxRandomPerWeek = 1 });
        var rng = new Xoshiro256Random(7);
        var before = rng.NextDouble();
        rng = new Xoshiro256Random(7);
        var fired = s.FixedWeek(18, rng);
        Assert.Equal(new[] { "camp" }, fired.Select(f => f.Event.Id).ToArray());
        Assert.Equal(before, rng.NextDouble());   // 乱数を進めていない
        Assert.Equal(0, s.AbsoluteWeek);          // 通算週も進めない
    }

    [Fact]
    public void KeepsCooldownAndAnnualFlag_AndExcludeLeavesNoRecord()
    {
        var s = new EventScheduler(Events());
        var rng = new Xoshiro256Random(1);
        Assert.Empty(s.FixedWeek(18, rng, e => e.Id == "camp"));
        Assert.Single(s.FixedWeek(18, rng));          // 除外では記録を残さない
        Assert.Empty(s.FixedWeek(18, rng));           // 同じ年に二度出ない（クールダウン）
        var w49 = s.FixedWeek(49, rng).Select(f => f.Event.Id).ToArray();
        Assert.Contains("grad", w49);
        Assert.DoesNotContain("grad2", w49);          // 年次フラグが立った後は出ない
    }
}
