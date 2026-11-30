using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 中継（カットマン）の肩連動（issue #526／issue #1862案B）。中継に入るかどうかは「直接返球（距離減衰込み）
/// と中継のうち速い方」を比較して決まる＝しきい値の決め打ちをやめた（旧実装は「肩の送球速度 ×
/// CutoffThrowSeconds」固定のしきい値で、強肩ほど遠くから直接返球できる点は同じだが、しきい値をまたいだ
/// 瞬間の損失が強肩ほど大きいという実際の野球と逆の副作用があった）。
/// </summary>
public sealed class CutoffRelayArmTests
{
    private static readonly BaserunningCoefficients C = new();

    // 引数は今の物差しの値（issue #1080）。選手には表示Lv（−Δ）で載せ、試合の入口が +Δ して戻す。
    private static double ThrowSpeed(int arm) => new Player { ArmStrength = arm - AbilityScale.Delta }.ToFielder().ThrowSpeedMps;

    private static HomePlayResolver.ThrowPath PathFrom(double distanceM, int arm)
        => HomePlayResolver.ResolveThrowPath(
            new HomePlaySituation(new Vector3D(0, 0, distanceM), 2.0, ThrowSpeed(arm)),
            new Vector3D(0, 0, 0), C);

    /// <summary>
    /// 本丸: **同じ距離・同じ打球**で、肩の強い外野手は直接返球・弱い外野手は中継になる。
    /// 85m は Arm50 の分岐（約81.6m）より遠く、Arm80 の分岐（約100.1m）より近い＝両者が割れる距離。
    /// </summary>
    [Fact]
    public void SameDistance_StrongArmThrowsDirect_WeakArmUsesRelay()
    {
        Assert.True(PathFrom(85.0, arm: 20).HasRelay, "弱肩(Arm20)は85mで中継に入るはず");
        Assert.True(PathFrom(85.0, arm: 50).HasRelay, "平均(Arm50)は85mで中継に入るはず");
        Assert.False(PathFrom(85.0, arm: 80).HasRelay, "強肩(Arm80)は85mを直接返球できるはず");
        Assert.False(PathFrom(85.0, arm: 99).HasRelay, "強肩(Arm99)は85mを直接返球できるはず");
    }

    /// <summary>
    /// リーグ平均（Arm50）の直接/中継の境界（issue #1862案B の距離減衰係数 0.0035 で約81.6m）。
    /// 81m は直接・82m は中継。
    /// </summary>
    [Fact]
    public void AverageArm_BoundaryIsAroundEightyOneMeters()
    {
        Assert.False(PathFrom(81.0, arm: 50).HasRelay, "Arm50・81mは直接返球のはず");
        Assert.True(PathFrom(82.0, arm: 50).HasRelay, "Arm50・82mは中継に入るはず");
    }

    /// <summary>
    /// 肩が上がるほど直接返球できる距離（直接/中継の分岐距離）が単調に伸びる（連動の向きを固定する）。
    /// 分岐距離は実装の式そのもの（<see cref="HomePlayResolver.NeedsRelay"/>）を二分法で探して測る
    /// ＝しきい値の決め打ちに戻った/係数が変わった場合も自動で追随する。
    /// </summary>
    [Fact]
    public void RelayDistance_IncreasesMonotonicallyWithArm()
    {
        double FindBoundary(int arm)
        {
            var v = ThrowSpeed(arm);
            double lo = 1.0, hi = 400.0;
            for (var i = 0; i < 60; i++)
            {
                var mid = (lo + hi) / 2.0;
                if (HomePlayResolver.NeedsRelay(mid, v, C)) hi = mid; else lo = mid;
            }
            return lo;
        }

        var b20 = FindBoundary(20);
        var b50 = FindBoundary(50);
        var b80 = FindBoundary(80);
        var b99 = FindBoundary(99);

        Assert.True(b20 < b50, "弱肩の分岐距離は平均より短いはず");
        Assert.True(b50 < b80, "平均の分岐距離は強肩より短いはず");
        Assert.True(b80 < b99, "強肩の分岐距離は最強肩より短いはず");
        // 目安（issue #1862案B・距離減衰係数0.006・46m超の分だけ減衰）: 71m / 82m / 93m / 101m
        Assert.InRange(b20, 66.0, 76.0);
        Assert.InRange(b50, 77.0, 87.0);
        Assert.InRange(b80, 88.0, 98.0);
        Assert.InRange(b99, 96.0, 106.0);
    }

    /// <summary>
    /// 強肩が直接返球へ倒れることで、しきい値をまたいだ損失（旧実装は強肩ほど大きかった）が消える。
    /// 85m で Arm80 は直接返球＝Arm50 の中継より確実に速く着く。
    /// </summary>
    [Fact]
    public void StrongArm_ArrivesEarlierThanAverageArm_AtTheSameDistance()
    {
        var strong = PathFrom(85.0, arm: 80);
        var average = PathFrom(85.0, arm: 50);

        Assert.False(strong.HasRelay);
        Assert.True(average.HasRelay);
        Assert.True(strong.ArriveAtSeconds < average.ArriveAtSeconds,
            $"強肩の直接返球が平均の中継より遅い: strong={strong.ArriveAtSeconds:F3} average={average.ArriveAtSeconds:F3}");
    }

    /// <summary>
    /// 中継が消滅していないこと（単純な「速い方を選ぶ」への置き換えを見送った旧実装の理由を、
    /// 距離減衰の導入で解消したことの担保）。十分遠ければ最強肩でも中継に入る。
    /// </summary>
    [Fact]
    public void EvenStrongestArm_StillUsesRelay_WhenFarEnough()
    {
        Assert.False(PathFrom(99.0, arm: 99).HasRelay, "99mはまだ最強肩でも直接返球できるはず");
        Assert.True(PathFrom(105.0, arm: 99).HasRelay, "105mは最強肩でも中継に入るはず");
    }

    /// <summary>判定式は1箇所（<see cref="HomePlayResolver.NeedsRelay"/>）＝純関数として直接も固定する。</summary>
    [Theory]
    [InlineData(81.0, 50, false)]
    [InlineData(82.0, 50, true)]
    [InlineData(91.0, 80, false)]
    [InlineData(93.0, 80, true)]
    public void NeedsRelay_IsThePureFunctionBehindBothJudgementAndReplay(
        double distanceM, int arm, bool expected)
        => Assert.Equal(expected, HomePlayResolver.NeedsRelay(distanceM, ThrowSpeed(arm), C));
}
