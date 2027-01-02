#if UNITY_EDITOR
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Practice;
using KokoSim.Engine.Season;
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

        /// <summary>
        /// 部員を、起こりうるいちばん多い人数（1学年13人＋スカウト4人の3学年＝51人）まで増やし、ベンチ外の2人を長い名前にする。
        /// Bチームの控え（部員全員）が画面からはみ出さないかを見る用。
        /// </summary>
        public static int FillRoster()
        {
            var c = new RosterCoefficients();
            var all = RosterService.Active.ToList();
            var next = RosterService.NextPlayerId;
            var rng = new Xoshiro256Random(3662UL);
            for (var grade = 1; grade <= 3; grade++)
            {
                var missing = System.Math.Max(0, 17 - all.Count(x => x.Grade == grade));
                foreach (var p in ProspectGenerator.Intake(1, c, rng.Fork((ulong)grade), existingNames: all.Select(x => x.Name).ToList(), fixedCount: missing))
                {
                    p.Id = next++;
                    p.Grade = grade;
                    p.UniformNumber = 0;
                    all.Add(p);
                }
            }
            all[all.Count - 1].Name = "勅使河原　龍之介";
            all[all.Count - 2].Name = "小笠原　虎太朗";
            RosterService.AdoptTransferRoster(all, next);
            UniformNumberAssigner.AutoAssign(RosterService.Active);
            return RosterService.Active.Count;
        }

        /// <summary>今週の練習試合をすべて終えたことにする。</summary>
        public static void SpendThisWeek() => SpendGames(new PracticeMatchCoefficients().MatchesPerWeek);

        /// <summary>今週の練習試合を n 試合終えたことにする。</summary>
        public static void SpendGames(int n) => ManagerService.Practice.Restore(ManagerService.AbsoluteWeek, n);
    }
}
#endif
