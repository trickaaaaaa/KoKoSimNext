using System.Collections.Generic;
using System.Linq;
using KokoSim.EditorTools;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>肩から腕が動いて見えること（design-18 §3.5.1d・オーナー指摘 2027-01-01）。</summary>
    public class ShoulderTests
    {
        private static DuelStageRig NewRig(bool left = false)
        {
            var rig = new DuelStageRig();
            if (!rig.Available) { rig.Dispose(); Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            rig.EnsureSize(64, 48);
            rig.SetHandedness(false, left);
            rig.Tick(0.001f);
            if (rig.SleeveTwistForTest(false, false) == null) { rig.Dispose(); Assert.Ignore("購入素体の無い端末"); }
            return rig;
        }

        [TearDown]
        public void TearDown() { DuelStageRig.PitcherShoulderOff = false; DuelStageRig.PitcherLaybackOff = false; DuelStageRig.PitcherElbowBehindOff = false; DuelStageRig.SleeveUntwistOff = false; }

        // ===== 袖の付け根 =====

        /// <summary>付け根の布は全部ひねり用の骨に付き、ひじへ向けて二の腕へ移る。ひじでは全部が二の腕。</summary>
        [Test]
        public void RollShare_FadesFromShoulderToElbow()
        {
            Assert.That(DuelVendorShoulder.RollShare(-0.3f), Is.EqualTo(1f));
            Assert.That(DuelVendorShoulder.RollShare(0.2f), Is.EqualTo(1f));
            Assert.That(DuelVendorShoulder.RollShare(0.6f), Is.InRange(0.3f, 0.7f));
            Assert.That(DuelVendorShoulder.RollShare(1f), Is.EqualTo(0f));
        }

        /// <summary>同じ場所の頂点（継ぎ目で分かれた点）は1点として扱う＝付き方や形をならしても継ぎ目が裂けない。</summary>
        [Test]
        public void Weld_JoinsPointsAtTheSamePlace()
        {
            var (of, pos) = DuelVendorShoulder.Weld(new[] { Vector3.zero, Vector3.one, new Vector3(0.00001f, 0f, 0f), new Vector3(0.002f, 0f, 0f) });
            Assert.That(pos.Length, Is.EqualTo(3));
            Assert.That(of[0], Is.EqualTo(of[2]));
            Assert.That(of[0], Is.Not.EqualTo(of[3]));
        }

        /// <summary>腕がねじれても、袖の付け根には1割ほどしか伝わらない。投手（左右）と打者で見る。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void Sleeve_DoesNotTwistWithTheArm(bool left)
        {
            using var rig = NewRig(left);
            float most = 0f;
            foreach (var t in new[] { 2.3f, 2.8f, 2.9f, 2.97f, 3.1f, 3.2f })
            {
                rig.PosePitcherAt(t);
                foreach (bool glove in new[] { false, true })
                {
                    var (arm, sleeve) = rig.SleeveTwistForTest(false, glove).Value;
                    most = Mathf.Max(most, Mathf.Abs(arm));
                    Assert.That(Mathf.Abs(sleeve), Is.LessThan(Mathf.Abs(arm) * 0.15f + 0.5f), $"投手 {t:0.00} グラブ側={glove}");
                }
            }
            Assert.That(most, Is.GreaterThan(40f), "投げる腕のねじれそのものが無い＝何も見ていない");

            rig.ResetForNewPlateAppearance();
            rig.OnPitchWindup(0.45f);
            for (float c = -rig.PitcherWindupSeconds; c < 0f; c += 1f / 30f) rig.Tick(1f / 30f);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.SwingMiss, new DuelPitchFlight(0f, 0.75f, 0f, 0.75f, 0.45f, 0.4f, 0.1f, 138f));
            most = 0f;
            for (float c = 0f; c < 0.7f; c += 1f / 30f)
            {
                rig.Tick(1f / 30f);
                foreach (bool l in new[] { true, false })
                {
                    var (arm, sleeve) = rig.SleeveTwistForTest(true, l).Value;
                    most = Mathf.Max(most, Mathf.Abs(arm));
                    Assert.That(Mathf.Abs(sleeve), Is.LessThan(Mathf.Abs(arm) * 0.15f + 0.5f), $"打者 {c:0.00} 左腕={l}");
                }
            }
            Assert.That(most, Is.GreaterThan(30f), "スイングの腕のねじれそのものが無い＝何も見ていない");
        }

        // ===== 投手の肩 =====

        /// <summary>鎖骨の上がりは、腕が上がるほど高くなる（戻らない・跳ばない）。</summary>
        [Test]
        public void ShoulderRise_GrowsWithTheArm()
        {
            Assert.That(DuelStageRig.ShoulderRiseFor(0f), Is.EqualTo(-15f));
            Assert.That(DuelStageRig.ShoulderRiseFor(90f), Is.EqualTo(10f).Within(0.01f));
            Assert.That(DuelStageRig.ShoulderRiseFor(150f), Is.EqualTo(20f).Within(0.01f));
            for (float d = 1f; d <= 170f; d++) Assert.That(DuelStageRig.ShoulderRiseFor(d) - DuelStageRig.ShoulderRiseFor(d - 1f), Is.InRange(0f, 0.7f), d + "度");
        }

        /// <summary>
        /// どの投げ方でも、腕を上げている間は肩が収録より高くなる。腕の向きは変えず、球を離す所も変えない。左投手も同じ。
        /// </summary>
        [Test]
        public void PitcherShoulder_RisesWithTheArm_ButTheReleaseStays([Values(false, true)] bool left)
        {
            using var rig = NewRig(left);
            DuelStageRig.PitcherLaybackOff = DuelStageRig.PitcherElbowBehindOff = true;   // しなりと、ひじを前へ出す直しは、腕の向きを変えるので下で別に見る
            foreach (PitcherFormKind kind in System.Enum.GetValues(typeof(PitcherFormKind)))
            {
                rig.SetPitchingForm(PitcherForms.Load(kind, false));
                (float Shoulder, Vector3 Arm, Vector3 Hand) At(float t, bool off)
                {
                    DuelStageRig.PitcherShoulderOff = off;
                    rig.PosePitcherAt(0f); rig.PosePitcherAt(t);
                    Vector3 B(HumanBodyBones b) => rig.PitcherAnimator.GetBoneTransform(b).position;
                    return (B(HumanBodyBones.RightUpperArm).y - B(HumanBodyBones.Neck).y, (B(HumanBodyBones.RightLowerArm) - B(HumanBodyBones.RightUpperArm)).normalized, B(HumanBodyBones.RightHand));
                }
                float most = 0f;
                foreach (var t in new[] { 2.5f, 2.6f, 2.7f, 2.8f, 2.867f })
                {
                    var was = At(t, true); var now = At(t, false);
                    most = Mathf.Max(most, now.Shoulder - was.Shoulder);
                    Assert.That(now.Shoulder, Is.GreaterThan(was.Shoulder - 0.002f), $"{kind} {t:0.00} 肩が下がった");
                    Assert.That(Vector3.Angle(now.Arm, was.Arm), Is.LessThan(0.5f), $"{kind} {t:0.00} 腕の向きが変わった");
                }
                if (kind != PitcherFormKind.LowSink) Assert.That(most, Is.GreaterThan(0.025f), kind + " 肩が上がっていない");   // 沈み込む形は、この間ずっと腕を下げている
                Assert.That(Vector3.Distance(At(2.97f, false).Hand, At(2.97f, true).Hand), Is.LessThan(0.01f), kind + " 球を離す所が動いた");
            }
        }

        /// <summary>しなりとひじの場所まで、フォームの側で作ってある投げ方（収録の腕を使わないので、「補正しないと足りない」という前提が当てはまらない）。</summary>
        private static bool ShapesItsOwnArm(PitcherFormKind kind) => kind is PitcherFormKind.StillBalance or PitcherFormKind.HighKick;

        // ===== しなり（投げる肩の回旋） =====

        /// <summary>
        /// どの投げ方でも、球を離す直前に前腕が背中側へ倒れ込み（外旋150度以上・ひじは直角くらい）、そこから離す瞬間へ一気に戻る。
        /// 収録のままだと前腕は真上（約100度まで）で止まる。球を離す所は変わらない。左投手も同じ。
        /// </summary>
        [Test]
        public void ThrowingArm_LaysBack_ThenWhipsThrough([Values(false, true)] bool left)
        {
            using var rig = NewRig(left);
            foreach (PitcherFormKind kind in System.Enum.GetValues(typeof(PitcherFormKind)))
            {
                rig.SetPitchingForm(PitcherForms.Load(kind, false));
                (float Most, float Bend, float At) Peak(bool off)
                {
                    DuelStageRig.PitcherLaybackOff = off;
                    var best = (Most: -999f, Bend: 0f, At: 0f);
                    for (float t = 2.84f; t <= 2.9601f; t += 0.01f)
                    {
                        rig.PosePitcherAt(0f); rig.PosePitcherAt(t);
                        var (deg, bend, _, _) = rig.ThrowingShoulderForTest().Value;
                        if (deg > best.Most) best = (deg, bend, t);
                    }
                    return best;
                }
                var was = Peak(true); var now = Peak(false);
                if (!ShapesItsOwnArm(kind)) Assert.That(was.Most, Is.LessThan(125f), kind + " 収録にもうしなりがある＝補正が要らない");
                Assert.That(now.Most, Is.GreaterThan(150f), kind + " 前腕が倒れていない");
                Assert.That(now.At, Is.InRange(2.90f, 2.95f), kind + " 倒れ切る時刻");
                Assert.That(now.Bend, Is.InRange(55f, 95f), kind + " ひじの曲がり");

                Vector3 Hand(bool off) { DuelStageRig.PitcherLaybackOff = off; rig.PosePitcherAt(0f); rig.PosePitcherAt(2.97f); return rig.PitcherAnimator.GetBoneTransform(HumanBodyBones.RightHand).position; }
                Assert.That(Vector3.Distance(Hand(true), Hand(false)), Is.LessThan(0.01f), kind + " 球を離す所が動いた");
            }
        }

        /// <summary>
        /// どの投げ方でも、腕を上げてから球を離すまで、ひじが両肩を結ぶ線より大きく背中側へ入らない（オーナー指摘 2027-01-01「故障しそうな投げ方に見える」）。
        /// 腕を引く間は27度まで、しなりの瞬間からはほぼ線の上。収録のままだと50度を超える。
        /// </summary>
        [Test]
        public void Elbow_NeverGoesFarBehindTheBack([Values(false, true)] bool left)
        {
            using var rig = NewRig(left);
            foreach (PitcherFormKind kind in System.Enum.GetValues(typeof(PitcherFormKind)))
            {
                rig.SetPitchingForm(PitcherForms.Load(kind, false));
                float was = 0f;
                for (float t = 2.62f; t <= 3.0001f; t += 0.02f)
                {
                    (float Deg, float Rise) At(bool off) { DuelStageRig.PitcherElbowBehindOff = off; rig.PosePitcherAt(0f); rig.PosePitcherAt(t); var v = rig.ThrowingShoulderForTest().Value; return (v.Elbow, v.Rise); }
                    was = Mathf.Min(was, At(true).Deg);
                    var (deg, rise) = At(false);
                    if (rise < 50f) continue;   // 腕を下ろしている間は、前後の向きが決まらない
                    Assert.That(deg, Is.GreaterThan(t < 2.92f ? -27f : -3f), $"{kind} {t:0.00}");
                }
                if (!ShapesItsOwnArm(kind)) Assert.That(was, Is.LessThan(-40f), kind + " 収録はもう背中側に入っていない＝直しが要らない");
            }
        }

        /// <summary>しなりは、なめらかに入って、球を離す瞬間には消えている。</summary>
        [Test]
        public void Layback_IsGoneAtTheRelease()
        {
            Assert.That(DuelStageRig.LaybackWeight(-0.3f), Is.Zero);
            Assert.That(DuelStageRig.LaybackWeight(-0.045f), Is.GreaterThan(0.95f));
            Assert.That(DuelStageRig.LaybackWeight(0f), Is.Zero);
            Assert.That(DuelStageRig.LaybackWeight(0.1f), Is.Zero);
        }
    }
}
