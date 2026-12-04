using KokoSim.Balance.Monkey;
using Xunit;

namespace KokoSim.Engine.Tests.Monkey;

public sealed class MonkeyCaseTests
{
    [Theory]
    [InlineData(MonkeyKind.Match, 0x0123456789abcdefUL)]
    [InlineData(MonkeyKind.Illegal, 1UL)]
    [InlineData(MonkeyKind.Save, ulong.MaxValue)]
    [InlineData(MonkeyKind.Nation, 0UL)]
    public void Token_RoundTrips(MonkeyKind kind, ulong seed)
    {
        var c = new MonkeyCase(kind, seed, new[] { "nodh", "act=0.15" });
        Assert.True(MonkeyCase.TryParse(c.ToString(), out var back));
        Assert.Equal(kind, back.Kind);
        Assert.Equal(seed, back.Seed);
        Assert.Equal(c.Codes, back.Codes);
        Assert.Equal("0.15", back.Value("act"));
        Assert.True(back.Has("nodh"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("k1:abc")]
    [InlineData("mk1:bogus:0000000000000001")]
    [InlineData("mk1:match:123")]
    [InlineData("mk2:match:0000000000000001")]
    public void BadToken_IsRejected(string? text) => Assert.False(MonkeyCase.TryParse(text, out _));

    [Fact]
    public void SeedFor_IsDeterministicAndSpread()
    {
        Assert.Equal(MonkeyCase.SeedFor(42, 7), MonkeyCase.SeedFor(42, 7));
        var seeds = Enumerable.Range(0, 1000).Select(i => MonkeyCase.SeedFor(42, i)).ToHashSet();
        Assert.Equal(1000, seeds.Count);
        Assert.NotEqual(MonkeyCase.SeedFor(42, 0), MonkeyCase.SeedFor(43, 0));
    }
}
