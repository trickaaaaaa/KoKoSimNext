using System.Collections.Generic;
using KokoSim.Engine.Core;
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
    /// バントの本塁まわりの見え方（issue #3537）。スクイズの本塁アウトは、ほかの本塁のクロスプレーと同じ芝居とカメラで見せ、
    /// 走者は倒れたまま捕手と重ならない。
    /// 測る順番は本番と同じ（姿勢を進めてから置く。逆にすると、画面に出ない途中の姿勢を拾う）。
    /// </summary>
    public class BuntHomePlayViewTests
    {
        private static readonly BaserunningCoefficients C = new BaserunningCoefficients();
        private static readonly FieldGeometry Field = new FieldGeometry();
        private const float Dt = 1f / 30f;

        private static DuelStageRig Rig()
        {
            var rig = new DuelStageRig();
            if (!rig.Available) { rig.Dispose(); Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            rig.EnsureSize(64, 48); for (int i = 0; i < 4; i++) rig.Tick(Dt); return rig;
        }

        private static PlaybackPlay Squeeze(double x, double z, double fieldedAt)
        {
            var runner = new Player { Name = "三塁走者", Speed = 45, Baserunning = 45 };
            var fielding = new BuntResolver.BuntFielding(FieldPosition.Pitcher,
                new HomePlaySituation(new Vector3D(x, 0, z), fieldedAt, C.BuntFielderThrowSpeedMps), 4.0, -8.0);
            return PlayTimelineAdapter.ToPlaybackPlay(TimelineBuilder.BuildBunt(new Player { Name = "打者", Speed = 60, Bunt = 70 }, Field.StandardAlignment(),
                BuntResult.ForceOutAtHome, null, null, runner, null, null, null, C, Field, isSqueeze: true, fielding: fielding, homeThrow: true));
        }

        [TestCase(-4.0, 8.0, 1.2, TestName = "三塁側へ転がったスクイズ")]
        [TestCase(1.0, 10.0, 1.3, TestName = "投手の正面のスクイズ")]
        [TestCase(5.0, 8.0, 1.2, TestName = "一塁側へ転がったスクイズ")]
        public void SqueezeOut_IsShownLikeTheOtherPlaysAtThePlate(double x, double z, double fieldedAt)
        {
            var play = Squeeze(x, z, fieldedAt); float outAt = -1f;
            foreach (var r in play.Runners) foreach (var s in r.Segs) if (s.OutAtEnd) outAt = (float)s.T1;
            using var rig = Rig(); rig.BeginFieldPlay(play, 0.9f);
            Assert.That(rig.HomeTagForTest(out float tCatch, out _, out _, out bool isOut), Is.True, "本塁のクロスプレーとして扱われていない");
            Assert.That(isOut, Is.True);
            float step = 0f, stepAt = 0f, near = float.MaxValue, high = 0f; bool closeUp = false; Vector3 last = default; int after = 0;
            for (float t = 0.9f; t < (float)play.Dur; t += Dt)
            {
                rig.Tick(Dt); rig.SetFieldTime(t); closeUp |= rig.HomePlayCloseUp;
                rig.HomeTagHipsYawForTest(out var hips);
                if (t > tCatch - 0.6f && last != default) { float d = new Vector2(hips.x - last.x, hips.z - last.z).magnitude; if (d > step) { step = d; stepAt = t; } }
                last = hips;
                if (t < outAt + 0.3f) continue;
                var run = rig.RunnerHipsForTest("走3"); after++;
                near = Mathf.Min(near, new Vector2(run.x - hips.x, run.z - hips.z).magnitude); high = Mathf.Max(high, run.y);
            }
            TestContext.WriteLine($"捕手の1コマの動き {step * 100f:F0}cm（{stepAt:F2}秒）・アウトの後の走者と捕手 {near:F2}m・走者の腰の高さ {high:F2}m・コマ {after}");
            Assert.That(closeUp, Is.True, "本塁のアップに切り替わっていない");
            Assert.That(step, Is.LessThan(0.30f), $"{stepAt:F2}秒に捕手が1コマで{step:F2}m 跳んだ");
            Assert.That(after, Is.GreaterThan(5));
            Assert.That(near, Is.GreaterThan(0.45f), "アウトになった走者と捕手の体が重なっている");
            Assert.That(high, Is.LessThan(0.60f), "滑り込んでアウトになった走者が、その場で立ち上がっている");
        }
    }
}
