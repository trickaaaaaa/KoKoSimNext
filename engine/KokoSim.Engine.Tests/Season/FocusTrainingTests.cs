using System.Linq;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 尖った育て方が損にならないようにする（issue #2086・設計書02 §5.1c・設計書21 §3a）。
/// A 打ち込みボーナス（1メニューが週の6割以上なら exp×1.2）／③ 才能上限に届いた後の exp を同じ分野の次の長所へ回す／
/// D ミート・走力の上の段（物理Lv50 超）の効きの傾き。
/// </summary>
public sealed class FocusTrainingTests
{
    private const int Ref = 300;
    private static readonly GrowthStageTable Stages = new();

    private static DevelopingPlayer Batter(int contact = 40, int power = 40, int discipline = 40)
    {
        var p = new DevelopingPlayer();
        PitcherRoleResolver.SeedAptitudeForRole(p, false);
        foreach (var k in AbilityKinds.All)
        {
            p.SetLevel(k, 30);
            p.SetCap(k, 90);
        }
        p.SetLevel(AbilityKind.Contact, contact);
        p.SetLevel(AbilityKind.Power, power);
        p.SetLevel(AbilityKind.Discipline, discipline);
        return p;
    }

    private static void Train(DevelopingPlayer p, TrainingCoefficients c, params MenuAllocation[] alloc)
        => DevelopmentModel.TrainWeekPlan(p, alloc, Ref, 0, 1.0, Stages, c);

    // ── A 打ち込みボーナス ──

    [Fact]
    public void FocusBonus_DefaultsMatchOwnerDecision()
    {
        var c = new TrainingCoefficients();
        Assert.Equal(0.6, c.FocusBonusShare);
        Assert.Equal(1.2, c.FocusBonusMultiplier);
    }

    /// <summary>1メニューだけ（100%）は主効果・副効果とも ×1.2。守備位置適性には掛けない。</summary>
    [Fact]
    public void FocusBonus_SingleMenu_MultipliesMainAndSubExp()
    {
        var on = new TrainingCoefficients();
        var off = on with { FocusBonusMultiplier = 1.0 };
        var a = Batter();
        var b = Batter();
        Train(a, on, new MenuAllocation(TrainingMenu.Batting, Ref));
        Train(b, off, new MenuAllocation(TrainingMenu.Batting, Ref));
        Assert.Equal(b.Exp(AbilityKind.Contact) * 1.2, a.Exp(AbilityKind.Contact), 6);
        Assert.Equal(b.Exp(AbilityKind.Discipline) * 1.2, a.Exp(AbilityKind.Discipline), 6);

        var d1 = Batter();
        var d2 = Batter();
        Train(d1, on, new MenuAllocation(TrainingMenu.InfieldDefense, Ref));
        Train(d2, off, new MenuAllocation(TrainingMenu.InfieldDefense, Ref));
        foreach (var pos in DefenseGroups.Positions(DefenseGroup.Infield))
            Assert.Equal(d2.AptitudeExp(pos), d1.AptitudeExp(pos), 9);
    }

    /// <summary>60%/40% は 60% のメニューだけに掛かる（ちょうど閾値で発動）。</summary>
    [Fact]
    public void FocusBonus_SixtyForty_OnlyTheSixtyPercentMenu()
    {
        var on = new TrainingCoefficients();
        var off = on with { FocusBonusMultiplier = 1.0 };
        var a = Batter();
        var b = Batter();
        var alloc = new[] { new MenuAllocation(TrainingMenu.PowerHitting, 180), new MenuAllocation(TrainingMenu.BaseRunning, 120) };
        Train(a, on, alloc);
        Train(b, off, alloc);
        Assert.Equal(b.Exp(AbilityKind.Power) * 1.2, a.Exp(AbilityKind.Power), 6);
        Assert.Equal(b.Exp(AbilityKind.Speed), a.Exp(AbilityKind.Speed), 9);
    }

