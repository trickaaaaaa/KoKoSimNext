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

        /// <summary>
        /// 続けて還る場面では、先に還った走者が本塁を空ける（2人目が際どくてアップになっても、余裕でも）。残っていると、捕手・2人目と体が重なる。
        /// </summary>
        [TestCase("score-each-close-lab", true)]
        [TestCase("score-each-two-run-lab", false)]
        public void EarlierRunner_LeavesThePlate_BeforeTheNextOneArrives(string id, bool closeUpExpected)
        {
            var play = FirstPlay(id);
            var home = HomeArrivals(play); Assert.That(home.Count, Is.EqualTo(2), "前提: 2人が還る");
            var (firstAt, first) = home[0]; var (nextAt, next) = home[1];
            using var rig = Rig(); rig.BeginFieldPlay(play, 0f);
            float toNext = float.MaxValue, toCatcher = float.MaxValue, toPitcher = float.MaxValue; bool closeUp = false;
            for (float t = 0f; t < nextAt + 1.0f; t += Dt)
            {
                rig.Tick(Dt); rig.SetFieldTime(t); closeUp |= rig.HomePlayCloseUp;
                if (t < nextAt - 0.8f) continue;
                Vector3 a = rig.RunnerHipsForTest(first), b = rig.RunnerHipsForTest(next), c = rig.FielderHipsForTest(FieldPosition.Catcher);
                toNext = Mathf.Min(toNext, new Vector2(a.x - b.x, a.z - b.z).magnitude); toCatcher = Mathf.Min(toCatcher, new Vector2(a.x - c.x, a.z - c.z).magnitude);
                var p = rig.FielderHipsForTest(FieldPosition.Pitcher); if (rig.HomePlayCloseUp) toPitcher = Mathf.Min(toPitcher, Mathf.Abs(a.x - p.x));   // アップは本塁の正面から＝左右の離れ
            }
            TestContext.WriteLine($"{id}: 先の走者と2人目 {toNext:F2}m・捕手 {toCatcher:F2}m・カバーの投手（左右） {toPitcher:F2}m・アップ {closeUp}");
            Assert.That(firstAt, Is.LessThan(nextAt - 1f));
            Assert.That(closeUp, Is.EqualTo(closeUpExpected), "前提: アップになる場面か");
            Assert.That(toNext, Is.GreaterThan(1.2f), "先に還った走者が、2人目と重なっている");
            Assert.That(toCatcher, Is.GreaterThan(1.2f), "先に還った走者が、捕手と重なっている");
            Assert.That(toPitcher, Is.GreaterThan(1.5f), "先に還った走者が、カバーの投手と重なって見える");
        }

        /// <summary>サヨナラの輪の中心は、駆け抜ける走者でも、その時刻に本塁へ着いた走者になる（#3587 で、余裕の生還だと見つからなくなっていた）。</summary>
        [TestCase("home-easy-late-lab")]
        [TestCase("home-easy-cut-lab")]
        [TestCase("score-each-two-run-lab")]
        [TestCase("score-each-close-lab")]
        public void WalkoffWinner_IsTheRunnerWhoTouchedHomeThen(string id)
        {
            var play = FirstPlay(id); using var rig = Rig(); rig.BeginFieldPlay(play, 0f);
            foreach (var (at, who) in HomeArrivals(play)) Assert.That(rig.WalkoffWinnerForTest(at), Is.EqualTo(who), $"{at:F2}秒に還った走者が中心にならない");
        }

        private static DuelStageRig Rig()
        {
            var rig = new DuelStageRig();
            if (!rig.Available) { rig.Dispose(); Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            rig.EnsureSize(64, 48); for (int i = 0; i < 4; i++) rig.Tick(Dt); return rig;
        }

        private static PlaybackPlay FirstPlay(string id)
        {
            Assert.That(DebugScenarios.Catalog.TryGet(id, out var def), Is.True, id + " が無い");
            var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
            var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
            while (prog.PlayLog.Count == 0 && prog.AdvancePitch() == AdvancePitchResult.Pitch) { }
            return PlayTimelineAdapter.ToPlaybackPlay(prog.PlayLog[0].Timeline);
        }

        /// <summary>生きて本塁に着く走者を、着く順に。</summary>
        private static System.Collections.Generic.List<(float At, string Who)> HomeArrivals(PlaybackPlay play)
        {
            var list = new System.Collections.Generic.List<(float At, string Who)>();
            foreach (var r in play.Runners) foreach (var s in r.Segs)
                if (Mathf.Abs((float)s.To.X) + Mathf.Abs((float)s.To.Y) < 0.5f && !s.OutAtEnd && !PlaybackDisplaySync.IsStationaryLeg(s)) list.Add(((float)s.T1, r.Label));
            list.Sort((a, b) => a.At.CompareTo(b.At)); return list;
        }
    }
}
