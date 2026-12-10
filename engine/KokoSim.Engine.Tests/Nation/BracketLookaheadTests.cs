using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Replay;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 自校の山に関係しない裏カードの先読み（issue #2240・<see cref="BracketLookahead"/>）の決定論回帰。
/// 先読みあり／なしで、全試合の結果・樹形図・優勝校・球数の台帳・成績の畳み込み順・再生データの積み順が
/// <b>バイト一致</b>すること（出場校数・シード・自校の負けるラウンド・3位決定戦の有無・先読みの回し方を振る）。
///
/// <para>裏カードは軽い作り物の resolver（<see cref="LedgerEchoResolver"/>）で解く。結果が台帳（両校の直近の球数・休養日）・
/// 試合日・温存の塩に依存するように作ってある＝先読みが本解決と違う条件で解けば必ずずれる。引き分け（再試合）も出る。
/// 本物のフルシムでも一致することは <see cref="BracketLookaheadFullSimTests"/> が見る。</para>
/// </summary>
public sealed class BracketLookaheadTests
{
    internal static readonly NationCoefficients Coeff = new();
    internal static readonly TournamentSchedule Schedule = new();

    /// <summary>先読みの回し方。</summary>
    public enum Mode
    {
        /// <summary>先読みしない（メモ化 resolver だけ。Shell の今の形）。</summary>
        None,
        /// <summary>初戦の前に最後まで解く。</summary>
        OnceBeforeFirstMatch,
        /// <summary>Shell の形を逐次で模す: 試合の前に1ラウンド、試合の後に同じ先読み（古い写し）でもう1ラウンド。終わったら作り直す。</summary>
        StepAroundMatches,
        /// <summary>別スレッドで最後まで回しながら、メインスレッドで大会を進める（本解決と先読みが同時に走る）。</summary>
        Concurrent,
    }

    /// <summary>
    /// 試合の結果が台帳・試合日・温存の塩・Fork した乱数に依存する作り物の裏カード resolver。再生データを積むのを遅らせられる。
    /// </summary>
    internal sealed class LedgerEchoResolver : IBackgroundMatchResolver, IReplayDeferringResolver
    {
        private readonly object _gate = new();
        private readonly List<string> Published = new();
        private int _tieReplaysComputed;
        private int _computed;

        public int TieReplaysComputed => Volatile.Read(ref _tieReplaysComputed);
        public int Computed => Volatile.Read(ref _computed);

        public GameResult Resolve(School away, School home, IRandomSource rng, TournamentMatchContext? context = null)
        {
            var g = ResolveDeferringReplay(away, home, rng, context, out var replay);
            if (replay is not null) PublishReplay(replay);
            return g;
        }

        public string[] PublishedSnapshot()
        {
            lock (_gate) return Published.ToArray();
        }

        public void PublishReplay(MatchReplayRecord replay)
        {
            lock (_gate) Published.Add(replay.Id);
        }

