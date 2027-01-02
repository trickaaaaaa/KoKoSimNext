using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 相手校（敵AI）の交代活動量をティア別に実測する（issue #1046）。両軍とも同ティアの <see cref="EnemyAiFactory"/>
/// 駆動で N 試合回し、1校1試合あたりの「投手交代・代打・代走・守備固め」の回数を集計する。
/// 裏試合フルシムも自校戦も同じ <see cref="AiTacticsBrain"/>（<see cref="EnemyAiBrainFactory"/>）なので、
/// この計測が両経路を代表する。<see cref="StandardTacticsBrain"/> 駆動の統計帯（games_10k）は別経路＝ここでは触れない。
/// </summary>
[Trait("Category", "Heavy")]
public sealed class AiSubstitutionFrequencyTests
{
    private readonly ITestOutputHelper _out;

    public AiSubstitutionFrequencyTests(ITestOutputHelper output) => _out = output;

    // ティアごとの代表強さ（Tiers.FromStrength の帯の中央寄り）。
    internal static readonly (string Tier, double Strength)[] TierPoints =
    {
        ("G", 25), ("F", 35), ("E", 45), ("D", 55), ("C", 65), ("B", 75), ("A", 85), ("S", 92),
    };

    // 200 試合では ±0.1 揺れて生成の変化だけで E が 0.97 になった（#2056）。400 試合に増やした。
    internal const int GamesPerTier = 400;
    // C・A・S の投手交代は、目安の下限（C 0.65・A 0.45・S 0.40）に近い。400試合の揺れ（±0.03）では関係の無い変更で割るので、多く測る（±0.012）。
    private const int GamesNearFloor = 2000;

    /// <summary>1校1試合あたりの平均交代回数（投手交代/代打/代走/守備固め）。</summary>
    internal readonly record struct Freq(double Relief, double PinchHit, double PinchRun, double DefSub);

    /// <summary>
    /// ティア <paramref name="strength"/> の両軍 AI で <paramref name="games"/> 試合回し、1校1試合あたりの
    /// 種別別交代回数を返す（両軍＝2校ぶんを母数にする）。采配能力はティアに比例させ「上級ほど的確」を反映する。
    /// 校風は既定で型なし。ほかの校風を同じ測り方・同じ種で比べるとき（<see cref="TotalBaseballFrequencyTests"/>）だけ渡す。
    /// </summary>
    internal static Freq Measure(double strength, int tierRank, int games, ulong seed0, SchoolStyle style = SchoolStyle.Standard)
    {
        // CapturePitches=true で交代ログ（観測専用）を埋める。試合結果・乱数消費は不変（GameEngine 束縛窓のコメント）。
        var ctx = new GameContext { CapturePitches = true };
        var sense = (int)MathUtil.Clamp(20 + tierRank * 10, 1, 99); // G=20 〜 S=90
        long relief = 0, pinchHit = 0, pinchRun = 0, defSub = 0;
        var lk = new object();

        Parallel.For(0, games, () => (R: 0L, PH: 0L, PR: 0L, DS: 0L), (g, _, acc) =>
        {
            var rng = new Xoshiro256Random(seed0 + (ulong)g);
            var away = StrengthTeamFactory.Create(strength, "AwayAI", rng) with
            {
                Tactics = EnemyAiFactory.BrainFor(School(strength, tierRank, sense, id: 1, style)),
            };
            var home = StrengthTeamFactory.Create(strength, "HomeAI", rng) with
            {
                Tactics = EnemyAiFactory.BrainFor(School(strength, tierRank, sense, id: 2, style)),
            };
            var r = GameEngine.Play(away, home, ctx, rng);
            foreach (var ev in r.SubstitutionLog)
            {
                foreach (var e in ev.Entries)
                {
                    switch (e.Kind)
                    {
                        case SubstitutionEntryKind.Relief: acc.R++; break;
                        case SubstitutionEntryKind.PinchHit: acc.PH++; break;
                        case SubstitutionEntryKind.PinchRun: acc.PR++; break;
                        case SubstitutionEntryKind.DefensiveSub: acc.DS++; break;
                    }
                }
            }
            return acc;
        }, acc =>
        {
            lock (lk) { relief += acc.R; pinchHit += acc.PH; pinchRun += acc.PR; defSub += acc.DS; }
        });

        double teamGames = games * 2.0; // 両軍＝2校ぶん
        return new Freq(relief / teamGames, pinchHit / teamGames, pinchRun / teamGames, defSub / teamGames);
    }

