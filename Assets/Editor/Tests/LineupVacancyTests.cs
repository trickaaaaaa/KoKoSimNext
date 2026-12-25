using System.Linq;
using KokoSim.Engine.Season;
using KokoSim.Unity.Lineup;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>背番号1〜9に空きがあっても、スタメンの初期案で同じ選手が2枠に入らない（issue #2922）。</summary>
    public class LineupVacancyTests
    {
        [SetUp]
        public void SetUp()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            GameSession.Current.LastLineup = null;   // 前回スタメンの記憶なし＝初期案を背番号から組む
        }

        [TearDown]
        public void TearDown() => SaveGameIO.ResetForNewGame();

        private static void AssertNoDuplicate()
        {
            var spec = new LineupSettingState().ToLineupSpec();
            var ids = spec.BattingOrder.Select(s => s.Player.Id).ToList();
            Assert.AreEqual(9, ids.Distinct().Count(), "打順の9人が全員別の選手");
            Assert.IsTrue(RosterTeamBuilderAccepts(spec));
        }

        private static bool RosterTeamBuilderAccepts(LineupSpec spec)
        {
            RosterTeamBuilder.BuildFromLineup(spec);
            return true;
        }

        [Test]
        public void VacantNumber_EachOfOneToNine_NoPlayerTwice()
        {
            for (var n = 1; n <= 9; n++)
            {
                SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
                GameSession.Current.LastLineup = null;
                var owner = RosterService.Active.First(p => p.UniformNumber == n);
                owner.UniformNumber = 0;
                AssertNoDuplicate();
            }
        }
    }
}
