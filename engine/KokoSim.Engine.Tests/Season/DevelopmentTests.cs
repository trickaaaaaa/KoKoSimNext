using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>育成モデルの検証（設計書02 §5）。成長段階の形・才能上限・必要exp曲線が設計通りか。</summary>
public sealed class DevelopmentTests
{
    // --- 成長段階の生涯獲得量（設計書02 §5.2 の設計値） ---

    [Theory]
    [InlineData(GrowthType.Early, 28.8)]
    [InlineData(GrowthType.Standard, 29.2)]
    [InlineData(GrowthType.Late, 31.2)]
    public void LifetimeTotal_MatchesDesignValues(GrowthType type, double expected)
    {
        var table = new GrowthStageTable();
        Assert.Equal(expected, table.LifetimeTotal(type), 6);
    }

    [Fact]
    public void LateBloomer_HasHighestLifetimeTotal()
    {
        var t = new GrowthStageTable();
        Assert.True(t.LifetimeTotal(GrowthType.Late) > t.LifetimeTotal(GrowthType.Standard));
        Assert.True(t.LifetimeTotal(GrowthType.Standard) > t.LifetimeTotal(GrowthType.Early));
    }

    // --- 必要exp曲線（設計書02 §5.1: 100×1.04^v。2026-08-15 案D で 1.05→1.04） ---

    [Theory]
    [InlineData(0, 100.0)]
    [InlineData(20, 219.11)]
    [InlineData(50, 710.67)]
    public void RequiredExp_FollowsFormula(int level, double expected)
    {
        var c = new TrainingCoefficients();
        Assert.Equal(expected, c.RequiredExp(level), 1);
    }

    // --- 成長段階の形（早熟=前半厚い / 晩成=後半厚い） ---

