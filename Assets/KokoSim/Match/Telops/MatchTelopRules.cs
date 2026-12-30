namespace KokoSim.Unity.Match.Telops
{
    /// <summary>
    /// 試合テロップを「出すか・いつ出すか」の判定（画面に依らない純関数）。MatchLiveController の分岐から切り出して
    /// EditMode テストで固定する。順番の正典: 判定テロップ・ホームラン・得点 → サヨナラ → ゲームセット。
    /// </summary>
    public static class MatchTelopRules
    {
        /// <summary>
        /// 「タイブレーク」を出すか。タイブレークに入る最初の回の表の頭（その回の最初の打席の最初の球）で、
        /// 1試合に1回だけ。撮影・高速では出さない。その表で既に打席が済んでいるとき（高速のまま入って、強制継投で
        /// 高速が解けた次の打者など）は頭ではないので出さない。
        /// </summary>
        public static bool ShouldShowTieBreak(bool alreadyShown, bool captureMode, bool fastMode,
            bool isTop, int pitchNumberInPa, bool isTieBreakStartInning, bool halfAlreadyHadPlateAppearance)
        {
            if (alreadyShown || captureMode || fastMode) return false;
            if (!isTop || pitchNumberInPa > 1 || !isTieBreakStartInning) return false;
            return !halfAlreadyHadPlateAppearance;
        }

        /// <summary>
        /// 終局の時点でサヨナラの決着か（規定の回以降の裏に後攻が勝ち越して終わった）。裏に後攻がリードで終わる試合は、
        /// その裏の攻撃中に勝ち越した場合しかない（先にリードなら裏は行わない）。
        /// </summary>
        public static bool IsWalkoffAtGameEnd(bool anyHalfShown, bool shownIsTop, int shownInning, int regulationInnings,
            int homeRuns, int awayRuns)
            => anyHalfShown && !shownIsTop && shownInning >= regulationInnings && homeRuns > awayRuns;

        /// <summary>
        /// 高速で進んだ先（最後に打席が済んだ半回）が、画面に最後に映した半回より後か。後なら攻守交代の見出しはそちらで作る
        /// （issue #2419）。入ってすぐ戻したときは、最後の打席が前の半回のことがある＝戻さない。
        /// </summary>
        public static bool IsLaterHalf(int inning, bool isTop, int shownInning, bool shownIsTop)
            => inning > shownInning || (inning == shownInning && shownIsTop && !isTop);

        /// <summary>
        /// 高速モードの掲示板に出す半回。最後に打席が済んだ半回と、画面に最後に映した半回の、後のほう
        /// （半回の先頭打者の途中で高速に入ると、最後に済んだ打席は前の半回になる・issue #2425）。
        /// </summary>
        public static (int Inning, bool IsTop) FastBoardHalf(int lastInning, bool lastIsTop, int shownInning, bool shownIsTop)
            => IsLaterHalf(shownInning, shownIsTop, lastInning, lastIsTop) ? (shownInning, shownIsTop) : (lastInning, lastIsTop);

        /// <summary>
        /// 高速モード中のタイム（ポップアップ・選手能力の見出し）の状況。得点は掲示板へ出した値。塁・アウト・対戦は
        /// 「今の打席」が無いので呼び側で空にする（issue #2472）。
        /// 回・表裏は、伝令や交代が効く半回＝これから始まる半回を出す（オーナー決定 2026-12-24）。掲示板の半回
        /// （<see cref="FastBoardHalf"/>）が終わっていて、次に攻めるのが反対側（<paramref name="nextOffenseIsTop"/>）なら1つ進める
        /// ＝「3回表」の横に次の半回の「攻撃中」が並ばない。
        /// </summary>
        public static (int Inning, bool IsTop, int AwayScore, int HomeScore) FastTimeoutSituation(
            int lastInning, bool lastIsTop, int shownInning, bool shownIsTop, bool nextOffenseIsTop, int postedAway, int postedHome)
        {
            var (inning, isTop) = FastBoardHalf(lastInning, lastIsTop, shownInning, shownIsTop);
            if (isTop != nextOffenseIsTop) (inning, isTop) = isTop ? (inning, false) : (inning + 1, true);
            return (inning, isTop, postedAway, postedHome);
        }

        /// <summary>終局でサヨナラのテロップを予約するか。委任（場面を出さない）・高速・器なしでは出さない。</summary>
        public static bool ShouldQueueSayonara(bool allowWalkoffScene, bool fastMode, bool hasView, bool isWalkoff)
            => allowWalkoffScene && !fastMode && hasView && isWalkoff;

        /// <summary>サヨナラのテロップを今出してよいか。決着の判定テロップ・得点・ホームラン・申告敬遠が済んでから。</summary>
        public static bool CanPlaySayonara(bool gameSetPending, bool sayonaraPending, bool scoreCallOn,
            bool homeRunPlaying, bool pitchCallOn, bool intentionalWalkOn)
            => gameSetPending && sayonaraPending && !scoreCallOn && !homeRunPlaying && !pitchCallOn && !intentionalWalkOn;

        /// <summary>
        /// 自校の優勝が決まって終わったか。優勝がかかった試合（<paramref name="hasTitle"/>）に自校が勝ったときだけ。
        /// </summary>
        public static bool OwnTitleWon(bool hasTitle, bool managerIsAway, int awayRuns, int homeRuns)
            => hasTitle && (managerIsAway ? awayRuns > homeRuns : homeRuns > awayRuns);

        /// <summary>
        /// いま投げている球が三振なら、守っている側の勝ちで試合が終わるか。最後の球を投げた時点では、エンジンの終局の印は
        /// まだ立っていない（次へ進めたときに立つ）ので、回・アウト・点差で決める。
        /// </summary>
        public static bool StrikeoutEndsGame(bool isTop, int inning, int regulationInnings, int outsBefore, int awayRuns, int homeRuns)
            => inning >= regulationInnings && outsBefore >= 2 && (isTop ? homeRuns > awayRuns : awayRuns > homeRuns);

        /// <summary>
        /// 専用の全画面テロップが終わったら結果画面へ進むか。「ゲームセット」だけ。「プレイボール」を見せている間に委任で試合を終えると、
        /// その文字が消えるときにはもう試合が終わっている＝ここで進むと、優勝の場面と号外を飛ばしてしまう。
        /// </summary>
        public static bool TelopEndsTheMatch(GameTelopKind kind, bool gameOver) => gameOver && kind == GameTelopKind.GameSet;

        /// <summary>
        /// 「優勝」のテロップを今出してよいか。得点・ホームラン・サヨナラの表示が済み、喜びの場面があれば輪ができてから。
        /// </summary>
        public static bool CanPlayChampion(bool gameSetPending, bool championPending, bool scoreCallOn, bool homeRunPlaying,
            bool sayonaraPending, bool sayonaraPlaying, bool crowdReady)
            => gameSetPending && championPending && !scoreCallOn && !homeRunPlaying && !sayonaraPending && !sayonaraPlaying && crowdReady;

        /// <summary>「ゲームセット」を今掲げてよいか。得点・ホームランが済み、サヨナラの場面が終わり、サヨナラのテロップも消えてから。</summary>
        public static bool CanShowGameSet(bool gameSetPending, bool scoreCallOn, bool homeRunPlaying,
            bool walkoffReadyForGameSet, bool sayonaraPending, bool sayonaraPlaying, bool ownTitleWon = false)
            => !ownTitleWon && gameSetPending && !scoreCallOn && !homeRunPlaying && walkoffReadyForGameSet && !sayonaraPending && !sayonaraPlaying;
    }
}
