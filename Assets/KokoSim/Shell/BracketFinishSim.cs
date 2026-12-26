using System;
using System.Threading;
using System.Threading.Tasks;
using KokoSim.Engine.Nation.Tournaments;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 自校敗退直後、残りブラケット（自校非関与の裏カード）を「スライス駆動」でバックグラウンドスレッドで
    /// 消化する（issue #529）。旧 TournamentRunner.FinishBracketInBackground は名前に反して同期の while
    /// ループで、一回戦負け（残り試合数が最大）のとき試合結果画面の「閉じる」を押しても長時間ホームへ
    /// 遷移しなかった（BackgroundGameOp.Run の work がこのループを含んだまま完了まで戻らなかったため）。
    ///
    /// <see cref="NationBackgroundSim"/>（#208）と同型: TournamentRunner.StepBracketResolution を1ラウンド
    /// ずつ呼び、合間で NationBackgroundSim.Throttle（ライブ試合中は Paused）を見て小休止する。エンジンは
    /// Unity 非依存でスレッド安全＝背景スレッドから安全に呼べる。完了したら onComplete をメインスレッドへ
    /// 積んで呼ぶ（FoldTournament の確定は GameSession 側の責務）。
    /// </summary>
    public static class BracketFinishSim
    {
        private const int StepSleepMs = 2;     // ラウンド間でメインへ時間を譲る（#208 と同じ作法）。
        private const int PausedPollMs = 16;

        /// <summary>解き直し（Drain）を直列にする錠。完了通知（メイン）と畳み込み（裏スレッド）が同じ進行体を同時に進めない（issue #3011）。</summary>
        internal static readonly object DrainLock = new object();

        private static volatile Task _task;
        private static int _done;            // Interlocked。消化済みラウンド数（進捗バーの分子）。
        private static volatile int _total;  // 敗退時点の残りラウンド数（進捗バーの母数）。

        /// <summary>背景消化がまだ走っているか（進捗オーバーレイの表示判定に使う）。</summary>
        public static bool Running
        {
            get { var t = _task; return t != null && !t.IsCompleted; }
        }

        /// <summary>消化済みラウンド数。</summary>
        public static int Done => Volatile.Read(ref _done);

        /// <summary>敗退時点の残りラウンド数（0＝未開始）。</summary>
        public static int Total => _total;

        /// <summary>進捗（0..1）。未開始・母数0のときは 1（＝完了扱いで表示しない）。</summary>
        public static float Progress
        {
            get { var total = _total; return total <= 0 ? 1f : Math.Min(1f, (float)Done / total); }
        }

        /// <summary>
        /// 自校敗退直後に呼ぶ。<paramref name="runner"/> の残りブラケットをラウンド単位で背景消化し、
        /// 完了したら <paramref name="onComplete"/> をメインスレッドで呼ぶ（<see cref="MainThreadDispatcher"/> 経由）。
        /// 既に消化不要（優勝時・現役時）なら即座に <paramref name="onComplete"/> を呼んで返る。
        /// </summary>
        public static void Start(ITournamentRunner runner, Action onComplete)
        {
            if (runner == null || !runner.BracketResolutionPending)
            {
                onComplete?.Invoke();
                return;
            }

            _total = runner.RemainingBracketRounds;
            Volatile.Write(ref _done, 0);
            // 計測（issue #2240）: 負けた後に記録した裏カードの数と、そのうちキャッシュに無く新たに解いた数
            // （差＝自校の試合の前後の先読みで済んでいた数。先読みの途中だったカードが負けた後に終わった分は新たに解いた側に入らない）。
            var knockout = runner as TournamentRunner;
            var computedBefore = knockout?.BackgroundCardsComputed ?? 0;
            var matchesBefore = runner.BuildBracketView().Matches.Count;
            _task = StartCore(
                () => Step(runner),
                () => runner.BracketResolutionPending,
                runner.DrainBracketResolution,
                () =>
                {
                    WrapUpTimings.Count("2' 負けた後に記録した残りの試合", runner.BuildBracketView().Matches.Count - matchesBefore);
                    if (knockout != null)
                        WrapUpTimings.Count("2' そのうち負けた後に新たに解いた試合", knockout.BackgroundCardsComputed - computedBefore);
                    onComplete?.Invoke();
                });
        }

        /// <summary>
        /// 背景消化の本体（テストから進行体なしで回せるよう、進行体への依存を関数で受ける）。
        /// 先行 Task の例外は継続の中でログに出す（issue #1226・#3011）。まだ決着していなければ
        /// メインスレッドで残りを解き直してから <paramref name="onComplete"/> を呼ぶ＝決勝の無いまま畳まない
        /// （解き直しても結果は同じ＝決定論）。
        /// </summary>
        internal static Task StartCore(Func<bool> step, Func<bool> pending, Action drain, Action onComplete)
        {
            return BackgroundWork.RunSteps(step).ContinueWith(t =>
            {
                if (t.IsFaulted && t.Exception != null)
                    UnityEngine.Debug.LogException(t.Exception.GetBaseException());   // 継続側の Task だけを持つと例外が EnsureCompleted に届かない（issue #3011）
                MainThreadDispatcher.Enqueue(() =>
                {
                    try { lock (DrainLock) { if (pending()) drain(); } }
                    catch (Exception e) { UnityEngine.Debug.LogException(e); }
                    _task = null;
                    _total = 0;
                    onComplete?.Invoke();
                });
            }, TaskContinuationOptions.ExecuteSynchronously);
        }

        /// <summary>1歩＝1ラウンド。まだラウンドが残っていれば true を返す（ブラウザ版はコマごとに少しずつ回す。#1588）。</summary>
        private static bool Step(ITournamentRunner runner)
        {
            if (!runner.BracketResolutionPending) return false;

            // ライブ試合中（他画面で練習試合の観戦等）は新しいラウンドへ進まず待つ（#208 と同じ作法）。
            while (BackgroundWork.Threaded && NationBackgroundSim.Throttle == NationBackgroundSim.SimThrottle.Paused)
                BackgroundWork.Sleep(PausedPollMs);

            // 残りカードはフルシム（1試合に数百ms）なので、ラウンドの裏カードを先に並列で温めてから本解決する
            // （本解決はキャッシュ命中で即返る。結果は逐次と一致＝BackgroundPrefetchTests・issue #1747）。
            using (WrapUpTimings.Measure("2' 残りブラケットの1ラウンド（先読み＋本解決）", 1))
            {
                runner.PrefetchCurrentRoundBackgroundCards(BackgroundWork.PrefetchParallelism);
                runner.StepBracketResolution();
            }
            Interlocked.Increment(ref _done);
            BackgroundWork.Sleep(StepSleepMs);   // 区画間で必ずメインスレッドへ時間を譲る。
            return runner.BracketResolutionPending;
        }

        /// <summary>
        /// 残りブラケット消化を完了まで待つ（年度またぎ・AI校の代替わり等、ロスター変更の前に必ず呼ぶ。
        /// 背景消化とロスター変更が重ならないようにするため）。未開始なら即返る。
        /// </summary>
        public static void EnsureCompleted()
        {
            var t = _task;
            if (t == null) return;
            try { BackgroundWork.Wait(t); }
            catch (AggregateException e) { UnityEngine.Debug.LogException(e.GetBaseException()); }   // 個々の失敗は握り潰す（大会全体は継続）が、ログは出す（issue #1226）
            _task = null;
            _total = 0;
        }
    }
}
