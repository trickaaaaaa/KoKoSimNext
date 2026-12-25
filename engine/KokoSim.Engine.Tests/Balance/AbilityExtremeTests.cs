using System;
using System.Linq;
using System.Reflection;
using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 極端な値（設計書25 段階5・issue #1983）。台帳の能力を表示1／99にしたチームで、例外が出ない・試合が終わる・
/// どちらのチームの打率・K%・BB%・本塁打率・1試合の得点も健全範囲（yaml の <c>extremes</c>）に収まることを見張る。
/// 実測は Heavy（<see cref="ExtremeValues_StayHealthy"/>）、台帳の極端な値の正しさ・判定の式は日常ループ。
/// </summary>
public sealed class AbilityExtremeTests
{
    private const int Games = 200;
    private const ulong Seed = 42UL;

    private static AbilitySensitivityTargets LoadTargets()
        => BalanceTargetsLoader.LoadAbilitySensitivityFromFile(BalanceRegressionTests.FindDataFile("balance-targets.yaml"));

    [Trait("Category", "Heavy")]   // 台帳の能力 × 低高 ＋ 全能力同時 × 100試合（パワーだけ200・yaml の extremes.games）
    [Fact]
    public void ExtremeValues_StayHealthy()
    {
        var targets = LoadTargets();
        Assert.NotNull(targets.Extremes);
        var result = AbilityExtremes.Run(targets.ExtremeGames ?? Games, Seed, gamesById: targets.ExtremeGamesByAbility);
        Assert.Equal((AbilityCatalog.All.Count + 1) * 2, result.Rows.Count);   // 途中で止まっていない（終わらない試合が無い）

        var violations = AbilityExtremes.Violations(result, targets);
        var newOnes = violations.Where(v => v.KnownIssue is null).Select(v => $"{v.Id}/{v.Side}: {v.Detail}").ToList();
        Assert.True(newOnes.Count == 0,
            "極端な値で健全範囲を外れた・例外・終わらない試合（新しい穴）:\n" + string.Join("\n", newOnes)
            + "\n既知の不具合なら known_defects に ability: 台帳のId（全部同時は all）・side: extreme_low／extreme_high で issue 番号付きで載せる。");

        var stale = targets.KnownDefects
            .Where(d => d.Side is AbilityExtremes.LowSide or AbilityExtremes.HighSide
                        && violations.All(v => v.Id != d.Ability || v.Side != d.Side))
            .Select(d => $"{d.Ability}/{d.Side}（#{d.Issue}）").ToList();
        Assert.True(stale.Count == 0, "known_defects の極端な値がもう範囲内。外す:\n" + string.Join("\n", stale));
    }

    // ── 以下は日常ループ（fast） ──

    [Fact]
    public void CatalogExtremes_AreOrderedAndReachDisplay1And99()
    {
        foreach (var a in AbilityCatalog.All)
        {
            Assert.True(a.ExtremeLow < a.ExtremeHigh, $"{a.Id}: 極端な値は 低 < 高");
            // 低い側・高い側の外に出る（極端な値は 20/80 より外）。調子は 20/80 が値域の端（±1）なので等しい。
            Assert.True(a.ExtremeLow <= a.Low && a.ExtremeHigh >= a.High, $"{a.Id}: 極端な値は掃引の 20/80 以上に外");

            // 選手のプロパティが直接見える能力は、表示1／99 になっていること（Δ を引き忘れて 8／106 が載る事故を防ぐ）
            if (a.Covers[0].Split('.') is not ["Player", var name] || typeof(Player).GetProperty(name) is not { } prop || prop.PropertyType != typeof(int)) continue;
            var low = (int)prop.GetValue(a.Apply(new Player(), a.ExtremeLow))!;
            var high = (int)prop.GetValue(a.Apply(new Player(), a.ExtremeHigh))!;
            Assert.True(low == AbilityScale.DisplayMin && high == 99, $"{a.Id}: 極端な値で表示 {low}／{high}（1／99 のはず）");
        }
    }

