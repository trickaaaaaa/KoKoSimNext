using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Stats;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 自県プレフェッチ（#試合開始前ロード短縮）の決定論回帰。<see cref="MemoizingBackgroundResolver"/> と
/// <see cref="TournamentRunner.PrefetchCurrentRoundBackgroundCards"/> を使い「暇な時間に現ラウンドを先に解いて
/// 温める→本流はキャッシュ命中で進む」経路が、プレフェッチ無しの素の全国フルシムと <b>バイト一致</b>すること
/// （champion・全校の全ボックススコア）を検証する。これが崩れると観戦結果や成績が観測タイミングで変わる。
/// </summary>
public sealed class BackgroundPrefetchTests
{
    internal static readonly NationCoefficients Coeff = new();
    internal static readonly TournamentSchedule Schedule = new();

    internal static List<School> MakePrefecture(int baseId, int count)
    {
        var schools = new List<School>(count);
        for (var i = 0; i < count; i++)
            schools.Add(new School
            {
                Id = baseId + i,
                Name = $"架空{baseId + i}",
                PrefectureId = 13,
                Strength = 40 + (i * 37) % 45,
                Fame = 40 + (i * 13) % 30,
            });
        return schools;
    }

    /// <summary>プレフェッチ無し（素のフルシム）で最後まで消化。</summary>
    private static (string? Champion, NationTournamentStats Stats) RunPlain(List<School> schools, ulong seed)
    {
        var stats = new NationTournamentStats();
        var bg = new BackgroundMatchResolver(new NationRosters(new AiRosterDeps()), new GameContext(), 1, stats);
        var runner = new TournamentRunner(
            schools, schools[0], Coeff, new Xoshiro256Random(seed), Schedule, "素", null, bg);
        while (!runner.Finished) runner.PlayNextPlayerMatch();
        runner.DrainBracketResolution();   // issue #529: 敗退後の残り消化は明示的に最後まで回す
        return (runner.ChampionName, stats);
    }

    /// <summary>各ラウンドを「先にプレフェッチ→本解決」で消化（Shell の運用を模す）。</summary>
    private static (string? Champion, NationTournamentStats Stats) RunPrefetched(List<School> schools, ulong seed)
    {
        var stats = new NationTournamentStats();
        var bg = new MemoizingBackgroundResolver(
            new BackgroundMatchResolver(new NationRosters(new AiRosterDeps()), new GameContext(), 1, stats));
        var runner = new TournamentRunner(
            schools, schools[0], Coeff, new Xoshiro256Random(seed), Schedule, "温", null, bg);
        while (!runner.Finished)
        {
            runner.PrefetchCurrentRoundBackgroundCards();   // 現ラウンド裏カードを先に温める
            runner.PlayNextPlayerMatch();                   // 本解決＝非自校カードはキャッシュ命中
        }
        runner.DrainBracketResolution();   // issue #529: 敗退後の残り消化は明示的に最後まで回す
        return (runner.ChampionName, stats);
    }

    internal static (int Hits, int AtBats, int K, int Runs) StatTotals(NationTournamentStats s)
    {
        int Sum(Func<PlayerStats, int> pick) => s.Schools.OrderBy(x => x).Sum(
            id => s.ForSchool(id)!.Players.Values.Sum(pick));
        return (Sum(p => p.Batting.Hits), Sum(p => p.Batting.AtBats),
                Sum(p => p.Pitching.StrikeOuts), Sum(p => p.Batting.Runs));
    }

    [Theory]
    [InlineData(16, 42UL)]
    [InlineData(16, 7UL)]
    [InlineData(32, 123UL)]
    [InlineData(11, 999UL)]   // 2の冪でない＝不戦勝が混じる
    public void Prefetched_MatchesPlain_ChampionAndAllBoxScores(int count, ulong seed)
    {
        var plain = RunPlain(MakePrefecture(1000, count), seed);
        var pref = RunPrefetched(MakePrefecture(1000, count), seed);

        Assert.Equal(plain.Champion, pref.Champion);
        Assert.Equal(StatTotals(plain.Stats), StatTotals(pref.Stats));

        // 学校集合と、全校・全選手の打撃・投球の行まで一致（畳み込みが1カード1回・同一結果）。
        Assert.Equal(
            plain.Stats.Schools.OrderBy(x => x),
            pref.Stats.Schools.OrderBy(x => x));
        Assert.Equal(StatsDigest(plain.Stats), StatsDigest(pref.Stats));
    }

