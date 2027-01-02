using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 併殺で二塁に入った野手（6-4-3・4-6-3 など・design-18 §4.5-62）: 走り込んでベースを踏みながら受け、勢いを止めて一塁へ踏み出し、体ごと投げる。
    /// 以前は両足で二塁をまたいで待ち、どちらの足もベースを踏まず、ほぼ半周回って腕だけで投げ、走者が体をすり抜けていた。
    /// </summary>
    public sealed class PivotCatchViewTests
    {
        private const float Dt = 1f / 30f;
        private static readonly Vector2 Bag = new Vector2(0f, 38.8f);
        private DuelStageRig _rig;

        [SetUp]
        public void BuildRig()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); for (int i = 0; i < 24; i++) _rig.Tick(1f / DuelStageRig.PoseFps);
        }

        [TearDown]
        public void DisposeRig() { DuelStageRig.RelayHalfTurnOff = false; _rig?.Dispose(); _rig = null; }

        private sealed class Frame
        {
            public float T, KneeR, KneeL, AnkleR, AnkleL, Fold, Pelvis, Chest, Ahead, HandSpeed, Runner, Glove;
            public Vector3 ToeR, ToeL, Head;
        }

        /// <summary>受ける前から投げ終わりまでを流して、1コマずつ読む。</summary>
        private (Frame[] F, float Catch, float Release, FieldPosition Who) Play(string id, bool left = false)
        {
            var play = StealSlideViewTests.SlidePlay(id); var th = play.Ball.OfType<EndpointBallSegment>().Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).ToArray();
            int k = System.Array.FindIndex(th, x => x.ToBase == "second"); var who = th[k].ToRole.Value; float tc = (float)th[k].T1, tr = (float)th[k + 1].T0;
            _rig.SetFielderHandedness(left ? new[] { who } : new FieldPosition[0]); _rig.BeginFieldPlay(play, 0f);
            Assert.That(_rig.PivotForTest(out var pivot, out float planned, out _), Is.True, "二塁で受けて投げる予定が無い"); Assert.That(pivot, Is.EqualTo(who)); Assert.That(planned, Is.EqualTo(tc).Within(1e-3f));
            Assert.That(_rig.StepThrowForTest(out _, out _, out _, out float release), Is.True); Assert.That(release, Is.EqualTo(tr).Within(1e-3f), "投げる時刻が変わった");
            var to = th[k + 1].At(th[k + 1].T1 - th[k + 1].T0); var aim = new Vector2((float)to.X, (float)to.Y) - Bag; aim.Normalize(); float az = Mathf.Atan2(aim.x, aim.y) * Mathf.Rad2Deg;
            var an = _rig.PivotAnimatorForTest; Vector3 P(HumanBodyBones b) => _rig.StagePointForTest(an.GetBoneTransform(b).position);
            var list = new System.Collections.Generic.List<Frame>(); var lastHand = Vector3.zero; string runner = play.Runners.First(r => r.Label != "打").Label;
            for (float t = 0f; t < tr + 0.35f; t += Dt)
            {
                _rig.Tick(Dt); _rig.SetFieldTime(t); var hand = P(HumanBodyBones.RightHand); float speed = (hand - lastHand).magnitude / Dt; lastHand = hand;
                if (t < tc - 0.14f) continue;
                Vector3 hips = P(HumanBodyBones.Hips), rh = P(HumanBodyBones.RightUpperLeg), lh = P(HumanBodyBones.LeftUpperLeg);
                float Knee(HumanBodyBones u, HumanBodyBones l, HumanBodyBones f) => 180f - Vector3.Angle(P(u) - P(l), P(f) - P(l)); float Ankle(HumanBodyBones l, HumanBodyBones f, HumanBodyBones o) => Vector3.Angle(P(l) - P(f), P(o) - P(f));
                float Yaw(Vector3 r, Vector3 l) => Mathf.DeltaAngle(az, Mathf.Atan2(r.x - l.x, r.z - l.z) * Mathf.Rad2Deg - 90f) * 1f;
                var across = (rh - lh).normalized; var up = Vector3.ProjectOnPlane(P(HumanBodyBones.Spine) - hips, across); var run = _rig.RunnerHipsForTest(runner);
                list.Add(new Frame
                {
                    T = t, KneeR = Knee(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot), KneeL = Knee(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
                    AnkleR = Ankle(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes), AnkleL = Ankle(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
                    Fold = Vector3.Angle(up, P(HumanBodyBones.Neck) - P(HumanBodyBones.Chest)), Pelvis = Yaw(rh, lh), Chest = Yaw(P(HumanBodyBones.RightUpperArm), P(HumanBodyBones.LeftUpperArm)),
                    Ahead = Vector2.Dot(new Vector2(hips.x, hips.z) - Bag, aim), HandSpeed = speed, ToeR = P(HumanBodyBones.RightToes), ToeL = P(HumanBodyBones.LeftToes), Head = P(HumanBodyBones.Head),
                    Runner = new Vector2(hips.x - run.x, hips.z - run.z).magnitude, Glove = Vector3.Distance(_rig.GloveCenterForTest(who), _rig.BallLocalPointForTest()),
                });
            }
            _rig.EndFieldPlay();
            return (list.ToArray(), tc, tr, who);
        }

        private static readonly string[] Plays = { "pivot-643-lab", "pivot-543-lab", "pivot-463-lab", "pivot-163-lab", "pivot-643-fast-lab", "pivot-463-fast-lab", "pivot-643-slow-lab" };

        /// <summary>受ける瞬間に、片足がベースの上にある。球はグラブに届いていて、体は走り込んできた勢いのまま（立って待たない）。</summary>
        [Test]
        public void HeIsOnTheBag_AndStillMoving_WhenHeCatches([ValueSource(nameof(Plays))] string id)
        {
            var (f, tc, _, who) = Play(id); var at = f.Last(x => x.T <= tc + 1e-3f); bool shortstop = who == FieldPosition.Shortstop; var toe = shortstop ? at.ToeR : at.ToeL;
            Assert.That((new Vector2(toe.x, toe.z) - Bag).magnitude, Is.LessThan(0.26f), "ベースを踏んでいない"); Assert.That(toe.y, Is.InRange(0.05f, 0.16f), "足がベースの上に無い");
            Assert.That(at.Glove, Is.LessThan(0.12f), "グラブが球に届いていない");
            var before = f.First(x => x.T >= tc - 0.11f); Assert.That((new Vector2(at.Head.x, at.Head.z) - new Vector2(before.Head.x, before.Head.z)).magnitude / (at.T - before.T), Is.GreaterThan(0.7f), "立って待っている");
        }

        /// <summary>脚は伸び切らず、足首も胴も折れすぎない（オーナー指摘 2027-01-02「足の腰の角度が急すぎるとことか、グニャってなってるとこある」）。</summary>
        [Test]
        public void HisLegsAndTrunk_StayWithinAHumanRange([ValueSource(nameof(Plays))] string id)
        {
            foreach (var x in Play(id).F)
            {
                string when = $"{x.T:F2}秒"; Assert.That(Mathf.Min(x.KneeR, x.KneeL), Is.GreaterThan(12f), $"{when} ひざが伸び切る"); Assert.That(Mathf.Max(x.KneeR, x.KneeL), Is.LessThan(115f), $"{when} ひざが曲がりすぎ");
                Assert.That(Mathf.Min(x.AnkleR, x.AnkleL), Is.GreaterThan(62f), $"{when} 足首が折れる"); Assert.That(Mathf.Max(x.AnkleR, x.AnkleL), Is.LessThan(150f), $"{when} つま先立ち"); Assert.That(x.Fold, Is.LessThan(24f), $"{when} 胴が折れる");
            }
        }

        /// <summary>腰が先に開き、胸が遅れ、腕が最後（オーナー指摘 2027-01-02「腕の力だけで投げてるように見える」）。踏み出す間に、体は一塁へ進む。</summary>
        [Test]
        public void HeThrowsWithHisBody_HipsThenChestThenArm([ValueSource(nameof(Plays))] string id)
        {
            var (f, tc, tr, _) = Play(id); float from = Mathf.Lerp(tc, tr, 0.45f); var throwing = f.Where(x => x.T >= from && x.T <= tr + Dt).ToArray();
            float hips = throwing.First(x => x.Pelvis < 50f).T, chest = throwing.First(x => x.Chest < 50f).T, arm = throwing.OrderByDescending(x => x.HandSpeed).First().T;
            Assert.That(chest - hips, Is.GreaterThan(0.04f), "胸が腰と同時に回る"); Assert.That(arm - chest, Is.GreaterThan(0.02f), "腕が胸より先に振れる");
            Assert.That(throwing.Max(x => x.Chest - x.Pelvis), Is.InRange(25f, 50f), "腰と胸の差");
            Assert.That(throwing.Last().Ahead - throwing.First().Ahead, Is.GreaterThan(0.2f), "踏み出す間に、体が一塁へ進まない");
        }

        /// <summary>着いている足は滑らない。走者は体をすり抜けない。頭は1コマで跳ばない。</summary>
        [Test]
        public void HisFeetHold_AndTheRunnerPassesBeside([ValueSource(nameof(Plays))] string id)
        {
            var (f, tc, tr, who) = Play(id); float hold = tr - tc, plant = tc + hold * (who == FieldPosition.Shortstop ? 0.52f : 0.35f), push = tc + hold * 0.62f, slide = 0f;
            for (int i = 1; i < f.Length; i++)
            {
                if (f[i - 1].T > plant && f[i].T < push) slide += Vector2.Distance(new Vector2(f[i].ToeR.x, f[i].ToeR.z), new Vector2(f[i - 1].ToeR.x, f[i - 1].ToeR.z));
                Assert.That((f[i].Head - f[i - 1].Head).magnitude, Is.LessThan(0.24f), $"{f[i].T:F2}秒 頭が1コマで跳ぶ");
            }
            Assert.That(slide, Is.LessThan(0.04f), "軸足が滑る"); Assert.That(f.Min(x => x.Runner), Is.GreaterThan(0.45f), "走者が体に重なる");
        }

        /// <summary>左投げのショートは鏡写しで同じ形。左投げのセカンドは背中で受けることになるので、今までの動きのまま。</summary>
        [Test]
        public void LeftHanders_MirrorAtShort_AndAreLeftAloneAtSecond()
        {
            foreach (var x in Play("pivot-463-lab", left: true).F) { Assert.That(Mathf.Min(x.KneeR, x.KneeL), Is.GreaterThan(12f)); Assert.That(Mathf.Min(x.AnkleR, x.AnkleL), Is.GreaterThan(62f)); }
            _rig.SetFielderHandedness(new[] { FieldPosition.SecondBase }); _rig.BeginFieldPlay(StealSlideViewTests.SlidePlay("pivot-643-lab"), 0f); Assert.That(_rig.PivotForTest(out _, out _, out _), Is.False); _rig.EndFieldPlay();
        }

        /// <summary>自分で踏んで投げる 6-6-3・4-4-3、外野からの中継、ほかの送球には掛からない。</summary>
        [Test]
        public void OtherPlays_AreLeftAlone()
        {
            foreach (var id in new[] { "dp-663-lab", "dp-443-lab", "relay-half-center-lab", "if-grounder-3b-lab" }) { _rig.BeginFieldPlay(StealSlideViewTests.SlidePlay(id), 0f); Assert.That(_rig.PivotForTest(out _, out _, out _), Is.False, id); _rig.EndFieldPlay(); }
        }
    }
}
