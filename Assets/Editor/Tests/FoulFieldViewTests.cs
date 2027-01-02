using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>線ぎわのファウルと、バックネットに当たるファウルの絵（issue #3675）。素体・収録が無い端末では Ignore する。</summary>
    public class FoulFieldViewTests
    {
        private const float Dt = 1f / 60f;
        private DuelStageRig _rig;

        [SetUp]
        public void Build()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(64, 48); for (int i = 0; i < 24; i++) _rig.Tick(1f / DuelStageRig.PoseFps);
        }

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        internal static PlaybackPlay Foul(ForcedOutcome kind)
        {
            var field = new FieldGeometry(); var aero = new Aerodynamics(); var c = new FieldingCoefficients(); var fs = field.StandardAlignment().ToArray();
            var b = ForcedFoulBall.For(kind, field, aero, fs, c);
            return PlayTimelineAdapter.ToPlaybackPlay(TimelineBuilder.BuildFoulFlight(b, aero, c, field, false, false, false,
                FoulView.Chase(b, field, aero, fs, c) ?? FoulView.LineChase(b, field, aero, fs, c)));
        }

        /// <summary>捕手は追わず、少したってから振り向く。足は片方ずつ踏み替え、もう片方は地面に置いたまま（オーナー指摘 2027-01-02）。</summary>
        [Test]
        public void TheCatcherOnlyTurnsToLookBack_SteppingOneFootAtATime()
        {
            var play = Foul(ForcedOutcome.BackstopFoul); float contact = (float)TimelineBuilder.ContactAt, hit = (float)play.BackstopHit.Value.T;
            var ump = _rig.PlateUmpireHomeForTest; _rig.BeginFieldPlay(play, contact + 0.2f);
            Vector3 hips0 = default, lastR = default, lastL = default, face = default; float slip = 0f, moved = 0f, early = 0f, atHit = 0f, yaw = 0f; bool seen = false;
            for (float t = contact + 0.2f; t < play.Dur; t += Dt)
            {
                _rig.Tick(Dt); _rig.SetFieldTime(t);
                var p = _rig.CatcherLookBackForTest(); var hips = _rig.FielderHipsForTest(FieldPosition.Catcher); yaw = Mathf.Abs(Mathf.DeltaAngle(0f, p.Yaw)); face = p.Face;
                if (!seen) { hips0 = hips; seen = true; }
                else if (t > contact + 0.35f) slip = Mathf.Max(slip, Mathf.Min(Flat(p.ToeR - lastR), Flat(p.ToeL - lastL)));
                lastR = p.ToeR; lastL = p.ToeL; moved = Mathf.Max(moved, Flat(hips - hips0));
                if (t < contact + 0.45f) early = Mathf.Max(early, yaw);
                if (t < hit) atHit = yaw;
                Assert.That(Mathf.Abs(hips.x - _rig.PlateUmpireForTest.x), Is.GreaterThan(0.75f), "球審の陰に隠れて、振り向く捕手が見えない");
            }
            Assert.That(early, Is.LessThan(3f), "打たれてすぐに回り始めている（反応が速すぎる）");
            Assert.That(atHit, Is.InRange(40f, 150f), "球が網に当たるころに、振り向いている途中でない");
            Assert.That(yaw, Is.GreaterThan(140f), "後ろを向き切っていない");
            Assert.That(moved, Is.LessThan(0.4f), $"捕手が{moved:F2}m 動いた（追わない）");
            Assert.That(slip, Is.LessThan(0.012f), $"両足が同時に地面を滑った（1コマ{slip * 100f:F1}cm）");
            Assert.That(face.z, Is.LessThan(-0.5f), "顔が後ろを向いていない");
            _rig.EndFieldPlay(); Assert.That(Flat(_rig.PlateUmpireHomeForTest - ump), Is.LessThan(0.001f), "球審が元の場所へ戻っていない");
        }

        [Test]
        public void TheNetIsShownOnlyInThisScene_AndTheLensIsPutBack()
        {
            float near = _rig.CameraNearForTest; Assert.That(_rig.BackstopNetShownForTest, Is.False);
            var play = Foul(ForcedOutcome.BackstopFoul); _rig.BeginFieldPlay(play, 1.1f); _rig.SetFieldTime(1.2f);
            Assert.That(_rig.BackstopNetShownForTest, Is.True, "網が出ていない"); Assert.That(_rig.CameraNearForTest, Is.GreaterThan(20f), "ネット裏の客席や壁が写る");
            _rig.SetFieldTime((float)play.BackstopHit.Value.T + 0.12f); Assert.That(_rig.BackstopNetSagForTest, Is.GreaterThan(0.2f), "球が当たっても網がたわまない");
            _rig.EndFieldPlay();
            Assert.That(_rig.BackstopNetShownForTest, Is.False, "網が残った"); Assert.That(_rig.CameraNearForTest, Is.EqualTo(near).Within(1e-4f));
            _rig.BeginFieldPlay(Foul(ForcedOutcome.LineFoulThird), 1.1f); Assert.That(_rig.BackstopNetShownForTest, Is.False);
        }

        /// <summary>塁審は、球の通り道と追う内野手をよけて立ち、行方が決まってから両手を上げる。ほかのプレーでは定位置に戻る。</summary>
        [TestCase(ForcedOutcome.LineFoulThird, FieldPosition.ThirdBase, 2)]
        [TestCase(ForcedOutcome.LineFoulFirst, FieldPosition.FirstBase, 0)]
        public void TheBaseUmpireStandsClear_AndRaisesBothHandsAfterTheBallPasses(ForcedOutcome kind, FieldPosition who, int ump)
        {
            var play = Foul(kind); float call = (float)play.Judgements[0].T, near = 9f, ball = 9f, before = -9f, after = -9f; _rig.BeginFieldPlay(play, 1.05f);
            for (float t = 1.05f; t < play.Dur; t += Dt)
            {
                _rig.Tick(Dt); _rig.SetFieldTime(t); var u = _rig.BaseUmpAnimatorForTest(ump).Value.Animator; var at = _rig.BaseUmpGroundForTest(ump).Value.Pos;
                near = Mathf.Min(near, Flat(_rig.FielderHipsForTest(who) - at));
                if (PlaybackEvaluator.BallAt(play, t) is { } b) ball = Mathf.Min(ball, Flat(new Vector3((float)b.X, 0f, (float)b.Y) - at));
                float Y(HumanBodyBones bone) => u.GetBoneTransform(bone).position.y; float low = Mathf.Min(Y(HumanBodyBones.LeftHand), Y(HumanBodyBones.RightHand)) - Y(HumanBodyBones.Head);
                if (t < call - 0.25f) before = Mathf.Max(before, low); else after = Mathf.Max(after, low);
            }
            Assert.That(near, Is.GreaterThan(2.5f), "塁審と内野手が重なる"); Assert.That(ball, Is.GreaterThan(2.5f), "塁審が球の通り道に立っている");
            Assert.That(before, Is.LessThan(-0.2f), "行方が決まる前に手を上げた"); Assert.That(after, Is.GreaterThan(0f), "両手が頭より上に上がらない");

            var spot = _rig.BaseUmpGroundForTest(ump).Value.Pos; _rig.EndFieldPlay(); _rig.BeginFieldPlay(Foul(ForcedOutcome.BackstopFoul), 1.1f);
            Assert.That(Flat(_rig.BaseUmpGroundForTest(ump).Value.Pos - spot), Is.GreaterThan(3f), "次のプレーで、塁審が定位置へ戻っていない");
        }

        /// <summary>対決ビューのままのファウル: 当たった少し後に球審が両手を頭の上へ上げ、次の球の前に構えへ戻る（オーナー依頼 2027-01-02）。</summary>
        [TestCase(4.9f, true)]    // 捕手が新しい球を投げ返す、ふつうの間
        [TestCase(2.8f, false)]   // 2倍速以上の短い間
        public void ThePlateUmpireRaisesBothHands_OnAFoulShownInTheDuelView(float next, bool returns)
        {
            var play = Foul(ForcedOutcome.GroundFoul); Assert.That(play.FoulView, Is.EqualTo(FoulViewKind.None));
            _rig.OnPitchReleased(next, DuelPitchOutcome.FoulContact, null, play.Ball[1]); if (returns) Assert.That(_rig.BeginReturnThrow(), Is.True); for (float t = 0f; t < _rig.CallMomentSeconds; t += Dt) _rig.Tick(Dt);
            float ready = _rig.UmpireHandsForTest().LowHandAboveHeadM; _rig.UmpireCallsFoul(); float soon = -9f, top = -9f, topAt = 0f, last = 0f; Vector3 hips = _rig.PlateUmpireHipsForTest, stand = hips; float jump = 0f, low = hips.y, up = 0f; string log = "";
            float end = next - _rig.CallMomentSeconds;
            for (float t = 0f; t < end; t += Dt)
            {
                _rig.Tick(Dt); last = _rig.UmpireHandsForTest().LowHandAboveHeadM;
                var hp = _rig.PlateUmpireHipsForTest; if (t > 0f && Vector3.Distance(hp, hips) > 0.001f) { jump = Mathf.Max(jump, Vector3.Distance(hp, hips)); log += $"{t:F2}:{Vector3.Distance(hp, hips) * 100f:F1} "; } hips = hp;
                if (t > end - 0.3f) up = Mathf.Max(up, hp.y);
                if (t < 0.25f) soon = Mathf.Max(soon, last); if (last > top) { top = last; topAt = t; }
            }
            Assert.That(soon, Is.LessThan(ready + 0.1f), "当たった瞬間に手が上がっている"); Assert.That(top, Is.GreaterThan(0.1f), $"両手が頭より上に上がらない（{top:F2}m）");
            Assert.That(jump, Is.LessThan(0.07f), $"球審の体が1コマで{jump * 100f:F0}cm 跳んだ: {log}");
            Assert.That(Flat(_rig.PlateUmpireHipsForTest - stand), Is.LessThan(0.06f), "構えに戻った球審が、元と違う場所に立っている");
            Assert.That(up, Is.LessThan(low + 0.03f), "次の球を投げるのに、球審がまだ立っている");
            Assert.That(topAt, Is.InRange(0.4f, 1.8f)); Assert.That(last, Is.LessThan(ready + 0.15f), "次の球までに構えへ戻っていない");
        }

        /// <summary>守備ビューで見せるファウル: 球審も、行方が決まってから両手を上げ、対決ビューへ戻るときは構えに戻っている。</summary>
        [TestCase(ForcedOutcome.ChasedFoulFly)]
        [TestCase(ForcedOutcome.BigFoul)]
        [TestCase(ForcedOutcome.LineFoulFly)]
        [TestCase(ForcedOutcome.LineFoulThird)]
        [TestCase(ForcedOutcome.BackstopFoul)]
        public void ThePlateUmpireRaisesBothHands_OnceTheFieldViewSettlesIt(ForcedOutcome kind)
        {
            var play = Foul(kind); Assert.That(play.FoulView, Is.Not.EqualTo(FoulViewKind.None)); float call = (float)play.Judgements[0].T, t0 = (float)TimelineBuilder.ContactAt + 0.25f, before = -9f, after = -9f;
            _rig.BeginFieldPlay(play, t0); float ready = _rig.UmpireHandsForTest().LowHandAboveHeadM;
            for (float t = t0; t < play.Dur; t += Dt)
            {
                _rig.Tick(Dt); _rig.SetFieldTime(t); float h = _rig.UmpireHandsForTest().LowHandAboveHeadM;
                if (t < Mathf.Max(call, t0 + 0.1f)) before = Mathf.Max(before, h); else after = Mathf.Max(after, h);
            }
            Assert.That(before, Is.LessThan(ready + 0.1f), "行方が決まる前に手が上がっている"); Assert.That(after, Is.GreaterThan(0.1f), $"両手が頭より上に上がらない（{after:F2}m）");
            _rig.EndFieldPlay(); _rig.Tick(Dt); Assert.That(_rig.UmpireHandsForTest().Clip, Is.LessThan(0f), "対決ビューへ戻っても、手を上げる収録が続いている");
            Assert.That(Flat(_rig.PlateUmpireForTest - _rig.PlateUmpireHomeForTest), Is.LessThan(0.03f), "対決ビューへ戻った球審が、元と違う場所に立っている");
        }

        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }
}
