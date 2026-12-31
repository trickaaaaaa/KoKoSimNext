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
    /// 一塁手が送球を受ける絵（<c>DuelStageRig.FirstBaseStretch.cs</c>）。後ろ足をベースに置いて伸びて捕り、
    /// 1歩で止まる。旧はベースをまたいで捕り、捕った直後に投球前のしゃがんだ構えへ1コマで戻っていた
    /// （オーナー指摘 2026-12-28）。素体・収録の無い端末では組めないので Ignore する。
    /// </summary>
    public class FirstBaseStretchTests
    {
        private const float Dt = 1f / 60f;
        private static readonly TimelinePoint First = new TimelinePoint(19.4, 19.4);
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

        private static TimelinePoint Fielder(FieldPosition p) => p switch
        {
            FieldPosition.ThirdBase => new TimelinePoint(-17, 24),
            FieldPosition.Shortstop => new TimelinePoint(-9, 36),
            FieldPosition.SecondBase => new TimelinePoint(9, 36),
            FieldPosition.Catcher => new TimelinePoint(2, 3),
            _ => new TimelinePoint(1, 17),
        };

        private const double Release = 3.0;

        /// <summary>内野ゴロを捕った野手が一塁へ投げ、打者走者がアウトになる。</summary>
        /// <param name="wait">一塁手がベースに着いてから送球が届くまで[s]。</param>
        /// <param name="runnerTo">塁に残る走者の行き先（無ければ null）。</param>
        /// <param name="scatterV">送球の上下の逸れ[m]（0＝きれいな送球）。</param>
        private static PlaybackPlay Grounder(FieldPosition who, double wait = 1.2, TimelinePoint? runnerTo = null, double scatterV = 0,
            bool batterRuns = true, double afterMove = 0, bool fromBuntCharge = false)
        {
            var from = Fielder(who);
            double dx = from.X - First.X, dz = from.Z - First.Z, len = System.Math.Sqrt(dx * dx + dz * dz);
            var recv = new TimelinePoint(First.X + dx / len * 0.4, First.Z + dz / len * 0.4);   // engine の一塁カバーの立ち位置
            double arrive = Release + len / 30.0;
            var moves = new List<FielderMove>
            {
                new FielderMove { Role = who, T0 = 0.3, T1 = 2.0, To = from, Task = FielderTask.FieldBall },
                new FielderMove { Role = FieldPosition.FirstBase, T0 = 0.4, T1 = arrive - wait, To = recv, Task = FielderTask.CoverBase },
            };
            if (afterMove > 0)
                moves.Add(new FielderMove { Role = FieldPosition.FirstBase, T0 = arrive + 0.2, T1 = arrive + 1.2, To = new TimelinePoint(recv.X - afterMove, recv.Z), Task = FielderTask.CoverBase });
            var runners = new List<RunnerLeg>();
            if (batterRuns)
                runners.Add(new RunnerLeg { Label = "打", T0 = 0.0, T1 = arrive + 0.3, From = new TimelinePoint(0, 0), To = First, OutAtEnd = true, Force = true });
            else
                runners.Add(new RunnerLeg { Label = "走一", T0 = Release, T1 = arrive + 0.1, From = new TimelinePoint(17, 21), To = First, OutAtEnd = true });
            if (runnerTo.HasValue)
                runners.Add(new RunnerLeg { Label = "走二", T0 = 0.0, T1 = arrive, From = new TimelinePoint(0, 38.8), To = runnerTo.Value, OutAtEnd = false });
            var tl = new PlayTimeline
            {
                Ball = new List<BallSegment>
                {
                    new BallSegment { Kind = BallSegmentKind.Roll, T0 = 0.0, T1 = 2.0, From = new TimelinePoint(0, 0), To = from },
                    new BallSegment
                    {
                        Kind = BallSegmentKind.Throw, T0 = Release, T1 = arrive, From = from, To = recv, FromRole = who, ToRole = FieldPosition.FirstBase,
                        ThrowScatter = scatterV != 0 ? new KokoSim.Engine.Match.Fielding.ThrowScatterModel.Scatter(0, scatterV * 100) : null,
                    },
                },
                Moves = moves,
                Runners = runners,
                FielderStarts = new Dictionary<FieldPosition, TimelinePoint>
                {
                    [who] = new TimelinePoint(from.X - 1, from.Z + 2), [FieldPosition.FirstBase] = fromBuntCharge ? new TimelinePoint(11.3, 14.6) : new TimelinePoint(16, 27),
                },
                Result = "テスト", Duration = arrive + 4, ResolvedAt = afterMove > 0 ? arrive + 2 : arrive,
            };
            return PlayTimelineAdapter.ToPlaybackPlay(tl);
        }

        private static IEnumerable<TestCaseData> Throws()
        {
            foreach (var left in new[] { false, true })
            foreach (var who in new[] { FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.SecondBase, FieldPosition.Pitcher, FieldPosition.Catcher })
            foreach (var wait in new[] { 1.3, 0.4 })   // 0.4＝着いてすぐ届く（実試合の4件に1件）
                yield return new TestCaseData(who, wait, left).SetName($"{who}_{(left ? "L" : "R")}_wait{wait}");
        }

        /// <summary>
        /// バントに備えて前へ出た一塁手は、塁へ戻るのが送球とほぼ同時になる。着いてから捕るまでの0.1秒で足をベースへ合わせていたので、
        /// 体が1コマで最大87cm 動いていた（issue #3536）。本番と同じ順（姿勢を進めてから置く）で測る。
        /// </summary>
        [TestCase(FieldPosition.ThirdBase, false)]
        [TestCase(FieldPosition.ThirdBase, true)]
        [TestCase(FieldPosition.Pitcher, false)]
        [TestCase(FieldPosition.Catcher, false)]
        public void ArrivingJustInTime_StretchesWithoutJumping(FieldPosition who, bool left)
        {
            if (left) _rig.SetFielderHandedness(new[] { FieldPosition.FirstBase });
            var play = Grounder(who, wait: 0.10, fromBuntCharge: true);
            _rig.BeginFieldPlay(play, 0.9f);
            const float dt = 1f / 30f;
            float worst = 0f, worstAt = 0f, footAtCatch = float.NaN; Vector3? a = null, b = null;
            for (float t = 0.9f; t < (float)play.Dur; t += dt)
            {
                _rig.Tick(dt); _rig.SetFieldTime(t);
                var h = _rig.FielderHipsForTest(FieldPosition.FirstBase);
                if (a.HasValue && b.HasValue) { float j = (h - 2f * b.Value + a.Value).magnitude; if (j > worst) { worst = j; worstAt = t; } }
                a = b; b = h;
                var p = _rig.FirstBaseStretchForTest();
                Assert.That(p.On && p.Lock, Is.True, "伸びて受ける形になっていない");
                if (float.IsNaN(footAtCatch) && t >= p.TCatch) footAtCatch = p.BackFootToBagM;
            }
            TestContext.WriteLine($"腰の1コマの跳び {worst * 100f:F0}cm（{worstAt:F2}秒）・捕る瞬間の後ろ足とベース {footAtCatch * 100f:F0}cm");
            Assert.That(worst, Is.LessThan(0.30f), $"{worstAt:F2}秒に体が1コマで{worst * 100f:F0}cm 跳んだ");
            Assert.That(footAtCatch, Is.LessThan(0.10f), "捕る瞬間に後ろ足がベースから離れている");
        }

        [TestCaseSource(nameof(Throws))]
        public void Receives_WithTheBackFootOnTheBag_AndSettlesAfterOneStep(FieldPosition who, double wait, bool left)
        {
            if (left) _rig.SetFielderHandedness(new[] { FieldPosition.FirstBase });
            _rig.SetFieldOutsBefore(0);
            _rig.BeginFieldPlay(Grounder(who, wait), 0f);
            var plan = _rig.FirstBaseStretchForTest();
            Assert.That(plan.On && plan.Lock, Is.True, "一塁手の受けが、足をベースに置く形になっていない");
            Assert.That(plan.Ready, Is.False, "前提: 塁に走者は残らない");

            float footAtCatch = -1f, footWaiting = 0f, bodyStep = 0f, handStep = 0f, hipsAtCatch = 0f, hipsAfter = 0f, lineAtCatch = 0f;
            Vector2 bodyPrev = default, atCatch = default, at09 = default, end = default;
            var handPrev = Vector3.zero;
            bool have = false, crouched = false, held = true;
            for (float t = 0f; t < plan.TCatch + 1.5f; t += Dt)
            {
                _rig.SetFieldTime(t);
                _rig.Tick(Dt);
                var p = _rig.FirstBaseStretchForTest();
                var hand = _rig.FielderHandsForTest(FieldPosition.FirstBase).Glove;
                float since = t - plan.TCatch;
                if (have && since > -0.8f)
                {
                    bodyStep = Mathf.Max(bodyStep, (p.Body - bodyPrev).magnitude);
                    if (since > 0.02f) handStep = Mathf.Max(handStep, (hand - handPrev).magnitude);
                }
                bodyPrev = p.Body; handPrev = hand; have = true;
                if (wait > 1f && t > plan.Arrive + 0.4f && since < 0f) footWaiting = Mathf.Max(footWaiting, p.BackFootToBagM);
                if (since < 0f) { footAtCatch = p.BackFootToBagM; hipsAtCatch = p.HipsM; atCatch = p.Body; lineAtCatch = (p.Body.y - p.Body.x) * 0.7071f; }
                if (since > 0.05f)
                {
                    crouched |= p.Clip == DuelStageRig.InfielderIdleClipName;
                    held &= _rig.BallHeldForTest();
                }
                if (since <= 0.9f) at09 = p.Body;
                end = p.Body; hipsAfter = p.HipsM;
            }
            var err = _rig.CatchGloveErrForTest();
            float gloveErr = err[err.Length - 1];
            TestContext.WriteLine($"後ろ足: 待つ間 {footWaiting:F2}m 捕る瞬間 {footAtCatch:F2}m／塁線から {lineAtCatch:F2}m／捕った後に進む {(end - atCatch).magnitude:F2}m（0.9秒より後 {(end - at09).magnitude:F2}m）／体の1コマ {bodyStep:F2}m 手の1コマ {handStep:F2}m／腰 {hipsAtCatch:F2}→{hipsAfter:F2}m／グラブ誤差 {gloveErr:F3}m");
            Assert.That(footWaiting, Is.LessThan(0.10f), "待っている間、後ろ足がベースから離れている");
            Assert.That(footAtCatch, Is.LessThan(0.10f), "捕る瞬間、後ろ足がベースに着いていない");
            // 捕手からの送球は塁線の上を通るので、体も線に寄る
            Assert.That(lineAtCatch, Is.GreaterThan(who == FieldPosition.Catcher ? 0.25f : 0.6f), "体が塁線（走者の通り道）に残っている");
            Assert.That(gloveErr, Is.InRange(0f, 0.10f), "捕球直前のグラブが球の通り道に無い");
            Assert.That(crouched, Is.False, "捕った後、投球前のしゃがんだ構えへ戻った");
            Assert.That(hipsAfter, Is.GreaterThan(hipsAtCatch + 0.12f), "捕った後、体が起きていない");
            Assert.That((end - atCatch).magnitude, Is.InRange(0.05f, 0.9f), "捕った後に進むのは1歩だけ");
            Assert.That((end - at09).magnitude, Is.LessThan(0.20f), "1歩で止まらずに歩き続けている");
            Assert.That(bodyStep, Is.LessThan(0.35f), "体が1コマで跳んだ");
            Assert.That(handStep, Is.LessThan(0.50f), "グラブの手が1コマで跳んだ");
            Assert.That(held, Is.True, "捕った球が手から離れた");
            Assert.That(_rig.FirstBaseStretchForTest().Clip, Does.Contain("Catched_Type04"), "走者がいないのに、投げる構えのまま止まった（オーナー指摘 2026-12-28）");
        }

        /// <summary>塁に走者が残るときは、先頭の走者へグラブ側の肩を向けて、投げられる形で止まる。3アウト目なら力を抜く。</summary>
        [TestCase(-19.4, 19.4, 0, false, true)]
        [TestCase(0, 38.8, 0, false, true)]
        [TestCase(-19.4, 19.4, 0, true, true)]
        [TestCase(-19.4, 19.4, 2, false, false)]
        public void WithARunnerLeft_StopsReadyToThrow(double x, double z, int outsBefore, bool left, bool ready)
        {
            if (left) _rig.SetFielderHandedness(new[] { FieldPosition.FirstBase });
            _rig.SetFieldOutsBefore(outsBefore);
            _rig.BeginFieldPlay(Grounder(FieldPosition.Shortstop, runnerTo: new TimelinePoint(x, z)), 0f);
            var plan = _rig.FirstBaseStretchForTest();
            Assert.That(plan.Ready, Is.EqualTo(ready));
            for (float t = 0f; t < plan.TCatch + 1.4f; t += Dt) { _rig.SetFieldTime(t); _rig.Tick(Dt); }
            var p = _rig.FirstBaseStretchForTest();
            Assert.That(p.Clip, Is.Not.EqualTo(DuelStageRig.InfielderIdleClipName), "投球前の構えへ戻った");
            Assert.That(p.Clip, Does.Contain(ready ? "Catching_TypeL" : "Catched_Type04"), ready ? "投げられる形で止まっていない" : "3アウト目なのに投げる構えで止まった");
            if (!ready) return;
            float runnerAz = Mathf.Atan2((float)x - p.Body.x, (float)z - p.Body.y) * Mathf.Rad2Deg;
            float shoulderAz = p.YawDeg + (left ? 90f : -90f);   // グラブ側の肩
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(shoulderAz, runnerAz)), Is.LessThan(12f), "グラブ側の肩が走者へ向いていない");
        }

        /// <summary>高く外れた送球は足を離して捕るが、捕った後にしゃがんだ構えへは戻らない。</summary>
        [Test]
        public void HighThrow_LeavesTheBag_ButDoesNotCrouchAfterwards()
        {
            _rig.SetFieldOutsBefore(0);
            _rig.BeginFieldPlay(Grounder(FieldPosition.Shortstop, scatterV: 0.7), 0f);
            var plan = _rig.FirstBaseStretchForTest();
            Assert.That(plan.On, Is.True);
            Assert.That(plan.Lock, Is.False, "前提: 届かない高さの送球");
            for (float t = 0f; t < plan.TCatch + 1.5f; t += Dt)
            {
                _rig.SetFieldTime(t);
                _rig.Tick(Dt);
                if (t > plan.TCatch + 0.05f)
                    Assert.That(_rig.FirstBaseStretchForTest().Clip, Is.Not.EqualTo(DuelStageRig.InfielderIdleClipName), $"捕って {t - plan.TCatch:F2} 秒後に投球前の構えへ戻った");
            }
        }

        /// <summary>走者を刺す送球（打者走者がいない）と、捕った後に一塁手が動く場面は対象外。</summary>
        [Test]
        public void PickoffAndMovingAfterTheCatch_AreLeftAlone()
        {
            _rig.BeginFieldPlay(Grounder(FieldPosition.Pitcher, batterRuns: false), 0f);
            Assert.That(_rig.FirstBaseStretchForTest().On, Is.False, "けん制の受けまで伸びて捕る形になった");
            _rig.EndFieldPlay();
            _rig.BeginFieldPlay(Grounder(FieldPosition.Shortstop, afterMove: 3), 0f);
            Assert.That(_rig.FirstBaseStretchForTest().On, Is.False, "捕った後に動く一塁手を、その場に留めてしまう");
        }
    }
}