    /// <summary>全校・全選手の成績の指紋（NationalTournamentEngineTests.StatsDigest と同じ形）。</summary>
    internal static string StatsDigest(NationTournamentStats stats)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var schoolId in stats.Schools.OrderBy(x => x))
        {
            var book = stats.ForSchool(schoolId)!;
            sb.Append(schoolId).Append(':');
            foreach (var (pid, line) in book.Players.OrderBy(kv => kv.Key))
                sb.Append(pid).Append('#')
                  .Append(line.Batting.Hits).Append('/')
                  .Append(line.Batting.AtBats).Append('/')
                  .Append(line.Pitching.StrikeOuts).Append('/')
                  .Append(line.Pitching.Outs).Append(';');
            sb.Append('|');
        }
        return sb.ToString();
    }

    /// <summary>
    /// 並列プレフェッチ（Shell の運用＝resolver は畳まず、ランナーが記録時に畳む）が素のフルシムとバイト一致すること。
    /// 試合開始前の待ちを縮めるため Shell は複数コアで先読みする＝並び順で結果が変わってはいけない。
    /// </summary>
    [Theory]
    [InlineData(32, 42UL)]
    [InlineData(11, 999UL)]
    public void ParallelPrefetch_MatchesPlain(int count, ulong seed)
    {
        var plain = RunPlain(MakePrefecture(4000, count), seed);

        var schools = MakePrefecture(4000, count);
        var stats = new NationTournamentStats();
        var bg = new MemoizingBackgroundResolver(
            new BackgroundMatchResolver(new NationRosters(new AiRosterDeps()), new GameContext(), 1, stats: null));
        var runner = new TournamentRunner(
            schools, schools[0], Coeff, new Xoshiro256Random(seed), Schedule, "並", null, bg,
            onBackgroundMatch: (a, h, g) => stats.FoldMatch(a, h, g));
        while (!runner.Finished)
        {
            runner.PrefetchCurrentRoundBackgroundCards(maxParallelism: 4);
            runner.PlayNextPlayerMatch();
        }
        runner.DrainBracketResolution();

        Assert.Equal(plain.Champion, runner.ChampionName);
        Assert.Equal(StatTotals(plain.Stats), StatTotals(stats));
        foreach (var id in plain.Stats.Schools)
            Assert.Equal(
                plain.Stats.ForSchool(id)!.Players.Values.Sum(p => p.Batting.Hits),
                stats.ForSchool(id)!.Players.Values.Sum(p => p.Batting.Hits));
    }

    /// <summary>
    /// 1カードずつの仕事（<see cref="ITournamentRunner.CurrentRoundPrefetchJobs"/>）を逆順に1つずつ回しても、
    /// 素のフルシムとバイト一致すること。ブラウザ版はコマごとに少しずつ回す（#1588）＝順も刻みも変わる。
    /// </summary>
    [Theory]
    [InlineData(32, 42UL)]
    [InlineData(11, 999UL)]
    public void PrefetchJobs_RunInAnyOrder_MatchPlain(int count, ulong seed)
    {
        var plain = RunPlain(MakePrefecture(4000, count), seed);

        var schools = MakePrefecture(4000, count);
        var stats = new NationTournamentStats();
        var bg = new MemoizingBackgroundResolver(
            new BackgroundMatchResolver(new NationRosters(new AiRosterDeps()), new GameContext(), 1, stats: null));
        var runner = new TournamentRunner(
            schools, schools[0], Coeff, new Xoshiro256Random(seed), Schedule, "刻", null, bg,
            onBackgroundMatch: (a, h, g) => stats.FoldMatch(a, h, g));
        var warmed = 0;
        while (!runner.Finished)
        {
            var jobs = runner.CurrentRoundPrefetchJobs();
            for (var i = jobs.Count - 1; i >= 0; i--) { jobs[i](); warmed++; }
            runner.PlayNextPlayerMatch();
        }
        runner.DrainBracketResolution();

        Assert.True(warmed > 0, "仕事が1つも返らない＝先読みが効いていない");
        Assert.Equal(plain.Champion, runner.ChampionName);
        Assert.Equal(StatTotals(plain.Stats), StatTotals(stats));
        foreach (var id in plain.Stats.Schools)
            Assert.Equal(
                plain.Stats.ForSchool(id)!.Players.Values.Sum(p => p.Batting.Hits),
                stats.ForSchool(id)!.Players.Values.Sum(p => p.Batting.Hits));
    }

    /// <summary>
    /// 自校敗退後の残りブラケット消化も、ラウンドごとに並列で先読みしてから本解決しても、素のフルシムと
    /// バイト一致すること（秋の県大会のあとの待ちを縮める・issue #1747）。
    /// </summary>
    [Theory]
    [InlineData(32, 42UL)]
    [InlineData(32, 7UL)]
    [InlineData(11, 999UL)]
    public void BracketResolution_ParallelPrefetchPerRound_MatchesPlain(int count, ulong seed)
    {
        var plain = RunPlain(MakePrefecture(4000, count), seed);

        var schools = MakePrefecture(4000, count);
        var stats = new NationTournamentStats();
        var bg = new MemoizingBackgroundResolver(
            new BackgroundMatchResolver(new NationRosters(new AiRosterDeps()), new GameContext(), 1, stats: null));
        var runner = new TournamentRunner(
            schools, schools[0], Coeff, new Xoshiro256Random(seed), Schedule, "残", null, bg,
            onBackgroundMatch: (a, h, g) => stats.FoldMatch(a, h, g));
        while (!runner.Finished) runner.PlayNextPlayerMatch();
        Assert.True(runner.BracketResolutionPending, "自校が早く負けず、残りの消化が無い＝検査にならない");

        var warmed = 0;
        while (runner.BracketResolutionPending)
        {
            warmed += runner.CurrentRoundPrefetchJobs().Count;
            runner.PrefetchCurrentRoundBackgroundCards(maxParallelism: 4);
            runner.StepBracketResolution();
        }

        Assert.True(warmed > 0, "敗退後のラウンドで先読みの仕事が1つも返らない");
        Assert.Equal(plain.Champion, runner.ChampionName);
        Assert.Equal(StatTotals(plain.Stats), StatTotals(stats));
        foreach (var id in plain.Stats.Schools)
            Assert.Equal(
                plain.Stats.ForSchool(id)!.Players.Values.Sum(p => p.Batting.Hits),
                stats.ForSchool(id)!.Players.Values.Sum(p => p.Batting.Hits));
    }

    [Fact]
    public void Prefetch_DoesNotDoubleFold_Stats()
    {
        // 同一ラウンドを2回プレフェッチしても（＝キャッシュ命中）成績が二重計上されない。
        var schools = MakePrefecture(2000, 8);
        var stats = new NationTournamentStats();
        var bg = new MemoizingBackgroundResolver(
            new BackgroundMatchResolver(new NationRosters(new AiRosterDeps()), new GameContext(), 1, stats));
        var runner = new TournamentRunner(schools, schools[0], Coeff, new Xoshiro256Random(5), Schedule, "重複", null, bg);

        runner.PrefetchCurrentRoundBackgroundCards();
        runner.PrefetchCurrentRoundBackgroundCards();   // 二度目は全ヒット
        var before = StatTotals(stats);
        runner.PlayNextPlayerMatch();                   // 本解決も命中（自校カードのみ新規）
        // 二重計上が無ければ、素の実行と最終的に一致する（下の全消化で担保）。
        while (!runner.Finished) { runner.PrefetchCurrentRoundBackgroundCards(); runner.PlayNextPlayerMatch(); }
        runner.DrainBracketResolution();   // issue #529: 敗退後の残り消化は明示的に最後まで回す

        var plain = RunPlain(MakePrefecture(2000, 8), 5);
        Assert.Equal(StatTotals(plain.Stats), StatTotals(stats));
    }

    [Fact]
    public void Prefetch_IsSafeNoop_WhenFinished()
    {
        var schools = MakePrefecture(3000, 4);
        var bg = new MemoizingBackgroundResolver(
            new BackgroundMatchResolver(new NationRosters(new AiRosterDeps()), new GameContext(), 1, new NationTournamentStats()));
        var runner = new TournamentRunner(schools, schools[0], Coeff, new Xoshiro256Random(3), Schedule, "終", null, bg);
        while (!runner.Finished) runner.PlayNextPlayerMatch();
        runner.DrainBracketResolution();   // issue #529: 敗退後の残り消化は明示的に最後まで回す

        var champBefore = runner.ChampionName;
        var computedBefore = runner.BackgroundCardsComputed;
        runner.PrefetchCurrentRoundBackgroundCards();   // 終了後は何もしない＝裏カードを新しく解かない
        Assert.Equal(computedBefore, runner.BackgroundCardsComputed);
        Assert.Equal(champBefore, runner.ChampionName);
    }
}

