using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 届かない内野手が、走りながら腰を落としてグラブを出す絵（オーナー指摘 2027-01-02「ただ悠然と見送ってるように見える」）。
    /// 素体・収録が無い端末ではリグが組めないので Ignore する。
    /// </summary>
    public class GloveReachViewTests
    {
        private const float Dt = 1f / 60f;
        private DuelStageRig _rig;
        private float _tilt, _gloveLow;   // 出し切るまでの、上体の倒れの最大[度]と、グラブのいちばん低い所の高さ[m]

        [SetUp]
        public void Build()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(64, 48); for (int i = 0; i < 24; i++) _rig.Tick(1f / DuelStageRig.PoseFps);
        }

        [TearDown]
        public void DisposeRig() { DuelStageRig.GloveReachOff = false; _rig?.Dispose(); _rig = null; }

        [TestCase("soft-grounder-hole-lab", FieldPosition.ThirdBase, false)]
        [TestCase("soft-grounder-hole-lab", FieldPosition.ThirdBase, true)]
        [TestCase("soft-grounder-middle-lab", FieldPosition.Shortstop, false)]
        [TestCase("soft-grounder-deep-lab", FieldPosition.ThirdBase, false)]
        [TestCase("soft-grounder-deep-lab", FieldPosition.ThirdBase, true)]
        [TestCase("glove-reach-mid-lab", FieldPosition.Shortstop, false)]
        public void TheInfielderStretchesForTheBallOnTheRun(string id, FieldPosition who, bool leftHanded)
        {
            if (leftHanded) _rig.SetFielderHandedness(new[] { who });
            var play = StealSlideViewTests.SlidePlay(id); _rig.BeginFieldPlay(play, 0f);
            Assert.That(_rig.GloveReachForTest(out var by, out float at, out var glove), Is.True, "グラブを出す予定が無い");
            Assert.That(by, Is.EqualTo(who));

            var (low, reach, face, jump, sink) = Watch(play, who, at, true);
            Assert.That(low, Is.LessThan(0.65f), "ひざを曲げて腰を落としていない");
            Assert.That(reach, Is.GreaterThan(0.5f), "グラブが体から離れて、低く出ていない");
            Assert.That(_tilt, Is.InRange(35f, 80f), $"上体の倒れが{_tilt:F0}度（腰を曲げすぎると、上体が水平まで折れて見える）");
            Assert.That(_gloveLow, Is.InRange(-0.02f, 0.07f), $"グラブの先が、地面に触れるか触れないかの高さに無い（{_gloveLow * 100f:F0}cm）");
            Assert.That(face, Is.LessThan(40f), "顔が球を追っていない");

            // 腰の上下と、つま先の沈みは、走りの収録がもともと持つ分より悪くしない
            _rig.EndFieldPlay(); DuelStageRig.GloveReachOff = true; _rig.BeginFieldPlay(play, 0f);
            var run = Watch(play, who, at, false);
            Assert.That(jump, Is.LessThan(Mathf.Max(run.Jump, 0.04f) + 0.015f), $"腰が1コマで上下に{jump * 100f:F1}cm 跳んだ（走りだけなら{run.Jump * 100f:F1}cm）");
            Assert.That(sink, Is.GreaterThan(Mathf.Min(run.Sink, -0.05f) - 0.05f), $"つま先が地面に{-sink * 100f:F0}cm 沈んだ（走りだけなら{-run.Sink * 100f:F0}cm）");
        }

        /// <summary>球が抜ける前後の姿を測る: 腰の低さ・低いグラブがいちばん前へ出た距離・顔のずれ・腰の1コマの上下・つま先の低さ。</summary>
        private (float Low, float Reach, float Face, float Jump, float Sink) Watch(PlaybackPlay play, FieldPosition who, float at, bool on)
        {
            float low = 9f, reach = 0f, face = 0f, sink = 0f, jump = 0f, last = 0f; bool seen = false; if (on) { _tilt = 0f; _gloveLow = 9f; }
            for (float t = 0f; t < at + 0.55f; t += Dt)
            {
                _rig.Tick(Dt); _rig.SetFieldTime(t);
                if (t < at - 0.55f) continue;
                var p = _rig.GloveReachPoseForTest(who, t);
                if (seen) jump = Mathf.Max(jump, Mathf.Abs(p.Hips.y - last)); last = p.Hips.y; seen = true; sink = Mathf.Min(sink, p.FootY);
                if (Mathf.Abs(t - at) < 0.10f)
                {
                    low = Mathf.Min(low, p.HipsRatio);
                    if (on && t <= at + Dt) { var s = _rig.GloveReachShapeForTest(who); _tilt = Mathf.Max(_tilt, s.TiltDeg); _gloveLow = Mathf.Min(_gloveLow, s.GloveLowM); }
                    if (p.Glove.y < 0.45f) reach = Mathf.Max(reach, new Vector2(p.Glove.x - p.Hips.x, p.Glove.z - p.Hips.z).magnitude);
                }
                if (t > at - 0.4f && t < at + 0.4f) face = Mathf.Max(face, p.FaceOffDeg);
            }
            return (low, reach, face, jump, sink);
        }

        /// <summary>約5.2m先を抜ける球には手を出さない（届かないと一目で分かる距離で出すと、わざとらしい）。</summary>
        [Test]
        public void ABallTooFarAway_IsLetGo()
        {
            _rig.BeginFieldPlay(StealSlideViewTests.SlidePlay("glove-reach-far-lab"), 0f);
            Assert.That(_rig.GloveReachForTest(out _, out _, out _), Is.False);
        }

        /// <summary>
        /// 全力で走り込み、抜けた後も勢いのまま数歩流れてから止まる（オーナー指摘 2027-01-02「すぐ止まるのが違和感。打球が抜けた後も
        /// 余韻というか、勢いがついているべき」）。前は小走りで、抜けて0.2秒で止まる場面があった。
        /// </summary>
        [TestCase("soft-grounder-hole-lab", FieldPosition.ThirdBase)]
        [TestCase("soft-grounder-middle-lab", FieldPosition.Shortstop)]
        [TestCase("soft-grounder-deep-lab", FieldPosition.ThirdBase)]
        [TestCase("glove-reach-mid-lab", FieldPosition.Shortstop)]
        public void HisMomentumCarriesHimOn(string id, FieldPosition who)
        {
            _rig.BeginFieldPlay(StealSlideViewTests.SlidePlay(id), 0f); Assert.That(_rig.GloveReachForTest(out _, out float at, out _), Is.True);
            Vector3 Hips(float t) { var h = _rig.FielderHipsForTest(who); h.y = 0f; return h; }
            Vector3 before = default, pass = default, mid = default, end = default;
            for (float t = 0f; t < at + 0.62f; t += Dt)
            {
                _rig.Tick(Dt); _rig.SetFieldTime(t);
                if (t < at - 0.15f) before = Hips(t); if (t < at) pass = Hips(t); if (t < at + 0.15f) mid = Hips(t); end = Hips(t);
            }
            Assert.That((pass - before).magnitude / 0.15f, Is.GreaterThan(5f), "走り込みが小走りになっている（m/秒）");
            Assert.That((mid - pass).magnitude / 0.15f, Is.GreaterThan(3.5f), "球が抜けたとたんに止まっている（m/秒）");
            Assert.That((end - pass).magnitude, Is.GreaterThan(1.5f), "抜けた後に流れていない（m）");
        }

        /// <summary>実際の試合の打球で: 道を差し替えても、人の速さを超えない・送球を受ける持ち場には元と同じ時刻に居る。</summary>
        [Test]
        public void TheNewPath_StaysHumanAndOnTimeForThrows()
        {
            int changed = 0; var tooFast = ""; var late = "";
            for (ulong g = 1; g <= 40; g++)
            {
                var rng = new Xoshiro256Random(g + 640); var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), new GameContext { CaptureTimelines = true }, g + 640);
                while (prog.Advance())
                {
                    if (prog.Current?.Play is not { NearMissBy: { } who } play) continue; var moved = _rig.GloveReachPathForTest(play); if (ReferenceEquals(moved, play) || _rig.SlideMissForTest) continue; changed++;
                    PlaybackVec At(PlaybackPlay p, double t) => PlaybackEvaluator.FielderAt(p, who, t).Pos; double Gap(PlaybackVec a, PlaybackVec b) => System.Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
                    double top = 0; for (double t = play.Ball[0].T1; t < play.Ball[^1].T1 + 2; t += 0.1) top = System.Math.Max(top, Gap(At(moved, t), At(moved, t + 0.1)) / 0.1);
                    if (top > 9.5) tooFast += $"{g}:{top:F1}m/秒 ";
                    foreach (var th in play.Ball.OfType<EndpointBallSegment>().Where(b => b.Kind == BallSegmentKind.Throw && b.ToRole == who)) if (Gap(At(moved, th.T1), At(play, th.T1)) > 0.3) late += $"{g}:{Gap(At(moved, th.T1), At(play, th.T1)):F1}m ";
                }
            }
            Assert.That(changed, Is.GreaterThan(30), "前提: 道を差し替えた打球がある"); Assert.That(tooFast, Is.Empty); Assert.That(late, Is.Empty, "送球を受ける場所に居ない");
        }

        /// <summary>球・判定には触れない: 出しても出さなくても、球の描かれる場所は同じ。</summary>
        [Test]
        public void TheBallIsUntouched()
        {
            var play = StealSlideViewTests.SlidePlay("soft-grounder-hole-lab"); var seen = new Vector3[2][];
            for (int k = 0; k < 2; k++)
            {
                if (k == 1) { DisposeRig(); Build(); DuelStageRig.GloveReachOff = true; }
                _rig.BeginFieldPlay(play, 0f); seen[k] = new Vector3[120];
                for (int i = 0; i < 120; i++) { _rig.Tick(Dt); _rig.SetFieldTime(i * Dt * 2f); seen[k][i] = _rig.BallLocalPointForTest(); }
            }
            for (int i = 0; i < 120; i++) Assert.That((seen[0][i] - seen[1][i]).magnitude, Is.LessThan(1e-4f), $"{i}コマ目で球の場所が変わった");
        }
    }
}
