using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>練習の委任（issue #2583）。印は選手に付いてセーブに残り、外したら委任する前の配分へ戻る。</summary>
public sealed class PlanDelegationTests
{
    private static TrainingPlan Manual() => new()
    {
        Preset = TrainingPreset.Custom, Allocations = new[] { new MenuAllocation(TrainingMenu.Batting, 90) },
    };

    [Fact]
    public void Delegate_UsesBalanced_AndTakingBackRestoresTheManualPlan()
    {
        var plan = Manual();
        var p = new DevelopingPlayer { Plan = plan };

        p.DelegatePlan();
        Assert.True(p.PlanDelegated);
        Assert.Equal(TrainingPreset.Balanced, p.Plan!.Preset);
        p.DelegatePlan();   // 二度押しても、控えをバランス型で上書きしない

        p.TakeBackPlan();
        Assert.False(p.PlanDelegated);
        Assert.Same(plan, p.Plan);
        Assert.Null(p.PlanBeforeDelegation);
    }

    [Fact]
    public void TakingBack_RestoresAnUnsetPlan()
    {
        var p = new DevelopingPlayer();
        p.DelegatePlan();
        p.TakeBackPlan();
        Assert.Null(p.Plan);

        p.Plan = Manual();
        p.TakeBackPlan();   // 委任していないときは何もしない
        Assert.NotNull(p.Plan);
    }

    [Fact]
    public void DelegationSurvivesSaving_AndOldSavesReadAsNotDelegated()
    {
        var p = new DevelopingPlayer { Plan = Manual() };
        p.DelegatePlan();
        var json = DevelopingPlayerSaves.ToJson(p).ToString();

        var back = DevelopingPlayerSaves.FromJson(JsonValue.Parse(json).AsObject());
        Assert.True(back.PlanDelegated);
        back.TakeBackPlan();
        Assert.Equal(90, back.Plan!.TotalMinutes());

        var plain = DevelopingPlayerSaves.ToJson(new DevelopingPlayer { Plan = Manual() }).ToString();
        Assert.DoesNotContain("planDelegated", plain);   // 委任していない選手にキーを足さない＝旧セーブと同じ形
        Assert.False(DevelopingPlayerSaves.FromJson(JsonValue.Parse(plain).AsObject()).PlanDelegated);
    }
}
