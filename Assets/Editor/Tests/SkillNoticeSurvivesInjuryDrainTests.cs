using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 公式戦の活躍で特殊能力が付いた・克服した知らせが、同じ試合の怪我の知らせがあっても消えない（issue #2498）。
    /// 試合後の本物の経路（HomeState.PushMatchFeed）を通し、通知フィードの行と会話の両方を見る。
    /// </summary>
    public class SkillNoticeSurvivesInjuryDrainTests
    {
        [SetUp]
        public void NewGame() { SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL); EventService.Clear(); }

        [TearDown]
        public void Cleanup() { EventService.Clear(); SaveGameIO.ResetForNewGame(); }

        private static List<T> Notices<T>(string field)
        {
            var f = typeof(GameSession).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(f, field + " が無い");
            return (List<T>)f.GetValue(GameSession.Current);
        }

        [Test]
        public void MatchFeed_ShowsBothTheInjuryAndTheSkillChange()
        {
            var hurt = RosterService.Roster[0];
            var skilled = RosterService.Roster[1];
            Notices<MatchInjuryOutcome>("_injuryNotices").Add(new MatchInjuryOutcome(
                hurt.Id, hurt.Name, default, default, default, InjurySeverity.Minor, 2));
            Notices<SkillChangeNotice>("_skillNotices").Add(
                new SkillChangeNotice(skilled, Skill.Lazy, SkillChangeKind.Overcome, SkillChangeCause.Match));

            var outcome = new PlayerMatchOutcome(false, "相手高校", Tier.D, 1, 2, "1回戦", false);
            typeof(HomeState).GetMethod("PushMatchFeed", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(HomeState.Current, new object[] { outcome, null });

            var feed = HomeState.Current.BuildView().Feed;
            Assert.IsTrue(feed.Any(x => x.PlayerId == hurt.Id), "怪我の行が無い");
            Assert.IsTrue(feed.Any(x => x.PlayerId == skilled.Id && x.When == "本日"), "特殊能力の行が無い");
            var notice = new SkillChangeNotice(skilled, Skill.Lazy, SkillChangeKind.Overcome, SkillChangeCause.Match);
            Assert.IsTrue(EventService.Pending.Any(e => e.Id == SkillChangeText.EventId(notice)), "特殊能力の会話が無い");
        }
    }
}
