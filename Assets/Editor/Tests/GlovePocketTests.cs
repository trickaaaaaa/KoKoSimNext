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
    /// 守備ビューで捕った球が、グラブ・ミットのくぼみに収まって見えること（issue #3441）。旧は手の中心に置いていて、
    /// 手首寄りの革の上に球が乗って見えた。球の置き場所の値でなく、**描かれているグラブのメッシュと球の重なり**で見る。
    /// 素体・収録の無い端末では組めないので Ignore する。
    /// </summary>
    public class GlovePocketTests
    {
        private const float Dt = 1f / 60f;
        private const float BallRadiusM = 0.037f;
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

        private static BallSegment Roll(double t0, double t1, TimelinePoint to)
            => new BallSegment { Kind = BallSegmentKind.Roll, T0 = t0, T1 = t1, From = new TimelinePoint(0, 0), To = to };

        private static BallSegment Fly(double t1, double apex, TimelinePoint to)
            => new BallSegment { Kind = BallSegmentKind.Flight, T0 = 0.0, T1 = t1, From = new TimelinePoint(0, 0), To = to, ApexHeightM = apex, LaunchHeightM = 1.0 };

        private static BallSegment Throw(double t0, TimelinePoint from, TimelinePoint to, FieldPosition who, FieldPosition receiver)
        {
            double dx = to.X - from.X, dz = to.Z - from.Z;
            return new BallSegment
            {
                Kind = BallSegmentKind.Throw, T0 = t0, T1 = t0 + System.Math.Sqrt(dx * dx + dz * dz) / 30.0,
                From = from, To = to, FromRole = who, ToRole = receiver,
            };
        }

        /// <summary>捕る人が先に落下点・受ける所へ着いて待つ、短いプレー。</summary>
        private static PlaybackPlay Play(List<BallSegment> ball, Dictionary<FieldPosition, TimelinePoint> at)
        {
            double end = ball[ball.Count - 1].T1;
            return PlayTimelineAdapter.ToPlaybackPlay(new PlayTimeline
            {
                Ball = ball, FielderStarts = at, Result = "テスト", Duration = end + 3.0, ResolvedAt = end,
            });
        }

        private static readonly TimelinePoint Third = new TimelinePoint(-17, 24), Home = new TimelinePoint(0.3, 0.6),
            Center = new TimelinePoint(3, 82), FoulFly = new TimelinePoint(5, -4);

        private static IEnumerable<TestCaseData> Catches()
        {
            foreach (var left in new[] { false, true })
            {
                string h = left ? "_L" : "_R";
                yield return new TestCaseData(FieldPosition.ThirdBase, left, Play(
                    new List<BallSegment> { Roll(0.0, 2.0, Third), Throw(3.2, Third, First, FieldPosition.ThirdBase, FieldPosition.FirstBase) },
                    new Dictionary<FieldPosition, TimelinePoint> { [FieldPosition.ThirdBase] = Third, [FieldPosition.FirstBase] = First })).SetName("三塁手のゴロ" + h);
                yield return new TestCaseData(FieldPosition.FirstBase, left, Play(
                    new List<BallSegment> { Roll(0.0, 1.6, Third), Throw(2.4, Third, First, FieldPosition.ThirdBase, FieldPosition.FirstBase) },
                    new Dictionary<FieldPosition, TimelinePoint> { [FieldPosition.ThirdBase] = Third, [FieldPosition.FirstBase] = First })).SetName("一塁手の受け" + h);
                yield return new TestCaseData(FieldPosition.CenterField, left, Play(
                    new List<BallSegment> { Fly(4.2, 22, Center) },
                    new Dictionary<FieldPosition, TimelinePoint> { [FieldPosition.CenterField] = Center })).SetName("中堅手のフライ" + h);
            }
            yield return new TestCaseData(FieldPosition.Catcher, false, Play(
                new List<BallSegment> { Fly(3.6, 16, FoulFly) },
                new Dictionary<FieldPosition, TimelinePoint> { [FieldPosition.Catcher] = FoulFly })).SetName("捕手のファウルフライ");
            yield return new TestCaseData(FieldPosition.Catcher, false, Play(
                new List<BallSegment> { Roll(0.0, 1.6, Third), Throw(2.4, Third, Home, FieldPosition.ThirdBase, FieldPosition.Catcher) },
                new Dictionary<FieldPosition, TimelinePoint> { [FieldPosition.ThirdBase] = Third, [FieldPosition.Catcher] = Home })).SetName("捕手への本塁送球");
        }

        [TestCaseSource(nameof(Catches))]
        public void HeldBall_SitsInThePocket_AndNeverJumps(FieldPosition who, bool left, PlaybackPlay play)
        {
            if (left) _rig.SetFielderHandedness(new[] { who });
            _rig.BeginFieldPlay(play, 0f);
            float tc = -1f, fire = float.PositiveInfinity;
            foreach (var c in _rig.CatchPlanForTest()) if (c.Pos == who) tc = c.TCatch;
            Assert.That(tc, Is.GreaterThan(0f), "前提: 捕球の予定が組まれた");
            foreach (var th in _rig.ThrowPlanForTest())
                if (th.From == who) fire = th.TFire;
            var glove = _rig.GlovePropForTest(who);
            Assert.That(glove, Is.Not.Null, "前提: グラブを付けている");
            var verts = glove.GetComponent<MeshFilter>().sharedMesh.vertices;

            float nearMin = 9f, nearMax = 0f, lowest = 9f, side = 0f, jump = 0f, jumpAt = 0f;
            float flying = 0f, heldBig = 0f;
            Vector3 prev = default;
            bool have = false;
            float until = Mathf.Min(tc + 1.6f, fire + 0.25f);   // 投げる手へ移り終わるまで。その後は腕の振りで、手がグラブから速く離れる
            for (float t = 0f; t < until; t += Dt)
            {
                _rig.Tick(Dt);           // ゲームと同じ順（体を進めてから、球を置く）
                _rig.SetFieldTime(t);
                if (t < tc) { if (t > tc - 0.3f) flying = Mathf.Max(flying, _rig.BallDrawnDiameterForTest); continue; }
                var ball = _rig.BallWorldPointForTest();
                var local = glove.InverseTransformPoint(ball);
                if (t > tc + 0.08f && t < fire - Dt)
                {
                    heldBig = Mathf.Max(heldBig, _rig.BallDrawnDiameterForTest);
                    float near = 9f;
                    foreach (var v in verts) near = Mathf.Min(near, (v - local).sqrMagnitude);
                    near = Mathf.Sqrt(near);
                    nearMin = Mathf.Min(nearMin, near); nearMax = Mathf.Max(nearMax, near);
                    lowest = Mathf.Min(lowest, local.y); side = Mathf.Max(side, Mathf.Abs(local.x));
                }
                // 球の動きは、グラブ（体と一緒に動く）から見て測る＝走っている野手でも、持ち替えの跳びだけが残る
                if (have && (local - prev).magnitude > jump) { jump = (local - prev).magnitude; jumpAt = t - tc; }
                prev = local; have = true;
            }
            TestContext.WriteLine($"捕球 {tc:F2}s 投げ始め {fire:F2}s／革までの近さ {nearMin * 1000:F0}〜{nearMax * 1000:F0}mm 指の向きの低さ {lowest * 1000:F0}mm 横 {side * 1000:F0}mm／球 飛ぶ{flying * 100f:F1}cm 持つ{heldBig * 100f:F1}cm／1コマの跳び {jump:F2}m（捕球の {jumpAt:+0.00;-0.00}s）");
            Assert.That(lowest, Is.GreaterThan(-0.03f), "球がグラブの手首寄りにある");
            Assert.That(side, Is.LessThan(0.05f), "球がグラブの横へ外れている");
            Assert.That(nearMax, Is.LessThan(BallRadiusM + 0.012f), "球が革から浮いている");
            Assert.That(flying, Is.GreaterThan(BallRadiusM * 2f * 1.2f), "前提: 小さい画面なので、飛んでいる球は見やすく拡大されている");
            Assert.That(heldBig, Is.EqualTo(BallRadiusM * 2f).Within(0.001f), "持っている球が実寸（7.4cm）でない");
            Assert.That(jump, Is.LessThan(0.10f), "持っている球が1コマで跳んだ");
        }
    }
}
