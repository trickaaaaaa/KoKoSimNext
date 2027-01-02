using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// フェンス直撃の跳ね返り（issue fence-carom-and-over-the-head-cues）。
///
/// <para>エンジンは「転がりがフェンスに届いたか」を<b>以前から知っていた</b>（<c>RollPath.ReachedFence</c>）が、
/// record の宣言以外に参照が1つも無く、絵では球がフェンス際でそのまま静止して 0.40 秒の「無」があるだけだった。
/// 実測（400試合）: <b>二塁打の 92.9% ／ 三塁打の 100%</b> が該当＝長打のほぼ全部で出番がある。</para>
///
/// <para>⚠ 跳ね返りの<b>向き・距離</b>は表示専用（<see cref="ExtraBaseResolver.RollPath.PositionAt"/> を触らない別の純関数）。
/// 判定に乗るのは跳ね返りの処理の<b>秒</b>（<see cref="FieldingCoefficients.FenceCaromSeconds"/>）だけ（issue #976 追補で配線）。</para>
/// </summary>
public sealed class FenceCaromTests
{
    private static readonly FieldingCoefficients C = new();

    // ---- 跳ね返りの処理の秒（判定・issue #976 追補） ----

    /// <summary>
    /// 柵に当たった後の SpeedAt は跳ね返りの速さ（残速×反発から減速）になり、当たる前は従来の減速直線のまま（issue #2627）。
    /// </summary>
    [Fact]
    public void SpeedAt_AfterFenceHit_IsBounceSpeed_BeforeIsUnchanged()
    {
        var roll = ExtraBaseResolver.RollFrom(
            new Vector3D(0, 0, 80), new Vector3D(0, 0, 1), speedMps: 17.0, startSeconds: 0.0,
            fenceDistanceM: 110.0, C);
        Assert.True(roll.ReachedFence);
        var carom = ExtraBaseResolver.ComputeFenceCarom(roll, C)!.Value;

        // 当たる前: 転がりの式のまま
        var before = carom.HitAtSeconds - 0.5;
        var tau = Math.Max(0.0, before - roll.HangTimeSeconds);
        Assert.Equal(roll.Roll.SpeedAt(tau), roll.SpeedAt(before, C), 9);

        // 当たった 1 秒後: 跳ね返り初速から減速した値（転がり続けている値より十分小さい）
        var after = carom.HitAtSeconds + 1.0;
        var expected = Math.Max(0.0, carom.SpeedMps - carom.DecelMps2 * 1.0);
        Assert.Equal(expected, roll.SpeedAt(after, C), 9);
        Assert.True(roll.SpeedAt(after, C) < roll.Roll.SpeedAfter(roll.RollDistanceM));
    }

    /// <summary>
    /// 野手が壁際で待っていても、フェンスに当たった球は跳ね返りの処理（<see cref="FieldingCoefficients.FenceCaromSeconds"/>）
    /// の分だけ回収が遅れる。旧実装は球をフェンス上に置いたまま「着いた瞬間に拾う」だったので、この秒が判定に一度も乗らなかった。
    /// </summary>
    [Fact]
    public void Retrieve_AtTheWall_WaitsForTheCarom()
    {
        // 中堅フェンス手前8mに速く落ちた球（すぐ壁に当たる）と、前寄りに守っていて壁際へ追う中堅手。
        var roll = ExtraBaseResolver.RollFrom(
            new Vector3D(0, 0, 110), new Vector3D(0, 0, 1), speedMps: 30.0, startSeconds: 3.0,
            fenceDistanceM: 118.0, C);
        Assert.True(roll.ReachedFence);
        var hitAt = ExtraBaseResolver.ComputeFenceCarom(roll, C)!.Value.HitAtSeconds;
        var chaser = new[] { new Fielder(FieldPosition.CenterField, new Vector3D(0, 0, 60), FielderAttributes.LeagueAverage) };

        // 跳ね返りの秒が無ければ、壁に着いた瞬間に拾う（当たった後に着くので回収＞当たった時刻）。
        var (_, arrive) = ExtraBaseResolver.Retrieve(chaser, roll, C with { FenceCaromSeconds = 0.0 });
        Assert.True(arrive > hitAt, $"壁に着く前に拾っている（{arrive:F2} ≤ {hitAt:F2}）");
        // 跳ね返りの処理が長ければ、着いてからもその分待たされる（＝判定に乗る）。立ち上がりは切って満額で見る（#1930）。
        var longCarom = C with { FenceCaromSeconds = arrive - hitAt + 1.0, FenceCaromRampSeconds = 0.0 };
        var (_, at) = ExtraBaseResolver.Retrieve(chaser, roll, longCarom);
        Assert.Equal(hitAt + longCarom.FenceCaromSeconds, at, 6);
        // 跳ね返りが野手の到着より先に済めば、到着時刻のまま。
        var (_, atShort) = ExtraBaseResolver.Retrieve(chaser, roll, C with { FenceCaromSeconds = 0.01 });
        Assert.Equal(arrive, atShort, 3);
    }

