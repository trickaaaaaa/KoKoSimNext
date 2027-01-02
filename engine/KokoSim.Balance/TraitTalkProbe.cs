using System.Globalization;
using System.Text;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Balance;

/// <summary>
/// 成績から見える特徴の会話（issue #3672）の、話題の目印を選ぶための測定。同じ顔ぶれのチームに1年ぶんの試合を2回させ、
/// 「1年目に目立った選手が、2年目も同じ側に居るか」（＝運でなく実力を映すか）と、どの能力と結びつくかを、目印の候補ごとに出す。
/// 会話の判定には能力を使わない。能力は、言った特徴が当たっているかの確認にだけ使う。
/// </summary>
public static class TraitTalkProbe
{
    /// <summary>目印の候補。Plus−Minus の差を見る候補（左右の差など）は Minus を持つ。Fastball＝ストレートだけで見る球種別の指標。</summary>
    private sealed record Mark(string Name, string Plus, string? Minus = null, bool Pitcher = false, bool Fastball = false, int MinSample = 0);

    private static readonly Mark[] Marks =
    {
        new("打球の速さ", "B13"), new("打球の角度", "B15"), new("強い打球の割合", "B4"), new("ゴロの割合", "B6"), new("フライの割合", "B7"), new("長打力 ISO", "A19"),
        new("ボール球を振る割合", "C3"), new("四球の割合", "A16"), new("バットに当てる割合", "C4"), new("三振の割合", "A17"),
        new("変化球に当てる割合", "C4@G16"), new("直球に当てる割合", "C4@G15"), new("変化球と直球の差", "C4@G16", "C4@G15"),
        new("左投手と右投手の打率の差", "A23", "A22"), new("得点圏の打率", "A21"), new("終盤の打率の差", "A12@G10", "A12"),
        new("盗塁の成功率", "A25", MinSample: 8), new("内野の難しい打球", "H1"), new("外野の難しい打球", "H2"), new("併殺", "H5"), new("盗塁阻止率", "H7", MinSample: 10),
        new("ストライクの割合", "PC9", Pitcher: true), new("四球 BB/9", "D15", Pitcher: true), new("空振りの割合", "PC7", Pitcher: true), new("三振の割合（投手）", "D9", Pitcher: true),
        new("直球の空振り率", "F9", Pitcher: true, Fastball: true), new("直球を当てられる割合", "F10", Pitcher: true, Fastball: true), new("直球の被打率", "F11", Pitcher: true, Fastball: true),
        new("ゴロの割合（投手）", "PB6", Pitcher: true), new("強い打球の割合（投手）", "PB4", Pitcher: true), new("本塁打 HR/9", "D16", Pitcher: true),
        new("左打者と右打者の差", "D12", "D11", Pitcher: true), new("終盤の被打率の差", "D10@G10", "D10", Pitcher: true),
    };

    private static readonly (string Name, Func<Player, double> Of)[] BatterAbilities =
    {
        ("ミート", p => p.Contact), ("パワー", p => p.Power), ("弾道", p => p.LaunchTendency), ("選球眼", p => p.Discipline), ("走力", p => p.Speed), ("肩", p => p.ArmStrength),
        ("送球", p => p.ThrowAccuracy), ("守備", p => p.Fielding), ("捕球", p => p.Catching), ("盗塁", p => p.Steal), ("走塁", p => p.Baserunning), ("精神", p => p.Mental),
    };

    private static readonly (string Name, Func<Player, double> Of)[] PitcherAbilities =
    {
        ("球速", p => p.Pitching.MaxVelocityKmh), ("制球", p => p.Pitching.Control), ("スタミナ", p => p.Pitching.StaminaPitches), ("球威", p => p.Pitching.Repertoire?.FirstOrDefault(x => x.Type == PitchType.Fastball)?.Power ?? 50),
        ("変化球の数", p => p.Pitching.Repertoire?.Count(x => x.Type != PitchType.Fastball) ?? 0), ("変化球の質", p => p.Pitching.Repertoire?.Where(x => x.Type != PitchType.Fastball).Select(x => (double)x.Power).DefaultIfEmpty(0).Max() ?? 0), ("精神", p => p.Mental),
    };

