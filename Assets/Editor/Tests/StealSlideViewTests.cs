using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Debugging;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>盗塁（issue #3608）と、打球で二塁・三塁へ進んで送球と競ったプレー（issue #3612）の滑り込みの見え方。
    /// セーフでもアウトでも滑り込み、受け手は捕ってからタッチに行く。</summary>
    public class StealSlideViewTests
    {
        [TestCase("steal-safe-lab", true, TestName = "二盗の成功")]
        [TestCase("steal-third-safe-lab", true, TestName = "三盗の成功")]
        [TestCase("steal-caught-lab", false, TestName = "二盗の失敗")]
        [TestCase("steal-offline-safe-lab", true, TestName = "送球が三塁側へそれた二盗・セーフ")]
        [TestCase("steal-offline-safe-runner-lab", true, TestName = "送球が一塁側へそれた二盗・セーフ")]
        [TestCase("steal-offline-out-lab", false, TestName = "送球が三塁側へそれた二盗・アウト")]
        [TestCase("steal-offline-out-runner-lab", false, TestName = "送球が一塁側へそれた二盗・アウト")]
        [TestCase("third-slide-safe-lab", true, TestName = "ヒットで三塁へ・セーフ")]
        [TestCase("third-slide-out-lab", false, TestName = "ヒットで三塁へ・アウト")]
        [TestCase("second-slide-safe-lab", true, TestName = "二塁打で二塁へ・セーフ")]
        public void RunnerSlides_AndTheReceiverTags(string id, bool safe)
        {
            var play = SlidePlay(id); var leg = play.Runners[0].Segs[play.Runners[0].Segs.Count - 1];
            foreach (var r in play.Runners) foreach (var s in r.Segs) if (s.Slide) leg = s;
            Assert.That(leg.Slide, Is.True, "前提: 滑り込むレッグがある"); Assert.That(leg.OutAtEnd, Is.EqualTo(!safe), "前提: 成否");
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48); for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            rig.BeginFieldPlay(play, 0f);

            float arrive = (float)leg.T1, tTag = -1f, tCatch = -1f, toeAtArrive = 0f, hipAtArrive = 0f, apart = float.MaxValue, step = 0f, last = float.NaN, hipAtEnd = 0f;
            string before = ""; const float dt = 1f / 60f;
            for (float t = 0f; t < arrive + 1.2f; t += dt)
            {
                rig.Tick(dt); rig.SetFieldTime(t);
                Assert.That(rig.StealSlideForTest(out var clip, out float toe, out float hip, out float a, out tTag, out tCatch), Is.True);
                if (t < arrive - 0.3f) before = clip;
                if (t <= arrive) { toeAtArrive = toe; hipAtArrive = hip; }
                if (t > arrive - 0.1f && t < arrive + 0.5f) apart = Mathf.Min(apart, a);
                if (t > arrive + 2f * dt && !float.IsNaN(last)) step = Mathf.Max(step, Mathf.Abs(hip - last));
                last = hip; hipAtEnd = hip;
            }
            Assert.That(before, Does.Contain("Base_Sliding"), id + ": ベースに着く0.3秒前に、滑り込みに入っていない");
            Assert.That(hipAtArrive, Is.GreaterThan(0.3f), $"{id}: 着いた時に腰がベースの上まで来ている（手前{hipAtArrive:F2}m）");
            Assert.That(apart, Is.GreaterThan(0.45f), $"{id}: 滑り込んだ走者と受け手の体が重なっている（{apart:F2}m）");
            Assert.That(tTag, Is.GreaterThan(0f), id + ": 受け手がタッチに行っていない");
            if (safe)
            {
                Assert.That(toeAtArrive, Is.LessThan(0.3f), $"{id}: セーフなのに、足先がベースに届いていない（手前{toeAtArrive:F2}m）");
                Assert.That(tTag, Is.GreaterThan(arrive), id + ": セーフなのに、走者が着く前に触っている");
                Assert.That(tTag, Is.GreaterThan(tCatch + 0.3f), id + ": 捕る形を見せずにタッチへ行っている");
                Assert.That(Mathf.Abs(hipAtEnd), Is.LessThan(0.35f), $"{id}: 立ち上がったあと、ベースの上にいない（{hipAtEnd:F2}m）");
                Assert.That(step, Is.LessThan(0.08f), $"{id}: 立ち上がるとき、体が1コマで{step:F2}m跳んでいる");
            }
            else Assert.That(tTag, Is.EqualTo(arrive).Within(0.3f), id + ": アウトの瞬間とタッチがずれている");
        }

        /// <summary>受け手は送球へ正対して捕り、触るまで1コマで跳ばない（issue #3617。本塁の捕手と同じ動き）。</summary>
        [TestCase("steal-offline-out-lab")]
        [TestCase("steal-offline-out-runner-lab")]
        [TestCase("steal-offline-safe-lab")]
        [TestCase("steal-offline-safe-runner-lab")]
        [TestCase("steal-ontarget-out-lab")]
        [TestCase("steal-third-safe-lab")]
        public void ReceiverFacesTheThrow_AndMovesSmoothlyToTheTag(string id)
        {
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48); for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            rig.BeginFieldPlay(SlidePlay(id), 0f);
            Assert.That(rig.HomeTagForTest(out float tCatch, out float tTouch, out float throwYaw, out _), Is.True, id + ": 受け手のタッチとして扱われていない");
            const float dt = 1f / 60f; float facing = float.MaxValue, step = 0f; Vector3 last = default;
            for (float t = 0f; t < tTouch + 1f; t += dt)
            {
                rig.Tick(dt); rig.SetFieldTime(t); float yaw = rig.TagHipsYawForTest(out var hips);
                if (Mathf.Abs(t - tCatch) <= dt) facing = Mathf.Min(facing, Mathf.Abs(Mathf.DeltaAngle(yaw, throwYaw)));
                if (t > tCatch - 0.5f) { if (last != default) step = Mathf.Max(step, new Vector2(hips.x - last.x, hips.z - last.z).magnitude); last = hips; }
            }
            Assert.That(facing, Is.LessThan(45f), $"{id}: 捕る瞬間に、腰が送球のほうを向いていない（{facing:F0}度）");
            Assert.That(step, Is.LessThan(0.25f), $"{id}: 捕ってから触るまでに、体が1コマで{step:F2}m跳んでいる");
        }

        internal static PlaybackPlay SlidePlay(string id)
        {
            Assert.That(DebugScenarios.Catalog.TryGet(id, out var def), Is.True, id + " が無い");
            var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
            var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
            if (ForcedOutcomes.TryParse(def.Force, out var force)) prog.ForceNext(force);
            if (!id.StartsWith("steal")) { prog.Advance(); return PlayTimelineAdapter.ToPlaybackPlay(prog.PlayLog[0].Timeline); }
            for (int i = 0; i < 12; i++)
            {
                var r = prog.AdvancePitch();
                if (prog.LastPitch?.StealPlay is { } play) return play;
                if (r != AdvancePitchResult.Pitch) break;
            }
            Assert.Fail(id + ": 盗塁のプレーが出ない"); return null;
        }
    }
}