    /// <summary>壁に届く前に転がり途中で回収した球には、跳ね返りの秒は乗らない。</summary>
    [Fact]
    public void Retrieve_BeforeTheWall_IsNotDelayedByTheCarom()
    {
        var roll = ExtraBaseResolver.RollFrom(
            new Vector3D(0, 0, 80), new Vector3D(0, 0, 1), speedMps: 20.0, startSeconds: 3.0,
            fenceDistanceM: 118.0, C);
        var near = new[] { new Fielder(FieldPosition.CenterField, new Vector3D(0, 0, 85), FielderAttributes.LeagueAverage) };
        var (_, at) = ExtraBaseResolver.Retrieve(near, roll, C);
        var (_, at0) = ExtraBaseResolver.Retrieve(near, roll, C with { FenceCaromSeconds = 0.0 });
        Assert.Equal(at0, at, 6);
        Assert.True(at < ExtraBaseResolver.ComputeFenceCarom(roll, C)!.Value.HitAtSeconds);
    }

    // ---- 跳ね返りの物理 ----

    [Fact]
    public void Carom_IsNull_WhenTheBallStopsShortOfTheFence()
    {
        var roll = ExtraBaseResolver.RollFrom(
            new Vector3D(0, 0, 60), new Vector3D(0, 0, 1), speedMps: 8.0, startSeconds: 2.0,
            fenceDistanceM: 118.0, C);
        Assert.False(roll.ReachedFence);
        Assert.Null(ExtraBaseResolver.ComputeFenceCarom(roll, C));
    }

    [Fact]
    public void Carom_ComesBackTowardTheInfield_WithPhysicalSpeedAndDistance()
    {
        var roll = ExtraBaseResolver.RollFrom(
            new Vector3D(0, 0, 80), new Vector3D(0, 0, 1), speedMps: 25.0, startSeconds: 3.0,
            fenceDistanceM: 118.0, C);
        Assert.True(roll.ReachedFence);

        var carom = ExtraBaseResolver.ComputeFenceCarom(roll, C);
        Assert.NotNull(carom);
        var k = carom!.Value;

        // 残速＝転がりの式（芝・土の抵抗＋空気抵抗）、跳ね返り初速＝残速×反発係数、戻る距離＝v²/(2a)。
        var remaining = new GroundRoll(25.0, C.RollDecelMps2, C.OutfieldRollAirDragPerM).SpeedAfter(roll.RollDistanceM);
        Assert.Equal(remaining * C.FenceRestitution, k.SpeedMps, 6);
        Assert.Equal(k.SpeedMps * k.SpeedMps / (2.0 * C.RollDecelMps2), k.DistanceM, 6);

        // まっすぐ中堅へ転がった球はまっすぐ戻る（法線＝本塁向き）。
        Assert.Equal(-1.0, k.Direction.Z, 6);
        Assert.True(k.StopPosition.Z < k.HitPoint.Z, "内野側へ戻っていない");

        // 当たる時刻は往路の転がりが終わる瞬間（＝FenceCaromSeconds を足す前）。
        Assert.Equal(roll.SettleAtSeconds - C.FenceCaromSeconds, k.HitAtSeconds, 6);
    }

