using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 選手交代の采配（設計書09 §6, C-2）。StandardTacticsBrain の判断（決定論）と、
/// 実試合への配線（控え非空＋Brainありのときだけ交代が起きる＝既定オフで従来一致）を検証。
/// 代打判断の調子込み評価とオーダー編成（設計書11 §4, issue #48）もここで扱う。
/// </summary>
public sealed class SubstitutionTacticsTests
{
    private static readonly IRandomSource Rng = new Xoshiro256Random(1);

    // 引数は今の物差しの値（issue #1080）。選手には表示Lv（−Δ）で載せる＝閾値（TacticsCoefficients）は今の物差しのまま。
    private static Player P(string name, int contact = 50, int speed = 50, int fielding = 50)
        => new()
        {
            Name = name, Contact = contact - AbilityScale.Delta, Speed = speed - AbilityScale.Delta,
            Fielding = fielding - AbilityScale.Delta,
        };

    // ===== StandardTacticsBrain の判断（既定係数, 決定論） =====

    [Fact]
    public void PinchHit_LateCloseGame_ReplacesWeakBatterWithBetterBench()
    {
        var brain = new StandardTacticsBrain();
        var weak = P("非力", contact: 32);
        var bench = new List<Player> { P("代打の切り札", contact: 88), P("凡庸", contact: 40) };
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, weak, false,
            new List<Player> { weak }, bench);

