using System.Linq;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 引退者0人の年（背番号決定の場面が開かない）の「一桁の背番号」の約束は、
    /// 夏の直後ではなく秋の最初の大会に入るときの背番号で決着する（issue #2541）。
    /// </summary>
    public class SingleDigitPromiseAtAutumnTests
    {
        [SetUp]
        public void SetUp() => SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);

        [TearDown]
        public void TearDown() => SaveGameIO.ResetForNewGame();

        [TestCase(5, ScoutPromiseStatus.Kept)]
        [TestCase(15, ScoutPromiseStatus.Broken)]
        public void NoRetirees_SettledWhenAutumnBegins_NotAfterSummer(int numberBeforeAutumn, ScoutPromiseStatus expected)
        {
            var p = RosterService.Roster.First(x => x.Grade == 1);
            p.Promise = ScoutPromiseKind.SingleDigitNumber;
            p.PromiseStatus = ScoutPromiseStatus.Active;
            p.UniformNumber = 15;

            Assert.IsTrue(SummerRetirementService.OnTournamentEnded(TournamentKind.Summer, isChampion: false));
            Assert.AreEqual(ScoutPromiseStatus.Active, p.PromiseStatus, "夏の直後はまだ決着しない");

            p.UniformNumber = numberBeforeAutumn;   // 夏の後〜秋の前は背番号を直せる
            TournamentEntry.Enter(TournamentKind.Autumn);
            Assert.AreEqual(expected, p.PromiseStatus);
        }
    }
}
