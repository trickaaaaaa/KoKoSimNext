using System.Text.Json;
using KokoSim.Balance.Monkey;
using Xunit;

namespace KokoSim.Engine.Tests.Monkey;

/// <summary>縮小・まとめ・コーパス・レポート（設計書26 §8・M5）。偽の実行体で、見つけた不具合の扱いを確かめる。</summary>
public sealed class MonkeyRunnerTests
{
    private static CaseOutcome Fail(MonkeyCase c, string sig, string detail = "d", FailureSeverity sev = FailureSeverity.Bug)
        => new(c, new[] { new MonkeyFailure(sig, detail, sev) }, "説明", "k1:fake", TimeSpan.Zero);

    private static CaseOutcome Pass(MonkeyCase c) => new(c, Array.Empty<MonkeyFailure>(), "説明", null, TimeSpan.Zero);

    [Fact]
    public void Shrink_DropsEveryConditionThatIsNotNeeded()
    {
        // DH のときだけ壊れる偽の不具合: 縮小は DH 以外の条件を全部単純にし、DH だけを残す。
        var c = new MonkeyCase(MonkeyKind.Match, 1UL);
        CaseOutcome Run(MonkeyCase t) => t.Has("nodh") ? Pass(t) : Fail(t, "needs-dh");
        var min = MonkeyRunner.Shrink(c, "needs-dh", run: Run);
        Assert.False(min.Has("nodh"));
        Assert.True(min.Has("stdfield"));
        Assert.True(min.Has("avg"));
        Assert.True(min.Has("mv-pitchaction"));
        Assert.True(min.Has("res0"));
    }

    [Fact]
    public void Shrink_StopsAtTheRerunBudget()
    {
        var calls = 0;
        CaseOutcome Run(MonkeyCase t) { calls++; return Fail(t, "x"); }
        MonkeyRunner.Shrink(new MonkeyCase(MonkeyKind.Match, 1UL), "x", maxReruns: 5, run: Run);
        Assert.Equal(5, calls);
    }