        public GameResult ResolveDeferringReplay(
            School away, School home, IRandomSource rng, TournamentMatchContext? context, out MatchReplayRecord? replay)
        {
            Interlocked.Increment(ref _computed);
            if ((context?.TieReplay ?? 0) > 0) Interlocked.Increment(ref _tieReplaysComputed);
            var r = rng.Fork(2);
            int Load(School s)
            {
                if (context is null) return 0;
                var key = PitcherLedgerKey.ForOpponent(s.Id, 1);
                return context.Ledger.PitchesWithin(key, context.MatchDay, 7) + 10 * (context.Ledger.RestDays(key, context.MatchDay) ?? 9);
            }
            var day = context?.MatchDay ?? 0;
            var salt = (int)((context?.AceRestSalt ?? 0UL) % 5UL);
            // 疲れた投手は打たれる（相手の得点が増える）＝台帳の中身が結果に出る。
            var awayRuns = r.NextInt(0, 6) + Load(home) / 70;
            var homeRuns = r.NextInt(0, 6) + Load(away) / 70;
            // 待ちを混ぜて、並列・同時実行のときの解く順をばらす（結果には効かない）。
            Thread.SpinWait(r.NextInt(0, 3000));
            replay = new MatchReplayRecord { Id = $"{away.Id}-{home.Id}-{context?.RoundsRemaining}-{context?.TieReplay}" };
            return new GameResult
            {
                AwayName = away.Name, HomeName = home.Name,
                AwayRuns = awayRuns, HomeRuns = homeRuns,
                AwayHits = awayRuns + (day % 4) + salt, HomeHits = homeRuns + (day % 3),
                InningsPlayed = awayRuns == homeRuns ? 15 : 9, TotalPitches = 0, PitcherChanges = 0,
                AwayPitching = new[]
                {
                    new PitchingLine("先", 21, 25, 5, 2, 3, 1, 60 + r.NextInt(0, 90), UniformNumber: 1),
                    new PitchingLine("継", 6, 8, 2, 1, 1, 0, 15 + r.NextInt(0, 30), UniformNumber: 10),
                },
                HomePitching = new[]
                {
                    new PitchingLine("先", 27, 30, 6, 2, 4, 1, 70 + r.NextInt(0, 90), UniformNumber: 1),
                },
            };
        }
    }

    /// <summary>自校の試合を台本どおりに決める（<paramref name="loseAt"/> 番目の試合で負ける。-1＝負けない）。球数も台帳へ入る。</summary>
    internal sealed class ScriptedManagerResolver : IPlayerMatchResolver
    {
        private readonly int _loseAt;
        private int _played;

        public ScriptedManagerResolver(int loseAt) => _loseAt = loseAt;

        public int MatchesPlayed => _played;

        public PlayerMatchDetail Resolve(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
            TournamentMatchContext? context = null)
        {
            var index = _played++;
            var win = index != _loseAt;
            var r = rng.Fork(2);
            var g = new GameResult
            {
                AwayName = opponent.Name, HomeName = manager.Name,
                AwayRuns = win ? 2 : 6, HomeRuns = win ? 5 : 1,
                AwayHits = 7, HomeHits = 8, InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
                // 相手校の投手は (校ID, 背番号) で台帳へ入る＝勝ち上がった相手の次の試合に効く（自校の山を除く理由）。
                AwayPitching = new[] { new PitchingLine("相", 24, 30, 8, 5, 4, 2, 100 + r.NextInt(0, 60), UniformNumber: 1) },
                HomePitching = new[] { new PitchingLine("自", 27, 33, 7, 2, 6, 3, 110, SourceId: 1, UniformNumber: 1) },
            };
            return new PlayerMatchDetail(g, ManagerIsAway: false);
        }

        public PlayerMatchLive BeginLive(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
            TournamentMatchContext? context = null) => throw new NotSupportedException();
    }

    internal static List<School> Field(int count, int baseId = 5000)
    {
        var schools = new List<School>(count);
        for (var i = 0; i < count; i++)
            schools.Add(new School
            {
                Id = baseId + i, Name = $"架空{baseId + i}", PrefectureId = 13,
                Strength = 40 + (i * 37) % 45, Fame = 40 + (i * 13) % 30,
            });
        return schools;
    }

    internal sealed record RunResult(string Fingerprint, int PlannedFirst, int ComputedAfterLoss, int MatchesPlayed, int PublishedAtFirstLookahead);

