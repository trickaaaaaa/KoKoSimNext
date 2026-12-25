using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 本塁クロスプレー（バックホーム憤死, 設計書12 §3, F2 Slice A）の純関数解決。
/// 盗塁と同型の「時間の勝負」＝走者(走力＋走塁判断) vs 外野処理＋中継＋タッチ。
/// 校正値は 🟡（絶対頻度は Slice C の Heavy で着地）のため、ここでは単調性・方向・決定論を検証する。
/// </summary>
public sealed class HomePlayResolverTests
{
    // 単体は接戦帯で単調性を見るため、生産校正値(HomeSuccessBias)に依存しない固定バイアスに固定する。
    // issue #1139: HomeTagSeconds が 0.12→0.28（+0.16）になり margin が一様にシフトしたため、
    // この単体固有のバイアスも同じ作法（増分を差し引く）で 0.6→0.44 にして探索域の意味を保つ。
    // issue #1870 案C: HomeTagSeconds 0.28→0.45（+0.17）も同じ作法で 0.44→0.27。
    // issue #1870 案A: 外野の本塁レースは持ち替えを延ばした分を外野専用の校正項で引く＝同じ作法で 0.44 から差し引く。
    private static readonly BaserunningCoefficients C = WithHomeBias(0.27);

    private static BaserunningCoefficients WithHomeBias(double bias)
    {
        var d = new BaserunningCoefficients();
        return d with { HomeSuccessBias = bias, OutfieldHomeSuccessBias = bias - (d.HomeThrowHoldSeconds - d.OutfieldTransferSeconds) };
    }
    private static readonly FieldGeometry Field = new();

    /// <summary>外野の処理点（方位0=センター方向, 距離d）。</summary>
    private static HomePlaySituation Situation(double distanceM, double fieldedAt, int arm = 50, int throwAccuracy = 50)
        => new(new Vector3D(0, 0, distanceM), fieldedAt, new Player { ArmStrength = arm - AbilityScale.Delta }.ToFielder().ThrowSpeedMps,
            ThrowerThrowAccuracy: throwAccuracy);

    private static double ScoreRate(Player runner, int fromBase, HomePlaySituation s, int trials = 4000, ulong seed = 5)
    {
        var rng = new Xoshiro256Random(seed);
        var safe = 0;
        for (var i = 0; i < trials; i++)
            if (HomePlayResolver.Resolve(runner, fromBase, s, Field, C, rng) == HomePlayResult.Safe) safe++;
        return (double)safe / trials;
    }

    // 引数は今の物差しの値（issue #1080）。選手には表示Lv（−Δ）で載せ、試合の入口が +Δ して戻す。
    private static Player Runner(int speed = 50, int baserunning = 50)
        => new() { Speed = speed - AbilityScale.Delta, Baserunning = baserunning - AbilityScale.Delta };

    // --- 既知の方向: 三塁走者は単打でほぼ生還、一塁走者は単打で本塁を狙えば刺されやすい ---

    [Fact]
    public void RunnerFromThird_OnOutfieldSingle_ScoresAlmostAlways()
    {
        // センター前〜中間の単打（処理点70m・処理3.0s）。三塁走者は余裕で生還。
        var rate = ScoreRate(Runner(), fromBase: 3, Situation(70, 3.0));
        Assert.True(rate > 0.90, $"三塁走者の生還率が低すぎる: {rate}");
    }

    [Fact]
    public void RunnerFromFirst_TryingHome_IsGunnedDownOften()
    {
        // 同じ打球で一塁から本塁を狙う（3塁ぶん走る）＝到達が遅く憤死が増える。
        var rate = ScoreRate(Runner(), fromBase: 1, Situation(70, 3.0));
        Assert.True(rate < 0.50, $"一塁走者の本塁突入が安全すぎる: {rate}");
    }

    // --- 単調性: 走力・深い打球ほど生還、強肩・浅い打球ほど憤死 ---

