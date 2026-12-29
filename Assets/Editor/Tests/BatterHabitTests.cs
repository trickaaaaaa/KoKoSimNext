using System.Collections.Generic;
using System.Linq;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 打者が構え直すしぐさ（design-18 §4.5-㊸）と、構えがピクッと跳ばないこと。素体・収録が無い端末ではリグが組めないので Ignore する。
    /// </summary>
    public class BatterHabitTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps;
        private const float HeadWindow = 1.8f;   // 打席の頭の間（MatchLiveController.paHeadDwellSeconds）
        private readonly List<DuelStageRig> _rigs = new();

        [TearDown]
        public void DisposeRigs() { foreach (var r in _rigs) r.Dispose(); _rigs.Clear(); DuelStageRig.IdleSeamOff = false; }

        private DuelStageRig AtHead(bool left)
        {
            var rig = new DuelStageRig(); _rigs.Add(rig);
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(64, 48); rig.SetHandedness(left, false);
            for (int i = 0; i < 12; i++) rig.Tick(Pose);
            rig.ResetForNewPlateAppearance();
            return rig;
        }

        private struct Shot { public float T; public Vector3 Hips, Head, LeftToe, Tip, Knob, Face, LeftGrip, RightGrip; public BatterHabitKind Kind; }

        private static Shot Look(DuelStageRig rig, float t)
        {
            var an = rig.BatterAnimatorForTest; var root = rig.BatterRootForTest; var bat = rig.BatTransformForTest; float h = rig.BatHalfLengthForTest;
            Vector3 W(HumanBodyBones b) => an.GetBoneTransform(b).position; Vector3 P(Vector3 w) => root.InverseTransformPoint(w);
            return new Shot
            {
                T = t, Kind = rig.BatterHabitForTest, Hips = P(W(HumanBodyBones.Hips)), Head = P(W(HumanBodyBones.Head)), LeftToe = P(W(HumanBodyBones.LeftToes)), Tip = P(bat.position + bat.up * h), Knob = P(bat.position - bat.up * h),
                Face = rig.BatterFaceForTest, LeftGrip = P(Vector3.Lerp(W(HumanBodyBones.LeftHand), W(HumanBodyBones.LeftMiddleProximal), 0.8f)), RightGrip = P(Vector3.Lerp(W(HumanBodyBones.RightHand), W(HumanBodyBones.RightMiddleProximal), 0.8f)),
            };
        }

        private static float ToSegment(Vector3 p, Vector3 a, Vector3 b) { var d = b - a; return Vector3.Distance(p, a + d * Mathf.Clamp01(Vector3.Dot(p - a, d) / d.sqrMagnitude)); }

        // ---- 動き ----

        [TestCase(BatterHabitKind.Waggle, false, 1f)]
        [TestCase(BatterHabitKind.DigIn, false, 1f)]
        [TestCase(BatterHabitKind.PlateTap, false, 1f)]
        [TestCase(BatterHabitKind.Waggle, true, 1.15f)]
        [TestCase(BatterHabitKind.DigIn, true, 1.15f)]
        [TestCase(BatterHabitKind.PlateTap, true, 1.15f)]
        public void HoldsTheBat_KeepsTheFrontFoot_AndShowsTheFace(BatterHabitKind kind, bool left, float size)
        {
            var rig = AtHead(left); var still = Look(rig, 0f); rig.StartBatterHabit(kind, size); float plate = left ? -1f : 1f;
            var log = new List<Shot>(); float t = 0f; bool wound = false;
            while (t < 2.75f)
            {
                if (!wound && t >= HeadWindow) { rig.OnPitchWindup(0.47f); wound = true; }   // 振りかぶりが始まっても、しぐさは切れない
                rig.Tick(Pose); t += Pose; log.Add(Look(rig, t));
            }
            Assert.That(log.Count(x => x.Kind == kind), Is.GreaterThan(40), "前提: しぐさが出ている");
            Assert.That(log[^1].Kind, Is.EqualTo(BatterHabitKind.None), "足を上げ始めるまでに終わる");
            float worst = 0f, worstAt = 0f;
            for (int i = 0; i < log.Count; i++)
            {
                var s = log[i]; string at = $"{kind} t={s.T:F2}";
                Assert.That(Vector3.Distance(s.LeftToe, still.LeftToe), Is.LessThan(0.02f), "投手側の足が滑った " + at);
                Assert.That(ToSegment(s.LeftGrip, s.Knob, s.Tip), Is.LessThan(0.04f), "左手がバットから離れた " + at);
                Assert.That(ToSegment(s.RightGrip, s.Knob, s.Tip), Is.LessThan(0.04f), "右手がバットから離れた " + at);
                Assert.That(ToSegment(s.Head + Vector3.up * 0.09f, s.Knob, s.Tip), Is.GreaterThan(0.25f), "バットがヘルメットに当たる " + at);
                // 投手のほうを向いたまま深くうつむくと、画面にはヘルメットのてっぺんだけが映る（オーナー指摘 2026-12-29）
                float down = -Mathf.Asin(s.Face.y) * Mathf.Rad2Deg, away = Vector2.Angle(new Vector2(s.Face.x, s.Face.z), Vector2.up);
                Assert.That(down, Is.LessThan(20f + 0.6f * away), "顔が隠れてヘルメットだけに見える " + at);
                if (i < 2) continue;
                float jerk = Mathf.Max((s.Tip - 2f * log[i - 1].Tip + log[i - 2].Tip).magnitude / 3f, (s.Head - 2f * log[i - 1].Head + log[i - 2].Head).magnitude);
                if (jerk > worst) { worst = jerk; worstAt = s.T; }
            }
            TestContext.WriteLine($"{kind} 急な動き {worst:F4}m（{worstAt:F2}秒）");
            Assert.That(worst, Is.LessThan(0.035f), $"{worstAt:F2}秒に跳んだ");

            if (kind == BatterHabitKind.PlateTap)
            {
                // 先が本塁の上で2回、地面の近くまで下りる
                int taps = 0; for (int i = 1; i < log.Count - 1; i++) if (log[i].Tip.y < 0.06f && log[i].Tip.y < log[i - 1].Tip.y - 1e-4f && log[i].Tip.y <= log[i + 1].Tip.y + 1e-4f) taps++;
                Assert.That(taps, Is.EqualTo(2), "本塁を2回叩く");
                foreach (var s in log.Where(x => x.Tip.y < 0.06f)) { Assert.That(s.Tip.y, Is.GreaterThan(0f), "バットが地面にめり込んだ"); Assert.That(new Vector2(s.Tip.x, s.Tip.z).magnitude, Is.LessThan(0.22f), "本塁を外れている"); }
            }
            if (kind == BatterHabitKind.DigIn)
                foreach (var s in log.Where(x => x.T > 0.6f && x.T < 1.5f))
                {
                    Assert.That((s.Tip.x - s.Head.x) * plate, Is.GreaterThan(0.3f), $"バットが体に隠れる t={s.T:F2}");
                    Assert.That(s.Tip.y, Is.LessThan(still.Tip.y - 0.4f), $"バットが下りていない t={s.T:F2}");
                }
        }

        /// <summary>構えの繰り返しの継ぎ目と、1球目の振りかぶりで、バットの先が跳ばない（どちらも1コマに14〜16cm跳んでいた）。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void StanceDoesNotTwitch(bool left)
        {
            float Worst(bool seamOff)
            {
                DisposeRigs(); DuelStageRig.IdleSeamOff = seamOff; var rig = AtHead(left); rig.Tick(Pose); rig.Tick(Pose); var last = Look(rig, 0f).Tip; float w = 0f;
                for (int i = 0; i < 150; i++) { if (i == 105) rig.OnPitchWindup(0.47f); if (i > 130) break; rig.Tick(Pose); var tip = Look(rig, 0f).Tip; w = Mathf.Max(w, Vector3.Distance(tip, last)); last = tip; }
                return w;
            }
            Assert.That(Worst(seamOff: true), Is.GreaterThan(0.10f), "前提: 継ぎ目をつながないと跳ぶ収録");
            Assert.That(Worst(seamOff: false), Is.LessThan(0.035f), "構えの途中でバットが跳んだ");
        }

        // ---- 出し方 ----

        private static string Name(int i) => "打者" + (char)('あ' + i % 40) + (char)('ア' + i / 40);

        [Test]
        public void Habit_BelongsToTheBatter_AndAllKindsAppear()
        {
            BatterHabitKind KindOf(string name, ulong seed) { var p = new BatterHabitPlan(); p.SetBatter(name, seed); return p.Kind; }
            var kinds = Enumerable.Range(0, 600).Select(i => KindOf(Name(i), 1)).ToList();
            for (int i = 0; i < 600; i += 31) Assert.That(KindOf(Name(i), 777UL), Is.EqualTo(kinds[i]), "試合が変わると癖が変わった");
            foreach (var k in new[] { BatterHabitKind.Waggle, BatterHabitKind.DigIn, BatterHabitKind.PlateTap }) Assert.That(kinds.Count(x => x == k), Is.InRange(150, 250), k + " の打者の数が偏っている");
            Assert.That(KindOf("", 1), Is.EqualTo(BatterHabitKind.None));
        }

        [Test]
        public void ComesNowAndThen_AndOnlyTheWagglerDoesItBetweenPitches()
        {
            int heads = 0, headHits = 0, waits = 0, waitHits = 0, longest = 0;
            for (int g = 0; g < 200; g++)
            {
                var plan = new BatterHabitPlan(); int run = 0;
                for (int pa = 0; pa < 84; pa++)
                {
                    plan.SetBatter(Name(g * 18 + pa % 18), (ulong)g); heads++;
                    bool hit = plan.DrawAtHead(); if (hit) { headHits++; longest = Mathf.Max(longest, ++run); } else run = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        bool w = plan.DrawBetweenPitches();
                        if (plan.Kind == BatterHabitKind.Waggle) { waits++; if (w) waitHits++; if (k == 0 && hit) Assert.That(w, Is.False, "続けて出た"); }
                        else Assert.That(w, Is.False, plan.Kind + " は打席の頭だけ");
                    }
                }
            }
            TestContext.WriteLine($"打席の頭 {heads / (float)headHits:F1}人に1人・球の合間 {waits / (float)waitHits:F1}球に1回・1試合 {(headHits + waitHits) / 200f:F1}回");
            Assert.That(heads / (float)headHits, Is.InRange(2.7f, 3.3f), "打席の頭では3人に1人ほど（オーナー承認 2026-12-29）");
            Assert.That(waits / (float)waitHits, Is.InRange(8.5f, 11.5f), "球の合間は10球に1回ほど");
            Assert.That(longest, Is.LessThanOrEqualTo(BatterHabitPlan.HeadRunMax), "続けて出しすぎ");
        }

        /// <summary>見逃して構えに戻った所で出て、次の足上げまでに終わる。バットを回す癖でない打者には出ない。</summary>
        [TestCase(DuelStageRig.DefaultPitchInterval, 2, 14)]
        [TestCase(2.6f, 0, 0)]   // 間が短くて足上げに間に合わないときは始めない
        public void BetweenPitches_FinishesBeforeTheNextLegLift(float interval, int atLeast, int atMost)
        {
            string waggler = Enumerable.Range(0, 100).Select(Name).First(n => { var p = new BatterHabitPlan(); p.SetBatter(n, 1); return p.Kind == BatterHabitKind.Waggle; });
            var rig = AtHead(false); rig.SetBatterHabit(waggler, 3); int seen = 0; bool was = false;
            rig.OnPitchWindup(0.47f); for (float t = 0f; t < DuelStageRig.WindupSeconds; t += Pose) rig.Tick(Pose);
            for (int pitch = 0; pitch < 60; pitch++)
            {
                rig.OnPitchReleased(interval, DuelPitchOutcome.Take, new DuelPitchFlight(0.05f, 0.75f, 0.05f, 0.75f, 0.47f, 0.4f, 0f));
                for (float t = 0f; t < interval; t += Pose)
                {
                    rig.Tick(Pose); bool on = rig.BatterHabitForTest != BatterHabitKind.None; if (on && !was) seen++; was = on;
                    if (on) Assert.That(rig.BatterIdlingForTest, Is.True, $"{pitch}球目: 足を上げてもしぐさが続いている");
                }
            }
            Assert.That(seen, Is.InRange(atLeast, atMost), "60球で出た回数");
        }
    }
}
