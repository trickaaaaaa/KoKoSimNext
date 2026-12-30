using System.Collections.Generic;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 打者の振り終わり（<c>DuelStageRig.SwingFinish.cs</c>・design-18 §4.5-㊳・issue #3473）。内角の引っ張りと流し打ちだけ、当たった後の形を変える。
    /// 素体・収録の無い端末では組めないので Ignore する（形の選び方のテストだけは走る）。
    /// 回し方: python3 tools/run-editmode-tests.py SwingFinishTests
    /// </summary>
    public class SwingFinishTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps, Flight = 0.45f;
        private DuelStageRig _rig; private Frame _stance;   // 振る前の構え

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private static readonly HumanBodyBones[] Bones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
        };

        private sealed class Frame
        {
            public float T, Clip; public bool OnSwing; public DuelStageRig.SwingSide Side; public Vector3[] P; public Vector3 Sweet, Axis; public float LeadWrist, RearWrist, RearArmpit, ToeL, ToeR, Gap;
        }

        private SwingTopTests.BatHelmetGap _gap;   // バットとヘルメットのすき間
        private static readonly Vector3 Middle = new(0f, 0.75f, 0f);

        /// <summary>1球ぶんを録る。spray＝打球の方向[度]（打者から見て、引っ張りが正）・side＝コース[m]（内角が正）。</summary>
        private List<Frame> Record(DuelPitchOutcome outcome, bool left, float? spray, float side, float height, float after)
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(left, false); for (int i = 0; i < 24; i++) _rig.Tick(Pose);
            var (bat, helmet) = _rig.BatAndHelmetForTest; _gap = new SwingTopTests.BatHelmetGap(bat, helmet);
            _stance = Read(0f); _rig.OnPitchWindup(Flight); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += 1f / 60f) _rig.Tick(1f / 60f);
            float m = left ? 1f : -1f, x = side * m;   // 右打者の内角・引っ張りは三塁側（−）
            _rig.OnPitchReleased(-1f, outcome, new DuelPitchFlight(x, height, x, height, Flight, 0.4f, 0.1f, 135f), spray is { } deg ? Ball(deg * m) : null);
            var l = new List<Frame>();
            for (float t = 0f; t < Flight + after; t += Pose) { _rig.Tick(Pose); l.Add(Read(t + Pose - Flight)); }
            DisposeRig(); return l;
        }

        private static PlaybackBallSegment Ball(float yaw)
        {
            float a = yaw * Mathf.Deg2Rad; return new ArcSegment(0, 0, 0, 1.0, 38f * Mathf.Sin(a), 38f * Mathf.Cos(a), 18f);
        }

        private Frame Read(float t)
        {
            var an = _rig.BatterAnimatorForTest; var root = an.transform.root; Vector3 P(HumanBodyBones b) => root.InverseTransformPoint(an.GetBoneTransform(b).position);
            float Wrist(bool l) => Vector3.Angle(P(l ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand) - P(l ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm),
                P(l ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal) - P(l ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand));
            var bat = _rig.BatSweetForTest; var clip = _rig.BatterClipForTest;
            return new Frame
            {
                T = t, Clip = clip.Time, OnSwing = clip.OnSwingClip, Side = _rig.SwingFinishForTest.Side, P = System.Array.ConvertAll(Bones, P), Sweet = bat.Sweet, Axis = bat.Axis, LeadWrist = Wrist(true), RearWrist = Wrist(false),
                RearArmpit = Vector3.Angle(P(HumanBodyBones.RightLowerArm) - P(HumanBodyBones.RightUpperArm), Vector3.down), ToeL = P(HumanBodyBones.LeftToes).y, ToeR = P(HumanBodyBones.RightToes).y, Gap = _gap.Metres(),
            };
        }

        private const float Pull = 30f, Center = 0f, Oppo = -30f, Inside = 0.15f, Outside = -0.15f;

        /// <summary>引っ張りの形は内角だけ。真ん中・外角の引っ張りは通常の形（オーナー決定 2026-12-29）。左打者は向きが逆。</summary>
        [Test]
        public void TheFinishIsChosen_ByDirectionAndCourse([Values(false, true)] bool left)
        {
            float m = left ? 1f : -1f; DuelStageRig.SwingSide Of(float spray, float side) => DuelStageRig.SwingSideOf(spray * m, side * m, left);
            Assert.That(Of(Pull, Inside), Is.EqualTo(DuelStageRig.SwingSide.Pull), "内角を引っ張る"); Assert.That(Of(Pull, 0.40f), Is.EqualTo(DuelStageRig.SwingSide.Pull), "内角のボール球を引っ張る");
            Assert.That(Of(Pull, 0f), Is.EqualTo(DuelStageRig.SwingSide.Center), "真ん中を引っ張る"); Assert.That(Of(Pull, Outside), Is.EqualTo(DuelStageRig.SwingSide.Center), "外角を引っ張る");
            foreach (float side in new[] { Inside, 0f, Outside })
            {
                Assert.That(Of(Oppo, side), Is.EqualTo(DuelStageRig.SwingSide.Oppo), "流し打ちはコースによらない"); Assert.That(Of(Center, side), Is.EqualTo(DuelStageRig.SwingSide.Center), "センター方向");
            }
            Assert.That(Of(DuelStageRig.SwingCenterHalfDeg, Inside), Is.EqualTo(DuelStageRig.SwingSide.Center), "中央の端");
            Assert.That(Of(70f, Inside), Is.EqualTo(DuelStageRig.SwingSide.Pull), "引っ張りのファウル"); Assert.That(Of(-70f, 0f), Is.EqualTo(DuelStageRig.SwingSide.Oppo), "流しのファウル");
            Assert.That(Of(150f, Inside), Is.EqualTo(DuelStageRig.SwingSide.Center), "後ろへのファウル"); Assert.That(Of(-150f, 0f), Is.EqualTo(DuelStageRig.SwingSide.Center), "後ろへのファウル");
        }

        /// <summary>当たる瞬間までは、どこへ飛ぶ球でも同じ動き（足を見て、当たりの方向や空振りが先に読めない）。</summary>
        [Test]
        public void NothingChangesBeforeContact([Values(false, true)] bool left, [Values(Pull, Oppo)] float spray)
        {
            var plain = Record(DuelPitchOutcome.FoulContact, left, null, Inside, 0.75f, 0.1f); var styled = Record(DuelPitchOutcome.FoulContact, left, spray, Inside, 0.75f, 0.1f);
            int same = 0;
            for (int i = 0; i < plain.Count && plain[i].T <= 0f; i++, same++)
            {
                for (int b = 0; b < Bones.Length; b++) Assert.That(Vector3.Distance(plain[i].P[b], styled[i].P[b]), Is.LessThan(0.001f), $"{Bones[b]}（当たる {-plain[i].T:F2} 秒前）");
                Assert.That(Vector3.Distance(plain[i].Sweet, styled[i].Sweet), Is.LessThan(0.001f), $"芯（当たる {-plain[i].T:F2} 秒前）");
            }
            Assert.That(same, Is.GreaterThan(8), "前提: 当たる前が録れている"); Assert.That(styled[^1].Side, Is.Not.EqualTo(DuelStageRig.SwingSide.Center), "前提: 形が変わる球");
        }

        /// <summary>真ん中・外角を引っ張った球は、最後まで通常の振り終わりと同じ動き。</summary>
        [Test]
        public void PullingAMiddleOrOutsidePitch_KeepsTheNormalFinish([Values(false, true)] bool left, [Values(0f, Outside)] float side)
        {
            var plain = Record(DuelPitchOutcome.FoulContact, left, null, side, 0.75f, 0.7f); var pulled = Record(DuelPitchOutcome.FoulContact, left, Pull, side, 0.75f, 0.7f);
            for (int i = 0; i < plain.Count; i++) for (int b = 0; b < Bones.Length; b++) Assert.That(Vector3.Distance(plain[i].P[b], pulled[i].P[b]), Is.LessThan(0.001f), $"{Bones[b]}（{plain[i].T:F2} 秒）");
        }

        private static readonly object[] Styled = { new object[] { false, Pull, 0.75f }, new object[] { false, Pull, 0.52f }, new object[] { false, Oppo, 0.75f }, new object[] { true, Pull, 0.75f }, new object[] { true, Pull, 0.52f }, new object[] { true, Oppo, 0.75f } };

        /// <summary>当たってから振り切るまで、体は跳ばず、足は地面に埋まらず、手首は折れない（試作では、前の手首が最大110度折れていた）。</summary>
        [TestCaseSource(nameof(Styled))]
        public void TheFinishFlows_WithoutBreakingTheBody(bool left, float spray, float height)
        {
            var l = Record(DuelPitchOutcome.FoulContact, left, spray, Inside, height, 0.7f); int from = l.FindIndex(f => f.T > 0f); float floorL = l[from].ToeL, floorR = l[from].ToeR;
            for (int i = from + 1; i < l.Count; i++)
            {
                var f = l[i]; var p = l[i - 1]; string at = $"当たって {f.T:F2} 秒";
                Assert.That(Vector3.Distance(f.P[0], p.P[0]), Is.LessThan(0.08f), $"腰が跳んだ（{at}）"); Assert.That(Vector3.Distance(f.P[1], p.P[1]), Is.LessThan(0.12f), $"頭が跳んだ（{at}）");
                Assert.That(Vector3.Distance(f.P[4], p.P[4]), Is.LessThan(0.16f), $"左足が跳んだ（{at}）"); Assert.That(Vector3.Distance(f.P[5], p.P[5]), Is.LessThan(0.16f), $"右足が跳んだ（{at}）");
                Assert.That(f.ToeL - floorL, Is.GreaterThan(-0.04f), $"左足が埋まった（{at}）"); Assert.That(f.ToeR - floorR, Is.GreaterThan(-0.05f), $"右足が埋まった（{at}）");
                if (f.T < 0.15f) continue;   // 当たる前の手首の形から、なだらかに直していく間
                Assert.That(f.LeadWrist, Is.LessThan(f.T < 0.35f ? 70f : 50f), $"前の手首が折れた（{at}）");   // 右打者の流しは、バットを立てていく途中がいちばん深い（66度） Assert.That(f.RearWrist, Is.LessThan(65f), $"後ろの手首が折れた（{at}）");
            }
        }

        /// <summary>
        /// 引っ張りは前の足が捕手側・外へ開き、流しは開かない。右打者の流しは後ろの足が三塁側へ流れ、左打者の流しは後ろの脇が締まったまま、
        /// バットの先が一塁側まで返らない（手首を返しすぎない）。
        /// </summary>
        [Test]
        public void EachFinishHasItsOwnShape([Values(false, true)] bool left)
        {
            float m = left ? 1f : -1f; int hit = 0; Vector3 Moved(List<Frame> l, int bone) { hit = l.FindIndex(f => f.T > 0f); var d = l[^1].P[bone] - l[hit].P[bone]; d.x *= m; return d; }   // x＝打者の背中側が正
            var pull = Record(DuelPitchOutcome.FoulContact, left, Pull, Inside, 0.75f, 0.7f); var oppo = Record(DuelPitchOutcome.FoulContact, left, Oppo, Inside, 0.75f, 0.7f);
            Assert.That(Moved(pull, 4).x, Is.GreaterThan(0.18f), "引っ張り: 前の足が外へ開く"); Assert.That(Mathf.Abs(Moved(oppo, 4).x), Is.LessThan(0.06f), "流し: 前の足は踏んだまま");
            if (!left) { Assert.That(Moved(oppo, 5).x, Is.GreaterThan(0.12f), "右の流し: 後ろの足が流れる"); return; }
            Assert.That(oppo[^1].Axis.x, Is.LessThan(0.6f), "左の流し: バットの先が一塁側まで返っていない"); Assert.That(oppo[^1].Axis.z, Is.GreaterThan(0f), "左の流し: 先は投手側に残る");
            for (int i = hit + 3; i < oppo.Count; i++) Assert.That(oppo[i].RearArmpit, Is.LessThan(62f), $"左の流し: 後ろの脇が開いた（当たって {oppo[i].T:F2} 秒）");
        }

        /// <summary>
        /// 通常の振り終わりからも、構えへ跳ばずに戻る（空振り・ファウル）。前は、戻り始めの1コマで頭が32cm・バットの先が112cm跳び、腰が半回転していた。
        /// </summary>
        [Test]
        public void TheNormalFinishAlsoReturnsSmoothly([Values(false, true)] bool left, [Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.SwingMiss)] DuelPitchOutcome outcome)
        {
            var l = Record(outcome, left, null, 0f, 0.75f, 2.6f); int back = l.FindIndex(f => f.T > 0f && !f.OnSwing); Assert.That(back, Is.GreaterThan(0), "前提: 構えへ戻るところまで録れている");
            for (int b = 0; b < Bones.Length; b++) Assert.That(Vector3.Distance(l[back].P[b], l[back - 1].P[b]), Is.LessThan(0.10f), $"{Bones[b]} が戻り始めの1コマで跳んだ");
            Assert.That(Vector3.Distance(l[back].Sweet, l[back - 1].Sweet), Is.LessThan(0.20f), "バットが戻り始めの1コマで跳んだ");
            for (int b = 0; b < 6; b++) Assert.That(Vector3.Distance(l[^1].P[b], _stance.P[b]), Is.LessThan(0.08f), $"{Bones[b]} が構えに戻っていない");
            BringsTheBatAroundTheHead(l, back);
        }

        /// <summary>
        /// 戻る間、バットは頭を避けて顔の前を回り、腕も跳ばない（issue #3518）。旧はまっすぐ戻していて、バットが頭を突き抜け、
        /// ひじが1コマで20cm以上動いて胴に埋まっていた。
        /// </summary>
        private static void BringsTheBatAroundTheHead(List<Frame> l, int back)
        {
            for (int i = back; i < l.Count; i++)
            {
                string at = $"戻り始めて {l[i].T - l[back].T:F2} 秒"; Assert.That(l[i].Gap, Is.GreaterThan(0.08f), $"バットが頭に近すぎる（{at}）");
                foreach (int b in new[] { 1, 2, 3, 8, 9 }) Assert.That((l[i].P[b] - 2f * l[i - 1].P[b] + l[i - 2].P[b]).magnitude, Is.LessThan(0.15f), $"{Bones[b]} が急に動いた（{at}）");
            }
        }

        /// <summary>ファウルのあと、振り終わりの形から構えへ跳ばずに戻り、次の球の構えは通常の球のあとと同じになる。</summary>
        [TestCaseSource(nameof(Styled))]
        public void TheBatterReturnsToTheStance(bool left, float spray, float height)
        {
            var l = Record(DuelPitchOutcome.FoulContact, left, spray, Inside, height, 2.6f); int back = l.FindIndex(f => f.T > 0f && !f.OnSwing); Assert.That(back, Is.GreaterThan(0), "前提: 構えへ戻るところまで録れている");
            for (int b = 0; b < 6; b++) Assert.That(Vector3.Distance(l[back].P[b], l[back - 1].P[b]), Is.LessThan(0.10f), $"{Bones[b]} が戻り始めの1コマで跳んだ");
            Assert.That(Vector3.Distance(l[back].Sweet, l[back - 1].Sweet), Is.LessThan(0.20f), "バットが戻り始めの1コマで跳んだ");
            BringsTheBatAroundTheHead(l, back);
            var plain = Record(DuelPitchOutcome.FoulContact, left, null, Inside, height, 2.6f);
            for (int b = 0; b < Bones.Length; b++) Assert.That(Vector3.Distance(l[^1].P[b], plain[^1].P[b]), Is.LessThan(0.05f), $"{Bones[b]} が構えに戻っていない");
        }
    }
}
