using KokoSim.Balance.Monkey;
using Xunit;

namespace KokoSim.Engine.Tests.Monkey;

/// <summary>
/// PR ごとのスモーク（設計書26 §9）。乱数を毎回変えるとフレークになるので PR では<b>固定シード群とコーパスだけ</b>を回す。
/// 毎日の乱打（シードは日付）は <c>MonkeyNightlyTests</c>（Heavy・CI のシャード <c>frequency-monkey</c>。全員野球の頻度・球審の際どい球のテストと同居）が担当し、
/// Heavy が要る PR では日付シードの乱打も30秒回る。手元で長く回すときは Balance の <c>monkey</c>。
/// </summary>
public sealed class MonkeySmokeTests
{
    // 天候ありの試合が最初に引く弾道の表は作るのに数秒かかる。混んだ CI で RunCase の30秒の見切りに入ると誤って赤になる
    // （RunCampaign・monkey コマンドと同じ理由・#2157）ので、2本とも先に作る。クラスで1回だけ。
    private static readonly Lazy<bool> Prewarmed = new(() =>
    {
        MonkeyRunner.PrewarmTrajectoryTables(Environment.ProcessorCount);
        return true;
    });

    private static string BugsOf(IEnumerable<CaseOutcome> outcomes)
        => string.Join("\n", outcomes.SelectMany(o => o.Failures
            .Where(f => f.Severity == FailureSeverity.Bug)
            .Select(f => $"{o.Case}: {f.Signature} {f.Detail}")));

    [Fact]
    public void FixedSeeds_AreClean()
    {
        Assert.True(Prewarmed.Value);
        var cases = new List<MonkeyCase>();
        for (var i = 0; i < 16; i++) cases.Add(new(MonkeyKind.Match, MonkeyCase.SeedFor(2077, i)));
        for (var i = 0; i < 6; i++) cases.Add(new(MonkeyKind.Illegal, MonkeyCase.SeedFor(2078, i)));
        for (var i = 0; i < 6; i++) cases.Add(new(MonkeyKind.Save, MonkeyCase.SeedFor(2079, i)));

        var outcomes = new CaseOutcome[cases.Count];
        Parallel.For(0, cases.Count, i => outcomes[i] = MonkeyRunner.RunCase(cases[i]));
        Assert.Equal("", BugsOf(outcomes));
    }

    [Fact]
    public void Corpus_IsGreen_AndKnownEntriesStillFail()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Monkey", "monkey-corpus.txt");
        var corpus = MonkeyRunner.ParseCorpus(File.ReadAllText(path));
        Assert.NotEmpty(corpus);
        Assert.True(Prewarmed.Value);

        var outcomes = new CaseOutcome[corpus.Count];
        Parallel.For(0, corpus.Count, i => outcomes[i] = MonkeyRunner.RunCase(corpus[i].Case));
        var problems = new List<string>();
        for (var i = 0; i < corpus.Count; i++)
        {
            var bugs = outcomes[i].Failures.Where(f => f.Severity == FailureSeverity.Bug).ToList();
            if (corpus[i].KnownIssue is null && bugs.Count > 0)
                problems.Add($"{corpus[i].Case} が壊れた: {bugs[0].Signature} {bugs[0].Detail}");
            if (corpus[i].KnownIssue is { } n && bugs.Count == 0)
                problems.Add($"{corpus[i].Case} は直った。monkey-corpus.txt の known #{n} を外す");
        }
        Assert.Equal("", string.Join("\n", problems));
    }
}