    [Fact]
    public void FasterRunner_ScoresMore()
    {
        var s = Situation(72, 3.2); // 二塁走者が回れば接戦になる通常の単打
        var slow = ScoreRate(Runner(speed: 25), 2, s);
        var fast = ScoreRate(Runner(speed: 85), 2, s);
        Assert.True(fast > slow + 0.05, $"走力で生還率が上がっていない: slow={slow} fast={fast}");
    }

    [Fact]
    public void DeeperBall_ScoresMore_ThanShallow()
    {
        var runner = Runner();
        var shallow = ScoreRate(runner, 2, Situation(50, 2.2)); // 浅い・早い処理
        var deep = ScoreRate(runner, 2, Situation(95, 3.6));    // 深い・遅い処理＝長い送球
        Assert.True(deep > shallow + 0.05, $"深い打球で生還率が上がっていない: shallow={shallow} deep={deep}");
    }

    [Fact]
    public void StrongerOutfieldArm_GunsDownMore()
    {
        var runner = Runner();
        var weak = ScoreRate(runner, 2, Situation(70, 3.1, arm: 20));
        var cannon = ScoreRate(runner, 2, Situation(70, 3.1, arm: 90));
        Assert.True(weak > cannon + 0.03, $"強肩で憤死が増えていない: weak={weak} cannon={cannon}");
    }

    [Fact]
    public void BetterBaserunningRead_ScoresMore()
    {
        var s = Situation(70, 3.1); // 接戦帯（走塁判断の差が生還率に出る）
        var dull = ScoreRate(Runner(baserunning: 20), 2, s);
        var sharp = ScoreRate(Runner(baserunning: 90), 2, s);
        Assert.True(sharp > dull, $"走塁判断で生還率が上がっていない: dull={dull} sharp={sharp}");
    }

    // --- 契約: 確率はクランプされ、決定論である ---

    [Fact]
    public void Probability_IsClampedWithinBounds()
    {
        // 到達不能な深い打球（生還ほぼ確実）でも上限、浅い正面（憤死ほぼ確実）でも下限を割らない。
        var pEasy = HomePlayResolver.SuccessProbability(Runner(85), 3, Situation(115, 4.5), Field, C);
        var pHard = HomePlayResolver.SuccessProbability(Runner(20), 1, Situation(35, 1.8, arm: 95), Field, C);
        Assert.InRange(pEasy, 0.01, 0.99);
        Assert.InRange(pHard, 0.01, 0.99);
        Assert.True(pEasy > pHard);
    }

    [Fact]
    public void Resolve_IsDeterministic_ForSameSeed()
    {
        var runner = Runner(60, 55);
        var s = Situation(65, 2.9);
        var a = ScoreRate(runner, 2, s, trials: 500, seed: 42);
        var b = ScoreRate(runner, 2, s, trials: 500, seed: 42);
        Assert.Equal(a, b);
    }

    // --- 判定オーバーレイ（Issue #59）: Margin はSuccessProbabilityの内部計算と一致し、logistic(0)=0.5 ---

    [Fact]
    public void Margin_MatchesSuccessProbability_ViaLogistic()
    {
        var runner = Runner(60, 55);
        var s = Situation(70, 3.0);
        var margin = HomePlayResolver.Margin(runner, 2, s, Field, C);
        var prob = HomePlayResolver.SuccessProbability(runner, 2, s, Field, C);
        Assert.Equal(MathUtil.Clamp(MathUtil.Logistic(margin / C.HomeMarginScale), 0.01, 0.99), prob, 9);
    }

