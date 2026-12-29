using System.Collections.Generic;
using KokoSim.Engine.Players;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 足の上げ方3種の絵（<c>DuelStageRig.BatterLegLift.cs</c>・design-18 §4.5-㊲）。形は違っても、着いた後の体とバットは同じ。
    /// 素体・収録の無い端末では組めないので Ignore する。回し方: python3 tools/run-editmode-tests.py BatterLegLiftViewTests
    /// </summary>
    public class BatterLegLiftViewTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps;
        private DuelStageRig _rig;

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private readonly struct Shot
        {
            public readonly float Clip, KneeY, KneeDeg; public readonly bool Swing; public readonly Vector3 FrontToe, FrontAnkle, RearToe, Head, Sweet, Axis;
            public Shot(DuelStageRig r)
            {
                var c = r.BatterClipForTest; var f = r.FrontLegForTest; var b = r.BatterLegsForTest; var s = r.BatSweetForTest;
                Clip = c.Time; Swing = c.OnSwingClip; KneeY = f.KneeY; FrontToe = f.Toe; FrontAnkle = f.Ankle; RearToe = b.RearToe; Head = b.Head; KneeDeg = b.FrontKneeDeg; Sweet = s.Sweet; Axis = s.Axis;
            }
        }

        private List<Shot> Record(BatterLegLift lift, DuelPitchOutcome outcome, bool left, float after)
        {
            DisposeRig(); _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(left, false); _rig.LegLift = lift; for (int i = 0; i < 24; i++) _rig.Tick(Pose);
            var l = new List<Shot>(); void Step() { _rig.Tick(Pose); l.Add(new Shot(_rig)); }
            _rig.OnPitchWindup(0.47f); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Pose) Step();
            float x = left ? -0.05f : 0.05f; _rig.OnPitchReleased(-1f, outcome, new DuelPitchFlight(x, 0.75f, x, 0.75f, 0.47f, 0.4f, 0.1f, 135f));
            for (float t = 0f; t < 0.47f + after; t += Pose) Step();
            return l;
        }

        private static float KneeTop(List<Shot> l) { float k = 0f; foreach (var s in l) if (s.Swing && s.Clip < 0.70f) k = Mathf.Max(k, s.KneeY); return k; }

        /// <summary>高く上げる形はひざがベルトの高さ、普通はその手前、すり足は足が地面すれすれ。</summary>
        [Test]
        public void TheThreeFormsLookDifferent([Values(false, true)] bool left)
        {
            float high = KneeTop(Record(BatterLegLift.High, DuelPitchOutcome.FoulContact, left, 0.2f)), normal = KneeTop(Record(BatterLegLift.Normal, DuelPitchOutcome.FoulContact, left, 0.2f));
            var slide = Record(BatterLegLift.Slide, DuelPitchOutcome.FoulContact, left, 0.2f);
            Assert.That(high, Is.InRange(0.64f, 0.76f), "高く上げる: ひざの高さ[m]"); Assert.That(normal, Is.InRange(0.50f, 0.62f), "普通: ひざの高さ[m]"); Assert.That(KneeTop(slide), Is.LessThan(0.42f), "すり足: ひざの高さ[m]");
            foreach (var s in slide) if (s.Swing && s.Clip < 0.80f) Assert.That(s.FrontToe.y - slide[0].FrontToe.y, Is.LessThan(0.03f), $"すり足で足が浮いた（収録 {s.Clip:F2} 秒）");
        }

        /// <summary>どの形でも、バットは最初から最後まで同じ所を通り、着いた後の脚と頭も同じ＝当たり方が形で変わらない。</summary>
        [Test]
        public void TheBatAndTheBodyAfterLanding_AreTheSameInEveryForm([Values(false, true)] bool left, [Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.SwingMiss)] DuelPitchOutcome outcome)
        {
            var normal = Record(BatterLegLift.Normal, outcome, left, 0.4f);
            foreach (var lift in new[] { BatterLegLift.High, BatterLegLift.Slide })
            {
                var l = Record(lift, outcome, left, 0.4f); Assert.That(l.Count, Is.EqualTo(normal.Count)); int landed = 0;
                for (int i = 0; i < l.Count; i++)
                {
                    Assert.That(Vector3.Distance(l[i].Sweet, normal[i].Sweet), Is.LessThan(0.002f), $"{lift}: バットの芯（収録 {l[i].Clip:F2} 秒）"); Assert.That(Vector3.Angle(l[i].Axis, normal[i].Axis), Is.LessThan(0.2f), $"{lift}: バットの向き（収録 {l[i].Clip:F2} 秒）");
                    if (!l[i].Swing || l[i].Clip < 0.985f) continue;
                    landed++; Assert.That(Vector3.Distance(l[i].FrontAnkle, normal[i].FrontAnkle), Is.LessThan(0.002f), $"{lift}: 着いた前足"); Assert.That(Vector3.Distance(l[i].Head, normal[i].Head), Is.LessThan(0.002f), $"{lift}: 頭"); Assert.That(l[i].KneeDeg, Is.EqualTo(normal[i].KneeDeg).Within(0.5f), $"{lift}: 前ひざ");
                }
                Assert.That(landed, Is.GreaterThan(5), "前提: 着いた後が録れている");
            }
        }

        /// <summary>足を上げて下ろすまで、前足が跳ばず、地面へ入らず、軸足は動かない。見逃しは構えへ戻り切るまで見る。</summary>
        [Test]
        public void TheFrontFootMovesSmoothly_AndTheRearFootStays([Values(BatterLegLift.High, BatterLegLift.Normal, BatterLegLift.Slide)] BatterLegLift lift, [Values(false, true)] bool left, [Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.Take)] DuelPitchOutcome outcome)
        {
            var l = Record(lift, outcome, left, outcome == DuelPitchOutcome.Take ? 1.4f : 0.2f);
            for (int i = 2; i < l.Count; i++)
            {
                string at = $"（収録 {l[i].Clip:F2} 秒・打撃の収録={l[i].Swing}）";
                Assert.That((l[i].FrontAnkle - 2f * l[i - 1].FrontAnkle + l[i - 2].FrontAnkle).magnitude, Is.LessThan(0.07f), "前足が跳んだ" + at);
                Assert.That(l[i].FrontToe.y, Is.GreaterThan(l[0].FrontToe.y - 0.015f), "前足が地面へ入った" + at);
                if (l[i].Swing && l[i].Clip > 1.12f) continue;   // 当たった後は体に引かれて前へ出る
                var slip = l[i].RearToe - l[0].RearToe; Assert.That(new Vector2(slip.x, slip.z).magnitude, Is.LessThan(0.02f), "軸足が滑った" + at);
            }
        }
    }
}