/// <summary>
/// 観るだけの甲子園・センバツの先読み（issue #2239）の決定論回帰。<see cref="BackgroundPrefetchTests"/> と同じ形で、
/// 自校が出ない進行体（<see cref="TournamentRunner.Spectated"/>）を「暇な時間に次のラウンドを温める→週送りで解く直前に
/// 残りを並列で温める→本解決」で消化しても、先読み無しとバイト一致することを確かめる。xUnit は同じクラスのテストを
/// 直列に回すので、重い <see cref="BackgroundPrefetchTests"/> とはクラスを分けて並列に回す（日常ループを延ばさない）。
/// </summary>
public sealed class SpectatedPrefetchTests
{
    /// <summary>観るだけの大会（自校が出ない）の進行体。全カードが裏試合で、週送りが <see cref="TournamentRunner.StepBracketResolution"/> で刻む。</summary>
    private static (TournamentRunner Runner, NationTournamentStats Stats, NationRosters Rosters) Spectated(
        List<School> schools, ulong seed, bool memoize)
    {
        var stats = new NationTournamentStats();
        var rosters = new NationRosters(new AiRosterDeps());
        IBackgroundMatchResolver bg = new BackgroundMatchResolver(rosters, new GameContext(), 1, stats: null);
        if (memoize) bg = new MemoizingBackgroundResolver(bg);
        var runner = TournamentRunner.Spectated(
            schools, BackgroundPrefetchTests.Coeff, new Xoshiro256Random(seed), BackgroundPrefetchTests.Schedule, "観", bg, isNationalTournament: true,
            onBackgroundMatch: (a, h, g) => stats.FoldMatch(a, h, g));
        return (runner, stats, rosters);
    }

