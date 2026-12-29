using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 6-6-3 の遊撃手が、二塁を踏みながらそのまま一塁へ投げる守備ビュー（design-18 §4.5-㊶）。
    /// 踏んだ足がベースから離れると「踏んでから、止まって投げる」絵に戻る（オーナー指摘 2026-12-29「遅く感じる」）。
    /// 姿勢は毎秒30回・位置は描画ごとに進むので、ずれは毎秒60枚で見ないと出ない。
    /// </summary>
    public class StepThrowViewTests
    {
        private static readonly FieldGeometry Field = new FieldGeometry();
        private static readonly Vector2 Bag = new Vector2(0f, 38.8f);
        /// <summary>描かれているベースの中心から角まで[m]（1辺0.56m・45度回して置いてある）と、靴の幅の余裕。</summary>
        private const float BagReachM = 0.396f + 0.05f;

        /// <summary>engine で解いた「自分で二塁を踏んで一塁へ投げる」の再生データ（走りながら捕る・止まって捕るの両方）。</summary>
        private static IEnumerable<PlaybackPlay> Plays(FieldPosition who, int max)
        {
            var coeff = new FieldingCoefficients { ErrorBaseProb = 0, ThrowErrorBaseProb = 0, IrregularBounceProb = 0 };
            var fielders = Field.StandardAlignment();
            float side = who == FieldPosition.SecondBase ? 1f : -1f;
            int found = 0;
            for (double ev = 24; ev <= 40 && found < max; ev += 4)
            for (double bearing = 1; bearing <= 7 && found < max; bearing += 2)
            {
                var ball = new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = -4, BearingDeg = bearing * side };
                var play = FieldingResolver.ResolveDetailed(ball, Field, new Aerodynamics(), BatterAttributes.LeagueAverage, fielders, coeff, new Xoshiro256Random(1));
                if (play.FielderRole != who || play.Result != BattedBallResult.Out || play.IsFly) continue;
                // 自分で踏むのが選ばれる近さだけ（遠いと、投げる時間が打者の到達に合わせて詰まる）
                if (play.FieldedX is not { } x || play.FieldedZ is not { } z || new Vector2((float)x, (float)z - Bag.y).magnitude > 4f) continue;
                var tl = TimelineBuilder.BuildBattedBall(play, fielders, Field, null, true, TimelineBuilder.DescribeResult(play));
                tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(tl, play, Field, tl.Runners.First(r => r.Label == "打").T1, targetBase: 2);
                found++;
                yield return PlayTimelineAdapter.ToPlaybackPlay(tl);
            }
        }

        private static DuelStageRig NewRig()
        {
            var rig = new DuelStageRig();
            if (!rig.Available) { rig.Dispose(); Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            rig.EnsureSize(64, 48);
            for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            return rig;
        }

        private static Vector2 Xz(Vector3 v) => new Vector2(v.x, v.z);

        [TestCase(false)]
        [TestCase(true)]
        public void Shortstop_StepsOnTheBag_AndThrowsOffThatFoot(bool leftHanded)
        {
            int n = 0;
            using var rig = NewRig();
            if (leftHanded) rig.SetFielderHandedness(new[] { FieldPosition.Shortstop });
            foreach (var play in Plays(FieldPosition.Shortstop, 5))
            {
                rig.BeginFieldPlay(play, 0f);
                Assert.That(rig.StepThrowForTest(out var who, out _, out float tStep, out float tRelease), Is.True, $"前提: {n}件目に、踏みながら投げる予定が立っていない（{string.Join("／", play.Ball.OfType<EndpointBallSegment>().Select(b => $"{b.Kind} {b.FromRole}→{b.ToRole} {b.T0:F2}-{b.T1:F2} 着({b.At(b.T1 - b.T0).X:F1},{b.At(b.T1 - b.T0).Y:F1})"))}）");
                Assert.That(who, Is.EqualTo(FieldPosition.Shortstop));
                Assert.That(tRelease - tStep, Is.InRange(0.3f, 0.6f), "前提: 踏んでから投げるまでの秒");
                Vector3 pivot = default, stride = default, h1 = default, h2 = default; bool stepped = false, strode = false; int k = 0; float handGap = -1f;
                const float dt = 1f / 60f;
                for (float t = Mathf.Max(0f, tStep - 0.5f); t < tRelease + 0.6f; t += dt)
                {
                    rig.Tick(dt);
                    rig.SetFieldTime(t);
                    var p = rig.StepThrowPoseForTest();
                    string at = $"{n}件目・踏む{t - tStep:+0.00;-0.00}秒";
                    if (t >= tStep && !stepped)
                    {
                        stepped = true; pivot = p.PivotToe;
                        var d = Xz(p.PivotToe) - Bag;
                        Assert.That(Mathf.Abs(d.x) + Mathf.Abs(d.y), Is.LessThan(BagReachM), at + ": 軸足がベースの上に無い");
                    }
                    // 踏んでから、反対の足が着くまで（放すまでの約7割）: 軸足は動かない・ベースの上面にある
                    if (stepped && t < tStep + 0.68f * (tRelease - tStep))
                    {
                        Assert.That((Xz(p.PivotToe) - Xz(pivot)).magnitude, Is.LessThan(0.07f), at + ": 踏んだ足がベースの上で滑った");
                        Assert.That(p.PivotToe.y, Is.InRange(0.06f, 0.13f), at + ": 踏んだ足がベースに沈んだ・浮いた");
                    }
                    // 踏み出した足は、着いてから投げ終わりまで動かない
                    if (t > tRelease - 0.10f && t < tRelease + 0.45f)
                    {
                        if (!strode) { strode = true; stride = p.StrideToe; }
                        Assert.That((Xz(p.StrideToe) - Xz(stride)).magnitude, Is.LessThan(0.02f), at + ": 踏み出した足が滑った");
                    }
                    if (t >= tStep && t < tRelease + 0.35f) Assert.That(p.FaceOffDeg, Is.LessThan(25f), at + ": 顔が一塁を向いていない");
                    if (k >= 2 && t > tStep - 0.2f) Assert.That((p.Hips - 2f * h1 + h2).magnitude, Is.LessThan(0.18f), at + ": 腰が震えた・跳んだ");
                    h2 = h1; h1 = p.Hips; k++;
                    if (t < tRelease - dt) handGap = (p.Ball - p.Hand).magnitude;
                }
                Assert.That(handGap, Is.InRange(0f, 0.10f), "放す直前の球が、投げる手に無い");
                n++;
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(3), $"確かめた場面が {n} 件しかない（探す条件が外れている）");
        }

        [Test]
        public void SecondBaseman_StillStopsAndThrows()
        {
            // 二塁手は一塁と逆の向きへ走ってくる＝この動きは使わない（踏んでから放すまでも 0.70秒のまま）
            using var rig = NewRig();
            int n = 0;
            foreach (var play in Plays(FieldPosition.SecondBase, 2))
            {
                rig.BeginFieldPlay(play, 0f);
                Assert.That(rig.StepThrowForTest(out _, out _, out _, out _), Is.False);
                n++;
            }
            Assert.That(n, Is.GreaterThan(0), "前提: 二塁手が自分で踏む場面が無い");
        }
    }
}