    /// <summary>
    /// 大会を最後まで消化し、比べる中身を1本の文字列にする。<paramref name="inner"/> は裏カードの resolver
    /// （<paramref name="mode"/> が None 以外ならメモ化で包む）。<paramref name="published"/> は再生データの積み順。
    /// </summary>
    internal static RunResult Run(
        List<School> field, int managerIndex, ulong seed, int loseAt, bool thirdPlace, Mode mode, bool memoize,
        IBackgroundMatchResolver inner, Func<IReadOnlyList<string>> published, int parallelism = 4)
    {
        var log = new List<string>();
        var bg = memoize ? new MemoizingBackgroundResolver(inner) : inner;
        var manager = new ScriptedManagerResolver(loseAt);
        var runner = new TournamentRunner(
            field, field[managerIndex], Coeff, new Xoshiro256Random(seed), Schedule, "先読み", manager, bg,
            onBackgroundMatch: (a, h, g) => log.Add($"{a}-{h}:{g.AwayRuns}-{g.HomeRuns}/{g.AwayHits}-{g.HomeHits}"),
            thirdPlaceMatch: thirdPlace);

        var plannedFirst = 0;
        var publishedAtFirst = -1;
        BracketLookahead? la = null;
        Task? concurrent = null;
        if (mode == Mode.OnceBeforeFirstMatch)
        {
            la = runner.CreateLookahead();
            plannedFirst = la?.PlannedCards ?? 0;
            var before = published().Count;
            la?.RunToEnd(parallelism);
            // 先読みで解いた試合の再生データは、まだ積まれていない（積むのはランナーが記録したとき）。
            publishedAtFirst = published().Count - before;
        }
        else if (mode == Mode.Concurrent)
        {
            la = runner.CreateLookahead();
            plannedFirst = la?.PlannedCards ?? 0;
            var started = la;
            concurrent = started is null ? null : Task.Run(() => started.RunToEnd(parallelism));
        }

        while (!runner.Finished)
        {
            if (mode == Mode.StepAroundMatches)
            {
                if (la is null || la.Completed)
                {
                    la = runner.CreateLookahead();
                    if (plannedFirst == 0) plannedFirst = la?.PlannedCards ?? 0;
                }
                la?.StepRound(parallelism);
            }
            if (mode != Mode.None) runner.PrefetchCurrentRoundBackgroundCards(parallelism);
            runner.PlayNextPlayerMatch();
            if (mode == Mode.StepAroundMatches) la?.StepRound(parallelism);   // 試合の後も、試合の前に作った写しのまま続ける
        }

        concurrent?.Wait();
        var computedBefore = runner.BackgroundCardsComputed;
        while (runner.BracketResolutionPending)
        {
            if (mode != Mode.None) runner.PrefetchCurrentRoundBackgroundCards(parallelism);   // BracketFinishSim と同じ
            runner.StepBracketResolution();
        }
        var computedAfterLoss = runner.BackgroundCardsComputed - computedBefore;

        return new RunResult(
            Fingerprint(runner, log, published()), plannedFirst, computedAfterLoss, manager.MatchesPlayed, publishedAtFirst);
    }

    internal static string Fingerprint(TournamentRunner runner, IReadOnlyList<string> log, IReadOnlyList<string> published)
    {
        var sb = new StringBuilder();
        var view = runner.BuildBracketView();
        sb.Append("champion=").Append(view.ChampionName).Append('/').Append(view.ChampionId).Append('\n');
        foreach (var m in view.Matches) sb.Append(m).Append('\n');
        foreach (var r in view.Rounds)
            foreach (var c in r.Cards)
                sb.Append(c.Round).Append(':').Append(c.SlotIndex).Append(' ')
                  .Append(c.Top).Append(" | ").Append(c.Bottom).Append(" played=").Append(c.IsPlayed).Append('\n');
        var state = runner.CaptureState();
        foreach (var o in state.PitchLedger) sb.Append(o).Append('\n');
        foreach (var c in state.Cards) sb.Append(c).Append('\n');
        sb.Append("log:\n");
        foreach (var l in log) sb.Append(l).Append('\n');
        sb.Append("replays:\n");
        foreach (var p in published) sb.Append(p).Append('\n');
        return sb.ToString();
    }