    private static void AssertSameResults(
        (string? Champion, NationTournamentStats Stats) expected, string? champion, NationTournamentStats stats)
    {
        Assert.Equal(expected.Champion, champion);
        Assert.Equal(BackgroundPrefetchTests.StatTotals(expected.Stats), BackgroundPrefetchTests.StatTotals(stats));
        Assert.Equal(expected.Stats.Schools.OrderBy(x => x), stats.Schools.OrderBy(x => x));
        foreach (var id in expected.Stats.Schools)
            Assert.Equal(
                expected.Stats.ForSchool(id)!.Players.Values.Sum(p => p.Batting.Hits),
                stats.ForSchool(id)!.Players.Values.Sum(p => p.Batting.Hits));
    }

    /// <summary>
    /// 観るだけの甲子園・センバツの Shell の運用（入った直後とラウンドを解いた後に次のラウンドを裏で温め、週送りでは
    /// 解く直前に残りを並列で温めてから本解決）が、先読み無しで1ラウンドずつ解いた結果とバイト一致すること。
    /// 49校＝夏の甲子園の出場校数（不戦勝が混じる）。
    /// </summary>
    [Theory]
    [InlineData(49, 42UL)]
    public void Spectated_IdleAndParallelPrefetch_MatchesPlain(int count, ulong seed)
    {
        var plain = Spectated(BackgroundPrefetchTests.MakePrefecture(6000, count), seed, memoize: false);
        Assert.True(plain.Runner.BracketResolutionPending, "観るだけの進行体なのに消化待ちになっていない");
        plain.Runner.DrainBracketResolution();

        var warm = Spectated(BackgroundPrefetchTests.MakePrefecture(6000, count), seed, memoize: true);
        var warmed = 0;
        warm.Runner.PrefetchCurrentRoundBackgroundCards(maxParallelism: 4);   // 入った直後の暇な時間
        while (warm.Runner.BracketResolutionPending)
        {
            warmed += warm.Runner.CurrentRoundPrefetchJobs().Count;
            warm.Runner.PrefetchCurrentRoundBackgroundCards(maxParallelism: 4);   // 週送りで解く直前（温め済みは命中）
            warm.Runner.StepBracketResolution();
            warm.Runner.PrefetchCurrentRoundBackgroundCards(maxParallelism: 4);   // 解いた後の暇な時間に次のラウンド
        }

        Assert.True(warmed > 0, "観るだけの大会で先読みの仕事が1つも返らない");
        AssertSameResults((plain.Runner.ChampionName, plain.Stats), warm.Runner.ChampionName, warm.Stats);
    }

