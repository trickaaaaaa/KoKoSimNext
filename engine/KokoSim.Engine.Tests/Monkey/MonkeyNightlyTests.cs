using System.Globalization;
using KokoSim.Balance.Monkey;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Monkey;

/// <summary>
/// 毎日の乱打（設計書26 §9）。シードは日付（UTC の yyyyMMdd）＝毎日違う試合・セーブ・全国を叩くが、同じ日は同じ結果。
/// 毎日 03:00 JST の全 Heavy（schedule・<c>GITHUB_EVENT_NAME=schedule</c>）では約8分、PR・手元では30秒だけ回す。
/// 赤のときは失敗メッセージに最小の再現コマンド（<c>monkey --replay mk1:...</c>）が出る＝それで手元で同じ不具合が起きる。
/// 回す長さは <c>MONKEY_MINUTES</c> で上書きできる。
/// </summary>
[Trait("Category", "Heavy")]
public sealed class MonkeyNightlyTests(ITestOutputHelper output)
{
    [Fact]
    public void RandomCampaign_FindsNothing()
    {
        var nightly = Environment.GetEnvironmentVariable("GITHUB_EVENT_NAME") == "schedule";
        var minutes = double.TryParse(Environment.GetEnvironmentVariable("MONKEY_MINUTES"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var m) ? m : nightly ? 8.0 : 0.5;
        var seed = ulong.Parse(DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        var corpusPath = Path.Combine(AppContext.BaseDirectory, "Monkey", "monkey-corpus.txt");
        var corpus = MonkeyRunner.ParseCorpus(File.ReadAllText(corpusPath));
        var result = MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
            seed, TimeSpan.FromMinutes(minutes), long.MaxValue,
            new[] { MonkeyKind.Match, MonkeyKind.Illegal, MonkeyKind.Save, MonkeyKind.Nation }, corpus,
            Math.Max(1, Environment.ProcessorCount)), output.WriteLine);

        var report = MonkeyRunner.Report(result);
        output.WriteLine(report);
        Assert.True(result.CasesRun > 0, "1ケースも回っていない");
        Assert.False(result.HasBug, report);
    }
}
