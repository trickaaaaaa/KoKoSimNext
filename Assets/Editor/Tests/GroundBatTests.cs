using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 守備ビューの間のバット（<c>DuelStageRig.LayBatOnGround</c>）。旧は打者の体だけを隠し、バットが握っていた高さで
    /// 本塁の横に浮いていた（2026-12-29）。素体・収録の無い端末では組めないので Ignore する。
    /// 回し方: python3 tools/run-editmode-tests.py GroundBatTests
    /// </summary>
    public class GroundBatTests
    {
        private const float Dt = 1f / 60f;
        private DuelStageRig _rig;

        [TearDown]
        public void DisposeRig() { _rig?.Dispose(); _rig = null; }

        private void Build(bool leftBatter)
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180);
            _rig.SetHandedness(leftBatter, false);
            for (int i = 0; i < 24; i++) _rig.Tick(1f / DuelStageRig.PoseFps);
        }

        private static PlaybackPlay Play(bool batterRuns)
        {
            var play = PlayTimelineAdapter.ToPlaybackPlay(new PlayTimeline
            {
                Ball = new List<BallSegment> { new BallSegment { Kind = BallSegmentKind.Flight, T0 = 0.85, T1 = 3.85, From = new TimelinePoint(0, 0), To = new TimelinePoint(0, 80), ApexHeightM = 20, LaunchHeightM = 1.0 } },
                Moves = new List<FielderMove>(), FielderStarts = new Dictionary<FieldPosition, TimelinePoint> { [FieldPosition.CenterField] = new TimelinePoint(0, 80) },
                Result = "テスト", Duration = 6, ResolvedAt = 6,
            });
            var runners = new List<PlaybackRunner>();
            if (batterRuns) runners.Add(new PlaybackRunner { Label = "打", Segs = new List<PlaybackRun> { new PlaybackRun(1.0, 5.4, new PlaybackVec(0, 0), new PlaybackVec(19.4, 19.4)) } });
            return play with { Runners = runners };
        }

        private void Run(float from, float seconds) { for (float t = from; t < from + seconds; t += Dt) { _rig.SetFieldTime(t); _rig.Tick(Dt); } }

        /// <summary>打者が走り出したら、バットは打席の外側の地面に寝たまま動かない。走者の通り道（塁線と本塁）には掛からない。</summary>
        /// <remarks>振り終わりの形（通常・流し打ち）や、切り替わるまでの長さによらない。守備の画面の間に、構えへ戻す計算がバットを宙へ持ち上げたことがある。</remarks>
        [Test]
        public void BatLiesOnTheGround_WhileTheBatterRuns([Values(false, true)] bool leftBatter, [Values(false, true)] bool oppositeField, [Values(false, true)] bool watched)
        {
            Build(leftBatter); float yaw = (leftBatter ? -30f : 30f) * Mathf.Deg2Rad;
            var batted = oppositeField ? new ArcSegment(0, 0, 0, 1.0, 38f * Mathf.Sin(yaw), 38f * Mathf.Cos(yaw), 18f) : null;
            // 実際の試合と同じく、振り切って止まっている（姿勢が進まない）所から切り替える
            _rig.OnPitchWindup(DuelStageRig.BallFlightSeconds);
            for (float t = 0f; t < DuelStageRig.WindupSeconds; t += Dt) _rig.Tick(Dt);
            _rig.OnPitchReleased(-1f, DuelPitchOutcome.InPlayContact, new DuelPitchFlight(0f, 0.75f, 0f, 0.75f, DuelStageRig.BallFlightSeconds, 0.4f, 0.1f, 135f), batted);
            if (watched) _rig.HoldBatterFinish(1.6f);   // 「打った瞬間」の本塁打: 見送ってから切り替わる
            for (float t = 0f; t < (watched ? 1.8f : 0.75f); t += Dt) _rig.Tick(Dt);
            Assert.That(_rig.SwingFinishForTest.Side, Is.EqualTo(oppositeField ? DuelStageRig.SwingSide.Oppo : DuelStageRig.SwingSide.Center), "前提: 振り終わりの形");
            Assert.That(_rig.BatForTest.Value.Center.y, Is.GreaterThan(0.6f), "前提: 切り替わる前は手に持っている");
            _rig.BeginFieldPlay(Play(batterRuns: true), 0.9f);
            var first = _rig.BatForTest; Assert.That(first, Is.Not.Null, "バットが地面に見える");
            for (int k = 0; k < 12; k++)
            {
                Run(0.9f + k * 0.25f, 0.25f);
                var b = _rig.BatForTest; Assert.That(b, Is.Not.Null);
                Assert.That(b.Value.Center.y, Is.InRange(0.02f, 0.06f), "地面の高さ");
                Assert.That(Mathf.Abs(b.Value.Up), Is.LessThan(0.02f), "寝ている");
                Assert.That(Vector3.Distance(b.Value.Center, first.Value.Center), Is.LessThan(0.001f), "動かない");
            }
            var c = first.Value.Center;
            Assert.That(c.x * (leftBatter ? 1f : -1f), Is.GreaterThan(1.0f), "打者の立っていた側の、打席の外寄り");
            Assert.That(c.z, Is.LessThan(-0.3f), "塁線より後ろ＝走者の通り道に掛からない");
        }

        /// <summary>打者が走らないプレー（盗塁・暴投など）では、宙にも地面にもバットを出さない。</summary>
        [Test]
        public void NoBat_WhenTheBatterDoesNotRun()
        {
            Build(false);
            _rig.BeginFieldPlay(Play(batterRuns: false), 0.9f);
            Run(0.9f, 1.5f);
            Assert.That(_rig.BatForTest, Is.Null);
        }

        /// <summary>次の打席では、バットは打者の手に戻っている。</summary>
        [Test]
        public void BatReturnsToTheHands_AfterThePlay()
        {
            Build(false);
            var before = _rig.BatForTest; Assert.That(before, Is.Not.Null, "前提: 構えて持っている");
            _rig.BeginFieldPlay(Play(batterRuns: true), 0.9f); Run(0.9f, 1.0f); _rig.EndFieldPlay();
            Assert.That(_rig.BatForTest, Is.Not.Null); Assert.That(_rig.BatForTest.Value.Center.y, Is.GreaterThan(0.6f), "地面に残っていない");
            _rig.ResetForNewPlateAppearance(); for (int i = 0; i < 24; i++) _rig.Tick(1f / DuelStageRig.PoseFps);
            Assert.That(Vector3.Distance(_rig.BatForTest.Value.Center, before.Value.Center), Is.LessThan(0.15f), "いつもの構えの位置");
        }
    }
}
