using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 外野手が走りながら捕るフライ（オーナー指摘 2027-01-02「歩数に対して進みが大きくて滑って見える」「目の先じゃなくて取りにくい姿勢で取っている」）。
    /// 足は走りの歩数のまま・グラブは走る先・顔はグラブの方、を実際の試合の打球で見る。
    /// </summary>
    public class RunningFlyViewTests
    {
        private const float Dt = 1f / 60f;
        private const int Games = 16;

        private static List<PlaybackPlay> _plays;
        private static List<PlaybackPlay> Plays()
        {
            if (_plays != null) return _plays; _plays = new List<PlaybackPlay>();
            for (ulong g = 1; g <= Games; g++)
            {
                var rng = new Xoshiro256Random(g); var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), new GameContext { CaptureTimelines = true }, g);
                while (prog.Advance()) if (prog.Current?.Play is { } play && play.Ball != null && play.Ball.Count > 0) _plays.Add(play);
            }
            return _plays;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FeetKeepRunning_AndHeCatchesItAheadOfHisEyes(bool left)
        {
            using var rig = new DuelStageRig(); rig.EnsureSize(64, 48); for (int i = 0; i < 4; i++) rig.Tick(1f / 30f);
            rig.SetFielderHandedness(left ? new[] { FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField } : null);
            int n = 0, front = 0;
            foreach (var play in Plays())
            {
                rig.BeginFieldPlay(play, 0f);
                if (!rig.RunningFlyForTest(out var who, out float tc)) { rig.EndFieldPlay(); continue; }
                n++; string at = $"{who} 捕る{tc:F2}秒"; float slid = 0f, went = 0f; int stood = 0, steps = 0; float ahead = 0f, faceOff = 0f, gap = 99f; bool has = false; Vector3 pl = default, pr = default, ph = default; float pose = 0f;
                for (float t = Mathf.Max(0f, tc - 1.5f); t < tc + 0.3f; t += Dt)
                {
                    rig.Tick(Dt); rig.SetFieldTime(t); var p = rig.RunningFlyPoseForTest(); float u = t - tc;
                    if (u > -0.6f && Mathf.Floor(t * 12f) > pose)   // ポーズは1秒12コマ
                    {
                        if (has)
                        {
                            float l = new Vector2(p.LeftFoot.x - pl.x, p.LeftFoot.z - pl.z).magnitude, r = new Vector2(p.RightFoot.x - pr.x, p.RightFoot.z - pr.z).magnitude;
                            bool lg = Mathf.Max(p.LeftFoot.y, pl.y) < 0.22f, rg = Mathf.Max(p.RightFoot.y, pr.y) < 0.22f;
                            if (lg || rg) { slid += Mathf.Min(lg ? l : 99f, rg ? r : 99f); stood++; }
                            went += new Vector2(p.Hips.x - ph.x, p.Hips.z - ph.z).magnitude; steps++;
                        }
                        has = true; pl = p.LeftFoot; pr = p.RightFoot; ph = p.Hips; pose = Mathf.Floor(t * 12f);
                    }
                    if (Mathf.Abs(u) < 0.02f) { ahead = Mathf.Max(ahead, p.AheadM); faceOff = Mathf.Max(faceOff, p.FaceOffDeg); }
                    if (u >= 0f && u < 0.05f) gap = Mathf.Min(gap, Vector3.Distance(p.Glove, rig.BallLocalPointForTest()));
                }
                rig.EndFieldPlay();
                if (PlaybackEvaluator.FielderAt(play, who, tc).Pos.Y < PlaybackEvaluator.FielderAt(play, who, tc - 1f).Pos.Y) front++;
                Assert.That(slid / Mathf.Max(1, stood), Is.LessThan(0.82f * went / Mathf.Max(1, steps))   /* ふつうの走りで0.45〜0.77・滑っていたときは1.0前後 */, at + ": 着いている足が、体と一緒に流れている");
                Assert.That(ahead, Is.GreaterThan(0.28f), at + ": 走る先で捕っていない");
                Assert.That(faceOff, Is.LessThan(40f), at + ": 顔がグラブを向いていない");
                Assert.That(gap, Is.LessThan(0.3f), at + ": 捕る瞬間に球がグラブに無い");
            }
            Assert.That(n / (float)Games, Is.InRange(1.5f, 8f), "1試合の回数"); Assert.That(front, Is.GreaterThan(3), "前提: 前へ走って捕る打球がある");
        }
    }
}
