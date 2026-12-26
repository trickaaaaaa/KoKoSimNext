using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>新規ゲーム・ロードで前の進行の地方大会新聞の材料を捨てる（issue #3012）。</summary>
    public class NewspaperServiceClearTests
    {
        [SetUp]
        public void Setup() => NewspaperService.Clear();

        [TearDown]
        public void TearDown() => NewspaperService.Clear();

        private static void AddFinal()
        {
            var a = new School { Id = 1, Name = "前の進行A", PrefectureId = 0, Strength = 50 };
            var b = new School { Id = 2, Name = "前の進行B", PrefectureId = 0, Strength = 50 };
            NewspaperService.AddForTest(new BackgroundGameReport(1, false, a, b, new GameResult
            {
                AwayName = a.Name, HomeName = b.Name, AwayRuns = 3, HomeRuns = 1,
                InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
            }));
        }

        [Test]
        public void Control_PendingMaterialIsDrained()
        {
            AddFinal();
            Assert.That(NewspaperService.Drain(), Is.Not.Empty);
        }

        [Test]
        public void ResetForNewGame_DiscardsPendingMaterial()
        {
            AddFinal();
            GameSession.Current.ResetForNewGame();
            Assert.That(NewspaperService.Drain(), Is.Empty);
        }

        [Test]
        public void LoadWithoutTournament_DiscardsPendingMaterial()
        {
            AddFinal();
            // ロード（Restore）は先頭近くで ClearTransient を通る。大会中でないセーブはその後 Attach されない。
            typeof(GameSession).GetMethod("ClearTransient",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(GameSession.Current, null);
            Assert.That(NewspaperService.Drain(), Is.Empty);
        }
    }
}
