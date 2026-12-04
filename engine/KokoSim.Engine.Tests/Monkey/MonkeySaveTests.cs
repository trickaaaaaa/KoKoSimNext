using KokoSim.Balance.Monkey;
using KokoSim.Engine.Saves;
using Xunit;

namespace KokoSim.Engine.Tests.Monkey;

/// <summary>セーブの破壊（設計書26 §6）。素材が往復し、変異が実際に効き、壊れた入力で落ちない契約を乱打する。</summary>
public sealed class MonkeySaveTests
{
    [Fact]
    public void BaseSave_ReadsAndRoundTrips()
    {
        var json = MonkeySave.BuildBaseJson();
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(json, SaveCodec.Serialize(s));
    }

    [Fact]
    public void Mutations_ActuallyChangeTheSave_AndAreDeterministic()
    {
        var baseJson = MonkeySave.BuildBaseJson();
        var changed = 0;
        for (var i = 0; i < 24; i++)
        {
            var c = new MonkeyCase(MonkeyKind.Save, MonkeyCase.SeedFor(3, i));
            var o1 = MonkeySave.Run(c);
            var o2 = MonkeySave.Run(c);
            Assert.Equal(o1.Description, o2.Description);
            if (!o1.Description.Contains("skip")) changed++;
        }
        Assert.True(changed > 18);
        Assert.NotEmpty(baseJson);
    }

    [Fact]
    public void ManyMutations_NeverCrashTheCodec()
    {
        var bugs = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 60, i =>
        {
            var o = MonkeySave.Run(new MonkeyCase(MonkeyKind.Save, MonkeyCase.SeedFor(9, i)));
            foreach (var f in o.Failures) bugs.Add($"{o.Case}: {f.Signature} {f.Detail}");
        });
        Assert.Empty(bugs);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"version\":\"x\"}")]
    [InlineData("{\"version\":99999}")]
    [InlineData("{\"version\":58}")]
    public void HandpickedBrokenInputs_AreRejectedWithoutThrowing(string text)
    {
        var ok = SaveCodec.TryDeserialize(text, out _, out var error);
        Assert.False(ok);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void ShrinkingKeepsOnlyTheNeededMutations()
    {
        // 「keep=1」（最初の変異だけ）で失敗が再現する偽の実行体: 縮小は keep=1 を採用して止まる。
        var c = new MonkeyCase(MonkeyKind.Save, 2UL);
        CaseOutcome Fake(MonkeyCase t) => new(t, t.Has("keep=1") || t.Value("keep") == "1"
            ? new[] { new MonkeyFailure("x", "d") } : Array.Empty<MonkeyFailure>(), "", null, TimeSpan.Zero);
        var min = MonkeyRunner.Shrink(c, "x", run: Fake);
        Assert.Equal("1", min.Value("keep"));
    }
}
