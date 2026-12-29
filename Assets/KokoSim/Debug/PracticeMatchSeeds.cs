#if UNITY_EDITOR
using System.Linq;
using KokoSim.Engine.Practice;
using KokoSim.Unity.Practice;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Debugging
{
    /// <summary>撮影レシピ（screens.yaml の call:／read:）から、練習試合の画面の状態を作る。乱数は本番と同じ種だけを使う。</summary>
    public static class PracticeMatchSeeds
    {
        /// <summary>受けてくれそうな学校と n 試合を最後まで行う（週の枠は戻すので、同じ週に何試合でもできる）。</summary>
        public static string Play(int n)
        {
            var g = GameSession.Current;
            var own = PracticeMatchState.OwnTier(NationService.ManagerSchool());
            var done = 0;
            // 同じランクに偏らないよう、校IDを散らした順に当たる
            foreach (var s in NationService.PrefectureSchools.Where(s => OpponentRank.Of(s) <= own + 2).OrderBy(s => s.Id * 7919 % 101).ToList())
            {
                if (done >= n) break;
                ManagerService.Practice.Restore(null);
                g.EnterPracticeMatchFlow(s, ManagerService.AbsoluteWeek);
                var o = g.BeginPracticeMatch();
                if (o?.Live == null)
                {
                    g.ClearPracticeMatchFlow();
                    continue;
                }
                g.CompletePracticeMatch(o.Live.Progression.FinishRemaining());
                done++;
            }
            ManagerService.Practice.Restore(null);
            return done + "試合";
        }

        /// <summary>「格上に挑む」の上から、断られるまで申し込む（受けてもらえた申し込みは取り消す）。</summary>
        public static string RequestUntilRefused()
        {
            var state = new PracticeMatchState();
            state.SelectAim(PracticeAim.Stronger);
            foreach (var c in state.BuildView().Cards)
            {
                state.Request(c.SchoolId);
                if (ManagerService.Practice.WasRefused(c.SchoolId, ManagerService.AbsoluteWeek)) return c.Name;
                GameSession.Current.ClearPracticeMatchFlow();
            }
            return "";
        }

        /// <summary>今週の練習試合を終えたことにする。</summary>
        public static void SpendThisWeek() => ManagerService.Practice.Restore(ManagerService.AbsoluteWeek);
    }
}
#endif
