using System.Linq;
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
        public void NewGame()
        {
            // 裏の試合は集計モデルで解く（32校ぶんを実打席で回すと重い）。
            BackgroundWork.SimulateBrowser = true;
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
        }

        [TearDown]
        public void Cleanup()
        {
            BackgroundWork.SimulateBrowser = false;
            SaveGameIO.ResetForNewGame();
        }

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
            var field = NationService.Nation.Schools.Select(x => x.Id).Where(id => id != NationService.ManagerSchoolId).Take(32).ToList();
            Assert.AreEqual(32, field.Count, "前提: 実際と同じ32校");
            GameSession.Current.SetPendingSenbatsuField(field, "");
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
            Assert.Greater(runner.RemainingBracketRounds, 0, "開幕週は1試合も解けていない");
            Assert.AreEqual(32, runner.FieldSize);
            var finalDay = TournamentEntry.Schedule.FinalDay(runner.RemainingBracketRounds, runner.FieldSize);
            Assert.Greater(finalDay, 7, "前提: 決勝の日が1週（7日）を超える（超えないと延長を見張れない）");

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
            var fieldBefore = GameSession.Current.SenbatsuField.Select(x => x.Id).ToList();
            var s = SaveGameIO.Capture();

            GameClock.Advance(1);
            var expected = GameSession.Current.PendingSenbatsuChampion;
            Assert.IsNotNull(expected, "前提: 翌週に優勝校が決まる");

            SaveGameIO.Restore(s);
            Assert.IsTrue(GameSession.Current.HasSpectatedSenbatsu);
            Assert.AreEqual(0, GameSession.Current.SenbatsuDay);
            CollectionAssert.AreEqual(fieldBefore, GameSession.Current.SenbatsuField.Select(x => x.Id).ToList(), "読み直した組み合わせ（出場校の並び）");
            GameClock.Advance(1);
            Assert.IsFalse(GameSession.Current.HasSpectatedSenbatsu);
            Assert.AreEqual(expected, GameSession.Current.PendingSenbatsuChampion, "読み直しても同じ優勝校");

            // 上の比較が乱数の復元漏れを見張れること: 保存した乱数の状態を変えると、優勝校が変わりうる
            var rng = (ulong[])s.Senbatsu.Runner.RngState.Clone();
            bool changed = false;
            for (ulong k = 1; k <= 12 && !changed; k++)
            {
                s.Senbatsu.Runner.RngState = new[] { rng[0] ^ (k * 0x9E3779B97F4A7C15UL), rng[1], rng[2], rng[3] };
                SaveGameIO.Restore(s);
                GameClock.Advance(1);
                changed = GameSession.Current.PendingSenbatsuChampion != expected;
            }
            Assert.IsTrue(changed, "乱数の状態を変えても優勝校が変わらない＝優勝校の比較では復元漏れに気づけない");
        }
    }
}
