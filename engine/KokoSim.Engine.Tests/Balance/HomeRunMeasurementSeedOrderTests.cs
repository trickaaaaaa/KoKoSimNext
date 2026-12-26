using KokoSim.Balance;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>hr-measure の条件ごとのシード（通し番号）が --save の有無で動かないことを固定する（issue #3035）。</summary>
public sealed class HomeRunMeasurementSeedOrderTests
{
    [Fact]
    public void SeedOrder_IsIndependentOfSave_AndManagerSaveIsLast()
    {
        var order = HomeRunMeasurement.SeedOrder();
        Assert.Equal("manager-save", order[^1]);
        // --save なしのときの並び（manager-save を除く）の末尾3つは今のまま。
        Assert.Equal(new[] { "manager-approx", "real-autumn-finals", "autumn-finals-nation" },
            order.Skip(order.Count - 4).Take(3).ToArray());
        Assert.Equal(order.Count, order.Distinct().Count());
    }

    /// <summary>セーブの母種が相手校の打順の乱数に効く（issue #3063）。旧い固定シードのセーブは母種を混ぜない。</summary>
    [Fact]
    public void SaveSeedMix_ChangesOpponentOrderRng_AndLegacyIsZero()
    {
        var a = new KokoSim.Engine.Saves.SaveState { MasterSeed = 111UL, LegacyFixedSeeds = false };
        var b = new KokoSim.Engine.Saves.SaveState { MasterSeed = 222UL, LegacyFixedSeeds = false };
        var legacy = new KokoSim.Engine.Saves.SaveState { MasterSeed = 111UL, LegacyFixedSeeds = true };
        Assert.Equal(111UL, HomeRunMeasurement.SaveSeedMix(a));
        Assert.Equal(0UL, HomeRunMeasurement.SaveSeedMix(legacy));

        ulong Draw(ulong mix) => HomeRunMeasurement.OpponentOrderRng(7, 2, mix).NextUInt64();
        Assert.NotEqual(Draw(HomeRunMeasurement.SaveSeedMix(a)), Draw(HomeRunMeasurement.SaveSeedMix(b)));
        Assert.Equal(Draw(0), Draw(HomeRunMeasurement.SaveSeedMix(legacy)));
    }
}
