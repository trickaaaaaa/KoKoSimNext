using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>観るだけのセンバツは開幕週に組み合わせだけ見せ、翌週に優勝校まで進む（issue #2501）。</summary>
    public class SpectatedSenbatsuWeekTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static int OpenWeek()
            => TournamentDate.OpeningWeek(TournamentEntry.Schedule, new SeasonCalendar(), TournamentKind.SenbatsuKoshien);

        /// <summary>開幕週の1つ前まで進め、自校抜きの32校を控えて発表を済ませる。</summary>
        private static void ReachWeekBeforeOpening()
        {
            // 46週ぶん進めると遅い＝セーブの週だけ書き換えて直前へ飛ぶ。
            var save = SaveGameIO.Capture();
            save.Week = OpenWeek() - 1;
            SaveGameIO.Restore(save);
            Assert.AreEqual(OpenWeek() - 1, GameClock.Week, "前提: 開幕週の1つ前");
            GameSession.Current.SetPendingSenbatsuField(new[] { 5, 6 }, "");
            SenbatsuEntry.Announce();
        }

        [Test]
        public void OpeningWeek_ShowsBracketOnly_NextWeekDecidesChampionBeforeYearChange()
        {
            ReachWeekBeforeOpening();
            var year = GameClock.YearIndex;

            GameClock.Advance(1);   // 開幕週
            Assert.IsTrue(GameSession.Current.HasSpectatedSenbatsu);
            Assert.AreEqual(0, GameSession.Current.SenbatsuDay, "開幕週は進めない");
            Assert.IsNull(GameSession.Current.PendingSenbatsuChampion);
            var runner = GameSession.Current.SenbatsuRunner;
            var rounds = runner.RemainingBracketRounds;
            Assert.AreEqual(5, rounds, "開幕週は32校の1回戦がまだ");

            GameClock.Advance(1);   // 翌週
            Assert.AreEqual(0, runner.RemainingBracketRounds, "翌週に決勝まで解ける");
            Assert.AreEqual(year, GameClock.YearIndex, "年度替わりより前");
            Assert.IsFalse(GameSession.Current.HasSpectatedSenbatsu, "決着して片付く");
        }

        [Test]
        public void SaveAndLoadAfterOpeningWeek_GivesTheSameFinish()
        {
            ReachWeekBeforeOpening();
            GameClock.Advance(1);
            var s = SaveGameIO.Capture();
            SaveGameIO.Restore(s);
            Assert.IsTrue(GameSession.Current.HasSpectatedSenbatsu);
            Assert.AreEqual(0, GameSession.Current.SenbatsuDay);
            GameClock.Advance(1);
            Assert.IsFalse(GameSession.Current.HasSpectatedSenbatsu);
        }
    }
}
