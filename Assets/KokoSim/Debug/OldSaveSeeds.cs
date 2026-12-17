#if UNITY_EDITOR
using System.Collections.Generic;
using System.Reflection;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Debugging
{
    /// <summary>
    /// 撮影レシピ（screens.yaml の call:）から作る特別な状態（issue #2366）。古いセーブ（自校名が「高校」なしの幹で焼かれていた頃）と
    /// 同じ記録・週の上限いっぱいの会話が溜まったところへ練習試合で掴んだ通知が来た状態。
    /// </summary>
    public static class OldSaveSeeds
    {
        /// <summary>歴代の優勝校へ、自校の優勝を幹の校名で1件足す。</summary>
        public static void AddStemChampion()
        {
            var stem = SchoolNames.Stem(NationService.ManagerSchoolName);
            GameSession.Current.History.Add(new TournamentHistoryEntry(
                1, TournamentKind.Summer, "決勝", true, NationService.ManagerSchoolId, stem, NationService.PrefectureId));
        }

        /// <summary>
        /// 週の上限（3件）いっぱいまで会話を積み、先頭の部員が練習試合で掴んだ通知を貯める。ホームを開くと、通知の行が最初の描画に載り、
        /// 会話は上限で落ちずにキューへ入る。
        /// </summary>
        public static void PushPracticeGraspWithFullQueue()
        {
            var p = RosterService.Roster[0];
            for (var i = 0; i < 3; i++) EventService.Push("growth_slump", p.Name, null, i);
            var field = typeof(GameSession).GetField("_practiceGraspNotices", BindingFlags.Instance | BindingFlags.NonPublic);
            var list = (List<GrowthNotice>)field.GetValue(GameSession.Current);
            list.Add(new GrowthNotice(p, GrowthEventType.PracticeGrasp, AbilityKind.Contact)
            {
                Gains = new[] { new AbilityGain(AbilityKind.Contact, 2), new AbilityGain(AbilityKind.Power, 2) },
                Domain = GrowthDomain.Batting,
            });
        }
    }
}
#endif
