using System.Collections.Generic;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 外角の球への踏み込み（<c>DuelStageRig.BatterStepIn.cs</c>・issue #3479）。素体・収録の無い端末では組めないので Ignore する。
    /// </summary>
    public class BatterStepInTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps;
        private DuelStageRig _rig;

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private struct Frame { public float T, Clip; public bool Swing; public Vector3 Foot, Hips, Head; public float SweetToBall, FromContact; }

        /// <summary>1球ぶん。side＝打者から見て外角が正[m]。前の球 before を先に投げておける。</summary>
        private List<Frame> Record(DuelPitchOutcome outcome, float side, float height, bool left, float after, float flight = 0.47f, float? spray = null, float? before = null)
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(left, false); for (int i = 0; i < 24; i++) _rig.Tick(Pose);
            float m = left ? -1f : 1f; DuelPitchFlight At(float s) => new(s * m, height, s * m, height, flight, 0.4f, 0.1f, 135f);
            _rig.OnPitchWindup(flight); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Pose) _rig.Tick(Pose);
            var l = new List<Frame>();
            void Read(float t)
            {
                var b = _rig.BatterLegsForTest; var c = _rig.BatterClipForTest; var s = _rig.SwingForTest;
                l.Add(new Frame { T = t, Clip = c.Time, Swing = c.OnSwingClip, Foot = _rig.FrontLegForTest.Ankle, Hips = b.Hips, Head = b.Head, SweetToBall = s.Swinging ? Vector3.Distance(_rig.BatSweetForTest.Sweet, s.Target) : 9f, FromContact = s.Swinging ? Mathf.Abs(s.Clip - s.Contact) : 9f });
            }
            if (before is { } first)
            {
                _rig.OnPitchReleased(DuelStageRig.DefaultPitchInterval, DuelPitchOutcome.Take, At(first));
                for (float t = 0f; t < DuelStageRig.DefaultPitchInterval - 1e-4f; t += Pose) { _rig.Tick(Pose); if (t > DuelStageRig.DefaultPitchInterval - 1.2f) Read(t - DuelStageRig.DefaultPitchInterval); }
            }
            PlaybackBallSegment ball = null;
            if (spray is { } deg) { float a = deg * m * Mathf.Deg2Rad; ball = new ArcSegment(0, 0, 0, 1.0, 38f * Mathf.Sin(a), 38f * Mathf.Cos(a), 18f); }
            _rig.OnPitchReleased(-1f, outcome, At(side), ball);
            for (float t = 0f; t < flight + after; t += Pose) { _rig.Tick(Pose); Read(t + Pose); }
            DisposeRig(); return l;
        }

        private static float LandedX(List<Frame> l) => Mathf.Abs(l.Find(f => f.Swing && f.Clip >= 0.90f && f.T > 0f).Foot.x);

        /// <summary>外へ行くほどホームベースへ近づき、真ん中・内角は変わらない。境目で跳ばない。</summary>
        [Test]
        public void TheAmount_GrowsSmoothly_TowardTheOutside([Values(false, true)] bool left)
        {
            float m = left ? -1f : 1f, prev = 0f;
            for (float s = -0.5f; s <= 0.5f; s += 0.01f)
            {
                float v = DuelStageRig.StepInFor(s * m, left);
                Assert.That(v - prev, Is.InRange(-1e-5f, 0.02f), $"コース {s:F2}m"); prev = v;
                if (s <= 0.05f) Assert.That(v, Is.EqualTo(0f).Within(1e-4f), "真ん中・内角では踏み込まない");
            }
            Assert.That(prev, Is.EqualTo(DuelStageRig.StepInMaxM).Within(1e-4f));
            float middle = LandedX(Record(DuelPitchOutcome.FoulContact, 0f, 0.75f, left, 0.1f)), outside = LandedX(Record(DuelPitchOutcome.FoulContact, 0.26f, 0.7f, left, 0.1f));
            Assert.That(middle - outside, Is.EqualTo(DuelStageRig.StepInMaxM).Within(0.015f), "前の足が着く場所");
        }

        /// <summary>同じコースなら、当たる・空振り・見逃しで足も腰も同じに動く（足を見て結果が読めない）。</summary>
        [Test]
        public void TheFeetDoNotTell_WhetherHeSwings([Values(false, true)] bool left)
        {
            var hit = Record(DuelPitchOutcome.FoulContact, 0.22f, 0.7f, left, 0.1f);
            foreach (var o in new[] { DuelPitchOutcome.SwingMiss, DuelPitchOutcome.Take, DuelPitchOutcome.CalledStrike })
            {
                float at = LandedX(Record(o, 0.22f, 0.7f, left, 0.1f));
                Assert.That(at, Is.EqualTo(LandedX(hit)).Within(0.02f), o + ": 前の足が着く場所");
            }
        }

        /// <summary>踏み込んでも芯が球に乗る。外角低めいっぱいの球には、踏み込まないとき（8cm）より近づく。</summary>
        [TestCase(0.12f, 0.75f, 0.03f)]
        [TestCase(0.22f, 0.70f, 0.03f)]
        [TestCase(0.30f, 0.60f, 0.05f)]
        public void TheBarrelStillMeetsTheBall(float side, float height, float within)
        {
            foreach (var left in new[] { false, true })
            {
                var l = Record(DuelPitchOutcome.FoulContact, side, height, left, 0.1f); l.Sort((a, b) => a.FromContact.CompareTo(b.FromContact));
                Assert.That(l[0].SweetToBall, Is.LessThan(within), (left ? "左" : "右") + "打者: 当たる瞬間の芯と球の距離");
            }
        }

        /// <summary>球が速くても遅くても、前の球が外角でも、足が1コマで跳ばない。</summary>
        [Test]
        public void TheFootNeverJumps([Values(0.42f, 0.47f, 0.62f, 0.78f)] float flight, [Values(null, 0f, 0.3f)] float? before)
        {
            var l = Record(DuelPitchOutcome.Take, before == null ? 0.26f : 0f, 0.7f, false, 1.2f, flight, null, before); float worst = 0f, at = 0f;
            for (int i = 1; i < l.Count; i++) { float d = (l[i].Foot - l[i - 1].Foot).magnitude; if (d > worst) { worst = d; at = l[i].T; } }
            TestContext.WriteLine($"踏み込み: 1コマの動き 最大 {worst * 100f:F1}cm（{at:F2}s）");
            Assert.That(worst, Is.LessThan(0.17f), $"前の足が {at:F2}s で跳んだ");
        }

        /// <summary>見送って構えへ戻る足は、地面を滑らず上げて戻す。真ん中・内角でも同じ。</summary>
        [Test]
        public void TheFrontFootIsLifted_OnTheWayBack([Values(0.26f, 0f, -0.2f)] float side, [Values(DuelPitchOutcome.Take, DuelPitchOutcome.SwingMiss)] DuelPitchOutcome outcome)
        {
            var l = Record(outcome, side, 0.7f, false, 1.8f); int from = l.FindLastIndex(f => f.Swing); var home = l[^1].Foot; float top = 0f, dragged = 0f;
            Assert.That(from, Is.InRange(5, l.Count - 8), "前提: 構えへ戻っている");
            for (int i = from + 1; i < l.Count; i++)
            {
                float d = new Vector2(l[i].Foot.x - l[i - 1].Foot.x, l[i].Foot.z - l[i - 1].Foot.z).magnitude, up = l[i].Foot.y - home.y; top = Mathf.Max(top, up);
                if (up < 0.03f && l[i - 1].Foot.y - home.y < 0.03f) dragged += d;
            }
            float back = new Vector2(l[from].Foot.x - home.x, l[from].Foot.z - home.z).magnitude;
            TestContext.WriteLine($"踏み込み: 戻る距離 {back * 100f:F0}cm 上げた高さ {top * 100f:F1}cm 地面を滑った {dragged * 100f:F1}cm");
            Assert.That(dragged, Is.LessThan(0.10f), "前の足が地面を滑って戻った");
        }

        /// <summary>外角を流したあとも、踏み込んだ前の足は着いた場所に残る。</summary>
        [Test]
        public void AfterGoingTheOtherWay_ThePlantedFootStays([Values(false, true)] bool left)
        {
            var l = Record(DuelPitchOutcome.InPlayContact, 0.26f, 0.7f, left, 0.35f, 0.47f, 30f); int hit = l.FindIndex(f => f.T >= 0.47f); float moved = 0f;
            for (int i = hit; i < l.Count && l[i].Swing; i++) moved = Mathf.Max(moved, Mathf.Abs(l[i].Foot.x - l[hit].Foot.x));
            TestContext.WriteLine($"踏み込み: 流したあと前の足が横へ {moved * 100f:F1}cm");
            Assert.That(moved, Is.LessThan(0.04f), "着いた前の足が横へ滑った");
        }
    }
}
