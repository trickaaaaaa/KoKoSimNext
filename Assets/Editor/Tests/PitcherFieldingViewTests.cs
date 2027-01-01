using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 投手が処理するゴロの絵（design-18 §4.5-54）。対決ビューから守備ビューへ移った直後に、投手が人の速さを超えて滑らないこと。
    /// 走り出し・着く時刻は engine 側の BatteryFieldingTimelineTests。素体・収録が無い端末ではリグが組めないので Ignore する。
    /// </summary>
    public class PitcherFieldingViewTests
    {
        private const float Dt = 1f / 30f, PitchSeconds = 0.47f;
        private static List<PlaybackPlay> _plays, _others;

        private static EndpointBallSegment FirstHeld(PlaybackPlay p) => p.Ball.OfType<EndpointBallSegment>().FirstOrDefault(b => b.FromRole != null);
        private static float Contact(PlaybackPlay p) => (float)p.Ball[0].T1;
        private static float Fielded(PlaybackPlay p) { int i = 0; while (p.Ball[i] != FirstHeld(p)) i++; return (float)p.Ball[i - 1].T1; }

        /// <summary>投手が一塁へ投げたゴロと、それ以外の打球を集める（1回だけ作って使い回す）。</summary>
        private static void Collect()
        {
            if (_plays != null) return;
            _plays = new List<PlaybackPlay>(); _others = new List<PlaybackPlay>();
            for (ulong g = 1; g <= 40 && _plays.Count < 10; g++)
            {
                var rng = new Xoshiro256Random(g + 300); var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), new GameContext { CaptureTimelines = true }, g + 300);
                while (prog.Advance())
                {
                    if (prog.Current?.Play is not { } p) continue;
                    if (!prog.PlayLog[^1].BattedIsFly && FirstHeld(p) is { Kind: BallSegmentKind.Throw, FromRole: FieldPosition.Pitcher, ToBase: "first" }) { if (_plays.Count < 10) _plays.Add(p); }
                    else if (_others.Count < 60) _others.Add(p);
                }
            }
        }

        [Test]
        public void DuelView_HandsOverBeforeThePitcherRuns_AndNeverShowsTheSameBallTwice()
        {
            Collect();
            foreach (var p in _plays) Assert.That(MatchLiveController.BattedMaxWatchFor(p), Is.InRange(0.4f, 0.6f), "投手が走り出すころに切り替わらない");
            // 見せた秒数が消える1.5秒より前に、必ず切り替わる（消えると守備ビューが当たった瞬間から流し直す）
            foreach (var p in _plays.Concat(_others))
            {
                Assert.That(MatchLiveController.BattedMaxWatchFor(p), Is.LessThan(MatchLiveController.BattedHoldSafetyCapSeconds - 0.01f));
                Assert.That(MatchLiveController.BattedMaxWatchFor(p), Is.GreaterThanOrEqualTo(MatchLiveController.BattedMinWatchFor(p)));
            }
        }

        [Test]
        public void AfterTheCut_ThePitcherRunsAtAHumanSpeed_AndReachesTheBall()
        {
            Collect(); Assert.That(_plays.Count, Is.EqualTo(10), "前提: 投手のゴロがある");
            foreach (var play in _plays)
            {
                var rig = new DuelStageRig();
                try
                {
                    if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                    rig.EnsureSize(64, 48); for (int i = 0; i < 6; i++) rig.Tick(Dt);
                    // 本番と同じ流れ: 投げる → 当たる → 対決ビューで見送る → 守備ビュー
                    rig.ResetForNewPlateAppearance(); rig.OnPitchWindup(PitchSeconds);
                    for (float t = -DuelStageRig.WindupSeconds; t < 0f; t += Dt) rig.Tick(Dt);
                    rig.OnPitchReleased(-1f, DuelPitchOutcome.InPlayContact, new DuelPitchFlight(0f, 0.75f, 0f, 0.75f, PitchSeconds, 0.4f, 0.1f, 138f), play.Ball[1], false);
                    float max = MatchLiveController.BattedMaxWatchFor(play), min = MatchLiveController.BattedMinWatchFor(play); int guard = 0;
                    while (rig.BattedElapsedSeconds < 0f && guard++ < 90) rig.Tick(Dt);
                    while (!(rig.BattedOutOfFrame && rig.BattedElapsedSeconds >= min) && rig.BattedElapsedSeconds < max && guard++ < 200) rig.Tick(Dt);
                    float contact = Contact(play), fielded = Fielded(play), t0 = contact + rig.BattedElapsedSeconds; string id = $"{play.Result} 捕る 接触+{fielded - contact:F2}秒";
                    Assert.That(t0, Is.LessThan(fielded - 0.3f), $"{id}: 走る所が映らない");
                    var before = rig.FielderHipsForTest(FieldPosition.Pitcher); rig.BeginFieldPlay(play, t0); rig.SetFieldTime(t0);
                    var prev = rig.FielderHipsForTest(FieldPosition.Pitcher);
                    Assert.That(Flat(prev - before), Is.LessThan(1.8f), $"{id}: 切り替わりで投手が飛んだ");
                    float top = 0f;
                    for (float t = t0 + Dt; t < fielded; t += Dt) { rig.Tick(Dt); rig.SetFieldTime(t); var p = rig.FielderHipsForTest(FieldPosition.Pitcher); top = Mathf.Max(top, Flat(p - prev) / Dt); prev = p; }
                    Assert.That(top, Is.LessThan(12f), $"{id}: 投手が秒速{top:F1}mで滑った");
                    var want = PlaybackEvaluator.FielderAt(play, FieldPosition.Pitcher, fielded).Pos;
                    Assert.That(Flat(prev - new Vector3((float)want.X, 0f, (float)want.Y)), Is.LessThan(1.2f), $"{id}: 捕る所に着いていない");
                }
                finally { rig.Dispose(); }
            }
        }

        /// <summary>初球からバントの指示を出し続け、打ち上げて終わった打席を集める。</summary>
        private static List<PlaybackPlay> BuntPops(PitchBattingOverride sign, int want)
        {
            var list = new List<PlaybackPlay>();
            for (ulong g = 1; g <= 200 && list.Count < want; g++)
            {
                var rng = new Xoshiro256Random(g + 900);
                var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), new GameContext { CaptureTimelines = true, CapturePitches = true }, g,
                    new ScenarioStart { Inning = 3, IsTop = true, Outs = sign == PitchBattingOverride.SafetyBunt ? 2 : 0, OnFirst = sign == PitchBattingOverride.Bunt, OnThird = sign == PitchBattingOverride.Squeeze });
                for (int k = 0; k < 12 && prog.PlayLog.Count == 0; k++) { prog.SetPitchBattingOverride(true, sign); prog.AdvancePitch(); }
                if (prog.PlayLog.Count > 0 && prog.Current?.Play is { } p && p.Result.StartsWith("小フライ")) list.Add(p);
            }
            return list;
        }

        /// <summary>
        /// バントを打ち上げたとき、捕手が捕る前に守備ビューへ切り替わる（issue #3605）。捕って終わりで投げる区間が無いので、上限の1.45秒まで
        /// 対決ビューに残り、守備ビューが1コマしか出ていなかった（だれも捕っていないのにアウトになる）。
        /// </summary>
        [TestCase(PitchBattingOverride.SafetyBunt)]
        [TestCase(PitchBattingOverride.Bunt)]
        [TestCase(PitchBattingOverride.Squeeze)]
        public void BuntPop_HandsOverBeforeTheCatcherCatchesIt(PitchBattingOverride sign)
        {
            var pops = BuntPops(sign, 3);
            Assert.That(pops.Count, Is.EqualTo(3), "前提: 打ち上げた打席がある");
            foreach (var p in pops)
            {
                float caught = (float)(p.Ball[1].T1 - p.Ball[0].T1), max = MatchLiveController.BattedMaxWatchFor(p);
                Assert.That(max, Is.LessThanOrEqualTo(caught - 0.45f), $"{p.Result}: 捕るのは当たって{caught:F2}秒、切り替えは遅くて{max:F2}秒");
                Assert.That(max, Is.GreaterThanOrEqualTo(MatchLiveController.BattedMinWatchFor(p)));
            }
        }

        /// <summary>送球の無いアウトのフライ・ライナーも、捕る0.5秒前には（それより早く捕るならすぐに）切り替わる（issue #3605）。</summary>
        [Test]
        public void CaughtFlies_HandOverBeforeTheCatch()
        {
            Collect(); int seen = 0;
            foreach (var p in _others)
            {
                if (p.Ball.Count != 2 || FirstHeld(p) != null || !p.Judgements.Any(j => j.Kind == JudgementKind.Out)) continue;
                seen++; float caught = (float)(p.Ball[1].T1 - p.Ball[0].T1);
                Assert.That(MatchLiveController.BattedMaxWatchFor(p), Is.LessThanOrEqualTo(Mathf.Max(0f, caught - 0.5f) + 1e-4f), $"{p.Result}: 捕るのは当たって{caught:F2}秒");
            }
            Assert.That(seen, Is.GreaterThan(10), "前提: 捕って終わりのフライがある");
        }

        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }
}
