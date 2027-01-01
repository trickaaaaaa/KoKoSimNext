using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>二盗のカメラ（issue #3617）。捕手の送球からタッチまでを1つのカメラで追い、写すべき人と球が画面に入っている。結果は先にばれない。</summary>
    public class StealCameraViewTests
    {
        private const float Dt = 1f / 30f;

        private static DuelStageRig Rig()
        {
            var rig = new DuelStageRig(); if (!rig.Available) { rig.Dispose(); Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            rig.EnsureSize(320, 200); for (int i = 0; i < 4; i++) rig.Tick(Dt); return rig;
        }

        private static bool InView(Vector3 v, float margin = 0f) => v.z > 0f && v.x > -margin && v.x < 1f + margin && v.y > -margin && v.y < 1f + margin;

        [TestCase("steal-safe-lab")]
        [TestCase("steal-caught-lab")]
        [TestCase("steal-offline-out-lab")]
        [TestCase("steal-offline-out-runner-lab")]
        [TestCase("steal-offline-safe-lab")]
        [TestCase("steal-offline-safe-runner-lab")]
        [TestCase("steal-ontarget-out-lab")]
        public void Camera_KeepsTheThrowAndTheTagInView(string id)
        {
            var play = StealSlideViewTests.SlidePlay(id); var thrown = play.Ball.OfType<EndpointBallSegment>().Single(b => b.TagSeconds != null);
            float release = (float)thrown.T0, arrive = (float)thrown.T1; var bag = new Vector3(0f, 0f, 38.79f);
            using var rig = Rig(); rig.BeginFieldPlay(play, 0f);
            Assert.That(rig.StealCameraOnForTest, Is.True, id + ": 二盗のカメラになっていない");
            Assert.That(rig.HomeTagForTest(out _, out float touch, out _, out _), Is.True);
            bool threw = false, caught = false, tagged = false;
            for (float t = 0f; t < touch + 0.5f; t += Dt)
            {
                rig.Tick(Dt); rig.SetFieldTime(t);
                if (t >= release - 0.3f && t <= release) { var (head, toe) = rig.FielderViewForTest(FieldPosition.Catcher); Assert.That(InView(head) && InView(toe), Is.True, $"{id}: 投げる捕手が画面に入っていない（{t:F2}秒 頭{head} 足{toe}）"); threw = true; }
                if (t >= release && t <= arrive)
                {
                    var at = PlaybackEvaluator.BallAt(play, t); var v = rig.ViewportForTest(new Vector3((float)at.Value.X, (float)at.Value.H, (float)at.Value.Y));
                    Assert.That(InView(v), Is.True, $"{id}: 飛んでいる球が画面の外（{t:F2}秒 {v}）");
                }
                if (Mathf.Abs(t - arrive) < Dt) { var (head, toe) = rig.FielderViewForTest(FieldPosition.Shortstop); Assert.That(InView(head) && InView(toe) && InView(rig.ViewportForTest(bag)), Is.True, $"{id}: 捕る受け手と二塁が画面に入っていない（頭{head} 足{toe}）"); caught = true; }
                if (t >= touch && t <= touch + 0.4f)
                {
                    var (head, _) = rig.FielderViewForTest(FieldPosition.Shortstop); var (rHead, rToe) = rig.RunnerViewForTest(0);
                    Assert.That(InView(head) && InView(rHead) && InView(rToe) && InView(rig.ViewportForTest(bag)), Is.True, $"{id}: タッチのとき、受け手・走者・二塁がそろって写っていない（{t:F2}秒）"); tagged = true;
                }
            }
            Assert.That(threw && caught && tagged, Is.True, "前提: 3つの場面を見た");
        }

        /// <summary>走者が着くまでのカメラは、アウトでもセーフでも同じ（先に結果が分からない）。</summary>
        [TestCase("steal-offline-out-lab")]
        [TestCase("steal-offline-safe-runner-lab")]
        public void Camera_DoesNotGiveTheCallAway(string id)
        {
            var play = StealSlideViewTests.SlidePlay(id); var run = play.Runners[0].Segs.Last(s => s.Slide);
            var flip = play with { Runners = play.Runners.Select(r => r with { Segs = r.Segs.Select(s => s.Slide ? s with { OutAtEnd = !s.OutAtEnd } : s).ToArray() }).ToArray() };
            var a = Poses(play, (float)run.T1); var b = Poses(flip, (float)run.T1);
            Assert.That(a.Length, Is.GreaterThan(30));
            for (int i = 0; i < a.Length; i++) Assert.That((a[i] - b[i]).magnitude, Is.LessThan(0.01f), $"{id}: {i * Dt:F2}秒のカメラが、結果で違う");
        }

        private static Vector4[] Poses(PlaybackPlay play, float until)
        {
            using var rig = Rig(); rig.BeginFieldPlay(play, 0f); var list = new System.Collections.Generic.List<Vector4>();
            for (float t = 0f; t < until; t += Dt) { rig.Tick(Dt); rig.SetFieldTime(t); list.Add(rig.StealCameraPoseForTest); }
            return list.ToArray();
        }

        /// <summary>三盗・重盗・打球のプレーは、いつものカメラのまま。</summary>
        [TestCase("steal-third-safe-lab")]
        [TestCase("double-steal-safe-lab")]
        [TestCase("third-slide-safe-lab")]
        public void OtherPlays_KeepTheUsualCamera(string id)
        {
            var play = StealSlideViewTests.SlidePlay(id); Assert.That(DuelStageRig.IsSoloStealOfSecond(play), Is.False);
            using var rig = Rig(); rig.BeginFieldPlay(play, 0f); Assert.That(rig.StealCameraOnForTest, Is.False);
        }

        /// <summary>場面が終わると、よけていた打者は元の場所へ、写していなかった塁審は次のプレーで戻る。</summary>
        [Test]
        public void AfterThePlay_BatterAndUmpireAreBack()
        {
            using var rig = Rig(); float x = rig.BatterXForTest;
            rig.BeginFieldPlay(StealSlideViewTests.SlidePlay("steal-caught-lab"), 0f);
            for (float t = 0f; t < 1f; t += Dt) { rig.Tick(Dt); rig.SetFieldTime(t); }
            Assert.That(Mathf.Abs(rig.BatterXForTest), Is.GreaterThan(Mathf.Abs(x) + 0.3f), "前提: 打者がよけている"); Assert.That(rig.SecondUmpireShownForTest, Is.False, "前提: 塁審を写していない");
            rig.EndFieldPlay(); Assert.That(rig.BatterXForTest, Is.EqualTo(x).Within(0.001f));
            rig.BeginFieldPlay(StealSlideViewTests.SlidePlay("third-slide-safe-lab"), 0f); rig.Tick(Dt); rig.SetFieldTime(0.1f);
            Assert.That(rig.SecondUmpireShownForTest, Is.True, "次のプレーで二塁塁審が消えたまま");
        }
    }
}
