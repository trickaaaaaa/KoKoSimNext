using KokoSim.Balance.Monkey;
using Xunit;

namespace KokoSim.Engine.Tests.Monkey;

/// <summary>全国・キャリアの乱打（設計書26 §7）。</summary>
public sealed class MonkeyNationTests
{
    [Fact]
    public void OneYearNation_IsClean()
    {
        var o = MonkeyNation.Run(new MonkeyCase(MonkeyKind.Nation, 20770003UL).With("y=1"));
        Assert.Empty(o.Failures);
        Assert.Contains("全国1年", o.Description);
    }
}
