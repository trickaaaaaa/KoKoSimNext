using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;

namespace KokoSim.Balance;

/// <summary>
/// 夏の県大会を実際の地方大会の記録と同じ物差しで測る（issue #3434・計測専用。係数・帯・解決式は動かさない）。
/// 実測のある10県の1年目の夏を AI校同士で最後まで回し、四球・死球・三振・打率・得点と、戦った試合数ごとの与四死球率を出す。
/// 規則は自校の試合と同じ（決勝以外コールドあり・タイブレーク・週500球）。裏試合の今の規則（コールドなし・issue #3433）のまま測ると
/// 打席が増えて四死球率・得点がずれるため。
/// </summary>
public static class SummerPrefectureProfile
{
    /// <summary>実測のある10県（青森・山形・宮城・埼玉・千葉・神奈川・石川・静岡・愛知・徳島）の県ID。</summary>
    public static readonly IReadOnlyList<int> MeasuredPrefectures = new[] { 1, 5, 3, 10, 11, 13, 16, 21, 22, 35 };

    /// <summary>死球を四球と分けて記録している3県（青森・山形・石川）。四球と死球の内訳はここだけで比べる。</summary>
    public static readonly IReadOnlyList<int> SplitRecordedPrefectures = new[] { 1, 5, 16 };

    private const int CalendarYear = 2026;
    private const ulong NationSeed = 2026UL;
    private const ulong SummerForkKey = 9010UL;
    private const int GamesPlayedBuckets = 6; // 1〜5試合と6試合以上

    /// <summary>打撃側の合計（両軍計）。割り算は表示のときだけ。</summary>
    public sealed class Totals
    {
        public long Games, PlateAppearances, AtBats, Hits, Doubles, Triples, HomeRuns, Walks, HitByPitches, StrikeOuts;
        public long SacrificeHits, SacrificeFlies, Runs, Errors, DoublePlays, IntentionalWalks, Pitches, MercyGames;
        /// <summary>内野手が処理したゴロ（バントを除く）と、そのうち単打になった数。</summary>
        public long InfieldGrounders, InfieldHits;

        public void Add(Totals o)
        {
            Games += o.Games; PlateAppearances += o.PlateAppearances; AtBats += o.AtBats; Hits += o.Hits;
            Doubles += o.Doubles; Triples += o.Triples; HomeRuns += o.HomeRuns; Walks += o.Walks;
            HitByPitches += o.HitByPitches; StrikeOuts += o.StrikeOuts; SacrificeHits += o.SacrificeHits;
            SacrificeFlies += o.SacrificeFlies; Runs += o.Runs; Errors += o.Errors; DoublePlays += o.DoublePlays;
            IntentionalWalks += o.IntentionalWalks; Pitches += o.Pitches; MercyGames += o.MercyGames;
            InfieldGrounders += o.InfieldGrounders; InfieldHits += o.InfieldHits;
        }

        public double WalkRate => Rate(Walks, PlateAppearances);
        public double HitByPitchRate => Rate(HitByPitches, PlateAppearances);
        public double FreePassRate => Rate(Walks + HitByPitches, PlateAppearances);
        public double StrikeOutRate => Rate(StrikeOuts, PlateAppearances);
        public double Average => Rate(Hits, AtBats);
        public double Slugging => Rate(Hits + Doubles + 2 * Triples + 3 * HomeRuns, AtBats);
        public double RunsPerTeam => Rate(Runs, 2 * Games);
        public double SacrificeHitsPerTeam => Rate(SacrificeHits, 2 * Games);
        public double PlateAppearancesPerTeam => Rate(PlateAppearances, 2 * Games);
        public double ErrorsPerGame => Rate(Errors, Games);
        public double DoublePlaysPerGame => Rate(DoublePlays, Games);
        public double InfieldHitRate => Rate(InfieldHits, InfieldGrounders);
        public double PitchesPerPlateAppearance => Rate(Pitches, PlateAppearances);
        public double MercyRate => Rate(MercyGames, Games);
    }

    /// <summary>全体・分けて記録している3県・戦った試合数ごとの投手側（[0]=1試合 … [5]=6試合以上）。</summary>
    public sealed record Result(Totals All, Totals SplitRecorded, IReadOnlyList<(long Batters, long FreePasses)> ByGamesPlayed);

    private static double Rate(long a, long b) => b > 0 ? (double)a / b : 0.0;