    /// <summary>斜めに当たった球はフェンス弧の法線で反射する（入射角＝反射角）。</summary>
    [Fact]
    public void Carom_ReflectsOffTheFenceArc()
    {
        var dir = new Vector3D(Math.Sin(0.5), 0, Math.Cos(0.5));   // 右中間へ斜めに（+X＝一塁・右翼側）
        var roll = ExtraBaseResolver.RollFrom(
            new Vector3D(0, 0, 40), dir, speedMps: 30.0, startSeconds: 2.5, fenceDistanceM: 110.0, C);
        var k = ExtraBaseResolver.ComputeFenceCarom(roll, C)!.Value;

        // 反射の向き: 入射方向 d をフェンス弧の法線 n（当たった点の外向き）で d − 2(d·n)n に折り返した向き。
        var hr = Math.Sqrt(k.HitPoint.X * k.HitPoint.X + k.HitPoint.Z * k.HitPoint.Z);
        var nx = k.HitPoint.X / hr;
        var nz = k.HitPoint.Z / hr;
        var dn = dir.X * nx + dir.Z * nz;
        Assert.True(dn > 0.0 && dn < 0.999, "前提: 斜めに当たっていない（法線と同じ向きだと反射の向きが検査にならない）");
        Assert.Equal(dir.X - 2.0 * dn * nx, k.Direction.X, 6);
        Assert.Equal(dir.Z - 2.0 * dn * nz, k.Direction.Z, 6);

        // 反射後は必ず内向き（本塁方向の成分が正）。
        var inwardX = -nx;
        var inwardZ = -nz;
        Assert.True(k.Direction.X * inwardX + k.Direction.Z * inwardZ > 0.0, "跳ね返りが外を向いている");
        // 単位ベクトルであること。
        Assert.Equal(1.0, Math.Sqrt(k.Direction.X * k.Direction.X + k.Direction.Z * k.Direction.Z), 6);
    }

    [Fact]
    public void Carom_ScalesWithRestitution()
    {
        var roll = ExtraBaseResolver.RollFrom(
            new Vector3D(0, 0, 80), new Vector3D(0, 0, 1), 25.0, 3.0, 118.0, C);
        var soft = ExtraBaseResolver.ComputeFenceCarom(roll, C with { FenceRestitution = 0.30 })!.Value;
        var hard = ExtraBaseResolver.ComputeFenceCarom(roll, C with { FenceRestitution = 0.50 })!.Value;

        Assert.True(hard.DistanceM > soft.DistanceM);
        // e=0 なら跳ね返らない（＝従来どおりフェンス際で静止）。
        Assert.Null(ExtraBaseResolver.ComputeFenceCarom(roll, C with { FenceRestitution = 0.0 }));
    }

    // ---- 実試合: 絵に出ていること・判定が動いていないこと ----

    /// <summary>長打のほぼ全部に跳ね返りが付き、単打にはほぼ付かない（issue の実測と同じ形）。</summary>
    [Fact]
    public void RealGames_CaromAppearsOnExtraBaseHits_NotOnSingles()
    {
        var doubles = (Fence: 0, Total: 0);
        var singles = (Fence: 0, Total: 0);

        foreach (var e in Plays())
        {
            if (e.Timeline is null) continue;
            var reached = e.Timeline.Captions.Any(c => c.Text == "フェンス直撃！");
            switch (e.Result)
            {
                case KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Double:
                case KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Triple:
                    doubles = (doubles.Fence + (reached ? 1 : 0), doubles.Total + 1);
                    break;
                case KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Single:
                    singles = (singles.Fence + (reached ? 1 : 0), singles.Total + 1);
                    break;
            }
        }

        Assert.True(doubles.Total >= 30, $"長打が {doubles.Total} 本しかない＝テストが空回り");
        // ⚠ issue 本文の「二塁打の92.9%」は `ReachedFence`（＝放っておけばフェンスまで転がる）の割合。
        // 実際に**当たる**のは外野手が手前で回収できなかったぶんだけで、実測 93/149＝62%。
        // 残りは球が壁に届く前に回収されている＝跳ね返りを描かないのが正しい。
        // issue #3680: 外野手が長く追うときの最高速を走者と揃え、転がりに空気抵抗を足したので、壁の手前で追いつく打球が増えた（実測50%）。
        Assert.True((double)doubles.Fence / doubles.Total >= 0.42,
            $"長打の {(double)doubles.Fence / doubles.Total:P0} にしか跳ね返りが付いていない");
        Assert.True((double)singles.Fence / singles.Total <= 0.05,
            $"単打の {(double)singles.Fence / singles.Total:P0} に跳ね返りが付いている（フェンス手前で止まるはず）");
    }

