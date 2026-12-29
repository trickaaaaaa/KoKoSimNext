using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 「打った瞬間」の本塁打で投手が打球の方を振り返る動き（issue #3471）の見張り。どれも壊れても例外は出ず、絵が変になるだけの類。
    /// 素体・収録が無い端末ではリグが組めないので Ignore する。
    /// 回し方: python3 tools/run-editmode-tests.py DuelStageHomeRunWatchTests
    /// </summary>
    public class DuelStageHomeRunWatchTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps, Flight = 0.45f;
        private readonly List<DuelStageRig> _rigs = new();

        [TearDown]
        public void DisposeRigs() { foreach (var r in _rigs) r.Dispose(); _rigs.Clear(); }

        /// <summary>30度・45m/s で上がる打球（<paramref name="spray"/>＝0:センター −:左翼 +:右翼）を打たれた瞬間まで進める。</summary>
        private DuelStageRig AtContact(bool leftPitcher, float spray, bool watch = true)
        {
            var rig = new DuelStageRig(); _rigs.Add(rig);
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(320, 180); rig.SetHandedness(false, leftPitcher);
            for (int i = 0; i < 12; i++) rig.Tick(Pose);
            rig.ResetForNewPlateAppearance();
            rig.OnPitchWindup(Flight);
            for (float t = 0f; t < DuelStageRig.WindupSeconds; t += 1f / 60f) rig.Tick(1f / 60f);
            float a = 30f * Mathf.Deg2Rad, s = spray * Mathf.Deg2Rad;
            var ball = new ArcSegment(0, 0, 0, 1.0, 45f * Mathf.Cos(a) * Mathf.Sin(s), 45f * Mathf.Cos(a) * Mathf.Cos(s), 45f * Mathf.Sin(a));
            rig.OnPitchReleased(-1f, DuelPitchOutcome.InPlayContact, new DuelPitchFlight(0.05f, 0.75f, 0.05f, 0.75f, Flight, 0.4f, 0.1f, 138f), ball);
            for (float t = 0f; t < Flight; t += 1f / 60f) rig.Tick(1f / 60f);
            if (watch) rig.WatchHomeRunFromMound();
            return rig;
        }

        private static List<DuelStageRig.HomeRunWatchProbe> Play(DuelStageRig rig, float seconds)
        {
            var l = new List<DuelStageRig.HomeRunWatchProbe>();
            for (float t = 0f; t < seconds; t += Pose) { rig.Tick(Pose); l.Add(rig.MeasureHomeRunWatch()); }
            return l;
        }

        private static readonly object[] Balls = { new object[] { false, -28f }, new object[] { false, 0f }, new object[] { false, 28f }, new object[] { true, -28f }, new object[] { true, 0f }, new object[] { true, 28f } };

        /// <summary>見送りの終わりには、顔が打球の方を向き、見上げている。腰も打球の側へ回っている。</summary>
        [TestCaseSource(nameof(Balls))]
        public void ThePitcherEndsUpLookingAtTheBall(bool left, float spray)
        {
            var rig = AtContact(left, spray); Assert.That(rig.PitcherWatchingHomeRun, Is.True);
            foreach (var p in Play(rig, 1.8f).Where(p => p.Time > 1.15f))
            {
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(p.FaceYaw, p.BallYaw)), Is.LessThan(6f), $"顔と打球のずれ t={p.Time:F2}");
                Assert.That(p.FaceUpDeg, Is.InRange(8f, 38f), $"見上げる角度 t={p.Time:F2}");
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(p.HipsYaw, p.BallYaw)), Is.LessThan(40f), $"腰と打球のずれ t={p.Time:F2}");
            }
        }

        /// <summary>打球の側から回る（背中の側を通って遠回りしない）。センター返しは、投げ終わりで体が流れている側から。</summary>
        [TestCaseSource(nameof(Balls))]
        public void ItTurnsThroughTheSideOfTheBall(bool left, float spray)
        {
            float side = spray != 0f ? Mathf.Sign(spray) : left ? -1f : 1f;
            var half = Play(AtContact(left, spray), 1.2f).Where(p => Mathf.Abs(p.HipsYaw) < 110f && Mathf.Abs(p.HipsYaw) > 60f).ToList();
            Assert.That(half, Is.Not.Empty, "前提: 横を向く途中が録れている");
            foreach (var p in half) Assert.That(Mathf.Sign(p.HipsYaw), Is.EqualTo(side), $"腰の向き {p.HipsYaw:F0}度 t={p.Time:F2}");
        }

        /// <summary>顔が先に回り、腰はあと（いっせいに回ると人形に見える）。</summary>
        [TestCaseSource(nameof(Balls))]
        public void TheFaceLeadsTheHips(bool left, float spray)
        {
            var l = Play(AtContact(left, spray), 1.4f);
            float ball = l[^1].BallYaw;   // 球は途中で頭の上を通り、方向が前後で入れ替わるので、行き先で見る
            float At(System.Func<DuelStageRig.HomeRunWatchProbe, float> yaw) => l.First(p => Mathf.Abs(Mathf.DeltaAngle(yaw(p), ball)) < 60f).Time;
            Assert.That(At(p => p.FaceYaw), Is.LessThan(At(p => p.HipsYaw)));
        }

        /// <summary>着いているつま先は、地面の上を滑らない。腰も1コマで大きく飛ばない（旧は1.05秒で投手板へ1.2m飛んだ）。</summary>
        [TestCaseSource(nameof(Balls))]
        public void FeetStayPlanted_AndTheBodyDoesNotJump(bool left, float spray)
        {
            var l = Play(AtContact(left, spray), 1.8f).Where(p => p.Time > 0.34f).ToList();
            float floor = l.Min(p => Mathf.Min(p.LeftToe.y, p.RightToe.y));
            for (int i = 1; i < l.Count; i++)
            {
                foreach (var (name, a, b) in new[] { ("左", l[i - 1].LeftToe, l[i].LeftToe), ("右", l[i - 1].RightToe, l[i].RightToe) })
                    if (a.y < floor + 0.02f && b.y < floor + 0.02f)
                        Assert.That(new Vector2(b.x - a.x, b.z - a.z).magnitude, Is.LessThan(0.03f), $"{name}のつま先 t={l[i].Time:F2}");
                Assert.That(Vector3.Distance(l[i - 1].Hips, l[i].Hips), Is.LessThan(0.12f), $"腰 t={l[i].Time:F2}");
            }
        }

        /// <summary>次の打席では、いつもの構えに戻っている（後ろを向いたまま投げない）。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TheNextPlateAppearance_StartsFromTheUsualSet(bool left)
        {
            DuelStageRig.HomeRunWatchProbe Set(DuelStageRig rig)
            {
                rig.ResetForNewPlateAppearance(); Assert.That(rig.PitcherWatchingHomeRun, Is.False);
                for (int i = 0; i < 6; i++) rig.Tick(Pose);
                return rig.MeasureHomeRunWatch();
            }
            var first = new DuelStageRig(); _rigs.Add(first);
            if (!first.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            first.EnsureSize(320, 180); first.SetHandedness(false, left);
            var usual = Set(first);   // 試合の最初の構え
            var watched = AtContact(left, 28f); Play(watched, 1.8f); var after = Set(watched);
            Assert.That(after.Clip, Is.EqualTo(usual.Clip));
            Assert.That(Vector3.Distance(after.Hips, usual.Hips), Is.LessThan(0.005f)); Assert.That(Vector3.Distance(after.LeftToe, usual.LeftToe), Is.LessThan(0.005f));
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(after.HipsYaw, usual.HipsYaw)), Is.LessThan(1f)); Assert.That(Mathf.Abs(Mathf.DeltaAngle(after.FaceYaw, usual.FaceYaw)), Is.LessThan(1f));
        }

        /// <summary>打球の無い球では始まらない。</summary>
        [Test]
        public void NothingHappensWithoutABattedBall()
        {
            var rig = AtContact(false, 0f, watch: false); rig.ResetForNewPlateAppearance(); rig.HideBall();
            rig.WatchHomeRunFromMound(); Assert.That(rig.PitcherWatchingHomeRun, Is.False);
        }
    }
}
