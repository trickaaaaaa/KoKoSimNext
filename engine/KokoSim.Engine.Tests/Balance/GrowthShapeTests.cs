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

    /// <summary>Heavy の学校数とシード（2026-12-05 オーナー決定＝2000校×2シードの平均。1シードあたり新入生 約2万人）。</summary>
    private const int HeavySchools = 2000;
    private static readonly ulong[] HeavySeeds = { 42UL, 7UL };

    /// <summary>
    /// 集中育成（yaml の focus）で育てたとき、尖った型が残る（残る割合の2シード平均 ≥ min_survival）。
    /// お任せ（バランス型）の割合は表示のみ（`growth-shape` のレポート）＝赤にしない（2026-12-05 オーナー決定）。
    /// </summary>
    [Trait("Category", "Heavy")]   // 2000校 × 3年 × 集中育成5通り × 2シード
    [Fact]
    public void Archetypes_SurviveFocusedTraining()
    {
        var targets = LoadTargets();
        Assert.NotEmpty(targets.Archetypes);
        var results = GrowthShape.FocusSurvival(targets, HeavySchools, HeavySeeds);
        Assert.All(results.SelectMany(r => r.PerSeed),
            s => Assert.True(s.EntryCount >= 30, $"{s.Spec.Label}: 入学時の該当者が少なすぎて割合が測れない（{s.EntryCount}人）"));
        var failures = results.Where(r => double.IsNaN(r.Survival) || r.Survival < targets.MinSurvival)
            .Select(r => $"{r.Spec.Label}（{r.Regimen}）: 残る割合 {r.Survival:0.00}（シードごと "
                         + string.Join("／", r.PerSeed.Select(s => $"{s.Entry:P1}→{s.Graduation:P1}＝{s.Survival:0.00}")) + "）")
            .ToList();
        Assert.True(failures.Count == 0,
            $"集中育成でも尖った型が消える（残る割合の平均 < {targets.MinSurvival}）:\n" + string.Join("\n", failures)
            + "\n練習メニューの副効果・育成の式が能力どうしを一緒に伸ばしていないかを `growth-shape` のレポート（§5・§6）で確かめる。");
    }

    /// <summary>
    /// 長所に集中（メニュー1つだけを3年）しても、お任せと強さが変わらない（勝率差のシード平均の絶対値 ≤ max_win_gap・issue #2086）。
    /// 打ち込みボーナス・上限に届いた後の exp を次の長所へ回す・ミート/走力の上の段（設計書02 §5.1c・設計書21 §3a）で縮めた差を見張る。
    /// </summary>
    [Trait("Category", "Heavy")]   // 400校 × 3年 × 2通り × 2シード ＋ 4000試合 × 2シード
    [Fact]
    public void FocusedTraining_IsAsStrongAsAuto()
    {
        var target = LoadTargets().FocusVsAuto;
        Assert.NotNull(target);
        var rows = GrowthShape.FocusVsAuto(target!);
        var gap = rows.Average(r => r.WinGap);
        var detail = string.Join("／", rows.Select(r =>
            $"seed {r.Seed}: お任せ {r.Auto.WinRate:.000}（{r.Auto.RunDiff:+0.00;-0.00}）・集中 {r.Focus.WinRate:.000}（{r.Focus.RunDiff:+0.00;-0.00}）＝{r.WinGap:+.000;-.000}"));
        Assert.True(Math.Abs(gap) <= target!.MaxWinGap,
            $"長所に集中とお任せの勝率差 {gap:+.000;-.000} が ±{target.MaxWinGap:.000} を超えた（{detail}）。"
            + "打ち込みボーナス（training.focus_bonus_*）・上限の後の exp（training.cap_overflow_rate）・上の段の効き（ability_effect.*_upper_slope）を"
            + " `growth-shape` のレポート（§2）で確かめる。");
    }

    // ── 以下は日常ループ（fast） ──

    /// <summary>yaml の focus_vs_auto が読める（issue #2086）。</summary>
    [Fact]
    public void YamlFocusVsAuto_IsLoaded()
    {
        var t = LoadTargets().FocusVsAuto;
        Assert.NotNull(t);
        Assert.Equal(0.05, t!.MaxWinGap, 6);
        Assert.True(t.Schools > 0 && t.GamesPerSchool > 0);
        Assert.NotEmpty(t.Seeds);
    }

    /// <summary>
    /// メニュー→能力の写像（issue #2065）: 球速練習だけで育てた投手は、球速は伸びるが制球はほとんど伸びない
    /// （球速練習の副効果は球威・スタミナ・パワーで、制球は上げない＝TrainingMenu.cs）。
    /// 上限に届いた球速の exp を次の長所へ回す経路（issue #2086 ③）は写像の外なので、ここでは止めて測る
    /// （回すと制球が伸びるのは意図どおり＝<c>FocusTrainingTests</c>）。
    /// </summary>
    [Fact]
    public void VelocityTrainingOnly_DoesNotGrowControl()
    {
        const int schools = 24;
        var ctx0 = new SeasonContext();
        var ctx = ctx0 with { Training = ctx0.Training with { CapOverflowRate = 0.0 } };
        var auto = GrowthShape.Grow(GrowthShape.Auto, schools, 3, Seed, ctx);
        var velocity = GrowthShape.Grow(GrowthShape.Only(TrainingMenu.VelocityTraining), schools, 3, Seed, ctx);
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

    /// <summary>
    /// issue #2085: お任せ（バランス型）で3年育てた投手は、最速・キレが伸びる（足す前は +0.1km/h・−0.3）。
    /// 野手の打撃・守備は伸び続ける（球速・変化球に回した分だけ少し減るが、主な伸びは残る）。
    /// </summary>
    [Fact]
    public void DefaultPlan_GrowsPitcherVelocityAndSharpness()
    {
        const int schools = 24;
        var auto = GrowthShape.Grow(GrowthShape.Auto, schools, 3, Seed);
        Assert.True(auto.Samples.Count(s => s.Pitcher) >= 30);
        var velocity = GrowthShape.MeanGain(auto, "pitcher_velocity", pitcher: true);
        var sharpness = GrowthShape.MeanGain(auto, "pitcher_sharpness", pitcher: true);
        // 1000校の実測は +2.5km/h・+4.0（seed 42・7・123）。少ない学校数のぶれを見て半分強を下限に置く。
        Assert.True(velocity > 1.5, $"お任せで投手の最速が伸びていない: {velocity:+0.0}km/h");
        Assert.True(sharpness > 2.0, $"お任せで投手のキレが伸びていない: {sharpness:+0.0}");
        Assert.True(GrowthShape.MeanGain(auto, "contact", pitcher: false) > 20, "お任せで野手のミートが伸びていない");
        Assert.True(GrowthShape.MeanGain(auto, "fielding", pitcher: false) > 20, "お任せで野手の守備が伸びていない");
    }

    /// <summary>
    /// 比べる道具（--mix・--plan）と既定が繋がっている: 土台＋球速20分・変化球10分と、--plan で書いた
    /// 打撃70・投げ込み50・守備40・走塁40・筋力40・遠投30・球速20・変化球10 は、300分で今のお任せと同じ配分。
    /// </summary>
    [Fact]
    public void MixAndPlan_MatchDefault_AtTheChosenShare()
    {
        var c = new RosterCoefficients();
        var p = ProspectGenerator.Intake(1, c, new Xoshiro256Random(Seed), fixedCount: 1)[0];
        static string Key(IEnumerable<MenuAllocation> a) => string.Join(",", a.OrderBy(x => x.Menu).Select(x => $"{x.Menu}:{x.Minutes}"));
        var expected = Key(TrainingPresets.Resolve(TrainingPlan.Default, 300, DefenseGroups.HomeMenu(p, null)));

        var mix = GrowthShape.BalancedMix(20, 10).PlanFor(p, new[] { p }, 300, c);
        Assert.Equal(expected, Key(TrainingPresets.Resolve(mix, 300)));

        var plan = GrowthShape.FixedPlan("B", new[]
        {
            ("Batting", 70), ("Pitching", 50), ("Defense", 40), ("BaseRunning", 40), ("Strength", 40), ("Throwing", 30),
            ("VelocityTraining", 20), ("BreakingBall", 10),
        }).PlanFor(p, new[] { p }, 300, c);
        Assert.Equal(expected, Key(TrainingPresets.Resolve(plan, 300)));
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

    /// <summary>お任せ・役割ごとのお任せの行は表示のみ＝赤の判定に入らない。</summary>
    [Fact]
    public void Failures_OnlyJudgeFocusedRows()
    {
        var spec = new GrowthArchetypeSpec("x", "仮", new[] { "power" }, new[] { "discipline" }, new[] { "PowerHitting" });
        var shares = new[]
        {
            new GrowthShape.ArchetypeShare(spec, "お任せ", 100, 10, 1),
            new GrowthShape.ArchetypeShare(spec, "長打打撃だけ", 100, 10, 6, Judged: true),
            new GrowthShape.ArchetypeShare(spec, "長打打撃だけ", 100, 10, 4, Judged: true),
        };
        var f = GrowthShape.Failures(shares, 0.5);
        Assert.Single(f);
        Assert.Equal(0.4, f[0].Survival, 9);
    }

    /// <summary>役割ごとのお任せ: 投手寄りは投手お任せ、野手寄りは野手お任せ。</summary>
    [Fact]
    public void RoleAuto_UsesPitcherOrBatterAuto()
    {
        var c = new RosterCoefficients();
        var cohort = ProspectGenerator.Intake(1, c, new Xoshiro256Random(Seed), fixedCount: 20);
        foreach (var p in cohort)
        {
            var plan = GrowthShape.RoleAuto.PlanFor(p, cohort, 300, c);
            Assert.Equal(PitcherRoleResolver.LeansPitcher(p, c) ? TrainingPreset.PitcherAuto : TrainingPreset.BatterAuto, plan.Preset);
        }
    }

    /// <summary>必要expを一定にする試し（切り分け用）: 基準の Lv で今の曲線と同じ値になり、Lv によらない。</summary>
    [Fact]
    public void FlatExp_IsConstantAtReferenceLevel()
    {
        var ctx = new SeasonContext();
        var flat = GrowthShape.FlatExp(ctx, 50).Training;
        Assert.Equal(ctx.Training.RequiredExp(50), flat.RequiredExp(10), 9);
        Assert.Equal(ctx.Training.RequiredExp(50), flat.RequiredExp(90), 9);
    }

    /// <summary>効きの曲線: 折れ線は段の値を通り、直線は両端を結ぶ。範囲の外は端の傾きで延ばす。</summary>
    [Fact]
    public void EffectCurve_InterpolatesAndExtrapolates()
    {
        var k = new GrowthShape.EffectCurve(AbilityCatalog.Get("contact"),
            new[] { 0.0, 10, 20, 30, 40 }, new[] { 0.0, 2, 3, 3.5, 4 });
        Assert.Equal(3.0, k.At(20, linear: false), 9);
        Assert.Equal(2.0, k.At(20, linear: true), 9);
        Assert.Equal(4.5, k.At(50, linear: false), 9);   // 最後の段の傾き 0.05
        Assert.Equal(1.0 / 3, k.UpperToLower, 9);        // 上 1/20 ÷ 下 3/20
    }
}
