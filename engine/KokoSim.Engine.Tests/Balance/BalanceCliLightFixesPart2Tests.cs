using System.Globalization;
using KokoSim.Balance;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>Balance CLI の軽い指摘のまとめ（issue #2997）の再現テスト。どれも手元の測定だけの問題で、試合の結果は変えない。</summary>
[Collection("BalanceCliConsole")]
public sealed class BalanceCliLightFixesPart2Tests
{
    private static readonly TacticsCoefficients Tc = new();
    private static readonly AbilityEffectCoefficients Fx = new();

    // 1. バントシフトの区分
    [Fact]
    public void GrounderGap_BuntShiftSituation_IsNotCountedAsDoublePlay()
    {
        // 7回・無死・一塁・攻撃側が1点負け（ScoreDiff=-1）・非力でバントの利く打者
        Assert.True(StandardTacticsBrain.IsBuntThreat(Tc, Fx, true, false, false, 0, 7, false, -1, batterPower: 30, batterBunt: 80));
        var a = GrounderGapGames.Classify(true, false, false, 0, 7, offenseRunsBefore: 0, defenseRunsBefore: 1,
            GrounderGapGames.BrainKind.Standard, Tc, buntShift: true);
        Assert.Equal(GrounderGapGames.Alignment.BuntShift, a);
        // 采配なしでは出ない（帯の経路は変わらない）
        Assert.Equal(GrounderGapGames.Alignment.DoublePlay, GrounderGapGames.Classify(true, false, false, 0, 7, 0, 1,
            GrounderGapGames.BrainKind.None, Tc, buntShift: true));
        // 強打者ならバント好機でなく併殺態勢のまま
        Assert.False(StandardTacticsBrain.IsBuntThreat(Tc, Fx, true, false, false, 0, 7, false, -1, batterPower: 90, batterBunt: 80));
    }

    [Fact]
    public void GrounderGap_Run_CountsBuntShiftPlateAppearances()
    {
        // 実際の集計の経路（生成選手にIDが無いと打者を引けず、常に0件になる）
        var standard = GrounderGapGames.Run(60, 42UL, GrounderGapGames.BrainKind.Standard, false);
        Assert.True(standard.PaByAlignment[(int)GrounderGapGames.Alignment.BuntShift] > 0);
        var none = GrounderGapGames.Run(20, 42UL, GrounderGapGames.BrainKind.None, false);
        Assert.Equal(0, none.PaByAlignment[(int)GrounderGapGames.Alignment.BuntShift]);
    }

    // 2. 外野後退の強打者の数え方
    [Fact]
    public void OutfieldDeepBatter_UsesPhysicalPowerAndLineupMean()
    {
        // 表示66（物理は+7で72以上）・打線の平均が低い → 後退させる
        Assert.True(StandardTacticsBrain.IsOutfieldDeepBatter(Tc, Fx, 66, 50.0));
        // 強打者ぞろい（平均との差が10未満）→ 後退させない
        Assert.False(StandardTacticsBrain.IsOutfieldDeepBatter(Tc, Fx, 80, 78.0));
    }

    [Fact]
    public void HrMeasure_PowerShare_FollowsTheBrainCondition()
    {
        var rng = new Xoshiro256Random(1);
        var baseTeam = GameSimulation.GenerateTeam(rng, "t");
        Team With(params int[] powers) => baseTeam with
        {
            BattingOrder = baseTeam.BattingOrder.Select((p, i) => p with { Power = powers[i % powers.Length] }).ToList(),
        };
        var order = baseTeam.BattingOrder.Count;
        // 強打者ぞろい: 全員80 → 平均との差が0なので誰も数えない
        Assert.Equal(0.0, HomeRunMeasurement.PowerShare(new[] { With(80) }));
        // 1人だけ66・ほかは50 → その1人だけ
        var powers = Enumerable.Repeat(50, order).ToArray();
        powers[0] = 66;
        Assert.Equal(1.0 / order, HomeRunMeasurement.PowerShare(new[] { With(powers) }), 9);
    }

    // 3. 1年だけの全国シム
    [Fact]
    public void NationReport_OneYear_ShowsDashForTierChanges()
    {
        var h = NationSimulation.Run(1, 42UL, null);
        var text = NationSimulation.Report(h, 42UL);
        Assert.Contains("年間ティア変動校数(平均): —", text);
    }

    // 4. pitch-around が縁狙いの係数を読む
    [Fact]
    public void PitchAround_ReadsPitchAroundCoefficientsFromTheFile()
    {
        var orig = BalanceRegressionTests.FindDataFile("coefficients.yaml");
        var text = File.ReadAllText(orig);
        Assert.Contains("pitch_around_overshoot_m: 0.02", text);
        var tmp = Path.Combine(Path.GetTempPath(), "coeff-2997-" + Guid.NewGuid().ToString("N") + ".yaml");
        try
        {
            File.WriteAllText(tmp, text.Replace("pitch_around_overshoot_m: 0.02", "pitch_around_overshoot_m: 0.10"));
            var a = PitchAroundSimulation.Measure("a", 5000, 42UL, 50, true, orig, null);
            var same = PitchAroundSimulation.Measure("a", 5000, 42UL, 50, true, null, null);
            var b = PitchAroundSimulation.Measure("b", 5000, 42UL, 50, true, tmp, null);
            static (int, int, int, int, long) Key(PitchAroundSimulation.Cell c) => (c.Hits, c.Walks, c.Strikeouts, c.ExtraBaseHits, c.Pitches);
            Assert.Equal(Key(a), Key(same));
            Assert.NotEqual(Key(a), Key(b));
        }
        finally { File.Delete(tmp); }
    }

