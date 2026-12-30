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
            Assert.That(late.Max(f => f.P[4].y) - late[0].P[4].y, Is.GreaterThan(0.08f), "リリースまでに前足が上がる[m]");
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
    }
}
