using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 他地区の秋季地区予選の背景フルシム（issue #1106）の受け渡し。
    /// 別の大会（前年・別スロット）の結果を今年へ混ぜないこと。
    /// </summary>
    public class OtherDistrictBackgroundSimTests
    {
        private static IReadOnlyList<KeyValuePair<int, Func<OtherDistrictResult>>> OneDistrict(int districtId)
            => new[]
            {
                new KeyValuePair<int, Func<OtherDistrictResult>>(districtId,
                    () => new OtherDistrictResult(Array.Empty<School>(), Array.Empty<OtherDistrictGame>())),
            };

        private ulong _lastKey;

        private void Begin(ulong key, int districtId)
        {
            _lastKey = key;
            OtherDistrictBackgroundSim.Start(key, OneDistrict(districtId));
        }

        // 背景の走りを残さない（次のテストや別の試験へ裏スレッドが食い込まないように、最後に始めた走りを待つ）。
        [TearDown]
        public void WaitForBackgroundRun()
        {
            NationBackgroundSim.SetThrottle(NationBackgroundSim.SimThrottle.Normal);
            if (_lastKey != 0UL) OtherDistrictBackgroundSim.WaitForResults(_lastKey);
            _lastKey = 0UL;
        }

        [Test]
        public void WaitForResults_OfAnotherTournament_IsEmpty()
        {
            Begin(1001UL, 3);

            Assert.AreEqual(1, OtherDistrictBackgroundSim.WaitForResults(1001UL).Count);
            Assert.AreEqual(0, OtherDistrictBackgroundSim.WaitForResults(1002UL).Count,
                "前の大会の結果が今年の大会へ混ざった");
        }

        [Test]
        public void IsFor_TracksTheLatestStart()
        {
            Begin(2001UL, 1);
            Begin(2002UL, 1);

            Assert.IsFalse(OtherDistrictBackgroundSim.IsFor(2001UL));
            Assert.IsTrue(OtherDistrictBackgroundSim.IsFor(2002UL));
        }

        // ===== 節目で待つ・捨てる（issue #2497） =====

        private static OtherDistrictResult Empty() => new OtherDistrictResult(Array.Empty<School>(), Array.Empty<OtherDistrictGame>());

        private static KeyValuePair<int, Func<OtherDistrictResult>> Job(int id, Func<OtherDistrictResult> run)
            => new KeyValuePair<int, Func<OtherDistrictResult>>(id, run);

        /// <summary>全国のロスターを書き換える節目は、走っている地区予選も待つ（観戦中の停止指示が残っていても詰まらない）。</summary>
        [Test]
        public void EnsureAllCompleted_WaitsForEveryDistrict_EvenWhilePaused()
        {
            NationBackgroundSim.SetThrottle(NationBackgroundSim.SimThrottle.Paused);
            _lastKey = 3001UL;
            OtherDistrictBackgroundSim.Start(_lastKey, Enumerable.Range(1, 12).Select(d => Job(d, () => { Thread.Sleep(5); return Empty(); })).ToList());

            Assert.IsTrue(BackgroundSims.AnyRunning, "走っているのに見えない");
            Assert.IsFalse(BackgroundSims.IsRunning(rostersMayChange: false), "セーブまで待たせる");
            BackgroundSims.EnsureAllCompleted();

            Assert.IsFalse(BackgroundSims.AnyRunning);
            Assert.AreEqual(12, OtherDistrictBackgroundSim.WaitForResults(_lastKey).Count);
        }

        /// <summary>コマをまたいで待つ側も、停止指示が残っていれば進める。</summary>
        [Test]
        public void WaitBackgroundIdle_FinishesEvenWhilePaused()
        {
            NationBackgroundSim.SetThrottle(NationBackgroundSim.SimThrottle.Paused);
            Begin(3101UL, 1);
            var idle = LoadingJob.WaitBackgroundIdle();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!idle())
            {
                Thread.Sleep(1);
                Assert.Less(DateTime.UtcNow, deadline, "停止指示が残ったまま待ち続けた");
            }
        }

        /// <summary>
        /// 捨てると、解いている途中の地区は次の試合の合間で抜け、残りの地区は始まらない。
        /// <para>かかった時間では見張らない（issue #3462）。通しで回した Unity では、少しずつ進むメモリの掃除（GC）が待つ間に重なると、
        /// 全体が小刻みに止まり続けて合計1〜2.5秒になる。仕事は数十ミリ秒で抜けていても、待ち時間だけが延びる。
        /// 捨てた後に進んだ試合と、始まった地区の数で見る。</para>
        /// </summary>
        [Test]
        public void Cancel_StopsBetweenGames_AndDropsTheRest()
        {
            var started = 0;
            var finished = 0;
            var gamesAfterCancel = 0;
            var cancelled = false;
            var entered = new ManualResetEventSlim();
            _lastKey = 3201UL;
            OtherDistrictBackgroundSim.Start(_lastKey, Enumerable.Range(1, 200).Select(d => Job(d, () =>
            {
                Interlocked.Increment(ref started);
                entered.Set();
                for (var game = 0; game < 2000; game++)
                {
                    Thread.Sleep(1);
                    OtherDistrictBackgroundSim.PauseGate();
                    if (Volatile.Read(ref cancelled)) Interlocked.Increment(ref gamesAfterCancel);
                }
                Interlocked.Increment(ref finished);
                return Empty();
            })).ToList());
            Assert.IsTrue(entered.Wait(5000));

            OtherDistrictBackgroundSim.Cancel();
            Volatile.Write(ref cancelled, true);
            BackgroundSims.EnsureAllCompleted();

            // 捨てる直前に合間を通り過ぎていた1試合ぶんだけは進む（地区ごとに多くて1）。
            Assert.LessOrEqual(gamesAfterCancel, started, "解いている途中の地区が、次の合間で抜けなかった");
            Assert.AreEqual(0, finished, "解いている途中の地区を最後まで待った");
            Assert.Less(started, 200, "残りの地区が始まった");
            Assert.IsFalse(OtherDistrictBackgroundSim.IsFor(_lastKey), "捨てた結果が使われる");
            Assert.AreEqual(0, OtherDistrictBackgroundSim.WaitForResults(_lastKey).Count);
        }

        /// <summary>
        /// 解く処理は組んだ時点のロスターを使う（後からロードで差し替わったロスターを読まない・触らない）。
        /// 同じセーブから組み直せば、同じ結果になる。
        /// </summary>
        [Test]
        public void Jobs_KeepTheRostersTheyWereBuiltWith_AndReplayTheSameResult()
        {
            const ulong seed = 0x2497UL;
            try
            {
                Restart(seed);
                var before = NationService.Rosters;
                var job = SmallestDistrictJob();
                Restart(seed ^ 0xFFUL);   // 別のセーブへ入れ替わった
                Assert.AreNotSame(before, NationService.Rosters);

                var played = Fingerprint(job.Value());

                Assert.IsNotEmpty(played);
                Assert.AreEqual(0, NationService.Rosters.Schools.Count, "入れ替わった後のロスターに触った");
                Assert.Greater(before.Schools.Count, 0);

                Restart(seed);            // 読み込み直して最初から
                Assert.AreEqual(played, Fingerprint(SmallestDistrictJob().Value()));
            }
            finally { SaveGameIO.ResetForNewGame(); }
        }

        private static void Restart(ulong seed)
            => SaveGameIO.StartNewSchool("検証", HokkaidoId, 0, seed);

        private const int HokkaidoId = 0;   // 地区が10に分かれる＝1地区が小さい（全試合を実際に解くので軽い地区を使う）

        /// <summary>自校の居ない地区のうち、学校がいちばん少ない地区を解く処理。</summary>
        private static KeyValuePair<int, Func<OtherDistrictResult>> SmallestDistrictJob()
        {
            var sizes = NationService.PrefectureSchools.Where(s => s.DistrictId != null)
                .GroupBy(s => s.DistrictId.Value).ToDictionary(g => g.Key, g => g.Count());
            return DistrictEntry.BuildOtherDistrictJobs(HokkaidoId, DistrictPlanProvider.AutumnDistrictsOf(HokkaidoId), 1, spring: false)
                .Where(j => sizes[j.Key] >= 4).OrderBy(j => sizes[j.Key]).ThenBy(j => j.Key).First();
        }

        private static string Fingerprint(OtherDistrictResult r)
            => string.Join(",", r.Games.Select(g => $"{g.AwayId}-{g.HomeId}:{g.Game.AwayRuns}-{g.Game.HomeRuns}"));
    }
}
