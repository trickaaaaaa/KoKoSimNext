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
    /// 守備ビューで収録が切り替わる瞬間のつなぎ（<c>DuelStageRig.PoseBlend.cs</c>・design-18 §4.5-㉜）。
    /// 素体・収録の無い端末では組めないので Ignore する。回し方: python3 tools/run-editmode-tests.py PoseBlendTests
    /// </summary>
    public class PoseBlendTests
    {
        private const float Dt = 1f / 60f;
        private DuelStageRig _rig;
        private string _where = "";

        [TearDown]
        public void DisposeRig() { DuelStageRig.PoseBlendOff = false; _rig?.Dispose(); _rig = null; }

        /// <summary>三塁ゴロ: 三塁手が横へ動いて捕り、一塁へ投げる。遊撃手は走ってから歩いて構えへ戻る。</summary>
        private static PlaybackPlay Grounder(float throwAt)
        {
            var third = new TimelinePoint(-18, 26); var first = new TimelinePoint(FieldDiagramGeometry.First.X, FieldDiagramGeometry.First.Y);
            return PlayTimelineAdapter.ToPlaybackPlay(new PlayTimeline
            {
                Ball = new List<BallSegment>
                {
                    new BallSegment { Kind = BallSegmentKind.Roll, T0 = 0.85, T1 = 2.2, From = new TimelinePoint(0, 0), To = third },
                    new BallSegment { Kind = BallSegmentKind.Throw, T0 = throwAt, T1 = throwAt + 1.1, From = third, To = first, FromRole = FieldPosition.ThirdBase, ToRole = FieldPosition.FirstBase },
                },
                Moves = new List<FielderMove>
                {
                    new FielderMove { Role = FieldPosition.ThirdBase, T0 = 1.0, T1 = 2.1, To = third, Task = FielderTask.FieldBall },
                    new FielderMove { Role = FieldPosition.Shortstop, T0 = 1.0, T1 = 2.4, To = new TimelinePoint(-14, 36), Task = FielderTask.FieldBall },
                },
                FielderStarts = new Dictionary<FieldPosition, TimelinePoint> { [FieldPosition.ThirdBase] = new TimelinePoint(-22, 28), [FieldPosition.Shortstop] = new TimelinePoint(-9, 40), [FieldPosition.FirstBase] = first },
                Result = "テスト", Duration = 6, ResolvedAt = 6,
            });
        }

        /// <summary>1枚（1/60秒）の間に、立ち位置から見た頭が動いた最大の距離[m]。</summary>
        private float LargestHeadStep(bool off, float throwAt, float phase)
        {
            DuelStageRig.PoseBlendOff = off; _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); for (int i = 0; i < 24; i++) _rig.Tick(Dt);
            _where = ""; _rig.BeginFieldPlay(Grounder(throwAt), 0.5f); var prev = new Dictionary<FieldPosition, Vector3>(); float worst = 0f;
            for (float t = 0.5f + phase; t < 5f; t += Dt)
            {
                _rig.Tick(Dt); _rig.SetFieldTime(t);
                foreach (var p in new[] { FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.FirstBase })
                {
                    var h = _rig.FielderHeadForTest(p); if (prev.TryGetValue(p, out var was) && Vector3.Distance(h, was) > worst) { worst = Vector3.Distance(h, was); _where = $"{p} {t:F2}秒"; } prev[p] = h;
                }
            }
            return worst;
        }

        /// <summary>
        /// 捕るまでに時間があれば、それまでにつなぎ終える。捕るのとほぼ同時の切り替わり（捕って即投げる）は縮めない＝
        /// 旧は時計の刻み次第で0.04秒まで縮み、サードゴロで体が1コマに30cm起き上がった。
        /// </summary>
        [TestCase(0.65f, 0.002f, 0.195f)]
        [TestCase(0.65f, 0.016f, 0.195f)]
        [TestCase(0.65f, 0.09f, 0.09f)]
        [TestCase(0.65f, 1f, 0.195f)]
        [TestCase(0.30f, 9f, 0.12f)]
        [TestCase(2.00f, 9f, 0.20f)]
        public void BlendLength_ShortensOnlyForACatchStillAhead(float gap, float untilCatch, float expected)
            => Assert.That(DuelStageRig.PoseBlendSeconds(gap, untilCatch), Is.EqualTo(expected).Within(1e-4f));

        /// <summary>つなぎの途中でまた切り替わっても、体が行き過ぎない（1コマだけ別の収録が挟まる一塁手で、頭が32cm飛んだ）。</summary>
        [Test]
        public void SwitchingAgainWhileBlending_DoesNotOvershoot()
        {
            const string walk = "AA_Baseball_Defender_Movement_Walk_R_Loop", shuffle = "AA_Baseball_Defender_Movement_Shuffle_R";
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); for (int i = 0; i < 24; i++) _rig.Tick(Dt);
            _rig.BeginFieldPlay(Grounder(3.1f), 0.5f); const FieldPosition who = FieldPosition.SecondBase;
            float t = 0.5f; Vector3 prev = Vector3.zero; float worst = 0f, crouch = 0f, walking = 0f;
            for (int i = 0; i < 40; i++, t += Dt)
            {
                _rig.Tick(Dt);
                if (i == 10) _rig.SetFielderClipForTest(who, walk, 0.2f);
                if (i == 16) _rig.SetFielderClipForTest(who, shuffle, 0.107f);
                if (i == 17) _rig.SetFielderClipForTest(who, walk, 0.28f);
                _rig.SetFieldTime(t); var h = _rig.FielderHeadForTest(who);
                if (i > 0) worst = Mathf.Max(worst, Vector3.Distance(h, prev)); prev = h; if (i == 9) crouch = h.y; if (i == 34) walking = h.y;
            }
            Assert.That(walking - crouch, Is.GreaterThan(0.2f), "前提: 構えから歩きへ起き上がっている");
            Assert.That(worst, Is.LessThan(0.16f));
        }

        /// <summary>構え・走り・捕る・投げるの切り替わりで、頭が1枚で飛ばない（つなぎが無いと30〜47cm飛ぶ。飛びつく収録そのものは1枚で18cm動く）。</summary>
        /// <paramref name="throwAt"/> 2.5 秒は、捕る（2.2秒）と同時に投げる収録へ切り替わる場面。
        /// 時計の刻みがどこに乗っても同じであることを、頭をずらして確かめる。
        [Test]
        public void SwitchingClips_DoesNotSnapTheBody([Values(3.1f, 2.5f)] float throwAt, [Values(0f, 0.004f, 0.008f, 0.012f)] float phase)
        {
            float without = LargestHeadStep(off: true, throwAt, phase); DisposeRig(); float with = LargestHeadStep(off: false, throwAt, phase);
            Assert.That(without, Is.GreaterThan(0.35f), "前提: つなぎが無いと飛ぶプレー");
            Assert.That(with, Is.LessThan(0.20f), $"{_where}（つなぎが無いとき {without:F2}m）");
        }
    }
}