    private static (RunResult Plain, RunResult Lookahead, LedgerEchoResolver LookaheadInner) Compare(
        int count, int managerIndex, ulong seed, int loseAt, bool thirdPlace, Mode mode)
    {
        var plainInner = new LedgerEchoResolver();
        var plain = Run(Field(count), managerIndex, seed, loseAt, thirdPlace, Mode.None, memoize: false,
            plainInner, plainInner.PublishedSnapshot);
        var inner = new LedgerEchoResolver();
        var warm = Run(Field(count), managerIndex, seed, loseAt, thirdPlace, mode, memoize: true,
            inner, inner.PublishedSnapshot);
        return (plain, warm, inner);
    }

    /// <summary>
    /// 出場校数（2の冪・不戦勝まじり）×自校の位置×自校が負けるラウンド（1回戦〜優勝）×3位決定戦の有無×先読みの回し方の
    /// すべてで、先読み無しとバイト一致する。作り物の resolver なので速い＝組み合わせを広く振る。
    /// </summary>
    [Theory]
    [InlineData(8, false)]
    [InlineData(11, true)]
    [InlineData(16, true)]
    [InlineData(23, false)]
    [InlineData(32, false)]
    [InlineData(45, true)]
    [InlineData(64, false)]
    public void Lookahead_MatchesPlain_ForEveryLossRound(int count, bool thirdPlace)
    {
        var rounds = TournamentRecorder.RoundsRemaining(count >= 2 ? 1 << (int)Math.Ceiling(Math.Log2(count)) : 2);
        var cases = new List<(int ManagerIndex, ulong Seed, int LoseAt, Mode Mode)>();
        foreach (var mode in new[] { Mode.OnceBeforeFirstMatch, Mode.StepAroundMatches, Mode.Concurrent })
            for (var loseAt = -1; loseAt <= rounds; loseAt++)
                cases.Add(((int)((uint)(loseAt + 3) * 7 % (uint)count), (ulong)(count * 100 + loseAt + 2), loseAt, mode));

        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(cases, c =>
        {
            var (plain, warm, _) = Compare(count, c.ManagerIndex, c.Seed, c.LoseAt, thirdPlace, c.Mode);
            if (plain.Fingerprint != warm.Fingerprint)
                failures.Add($"count={count} mgr={c.ManagerIndex} seed={c.Seed} loseAt={c.LoseAt} third={thirdPlace} mode={c.Mode}");
            if (plain.MatchesPlayed != warm.MatchesPlayed)
                failures.Add($"自校の試合数が違う: {c}");
        });
        Assert.True(failures.IsEmpty, string.Join("\n", failures));
    }

    /// <summary>
    /// 先読みが実際に効いている: 32校で1回戦負けなら、初戦の前に 31−5＝26 試合を先読みでき、敗退後に新たに解くのは
    /// 2回戦〜決勝の自校の山の4試合だけ（先読みしないと 30 試合）。先読みで解いた試合の再生データは、ランナーが
    /// 記録するまで積まれない。
    /// </summary>
    [Fact]
    public void Lookahead_LeavesOnlyManagerPathCards_AfterFirstRoundLoss()
    {
        var plainInner = new LedgerEchoResolver();
        var memoOnly = Run(Field(32), 0, 77UL, loseAt: 0, thirdPlace: false, Mode.None, memoize: true,
            plainInner, plainInner.PublishedSnapshot);
        var inner = new LedgerEchoResolver();
        var warm = Run(Field(32), 0, 77UL, loseAt: 0, thirdPlace: false, Mode.OnceBeforeFirstMatch, memoize: true,
            inner, inner.PublishedSnapshot);

        Assert.Equal(memoOnly.Fingerprint, warm.Fingerprint);
        Assert.Equal(26, warm.PlannedFirst);
        Assert.Equal(0, warm.PublishedAtFirstLookahead);
        Assert.Equal(4, warm.ComputedAfterLoss);
        // 先読みしない: 2回戦8＋準々決勝4＋準決勝2＋決勝1の全部（引き分けの再試合はそれぞれ1つと数える＝15以上）
        Assert.True(memoOnly.ComputedAfterLoss >= 15, $"先読みしないのに負けた後に解いた試合が {memoOnly.ComputedAfterLoss}");
    }

