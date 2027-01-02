using System.Collections.Generic;
using System.Globalization;
using KokoSim.Balance;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 内野ゴロの秒軸（issue #358）。捕球→送球の所要が現実の値であること、その上で内野安打が
/// 出過ぎも出なさすぎもしないことを固定する。
/// 回帰の実害: 捕球点の固定オーバーヘッド0.88＋握り替え0.70＝<b>1.58秒</b>（実際の約2倍）が乗っており、
/// 定位置の遊撃ゴロが判定境界のすぐ上＝少し緩い/深いだけで内野安打になっていた（内野ゴロの19.3%）。
/// 2D俯瞰では「捕球点で1.58秒ボールを持ったまま静止する絵」として同じ原因が見えていた。
/// C#既定係数＝Unity実ゲームと同じ経路で計測する（data/coefficients.yaml とは同値に保つ）。
/// </summary>
public sealed class InfieldGrounderTimingTests
{
    private readonly ITestOutputHelper _out;
    public InfieldGrounderTimingTests(ITestOutputHelper output) => _out = output;

    private static readonly Aerodynamics Aero = new();
    private static readonly FieldGeometry Field = new();
    /// <summary>失策乱数を止め、判定を送球到達時刻だけに絞る（TransferFactorTests と同型）。</summary>
    private static readonly FieldingCoefficients Coeff = new() { ErrorBaseProb = 0, ThrowErrorBaseProb = 0 };

    private static FieldingPlay Grounder(double exitVelocityMps, double bearingDeg, BatterAttributes batter,
        int teamFielding = 50, double launchAngleDeg = 4.0, ulong seed = 777)
        => FieldingResolver.ResolveDetailed(
            new BattedBall { ExitVelocityMps = exitVelocityMps, LaunchAngleDeg = launchAngleDeg, BearingDeg = bearingDeg },
            Field, Aero, batter,
            Field.StandardAlignment(new FielderAttributes { Fielding = teamFielding }),
            Coeff, new Xoshiro256Random(seed));

    /// <summary>
    /// 同じ打球を種を振って解き、内野安打になった割合を返す。
    ///
    /// <para>2026-08-14 以降、内野の処理時間は<b>もたつき</b>（指数分布）を含む＝同じ当たりでも
    /// 捕るか抜けるかが確率的に決まる。1本の当たりを1つの種で解いて結果を固定するテストは、
    /// 「たまたまその種で引いたもたつき」を仕様として焼いてしまうので率で見る。</para>
    /// </summary>
    private static double InfieldHitRate(double exitVelocityMps, double bearingDeg, BatterAttributes batter,
        int seeds = 200)
    {
        var hits = 0;
        for (ulong s = 1; s <= (ulong)seeds; s++)
        {
            // 送球が間に合わなかった率＝内野安打＋お手玉の失策（2026-11-03）。お手玉の失策は「もたつかなければ
            // アウト」の打球が記録上失策へ振り替わったもので、秒軸（打球の緩さ）の効きはどちらにも同じく出る。
            var p = Grounder(exitVelocityMps, bearingDeg, batter, seed: s * 7919);
            if (p.Result == BattedBallResult.Single || p.ErrorKind == FieldingErrorKind.Bobble) hits++;
        }
        return (double)hits / seeds;
    }

    private static BatterAttributes Batter(int speed = 50, Handedness bats = Handedness.Right)
        => BatterAttributes.LeagueAverage with { Speed = speed, Bats = bats };

    // ===== 物理量: 捕ってから離すまで =====

