using System.Globalization;
using System.Text;
using KokoSim.Config;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Balance;

/// <summary>
/// 極端な値の検査（設計書25 段階5）。台帳の能力を表示1／99（<see cref="AbilityDefinition.ExtremeLow"/>／<see cref="AbilityDefinition.ExtremeHigh"/>）に
/// したチームと全員50のチームを戦わせ、①例外が出ない ②試合が終わる ③どちらのチームの打率・K%・BB%・本塁打率・1試合の得点も
/// 健全範囲（<c>ability_sensitivity.extremes</c>）に収まる、を見る。1つずつ振る場合に加えて、全能力を同時に極端にしたチーム
/// （<see cref="AllId"/>）も測る。測るだけで、解決式・係数は変えない。
/// </summary>
public static class AbilityExtremes
{
    /// <summary>全能力を同時に極端にしたチームの Id（known_defects の鍵）。</summary>
    public const string AllId = "all";

    /// <summary>known_defects の side（低い側／高い側）。</summary>
    public const string LowSide = "extreme_low";
    public const string HighSide = "extreme_high";

    /// <summary>1つの測定。<see cref="Cell"/> が null のときは <see cref="Failure"/>（例外・終わらない）か未実行。</summary>
    public sealed record Row(string Id, string Label, bool High, AbilitySweep.Cell? Cell, string? Failure);

    public sealed record Result(int Games, ulong Seed, IReadOnlyList<Row> Rows);

    public static string SideOf(bool high) => high ? HighSide : LowSide;

    /// <summary>1つの能力（または全部）を極端にしたチーム。</summary>
    public static Team Apply(Team team, IEnumerable<AbilityDefinition> abilities, bool high)
    {
        foreach (var a in abilities)
        {
            var v = high ? a.ExtremeHigh : a.ExtremeLow;
            team = AbilitySweep.Mutate(team, a.Scope, p => a.Apply(p, v));
        }
        return team;
    }

    /// <summary>
    /// 全部測る。1条件が <paramref name="cellTimeout"/> 以内に終わらなければ、その条件を「試合が終わらない」として残りを測らず止める
    /// （終わらない試合は Parallel.For を止めてしまうので、検査自身が固まらないように別タスクで待つ）。
    /// <paramref name="gamesById"/> は条件ごとの試合数（yaml の <c>extremes.games_by_ability</c>・鍵＝台帳の Id か <see cref="AllId"/>・issue #2216）。
    /// 無い条件は <paramref name="games"/>。
    /// </summary>
    public static Result Run(int games, ulong seed, string? coefficientsPath = null, IReadOnlySet<string>? only = null,
        TimeSpan? cellTimeout = null, IReadOnlyDictionary<string, int>? gamesById = null)
    {
        var timeout = cellTimeout ?? TimeSpan.FromMinutes(5);
        // 打ち間違いの Id は何も測らず合格に見える（issue #1232 と同じ・#3092）ので、知らない Id は止める。all＝全能力の条件。
        if (only is not null)
        {
            var unknown = only.Where(id => id != AllId && AbilityCatalog.All.All(a => a.Id != id)).ToList();
            if (unknown.Count > 0)
                throw new UsageException($"--only に知らない能力 Id: {string.Join(", ", unknown)}（使える Id: {AllId}, {string.Join(", ", AbilityCatalog.All.Select(a => a.Id))}）");
        }
        var cases = new List<(string Id, string Label, IReadOnlyList<AbilityDefinition> Abilities)>();
        foreach (var a in AbilityCatalog.All)
        {
            if (only is null || only.Contains(a.Id)) cases.Add((a.Id, a.Label, new[] { a }));
        }
        if (only is null || only.Contains(AllId)) cases.Add((AllId, "全能力", AbilityCatalog.All));

        var opponent = AbilitySweep.UniformTeam("相手校");
        var rows = new List<Row>();
        foreach (var (id, label, abilities) in cases)
        {
            var n = gamesById is not null && gamesById.TryGetValue(id, out var g) ? g : games;
            foreach (var high in new[] { false, true })
            {
                var focus = Apply(AbilitySweep.UniformTeam("自校"), abilities, high);
                var task = Task.Run(() => AbilitySweep.Measure(id, label, high ? 1 : 0, focus, opponent, n, seed, coefficientsPath));
                try
                {
                    if (!task.Wait(timeout))
                    {
                        rows.Add(new Row(id, label, high, null, $"試合が終わらない（{timeout.TotalSeconds:0}秒たっても {n} 試合が終わらない）"));
                        return new Result(games, seed, rows);
                    }
                    rows.Add(new Row(id, label, high, task.Result, null));
                }
                catch (AggregateException ex)
                {
                    var inner = ex.Flatten().InnerExceptions.First();
                    rows.Add(new Row(id, label, high, null, $"例外 {inner.GetType().Name}: {inner.Message}"));
                }
            }
        }
        return new Result(games, seed, rows);
    }

