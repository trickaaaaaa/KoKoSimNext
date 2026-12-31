using System.Collections.Generic;
using System.Linq;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// バントの球のあと、次の球まで（<c>DuelStageRig.BuntReturn.cs</c>・issue #3534）。打者は体を起こしてバットを下げ、踏み直して構え直す。
    /// 次に打つ球では投げる前からふつうの構えで足を上げ、続けてバントするなら振りかぶりに合わせてもう一度構える。
    /// 素体・収録の無い端末では組めないので Ignore する。
    /// 回し方: python3 tools/run-editmode-tests.py DuelStageBuntReturnTests
    /// </summary>
    public class DuelStageBuntReturnTests
    {
        private const float Dt = 1f / 30f, Flight = 0.47f, Interval = 3.6f;
        private static readonly HumanBodyBones[] Bones = { HumanBodyBones.Hips, HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot };
        private DuelStageRig _rig;

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private sealed class Frame { public float T, BatUp, Gap; public Vector3[] P; public float[] HandToBat; }

        /// <summary>バントの1球を投げ、次の球のリリースまでを録る。構えの切り替えは本番（MatchLiveController）と同じ順で、判定のときと次の振りかぶりに入ったとき。</summary>
        private List<Frame> Record(DuelPitchOutcome outcome, bool left, bool nextBunts, BatterStanceKind stance)
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(64, 48); _rig.SetHandedness(left, false); _rig.Stance = stance; for (int i = 0; i < 12; i++) _rig.Tick(Dt); _rig.ResetForNewPlateAppearance();
            _rig.PrepareBatterBunt(true, DuelStageRig.WindupSeconds);
            if (!_rig.BatterBuntingForCapture) { _rig.Dispose(); _rig = null; Assert.Ignore("バントの収録が無い端末"); }
            var (bat, helmet) = _rig.BatAndHelmetForTest; var gap = new SwingTopTests.BatHelmetGap(bat, helmet); var an = _rig.BatterAnimatorForTest; var root = _rig.BatterRootForTest; float half = _rig.BatHalfLengthForTest;
            _rig.OnPitchWindup(Flight); for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Dt) _rig.Tick(Dt);
            _rig.OnPitchReleased(Interval, outcome, new DuelPitchFlight(0f, 0.75f, 0f, 0.75f, Flight, 0.4f, 0.1f, 138f), null, true);
            float call = _rig.CallMomentSeconds; bool called = false, cut = false; var l = new List<Frame>();
            for (int i = 0; i * Dt < Interval - 1e-3f; i++)
            {
                float t = i * Dt;
                if (!called && t >= call) { called = true; _rig.PrepareBatterBunt(false, Interval - t); }
                if (called && !cut && _rig.HasCutToNextWindup) { cut = true; _rig.PrepareBatterBunt(nextBunts, Interval - t); }
                _rig.Tick(Dt); if (t < 0.62f) continue;   // 当てる動きそのものは見ない
                float ToBat(HumanBodyBones b) { var d = an.GetBoneTransform(b).position - bat.position; return (d - bat.up * Mathf.Clamp(Vector3.Dot(d, bat.up), -half, half)).magnitude; }
                l.Add(new Frame { T = t, BatUp = root.InverseTransformDirection(bat.up).y, Gap = gap.Metres(), P = Bones.Select(b => root.InverseTransformPoint(an.GetBoneTransform(b).position)).ToArray(), HandToBat = new[] { ToBat(HumanBodyBones.LeftHand), ToBat(HumanBodyBones.RightHand) } });
            }
            Assert.That(cut, Is.True, "前提: 次の振りかぶりまで録れている"); return l;
        }

        /// <summary>構え直す間に、体・手・足が1コマで跳ばず、足を引きずらず、手がバットから離れず、バットが頭に入らない（旧は当てたあと腰が1コマで1.4m跳び、片手が49cm離れていた）。</summary>
        [Test]
        public void TheBatterResetsWithoutAJump([Values(false, true)] bool left, [Values(false, true)] bool nextBunts,
            [Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.SwingMiss, DuelPitchOutcome.Take)] DuelPitchOutcome outcome)
        {
            var l = Record(outcome, left, nextBunts, left ? BatterStanceKind.HighHands : BatterStanceKind.Standard);
            for (int i = 0; i < l.Count; i++)
            {
                var f = l[i]; string at = $"（リリースから {f.T:F2} 秒）";
                Assert.That(f.Gap, Is.GreaterThan(0.01f), "バットとヘルメットのすき間[m]" + at);
                Assert.That(f.HandToBat.Max(), Is.LessThan(0.18f), "手とバットの離れ[m]" + at);
                for (int b = 0; i >= 2 && b < Bones.Length; b++)
                    Assert.That((f.P[b] - 2f * l[i - 1].P[b] + l[i - 2].P[b]).magnitude, Is.LessThan(b < 2 ? 0.05f : 0.13f), $"{Bones[b]} の1コマの跳び[m]" + at);
            }
            for (int b = 4; b < 6; b++)
            {
                float low = l.Min(f => f.P[b].y) + 0.025f, dragged = 0f;
                for (int i = 1; i < l.Count; i++) if (l[i].P[b].y < low && l[i - 1].P[b].y < low) dragged += new Vector2(l[i].P[b].x - l[i - 1].P[b].x, l[i].P[b].z - l[i - 1].P[b].z).magnitude;
                Assert.That(dragged, Is.LessThan(0.42f), $"{Bones[b]} を地面につけたまま動かした長さ[m]");
            }
        }

        /// <summary>当てる動きの逆再生に見えない: 構え直す前に、体を起こしてバットの先を下げる（2026-12-31 オーナー指摘）。</summary>
        [Test]
        public void TheBatterLowersTheBat_BeforeSettingAgain([Values(false, true)] bool left,
            [Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.SwingMiss, DuelPitchOutcome.Take)] DuelPitchOutcome outcome)
        {
            var l = Record(outcome, left, nextBunts: false, BatterStanceKind.Standard); var low = l.OrderBy(f => f.BatUp).First();
            Assert.That(low.BatUp, Is.LessThan(-0.5f), "バットの先が下がる");
            Assert.That(low.P[1].y - l[0].P[1].y, Is.GreaterThan(0.08f), "バットを下げたとき、頭は当てた後より高い＝体を起こしている[m]");
        }

        /// <summary>次の球を打つなら、投げる1秒前にはバットが立っていて、リリースまでに前足が上がる（旧はリリースまでバントの構えで、足も上げなかった＝バスターに見えた）。</summary>
        [Test]
        public void TheBatterIsReadyToSwing_BeforeTheNextRelease([Values(false, true)] bool left,
            [Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.SwingMiss, DuelPitchOutcome.Take)] DuelPitchOutcome outcome)
        {
            var late = Record(outcome, left, nextBunts: false, BatterStanceKind.Standard).Where(f => f.T >= Interval - 1f).ToList();
            foreach (var f in late) Assert.That(f.BatUp, Is.GreaterThan(0.35f), $"バットが立っていない（リリースから {f.T:F2} 秒）");
            Assert.That(late.Where(f => f.T >= Interval - 0.45f).Max(f => f.P[4].y) - late.Min(f => f.P[4].y), Is.GreaterThan(0.08f), "リリースの直前に前足が上がる[m]");   // 踏み直しで浮いている間は基準にしない
        }

        /// <summary>続けてバントするなら、いったん構え直してから、次のリリースより前にバットを寝かせ終える（#490・#2588）。</summary>
        [Test]
        public void TheBatterSquaresAgain_WhenTheNextPitchIsAlsoABunt([Values(false, true)] bool left,
            [Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.SwingMiss, DuelPitchOutcome.Take)] DuelPitchOutcome outcome)
        {
            var l = Record(outcome, left, nextBunts: true, BatterStanceKind.Standard);
            Assert.That(l.Max(f => f.BatUp), Is.GreaterThan(0.6f), "いったんバットを立てて構え直す");
            foreach (var f in l.Where(f => f.T >= Interval - 0.2f)) Assert.That(Mathf.Abs(f.BatUp), Is.LessThan(0.35f), $"バットが寝ていない（リリースから {f.T:F2} 秒）");
        }

        /// <summary>
        /// 腕が胴の中に入っていないか[m]（負＝入っている）と、手首が胸の前へ出ている量[m]（負＝背中側）。ひじから手首までを、胴（腰から首・半径 横15cm×前後11cm のだ円）と比べる。
        /// 跳びや手の離れの数字だけでは、腕が体を突き抜けていても気づけなかった（2026-12-31 オーナー指摘）。
        /// </summary>
        private static (float Gap, float Front) ArmsAndBody(Animator an, bool left)
        {
            Vector3 P(HumanBodyBones b) => an.GetBoneTransform(b).position; Vector3 hip = P(HumanBodyBones.Hips), up = (P(HumanBodyBones.Neck) - hip).normalized; float tall = Vector3.Distance(P(HumanBodyBones.Neck), hip);
            var side = Vector3.ProjectOnPlane(P(HumanBodyBones.RightUpperArm) - P(HumanBodyBones.LeftUpperArm), up).normalized; var ahead = Vector3.Cross(side, up) * (left ? -1f : 1f); float gap = 9f, front = 9f;
            foreach (var (e, w) in new[] { (P(HumanBodyBones.LeftLowerArm), P(HumanBodyBones.LeftHand)), (P(HumanBodyBones.RightLowerArm), P(HumanBodyBones.RightHand)) })
            {
                for (int i = 0; i <= 4; i++)
                {
                    var at = Vector3.Lerp(e, w, i / 4f) - hip; float h = Vector3.Dot(at, up); if (h < -0.02f || h > tall * 0.92f) continue;
                    gap = Mathf.Min(gap, (new Vector2(Vector3.Dot(at, side) / 0.15f, Vector3.Dot(at, ahead) / 0.11f).magnitude - 1f) * 0.11f);
                }
                front = Mathf.Min(front, Vector3.Dot(w - hip, ahead));
            }
            return (gap, front);
        }

        /// <summary>1球ぶんを、リリースから <paramref name="until"/> 秒まで録る（当てる動きを見る用）。</summary>
        private List<(float T, Vector3[] P, float Hand, float Gap, float Front)> RecordContact(DuelPitchOutcome outcome, bool left, bool safety, float x, float y, float until, out float ballToBat, out float ballPath)
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(64, 48); _rig.SetHandedness(left, false); for (int i = 0; i < 12; i++) _rig.Tick(Dt); _rig.ResetForNewPlateAppearance();
            _rig.PrepareBatterBunt(!safety, DuelStageRig.WindupSeconds); _rig.OnPitchWindup(Flight); if (safety) _rig.ScheduleBatterSafetySquare(DuelStageRig.WindupSeconds);
            for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Dt) _rig.Tick(Dt);
            if (!_rig.BatterBuntingForCapture) { _rig.Dispose(); _rig = null; Assert.Ignore("バントの収録が無い端末"); }
            _rig.OnPitchReleased(Interval, outcome, new DuelPitchFlight(x, y, x, y, Flight, 0.4f, 0.1f, 138f), null, true);
            var an = _rig.BatterAnimatorForTest; var root = _rig.BatterRootForTest; var bat = _rig.BatTransformForTest; float half = _rig.BatHalfLengthForTest; var l = new List<(float, Vector3[], float, float, float)>(); ballToBat = -1f; ballPath = 9f;
            float Off(Vector3 at) { var d = at - bat.position; return (d - bat.up * Mathf.Clamp(Vector3.Dot(d, bat.up), -half, half)).magnitude; }
            for (float t = Dt; t < until; t += Dt)
            {
                _rig.Tick(Dt); if (ballToBat < 0f && t >= Flight - 0.01f) ballToBat = _rig.BuntBallToBatForTest();
                if (t > 0.3f && t < Flight + 0.05f) ballPath = Mathf.Min(ballPath, Off(_rig.BallWorldPointForTest()));
                l.Add((t, Bones.Select(b => root.InverseTransformPoint(an.GetBoneTransform(b).position)).ToArray(), Mathf.Max(Off(an.GetBoneTransform(HumanBodyBones.LeftHand).position), Off(an.GetBoneTransform(HumanBodyBones.RightHand).position)), ArmsAndBody(an, left).Gap, ArmsAndBody(an, left).Front));
            }
            return l;
        }

        /// <summary>
        /// 当てる球は、高さ・コースによらずバットが届く（issue #3535。旧はバットの先が本塁の真ん中まで届かず、約50cm外側を通った）。
        /// 当たるまでも当てた後も、体と手が1コマで跳ばず、手がバットから離れない。
        /// </summary>
        [Test]
        public void TheBatMeetsTheBall_AtAnyHeightAndCourse([Values(false, true)] bool left, [Values(false, true)] bool safety,
            [Values(DuelPitchOutcome.FoulContact, DuelPitchOutcome.InPlayContact)] DuelPitchOutcome outcome)
        {
            foreach (var (x, y) in new[] { (0f, 0.75f), (0f, 0.45f), (0f, 1.05f), (-0.25f, 0.75f), (0.25f, 0.75f), (0.25f, 0.45f), (-0.25f, 1.05f), (0.25f, 1.05f) })
            {
                var l = RecordContact(outcome, left, safety, x, y, 1.2f, out float meet, out _); string at = $"（横 {x:F2}・高さ {y:F2}）";
                Assert.That(meet, Is.LessThan(0.05f), "当たる瞬間の、球とバットの中心線の距離[m]" + at);
                for (int i = 0; i < l.Count; i++)
                {
                    if (safety && outcome == DuelPitchOutcome.InPlayContact && l[i].T > Flight - 0.02f) break;   // 当てたら走り出す（SafetyBunt_… で見る）
                    Assert.That(l[i].Hand, Is.LessThan(0.18f), $"手とバットの離れ[m]{at} {l[i].T:F2}秒");
                    Assert.That(l[i].Gap, Is.GreaterThan(!safety ? 0.02f : l[i].T < 0.2f ? -0.03f : 0f), $"腕が胴に入っている（すき間[m]）{at} {l[i].T:F2}秒");   // セーフティは構えに入る途中だけ、袖が触れるまで許す
                    Assert.That(l[i].Front, Is.GreaterThan(0.04f), $"手首が胸の前に無い（前へ出ている量[m]）{at} {l[i].T:F2}秒");
                    for (int b = 0; i >= 2 && b < Bones.Length; b++)
                        Assert.That((l[i].P[b] - 2f * l[i - 1].P[b] + l[i - 2].P[b]).magnitude, Is.LessThan(0.13f), $"{Bones[b]} の1コマの跳び[m]{at} {l[i].T:F2}秒");
                }
                DisposeRig();
            }
        }

        /// <summary>空振りでは、球がバットに触れて見えない。</summary>
        [Test]
        public void AMissedBunt_DoesNotTouchTheBall([Values(false, true)] bool left, [Values(0.45f, 0.75f, 1.05f)] float y)
        {
            var l = RecordContact(DuelPitchOutcome.SwingMiss, left, false, 0f, y, 1.2f, out _, out float path);
            foreach (var f in l)
            {
                Assert.That(f.Gap, Is.GreaterThan(0.02f), $"腕が胴に入っている（すき間[m]）{f.T:F2}秒"); Assert.That(f.Front, Is.GreaterThan(0.04f), $"手首が胸の前に無い[m] {f.T:F2}秒");
            }
            Assert.That(path, Is.GreaterThan(0.09f), "球の通り道とバットの中心線の距離[m]（球とバットの太さの和は約7cm）");
        }

        /// <summary>
        /// セーフティは奇襲（オーナー指摘 2026-12-31「不恰好」。旧は投げる前に送りバントと同じ深い構えに入り終え、当てたあとは走りかけの形で固まった）。
        /// 投げる直前まで打つ構えのまま、当てたらすぐ一塁へ走る。左打者も一塁へ向かう（鏡写しのままだと三塁へ走る・#1141）。
        /// 当てる形はオーナーのお手本の写真から: 右打者は右足を斜め後ろへ引き、右足→左足の線を一塁へ向ける。左打者は腰から一塁のほうへ向けて体を倒しながら当てる。
        /// バットは片手で持ったまま一歩出てから離す（手から離れたバットだけが横へ飛ぶと、浮いて見える）。
        /// </summary>
        [Test]
        public void SafetyBunt_ComesOutLate_AndTheBatterRunsToFirst([Values(false, true)] bool left, [Values(-0.2f, 0.2f)] float x, [Values(0.5f, 1f)] float y)
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(64, 48); _rig.SetHandedness(left, false); for (int i = 0; i < 12; i++) _rig.Tick(Dt); _rig.ResetForNewPlateAppearance(); _rig.OnPitchWindup(Flight); _rig.ScheduleBatterSafetySquare(DuelStageRig.WindupSeconds);
            var an = _rig.BatterAnimatorForTest; var root = _rig.BatterRootForTest; var bat = _rig.BatTransformForTest; float half = _rig.BatHalfLengthForTest; Vector3 Hips() => root.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.Hips).position);
            for (float t = -DuelStageRig.WindupSeconds; t < -Dt * 0.5f; t += Dt)
            {
                _rig.Tick(Dt); if (t < -0.22f && t > -1f) Assert.That(root.InverseTransformDirection(bat.up).y, Is.GreaterThan(0.35f), $"投げる前からバットを寝かせている（リリースまで {-t:F2} 秒）");
            }
            if (!_rig.BatterBuntingForCapture) { _rig.Dispose(); _rig = null; Assert.Ignore("バントの収録が無い端末"); }
            _rig.OnPitchReleased(-1f, DuelPitchOutcome.InPlayContact, new DuelPitchFlight(x, y, x, y, Flight, 0.4f, 0.1f, 138f), null, true); Vector3 met = default, end = default, batWas = default; float ranFor = 0f;
            for (float t = Dt; t < 1.75f; t += Dt)
            {
                _rig.Tick(Dt); var h = Hips(); if (t < Flight + 0.02f) met = h; end = h;
                if (t > Flight - Dt * 0.5f && t < Flight + Dt * 0.5f)
                {
                    Vector3 F(HumanBodyBones b) => root.InverseTransformPoint(an.GetBoneTransform(b).position); Vector3 front = F(HumanBodyBones.LeftFoot), back = F(HumanBodyBones.RightFoot), d0 = front - back; var hipLine = F(HumanBodyBones.RightUpperLeg) - F(HumanBodyBones.LeftUpperLeg);
                    if (!left) { Assert.That(Mathf.Atan2(d0.x, d0.z) * Mathf.Rad2Deg, Is.InRange(33f, 55f), "右足→左足の線の向き[度]（一塁は約45）"); Assert.That(new Vector2(d0.x, d0.z).magnitude, Is.GreaterThan(0.5f), "右足を引いた幅[m]"); Assert.That(F(HumanBodyBones.RightToes).y, Is.LessThan(0.04f), "引いた足のつま先が浮いている[m]"); }
                    else { Assert.That(Mathf.Atan2(hipLine.z, -hipLine.x) * Mathf.Rad2Deg, Is.GreaterThan(28f), "腰の向き[度]（投手が0・一塁が45）"); }
                } float gap = _rig.RunBatToBodyForTest(out float arm); if (gap < 0f) { batWas = root.InverseTransformPoint(bat.position); continue; }
                ranFor += Dt; Assert.That(gap, Is.GreaterThan(0.10f), $"走る体がバットを通り抜けている（走り出して {ranFor:F2} 秒）"); Assert.That(arm, Is.GreaterThan(0.045f), $"グリップが持つ腕を通り抜けている（走り出して {ranFor:F2} 秒）");
                var d = an.GetBoneTransform(HumanBodyBones.RightHand).position - bat.position; if (ranFor < 0.20f) Assert.That((d - bat.up * Mathf.Clamp(Vector3.Dot(d, bat.up), -half, half)).magnitude, Is.LessThan(0.14f), $"一歩出る前にバットが手から離れている（走り出して {ranFor:F2} 秒）");
                var now = root.InverseTransformPoint(bat.position); var step = now - batWas; batWas = now; if (ranFor > 0.30f) Assert.That(new Vector2(step.x, step.z).magnitude / Dt, Is.LessThan(2.6f), $"離したバットが横へ飛んでいる[m/秒]（走り出して {ranFor:F2} 秒）");
            }
            Assert.That(ranFor, Is.GreaterThan(1f), "当てたあと走り出していない");
            var ran = end - met; Assert.That(new Vector2(ran.x, ran.z).magnitude, Is.GreaterThan(2.5f), "当てたあとに走った距離[m]");
            Assert.That(Mathf.Atan2(ran.x, ran.z) * Mathf.Rad2Deg, Is.InRange(33f, 57f), "走る向き[度]（投手のほうが0・一塁は約45）");
            Assert.That(root.InverseTransformPoint(bat.position).y, Is.LessThan(0.06f), "放ったバットが地面に無い[m]");
        }
    }
}
