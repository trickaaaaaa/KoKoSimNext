using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 内野手の逆シングルのスライディング捕球（design-18 §4.5-㊵）。オーナー指摘（2026-12-29）を見張る: 滑っている間に球から目を切らない・
    /// 投げる手がグラブの甲を突き抜けない・普通に走って捕れる打球では滑らない・届かずに抜ける場面もある。
    /// </summary>
    public class SlideStopViewTests
    {
        private static readonly FieldGeometry Field = new FieldGeometry();

        /// <summary>engine で解いた、左右の内野の間へのゴロの再生データと、守備範囲の端までの余り[m]。</summary>
        /// <param name="toSecond">捕って二塁へ送る場面にする。左投げが逆シングルで捕ると一塁は進む先なので、来た方へ投げ返すのは二塁だけ。</param>
        private static IEnumerable<(PlaybackPlay Play, float Left)> Grounders(float from, float to, int max, bool leftHanded, bool toSecond = false, bool downTheLine = false)
        {
            var coeff = new FieldingCoefficients { ErrorBaseProb = 0, ThrowErrorBaseProb = 0, IrregularBounceProb = 0 };
            var fielders = Field.StandardAlignment();
            if (toSecond) fielders = RunnerAlignment.Adjust(fielders, true, false, 0, DefensiveTactics.Default, new TacticsCoefficients());   // 併殺態勢＝深い所へ下がりながら滑る
            int found = 0; float side = leftHanded ? 1f : -1f;   // 右投げは三塁側、左投げは一塁側が逆シングル
            for (double ev = 28; ev <= 46 && found < max; ev += 1)
            for (double bearing = downTheLine ? 42 : toSecond ? 13 : 17; bearing <= (downTheLine ? 44.9 : 32) && found < max; bearing += 0.05)
            {
                var ball = new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = -4, BearingDeg = bearing * side };
                var play = FieldingResolver.ResolveDetailed(ball, Field, new Aerodynamics(), BatterAttributes.LeagueAverage, fielders, coeff, new Xoshiro256Random(1));
                if (play.IsFly || play.ReachLeftM is not { } left || left < from || left > to) continue;
                found++;
                var tl = TimelineBuilder.BuildBattedBall(play, fielders, Field, null, toSecond, TimelineBuilder.DescribeResult(play));
                if (toSecond) tl = TimelineBuilder.AppendDoublePlayThrows(tl, play, Field, tl.Runners.First(r => r.Label == "打").T1);
                yield return (PlayTimelineAdapter.ToPlaybackPlay(tl), (float)left);
            }
        }

        private static DuelStageRig NewRig(bool leftHanded)
        {
            var rig = new DuelStageRig();
            if (!rig.Available) { rig.Dispose(); Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            rig.EnsureSize(64, 48);
            for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            if (leftHanded) rig.SetFielderHandedness(new[] { FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.Shortstop, FieldPosition.ThirdBase });
            return rig;
        }

        // 余り・逆シングルの側への速さ・捕って投げるまで・球の高さ・投げる向き（負＝来た方へ）・送球の距離・二塁へか
        [TestCase(0.3f, 5f, 0.9f, 0.1f, -0.8f, 35f, false, ExpectedResult = true)]
        [TestCase(0.9f, 5f, 0.9f, 0.1f, -0.8f, 35f, false, ExpectedResult = false, TestName = "普通に走って捕れる打球では滑らない")]
        [TestCase(0.6f, 5f, 0.6f, 0.1f, -0.8f, 12f, true, ExpectedResult = true, TestName = "二塁へ送る場面は少し緩める")]
        [TestCase(0.3f, 1f, 0.9f, 0.1f, -0.8f, 35f, false, ExpectedResult = false, TestName = "横へ走っていなければ滑らない")]
        [TestCase(0.3f, 5f, 0.5f, 0.1f, -0.8f, 35f, false, ExpectedResult = false, TestName = "起き上がって投げる間が無ければ滑らない")]
        [TestCase(0.3f, 5f, 0.9f, 0.9f, -0.8f, 35f, false, ExpectedResult = false, TestName = "高い球では滑らない")]
        [TestCase(0.3f, 5f, 0.9f, 0.1f, 0.7f, 35f, false, ExpectedResult = false, TestName = "進む先へ強く投げる場面では滑らない")]
        public bool Fits(float left, float lateral, float hold, float height, float back, float dist, bool second)
            => DuelStageRig.SlideStopFits(left, lateral, hold, height, back, dist, second);

        // ほぼ真後ろへ投げるときも、背中側でなく本塁側を通って回る（角度・本塁側の符号 → 回す角度）
        [TestCase(120f, 1f, 120f)]
        [TestCase(-170f, 1f, 190f)]
        [TestCase(170f, -1f, -190f)]
        [TestCase(-60f, 1f, -60f)]
        public void Turn_GoesThroughTheHomeSide(float turn, float homeSign, float expected)
            => Assert.That(DuelStageRig.SlideTurnViaHome(turn, homeSign), Is.EqualTo(expected).Within(1e-3f));

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void Catch_KeepsEyesOnTheBall_AndTakesItFromThePalmSide(bool leftHanded, bool toSecond)
        {
            using var rig = NewRig(leftHanded); int n = 0;
            foreach (var (play, left) in Grounders(0f, 0.45f, 900, leftHanded, toSecond))
            {
                if (n >= 4) break;
                rig.BeginFieldPlay(play, 0f);
                if (!rig.SlideStopForTest(out var who, out float tc, out float tr, out var result) || rig.IsDiveForTest) continue;   // グラブの側は横っ飛び（InfieldDiveViewTests）
                Assert.That(result, Is.EqualTo(DuelStageRig.SlideResult.Catch));
                string id = $"{who} 余り{left:F2}m"; const float dt = 1f / 60f; float glove = float.MaxValue, hips = float.MaxValue, around = 0f; Vector3 foot = default, last = default; bool planted = false;
                for (float t = Mathf.Max(0f, tc - 0.6f); t < tr - 0.02f; t += dt)
                {
                    rig.Tick(dt); rig.SetFieldTime(t); var p = rig.SlideStopPoseForTest(); float u = t - tc; string at = $"{id} 捕る{u:+0.00;-0.00}秒";
                    if (u > -0.45f && u < -0.02f) { Assert.That(p.FaceOffDeg, Is.LessThan(20f), at + ": 球から目を切っている"); Assert.That(p.HeadRollDeg, Is.LessThan(20f), at + ": 頭が横へかしいでいる"); }
                    if (Mathf.Abs(u) <= dt) { glove = Mathf.Min(glove, Vector3.Distance(p.Mitt, p.Ball)); hips = Mathf.Min(hips, p.Hips.y); }
                    if (u > 0.06f && u < (tr - tc) * 0.6f) Assert.That(p.BallPocketM, Is.GreaterThan(0f), at + ": 球がグラブの甲の側へ出ている");
                    if (u > 0.10f && p.HandToMittM < 0.20f) Assert.That(p.HandPocketM, Is.GreaterThan(0f), at + ": 投げる手がグラブの甲を突き抜けている");
                    if (u > 0.30f) { if (last != default) around += new Vector2(p.Hips.x - last.x, p.Hips.z - last.z).magnitude; last = p.Hips; }
                    if (u > 0.40f && t < tr - 0.25f)
                    {
                        if (!planted) { planted = true; foot = p.FrontFoot; }
                        Assert.That(new Vector2(p.FrontFoot.x - foot.x, p.FrontFoot.z - foot.z).magnitude, Is.LessThan(0.15f), at + ": 立ち上がる足が滑っている");
                    }
                }
                Assert.That(glove, Is.LessThan(0.15f), id + ": 捕る瞬間に、グラブが球の所に無い");
                Assert.That(hips, Is.LessThan(0.45f), id + ": 滑っていない（腰が高い）");
                Assert.That(around, Is.LessThan(1.3f), id + ": 立ち上がる間に、体が軸足のまわりを遠回りしている");
                n++;
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(2), $"確かめた場面が {n} 件しかない（探す条件が外れている）");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Miss_BallGoesJustPastTheGlove(bool leftHanded)
        {
            using var rig = NewRig(leftHanded); int n = 0;
            foreach (var (play, left) in Grounders(-0.24f, -0.001f, 900, leftHanded))
            {
                if (n >= 4) break;
                rig.BeginFieldPlay(play, 0f);
                if (!rig.SlideStopForTest(out var who, out float tc, out _, out var result) || rig.IsDiveForTest) continue;
                Assert.That(result, Is.EqualTo(DuelStageRig.SlideResult.Miss), $"{who} 余り{left:F2}m: 抜けた打球を捕っている");
                float near = float.MaxValue; const float dt = 1f / 60f;
                for (float t = Mathf.Max(0f, tc - 0.6f); t < tc + 0.4f; t += dt)
                {
                    rig.Tick(dt); rig.SetFieldTime(t); var p = rig.SlideStopPoseForTest(); near = Mathf.Min(near, Vector3.Distance(p.Mitt, p.Ball));
                }
                Assert.That(near, Is.InRange(0.10f, 0.60f), $"{who} 余り{left:F2}m: 球がグラブのすぐ先を通っていない");
                n++;
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(2), $"確かめた場面が {n} 件しかない（探す条件が外れている）");
        }

        /// <summary>
        /// 三塁線（左投げの一塁手なら一塁線）を抜けるゴロにも滑り込む（issue #3665）。判定の守備範囲は線の側だけ縮めてあるので、
        /// 「あと0.25m以内」を超えて届かなかった打球でも、体は球のすぐそばまで行く。棒立ちで見送ると、取りに行っていないように見える。
        /// </summary>
        [TestCase(false, FieldPosition.ThirdBase)]
        [TestCase(true, FieldPosition.FirstBase)]
        public void Miss_DownTheLine_SlidesEvenWhenTheJudgedReachIsFarShort(bool leftHanded, FieldPosition corner)
        {
            using var rig = NewRig(leftHanded); int n = 0;
            foreach (var (play, left) in Grounders(-1.6f, -0.3f, 900, leftHanded, downTheLine: true))
            {
                if (n >= 4) break;
                rig.BeginFieldPlay(play, 0f);
                if (!rig.SlideStopForTest(out var who, out float tc, out _, out var result) || rig.IsDiveForTest) continue;
                Assert.That((who, result), Is.EqualTo((corner, DuelStageRig.SlideResult.Miss)));
                float near = float.MaxValue; const float dt = 1f / 60f;
                for (float t = Mathf.Max(0f, tc - 0.6f); t < tc + 0.4f; t += dt)
                {
                    rig.Tick(dt); rig.SetFieldTime(t); var p = rig.SlideStopPoseForTest(); near = Mathf.Min(near, Vector3.Distance(p.Mitt, p.Ball));
                }
                Assert.That(near, Is.InRange(0.10f, 0.60f), $"{who} 足りない{-left:F2}m: 球がグラブのすぐ先を通っていない");
                n++;
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(2), $"確かめた場面が {n} 件しかない（探す条件が外れている）");
        }

        [Test]
        public void EasyBalls_AreNotSlidFor()
        {
            using var rig = NewRig(false); int n = 0;
            foreach (var (play, left) in Grounders(1.2f, 4.0f, 8, false))
            {
                rig.BeginFieldPlay(play, 0f); n++;
                Assert.That(rig.SlideStopForTest(out var who, out _, out _, out _), Is.False, $"{who} 余り{left:F2}m: 滑らなくても捕れる打球で滑っている");
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(4));
        }
    }
}
