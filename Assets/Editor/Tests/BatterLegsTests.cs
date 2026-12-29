using System.Collections.Generic;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 振りの下半身（<c>DuelStageRig.BatterLegs.cs</c>・design-18 §4.5-㊱）。軸足を踏んだ所に留め、前ひざを突っ張って頭を残す。
    /// 素体・収録の無い端末では組めないので Ignore する。回し方: python3 tools/run-editmode-tests.py BatterLegsTests
    /// </summary>
    public class BatterLegsTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps;
        private DuelStageRig _rig;

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private readonly struct Shot
        {
            public readonly float Clip, Contact, KneeDeg; public readonly bool Swing; public readonly Vector3 Toe, Head, Hips;
            public Shot(float clip, float contact, bool swing, (Vector3 RearToe, Vector3 Head, Vector3 Hips, float FrontKneeDeg) b) { Clip = clip; Contact = contact; Swing = swing; Toe = b.RearToe; Head = b.Head; Hips = b.Hips; KneeDeg = b.FrontKneeDeg; }
        }

        private List<Shot> Record(DuelPitchOutcome outcome, bool left, float after)
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(left, false); for (int i = 0; i < 24; i++) _rig.Tick(Pose);
            var l = new List<Shot>(); void Step() { _rig.Tick(Pose); var b = _rig.BatterClipForTest; l.Add(new Shot(b.Time, _rig.SwingForTest.Contact, b.OnSwingClip, _rig.BatterLegsForTest)); }
            _rig.OnPitchWindup(0.47f); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Pose) Step();
            float x = left ? -0.05f : 0.05f; _rig.OnPitchReleased(-1f, outcome, new DuelPitchFlight(x, 0.75f, x, 0.75f, 0.47f, 0.4f, 0.1f, 135f));
            for (float t = 0f; t < 0.47f + after; t += Pose) Step();
            return l;
        }

        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        /// <summary>
        /// 構えから当たるまで、軸足のつま先は踏んだ所から動かない。見逃しは構えへ戻り切るまで動かない。
        /// 構えと打撃の収録は軸足の場所が19cm違い、足を上げる間に軸足が滑っていた（オーナー指摘 2026-12-29）。
        /// </summary>
        [Test]
        public void TheRearToeStaysPlanted([Values(false, true)] bool left, [Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.SwingMiss, DuelPitchOutcome.Take)] DuelPitchOutcome outcome)
        {
            var l = Record(outcome, left, outcome == DuelPitchOutcome.Take ? 1.4f : 0.2f); int lifted = 0; bool back = false;
            for (int i = 0; i < l.Count; i++)
            {
                if (outcome != DuelPitchOutcome.Take && l[i].Swing && l[i].Clip > 1.12f) break;   // 当たった後は体に引かれて前へ出る
                if (l[i].Swing) lifted++; back |= i > 0 && l[i - 1].Swing && !l[i].Swing;
                Assert.That(Flat(l[i].Toe - l[0].Toe), Is.LessThan(0.02f), $"軸足が滑った（収録 {l[i].Clip:F2} 秒・打撃の収録={l[i].Swing}）");
                Assert.That(Mathf.Abs(l[i].Toe.y - l[0].Toe.y), Is.LessThan(0.015f), $"軸足が浮いた・沈んだ（収録 {l[i].Clip:F2} 秒）");
            }
            Assert.That(lifted, Is.GreaterThan(12), "前提: 足上げから踏み出しまで録れている"); if (outcome == DuelPitchOutcome.Take) Assert.That(back, Is.True, "前提: 構えへ戻るところまで録れている");
        }

        /// <summary>足を上げてから踏み出すまで、体が1コマで跳ばない（旧は、収録のつなぎ終わりに体ごと5cm戻っていた）。</summary>
        [Test]
        public void TheBodyMovesSmoothly_ThroughTheLegLift([Values(false, true)] bool left)
        {
            var l = Record(DuelPitchOutcome.FoulContact, left, 0.2f);
            for (int i = 2; i < l.Count; i++)
                if (l[i].Swing && l[i].Clip < 0.90f)
                    Assert.That(Mathf.Abs(l[i].Hips.z - 2f * l[i - 1].Hips.z + l[i - 2].Hips.z), Is.LessThan(0.03f), $"体が跳んだ（収録 {l[i].Clip:F2} 秒）");
        }

        /// <summary>見逃し・空振りから構えへ戻るとき、体が1コマで跳ばない（旧は、戻り始めの1コマだけ横へ約10cm跳んだ）。</summary>
        [Test]
        public void TheBodyReturnsToTheStanceSmoothly([Values(false, true)] bool left, [Values(DuelPitchOutcome.Take, DuelPitchOutcome.SwingMiss)] DuelPitchOutcome outcome)
        {
            var l = Record(outcome, left, 2.4f); int from = 0; for (int i = 1; i < l.Count && from == 0; i++) if (l[i - 1].Swing && !l[i].Swing) from = i; Assert.That(from, Is.GreaterThan(0), "前提: 構えへ戻るところまで録れている");
            for (int i = from; i < Mathf.Min(l.Count, from + 12); i++) Assert.That(Flat(l[i].Hips - l[i - 1].Hips), Is.LessThan(0.05f), $"体が跳んだ（戻り始めから {i - from} コマ目）");
        }

        /// <summary>着いた前足で突っ張る: 当たる時に前ひざが伸び、頭は着地から振り終わりまで前へ流れない（旧は45度曲がったまま、頭が15cm流れた）。</summary>
        [Test]
        public void TheFrontLegBraces_AndTheHeadStaysBack([Values(false, true)] bool left)
        {
            var l = Record(DuelPitchOutcome.FoulContact, left, 0.4f).FindAll(s => s.Swing && s.Clip > 0.90f); Assert.That(l.Count, Is.GreaterThan(8), "前提: 振りが録れている");
            float best = 9f, knee = 90f; foreach (var s in l) { float d = Mathf.Abs(s.Clip - s.Contact); if (d < best) { best = d; knee = s.KneeDeg; } }
            Assert.That(knee, Is.LessThan(25f), "当たる時の前ひざの曲がり");
            foreach (var s in l) Assert.That(s.Head.z - l[0].Head.z, Is.LessThan(0.06f), $"頭が前へ流れた（収録 {s.Clip:F2} 秒）");
        }
    }
}