    [Fact]
    public void Campaign_GroupsBySignature_AndShrinksToMinimal()
    {
        // 3割のケースが同じ署名で壊れる（詳細は違う）→ 1グループにまとまり、件数が数えられ、最小のケースが付く。
        CaseOutcome Run(MonkeyCase c) => c.Seed % 3 == 0 && !c.Has("stdfield") ? Fail(c, "same-bug", $"seed {c.Seed}") : Pass(c);
        var r = MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
            1, TimeSpan.FromMinutes(1), 90, new[] { MonkeyKind.Match }, Array.Empty<MonkeyRunner.CorpusEntry>(), 2) { Run = Run });
        Assert.Equal(90, r.CasesRun);
        var g = Assert.Single(r.Groups);
        Assert.Equal("same-bug", g.Signature);
        Assert.InRange(g.Count, 1, 90);
        Assert.False(g.Minimal.Has("stdfield"));   // この条件を外すと直る＝縮小は stdfield を足さない
        Assert.True(r.HasBug);
    }

    [Fact]
    public void Campaign_Timeout_IsNotShrunkNorRerun()
    {
        // issue #2681: 終わらないケースは縮小（最大24回×時間切れ待ち）も再現の再実行もしない。timeout 以外の縮小は従来どおり。
        var timeoutRuns = 0;
        CaseOutcome Run(MonkeyCase c)
        {
            if (c.Seed % 2 == 0)
            {
                Interlocked.Increment(ref timeoutRuns);
                return Fail(c, MonkeyRunner.TimeoutSignature, "終わらない");
            }
            return c.Seed % 3 == 0 && !c.Has("stdfield") ? Fail(c, "same-bug", "d") : Pass(c);
        }
        var r = MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
            1, TimeSpan.FromMinutes(1), 40, new[] { MonkeyKind.Match }, Array.Empty<MonkeyRunner.CorpusEntry>(), 1) { Run = Run });
        var t = r.Groups.Single(g => g.Signature == MonkeyRunner.TimeoutSignature);
        Assert.Equal(timeoutRuns, t.Count);   // 乱打で走った回数だけ＝縮小・再現の再実行は0回
        Assert.Empty(t.Minimal.Codes);        // 元のケースのまま
        Assert.False(r.Groups.Single(g => g.Signature == "same-bug").Minimal.Has("stdfield"));   // 他は縮小される
    }

    [Fact]
    public void Campaign_ObservationsDoNotFailTheRun()
    {
        CaseOutcome Run(MonkeyCase c) => Fail(c, "illegal-accepted:x", "受理された", FailureSeverity.Observation);
        var r = MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
            1, TimeSpan.FromMinutes(1), 5, new[] { MonkeyKind.Illegal }, Array.Empty<MonkeyRunner.CorpusEntry>(), 1) { Run = Run });
        Assert.Single(r.Groups);
        Assert.False(r.HasBug);
    }

    [Fact]
    public void Campaign_SameSignatureMixedSeverity_IsABug_AndRepresentativeIsTheBugCase()
    {
        // issue #2947: 同じ署名が match（不具合）と illegal（観察）の両方で出る。シードが最小なのが illegal でも不具合とする。
        // 基底シードを振って、illegal のシードが最小になる並びも必ず含める。
        for (ulong baseSeed = 1; baseSeed <= 12; baseSeed++)
        {
            CaseOutcome Run(MonkeyCase c) => Fail(c, "exception:X@Engine.Foo", "d",
                c.Kind == MonkeyKind.Match ? FailureSeverity.Bug : FailureSeverity.Observation);
            var r = MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
                baseSeed, TimeSpan.FromMinutes(1), 20, new[] { MonkeyKind.Match, MonkeyKind.Illegal },
                Array.Empty<MonkeyRunner.CorpusEntry>(), 1) { Run = Run });
            var g = Assert.Single(r.Groups);
            Assert.Equal(20, g.Count);
            Assert.Equal(FailureSeverity.Bug, g.Severity);
            Assert.Equal(MonkeyKind.Match, g.Minimal.Kind);
            Assert.True(r.HasBug);
        }
    }

    [Fact]
    public void Campaign_RespectsEnabledKinds()
    {
        var kinds = new System.Collections.Concurrent.ConcurrentBag<MonkeyKind>();
        CaseOutcome Run(MonkeyCase c) { kinds.Add(c.Kind); return Pass(c); }
        MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
            1, TimeSpan.FromMinutes(1), 60, new[] { MonkeyKind.Save }, Array.Empty<MonkeyRunner.CorpusEntry>(), 2) { Run = Run });
        Assert.All(kinds, k => Assert.Equal(MonkeyKind.Save, k));
    }

    [Fact]
    public void Corpus_Parses_AndKnownEntriesMustStillFail()
    {
        var corpus = MonkeyRunner.ParseCorpus("# 見出し\nmk1:match:0000000000000001  # ふつう\nmk1:save:0000000000000002 known #123\n\n");
        Assert.Equal(2, corpus.Count);
        Assert.Null(corpus[0].KnownIssue);
        Assert.Equal(123, corpus[1].KnownIssue);
        Assert.Equal("ふつう", corpus[0].Comment);

        // 既知でない行が壊れたら赤、known の行が直っていたら「外して」と赤。
        CaseOutcome Run(MonkeyCase c) => c.Kind == MonkeyKind.Match ? Fail(c, "broke") : Pass(c);
        var r = MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
            1, TimeSpan.Zero, 0, new[] { MonkeyKind.Match }, corpus, 1) { Run = Run });
        Assert.Equal(2, r.CorpusProblems.Count);
        Assert.Contains(r.CorpusProblems, p => p.Contains("broke"));
        Assert.Contains(r.CorpusProblems, p => p.Contains("known #123"));
        Assert.True(r.HasBug);
    }

    [Fact]
    public void Campaign_SlowCorpus_DoesNotEatTheRandomBudget()
    {
        // issue #2117: 混んだ CI でコーパスが持ち時間を使い切り、乱打が 0 件で赤になっていた。
        // コーパス（セーブ）は 1 件 300ms かかり計 600ms＝持ち時間 500ms より長い。乱打（試合）は一瞬で終わる。
        // 持ち時間はコーパスの後から数えるので、乱打は上限の 50 件まで回り切る（コーパス込みで数えると 1 件で止まる）。
        var corpus = MonkeyRunner.ParseCorpus("mk1:save:0000000000000001\nmk1:save:0000000000000002\n");
        CaseOutcome Run(MonkeyCase c)
        {
            if (c.Kind == MonkeyKind.Save) Thread.Sleep(300);
            return Pass(c);
        }
        var r = MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
            1, TimeSpan.FromMilliseconds(500), 50, new[] { MonkeyKind.Match }, corpus, 1) { Run = Run });
        Assert.Equal(2, r.CorpusRun);
        Assert.Equal(50, r.CasesRun);
        Assert.False(r.HasBug);
    }

    [Fact]
    public void Campaign_ZeroBudget_StillRunsTheFirstCase()
    {
        // 持ち時間が 0 でも先頭のケース（番号 0）だけは回す＝「1ケースも回っていない」にならない。
        // 回るのは番号 0 のケース＝同じシードなら同じケース（決定論）。
        var corpus = MonkeyRunner.ParseCorpus("mk1:save:0000000000000001\n");
        var ran = new System.Collections.Concurrent.ConcurrentBag<MonkeyCase>();
        CaseOutcome Run(MonkeyCase c)
        {
            if (c.Kind == MonkeyKind.Save) Thread.Sleep(50);
            else ran.Add(c);
            return Pass(c);
        }
        var r = MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
            7, TimeSpan.Zero, long.MaxValue, new[] { MonkeyKind.Match }, corpus, 4) { Run = Run });
        Assert.Equal(1, r.CasesRun);
        var c = Assert.Single(ran);
        Assert.Equal(MonkeyCase.SeedFor(7, 0), c.Seed);
        Assert.Equal(MonkeyKind.Match, c.Kind);
    }

    [Fact]
    public void Campaign_ZeroMaxCases_RunsNothing()
    {
        // 件数の上限は持ち時間より強い（先頭のケースを必ず回すのは上限の内側だけ）。
        var calls = 0;
        CaseOutcome Run(MonkeyCase c) { Interlocked.Increment(ref calls); return Pass(c); }
        var r = MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
            1, TimeSpan.Zero, 0, new[] { MonkeyKind.Match }, Array.Empty<MonkeyRunner.CorpusEntry>(), 2) { Run = Run });
        Assert.Equal(0, r.CasesRun);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Corpus_BadLine_Throws() => Assert.Throws<FormatException>(() => MonkeyRunner.ParseCorpus("garbage"));

    [Fact]
    public void Report_AndJson_CarryTheReplayCommand()
    {
        CaseOutcome Run(MonkeyCase c) => Fail(c, "log-runs-vs-runs", "詳細");
        var r = MonkeyRunner.RunCampaign(new MonkeyRunner.CampaignOptions(
            1, TimeSpan.FromMinutes(1), 3, new[] { MonkeyKind.Match }, Array.Empty<MonkeyRunner.CorpusEntry>(), 1) { Run = Run });
        var g = r.Groups[0];

        var md = MonkeyRunner.Report(r);
        Assert.Contains("log-runs-vs-runs", md);
        Assert.Contains($"monkey --replay {g.Minimal}", md);
        Assert.Contains("k1:fake", md);

        using var doc = JsonDocument.Parse(MonkeyRunner.ReportJson(r));
        Assert.True(doc.RootElement.GetProperty("hasBug").GetBoolean());
        var f = doc.RootElement.GetProperty("failures")[0];
        Assert.Equal("log-runs-vs-runs", f.GetProperty("signature").GetString());
        Assert.Contains("--replay mk1:match:", f.GetProperty("replay").GetString());
    }

    [Fact]
    public void Replay_ReproducesTheSameFailureFromTheToken()
    {
        // 時間切れは決定論でない（時間次第）ので、決定論の失敗＝投球窓の上限で確かめる。
        var c = new MonkeyCase(MonkeyKind.Match, 3UL);
        var a = MonkeyMatch.Run(c, maxPitchWindows: 20);
        Assert.True(MonkeyCase.TryParse(c.ToString(), out var parsed));
        var b = MonkeyMatch.Run(parsed, maxPitchWindows: 20);
        Assert.Equal(a.Failures.Select(f => f.Signature), b.Failures.Select(f => f.Signature));
    }

    [Fact]
    public void ReplayCommand_ExitCode_FollowsTheOutcome()
    {
        Assert.Equal(2, MonkeyCommand.Run(new[] { "--replay", "garbage" }));
        Assert.Equal(0, MonkeyCommand.Run(new[] { "--replay", new MonkeyCase(MonkeyKind.Save, 4UL).ToString() }));
        Assert.ThrowsAny<ArgumentException>(() => MonkeyCommand.Run(new[] { "--bogus" }));
    }
}