    [Fact]
    public void Margin_Zero_ImpliesFiftyFiftyProbability()
    {
        // margin=0 の境界ちょうどでは logistic(0)=0.5（HomeMarginScaleに関わらず）。
        var runner = Runner();
        // 処理点を調整してmarginがほぼ0になる地点を探索（境界=SuccessProbability≈0.5）。
        HomePlaySituation Near(double d) => Situation(d, 3.0);
        var lo = 10.0; var hi = 150.0;
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            var m = HomePlayResolver.Margin(runner, 2, Near(mid), Field, C);
            if (m < 0) lo = mid; else hi = mid;
        }
        var boundaryMargin = HomePlayResolver.Margin(runner, 2, Near((lo + hi) / 2), Field, C);
        var boundaryProb = HomePlayResolver.SuccessProbability(runner, 2, Near((lo + hi) / 2), Field, C);
        Assert.True(Math.Abs(boundaryMargin) < 0.01, $"境界探索が収束していない: margin={boundaryMargin}");
        Assert.True(Math.Abs(boundaryProb - 0.5) < 0.01, $"margin≈0でも確率が0.5から離れている: {boundaryProb}");
    }

    [Fact]
    public void ThrowPath_UsesRelayForLongThrows_AndDirectForShort()
    {
        // 中継を挟むかは「中継のほうが速いか」で決まる（距離しきい値の決め打ちではない）。短い送球は直接、
        // 十分遠ければ中継になり、中継になった距離では直接投げるより到着が早い（遅いなら中継を選ばない）。
        var home = new Vector3D(0, 0, 0);
        Assert.False(HomePlayResolver.ResolveThrowPath(Situation(30, 0.0), home, C).HasRelay, "近い送球は直接");
        double? firstRelay = null;
        for (var d = 30.0; d <= 150.0; d += 5.0)
            if (HomePlayResolver.ResolveThrowPath(Situation(d, 0.0), home, C).HasRelay) { firstRelay = d; break; }
        Assert.NotNull(firstRelay);
        Assert.True(firstRelay > 30.0);
        // それより遠い処理点では（強肩でも）中継のまま戻らない＝一度中継になれば距離が伸びても直接に戻らない。
        for (var d = firstRelay!.Value; d <= 150.0; d += 5.0)
            Assert.True(HomePlayResolver.ResolveThrowPath(Situation(d, 0.0), home, C).HasRelay, $"{d}m で中継から直接へ戻った");
        // 遠い送球ほど時間がかかる。
        var shortThrow = HomePlayResolver.DefenseTimeSeconds(Situation(50, 0.0), C);
        var longThrow = HomePlayResolver.DefenseTimeSeconds(Situation(90, 0.0), C);
        Assert.True(longThrow > shortThrow, "遠い送球ほど時間がかかる");
    }

    // --- 犠飛のタッチアップ（Issue #90, 設計書12 §3.5）: 純関数の単調性・方向・境界 ---

    private static double TagUpScoreRate(Player runner, HomePlaySituation s, int trials = 4000, ulong seed = 5)
    {
        var rng = new Xoshiro256Random(seed);
        var p = HomePlayResolver.TagUpHomeParams(C);
        var safe = 0;
        for (var i = 0; i < trials; i++)
            if (HomePlayResolver.TagUpResolveSafe(runner, 3, s, Field, C, p, rng)) safe++;
        return (double)safe / trials;
    }

    [Fact]
    public void TagUp_DeepFly_ScoresMoreThan_ShallowFly()
    {
        // 深い中堅フライ（処理点95m・遅い捕球）＞浅い左翼フライ（処理点45m・早い捕球）。
        // 起点は捕球時刻なので滞空は相殺し、送球距離（深さ）で決まる（Issue #90 の主眼）。
        var runner = Runner();
        var shallow = TagUpScoreRate(runner, Situation(45, 1.8));
        var deep = TagUpScoreRate(runner, Situation(95, 3.6));
        Assert.True(deep > shallow + 0.05, $"深いフライで生還率が上がっていない: shallow={shallow} deep={deep}");
    }

    [Fact]
    public void TagUp_FasterRunner_ScoresMore()
    {
        var s = Situation(62, 2.6); // 接戦帯（走力差が生還率に出る中程度の深さ）
        var slow = TagUpScoreRate(Runner(speed: 25), s);
        var fast = TagUpScoreRate(Runner(speed: 85), s);
        Assert.True(fast > slow + 0.05, $"走力でタッチアップ生還率が上がっていない: slow={slow} fast={fast}");
    }

    [Fact]
    public void TagUp_StrongerArm_GunsDownMore()
    {
        var runner = Runner();
        var s = new Func<int, HomePlaySituation>(arm => Situation(62, 2.6, arm));
        var weak = TagUpScoreRate(runner, s(20));
        var cannon = TagUpScoreRate(runner, s(90));
        Assert.True(weak > cannon + 0.03, $"強肩でタッチアップ憤死が増えていない: weak={weak} cannon={cannon}");
    }

    [Fact]
    public void TagUp_RunnerStartsAtCatch_HangTimeCancels()
    {
        // タッチアップは走者も守備も捕球時刻が共通起点＝margin は捕球時刻に依存しない（同じ処理点なら滞空が
        // 違っても margin は不変）。深さ（送球距離）だけが効くことの契約。
        var runner = Runner(60, 55);
        var early = HomePlayResolver.TagUpMargin(runner, 3, Situation(70, 1.5), Field, C, HomePlayResolver.TagUpHomeParams(C));
        var late = HomePlayResolver.TagUpMargin(runner, 3, Situation(70, 4.5), Field, C, HomePlayResolver.TagUpHomeParams(C));
        Assert.Equal(early, late, 9);
    }

    [Fact]
    public void TagUp_Probability_IsClampedAndDeterministic()
    {
        var p = HomePlayResolver.TagUpHomeParams(C);
        var pEasy = HomePlayResolver.TagUpSuccessProbability(Runner(85), 3, Situation(110, 4.5), Field, C, p);
        var pHard = HomePlayResolver.TagUpSuccessProbability(Runner(20), 3, Situation(25, 1.0, arm: 95), Field, C, p);
        Assert.InRange(pEasy, 0.01, 0.99);
        Assert.InRange(pHard, 0.01, 0.99);
        Assert.True(pEasy > pHard, $"深いフライが浅いフライより生還しやすくない: easy={pEasy} hard={pHard}");
        Assert.Equal(TagUpScoreRate(Runner(60, 55), Situation(65, 2.7), 500, 42),
                     TagUpScoreRate(Runner(60, 55), Situation(65, 2.7), 500, 42));
    }

    // --- バックホーム悪送球（2026-08-30, design-14 P1-6型の二値ロールをバックホームへ拡張）---
    // 「外野からのバックホームが毎回ドンピシャで届く」違和感の是正。ThrowAccuracy が低いほど、
    // 守備が間に合う（憤死になる）場面で悪送球が混じり生還に転じることを検証する。

    private static readonly BaserunningCoefficients CWild = C with { RelayThrowErrorBaseProb = 0.20, WildThrowAccuracySlope = 0.004 };

    [Fact]
    public void IsWildThrow_LowAccuracy_FiresMoreOftenThanHighAccuracy()
    {
        var rng = new Xoshiro256Random(7);
        var wildLow = 0;
        var wildHigh = 0;
        const int trials = 4000;
        for (var i = 0; i < trials; i++)
        {
            if (HomePlayResolver.IsWildThrow(20, CWild, rng)) wildLow++;
            if (HomePlayResolver.IsWildThrow(90, CWild, rng)) wildHigh++;
        }
        Assert.True(wildLow > wildHigh, $"送球精度が低いほうが悪送球が多くない: low={wildLow} high={wildHigh}");
    }

    [Fact]
    public void IsWildThrow_ZeroBaseProb_NeverFires_AndConsumesNoRandomState()
    {
        // 既定オフ（RelayThrowErrorBaseProb<=0）では旧経路と完全一致＝rngを一切消費しない
        // （MathUtil.Chance を呼ばずガードで捨てる。ErrorExtraAdvanceProb と同じ流儀）。
        var touched = new Xoshiro256Random(11);
        var untouched = new Xoshiro256Random(11);
        var zero = C with { RelayThrowErrorBaseProb = 0.0 };
        for (var i = 0; i < 100; i++)
            Assert.False(HomePlayResolver.IsWildThrow(20, zero, touched));
        Assert.Equal(untouched.NextDouble(), touched.NextDouble()); // 100回呼んでもrngは1歩も進んでいない
    }

    [Fact]
    public void ResolveWithWildThrow_ConvertsSomeOutsToSafe_WhenDefenseWouldWin()
    {
        // 強肩・浅い単打で二塁走者が本塁を突く＝素の Resolve なら大半が憤死する場面。悪送球ロールが有効だと、
        // その一部が SafeOnWildThrow に転じる（＝毎回ドンピシャで刺さるわけではなくなる）。
        // 回収ロス（数秒）で逆転し得る程度の差であること。走者が何秒も遅れる場面では悪送球でもアウトのまま
        // （勝負の抽選は 1%/99% でクランプしない＝issue #801）。
        var runner = Runner();
        var s = Situation(55, 2.2, arm: 80, throwAccuracy: 20); // 精度20＝低いほど悪送球が起きやすい
        var rng = new Xoshiro256Random(3);
        int safe = 0, outAtHome = 0, safeOnWild = 0;
        const int trials = 4000;
        for (var i = 0; i < trials; i++)
        {
            switch (HomePlayResolver.ResolveWithWildThrow(runner, 2, s, Field, CWild, rng))
            {
                case HomePlayResolver.HomeThrowOutcome.Safe: safe++; break;
                case HomePlayResolver.HomeThrowOutcome.OutAtHome: outAtHome++; break;
                case HomePlayResolver.HomeThrowOutcome.SafeOnWildThrow: safeOnWild++; break;
            }
        }
        Assert.True(safe < trials / 2, $"守備が勝つ場面になっていない: safe={safe}");
        Assert.True(safeOnWild > 0, $"守備が勝つはずの場面で悪送球が一度も起きていない out={outAtHome} wild={safeOnWild} safe={safe}");
        Assert.True(outAtHome > safeOnWild, $"悪送球が起きすぎ（毎回セーフになっている）: out={outAtHome} wild={safeOnWild} safe={safe}");
    }

    [Fact]
    public void ResolveWithWildThrow_NeverRolledWhenRunnerAlreadyWinsRace()
    {
        // 走者が普通に勝てる場面（悪送球ロールを引く必要が無い）では ResolveSafe と同じ1ロールで確定する
        // ＝乱数消費順が Resolve と一致（悪送球導入前の帯・決定論と互換）。
        var runner = Runner(90);
        var s = Situation(115, 4.5, arm: 20, throwAccuracy: 10); // 走者が圧勝する場面
        var a = new Xoshiro256Random(9);
        var b = new Xoshiro256Random(9);
        var outcome = HomePlayResolver.ResolveWithWildThrow(runner, 3, s, Field, CWild, a);
        var plain = HomePlayResolver.Resolve(runner, 3, s, Field, CWild, b);
        Assert.Equal(HomePlayResolver.HomeThrowOutcome.Safe, outcome);
        Assert.Equal(HomePlayResult.Safe, plain);
        Assert.Equal(a.NextDouble(), b.NextDouble()); // 以降のrng列も一致＝追加ロールを引いていない
    }

    // --- 本塁でのダブルタッチアウト（issue #984, OPEN-QUESTIONS Q27選択肢2）---
    // 1人目を本塁で刺した直後、同じボールのまま2人目にタッチできるかの純関数。送球は新たに引かない
    // （1人目のタッチ完了時刻を直接渡す）＝盗塁・本塁クロスプレーと同型の「時間の勝負」。

    private static double DoubleTagScoreRate(
        Player runner, int fromBase, double firstTagCompleteAtSeconds, int trials = 4000, ulong seed = 5)
    {
        var rng = new Xoshiro256Random(seed);
        var safe = 0;
        for (var i = 0; i < trials; i++)
            if (HomePlayResolver.ResolveDoubleTagAtHome(runner, fromBase, firstTagCompleteAtSeconds, Field, C, rng).Safe)
                safe++;
        return (double)safe / trials;
    }

    [Fact]
    public void DoubleTag_RunnerArrivingLongAfterFirstTag_IsOutAlmostAlways()
    {
        // 1人目のタッチ完了(t=3.0s)から十分遅れて着く走者＝ほぼ確実にタッチアウト。
        var rate = DoubleTagScoreRate(Runner(speed: 50, baserunning: 50), fromBase: 2, firstTagCompleteAtSeconds: 3.0);
        Assert.True(rate < 0.05, $"大きく遅れて着く2人目の生還率が高すぎる: {rate}");
    }

    [Fact]
    public void DoubleTag_FirstTagCompletesLongAfterRunnerArrives_IsSafeAlmostAlways()
    {
        // 1人目のタッチ完了が走者自身の本塁到達よりずっと後（=1人目を刺すのに手間取った）なら、
        // 2人目は捕手がタッチへ回る前にとうに還っている＝ほぼ確実に生還。
        var runner = Runner(speed: 85, baserunning: 80);
        var ownArrival = HomePlayResolver.RunnerTimeSeconds(runner, 2, 4, Field, C);
        var rate = DoubleTagScoreRate(runner, fromBase: 2, firstTagCompleteAtSeconds: ownArrival + 5.0);
        Assert.True(rate > 0.95, $"1人目のタッチが大きく遅れているのに2人目の生還率が低すぎる: {rate}");
    }

    [Fact]
    public void DoubleTag_FasterRunner_ScoresMoreThanSlow()
    {
        // 1人目のタッチ完了ちょうど際どい時刻を選び、走力差で生還率が単調に動くこと。
        var ownArrival = HomePlayResolver.RunnerTimeSeconds(Runner(speed: 50, baserunning: 50), 2, 4, Field, C);
        var slow = DoubleTagScoreRate(Runner(speed: 20, baserunning: 30), 2, ownArrival);
        var fast = DoubleTagScoreRate(Runner(speed: 90, baserunning: 85), 2, ownArrival);
        Assert.True(fast > slow + 0.05, $"走力で2人目の生還率が上がっていない: slow={slow} fast={fast}");
    }

    [Fact]
    public void DoubleTagMargin_MatchesResolveDoubleTagAtHome_ViaLogistic()
    {
        var runner = Runner(60, 55);
        var tagAt = 2.8;
        var margin = HomePlayResolver.DoubleTagMargin(runner, 2, tagAt, Field, C);
        var rateAtMargin = DoubleTagScoreRate(runner, 2, tagAt, trials: 20000, seed: 11);
        var expected = MathUtil.Logistic(margin / C.HomeMarginScale);
        Assert.True(Math.Abs(rateAtMargin - expected) < 0.02,
            $"ResolveDoubleTagAtHome の生還率がmarginのlogisticと食い違う: rate={rateAtMargin} expected={expected}");
    }

    [Fact]
    public void ResolveDoubleTagAtHome_IsDeterministic_ForSameSeed()
    {
        var runner = Runner(60, 55);
        var a = DoubleTagScoreRate(runner, 2, 2.8, trials: 500, seed: 42);
        var b = DoubleTagScoreRate(runner, 2, 2.8, trials: 500, seed: 42);
        Assert.Equal(a, b);
    }

    [Fact]
    public void ResolveDoubleTagAtHome_NeverDrawsThrowScatter()
    {
        // 新しい送球を引かない（同じボール）＝Scatterは常にnull。
        var runner = Runner();
        var rng = new Xoshiro256Random(5);
        for (var i = 0; i < 50; i++)
        {
            var verdict = HomePlayResolver.ResolveDoubleTagAtHome(runner, 2, 2.5, Field, C, rng);
            Assert.Null(verdict.Scatter);
        }
    }
}
