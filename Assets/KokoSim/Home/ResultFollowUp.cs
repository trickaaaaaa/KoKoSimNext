namespace KokoSim.Unity.Home
{
    /// <summary>結果の画面（OK）を閉じたあとに最初に出す場面（issue #1845）。</summary>
    public enum ResultFollowUpStep
    {
        None,
        NewTeamFlow,
        Event,
        Banner,
    }

    /// <summary>
    /// 結果の画面を閉じたあとの順番を決める純関数。新チーム発足 → 試合後の会話（ひとこと・MVP・大会の締め）→
    /// 次の大会の開幕バナーの順。優勝して次の大会へ連鎖した試合でも、会話をバナーより先に出す。
    /// 会話を閉じたあとにバナーが残っていれば続けて出す（<see cref="AfterNovelClosed"/>）。
    /// </summary>
    public static class ResultFollowUp
    {
        public static ResultFollowUpStep Decide(bool newTeamPending, bool eventPending, bool bannerPending)
        {
            if (newTeamPending) return ResultFollowUpStep.NewTeamFlow;
            if (eventPending) return ResultFollowUpStep.Event;
            if (bannerPending) return ResultFollowUpStep.Banner;
            return ResultFollowUpStep.None;
        }

        /// <summary>会話を閉じ終えたあと、開幕バナーへ続けるか。</summary>
        public static bool AfterNovelClosed(bool bannerPending) => bannerPending;
    }

    /// <summary>試合日に着いたとき最初に出す場面（issue #3007）。</summary>
    public enum MatchDayFollowUpStep
    {
        None,
        Event,
        MatchDialog,
    }

    /// <summary>
    /// 試合日に着いたときの順番を決める純関数。会話が溜まっていれば種類を問わず先に読ませ、無ければ開始確認。
    /// 読み終えると HomeDashboardController.OnNovelClosed が開始確認へ続ける。
    /// </summary>
    public static class MatchDayFollowUp
    {
        public static MatchDayFollowUpStep Decide(bool reachedMatchDay, bool eventPending)
        {
            if (!reachedMatchDay) return MatchDayFollowUpStep.None;
            return eventPending ? MatchDayFollowUpStep.Event : MatchDayFollowUpStep.MatchDialog;
        }
    }
}
