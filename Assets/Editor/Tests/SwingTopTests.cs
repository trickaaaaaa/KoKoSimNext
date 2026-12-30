using System.Collections.Generic;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 打者のトップと、手から出る振り出し（<c>DuelStageRig.SwingTop.cs</c>・design-18 §4.5-㉟）。お手本はプロの右打者の分解写真（オーナー提供 2026-12-29）。
    /// 素体・収録の無い端末では組めないので Ignore する。回し方: python3 tools/run-editmode-tests.py SwingTopTests
    /// </summary>
    public class SwingTopTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps;
        private DuelStageRig _rig;

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private readonly struct Shot
        {
            public readonly float Clip, Contact, Reach, GripY, Gap; public readonly bool Swing; public readonly Vector3 Axis;
            public Shot(float clip, float contact, bool swing, Vector3 axis, float reach, float gripY, float gap) { Clip = clip; Contact = contact; Swing = swing; Axis = axis; Reach = reach; GripY = gripY; Gap = gap; }
            public float ElevDeg => Mathf.Asin(Mathf.Clamp(Axis.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        private List<Shot> Record(DuelPitchOutcome outcome, bool left, float x = 0.05f, float y = 0.75f, float after = 0.4f, bool gap = false)
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(left, false); for (int i = 0; i < 12; i++) _rig.Tick(Pose);
            var (bat, helmet) = _rig.BatAndHelmetForTest; var measure = gap ? new BatHelmetGap(bat, helmet) : null; var l = new List<Shot>();
            void Step() { _rig.Tick(Pose); var b = _rig.BatterClipForTest; var a = _rig.LeadArmForTest; l.Add(new Shot(b.Time, _rig.SwingForTest.Contact, b.OnSwingClip, _rig.BatSweetForTest.Axis, a.Reach, a.GripY, measure?.Metres() ?? 9f)); }
            _rig.OnPitchWindup(0.47f); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Pose) Step();
            float px = left ? -x : x; _rig.OnPitchReleased(-1f, outcome, new DuelPitchFlight(px, y, px, y, 0.47f, 0.4f, 0.1f, 135f));
            for (float t = 0f; t < 0.47f + after; t += Pose) Step();
            return l;
        }

        /// <summary>トップでは、バットが頭の上へ寝て先が投手側へ入り、前の腕がほぼ伸びる（旧は構えの角度のままで先が捕手側、前のひじは90度以上曲がっていた）。</summary>
        [Test]
        public void TheBatLiesOverTheHead_AtTheTop([Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.Take)] DuelPitchOutcome outcome)
        {
            int n = 0;
            foreach (var s in Record(outcome, left))
            {
                if (!s.Swing || s.Clip < 0.58f || s.Clip > 0.82f) continue;
                n++;
                Assert.That(s.Axis.z, Is.GreaterThan(0.45f), $"バットの先が投手側へ入っていない（収録 {s.Clip:F2} 秒）");
                Assert.That(s.ElevDeg, Is.InRange(30f, 52f), $"バットの仰角（収録 {s.Clip:F2} 秒）");
                Assert.That(s.Reach, Is.GreaterThan(0.82f), $"前の腕の伸び（収録 {s.Clip:F2} 秒）");
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(4), "前提: トップが録れている");
        }

        /// <summary>振り出しは手から。当たる3コマ（0.1秒）前、手はもう下りていて、バットはまだ立っている（旧は、もう44度まで寝ていた）。</summary>
        [TestCase(0.05f, 0.75f)]
        [TestCase(0f, 1.05f)]
        [TestCase(0f, 0.5f)]
        [TestCase(0.22f, 0.7f)]
        [TestCase(-0.22f, 0.8f)]
        public void TheBatStaysUp_WhileTheHandsComeDown(float x, float y)
        {
            foreach (bool left in new[] { false, true })
            {
                var l = Record(DuelPitchOutcome.FoulContact, left, x, y).FindAll(s => s.Swing); DisposeRig();
                float top = -9f, best = 9f; int hit = -1; foreach (var s in l) if (s.Clip > 0.58f && s.Clip < 0.88f) top = Mathf.Max(top, s.GripY);
                for (int i = 0; i < l.Count; i++) { float d = Mathf.Abs(l[i].Clip - l[i].Contact); if (d < best) { best = d; hit = i; } }
                Assert.That(hit, Is.GreaterThan(6), "前提: 当たる瞬間が録れている"); var b = l[hit - 3];
                Assert.That(b.GripY, Is.LessThan(top - 0.10f), $"手がまだ下りていない（収録 {b.Clip:F2} 秒・左={left}）");
                Assert.That(b.ElevDeg, Is.GreaterThan(55f), $"手より先にバットが寝た（収録 {b.Clip:F2} 秒・左={left}）");
            }
        }

        /// <summary>当たった後、前の腕が大きく伸びる（旧はすぐたたみ、ひじが70度以上曲がっていた）。</summary>
        [Test]
        public void TheLeadArmExtends_AfterContact([Values(false, true)] bool left)
        {
            float best = 0f;
            foreach (var s in Record(DuelPitchOutcome.FoulContact, left)) if (s.Swing && s.Clip > 1.28f && s.Clip < 1.40f) best = Mathf.Max(best, s.Reach);
            Assert.That(best, Is.GreaterThan(0.86f), "前の腕の伸び（1で伸び切り）");
        }

        /// <summary>
        /// 頭のすぐ後ろを通るバットが、ヘルメットへ入らない。構え・トップ・振り抜きと、構えへ戻り切るまで。
        /// 旧は、空振りとファウルの戻りを見ておらず、バットが頭を突き抜けていた（issue #3518）。
        /// </summary>
        [Test]
        public void TheBatNeverEntersTheHelmet([Values(false, true)] bool left, [Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.SwingMiss, DuelPitchOutcome.Take)] DuelPitchOutcome outcome)
        {
            var l = Record(outcome, left, after: 2.0f, gap: true); Assert.That(l[^1].Swing, Is.False, "前提: 構えへ戻るところまで録れている");
            foreach (var s in l)
                Assert.That(s.Gap, Is.GreaterThan(0.01f), $"バットとヘルメットのすき間[m]（収録 {s.Clip:F2} 秒・打撃の収録={s.Swing}）");
        }

        /// <summary>ヘルメットの全頂点から、その位置のバットの太さを引いたすき間。</summary>
        internal sealed class BatHelmetGap
        {
            private const int Bins = 80;
            private readonly Transform _bat; private readonly List<(Transform T, Vector3[] V)> _shell = new(); private readonly float[] _radius = new float[Bins]; private readonly float _lo = 9f, _hi = -9f;

            public BatHelmetGap(Transform bat, Transform helmet)
            {
                _bat = bat; var all = new List<Vector3>();
                foreach (var f in bat.GetComponentsInChildren<MeshFilter>()) foreach (var v in f.sharedMesh.vertices) all.Add(ToBat(f.transform.TransformPoint(v)));
                foreach (var v in all) { _lo = Mathf.Min(_lo, v.y); _hi = Mathf.Max(_hi, v.y); }
                foreach (var v in all) _radius[Bin(v.y)] = Mathf.Max(_radius[Bin(v.y)], new Vector2(v.x, v.z).magnitude);
                for (int i = 1; i < Bins; i++) if (_radius[i] <= 0f) _radius[i] = _radius[i - 1];
                foreach (var f in helmet.GetComponentsInChildren<MeshFilter>()) _shell.Add((f.transform, f.sharedMesh.vertices));
                Assert.That(all.Count, Is.GreaterThan(20), "前提: バットの形がある"); Assert.That(_shell.Count, Is.GreaterThan(0), "前提: ヘルメットの形がある");
            }

            private Vector3 ToBat(Vector3 world) => Quaternion.Inverse(_bat.rotation) * (world - _bat.position);
            private int Bin(float y) => Mathf.Clamp((int)((y - _lo) / (_hi - _lo) * Bins), 0, Bins - 1);

            public float Metres()
            {
                float best = 9f;
                foreach (var (t, vs) in _shell)
                    foreach (var v in vs) { var p = ToBat(t.TransformPoint(v)); if (p.y >= _lo && p.y <= _hi) best = Mathf.Min(best, new Vector2(p.x, p.z).magnitude - _radius[Bin(p.y)]); }
                return best;
            }
        }
    }
}