    /// <summary>
    /// 跳ね返りの球の区間が時間と位置で連続していること（当たる瞬間で区切って繋いでいる）と、
    /// 最後の転がりの終端がフェンスより内野側へ戻っていることを見る。回収した野手の位置との一致は見ていない
    /// （再生データから回収点を引く口が無い）。
    /// </summary>
    [Fact]
    public void CaromSegments_AreContinuous_AndEndOnTheInfieldSide()
    {
        var checkedPlays = 0;
        foreach (var e in Plays())
        {
            if (e.Timeline is null) continue;
            if (!e.Timeline.Captions.Any(c => c.Text == "フェンス直撃！")) continue;

            // 最初の送球より前の転がりだけ（そのあとの悪送球が後ろへ転がる区間は、跳ね返りの続きではない）
            var rolls = e.Timeline.Ball.TakeWhile(b => b.Kind != BallSegmentKind.Throw).Where(b => b.Kind == BallSegmentKind.Roll).ToList();
            if (rolls.Count < 2) continue;
            checkedPlays++;

            for (var i = 1; i < rolls.Count; i++)
            {
                Assert.True(System.Math.Abs(rolls[i - 1].T1 - rolls[i].T0) < 1e-6, "球の時間が繋がっていない: " + e.Result + " " + e.ErrorKind + " | "
                    + string.Join(" / ", e.Timeline.Ball.Select(b => $"{b.Kind} {b.T0:F2}-{b.T1:F2} {b.From}→{b.To} {b.FromRole}")));
                Assert.True(Dist(rolls[i - 1].To, rolls[i].From) < 1e-6, "球が飛んでいる（位置が繋がっていない）");
            }

            // 最後の転がりの終端＝球が止まる/拾われる点。フェンスより内野側へ戻っていること。
            var hit = rolls[^1].From;
            var end = rolls[^1].To;
            Assert.True(Range(end) < Range(hit) + 1e-6, "跳ね返りが内野側へ戻っていない");
        }
        Assert.True(checkedPlays >= 20, $"跳ね返りのプレーが {checkedPlays} 件しか採れていない");
    }

    // ---- 補助 ----

    /// <summary>
    /// 3D の外野手がフェンス側を向くための材料（当たった時刻と点）は、フェンスに当たった打球にだけ付く（issue #2395）。
    /// 当たった時刻は実況「フェンス直撃！」と同じで、点は柵の際にある。
    /// </summary>
    [Fact]
    public void FenceHit_IsCarriedOnlyByPlaysThatHitTheFence()
    {
        var hit = 0; var other = 0;
        foreach (var e in Plays())
        {
            if (e.Timeline is not { } tl) continue;
            var caption = tl.Captions.FirstOrDefault(c => c.Text == "フェンス直撃！");
            if (caption is null)
            {
                Assert.Null(tl.FenceHitAt);
                Assert.Null(tl.FenceHitPoint);
                other++;
                continue;
            }
            Assert.Equal(caption.T, tl.FenceHitAt!.Value, 6);
            Assert.True(Range(tl.FenceHitPoint!.Value) > 85.0, $"当たった点がフェンスの際でない: {Range(tl.FenceHitPoint!.Value):F1}m");
            var play = KokoSim.Engine.Match.Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(tl);
            Assert.Equal(tl.FenceHitAt, play.FenceHitAt);
            Assert.NotNull(play.FenceHitPoint);
            hit++;
        }
        Assert.True(hit > 5 && other > 100, $"標本が足りない: 直撃{hit} その他{other}");
    }

