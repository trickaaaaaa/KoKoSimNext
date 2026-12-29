using System.Collections.Generic;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// トップで後ろの肩とひじが上がりすぎない（<c>DuelStageRig.BatterShoulders.cs</c>・design-18 §4.5-㉝・オーナー指摘 2026-12-29）。
    /// 素体・収録の無い端末では組めないので Ignore する。回し方: python3 tools/run-editmode-tests.py BatterShouldersTests
    /// </summary>
    public class BatterShouldersTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps;
        private DuelStageRig _rig;

        [TearDown]
        public void DisposeRig() { DuelStageRig.BatterShouldersOff = false; _rig?.Dispose(); _rig = null; }

        private List<(float Clip, bool Swing, float ShoulderUp, float ElbowUp, Vector3 Sweet, Vector3 Axis)> Record(DuelPitchOutcome outcome, bool left, bool off, float after = 0.4f)
        {
            DuelStageRig.BatterShouldersOff = off; _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(left, false); for (int i = 0; i < 12; i++) _rig.Tick(Pose);
            var l = new List<(float, bool, float, float, Vector3, Vector3)>();
            void Step() { _rig.Tick(Pose); var b = _rig.BatterClipForTest; var s = _rig.BatterShouldersForTest; l.Add((b.Time, b.OnSwingClip, s.ShoulderUp, s.ElbowUp, _rig.BatSweetForTest.Sweet, _rig.BatSweetForTest.Axis)); }
            _rig.OnPitchWindup(0.47f); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Pose) Step();
            _rig.OnPitchReleased(-1f, outcome, new DuelPitchFlight(0.05f, 0.75f, 0.05f, 0.75f, 0.47f, 0.4f, 0.1f, 135f));
            for (float t = 0f; t < 0.47f + after; t += Pose) Step();
            return l;
        }

        /// <summary>足上げからトップまで、後ろの肩は前の肩とほぼ同じ高さで、ひじは肩より下（旧は肩が13cm・ひじが10cm上だった）。</summary>
        [Test]
        public void TheRearShoulderAndElbowStayDown_AtTheTop([Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.Take)] DuelPitchOutcome outcome)
        {
            int n = 0;
            foreach (var s in Record(outcome, left, off: false))
            {
                if (!s.Swing || s.Clip < 0.42f || s.Clip > 0.84f) continue;
                n++;
                Assert.That(s.ShoulderUp, Is.InRange(-0.03f, 0.04f), $"後ろの肩の高さ（収録 {s.Clip:F2} 秒）");
                Assert.That(s.ElbowUp, Is.LessThan(-0.05f), $"後ろのひじの高さ（収録 {s.Clip:F2} 秒）");
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(5), "前提: トップが録れている");
        }

        /// <summary>バットの位置と向きは変わらない＝構え・振り・当たる場所に影響しない（手首は、ひじの向きに合わせて握ったまま少し回る）。
        /// 例外は手を引いているトップの間だけ。引く量は前の肩から測るので（㉟）、肩を戻すと手も2.4cmまで動く。</summary>
        [Test]
        public void TheBatDoesNotMove([Values(false, true)] bool left)
        {
            var on = Record(DuelPitchOutcome.FoulContact, left, off: false); DisposeRig(); var was = Record(DuelPitchOutcome.FoulContact, left, off: true);
            Assert.That(on.Count, Is.EqualTo(was.Count));
            for (int i = 0; i < on.Count; i++)
            {
                bool pulled = on[i].Swing && on[i].Clip > 0.2f && on[i].Clip < 0.95f;
                Assert.That(Vector3.Distance(on[i].Sweet, was[i].Sweet), Is.LessThan(pulled ? 0.04f : 0.01f), $"芯の位置（収録 {on[i].Clip:F2} 秒）");
                Assert.That(Vector3.Angle(on[i].Axis, was[i].Axis), Is.LessThan(1f), $"バットの向き（収録 {on[i].Clip:F2} 秒）");
            }
        }

        /// <summary>見逃してトップから構えへ戻るときも、肩とひじが1コマで飛ばない。</summary>
        [Test]
        public void TheShoulderReturnsSmoothly_AfterATake([Values(false, true)] bool left)
        {
            var l = Record(DuelPitchOutcome.Take, left, off: false, after: 1.6f); bool back = false;
            for (int i = 1; i < l.Count; i++)
            {
                back |= l[i - 1].Swing && !l[i].Swing;
                Assert.That(Mathf.Abs(l[i].ShoulderUp - l[i - 1].ShoulderUp), Is.LessThan(0.03f), $"肩が飛んだ（収録 {l[i].Clip:F2} 秒）");
                Assert.That(Mathf.Abs(l[i].ElbowUp - l[i - 1].ElbowUp), Is.LessThan(0.06f), $"ひじが飛んだ（収録 {l[i].Clip:F2} 秒）");
            }
            Assert.That(back, Is.True, "前提: 構えへ戻るところまで録れている");
        }
    }
}
