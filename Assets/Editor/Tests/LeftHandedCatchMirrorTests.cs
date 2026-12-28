using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 左投げの野手の捕球・届かない芝居・お手玉が右投げの鏡写しになり、届かない飛球はどちらの手でも球を見て追う（issue #2966）。
    /// 左投げは鏡映親ノードの下に居て収録が裏返るので、球の側だけで収録を選ぶと右投げの鏡写しにならない。
    /// 素体・収録の無い端末では組めないので Ignore する。
    /// </summary>
    public class LeftHandedCatchMirrorTests
    {
        private const FieldPosition Cf = FieldPosition.CenterField;
        private const FieldPosition Ss = FieldPosition.Shortstop;
        private DuelStageRig _rig;

        [SetUp]
        public void BuildRig()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available)
            {
                _rig.Dispose();
                _rig = null;
                Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            }
            _rig.EnsureSize(320, 180);
            for (int i = 0; i < 24; i++) _rig.Tick(1f / DuelStageRig.PoseFps);
        }

        [TearDown]
        public void DisposeRig()
        {
            _rig?.Dispose();
            _rig = null;
        }

        public enum Scene
        {
            /// <summary>中堅手が横へ追って、あと一歩届かない飛球。</summary>
            Miss,
            /// <summary>遊撃手が横へ動きながら捕るゴロ。</summary>
            SideCatch,
            /// <summary>中堅手がゴロを弾く（失策）。</summary>
            Fumble,
            /// <summary>遊撃手がゴロをお手玉してから投げる（もたつき）。</summary>
            Bobble,
        }

        private static FieldPosition FielderOf(Scene s) => s is Scene.Miss or Scene.Fumble ? Cf : Ss;

        /// <summary>場面1つ。<paramref name="mirrored"/> なら打球も野手の動きも左右を裏返す。</summary>
        private static PlaybackPlay Build(Scene scene, bool mirrored)
        {
            double m = mirrored ? -1 : 1;
            TimelinePoint P(double x, double z) => new TimelinePoint(x * m, z);
            var who = FielderOf(scene);
            const double hit = 0.85;
            BallSegment Hit(BallSegmentKind kind, double t1, TimelinePoint to, double apex = 0) => new BallSegment
            {
                Kind = kind, T0 = hit, T1 = t1, From = P(0, 0), To = to, ApexHeightM = apex,
                LaunchHeightM = kind == BallSegmentKind.Flight ? 1.0 : 0.0,
            };
            PlayTimeline Tl(List<BallSegment> ball, TimelinePoint start, FielderMove move, double end, double? margin = null, bool bobble = false)
                => new PlayTimeline
                {
                    Ball = ball, Moves = move == null ? new List<FielderMove>() : new List<FielderMove> { move },
                    FielderStarts = new Dictionary<FieldPosition, TimelinePoint> { [who] = start },
                    Result = "テスト", Duration = end, ResolvedAt = end, CatchMarginSeconds = margin, BobbleError = bobble,
                };
            FielderMove Run(double t0, double t1, TimelinePoint to)
                => new FielderMove { Role = who, T0 = t0, T1 = t1, To = to, Task = FielderTask.FieldBall };

            switch (scene)
            {
                case Scene.Miss:
                    return PlayTimelineAdapter.ToPlaybackPlay(Tl(
                        new List<BallSegment> { Hit(BallSegmentKind.Flight, 4.0, P(18, 87), 18) },
                        P(0, 85), Run(1.2, 4.1, P(18, 85)), 9, margin: -0.3));
                case Scene.SideCatch:
                    return PlayTimelineAdapter.ToPlaybackPlay(Tl(
                        new List<BallSegment> { Hit(BallSegmentKind.Roll, 2.4, P(0.2, 40.2)) },
                        P(-4, 38), Run(1.2, 2.5, P(0.2, 38)), 7));
                case Scene.Fumble:
                    return PlayTimelineAdapter.ToPlaybackPlay(Tl(
                        new List<BallSegment> { Hit(BallSegmentKind.Roll, 4.0, P(1.0, 85)) },
                        P(0, 85), null, 9)) with { Fumbled = true, OutfieldFumbleAt = 4.0 };
                default:
                    return PlayTimelineAdapter.ToPlaybackPlay(Tl(
                        new List<BallSegment>
                        {
                            Hit(BallSegmentKind.Roll, 2.4, P(-7, 38)),
                            new BallSegment
                            {
                                Kind = BallSegmentKind.Throw, T0 = 5.4, T1 = 6.6, From = P(-7, 38), To = P(19.4, 19.4),
                                FromRole = Ss, ToRole = FieldPosition.FirstBase,
                            },
                        },
                        P(-8, 38), null, 10, bobble: true));
            }
        }

        private struct Picked { public string Clip; public string Side; public float TCatch; public Vector3 Point; public string All; }

        /// <summary>実際の入口（BeginFieldPlay）から組み、その野手の最初の捕球の収録を返す。</summary>
        private Picked Pick(Scene scene, bool left, bool mirrored)
        {
            var who = FielderOf(scene);
            _rig.SetFielderHandedness(left ? new[] { who } : null);
            _rig.BeginFieldPlay(Build(scene, mirrored), 0f);
            var plan = _rig.CatchPlanForTest();
            var clips = _rig.CatchClipsForTest();
            _rig.EndFieldPlay();
            int i = System.Array.FindIndex(plan, p => p.Pos == who);
            Assert.That(i, Is.GreaterThanOrEqualTo(0), $"前提: {scene} の捕球の予定が組めている");
            var m = Regex.Match(clips[i].Clip, "_([LR])(?=90|_|$)");
            return new Picked
            {
                Clip = clips[i].Clip, Side = m.Success ? m.Groups[1].Value : "", TCatch = plan[i].TCatch, Point = plan[i].Point,
                All = string.Join(" / ", plan.Select((p, k) => $"{p.Pos} {p.Kind} {clips[k].Clip} t={p.TCatch:F3} ({p.Point.x:F2},{p.Point.y:F2},{p.Point.z:F2})")),
            };
        }

        private static string Other(string side) => side == "L" ? "R" : "L";

        /// <summary>同じ打球なら左投げは右投げと反対側の収録、左右を裏返した打球なら右投げと同じ収録（＝見た目は完全な鏡写し）。</summary>
        [Test]
        public void LeftHander_PicksTheMirrorOfTheRightHander(
            [Values(Scene.Miss, Scene.SideCatch, Scene.Fumble, Scene.Bobble)] Scene scene)
        {
            var right = Pick(scene, left: false, mirrored: false);
            Assert.That(right.Side, Is.Not.Empty, $"前提: 左右のある収録を流す場面（{right.All}）");
            var rightFlipped = Pick(scene, left: false, mirrored: true);
            Assert.That(rightFlipped.Side, Is.EqualTo(Other(right.Side)), $"前提: 打球を裏返すと右投げは反対側の収録（{rightFlipped.All}）");

            var left = Pick(scene, left: true, mirrored: false);
            Assert.That(left.Side, Is.EqualTo(Other(right.Side)), $"同じ打球で左投げが反対側の収録を選んでいない（右={right.Clip}・左={left.Clip}）");

            var mirror = Pick(scene, left: true, mirrored: true);
            Assert.That(mirror.Clip, Is.EqualTo(right.Clip), "裏返した打球の左投げが、右投げと同じ収録でない");
            Assert.That(mirror.TCatch, Is.EqualTo(right.TCatch).Within(1e-3f), "捕る時刻が右投げの鏡写しでない");
            Assert.That(mirror.Point.x, Is.EqualTo(-right.Point.x).Within(0.01f), "捕球点の左右が右投げの鏡写しでない");
            Assert.That(mirror.Point.z, Is.EqualTo(right.Point.z).Within(0.01f), "捕球点の奥行きが右投げの鏡写しでない");
        }

        /// <summary>
        /// 横へ追って届かない飛球で、球が抜ける直前の顔が球の方を向いていること（描いた骨で測る）。
        /// 旧は右投げの割り当てが逆で、走る先を見たまま（約75°それて）グラブだけ上げていた。
        /// </summary>
        [Test]
        public void Miss_TheFielderWatchesTheBall([Values(false, true)] bool left, [Values(false, true)] bool mirrored)
        {
            var play = Build(Scene.Miss, mirrored);
            _rig.SetFielderHandedness(left ? new[] { Cf } : null);
            _rig.BeginFieldPlay(play, 0f);
            var plan = _rig.CatchPlanForTest();
            int i = System.Array.FindIndex(plan, p => p.Pos == Cf);
            Assert.That(i, Is.GreaterThanOrEqualTo(0), "前提: 届かない芝居の予定が組めている");
            Assert.That(plan[i].Kind, Is.EqualTo("DiveMiss"), "前提: 届かない芝居の場面");
            const float step = 1f / 60f;
            var errs = new List<float>();
            for (float t = 0f; t < plan[i].TCatch - 0.08f; t += step)
            {
                _rig.SetFieldTime(t);
                _rig.Tick(step);
                if (t >= plan[i].TCatch - 0.4f) errs.Add(_rig.FielderFaceToBallErrForTest(Cf));
            }
            _rig.EndFieldPlay();
            Assert.That(errs.Min(), Is.GreaterThanOrEqualTo(0f), "前提: 顔の向きが測れている");
            float mean = errs.Average();
            TestContext.WriteLine($"左投げ={left} 裏返し={mirrored} 顔のずれ 平均{mean:F0}°");
            Assert.That(mean, Is.LessThan(45f), "球が抜ける直前に、顔が球の方を向いていない");
        }

        /// <summary>
        /// もたつきのお手玉は、野手の役者を用意する前に収録の左右を決めて球を置く距離と拾う時刻を出す。
        /// 1プレー目（役者がまだ無い）でも2プレー目と同じ予定になること。
        /// </summary>
        [Test]
        public void Bobble_OnTheFirstPlay_AlreadyKnowsTheLeftHander()
        {
            var first = Pick(Scene.Bobble, left: true, mirrored: false);
            var second = Pick(Scene.Bobble, left: true, mirrored: false);
            Assert.That(first.All, Does.Contain("Fumble"), "前提: お手玉の芝居を流す場面");
            Assert.That(first.All, Is.EqualTo(second.All), "1プレー目だけ、左投げのお手玉の予定が違う");
        }
    }
}
