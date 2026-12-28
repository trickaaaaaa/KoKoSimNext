using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// センバツ選出校の「地区大会成績」を背景スレッドで作り直す（設計書05 §1.5b・<see cref="KoshienQualifierStatsSim"/>
    /// のセンバツ版）。1スライス＝選出校1校。
    ///
    /// <para><b>なぜ要るか</b>: 他地区の地区大会は集計モデル（<see cref="RegionalNationEngine.RunOtherRegions"/>）で
    /// 順位だけを決めており、選手個人の成績を1つも積んでいない。打ち直すのは<b>選出校が実際に勝ち上がった
    /// 道のりだけ</b>（<see cref="RegionalResult.BracketMatches"/> から <see cref="KnockoutPlacement.PathOf"/> で
    /// 復元）。</para>
    ///
    /// <para><b>道のりの出どころ</b>（issue #1865・<see cref="QualifierStatsSim.PlanRegionalQualifier"/>）: 他地区＝集計モデルの
    /// ブラケット記録／東京・北海道（県大会が地区大会を兼ねる）＝県大会の全カード（「この秋の道のり」帳簿があれば写すだけ）／
    /// 自地区の他校＝自校が出ず同期で解いた大会の全カード。自校が地区大会を対話で戦った年は、他校ぶんも自校ぶんも
    /// 今大会スコープの写し（<see cref="RegionalEntry"/>）で実測が入っているので打ち直さない。</para>
    ///
    /// <para>判定は engine の <see cref="KnockoutPlacement"/> / <see cref="QualifierStatsSim"/> にあり、
    /// ここは「いつ・どの順で・どれだけのペースで回すか」だけを持つ（不変条件#3 エンジン純度）。
    /// 乱数は専用 Fork＝本編の乱数列は不変。</para>
    /// </summary>
    public static class SenbatsuQualifierStatsSim
    {
        private const int StepSleepMs = 2;
        private const int PausedPollMs = 16;
        private const int CollectEveryMatches = 48;

        private static readonly int MaxWorkers = BackgroundWork.Parallelism(Math.Max(1, Math.Min(3, Environment.ProcessorCount - 2)));

        private static volatile Task _task;
        private static int _done;
        private static int _nextJob;
        private static volatile int _total;
        private static int _matchesResolved;
        private static readonly ReplayingSchools Unfinished = new ReplayingSchools();

        /// <summary>この学校の打ち直しがまだ終わっていないか（＝帳簿は途中の数字・issue #3427）。</summary>
        public static bool IsReplaying(int schoolId) => Unfinished.Contains(schoolId);

        /// <summary>背景の打ち直しがまだ走っているか。</summary>
        public static bool Running
        {
            get { var t = _task; return t != null && !t.IsCompleted; }
        }

        public static int Done => Volatile.Read(ref _done);
        public static int Total => _total;

        public static float Progress
        {
            get { var total = _total; return total <= 0 ? 1f : Math.Min(1f, (float)Done / total); }
        }

        /// <summary>
        /// センバツ選出校の地区大会成績の打ち直しを開始する（32校確定の直後に1回）。
        /// 既に実測がある校（自校・写し済み・打ち直し済み）は対象から自然に除く（ロード復帰の積み残し＝issue #1116 も同じ作り）。
        /// 去年の地区大会成績は <see cref="RegionalEntry"/> が地区大会の入口で捨てる。
        /// 「秋の道のり」の帳簿だけは、地区大会を通らない校のためにここでも年度で切り替える（同じ年度なら消えない・issue #3002）。
        /// </summary>
        /// <param name="myRegionPlacement">自地区の順位付き出場校ID。</param>
        /// <param name="myRegionMatches">自校が出ず同期で解いた自地区の大会の全カード。null＝自校が対話で戦った（または無い）。</param>
        /// <param name="myRegionViaAutumn">自地区が東京・北海道か。</param>
        /// <param name="myPrefectureMatches">自校が出ず同期で解いた自県の秋季県大会の全カード（null＝自校が対話で戦った）。
        /// 自県の21世紀枠の校（地区大会に出ていない）の道のりを打ち直す入力（issue #1937）。</param>
        public static void Start(
            IReadOnlyList<int> fieldIds, IReadOnlyList<RegionalResult> otherRegions,
            IReadOnlyList<int> myRegionPlacement, IReadOnlyList<BracketMatch> myRegionMatches, bool myRegionViaAutumn,
            IReadOnlyList<BracketMatch> myPrefectureMatches, int yearIndex, ulong seed)
        {
            // ブラウザ版は打ち直さない（甲子園代表の打ち直しと同じ理由・#1588）。大会展望の地区大会成績が空欄になるだけ。
            if (!BackgroundWork.RunsReplays) return;
            EnsureCompleted();   // 前年ぶんが残っていたら先に畳む（同じ帳簿を2本の走りが触らない）

            var stats = NationService.TournamentStats;
            // 去年の「秋の道のり」帳簿を捨てる（東京・北海道・21世紀枠の校を、去年の積み済みの写しで済ませない・#3002-8）。
            // 同じ年度なら何もしない＝自校が地区大会に出た年の積み済みは消えない。
            stats.BeginAutumnQualifier(yearIndex);
            var prefectureResults = new List<AutumnPrefectureResult>(AutumnBackgroundSim.PrefectureResults);
            if (myPrefectureMatches is { Count: > 0 })
                prefectureResults.Add(new AutumnPrefectureResult(
                    NationService.PrefectureId, "", "", Array.Empty<int>(), 0, null, myPrefectureMatches));
            var plan = QualifierStatsSim.PlanRegionalQualifier(
                fieldIds, otherRegions, myRegionPlacement ?? (IReadOnlyCollection<int>)Array.Empty<int>(),
                myRegionMatches, myRegionViaAutumn, prefectureResults,
                NationService.SchoolById, stats, NationService.ManagerSchoolId);
            foreach (var id in plan.CopyFromAutumn) stats.CopyAutumnToRegionalQualifier(id);
            var pending = plan.Replays;
            if (pending.Count == 0) return;

            var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            var rng = new Xoshiro256Random(seed ^ StreamId);
            var brains = new EnemyAiBrainFactory();

            _total = pending.Count;
            Unfinished.Begin(pending.Select(j => j.SchoolId));
            Volatile.Write(ref _done, 0);
            Volatile.Write(ref _nextJob, 0);
            Volatile.Write(ref _matchesResolved, 0);

            // 地区大会（秋）成績の打ち直し＝地区大会の開幕月の気温（Issue #803/#971）。
            var weather = WeatherModel.ForTournament(TournamentEntry.Schedule, TournamentKind.Regional);
            var workers = new Task[MaxWorkers];
            for (var w = 0; w < workers.Length; w++)
            {
                var resolver = new BackgroundMatchResolver(
                    NationService.Rosters, new GameContext { Weather = weather }, yearIndex, stats: null,
                    modernRules: null, calendarYear: calendarYear, brains: brains);
                workers[w] = BackgroundWork.RunSteps(() => Step(pending, stats, rng, yearIndex, resolver));
            }
            _task = Task.WhenAll(workers);
        }

        /// <summary>本編・県予選（KSQP）と衝突しない専用ストリーム識別子（'SBQP'＝SenBatsu Qualifier Pass）。</summary>
        private const ulong StreamId = 0x5342_5150UL;

        /// <summary>1歩＝1校。まだ校が残っていれば true を返す（ブラウザ版はコマごとに少しずつ回す。#1588）。</summary>
        private static bool Step(
            IReadOnlyList<RegionalReplayJob> pending,
            NationTournamentStats stats, IRandomSource rng, int yearIndex, BackgroundMatchResolver resolver)
        {
            PauseGate();

            var idx = Interlocked.Increment(ref _nextJob) - 1;
            if (idx >= pending.Count) return false;

            var job = pending[idx];
            QualifierStatsSim.ReplayPath(
                job.SchoolId, job.Path, NationService.SchoolById, resolver, stats.FoldRegionalQualifier,
                TournamentEntry.Schedule, job.TotalRounds, yearIndex, rng, afterMatch: PauseGate);

            Unfinished.Finish(job.SchoolId);
            Interlocked.Increment(ref _done);
            BackgroundWork.Sleep(StepSleepMs);
            return true;
        }

        private static void PauseGate()
        {
            var m = Interlocked.Increment(ref _matchesResolved);
            if (m % CollectEveryMatches == 0) GC.Collect();

            while (BackgroundWork.Threaded && NationBackgroundSim.Throttle == NationBackgroundSim.SimThrottle.Paused)
                BackgroundWork.Sleep(PausedPollMs);
        }

        /// <summary>打ち直しを完了まで待つ（ロスター変更の前に必ず呼ぶ）。未開始なら即返る。</summary>
        public static void EnsureCompleted()
        {
            var t = _task;
            if (t == null) return;
            try { BackgroundWork.Wait(t); }
            catch (AggregateException e) { UnityEngine.Debug.LogException(e.GetBaseException()); }   // 個々の校の失敗は握り潰す（読み物なので進行は止めない）が、ログは出す（issue #1226）
            _task = null;
            _total = 0;
            Unfinished.Clear();
            Volatile.Write(ref _done, 0);
        }
    }
}
