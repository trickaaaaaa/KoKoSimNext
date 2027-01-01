using System.Collections.Generic;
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
    /// 外野手が打球を取りに行く絵（issue #3651・design-18 §4.5-59）: ぎりぎりのフライを、走りながら片手で捕る／
    /// フェンスの前で跳んで届かず、跳ね返りを拾って投げる。素体・収録の無い端末では組めないので Ignore する。
    /// </summary>
    public class OutfieldEffortViewTests
    {
        private const FieldPosition Cf = FieldPosition.CenterField;
        private const float Dt = 1f / 30f;
        private const double T0 = 0.85, Hang = 4.4, Land = T0 + Hang;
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

        private static PlaybackPlay Play(List<BallSegment> ball, List<FielderMove> moves, double margin, FieldPosition? leap = null) => PlayTimelineAdapter.ToPlaybackPlay(new PlayTimeline
        {
            Ball = ball, Moves = moves, FielderStarts = new Dictionary<FieldPosition, TimelinePoint> { [Cf] = new TimelinePoint(0, 80) },
            Result = "テスト", Duration = Land + 5, ResolvedAt = Land + 5, CatchMarginSeconds = margin, WallLeapBy = leap,
        });

        private static BallSegment Fly(TimelinePoint to) => new BallSegment
        {
            Kind = BallSegmentKind.Flight, T0 = T0, T1 = Land, From = new TimelinePoint(0, 0), To = to, ApexHeightM = 24, LaunchHeightM = 1.0,
        };

        /// <summary>後ろへ斜めに走って捕る。球の来る側の収録を使い、片手で、止まらずに捕る。</summary>
        [Test]
        public void FlyBehindHim_IsCaughtOneHandedOnTheRun([Values(-14.0, 14.0)] double lateral, [Values(false, true)] bool left)
        {
            if (left) _rig.SetFielderHandedness(new[] { Cf });
            var to = new TimelinePoint(lateral, 98);
            double d = System.Math.Sqrt(lateral * lateral + 18 * 18), v = d / (Land - 1.2) / (1 - PlaybackEvaluator.MoveRampFraction / 2);
            var stop = new TimelinePoint(to.X + lateral / d * 2, to.Z + 18 / d * 2);
            _rig.BeginFieldPlay(Play(new List<BallSegment> { Fly(to) }, new List<FielderMove>
            {
                new FielderMove { Role = Cf, T0 = 1.2, T1 = Land, To = to, Task = FielderTask.FieldBall, Profile = MoveProfile.RunIn },
                new FielderMove { Role = Cf, T0 = Land, T1 = Land + 4 / v, To = stop, Task = FielderTask.FieldBall, Profile = MoveProfile.RunOut },
            }, 0.2), 0f);
            var clip = _rig.CatchClipsForTest().Single().Clip;
            // フェンスへ向かって走る野手から見て、一塁側（x が正）へ下がるなら球は右手側・三塁側なら左手側（左投げは収録が裏返る）
            bool ballOnLeft = lateral < 0;
            Assert.That(clip, Does.Contain(ballOnLeft != left ? "Run_R90_To_Catching_Type01" : "Run_L90_To_Catching_Type01"));
            Assert.That(_rig.UnderFlyPlanForTest(), Is.Empty, "立ち止まって両手で捕る形になっている");

            float tc = _rig.CatchPlanForTest().Single().TCatch, apart = 0f, gloveHigh = float.NaN;
            for (float t = 0f; t < tc + 0.5f; t += Dt)
            {
                _rig.Tick(Dt);          // 本番と同じ順（姿勢を進めてから、時刻に合わせて置く）
                _rig.SetFieldTime(t);
                if (t > tc || t < tc - 0.05f) continue;
                var h = _rig.FielderHandsForTest(Cf);
                apart = Mathf.Max(apart, (h.Glove - h.Throw).magnitude);
                gloveHigh = h.Glove.y - h.Throw.y;
            }
            TestContext.WriteLine($"{clip} 両手の間={apart:F2}m グラブ−投げる手の高さ={gloveHigh:F2}m");
            Assert.That(apart, Is.GreaterThan(0.45f), "両手で捕っている");
            Assert.That(gloveHigh, Is.GreaterThan(0.3f), "グラブの手が上がっていない");
        }

        /// <summary>
        /// フェンスの前: 跳んだ形 → 拾う形 → 投げる形が、1コマで跳ばない。拾う収録は1回だけ始まる
        /// （奥へ抜けて向きを変える点も捕球に数えると、同じコマで2回始まって、つなぎが消える）。
        /// </summary>
        [Test]
        public void WallLeap_FlowsIntoThePickupAndTheThrow()
        {
            var to = new TimelinePoint(3, 115);
            var far = new TimelinePoint(3.05, 117);
            double pick = Land + 0.34, thrown = Land + 1.0;
            _rig.BeginFieldPlay(Play(new List<BallSegment>
            {
                Fly(to),
                new BallSegment { Kind = BallSegmentKind.Bounce, T0 = Land, T1 = Land + 0.15, From = to, To = far, ApexHeightM = 0.5 },
                new BallSegment { Kind = BallSegmentKind.Roll, T0 = Land + 0.15, T1 = pick, From = far, To = to },
                new BallSegment { Kind = BallSegmentKind.Throw, T0 = thrown, T1 = thrown + 2.2, From = to, To = new TimelinePoint(0, 38.8), FromRole = Cf, ToRole = FieldPosition.SecondBase },
            }, new List<FielderMove> { new FielderMove { Role = Cf, T0 = 0.9, T1 = pick, To = to, Task = FielderTask.FieldBall } }, -0.8, Cf), 0f);

            var plan = _rig.CatchPlanForTest().Where(p => p.Pos == Cf).Select(p => p.Kind).ToArray();
            Assert.That(plan, Is.EqualTo(new[] { "DiveMiss", "Catch" }), "跳ぶ→拾う の2つになっていない");
            Assert.That(_rig.CatchClipsForTest()[1].LateClip, Is.True, "拾う収録が、跳んだ形から混ぜてつながらない");

            float step = 0f, at = 0f;
            Vector3 prev = default;
            bool have = false;
            for (float t = 0f; t < thrown - 0.05; t += Dt)
            {
                _rig.Tick(Dt);          // 本番と同じ順（姿勢を進めてから、時刻に合わせて置く）
                _rig.SetFieldTime(t);
                var head = _rig.FielderHeadForTest(Cf);
                // 高さで見る（フェンス側から本塁側へ振り向く間、前かがみの頭は横へ速く動く）
                if (have && t > Land - 0.2 && Mathf.Abs(head.y - prev.y) > step) { step = Mathf.Abs(head.y - prev.y); at = t; }
                prev = head; have = true;
            }
            TestContext.WriteLine($"頭の高さの1コマ 最大 {step:F2}m（着地の {at - Land:+0.00;-0.00}秒後）");
            Assert.That(step, Is.LessThan(0.30f), $"着地の {at - Land:+0.00;-0.00}秒後に、姿勢が1コマで {step:F2}m 跳んだ");
        }
    }
}
