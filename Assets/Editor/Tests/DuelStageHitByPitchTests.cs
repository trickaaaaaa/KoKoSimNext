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

        private DuelStageRig Pitch(bool batterLeft, float plateY, bool record, bool pitcherLeft = false, bool bunting = false)
        {
            var rig = Rig;
            rig.SetHandedness(batterLeft, pitcherLeft);
            if (bunting) rig.PrepareBatterBunt(true);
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
            // 0.1秒ごとに見る（ポーズのコマ数に依らない）。着いている＝秒速14cm未満で足首が低い（宙で向きを変える瞬間も遅くなる）、滑った＝秒速18cm以上
            int w = Mathf.RoundToInt(DuelStageRig.PoseFps * 0.1f); float planted = 0.0144f, slid = 0.018f, low = 0.10f;
            for (int i = w; i < s.Count; i++)
            {
                if (Horizontal(s[i].RawL - s[i - w].RawL) < planted && s[i].RawL.y < low && s[i - w].RawL.y < low)
                    Assert.That(Horizontal(s[i].FootL - s[i - w].FootL), Is.LessThan(slid), $"着いている左足が滑った（{i}コマ目・収録 {s[i].ClipTime:F2} 秒）");
                if (Horizontal(s[i].RawR - s[i - w].RawR) < planted && s[i].RawR.y < low && s[i - w].RawR.y < low)
                    Assert.That(Horizontal(s[i].FootR - s[i - w].FootR), Is.LessThan(slid), $"着いている右足が滑った（{i}コマ目・収録 {s[i].ClipTime:F2} 秒）");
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
            float deg = DuelStageRig.HbAngleToFirstForTest(walk, last.Hips);
            Assert.That(deg, Is.LessThanOrEqualTo(15f), $"歩き出す向きが一塁から {deg:F0} 度ずれている（腰の動き ({walk.x:F2},{walk.z:F2})・位置 ({last.Hips.x:F2},{last.Hips.z:F2})）");
        }

        /// <summary>
        /// 怪我の帯や交代パネルで次の打席が待たされる間も、打席へ跳び戻らずに一塁へ歩き続ける。その後の次の打者は、ふだんの構えから始まる
        /// （issue #3305）。
        /// </summary>
        [TestCaseSource(nameof(Cases))]
        public void WhileTheNextPlateAppearanceWaits_TheBatterKeepsWalking(float plateY, bool left)
        {
            var rig = Rig;
            rig.SetHandedness(left, false);
            for (int i = 0; i < 12; i++) rig.Tick(1f / DuelStageRig.PoseFps);
            rig.ResetForNewPlateAppearance();
            var normal = rig.HbBatterPoseForTest();

            Pitch(left, plateY, false);
            RunToEnd(rig);
            var from = rig.HbBatterHipsForTest;
            var prev = from;
            float jump = 0f;
            for (int i = 0; i < 60 * 4; i++)
            {
                rig.Tick(Dt);
                var now = rig.HbBatterHipsForTest;
                jump = Mathf.Max(jump, Horizontal(now - prev));
                prev = now;
            }
            Assert.That(jump, Is.LessThan(0.2f), $"1コマで {jump * 100f:F0}cm 跳んだ");
            Assert.That(Horizontal(prev - from), Is.GreaterThan(3f), "歩き続けていない");
            Assert.That(DuelStageRig.HbAngleToFirstForTest(prev - from, from), Is.LessThan(5f), "一塁の方へ歩いていない");

            rig.ResetForNewPlateAppearance();
            rig.SetHandedness(left, false);
            var first = rig.HbBatterPoseForTest();
            for (int i = 0; i < normal.Length; i++)
                Assert.That(Vector3.Distance(first[i], normal[i]), Is.LessThan(0.025f),
                    $"次の打者の最初の1コマで、{i} 番目の骨がふだんの構えから {Vector3.Distance(first[i], normal[i]) * 100f:F0}cm ずれている");
        }

        /// <summary>
        /// 怪我をした死球は、球の高さでなく怪我の部位に合わせて動き、帯へ移る時（打者が出るのを待ち終わった時）には打者が画面から出切っている（issue #3305）。
        /// </summary>
        [TestCase(KokoSim.Engine.Players.InjurySite.Ankle, "Leg", false)] [TestCase(KokoSim.Engine.Players.InjurySite.Ankle, "Leg", true)]
        [TestCase(KokoSim.Engine.Players.InjurySite.Back, "Back", false)] [TestCase(KokoSim.Engine.Players.InjurySite.Back, "Back", true)]
        [TestCase(KokoSim.Engine.Players.InjurySite.Hand, "Arm", false)] [TestCase(KokoSim.Engine.Players.InjurySite.Hand, "Arm", true)]
        public void AnInjuredBatter_HasLeftThePicture_BeforeTheBand(KokoSim.Engine.Players.InjurySite site, string part, bool left)
        {
            Rig.SetHitByPitchInjury(site);
            var rig = Pitch(left, 0.6f, false);
            Assert.That(rig.HbPartForTest, Is.EqualTo(part));
            Assert.That(rig.InjuredBatterLeaving, Is.True);
            for (int i = 0; i < 60 * 12 && rig.InjuredBatterLeaving; i++) rig.Tick(Dt);
            float since = rig.HbTimeForTest - rig.HbHitTimeForTest;
            TestContext.WriteLine($"{part} {(left ? "左" : "右")}: 当たってから {since:F1} 秒で画面の外");
            Assert.That(rig.HbBatterRightEdgeForTest(), Is.LessThan(0f), "帯が出る時に、打者がまだ画面に残っている");
            Assert.That(since, Is.LessThan(6.5f), "出切るまでが長すぎる");

            rig.ResetForNewPlateAppearance();
            Pitch(left, 1.25f, false);
            Assert.That(rig.HbPartForTest, Is.EqualTo("Arm"), "怪我の指定が次の死球に残った");
            Assert.That(rig.InjuredBatterLeaving, Is.False, "怪我の指定が次の死球に残った");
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

        /// <summary>
        /// 仕切り直した**その瞬間**（Tick の前＝実際に映る最初の1コマ）から、ふだんの構えと同じ姿勢。前の打者と同じ打席に入るときは
        /// 左右の切り替えで構えを組み直さないので、死球の場面を畳む順番を間違えると、体がねじれて足の交差した1コマが映る（issue #3306）。
        /// </summary>
        [TestCaseSource(nameof(Cases))]
        public void NextBatter_OnTheSameSide_StandsNormally_FromTheVeryFirstFrame(float plateY, bool left)
        {
            var rig = Rig;
            rig.SetHandedness(left, false);
            for (int i = 0; i < 12; i++) rig.Tick(1f / DuelStageRig.PoseFps);
            rig.ResetForNewPlateAppearance();
            var normal = rig.HbBatterPoseForTest();
            Pitch(left, plateY, false);
            RunToEnd(rig);
            rig.ResetForNewPlateAppearance();
            rig.SetHandedness(left, false);
            var first = rig.HbBatterPoseForTest();
            for (int i = 0; i < normal.Length; i++)
                Assert.That(Vector3.Distance(first[i], normal[i]), Is.LessThan(0.025f),   // ふだんの仕切り直しどうしでも1cmほど動く
                    $"次の打者の最初の1コマで、{i} 番目の骨がふだんの構えから {Vector3.Distance(first[i], normal[i]) * 100f:F0}cm ずれている");
        }

        /// <summary>左投げの投手・バントの構えで当たったときも、球が体に届き、場面が終わって次の打者へきれいに移る。</summary>
        [TestCase(0.85f, false, true, false)] [TestCase(0.85f, true, true, false)] [TestCase(0.30f, true, true, false)]
        [TestCase(1.25f, false, false, true)] [TestCase(0.85f, true, false, true)] [TestCase(0.30f, false, false, true)]
        public void LeftPitcher_AndBuntStance_PlayTheWholeScene(float plateY, bool left, bool pitcherLeft, bool bunting)
        {
            var rig = Pitch(left, plateY, true, pitcherLeft, bunting);
            float atHit = float.NaN; int prev = -1;
            RunToEnd(rig, r =>
            {
                if (prev == 1 && r.HbStageForTest == 2) atHit = r.HbBallToBodySurfaceForTest();
                prev = r.HbStageForTest;
            });
            Assert.That(atHit, Is.Not.NaN, "当たらない");
            Assert.That(Mathf.Abs(atHit), Is.LessThan(0.08f), $"当たる瞬間の球と体の表面の距離が {atHit * 100f:F1}cm");
            var s = rig.HbSamplesForTest;
            Assert.That(s.Count, Is.GreaterThan(20));
            var last = s[s.Count - 1];
            int k = s.Count - 1;
            while (k > 0 && s[k].Since > last.Since - 0.4f) k--;
            float deg = DuelStageRig.HbAngleToFirstForTest(last.Hips - s[k].Hips, last.Hips);
            Assert.That(deg, Is.LessThanOrEqualTo(20f), $"歩き出す向きが一塁から {deg:F0} 度ずれている");
            rig.ResetBatterBuntForPlateAppearanceHead();
            rig.ResetForNewPlateAppearance();
            Assert.That(rig.HbBatToHandForTest(), Is.LessThan(0.06f), "次の打者の最初の1コマでバットが手に無い");
            Assert.That(rig.HbBallHeldForTest, Is.True, "球が投手の手に無い");
        }

        /// <summary>場面の途中・終わりからサヨナラの場面や守備のタイムへ移っても、死球の場面が残らず、戻った後の打席が普通に始まる。</summary>
        [TestCase(0.3f, 0)] [TestCase(1.0f, 0)] [TestCase(3.0f, 0)] [TestCase(4.5f, 0)]
        [TestCase(1.0f, 1)] [TestCase(4.5f, 1)] [TestCase(1.0f, 2)] [TestCase(4.5f, 2)]
        public void SwitchingToAnotherScene_LeavesNothingBehind(float after, int scene)
        {
            var rig = Pitch(false, 0.85f, false);
            for (float t = 0f; t < after; t += Dt) rig.Tick(Dt);
            bool began = scene == 0 ? rig.BeginWalkoffWithoutPlay(6, new[] { true, true, true }, true)
                : scene == 1 ? rig.BeginTimeoutScene(true) : rig.BeginOffenseTimeoutScene();
            if (!began) Assert.Ignore("この場面が組めない（収録未導入の端末）");
            Assert.That(rig.HbActiveForTest, Is.False, "死球の場面が残っている");
            for (int i = 0; i < 120; i++) rig.Tick(Dt);
            if (scene == 0) rig.EndWalkoffScene(); else rig.EndTimeoutScene();
            rig.ResetForNewPlateAppearance();
            rig.SetHandedness(true, false);
            rig.SetHandedness(false, false);
            Assert.That(rig.BatActiveForTest, Is.True, "バットが見えない");
            Assert.That(rig.HbBatToHandForTest(), Is.LessThan(0.06f), "バットが手に無い");
            Assert.That(rig.HbBallHeldForTest, Is.True, "球が投手の手に無い");
            Assert.That(rig.PitcherTimeForTest, Is.LessThan(0.2f), "投手がセットに戻っていない");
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

        /// <summary>前の打席の終わり方ごとに、打席の頭の流れ（仕切り直し→左右の切り替え）の直後にバットが手にあること。</summary>
        [TestCase(0, false)] [TestCase(0, true)]
        [TestCase(1, false)] [TestCase(1, true)]
        [TestCase(2, false)] [TestCase(2, true)]
        [TestCase(3, false)] [TestCase(3, true)]
        public void BatFollowsTheHand_TheMomentTheBatterSwitchesSides(int how, bool startLeft)
        {
            var rig = Rig;
            rig.SetHandedness(startLeft, false);
            for (int i = 0; i < 12; i++) rig.Tick(1f / DuelStageRig.PoseFps);
            if (how == 1 || how == 2)
            {
                rig.OnPitchWindup(0.45f);
                for (float t = Dt; t < DuelStageRig.WindupSeconds + 1e-4f; t += Dt) rig.Tick(Dt);
                var pitch = new DuelPitchFlight(0f, 0.7f, 0f, 0.7f, 0.45f, 0.05f, 0.2f, 130f);
                rig.OnPitchReleased(-1f, how == 1 ? DuelPitchOutcome.SwingMiss : DuelPitchOutcome.HitByPitch, pitch, null);
                for (int i = 0; i < 60 * 6; i++) rig.Tick(Dt);
            }
            else if (how == 3)
            {
                rig.Tick(Dt);
            }
            rig.ResetForNewPlateAppearance();
            rig.SetHandedness(!startLeft, false);
            Assert.That(rig.HbBatToHandForTest(), Is.LessThan(0.06f), "左右が替わった瞬間にバットが元の場所に残った");
            rig.Tick(Dt);
            Assert.That(rig.HbBatToHandForTest(), Is.LessThan(0.06f), "左右が替わった次のコマでバットが手にない");
        }
    }
}
