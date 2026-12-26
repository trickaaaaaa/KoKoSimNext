#if UNITY_EDITOR
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Lineup;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Debugging
{
    /// <summary>撮影用（screens.yaml の lineup-pitch-limit-2476）。週の球数上限に達した投手が居る場面を作る（issue #2476）。</summary>
    public static class PitchLimitScenes
    {
        /// <summary>
        /// スタメン画面が開いたときの先発に、次の公式戦の前日までに上限いっぱい投げた球数を付ける（本番と同じ台帳）。
        /// 戻り値＝その選手の名前。次の試合が決まっていなければ空。
        /// </summary>
        public static string SpendStarter()
        {
            var next = GameSession.Current.Runner?.PeekNextMatchContext();
            if (next == null) return "";
            var p = Starter();
            next.Context.Ledger.Record(PitcherLedgerKey.For(true, next.Manager.Id, p.Id, p.UniformNumber),
                PlayerMatchResolver.WeeklyPitchLimit, next.Context.MatchDay - 1);
            return p.Name;
        }

        private static DevelopingPlayer Starter()
            => RosterService.Active[new LineupSettingState().BuildView().StartingPitcherIndex];
    }
}
#endif
