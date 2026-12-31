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
    }
}