    private static int LevelsGainedInStage(GrowthType type, int stageIndex, int weeks)
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var p = new DevelopingPlayer { GrowthType = type };
        p.SetLevel(AbilityKind.Contact, 30);
        p.SetCap(AbilityKind.Contact, 99);
        for (var i = 0; i < weeks; i++)
        {
            DevelopmentModel.TrainWeek(p, TrainingMenu.Batting, stageIndex, 1.0, stages, c);
        }
        return p.Level(AbilityKind.Contact) - 30;
    }

    [Fact]
    public void EarlyBloomer_GainsMoreEarly_ThanLate()
    {
        var earlyStage0 = LevelsGainedInStage(GrowthType.Early, 0, 20); // 1年前半 ×1.4
        var earlyStage4 = LevelsGainedInStage(GrowthType.Early, 4, 20); // 3年 ×0.6
        Assert.True(earlyStage0 > earlyStage4, $"早熟 前半{earlyStage0} vs 3年{earlyStage4}");
    }

    [Fact]
    public void LateBloomer_GainsMoreLate_ThanEarly()
    {
        var lateStage0 = LevelsGainedInStage(GrowthType.Late, 0, 20); // ×0.6
        var lateStage4 = LevelsGainedInStage(GrowthType.Late, 4, 20); // ×1.8
        Assert.True(lateStage4 > lateStage0, $"晩成 前半{lateStage0} vs 3年{lateStage4}");
    }

    [Fact]
    public void LateBloomer_SurgesMoreThanEarlyBloomer_InFinalStage()
    {
        var earlyFinal = LevelsGainedInStage(GrowthType.Early, 4, 20);
        var lateFinal = LevelsGainedInStage(GrowthType.Late, 4, 20);
        Assert.True(lateFinal > earlyFinal, $"3年成長 早熟{earlyFinal} < 晩成{lateFinal}");
    }

    // --- 才能上限で停止 ---

    [Fact]
    public void Growth_StopsAtPotentialCap()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var p = new DevelopingPlayer { GrowthType = GrowthType.Standard };
        p.SetLevel(AbilityKind.Contact, 48);
        p.SetCap(AbilityKind.Contact, 50);

        for (var i = 0; i < 200; i++)
        {
            DevelopmentModel.TrainWeek(p, TrainingMenu.Batting, 2, 2.5, stages, c);
        }

        Assert.Equal(50, p.Level(AbilityKind.Contact)); // 上限を越えない
    }

    // --- 球速強化: 球速主体＋スタミナ/パワーを少し、コントロールは上げない（設計書03 §3.1） ---

    [Fact]
    public void VelocityTraining_RaisesVelocityStaminaPower_ButNotControl()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var p = new DevelopingPlayer();
        foreach (var k in new[] { AbilityKind.Velocity, AbilityKind.Stamina, AbilityKind.Power, AbilityKind.Control })
        {
            p.SetLevel(k, 30);
            p.SetCap(k, 99);
        }

        for (var i = 0; i < 30; i++)
        {
            DevelopmentModel.TrainWeek(p, TrainingMenu.VelocityTraining, 0, 1.0, stages, c);
        }

        Assert.True(p.Level(AbilityKind.Velocity) > 30);   // 主効果: 球速は伸びる
        Assert.True(p.Level(AbilityKind.Stamina) > 30);    // 副効果: スタミナも少し伸びる
        Assert.True(p.Level(AbilityKind.Power) > 30);      // 副効果: パワーも少し伸びる
        Assert.Equal(30, p.Level(AbilityKind.Control));    // コントロールは不変
        // 副効果(sub_factor=0.4)は主効果より伸びが小さい。
        Assert.True(p.Level(AbilityKind.Velocity) - 30 > p.Level(AbilityKind.Stamina) - 30);
    }

    // --- バント練習: バント主体＋ミートを少し（設計書03 §3.1） ---

    [Fact]
    public void BuntPractice_RaisesBunt_AndContactSub()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var p = new DevelopingPlayer();
        foreach (var k in new[] { AbilityKind.Bunt, AbilityKind.Contact })
        {
            p.SetLevel(k, 30);
            p.SetCap(k, 99);
        }

        for (var i = 0; i < 30; i++)
        {
            DevelopmentModel.TrainWeek(p, TrainingMenu.Bunt, 0, 1.0, stages, c);
        }

        Assert.True(p.Level(AbilityKind.Bunt) > 30);        // 主効果: バント
        Assert.True(p.Level(AbilityKind.Contact) > 30);     // 副効果: ミート
        Assert.True(p.Level(AbilityKind.Bunt) - 30 > p.Level(AbilityKind.Contact) - 30);
    }

    // --- 打撃練習の3分割: 弾道・選球眼に成長経路が生まれる（設計書03 §3.1） ---

    [Theory]
    [InlineData(TrainingMenu.Batting, AbilityKind.Contact, AbilityKind.Discipline)]       // ミート打撃
    [InlineData(TrainingMenu.PowerHitting, AbilityKind.Power, AbilityKind.LaunchTendency)] // 長打打撃
    [InlineData(TrainingMenu.PlateDiscipline, AbilityKind.Discipline, AbilityKind.Contact)]// 選球練習
    public void BattingMenus_RaiseMainAndSub(TrainingMenu menu, AbilityKind main, AbilityKind sub)
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var p = new DevelopingPlayer();
        p.SetLevel(main, 30); p.SetCap(main, 99);
        p.SetLevel(sub, 30); p.SetCap(sub, 99);

        for (var i = 0; i < 30; i++)
        {
            DevelopmentModel.TrainWeek(p, menu, 0, 1.0, stages, c);
        }

        Assert.True(p.Level(main) > 30);                    // 主効果
        Assert.True(p.Level(sub) > 30);                     // 副効果
        Assert.True(p.Level(main) - 30 > p.Level(sub) - 30); // 副効果の伸びは主効果より小さい
    }

    // --- 筋力トレ: パワー主体＋肩を少し（筋肉バカ育成, 設計書03 §3.1） ---

    [Fact]
    public void Strength_RaisesPower_AndArmStrengthSub()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var p = new DevelopingPlayer();
        foreach (var k in new[] { AbilityKind.Power, AbilityKind.ArmStrength })
        {
            p.SetLevel(k, 30);
            p.SetCap(k, 99);
        }

        for (var i = 0; i < 30; i++)
        {
            DevelopmentModel.TrainWeek(p, TrainingMenu.Strength, 0, 1.0, stages, c);
        }

        Assert.True(p.Level(AbilityKind.Power) > 30);        // 主効果: パワー
        Assert.True(p.Level(AbilityKind.ArmStrength) > 30);  // 副効果: 肩
        Assert.True(p.Level(AbilityKind.Power) - 30 > p.Level(AbilityKind.ArmStrength) - 30);
    }

    // --- 守備練習（内野/外野/捕手・issue #1636）: 守備・捕球＋グループの適性。就いている位置がいちばん伸びる ---

    [Fact]
    public void InfieldDefense_GrowsFieldingAndInfieldAptitudes_FocusOnAssigned()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var p = new DevelopingPlayer();
        p.SetLevel(AbilityKind.Fielding, 30);
        p.SetCap(AbilityKind.Fielding, 99);

        for (var i = 0; i < 30; i++)
            DevelopmentModel.TrainWeek(p, TrainingMenu.InfieldDefense, 0, 1.0, stages, c,
                assignedPosition: FieldPosition.Shortstop);

        Assert.True(p.Level(AbilityKind.Fielding) > 30);          // 守備地力も伸びる
        foreach (var pos in new[] { FieldPosition.Pitcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
                                     FieldPosition.ThirdBase })
        {
            Assert.True(p.Aptitude(pos) > 50, $"{pos} が伸びていない");
            Assert.True(p.Aptitude(FieldPosition.Shortstop) > p.Aptitude(pos), $"就いている遊撃が {pos} より伸びていない");
        }
        Assert.Equal(50, p.Aptitude(FieldPosition.Catcher));      // 別グループは不変
        Assert.Equal(50, p.Aptitude(FieldPosition.CenterField));
    }

    [Fact]
    public void GroupDefense_Bench_FocusesOnBestPositionInGroup()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var p = new DevelopingPlayer();
        p.SetAptitude(FieldPosition.RightField, 60);  // 外野で一番得意＝右翼

        for (var i = 0; i < 30; i++)
            DevelopmentModel.TrainWeek(p, TrainingMenu.OutfieldDefense, 0, 1.0, stages, c); // 控え（位置なし）

        var rf = p.Aptitude(FieldPosition.RightField) - 60;
        var cf = p.Aptitude(FieldPosition.CenterField) - 50;
        Assert.True(rf > cf, $"控えは一番得意な右翼が重く伸びる: rf+{rf} cf+{cf}");
        Assert.True(cf > 0);
        Assert.Equal(50, p.Aptitude(FieldPosition.Shortstop));
    }

    [Fact]
    public void GroupDefense_AssignedInOtherGroup_FallsBackToBestInGroup()
    {
        // 遊撃に就いている選手が外野守備練習を振る（コンバート）: 外野の中で一番得意な位置が重く伸びる。
        var p = new DevelopingPlayer();
        p.SetAptitude(FieldPosition.LeftField, 55);
        Assert.Equal(FieldPosition.LeftField,
            DefenseGroups.FocusPosition(p, DefenseGroup.Outfield, FieldPosition.Shortstop));
        Assert.Equal(FieldPosition.Shortstop,
            DefenseGroups.FocusPosition(p, DefenseGroup.Infield, FieldPosition.Shortstop));
        Assert.Equal(FieldPosition.Catcher,
            DefenseGroups.FocusPosition(p, DefenseGroup.Catcher, null));
    }

    [Fact]
    public void DefenseGroups_PitcherIsInfield()
    {
        Assert.Equal(DefenseGroup.Infield, DefenseGroups.GroupOf(FieldPosition.Pitcher));
        Assert.Equal(DefenseGroup.Catcher, DefenseGroups.GroupOf(FieldPosition.Catcher));
        Assert.Equal(DefenseGroup.Outfield, DefenseGroups.GroupOf(FieldPosition.CenterField));
        Assert.Null(DefenseGroups.GroupOf(FieldPosition.DesignatedHitter));
    }

    // --- 成長タイプの分野別化（設計書02 §5.2・issue #866） ---

    /// <summary>
    /// 分野ごとに違うタイプの選手で、同じ練習でも分野ごとに伸びる時期が変わる（issue #866 完了条件）。
    /// 投球=早熟・打撃=晩成の選手は、1年前半は投球がよく伸び打撃は伸びず、3年では逆転する。
    /// </summary>
    [Fact]
    public void DifferentDomainTypes_FollowOwnStageCurve_IndependentOfOtherDomains()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();

        DevelopingPlayer NewPlayer()
        {
            var p = new DevelopingPlayer
            {
                PitchingGrowthType = GrowthType.Early,
                BattingGrowthType = GrowthType.Late,
            };
            p.SetLevel(AbilityKind.Control, 30); p.SetCap(AbilityKind.Control, 99);
            p.SetLevel(AbilityKind.Contact, 30); p.SetCap(AbilityKind.Contact, 99);
            return p;
        }

        (int PitchingGain, int BattingGain) Run(int stageIndex)
        {
            var p = NewPlayer();
            for (var i = 0; i < 20; i++)
            {
                DevelopmentModel.TrainWeek(p, TrainingMenu.Pitching, stageIndex, 1.0, stages, c);
                DevelopmentModel.TrainWeek(p, TrainingMenu.Batting, stageIndex, 1.0, stages, c);
            }
            return (p.Level(AbilityKind.Control) - 30, p.Level(AbilityKind.Contact) - 30);
        }

        var early = Run(0); // 1年前半: 早熟×1.4・晩成×0.6
        var late = Run(4);  // 3年: 早熟×0.6・晩成×1.8

        // 投球（早熟）は前半の方がよく伸びる。
        Assert.True(early.PitchingGain > late.PitchingGain,
            $"投球(早熟) 前半{early.PitchingGain} vs 3年{late.PitchingGain}");
        // 打撃（晩成）は3年の方がよく伸びる＝同じ選手でも分野ごとに伸びる時期が違う。
        Assert.True(late.BattingGain > early.BattingGain,
            $"打撃(晩成) 前半{early.BattingGain} vs 3年{late.BattingGain}");
    }

    /// <summary>
    /// 分野別の型を一切設定しない（null＝旧セーブ相当）選手は、全分野を基本タイプで明示した選手と
    /// 1ビット一致する（issue #866 完了条件: 旧挙動の保存）。
    /// </summary>
    [Fact]
    public void AllDomainsNull_MatchesAllDomainsExplicitlySameAsBase()
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();

        var implicitBase = new DevelopingPlayer { GrowthType = GrowthType.Late };
        var explicitBase = new DevelopingPlayer
        {
            GrowthType = GrowthType.Late,
            PitchingGrowthType = GrowthType.Late,
            BattingGrowthType = GrowthType.Late,
            DefenseGrowthType = GrowthType.Late,
        };
        foreach (var p in new[] { implicitBase, explicitBase })
            foreach (var k in AbilityKinds.All) { p.SetLevel(k, 30); p.SetCap(k, 99); }

        // VelocityTraining は主効果(球速)+副効果(球威/スタミナ/パワー)で投球と打撃の分野が混在するメニュー。
        for (var i = 0; i < 20; i++)
        {
            DevelopmentModel.TrainWeek(implicitBase, TrainingMenu.VelocityTraining, 2, 1.0, stages, c);
            DevelopmentModel.TrainWeek(explicitBase, TrainingMenu.VelocityTraining, 2, 1.0, stages, c);
        }

        foreach (var k in AbilityKinds.All)
        {
            Assert.Equal(implicitBase.Exp(k), explicitBase.Exp(k), 9);
            Assert.Equal(implicitBase.Level(k), explicitBase.Level(k));
        }
    }

    // --- 適性の緩め係数（守備適性 未決1）: 必要expを下げると同じ週数で適性が速く伸びる ---

    [Fact]
    public void AptitudeRequiredExpFactor_BelowOne_GrowsFaster()
    {
        var stages = new GrowthStageTable();

        var baseline = new DevelopingPlayer();
        var eased = new DevelopingPlayer();
        var strict = new TrainingCoefficients { AptitudeRequiredExpFactor = 1.0 };
        var loose = new TrainingCoefficients { AptitudeRequiredExpFactor = 0.6 };

        for (var i = 0; i < 30; i++)
        {
            DevelopmentModel.TrainWeek(baseline, TrainingMenu.InfieldDefense, 0, 1.0, stages, strict,
                assignedPosition: FieldPosition.Shortstop);
            DevelopmentModel.TrainWeek(eased, TrainingMenu.InfieldDefense, 0, 1.0, stages, loose,
                assignedPosition: FieldPosition.Shortstop);
        }

        // 緩め係数（必要exp×0.6）の方が同じ週数で適性が高くなる。
        Assert.True(eased.Aptitude(FieldPosition.Shortstop) > baseline.Aptitude(FieldPosition.Shortstop),
            $"eased={eased.Aptitude(FieldPosition.Shortstop)} vs baseline={baseline.Aptitude(FieldPosition.Shortstop)}");
        // 既定は issue #402 で data/coefficients.yaml training.aptitude_required_exp_factor（0.6）へ揃えた。
        Assert.Equal(0.6, new TrainingCoefficients().AptitudeRequiredExpFactor);
    }
}
