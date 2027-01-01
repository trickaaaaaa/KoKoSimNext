using System.Collections.Generic;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// タイミングを外され、体が前へ出された振り（<c>DuelStageRig.LungeSwing.cs</c>・design-18 §4.5-55）。踏み出しまではふつうの振りで、途中で
    /// 腕とバットが待つ間に体が前へ流れ、片手で合わせにいったあと、後ろの膝が地面に着く。素体・収録の無い端末では組めないので Ignore する。
    /// 回し方: python3 tools/run-editmode-tests.py LungeSwingTests
    /// </summary>
    public class LungeSwingTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps, Flight = 0.50f;
        private DuelStageRig _rig;
        private Frame _stance;     // 振る前の構え
        private float _backAt;     // リグが答える、球を離してから構えに戻るまで[s]

        [TearDown]
        public void CleanUp() { _rig?.Dispose(); _rig = null; DuelTuning.SwingSideForCapture = 0; }

        private static readonly HumanBodyBones[] Bones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightToes,
        };
        private const int Hips = 0, Head = 1, FrontHand = 2, RearHand = 3, FrontFoot = 4, FrontKnee = 6, RearKnee = 7, RearToe = 10;

        private sealed class Frame { public float T, Clip, Contact, Gap, FrontOnBat, RearOnBat, FrontWrist, Turned, ChestTurned, FrontTwist, ToeOut; public bool OnSwing; public Vector3[] P; public Vector3 Sweet, Axis, Target; }

        /// <summary>1球ぶんを録る。side＝コース[m]（外角が正）。座標は、左打者も右打者にそろえる（x を裏返す）。</summary>
        private List<Frame> Record(DuelPitchOutcome outcome, bool left, bool lunge, float side, float height, float after, float next = -1f)
        {
            DuelTuning.SwingSideForCapture = lunge ? (int)DuelStageRig.SwingSide.Lunge : 0; _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(left, false); for (int i = 0; i < 24; i++) _rig.Tick(Pose);
            var (bat, helmet) = _rig.BatAndHelmetForTest; var gap = new SwingTopTests.BatHelmetGap(bat, helmet); float m = left ? -1f : 1f; _stance = Read(0f, m, gap);
            _rig.OnPitchWindup(Flight); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Pose) _rig.Tick(Pose);
            float x = side * m; _rig.OnPitchReleased(next, outcome, new DuelPitchFlight(x, height, x, height, Flight, 0.2f, 0.3f, 112f), outcome == DuelPitchOutcome.FoulContact ? new ArcSegment(0, 0, 0, 1.0, -16f * m, 34f, 18f) : null);
            _backAt = _rig.LungeBackSeconds;
            var l = new List<Frame>(); for (float t = 0f; t < Flight + after; t += Pose) { _rig.Tick(Pose); l.Add(Read(t + Pose - Flight, m, gap)); }
            CleanUp(); return l;
        }

        private Frame Read(float t, float m, SwingTopTests.BatHelmetGap gap)
        {
            var an = _rig.BatterAnimatorForTest; var root = _rig.BatterRootForTest; var bat = _rig.BatTransformForTest; float half = _rig.BatHalfLengthForTest;
            Vector3 Side(Vector3 v) { v.x *= m; return v; }
            Vector3 P(HumanBodyBones b) => Side(root.InverseTransformPoint(an.GetBoneTransform(b).position));
            float OnBat(HumanBodyBones hand, HumanBodyBones mid)
            {
                var p = Vector3.Lerp(an.GetBoneTransform(hand).position, an.GetBoneTransform(mid).position, 0.65f); float along = Mathf.Clamp(Vector3.Dot(p - bat.position, bat.up), -half, half);
                return Vector3.Distance(p, bat.position + bat.up * along);
            }
            float Yaw(HumanBodyBones l, HumanBodyBones r) { var d = P(r) - P(l); return Mathf.DeltaAngle(180f, Mathf.Atan2(d.z, -d.x) * Mathf.Rad2Deg); }   // 体の向き。投手側0・本塁側90・捕手側180・背中側は負
            // 前の前腕のひねり[度]: 親指の側が、肩のほうを向いていれば0
            float Twist()
            {
                Vector3 Q(HumanBodyBones b) => an.GetBoneTransform(b).position; var e = Q(HumanBodyBones.LeftLowerArm); var f = (Q(HumanBodyBones.LeftHand) - e).normalized;
                return Vector3.Angle(Vector3.ProjectOnPlane(Q(HumanBodyBones.LeftUpperArm) - e, f), Vector3.ProjectOnPlane(Q(HumanBodyBones.LeftIndexProximal) - Q(HumanBodyBones.LeftLittleProximal), f));
            }
            float Wrist() => Vector3.Angle(an.GetBoneTransform(HumanBodyBones.LeftHand).position - an.GetBoneTransform(HumanBodyBones.LeftLowerArm).position, an.GetBoneTransform(HumanBodyBones.LeftMiddleProximal).position - an.GetBoneTransform(HumanBodyBones.LeftHand).position);
            var s = _rig.SwingForTest; var sweet = _rig.BatSweetForTest;
            return new Frame
            {
                T = t, Clip = s.Clip, Contact = s.Contact, OnSwing = s.Swinging, P = System.Array.ConvertAll(Bones, P), Sweet = Side(sweet.Sweet), Axis = Side(sweet.Axis), Target = Side(s.Target), Gap = gap.Metres(),
                FrontOnBat = OnBat(HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal), RearOnBat = OnBat(HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal), FrontWrist = Wrist(), Turned = Yaw(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg), ChestTurned = Yaw(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm), FrontTwist = Twist(), ToeOut = Mathf.Atan2(P(HumanBodyBones.LeftFoot).x - P(HumanBodyBones.LeftToes).x, P(HumanBodyBones.LeftToes).z - P(HumanBodyBones.LeftFoot).z) * Mathf.Rad2Deg,
            };
        }

        private static int HitAt(List<Frame> l) { int i = l.FindIndex(f => f.OnSwing && f.Clip >= f.Contact - 1e-3f); Assert.That(i, Is.GreaterThan(5), "前提: 当たる瞬間が録れている"); return i; }

        private static bool Lunges(DuelPitchOutcome outcome, float kmh = 110f, float previous = 130f, float outside = 0.15f, float y = 0.60f, bool left = false, float hit = 80f)
            => DuelStageRig.LungesAt(outcome, kmh, previous, left ? -outside : outside, y, left, hit);

        /// <summary>前の球よりずっと遅い球を、低めか外で振ったときだけ。空振り・ファウル・弱い当たりのどれでも出る（オーナー決定 2027-01-01）。</summary>
        [Test]
        public void ItHappens_WhenASlowerPitchFoolsTheBatter([Values(false, true)] bool left)
        {
            foreach (var o in new[] { DuelPitchOutcome.SwingMiss, DuelPitchOutcome.FoulContact, DuelPitchOutcome.InPlayContact }) Assert.That(Lunges(o, left: left), Is.True, $"{o}");
            foreach (var o in new[] { DuelPitchOutcome.Take, DuelPitchOutcome.CalledStrike, DuelPitchOutcome.HitByPitch, DuelPitchOutcome.NotCaught }) Assert.That(Lunges(o, left: left), Is.False, $"{o}");
            Assert.That(Lunges(DuelPitchOutcome.InPlayContact, left: left, hit: 130f), Is.False, "強い当たり"); Assert.That(Lunges(DuelPitchOutcome.FoulContact, left: left, hit: 130f), Is.False, "大きなファウルも強い当たり（issue #3637）"); Assert.That(Lunges(DuelPitchOutcome.FoulContact, left: left, hit: 90f), Is.True, "弱いファウル");
            foreach (var o in new[] { DuelPitchOutcome.InPlayContact, DuelPitchOutcome.FoulContact }) { Assert.That(Lunges(o, left: left, hit: 140f), Is.False, $"{o} 140km/h"); Assert.That(Lunges(o, left: left, hit: 110f), Is.True, $"{o} 110km/h"); }
            Assert.That(Lunges(DuelPitchOutcome.SwingMiss, left: left, kmh: 119f), Is.False, "球速の差が小さい"); Assert.That(Lunges(DuelPitchOutcome.SwingMiss, left: left, kmh: 130f, previous: 110f), Is.False, "前より速い球"); Assert.That(Lunges(DuelPitchOutcome.SwingMiss, left: left, previous: 0f), Is.False, "打席の頭");
            Assert.That(Lunges(DuelPitchOutcome.SwingMiss, left: left, outside: -0.15f, y: 0.80f), Is.False, "内角の高さのある球"); Assert.That(Lunges(DuelPitchOutcome.SwingMiss, left: left, outside: -0.15f, y: 0.50f), Is.True, "低め"); Assert.That(Lunges(DuelPitchOutcome.SwingMiss, left: left, y: 0.80f), Is.True, "外");
            Assert.That(Lunges(DuelPitchOutcome.SwingMiss, left: left, y: 1.0f), Is.False, "高すぎる球");
        }

        /// <summary>打球の出だしの速さが、試合の打球の速さとして読める。</summary>
        [Test]
        public void TheHitSpeedIsRead() { Assert.That(DuelStageRig.HitKmh(new ArcSegment(0, 0, 0, 1.0, 0.0, 30.0, 0.0)), Is.EqualTo(108f).Within(2f)); Assert.That(DuelStageRig.HitKmh(null), Is.EqualTo(0f)); }

        /// <summary>球を放す前に前の球の速さを渡せば、撮影用の指定が無くても出る。バントでは出ない。</summary>
        [Test]
        public void TheRigChoosesItFromThePitch([Values(false, true)] bool bunt)
        {
            _rig = new DuelStageRig(); if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(false, false); for (int i = 0; i < 24; i++) _rig.Tick(Pose); _rig.OnPitchWindup(Flight); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Pose) _rig.Tick(Pose);
            _rig.PreviousPitchKmh = 132f; _rig.OnPitchReleased(-1f, DuelPitchOutcome.SwingMiss, new DuelPitchFlight(0.15f, 0.55f, 0.15f, 0.55f, Flight, 0.2f, 0.3f, 112f), null, bunt);
            Assert.That(_rig.SwingFinishForTest.Side, Is.EqualTo(bunt ? DuelStageRig.SwingSide.Center : DuelStageRig.SwingSide.Lunge));
        }

        /// <summary>
        /// 区間から測った速さが110km/h以下でも、engine の本当の初速が強ければ出さない（issue #3637 の本題）。本当の初速が無いときだけ区間の速さに落ちる。
        /// 値は1球ぶんだけ使い、次の呼び出しへ持ち越さない。
        /// </summary>
        [Test]
        public void TheRealExitSpeedBeatsTheShortenedSegmentSpeed([Values(140f, 90f, 0f)] float realKmh)
        {
            var seg = new ArcSegment(0, 0, 0, 1.0, 0.0, 30.0, 0.0);
            Assert.That(DuelStageRig.HitKmh(seg), Is.LessThanOrEqualTo(110f), "前提: 区間の速さは弱い当たりに見える");
            Assert.That(DuelStageRig.GateKmh(realKmh, seg), Is.EqualTo(realKmh > 0f ? realKmh : DuelStageRig.HitKmh(seg)));
            _rig = new DuelStageRig(); if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(false, false); for (int i = 0; i < 24; i++) _rig.Tick(Pose); _rig.OnPitchWindup(Flight); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Pose) _rig.Tick(Pose);
            _rig.PreviousPitchKmh = 132f; _rig.BattedExitKmh = realKmh;
            _rig.OnPitchReleased(-1f, DuelPitchOutcome.InPlayContact, new DuelPitchFlight(0.15f, 0.55f, 0.15f, 0.55f, Flight, 0.2f, 0.3f, 112f), seg);
            Assert.That(_rig.SwingFinishForTest.Side == DuelStageRig.SwingSide.Lunge, Is.EqualTo(realKmh <= 110f), $"本当の初速 {realKmh}km/h");
            Assert.That(_rig.BattedExitKmh, Is.EqualTo(0f), "1球ぶんだけ使う");
        }

        /// <summary>
        /// 踏み出しはふつうの振りと同じ所へ。バットが通るまでに体は前へ流れるが、後ろの膝はまだ折れていない（オーナー指摘 2027-01-01
        /// 「右膝が折れるのが早い」「途中までは普通のスイング」）。
        /// </summary>
        [Test]
        public void TheSwingStartsNormally_ThenTheBodyDrifts([Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.FoulContact)] DuelPitchOutcome outcome)
        {
            var plain = Record(outcome, left, false, 0.12f, 0.60f, 0.9f); var l = Record(outcome, left, true, 0.12f, 0.60f, 0.9f); int hit = HitAt(l), hit0 = HitAt(plain);
            Assert.That(Vector3.Distance(l[hit].P[FrontFoot], plain[hit0].P[FrontFoot]), Is.LessThan(0.04f), "踏み出す所が、ふつうの振りとちがう"); Assert.That(l[hit].P[Hips].z - plain[hit0].P[Hips].z, Is.GreaterThan(0.12f), "体が前へ流れていない");
            Assert.That(l[hit].P[RearKnee].y, Is.GreaterThan(0.24f), "バットが通る前に、後ろの膝が折れている"); Assert.That(l[hit].P[Hips].y, Is.GreaterThan(0.59f), "バットが通る前に、腰が落ちている");
            int waits = 0; for (int i = hit - 9; i < hit; i++) if (l[i].Clip - l[i - 1].Clip < 0.033f) waits++;   // ふつうの振りは1コマで0.067秒ぶん進む
            Assert.That(waits, Is.InRange(3, 6), "振り出してから、腕とバットが待っていない");
        }

        /// <summary>当たってから0.6秒までに後ろの膝が地面に着き、後ろの手だけがバットを離れる。前の手首は折れない（オーナー指摘 2027-01-01「腕がねじれてる」）。</summary>
        [Test]
        public void TheBatterEndsOnOneKnee_WithOneHand([Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.FoulContact)] DuelPitchOutcome outcome, [Values(-0.18f, 0f, 0.22f)] float side)
        {
            var l = Record(outcome, left, true, side, 0.55f, 0.95f); int hit = HitAt(l); Assert.That(l[hit].RearOnBat, Is.LessThan(0.06f), "当たる瞬間までは両手");
            for (int i = hit; i < l.Count; i++)
            {
                var f = l[i]; float t = (i - hit) * Pose; Assert.That(f.FrontOnBat, Is.LessThan(0.06f), $"前の手がバットから離れた（当たって {t:F2} 秒）");
                if (i > hit) Assert.That(f.FrontWrist, Is.LessThan(t < 0.12f ? 60f : 42f), $"前の手首が折れた（{t:F2} 秒）");   // 当たる瞬間は、ふつうの振りの形のまま
                if (t > 0.15f) Assert.That(f.RearOnBat, Is.GreaterThan(0.15f), $"後ろの手が離れていない（{t:F2} 秒）");
                if (t < 0.6f) continue;
                Assert.That(f.P[RearKnee].y, Is.InRange(0.04f, 0.12f), $"後ろの膝が地面に着いていない（{t:F2} 秒）"); Assert.That(f.P[FrontKnee].y, Is.GreaterThan(0.33f), $"前の膝は立てたまま（{t:F2} 秒）");
            }
        }

        /// <summary>
        /// コースで形が変わる（オーナー指示 2027-01-01）。内角は腰と胸が背中側（右打者はレフト側）へ開き、後ろの足がホームベース側へ流れて脚が開く。
        /// 外角は逆に、腰と胸をライト側（左打者はレフト側）へ向けたまま止める。どのコースも、膝をついて片手で終わり、手はねじれない。
        /// </summary>
        [Test]
        public void TheShapeFollowsTheCourse([Values(false, true)] bool left)
        {
            List<Frame> Swing(float side) => Record(DuelPitchOutcome.FoulContact, left, true, side, 0.50f, 0.9f); var all = new[] { Swing(-0.18f), Swing(0f), Swing(0.22f) }; var (inside, middle, outside) = (all[0][^1], all[1][^1], all[2][^1]);
            Assert.That(inside.Turned, Is.InRange(-45f, -20f), "内角で、腰が開いていない"); Assert.That(inside.ChestTurned, Is.LessThan(-60f), "内角で、胸が開いていない"); Assert.That(Mathf.Abs(middle.Turned), Is.LessThan(12f), "真ん中は、腰が投手の正面");
            Assert.That(outside.Turned, Is.InRange(25f, 45f), "外角で、腰がライト側を向いていない"); Assert.That(outside.ChestTurned, Is.GreaterThan(20f), "外角で、胸がライト側を向いていない");
            float Spread(Frame f) => f.P[RearToe].x - f.P[FrontFoot].x; Assert.That(Spread(inside), Is.GreaterThan(Spread(middle) + 0.12f), "内角で、脚が開いていない");
            Assert.That(inside.P[FrontFoot].x, Is.LessThan(middle.P[FrontFoot].x - 0.15f), "内角で、前の足が外へ開いていない"); Assert.That(inside.ToeOut - middle.ToeOut, Is.GreaterThan(45f), "内角で、前のつま先が開いていない");
            Assert.That(inside.P[Head].y, Is.GreaterThan(middle.P[Head].y + 0.03f), "内角で、頭が下がりすぎ"); Assert.That(outside.P[Head].x, Is.GreaterThan(middle.P[Head].x + 0.10f), "外角で、ホームベース側へ出ていない");
            Assert.That(inside.Axis.z, Is.LessThan(middle.Axis.z - 0.15f), "内角で、バットが背中側まで回っていない"); Assert.That(outside.Axis.z, Is.GreaterThan(middle.Axis.z + 0.15f), "外角で、バットが回りすぎ");
            foreach (var l in all)
            {
                Assert.That(l[^1].P[RearKnee].y, Is.InRange(0.04f, 0.12f)); Assert.That(l[^1].RearOnBat, Is.GreaterThan(0.20f)); int hit = HitAt(l);
                for (int i = hit + 7; i < l.Count; i++) Assert.That(l[i].FrontTwist, Is.LessThan(95f), $"前の手がねじれた（当たって {(i - hit) * Pose:F2} 秒）");   // 片手で振り切った後
            }
        }

        /// <summary>体は跳ばず、踏み出した足は滑らず、後ろのつま先は地面に残り、バットは頭に当たらない。</summary>
        [Test]
        public void TheFallFlows([Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.FoulContact)] DuelPitchOutcome outcome, [Values(-0.18f, 0f, 0.22f)] float side, [Values(0.45f, 0.75f)] float height)
        {
            var l = Record(outcome, left, true, side, height, 1.0f); int hit = HitAt(l);
            for (int i = hit - 4; i < l.Count; i++)
            {
                var (f, p) = (l[i], l[i - 1]); string at = $"当たって {(i - hit) * Pose:F2} 秒";
                Assert.That(Vector3.Distance(f.P[Hips], p.P[Hips]), Is.LessThan(0.10f), $"腰が跳んだ（{at}）"); Assert.That(Vector3.Distance(f.P[Head], p.P[Head]), Is.LessThan(0.13f), $"頭が跳んだ（{at}）");
                Assert.That(f.Gap, Is.GreaterThan(0.03f), $"バットが頭に近すぎる（{at}）");
                if (i <= hit) continue;
                Assert.That(Vector3.Distance(f.P[FrontFoot], l[hit].P[FrontFoot]), Is.LessThan(0.03f), $"踏み出した足が滑った（{at}）"); Assert.That(Mathf.Abs(f.P[RearToe].y - l[hit].P[RearToe].y), Is.LessThan(0.02f), $"後ろのつま先が地面を離れた（{at}）");
                Assert.That(f.P[Hips].z, Is.GreaterThan(l[hit].P[Hips].z - 0.05f), $"前へ出された体が、後ろへ戻った（{at}）");
                Assert.That(f.P[RearKnee].y, Is.GreaterThan(0.04f), $"膝が地面に埋まった（{at}）");
            }
        }

        /// <summary>当たる瞬間、芯が球（空振りは球の下）を通る。</summary>
        [Test]
        public void TheBatReachesOutInFront([Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.FoulContact)] DuelPitchOutcome outcome, [Values(-0.18f, 0f, 0.22f)] float side)
        {
            var l = Record(outcome, left, true, side, 0.60f, 0.3f); var f = l[HitAt(l)];
            var off = f.Target - f.Sweet; float along = Vector3.Dot(off, f.Axis); bool miss = outcome == DuelPitchOutcome.SwingMiss;   // 内角は体に近く、芯より手元に当たる（詰まる）
            Assert.That((off - f.Axis * along).magnitude, Is.LessThan(miss ? 0.10f : 0.03f), "バットが狙いを通っていない"); Assert.That(along, Is.InRange(side < 0f ? -0.12f : -0.05f, miss ? 0.10f : 0.05f), "芯から離れた所に当たっている"); Assert.That(f.Sweet.z, Is.GreaterThan(side > 0.1f ? 0.38f : 0.42f), "体の前でとらえていない");   // 外角は引きつける
        }

        /// <summary>
        /// 立ち上がって構えへ戻る（空振り・ファウル）。跳ばず、バットは頭に当たらない。倒れた動きを逆にたどらず、バットの先を下げたまま
        /// 立ってから構え直す（オーナー指摘 2027-01-01「立ち上がる姿が逆再生ぽい」）。
        /// </summary>
        [Test]
        public void TheBatterStandsUpAgain([Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.FoulContact)] DuelPitchOutcome outcome, [Values(-0.18f, 0f, 0.22f)] float side)
        {
            var l = Record(outcome, left, true, side, 0.55f, 4.4f); int hit = HitAt(l), back = l.FindIndex(hit, f => !f.OnSwing); Assert.That(back, Is.GreaterThan(hit), "前提: 戻るところまで録れている"); int hanging = 0; float tallest = 0f;
            for (int i = back; i < l.Count; i++)
            {
                string at = $"戻り始めて {(i - back) * Pose:F2} 秒"; Assert.That(l[i].Gap, Is.GreaterThan(0.03f), $"バットが頭に近すぎる（{at}）"); var tip = l[i].Sweet + l[i].Axis * 0.15f; Assert.That(tip.y, Is.GreaterThan(0f), $"バットの先が地面に潜った（{at}）");
                foreach (int b in new[] { Hips, Head, FrontHand, RearHand, FrontFoot, RearToe }) Assert.That(Vector3.Distance(l[i].P[b], l[i - 1].P[b]), Is.LessThan(0.13f), $"{Bones[b]} が跳んだ（{at}・{l[i - 1].P[b]:F2}→{l[i].P[b]:F2}）");
                Assert.That(l[i].FrontOnBat, Is.LessThan(0.06f), $"前の手がバットから離れた（{at}）"); tallest = Mathf.Max(tallest, l[i].P[Hips].y); if (l[i].Axis.y < -0.5f && l[i].P[Hips].y > 0.65f) hanging++;
            }
            // 投手側から構えの向きへ、行き過ぎずに回る（オーナー指摘 2027-01-01「横を向いていて、最後正面に向き直す感じ」。旧は50度行き過ぎていた）
            for (int i = back; i < l.Count; i++) Assert.That(l[i].Turned, Is.LessThan(_stance.Turned + 12f), $"立ち上がる向きが、構えを通り越している（戻り始めて {(i - back) * Pose:F2} 秒）");
            Assert.That(hanging, Is.GreaterThan(10), "バットの先を下げたまま立っていない"); Assert.That(tallest, Is.GreaterThan(_stance.P[Hips].y + 0.03f), "構える前に、体を起こして立っていない");
            foreach (int b in new[] { Hips, Head, FrontFoot, RearToe }) Assert.That(Vector3.Distance(l[^1].P[b], _stance.P[b]), Is.LessThan(0.08f), $"{Bones[b]} が構えに戻っていない");
        }

        /// <summary>
        /// 膝をついたあと、リグが答える「構えに戻る時刻」（<c>LungeBackSeconds</c>・投手を待たせる長さの元）は、実際に打者が構えに戻る時刻と合っている
        /// （issue #3636）。早すぎると投手が立ち上がり途中で動き出し、遅すぎると無駄に待たせる。左右・3つのコース・空振りとファウル。
        /// </summary>
        [Test]
        public void TheBackTimeMatchesTheBatterActuallyBeingBack([Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.FoulContact)] DuelPitchOutcome outcome, [Values(-0.18f, 0f, 0.22f)] float side)
        {
            var l = Record(outcome, left, true, side, 0.55f, 6.5f); int hit = HitAt(l); int settled = -1;
            bool Near(Frame f) { foreach (int b in new[] { Hips, Head, FrontFoot, RearToe }) if (Vector3.Distance(f.P[b], _stance.P[b]) > 0.03f) return false; return true; }
            for (int i = l.Count - 1; i > hit && Near(l[i]); i--) settled = i;   // 最後まで構えに居続ける、最初のコマ
            Assert.That(settled, Is.GreaterThan(hit), "前提: 構えに戻るところまで録れている");
            float actual = l[settled].T + Flight;   // 球を離してから
            Assert.That(_backAt, Is.GreaterThanOrEqualTo(actual - 0.15f), $"投手が、打者が戻る前に動き出す（答え {_backAt:F2} 秒・実際 {actual:F2} 秒）");
            Assert.That(_backAt, Is.LessThanOrEqualTo(actual + 0.75f), $"無駄に待たせている（答え {_backAt:F2} 秒・実際 {actual:F2} 秒）");
        }

        /// <summary>膝をつくかの判断は、投手を待たせる側（WillLunge）と振りを決める側（ChooseSwingFinish）で同じ。ふつうの振りは待たせない。</summary>
        [Test]
        public void TheWaitAndTheKneeAgree([Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.FoulContact, DuelPitchOutcome.Take)] DuelPitchOutcome outcome, [Values(140f, 125f)] float kmh, [Values(90f, 140f)] float exitKmh)
        {
            _rig = new DuelStageRig(); if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(left, false); for (int i = 0; i < 24; i++) _rig.Tick(Pose);
            _rig.PreviousPitchKmh = 140f; var pitch = new DuelPitchFlight(0.2f * (left ? -1f : 1f), 0.55f, 0.2f, 0.55f, Flight, 0.2f, 0.3f, kmh);
            if (outcome == DuelPitchOutcome.FoulContact) _rig.BattedExitKmh = exitKmh;   // engine の本当の初速（issue #3637）。強いファウルでは膝をつかない＝待たせない
            bool waits = _rig.WillLunge(outcome, pitch, outcome == DuelPitchOutcome.FoulContact ? new ArcSegment(0, 0, 0, 1.0, -16f, 34f, 18f) : null, false);
            _rig.OnPitchWindup(Flight); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Pose) _rig.Tick(Pose);
            _rig.OnPitchReleased(-1f, outcome, pitch, outcome == DuelPitchOutcome.FoulContact ? new ArcSegment(0, 0, 0, 1.0, -16f, 34f, 18f) : null);
            Assert.That(_rig.LungeSwing, Is.EqualTo(waits), "待つ球と膝をつく球がずれた");
            Assert.That(waits, Is.EqualTo(kmh <= 128f && (outcome == DuelPitchOutcome.SwingMiss || (outcome == DuelPitchOutcome.FoulContact && exitKmh <= 110f))), "前の球より12km/h以上遅い空振りと、弱いファウルだけ");
        }

        /// <summary>早送りなどで次の球が早く来て、立ち上がる途中で足上げに入っても、体は跳ばない。</summary>
        [Test]
        public void AnEarlyNextPitch_InterruptsTheRiseSmoothly([Values(false, true)] bool left, [Values(2.6f, 3.6f)] float next)
        {
            var l = Record(DuelPitchOutcome.SwingMiss, left, true, 0.12f, 0.60f, next + 0.2f, next); int hit = HitAt(l);
            for (int i = hit + 2; i < l.Count; i++)
                foreach (int b in new[] { Hips, Head, FrontFoot, RearToe }) Assert.That(Vector3.Distance(l[i].P[b], l[i - 1].P[b]), Is.LessThan(0.20f), $"{Bones[b]} が跳んだ（当たって {(i - hit) * Pose:F2} 秒・{l[i - 1].P[b]:F2}→{l[i].P[b]:F2}）");
        }
    }
}
