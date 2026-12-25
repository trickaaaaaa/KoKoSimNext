using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 練習時間配分育成（設計書03 §3.1）の検証。後方互換（1メニュー満額=TrainWeek一致）、
/// 分配分の按分、施設budget増による成長増、休養/未配分の扱いを確認。決定論。
/// </summary>
public sealed class TrainingPlanTests
{
    private const int Ref = 300;

    private static DevelopingPlayer NewBatter()
    {
        var p = new DevelopingPlayer();
        PitcherRoleResolver.SeedAptitudeForRole(p, false);
        foreach (var k in new[] { AbilityKind.Contact, AbilityKind.Power, AbilityKind.Discipline,
                                  AbilityKind.Stamina, AbilityKind.Fielding })
        {
            p.SetLevel(k, 30);
            p.SetCap(k, 99);
        }
        return p;
    }

    // 1. 後方互換: 1メニューに基準週フル配分 → TrainWeek と exp/level 厳密一致。
    [Fact]
    public void TrainWeekPlan_SingleFullBudget_EqualsLegacyTrainWeek()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();

        var legacy = NewBatter();
        var plan = NewBatter();
        for (var i = 0; i < 8; i++)
        {
            DevelopmentModel.TrainWeek(legacy, TrainingMenu.Batting, 0, 1.0, stages, c);
            DevelopmentModel.TrainWeekPlan(plan,
                new[] { new MenuAllocation(TrainingMenu.Batting, Ref) },
                Ref, 0, 1.0, stages, c);
        }

