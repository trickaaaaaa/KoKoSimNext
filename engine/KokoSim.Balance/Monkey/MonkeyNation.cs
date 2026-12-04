using System.Diagnostics;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Season;

namespace KokoSim.Balance.Monkey;

/// <summary>
/// 全国・キャリアの乱打（設計書26 §7・M4）。全国シムを何年も回して、例外・選手IDの重複・優勝校が1校でないこと・
/// 組み合わせ表の不整合を見る。年数・校数は縮小の印（<c>y=</c>）で減らせる。
/// </summary>
internal static class MonkeyNation
{
    public static readonly string[] SimplifyCodes = { "y=1", "y=2", "nocareer", "notournament", "norosters" };

    public static CaseOutcome Run(MonkeyCase c)
    {
        var sw = Stopwatch.StartNew();
        var failures = new List<MonkeyFailure>();
        var years = c.Value("y") is { } y ? int.Parse(y) : 2 + (int)(c.Seed % 3);

        void Stage(string name, Action body)
        {
            try { body(); }
            catch (Exception e)
            {
                failures.Add(new($"exception:{e.GetType().Name}@{MonkeyMatch.TopEngineFrame(e)}", $"[{name}] {e.GetType().Name}: {e.Message}"));
            }
        }

        NationHistory? history = null;
        Stage("nation", () =>
        {
            history = NationEngine.Run(years, new SchoolNameVocab(), new NationCoefficients(), new Xoshiro256Random(c.Seed));
            CheckNation(history, years, failures);
        });

        if (history is not null && !c.Has("notournament"))
            Stage("tournament", () => CheckTournaments(history.FinalNation, c.Seed, failures));
        if (history is not null && !c.Has("norosters"))
            Stage("rosters", () => CheckRosters(history.FinalNation, years, c.Seed, failures));
        if (!c.Has("nocareer"))
            Stage("career", () => CheckCareer(years, c.Seed, failures));

        return new CaseOutcome(c, failures, $"全国{years}年（校{history?.FinalNation.Schools.Count}）＋ロスター・組み合わせ・キャリア", null, sw.Elapsed);
    }

    private static void CheckNation(NationHistory h, int years, List<MonkeyFailure> failures)
    {
        var ids = new HashSet<int>();
        foreach (var s in h.FinalNation.Schools)
            if (!ids.Add(s.Id)) failures.Add(new("nation-duplicate-school-id", $"校ID {s.Id} が重複"));
        if (h.Years.Count != years) failures.Add(new("nation-year-count", $"年数 {h.Years.Count} / 期待 {years}"));
        foreach (var y in h.Years)
        {
            if (!ids.Contains(y.ChampionId)) failures.Add(new("nation-champion-unknown", $"{y.Year}年の優勝校ID {y.ChampionId} が全国に居ない"));
            if (y.TierCounts.Values.Sum() != h.FinalNation.Schools.Count)
                failures.Add(new("nation-tier-count", $"{y.Year}年のティア合計 {y.TierCounts.Values.Sum()} / 校数 {h.FinalNation.Schools.Count}"));
        }
    }

    // 組み合わせ表: 任意の参加校で勝ち残り戦が成立する（試合数＝参加校−1・優勝校は参加校の中に1校・勝ち数が回戦数を超えない）。
    private static void CheckTournaments(Nation n, ulong seed, List<MonkeyFailure> failures)
    {
        var rng = new Xoshiro256Random(seed ^ 0x544F_5552UL);
        var schools = n.Schools.Where(s => s.Id >= 0).ToList();
        for (var round = 0; round < 6; round++)
        {
            var size = round switch { 0 => 1, 1 => 2, 2 => 3, 3 => 16, _ => rng.NextInt(2, 65) };
            var entrants = schools.OrderBy(_ => rng.NextUInt64()).Take(size).ToList();
            var result = TournamentEngine.Run(entrants, new NationCoefficients(), rng.Fork((ulong)round + 1));
            var wins = result.WinsBySchool;
            var label = $"{size}校";
            if (!entrants.Any(e => e.Id == result.Champion.Id))
                failures.Add(new("tournament-champion-not-entrant", $"{label}: 優勝校が参加校に居ない"));
            if (wins.Values.Sum() != size - 1)
                failures.Add(new("tournament-match-count", $"{label}: 勝ち数合計 {wins.Values.Sum()} / 期待 {size - 1}"));
            var rounds = size <= 1 ? 0 : (int)Math.Ceiling(Math.Log2(size));
            if (wins.Values.Any(w => w > rounds))
                failures.Add(new("tournament-wins-over-rounds", $"{label}: 回戦数 {rounds} を超える勝ち数がある"));
            if (size > 1 && wins.TryGetValue(result.Champion.Id, out var cw) && cw < 1)
                failures.Add(new("tournament-champion-no-win", $"{label}: 優勝校の勝ちが0"));
            if (size > 1 && wins.Count(kv => kv.Value == rounds) > 1 && size == (1 << rounds))
                failures.Add(new("tournament-two-champions", $"{label}: 全勝（{rounds}勝）の学校が複数"));
        }
    }

    // ロスターの年送り: 校内の選手IDが重複せず、学年が1〜3で、その年のチームが組めて1試合が不変条件を守る。
    private static void CheckRosters(Nation n, int years, ulong seed, List<MonkeyFailure> failures)
    {
        var schools = n.Schools.Where(s => s.Id >= 0).Take(6).ToList();
        var rosters = new NationRosters(new AiRosterDeps());
        rosters.BootstrapAll(schools, 1);
        for (var year = 1; year <= years + 1; year++)
        {
            foreach (var s in schools)
            {
                if (!rosters.TryGet(s.Id, out var r)) { failures.Add(new("roster-missing", $"校{s.Id}の{year}年目ロスターが無い")); continue; }
                var ids = new HashSet<int>();
                foreach (var p in r.Players)
                {
                    if (!ids.Add(p.Id)) failures.Add(new("roster-duplicate-player-id", $"校{s.Id} {year}年目: 選手ID {p.Id} が重複"));
                    if (p.Grade is < 1 or > 3) failures.Add(new("roster-grade-range", $"校{s.Id} {year}年目: 学年 {p.Grade}"));
                }
                if (r.Players.Count == 0) failures.Add(new("roster-empty", $"校{s.Id} {year}年目: 在籍0人"));
            }
            var a = rosters.TeamFor(schools[0], year);
            var b = rosters.TeamFor(schools[1], year);
            var ctx = new GameContext();
            var result = GameEngine.Play(a with { Tactics = new StandardTacticsBrain() }, b with { Tactics = new StandardTacticsBrain() },
                ctx, new Xoshiro256Random(seed ^ (ulong)year));
            foreach (var v in MatchInvariants.Check(result, ctx)) failures.Add(new("roster-match-" + v.Name, $"{v.Detail}（校{schools[0].Id} vs 校{schools[1].Id}・{year}年目・試合シード {seed ^ (ulong)year}）"));
            rosters.AdvanceYearAll(schools, year + 1);
        }
    }

    private static void CheckCareer(int years, ulong seed, List<MonkeyFailure> failures)
    {
        var summary = SeasonEngine.Run(years, new SeasonContext(), new Xoshiro256Random(seed));
        if (summary.Years.Count != years) failures.Add(new("career-year-count", $"年数 {summary.Years.Count} / 期待 {years}"));
        foreach (var y in summary.Years)
            if (y.RosterCount <= 0) failures.Add(new("career-empty-roster", $"{y.Year}年の部員数 {y.RosterCount}"));
    }
}