    /// <summary>半々（50%/50%）とお任せ（一番多いメニューで 23%）は発動しない＝倍率1.0と1ビット一致。</summary>
    [Fact]
    public void FocusBonus_DoesNotFire_ForHalfHalfOrAuto()
    {
        var on = new TrainingCoefficients();
        var off = on with { FocusBonusMultiplier = 1.0 };
        var half = new[] { new MenuAllocation(TrainingMenu.Batting, 150), new MenuAllocation(TrainingMenu.PowerHitting, 150) };
        var auto = TrainingPresets.Resolve(TrainingPlan.Default, Ref, TrainingMenu.InfieldDefense).ToArray();
        Assert.True(auto.Max(x => x.Minutes) < 0.6 * auto.Sum(x => x.Minutes));
        foreach (var alloc in new[] { half, auto })
        {
            var a = Batter();
            var b = Batter();
            Train(a, on, alloc);
            Train(b, off, alloc);
            foreach (var k in AbilityKinds.All)
            {
                Assert.Equal(b.Level(k), a.Level(k));
                Assert.Equal(b.Exp(k), a.Exp(k));
            }
        }
    }

    /// <summary>どのプリセットも閾値に届かない（守備重視の守備練習 50% が最大）。</summary>
    [Fact]
    public void FocusBonus_NoPresetReachesTheShare()
    {
        var c = new TrainingCoefficients();
        foreach (var preset in System.Enum.GetValues<TrainingPreset>().Where(x => x != TrainingPreset.Custom))
        {
            var alloc = TrainingPresets.Resolve(new TrainingPlan { Preset = preset }, Ref, TrainingMenu.InfieldDefense);
            var total = alloc.Sum(x => x.Minutes);
            Assert.All(alloc, x => Assert.Equal(1.0, DevelopmentModel.FocusBonus(x.Minutes, total, c)));
        }
    }

    // ── ③ 上限に届いた後の exp を次の長所へ ──

    /// <summary>回し先は同じ分野で上限に届いていない能力のうち Lv の一番高いもの（弱点ではない）。上限の能力・別分野・弾道は回し先にしない。</summary>
    [Fact]
    public void OverflowTarget_IsHighestUncappedInSameDomain()
    {
        var p = Batter(contact: 70, power: 60, discipline: 40);
        p.SetCap(AbilityKind.Contact, 70);
        p.SetLevel(AbilityKind.LaunchTendency, 95);
        p.SetLevel(AbilityKind.Speed, 85);   // 別の分野（走塁）
        Assert.Equal(AbilityKind.Power, DevelopmentModel.OverflowTarget(p, AbilityKind.Contact));

        p.SetCap(AbilityKind.Power, 60);     // 次の長所も上限なら、その次
        Assert.Equal(AbilityKind.Discipline, DevelopmentModel.OverflowTarget(p, AbilityKind.Contact));

        p.SetCap(AbilityKind.Discipline, 40);
        Assert.Null(DevelopmentModel.OverflowTarget(p, AbilityKind.Contact));
    }

    /// <summary>ミートが上限の打者がミート打撃をすると、主効果の exp はパワー（次の長所）へ回る。回さない設定では捨てる。</summary>
    [Fact]
    public void CappedMain_OverflowsToNextStrength()
    {
        var on = new TrainingCoefficients();
        var off = on with { CapOverflowRate = 0.0 };
        DevelopingPlayer Make()
        {
            var p = Batter(contact: 70, power: 60, discipline: 40);
            p.SetCap(AbilityKind.Contact, 70);
            return p;
        }
        var a = Make();
        var b = Make();
        Train(a, on, new MenuAllocation(TrainingMenu.Batting, Ref));
        Train(b, off, new MenuAllocation(TrainingMenu.Batting, Ref));
        Assert.Equal(70, a.Level(AbilityKind.Contact));
        Assert.Equal(0.0, b.Exp(AbilityKind.Power));
        Assert.True(a.Exp(AbilityKind.Power) > 0.0 || a.Level(AbilityKind.Power) > 60, "パワーへ回っていない");
        // 選球眼（弱点）は副効果の分だけ＝回さない設定と同じ。
        Assert.Equal(b.Exp(AbilityKind.Discipline), a.Exp(AbilityKind.Discipline), 9);
        Assert.Equal(b.Level(AbilityKind.Discipline), a.Level(AbilityKind.Discipline));
    }

