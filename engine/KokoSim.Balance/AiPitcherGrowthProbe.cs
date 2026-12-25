using System.Globalization;
using System.Text;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Balance;

/// <summary>
/// AI校の投手の成長が球種表に乗っているか（issue #2958）と、それで試合の手応えがどれだけ動くかの計測。係数は動かさない。
/// 相手校は実ゲームと同じ永続ロスター（<see cref="AiRosterFactory.Bootstrap"/>＋<see cref="AiTeamBuilder.Build"/>）で組む
/// （<see cref="StrengthTeamFactory.Create"/> は球種表と PitchRank が最初から揃っているので、この不具合を測れない）。
/// </summary>
public static class AiPitcherGrowthProbe
{
    private static readonly double[] Strengths = { 35, 45, 55, 65, 75 };

    private static School SchoolOf(int id, double strength)
        => new() { Id = id, Name = "架空" + id, PrefectureId = 13, Strength = strength, Fame = 45 };

    private static Team AiTeam(int id, double strength, AiRosterDeps deps)
    {
        var school = SchoolOf(id, strength);
        return AiTeamBuilder.Build(AiRosterFactory.Bootstrap(school, 1, deps), school, 1, deps);
    }

    /// <summary>ゲーム開始直後の自校（TierMatchupSimulation の自校と同じ組み方）。</summary>
    private static Team ManagerTeam(IRandomSource rng, string name, RosterCoefficients coeff)
    {
        var list = new List<DevelopingPlayer>();
        for (var grade = 1; grade <= 3; grade++)
            foreach (var p in ProspectGenerator.Intake(grade, coeff, rng))
            {
                p.Grade = grade;
                list.Add(p);
            }
        StartingRoster.PreTrain(list);
        return RosterTeamBuilder.Build(list, name);
    }

    private static double AwayWinRate(GameSimulation.Stats st)
        => (double)(st.Games - st.HomeWins - st.Ties) / System.Math.Max(1, st.Games - st.Ties);

    public static string Report(int games, int schools, ulong seed)
    {
        var c = CultureInfo.InvariantCulture;
        var deps = new AiRosterDeps();
        var coeff = deps.Roster;
        var sb = new StringBuilder();
        sb.AppendLine("# AI校の投手の成長と球種表（issue #2958）");
        sb.AppendLine();
        sb.AppendLine(c, $"- シード {seed} ／ 学校 {schools} 校×強さ ／ 1マス {games} 試合 ／ 係数: C#既定（実ゲームと同じ）");
        sb.AppendLine();

        // ① 学年×強さの「球種表の各球のランク − PitchRank」（投手に寄った選手・怪物を除く）と、エースの値。
        sb.AppendLine("## ① 球種表 − PitchRank（表示Lv・投手に寄った選手の全球の平均）");
        sb.AppendLine();
        sb.AppendLine("| 強さ | 1年 | 2年 | 3年 | エースの PitchRank | エースの球種表の平均 |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var s in Strengths)
        {
            var gaps = new List<double>[4] { new(), new(), new(), new() };
            var aceRank = new List<double>();
            var aceRep = new List<double>();
            for (var id = 1; id <= schools; id++)
            {
                var school = SchoolOf(id, s);
                var roster = AiRosterFactory.Bootstrap(school, 1, deps);
                foreach (var p in roster.Players)
                {
                    if (p.Phenom.IsPhenom() || p.Grade is < 1 or > 3) continue;
                    var a = p.Snapshot.Pitching;
                    if (a.Repertoire is not { Count: > 0 } rep) continue;
                    foreach (var slot in rep) gaps[p.Grade].Add(slot.Rank - a.PitchRank);
                }
                var team = AiTeamBuilder.Build(roster, school, 1, deps);
                if ((team.StartingPitcher ?? team.BattingOrder.FirstOrDefault(x => x.Position == KokoSim.Engine.Match.Field.FieldPosition.Pitcher))?.Pitching is { } ace)
                {
                    aceRank.Add(ace.PitchRank);
                    aceRep.Add(ace.EffectiveRepertoire.Average(x => x.Rank));
                }
            }
            string M(List<double> xs) => xs.Count == 0 ? "-" : xs.Average().ToString("+0.0;-0.0;0.0", c);
            sb.AppendLine(c, $"| {s:F0} | {M(gaps[1])} | {M(gaps[2])} | {M(gaps[3])} | {aceRank.Average():F1} | {aceRep.Average():F1} |");
        }
        sb.AppendLine();

        // ② 自校（開始直後）vs 相手校（永続ロスター）。自校は先攻。
        sb.AppendLine("## ② 自校（開始直後）vs 相手校（永続ロスター）");
        sb.AppendLine();
        sb.AppendLine("| 相手の強さ | 自校の得点（＝相手の失点） | 相手の得点 | 自校の勝率 |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var s in Strengths)
        {
            var opp = s;
            var st = GameSimulation.Run(games, seed + (ulong)s, teamFactory: (rng, name, isAway) => isAway
                ? ManagerTeam(rng, name, coeff)
                : AiTeam(rng.NextInt(1, 1_000_000), opp, deps));
            sb.AppendLine(c, $"| {s:F0} | {(double)st.TotalAwayTeamRuns / games:F2} | {(double)st.TotalHomeTeamRuns / games:F2} | {AwayWinRate(st):P1} |");
        }
        sb.AppendLine();

        // ③ 格下 vs 格上（どちらも永続ロスター・格下の上振れ込み）。格下は先攻。
        sb.AppendLine("## ③ 格下 vs 格上（どちらも永続ロスター・格下の上振れ込み）");
        sb.AppendLine();
        sb.AppendLine("| 格下 | 格上 | 格下の得点 | 格上の得点 | 格下の勝率 |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var (lo, hi) in new[] { (35.0, 45.0), (45.0, 55.0), (55.0, 65.0), (65.0, 75.0), (45.0, 65.0), (55.0, 75.0) })
        {
            var (l, h) = (lo, hi);
            var st = GameSimulation.Run(games, seed + 500 + (ulong)(l * 100 + h), teamFactory: (rng, name, isAway) =>
                AiTeam(rng.NextInt(1, 1_000_000), isAway ? l : h, deps));
            sb.AppendLine(c, $"| {lo:F0} | {hi:F0} | {(double)st.TotalAwayTeamRuns / games:F2} | {(double)st.TotalHomeTeamRuns / games:F2} | {AwayWinRate(st):P1} |");
        }
        sb.AppendLine();
        sb.AppendLine("勝率は先攻の勝ち÷（試合−引き分け）。");
        return sb.ToString();
    }
}
