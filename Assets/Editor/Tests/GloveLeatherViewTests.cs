using System.Collections.Generic;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Debugging;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>選手ごとのグラブの色が、投手・捕手・野手の全員に塗られる（issue #3622）。</summary>
    public class GloveLeatherViewTests
    {
        /// <summary>色そのものが規定の3系統に見える（赤・青・黄・白・灰色に寄っていない）。</summary>
        [Test]
        public void Colors_LookLikeTheAllowedFamilies()
        {
            foreach (GloveLeather l in System.Enum.GetValues(typeof(GloveLeather)))
            {
                var c = DuelStageRig.GloveLeatherColorOf(l); Color.RGBToHSV(c, out float h, out float s, out float v); h *= 360f;
                if (GloveLeathers.FamilyOf(l) == GloveColorFamily.Black) { Assert.That(v, Is.LessThan(0.2f), l + ": 黒に見えない"); continue; }
                Assert.That(h, Is.InRange(18f, 42f), $"{l}: 茶・オレンジの色合いでない（{h:F0}度）");
                Assert.That(s, Is.GreaterThan(0.3f), l + ": 白っぽすぎる");
                if (GloveLeathers.FamilyOf(l) == GloveColorFamily.Orange) Assert.That(s, Is.GreaterThan(0.75f), l + ": オレンジに見えない");
            }
        }

        [Test]
        public void EveryFielderGetsTheirOwnColor_AndASubstituteChangesIt()
        {
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48); rig.Tick(1f / 30f);
            if (rig.GloveColorForTest(FieldPosition.Pitcher) == null) Assert.Ignore("グラブのモデルが無い端末");

            var who = new Dictionary<FieldPosition, DuelPlayerIdentity>();
            foreach (FieldPosition pos in System.Enum.GetValues(typeof(FieldPosition)))
                if (pos <= FieldPosition.RightField) who[pos] = new DuelPlayerIdentity("選手" + pos, 1) { SourceId = 100 + (int)pos };
            rig.SetDefenseBuilds(new DuelFieldIdentity(who));
            Check(rig, FieldPosition.Pitcher, who[FieldPosition.Pitcher]); Check(rig, FieldPosition.Catcher, who[FieldPosition.Catcher]);
            rig.BeginFieldPlay(AnyPlay(), 0f);   // 守備の7人は、守備の場面へ入るときに作られる
            foreach (var kv in who) Check(rig, kv.Key, kv.Value);

            // 三塁手を、色の違う選手に替える。ほかの8人の色は変わらない
            int sub = 500; while (GloveLeathers.For(sub, null) == who[FieldPosition.ThirdBase].Glove) sub++;
            who[FieldPosition.ThirdBase] = new DuelPlayerIdentity("控え", 15) { SourceId = sub };
            rig.SetDefenseBuilds(new DuelFieldIdentity(who));
            foreach (var kv in who) Check(rig, kv.Key, kv.Value);
        }

        private static PlaybackPlay AnyPlay()
        {
            Assert.That(DebugScenarios.Catalog.TryGet("bounce-through-lab", out var def), Is.True);
            var b = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
            var p = new MatchProgression(b.Away, b.Home, b.Ctx, b.Seed, b.Start); p.Advance();
            return PlayTimelineAdapter.ToPlaybackPlay(p.PlayLog[0].Timeline);
        }

        private static void Check(DuelStageRig rig, FieldPosition pos, DuelPlayerIdentity id)
        {
            var want = DuelStageRig.GloveLeatherColorOf(id.Glove); var got = rig.GloveColorForTest(pos);
            Assert.That(got, Is.Not.Null, pos + ": グラブが無い");
            Assert.That(Mathf.Abs(got.Value.r - want.r) + Mathf.Abs(got.Value.g - want.g) + Mathf.Abs(got.Value.b - want.b), Is.LessThan(0.01f), $"{pos}: {id.Glove} になっていない");
        }
    }
}
