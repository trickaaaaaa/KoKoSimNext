using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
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
    /// インフィールドフライの宣告の絵（design-18 §4.5-53・issue #3531）。塁審3人が打球を見上げて右手を上げ、文字が「インフィールドフライ」→「アウト」の順に出る。
    /// 宣告するか・時刻は engine 側の InfieldFlyTests。素体・収録が無い端末ではリグが組めないので Ignore する。
    /// </summary>
    public class InfieldFlyViewTests
    {
        private const float Dt = 1f / 30f;
        private static List<PlaybackPlay> _called, _plain;

        /// <summary>宣告のあるプレー（捕る・落とすの両方）と、宣告の無い内野の打球を集める（1回だけ作って使い回す）。</summary>
        private static void Collect()
        {
            if (_called != null) return;
            _called = new List<PlaybackPlay>(); _plain = new List<PlaybackPlay>();
            // 51試合目からは普通の設定（捕る場面）。捕る・落とすの両方がそろうまで足す（めったに出ないので、配球などが変わると集まる試合がずれる）
            for (ulong g = 34; g <= 55 || g < 200 && !(_called.Any(p => p.MixupBy != null) && _called.Any(p => p.MixupBy == null)); g++)
            {
                var ctx = new GameContext { CaptureTimelines = true };
                if (g < 51 || g > 55 && g % 2 == 0) ctx = ctx with { Fielding = ctx.Fielding with { FlyMixupBaseProb = 10.0, FlyMixupMaxProb = 1.0, FlyMixupInfieldMult = 1.0 } };
                var rng = new Xoshiro256Random(g); var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), ctx, g);
                while (prog.Advance())
                    if (prog.Current?.Play is { Judgements: { } js } play)
                    {
                        if (js.Any(j => j.Kind == JudgementKind.InfieldFly)) _called.Add(play);
                        else if (_plain.Count < 3 && js.Any(j => j.Kind == JudgementKind.Out && j.Label == "打") && play.CatchMargin != null) _plain.Add(play);
                    }
            }
        }

        private static float At(PlaybackPlay p, JudgementKind kind) => (float)p.Judgements.First(j => j.Kind == kind).T;

        /// <summary>塁審ごとの、右手が頭より何m高いか（コマごと）。</summary>
        private static List<(float T, float[] Hand)> Hands(PlaybackPlay play, float end)
        {
            var rig = new DuelStageRig();
            try
            {
                if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                rig.EnsureSize(64, 48); for (int i = 0; i < 6; i++) rig.Tick(Dt);
                rig.BeginFieldPlay(play, 0f); var log = new List<(float, float[])>();
                for (float t = 0f; t < end; t += Dt)
                {
                    rig.Tick(t > 0f ? Dt : 0f); rig.SetFieldTime(t);
                    log.Add((t, Enumerable.Range(0, 3).Select(i => rig.BaseUmpAnimatorForTest(i) is { } u
                        ? u.Animator.GetBoneTransform(HumanBodyBones.RightHand).position.y - u.Animator.GetBoneTransform(HumanBodyBones.Head).position.y : float.NaN).ToArray()));
                }
                return log;
            }
            finally { rig.Dispose(); }
        }

        [Test]
        public void AllThreeBaseUmpires_RaiseTheRightHand_AtTheCall_AndLowerItAfterTheOut()
        {
            Collect();
            Assert.That(_called.Any(p => p.MixupBy != null) && _called.Any(p => p.MixupBy == null), "前提: 捕る場面と落とす場面がある");
            foreach (var play in _called)
            {
                float call = At(play, JudgementKind.InfieldFly), end = At(play, JudgementKind.Out); string id = $"{play.Result} 宣告{call:F2} アウト{end:F2}";
                var log = Hands(play, end + 1.6f);
                foreach (var (t, hand) in log)
                    for (int i = 0; i < 3; i++)
                    {
                        if (t < call - 0.4f || t > end + 1.3f) Assert.That(hand[i], Is.LessThan(-0.2f), $"{id}: {t:F2}秒に塁審{i}の手が下りていない");
                        if (t > call + 0.65f && t < end + 0.25f) Assert.That(hand[i], Is.GreaterThan(0.25f), $"{id}: {t:F2}秒に塁審{i}が手を上げていない");
                    }
                Assert.That(log.Where(x => x.T > call + 0.1f && x.T < call + 0.2f).Max(x => x.Hand.Max()), Is.GreaterThan(0.25f), $"{id}: 宣告の瞬間に、だれも手を上げていない");
                for (int k = 1; k < log.Count; k++) for (int i = 0; i < 3; i++)
                    Assert.That(Mathf.Abs(log[k].Hand[i] - log[k - 1].Hand[i]), Is.LessThan(0.45f), $"{id}: {log[k].T:F2}秒に塁審{i}の手が跳んだ");
            }
        }

        [Test]
        public void WithoutTheCall_NobodyRaisesAHand()
        {
            Collect(); Assert.That(_plain.Count, Is.EqualTo(3), "前提: 宣告の無いフライがある");
            foreach (var play in _plain)
                foreach (var (t, hand) in Hands(play, At(play, JudgementKind.Out) + 0.5f)) Assert.That(hand.Max(), Is.LessThan(-0.2f), $"{play.Result}: {t:F2}秒に手を上げた");
        }

        [Test]
        public void Telop_ShowsTheCall_ThenOut()
        {
            Collect();
            foreach (var play in _called)
            {
                float call = At(play, JudgementKind.InfieldFly), end = At(play, JudgementKind.Out);
                var el = new Match2DPlaybackElement(); el.SetPlay(play);
                string Face(float t) { el.SetTime(t); return el.JudgementFaceForCapture; }
                Assert.IsNull(Face(call - 0.05f));
                Assert.AreEqual("tl-call-infieldfly", Face(call + 0.05f));
                float late = Mathf.Min(call + 1.2f, end - 0.02f);
                Assert.AreEqual("tl-call-infieldfly", Face(late), $"{late:F2}秒");
                Assert.AreEqual("tl-call-out", Face(end + 0.05f));
                Assert.IsFalse(play.Judgements.Any(j => j.Kind == JudgementKind.Error));
            }
        }
    }
}
