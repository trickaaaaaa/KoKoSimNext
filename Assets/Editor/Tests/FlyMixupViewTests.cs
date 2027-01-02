using System.Collections.Generic;
using System.Linq;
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
    /// お見合い（design-18 §4.5-㊺）の絵。必ず起こす設定で実際の試合の打球を流し、2人が向き合って止まり、球が間に落ちることを見張る。
    /// 起きるかどうか・頻度は engine 側の FlyMixupTests。素体・収録が無い端末ではリグが組めないので Ignore する。
    /// </summary>
    public class FlyMixupViewTests
    {
        private const float Dt = 1f / 30f;
        private const int Games = 12;
        private DuelStageRig _rig;

        [SetUp]
        public void Build()
        {
            _rig = new DuelStageRig();
            if (!_rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            _rig.EnsureSize(64, 48); for (int i = 0; i < 6; i++) _rig.Tick(Dt);
        }

        [TearDown]
        public void Dispose() { _rig?.Dispose(); _rig = null; }

        private static List<PlaybackPlay> _plays;

        /// <summary>お見合いのプレーを集める（1回だけ作って使い回す）。</summary>
        private static List<PlaybackPlay> Plays()
        {
            if (_plays != null) return _plays;
            _plays = new List<PlaybackPlay>();
            var ctx = new GameContext { CaptureTimelines = true };
            ctx = ctx with { Fielding = ctx.Fielding with { FlyMixupBaseProb = 10.0, FlyMixupMaxProb = 1.0, FlyMixupInfieldMult = 1.0 } };
            for (ulong g = 1; g <= Games; g++)
            {
                var rng = new Xoshiro256Random(g); var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), ctx, g);
                while (prog.Advance()) if (prog.Current?.Play is { MixupLandAt: { } } play) _plays.Add(play);
            }
            return _plays;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TwoFieldersStopFacingEachOther_AndTheBallDropsBetweenThem(bool left)
        {
            Assert.That(Plays().Count, Is.GreaterThan(6), "前提: お見合いのプレーがある");
            foreach (var play in Plays())
            {
                FieldPosition by = play.MixupBy.Value, with = play.MixupWith.Value; float land = (float)play.MixupLandAt.Value; string at = $"{by}と{with} 落ちる{land:F2}秒";
                bool Moves(FieldPosition p) => play.Moves.TryGetValue(p, out var m) && m.Any(x => x.T0 > land);
                _rig.SetFielderHandedness(left ? new[] { by, with } : null); _rig.BeginFieldPlay(play, 0f);
                float apart = 99f, glove = 99f, jump = 0f, lift = 99f; var prev = new Dictionary<(FieldPosition, int), Vector3>();
                for (float t = 0f; t < land + 0.75f; t += Dt)
                {
                    _rig.Tick(t > 0f ? Dt : 0f); _rig.SetFieldTime(t); float u = t - land; if (u < -0.6f) continue;
                    var a = _rig.FlyCallPoseForTest(by); var b = _rig.FlyCallPoseForTest(with);
                    if (u < 0.3f)
                    {
                        apart = Mathf.Min(apart, new Vector2(a.Hips.x - b.Hips.x, a.Hips.z - b.Hips.z).magnitude); glove = Mathf.Min(glove, Mathf.Min(a.GloveToBall, b.GloveToBall));
                        foreach (var (who, pose) in new[] { (by, a), (with, b) })
                            for (int h = 0; h < 2; h++) { var v = (h == 0 ? pose.Left : pose.Right) - pose.Hips; if (prev.TryGetValue((who, h), out var o)) jump = Mathf.Max(jump, (v - o).magnitude); prev[(who, h)] = v; }
                    }
                    // 落ちる直前: 顔を見合わせ、グラブを胸より上に出しかけて止まっている
                    if (Mathf.Abs(u + 0.15f) < Dt * 0.51f)
                        foreach (var (who, mate, pose) in new[] { (by, with, a), (with, by, b) })
                        {
                            Assert.That(_rig.MixupFaceForTest(who, mate).ToMateDeg, Is.LessThan(20f), $"{at}: {who}が相手を見ていない");
                            lift = Mathf.Min(lift, (left ? pose.Right : pose.Left).y - pose.Hips.y);
                        }
                    // 落ちた後: 拾いに行かない方は、落ちた球を見ている
                    if (Mathf.Abs(u - 0.6f) < Dt * 0.51f)
                        foreach (var (who, mate) in new[] { (by, with), (with, by) })
                            if (!Moves(who)) Assert.That(_rig.MixupFaceForTest(who, mate).ToBallDeg, Is.LessThan(40f), $"{at}: {who}が落ちた球を見ていない");
                }
                _rig.EndFieldPlay();
                Assert.That(apart, Is.GreaterThan(1.6f), at + ": 2人が重なる");
                Assert.That(glove, Is.GreaterThan(0.6f), at + ": 落ちた球がグラブに入っている");   // いちばん近い場面で 0.64m（48回中・issue #3683）
                Assert.That(jump, Is.LessThan(0.22f), at + ": 手が1コマで跳ぶ");
                Assert.That(lift, Is.GreaterThan(0.25f), at + ": グラブを出しかけていない");
            }
        }
    }
}
