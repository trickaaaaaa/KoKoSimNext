using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>内野手の横っ飛びの絵（design-18・2027-01-02 オーナー依頼）。遠い一塁へは起き上がって投げ、二塁手とまれな強肩だけがひざ立ちで投げる。</summary>
    public class InfieldDiveViewTests
    {
        private static readonly FieldGeometry Field = new FieldGeometry();

        private static PlaybackPlay Play(double ev, double bearing, double? arm = null)
        {
            var coeff = new FieldingCoefficients { ErrorBaseProb = 0, ThrowErrorBaseProb = 0, IrregularBounceProb = 0 };
            IReadOnlyList<Fielder> fielders = Field.StandardAlignment();
            if (arm is { } a) fielders = fielders.Select(f => f with { Attributes = f.Attributes with { ArmStrength = (int)a } }).ToList();
            var ball = new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = -4, BearingDeg = bearing };
            var play = FieldingResolver.ResolveDetailed(ball, Field, new Aerodynamics(), BatterAttributes.LeagueAverage, fielders, coeff, new Xoshiro256Random(1));
            return PlayTimelineAdapter.ToPlaybackPlay(TimelineBuilder.BuildBattedBall(play, fielders, Field, null, false, TimelineBuilder.DescribeResult(play)));
        }

        private static DuelStageRig NewRig(bool leftHanded = false)
        {
            var rig = new DuelStageRig();
            if (!rig.Available) { rig.Dispose(); Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            rig.EnsureSize(64, 48);
            for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            if (leftHanded) rig.SetFielderHandedness(new[] { FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.Shortstop, FieldPosition.ThirdBase });
            return rig;
        }

        /// <summary>捕る時刻の前後を試合と同じ刻みで進め、毎コマの姿を渡す。</summary>
        private static void Run(DuelStageRig rig, float from, float to, System.Action<float, DuelStageRig.SlideStopPose> each)
        {
            const float dt = 1f / 60f;
            for (float t = Mathf.Max(0f, from); t < to; t += dt) { rig.Tick(dt); rig.SetFieldTime(t); each(t, rig.SlideStopPoseForTest()); }
        }

        // 三塁手・遊撃手は立って投げる。二塁手と、肩がまれに強い三塁手は、ひざ立ちのまま投げる。
        [TestCase(42, -29.2, null, FieldPosition.ThirdBase, true)]
        [TestCase(42, -8.8, null, FieldPosition.Shortstop, true)]
        [TestCase(42, 24.8, null, FieldPosition.SecondBase, false)]
        [TestCase(42, -29.2, 106.0, FieldPosition.ThirdBase, false)]
        public void Catch_LiesFlat_ThenThrowsStandingOrFromTheKnee(double ev, double bearing, double? arm, FieldPosition who, bool standing)
        {
            using var rig = NewRig(); rig.BeginFieldPlay(Play(ev, bearing, arm), 0f);
            Assert.IsTrue(rig.SlideStopForTest(out var by, out float tc, out float tr, out var result) && rig.IsDiveForTest, "横っ飛びが出ない");
            Assert.AreEqual((who, DuelStageRig.SlideResult.Catch), (by, result));
            float glove = float.MaxValue, lying = float.MaxValue, release = 0f, step = 0f; Vector3 last = default;
            Run(rig, tc - 0.7f, tr + 0.02f, (t, p) =>
            {
                float u = t - tc; if (Mathf.Abs(u) < 0.05f) glove = Mathf.Min(glove, Vector3.Distance(p.Mitt, p.Ball)); if (u > 0f && u < 0.2f) lying = Mathf.Min(lying, p.Hips.y);
                release = p.Hips.y; if (u > 0.3f && last != default) step = Mathf.Max(step, (p.Hips - last).magnitude); last = p.Hips;
                if (u > -0.3f) Assert.That(p.LowestM, Is.GreaterThan(-0.08f), $"{who} 捕る{u:+0.00;-0.00}秒: 体が地面へ沈んでいる");
            });
            Assert.That(glove, Is.LessThan(0.20f), "捕る瞬間に、グラブが球の所に無い");
            Assert.That(lying, Is.LessThan(0.22f), "腹ばいになっていない");
            if (standing) Assert.That(release, Is.GreaterThan(0.60f), "立ち上がらずに、遠い一塁へ投げている"); else Assert.That(release, Is.LessThan(0.48f), "ひざ立ちで投げていない");
            Assert.That(step, Is.LessThan(0.09f), "起き上がる間に、腰が1コマで跳んでいる");
        }

        // 持ち替え: 投げる手がグラブの中へ球を取りに行く。両手が離れたまま球だけが渡ると、球が自分で手へ動いて見える（2027-01-02 オーナー指摘）。
        [TestCase(42, -29.2, null, FieldPosition.ThirdBase)]
        [TestCase(42, -8.8, null, FieldPosition.Shortstop)]
        [TestCase(42, 24.8, null, FieldPosition.SecondBase)]
        [TestCase(42, -29.2, 106.0, FieldPosition.ThirdBase)]
        public void Catch_BallGoesToTheThrowingHand_OnlyWhileTheHandIsInTheGlove(double ev, double bearing, double? arm, FieldPosition who)
        {
            using var rig = NewRig(); rig.BeginFieldPlay(Play(ev, bearing, arm), 0f);
            Assert.IsTrue(rig.SlideStopForTest(out var by, out float tc, out float tr, out _) && rig.IsDiveForTest && by == who, "横っ飛びが出ない");
            float moved = float.NaN; bool inHand = false;
            Run(rig, tc - 0.3f, tr - 0.03f, (t, p) =>
            {
                float u = t - tc; if (u < 0.05f) return; float pocket = Vector3.Distance(p.Ball, p.Pocket), hand = Vector3.Distance(p.Ball, p.Hand), apart = Vector3.Distance(p.Pocket, p.Hand);
                Assert.That(Mathf.Min(pocket, hand), Is.LessThan(0.03f), $"{who} 捕って{u:0.00}秒: 球が、グラブにも手にも入っていない");
                if (float.IsNaN(moved) && pocket > 0.005f) moved = u;
                if (!float.IsNaN(moved) && !inHand) Assert.That(apart, Is.LessThan(0.06f), $"{who} 捕って{u:0.00}秒: 手がグラブから離れているのに、球が手へ動いている");
                inHand |= hand < 0.005f;
            });
            Assert.IsTrue(inHand, "投げる前に、球が手へ渡っていない");
        }

        // 届かない場面: 球はグラブのすぐ先を抜ける。打った瞬間に飛び始めない（反応して走り出す時刻より前は、構えたまま）。
        [TestCase(42, 44.4, false, FieldPosition.FirstBase)]
        [TestCase(38, 6.4, true, FieldPosition.SecondBase)]
        public void Miss_BallGoesJustPastTheGlove_AndHeDoesNotMoveBeforeHeReacts(double ev, double bearing, bool leftHanded, FieldPosition who)
        {
            using var rig = NewRig(leftHanded); var play = Play(ev, bearing); rig.BeginFieldPlay(play, 0f);
            Assert.IsTrue(rig.SlideStopForTest(out var by, out float tc, out _, out var result) && rig.IsDiveForTest, "横っ飛びが出ない");
            Assert.AreEqual((who, DuelStageRig.SlideResult.Miss), (by, result));
            float start = (float)play.Moves[who][0].T0, near = float.MaxValue, lying = float.MaxValue; Vector3 stood = default;
            Run(rig, start - 0.15f, tc + 0.5f, (t, p) =>
            {
                if (stood == default) stood = p.Hips; if (t < start - 0.02f) Assert.That(Vector3.Distance(stood, p.Hips), Is.LessThan(0.06f), "反応する前に動いている");
                near = Mathf.Min(near, Vector3.Distance(p.Mitt, p.Ball)); if (t > tc) lying = Mathf.Min(lying, p.Hips.y);
            });
            Assert.That(near, Is.InRange(0.10f, 0.70f), "球がグラブのすぐ先を通っていない"); Assert.That(lying, Is.LessThan(0.22f), "腹ばいになっていない");
        }

        // 起き上がる時間を足した打球は、必ず横っ飛びで見せる（ふつうに捕って持ったまま・握り直しに見せない）。
        [Test]
        public void EveryFarThrowAfterADive_IsShownAsADive()
        {
            using var rig = NewRig(); int n = 0; var bad = new List<string>();
            for (ulong g = 1; g <= 60 || (n < 4 && g <= 240); g++)   // 場面の数は試合の並びしだい＝足りなければ4つ見つかるまで探す
            {
                var rng = new Xoshiro256Random(g);
                var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), new GameContext { CaptureTimelines = true, CapturePitches = true }, g);
                while (prog.Advance())
                {
                    var play = prog.Current?.Play; if (play?.Ball == null || play.Ball.Count == 0 || play.Dive != InfieldDive.GetUp) continue;
                    var e = prog.PlayLog[prog.PlayLog.Count - 1]; if (e.BaseFirstBefore || e.BaseSecondBefore || e.BaseThirdBefore || e.ErrorKind != null) continue;   // 走者がいると二塁などへ投げることがある
                    n++; rig.BeginFieldPlay(play, 0f); if (!rig.SlideStopForTest(out _, out _, out _, out _) || !rig.IsDiveForTest) bad.Add($"試合{g} {e.FieldedBy} {e.Result}"); rig.EndFieldPlay();
                }
            }
            Assert.That(n, Is.GreaterThanOrEqualTo(4), "前提: 場面がある"); Assert.IsEmpty(bad, string.Join(" / ", bad));
        }
    }
}