    // 5. 計算できない型は不合格
    [Fact]
    public void GrowthShape_UnmeasurableSurvival_FailsEverywhere()
    {
        Assert.False(GrowthShape.Passes(double.NaN, 0.5));
        Assert.False(GrowthShape.Passes(0.4, 0.5));
        Assert.True(GrowthShape.Passes(0.5, 0.5));
        var spec = new KokoSim.Config.GrowthArchetypeSpec("x", "型", new[] { "contact" }, Array.Empty<string>(), Array.Empty<string>());
        var share = new GrowthShape.ArchetypeShare(spec, "集中", 100, 0, 0, Judged: true);
        Assert.True(double.IsNaN(share.Survival));
        Assert.Single(GrowthShape.Failures(new[] { share }, 0.5));
        Assert.False(GrowthShape.Passes(new GrowthShape.SeedAverage(spec, "集中", new[] { share }).Survival, 0.5));
    }

    // 6. --weather は係数ファイルの有無によらず効く
    [Fact]
    public void ApplyWeather_WithoutCoefficients_MatchesWithCoefficientsFile()
    {
        var plain = GameSimulation.BuildContext(null);
        Assert.Null(GameSimulation.ApplyWeatherChoice(plain, false).Weather);
        var withW = GameSimulation.ApplyWeatherChoice(plain, true);
        Assert.NotNull(withW.Weather);
        var yaml = GameSimulation.ApplyWeatherChoice(
            GameSimulation.BuildContext(BalanceRegressionTests.FindDataFile("coefficients.yaml")), true);
        Assert.Equal(yaml.Weather, withW.Weather);
        var a = GameSimulation.Run(20, 42UL, null, null, false, false);
        var b = GameSimulation.Run(20, 42UL, null, null, false, true);
        var c = GameSimulation.Run(20, 42UL, BalanceRegressionTests.FindDataFile("coefficients.yaml"), null, false, true);
        Assert.NotEqual(GameSimulation.Report(a, 42UL), GameSimulation.Report(b, 42UL));
        Assert.Equal(GameSimulation.Report(c, 42UL), GameSimulation.Report(b, 42UL));
        // 線際の表も同じ入口を通る
        string Corner(string? path, bool on) => GameSimulation.RunCornerLineGames(20, 42UL, path, null, on).ToMarkdown();
        Assert.NotEqual(Corner(null, false), Corner(null, true));
        Assert.Equal(Corner(BalanceRegressionTests.FindDataFile("coefficients.yaml"), true), Corner(null, true));
    }

    // 7. --check-through の引数の順序
    [Fact]
    public void CheckThrough_ArgumentOrderDoesNotMatter_AndUnknownArgsFail()
    {
        var first = RunCli("grounder-gap-games", "--check-through", "300", "--seed", "7");
        var second = RunCli("grounder-gap-games", "--seed", "7", "--check-through", "300");
        Assert.Equal(0, first.Code);
        Assert.Equal(first.Out, second.Out);
        Assert.Contains("seed 7", first.Out);
        Assert.Contains("300", first.Out);
        Assert.NotEqual(0, RunCli("grounder-gap-games", "--check-through", "300", "--typo").Code);
    }

    // 8. 投打差の格子も球場を受け取る
    [Fact]
    public void MatchupGrid_UsesGivenField()
    {
        var a = AtBatSimulation.RunMatchupGrid(300, 42UL, null, new[] { 50 }, new[] { 50 });
        var a2 = AtBatSimulation.RunMatchupGrid(300, 42UL, null, new[] { 50 }, new[] { 50 }, field: null);
        var far = AtBatSimulation.RunMatchupGrid(300, 42UL, null, new[] { 50 }, new[] { 50 },
            new FieldGeometry { CenterFenceM = 200.0, LeftFenceM = 160.0, RightFenceM = 160.0, FenceHeightM = 12.0 });
        Assert.Equal(a.H[0, 0], a2.H[0, 0]);
        Assert.NotEqual(a.H[0, 0], far.H[0, 0]);
    }

    // 9. 無いフォルダの下へ書ける
    [Fact]
    public void OutputFile_CreatesMissingDirectories_ForCsvAndCache()
    {
        var root = Path.Combine(Path.GetTempPath(), "out-2997-" + Guid.NewGuid().ToString("N"));
        try
        {
            var csv = Path.Combine(root, "a", "reach.csv");
            AtBatSimulation.RunOutfieldReachProfile(200, 42UL, null, null, csv);
            Assert.True(File.Exists(csv));
            var cache = Path.Combine(root, "b", "ds.tsv");
            var (_, remaining) = DefenseSensitivitySimulation.Run(4, 42UL, null, cache, budgetSeconds: 0.0);
            Assert.True(remaining > 0);
            Assert.True(File.Exists(cache));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    // 10. simulate-tiers の冒頭
    [Fact]
    public void TierReport_HeaderShowsCompressionValues()
    {
        var changed = TierMatchupSimulation.Report(2, 42UL, null,
            new RosterCoefficients { TierCompressionSlope = 0.8, TierCompressionKnee = 60.0 });
        Assert.Contains("knee=60.0", changed);
        Assert.Contains("slope=0.80", changed);
        Assert.DoesNotContain("生成パラメータも変更していない", changed);
        var plain = TierMatchupSimulation.Report(2, 42UL, null);
        Assert.Contains("生成パラメータも変更していない", plain);
    }

    private static (int Code, string Out) RunCli(params string[] args)
    {
        var old = Console.Out;
        var sw = new StringWriter(CultureInfo.InvariantCulture);
        Console.SetOut(sw);
        try { return (CommandLine.Run(args), sw.ToString()); }
        finally { Console.SetOut(old); }
    }
}

[CollectionDefinition("BalanceCliConsole", DisableParallelization = true)]
public sealed class BalanceCliConsoleCollection { }
