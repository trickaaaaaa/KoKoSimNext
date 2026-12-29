using System.Collections.Generic;
using System.Linq;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 投手が打席の頭で、たまにマウンドを足でならす動き（design-18 §4.5-㊷）。乗っている足は動かさず、ならす足は土に着けたまま手前へ引き、
    /// いつものセットで終わる。素体・収録が無い端末ではリグが組めないので Ignore する。
    /// </summary>
    public class MoundRakeTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps;
        private readonly List<DuelStageRig> _rigs = new();

        [TearDown]
        public void DisposeRigs() { foreach (var r in _rigs) r.Dispose(); _rigs.Clear(); }

        private DuelStageRig AtHead(bool left)
        {
            var rig = new DuelStageRig(); _rigs.Add(rig);
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(64, 48); rig.SetHandedness(false, left);
            for (int i = 0; i < 12; i++) rig.Tick(Pose);
            rig.ResetForNewPlateAppearance();
            return rig;
        }

        private DuelStageRig Raking(bool left, float size = 1f)
        {
            var rig = AtHead(left);
            if (!rig.PrepareMoundRake(size)) Assert.Ignore("正面を向いて立つ収録が無い端末");
            for (float t = 0f; t < 0.5f; t += Pose) rig.Tick(Pose);   // 正面を向くつなぎが済むまで
            return rig;
        }

        [TestCase(false, 1f)]
        [TestCase(false, 1.15f)]
        [TestCase(true, 0.8f)]
        public void FreeFootDragsTheDirt_WhileTheOtherFootStays(bool left, float size)
        {
            var rig = Raking(left, size); var start = rig.MeasureWipe();
            var log = new List<DuelStageRig.WipeProbe>(); rig.RunPitcherWipe();
            while (rig.PitcherWiping && log.Count < 300) { rig.Tick(Pose); var p = rig.MeasureWipe(); if (p.Stage == 0) log.Add(p); }
            Assert.That(log.Count, Is.InRange(50, 120), "前提: 正面を向いてならしている");

            int strokesSeen = 0; bool front = false; float worstJerk = 0f, jerkAt = 0f, hipLow = 9f, hipHigh = -9f;
            for (int i = 0; i < log.Count; i++)
            {
                var p = log[i]; string at = $"t={p.Time:F2}";
                Assert.That(Vector3.Distance(p.LeftToe, start.LeftToe), Is.LessThan(0.01f), "乗っている足が動いた " + at);
                // ステージの中では本塁が z=0（投手から見て −z）
                float fwd = start.RightToe.z - p.RightToe.z, up = p.RightToe.y - start.RightToe.y;
                Assert.That(up, Is.InRange(-0.005f, 0.16f), "足が土にめり込んだ・上がりすぎ " + at);
                if (fwd > 0.20f) front = true;
                if (front && fwd < 0.12f) { strokesSeen++; front = false; }
                if (i > 0 && fwd > 0.10f && fwd < start.RightToe.z - log[i - 1].RightToe.z - 0.012f && p.Time < 0.28f + 0.60f * 2)
                    Assert.That(up, Is.LessThan(0.012f), "手前へ引く足が土から浮いている " + at);
                if (i > 1)
                {
                    var j = Mathf.Max((p.Hips - 2f * log[i - 1].Hips + log[i - 2].Hips).magnitude, (p.Head - 2f * log[i - 1].Head + log[i - 2].Head).magnitude);
                    if (j > worstJerk) { worstJerk = j; jerkAt = p.Time; }
                }
                hipLow = Mathf.Min(hipLow, p.Hips.y); hipHigh = Mathf.Max(hipHigh, p.Hips.y);
            }
            TestContext.WriteLine($"かいた回数{strokesSeen} 腰と頭の急な動き{worstJerk:F4}m（{jerkAt:F2}秒） 腰の上下{hipHigh - hipLow:F3}m");
            Assert.That(strokesSeen, Is.EqualTo(2), "かいた回数（オーナー決定 2026-12-29）");
            Assert.That(worstJerk, Is.LessThan(0.02f), $"{jerkAt:F2}秒に体が跳んだ");
            Assert.That(hipHigh - hipLow, Is.LessThan(0.08f), "体が上下しすぎる");
            Assert.That(Vector3.Distance(log[^1].RightToe, start.RightToe), Is.LessThan(0.02f), "ならした足が元の所へ戻っていない");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EndsAtTheUsualSet_OnTime(bool left)
        {
            var plain = AtHead(left); for (float t = 0f; t < 0.5f; t += Pose) plain.Tick(Pose);
            PitcherSwayPose a = plain.PitcherSwayPoseForTest(); plain.Dispose(); _rigs.Remove(plain);   // 人形は同時に2組置けない
            var rig = Raking(left); rig.RunPitcherWipe(); float took = 0f;
            while (rig.PitcherWiping && took < 10f) { rig.Tick(Pose); took += Pose; }
            Assert.That(took, Is.EqualTo(DuelStageRig.MoundRakeSeconds).Within(0.05f)); Assert.That(took, Is.InRange(2.5f, 3.6f), "1球目を待たせすぎる");
            PitcherSwayPose b = rig.PitcherSwayPoseForTest();
            // 汗ぬぐいの後と同じく、2cmほど前後にずれて立つ
            Assert.That(Vector3.Distance(a.Hips, b.Hips), Is.LessThan(0.03f), "セットの腰の位置");
            Assert.That(Vector3.Distance(a.LeftFoot, b.LeftFoot), Is.LessThan(0.03f)); Assert.That(Vector3.Distance(a.RightFoot, b.RightFoot), Is.LessThan(0.03f));
        }

        [Test]
        public void Stops_WhenThePitchComesOrFastModeStarts()
        {
            foreach (bool byPitch in new[] { false, true })
            {
                DisposeRigs(); var rig = Raking(false); rig.RunPitcherWipe(); for (int i = 0; i < 20; i++) rig.Tick(Pose);
                Assert.That(rig.PitcherWiping, Is.True, "前提: ならしている途中");
                if (byPitch) rig.OnPitchWindup(0.47f); else rig.StopMoundRake();
                Assert.That(rig.PitcherWiping, Is.False);
            }
        }
    }
}
