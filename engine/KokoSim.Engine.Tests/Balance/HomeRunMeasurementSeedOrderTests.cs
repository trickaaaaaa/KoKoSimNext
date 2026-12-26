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
}