    /// <summary>報告に書く水準（Lv の能力は表示1／99・最速は km/h・調子は 20／80）。</summary>
    public static string LevelLabel(string id, bool high)
    {
        if (id == AllId) return high ? "99" : "1";
        var a = AbilityCatalog.Get(id);
        var v = high ? a.ExtremeHigh : a.ExtremeLow;
        if (a.Unit != AbilityCatalog.LvUnit) return $"{v:0}{a.Unit}";
        return v == AbilityCatalog.ExtremeLowLevel ? "1" : v == AbilityCatalog.ExtremeHighLevel ? "99" : AbilityCatalog.Disp(v).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>範囲を外れた1件。<see cref="Id"/>／<see cref="Side"/> は known_defects の鍵（ability／side）。</summary>
    public sealed record Violation(string Id, string Side, string Detail, int? KnownIssue);

    /// <summary>1つの測定が範囲を外れた理由（空＝健全）。自軍・相手の両方を見る。</summary>
    public static IReadOnlyList<string> Problems(AbilitySweep.Cell c, ExtremeTargets bands)
    {
        var list = new List<string>();
        void Check(string who, string what, double v, Band band)
        {
            if (double.IsNaN(v) || !band.Contains(v)) list.Add($"{who}の{what} {v.ToString("0.000", CultureInfo.InvariantCulture)}（範囲 {band.Min:0.###}〜{band.Max:0.###}）");
        }
        void Side(string who, AbilitySweep.Totals t, double runsPerGame)
        {
            if (t.PlateAppearances == 0) { list.Add($"{who}の打席が0"); return; }
            Check(who, "打率", t.AtBats > 0 ? (double)t.Hits / t.AtBats : double.NaN, bands.BattingAverage);
            Check(who, "K%", (double)t.Strikeouts / t.PlateAppearances, bands.StrikeoutRate);
            Check(who, "BB%", (double)t.Walks / t.PlateAppearances, bands.WalkRate);
            Check(who, "本塁打率", (double)t.HomeRuns / t.PlateAppearances, bands.HomeRunRate);
            Check(who, "1試合の得点", runsPerGame, bands.RunsPerGame);
        }
        Side("自軍", c.Focus, c.RunsFor);
        Side("相手", c.Opponent, c.RunsAgainst);
        return list;
    }

    /// <summary>範囲を外れた測定と、失敗（例外・終わらない）。</summary>
    public static IReadOnlyList<Violation> Violations(Result r, AbilitySensitivityTargets targets)
    {
        var bands = targets.Extremes ?? new ExtremeTargets();
        var list = new List<Violation>();
        foreach (var row in r.Rows)
        {
            var side = SideOf(row.High);
            var known = targets.KnownDefects.FirstOrDefault(d => d.Ability == row.Id && d.Side == side)?.Issue;
            if (row.Failure is { } f) { list.Add(new Violation(row.Id, side, f, known)); continue; }
            var problems = Problems(row.Cell!, row.Id == AllId ? bands.All ?? bands : bands);
            if (problems.Count > 0) list.Add(new Violation(row.Id, side, string.Join("／", problems), known));
        }
        return list;
    }

    public static string Report(Result r, AbilitySensitivityTargets? targets = null)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("# 極端な値（設計書25 段階5）");
        sb.AppendLine();
        sb.AppendLine($"- 1条件あたり {r.Games} 試合・シード {r.Seed}。能力を表示1／99（物理 {AbilityCatalog.ExtremeLowLevel}／{AbilityCatalog.ExtremeHighLevel}・最速は 100km/h／165km/h・弾道と性格は 1／99・調子は ±1）にしたチームと全員50のチームを戦わせる。");
        sb.AppendLine("- 打撃の指標は、自軍＝能力を変えたチームが打ったとき／相手＝全員50のチームが打ったとき。引き分け＝延長上限まで決着しなかった試合。");
        sb.AppendLine();
        sb.AppendLine("| 条件 | 水準 | 自軍 打率 | K% | BB% | HR% | 得点 | 相手 打率 | K% | BB% | HR% | 得点 | 引き分け | 判定 |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        var violations = targets is null ? new List<Violation>() : Violations(r, targets).ToList();
        foreach (var row in r.Rows)
        {
            var level = LevelLabel(row.Id, row.High);
            var v = violations.FirstOrDefault(x => x.Id == row.Id && x.Side == SideOf(row.High));
            // 期待（targets）が無いときは判定していない＝「OK」と書かない。失敗（例外・終わらない）は期待によらず NG
            var mark = targets is null
                ? (row.Failure is null ? "判定なし" : "**NG（失敗）**")
                : v is null ? "OK" : v.KnownIssue is { } n ? $"NG（既知 #{n}）" : "**NG（新しい穴）**";
            if (row.Cell is null)
            {
                sb.AppendLine($"| {row.Label} | {level} | {string.Concat(Enumerable.Repeat("- | ", 11))}{mark}: {row.Failure} |");
                continue;
            }
            var x = row.Cell;
            sb.AppendLine(c, $"| {row.Label} | {level} | {x.BatterAverage:F3} | {x.BatterStrikeoutRate:P1} | {x.BatterWalkRate:P1} | {x.BatterHomeRunRate:P2} | {x.RunsFor:F2}"
                + $" | {x.OpponentAverage:F3} | {x.PitcherStrikeoutRate:P1} | {x.PitcherWalkRate:P1} | {x.PitcherHomeRunRate:P2} | {x.RunsAgainst:F2}"
                + $" | {x.CappedGames} | {mark} |");
        }
        sb.AppendLine();
        if (targets is not null)
        {
            sb.AppendLine(violations.Count == 0
                ? "- 範囲外・例外・終わらない試合: なし"
                : "- 範囲外・例外・終わらない試合: " + string.Join("／", violations.Select(x =>
                    $"{x.Id}/{x.Side}: {x.Detail}{(x.KnownIssue is { } n ? $"（既知 #{n}）" : "")}")));
        }
        return sb.ToString();
    }
}
