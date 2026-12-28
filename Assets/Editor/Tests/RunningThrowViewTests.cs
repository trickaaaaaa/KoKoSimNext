using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 走りながら一塁へ投げる守備ビュー（issue #3288）。engine が印を付けたプレーだけ通り道を作り直し、
    /// 捕る・投げる・一塁に着く時刻は engine の値のまま・体の位置は飛ばない。姿勢は人の脚で出せる範囲
    /// （足の開きは脚の長さの1.35倍以下・重心の沈みは自由落下より遅い）。
    /// </summary>
    public class RunningThrowViewTests
    {
        private static readonly FieldGeometry Field = new FieldGeometry();

        /// <summary>engine で解いた「走りながら一塁へ投げてアウト」の再生データ（三塁手・遊撃手それぞれ）。</summary>
        /// <param name="bare">素手でつかむ場面（issue #3291）か、グラブで捕る場面か。</param>
        /// <param name="skill">守備力（高いほど捕ってから投げるまでが短い）。</param>
        private static IEnumerable<PlaybackPlay> RunningThrowPlays(FieldPosition who, int max, bool bare = false, int skill = 80)
        {
            var effect = new AbilityEffectCoefficients();
            var coeff = new FieldingCoefficients { ErrorBaseProb = 0, ThrowErrorBaseProb = 0, IrregularBounceProb = 0 };
            // 素手の動きは、設定（いまは8m/s未満）より広い条件の打球で確かめる＝頻度の調整で確かめる場面が減らない
            if (bare) coeff = coeff with { BareHandMaxBallSpeedMps = 14.0 };
            var fielders = new List<Fielder>();
            foreach (var f in Field.StandardAlignment())
                fielders.Add(f with { Attributes = new Player { Name = "x", Position = f.Position, Fielding = skill }.ToFielder(effect) });
            int found = 0;
            for (double ev = 6; ev <= 26 && found < max; ev += 1)
            for (double bearing = -40; bearing <= -10 && found < max; bearing += 3)
            {
                var ball = new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = -6, BearingDeg = bearing };
                var play = FieldingResolver.ResolveDetailed(ball, Field, new Aerodynamics(), BatterAttributes.LeagueAverage,
                    fielders, coeff, new Xoshiro256Random(1));
                if (!play.RunningThrow || play.BareHand != bare || play.FielderRole != who || play.Result != BattedBallResult.Out) continue;
                var tl = TimelineBuilder.BuildBattedBall(play, fielders, Field, null, false, TimelineBuilder.DescribeResult(play));
                var pb = PlayTimelineAdapter.ToPlaybackPlay(tl);
                if (pb.RunningThrowBy != who) continue;
                found++;
                yield return pb;
            }
        }

        private static EndpointBallSegment FirstThrow(PlaybackPlay p)
            => p.Ball.OfType<EndpointBallSegment>().First(b => b.Kind == BallSegmentKind.Throw);

        private static EndpointBallSegment CatchRoll(PlaybackPlay p)
        {
            EndpointBallSegment roll = null;
            foreach (var b in p.Ball.OfType<EndpointBallSegment>())
            {
                if (b.Kind == BallSegmentKind.Throw) break;
                if (b.Kind == BallSegmentKind.Roll || b.Kind == BallSegmentKind.Bounce) roll = b;
            }
            return roll;
        }

        [TestCase(FieldPosition.ThirdBase)]
        [TestCase(FieldPosition.Shortstop)]
        public void Path_KeepsEngineTimes_AndBodyDoesNotJump(FieldPosition who)
        {
            int n = 0;
            foreach (var before in RunningThrowPlays(who, 6))
            {
                var after = RunningThrowPath.Apply(before, out var plan);
                Assert.That(plan.Active, Is.True, "印の付いたプレーなのに作り直していない");
                Assert.That(plan.Who, Is.EqualTo(who));
                var r0 = CatchRoll(before);
                var t0 = FirstThrow(before);
                var t1 = FirstThrow(after);
                // 捕る・投げる・一塁に着く時刻は engine のまま
                Assert.That(CatchRoll(after).T1, Is.EqualTo(r0.T1).Within(1e-9));
                Assert.That(t1.T0, Is.EqualTo(t0.T0).Within(1e-9));
                Assert.That(t1.T1, Is.EqualTo(t0.T1).Within(1e-9));
                Assert.That(plan.TCatch, Is.EqualTo((float)r0.T1).Within(1e-4f));
                Assert.That(plan.TRelease, Is.EqualTo((float)t0.T0).Within(1e-4f));
                // 捕る瞬間は engine の捕球点にいる
                var cb = PlaybackEvaluator.FielderAt(before, who, r0.T1).Pos;
                var ca = PlaybackEvaluator.FielderAt(after, who, r0.T1).Pos;
                Assert.That(Mathf.Sqrt((float)((cb.X - ca.X) * (cb.X - ca.X) + (cb.Y - ca.Y) * (cb.Y - ca.Y))), Is.LessThan(0.05f),
                    "捕る瞬間の体が engine の捕球点からずれている");
                // 投げる位置＝送球の出発点（捕球点から進んだ所）
                var rel = PlaybackEvaluator.FielderAt(after, who, t0.T0).Pos;
                var from = t1.At(0);
                Assert.That(Mathf.Sqrt((float)((rel.X - from.X) * (rel.X - from.X) + (rel.Y - from.Y) * (rel.Y - from.Y))), Is.LessThan(0.05f),
                    "送球の出発点が絵の投げる位置と違う");
                Assert.That(plan.MovedM, Is.GreaterThan(0.3f), "捕ってから投げるまでに進んでいない（その場で投げている）");
                // 体の位置が飛ばない（1/60秒ごとの速さが人の全力疾走を超えない）
                const double dt = 1.0 / 60.0;
                var prev = PlaybackEvaluator.FielderAt(after, who, 0).Pos;
                for (double t = dt; t < plan.TEnd + 0.5; t += dt)
                {
                    var p = PlaybackEvaluator.FielderAt(after, who, t).Pos;
                    double v = System.Math.Sqrt((p.X - prev.X) * (p.X - prev.X) + (p.Y - prev.Y) * (p.Y - prev.Y)) / dt;
                    Assert.That(v, Is.LessThan(10.5), $"t={t:F2} で体が {v:F1} m/s で動いた（飛んでいる）");
                    prev = p;
                }
                n++;
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(2), $"確かめた場面が {n} 件しかない（探す条件が外れている）");
        }

        [Test]
        public void Path_NotMarked_IsUnchanged()
        {
            var marked = RunningThrowPlays(FieldPosition.Shortstop, 1).First();
            var plain = marked with { RunningThrowBy = null };
            var after = RunningThrowPath.Apply(plain, out var plan);
            Assert.That(plan.Active, Is.False);
            Assert.That(after, Is.SameAs(plain));
        }

        [TestCase(FieldPosition.ThirdBase, false, false)]
        [TestCase(FieldPosition.Shortstop, false, false)]
        [TestCase(FieldPosition.Shortstop, true, false)]
        [TestCase(FieldPosition.ThirdBase, false, true)]
        [TestCase(FieldPosition.Shortstop, false, true)]
        [TestCase(FieldPosition.Shortstop, true, true)]
        public void Pose_FeetAndSinkStayHuman_AroundTheCatch(FieldPosition who, bool leftThrower, bool bare)
        {
            var rig = new DuelStageRig();
            try
            {
                if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                rig.EnsureSize(320, 180);
                float step = 1f / DuelStageRig.PoseFps;
                for (int i = 0; i < 24; i++) rig.Tick(step);
                if (leftThrower) rig.SetFielderHandedness(new[] { who });   // 左投げ（鏡映）でも同じ

                int checkedPlays = 0;
                foreach (var pb in RunningThrowPlays(who, 2, bare))
                {
                    rig.BeginFieldPlay(pb, 0f);
                    Assert.That(rig.RunningThrowPlanForTest(out var w, out float tc, out float tr), Is.True, "前提: 走りながら投げる予定が立っていない");
                    Assert.That(w, Is.EqualTo(who));
                    var samples = new List<(float t, float spread, float hips)>();
                    float dt = 1f / 60f;
                    float lastHips = float.NaN;
                    for (float t = 0f; t < tc + 0.6f; t += dt)
                    {
                        rig.SetFieldTime(t);
                        rig.Tick(dt);
                        // ポーズが進んだコマは、接地（足で高さを合わせる）が前のポーズのまま＝同じ時刻でもう一度置いてから測る
                        rig.SetFieldTime(t);
                        rig.Tick(0f);
                        if (t < tc - 0.8f || t > tc + 0.4f) continue;   // 沈みの起点（高い所）は窓の手前0.4秒まで探す
                        if (!rig.RunningThrowPoseForTest(out float spread, out float hips, out _)) continue;
                        if (hips == lastHips) continue;   // ポーズが進んだコマだけ（12fps）
                        lastHips = hips;
                        samples.Add((t, spread, hips));
                    }
                    rig.EndFieldPlay();
                    Assert.That(samples.Count, Is.GreaterThanOrEqualTo(10), $"前提: 捕る前後の姿勢が {samples.Count} コマしか採れない");

                    var maxSpread = samples.Where(s => s.t >= tc - 0.4f).Max(s => s.spread);
                    Assert.That(maxSpread, Is.LessThanOrEqualTo(1.35f),
                        $"{who}: 足の開きが脚の長さの {maxSpread:F2} 倍（1.35倍まで）");
                    // 重心（腰）の沈みは自由落下より遅い: 直前0.4秒のいちばん高い所から、½gt² より速く沈まない
                    for (int j = 0; j < samples.Count; j++)
                    {
                        if (samples[j].t < tc - 0.4f) continue;
                        int peak = j;
                        for (int i = 0; i < j; i++)
                            if (samples[j].t - samples[i].t <= 0.4f && samples[i].hips > samples[peak].hips) peak = i;
                        float drop = samples[peak].hips - samples[j].hips;
                        float span = samples[j].t - samples[peak].t;
                        float free = 0.5f * 9.81f * span * span;
                        Assert.That(drop, Is.LessThanOrEqualTo(free + 0.015f),
                            $"{who}: t={samples[j].t:F2} で腰が {span:F2}秒に {drop * 100f:F0}cm 沈んだ（自由落下 {free * 100f:F0}cm より速い）"
                            + $"・捕る {tc:F2}s・腰の高さ " + string.Join(" ", samples.Where(s => Mathf.Abs(s.t - samples[j].t) < 0.35f)
                                .Select(s => $"{s.t:F2}:{s.hips:F3}")));
                    }
                    checkedPlays++;
                }
                Assert.That(checkedPlays, Is.GreaterThanOrEqualTo(1), "確かめた場面が無い");
            }
            finally
            {
                rig.Dispose();
            }
        }

        /// <summary>
        /// 捕った低い姿勢のまま投げ、起き上がるのは投げた後（オーナー指摘 2026-12-28）。腰も上体も1コマ（12fps）で跳ばない。
        /// 直す前は、捕った次の1コマで直立し（腰 +7cm・上体 60度）、投げて止まる所でも腰が1コマで11cm上がっていた。
        /// </summary>
        [TestCase(FieldPosition.ThirdBase, false, false)]
        [TestCase(FieldPosition.Shortstop, false, false)]
        [TestCase(FieldPosition.Shortstop, true, false)]
        [TestCase(FieldPosition.ThirdBase, false, true)]
        [TestCase(FieldPosition.Shortstop, false, true)]
        [TestCase(FieldPosition.Shortstop, true, true)]
        public void Pose_StaysLowThroughTheThrow_AndRisesGradually(FieldPosition who, bool leftThrower, bool bare)
        {
            var rig = new DuelStageRig();
            try
            {
                if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                rig.EnsureSize(320, 180);
                for (int i = 0; i < 24; i++) rig.Tick(1f / DuelStageRig.PoseFps);
                if (leftThrower) rig.SetFielderHandedness(new[] { who });

                int checkedPlays = 0;
                foreach (var pb in RunningThrowPlays(who, 2, bare))
                {
                    rig.BeginFieldPlay(pb, 0f);
                    Assert.That(rig.RunningThrowPlanForTest(out _, out float tc, out float tr), Is.True, "前提: 走りながら投げる予定が立っていない");
                    const float dt = 1f / 60f;
                    float lastHips = float.NaN, lastLean = 0f;
                    int poses = 0;
                    bool sawRelease = false;
                    for (float t = 0f; t < tr + 1.3f; t += dt)
                    {
                        rig.SetFieldTime(t);
                        rig.Tick(dt);
                        rig.SetFieldTime(t);
                        rig.Tick(0f);
                        if (t < tc) continue;
                        Assert.That(rig.RunningThrowPoseForTest(out _, out float hips, out float leg), Is.True);
                        Assert.That(rig.RunningThrowLeanForTest(out float lean), Is.True);
                        // 顔は投げる先（一塁）を向く: 球を拾って顔を上げた後、投げて少し流れるまで（オーナー指摘 2026-12-28・左投げで外れていた）
                        if (t > tc + (tr - tc) * 0.6f && t < tr + 0.4f)
                        {
                            Assert.That(rig.RunningThrowFaceErrorForTest(out float off), Is.True);
                            Assert.That(off, Is.LessThan(20f), $"{who}: 捕って {t - tc:F2}秒後、顔が投げる先から {off:F0}度 外れている");
                        }
                        if (hips == lastHips && lean == lastLean) continue;
                        if (!float.IsNaN(lastHips))
                        {
                            Assert.That(hips - lastHips, Is.LessThan(0.05f),
                                $"{who}: 捕って {t - tc:F2}秒後、腰が1コマで {(hips - lastHips) * 100f:F0}cm 上がった（急に起き上がっている）");
                            Assert.That(lastLean - lean, Is.LessThan(30f),
                                $"{who}: 捕って {t - tc:F2}秒後、上体が1コマで {lastLean - lean:F0}度 起きた（急に起き上がっている）");
                        }
                        if (!sawRelease && t >= tr - 1f / DuelStageRig.PoseFps)
                        {
                            sawRelease = true;
                            Assert.That(hips, Is.LessThan(leg * 0.92f), $"{who}: 投げる所で腰が高い（脚の {hips / leg:F2} 倍）＝低い姿勢のまま投げていない");
                            Assert.That(lean, Is.GreaterThan(25f), $"{who}: 投げる所で上体が起きている（前傾 {lean:F0}度）");
                        }
                        lastHips = hips;
                        lastLean = lean;
                        poses++;
                    }
                    rig.EndFieldPlay();
                    Assert.That(sawRelease, Is.True, "前提: 投げる所の姿勢を採れていない");
                    Assert.That(poses, Is.GreaterThanOrEqualTo(12), $"前提: 捕ってからの姿勢が {poses} コマしか採れない");
                    checkedPlays++;
                }
                Assert.That(checkedPlays, Is.GreaterThanOrEqualTo(1), "確かめた場面が無い");
            }
            finally
            {
                rig.Dispose();
            }
        }

        /// <summary>素手でつかむ場面の通り道（issue #3291）: 時刻は engine のまま、球が投げる手の側・少し前へ来る所を通る。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void BareHandPath_PassesBesideTheBall_OnTheThrowingSide(bool leftThrower)
        {
            int n = 0;
            foreach (var before in RunningThrowPlays(FieldPosition.Shortstop, 4, bare: true))
            {
                var after = RunningThrowPath.Apply(before, out var plan, leftThrower);
                Assert.That(plan.Active && plan.BareHand, Is.True, "素手の印の付いたプレーなのに素手の通り道でない");
                Assert.That(plan.TCatch, Is.EqualTo((float)CatchRoll(before).T1).Within(1e-4f));
                Assert.That(plan.TRelease, Is.EqualTo((float)FirstThrow(before).T0).Within(1e-4f));
                Assert.That(FirstThrow(after).T1, Is.EqualTo(FirstThrow(before).T1).Within(1e-9));
                var p0 = PlaybackEvaluator.FielderAt(after, FieldPosition.Shortstop, plan.TCatch - 0.05).Pos;
                var p1 = PlaybackEvaluator.FielderAt(after, FieldPosition.Shortstop, plan.TCatch).Pos;
                var d = new Vector2((float)(p1.X - p0.X), (float)(p1.Y - p0.Y)).normalized;
                var toBall = plan.BallAt - new Vector2((float)p1.X, (float)p1.Y);
                float ahead = Vector2.Dot(toBall, d), right = Vector2.Dot(toBall, new Vector2(d.y, -d.x));
                Assert.That(ahead, Is.EqualTo(RunningThrowPath.BareHandAheadM).Within(0.05f), "つかむ瞬間、球が体の前に無い");
                Assert.That(right, Is.EqualTo(leftThrower ? -RunningThrowPath.BareHandSideM : RunningThrowPath.BareHandSideM).Within(0.05f),
                    "つかむ瞬間、球が投げる手の側に無い");
                n++;
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(2), $"確かめた場面が {n} 件しかない");
        }

        /// <summary>
        /// 素手でつかむ動き（issue #3291・オーナーの指摘 2026-12-26）。守備力（捕ってから投げるまでの長さ）・利き手・場面が違っても、
        /// つかむ瞬間に手が球にあり、踏み込んだ足が体の前で支え、投げるまで球は手を離れない。
        /// </summary>
        [TestCase(FieldPosition.ThirdBase, false, 80)]
        [TestCase(FieldPosition.ThirdBase, false, 45)]
        [TestCase(FieldPosition.ThirdBase, false, 60)]
        [TestCase(FieldPosition.Shortstop, false, 55)]
        [TestCase(FieldPosition.Shortstop, false, 65)]
        [TestCase(FieldPosition.Shortstop, false, 99)]
        [TestCase(FieldPosition.Shortstop, true, 80)]
        [TestCase(FieldPosition.Shortstop, true, 45)]
        public void BareHand_GrabsWithTheHand_StandingOnTheFrontFoot(FieldPosition who, bool leftThrower, int skill)
        {
            var rig = new DuelStageRig();
            try
            {
                if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                rig.EnsureSize(320, 180);
                for (int i = 0; i < 24; i++) rig.Tick(1f / DuelStageRig.PoseFps);
                if (leftThrower) rig.SetFielderHandedness(new[] { who });
                int n = 0;
                foreach (var pb in RunningThrowPlays(who, 3, bare: true, skill: skill))
                {
                    rig.BeginFieldPlay(pb, 0f);
                    Assert.That(rig.RunningThrowPlanForTest(out _, out float tc, out float tr), Is.True, "前提: 走りながら投げる予定が立っていない");
                    var com = new List<(float t, float y)>();
                    void At(float t, float dt) { rig.Tick(dt); rig.SetFieldTime(t); }
                    // つかむ瞬間・投げる瞬間をちょうど踏む刻みで進める
                    float t0 = Mathf.Repeat(tc, 1f / 60f);
                    bool grabbed = false;
                    for (int i = 0; t0 + i / 60f < tr - 1e-3f; i++)
                    {
                        float t = t0 + i / 60f;
                        At(t, i == 0 ? t0 : 1f / 60f);
                        if (t < tc - 1e-3f) continue;
                        Assert.That(rig.BareHandPoseForTest(out float hand, out float knee, out _, out float comY, out float ahead), Is.True);
                        Assert.That(hand, Is.LessThan(0.03f), $"{who}/{skill}: つかんで {t - tc:F2}秒後、球が手から {hand * 100f:F0}cm 離れている");
                        if (!grabbed)
                        {
                            grabbed = true;
                            Assert.That(ahead, Is.GreaterThan(0.2f), $"{who}/{skill}: つかむ瞬間、踏み込む足が体の前 {ahead:F2}m（支えていない）");
                            // グラブの腕は横後ろへ軽く伸ばして垂らす（オーナー指摘 2026-12-28: 肘が折れてグラブが空を向いていた）
                            Assert.That(rig.BareHandGloveForTest(out float elbow, out float high), Is.True);
                            Assert.That(elbow, Is.GreaterThan(120f), $"{who}/{skill}: つかむ瞬間、グラブの腕の肘が {elbow:F0}度に折れている");
                            Assert.That(high, Is.LessThan(-0.05f), $"{who}/{skill}: つかむ瞬間、グラブが肩より {high * 100f:F0}cm 上（下に垂れていない）");
                        }
                        if (t - tc < 0.16f)
                            Assert.That(knee, Is.GreaterThanOrEqualTo(65f), $"{who}/{skill}: つかんで {t - tc:F2}秒後、支える膝が {knee:F0}度まで潰れた");
                        com.Add((t, comY));
                        rig.FielderClipForCapture(who, out var clip, out _, out _, out _);
                        Assert.That(clip, Does.Not.Contain("Back"), $"{who}/{skill}: つかんで {t - tc:F2}秒後、脚が後ろ走り");
                    }
                    Assert.That(grabbed, Is.True, "前提: つかむ瞬間を踏んでいない");
                    foreach (var a in com)
                        foreach (var b in com)
                            if (b.t > a.t && b.t - a.t <= 0.161f)
                                Assert.That(b.y - a.y, Is.LessThanOrEqualTo(0.20f), $"{who}/{skill}: {b.t - a.t:F2}秒で重心が {(b.y - a.y) * 100f:F0}cm 上がった");
                    // 投げる瞬間は反対の足が前（踏み込んだ足は体の後ろ）。1歩で投げる長さと3歩で投げる長さの境目（守備55〜65）も見る
                    rig.BareHandPoseForTest(out _, out _, out _, out _, out float back);
                    Assert.That(back, Is.LessThan(-0.15f), $"{who}/{skill}: 投げる瞬間、つかんだ足が後ろへ抜けていない（{back:F2}m）");
                    rig.EndFieldPlay();
                    n++;
                }
                Assert.That(n, Is.GreaterThanOrEqualTo(1), "確かめた場面が無い");
            }
            finally
            {
                rig.Dispose();
            }
        }

        /// <summary>
        /// 投げる瞬間、足は大きく前後に開いて着いている（issue #3291）。つかんでから投げるまでが1歩で足りる長さと3歩になる長さの
        /// 境目（守備55〜70）を、コマ（12fps）の刻みの始まりもずらして見る。走りの収録が1周するときのはみ出しを捨てたり、
        /// 歩数を毎コマ選び直したりすると、投げる瞬間に両足がそろう（195通り中24通りで起きた）。
        /// </summary>
        [TestCase(FieldPosition.ThirdBase)]
        [TestCase(FieldPosition.Shortstop)]
        public void BareHand_FeetLandOnTimeForTheThrow_AtAnyHoldLength(FieldPosition who)
        {
            var rig = new DuelStageRig();
            try
            {
                if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                rig.EnsureSize(64, 48);
                int n = 0;
                foreach (int skill in new[] { 55, 60, 65, 70 })
                foreach (var pb in RunningThrowPlays(who, 3, bare: true, skill: skill))
                foreach (float offset in new[] { 0f, 0.03f, 0.055f })
                {
                    rig.Tick(offset);
                    rig.BeginFieldPlay(pb, 0f);
                    Assert.That(rig.RunningThrowPlanForTest(out _, out float tc, out float tr), Is.True);
                    float t0 = Mathf.Repeat(tc, 1f / 30f);
                    for (int i = 0; t0 + i / 30f < tr - 1e-3f; i++)
                    {
                        rig.Tick(i == 0 ? t0 : 1f / 30f);
                        rig.SetFieldTime(t0 + i / 30f);
                    }
                    Assert.That(rig.RunningThrowPoseForTest(out float spread, out _, out _), Is.True);
                    Assert.That(rig.BareHandPoseForTest(out _, out _, out _, out _, out float back), Is.True);
                    string at = $"{who}/{skill}・つかんでから投げるまで {tr - tc:F2}秒・刻み {offset:F3}";
                    Assert.That(back, Is.LessThan(-0.22f), $"{at}: 投げる瞬間、つかんだ足が後ろに無い（{back:F2}m）");
                    Assert.That(spread, Is.GreaterThan(0.6f), $"{at}: 投げる瞬間、両足がそろっている（脚の {spread:F2} 倍）");
                    rig.EndFieldPlay();
                    n++;
                }
                Assert.That(n, Is.GreaterThanOrEqualTo(24), $"確かめた場面が {n} 件しかない");
            }
            finally
            {
                rig.Dispose();
            }
        }

        /// <summary>
        /// 捕ってから投げるまで、脚は前へ走る（issue #3291 で見つけた #3288 の不具合）。球の向きで走りの収録を選んでいたので、
        /// 自分の手の球を追って「後ろ走り」に替わっていた。守備力が低く、捕ってから投げるまでが長い野手ほど出た。
        /// </summary>
        [TestCase(FieldPosition.ThirdBase)]
        [TestCase(FieldPosition.Shortstop)]
        public void GloveVersion_LegsNeverRunBackwards_WhileHoldingTheBall(FieldPosition who)
        {
            var rig = new DuelStageRig();
            try
            {
                if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                rig.EnsureSize(64, 48);
                int n = 0;
                foreach (var pb in RunningThrowPlays(who, 5, bare: false, skill: 40))
                {
                    rig.BeginFieldPlay(pb, 0f);
                    Assert.That(rig.RunningThrowPlanForTest(out _, out float tc, out float tr), Is.True);
                    for (float t = 0f; t < tr; t += 1f / 30f)
                    {
                        rig.Tick(1f / 30f);
                        rig.SetFieldTime(t);
                        if (t < tc) continue;
                        rig.FielderClipForCapture(who, out var clip, out _, out _, out _);
                        Assert.That(clip, Does.Not.Contain("Back"), $"{who}: 捕って {t - tc:F2}秒後、脚が後ろ走り");
                    }
                    rig.EndFieldPlay();
                    n++;
                }
                Assert.That(n, Is.GreaterThanOrEqualTo(3), $"確かめた場面が {n} 件しかない");
            }
            finally
            {
                rig.Dispose();
            }
        }
    }
}
