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
    /// 本塁のタッチアウトが、アウトに見えること（issue #3550）。オーナー指摘「セーフに見える」を見張る:
    /// 走者の足先がベースに届く前に、待っているグラブへ当たり、そのあともベースへ届かない。
    /// </summary>
    public class HomeTagOutViewTests
    {
        /// <summary>本塁の中心から、三塁線の側の縁までの距離[m]（これより手前なら、足はベースに届いていない）。</summary>
        private const float PlateEdgeM = 0.29f;

        [TestCase("home-offline-out-lab", TestName = "一塁側へそれて滑り込んで触る")]
        [TestCase("home-offline-out-third-lab", TestName = "三塁側へそれて踏み込んで触る")]
        [TestCase("contact-grounder-out-lab", TestName = "それない送球")]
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
            Assert.That(touch, Is.LessThan(0.25f), $"{id}: アウトの瞬間に、グラブが足に当たっていない（{touch:F2}m）");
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
            Assert.That(outAt, Is.GreaterThan(0f), id + ": 本塁のアウトになっていない");
            return PlayTimelineAdapter.ToPlaybackPlay(tl);
        }
    }
}
