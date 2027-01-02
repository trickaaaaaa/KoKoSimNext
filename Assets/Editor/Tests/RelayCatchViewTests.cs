using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Debugging;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 中継の内野手が、投げる先へグラブ側の肩を向けた半身で受けて、そのまま投げる（issue #3642・design-18 §4.5-61）。
    /// 以前は投げる肩が投げる先を向いて受け、捕ってから半周以上回っていた。素体・収録の無い端末では組めないので Ignore する。
    /// </summary>
    public class RelayCatchViewTests
    {
        private const float Dt = 1f / 30f;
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

        private static EndpointBallSegment[] Throws(PlaybackPlay play) => play.Ball.OfType<EndpointBallSegment>().Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).ToArray();

        private static bool FromOutfield(EndpointBallSegment b) => b.FromRole is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField;

        private struct Seen { public float ChestAtCatch, GloveGap, Turned, ChestStep, HeadStep; }

        /// <summary>受けてから投げる構えになるまでを流し、胸の向き（0＝投げる先が正面・+90＝グラブ側の肩が投げる先を向く）とグラブを測る。</summary>
        private Seen Play(string id, bool left)
        {
            var play = StealSlideViewTests.SlidePlay(id); var th = Throws(play); int k = System.Array.FindIndex(th, FromOutfield); var who = th[k].ToRole.Value;
            _rig.SetFielderHandedness(left ? new[] { who } : new FieldPosition[0]); _rig.BeginFieldPlay(play, 0f);
            float tc = (float)th[k].T1, tr = (float)th[k + 1].T0; var at = th[k + 1].At(0); var to = th[k + 1].At(th[k + 1].T1 - th[k + 1].T0);
            float target = Mathf.Atan2((float)(to.X - at.X), (float)(to.Y - at.Y)) * Mathf.Rad2Deg, last = float.NaN; var lastHead = Vector3.zero; var s = new Seen();
            // 投げる構え＝的へ開き始める0.25秒前まで（その先の開きは、どの送球も同じ）
            for (float t = 0f; t < tr - 0.25f; t += Dt)
            {
                _rig.Tick(Dt); _rig.SetFieldTime(t); if (t < tc - 0.3f) continue;
                float chest = Mathf.DeltaAngle(target, _rig.FielderChestYawForTest(who)) * (left ? -1f : 1f); var head = _rig.FielderHeadForTest(who);
                if (!float.IsNaN(last))
                {
                    float step = Mathf.Abs(Mathf.DeltaAngle(last, chest)); s.ChestStep = Mathf.Max(s.ChestStep, step); s.HeadStep = Mathf.Max(s.HeadStep, (head - lastHead).magnitude);
                    if (t > tc) s.Turned += step;
                }
                last = chest; lastHead = head;
                if (t <= tc) { s.ChestAtCatch = chest; s.GloveGap = Vector3.Distance(_rig.GloveCenterForTest(who), _rig.BallLocalPointForTest()); }
            }
            _rig.EndFieldPlay();
            return s;
        }

        [Test]
        public void HeCatchesSideOn_AndThrowsWithoutTurningAround([Values("relay-half-center-lab", "relay-half-left-lab", "relay-half-right-lab", "relay-half-far-lab", "relay-half-high-lab")] string id, [Values(false, true)] bool left)
        {
            var s = Play(id, left);
            Assert.That(s.ChestAtCatch, Is.InRange(50f, 130f), "受ける瞬間に、グラブ側の肩が投げる先を向いていない");
            Assert.That(s.GloveGap, Is.LessThan(0.15f), "グラブが球に届いていない");
            Assert.That(s.ChestStep, Is.LessThan(15f), "胸が1コマで跳ぶように回る"); Assert.That(s.HeadStep, Is.LessThan(0.15f), "頭が1コマで跳ぶ");
            DuelStageRig.RelayHalfTurnOff = true;
            var before = Play(id, left);
            Assert.That(before.ChestAtCatch, Is.Not.InRange(50f, 130f), "前提: 直す前は半身で受けていない");
            Assert.That(s.Turned, Is.LessThan(before.Turned * 0.5f), $"捕ってから投げる構えになるまでに回る角度が、半分以下になっていない（前 {before.Turned:F0}度・後 {s.Turned:F0}度）");
        }

        /// <summary>
        /// 投げる先へまっすぐ踏み出し、踏んだ足を滑らせずに投げる（オーナー指摘 2027-01-02「体の軸が投げる方向と合っていない・無理やり合わせているように見える」）。
        /// 直す前は、両足を結ぶ線が投げる先から40〜60度ずれ、踏み出した足が0.2m以上滑っていた。
        /// </summary>
        [Test]
        public void HeStepsTowardTheTarget_AndHisFeetDoNotSlide([Values("relay-half-center-lab", "relay-half-left-lab", "relay-half-right-lab", "relay-half-far-lab", "of-wall-left-lab", "of-carom-center-lab")] string id, [Values(false, true)] bool left)
        {
            const float dt = 1f / 60f;
            var play = StealSlideViewTests.SlidePlay(id); var th = Throws(play); int k = System.Array.FindIndex(th, FromOutfield); var who = th[k].ToRole.Value;
            _rig.SetFielderHandedness(left ? new[] { who } : new FieldPosition[0]); _rig.BeginFieldPlay(play, 0f);
            Assert.That(_rig.StepThrowForTest(out var stepper, out _, out float plant, out float release), Is.True, "軸足を置いて投げる予定が無い"); Assert.That(stepper, Is.EqualTo(who));
            Assert.That(release, Is.EqualTo((float)th[k + 1].T0).Within(1e-3f), "投げる時刻が変わった");
            var to = th[k + 1].At(th[k + 1].T1 - th[k + 1].T0); float pivotSlide = 0f, strideSlide = 0f, off = float.NaN, ballOff = float.NaN; Vector3 lastPivot = default, lastStride = default; bool seen = false;
            for (float t = 0f; t < release; t += dt)
            {
                _rig.Tick(dt); _rig.SetFieldTime(t); if (t < plant) continue;
                var p = _rig.StepThrowPoseForTest(); p.PivotToe.y = p.StrideToe.y = 0f;
                if (seen && t < release - 0.16f) pivotSlide += Vector3.Distance(p.PivotToe, lastPivot);   // 軸足のつま先が離れる前まで
                if (seen && t > release - 0.09f) strideSlide += Vector3.Distance(p.StrideToe, lastStride);  // 踏み出した足が着いた後
                lastPivot = p.PivotToe; lastStride = p.StrideToe; seen = true; ballOff = Vector3.Distance(p.Hand, p.Ball);
                if (t <= release - 0.08f) off = Vector3.Angle(p.StrideToe - p.PivotToe, new Vector3((float)to.X, 0f, (float)to.Y) - p.PivotToe);
            }
            Assert.That(off, Is.LessThan(20f), "投げる先へ踏み出していない"); Assert.That(pivotSlide, Is.LessThan(0.08f), "軸足が滑る"); Assert.That(strideSlide, Is.LessThan(0.08f), "踏み出した足が滑る");
            Assert.That(ballOff, Is.LessThan(0.2f), "離す直前の球が、投げる手の中に無い");
        }

        /// <summary>走りながら受ける中継・内野どうしの送球・ワンバウンド・大きく逸れた返球は、今までの捕り方のまま。</summary>
        [Test]
        public void OtherCatches_AreLeftAlone()
        {
            foreach (var id in new[] { "fb-stretch-lab", "if-grounder-3b-lab" })
            {
                _rig.BeginFieldPlay(StealSlideViewTests.SlidePlay(id), 0f); Assert.That(_rig.RelayCatchesForTest(), Is.Empty, id); _rig.EndFieldPlay();
            }
            // 同じ返球を、左右・上下・ワンバウンドへ大きく逸らす[cm]
            Assert.That(Relays(0, 0), Is.EqualTo(1), "前提: 半身で受ける中継");
            foreach (var (side, up) in new[] { (70.0, 0.0), (0.0, 60.0), (0.0, -90.0) }) Assert.That(Relays(side, up), Is.Zero, $"左右{side}cm・上下{up}cm 逸れた返球を、半身のまま受けている");
            Assert.That(Relays(0, 0, arriveBefore: 0.1), Is.Zero, "走りながら受けるのに、立ち止まって構えている");
        }

        private int Relays(double sideCm, double upCm, double arriveBefore = 0)
        {
            Assert.That(DebugScenarios.Catalog.TryGet("relay-half-center-lab", out var def), Is.True);
            var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL); var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start); prog.Advance();
            var tl = prog.PlayLog[0].Timeline; var relay = tl.Ball.First(b => b.Kind == BallSegmentKind.Throw);
            var play = PlayTimelineAdapter.ToPlaybackPlay(tl with { Ball = tl.Ball.Select(b => ReferenceEquals(b, relay) ? b with { ThrowScatter = new ThrowScatterModel.Scatter(sideCm, upCm) } : b).ToArray() });
            if (arriveBefore > 0)
            {
                // 中継の位置へ着くのを、球が着く直前まで遅らせる（決着の後に始まる移動は定位置へ戻る足で、守備ビューは取り除く）
                var who = relay.ToRole.Value; var run = play.Moves[who].Where(m => m.T0 < play.ResAt).OrderBy(m => m.T1).Last();
                var moves = play.Moves.ToDictionary(x => x.Key, x => x.Value); moves[who] = play.Moves[who].Select(m => m.Equals(run) ? m with { T1 = relay.T1 - arriveBefore } : m).ToArray(); play = play with { Moves = moves };
            }
            _rig.BeginFieldPlay(play, 0f);
            int n = _rig.RelayCatchesForTest().Length; _rig.EndFieldPlay(); return n;
        }

        /// <summary>変わるのは中継の野手の姿だけ＝捕る時刻と、ほかの野手の捕り方はそのまま。</summary>
        [Test]
        public void OnlyTheRelayMan_Changes()
        {
            var play = StealSlideViewTests.SlidePlay("relay-half-center-lab"); (FieldPosition Pos, string Kind, Vector3 Point, float Shift, float TCatch)[] Plan() { _rig.BeginFieldPlay(play, 0f); var p = _rig.CatchPlanForTest(); _rig.EndFieldPlay(); return p; }
            var after = Plan(); DuelStageRig.RelayHalfTurnOff = true; var before = Plan();
            Assert.That(after.Length, Is.EqualTo(before.Length));
            for (int i = 0; i < after.Length; i++)
            {
                Assert.That(after[i].TCatch, Is.EqualTo(before[i].TCatch).Within(1e-4f)); Assert.That(after[i].Pos, Is.EqualTo(before[i].Pos));
                // 投げる位置が踏み出したぶん前へ出るので、次に受ける捕手の捕る点だけ、球の線に沿ってわずかに動く
                if (after[i].Pos != FieldPosition.SecondBase) Assert.That(Vector3.Distance(after[i].Point, before[i].Point), Is.LessThan(after[i].Pos == FieldPosition.Catcher ? 0.05f : 1e-4f), after[i].Pos.ToString());
            }
        }
    }
}
