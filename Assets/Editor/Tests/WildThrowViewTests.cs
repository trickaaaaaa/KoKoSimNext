using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Debugging;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 内野手の悪送球の見せ方（設計書14 P1-6・issue #3582・2026-12-31 オーナー決定）。「！」は球を離した瞬間に投げた野手の頭の上、
    /// カメラは球を追い続ける（それまでは、球が塁を抜けた後で投げた野手へ切り替えていて、球がどうなったか分からなかった・#2592）。
    /// 素体・収録が無い端末ではリグが組めないので Ignore する。
    /// </summary>
    public class WildThrowViewTests
    {
        private const float Dt = 1f / 30f;

        /// <summary>強制発動で起こしたプレーのうち、エラーになったもの（種を変えて <paramref name="count"/> 本）。</summary>
        private static List<PlaybackPlay> Errors(ForcedOutcome force, int count)
        {
            var list = new List<PlaybackPlay>();
            for (ulong seed = 1; seed <= 40 && list.Count < count; seed++)
            {
                var rng = new Xoshiro256Random(seed);
                var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), new GameContext { CaptureTimelines = true }, seed);
                prog.ForceNext(force);
                if (prog.Advance() && prog.Current?.Play is { Judgements: { } js } play && js.Any(j => j.Kind == JudgementKind.Error)) list.Add(play);
            }
            Assert.That(list.Count, Is.EqualTo(count), "前提: " + force + " でエラーのプレーが作れる");
            return list;
        }

        private sealed class Frame { public float T, MarkPx; public bool MarkOn, BallIn, BallOn; }

        /// <summary>1プレーを通して、「！」が出ているか・球が画面の中かをコマごとに録る。</summary>
        private static (string Mark, List<Frame> Frames) Watch(PlaybackPlay play)
        {
            var rig = new DuelStageRig();
            try
            {
                if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                rig.EnsureSize(1036, 652);   // 本番の対決ビューと同じ大きさ（「！」の画面上の大きさも見る）
                for (int i = 0; i < 6; i++) rig.Tick(Dt);
                rig.BeginFieldPlay(play, 0f);
                var log = new List<Frame>();
                for (float t = 0f; t < (float)play.Dur; t += Dt)
                {
                    rig.Tick(t > 0f ? Dt : 0f);
                    rig.SetFieldTime(t);
                    var v = rig.ErrorMarkViewForCapture().Split(new[] { " 球=" }, System.StringSplitOptions.None);
                    log.Add(new Frame { T = t, MarkOn = !v[0].EndsWith("なし"), BallOn = v[1] != "なし", BallIn = v[1].EndsWith("中"), MarkPx = rig.ErrorMarkScreenPxForTest });
                }
                return (rig.ErrorMarkForCapture, log);
            }
            finally { rig.Dispose(); }
        }

        private static float MarkAt(string mark) => float.Parse(mark.Split('@')[1], CultureInfo.InvariantCulture);

        [Test]
        public void AnInfieldWildThrow_IsMarkedAtTheRelease_AndTheCameraStaysOnTheBall()
        {
            foreach (var play in Errors(ForcedOutcome.WildThrowFirstGrounder, 3))
            {
                float error = (float)play.Judgements.Last(j => j.Kind == JudgementKind.Error).T;
                var release = PlaybackEvaluator.WildThrowReleaseTime(play, error);
                Assert.That(release, Is.Not.Null, "前提: 内野手の悪送球");
                float at = (float)release.Value;
                var (mark, log) = Watch(play);
                StringAssert.StartsWith(PlaybackEvaluator.ErrorFielderFromBall(play, error).ToString(), mark, "投げた野手でない人に「！」が付いた");
                Assert.That(MarkAt(mark), Is.EqualTo(at).Within(0.011f), "「！」が、球を離した瞬間でない");
                Assert.That(at, Is.LessThan(error - 0.2f), "前提: 離すのは、塁に着く時刻より前");
                Assert.That(log.First(f => f.MarkOn).T, Is.EqualTo(at).Within(Dt + 1e-3f));
                Assert.That(log.First(f => f.MarkOn).MarkPx, Is.InRange(53f, 60f), "すぐ画面から出るので、「！」は弾いたとき（28px）の2倍の大きさ[px]");
                var after = log.Where(f => f.T >= at && f.T <= error + 2.5f && f.BallOn).ToList();
                Assert.That(after.Count, Is.GreaterThan(30), "前提: 投げた後の球を録れている");
                var lost = after.Where(f => !f.BallIn).Select(f => f.T.ToString("F2")).ToList();
                Assert.That(lost, Is.Empty, "球が画面の外へ出た（投げた野手へ切り替わった）[秒]: " + string.Join(" ", lost));
            }
        }

        /// <summary>
        /// 外野からの返球の悪送球も、「！」は球を離した瞬間に投げた人の頭の上、カメラは球を追い続ける（オーナー決定 2026-12-31）。それまでは、
        /// 球が抜けた0.5秒後に投げた外野手のほうへ飛び、こぼれた球も走者も映らなかった。
        /// </summary>
        [TestCase("of-home-throw-single-2329", ForcedOutcome.WildThrowHome)]
        [TestCase("steal-sign-lab", ForcedOutcome.WildThrowThird)]
        public void AWildReturnFromTheOutfield_IsMarkedAtTheRelease_AndTheCameraStaysOnTheBall(string scenario, ForcedOutcome force)
        {
            Assert.That(DebugScenarios.Catalog.TryGet(scenario, out var def), Is.True, scenario + " が無い");
            int seen = 0;
            for (ulong seed = 1; seed <= 40 && seen < 3; seed++)
            {
                var built = ScenarioBuilder.Build(def with { Seed = null }, new GameContext { CaptureTimelines = true }, seed);
                var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
                prog.ForceNext(force);
                while (prog.PlayLog.Count == 0 && prog.AdvancePitch() == AdvancePitchResult.Pitch) { }
                if (prog.PlayLog.Count == 0 || prog.PlayLog[0].ThrowErrors.Count != 1 || prog.PlayLog[0].Timeline is not { } tl) continue;
                var wild = tl.Ball.FirstOrDefault(b => b.WildThrow != null); if (wild == null || !tl.Judgements.Any(j => j.Silent)) continue;
                seen++;
                var play = PlayTimelineAdapter.ToPlaybackPlay(tl); float error = (float)tl.Judgements.First(j => j.Silent).T;
                var (mark, log) = Watch(play);
                StringAssert.StartsWith(prog.PlayLog[0].ThrowErrors[0].Role.ToString(), mark, $"種{seed}: 投げた野手でない人に「！」が付いた");
                float at = (float)PlaybackEvaluator.WildThrowReleaseTime(play, error).Value;
                Assert.That(MarkAt(mark), Is.EqualTo(at).Within(0.011f), $"種{seed}: 「！」が、球を離した瞬間でない");
                Assert.That(log.First(f => f.MarkOn).T, Is.EqualTo(at).Within(Dt + 1e-3f));
                float until = Mathf.Min(error + 1.5f, (float)tl.Ball.Max(b => b.T1) + 0.7f);   // 球が止まって1秒（先読み0.25秒）で、まだ走っている走者を追う（#441）
                var after = log.Where(f => f.T >= (float)wild.T0 && f.T <= until && f.BallOn).ToList();
                Assert.That(after.Count, Is.GreaterThan(30), "前提: 投げた後の球を録れている");
                var lost = after.Where(f => !f.BallIn).Select(f => f.T.ToString("F2")).ToList();
                Assert.That(lost, Is.Empty, $"種{seed}: 球が画面の外へ出た[秒]（抜けたのは {error:F2}）: " + string.Join(" ", lost));
            }
            Assert.That(seen, Is.EqualTo(3), "前提: 悪送球の場面が作れる");
        }

        /// <summary>弾いたエラーは今までどおり（弾いた0.5秒後に、弾いた本人）。</summary>
        [Test]
        public void AFumble_KeepsItsTiming()
        {
            foreach (var play in Errors(ForcedOutcome.FieldingError, 3))
            {
                float error = (float)play.Judgements.Last(j => j.Kind == JudgementKind.Error).T;
                Assert.That(PlaybackEvaluator.WildThrowReleaseTime(play, error), Is.Null, "前提: 悪送球ではない");
                var (mark, log) = Watch(play);
                Assert.That(log.First(f => f.MarkOn).MarkPx, Is.LessThan(50f), "弾いたエラーの「！」は大きくしない[px]");   // 28px は下限。カメラが近い場面では自然に43pxほどになる
                Assert.That(MarkAt(mark), Is.EqualTo(error + (float)PlaybackEvaluator.ErrorMarkDelaySeconds).Within(0.011f));
            }
        }
    }
}
