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
    /// 秋の地区大会・神宮大会に出る他県校の「県大会の道のり」の成績を背景スレッドで作り直す（issue #1850・設計書05 §1.4b/§1.5b）。
    /// <see cref="SenbatsuQualifierStatsSim"/> と同型で、1スライス＝出場校1校。
    ///
    /// <para><b>なぜ要るか</b>: 他県の秋季県大会は集計モデル（<see cref="SummerResolution.ChampionsOnly"/>）で順位だけを決めており、
    /// 個人成績を1つも積んでいない。試合中の画面は相手校の選手の<b>通算</b>を出すので、地区大会の1回戦で当たる他県校は全員「—」になる。
    /// 打ち直すのは出場校が実際に勝ち上がった道のりだけ（<see cref="KnockoutPlacement.PathOf(IReadOnlyList{BracketMatch}, int)"/>）。</para>
    ///
    /// <para>積み先は「この秋の道のり」帳簿と通算（<see cref="NationTournamentStats.FoldAutumnQualifier"/>）。帳簿が空でない校は
    /// 飛ばす＝地区大会→神宮大会で同じ校が出ても、ロードを挟んでも二重に積まない。判定は engine
    /// （<see cref="QualifierStatsSim.PendingAutumnJobs"/>）にあり、ここは「いつ・どの順で・どれだけのペースで回すか」だけを持つ。
    /// 乱数は専用 Fork＝本編の乱数列は不変。</para>
    /// </summary>
    public static class AutumnQualifierStatsSim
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

        /// <summary>
        /// 出場校（<paramref name="fieldIds"/>）の県大会の道のりの打ち直しを開始する。地区大会の出場校が決まった直後と
        /// 神宮大会の出場校が決まった直後に呼ぶ。打ち直し済み・自校・自県の校は対象から自然に除く。
        /// 前の走りが残っていれば先に畳む（<see cref="EnsureCompleted"/>）。
        /// </summary>
        public static void Start(IReadOnlyList<int> fieldIds, int yearIndex, ulong seed)
        {
            // ブラウザ版は打ち直さない（他の打ち直しと同じ理由・#1588）。相手の通算が「—」のままになるだけ。
            if (!BackgroundWork.RunsReplays) return;
            EnsureCompleted();

            var stats = NationService.TournamentStats;
            stats.BeginAutumnQualifier(yearIndex);   // 年度が替わったときだけ去年の「積み済み」を捨てる（同じ年の2回目は何もしない）

            var pending = QualifierStatsSim.PendingAutumnJobs(
                fieldIds, AutumnBackgroundSim.PrefectureResults, NationService.SchoolById, stats,
                NationService.PrefectureId, NationService.ManagerSchoolId);
            if (pending.Count == 0) return;

            var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            var rng = new Xoshiro256Random(seed ^ QualifierStatsSim.AutumnStreamId);
            var brains = new EnemyAiBrainFactory();

            _total = pending.Count;
            Unfinished.Begin(pending.Select(j => j.SchoolId));
            Volatile.Write(ref _done, 0);
            Volatile.Write(ref _nextJob, 0);
            Volatile.Write(ref _matchesResolved, 0);

            // 秋季県大会の開幕月の気温（Issue #803/#971）。県大会の汎用ティア球場は集計モデルでは使われないので立てない。
            var weather = WeatherModel.ForTournament(TournamentEntry.Schedule, TournamentKind.Autumn);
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

        /// <summary>1歩＝1校。まだ校が残っていれば true を返す（ブラウザ版はコマごとに少しずつ回す。#1588）。</summary>
        private static bool Step(
            IReadOnlyList<AutumnReplayJob> pending, NationTournamentStats stats, IRandomSource rng,
            int yearIndex, BackgroundMatchResolver resolver)
        {
            PauseGate();

            var idx = Interlocked.Increment(ref _nextJob) - 1;
            if (idx >= pending.Count) return false;

            var job = pending[idx];
            QualifierStatsSim.ReplayPath(
                job.SchoolId, job.Path, NationService.SchoolById, resolver, stats.FoldAutumnQualifier,
                TournamentEntry.Schedule, QualifierStatsSim.RoundsFor(job.Entrants), yearIndex, rng, afterMatch: PauseGate);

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
