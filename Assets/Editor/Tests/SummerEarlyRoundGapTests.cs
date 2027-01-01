using System.Reflection;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 夏の県大会は、序盤の回戦の後を空けた日程で進む（issue #3616）。日数そのものは engine の TournamentScheduleTests が見る。
    /// ここは、大会に入る口と、途中のセーブから戻る口が、どちらも同じ日程を渡しているかを見張る
    /// （片方だけだと、読み直した大会の次戦までの間隔が変わる）。
    /// </summary>
    public class SummerEarlyRoundGapTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
        }

        private static TournamentSchedule ScheduleInUse()
            => (TournamentSchedule)GameSession.Current.Runner.GetType().GetField("_schedule", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(GameSession.Current.Runner);   // 勝ち抜き戦もリーグ戦（秋の予選）も同じ名前で持つ

        [TestCase(TournamentKind.Summer)]
        [TestCase(TournamentKind.Autumn)]
        public void EnteringAndRestoring_UseTheSameSchedule(TournamentKind kind)
        {
            TournamentEntry.Enter(kind);
            Assert.That(GameSession.Current.InTournament, "前提: 大会に入っている");
            var expected = TournamentEntry.Schedule.For(GameSession.Current.Kind);   // 秋は地区予選から始まる県がある
            Assert.That(ScheduleInUse(), Is.EqualTo(expected));
            Assert.That(expected.Equals(TournamentEntry.Schedule), Is.EqualTo(kind != TournamentKind.Summer), "空けるのは夏だけ");

            var saved = new SaveState();
            GameSession.Current.Capture(saved);
            var day = GameSession.Current.Runner.NextMatchDay;
            TournamentEntry.RestoreRunner(saved.Tournament);
            Assert.That(ScheduleInUse(), Is.EqualTo(expected));
            Assert.That(GameSession.Current.Runner.NextMatchDay, Is.EqualTo(day));
        }
    }
}
