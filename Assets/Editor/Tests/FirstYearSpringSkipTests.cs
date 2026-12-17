using System.Linq;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 創部した年（新規ゲームの1年目）の春季大会には出ない。出場確認の会話は出さず、マネージャーが見送ったことを伝える
    /// （data/events.yaml の spring_first_year_skip）。2年目以降は従来どおり出場確認が出る。
    /// </summary>
    public class FirstYearSpringSkipTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            EventService.Clear();
        }

        [TearDown]
        public void Cleanup()
        {
            EventService.Clear();
            SaveGameIO.ResetForNewGame();
        }

        [Test]
        public void NewGame_StartsWithThisYearsSpringDeclined()
        {
            Assert.AreEqual(1, GameClock.YearIndex, "前提: 新規ゲームは1年目から");
            Assert.IsTrue(GameSession.Current.SpringDeclinedThisYear, "創部した年の春季大会は最初から辞退");
        }

        [Test]
        public void FirstYear_SpringWeek_ShowsTheSkipNotice_AndDoesNotEnterSpring()
        {
            var cal = new SeasonCalendar();
            Assert.Less(GameClock.Week, cal.SpringEntryAskWeek, "前提: 出場確認の週より前から始まる");

            var seen = new System.Collections.Generic.List<string>();
            for (var i = 0; i < 10 && GameClock.Week < cal.SpringTournamentStartWeek; i++)
            {
                WeekAdvance.FromSideScreen(null);
                seen.AddRange(EventService.Pending.Select(e => e.Id));
                EventService.Clear();
            }
            Assert.GreaterOrEqual(GameClock.Week, cal.SpringTournamentStartWeek, "前提: 春季大会の開幕週まで進めた");

            CollectionAssert.Contains(seen, EventService.SpringFirstYearSkipEventId, "見送りの知らせが出る");
            CollectionAssert.DoesNotContain(seen, "spring_entry", "出場するかは聞かない");
            Assert.IsFalse(GameSession.Current.InTournament && TournamentKindNames.IsSpring(GameSession.Current.Kind),
                "春季県大会に入らない");
            Assert.AreEqual(1, GameSession.Current.SpringDeclinedYear, "見送りは1年目の辞退として残る");
        }
    }
}
