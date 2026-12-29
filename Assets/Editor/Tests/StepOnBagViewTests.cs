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
    /// 二塁へ走ってきた内野手が、走り抜けながらゴロをすくい、そのまま自分でベースを踏む守備ビュー（design-18 §4.5-㊴）。
    /// 止まって捕る収録に戻ると、体だけが進んで足が地面を滑る。顔が球から離れると「目を切っている」ように見える（オーナー指摘 2026-12-29）。
    /// </summary>
    public class StepOnBagViewTests
    {
        private static readonly FieldGeometry Field = new FieldGeometry();

        /// <summary>engine で解いた「二塁手・遊撃手が二塁へ走りながら捕り、自分で踏む」の再生データ。</summary>
        private static IEnumerable<PlaybackPlay> Plays(FieldPosition who, int max)
        {
            var coeff = new FieldingCoefficients { ErrorBaseProb = 0, ThrowErrorBaseProb = 0, IrregularBounceProb = 0 };
            var fielders = Field.StandardAlignment();
            float side = who == FieldPosition.SecondBase ? 1f : -1f;
            int found = 0;
            for (double ev = 24; ev <= 38 && found < max; ev += 2)
            for (double bearing = 2; bearing <= 7 && found < max; bearing += 1)
            {
                var ball = new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = -4, BearingDeg = bearing * side };
                var play = FieldingResolver.ResolveDetailed(ball, Field, new Aerodynamics(), BatterAttributes.LeagueAverage, fielders, coeff, new Xoshiro256Random(1));
                if (play.FielderRole != who || play.Result != BattedBallResult.Out || play.IsFly) continue;
                var tl = TimelineBuilder.BuildBattedBall(play, fielders, Field, null, true, TimelineBuilder.DescribeResult(play));
                tl = TimelineBuilder.AppendSelfForceDoublePlayThrows(tl, play, Field, tl.Runners.First(r => r.Label == "打").T1, targetBase: 2);
                if (!tl.Moves.Any(m => m.Role == who && m.Profile == MoveProfile.RunOut)) continue;   // 走り抜けない（止まって捕る）場面
                found++;
                yield return PlayTimelineAdapter.ToPlaybackPlay(tl);
            }
        }

        [TestCase(FieldPosition.SecondBase, false)]
        [TestCase(FieldPosition.Shortstop, false)]
        [TestCase(FieldPosition.SecondBase, true)]
        [TestCase(FieldPosition.Shortstop, true)]
        public void ScoopsOnTheRun_WatchingTheBall_AndRunsThroughTheBag(FieldPosition who, bool leftHanded)
        {
            int n = 0;
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.EnsureSize(64, 48);
            for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            if (leftHanded) rig.SetFielderHandedness(new[] { who });
            foreach (var play in Plays(who, 4))
            {
                rig.BeginFieldPlay(play, 0f);
                Assert.That(rig.StepOnBagForTest(out var w, out float tc, out float tBag, out float ballH), Is.True, "前提: 走り抜けて踏む予定が立っていない");
                Assert.That(w, Is.EqualTo(who));
                // 遊撃手は、踏む少し前から投げる収録に入る（踏みながら投げる・§4.5-㊶）。走りの収録を見るのはそこまで
                float until = rig.StepThrowForTest(out _, out float tFire, out _, out _) ? tFire : tBag;
                float glove = float.MaxValue, low = float.MaxValue; Vector3 prev = default; bool has = false;
                const float dt = 1f / 60f;
                for (float t = Mathf.Max(0f, tc - 0.7f); t < until; t += dt)
                {
                    rig.Tick(dt);
                    rig.SetFieldTime(t);
                    var p = rig.StepOnBagPoseForTest(t);
                    string at = $"{who} 捕る{t - tc:+0.00;-0.00}秒";
                    if (t > tc - 0.30f)
                    {
                        Assert.That(p.Clip, Does.Contain("Movement"), at + ": 走りの収録でなくなった（足が地面を滑る）");
                        if (has) Assert.That(new Vector2(p.Hips.x - prev.x, p.Hips.z - prev.z).magnitude / dt, Is.LessThan(14f), at + ": 体が跳んだ");
                        prev = p.Hips; has = true;
                    }
                    if (t > tc - 0.50f && t < tc - 0.03f) Assert.That(p.FaceOffDeg, Is.LessThan(35f), at + ": 球から目を切っている");
                    if (Mathf.Abs(t - tc) <= dt) glove = Mathf.Min(glove, p.GloveBallM);
                    if (Mathf.Abs(t - tc) <= 0.05f) low = Mathf.Min(low, p.HipsRatio);
                }
                Assert.That(glove, Is.LessThan(0.25f), $"{who} 捕る瞬間に、グラブが球の所に無い");
                if (ballH < 0.25f) Assert.That(low, Is.LessThan(0.80f), $"{who} 地面の球を、腰を落とさずに捕っている");
                n++;
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(2), $"確かめた場面が {n} 件しかない（探す条件が外れている）");
        }
    }
}
