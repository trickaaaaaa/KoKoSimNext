using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 育成の形の検査（設計書25 段階7・issue #2065）。練習の当て方ごとに新入生を3年育て、尖った型（ノーコン速球派など）が残るかを見張る。
/// 型と基準は data/balance-targets.yaml の <c>growth_shape</c>（1行足せば検査に入る）。相関は表示だけ（`growth-shape` のレポート）。
/// 実測は Heavy（<see cref="Archetypes_Survive"/>）、メニュー→能力の写像・読み取り・yaml の検査は日常ループ。
/// </summary>
public sealed class GrowthShapeTests
{
    private const ulong Seed = 42UL;

    private static GrowthShapeTargets LoadTargets()
        => BalanceTargetsLoader.LoadGrowthShapeFromFile(BalanceRegressionTests.FindDataFile("balance-targets.yaml"));

    /// <summary>Heavy の学校数（新入生 約1万人・投手寄り 約3300人・野手寄り 約6900人）。</summary>
    private const int HeavySchools = 1000;

    [Trait("Category", "Heavy")]   // 1000校 × 3年 × （お任せ＋型ごとの集中育成）
    [Fact]
    public void Archetypes_Survive()
    {
        var targets = LoadTargets();
        Assert.NotEmpty(targets.Archetypes);
        var auto = GrowthShape.Grow(GrowthShape.Auto, HeavySchools, 3, Seed);
        var shares = new List<GrowthShape.ArchetypeShare>();
        foreach (var a in targets.Archetypes)
        {
            shares.Add(GrowthShape.Share(auto, a, targets.Quantile));
            var focus = GrowthShape.Grow(GrowthShape.FromFocus(a.Focus), HeavySchools, 3, Seed);
            Assert.Equal(auto.EntryFingerprint, focus.EntryFingerprint);   // 当て方によらず同じ新入生
            shares.Add(GrowthShape.Share(focus, a, targets.Quantile));
        }
        Assert.All(shares, s => Assert.True(s.EntryCount >= 30, $"{s.Spec.Label}: 入学時の該当者が少なすぎて割合が測れない（{s.EntryCount}人）"));
        var failures = GrowthShape.Failures(shares, targets.MinSurvival)
            .Select(s => $"{s.Spec.Label}（{s.Regimen}）: 入学時 {s.Entry:P1}（{s.EntryCount}人）→ 卒業時 {s.Graduation:P1}（{s.GraduationCount}人）＝残る割合 {s.Survival:0.00}")
            .ToList();
        Assert.True(failures.Count == 0,
            $"尖った型が育成で消える（残る割合 < {targets.MinSurvival}）:\n" + string.Join("\n", failures)
            + "\n練習メニューの副効果・育成の式が能力どうしを一緒に伸ばしていないかを `growth-shape` のレポート（§4・§5）で確かめる。");
    }

    // ── 以下は日常ループ（fast） ──

    /// <summary>
    /// メニュー→能力の写像（issue #2065）: 球速練習だけで育てた投手は、球速は伸びるが制球はほとんど伸びない
    /// （球速練習の副効果は球威・スタミナ・パワーで、制球は上げない＝TrainingMenu.cs）。
    /// </summary>
    [Fact]
    public void VelocityTrainingOnly_DoesNotGrowControl()
    {
        const int schools = 24;
        var auto = GrowthShape.Grow(GrowthShape.Auto, schools, 3, Seed);
        var velocity = GrowthShape.Grow(GrowthShape.Only(TrainingMenu.VelocityTraining), schools, 3, Seed);
        Assert.Equal(auto.EntryFingerprint, velocity.EntryFingerprint);
        Assert.True(auto.Samples.Count(s => s.Pitcher) >= 30);

        var controlAuto = GrowthShape.MeanGain(auto, "pitcher_control", pitcher: true);
        var controlVelocity = GrowthShape.MeanGain(velocity, "pitcher_control", pitcher: true);
        var velocityAuto = GrowthShape.MeanGain(auto, "pitcher_velocity", pitcher: true);
        var velocityVelocity = GrowthShape.MeanGain(velocity, "pitcher_velocity", pitcher: true);

        Assert.True(controlAuto > 10, $"お任せで制球が伸びていない（{controlAuto:0.0}）＝比べる基準にならない");
        Assert.True(controlVelocity < 1.0 && controlVelocity < controlAuto * 0.1,
            $"球速練習だけで制球が伸びた: {controlVelocity:+0.0}（お任せ {controlAuto:+0.0}）");
        Assert.True(velocityVelocity > velocityAuto + 5,
            $"球速練習だけで球速が伸びていない: {velocityVelocity:+0.0}km/h（お任せ {velocityAuto:+0.0}km/h）");
    }