        Assert.Equal("代打の切り札", brain.CallPinchHit(sit, Rng)!.Name);
    }

    [Fact]
    public void PinchHit_NotTriggered_EarlyInning_OrForPitcher_OrBlowout()
    {
        var brain = new StandardTacticsBrain();
        var weak = P("非力", contact: 32);
        var bench = new List<Player> { P("切り札", contact: 90) };
        var lineup = new List<Player> { weak };

        Assert.Null(brain.CallPinchHit(new SubstitutionSituation(3, 9, 0, 0, null, null, null, weak, false, lineup, bench), Rng)); // 序盤
        Assert.Null(brain.CallPinchHit(new SubstitutionSituation(8, 9, 0, 0, null, null, null, weak, true, lineup, bench), Rng));  // 投手枠
        Assert.Null(brain.CallPinchHit(new SubstitutionSituation(8, 9, 0, -8, null, null, null, weak, false, lineup, bench), Rng)); // 大差
    }

    [Fact]
    public void PinchHit_NotTriggered_WhenBenchNotClearlyBetter()
    {
        var brain = new StandardTacticsBrain();
        var starter = P("そこそこ", contact: 44);
        var bench = new List<Player> { P("僅かに上", contact: 50) }; // +6 < 既定 improvement 12
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, starter, false,
            new List<Player> { starter }, bench);
        Assert.Null(brain.CallPinchHit(sit, Rng));
    }

    // ===== 代打判断の調子込み評価（設計書11 §4「代打」, issue #48） =====

    [Fact]
    public void PinchHit_TerribleConditionBatter_BecomesEligibleBelowCeiling()
    {
        // 生ミート50はケイリング(46)超で本来は代打対象にすらならないが、絶不調(-2段階×2.5=-5)で
        // 実効45まで下がりケイリングを割り込む＝絶不調の好打者が代打の対象になる。
        var brain = new StandardTacticsBrain();
        var slumping = P("絶不調の主砲", contact: 50) with { Condition = Condition.Terrible };
        var bench = new List<Player> { P("代打", contact: 90) };
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, slumping, false,
            new List<Player> { slumping }, bench);

        Assert.Equal("代打", brain.CallPinchHit(sit, Rng)!.Name);
    }

    [Fact]
    public void PinchHit_NormalConditionBatter_AboveCeiling_NotReplaced()
    {
        // 対照: 同じ生ミートでも通常の調子ならケイリング超のままで代打は出ない（回帰確認）。
        var brain = new StandardTacticsBrain();
        var normal = P("好調", contact: 50);
        var bench = new List<Player> { P("代打", contact: 90) };
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, normal, false,
            new List<Player> { normal }, bench);

        Assert.Null(brain.CallPinchHit(sit, Rng));
    }

    [Fact]
    public void PinchHit_ExcellentConditionBench_TipsMarginalCandidateIntoSelection()
    {
        // 控え(生40)は通常の調子なら +8 < 既定improvement(12) で選ばれないが、絶好調(+2段階×2.5=+5)で
        // 実効45となり 32+12=44 を上回る＝絶好調の控えが代打に選ばれる。
        var brain = new StandardTacticsBrain();
        var weak = P("非力", contact: 32);
        var marginal = P("控え", contact: 40) with { Condition = Condition.Excellent };
        var bench = new List<Player> { marginal };
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, weak, false,
            new List<Player> { weak }, bench);

        Assert.Equal("控え", brain.CallPinchHit(sit, Rng)!.Name);
    }

    [Fact]
    public void PinchHit_NormalConditionBench_SameRawContact_NotSelected()
    {
        // 対照: 同じ生ミートでも通常の調子なら improvement を満たさず選ばれない（回帰確認）。
        var brain = new StandardTacticsBrain();
        var weak = P("非力", contact: 32);
        var marginal = P("控え", contact: 40);
        var bench = new List<Player> { marginal };
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, weak, false,
            new List<Player> { weak }, bench);

        Assert.Null(brain.CallPinchHit(sit, Rng));
    }

    // ===== 代打の判断入力の拡張: 打力の総合・左右の相性・場面（設計書11 §4, issue #1046） =====

    [Fact]
    public void PinchHit_PlatoonBonus_PrefersOppositeHandedBenchVsPitcher()
    {
        // 右投手に対し、生ミートが同じでも逆打ち（左）の控えを優先する＝左右の相性（設計書11 §4）。
        var c = new TacticsCoefficients { PinchHitContactCeiling = 60, PinchHitImprovement = 1, PinchHitPlatoonBonus = 6 };
        var brain = new StandardTacticsBrain(c);
        var weak = P("弱", contact: 40) with { Bats = Handedness.Right };
        var sameSide = P("右の控え", contact: 55) with { Bats = Handedness.Right };
        var oppSide = P("左の控え", contact: 55) with { Bats = Handedness.Left };
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, weak, false,
            new List<Player> { weak }, new List<Player> { sameSide, oppSide }) { PitcherThrows = Handedness.Right };

        Assert.Equal("左の控え", brain.CallPinchHit(sit, Rng)!.Name);
    }

    [Fact]
    public void PinchHit_PlatoonBonus_Zero_IgnoresHandedness()
    {
        // 相性ボーナス0（既定）なら利き腕を見ず、控え順の先頭（同ミート）を選ぶ＝従来と一致。
        var c = new TacticsCoefficients { PinchHitContactCeiling = 60, PinchHitImprovement = 1 };
        var brain = new StandardTacticsBrain(c);
        var weak = P("弱", contact: 40) with { Bats = Handedness.Right };
        var sameSide = P("右の控え", contact: 55) with { Bats = Handedness.Right };
        var oppSide = P("左の控え", contact: 55) with { Bats = Handedness.Left };
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, weak, false,
            new List<Player> { weak }, new List<Player> { sameSide, oppSide }) { PitcherThrows = Handedness.Right };

        Assert.Equal("右の控え", brain.CallPinchHit(sit, Rng)!.Name);
    }

    [Fact]
    public void PinchHit_PowerWeight_PrefersSluggerOverHigherContactSoftBat()
    {
        // パワー重みを入れると、ミートは少し低くても長打力のある控えを選ぶ＝打力の総合（設計書11 §4）。
        var c = new TacticsCoefficients { PinchHitContactCeiling = 60, PinchHitImprovement = 1, PinchHitPowerWeight = 1.0 };
        var brain = new StandardTacticsBrain(c);
        var weak = P("弱", contact: 40) with { Power = 40 };
        var contactBat = P("当て屋", contact: 58) with { Power = 30 };   // 値=58+(30-50)=38
        var slugger = P("長距離", contact: 52) with { Power = 90 };       // 値=52+(90-50)=92
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, weak, false,
            new List<Player> { weak }, new List<Player> { contactBat, slugger });

        Assert.Equal("長距離", brain.CallPinchHit(sit, Rng)!.Name);
    }

    [Fact]
    public void PinchHit_RispCeilingBonus_MakesMidBatterEligibleOnlyInScoringPosition()
    {
        // 得点圏（場面）ではミート上限を緩め、普段は代打対象外の中堅打者も好機では替える（設計書11 §4）。
        var c = new TacticsCoefficients { PinchHitContactCeiling = 46, PinchHitRispCeilingBonus = 10, PinchHitImprovement = 1 };
        var brain = new StandardTacticsBrain(c);
        var mid = P("中堅打者", contact: 52);   // 基準上限46超だが、得点圏では 46+10=56 以下で候補になる
        var bench = new List<Player> { P("代打", contact: 70) };

        var noRisp = new SubstitutionSituation(8, 9, 0, 0, null, null, null, mid, false, new List<Player> { mid }, bench);
        Assert.Null(brain.CallPinchHit(noRisp, Rng));   // 走者なし＝上限46のまま＝対象外

        var runner = P("二塁走者");
        var risp = new SubstitutionSituation(8, 9, 0, 0, null, runner, null, mid, false, new List<Player> { mid }, bench);
        Assert.Equal("代打", brain.CallPinchHit(risp, Rng)!.Name);   // 得点圏＝上限56＝代打が出る
    }

    // ===== オーダー編成: StandardTacticsBrain（設計書11 §4, issue #48） =====

    [Fact]
    public void ComposeBattingOrder_MovesTerribleConditionBatterDown_KeepsPositionAndRelativeOrder()
    {
        var brain = new StandardTacticsBrain();
        var order = new List<Player>
        {
            P("1番", contact: 50) with { Position = FieldPosition.Catcher },
            P("2番", contact: 50) with { Position = FieldPosition.FirstBase },
            P("3番", contact: 50) with { Position = FieldPosition.SecondBase },
            P("4番絶不調", contact: 80) with { Position = FieldPosition.ThirdBase, Condition = Condition.Terrible },
            P("5番", contact: 50) with { Position = FieldPosition.Shortstop },
        };

        var result = brain.ComposeBattingOrder(order);

        Assert.Equal("4番絶不調", result[^1].Name);                 // 最下位へ下がる
        Assert.Equal(FieldPosition.ThirdBase, result[^1].Position); // 守備位置は変わらない
        // 安定ソート: 絶不調以外は元の相対順のまま。
        Assert.Equal(new[] { "1番", "2番", "3番", "5番" }, result.Take(4).Select(p => p.Name));
    }

    [Fact]
    public void ComposeBattingOrder_AllNormalCondition_OrderUnchanged()
    {
        var brain = new StandardTacticsBrain();
        var order = new List<Player> { P("1番"), P("2番"), P("3番") };

        var result = brain.ComposeBattingOrder(order);

        Assert.Equal(order.Select(p => p.Name), result.Select(p => p.Name));
    }

    [Fact]
    public void ComposeBattingOrder_WeakPitcherInExcellentForm_StaysPinned_FieldersStillReorder()
    {
        // 投手の枠は打力で決める（issue #360）: 非力な投手（野手平均未満）は絶好調でも席を動かず、
        // 野手だけが調子で並べ替わる。変更前は投手が調子だけで1番へ跳んでいた。
        var brain = new StandardTacticsBrain();
        var order = new List<Player>
        {
            P("1番", contact: 50) with { Position = FieldPosition.Catcher },
            P("2番絶不調", contact: 50) with { Position = FieldPosition.FirstBase, Condition = Condition.Terrible },
            P("3番", contact: 50) with { Position = FieldPosition.SecondBase },
            P("4番", contact: 50) with { Position = FieldPosition.ThirdBase },
            P("投手", contact: 10) with { Position = FieldPosition.Pitcher, Condition = Condition.Excellent },
        };

        var result = brain.ComposeBattingOrder(order);

        Assert.Equal("投手", result[^1].Name);                       // 絶好調でも9番（末尾の席）のまま
        Assert.Equal("2番絶不調", result[^2].Name);                  // 野手は従来どおり調子で下がる
        Assert.Equal(new[] { "1番", "3番", "4番" }, result.Take(3).Select(p => p.Name));
    }

    [Fact]
    public void ComposeBattingOrder_BattingTypeAce_MovesWithFormLikeFielders()
    {
        // 打撃型エース（野手平均以上, LineupOrderer.BatsWithFielders）は野手と同じ土俵＝
        // 絶好調なら従来どおり調子ソートで前へ出る。
        var brain = new StandardTacticsBrain();
        var order = new List<Player>
        {
            P("1番", contact: 50) with { Position = FieldPosition.Catcher },
            P("2番", contact: 50) with { Position = FieldPosition.FirstBase },
            P("エース", contact: 80) with { Position = FieldPosition.Pitcher, Condition = Condition.Excellent },
        };

        var result = brain.ComposeBattingOrder(order);

        Assert.Equal("エース", result[0].Name);
    }

    // ===== オーダー編成: AiTacticsBrain（③豪腕依存は据え置き・①戦術眼で気づく確率が変わる） =====

    private static List<Player> MixedConditionOrder()
    {
        var positions = new[]
        {
            FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
            FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField,
            FieldPosition.CenterField, FieldPosition.RightField, FieldPosition.Pitcher,
        };
        var list = new List<Player>();
        for (var i = 0; i < positions.Length; i++)
        {
            var cond = i switch { 3 => Condition.Terrible, 6 => Condition.Excellent, _ => Condition.Normal };
            list.Add(P($"打順{i + 1}") with { Position = positions[i], Condition = cond });
        }
        return list;
    }

    [Fact]
    public void ComposeBattingOrder_AiTacticsBrain_AceDependent_NeverReorders()
    {
        var order = MixedConditionOrder();
        var brain = new AiTacticsBrain(new AiProfile(TacticalSense: 95, TierRank: 7, SchoolStyle.AceDependent));
        for (ulong i = 0; i < 100; i++)
        {
            var result = brain.ComposeBattingOrder(order, new Xoshiro256Random(i));
            Assert.Equal(order.Select(p => p.Name), result.Select(p => p.Name));
        }
    }

    [Fact]
    public void ComposeBattingOrder_AiTacticsBrain_HighSense_ReordersMoreOftenThanLowSense()
    {
        var order = MixedConditionOrder();
        int Reorders(int sense)
        {
            var brain = new AiTacticsBrain(new AiProfile(sense, TierRank: 7, SchoolStyle.Standard));
            var n = 0;
            for (ulong i = 0; i < 300; i++)
            {
                var result = brain.ComposeBattingOrder(order, new Xoshiro256Random(i));
                if (!result.Select(p => p.Name).SequenceEqual(order.Select(p => p.Name))) n++;
            }
            return n;
        }
        Assert.True(Reorders(95) > Reorders(10), "戦術眼が高いほど調子を反映した並べ替えを行うはず");
    }

    [Fact]
    public void PinchRun_LateCloseGame_ReplacesSlowRunnerInScoringPosition()
    {
        var brain = new StandardTacticsBrain();
        var slow = P("鈍足", speed: 30);
        var bench = new List<Player> { P("俊足代走", speed: 92) };
        var sit = new SubstitutionSituation(8, 9, 1, 0, null, slow, null, P("打者"), false,
            new List<Player> { slow }, bench);

        var pr = brain.CallPinchRun(sit, Rng);
        Assert.NotNull(pr);
        Assert.Equal("鈍足", pr!.Value.Runner.Name);
        Assert.Equal("俊足代走", pr.Value.Sub.Name);
    }

    // ===== 代打・代走の人選（issue #1294） =====

    [Fact]
    public void PinchRun_PitcherOnBase_NoPinchRunner()
    {
        // 投手への代走は投手の守備位置を引き継ぎ、次の回からそのまま登板してしまう。
        var brain = new StandardTacticsBrain();
        var pitcher = P("投手", speed: 30) with { Position = FieldPosition.Pitcher };
        var bench = new List<Player> { P("俊足代走", speed: 92) };
        var sit = new SubstitutionSituation(8, 9, 1, 0, null, pitcher, null, P("打者"), false,
            new List<Player> { pitcher }, bench);

        Assert.Null(brain.CallPinchRun(sit, Rng));
    }

    [Fact]
    public void PinchRun_PitcherOnBase_StillPicksOtherSlowRunner()
    {
        var brain = new StandardTacticsBrain();
        var pitcher = P("投手", speed: 30) with { Position = FieldPosition.Pitcher };
        var slow = P("鈍足", speed: 35);
        var bench = new List<Player> { P("俊足代走", speed: 92) };
        var sit = new SubstitutionSituation(8, 9, 1, 0, pitcher, slow, null, P("打者"), false,
            new List<Player> { pitcher, slow }, bench);

        Assert.Equal("鈍足", brain.CallPinchRun(sit, Rng)!.Value.Runner.Name);
    }

    [Fact]
    public void PinchRun_PicksRunnerWithLargestGain_NotFirstSlowRunner()
    {
        // 三塁の走力40は控え最速(70)との差30、一塁の走力20は差50＝一塁の走者へ出す（先頭の鈍足で打ち切らない）。
        var brain = new StandardTacticsBrain();
        var third = P("三塁", speed: 40);
        var first = P("一塁", speed: 20);
        var bench = new List<Player> { P("代走", speed: 70) };
        var sit = new SubstitutionSituation(8, 9, 1, 0, first, null, third, P("打者"), false,
            new List<Player> { first, third }, bench);

        Assert.Equal("一塁", brain.CallPinchRun(sit, Rng)!.Value.Runner.Name);
    }

    [Fact]
    public void PinchRun_TieOnGain_PrefersRunnerCloserToHome()
    {
        var brain = new StandardTacticsBrain();
        var third = P("三塁", speed: 30);
        var first = P("一塁", speed: 30);
        var bench = new List<Player> { P("代走", speed: 80) };
        var sit = new SubstitutionSituation(8, 9, 1, 0, first, null, third, P("打者"), false,
            new List<Player> { first, third }, bench);

        Assert.Equal("三塁", brain.CallPinchRun(sit, Rng)!.Value.Runner.Name);
    }

    [Fact]
    public void PinchRun_SkipsBullpenPitcher_AndLeftThrowerForRightThrowOnlySlot()
    {
        var brain = new StandardTacticsBrain();
        var shortstop = P("遊撃", speed: 30) with { Position = FieldPosition.Shortstop };
        var bench = new List<Player>
        {
            P("足の速い救援", speed: 95) with { Position = FieldPosition.Pitcher },
            P("左の外野手", speed: 90) with { Position = FieldPosition.LeftField, Throws = Handedness.Left },
            P("右の外野手", speed: 80) with { Position = FieldPosition.RightField },
        };
        var sit = new SubstitutionSituation(8, 9, 1, 0, null, shortstop, null, P("打者"), false,
            new List<Player> { shortstop }, bench);

        Assert.Equal("右の外野手", brain.CallPinchRun(sit, Rng)!.Value.Sub.Name);
    }

    [Fact]
    public void PinchRunAndHit_ForDh_IgnoreDefensivePositionOfTheDh()
    {
        // issue #2999: DH は守らないので、元の守備位置が遊撃でも左投げの控えを出せる。投手枠から入った DH にも代走を出せる。
        var brain = new StandardTacticsBrain();
        var left = P("左の外野手", speed: 90, contact: 90) with { Position = FieldPosition.LeftField, Throws = Handedness.Left };
        var bench = new List<Player> { left };

        var dhShort = P("遊撃出身DH", speed: 30, contact: 32) with { Position = FieldPosition.Shortstop };
        var lineup = new List<Player> { dhShort };
        var runSit = new SubstitutionSituation(8, 9, 1, 0, null, dhShort, null, P("打者"), false, lineup, bench) { DhPlayer = dhShort };
        Assert.Equal("左の外野手", brain.CallPinchRun(runSit, Rng)!.Value.Sub.Name);
        var hitSit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, dhShort, false, lineup, bench) { DhPlayer = dhShort };
        Assert.Equal("左の外野手", brain.CallPinchHit(hitSit, Rng)!.Name);

        // DH でない遊撃手には今までどおり左投げを出さない。
        var runSitNoDh = new SubstitutionSituation(8, 9, 1, 0, null, dhShort, null, P("打者"), false, lineup, bench);
        Assert.Null(brain.CallPinchRun(runSitNoDh, Rng));

        // 投手枠から入った DH には代走が出る。DH でない投手には出さない。
        var dhPitcher = P("投手DH", speed: 30) with { Position = FieldPosition.Pitcher };
        var pitSit = new SubstitutionSituation(8, 9, 1, 0, null, dhPitcher, null, P("打者"), false,
            new List<Player> { dhPitcher }, bench) { DhPlayer = dhPitcher };
        Assert.Equal("左の外野手", brain.CallPinchRun(pitSit, Rng)!.Value.Sub.Name);
        Assert.Null(brain.CallPinchRun(pitSit with { DhPlayer = null }, Rng));
    }

    [Fact]
    public void PinchHit_SkipsBullpenPitcher()
    {
        var brain = new StandardTacticsBrain();
        var weak = P("非力", contact: 32);
        var bench = new List<Player>
        {
            P("打てる救援", contact: 95) with { Position = FieldPosition.Pitcher },
            P("野手の控え", contact: 70),
        };
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, weak, false,
            new List<Player> { weak }, bench);

        Assert.Equal("野手の控え", brain.CallPinchHit(sit, Rng)!.Name);
    }

    [Fact]
    public void PinchHit_LeftThrowerNotSentToRightThrowOnlySlot()
    {
        var brain = new StandardTacticsBrain();
        var shortstop = P("遊撃", contact: 32) with { Position = FieldPosition.Shortstop };
        var bench = new List<Player>
        {
            P("左の外野手", contact: 90) with { Position = FieldPosition.LeftField, Throws = Handedness.Left },
            P("右の控え", contact: 70),
        };
        var sit = new SubstitutionSituation(8, 9, 0, 0, null, null, null, shortstop, false,
            new List<Player> { shortstop }, bench);
        Assert.Equal("右の控え", brain.CallPinchHit(sit, Rng)!.Name);

        // 外野手の枠なら左投げでも構わない。
        var outfielder = P("左翼", contact: 32) with { Position = FieldPosition.LeftField };
        var sit2 = sit with { UpcomingBatter = outfielder, Lineup = new List<Player> { outfielder } };
        Assert.Equal("左の外野手", brain.CallPinchHit(sit2, Rng)!.Name);
    }

    [Fact]
    public void DefensiveSub_LateWithLead_ReplacesWeakFielder()
    {
        var brain = new StandardTacticsBrain();
        var weakGlove = P("守備難", fielding: 30) with { Position = FieldPosition.LeftField };
        var pitcher = P("投手", fielding: 20) with { Position = FieldPosition.Pitcher };
        var lineup = new List<Player> { weakGlove, pitcher, P("普通", fielding: 60) };
        var bench = new List<Player> { P("守備固め", fielding: 85) };

        // 守備側リード（ScoreDiff は守備側視点で +2）。
        var sit = new SubstitutionSituation(8, 9, 0, 2, null, null, null, P("相手打者"), false, lineup, bench);
        var d = brain.CallDefensiveSub(sit, Rng);
        Assert.NotNull(d);
        Assert.Equal("守備難", d!.Value.Out.Name);   // 投手(20)は除外され、次に低い守備難(30)が対象
        Assert.Equal("守備固め", d.Value.Sub.Name);
    }

    [Fact]
    public void DefensiveSub_SkipsDhSlot_WhenFlaggedNotSwappable()
    {
        var brain = new StandardTacticsBrain();
        var dh = P("下手なDH", fielding: 10) with { Position = FieldPosition.FirstBase };
        var lf = P("左翼", fielding: 40) with { Position = FieldPosition.LeftField };
        var bench = new List<Player> { P("守備固め", fielding: 85) };
        var sit = new SubstitutionSituation(8, 9, 0, 2, null, null, null, P("相手打者"), false,
            new List<Player> { dh, lf }, bench)
        { DefenseSlotSwappable = new[] { false, true } };

        var d = brain.CallDefensiveSub(sit, Rng);
        Assert.NotNull(d);
        Assert.Equal("左翼", d!.Value.Out.Name);

        var onlyDh = sit with { Lineup = new List<Player> { dh }, DefenseSlotSwappable = new[] { false } };
        Assert.Null(brain.CallDefensiveSub(onlyDh, Rng));
    }

    [Fact]
    public void DefensiveSub_NotTriggered_WhenTrailing()
    {
        var brain = new StandardTacticsBrain();
        var weakGlove = P("守備難", fielding: 30) with { Position = FieldPosition.LeftField };
        var sit = new SubstitutionSituation(8, 9, 0, -1, null, null, null, P("相手打者"), false,
            new List<Player> { weakGlove }, new List<Player> { P("守備固め", fielding: 90) });
        Assert.Null(brain.CallDefensiveSub(sit, Rng));
    }

    // ===== 実試合への配線 =====

    private static Team WeakTeamWithBench(string name, bool withBench, ITacticsBrain? brain)
    {
        var positions = new[]
        {
            FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
            FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField,
            FieldPosition.CenterField, FieldPosition.RightField,
        };
        var order = positions.Select(p => P($"{name}{p}弱", contact: 30, speed: 30, fielding: 30) with { Position = p })
            .ToList();
        order.Add(P($"{name}P", contact: 20) with { Position = FieldPosition.Pitcher, Pitching = PitcherAttributes.LeagueAverage });
        var bench = withBench
            ? new List<Player>
            {
                P($"{name}代打", contact: 95) with { Position = FieldPosition.FirstBase },
                P($"{name}代走", speed: 95) with { Position = FieldPosition.SecondBase },
                P($"{name}守備", fielding: 95) with { Position = FieldPosition.Shortstop },
            }
            : new List<Player>();
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = bench, Tactics = brain,
        };
    }

    /// <summary>控え非空＋Brainありなら実試合で交代が発生する（積極係数のBrainで確実に）。</summary>
    [Fact]
    public void Wiring_BenchAndBrain_ProducesSubstitutionsInRealGame()
    {
        // 常に代打を検討する係数（序盤から・僅差不問・僅差でなくても）。
        var eager = new TacticsCoefficients
        {
            PinchHitFromInning = 1, PinchHitContactCeiling = 80, PinchHitImprovement = 5,
            PinchHitMinDiff = -30, PinchHitMaxDiff = 30,
        };
        var brain = new StandardTacticsBrain(eager);
        var away = WeakTeamWithBench("遠征", withBench: true, brain);
        var home = WeakTeamWithBench("地元", withBench: true, brain);

        var total = 0;
        for (ulong s = 0; s < 5; s++)
        {
            var r = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(s));
            total += r.AwaySubstitutions + r.HomeSubstitutions;
        }
        Assert.True(total > 0, "控え＋Brainありでも実試合で交代が一度も起きていない");
    }

    /// <summary>控えが空なら、Brainがあっても交代は起きない（既定オフ＝従来挙動と一致する条件）。</summary>
    [Fact]
    public void Wiring_EmptyBench_NeverSubstitutes()
    {
        var brain = new StandardTacticsBrain();
        var away = WeakTeamWithBench("遠征", withBench: false, brain);
        var home = WeakTeamWithBench("地元", withBench: false, brain);

        var r = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(7));
        Assert.Equal(0, r.AwaySubstitutions);
        Assert.Equal(0, r.HomeSubstitutions);
    }

    [Fact]
    public void Wiring_IsDeterministic()
    {
        var brain = new StandardTacticsBrain(new TacticsCoefficients
        {
            PinchHitFromInning = 1, PinchHitContactCeiling = 80, PinchHitImprovement = 5,
            PinchHitMinDiff = -30, PinchHitMaxDiff = 30,
        });
        var away = WeakTeamWithBench("遠征", withBench: true, brain);
        var home = WeakTeamWithBench("地元", withBench: true, brain);

        var r1 = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(42));
        var r2 = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(42));
        Assert.Equal(r1.AwayRuns, r2.AwayRuns);
        Assert.Equal(r1.HomeRuns, r2.HomeRuns);
        Assert.Equal(r1.HomeSubstitutions, r2.HomeSubstitutions);
        Assert.Equal(r1.AwaySubstitutions, r2.AwaySubstitutions);
    }
}
