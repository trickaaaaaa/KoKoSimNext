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

        private DuelStageRig Raking(bool left, int strokes, float size = 1f)
        {
            var rig = AtHead(left);
            if (!rig.PrepareMoundRake(strokes, size)) Assert.Ignore("正面を向いて立つ収録が無い端末");
            for (float t = 0f; t < 0.5f; t += Pose) rig.Tick(Pose);   // 正面を向くつなぎが済むまで
            return rig;
        }

        [TestCase(false, 2, 1f)]
        [TestCase(false, 3, 1.15f)]
        [TestCase(true, 2, 0.8f)]
        public void FreeFootDragsTheDirt_WhileTheOtherFootStays(bool left, int strokes, float size)
        {
            var rig = Raking(left, strokes, size); var start = rig.MeasureWipe();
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
                if (i > 0 && fwd > 0.10f && fwd < start.RightToe.z - log[i - 1].RightToe.z - 0.012f && p.Time < 0.28f + 0.60f * strokes)
                    Assert.That(up, Is.LessThan(0.012f), "手前へ引く足が土から浮いている " + at);
                if (i > 1)
                {
                    var j = Mathf.Max((p.Hips - 2f * log[i - 1].Hips + log[i - 2].Hips).magnitude, (p.Head - 2f * log[i - 1].Head + log[i - 2].Head).magnitude);
                    if (j > worstJerk) { worstJerk = j; jerkAt = p.Time; }
                }
                hipLow = Mathf.Min(hipLow, p.Hips.y); hipHigh = Mathf.Max(hipHigh, p.Hips.y);
            }
            TestContext.WriteLine($"かいた回数{strokesSeen} 腰と頭の急な動き{worstJerk:F4}m（{jerkAt:F2}秒） 腰の上下{hipHigh - hipLow:F3}m");
            Assert.That(strokesSeen, Is.EqualTo(strokes), "かいた回数");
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
            var rig = Raking(left, 2); rig.RunPitcherWipe(); float took = 0f;
            while (rig.PitcherWiping && took < 10f) { rig.Tick(Pose); took += Pose; }
            Assert.That(took, Is.EqualTo(rig.MoundRakeSeconds).Within(0.05f)); Assert.That(took, Is.InRange(2.5f, 3.6f), "1球目を待たせすぎる");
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
                DisposeRigs(); var rig = Raking(false, 2); rig.RunPitcherWipe(); for (int i = 0; i < 20; i++) rig.Tick(Pose);
                Assert.That(rig.PitcherWiping, Is.True, "前提: ならしている途中");
                if (byPitch) rig.OnPitchWindup(0.47f); else rig.StopMoundRake();
                Assert.That(rig.PitcherWiping, Is.False);
            }
        }

        [Test]
        public void ComesNowAndThen_MoreOftenWhenTheInningStarts()
        {
            int first = 0, later = 0, firstN = 0, laterN = 0; var perGame = new List<int>();
            for (int g = 0; g < 400; g++)
            {
                var plan = new PitcherSwayPlan(); int game = 0, last = -99, pa = 0;
                for (int half = 0; half < 18; half++)
                {
                    plan.SetPitcher(half % 2 == 0 ? "山田" : "佐藤", (ulong)g);
                    for (int b = 0; b < 4 + half % 2; b++, pa++)
                    {
                        bool hit = plan.DrawRake(b == 0); if (b == 0) firstN++; else laterN++;
                        if (!hit) continue;
                        Assert.That(pa - last, Is.GreaterThan(PitcherSwayPlan.RakeMinGap), "続けて出ている"); last = pa; game++;
                        if (b == 0) first++; else later++;
                    }
                }
                perGame.Add(game);
            }
            TestContext.WriteLine($"1試合 {perGame.Average():F1}回（{perGame.Min()}〜{perGame.Max()}） 先頭{first / (float)firstN:P0} ほか{later / (float)laterN:P0}");
            Assert.That(perGame.Average(), Is.InRange(6.0, 12.0), "たまに、の回数");
            Assert.That(first / (float)firstN, Is.GreaterThan(3f * later / laterN), "回の先頭に多い");
            var none = new PitcherSwayPlan(); none.SetPitcher("", 1); for (int i = 0; i < 100; i++) Assert.That(none.DrawRake(true), Is.False);
        }
    }
}
