using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using KokoSim.Unity.Debugging;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 余裕で本塁へ還る場面の見え方（オーナー決定 2026-12-31・設計書12 §3.7.3）。走者は本塁を踏んで駆け抜け、捕手と体が重ならない。
    /// アップにはならない。測る順番は本番と同じ（姿勢を進めてから置く）。
    /// </summary>
    public class HomeEasySafeViewTests
    {
        private const float Dt = 1f / 30f;

        [TestCase("home-easy-cut-lab")]
        [TestCase("home-easy-late-lab")]
        public void Runner_CrossesThePlate_WithoutRunningIntoTheCatcher(string id)
        {
            Assert.That(DebugScenarios.Catalog.TryGet(id, out var def), Is.True, id + " が無い");
            var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
            var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
            while (prog.PlayLog.Count == 0 && prog.AdvancePitch() == AdvancePitchResult.Pitch) { }
            var play = PlayTimelineAdapter.ToPlaybackPlay(prog.PlayLog[0].Timeline);
            Assert.That(play.HomeEasySafe, Is.True, "前提: 余裕のセーフ");
            float homeAt = -1f; string who = null;
            foreach (var r in play.Runners) foreach (var s in r.Segs)
                if (Mathf.Abs((float)s.To.X) + Mathf.Abs((float)s.To.Y) < 0.5f && s.T1 > homeAt) { homeAt = (float)s.T1; who = r.Label; }

            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48); for (int i = 0; i < 4; i++) rig.Tick(Dt);
            rig.BeginFieldPlay(play, 0f);
            float near = float.MaxValue, nearAt = 0f, step = 0f, stepAt = 0f, plate = float.MaxValue; bool closeUp = false; Vector3 last = default, end = default;
            for (float t = homeAt - 1.2f; t < homeAt + 1.2f; t += Dt)
            {
                rig.Tick(Dt); rig.SetFieldTime(t); closeUp |= rig.HomePlayCloseUp;
                var run = rig.RunnerHipsForTest(who); var cat = rig.FielderHipsForTest(FieldPosition.Catcher);
                float d = new Vector2(run.x - cat.x, run.z - cat.z).magnitude; if (d < near) { near = d; nearAt = t; }
                if (last != default) { float m = new Vector2(run.x - last.x, run.z - last.z).magnitude; if (m > step) { step = m; stepAt = t; } }
                plate = Mathf.Min(plate, new Vector2(run.x, run.z).magnitude); last = end = run;
            }
            TestContext.WriteLine($"{id}: 走者と捕手の最短 {near:F2}m（{nearAt - homeAt:+0.00;-0.00}秒）・1コマの動き 最大{step * 100f:F0}cm（{stepAt - homeAt:+0.00;-0.00}秒）・本塁に最も近づいた {plate:F2}m・1.2秒後 ({end.x:F1}, {end.z:F1})");
            Assert.That(near, Is.GreaterThan(0.75f), "走者と捕手の体が重なっている");
            Assert.That(plate, Is.LessThan(0.6f), "本塁の上を通っていない");
            Assert.That(new Vector2(end.x, end.z).magnitude, Is.GreaterThan(2.5f), "本塁の上で止まっている");
            Assert.That(end.x > 0f && end.z < 0f, Is.True, "駆け抜ける向きが違う");
            Assert.That(step, Is.LessThan(0.45f), "走者が1コマで跳んでいる");
            Assert.That(closeUp, Is.False, "余裕のセーフなのに、アップになった");
        }
    }
}
