using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 誰が捕るか曖昧なフライの「オーライ」（design-18 §4.5-㊹）。実際の試合の打球を流し、声をかける野手・譲る野手の動きを見張る。
    /// 素体・収録が無い端末ではリグが組めないので Ignore する。
    /// </summary>
    public class FlyCallTests
    {
        private const float Dt = 1f / 30f;
        private const int Games = 12;
        private DuelStageRig _rig;

        [SetUp]
        public void Build()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            _rig.EnsureSize(64, 48); for (int i = 0; i < 6; i++) _rig.Tick(Dt);
        }

        [TearDown]
        public void Dispose() { DuelStageRig.FlyCallOff = false; _rig?.Dispose(); _rig = null; }

        private static List<PlaybackPlay> _plays;

        /// <summary>空中の打球が捕られた・落とされたプレーを、数試合ぶん集める（1回だけ作って使い回す）。</summary>
        private static List<PlaybackPlay> Plays()
        {
            if (_plays != null) return _plays;
            _plays = new List<PlaybackPlay>();
            for (ulong g = 1; g <= Games; g++)
            {
                var rng = new Xoshiro256Random(g); var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), new GameContext { CaptureTimelines = true }, g);
                while (prog.Advance()) if (prog.Current?.Play is { Ball: { Count: > 0 } } play) _plays.Add(play);
            }
            return _plays;
        }

        private static readonly FieldPosition[] Lefties = { FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.Shortstop, FieldPosition.ThirdBase, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField };

        [TestCase(false)]
        [TestCase(true)]
        public void CallerSpreadsHisArms_AndTheOtherPullsUp(bool left)
        {
            _rig.SetFielderHandedness(left ? Lefties : null); int calls = 0, chased = 0; float widest = 0f;
            foreach (var play in Plays())
            {
                _rig.BeginFieldPlay(play, 0f);
                if (_rig.FlyCallForTest is not { } c) { _rig.EndFieldPlay(); continue; }
                calls++; var second = _rig.FlyCallSecondForTest; string at = $"{c.Who}が捕り{second}が譲る 捕る{c.Catch:F2}秒";
                Assert.That(second, Is.Not.EqualTo(c.Who), at);
                float spread = 0f, near = 99f, gap = 99f, face = 0f; Vector3 s0 = default, s1 = default; bool has = false, first = false; float drift = 0f;
                for (float t = Mathf.Max(0f, c.From - 0.8f); t < c.Catch + 0.05f; t += Dt)
                {
                    _rig.Tick(Dt); _rig.SetFieldTime(t); var p = _rig.FlyCallPoseForTest(c.Who); var q = _rig.FlyCallPoseForTest(second);
                    if (!first) { first = true; s0 = q.Hips; }
                    if (t > c.From + 0.55f && t < c.Fold) { spread = Mathf.Max(spread, Vector3.Distance(p.Left, p.Right)); face = Mathf.Max(face, p.ChestOffDeg); }
                    near = Mathf.Min(near, Flat(p.Hips, q.Hips));
                    if (t > c.Catch - 0.35f) { if (!has) { has = true; s1 = q.Hips; } drift = Mathf.Max(drift, Flat(q.Hips, s1)); }
                    if (Mathf.Abs(t - c.Catch) < 0.03f) gap = Mathf.Min(gap, p.GloveToBall);
                }
                _rig.EndFieldPlay();
                if (Flat(s0, s1) > 2f) chased++;
                widest = Mathf.Max(widest, spread);
                Assert.That(spread, Is.GreaterThan(1.15f), at + ": 両手が広がっていない");
                Assert.That(face, Is.LessThan(35f), at + ": 横を向いたまま手を広げている");
                Assert.That(near, Is.GreaterThan(2.3f), at + ": 2人がぶつかる");
                Assert.That(drift, Is.LessThan(0.4f), at + ": 譲る野手が止まっていない");
                Assert.That(gap, Is.LessThan(0.2f), at + ": 捕る瞬間に球がグラブに無い");
            }
            TestContext.WriteLine($"{Games}試合で{calls}回・2m以上追ってきた{chased}回・手の開き最大{widest:F2}m");
            Assert.That(calls / (float)Games, Is.InRange(1f, 4f), "2人が集まるフライだけ（1試合に2回ほど）");
            Assert.That(chased, Is.GreaterThan(calls / 4), "もう1人が追ってこない");
        }

        /// <summary>1人で捕るフライでは手を広げない（オーナー指摘 2026-12-30）。声をかけるときは、2人目もほぼ同時に落下点へ着ける。</summary>
        [Test]
        public void OnlyWhenTwoFieldersCouldTakeIt()
        {
            int alone = 0;
            foreach (var play in Plays())
            {
                _rig.BuildFieldCatchPlanForTest(play); var under = _rig.UnderFlyPlanForTest(); if (under.Length == 0) continue;
                var who = under[0].Pos; float tc = under[0].TCatch; var land = At(play, who, tc); float soonest = 99f;
                foreach (FieldPosition p in System.Enum.GetValues(typeof(FieldPosition))) if (p != who && p != FieldPosition.DesignatedHitter) soonest = Mathf.Min(soonest, (At(play, p, 1.2f) - land).magnitude / 6.2f);
                _rig.BeginFieldPlay(play, 0f); bool called = _rig.FlyCallForTest is { }; _rig.EndFieldPlay();
                if (soonest > tc) { alone++; Assert.That(called, Is.False, $"{who} が1人で捕るフライで声をかけた"); }
            }
            Assert.That(alone, Is.GreaterThan(Games * 5), "前提: 1人で捕るフライが大半");
        }

        /// <summary>絵だけの変更: 捕る野手・捕る時刻・球の道は変わらない。</summary>
        [Test]
        public void DoesNotChangeWhoCatchesOrWhen()
        {
            int calls = 0;
            foreach (var play in Plays())
            {
                DuelStageRig.FlyCallOff = true; _rig.BeginFieldPlay(play, 0f); var off = _rig.CatchPlanForTest().Select(x => (x.Pos, x.TCatch, x.Kind)).ToArray(); _rig.EndFieldPlay();
                DuelStageRig.FlyCallOff = false; _rig.BeginFieldPlay(play, 0f); var on = _rig.CatchPlanForTest().Select(x => (x.Pos, x.TCatch, x.Kind)).ToArray(); bool called = _rig.FlyCallForTest is { }; _rig.EndFieldPlay();
                if (called) calls++;
                Assert.That(on.Length, Is.EqualTo(off.Length)); for (int i = 0; i < on.Length; i++) { Assert.That(on[i].Pos, Is.EqualTo(off[i].Pos)); Assert.That(on[i].TCatch, Is.EqualTo(off[i].TCatch).Within(0.02f)); Assert.That(on[i].Kind, Is.EqualTo(off[i].Kind)); }
            }
            Assert.That(calls, Is.GreaterThan(5), "前提: 声をかけるプレーがある");
        }

        private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
        private static Vector2 At(PlaybackPlay play, FieldPosition pos, float t) { var p = PlaybackEvaluator.FielderAt(play, pos, t).Pos; return new Vector2((float)p.X, (float)p.Y); }
    }
}
