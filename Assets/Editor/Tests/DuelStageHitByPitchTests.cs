using System.Collections.Generic;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 死球の場面（issue #3306・設計書18 §7-2）の見張り。どれも壊れても例外もログも出ず絵が変になるだけの類。
    /// 素体・収録が無い端末ではリグが組めないので Ignore する。
    /// 回し方: python3 tools/run-editmode-tests.py DuelStageHitByPitchTests
    /// </summary>
    public class DuelStageHitByPitchTests
    {
        private const float Dt = 1f / 60f;
        private DuelStageRig _rig;

        [SetUp]
        public void BuildRig()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; return; }
            _rig.EnsureSize(320, 180);
            for (int i = 0; i < 24; i++) _rig.Tick(1f / DuelStageRig.PoseFps);
        }

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private DuelStageRig Rig
        {
            get
            {
                if (_rig == null) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                return _rig;
            }
        }

        /// <summary>球の高さ（腕 1.25・背中 0.85・足 0.30）。</summary>
        public static readonly object[] Cases =
        {
            new object[] { 1.25f, false }, new object[] { 1.25f, true },
            new object[] { 0.85f, false }, new object[] { 0.85f, true },
            new object[] { 0.30f, false }, new object[] { 0.30f, true },
        };

        private DuelStageRig Pitch(bool batterLeft, float plateY, bool record)
        {
            var rig = Rig;
            rig.SetHandedness(batterLeft, false);
            for (int i = 0; i < 12; i++) rig.Tick(1f / DuelStageRig.PoseFps);
            if (!rig.HbAssetsAvailableForTest) Assert.Ignore("死球の収録（Type03/04・球審のタイム）が無い端末");
            rig.OnPitchWindup(0.45f);
            for (float t = Dt; t < DuelStageRig.WindupSeconds + 1e-4f; t += Dt) rig.Tick(Dt);
            rig.HbRecordForTest = record;
            var pitch = new DuelPitchFlight(0f, plateY, 0f, plateY, 0.45f, 0.05f, 0.2f, 130f);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.HitByPitch, pitch, null);
            Assert.That(rig.HbActiveForTest, Is.True, "死球の場面が始まらない");
            return rig;
        }

        private static void RunToEnd(DuelStageRig rig, System.Action<DuelStageRig> perTick = null)
        {
            for (int i = 0; i < 60 * 12 && rig.HbTimeForTest < rig.HbEndTimeForTest + 0.1f; i++)
            {
                rig.Tick(Dt);
                perTick?.Invoke(rig);
            }
        }

        // ---- 長さ ----

        [TestCaseSource(nameof(Cases))]
        public void HoldsTheResultForAbout3p8Seconds(float plateY, bool left)
        {
            var rig = Pitch(left, plateY, false);
            Assert.That(rig.PendingResultHoldSeconds, Is.InRange(3.6f, 4.0f), "当たってから約3.8〜3.9秒の据え置きを画面側へ渡していない");
        }

        // ---- 避け始め ----

        [TestCaseSource(nameof(Cases))]
        public void AvoidingStartsNoEarlierThan0p3SecondsBeforeTheHit(float plateY, bool left)
        {
            var rig = Pitch(left, plateY, false);
            float started = -1f;
            for (int i = 0; i < 120 && started < 0f; i++)
            {
                rig.Tick(Dt);
                if (rig.HbStageForTest >= 1) started = rig.HbTimeForTest;
            }
            Assert.That(started, Is.GreaterThan(0f), "避け始めない");
            float lead = rig.HbHitTimeForTest - started;
            Assert.That(lead, Is.LessThanOrEqualTo(0.3f), $"当たる {lead:F2} 秒前から体が動いている（0.3 秒より早い）");
            Assert.That(lead, Is.GreaterThan(0.1f), $"避け始めが遅すぎる（当たる {lead:F2} 秒前）");
        }

        // ---- 足 ----

        [TestCaseSource(nameof(Cases))]
        public void FeetStayWhereTheStanceWas_AndPlantedFeetDoNotSlide(float plateY, bool left)
        {
            var rig = Pitch(left, plateY, true);
            (Vector3 L, Vector3 R) before = default;
            bool have = false, first = true;
            (Vector3 L, Vector3 R) after = default;
            for (int i = 0; i < 120 && !have; i++)
            {
                var f = rig.HbBatterFeetForTest();
                if (rig.HbStageForTest < 1) before = (f.Left, f.Right);
                rig.Tick(Dt);
                if (rig.HbStageForTest >= 1 && first)
                {
                    first = false;
                    var g = rig.HbBatterFeetForTest(); after = (g.Left, g.Right); have = true;
                }
            }
            Assert.That(have, "避け始めない");
            Assert.That(Horizontal(after.L - before.L), Is.LessThan(0.05f), "避け始めで左足が構えの場所から飛んだ");
            Assert.That(Horizontal(after.R - before.R), Is.LessThan(0.05f), "避け始めで右足が構えの場所から飛んだ");

            RunToEnd(rig);
            var s = rig.HbSamplesForTest;
            Assert.That(s.Count, Is.GreaterThan(20));
            for (int i = 1; i < s.Count; i++)
            {
                if (Horizontal(s[i].RawL - s[i - 1].RawL) < 0.012f)
                    Assert.That(Horizontal(s[i].FootL - s[i - 1].FootL), Is.LessThan(0.015f), $"着いている左足が滑った（{i}コマ目・収録 {s[i].ClipTime:F2} 秒）");
                if (Horizontal(s[i].RawR - s[i - 1].RawR) < 0.012f)
                    Assert.That(Horizontal(s[i].FootR - s[i - 1].FootR), Is.LessThan(0.015f), $"着いている右足が滑った（{i}コマ目・収録 {s[i].ClipTime:F2} 秒）");
            }
        }

        private static float Horizontal(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        // ---- 球と体 ----

        [TestCaseSource(nameof(Cases))]
        public void TheBallTouchesTheBodyAtTheHit_AndNeverGoesThroughIt(float plateY, bool left)
        {
            var rig = Pitch(left, plateY, false);
            float minBefore = float.MaxValue, atHit = float.NaN;
            int prevStage = 0;
            for (int i = 0; i < 120 && float.IsNaN(atHit); i++)
            {
                rig.Tick(Dt);
                int st = rig.HbStageForTest;
                float d = rig.HbBallToBodySurfaceForTest();
                if (st >= 2 && prevStage < 2) atHit = d;
                else if (rig.HbTimeForTest > 0.1f) minBefore = Mathf.Min(minBefore, d);
                prevStage = st;
            }
            Assert.That(atHit, Is.Not.NaN, "当たらない");
            if (Mathf.Abs(atHit) >= 0.05f) Assert.Fail("DUMP " + rig.HbDumpForTest());
            Assert.That(Mathf.Abs(atHit), Is.LessThan(0.05f), $"当たる瞬間の球と体の表面の距離が {atHit * 100f:F1}cm");
            Assert.That(minBefore, Is.GreaterThan(-0.03f), $"球が体を突き抜けた（最も深いところ {minBefore * 100f:F1}cm）");
        }

        // ---- 歩き出す向き ----

        [TestCaseSource(nameof(Cases))]
        public void TheBatterWalksOffTowardFirstBase(float plateY, bool left)
        {
            var rig = Pitch(left, plateY, true);
            RunToEnd(rig);
            var s = rig.HbSamplesForTest;
            Assert.That(s.Count, Is.GreaterThan(20));
            var last = s[s.Count - 1];
            // 歩き終わりの 0.4 秒ぶんの動き
            int k = s.Count - 1;
            while (k > 0 && s[k].Since > last.Since - 0.4f) k--;
            var walk = last.Hips - s[k].Hips;
            Assert.That(Horizontal(walk), Is.GreaterThan(0.1f), "歩いていない");
            var tr = new System.Text.StringBuilder();
            foreach (var q in s) if (Mathf.Abs(q.Since % 0.5f) < 0.045f) tr.Append($"[{q.Since:F1}s clip{q.ClipTime:F1} ({q.Hips.x:F2},{q.Hips.z:F2})]");
            Assert.Fail($"DUMP align={rig.HbAlignTurnForTest:F0} {tr} walk=({walk.x:F2},{walk.z:F2}) hips=({last.Hips.x:F2},{last.Hips.z:F2}) since={last.Since:F2} clip={last.ClipTime:F2} first=({s[0].Hips.x:F2},{s[0].Hips.z:F2})");
            float deg = DuelStageRig.HbAngleToFirstForTest(walk, last.Hips);
            Assert.That(deg, Is.LessThanOrEqualTo(15f), $"歩き出す向きが一塁から {deg:F0} 度ずれている");
        }

        // ---- 次の打者 ----

        [TestCaseSource(nameof(Cases))]
        public void NextBatter_FirstFrame_HasTheBatInHand_PitcherAtSet_BallInPitchersHand(float plateY, bool left)
        {
            var rig = Pitch(left, plateY, false);
            RunToEnd(rig);
            rig.ResetForNewPlateAppearance();
            rig.Tick(Dt);
            Assert.That(rig.HbActiveForTest, Is.False, "場面が残っている");
            Assert.That(rig.BatActiveForTest, Is.True, "バットが見えない");
            Assert.That(rig.HbBatToHandForTest(), Is.LessThan(0.06f), "バットが手に無い");
            Assert.That(rig.PitcherTimeForTest, Is.LessThan(0.2f), "投手がセットに戻っていない");
            Assert.That(rig.HbBallHeldForTest, Is.True, "球が投手の手に無い");
            Assert.That(rig.PendingResultHoldSeconds, Is.EqualTo(0f), "据え置きが次の打席へ残った");
        }

        [Test]
        public void Interrupted_ByANewPlateAppearance_LeavesNothingBehind()
        {
            var rig = Pitch(false, 0.85f, false);
            for (int i = 0; i < 90; i++) rig.Tick(Dt);
            rig.ResetForNewPlateAppearance();
            rig.Tick(Dt);
            Assert.That(rig.HbActiveForTest, Is.False);
            Assert.That(rig.HbBatToHandForTest(), Is.LessThan(0.06f));
            Assert.That(rig.HbBallHeldForTest, Is.True);
        }

        // ---- 打者の左右が替わる瞬間のバット ----

        [Test]
        public void BatFollowsTheHand_TheMomentTheBatterSwitchesSides()
        {
            var rig = Rig;
            rig.SetHandedness(false, false);
            for (int i = 0; i < 12; i++) rig.Tick(1f / DuelStageRig.PoseFps);
            rig.SetHandedness(true, false);
            Assert.That(rig.HbBatToHandForTest(), Is.LessThan(0.06f), "左右が替わった瞬間にバットが元の場所に残った（右→左）");
            for (int i = 0; i < 12; i++) rig.Tick(1f / DuelStageRig.PoseFps);
            rig.SetHandedness(false, false);
            Assert.That(rig.HbBatToHandForTest(), Is.LessThan(0.06f), "左右が替わった瞬間にバットが元の場所に残った（左→右）");
        }
    
        [TestCase(false, 0f)] [TestCase(false, 45f)] [TestCase(false, 90f)]
        [TestCase(true, 0f)] [TestCase(true, -45f)] [TestCase(true, 45f)] [TestCase(true, -85f)] [TestCase(true, 85f)]
        public void ZZ_Experiment(bool left, float turn)
        {
            DuelStageRig.HbTurnOverrideForTest = turn;
            try
            {
                var rig = Pitch(left, 0.85f, true);
                RunToEnd(rig);
                var s = rig.HbSamplesForTest; var last = s[s.Count - 1]; int k = s.Count - 1;
                while (k > 0 && s[k].Since > last.Since - 0.4f) k--;
                var w = last.Hips - s[k].Hips;
                Assert.Fail($"EXP left={left} turn={turn} walk=({w.x:F2},{w.z:F2}) heading={Mathf.Atan2(w.x, w.z) * Mathf.Rad2Deg:F0} hips=({last.Hips.x:F2},{last.Hips.z:F2})");
            }
            finally { DuelStageRig.HbTurnOverrideForTest = float.NaN; }
        }
    }
}