    /// <summary>
    /// 生まれつき（練習でも実戦でも伸びない）の Lv の隠し能力は、極端な値に表示1／99でなく生成の打ち切り（平均±打ち切り）を当てる
    /// （2026-12-11 オーナー決定・issue #2073＝実際には生まれない値で検査しない。伸びる能力の「届く上限」と同じ考え方）。
    /// 掃引の 20／80 より内側にはしない。伸びる能力・物理量の能力は今までどおり。
    /// </summary>
    [Fact]
    public void CatalogExtremes_OfInnateHiddenLevels_AreTheGenerationClip()
    {
        var c = KokoSim.Engine.Season.RosterCoefficients.Default;
        var innate = HiddenTraitCatalog.All.Where(d => d.Kind == HiddenTraitKind.Level && d.Growth is null && d.Experience is null).ToList();
        Assert.Contains(HiddenTraitCatalog.PitcherPlatoon, innate);
        Assert.Contains(HiddenTraitCatalog.PitcherArmDeception, innate);
        foreach (var d in innate)
        {
            var a = AbilityCatalog.Get(d.Id);
            var high = AbilityScale.Phys(d.Neutral + d.Clip(c));
            var low = AbilityScale.Phys(d.Neutral - d.Clip(c));
            Assert.Equal(Math.Max(AbilityCatalog.HighLevel, Math.Min(AbilityCatalog.ExtremeHighLevel, high)), a.ExtremeHigh);
            Assert.Equal(Math.Min(AbilityCatalog.LowLevel, Math.Max(AbilityCatalog.ExtremeLowLevel, low)), a.ExtremeLow);
            Assert.True(a.ExtremeHigh < AbilityCatalog.ExtremeHighLevel, $"{d.Id}: 生まれつきなのに表示99で検査している");
        }
        // 伸びる Lv の能力の低い側は表示1のまま。
        foreach (var d in HiddenTraitCatalog.All.Where(d => d.Kind == HiddenTraitKind.Level && (d.Growth is not null || d.Experience is not null)))
            Assert.Equal(AbilityCatalog.ExtremeLowLevel, AbilityCatalog.Get(d.Id).ExtremeLow);
    }

    [Fact]
    public void CatalogExtremes_OfPitcherAbilities_AreWithinThePhysicalRange()
    {
        var velocity = AbilityCatalog.Get("pitcher_velocity");
        Assert.Equal(100, velocity.ExtremeLow);   // 表示1（約112km/h）より外
        Assert.True(velocity.ExtremeLow < PitcherAttributes.VelocityKmhFromPhysicalLevel(AbilityCatalog.ExtremeLowLevel));
        Assert.Equal(PitcherAttributes.VelocityKmhFromPhysicalLevel(AbilityCatalog.ExtremeHighLevel), velocity.ExtremeHigh);
        Assert.True(velocity.ExtremeLow < velocity.Low && velocity.High < velocity.ExtremeHigh);

        var control = AbilityCatalog.Get("pitcher_control");
        Assert.Equal(1, AbilityScale.Disp((int)control.ExtremeLow));
        Assert.Equal(99, AbilityScale.Disp((int)control.ExtremeHigh));
    }

    private static AbilitySweep.Cell Cell(long hits, long atBats, long pa, long so, long bb, long hr, long runs, int games = 10)
    {
        var t = new AbilitySweep.Totals { Hits = hits, AtBats = atBats, PlateAppearances = pa, Strikeouts = so, Walks = bb, HomeRuns = hr, Runs = runs };
        return new AbilitySweep.Cell("x", "x", 0, games, t, t, 0, 0);
    }

