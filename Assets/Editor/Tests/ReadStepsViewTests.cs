using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 弱いゴロの行方を読む間も、内野手が細かく動き出している絵（オーナー指摘 2027-01-02「反応遅く見えちゃうね」）。
    /// 前は、打ってから約0.8秒のあいだ構えたまま動かなかった。素体・収録が無い端末ではリグが組めないので Ignore する。
    /// </summary>
    public class ReadStepsViewTests
    {
        private const float Dt = 1f / 60f;
        private DuelStageRig _rig;

        [SetUp]
        public void Build()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(64, 48); for (int i = 0; i < 24; i++) _rig.Tick(1f / DuelStageRig.PoseFps);
        }

        [TearDown]
        public void DisposeRig() { DuelStageRig.ReadStepsOff = false; _rig?.Dispose(); _rig = null; }

        [TestCase("soft-grounder-routine-lab", FieldPosition.Shortstop)]
        [TestCase("soft-grounder-deep-lab", FieldPosition.Shortstop)]
        [TestCase("soft-grounder-deep-lab", FieldPosition.ThirdBase)]
        [TestCase("soft-grounder-hole-lab", FieldPosition.ThirdBase)]
        [TestCase("soft-grounder-middle-lab", FieldPosition.Shortstop)]
        public void HeIsMovingWhileHeReadsTheBall(string id, FieldPosition who)
        {
            var play = StealSlideViewTests.SlidePlay(id); float contact = (float)play.Ball[0].T1; Assert.That(play.SoftReadSeconds, Is.GreaterThan(0.2), "前提: 一歩目が遅れる打球");
            _rig.BeginFieldPlay(play, contact); var from = Vector3.zero; float began = -1f, moved = 0f;
            for (float t = contact; t < contact + 0.75f; t += Dt)
            {
                _rig.Tick(Dt); _rig.SetFieldTime(t); var hips = _rig.FielderHipsForTest(who); hips.y = 0f; if (t == contact) from = hips;
                moved = (hips - from).magnitude; if (began < 0f && moved > 0.08f) began = t - contact;
            }
            Assert.That(began, Is.InRange(0.3f, 0.56f), "打ってから動き出すまでの秒（ふつうの反応は約0.35秒）");
            Assert.That(moved, Is.GreaterThan(0.25f), "打って0.75秒たっても、ほとんど動いていない");
        }

        /// <summary>実際の試合の弱いゴロで: 球を捕る時刻に居る場所は元のまま・人の速さを超えない・打つ前や反応より早くは動かない。</summary>
        [Test]
        public void TheCatchIsUntouched()
        {
            int changed = 0; string off = "", fast = "", early = "";
            for (ulong g = 1; g <= 40; g++)
            {
                var rng = new Xoshiro256Random(g + 2453); var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), new GameContext { CaptureTimelines = true }, g + 2453);
                while (prog.Advance())
                {
                    if (prog.Current?.Play is not { } play || play.SoftReadSeconds < 0.08) continue; var moved = _rig.ReadStepsPathForTest(play); if (ReferenceEquals(moved, play)) continue;
                    double contact = play.Ball[0].T1, hold = play.Ball.OfType<EndpointBallSegment>().Where(b => b.FromRole != null && b.T0 > contact + 0.05).Select(b => b.T0).DefaultIfEmpty(play.Ball[^1].T1).First();
                    var picker = play.Ball.OfType<EndpointBallSegment>().FirstOrDefault(b => b.FromRole != null && b.T0 > contact + 0.05)?.FromRole;
                    foreach (var who in new[] { FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop })
                    {
                        if (!play.Moves.TryGetValue(who, out var was) || ReferenceEquals(moved.Moves[who], was)) continue; changed++;
                        PlaybackVec At(PlaybackPlay p, double t) => PlaybackEvaluator.FielderAt(p, who, t).Pos; double Gap(PlaybackVec a, PlaybackVec b) => System.Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
                        double settle = who == picker ? hold : System.Math.Max(hold, was[0].T1);   // 惜しくも届かず、ほかの野手が捕った打球では、走り終えた所で比べる
                        if (Gap(At(moved, settle), At(play, settle)) > 0.15) off += $"{g}:{who} {Gap(At(moved, settle), At(play, settle)):F2}m ";
                        double top = 0, was0 = 0; for (double t = contact; t < hold; t += 0.05) { top = System.Math.Max(top, Gap(At(moved, t), At(moved, t + 0.05)) / 0.05); was0 = System.Math.Max(was0, Gap(At(play, t), At(play, t + 0.05)) / 0.05); }
                        if (top > System.Math.Max(was0, 6) + 0.6) fast += $"{g}:{who} {was0:F1}→{top:F1}m/秒 ";
                        if (Gap(At(moved, contact + 0.24), At(moved, contact)) > 0.01) early += $"{g}:{who} ";
                    }
                }
            }
            Assert.That(changed, Is.GreaterThan(40), "前提: 動き出しを組み直した打球がある"); Assert.That(off, Is.Empty, "捕る時刻に居る場所が変わった: " + off); Assert.That(fast, Is.Empty, "元より速く走っている: " + fast); Assert.That(early, Is.Empty, "反応より早く動いた: " + early);
        }
    }
}
