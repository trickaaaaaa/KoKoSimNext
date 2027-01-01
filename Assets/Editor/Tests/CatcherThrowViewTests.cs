using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 盗塁を刺す捕手の送球の見え方。体のひねりが抜けると、二塁へ投げるのにグラブの腕が三塁を指す
    /// （本塁のタッチのあとの送球で、オーナーが「投げ出しが三塁方向になってる」と指摘したのと同じ崩れ）。
    /// </summary>
    public class CatcherThrowViewTests
    {
        [TestCase(StealTarget.Second, TestName = "二塁へ投げるとき、グラブの側の肩が二塁を向く")]
        [TestCase(StealTarget.Third, TestName = "三塁へ投げるとき、グラブの側の肩が三塁を向く")]
        public void WindUp_PointsTheGloveSideAtTheBase(StealTarget target)
        {
            var c = new BaserunningCoefficients();
            var play = PlayTimelineAdapter.ToPlaybackPlay(TimelineBuilder.BuildSteal(
                new Player { Speed = 80, Steal = 75 }, new Player { Position = FieldPosition.Catcher, ArmStrength = 60 },
                StealResult.CaughtStealing, c, new FieldGeometry(), target));
            float release = float.NaN;
            foreach (var b in play.Ball) if (b is EndpointBallSegment { Kind: BallSegmentKind.Throw } s) { release = (float)s.T0; break; }
            var dir = target == StealTarget.Second ? new Vector2(0f, 1f) : new Vector2(-1f, 1f).normalized;

            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48); for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            Assert.That(rig.TryBeginDuelThrow(play, out float fire), Is.True, "捕手の送球が組めない");
            float handoff = rig.DuelThrowHandoffAt, worst = 0f, last = float.NaN, jump = float.NaN; bool field = false; int seen = 0;
            const float dt = 1f / 60f;
            for (float t = fire; t < release; t += dt)
            {
                rig.Tick(dt); bool cut = !field && t >= handoff;
                if (cut) { field = true; rig.EndDuelThrow(); rig.BeginFieldPlay(play, t); }
                if (field) rig.SetFieldTime(t); else rig.StepDuelThrow(t);
                float yaw = rig.HomeTagHipsYawForTest(out _);
                if (cut) jump = Mathf.Abs(Mathf.DeltaAngle(last, yaw)); last = yaw;
                if (t > fire + (release - fire) * 0.45f && t < release - 0.15f) { seen++; worst = Mathf.Max(worst, Vector2.Angle(rig.HomeTagShoulderLineForTest(), dir)); }
            }
            Assert.That(seen, Is.GreaterThan(3), "振りかぶりのコマが足りない");
            Assert.That(worst, Is.LessThan(60f), $"振りかぶりの間、グラブの側の肩が投げる先から{worst:F0}度それている");
            Assert.That(jump, Is.LessThan(15f), $"対決ビューから守備の画面へ移る所で、体が{jump:F0}度回っている");
            TestContext.WriteLine($"肩のずれ {worst:F0}度・画面が替わる所の回り {jump:F0}度・コマ {seen}");
        }

        /// <summary>
        /// 捕ったらすぐトップを作って投げる（オーナー「取ったらすぐ腕をトップに持って行って送球して欲しい」・2027-01-02）。
        /// 以前は、立ち上がり切ってから腕を横へ伸ばして回していたので、離すまでの8割の所でようやくトップだった。
        /// </summary>
        [TestCase(StealTarget.Second, 30, TestName = "二塁への素早い送球（守備の苦手な捕手）")]
        [TestCase(StealTarget.Second, 60, TestName = "二塁への素早い送球")]
        [TestCase(StealTarget.Second, 95, TestName = "二塁への素早い送球（守備の名手）")]
        [TestCase(StealTarget.Third, 60, TestName = "三塁への素早い送球")]
        public void QuickThrow_ReachesTheTopEarly_StayingLow_WithPlantedFeet(StealTarget target, int fielding)
        {
            var play = PlayTimelineAdapter.ToPlaybackPlay(TimelineBuilder.BuildSteal(
                new Player { Speed = 80, Steal = 75 }, new Player { Position = FieldPosition.Catcher, Fielding = fielding, ArmStrength = 60 },
                StealResult.Safe, new BaserunningCoefficients(), new FieldGeometry(), target));
            float release = float.NaN;
            foreach (var b in play.Ball) if (b is EndpointBallSegment { Kind: BallSegmentKind.Throw } s) { release = (float)s.T0; break; }
            var dir = target == StealTarget.Second ? new Vector3(0f, 0f, 1f) : new Vector3(-1f, 0f, 1f).normalized;

            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48); for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.CalledStrike, new DuelPitchFlight(0f, 0.75f, 0f, 0.75f, 0.47f, 0.3f, 0f, 135f));
            const float dt = 1f / 60f; for (float k = 0f; k < 0.47f; k += dt) rig.Tick(dt);
            Assert.That(rig.TryBeginDuelThrow(play, out float fire), Is.True, "捕手の送球が組めない");
            float handoff = rig.DuelThrowHandoffAt, top = float.NaN, low = 0f, high = 0f, pivotSlide = 0f, strideSlide = 0f, hipsStep = 0f, ballStep = 0f, ballInMitt = 0f; bool field = false;
            Vector3 pivot = default, stride = default, hips = rig.CatcherBoneForTest(HumanBodyBones.Hips), ball = default; bool hasPivot = false, hasStride = false, hasBall = false;
            for (float t = fire; t < release; t += dt)
            {
                rig.Tick(dt); if (!field && t >= handoff) { field = true; rig.EndDuelThrow(); rig.BeginFieldPlay(play, t); }
                if (field) rig.SetFieldTime(t); else rig.StepDuelThrow(t);
                float u = (t - fire) / (release - fire); Vector3 B(HumanBodyBones b) => rig.CatcherBoneForTest(b);
                var hand = B(HumanBodyBones.RightHand) - B(HumanBodyBones.RightUpperArm);
                if (float.IsNaN(top) && hand.y > 0.15f && Vector3.Dot(hand, dir) < -0.1f) top = u;   // 手が肩より上で、投げる先と反対の側
                float head = B(HumanBodyBones.Head).y; if (u > 0.25f && u < 0.6f) low = Mathf.Max(low, head); high = Mathf.Max(high, head);
                if (u > 0.4f && u < 0.82f) { var f = B(HumanBodyBones.RightFoot); if (!hasPivot) { hasPivot = true; pivot = f; } pivotSlide = Mathf.Max(pivotSlide, Vector3.Distance(pivot, f)); }
                if (u > 0.82f) { var f = B(HumanBodyBones.LeftFoot); if (!hasStride) { hasStride = true; stride = f; } strideSlide = Mathf.Max(strideSlide, Vector3.Distance(stride, f)); }
                var h = B(HumanBodyBones.Hips); hipsStep = Mathf.Max(hipsStep, Vector3.Distance(h, hips)); hips = h;
                var at = rig.StageRoot.InverseTransformPoint(rig.BallWorldPointForTest()); if (u < 0.2f) ballInMitt = Mathf.Max(ballInMitt, Vector3.Distance(at, rig.CatcherMittPocketForTest));
                if (hasBall && u < 0.85f) ballStep = Mathf.Max(ballStep, Vector3.Distance(at, ball)); ball = at; hasBall = true;
            }
            Assert.That(top, Is.LessThan(0.65f), "球を持った手が耳の後ろへ来るのが遅い（離すまでの割合）");
            Assert.That(high - low, Is.GreaterThan(0.06f), "トップを作る前に立ち上がり切っている");
            Assert.That(pivotSlide, Is.LessThan(0.03f), "踏みかえた軸足が滑っている"); Assert.That(strideSlide, Is.LessThan(0.03f), "踏み出した足が滑っている");
            Assert.That(hipsStep, Is.LessThan(0.13f), "体が1コマで跳んでいる（対決ビューから守備の画面へ替わる所も含む）");
            Assert.That(ballInMitt, Is.LessThan(0.03f), "握り替える前に、球がミットから出ている"); Assert.That(ballStep, Is.LessThan(0.2f), "球が1コマで跳んでいる");
            TestContext.WriteLine($"トップ {top:F2}・頭の高さの余り {(high - low) * 100f:F0}cm・軸足の滑り {pivotSlide * 100f:F1}cm・踏み出した足の滑り {strideSlide * 100f:F1}cm・腰の1コマ {hipsStep * 100f:F0}cm・球の1コマ {ballStep * 100f:F0}cm");
        }
    }
}