    /// <summary>
    /// 引き分け（再試合）が先読みで解いたカードにも起きる（作り物の resolver の得点は 0〜5 の一様＝6回に1回は同点）。
    /// 再試合の回ごとの Fork・同じ試合日の記録の扱いが本解決と同じであること（バイト一致）を、再試合が実際に起きた上で確かめる。
    /// </summary>
    [Fact]
    public void Lookahead_WithTieReplays_MatchesPlain()
    {
        var (plain, warm, inner) = Compare(64, 5, 2240UL, loseAt: 0, thirdPlace: false, Mode.OnceBeforeFirstMatch);
        Assert.True(inner.TieReplaysComputed > 0, "先読みの中で再試合が1つも起きない＝検査にならない");
        Assert.Equal(plain.Fingerprint, warm.Fingerprint);
    }

    /// <summary>
    /// 3位決定戦のある大会で自校が準決勝で負けると、3位決定戦を待つ間は決勝が自校の山の外になる＝決勝を先読みできる。
    /// 3位決定戦そのものは先読みしない（自校が出る）。
    /// </summary>
    [Fact]
    public void ThirdPlacePending_LooksAheadOnlyTheFinal()
    {
        var inner = new LedgerEchoResolver();
        var runner = new TournamentRunner(
            Field(16), Field(16)[0], Coeff, new Xoshiro256Random(9), Schedule, "3位", new ScriptedManagerResolver(loseAt: 2),
            new MemoizingBackgroundResolver(inner), thirdPlaceMatch: true);
        runner.PlayNextPlayerMatch();   // 1回戦（16校＝4ラウンド）
        runner.PlayNextPlayerMatch();   // 準々決勝
        runner.PlayNextPlayerMatch();   // 準決勝で負ける
        Assert.False(runner.Finished);
        Assert.Equal(BracketMatch.ThirdPlaceRoundName, runner.RoundName);

        var la = runner.CreateLookahead();
        Assert.NotNull(la);
        Assert.Equal(1, la!.PlannedCards);
    }

    /// <summary>先読みできない場面では作らない（メモ化でない resolver・自校の大会が終わった後）。</summary>
    [Fact]
    public void CreateLookahead_IsNull_WhenItCannotHelp()
    {
        var plain = new TournamentRunner(
            Field(16), Field(16)[0], Coeff, new Xoshiro256Random(3), Schedule, "素", new ScriptedManagerResolver(0),
            new LedgerEchoResolver());
        Assert.Null(plain.CreateLookahead());

        var runner = new TournamentRunner(
            Field(16), Field(16)[0], Coeff, new Xoshiro256Random(3), Schedule, "終", new ScriptedManagerResolver(0),
            new MemoizingBackgroundResolver(new LedgerEchoResolver()));
        Assert.NotNull(runner.CreateLookahead());
        runner.PlayNextPlayerMatch();   // 1回戦負け
        Assert.True(runner.Finished);
        Assert.Null(runner.CreateLookahead());   // 残りは BracketFinishSim がラウンドごとに解く
    }

