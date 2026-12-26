using System;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;

namespace KokoSim.Balance;

/// <summary>
/// 敵AIの継投の出方をティア別に測る（issue #2370・計測専用。係数・帯・解決式は動かさない）。
/// 両軍とも同ティアの <see cref="EnemyAiFactory"/> 駆動で N 試合回し、1校1試合あたりの継投回数・継投0回の割合・
/// 先発の降板回・3回までに先発が替わる割合・継投の理由別の回数を出す。<c>AiSubstitutionFrequencyTests</c> の目安
/// （継投回数の下限）が割れそうなとき、何が動いたのかを理由別に切り分けるために使う。
/// 理由は <see cref="AiTacticsBrain.PitchingChangeObserver"/>（見るだけ・試合は1ビットも変わらない）から取る。
/// </summary>
public static class ReliefFrequency
{
    private static readonly (string Tier, double Strength)[] TierPoints =
    {
        ("G", 25), ("F", 35), ("E", 45), ("D", 55), ("C", 65), ("B", 75), ("A", 85), ("S", 92),
    };

    private const int ReasonCount = 5; // PitchingChangeReason の数（Fatigue/WeeklyLimit/Blowup/CloseLate/Rattled）

    public sealed record TierRow(
        string Tier, int TeamGames, double ReliefPerTeamGame, double NoReliefRate,
        double StarterExitInning, double StarterOutByThirdRate, double[] ReasonsPerTeamGame);

    private sealed class Acc
    {
        public long Reliefs, NoRelief, StarterOutByThird;
        public double StarterExitInningSum;
        public readonly long[] Reasons = new long[ReasonCount];

        public void Add(Acc o)
        {
            Reliefs += o.Reliefs; NoRelief += o.NoRelief; StarterOutByThird += o.StarterOutByThird;
            StarterExitInningSum += o.StarterExitInningSum;
            for (var i = 0; i < ReasonCount; i++) Reasons[i] += o.Reasons[i];
        }
    }

    /// <summary>ティア t・試合 g の乱数。連番の種だと別シードの試合が重なる（seed 42 と 7 で98%同じ）ので、Fork で独立にする（issue #3092）。</summary>
    public static IRandomSource GameRandom(ulong seed, int tier, int game)
        => new Xoshiro256Random(seed).Fork((ulong)tier).Fork((ulong)game);

    public static TierRow[] Run(int gamesPerTier, ulong seed, EnemyAiCoefficients? aiCoeff = null)
    {
        var rows = new TierRow[TierPoints.Length];
        for (var t = 0; t < TierPoints.Length; t++)
        {
            var (tier, strength) = TierPoints[t];
            var total = new Acc();
            var lk = new object();
            var tierRoot = new Xoshiro256Random(seed).Fork((ulong)t);
            var sense = (int)MathUtil.Clamp(20 + t * 10, 1, 99); // G=20 〜 S=90
            var tierIdx = t;

            Parallel.For(0, gamesPerTier, () => new Acc(), (g, _, acc) =>
            {
                var rng = tierRoot.Fork((ulong)g);
                var starterExit = new int[2]; // 先発が最初に替わった回（なければ 0）。[0]=ビジター [1]=ホーム
                Team Make(int side)
                {
                    var brain = EnemyAiFactory.BrainFor(School(strength, tierIdx, sense, id: side + 1), aiCoeff: aiCoeff);
                    brain.PitchingChangeObserver = (d, s) =>
                    {
                        acc.Reasons[(int)d.Reason]++;
                        if (s.PitcherIsStarter && starterExit[side] == 0) starterExit[side] = s.Inning;
                    };
                    return StrengthTeamFactory.Create(strength, side == 0 ? "AwayAI" : "HomeAI", rng) with { Tactics = brain };
                }
                var away = Make(0);
                var home = Make(1);

                var result = GameEngine.Play(away, home, new GameContext { CapturePitches = true }, rng);
                var reliefsBySide = new int[2];
                foreach (var ev in result.SubstitutionLog)
                    foreach (var e in ev.Entries)
                        if (e.Kind == SubstitutionEntryKind.Relief) { acc.Reliefs++; reliefsBySide[ev.TeamIsAway ? 0 : 1]++; }
                for (var side = 0; side < 2; side++)
                {
                    if (reliefsBySide[side] == 0) acc.NoRelief++;
                    // 先発が一度も替わらなければ9回として数える（投球回ではなく「降りた回」）。
                    acc.StarterExitInningSum += starterExit[side] == 0 ? 9 : starterExit[side];
                    if (starterExit[side] is >= 1 and <= 3) acc.StarterOutByThird++;
                }
                return acc;
            }, acc => { lock (lk) total.Add(acc); });

            var teamGames = gamesPerTier * 2.0;
            var reasons = new double[ReasonCount];
            for (var i = 0; i < ReasonCount; i++) reasons[i] = total.Reasons[i] / teamGames;
            rows[t] = new TierRow(tier, gamesPerTier * 2, total.Reliefs / teamGames, total.NoRelief / teamGames,
                total.StarterExitInningSum / teamGames, total.StarterOutByThird / teamGames, reasons);
        }
        return rows;
    }

    private static School School(double strength, int tierRank, int sense, int id)
        => new() { Id = id, Name = $"T{tierRank}", PrefectureId = 0, Strength = strength, Style = SchoolStyle.Standard, TacticalSense = sense };

    public static string Report(TierRow[] rows, int gamesPerTier, ulong seed)
    {
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.AppendLine("# 敵AIの継投の出方（ティア別・issue #2370）");
        sb.AppendLine();
        sb.AppendLine(ci, $"各ティア {gamesPerTier} 試合（両軍＝{gamesPerTier * 2} 校試合）・seed {seed}・両軍とも同ティアの `EnemyAiFactory` 駆動。標準誤差は継投回数でおおよそ ±0.02（4000校試合）。");
        sb.AppendLine();
        sb.AppendLine("| ティア | 継投回数/校試合 | 継投0回の割合 | 先発の降板回の平均※ | 3回までに先発が替わる割合 | 理由: 疲れ | 理由: 週の上限 | 理由: 崩れ | 理由: 僅差終盤 | 理由: 動揺 |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var r in rows)
        {
            sb.AppendLine(ci,
                $"| {r.Tier} | {r.ReliefPerTeamGame:F2} | {r.NoReliefRate:P0} | {r.StarterExitInning:F2} | {r.StarterOutByThirdRate:P1} | " +
                $"{r.ReasonsPerTeamGame[(int)PitchingChangeReason.Fatigue]:F2} | {r.ReasonsPerTeamGame[(int)PitchingChangeReason.WeeklyLimit]:F2} | " +
                $"{r.ReasonsPerTeamGame[(int)PitchingChangeReason.Blowup]:F2} | {r.ReasonsPerTeamGame[(int)PitchingChangeReason.CloseLate]:F2} | " +
                $"{r.ReasonsPerTeamGame[(int)PitchingChangeReason.Rattled]:F2} |");
        }
        sb.AppendLine();
        sb.AppendLine("※ 先発が降りた回の番号の平均（継投が無ければ9回として数える）。投球回ではなく「降りた回」なので、実際の投球回はこれより0.5〜1回ほど短い。");
        sb.AppendLine("理由の回数は采配AIが交代を決めた回数（継投回数は交代ログの数）。");
        return sb.ToString();
    }
}
