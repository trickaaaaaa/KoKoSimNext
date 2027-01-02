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

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 外野手がフェンス際で落とした球の絵（issue #3664）。球はフェンスに当たって戻り、外野手はそれを1回だけ拾う。
    /// 当たった瞬間を「拾った」と数えると、球がまだ宙にあるうちに空振りのしゃがみが入る。
    /// </summary>
    public class WallSpillViewTests
    {
        private static readonly FieldGeometry Field = new FieldGeometry();

        /// <summary>フェンス際で落として、球がフェンスに当たるプレーを探す（打球の強さと角度を総当たり）。</summary>
        private static PlaybackPlay FindSpill(out FieldPosition who)
        {
            var coeff = new FieldingCoefficients { FlyErrorBaseProb = 1, ErrorMaxProb = 1, FlyErrorRoutineMarginSeconds = 99, IrregularBounceProb = 0 };
            var fielders = Field.StandardAlignment();
            for (double ev = 38; ev <= 48; ev += 1)
                for (double la = 34; la <= 58; la += 3)
                    for (double b = -30; b <= 30; b += 10)
                    for (ulong seed = 1; seed <= 6; seed++)
                    {
                        var ball = new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = la, BearingDeg = b, BackspinRpm = 2000 };
                        var p = FieldingResolver.ResolveDetailed(ball, Field, new Aerodynamics(), BatterAttributes.LeagueAverage, fielders, coeff, new Xoshiro256Random(seed));
                        if (p.Result != BattedBallResult.Error || p.FielderRole is not { } role) continue;
                        var tl = TimelineBuilder.BuildBattedBall(p, fielders, Field, null, false, TimelineBuilder.DescribeResult(p));
                        if (tl.SpillWallAt == null) continue;
                        who = role; return PlayTimelineAdapter.ToPlaybackPlay(tl);
                    }
            who = default; return null;
        }

        [Test]
        public void DroppedAtTheWall_HePicksTheBallUpOnce_AfterItComesBack()
        {
            var play = FindSpill(out var who); Assert.NotNull(play, "前提: 球がフェンスに当たる落球がある");
            using var rig = new DuelStageRig(); if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            rig.BuildFieldCatchPlanForTest(play);
            float wall = (float)play.SpillWallAt.Value;
            var after = rig.FieldCatchPlanForCapture().Split(' ').Where(x => x.StartsWith(who + ":"))
                .Select(x => float.Parse(x.Split('@')[1], System.Globalization.CultureInfo.InvariantCulture)).Where(t => t > wall - 0.3f).ToArray();
            Assert.AreEqual(1, after.Length, "拾う動きが1回でない: " + rig.FieldCatchPlanForCapture() + " 壁 " + wall);
            Assert.Greater(after[0], wall + 0.05f, "壁に当たった瞬間に拾っている");
        }
    }
}