    /// <summary>
    /// ラウンドの途中でやめた先読み（観戦に入った・セーブやロードの前に止めた）は、そのラウンドの記録を捨ててラウンドを進めない。
    /// そのまま終えても（<paramref name="resume"/>＝false）、自校の試合を挟んでから同じ写しのまま続けても（true）、
    /// 解き終えたカードはキャッシュに残って使われ、結果は先読み無しと一致する。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InterruptedLookahead_StillMatchesPlain(bool resume)
    {
        var plainInner = new LedgerEchoResolver();
        var plain = Run(Field(32), 3, 5UL, loseAt: 2, thirdPlace: false, Mode.None, memoize: false,
            plainInner, plainInner.PublishedSnapshot);

        var inner = new LedgerEchoResolver();
        var log = new List<string>();
        var runner = new TournamentRunner(
            Field(32), Field(32)[3], Coeff, new Xoshiro256Random(5), Schedule, "先読み", new ScriptedManagerResolver(2),
            new MemoizingBackgroundResolver(inner),
            onBackgroundMatch: (a, h, g) => log.Add($"{a}-{h}:{g.AwayRuns}-{g.HomeRuns}/{g.AwayHits}-{g.HomeHits}"));
        var la = runner.CreateLookahead()!;
        Assert.True(la.StepRound(4));                        // 1回戦（自校のカード以外）
        var resolvedAfterFirst = la.ResolvedCards;
        var budget = 3;
        Assert.True(la.StepRound(1, () => budget-- > 0));    // 2回戦の途中でやめる（続きがある）
        Assert.False(la.Completed);
        Assert.Equal(resolvedAfterFirst + 3, la.ResolvedCards);

        runner.PlayNextPlayerMatch();                          // 自校の1回戦（勝つ）
        if (resume) la.RunToEnd(4);                            // 試合の前に作った写しのまま、2回戦からやり直して最後まで
        if (resume) Assert.True(la.Completed);
        while (!runner.Finished) runner.PlayNextPlayerMatch();
        while (runner.BracketResolutionPending) runner.StepBracketResolution();

        Assert.Equal(plain.Fingerprint, Fingerprint(runner, log, inner.PublishedSnapshot()));
    }
}

/// <summary>
/// 本物の裏カード（<see cref="BackgroundMatchResolver"/>＝1球単位のフルシム・エース温存・登板間隔の回復）でも、
/// 先読みあり／なしがバイト一致すること（issue #2240）。重いので組み合わせは絞り、<see cref="BracketLookaheadTests"/> と
/// クラスを分けて並列に回す。
/// </summary>
public sealed class BracketLookaheadFullSimTests
{
    private sealed class Collector : IMatchReplayCollector
    {
        public readonly List<string> Ids = new();
        public NotableReason Evaluate(School away, School home) => NotableReason.PrefectureTop;

        public void Collect(MatchReplayRecord record)
        {
            lock (Ids) Ids.Add(record.Id);
        }
    }

    [Theory]
    [InlineData(16, 4, 31UL, 0, false, BracketLookaheadTests.Mode.Concurrent)]
    [InlineData(16, 0, 8UL, 2, true, BracketLookaheadTests.Mode.StepAroundMatches)]
    [InlineData(16, 9, 12UL, -1, false, BracketLookaheadTests.Mode.OnceBeforeFirstMatch)]
    public void FullSim_Lookahead_MatchesPlain(
        int count, int managerIndex, ulong seed, int loseAt, bool thirdPlace, BracketLookaheadTests.Mode mode)
    {
        var plainReplays = new Collector();
        var plain = BracketLookaheadTests.Run(
            BracketLookaheadTests.Field(count, 8000), managerIndex, seed, loseAt, thirdPlace, BracketLookaheadTests.Mode.None,
            memoize: false,
            new BackgroundMatchResolver(new NationRosters(new AiRosterDeps()), new GameContext(), 1, replays: plainReplays),
            () => plainReplays.Ids.ToArray());

        var replays = new Collector();
        var warm = BracketLookaheadTests.Run(
            BracketLookaheadTests.Field(count, 8000), managerIndex, seed, loseAt, thirdPlace, mode, memoize: true,
            new BackgroundMatchResolver(new NationRosters(new AiRosterDeps()), new GameContext(), 1, replays: replays),
            () => { lock (replays.Ids) return replays.Ids.ToArray(); });

        Assert.True(warm.PlannedFirst > 0, "先読みの計画が空＝検査にならない");
        Assert.NotEmpty(plainReplays.Ids);
        Assert.Equal(plain.Fingerprint, warm.Fingerprint);
    }
}
