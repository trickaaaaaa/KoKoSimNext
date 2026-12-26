using KokoSim.Engine.Match.AtBat;
using Xunit;

namespace KokoSim.Engine.Tests.Match;

/// <summary>issue #2629: 既定の係数・標準守備配置は共有インスタンス（打席ごとに作って捨てない）。</summary>
public class AtBatContextDefaultsTests
{
    [Fact]
    public void DefaultsAreSharedAcrossContexts()
    {
        var a = new AtBatContext();
        var b = new AtBatContext();
        Assert.Same(a.Batting, b.Batting);
        Assert.Same(a.Pitching, b.Pitching);
        Assert.Same(a.Fielding, b.Fielding);
        Assert.Same(a.Baserunning, b.Baserunning);
        Assert.Same(a.Field, b.Field);
        Assert.Same(a.Mound, b.Mound);
        Assert.Same(a.StrikeZone, b.StrikeZone);
        Assert.Same(a.Aerodynamics, b.Aerodynamics);
        Assert.Same(a.Fielders, b.Fielders);
        Assert.Equal(9, a.Fielders.Count);
    }

    [Fact]
    public void DefaultContext_AllocatesLittle()
    {
        _ = new AtBatContext();   // 静的初期化を済ませる
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) _ = new AtBatContext();
        var perContext = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;
        Console.WriteLine($"ALLOC per default AtBatContext = {perContext} bytes");
        Assert.True(perContext < 1024, $"{perContext} bytes");
    }
}