    /// <summary>台帳の全能力を読める。読む値は台帳の当て方が書く値と同じ向きに動く（低い値を当てた選手 &lt; 高い値を当てた選手）。</summary>
    [Fact]
    public void EveryCatalogAbility_IsReadable_FromWhatTheCatalogWrites()
    {
        var dp = ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(Seed), fixedCount: 1)[0];
        Assert.Equal(AbilityCatalog.All.Count, GrowthShape.ReadAll(dp).Length);
        // 変化球を持つ投手（キレは変化球の持ち球から読む）。
        var player = AbilitySweep.UniformTeam("基準").BattingOrder[8];
        foreach (var a in AbilityCatalog.All)
        {
            var lo = GrowthShape.Read(a, a.Apply(player, a.Low));
            var hi = GrowthShape.Read(a, a.Apply(player, a.High));
            Assert.True(hi > lo, $"{a.Id}: 台帳の当て方で低い値 {a.Low}→高い値 {a.High} を当てても、読んだ値が上がらない（{lo}→{hi}）");
        }
    }

    [Fact]
    public void YamlArchetypes_ResolveToCatalog_AndMenus()
    {
        var t = LoadTargets();
        Assert.Equal(5, t.Archetypes.Count);   // 2026-12-05 オーナー決定の5型（足したらここも直す）
        Assert.InRange(t.Quantile, 0.05, 0.5);
        Assert.InRange(t.MinSurvival, 0.0, 1.0);
        foreach (var a in t.Archetypes)
        {
            foreach (var id in a.High.Concat(a.Low)) AbilityCatalog.Get(id);   // 無ければ例外
            Assert.Empty(a.High.Intersect(a.Low));
            GrowthShape.FromFocus(a.Focus);   // TrainingMenu に無い名前は例外
        }
        Assert.Equal(t.Archetypes.Count, t.Archetypes.Select(a => a.Id).Distinct().Count());
    }

    /// <summary>相関の見張りの baseline は台帳の Id だけ（打ち間違いがあると、その能力が「後から足した能力」に見えてしまう）。</summary>
    [Fact]
    public void CorrelationBaseline_IsCatalogIds()
    {
        var t = LoadTargets();
        Assert.NotEmpty(t.CorrelationWatch.Baseline);
        foreach (var id in t.CorrelationWatch.Baseline) AbilityCatalog.Get(id);
    }

    [Fact]
    public void Correlation_MatchesKnownValues()
    {
        var rows = new List<double[]>
        {
            new[] { 1.0, 2.0, 5.0, double.NaN, 3.0 },
            new[] { 2.0, 4.0, 4.0, 1.0, 3.0 },
            new[] { 3.0, 6.0, 3.0, 2.0, 3.0 },
            new[] { 4.0, 8.0, 2.0, 3.0, 3.0 },
        };
        var r = GrowthShape.Correlation(rows);
        Assert.Equal(1.0, r[0, 1], 9);
        Assert.Equal(-1.0, r[0, 2], 9);
        Assert.Equal(1.0, r[0, 3], 9);      // NaN の行はその組だけ外す
        Assert.True(double.IsNaN(r[0, 4]));  // ばらつかない能力は NaN
    }

    [Fact]
    public void Percentiles_UseMidRanks()
    {
        var p = GrowthShape.Percentiles(new[] { 10.0, 20.0, 20.0, 30.0 });
        Assert.Equal(new[] { 0.125, 0.5, 0.5, 0.875 }, p);
    }

    /// <summary>相関の見張り（表示のみ）は baseline に無い能力の組だけを拾う。</summary>
    [Fact]
    public void WatchHits_OnlyNewAbilities()
    {
        var w = new CorrelationWatch(0.7, 0.3, new[] { "contact", "power" });
        var pairs = new[]
        {
            new GrowthShape.PairCorrelation("contact", "power", 0.1, 0.9),    // 既存どうし＝拾わない
            new GrowthShape.PairCorrelation("contact", "swing", 0.1, 0.75),   // 新しい能力・|r| ≥ 0.7
            new GrowthShape.PairCorrelation("power", "swing", 0.1, 0.45),     // 新しい能力・0.35 強まった
            new GrowthShape.PairCorrelation("power", "other", 0.3, 0.5),      // 新しい能力だが基準の内
        };
        var hits = GrowthShape.WatchHits(pairs, w);
        Assert.Equal(new[] { "contact×swing", "power×swing" }, hits.Select(h => h.A + "×" + h.B));
    }
}