    public static Result Run(IReadOnlyList<ulong> seeds, string? coefficientsPath = null, IReadOnlyList<int>? prefectures = null)
    {
        var prefs = (prefectures ?? MeasuredPrefectures).ToHashSet();
        var coeff = new NationCoefficients();
        var schedule = new TournamentSchedule().For(TournamentKind.Summer);
        var rules = new ModernRules();
        var nation = NationGenerator.Generate(HomeRunMeasurement.Vocab(), coeff, new Xoshiro256Random(NationSeed));
        var ctx = rules.ApplyTo(GameSimulation.BuildContext(coefficientsPath) with
        {
            Weather = WeatherModel.ForTournament(schedule, TournamentKind.Summer),
        }, CalendarYear);

        var jobs = (from seed in seeds
                    from region in SummerRegions.Build(nation.Prefectures)
                    where prefs.Contains(region.PrefectureId)
                    select (seed, region)).ToArray();
        // 1つの大会は中で直列に解く＝大会ごとに独立した乱数・名簿なので、並べても結果は同じ。合計は並びどおりに足す。
        var parts = new (Totals Totals, Dictionary<int, (int Games, long Batters, long FreePasses)> Schools)[jobs.Length];
        Parallel.For(0, jobs.Length, i => parts[i] = RunRegion(jobs[i].seed, jobs[i].region, nation, coeff, schedule, rules, ctx));

        var all = new Totals();
        var split = new Totals();
        var byGames = new (long Batters, long FreePasses)[GamesPlayedBuckets];
        for (var i = 0; i < jobs.Length; i++)
        {
            all.Add(parts[i].Totals);
            if (SplitRecordedPrefectures.Contains(jobs[i].region.PrefectureId)) split.Add(parts[i].Totals);
            foreach (var s in parts[i].Schools.Values)
            {
                var b = Math.Min(s.Games, GamesPlayedBuckets) - 1;
                byGames[b] = (byGames[b].Batters + s.Batters, byGames[b].FreePasses + s.FreePasses);
            }
        }
        return new Result(all, split, byGames);
    }

    private static (Totals, Dictionary<int, (int, long, long)>) RunRegion(
        ulong seed, SummerRegion region, Nation nation, NationCoefficients coeff, TournamentSchedule schedule,
        ModernRules rules, GameContext ctx)
    {
        var totals = new Totals();
        var schools = new Dictionary<int, (int Games, long Batters, long FreePasses)>();
        var rosters = new NationRosters(new AiRosterDeps { SeedMix = seed });
        BackgroundMatchResolver Resolver(bool mercy) => new(
            rosters, ctx with { MercyRuleEnabled = mercy }, 1, modernRules: rules, calendarYear: CalendarYear,
            brains: new EnemyAiBrainFactory(), onMatch: Collect, useRegionalStadiumTier: true, summerStadiums: true);

        void Collect(int awayId, int homeId, GameResult g)
        {
            totals.Games++;
            totals.Runs += g.AwayRuns + g.HomeRuns;
            totals.Errors += g.AwayErrors + g.HomeErrors;
            totals.DoublePlays += g.DoublePlayCount;
            totals.IntentionalWalks += g.IntentionalWalkCount;
            totals.Pitches += g.TotalPitches;
            if (g.MercyEnded) totals.MercyGames++;
            foreach (var l in g.AwayBatting.Concat(g.HomeBatting))
            {
                totals.PlateAppearances += l.PlateAppearances; totals.AtBats += l.AtBats; totals.Hits += l.Hits;
                totals.Doubles += l.Doubles; totals.Triples += l.Triples; totals.HomeRuns += l.HomeRuns;
                totals.Walks += l.Walks; totals.HitByPitches += l.HitByPitches; totals.StrikeOuts += l.StrikeOuts;
                totals.SacrificeHits += l.SacrificeHits; totals.SacrificeFlies += l.SacrificeFlies;
            }
            foreach (var e in g.Log)
            {
                // 打球の種類はバント・スクイズでは付かない＝打って転がしたゴロだけを数える。
                if (e.BattedClass is not (BattedBallClass.Grounder or BattedBallClass.Bouncer) || !IsInfielder(e.FieldedBy)) continue;
                totals.InfieldGrounders++;
                if (e.Result == PlateAppearanceResult.Single) totals.InfieldHits++;
            }
            Pitched(awayId, g.HomeBatting);
            Pitched(homeId, g.AwayBatting);
        }

        void Pitched(int schoolId, IReadOnlyList<BattingLine> opponents)
        {
            schools.TryGetValue(schoolId, out var s);
            schools[schoolId] = (s.Games + 1, s.Batters + opponents.Sum(l => (long)l.PlateAppearances),
                s.FreePasses + opponents.Sum(l => (long)(l.Walks + l.HitByPitches)));
        }

        var rng = new Xoshiro256Random(seed ^ SummerForkKey)
            .Fork(TournamentForkKeys.SummerPrefectureStream(region.PrefectureId, region.Split));
        TournamentRunner.Spectated(SummerRegions.Entrants(nation, region).ToList(), coeff, rng, schedule, region.Name,
            backgroundResolver: new MercyExceptFinal(Resolver(true), Resolver(false))).DrainBracketResolution();
        return (totals, schools);
    }