        foreach (var k in AbilityKinds.All)
        {
            Assert.Equal(legacy.Level(k), plan.Level(k));
            Assert.Equal(legacy.Exp(k), plan.Exp(k), 9);
        }
    }

    // 2. 分配分: 150/150分の2メニューは、各300分満額のちょうど半分ずつ成長する。
    // 開始Lvは60（issue #865でbase_main_exp 130→290に上げた後、Lv30開始だと週内に複数回レベルアップして
    // 残expが「レベル→exp」の辞書順になり、半分ちょうどにならない。Lv60はフル配分でもレベルアップしない
    // 必要exp（RequiredExp(60)>フル配分1週分）に収まる値を実測で選んだ＝残expの単純な比較が成立する）。
    private static DevelopingPlayer NewBatterAt(int level)
    {
        var p = new DevelopingPlayer();
        PitcherRoleResolver.SeedAptitudeForRole(p, false);
        foreach (var k in new[] { AbilityKind.Contact, AbilityKind.Power, AbilityKind.Discipline,
                                  AbilityKind.Stamina, AbilityKind.Fielding })
        {
            p.SetLevel(k, level);
            p.SetCap(k, 99);
        }
        return p;
    }

    [Fact]
    public void TrainWeekPlan_SplitByMinutes_DistributesExp()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();

        var full = NewBatterAt(60);
        DevelopmentModel.TrainWeekPlan(full,
            new[] { new MenuAllocation(TrainingMenu.Batting, Ref) },
            Ref, 0, 1.0, stages, c);

        var half = NewBatterAt(60);
        DevelopmentModel.TrainWeekPlan(half,
            new[] { new MenuAllocation(TrainingMenu.Batting, Ref / 2), new MenuAllocation(TrainingMenu.InfieldDefense, Ref / 2) },
            Ref, 0, 1.0, stages, c);

        // ミートは満額の半分の exp（満額＝1メニューだけ は打ち込みボーナス ×FocusBonusMultiplier が掛かる・半々は掛からない・issue #2086）。
        Assert.Equal(full.Exp(AbilityKind.Contact) / 2.0 / c.FocusBonusMultiplier, half.Exp(AbilityKind.Contact), 6);
        // 守備も伸びている（別メニュー同時進行）。
        Assert.True(half.Exp(AbilityKind.Fielding) > 0);
    }

    // 3. 施設budget増: 600分フル配分は300分より成長が大きい。
    [Fact]
    public void TrainWeekPlan_HigherBudget_GrowsMore()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();

        var small = NewBatter();
        DevelopmentModel.TrainWeekPlan(small,
            new[] { new MenuAllocation(TrainingMenu.Batting, 300) },
            Ref, 0, 1.0, stages, c);

        var big = NewBatter();
        DevelopmentModel.TrainWeekPlan(big,
            new[] { new MenuAllocation(TrainingMenu.Batting, 600) },
            Ref, 0, 1.0, stages, c);

        // 600分だと週内にレベルアップして exp を消費しうる（base_main_exp 130 では実際に起きる）ので、
        // 残exp ではなく「レベル→exp」の辞書順で進みを比べる。
        var bigLv = big.Level(AbilityKind.Contact);
        var smallLv = small.Level(AbilityKind.Contact);
        Assert.True(bigLv > smallLv || (bigLv == smallLv && big.Exp(AbilityKind.Contact) > small.Exp(AbilityKind.Contact)),
            $"600分({bigLv}/{big.Exp(AbilityKind.Contact):F1}) が 300分({smallLv}/{small.Exp(AbilityKind.Contact):F1}) より進んでいない");
    }

    // 4. 休養メニューは効果なし（成長させない）。
    [Fact]
    public void RestMenu_NoGrowth()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var p = NewBatter();

        DevelopmentModel.TrainWeekPlan(p,
            new[] { new MenuAllocation(TrainingMenu.Rest, Ref) },
            Ref, 0, 1.0, stages, c);

        foreach (var k in AbilityKinds.All)
            Assert.Equal(0.0, p.Exp(k), 9);
    }

    // 4b. 未配分（budgetに満たない）分は効果なし（idle）。
    [Fact]
    public void UnallocatedMinutes_NoEffect()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();

        var partial = NewBatter();
        DevelopmentModel.TrainWeekPlan(partial,
            new[] { new MenuAllocation(TrainingMenu.Batting, 100) }, // 300分中100分だけ使用
            Ref, 0, 0.5, stages, c);   // 合宿倍率0.5＝満額でもレベルが上がらず exp が線形に読める

        var full = NewBatter();
        DevelopmentModel.TrainWeekPlan(full,
            new[] { new MenuAllocation(TrainingMenu.Batting, Ref) }, // 300分を満額
            Ref, 0, 0.5, stages, c);   // 合宿倍率0.5＝満額でもレベルが上がらず exp が線形に読める

        Assert.Equal(partial.Level(AbilityKind.Contact), full.Level(AbilityKind.Contact));
        // 残り200分は未配分で捨てられる＝満額の exp のちょうど1/3（どちらも1メニュー100%＝集中ボーナスは同じ）。
        // 未配分を満額へ引き伸ばす実装なら partial==full になり落ちる。
        Assert.True(full.Exp(AbilityKind.Contact) > 0);
        Assert.Equal(full.Exp(AbilityKind.Contact) / 3.0, partial.Exp(AbilityKind.Contact), 9);
    }

    // 7. お任せプリセットは現行の週サイクルと平均等価（回帰防止）。
    //    旧サイクル（1週1メニュー満額をローテ）と新お任せ（毎週budgetを按分）を LCM 週数で回し総成長を比較。
    [Fact]
    public void BatterAuto_AverageMatchesLegacyCycle()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        const int weeks = 45; // LCM(9,5) で旧サイクル長9を割り切る

        // 旧サイクル（BatterCycle 相当: 8訓練+休養、週番号ローテ）。
        TrainingMenu[] legacyCycle =
        {
            TrainingMenu.Batting, TrainingMenu.PowerHitting, TrainingMenu.PlateDiscipline,
            TrainingMenu.Strength, TrainingMenu.InfieldDefense, TrainingMenu.BaseRunning,
            TrainingMenu.Throwing, TrainingMenu.Bunt, TrainingMenu.Rest,
        };
        // 旧サイクルは毎週1メニュー満額＝打ち込みボーナス（issue #2086）の条件に毎週当たる。ボーナスより前の仕組みとの
        // 配分の等価性を見るので、旧サイクル側はボーナスなし（×1.0）で回す（倍率を 1.3 へ上げたときに比が 0.82 へずれた・2026-12-09）。
        var legacyC = c with { FocusBonusMultiplier = 1.0 };
        var legacy = HighCapBatter();
        for (var w = 0; w < weeks; w++)
            DevelopmentModel.TrainWeek(legacy, legacyCycle[w % legacyCycle.Length],
                0, 1.0, stages, legacyC);

        // 新お任せ（BatterAuto を毎週 budget=300 で按分）。
        var auto = HighCapBatter();
        for (var w = 0; w < weeks; w++)
        {
            var alloc = TrainingPresets.Resolve(new TrainingPlan { Preset = TrainingPreset.BatterAuto }, 300);
            DevelopmentModel.TrainWeekPlan(auto, alloc, Ref, 0, 1.0, stages, c);
        }

        var legacyTotal = 0;
        var autoTotal = 0;
        foreach (var k in AbilityKinds.All)
        {
            legacyTotal += legacy.Level(k) - 30;
            autoTotal += auto.Level(k) - 30;
        }
        // 端数配分による微差は許容（±15%）。総成長量が同オーダーであることを保証。
        Assert.InRange(autoTotal / (double)legacyTotal, 0.85, 1.15);
    }

    private static DevelopingPlayer HighCapBatter()
    {
        var p = new DevelopingPlayer();
        PitcherRoleResolver.SeedAptitudeForRole(p, false);
        foreach (var k in AbilityKinds.All)
        {
            p.SetLevel(k, 30);
            p.SetCap(k, 99);
        }
        return p;
    }

    // --- プリセット（設計書03 §3.1） ---

    // 6. 各プリセットが budget をちょうど満たす（合計=budget、決定論）。
    [Theory]
    [InlineData(TrainingPreset.PitcherAuto)]
    [InlineData(TrainingPreset.BatterAuto)]
    [InlineData(TrainingPreset.Balanced)]
    [InlineData(TrainingPreset.DefenseFocus)]
    [InlineData(TrainingPreset.AceDevelopment)]
    [InlineData(TrainingPreset.SluggerDevelopment)]
    [InlineData(TrainingPreset.CatcherUtility)]
    [InlineData(TrainingPreset.InfieldUtility)]
    [InlineData(TrainingPreset.OutfieldUtility)]
    [InlineData(TrainingPreset.SpeedDevelopment)]
    [InlineData(TrainingPreset.FinessePitcher)]
    [InlineData(TrainingPreset.PowerPitcher)]
    [InlineData(TrainingPreset.WorkhorsePitcher)]
    public void Preset_FillsBudgetExactly(TrainingPreset preset)
    {
        const int budget = 300;
        var alloc = TrainingPresets.Resolve(new TrainingPlan { Preset = preset }, budget);

        var total = 0;
        foreach (var a in alloc) total += a.Minutes;
        Assert.Equal(budget, total);
        Assert.NotEmpty(alloc);
    }

    // issue #680: 練習計画を組んでいない選手の既定は全員バランス型。ゲームが判定した投手らしさで変えない。
    [Fact]
    public void DefaultPlan_IsBalanced_ForEveryone()
    {
        Assert.Equal(TrainingPreset.Balanced, TrainingPlan.Default.Preset);
    }

    // issue #680: バランス型は全員共通の配分（打撃・投球・守備を含む）。入力に選手を取らない＝判定が入る余地がない。
    [Fact]
    public void Balanced_MixesBattingPitchingAndDefense()
    {
        var alloc = TrainingPresets.Resolve(new TrainingPlan { Preset = TrainingPreset.Balanced }, 300);
        var menus = new HashSet<TrainingMenu>();
        foreach (var a in alloc) menus.Add(a.Menu);
        Assert.Contains(TrainingMenu.Batting, menus);
        Assert.Contains(TrainingMenu.Pitching, menus);
        Assert.Contains(TrainingMenu.InfieldDefense, menus);
    }

    // issue #2085（2026-12-05 オーナー決定 案A）: バランス型（＝練習計画を組んでいない選手の既定）に球速練習・変化球練習を
    // 少しだけ入れる。週300分で球速20分・変化球10分（合わせて1/10）。土台は打撃70・投げ込み50・守備40・走塁40・筋力40・遠投30
    // （投げ込みは足す前の50のまま＝制球の伸びを削らない・2026-12-06 オーナー判断）。
    [Fact]
    public void Balanced_AddsALittleVelocityAndBreakingBall()
    {
        var alloc = TrainingPresets.Resolve(TrainingPlan.Default, 300);
        var minutes = new Dictionary<TrainingMenu, int>();
        foreach (var a in alloc) minutes[a.Menu] = a.Minutes;
        var expected = new Dictionary<TrainingMenu, int>
        {
            [TrainingMenu.Batting] = 70, [TrainingMenu.Pitching] = 50, [TrainingMenu.InfieldDefense] = 40,
            [TrainingMenu.BaseRunning] = 40, [TrainingMenu.Strength] = 40, [TrainingMenu.Throwing] = 30,
            [TrainingMenu.VelocityTraining] = 20, [TrainingMenu.BreakingBall] = 10,
        };
        Assert.Equal(expected.OrderBy(kv => kv.Key), minutes.OrderBy(kv => kv.Key));
    }

    // issue #2085: 施設で練習時間が変わっても、球速・変化球は少量のまま（合わせて週の1/6以下）で、0にもならない。
    [Theory]
    [InlineData(250)]
    [InlineData(300)]
    [InlineData(400)]
    public void Balanced_PitchingTouch_StaysSmallAcrossBudgets(int budget)
    {
        var alloc = TrainingPresets.Resolve(TrainingPlan.Default, budget);
        var velocity = alloc.Where(a => a.Menu == TrainingMenu.VelocityTraining).Sum(a => a.Minutes);
        var breaking = alloc.Where(a => a.Menu == TrainingMenu.BreakingBall).Sum(a => a.Minutes);
        Assert.True(velocity > 0 && breaking > 0, $"{budget}分: 球速 {velocity}分・変化球 {breaking}分");
        Assert.True(velocity + breaking <= budget / 6, $"{budget}分: 球速＋変化球 {velocity + breaking}分が多すぎる");
    }

    // issue #1224: お任せは休養枠を持たず、配分合計が budget ちょうどになる（配分バーに空白が出ない）。
    [Theory]
    [InlineData(TrainingPreset.PitcherAuto)]
    [InlineData(TrainingPreset.BatterAuto)]
    [InlineData(TrainingPreset.Balanced)]
    [InlineData(TrainingPreset.DefenseFocus)]
    [InlineData(TrainingPreset.AceDevelopment)]
    [InlineData(TrainingPreset.SluggerDevelopment)]
    [InlineData(TrainingPreset.CatcherUtility)]
    [InlineData(TrainingPreset.InfieldUtility)]
    [InlineData(TrainingPreset.OutfieldUtility)]
    [InlineData(TrainingPreset.SpeedDevelopment)]
    [InlineData(TrainingPreset.FinessePitcher)]
    [InlineData(TrainingPreset.PowerPitcher)]
    [InlineData(TrainingPreset.WorkhorsePitcher)]
    public void Presets_FillBudgetExactly_WithoutRest(TrainingPreset preset)
    {
        foreach (var budget in new[] { 300, 250, 400 })
        {
            var alloc = TrainingPresets.Resolve(new TrainingPlan { Preset = preset }, budget);
            var total = 0;
            foreach (var a in alloc)
            {
                Assert.NotEqual(TrainingMenu.Rest, a.Menu);
                total += a.Minutes;
            }
            Assert.Equal(budget, total);
        }
    }

    // issue #2385: 足した7つの配分（週300分・2026-12-19 オーナー決定）。10分刻みで端数の偏りが無い。
    [Theory]
    [InlineData(TrainingPreset.CatcherUtility, "CatcherDefense=120,Throwing=90,Batting=60,Strength=30")]
    [InlineData(TrainingPreset.InfieldUtility, "InfieldDefense=120,Throwing=60,Batting=60,BaseRunning=30,Bunt=30")]
    [InlineData(TrainingPreset.OutfieldUtility, "OutfieldDefense=90,Throwing=60,BaseRunning=60,Batting=60,PowerHitting=30")]
    [InlineData(TrainingPreset.SpeedDevelopment, "BaseRunning=120,Batting=90,Bunt=60,InfieldDefense=30")]
    [InlineData(TrainingPreset.FinessePitcher, "Pitching=120,BreakingBall=90,Running=60,VelocityTraining=30")]
    [InlineData(TrainingPreset.PowerPitcher, "VelocityTraining=120,Strength=90,Running=60,Pitching=30")]
    [InlineData(TrainingPreset.WorkhorsePitcher, "Running=120,Pitching=90,BreakingBall=60,VelocityTraining=30")]
    public void AddedPresets_ResolveToTheDecidedMinutes(TrainingPreset preset, string expected)
    {
        var alloc = TrainingPresets.Resolve(new TrainingPlan { Preset = preset }, 300);
        Assert.Equal(expected, string.Join(",", System.Linq.Enumerable.Select(alloc, a => $"{a.Menu}={a.Minutes}")));
    }

    // issue #2385: 守備グループを固定する3つは、選手のふだんの守備練習に置き換わらない（コンバート先として選べる）。
    // 俊足・機動力型の守備は今までどおり選手のふだんのグループ。
    [Theory]
    [InlineData(TrainingPreset.CatcherUtility, TrainingMenu.CatcherDefense)]
    [InlineData(TrainingPreset.InfieldUtility, TrainingMenu.InfieldDefense)]
    [InlineData(TrainingPreset.OutfieldUtility, TrainingMenu.OutfieldDefense)]
    public void UtilityPresets_KeepTheirDefenseGroup_ForAnyPlayer(TrainingPreset preset, TrainingMenu expected)
    {
        var groups = new[] { TrainingMenu.CatcherDefense, TrainingMenu.InfieldDefense, TrainingMenu.OutfieldDefense };
        foreach (var home in groups)
        {
            var alloc = TrainingPresets.Resolve(new TrainingPlan { Preset = preset }, 300, home);
            var defense = System.Linq.Enumerable.Where(alloc, a => System.Array.IndexOf(groups, a.Menu) >= 0);
            Assert.Equal(expected, Assert.Single(defense).Menu);

            Assert.Contains(TrainingPresets.Resolve(new TrainingPlan { Preset = TrainingPreset.SpeedDevelopment }, 300, home),
                a => a.Menu == home);
        }
    }

    // issue #2385: 新しいプリセットを選んだ計画もセーブを往復できる（名前で書く＝並びに依らない）。
    [Fact]
    public void EveryPreset_SurvivesTheSaveRoundTrip_ByName()
    {
        foreach (var preset in System.Enum.GetValues<TrainingPreset>())
        {
            var json = KokoSim.Engine.Saves.DevelopingPlayerSaves.TrainingPlanToJson(new TrainingPlan { Preset = preset });
            Assert.Equal(preset.ToString(), json.Str("preset"));
            Assert.Equal(preset, KokoSim.Engine.Saves.DevelopingPlayerSaves.TrainingPlanFromJson(json).Preset);
        }
    }

    [Fact]
    public void PitcherAuto_UsesOnlyPitcherMenus()
    {
        var alloc = TrainingPresets.Resolve(new TrainingPlan { Preset = TrainingPreset.PitcherAuto }, 300);
        var allowed = new HashSet<TrainingMenu>
        {
            TrainingMenu.Pitching, TrainingMenu.BreakingBall, TrainingMenu.Running,
            TrainingMenu.VelocityTraining,
        };
        foreach (var a in alloc) Assert.Contains(a.Menu, allowed);
    }

    // issue #1534: プリセットが練習画面の配分欄に行の無いメニューを使うと、その分が画面の合計に数えられず
    // 「残り 70/300分」と余って見える（守備重視型で起きていた）。issue #1636 で守備練習は内野/外野/捕手の3行になり、
    // プリセットの守備練習は選手のふだんのグループ（指定なしは内野）になる＝外野・捕手は選手を渡したときだけ出る。
    [Theory]
    [InlineData(TrainingPreset.PitcherAuto)]
    [InlineData(TrainingPreset.BatterAuto)]
    [InlineData(TrainingPreset.Balanced)]
    [InlineData(TrainingPreset.DefenseFocus)]
    [InlineData(TrainingPreset.AceDevelopment)]
    [InlineData(TrainingPreset.SluggerDevelopment)]
    public void Presets_UseOnlyInfieldDefense_WhenNoPlayerGiven(TrainingPreset preset)
    {
        foreach (var a in TrainingPresets.Resolve(new TrainingPlan { Preset = preset }, 300))
        {
            Assert.NotEqual(TrainingMenu.OutfieldDefense, a.Menu);
            Assert.NotEqual(TrainingMenu.CatcherDefense, a.Menu);
        }
    }

    // 8. コピー: b.Plan = a.Plan 後、b用に新プランを作っても a は不変（immutable の安全性, 要件6）。
    [Fact]
    public void Copy_SharesImmutablePlan_SourceUnaffected()
    {
        var a = new DevelopingPlayer { Plan = new TrainingPlan { Preset = TrainingPreset.AceDevelopment } };
        var b = new DevelopingPlayer();

        b.Plan = a.Plan;                                   // コピー（参照共有だが不変）
        Assert.Equal(TrainingPreset.AceDevelopment, b.Plan!.Preset);

        b.Plan = new TrainingPlan { Preset = TrainingPreset.SluggerDevelopment }; // b を差し替え
        Assert.Equal(TrainingPreset.AceDevelopment, a.Plan!.Preset);              // a は無傷
    }

    // 9. Custom が budget 超過なら比例縮小して合計=budget、不足ならそのまま（idle）。
    [Fact]
    public void Resolve_CustomOverBudget_ScalesDown()
    {
        var over = new TrainingPlan
        {
            Preset = TrainingPreset.Custom,
            Allocations = new[]
            {
                new MenuAllocation(TrainingMenu.Batting, 400),
                new MenuAllocation(TrainingMenu.InfieldDefense, 200),
            },
        };
        var alloc = TrainingPresets.Resolve(over, 300);
        var total = 0;
        foreach (var a in alloc) total += a.Minutes;
        Assert.Equal(300, total); // 600→300 に比例縮小

        var under = new TrainingPlan
        {
            Preset = TrainingPreset.Custom,
            Allocations = new[] { new MenuAllocation(TrainingMenu.Batting, 100) },
        };
        var alloc2 = TrainingPresets.Resolve(under, 300);
        var total2 = 0;
        foreach (var a in alloc2) total2 += a.Minutes;
        Assert.Equal(100, total2); // 不足はそのまま（残り idle）
    }
}
