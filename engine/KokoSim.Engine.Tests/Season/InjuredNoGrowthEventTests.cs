using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>issue #2530: 怪我で練習できない週は、覚醒・大覚醒・伸びしろアップ・新球種を起こさない（治ったら起きる）。</summary>
public sealed class InjuredNoGrowthEventTests
{
    private static DevelopingPlayer Pitcher()
    {
        var p = new DevelopingPlayer { Grade = 2 };
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        foreach (var k in AbilityKinds.All) { p.SetLevel(k, 40); p.SetCap(k, 99); }
        p.PitchingGrowth = 1.4;
        p.ConditionValue = 0.5;
        return p;
    }

    private static GrowthEventCoefficients AllOn() => new()
    {
        AwakeningWeeklyProb = 1, GrandAwakeningWeeklyProb = 1, GrowthSurgeWeeklyProb = 1, NewPitchWeeklyProb = 1,
        BreakthroughWeeklyProb = 0, SlumpWeeklyProb = 0, PlateauWeeklyProb = 0, YipsWeeklyProb = 0,
    };

    [Fact]
    public void CanTrainThisWeek_FalseWhileInjured_TrueWhenHealed()
    {
        var cal = new SeasonCalendar();
        var p = Pitcher();
        Assert.True(TrainingFields.CanTrainThisWeek(p, cal, 5));
        p.Injury = InjurySeverity.Severe;
        Assert.False(TrainingFields.CanTrainThisWeek(p, cal, 5));
        p.Injury = InjurySeverity.None;
        Assert.True(TrainingFields.CanTrainThisWeek(p, cal, 5));
    }

    [Fact]
    public void Injured_NoGrowthEventsForManyWeeks_ThenHealedOnesFire()
    {
        var cal = new SeasonCalendar();
        var p = Pitcher();
        p.Injury = InjurySeverity.Severe;
        var rng = new Xoshiro256Random(7);
        var plan = TrainingPlan.Default;
        System.Collections.Generic.IReadOnlyCollection<TrainingField> Fields(DevelopingPlayer q) =>
            TrainingFields.CanTrainThisWeek(q, cal, 5) ? new[] { TrainingField.Pitching } : System.Array.Empty<TrainingField>();

        for (var i = 0; i < 30; i++)
            Assert.Empty(GrowthEventModel.Week(new[] { p }, rng, AllOn(), Fields));

        p.Injury = InjurySeverity.None;
        Assert.NotEmpty(GrowthEventModel.Week(new[] { p }, rng, AllOn(), Fields));
    }

    /// <summary>レビュー指摘: 練習→怪我の週次処理→成長イベントの流れで、残り1週の怪我は回復した週も起きない（1週ずれない）。</summary>
    [Fact]
    public void LastInjuredWeek_RecoversThatWeek_ButStillNoGrowthEvent()
    {
        var cal = new SeasonCalendar();
        var p = Pitcher();
        p.Injury = InjurySeverity.Minor;
        p.InjuryWeeksRemaining = 1;
        var rng = new Xoshiro256Random(7);

        var trainable = TrainingFields.SnapshotTrainable(new[] { p }, cal, 5);   // 練習の時点＝怪我中
        InjuryModel.WeeklyRecover(p, new InjuryCoefficients());                   // 週次処理で完治
        Assert.Equal(InjurySeverity.None, p.Injury);

        System.Collections.Generic.IReadOnlyCollection<TrainingField> Fields(DevelopingPlayer q) =>
            trainable.Contains(q) ? new[] { TrainingField.Pitching } : System.Array.Empty<TrainingField>();
        Assert.Empty(GrowthEventModel.Week(new[] { p }, rng, AllOn(), Fields));

        // 翌週は健康で練習できるので起きる。
        var next = TrainingFields.SnapshotTrainable(new[] { p }, cal, 6);
        Assert.NotEmpty(GrowthEventModel.Week(new[] { p }, rng, AllOn(),
            q => next.Contains(q) ? new[] { TrainingField.Pitching } : System.Array.Empty<TrainingField>()));
    }

    /// <summary>練習した週に発症しても、その週の成長イベントは受ける（外れない）。</summary>
    [Fact]
    public void OnsetThisWeek_AfterPracticing_StillRollsGrowthEvent()
    {
        var cal = new SeasonCalendar();
        var p = Pitcher();
        var rng = new Xoshiro256Random(7);
        var trainable = TrainingFields.SnapshotTrainable(new[] { p }, cal, 5);
        p.Injury = InjurySeverity.Moderate;   // 練習のあと発症
        Assert.NotEmpty(GrowthEventModel.Week(new[] { p }, rng, AllOn(),
            q => trainable.Contains(q) ? new[] { TrainingField.Pitching } : System.Array.Empty<TrainingField>()));
    }
}