    /// <summary>
    /// 次のラウンドを温めた後に全国のロスターが書き換わっても（年度替わり・AI校の代替わり・節目成長）、温めた結果を
    /// 捨ててから解けば、先読み無しで「書き換え後のロスターで解いた」結果とバイト一致すること。捨てないと古いロスターで
    /// 解いた結果が残ってずれる（＝捨てる手当てが要る）ことも確かめる。センバツの途中で年度がかわる・甲子園の途中で
    /// 3年が引退する、を模す。
    /// </summary>
    [Fact]
    public void Spectated_DiscardAfterRosterChange_MatchesPlain()
    {
        const int count = 16;
        const ulong seed = 11UL;

        var plain = Spectated(BackgroundPrefetchTests.MakePrefecture(7000, count), seed, memoize: false);
        plain.Runner.StepBracketResolution();
        plain.Rosters.RetireGraduatesAll();
        plain.Runner.DrainBracketResolution();

        (TournamentRunner Runner, NationTournamentStats Stats) RunWarm(bool discard)
        {
            var warm = Spectated(BackgroundPrefetchTests.MakePrefecture(7000, count), seed, memoize: true);
            warm.Runner.PrefetchCurrentRoundBackgroundCards(maxParallelism: 4);
            warm.Runner.StepBracketResolution();
            warm.Runner.PrefetchCurrentRoundBackgroundCards(maxParallelism: 4);   // 次のラウンドを古いロスターで温める
            if (discard) warm.Runner.DiscardPrefetchedBackgroundCards();
            warm.Rosters.RetireGraduatesAll();
            while (warm.Runner.BracketResolutionPending)
            {
                warm.Runner.PrefetchCurrentRoundBackgroundCards(maxParallelism: 4);
                warm.Runner.StepBracketResolution();
            }
            return (warm.Runner, warm.Stats);
        }

        var discarded = RunWarm(discard: true);
        AssertSameResults((plain.Runner.ChampionName, plain.Stats), discarded.Runner.ChampionName, discarded.Stats);

        var stale = RunWarm(discard: false);
        Assert.NotEqual(BackgroundPrefetchTests.StatTotals(plain.Stats), BackgroundPrefetchTests.StatTotals(stale.Stats));
    }
}
