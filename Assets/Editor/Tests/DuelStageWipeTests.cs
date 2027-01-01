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

        /// <summary>正面を向いて立ち終わって（つなぎの0.3秒が済んで）からぬぐい始める。足の位置を測る検査用。</summary>
        private DuelStageRig WipingFromStand(bool left)
        {
            var rig = AtPlateAppearanceHead(left);
            if (!rig.PreparePitcherWipe()) Assert.Ignore("汗ぬぐいの収録か帽子が無い端末");
            for (float t = 0f; t < 0.5f; t += Pose) rig.Tick(Pose);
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
            foreach (var p in Play(Wiping(left), 3.5f))
            {
                if (!p.CapHeld) continue;
                n++;
                foreach (var (name, arm) in new[] { ("投げる腕", p.Throwing), ("グラブの腕", p.Glove) })
                {
                    Assert.That(arm.TwistDeg, Is.LessThanOrEqualTo(25f), $"{name}: 二の腕のねじれ t={p.Time:F2}");
                    // 2027-01-01 に袖の付け根を3mm細くした（design-18 §3.5.1d）＝同じだけ細っても割合は大きく出る（前 0.76cm・今 0.88cm）
                    Assert.That(arm.SleeveGirth, Is.GreaterThanOrEqualTo(0.83f), $"{name}: 袖の付け根の太さ t={p.Time:F2}");
                    Assert.That(arm.CuffTwistDeg, Is.LessThan(90f), $"{name}: 袖口がつぶれて手首の肌が突き出る t={p.Time:F2}");
                }
            }
            Assert.That(n, Is.GreaterThan(24), "前提: 帽子を脱いでいる間を測っている");
        }

        /// <summary>帽子を脱いだまま、投げる腕の袖 → グラブの腕の袖の順にぬぐう（オーナー指示 2026-12-29）。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void BothSleevesWipeTheForehead_InOrder(bool left)
        {
            int first = 0, second = 0;
            foreach (var p in Play(Wiping(left), 2.6f))
            {
                bool a = p.Time >= 0.76f && p.Time <= 1.27f, b = p.Time >= 1.76f && p.Time <= 2.27f;
                if (!a && !b) continue;
                if (a) first++; else second++;
                Assert.That(p.CapHeld, Is.True, $"帽子は脱いだまま t={p.Time:F2}");
                var (arm, other) = a ? (p.Throwing, p.Glove) : (p.Glove, p.Throwing);
                Assert.That(arm.ToForeheadM, Is.InRange(0.02f, 0.06f), $"ぬぐう前腕の芯と額の距離 t={p.Time:F2}");
                Assert.That(other.ToForeheadM, Is.GreaterThan(0.2f), $"もう片方の腕は顔から離れている t={p.Time:F2}");
                Assert.That(arm.ShoulderUpM - other.ShoulderUpM, Is.GreaterThan(0.02f), $"腕を上げるぶん肩も上がる t={p.Time:F2}");
            }
            Assert.That(first, Is.GreaterThanOrEqualTo(5)); Assert.That(second, Is.GreaterThanOrEqualTo(5));
        }

        /// <summary>帽子を持ち替えずに横へ下ろすので、上がってくるグラブとぶつからない。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void GloveDoesNotHitTheCap(bool left)
        {
            foreach (var p in Play(Wiping(left), 2.9f))
                if (p.CapHeld) Assert.That(p.GloveToCapM, Is.GreaterThan(0.24f), $"グラブの手と帽子の中心の距離 t={p.Time:F2}");
        }

        /// <summary>帽子は手から離れて見えず、かぶり直したら元の場所に戻る。脱いでいる間は頭上の渦巻きを消す。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CapStaysInTheHand_AndReturnsToTheHead(bool left)
        {
            var rig = Wiping(left); bool held = false, back = false; float far = 0f, last = 1f;
            for (float t = 0f; t < 3.5f; t += Pose)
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
            foreach (var p in Play(Wiping(left), 3.2f))
                if (p.Time >= 0.33f && p.Time <= 3.07f)
                    Assert.That(p.HandFromFaceM, Is.GreaterThan(0.08f), $"手が顔に重なる t={p.Time:F2}");
        }

        // ---- 足腰 ----

        /// <summary>腕を上げる前に、反対の足へ体重が移っている（オーナー承認 2026-12-29）。腰は足より先に止まったままにならない。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WeightMovesToTheOtherFoot_BeforeEachArmGoesUp(bool left)
        {
            var rig = WipingFromStand(left); float start = rig.MeasureWipe().HipSideM;   // 動き出す前。右を正とする（左投げは鏡に映るので、骨の名前で見れば同じ向き）
            var l = Play(rig, 3.5f); float At(float t) { var b = l[0]; foreach (var p in l) if (Mathf.Abs(p.Time - t) < Mathf.Abs(b.Time - t)) b = p; return b.HipSideM; }
            Assert.That(At(0.42f) - start, Is.LessThan(-0.035f), "脱ぎ始める時には、グラブ側の足へ載っている");
            Assert.That(At(1.0f) - start, Is.LessThan(-0.035f), "投げる腕でぬぐう間");
            Assert.That(At(1.67f) - start, Is.GreaterThan(0.035f), "グラブの腕が上がり切る前に、投げる側の足へ載っている");
            Assert.That(At(2.0f) - start, Is.GreaterThan(0.035f), "グラブの腕でぬぐう間");
            Assert.That(At(3.45f) - start, Is.EqualTo(0f).Within(0.008f), "横を向く前に真ん中へ戻る");
        }

        /// <summary>足は着いた場所から滑らず、抜けた側のひざだけが緩む。脚は伸び切らない。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void FeetStayPlanted_AndTheFreeKneeBends(bool left)
        {
            var l = Play(WipingFromStand(left), 3.45f); var first = l[0];
            foreach (var p in l)
            {
                Assert.That(Vector3.Distance(p.LeftToe, first.LeftToe), Is.LessThan(0.004f), $"左足が滑った t={p.Time:F2}");
                Assert.That(Vector3.Distance(p.RightToe, first.RightToe), Is.LessThan(0.004f), $"右足が滑った t={p.Time:F2}");
                Assert.That(Mathf.Min(p.LeftKneeDeg, p.RightKneeDeg), Is.GreaterThan(8f), $"脚が伸び切った t={p.Time:F2}");
                if (p.Time > 0.7f && p.Time < 1.1f) Assert.That(p.RightKneeDeg - p.LeftKneeDeg, Is.GreaterThan(6f), $"投げる側のひざが緩む t={p.Time:F2}");
                if (p.Time > 1.7f && p.Time < 2.1f) Assert.That(p.LeftKneeDeg - p.RightKneeDeg, Is.GreaterThan(6f), $"グラブ側のひざが緩む t={p.Time:F2}");
            }
        }

        /// <summary>ぬぐう間に腰が止まりきらず、横を向く前に沈んでから伸びる。1コマで飛ばない。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void HipsKeepMoving_AndSinkBeforeTheTurn(bool left)
        {
            var l = Play(WipingFromStand(left), DuelStageRig.PitcherWipeTotalSeconds); float still = 0f, longest = 0f, low = 9f;
            for (int i = 1; i < l.Count; i++)
            {
                float d = Vector3.Distance(l[i].Hips, l[i - 1].Hips);
                if (l[i].Time < 3.5f) { still = d < 0.0005f ? still + Pose : 0f; longest = Mathf.Max(longest, still); }
                if (l[i].Time < 3.5f) Assert.That(d, Is.LessThan(0.07f), $"腰が1コマで飛んだ t={l[i].Time:F2}");
                if (l[i].Time > 3.6f && l[i].Time < 4.0f) low = Mathf.Min(low, l[i].Hips.y);
            }
            Assert.That(longest, Is.LessThan(0.45f), "腰が止まったままの時間");
            Assert.That(l[^1].Hips.y - low, Is.GreaterThan(0.02f), "沈んでから伸びてセットに入る");
        }

        // ---- 長さ ----

        /// <summary>1球目までの間は、ぬぐう打席だけ延びる（いつもは1.8秒）。2倍速では半分になる。</summary>
        [TestCase(1f, true, 4.65f)]
        [TestCase(2f, true, 2.325f)]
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
            [Values(0.2f, 1.0f, 2.0f, 2.6f, 3.9f)] float at)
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
                for (float t = 0f; t < 6f; t += Pose) rig.Tick(Pose);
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
