using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 落下点に入って待つフライを、頭の上で両手で捕る（<c>DuelStageRig.UnderFly.cs</c>）。
    /// 旧はライナーと同じ、横へ踏み込んで片腕を伸ばす形だった（オーナー指摘 2026-12-28）。
    /// 素体・収録の無い端末では組めないので Ignore する。
    /// </summary>
    public class UnderFlyCatchTests
    {
        private const FieldPosition Cf = FieldPosition.CenterField;
        private const float Dt = 1f / 60f;
        private DuelStageRig _rig;

        [SetUp]
        public void BuildRig()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available)
            {
                _rig.Dispose();
                _rig = null;
                Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            }
            _rig.EnsureSize(320, 180);
            for (int i = 0; i < 24; i++) _rig.Tick(1f / DuelStageRig.PoseFps);
        }

        [TearDown]
        public void DisposeRig()
        {
            _rig?.Dispose();
            _rig = null;
        }

        /// <summary>中堅への飛球1本。野手は落下の <paramref name="wait"/> 秒前に着いて待つ（負なら間に合わず走りながら捕る）。</summary>
        private static PlaybackPlay Fly(double apexM, double flightS, double lat, double depth, double wait,
            double throwAfter = 0, bool drop = false)
        {
            const double t0 = 0.85;
            double land = t0 + flightS;
            var to = new TimelinePoint(lat, 80 - depth);
            var ball = new List<BallSegment>
            {
                new BallSegment
                {
                    Kind = BallSegmentKind.Flight, T0 = t0, T1 = land, From = new TimelinePoint(0, 0), To = to,
                    ApexHeightM = apexM, LaunchHeightM = 1.0,
                },
            };
            if (throwAfter > 0)
                ball.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Throw, T0 = land + throwAfter, T1 = land + throwAfter + 1.6,
                    From = to, To = new TimelinePoint(0, 38.8), FromRole = Cf, ToRole = FieldPosition.SecondBase,
                });
            var tl = new PlayTimeline
            {
                Ball = ball,
                Moves = new List<FielderMove>
                {
                    new FielderMove { Role = Cf, T0 = 0.5, T1 = land - wait, To = to, Task = FielderTask.FieldBall },
                },
                FielderStarts = new Dictionary<FieldPosition, TimelinePoint> { [Cf] = new TimelinePoint(0, 80) },
                Result = "テスト", Duration = land + 5, ResolvedAt = land + 5, CatchMarginSeconds = 1.0,
            };
            var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
            return drop ? play with { Fumbled = true, OutfieldFumbleAt = land } : play;
        }

        /// <summary>高いフライ（降下角 約45度）・中くらい（約30度）・浅め（約23度）を、よくある「着いて0.5秒後に落ちてくる」形と長く待つ形で。</summary>
        private static IEnumerable<TestCaseData> WaitingFlies()
        {
            foreach (var left in new[] { false, true })
            foreach (var (name, apex, s) in new[] { ("high", 22.0, 4.2), ("mid", 11.0, 3.2), ("shallow", 8.5, 2.9) })
            foreach (var (lat, depth, wait) in new[] { (6.0, 6.0, 0.5), (-8.0, -6.0, 0.5), (4.0, -2.0, 1.6) })
                yield return new TestCaseData(apex, s, lat, depth, wait, left).SetName($"{name}_{(left ? "L" : "R")}_lat{lat}_depth{depth}_wait{wait}");
        }

        [TestCaseSource(nameof(WaitingFlies))]
        public void WaitingFly_IsCaughtOverhead_WithoutSliding(double apex, double flightS, double lat, double depth, double wait, bool left)
        {
            if (left) _rig.SetFielderHandedness(new[] { Cf });
            _rig.BeginFieldPlay(Fly(apex, flightS, lat, depth, wait), 0f);
            var plan = _rig.UnderFlyPlanForTest();
            Assert.That(plan.Length, Is.EqualTo(1), "待って捕るフライが、頭の上で捕る予定になっていない");
            var p = plan[0];

            Vector2 bodyPrev = default, bodySet = default;
            bool haveBody = false, haveSet = false;
            var handPrev = Vector3.zero;
            bool haveHand = false;
            float handStep = 0f, slide = 0f, runMax = 0f, gloveOverHead = float.NaN;
            for (float t = 0f; t < p.TCatch + 1.5f; t += Dt)
            {
                _rig.SetFieldTime(t);
                _rig.Tick(Dt);
                var body = _rig.FielderFeetForTest(Cf).Body;
                if (haveBody) runMax = Mathf.Max(runMax, (body - bodyPrev).magnitude / Dt);
                bodyPrev = body; haveBody = true;
                // 着いた後は、捕って下ろすまで一歩も滑らない
                if (t > p.ShiftFull + 0.05f)
                {
                    if (!haveSet) { bodySet = body; haveSet = true; }
                    slide = Mathf.Max(slide, (body - bodySet).magnitude);
                }
                var h = _rig.FielderHandsForTest(Cf);
                if (t > p.TStart && haveHand) handStep = Mathf.Max(handStep, (h.Glove - handPrev).magnitude);
                handPrev = h.Glove; haveHand = true;
                if (t < p.TCatch) gloveOverHead = h.Glove.y - h.Head.y;
            }
            var err = _rig.CatchGloveErrForTest();
            TestContext.WriteLine($"グラブ−頭={gloveOverHead:F2}m 滑り={slide:F3}m 最高速={runMax:F1}m/s 手の1コマ={handStep:F2}m グラブ誤差={(err.Length > 0 ? err[0] : -1f):F3}m 寄せ={p.Shift.magnitude:F2}m");
            Assert.That(gloveOverHead, Is.GreaterThan(0.15f), "捕る瞬間、グラブが頭の上に無い");
            Assert.That(slide, Is.LessThan(0.03f), "落下点に着いた後、立ったまま体が滑っている");
            Assert.That(runMax, Is.LessThan(9.5f), "体を寄せるぶんで、人の全力疾走より速く動いている");
            Assert.That(handStep, Is.LessThan(0.55f), "グラブの手が1コマで跳んだ（つなぎが切れている）");
            Assert.That(err.Length, Is.GreaterThan(0));
            Assert.That(err[0], Is.InRange(0f, 0.10f), "捕球直前のグラブが球の通り道に無い（捕った瞬間に球が飛び移る）");
        }

        /// <summary>浅いライナーと、走りながら捕る球は従来の収録のまま。</summary>
        [TestCase(3.0, 2.0, 0.5, TestName = "Liner_KeepsTheReachingClip")]
        [TestCase(22.0, 4.2, 0.0, TestName = "CatchOnTheRun_KeepsTheRunningClip")]
        public void OtherFlies_AreNotCaughtOverhead(double apex, double flightS, double wait)
        {
            _rig.BeginFieldPlay(Fly(apex, flightS, 6, 12, wait), 0f);
            Assert.That(_rig.CatchPlanForTest().Length, Is.GreaterThan(0), "前提: 捕球の予定が組めている");
            Assert.That(_rig.UnderFlyPlanForTest(), Is.Empty);
        }

        /// <summary>落とすフライも同じ構えで待つ（構えが違うと、落とす前に落球と分かる）。落とした後は次の動きへ移れる。</summary>
        [Test]
        public void DroppedFly_WaitsInTheSamePose()
        {
            _rig.BeginFieldPlay(Fly(22, 4.2, 6, 6, 0.5), 0f);
            var caught = _rig.UnderFlyPlanForTest();
            _rig.EndFieldPlay();
            _rig.BeginFieldPlay(Fly(22, 4.2, 6, 6, 0.5, drop: true), 0f);
            var dropped = _rig.UnderFlyPlanForTest();
            Assert.That(caught.Length, Is.EqualTo(1));
            Assert.That(dropped.Length, Is.EqualTo(1), "落球だけ構えが違う");
            Assert.That(dropped[0].Kind, Is.EqualTo("Drop"), "前提: 落球として組めている");
            Assert.That(dropped[0].TStart, Is.EqualTo(caught[0].TStart).Within(1e-3f));
            Assert.That(dropped[0].TCatch, Is.EqualTo(caught[0].TCatch).Within(1e-3f));
        }

        /// <summary>捕ってすぐ投げるとき、頭の上の両手から投げる構えへ1コマで切り替わらない。球は投げる瞬間まで手にある。</summary>
        [TestCase(1.0, false)]
        [TestCase(1.0, true)]
        [TestCase(0.6, false)]
        public void CatchThenThrow_LowersTheHandsGradually(double throwAfter, bool left)
        {
            if (left) _rig.SetFielderHandedness(new[] { Cf });
            var play = Fly(22, 4.2, 6, 6, 0.5, throwAfter);
            _rig.BeginFieldPlay(play, 0f);
            var p = _rig.UnderFlyPlanForTest()[0];
            float release = (float)(0.85 + 4.2 + throwAfter), step = 0f;
            Vector3 prev = default;
            bool have = false, held = true;
            for (float t = 0f; t < release - 0.25f; t += Dt)   // 振りかぶって腕を振る区間は速いので外す
            {
                _rig.SetFieldTime(t);
                _rig.Tick(Dt);
                if (t < p.TCatch) continue;
                var g = _rig.FielderHandsForTest(Cf).Glove;
                if (have) step = Mathf.Max(step, (g - prev).magnitude);
                prev = g; have = true;
                if (t > p.TCatch + Dt) held &= _rig.BallHeldForTest();
            }
            TestContext.WriteLine($"捕ってから振りかぶりまでの、グラブの手の1コマの最大={step:F2}m");
            Assert.That(step, Is.LessThan(0.45f), "頭の上から投げる構えへ、手が1コマで跳んだ");
            Assert.That(held, Is.True, "投げる前に球が手から離れた");
        }
    }
}
