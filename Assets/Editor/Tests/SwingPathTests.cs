using System.Collections.Generic;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// スイングのバットの軌道（<c>DuelStageRig.SwingPath.cs</c>・design-18 §4.5-㉛）。壊れても例外は出ず、振りが不自然になるだけの類。
    /// 素体・収録の無い端末では組めないので Ignore する。回し方: python3 tools/run-editmode-tests.py SwingPathTests
    /// </summary>
    public class SwingPathTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps;
        private DuelStageRig _rig;

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private sealed class Swing { public List<float> Clip = new(); public List<Vector3> Sweet = new(), Axis = new(); public List<(float ElbowUp, float WristDeg)> Rear = new(); public int Hit; public Vector3 Target, Grip, GripExpected; }

        private Swing Record(DuelPitchOutcome outcome, float x, float y, bool leftBatter, float flight = 0.47f, float phase = 0f)
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(leftBatter, false);
            for (int i = 0; i < 12; i++) _rig.Tick(Pose);
            _rig.ResetForNewPlateAppearance(); if (phase > 0f) _rig.Tick(phase);
            _rig.OnPitchWindup(flight);
            for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += 1f / 60f) _rig.Tick(1f / 60f);
            float px = leftBatter ? -x : x;   // 内角・外角は打者から見た向きでそろえる
            _rig.OnPitchReleased(-1f, outcome, new DuelPitchFlight(px, y, px, y, flight, 0.4f, 0.1f, 135f));
            var s = new Swing(); float best = 9f;
            for (float t = 0f; t < flight + 0.45f; t += Pose)
            {
                _rig.Tick(Pose); var f = _rig.SwingForTest; if (!f.Swinging) continue;
                if (s.Clip.Count > 0 && Mathf.Approximately(s.Clip[^1], f.Clip)) continue;   // 振り終わって止まっている
                var b = _rig.BatSweetForTest; s.Clip.Add(f.Clip); s.Sweet.Add(b.Sweet); s.Axis.Add(b.Axis); s.Rear.Add(_rig.RearArmForTest);
                if (Mathf.Abs(f.Clip - f.Contact) < best) { best = Mathf.Abs(f.Clip - f.Contact); s.Hit = s.Clip.Count - 1; s.Target = f.Target; s.Grip = f.Grip; s.GripExpected = f.GripAtContact; }
            }
            Assert.That(s.Clip.Count, Is.GreaterThan(12), "前提: 振っている"); Assert.That(s.Hit, Is.InRange(4, s.Clip.Count - 3), "前提: 当たる前後が録れている");
            return s;
        }

        private static readonly object[] Pitches =
        {
            new object[] { DuelPitchOutcome.FoulContact, 0.05f, 0.75f }, new object[] { DuelPitchOutcome.FoulContact, 0f, 1.05f }, new object[] { DuelPitchOutcome.FoulContact, 0f, 0.5f },
            new object[] { DuelPitchOutcome.FoulContact, 0.22f, 0.7f }, new object[] { DuelPitchOutcome.FoulContact, -0.22f, 0.8f }, new object[] { DuelPitchOutcome.SwingMiss, 0.05f, 0.75f },
        };

        /// <summary>芯は当たる瞬間に一番速く（旧の試作は、当たってから約0.08秒後が山だった）、水平からやや上向きに球へ向かう。</summary>
        [TestCaseSource(nameof(Pitches))]
        public void TheBatIsFastestAtContact_AndTravelsSlightlyUpward(DuelPitchOutcome outcome, float x, float y)
        {
            var s = Record(outcome, x, y, false); int h = s.Hit; float top = 0f; int topAt = 0;
            for (int i = 1; i < s.Sweet.Count; i++) { float v = Vector3.Distance(s.Sweet[i], s.Sweet[i - 1]); if (v > top) { top = v; topAt = i; } }
            float around = (Vector3.Distance(s.Sweet[h], s.Sweet[h - 1]) + Vector3.Distance(s.Sweet[h + 1], s.Sweet[h])) * 0.5f;
            Assert.That(around, Is.GreaterThan(top * 0.82f), $"当たる瞬間の速さ（一番速いのは {topAt - h:+0;-0} コマ後）");
            Assert.That(topAt - h, Is.InRange(-1, 3), "速さの山が当たる瞬間から離れている");
            var d = s.Sweet[h + 1] - s.Sweet[h - 1]; float deg = Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            Assert.That(deg, Is.InRange(-3f, 14f), "当たる瞬間に芯が進む角度");
        }

        /// <summary>当たる瞬間の1枚では、芯が球に乗っている。コマの刻みが当たる時刻からずれる球でも同じ。</summary>
        [Test]
        public void TheSweetSpotMeetsTheBall([Values(0f, 0.012f, 0.024f)] float phase, [Values(0.43f, 0.47f, 0.55f)] float flight, [Values(false, true)] bool left)
        {
            var s = Record(DuelPitchOutcome.FoulContact, 0.05f, 0.75f, left, flight, phase);
            var axis = s.Axis[s.Hit]; var to = s.Target - s.Sweet[s.Hit];
            Assert.That((to - axis * Vector3.Dot(to, axis)).magnitude, Is.LessThan(0.09f), "球がバットの線から外れている");
            Assert.That(Mathf.Abs(Vector3.Dot(to, axis)), Is.LessThan(0.16f), "球が芯から根元・先へ外れている");
        }

        /// <summary>1コマで大きく飛ばない（旧は振り出しで77度・振り抜きで125度飛んだ）。</summary>
        [TestCaseSource(nameof(Pitches))]
        public void TheBatNeverSkips(DuelPitchOutcome outcome, float x, float y)
        {
            var s = Record(outcome, x, y, false);
            for (int i = 1; i < s.Axis.Count; i++)
                Assert.That(Vector3.Angle(s.Axis[i - 1], s.Axis[i]), Is.LessThan(80f), $"収録 {s.Clip[i]:F2} 秒（当たる瞬間から {i - s.Hit:+0;-0} コマ）");
        }

        /// <summary>
        /// 振り出しから当たるまで、だんだん速くなる。旧は、足上げから振りへ再生の速さが切り替わる瞬間に進みが跳び、最初の1コマで77度回っていた。
        /// </summary>
        [TestCaseSource(nameof(Pitches))]
        public void TheDownswingBuildsUpGradually(DuelPitchOutcome outcome, float x, float y)
        {
            var s = Record(outcome, x, y, false); float was = 0f; int moving = 0;
            for (int i = 1; i <= s.Hit; i++)
            {
                float d = Vector3.Angle(s.Axis[i - 1], s.Axis[i]);
                Assert.That(d - was, Is.LessThan(22f), $"当たる {s.Hit - i} コマ前に、回転が {was:F0} 度から {d:F0} 度へ跳んだ");
                if (d > 5f) moving++; was = d;
            }
            Assert.That(moving, Is.GreaterThanOrEqualTo(4), "振り下ろしが見えるコマ数");
        }

        /// <summary>
        /// バットが寝る頃には、後ろのひじが脇腹まで落ちている。収録のひじは当たる直前まで肩の高さに残り、窮屈に見えた（オーナー指摘 2026-12-29）。
        /// ひじだけ落として手の向きを残すと、手首が79度折れる。
        /// </summary>
        [TestCaseSource(nameof(Pitches))]
        public void TheRearElbowDropsIntoTheSlot_WithoutBreakingTheWrist(DuelPitchOutcome outcome, float x, float y)
        {
            foreach (bool left in new[] { false, true })
            {
                var s = Record(outcome, x, y, left); DisposeRig(); int seen = 0; float turned = 0f;
                for (int i = 1; i <= s.Hit; i++)
                {
                    turned = Vector3.Angle(s.Axis[0], s.Axis[i]);
                    Assert.That(s.Rear[i].WristDeg, Is.LessThan(55f), $"手首の折れ（当たる {s.Hit - i} コマ前・左={left}）");
                    if (turned < 40f) continue;
                    seen++; Assert.That(s.Rear[i].ElbowUp, Is.LessThan(-0.15f), $"後ろのひじが高い（当たる {s.Hit - i} コマ前・左={left}）");
                }
                Assert.That(seen, Is.GreaterThanOrEqualTo(2), "前提: 振り下ろしの途中が録れている");
            }
        }

        /// <summary>通常の振り終わりは、球の高さ・コース・空振りかどうかによらず同じ形。左打者は鏡写し（内角の引っ張りと流し打ちは <see cref="SwingFinishTests"/>）。</summary>
        [Test]
        public void EverySwingEndsInTheSameShape()
        {
            Vector3? first = null;
            foreach (object[] p in Pitches)
                foreach (bool left in new[] { false, true })
                {
                    var s = Record((DuelPitchOutcome)p[0], (float)p[1], (float)p[2], left); DisposeRig();
                    var a = s.Axis[^1]; if (left) a.x = -a.x; first ??= a;
                    Assert.That(Vector3.Angle(first.Value, a), Is.LessThan(2f), $"{p[0]} x={p[1]} y={p[2]} 左={left}");
                    Assert.That(a.y, Is.GreaterThan(0.2f), "バットの先が上がって終わる");
                }
        }

        /// <summary>狙いに使う「当たる瞬間の握り」の実測値が、いまの収録・立ち位置と合っている（収録や立ち位置を変えたら測り直す）。</summary>
        [Test]
        public void TheMeasuredContactGrip_MatchesTheClip([Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.SwingMiss)] DuelPitchOutcome outcome, [Values(false, true)] bool left)
        {
            float best = 9f;   // 当たる時刻はコマの間に来るので、刻みをずらして一番近い1枚で見る
            foreach (float phase in new[] { 0f, 0.008f, 0.016f, 0.024f })
            {
                var s = Record(outcome, 0.05f, 0.75f, left, phase: phase); DisposeRig();
                best = Mathf.Min(best, Vector3.Distance(s.Grip, s.GripExpected));
            }
            Assert.That(best, Is.LessThan(0.09f), "握りの実測値と収録のずれ[m]");
        }
    }
}