    [Fact]
    public void Problems_FlagEachBandViolationOnBothTeams()
    {
        var bands = new ExtremeTargets
        {
            BattingAverage = new Band(0.1, 0.4), StrikeoutRate = new Band(0.05, 0.4), WalkRate = new Band(0.02, 0.3),
            HomeRunRate = new Band(0, 0.1), RunsPerGame = new Band(0.5, 20),
        };
        // 打率 .270・K 14%・BB 8%・HR 1%・得点 5/試合 ＝ 健全
        Assert.Empty(AbilityExtremes.Problems(Cell(270, 1000, 1100, 154, 88, 11, 50), bands));

        var bad = AbilityExtremes.Problems(Cell(600, 1000, 1100, 500, 10, 200, 5000), bands);
        Assert.Contains(bad, p => p.Contains("打率"));
        Assert.Contains(bad, p => p.Contains("K%"));
        Assert.Contains(bad, p => p.Contains("BB%"));
        Assert.Contains(bad, p => p.Contains("本塁打率"));
        Assert.Contains(bad, p => p.Contains("1試合の得点"));
        Assert.Contains(bad, p => p.StartsWith("相手"));         // 自軍だけでなく相手の側も見る
        Assert.Contains(AbilityExtremes.Problems(Cell(0, 0, 0, 0, 0, 0, 0), bands), p => p.Contains("打席が0"));
    }

    [Fact]
    public void Violations_UseTheAllBandsForTheWholeTeam_AndAttachKnownIssues()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity("""
            ability_sensitivity:
              extremes:
                batting_average: { min: 0.1, max: 0.4 }
                all:
                  batting_average: { min: 0.0, max: 0.9 }
              known_defects:
                - { ability: contact, side: extreme_high, issue: 7, note: x }
            """);
        var wide = Cell(600, 1000, 1100, 0, 0, 0, 50);           // 打率 .600
        var r = new AbilityExtremes.Result(10, 1, new[]
        {
            new AbilityExtremes.Row("contact", "ミート", true, wide, null),
            new AbilityExtremes.Row(AbilityExtremes.AllId, "全能力", true, wide, null),
            new AbilityExtremes.Row("power", "パワー", false, null, "試合が終わらない"),
        });

        var v = AbilityExtremes.Violations(r, t).ToDictionary(x => x.Id);
        Assert.Equal(7, v["contact"].KnownIssue);                 // 打率 .600 は単独の範囲（〜.4）の外・既知
        Assert.DoesNotContain(AbilityExtremes.AllId, v.Keys);     // 全能力同時は広い範囲（〜.9）なので健全
        Assert.Contains("終わらない", v["power"].Detail);          // 失敗はそのまま違反
        Assert.Null(v["power"].KnownIssue);
        Assert.Equal(AbilityExtremes.LowSide, v["power"].Side);
    }

    [Fact]
    public void Run_CoversEveryCatalogAbilityAndAllAtOnce_WithoutFailures()
    {
        // 2試合ずつ（形だけ）。極端な値で例外が出ない・各条件が測れること
        var result = AbilityExtremes.Run(games: 2, seed: 3UL);
        Assert.Equal((AbilityCatalog.All.Count + 1) * 2, result.Rows.Count);
        Assert.All(result.Rows, r => Assert.True(r.Failure is null && r.Cell is not null, $"{r.Id}: {r.Failure}"));
        Assert.Contains(result.Rows, r => r.Id == AbilityExtremes.AllId && r.High);
    }

    [Fact]
    public void Report_FailureRowHasSameColumnsAsHeader_AndNoTargetsMeansNoJudgement()
    {
        var ok = Cell(300, 1000, 1100, 0, 0, 0, 50);
        var r = new AbilityExtremes.Result(10, 1, new[]
        {
            new AbilityExtremes.Row("contact", "ミート", true, ok, null),
            new AbilityExtremes.Row("power", "パワー", false, null, "例外 X"),
        });
        var lines = AbilityExtremes.Report(r).Split('\n');
        var header = lines.First(l => l.StartsWith("| 条件"));
        var fail = lines.First(l => l.StartsWith("| パワー"));
        var good = lines.First(l => l.StartsWith("| ミート"));
        int Cols(string l) => l.Count(ch => ch == '|');
        Assert.Equal(Cols(header), Cols(fail));
        Assert.Equal(Cols(header), Cols(good));
        Assert.Contains("NG", fail);
        Assert.Contains("例外 X", fail);
        Assert.Contains("判定なし", good);
        Assert.DoesNotContain("OK", good);
    }
}