    /// <summary>ティアごとの種の始まり（校風どうしを同じ試合で比べられるよう共有する）。</summary>
    internal static ulong SeedOf(int tierRank) => 0xA1_0000UL + (ulong)tierRank * 1000;

    private static School School(double strength, int tierRank, int sense, int id, SchoolStyle style)
        => new() { Id = id, Name = $"T{tierRank}", PrefectureId = 0, Strength = strength, Style = style, TacticalSense = sense };

    private static string BuildTable(IReadOnlyList<(string Tier, Freq F)> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("| ティア | 投手交代 | 代打 | 代走 | 守備固め |");
        sb.AppendLine("|---|---:|---:|---:|---:|");
        foreach (var (tier, f) in rows)
        {
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "| {0} | {1:F2} | {2:F2} | {3:F2} | {4:F2} |", tier, f.Relief, f.PinchHit, f.PinchRun, f.DefSub));
        }
        return sb.ToString();
    }

    private static string RepoRoot()
    {
        return TestData.RepoRoot;
    }

    [Fact]
    public void Measure_And_Report()
    {
        var rows = new List<(string Tier, Freq F)>();
        for (var i = 0; i < TierPoints.Length; i++)
        {
            var (tier, strength) = TierPoints[i];
            rows.Add((tier, Measure(strength, tierRank: i, tier is "C" or "A" or "S" ? GamesNearFloor : GamesPerTier, SeedOf(i))));
        }

        var table = BuildTable(rows);
        _out.WriteLine(table);

        // 計測表をファイルへ（PR 貼付用。CI の作業ディレクトリでは失敗しうるので best-effort）。
        try
        {
            var outDir = Path.Combine(RepoRoot(), "out");
            Directory.CreateDirectory(outDir);
            var path = Path.Combine(outDir, "ai-sub-frequency.md");
            File.WriteAllText(path, $"# 敵AI交代頻度（1校1試合あたり・{GamesPerTier}試合×両軍・C と A と S は{GamesNearFloor}試合）\n\n{table}\n");
            _out.WriteLine($"written: {path}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 計測成果物の保存失敗はテストの失敗にしない（書き込み権限が無い環境でも目安の検査へ進む）。
            _out.WriteLine($"保存できなかった（{ex.GetType().Name}）: {ex.Message}");
        }

        // === 目安（issue #1046 のユーザー決定 2026-11-16・現実の高校野球並み） ===
        var by = rows.ToDictionary(r => r.Tier, r => r.F);

        // 投手交代: 全ティア 1〜2回の目安（疲労＋高度トリガーで現実並み）。
        // 強豪（A・S）だけ下限を 0.6 に下げる（後に #2370 で 0.55）（オーナー決定 2026-12-04・#2029／#1904）: 投手が強いほど崩れて替える場面が減り、
        // エースが長く投げる（現実の強豪と同じ）。球威・キレの空振りへの効き（#2029）と内野の降下区間の捕球（#1904）で
        // S が 1.06（2026-11-21）→0.73 まで下がった。継投を早める係数でなく目安の側で受ける。
        foreach (var (tier, f) in rows)
        {
            // B も下限 0.6 の仲間に入れる（オーナー決定 2026-12-05・#2054）: main で B=0.83 と縁にいて、回転効率の生成の変化で 0.76。
            // ほかのティアも ±0.07 ほど上下に揺れた（A 0.63→0.70・E 1.56→1.64）＝一方向のずれでなく生成の揺れ。
            // C は下限 0.7（オーナー決定 2026-12-13・#2333）: 単打の二塁走者が0・1アウトで三塁に止まるようになり、大量点の回が
            // 減って崩れて替える場面が減った（C 0.79）。継投を早める係数でなく目安の側で受ける（B・A・S と同じ考え方）。
            // B・A・S は下限 0.55（オーナー決定 2026-12-18・#2370 案A）: #2316（動揺の継投を3回まで止める）で B〜S が 0.9→0.66 に下がった
            // （12/03 の水準は先発の23〜35%が3回までに動揺で替わる早すぎる継投で水増しされていた＝#2306 で直した問題）。
            // 采配AIは触らず目安の側で受ける。#2370 で歯止めを先発だけに絞った（救援投手は動揺で替えられる）。C は 0.7 のまま。
            // B・A・S は下限 0.45（オーナー決定 2026-12-30・#3446）: AI校の精神力を学校の強さで広げたので、強豪の投手が動揺しにくくなり、
            // 替える場面が減った（5000試合の実測 B 0.63→0.56・A 0.60→0.49・S 0.63→0.48。得点と代打は変わらない）。約8試合に1回の差。
            // S だけ下限 0.40（オーナー決定 2027-01-01・#3617）: 16,000試合の実測で、盗塁の送球の変更の前 0.464・後 0.456（差は揺れの範囲）。
            // もとから下限 0.45 とほとんど差が無く、2000試合の揺れ（±0.011）で関係の無い変更でも割れていた。A は 0.49・B は 0.56 で余裕がある。
            // C は下限 0.65（オーナー決定 2027-01-02・PR #3667）: 16,000試合の実測で、併殺の握り替えの変更の前 0.709・後 0.702（差は揺れの範囲）。
            // もとから下限 0.7 とほとんど差が無く、400試合の測り方では前でも5回に1回は割れていた。
            var floor = tier is "S" ? 0.40 : tier is "B" or "A" ? 0.45 : tier is "C" ? 0.65 : 0.8;
            Assert.True(f.Relief >= floor && f.Relief <= 2.2, $"投手交代が目安({floor:F2}〜2.2)外: {tier}={f.Relief:F2}\n{table}");
        }

        // 代打: どのティアも出しすぎない（<=3）。中堅（E/D/C）は現実並みに明確に出す（>=1）。
        foreach (var (tier, f) in rows)
            Assert.True(f.PinchHit <= 3.0, $"代打が多すぎ（目安<=3）: {tier}={f.PinchHit:F2}\n{table}");
        // issue #2091（2026-12-06・オーナー承認 案1）: 下限 1.0→0.9。main で E=1.06 と縁にいて、投球の高さの項で E=0.99。
        // 同じ変更で G/B/A は上がり F/E/D は下がった（main→後 G 0.83→0.81・F 0.97→0.91・D 1.26→1.19・C 1.24→1.21・A 0.67→0.70）
        // ＝一方向のずれでなく400試合の揺れ（±0.07）の範囲。「中堅は代打を明確に出す」は D・C の 1.2 前後で保つ。
        foreach (var tier in new[] { "E", "D", "C" })
            Assert.True(by[tier].PinchHit >= 0.9, $"中堅の代打が少なすぎ（目安>=0.9）: {tier}={by[tier].PinchHit:F2}\n{table}");

        // 代走: 0〜1の目安（鈍足の走者を終盤に置き換える局面限定）。
        foreach (var (tier, f) in rows)
            Assert.True(f.PinchRun is >= 0.0 and <= 1.0, $"代走が目安(0〜1)外: {tier}={f.PinchRun:F2}\n{table}");

        // ティア差（設計書11 §2 の「引き出し」の差を保つ）:
        // ・高度継投（動揺・僅差終盤）を持つ E は、崩れ火消しだけの F より投手交代が多い。
        Assert.True(by["E"].Relief > by["F"].Relief,
            $"E(高度継投あり)の投手交代が F(崩れのみ)以下＝引き出し差が消えている\n{table}");
        // ・強豪ほど先発が控えを上回り代打の必要が薄い（C > S）。
        Assert.True(by["C"].PinchHit > by["S"].PinchHit,
            $"強豪(S)の代打が中堅(C)以上＝ロスターの厚みが反映されていない\n{table}");
    }
}
