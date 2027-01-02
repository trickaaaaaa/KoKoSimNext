using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 試合中の実効打者能力（<see cref="BatterAttributes"/>）は丸めない（issue #1631）。
/// プレッシャー等の倍率chain・打撃姿勢の補正は、物理層へ渡る直前まで
/// double のまま積み重なり、修正前のように段ごとに int へ丸めて小さな効きが消えたり、
/// 掛ける順で結果が変わったりしないことを固定する。
/// </summary>
public sealed class EffectiveBatterAbilityPrecisionTests
{
    /// <summary>
    /// 小さな倍率（制球/ミート50×1.008）が、プレッシャー→打撃姿勢の2段を経ても
    /// 丸めで消えずに物理層の入力（最終 Contact）へ届くこと。修正前（各段で int に丸める実装）だと
    /// 1段目の 50.4 が即 50 に丸まり、以降の補正もすべて 50 基準になってズレる。
    /// 速球打ち・変化球打ち（<see cref="SkillPlayMods"/> の加算補正）はそれぞれ issue #2044・#2048 で
    /// 外した（スイングスピード・変化球対応が効きの入口を通した連続した値で担う）ので、この段は無い。
    /// </summary>
    [Fact]
    public void SmallMultiplier_SurvivesThroughFullCorrectionChain()
    {
        var b0 = BatterAttributes.LeagueAverage; // Contact = 50

        // 1段目: プレッシャー→主将→動揺→伝令→相性→勢いの倍率chainの代表として、小さな倍率を直接掛ける
        // （GameEngine.EffectiveMatchup の最終 PressureModel.ApplyBatter と同じ入口）。
        var b1 = PressureModel.ApplyBatter(b0, 1.008);
        Assert.Equal(50.4, b1.Contact, precision: 9);

        // 2段目: 打撃姿勢（転がせ GroundBall）。Power・弾道側の補正は0にして Contact だけを見る。
        var tactics = new TacticsCoefficients { GroundBallContactBoost = 0.003, GroundBallPowerPenalty = 0.0, GroundBallLaunchPenalty = 0.0 };
        var b2 = BattingApproachModel.Apply(b1, BattingApproach.GroundBall, tactics);
        var expectedAfterApproach = 50.4 * 1.003;
        Assert.Equal(expectedAfterApproach, b2.Contact, precision: 9);

        // 丸めていれば 50 or 51 のどちらかに落ちてしまう小さな効き（0.5点未満）が、分数のまま残っている。
        Assert.NotEqual(50.0, b2.Contact);
        Assert.NotEqual(51.0, b2.Contact);
    }

    /// <summary>
    /// 2つの倍率補正（プレッシャー相当・打撃姿勢）を適用する順序を入れ替えても、最終 Contact は一致する
    /// （丸めない double の掛け合わせは可換）。修正前は段ごとに int へ丸めていたため、
    /// 50×1.02→52 周り→さらに×1.01 と 50×1.01→50 周り→さらに×1.02 で結果がズレ得た。
    /// </summary>
    [Fact]
    public void ApplyingOrder_OfTwoSmallMultipliers_DoesNotChangeFinalContact()
    {
        var b0 = BatterAttributes.LeagueAverage;
        var tactics = new TacticsCoefficients { GroundBallContactBoost = 0.01, GroundBallPowerPenalty = 0.0, GroundBallLaunchPenalty = 0.0 };

        // 順序A: プレッシャー相当 → 打撃姿勢
        var a1 = PressureModel.ApplyBatter(b0, 1.02);
        var a2 = BattingApproachModel.Apply(a1, BattingApproach.GroundBall, tactics);

        // 順序B: 打撃姿勢 → プレッシャー相当
        var b1 = BattingApproachModel.Apply(b0, BattingApproach.GroundBall, tactics);
        var b2 = PressureModel.ApplyBatter(b1, 1.02);

        Assert.Equal(a2.Contact, b2.Contact, precision: 9);
    }
}
