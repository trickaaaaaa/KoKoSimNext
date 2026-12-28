using System;
using System.Collections.Generic;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 動揺した投手が打席の頭で汗をぬぐう動き（issue #3312）の見張り。どれも壊れても例外は出ず、絵が変になるだけの類。
    /// 素体・収録が無い端末ではリグが組めないので Ignore する。
    /// 回し方: python3 tools/run-editmode-tests.py DuelStageWipeTests
    /// </summary>
    public class DuelStageWipeTests
    {
        private const float Dt = 1f / 60f;
        private const float Pose = 1f / DuelStageRig.PoseFps;
        private readonly List<DuelStageRig> _rigs = new();

        [TearDown]
        public void DisposeRigs() { foreach (var r in _rigs) r.Dispose(); _rigs.Clear(); }

        private DuelStageRig AtPlateAppearanceHead(bool left, bool rattled = true)
        {
            var rig = new DuelStageRig(); _rigs.Add(rig);
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(320, 180);
            rig.SetHandedness(false, left);
            for (int i = 0; i < 12; i++) rig.Tick(Pose);
            rig.ResetForNewPlateAppearance();
            rig.SetPitcherRattled(rattled);
            return rig;
        }

        private DuelStageRig Wiping(bool left)
        {
            var rig = AtPlateAppearanceHead(left);
            if (!rig.PreparePitcherWipe()) Assert.Ignore("汗ぬぐいの収録か帽子が無い端末");
            rig.RunPitcherWipe();
            return rig;
        }

        private static List<DuelStageRig.WipeProbe> Play(DuelStageRig rig, float seconds)
        {
            var l = new List<DuelStageRig.WipeProbe>();
            for (float t = 0f; t < seconds; t += Pose) { rig.Tick(Pose); l.Add(rig.MeasureWipe()); }
            return l;
        }

        // ---- 動き ----

        /// <summary>肩と袖のつながりを崩さない（オーナーの指摘「ちょっと肩と袖の繋がりが不自然かな」）。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void SleeveKeepsItsShape_WhileTheCapIsOff(bool left)
        {
            int n = 0;
            foreach (var p in Play(Wiping(left), 2.4f))
            {
                if (!p.CapHeld) continue;
                n++;
                Assert.That(p.ArmTwistDeg, Is.LessThanOrEqualTo(25f), $"二の腕のねじれ t={p.Time:F2}");
                Assert.That(p.SleeveGirth, Is.GreaterThanOrEqualTo(0.85f), $"袖の付け根の太さ t={p.Time:F2}");
                Assert.That(p.CuffTwistDeg, Is.LessThan(90f), $"袖口がつぶれて手首の肌が突き出る t={p.Time:F2}");
            }
            Assert.That(n, Is.GreaterThan(12), "前提: 帽子を脱いでいる間を測っている");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ForearmWipesTheForehead(bool left)
        {
            int n = 0;
            foreach (var p in Play(Wiping(left), 1.4f))
            {
                if (p.Time < 0.76f || p.Time > 1.27f) continue;
                n++;
                Assert.That(p.ForearmToForeheadM, Is.InRange(0.02f, 0.06f), $"前腕の芯と額の距離 t={p.Time:F2}");
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(5));
        }

        /// <summary>帽子は手から離れて見えず、かぶり直したら元の場所に戻る。脱いでいる間は頭上の渦巻きを消す。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CapStaysInTheHand_AndReturnsToTheHead(bool left)
        {
            var rig = Wiping(left); bool held = false, back = false; float far = 0f, last = 1f;
            for (float t = 0f; t < 2.4f; t += Pose)
            {
                rig.Tick(Pose); var p = rig.MeasureWipe();
                if (p.CapHeld)
                {
                    held = true; far = Mathf.Max(far, p.CapOffsetM); last = p.CapOffsetM;
                    Assert.That(p.PinchToBrimM, Is.LessThan(0.01f), $"帽子が指先から離れた t={p.Time:F2}");
                    if (p.Time > 0.75f) Assert.That(rig.SwirlAlphaForTest, Is.EqualTo(0f), "脱いでいる間は渦巻きを消す");
                    continue;
                }
                back |= held;
                Assert.That(p.CapOffsetM, Is.LessThan(1e-4f), $"帽子の位置 t={p.Time:F2}");
                Assert.That(p.CapOffsetDeg, Is.LessThan(0.1f), $"帽子の向き t={p.Time:F2}");
            }
            Assert.That(back, Is.True, "脱いでかぶり直した");
            Assert.That(far, Is.GreaterThan(0.2f), "頭から離れるまで持ち上げる");
            Assert.That(last, Is.LessThan(0.03f), "かぶり直す瞬間に帽子が飛ばない");
        }

        /// <summary>つばは横からつまむ＝手が顔の前を通らない。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void HandStaysBesideTheFace_WhenTakingTheCap(bool left)
        {
            foreach (var p in Play(Wiping(left), 2.1f))
                if (p.Time >= 0.33f && p.Time <= 1.95f)
                    Assert.That(p.HandFromFaceM, Is.GreaterThan(0.08f), $"手が顔に重なる t={p.Time:F2}");
        }

        // ---- 長さ ----

        /// <summary>1球目までの間は、ぬぐう打席だけ延びる（いつもは1.8秒）。2倍速では半分になる。</summary>
        [TestCase(1f, true, 3.55f)]
        [TestCase(2f, true, 1.775f)]
        [TestCase(1f, false, 1.8f)]
        [TestCase(2f, false, 0.9f)]
        public void FirstPitchWaitsOnlyWhileWiping(float speed, bool rattled, float expected)
        {
            var rig = AtPlateAppearanceHead(false, rattled);
            if (rig.PreparePitcherWipe() != rattled) { if (rattled) Assert.Ignore("汗ぬぐいの収録か帽子が無い端末"); Assert.Fail("動揺していないのに始まった"); }
            float clock = 0f, real = 0f;
            for (int i = 0; i < 600; i++)
            {
                rig.Tick(Dt * speed); real += Dt;
                bool waiting = rig.PitcherWiping; rig.RunPitcherWipe();
                clock += Dt * speed;
                if (MatchLiveController.WindowElapsed(ref clock, 1.8f, waiting, out _)) break;
            }
            Assert.That(real, Is.EqualTo(expected).Within(3f * Dt));
            Assert.That(rig.PitcherAtSetForTest, Is.True, "セットで止まってから投げる");
        }

        /// <summary>動き出しの合図（窓の時計が回り始める）までは、正面を向いて待つ。</summary>
        [Test]
        public void WaitsForTheStart()
        {
            var rig = AtPlateAppearanceHead(false);
            if (!rig.PreparePitcherWipe()) Assert.Ignore("汗ぬぐいの収録か帽子が無い端末");
            foreach (var p in Play(rig, 3f)) { Assert.That(p.Time, Is.EqualTo(0f)); Assert.That(p.CapHeld, Is.False); }
            Assert.That(rig.PitcherWiping, Is.True);
        }

        // ---- 出す条件 ----

        [TestCase(true, false, "a", null, true)]
        [TestCase(true, false, "b", "a", true)]     // 動揺が続いている間の、次の打者
        [TestCase(true, false, "a", "a", false)]    // 同じ打席の窓を開け直した
        [TestCase(false, false, "a", null, false)]  // 動揺していない
        [TestCase(true, true, "a", null, false)]    // 高速試合モード
        public void WipesOncePerPlateAppearance(bool rattled, bool fast, string key, string last, bool expected)
            => Assert.That(MatchLiveController.ShouldWipe(rattled, fast, key, last), Is.EqualTo(expected));

        // ---- 途中で切れたとき・その後 ----

        private static readonly Dictionary<string, Action<DuelStageRig>> Cuts = new()
        {
            ["動揺が解けた（伝令・継投・高速試合モード）"] = r => r.SetPitcherRattled(false),
            ["左右の入れ替え"] = r => r.SetHandedness(false, true),
            ["打席の仕切り直し"] = r => r.ResetForNewPlateAppearance(),
            ["振りかぶり"] = r => r.OnPitchWindup(0.45f),
        };

        [Test]
        public void CutInTheMiddle_PutsTheCapAndThePitcherBack(
            [Values("動揺が解けた（伝令・継投・高速試合モード）", "左右の入れ替え", "打席の仕切り直し", "振りかぶり")] string cut,
            [Values(0.2f, 1.0f, 1.6f, 2.8f)] float at)
        {
            var rig = Wiping(false); Play(rig, at);
            Assert.That(rig.PitcherWiping, Is.True, "前提: ぬぐう途中");
            Cuts[cut](rig);
            Assert.That(rig.PitcherWiping, Is.False);
            var p = rig.MeasureWipe();
            Assert.That(p.CapHeld, Is.False); Assert.That(p.CapOffsetM, Is.LessThan(1e-4f)); Assert.That(p.CapOffsetDeg, Is.LessThan(0.1f));
            if (cut != "振りかぶり") Assert.That(rig.PitcherAtSetForTest, Is.True, "セットの姿勢・球は手の中");
        }

        /// <summary>ぬぐった後の投球フォームは、ぬぐわない投球と同じ。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DeliveryAfterWiping_IsTheSameAsUsual(bool left)
        {
            // リグは同時に1つしか作れない（新しいほうが前の舞台を片付ける）ので、順に録って比べる
            List<(float ClipTime, Vector3 Hips, Quaternion[] Bones)> Delivery(DuelStageRig rig)
            {
                for (int i = 0; i < 60; i++) rig.Tick(Pose);
                Assert.That(rig.PitcherWiping, Is.False, "前提: ぬぐい終わった");
                rig.OnPitchWindup(0.45f); var l = new List<(float, Vector3, Quaternion[])>();
                for (float t = 0f; t < DuelStageRig.WindupSeconds; t += Pose) { rig.Tick(Pose); l.Add(rig.PitcherPoseForTest()); }
                return l;
            }
            var wiped = Delivery(Wiping(left)); var usual = Delivery(AtPlateAppearanceHead(left));
            for (int k = 0; k < usual.Count; k++)
            {
                var (ta, ha, qa) = wiped[k]; var (tb, hb, qb) = usual[k];
                Assert.That(ta, Is.EqualTo(tb).Within(1e-3f));
                Assert.That(Vector3.Distance(ha, hb), Is.LessThan(0.01f), $"腰の位置 収録{ta:F2}秒");
                for (int i = 0; i < qa.Length; i++) Assert.That(Quaternion.Angle(qa[i], qb[i]), Is.LessThan(1f), $"骨{i} 収録{ta:F2}秒");
            }
        }
    }
}
