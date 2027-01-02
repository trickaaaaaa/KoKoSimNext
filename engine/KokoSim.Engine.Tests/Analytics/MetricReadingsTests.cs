using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>指標の読み方（設計書24 §14.2・issue #3671）。</summary>
public class MetricReadingsTests
{
    private static readonly MetricCatalog Catalog = MetricCatalog.Default;

    [Fact]
    public void ReadingsAreGivenOnlyToTheMetricsTheManagerCanActOn()
    {
        Assert.Equal(new[] { "A25", "B15", "B4", "C3", "C4", "D15", "D16", "E2", "PB6", "PC7", "PC9" }, MetricReadings.Ids.OrderBy(x => x, StringComparer.Ordinal));
        Assert.All(MetricReadings.Ids, id => Assert.Equal(MetricReadings.For(id), Catalog[id].Reading));
        // 手が打てない・運が大きい指標には付けない（オーナー決定 2027-01-02）。打者と投手で良し悪しが逆の指標は、片方にだけ付く
        Assert.All(new[] { "A20", "D18", "D14", "D8", "PC3", "C7", "C9", "PB15" }, id => Assert.Null(Catalog[id].Reading));
    }

    /// <summary>見えない能力の名前を書かない（読み取る遊びを残す・設計書24 §13）。</summary>
    [Fact]
    public void ReadingsNeverNameAHiddenAbility()
    {
        var hidden = AbilityCatalog.All.Where(a => a.Visibility == AbilityVisibility.Hidden).Select(a => a.Label.Replace("投手:", ""))
            .Concat(HiddenTraitCatalog.All.Select(t => t.Label)).Concat(new[] { "弾道", "選球眼", "球威", "ランク", "能力" }).ToArray();
        Assert.Contains("選球眼", hidden); Assert.True(hidden.Length > 10);
        // 「走塁」は練習画面に出ているメニューの名前でもある＝「走塁の練習」と書くのはよい
        Assert.All(MetricReadings.Ids, id => Assert.DoesNotContain(hidden, h => MetricReadings.For(id)!.Replace("走塁の練習", "").Contains(h)));
    }

    /// <summary>吹き出しに2〜3行で収まる長さで、説明とは別の文（同じことを2度言わない）。</summary>
    [Fact]
    public void ReadingsAreShort_AndDoNotRepeatTheDescription()
        => Assert.All(MetricReadings.Ids, id =>
        {
            var text = MetricReadings.For(id)!;
            Assert.InRange(text.Length, 15, 50); Assert.EndsWith("。", text); Assert.DoesNotContain(Catalog[id].Description, text);
            Assert.DoesNotContain(text, char.IsDigit);
            // 1文ずつ改行して出す。24字を超えると、言葉の途中や「。」だけで折り返す
            Assert.All(text.Split('。', StringSplitOptions.RemoveEmptyEntries), one => Assert.InRange(one.Length + 1, 5, 24));
        });
}