    private static double Dist(TimelinePoint a, TimelinePoint b)
        => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));

    private static double Range(TimelinePoint p) => Math.Sqrt(p.X * p.X + p.Z * p.Z);

    private static IEnumerable<PlayLogEntry> Plays()
    {
        // 試合は全員50のチーム同士の共有の試合群（issue #2174 案4）から取る。
        foreach (var e in KokoSim.Engine.Tests.Match.Timeline.AllFiftyTimelineGames.Plays(40)) yield return e;
    }



    // ---- 跳ね返り待ちの立ち上がりと回収の加速（issue #1930） ----

    /// <summary>
    /// 跳ね返り待ちは、壁に当たってから着くまでの遅れに比例して 0→満額へ立ち上がる。以前は当たった後に
    /// 着けば必ず満額＝壁の手前で捕れるかどうかの境で回収が1秒跳び、三塁打がその境に集まりうる段差だった。
    /// </summary>
    [Fact]
    public void CaromDelay_RampsFromZero_AndReachesTheFullCaromAfterTheRamp()
    {
        var c = C with { FenceCaromSeconds = 1.0, FenceCaromRampSeconds = 0.5 };
        Assert.Equal(0.0, ExtraBaseResolver.CaromDelaySeconds(0.0, c), 9);
        Assert.Equal(0.5, ExtraBaseResolver.CaromDelaySeconds(0.25, c), 9);
        Assert.Equal(1.0, ExtraBaseResolver.CaromDelaySeconds(0.5, c), 9);
        Assert.Equal(1.0, ExtraBaseResolver.CaromDelaySeconds(3.0, c), 9);
        // 0以下＝無効＝従来の段差（遅れに関係なく満額）。
        Assert.Equal(1.0, ExtraBaseResolver.CaromDelaySeconds(0.01, c with { FenceCaromRampSeconds = 0.0 }), 9);
    }

    /// <summary>当たった直後に着いた野手の回収は、着いた時刻からほとんど遅れない（段差が無い）。</summary>
    [Fact]
    public void Retrieve_JustAfterTheHit_IsContinuousAtTheHit()
    {
        var roll = ExtraBaseResolver.RollFrom(
            new Vector3D(0, 0, 110), new Vector3D(0, 0, 1), speedMps: 30.0, startSeconds: 3.0,
            fenceDistanceM: 118.0, C);
        var hitAt = ExtraBaseResolver.ComputeFenceCarom(roll, C)!.Value.HitAtSeconds;
        var noCarom = C with { FenceCaromSeconds = 0.0 };
        // 壁際を横から追う中堅手を、当たった直後に着く位置まで横に探す（横からなので転がり途中では捕れない）。
        foreach (var x in Enumerable.Range(0, 2000).Select(i => 2.0 + i * 0.02))
        {
            var chaser = new[] { new Fielder(FieldPosition.CenterField, new Vector3D(x, 0, 117.5), FielderAttributes.LeagueAverage) };
            var (_, arrive) = ExtraBaseResolver.Retrieve(chaser, roll, noCarom);
            if (arrive <= hitAt || arrive > hitAt + 0.05) continue;
            var (_, at) = ExtraBaseResolver.Retrieve(chaser, roll, C);
            Assert.InRange(at - arrive, 0.0, 2 * (arrive - hitAt) * C.FenceCaromSeconds / C.FenceCaromRampSeconds + 1e-9);
            return;
        }
        Assert.Fail("当たった直後に着く位置が見つからない");
    }

    /// <summary>
    /// 外野手が転がる球を拾いに行くときも、止まった状態から加速する（空中捕球と同じ立ち上がり）。
    /// 無効値なら距離÷脚力と一致。内野手の回収は変えない。
    /// </summary>
    [Fact]
    public void Retrieve_OutfielderAccelerates_InfielderDoesNot()
    {
        var target = new Vector3D(10, 0, 90);
        var of = new Fielder(FieldPosition.CenterField, new Vector3D(0, 0, 80), FielderAttributes.LeagueAverage);
        var inf = of with { Position = FieldPosition.Shortstop };
        var off = C with { OutfielderRetrieveAccelMps2 = 0.0 };
        var dist = (target - of.Location).Length;
        var flat = dist / of.Attributes.SprintSpeedMps + of.Attributes.ReactionDelaySeconds;
        var top = of.Attributes.SprintSpeedMps * C.OutfielderRetrieveTopSpeedFactor;

        // 外野手の最高速は、走者と同じ（同じ人の脚・issue #3680）。正面の近い球は立ち上がりの分だけ遅く、長く追うと最高速の分だけ速い
        Assert.Equal(C.RunningTopSpeedFactor, C.OutfielderRetrieveTopSpeedFactor, 9); Assert.Equal(C.OutfielderAccelMps2, C.OutfielderRetrieveAccelMps2, 9);
        Assert.Equal(dist / top + of.Attributes.ReactionDelaySeconds, FieldingResolver.ReachTime(of, target, off, airCatch: false), 9);
        Assert.True(FieldingResolver.ReachTime(of, target, C, airCatch: false) > flat);
        Assert.True(FieldingResolver.ReachTime(of, new Vector3D(40, 0, 90), C, airCatch: false)
                    < FieldingResolver.ReachTime(of, new Vector3D(40, 0, 90), C with { OutfielderRetrieveTopSpeedFactor = 1.0 }, airCatch: false) - 0.3);
        Assert.Equal(flat, FieldingResolver.ReachTime(inf, target, C, airCatch: false), 9);
        // 加速が弱いほど遅い。
        Assert.True(FieldingResolver.ReachTime(of, target, C with { OutfielderRetrieveAccelMps2 = 5.0 }, airCatch: false)
                    > FieldingResolver.ReachTime(of, target, C, airCatch: false));
    }
}
