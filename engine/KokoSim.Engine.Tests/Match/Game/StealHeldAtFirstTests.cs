using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 一塁手がベースに付いている（<see cref="RunnerAlignment"/>・issue #2122）ときの走者側の効き:
/// リードが縮む＝二盗の成功率が下がる。牽制そのもの（刺す確率）は変えない
/// （<see cref="BaserunningCoefficients.PickoffBaseProb"/> は issue #661 のとおり既定0のまま＝盗塁企図の球にしか
/// 出ない牽制を再導入すると「牽制が見えた瞬間に盗塁企図だと分かる」を再発させるため、この issue では見送る）。
/// </summary>
public sealed class StealHeldAtFirstTests
{
    private static readonly BaserunningCoefficients C = new();

    private static Player Runner(int legs) => new() { Speed = legs, Steal = legs };
    private static Player Catcher(int arm) => new() { Position = FieldPosition.Catcher, ArmStrength = arm, Fielding = 50 };

    [Fact]
    public void FirstBaseHeld_LowersSecondStealSuccessProbability()
    {
        foreach (var legs in new[] { 50, 70, 90 })
            foreach (var arm in new[] { 30, 50, 70 })
            {
                var open = StealResolver.SuccessProbability(Runner(legs), Catcher(arm), C, firstBaseHeld: false);
                var held = StealResolver.SuccessProbability(Runner(legs), Catcher(arm), C, firstBaseHeld: true);
                Assert.True(held < open, $"走力{legs} 肩{arm}: ベース付きで成功率が下がっていない（held={held:P1}, open={open:P1}）");
            }
    }

    [Fact]
    public void FirstBaseHeld_DoesNotAffectThirdOrHomeSteal()
    {
        // 一塁手のベース付きは二盗（一塁→二塁）にだけ効く。三盗・重盗の本塁突きには無関係＝引数を渡しても無風。
        var runner = Runner(60);
        var openThird = StealResolver.RunnerTimeSeconds(runner, C, target: StealTarget.Third, firstBaseHeld: false);
        var heldThird = StealResolver.RunnerTimeSeconds(runner, C, target: StealTarget.Third, firstBaseHeld: true);
        Assert.Equal(openThird, heldThird, 9);

        var openHome = StealResolver.RunnerTimeSeconds(runner, C, target: StealTarget.Home, firstBaseHeld: false);
        var heldHome = StealResolver.RunnerTimeSeconds(runner, C, target: StealTarget.Home, firstBaseHeld: true);
        Assert.Equal(openHome, heldHome, 9);
    }
}