    /// <summary>週の途中で上限に届いたら、その残りも回す。回し先が上限に届いたら残りは捨てる（さらには回さない）。</summary>
    [Fact]
    public void OverflowStops_AtTargetCap()
    {
        var p = Batter(contact: 69, power: 59, discipline: 40);
        p.SetCap(AbilityKind.Contact, 70);
        p.SetCap(AbilityKind.Power, 60);
        var c = new TrainingCoefficients();
        for (var i = 0; i < 20; i++) Train(p, c, new MenuAllocation(TrainingMenu.Batting, Ref));
        Assert.Equal(70, p.Level(AbilityKind.Contact));
        Assert.Equal(60, p.Level(AbilityKind.Power));
        Assert.Equal(0.0, p.Exp(AbilityKind.Power));
    }

    /// <summary>実戦成長（走塁判断）は回さない＝練習だけ。</summary>
    [Fact]
    public void ApplyExp_WithoutOverflowFlag_DiscardsAtCap()
    {
        var p = Batter(contact: 70, power: 60);
        p.SetCap(AbilityKind.Contact, 70);
        DevelopmentModel.ApplyExp(p, AbilityKind.Contact, 10_000, new TrainingCoefficients());
        Assert.Equal(0.0, p.Exp(AbilityKind.Power));
        Assert.Equal(60, p.Level(AbilityKind.Power));
    }

    // ── D 上の段の効き ──

    /// <summary>
    /// ミート・走力の効きの5段（物理Lv 20/35/50/65/80）: 50 以下は今まで（<see cref="AbilityEffectCoefficients.Batting"/>／
    /// <see cref="AbilityEffectCoefficients.Running"/>）と同じ、50 より上は傾き ×1.1／×1.45。
    /// </summary>
    [Theory]
    [InlineData(20, 35, 35)]
    [InlineData(35, 43, 43)]
    [InlineData(50, 50, 50)]
    [InlineData(65, 58, 61)]   // ミート 50+0.5×1.1×15=58.25／走力 50+0.5×1.45×15=60.875
    [InlineData(80, 67, 72)]   // ミート 50+0.5×1.1×30=66.5→67／走力 50+0.5×1.45×30=71.75
    public void UpperSlope_FiveSteps(int phys, int contact, int speed)
    {
        var e = new AbilityEffectCoefficients();
        var disp = phys - AbilityScale.Delta;
        Assert.Equal(contact, e.Contact(disp));
        Assert.Equal(speed, e.Speed(disp));
        if (phys <= 50)
        {
            Assert.Equal(e.Batting(disp), e.Contact(disp));
            Assert.Equal(e.Running(disp), e.Speed(disp));
        }
    }

    /// <summary>入口（ToBatter・ToFielder）がミート・走力の上の段を通す。パワーは今までどおり。恒等の係数では上の段も掛からない。</summary>
    [Fact]
    public void ToBatterAndFielder_UseUpperSlope()
    {
        var e = new AbilityEffectCoefficients();
        var p = new Player { Contact = 80 - AbilityScale.Delta, Power = 80 - AbilityScale.Delta, Speed = 80 - AbilityScale.Delta };
        var b = p.ToBatter(e);
        Assert.Equal(e.Contact(p.Contact), b.Contact);
        Assert.Equal(e.Batting(p.Power), b.Power);
        Assert.Equal(e.Speed(p.Speed), b.Speed);
        Assert.Equal(e.Speed(p.Speed), p.ToFielder(e).Speed);
        Assert.True(b.Contact > b.Power);

        var identity = AbilityEffectCoefficients.Identity;
        var id = p.ToBatter(identity);
        Assert.Equal(identity.Batting(p.Contact), id.Contact);
        Assert.Equal(identity.Running(p.Speed), id.Speed);
    }
}
