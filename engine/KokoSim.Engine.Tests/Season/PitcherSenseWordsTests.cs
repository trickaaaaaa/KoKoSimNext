using KokoSim.Engine.Core;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>投手センスを5段の言葉で見せる（オーナー決定 2026-12-29）。</summary>
public class PitcherSenseWordsTests
{
    private static readonly string[] Words = { "すごく低い", "低い", "普通", "高い", "すごく高い" };

    [Theory]
    [InlineData(1, "すごく低い")]
    [InlineData(7, "すごく低い")]
    [InlineData(8, "低い")]
    [InlineData(17, "低い")]
    [InlineData(18, "普通")]
    [InlineData(27, "普通")]
    [InlineData(28, "高い")]
    [InlineData(37, "高い")]
    [InlineData(38, "すごく高い")]
    [InlineData(99, "すごく高い")]
    public void FiveWords_ByDisplayLevel(int display, string word) => Assert.Equal(word, HiddenParameters.PitcherSenseName(display));

    /// <summary>「普通」が本当にいちばん多く、「すごく高い」がめったに居ないこと（生成の分布を動かしてずれたら落ちる）。</summary>
    [Fact]
    public void Shares_MatchTheWords()
    {
        var c = new RosterCoefficients();
        var all = Enumerable.Range(1, 200)
            .SelectMany(y => ProspectGenerator.Intake(y, c, new Xoshiro256Random(500 + (ulong)y)))
            .Select(p => HiddenParameters.PitcherSenseName(p.PitcherSense)).ToList();
        var share = Words.Select(w => all.Count(x => x == w) / (double)all.Count).ToArray();

        Assert.InRange(share[2], 0.32, 0.45);                       // 普通: 約4割でいちばん多い
        Assert.InRange(share[3], 0.18, 0.30);                       // 高い: 約4人に1人
        Assert.InRange(share[1], 0.18, 0.30);
        Assert.InRange(share[4], 0.04, 0.11);                       // すごく高い: 1学年に1人いるかどうか
        Assert.InRange(share[0], 0.04, 0.11);
    }

    /// <summary>読み違えの見立ては、必ず別の言葉になる（端で切られるぶんを除く）。</summary>
    [Fact]
    public void Misread_IsAlwaysAnotherWord()
    {
        var off = new InsightCoefficients().PitcherSenseMisreadOffset;
        for (var v = AbilityScale.DisplayMin + off; v <= 37; v++)
        {
            Assert.NotEqual(HiddenParameters.PitcherSenseName(v), HiddenParameters.PitcherSenseName(v - off));
            Assert.NotEqual(HiddenParameters.PitcherSenseName(v), HiddenParameters.PitcherSenseName(v + off));
        }
    }
}
