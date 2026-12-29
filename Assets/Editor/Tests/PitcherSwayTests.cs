using System.Collections.Generic;
using System.Linq;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 投手が投げる前にたまに見せる「ゆらっ」（design-18 §4.5-㊷）。オーナー決定（2026-12-29）: 毎球はくどい・たまにでいい・不規則に。
    /// マウンドを足でならす動き（<see cref="MoundRakeTests"/>）と交互に、それぞれ10球に1回ほど。
    /// 足は滑らない・顔は捕手を見たまま・投げ始めの時計は動かない。
    /// </summary>
    public class PitcherSwayTests
    {
        private static string Name(int i) => "投手" + (char)('あ' + i % 40) + (char)('ア' + i / 40);

        private static readonly int[] PaPitches = { 4, 1, 6, 3, 5, 2, 4, 7, 3, 4, 2, 5 };

        /// <summary>打席ごとに球数の違う打者へ投げ続けて、何球目の前にどちらのしぐさが出たか。</summary>
        private static List<(int At, bool Rake)> Play(PitcherSwayPlan plan, int pitches, int firstPa = 0)
        {
            var l = new List<(int, bool)>(); int left = 0, pa = firstPa;
            for (int i = 0; i < pitches; i++)
            {
                if (left == 0) { left = PaPitches[pa++ % PaPitches.Length]; if (plan.RakeDue) { plan.Raked(); l.Add((i, true)); } }
                left--;
                if (plan.Draw()) l.Add((i, false));
            }
            return l;
        }

        private static List<(int At, bool Rake)> Play(string name, ulong seed, int pitches) { var plan = new PitcherSwayPlan(); plan.SetPitcher(name, seed); return Play(plan, pitches); }

        private static List<int> Gaps(IReadOnlyList<(int At, bool Rake)> l) => l.Skip(1).Select((x, i) => x.At - l[i].At).ToList();

        [Test]
        public void ComesOnlyNowAndThen_AtIrregularIntervals()
        {
            var perPitcher = Enumerable.Range(0, 200).Select(i => Gaps(Play(Name(i), (ulong)(1000 + i), 1500))).ToList();
            foreach (var g in perPitcher)
            {
                Assert.That(g.Min(), Is.GreaterThanOrEqualTo(PitcherSwayPlan.MinGap), "続けて出ている");
                Assert.That(g.Average(), Is.InRange(4.0, 7.0), "多すぎる・少なすぎる投手がいる");
                Assert.That(g.Distinct().Count(), Is.GreaterThan(7), "同じ間隔で繰り返している");
            }
            Assert.That(perPitcher.SelectMany(g => g).Average(), Is.InRange(4.7, 5.7), "2つ合わせて5球に1回ほど");
        }

        /// <summary>オーナー決定（2026-12-29）:「交互に入れよう」「両方足して回数増やしていいよ」。</summary>
        [Test]
        public void SwayAndMoundRake_TakeTurns()
        {
            int firstRake = 0;
            for (int i = 0; i < 100; i++)
            {
                var l = Play(Name(i), (ulong)i, 600); if (l[0].Rake) firstRake++;
                for (int k = 1; k < l.Count; k++) Assert.That(l[k].Rake, Is.Not.EqualTo(l[k - 1].Rake), "同じしぐさが続いた");
            }
            Assert.That(firstRake, Is.InRange(30, 70), "試合の最初がいつも同じしぐさ");
        }

        /// <summary>汗ぬぐいと重なって始められなかった番は、次の打席へ持ち越す。打席の頭が来ない間は、いつまでも止まらずゆらっに替える。</summary>
        [Test]
        public void WaitingRake_IsKept_ButDoesNotBlockForever()
        {
            var plan = new PitcherSwayPlan(); plan.SetPitcher("山田", 3); int since = 0, n = 0, longest = 0;
            while (!plan.RakeDue && n++ < 1000) plan.Draw();
            Assert.That(plan.RakeDue, Is.True); plan.Draw(); Assert.That(plan.RakeDue, Is.True, "ならす番が消えた");
            for (int i = 0; i < 1000; i++) { since++; if (plan.Draw()) { longest = Mathf.Max(longest, since); since = 0; } }
            Assert.That(longest, Is.InRange(PitcherSwayPlan.RakeGiveUp, 90), "しぐさが出なくなった");
        }

        [Test]
        public void Habit_BelongsToThePitcher_AndAllKindsAppear()
        {
            PitcherSwayKind KindOf(string name, ulong seed) { var p = new PitcherSwayPlan(); p.SetPitcher(name, seed); return p.Kind; }
            var kinds = Enumerable.Range(0, 600).Select(i => KindOf(Name(i), 1)).ToList();
            for (int i = 0; i < 600; i += 37) Assert.That(KindOf(Name(i), 987654321UL), Is.EqualTo(kinds[i]), "試合が変わると癖が変わった");
            foreach (var k in new[] { PitcherSwayKind.KneeDip, PitcherSwayKind.Rock, PitcherSwayKind.Breath })
                Assert.That(kinds.Count(x => x == k), Is.InRange(150, 250), k + " の投手の数が偏っている");
        }

        [Test]
        public void Sequence_IsReproducible_AndDoesNotRestartWhenSidesChange()
        {
            Assert.That(Play("山田", 5, 300), Is.EqualTo(Play("山田", 5, 300)), "同じ試合を見直すと違う所で出る");
            Assert.That(Play("山田", 5, 300), Is.Not.EqualTo(Play("山田", 6, 300)), "どの試合でも同じ球で出る");
            // 攻守が替わるたびに乱数の列が頭へ戻ると、毎回同じ球で出る
            var plan = new PitcherSwayPlan(); var innings = new List<string>();
            for (int inning = 0; inning < 12; inning++)
            {
                plan.SetPitcher(inning % 2 == 0 ? "山田" : "佐藤", 5);
                innings.Add(string.Join(" ", Play(plan, 40)));
            }
            Assert.That(innings.Distinct().Count(), Is.GreaterThan(8), "回が替わるたびに同じ並びへ戻っている");
        }

        [Test]
        public void UnknownPitcher_StaysStill()
        {
            var plan = new PitcherSwayPlan(); plan.SetPitcher("", 1);
            for (int i = 0; i < 200; i++) Assert.That(plan.Draw(), Is.False);
        }

        [TestCase(PitcherSwayKind.KneeDip, false)]
        [TestCase(PitcherSwayKind.Rock, false)]
        [TestCase(PitcherSwayKind.Breath, false)]
        [TestCase(PitcherSwayKind.KneeDip, true)]
        public void Body_MovesWhileTheFeetStay_AndTheDeliveryStartsOnTime(PitcherSwayKind kind, bool left)
        {
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48); rig.SetHandedness(false, left); rig.ForcePitcherSway(kind);
            const float dt = 1f / 30f;
            for (int i = 0; i < 60; i++) rig.Tick(dt);
            rig.OnPitchWindup(0.47f);
            for (float t = 0f; t < DuelStageRig.WindupSeconds; t += dt) rig.Tick(dt);
            rig.OnPitchReleased(DuelStageRig.DefaultPitchInterval, DuelPitchOutcome.Take, new DuelPitchFlight(0.05f, 0.75f, 0.05f, 0.75f, 0.47f, 0.4f, 0f));

            PitcherSwayPose first = default; bool has = false; float hips = 0f, glove = 0f, cutAt = -1f; int swaying = 0;
            for (float t = 0f; t < DuelStageRig.DefaultPitchInterval; t += dt)
            {
                rig.Tick(dt);
                if (cutAt < 0f && rig.HasCutToNextWindup) cutAt = t + dt;
                if (rig.PitcherSwayForTest.Time < 0f) continue;
                var p = rig.PitcherSwayPoseForTest();
                if (!has) { has = true; first = p; }
                if (rig.PitcherSwayForTest.Swaying) swaying++;
                string at = $"{kind} セットに入って{rig.PitcherSwayForTest.Time:F2}秒";
                Assert.That(Vector3.Distance(p.LeftFoot, first.LeftFoot), Is.LessThan(0.01f), at + ": 左足が滑った");
                Assert.That(Vector3.Distance(p.RightFoot, first.RightFoot), Is.LessThan(0.01f), at + ": 右足が滑った");
                Assert.That(Vector3.Angle(p.Face, first.Face), Is.LessThan(12f), at + ": 捕手から目を離した");
                Assert.That(Mathf.Abs(p.HandGap - first.HandGap), Is.LessThan(0.01f), at + ": 投げる手がグラブから出た");
                hips = Mathf.Max(hips, Vector3.Distance(p.Hips, first.Hips)); glove = Mathf.Max(glove, Vector3.Distance(p.Glove, first.Glove));
            }
            Assert.That(has && swaying > 10, Is.True, "前提: セットに入ってゆらっとしている");
            Assert.That(hips, Is.InRange(0.012f, 0.12f), kind + ": 腰が動いていない・動きすぎ");
            Assert.That(glove, Is.InRange(0.03f, 0.25f), kind + ": グラブが動いていない・動きすぎ");
            Assert.That(cutAt, Is.EqualTo(DuelStageRig.DefaultPitchInterval - DuelStageRig.WindupSeconds).Within(0.05f), "足上げの始まる時刻がずれた");
        }

        /// <summary>打席の頭や采配を待つ間は次の球がいつか分からない。ときどき出て、終わり際に腕や頭が跳ばない。</summary>
        [TestCase(PitcherSwayKind.KneeDip)]
        [TestCase(PitcherSwayKind.Rock)]
        [TestCase(PitcherSwayKind.Breath)]
        public void WhileWaiting_SwaysOnceInAWhile_WithoutAJerk(PitcherSwayKind kind)
        {
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48); rig.ForcePitcherSway(kind);
            const float dt = 1f / 30f; const float seconds = 120f;
            var starts = new List<float>(); bool was = false; float worst = 0f, worstAt = 0f; var p = new PitcherSwayPose[3];
            for (int i = 0; i < seconds / dt; i++)
            {
                rig.Tick(dt); p[0] = p[1]; p[1] = p[2]; p[2] = rig.PitcherSwayPoseForTest();
                bool now = rig.PitcherSwayForTest.Swaying; if (now && !was) starts.Add(i * dt); was = now;
                if (i < 15) continue;   // 場面の頭の組み立て
                float jerk = Mathf.Max((p[2].Glove - 2f * p[1].Glove + p[0].Glove).magnitude, (p[2].Hips - 2f * p[1].Hips + p[0].Hips).magnitude);
                if (jerk > worst) { worst = jerk; worstAt = i * dt; }
            }
            TestContext.WriteLine($"{kind}: {seconds}秒で{starts.Count}回・1コマの急な動き {worst:F4}m（{worstAt:F2}秒）");
            Assert.That(starts.Count, Is.InRange(3, 9), "多すぎる・少なすぎる: " + string.Join(" ", starts));
            Assert.That(worst, Is.LessThan(0.014f), $"{worstAt:F2}秒に跳んだ");
        }
    }
}