    private static bool IsInfielder(FieldPosition? p) => p is FieldPosition.Pitcher or FieldPosition.Catcher
        or FieldPosition.FirstBase or FieldPosition.SecondBase or FieldPosition.ThirdBase or FieldPosition.Shortstop;

    /// <summary>決勝だけコールドなし（自校の試合の規則と同じ）。</summary>
    private sealed class MercyExceptFinal : IBackgroundMatchResolver
    {
        private readonly BackgroundMatchResolver _mercy;
        private readonly BackgroundMatchResolver _final;
        public MercyExceptFinal(BackgroundMatchResolver mercy, BackgroundMatchResolver final) => (_mercy, _final) = (mercy, final);
        public GameResult Resolve(School away, School home, IRandomSource rng, TournamentMatchContext? context = null)
            => (context?.RoundsRemaining == 1 ? _final : _mercy).Resolve(away, home, rng, context);
    }

    public static string Report(Result r, IReadOnlyList<ulong> seeds)
    {
        var sb = new StringBuilder();
        string P(double v, int d = 1) => (v * 100).ToString("F" + d, CultureInfo.InvariantCulture) + "%";
        string N(double v, int d = 2) => v.ToString("F" + d, CultureInfo.InvariantCulture);
        var a = r.All;
        sb.AppendLine($"# 夏の県大会の成績（seed {string.Join("/", seeds)}・{a.Games:N0}試合・{a.PlateAppearances:N0}打席）");
        sb.AppendLine();
        sb.AppendLine("実際＝2026年夏の地方大会10県・938試合（issue #3434）。空欄は記録なし。");
        sb.AppendLine();
        sb.AppendLine("| 指標 | 実際 | ゲーム |");
        sb.AppendLine("|---|---:|---:|");
        void Row(string name, string real, string sim) => sb.AppendLine($"| {name} | {real} | {sim} |");
        Row("四死球率", "12.2%", P(a.FreePassRate));
        Row("四球率", "", P(a.WalkRate));
        Row("死球率", "", P(a.HitByPitchRate, 2));
        Row("四球率（分けて記録する3県）", "8.2%", P(r.SplitRecorded.WalkRate));
        Row("死球率（分けて記録する3県）", "2.5%", P(r.SplitRecorded.HitByPitchRate, 2));
        Row("打率", ".275", N(a.Average, 3));
        Row("長打率", "", N(a.Slugging, 3));
        Row("三振率", "14.0%", P(a.StrikeOutRate));
        Row("得点/チーム", "5.09", N(a.RunsPerTeam));
        Row("打席/チーム", "35.4", N(a.PlateAppearancesPerTeam, 1));
        Row("犠打/チーム", "1.87", N(a.SacrificeHitsPerTeam));
        Row("犠打率", "5.28%", P(Rate(a.SacrificeHits, a.PlateAppearances), 2));
        Row("本塁打率", "", P(Rate(a.HomeRuns, a.PlateAppearances), 2));
        Row("内野安打率（内野が処理したゴロ）", "", P(a.InfieldHitRate));
        Row("失策/試合", "", N(a.ErrorsPerGame));
        Row("併殺/試合", "", N(a.DoublePlaysPerGame));
        Row("球数/打席", "", N(a.PitchesPerPlateAppearance));
        Row("敬遠/試合", "", N(Rate(a.IntentionalWalks, a.Games), 3));
        Row("コールドの割合", "", P(a.MercyRate));
        sb.AppendLine();
        sb.AppendLine("| 戦った試合数 | 1 | 2 | 3 | 4 | 5 | 6以上 |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        sb.AppendLine("| 実際の与四死球率 | 15.0% | 12.4% | 11.5% | 10.1% | 9.9% | 8.9% |");
        sb.AppendLine("| ゲームの与四死球率 | " + string.Join(" | ", r.ByGamesPlayed.Select(b => P(Rate(b.FreePasses, b.Batters)))) + " |");
        return sb.ToString();
    }
}