    public static string Run(int teams, int gamesPerYear, ulong seed, double strength)
    {
        var ctx = new GameContext(); var a = new AnalyticsCoefficients();
        var own = Enumerable.Range(0, teams).Select(t => Make(strength, seed * 1_000_003UL + (ulong)t, 1 + t * 100)).ToArray();
        var stores = new AnalyticsEventStore[teams * 2];
        Parallel.For(0, teams * 2, k =>
        {
            int t = k / 2, year = k % 2; var store = stores[k] = new AnalyticsEventStore();
            for (var i = 0; i < gamesPerYear; i++)
            {
                var g = (ulong)(k * gamesPerYear + i); var opp = Make(strength, seed * 7_000_003UL + 500_000UL + g, 900_000); var away = i % 2 == 0;
                var r = GameEngine.Play(away ? own[t] : opp, away ? opp : own[t], ctx, new Xoshiro256Random(seed * 13_000_027UL + g));
                store.Add(GameEventFactory.From(r, new GameEventHeader { Year = year + 1, Sequence = i, Kind = TournamentKind.Summer, IsOfficial = true, OpponentId = 1, OpponentTier = Tier.D, ManagerIsAway = away }));
            }
        });

        var players = own.SelectMany((team, t) => team.BattingOrder.Concat(team.Reserves).Append(team.StartingPitcher).Where(p => p is not null).Select(p => p!)
            .GroupBy(p => p.SourceId).Select(g => (Team: t, P: g.First()))).ToArray();
        var rows = new (double? Y1, double? Y2)[Marks.Length, players.Length];
        Parallel.For(0, players.Length, i =>
        {
            var (t, p) = players[i]; var key = new PlayerKey(MatchRecordBook.ManagerKey, p.SourceId!.Value);
            for (var y = 0; y < 2; y++)
            {
                var calc = new MetricCalculator(stores[t * 2 + y], null, a, zone: ctx.StrikeZone);
                int pa = stores[t * 2 + y].PlateAppearancesOf(key).Count(), bf = stores[t * 2 + y].BattersFacedBy(key).Count();
                for (var m = 0; m < Marks.Length; m++)
                {
                    var mark = Marks[m]; if (mark.Pitcher ? bf < 120 : pa < 60) continue;
                    var q = new AnalyticsQuery(key) { PitchType = mark.Fastball ? PitchType.Fastball : null };
                    var v = calc.EvaluateKeys(mark.Minus is null ? new[] { mark.Plus } : new[] { mark.Plus, mark.Minus }, q);
                    if (v.Values.Any(x => x.State != MetricState.Normal) || (mark.MinSample > 0 && v[mark.Plus].Denominator < mark.MinSample)) continue;
                    var x = v[mark.Plus].Value!.Value - (mark.Minus is null ? 0 : v[mark.Minus].Value!.Value);
                    if (y == 0) rows[m, i].Y1 = x; else rows[m, i].Y2 = x;
                }
            }
        });

        var sb = new StringBuilder();
        L(sb, $"# 会話の目印の候補（issue #3672）");
        L(sb, $"強さ{strength:0}のチーム {teams} 個・1年 {gamesPerYear} 試合を2年ぶん・シード {seed}。「2年目も」＝1年目に上位（下位）15%だった選手が、2年目も真ん中より同じ側にいた割合（まったくの運なら50%）。");
        L(sb, $"");
        L(sb, $"| 目印 | 人数 | 10% | 50% | 90% | 2年の一致 r | 上位は2年目も | 下位は2年目も | 結びつく能力 |");
        L(sb, $"|---|---:|---:|---:|---:|---:|---:|---:|---|");
        for (var m = 0; m < Marks.Length; m++)
        {
            var both = Enumerable.Range(0, players.Length).Where(i => rows[m, i].Y1 is not null && rows[m, i].Y2 is not null).Select(i => (players[i].P, Y1: rows[m, i].Y1!.Value, Y2: rows[m, i].Y2!.Value)).ToList();
            if (both.Count < 30) { L(sb, $"| {Marks[m].Name} {Marks[m].Plus} | {both.Count} | 少なすぎて測れない | | | | | | |"); continue; }
            var s1 = both.Select(x => x.Y1).OrderBy(x => x).ToArray(); double med2 = AnalyticsProfile.Q(both.Select(x => x.Y2).OrderBy(x => x).ToArray(), .5), hi = AnalyticsProfile.Q(s1, .85), lo = AnalyticsProfile.Q(s1, .15);
            double Stay(IEnumerable<(Player P, double Y1, double Y2)> who, int side) { var w = who.ToList(); return w.Count == 0 ? double.NaN : 100.0 * w.Count(x => side > 0 ? x.Y2 > med2 : x.Y2 < med2) / w.Count; }
            var ab = (Marks[m].Pitcher ? PitcherAbilities : BatterAbilities).Select(f => (f.Name, R: AnalyticsProfile.Corr(both.Select(x => f.Of(x.P)), both.Select(x => (x.Y1 + x.Y2) / 2)))).Where(x => Math.Abs(x.R) > 0.2).OrderByDescending(x => Math.Abs(x.R)).Take(3);
            L(sb, $"| {Marks[m].Name} {Marks[m].Plus}{(Marks[m].Minus is { } n ? "−" + n : "")} | {both.Count} | {AnalyticsProfile.Q(s1, .1):0.000} | {AnalyticsProfile.Q(s1, .5):0.000} | {AnalyticsProfile.Q(s1, .9):0.000} | {AnalyticsProfile.Corr(both.Select(x => x.Y1), both.Select(x => x.Y2)):0.00} | {Stay(both.Where(x => x.Y1 >= hi), 1):0}% | {Stay(both.Where(x => x.Y1 <= lo), -1):0}% | {string.Join("・", ab.Select(x => $"{x.Name} {x.R.ToString("+0.00;-0.00", CultureInfo.InvariantCulture)}"))} |");
        }
        return sb.ToString();
    }

    private static Team Make(double strength, ulong seed, int firstId)
    {
        var t = StrengthTeamFactory.Create(strength, firstId >= 900_000 ? "相手" : "自校", new Xoshiro256Random(seed)) with { Tactics = new AiTacticsBrain(new AiProfile(TacticalSense: 50, TierRank: 3, SchoolStyle.TotalBaseball)) };
        var map = new Dictionary<Player, Player>(ReferenceEqualityComparer.Instance); Player Id(Player p) => map.TryGetValue(p, out var q) ? q : map[p] = p with { SourceId = firstId + map.Count };
        return t with { BattingOrder = t.BattingOrder.Select(Id).ToArray(), Reserves = t.Reserves.Select(Id).ToArray(), StartingPitcher = t.StartingPitcher is { } sp ? Id(sp) : null, Captain = t.Captain is { } c ? Id(c) : null };
    }

    private static void L(StringBuilder sb, FormattableString s) => sb.AppendLine(FormattableString.Invariant(s));
}
