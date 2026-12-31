using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Debugging;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 本塁のクロスプレーの見え方（issue #3550・#3555）。オーナー指摘「セーフに見える」を見張る:
    /// 走者の足先がベースに届く前に、待っているグラブへ当たり、そのあともベースへ届かない。
    /// </summary>
    public class HomeTagOutViewTests
    {
        /// <summary>本塁の中心から、三塁線の側の縁までの距離[m]（これより手前なら、足はベースに届いていない）。</summary>
        private const float PlateEdgeM = 0.29f;

        [TestCase("home-offline-out-lab", TestName = "一塁側へそれて滑り込んで触る")]
        [TestCase("home-offline-out-third-lab", TestName = "三塁側へそれて踏み込んで触る")]
        [TestCase("contact-grounder-out-lab", TestName = "内野ゴロからの送球")]
        public void FootHitsTheGlove_BeforeReachingThePlate(string id)
        {
            var play = FirstHomePlay(id, out float outAt);
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48);
            for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            rig.BeginFieldPlay(play, 0f);

            const float dt = 1f / 60f; float shortest = float.MaxValue, touch = float.MaxValue; int seen = 0;
            for (float t = 0f; t < outAt + 0.5f; t += dt)
            {
                rig.Tick(dt); rig.SetFieldTime(t);
                if (t < outAt - 0.05f) continue;
                Assert.That(rig.HomeOutGapForTest(out float toe, out float glove), Is.True, id + ": 本塁のタッチアウトとして扱われていない");
                seen++; shortest = Mathf.Min(shortest, toe);
                if (t < outAt + 0.08f) touch = Mathf.Min(touch, glove);
            }
            Assert.That(seen, Is.GreaterThan(20));
            Assert.That(shortest, Is.GreaterThan(PlateEdgeM), $"{id}: アウトなのに、足先がベースに届いている（中心の手前{shortest:F2}m）");
            Assert.That(touch, Is.LessThan(0.25f), $"{id}: アウトの瞬間に、グラブが脚に当たっていない（{touch:F2}m）");
        }

        /// <summary>捕手が送球へ正対して捕り、触ったあと球審が身ぶりをする（オーナー指摘「なんで正対して捕球しないのか」「審判もアウトジェスチャーしてない」）。</summary>
        [TestCase("home-offline-out-lab", "Out")]
        [TestCase("home-offline-out-third-lab", "Out")]
        [TestCase("home-offline-safe-lab", "Safe")]
        [TestCase("contact-grounder-out-lab", "Out")]
        public void CatcherFacesTheThrow_AndTheUmpireSignals(string id, string call)
        {
            var play = FirstHomePlay(id, out _);
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48);
            for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            rig.BeginFieldPlay(play, 0f);
            Assert.That(rig.HomeTagForTest(out float tCatch, out float tTouch, out float throwYaw, out bool isOut), Is.True, id + ": 本塁のクロスプレーとして扱われていない");
            Assert.That(isOut, Is.EqualTo(call == "Out"));

            const float dt = 1f / 60f; float facing = float.MaxValue, step = 0f; string signal = ""; Vector3 last = default; bool closeUp = false;
            for (float t = 0f; t < tTouch + 1f; t += dt)
            {
                rig.Tick(dt); rig.SetFieldTime(t);
                if (Mathf.Abs(t - tCatch) <= dt) facing = Mathf.Min(facing, Mathf.Abs(Mathf.DeltaAngle(rig.HomeTagHipsYawForTest(out _), throwYaw)));
                rig.HomeTagHipsYawForTest(out var hips);
                if (t > tCatch - 0.5f) { if (last != default) step = Mathf.Max(step, new Vector2(hips.x - last.x, hips.z - last.z).magnitude); last = hips; }
                closeUp |= rig.HomePlayCloseUp; signal = rig.HomeUmpireClipForTest;
            }
            Assert.That(facing, Is.LessThan(45f), $"{id}: 捕る瞬間に、腰が送球のほうを向いていない（{facing:F0}度）");
            Assert.That(step, Is.LessThan(0.30f), $"{id}: 捕ってから触るまでに、体が1コマで{step:F2}m跳んでいる");
            Assert.That(closeUp, Is.True, id + ": 本塁のアップに切り替わっていない");
            Assert.That(signal, Does.EndWith("Crouch_" + call), id + ": 球審が身ぶりをしていない");
            rig.EndFieldPlay();
            Assert.That(rig.HomePlayCloseUp, Is.False);
        }

        /// <summary>三塁側へそれた送球は、捕ったその場から目の前の走者へ下ろす（オーナー指摘「わざわざ本塁側に滑ってタッチしにいってるから不自然」）。</summary>
        [Test]
        public void ThirdBaseSide_TagsFromWhereHeCaughtIt()
        {
            using var rig = Play("home-offline-out-third-lab", out float tCatch, out float tTouch);
            const float dt = 1f / 60f; Vector3 caught = default, touched = default;
            for (float t = 0f; t < tTouch + dt; t += dt)
            {
                rig.Tick(dt); rig.SetFieldTime(t); rig.HomeTagHipsYawForTest(out var hips);
                if (t <= tCatch) caught = hips; touched = hips;
            }
            Assert.That(new Vector2(touched.x - caught.x, touched.z - caught.z).magnitude, Is.LessThan(0.45f), "捕ってからタッチまでに、体が横へ動いている");
        }

        /// <summary>触ったあと一塁へ投げるとき、振りかぶりの間に、グラブの側の肩が一塁のほうを向いている（オーナー指摘「投げ出しが三塁方向になってる」）。</summary>
        [Test]
        public void ThrowAfterTheTag_IsWoundUpTowardTheTarget()
        {
            using var rig = Play("contact-grounder-out-lab", out _, out float tTouch);
            Assert.That(rig.HomeTagThrowForTest(out float tFire, out float tRelease, out float throwYaw), Is.True, "触ったあとの送球が無い");
            const float dt = 1f / 60f; float worst = 0f; var dir = new Vector2(Mathf.Sin(throwYaw * Mathf.Deg2Rad), Mathf.Cos(throwYaw * Mathf.Deg2Rad));
            for (float t = 0f; t < tRelease; t += dt)
            {
                rig.Tick(dt); rig.SetFieldTime(t);
                if (t > tFire + (tRelease - tFire) * 0.4f && t < tRelease - 0.15f) worst = Mathf.Max(worst, Vector2.Angle(rig.HomeTagShoulderLineForTest(), dir));
            }
            Assert.That(worst, Is.GreaterThan(0f).And.LessThan(60f), $"振りかぶりの間、グラブの側の肩が投げる先から{worst:F0}度それている");
        }

        private static DuelStageRig Play(string id, out float tCatch, out float tTouch)
        {
            var play = FirstHomePlay(id, out _); var rig = new DuelStageRig();
            if (!rig.Available) { rig.Dispose(); Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            rig.EnsureSize(64, 48); for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            rig.BeginFieldPlay(play, 0f); Assert.That(rig.HomeTagForTest(out tCatch, out tTouch, out _, out _), Is.True); return rig;
        }

        private static PlaybackPlay FirstHomePlay(string id, out float outAt)
        {
            Assert.That(DebugScenarios.Catalog.TryGet(id, out var def), Is.True, id + " が無い");
            var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
            var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
            if (ForcedOutcomes.TryParse(def.Force, out var force)) prog.ForceNext(force);
            if (id.StartsWith("contact")) prog.SetContactPlay(true, true);
            while (prog.PlayLog.Count == 0 && prog.AdvancePitch() == AdvancePitchResult.Pitch) { }
            var tl = prog.PlayLog[0].Timeline; outAt = -1f;
            foreach (var r in tl.Runners)
                if (r.OutAtEnd && Mathf.Abs((float)r.To.X) + Mathf.Abs((float)r.To.Z) < 0.5f) outAt = (float)r.T1;
            if (!id.Contains("safe")) Assert.That(outAt, Is.GreaterThan(0f), id + ": 本塁のアウトになっていない");
            return PlayTimelineAdapter.ToPlaybackPlay(tl);
        }
    }
}