    [Fact]
    public void CatchToRelease_IsWithinRealisticRange()
    {
        // 実際の内野手は捕ってから離すまで0.6〜0.9秒。ここで測るのは決定論部分（構え直し＋握り替え）だけで、
        // もたつき（指数分布）は InfieldHandSpeedTests が測る。表示の守備から実ゲームと同じ効きを通す（issue #765）。
        var effect = new AbilityEffectCoefficients();
        double CatchToRelease(int fielding) => Coeff.InfieldPlayOverheadSeconds
            + Coeff.ThrowTransferSeconds
            * new Player { Name = "x", Position = FieldPosition.Shortstop, Fielding = fielding }.ToFielder(effect)
                .TransferFactor(Coeff.InfieldTransferFieldingSlope, Coeff.InfieldTransferFactorMin);

        _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "捕球→リリース[s]: 守備20 {0:F3} / 守備50 {1:F3} / 守備90 {2:F3}",
            CatchToRelease(20), CatchToRelease(50), CatchToRelease(90)));

        foreach (var fielding in new[] { 20, 50, 90 })
        {
            var t = CatchToRelease(fielding);
            Assert.True(t is >= 0.55 and <= 1.00,
                $"守備{fielding} の捕球→リリース {t:F3}s が現実域 0.55〜1.00s の外（#358 の回帰: 1.58s）");
        }
        // 巧い野手ほど速い（Issue #36 の単調性を秒軸でも固定）。
        Assert.True(CatchToRelease(90) < CatchToRelease(50) && CatchToRelease(50) < CatchToRelease(20));
    }

    // ===== 定位置のゴロは通常アウト =====

    [Fact]
    public void RoutineShortstopGrounder_IsOut()
    {
        // 三遊間へのふつうのゴロ（初速32m/s＝115km/h）。遊撃が定位置(z≈39m)まで下がって待つと処理時刻1.51s。
        // 修正前は「アウトの条件が fieldTime ≤ 1.458s」だったので、この当たりはちょうど内野安打になっていた
        // （守備所要 1.51+1.58+1.17 = 4.26s > 走者 4.23s）。#358 の症状そのもの。
        // issue #630 の前進捕球で 3m 詰めて 1.39s（z≈36m）＝強い当たりでも一歩は前へ出る。
        var play = Grounder(32.0, -18.0, Batter());

        _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "{0} 捕球 {1:F3}s → 送球到達 {2:F3}s / 走者 {3:F3}s / margin {4:F3}s → {5}",
            play.FielderRole, play.FieldedAtSeconds, play.ThrowArriveSeconds,
            play.BatterToFirstSeconds, play.JudgementMarginSeconds, play.Result));

        Assert.Equal(FieldPosition.Shortstop, play.FielderRole);
        // ミドルの前進上限 4→10m（issue middle-infielder-charge-cap）でさらに一歩前へ＝1.29s。
        Assert.InRange(play.FieldedAtSeconds!.Value, 1.2, 1.7);
        Assert.Equal(BattedBallResult.Out, play.Result);
    }

    [Fact]
    public void RoutineGrounders_AcrossTheInfield_AreOuts()
    {
        // 方位を振っても定位置のゴロは通常アウト（1コースだけの偶然でないことを固定）。
        // 二遊間寄りは −6°・8° から −10°・10° にした（2027-01-02）: −6° は遊撃手（−17°・40m先）から約7.7m横で、弱いゴロの一歩目の遅れを
        // 0.4秒に戻すと二遊間を抜ける＝「定位置のゴロ」ではない。
        foreach (var bearing in new[] { -30.0, -18.0, -10.0, 10.0, 20.0 })
        {
            var play = Grounder(32.0, bearing, Batter());
            _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "方位{0,6:F0}° {1,-11} margin {2,6:F3}s → {3}",
                bearing, play.FielderRole, play.JudgementMarginSeconds, play.Result));
            Assert.Equal(BattedBallResult.Out, play.Result);
        }
    }

    // ===== 快足・左打者・深い当たりでは内野安打が出る =====

    [Fact]
    public void SlowRoller_ToDeepHole_IsInfieldHit_FarMoreOftenThanARoutineGrounder()
    {
        // 三遊間の深い所（遊撃の定位置）へ転がる緩いゴロ（初速24m/s＝86km/h）。捕球が2.18秒まで遅れる。
        // ⚠ 「必ず内野安打」ではない。もたつきを引かなければ送球は 0.07秒 先着する＝**際どい当たり**で、
        //    守備が一拍でも乱れると抜ける。だから固定の結果ではなく**率**で見る（上の InfieldHitRate）。
        // ⚠ issue #1685 でもたつき（平均0.49→0.12秒）を縮め、内野安打を送球の物理（突っ込み・流れながらの弱い送球、
        //    長い送球の失速）へ移した。方位−18°の緩いゴロは遊撃が真っ直ぐ突っ込んで一塁へ向き直れる＝ほぼアウトになり、
        //    際どいのは遊撃の右（三遊間側）へ流れながら捕る当たりになった。そこで方位−14°・初速22m/s（79km/h）の緩いゴロと
        //    同じコースの平凡なゴロ（32m/s）を比べる。
        // ⚠ issue #1789 で内野の到達に加速を入れ、内野安打の側（もたつき 0.12→0.08・チョッパー待ち・前進/流れながらの
        //    送球の減速を外す）を締めたので、方位−14°・22m/s は平均走者では 0% になった。遊撃の正面寄り（方位−10°）へ
        //    転がる、さらに緩いゴロ（18m/s＝65km/h）が際どい当たりになった（実測 28% / 同じコースの強いゴロ 0%）。
        var slow = InfieldHitRate(18.0, -10.0, Batter());
        var routine = InfieldHitRate(32.0, -10.0, Batter());

        _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "緩いゴロ(18m/s) 内野安打 {0:P1} / 平凡なゴロ(32m/s) 内野安打 {1:P1}", slow, routine));

        // 実測 2026-08-14: 緩いゴロ 41.0% / 同じコースの強いゴロ 15.5%。
        // 強いゴロが 0 でないのは、深い三遊間はもともと際どい＝守備が乱れれば抜けるから
        // （母集団全体の内野安打率は 9.5%。ここは「深い所へのゴロ」という難しい一群を見ている）。
        // ⚠ 緩いゴロの率は issue #630（前進捕球）が入る前は 83.5% だった。チャージは<b>緩いゴロほど
        // 前へ出る</b>のでここが最も効く＝率が半減するのは #630 の目的どおり（帯もそれに合わせて下げた）。
        // ⚠ ミドルの前進上限 4→10m（issue middle-infielder-charge-cap・2026-08-18）で遊撃が緩いゴロへ突っ込むように
        //    なり、緩いゴロ 41.0%→22.0% / 強いゴロ 15.5%→12.0%（母集団の内野安打率はもたつき 0.48→0.49 で水準維持）。
        // ⚠ issue #2142（内野手の加速 7.5→6.0）で遊撃が緩いゴロへ着くのが遅れ、緩いゴロ 60.5% になったので上限 0.60→0.70。
        // ⚠ issue #2453（弱いゴロの一歩目の遅れ・2026-12-21 オーナー決定）で緩いゴロ 84% になったので上限 0.70→0.90。
        //    弱いゴロの安打率を実物（MLB 弱い当たりのゴロ .184）へ寄せた変更の狙いどおりの向き。
        Assert.InRange(slow, 0.15, 0.90);
        Assert.True(routine < 0.30, $"強いゴロが {routine:P1} も抜けている");
        Assert.True(slow > routine + 0.08, "緩いゴロと強いゴロで内野安打率が変わっていない（秒軸が効いていない）");
    }

    [Fact]
    public void FastRunner_AndLeftBatter_BeatTheThrow_OnTheSamePlay()
    {
        // 同じ打球でも、走力・左右で間に合う/間に合わないが入れ替わること（走者側の秒軸が効いている）。
        // 初速24m/s＝86km/hのやや緩い遊ゴロ（三遊間寄り）＝平均走者ならたいていアウト、快足なら内野安打の際どい当たり。
        // issue #1685 でもたつきを縮めた（平均0.49→0.12秒）ので、旧来の 28m/s・方位−6° は快足でも0.4秒先にアウトになった。
        // issue #1789 で内野安打の側を締めたので 24m/s では平均走者も左打者も 0% になった。20m/s（72km/h）へ選び直した
        // （実測 内野安打率: 走力50右 14% / 走力92右 100% / 走力50左 64%）。
        const double Exit = 20.0, Bearing = -14.0;
        var normal = Grounder(Exit, Bearing, Batter());
        var fast = Grounder(Exit, Bearing, Batter(speed: 92));
        var left = Grounder(Exit, Bearing, Batter(bats: Handedness.Left));

        foreach (var (label, p) in new[] { ("走力50右", normal), ("走力92右", fast), ("走力50左", left) })
        {
            _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0}: 走者 {1:F3}s / margin {2:F3}s → {3}", label, p.BatterToFirstSeconds,
                p.JudgementMarginSeconds, p.Result));
        }

        // 走者が速いほど一塁到達は速く、判定はセーフ寄りへ動く。
        Assert.True(fast.BatterToFirstSeconds < normal.BatterToFirstSeconds);
        Assert.True(left.BatterToFirstSeconds < normal.BatterToFirstSeconds);
        Assert.True(fast.JudgementMarginSeconds > normal.JudgementMarginSeconds);
        Assert.True(left.JudgementMarginSeconds > normal.JudgementMarginSeconds);
        // 平均走者より快足のほうが内野安打になりやすい（結果は**率**で見る＝もたつきが確率的なため）。
        var normalRate = InfieldHitRate(Exit, Bearing, Batter());
        var fastRate = InfieldHitRate(Exit, Bearing, Batter(speed: 92));
        var leftRate = InfieldHitRate(Exit, Bearing, Batter(bats: Handedness.Left));
        _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "内野安打率: 走力50右 {0:P1} / 走力92右 {1:P1} / 走力50左 {2:P1}", normalRate, fastRate, leftRate));
        Assert.True(fastRate > normalRate + 0.05, "快足でも内野安打率がほとんど上がらない");
        Assert.True(leftRate > normalRate, "左打者の一塁到達短縮が内野安打率に出ていない");
    }

    // ===== 絵: 捕球点でボールを持つ「間」 =====

    [Fact]
    public void Timeline_HoldAtCatchPoint_MatchesCatchToRelease()
    {
        // 2D俯瞰の送球は到達時刻を固定して投げ始めを実距離÷肩から逆算する（Issue #334）ので、
        // 捕球オーバーヘッド＋握り替えがそのまま「捕球点でボールを持ったまま静止する間」として絵に出る。
        // #358 以前はこれが1.58秒だった。判定と絵は同じ係数から出るので、ここで秒を固定しておけば
        // 「とってから投げるのが遅い」の回帰は連番録画を撮る前に捕まえられる。
        // 2026-08-14 以降、この「間」は**もたつき**（判定境界の校正項を物理層へ移した項）を含む。
        // ＝下限が澱みない処理の 0.80s、上が引いたもたつきぶんだけ伸びる。1本の値では固定できないので
        // 種を振って下限と中央値で押さえる（絵と判定が同じ秒から出ている、が保たれていればよい）。
        var holds = new List<double>();
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var p = Grounder(32.0, -18.0, Batter(), seed: seed * 7919);
            var t = TimelineBuilder.BuildBattedBall(
                p, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(p));
            var seg = Assert.Single(t.Ball, b => b.Kind == BallSegmentKind.Throw);
            holds.Add(seg.T0 - (TimelineBuilder.ContactAt + p.FieldedAtSeconds!.Value));
        }
        holds.Sort();
        var min = holds[0];
        var median = holds[holds.Count / 2];

        _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "捕球点でボールを持つ間[s]: 最小 {0:F3} / 中央 {1:F3} / 最大 {2:F3}", min, median, holds[^1]));

        // 澱みない処理＝オーバーヘッド0.10＋握り替え0.70。ここを下回ったら物理層が現実離れしている
        Assert.True(min >= 0.79 && min <= 0.85, $"もたつき無しの保持 {min:F3}s が 0.80s から外れている");
        // 中央値の上限は #358 の回帰（1.58s）を捕まえるための歯止め
        Assert.True(median <= 1.30, $"保持の中央値 {median:F3}s が長すぎる（#358 の回帰: 1.58s）");
    }

    // ===== 母集団: 捕ってから投げるまでが長すぎない（issue #1685） =====

    [Fact]
    public void HoldAtCatchPoint_Top5Percent_IsWithinAboutOnePointTwoSeconds()
    {
        // 守備50の内野で、いろいろな内野ゴロ（初速・方位・打球角を振る）を解き、捕ってから投げるまでの秒を集める。
        // issue #1685 以前はもたつき（平均0.49秒）のせいで上位5%が約2.3秒（監督報告「二塁手が捕ってから
        // ぼーっとしてセーフ」）。実物の高校生は0.6〜0.9秒。
        //  ・判定の保持＝送球の到達 − 捕球 − 送球の飛行（構え直し＋握り替え＋前進の罰＋もたつき＋送球の逸れの遅れ）
        //  ・絵の保持＝2D俯瞰の送球の投げ始め − 捕球。一塁手が捕って投手のベースカバーへ渡す打球は、投手が一塁へ
        //    着くまで持って待つ（issue #672・受け手の都合）ので絵の側からは除く（判定の保持には含める）。
        var engineHolds = new List<double>();
        var drawnHolds = new List<double>();
        var pitcherHolds = new List<double>();
        var rng = new Xoshiro256Random(1685);
        for (var i = 0; i < 4000; i++)
        {
            var ev = 18.0 + rng.NextDouble() * 24.0;
            var bearing = -42.0 + rng.NextDouble() * 84.0;
            var launch = -4.0 + rng.NextDouble() * 10.0;
            var p = Grounder(ev, bearing, Batter(), launchAngleDeg: launch, seed: (ulong)i * 7919 + 1);
            if (p.IsFly || p.ThroughInfield || p.UnassistedPutout || p.ThrowArriveSeconds is null || p.FieldedAtSeconds is null) continue;
            if (p.Result is not (BattedBallResult.Out or BattedBallResult.Single)) continue;
            var dx = Field.FirstBase.X - p.FieldedX!.Value;
            var dz = Field.FirstBase.Z - p.FieldedZ!.Value;
            engineHolds.Add(p.ThrowArriveSeconds.Value - p.FieldedAtSeconds.Value
                            - System.Math.Sqrt(dx * dx + dz * dz) / p.FirstThrowSpeedMps!.Value);
            if (p.FielderRole == FieldPosition.FirstBase) continue;
            var t = TimelineBuilder.BuildBattedBall(
                p, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(p));
            var seg = System.Linq.Enumerable.FirstOrDefault(t.Ball, b => b.Kind == BallSegmentKind.Throw);
            if (seg is null) continue;
            (p.FielderRole == FieldPosition.Pitcher ? pitcherHolds : drawnHolds).Add(seg.T0 - (TimelineBuilder.ContactAt + p.FieldedAtSeconds.Value));
        }
        engineHolds.Sort();
        drawnHolds.Sort();
        pitcherHolds.Sort();
        static double Q(List<double> xs, double q) => xs[(int)(q * (xs.Count - 1))];
        foreach (var (label, xs) in new[] { ("判定", engineHolds), ("絵（二塁手・三塁手・遊撃手）", drawnHolds), ("絵（投手）", pitcherHolds) })
        {
            _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "捕ってから投げるまで（{0}・守備50・{1}本）: p50 {2:F2}s / p90 {3:F2}s / p95 {4:F2}s / p99 {5:F2}s / 最大 {6:F2}s",
                label, xs.Count, Q(xs, 0.50), Q(xs, 0.90), Q(xs, 0.95), Q(xs, 0.99), xs[^1]));
        }

        Assert.True(drawnHolds.Count > 1500, $"テスト前提: 一塁送球のある内野ゴロが {drawnHolds.Count} 本しかない");
        Assert.True(Q(engineHolds, 0.95) <= 1.20, $"判定の保持の上位5% {Q(engineHolds, 0.95):F2}s が 1.2秒を超えている（issue #1685 の回帰）");
        Assert.True(Q(drawnHolds, 0.95) <= 1.20, $"絵の保持の上位5% {Q(drawnHolds, 0.95):F2}s が 1.2秒を超えている（issue #1685 の回帰）");
        // 投手は体勢を立て直してから投げるぶん、前からずっと長い（中央1.21s・上位5% 1.39s）。まとめて数えると、投手が捕る本数が
        // 増えただけで上位5%が動くので分けた（2027-01-02: 投手に弱いゴロの一歩目の遅れを掛けないようにして 124→307本）。
        Assert.True(pitcherHolds.Count > 100, $"テスト前提: 投手のゴロが {pitcherHolds.Count} 本しかない");
        Assert.True(Q(pitcherHolds, 0.95) <= 1.45, $"投手の絵の保持の上位5% {Q(pitcherHolds, 0.95):F2}s が 1.45秒を超えている");
    }

    // ===== 母集団: 内野安打が出過ぎない・出なさすぎない =====

    [Fact]
    public void InfieldHitShare_IsRealistic_AcrossThePopulation()
    {
        var t = AtBatSimulation.RunInfieldTiming(atBats: 20000, seed: 42);
        _out.WriteLine(t.ToMarkdown());

        Assert.True(t.Grounders > 2000, $"内野ゴロの母数が少なすぎる（{t.Grounders}）");
        // 実際の内野安打はゴロの6〜7%規模。当ゲームは打率・BABIP帯に合わせて11%前後（#358 実測）。
        // 上限は「守備の所要時間を水増しして得点環境を作る」回帰（修正前は19.3%）を、
        // 下限は「オーバーヘッドを削っただけで判定余裕を戻し忘れる」回帰（実測1.5%）を捕まえるためのもの。
        // issue #1789（2026-11-29・オーナー承認 案R）: ゴロの安打の中身を「ほぼ全部が内野安打」から「間を抜ける安打中心」へ
        // 入れ替えるため、内野安打をゴロの約9%→約3.3%へ締めた（実際の6〜7%より低い。抜ける安打の増加ぶんを相殺して
        // 得点帯を保つための水準）。下限 0.05→0.025。下限の役目（判定余裕の戻し忘れ＝実測1.5%の回帰を捕まえる）は保つ。
        // issue #2091（2026-12-06・オーナー承認 案1）: 投球の高さを打球角度に効かせ、launch_angle_sigma を 12.0→11.7 に締めた。
        // 角度のばらつきが減って高く弾む弱いゴロが減り、20000打席×4シードの平均が 2.60%→2.35%（seed42 は 2.54%→2.31%）。
        // 下がる分の大半は σ を締めた分。main でも縁（2.52〜2.72%）にあったため、下限 0.025→0.020。1.5% の回帰は引き続き捕まえる。
        Assert.InRange(t.InfieldHitShare, 0.020, 0.15);
        // 捕ってから離すまでが現実域なら、内野ゴロの大半は余裕を持ったアウトになる。
        Assert.True(t.MarginQuantile(0.50) <= -0.4,
            $"判定margin の中央値 {t.MarginQuantile(0.50):F2}s が境界に寄りすぎ（定位置のゴロが際どくなっている）");
    }
}
