using KokoSim.Balance.Monkey;
using Xunit;

namespace KokoSim.Engine.Tests.Monkey;

/// <summary>試合ファズ（設計書26 §4）。条件が十分にばらけ、同じトークンは同じ結果で、壊れ方（終わらない・時間切れ）を捕まえる。</summary>
public sealed class MonkeyMatchTests
{
    [Fact]
    public void DerivedConditions_CoverTheExtremes()
    {
        var specs = Enumerable.Range(0, 400).Select(i => MonkeyMatch.Derive(new MonkeyCase(MonkeyKind.Match, MonkeyCase.SeedFor(1, i)))).ToList();
        var teams = specs.SelectMany(s => new[] { s.Away, s.Home }).ToList();
        Assert.Contains(specs, s => s.Dh);
        Assert.Contains(specs, s => !s.Dh);
        Assert.Contains(specs, s => s.TieBreak);
        Assert.Contains(specs, s => s.WeeklyLimit != int.MaxValue);
        Assert.Contains(specs, s => s.Weather);
        Assert.Contains(specs, s => s.Field.Indoor);
        Assert.Contains(teams, t => t.Mode == AbilityMode.Min);
        Assert.Contains(teams, t => t.Mode == AbilityMode.Max);
        Assert.Contains(teams, t => t.Reserves == 0);
        Assert.Contains(teams, t => t.Reserves == 9);
        Assert.Contains(teams, t => t.Archetype is not null);
        foreach (var kind in Enum.GetValues<BrainKind>()) Assert.Contains(teams, t => t.Brain == kind);
    }

    [Fact]
    public void Simplify_CodesApply()
    {
        var c = new MonkeyCase(MonkeyKind.Match, 99UL);
        var plain = MonkeyMatch.Derive(c.With("nodh").With("avg").With("res0").With("nowx").With("mv-pinchhit"));
        Assert.False(plain.Dh);
        Assert.False(plain.Weather);
        Assert.Equal(AbilityMode.Average, plain.Away.Mode);
        Assert.Equal(0, plain.Home.Reserves);
        Assert.False(plain.Moves.HasFlag(KokoSim.Engine.Debugging.RandomMoves.PinchHit));
    }

    [Fact]
    public void SameCase_SameOutcome()
    {
        var c = new MonkeyCase(MonkeyKind.Match, MonkeyCase.SeedFor(5, 3));
        var a = MonkeyMatch.Run(c);
        var b = MonkeyMatch.Run(c);
        Assert.Equal(a.Description, b.Description);
        Assert.Equal(a.Repro, b.Repro);
        Assert.Equal(a.Failures.Select(f => f.Signature), b.Failures.Select(f => f.Signature));
        Assert.NotNull(a.Repro);
        Assert.True(KokoSim.Engine.Debugging.ReproToken.TryParse(a.Repro, out _));
    }

    [Fact]
    public void ManyMatches_AreClean()
    {
        var bugs = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 24, i =>
        {
            var kind = i % 4 == 0 ? MonkeyKind.Illegal : MonkeyKind.Match;
            var o = MonkeyMatch.Run(new MonkeyCase(kind, MonkeyCase.SeedFor(11, i)));
            foreach (var f in o.Failures.Where(f => f.Severity == FailureSeverity.Bug)) bugs.Add($"{o.Case}: {f.Signature} {f.Detail}");
        });
        Assert.Empty(bugs);
    }

    [Fact]
    public void RunawayGame_IsReportedAsNonTermination()
    {
        // 投球窓の上限を極端に小さくすると、どんな試合も「終わらない」と判定される＝上限の見張りが働く。
        var o = MonkeyMatch.Run(new MonkeyCase(MonkeyKind.Match, 3UL), maxPitchWindows: 20);
        Assert.Contains(o.Failures, f => f.Signature == "non-termination" && f.Severity == FailureSeverity.Bug);
    }

    [Fact]
    public void Timeout_IsReported()
    {
        var o = MonkeyRunner.RunCase(new MonkeyCase(MonkeyKind.Nation, 3UL), TimeSpan.FromMilliseconds(1));
        Assert.Contains(o.Failures, f => f.Signature == "timeout");
    }

    [Fact]
    public void IllegalCases_ProduceIllegalMoves_AndNoBugs()
    {
        // 説明文は設定から作る固定の文なので、実際に乱数采配が不正な手を出したか（IllegalMoves）で見る。1シードに頼らず数シードの合計。
        var total = 0;
        foreach (var seed in new ulong[] { 8, 9, 10, 11 })
        {
            var o = MonkeyMatch.Run(new MonkeyCase(MonkeyKind.Illegal, seed));
            Assert.Contains("不正手率", o.Description);
            Assert.DoesNotContain(o.Failures, f => f.Severity == FailureSeverity.Bug);
            total += o.IllegalMoves;
        }
        Assert.True(total > 0, "不正な手が1つも出ていない（不正手率が采配へ渡っていない？）");
    }

    [Fact]
    public void IllegalCases_PokedMatchResult_IsCheckedByInvariants_AsObservationOnly()
    {
        // DH の操作を撃った試合の結果も MatchInvariants に掛かる（#3321）。違反が出ても署名は illegal-effect:poke: の観察で、Bug にはならない。
        foreach (var seed in new ulong[] { 8, 9, 10, 11, 12, 13 })
        {
            var o = MonkeyMatch.Run(new MonkeyCase(MonkeyKind.Illegal, seed));
            Assert.All(o.Failures.Where(f => f.Signature.StartsWith("illegal-effect:poke:")), f => Assert.Equal(FailureSeverity.Observation, f.Severity));
            Assert.DoesNotContain(o.Failures, f => f.Severity == FailureSeverity.Bug);
        }
    }

    [Fact]
    public void ExceptionInIllegalKind_IsAnObservation_NotABug()
    {
        var e = new InvalidOperationException("boom");
        Assert.Equal(FailureSeverity.Observation, MonkeyMatch.Classify("stepwise", e, illegalKind: true).Severity);
        Assert.Equal(FailureSeverity.Bug, MonkeyMatch.Classify("stepwise", e, illegalKind: false).Severity);
        Assert.StartsWith("exception:InvalidOperationException@", MonkeyMatch.Classify("x", e, false).Signature);
    }
}
