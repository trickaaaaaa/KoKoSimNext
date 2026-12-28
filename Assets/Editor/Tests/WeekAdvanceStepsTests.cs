using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 重い節目の週（夏の引退の翌週・年度替わり）は、AI校の全校処理を待つ間もコマを返す（issue #3151）。
    /// 途中でコマを返しても、一気に進めたときと結果は同じ。
    /// </summary>
    public class WeekAdvanceStepsTests
    {
        private static readonly SeasonCalendar Calendar = new SeasonCalendar();

        private static int BeforeSummerRetire => Calendar.SummerRetireWeek;
        private static int LastWeek => Calendar.WeeksPerYear - 1;

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        /// <summary>同じ種の新しいゲームで、部員を生成済みの学校を作ってから、指定の週に置く。</summary>
        private static void StartAt(int week)
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            foreach (var s in NationService.Nation.Schools.Where(s => s.Id % 97 == 0).ToList())
                NationService.Rosters.GetOrBootstrap(s, GameClock.YearIndex);
            var save = SaveGameIO.Capture();
            save.Week = week;
            SaveGameIO.Restore(save);
            GameSeed.Reset(42UL);   // 読み込みは毎回ちがう塩を引く（issue #1855）。2回の週送りを比べるので塩を落とす
            Assert.IsFalse(GameSession.Current.InTournament, "前提: 大会に入っていない");
        }

        private static string Fingerprint() => SaveCodec.Serialize(SaveGameIO.Capture());

        /// <summary>1週を手順で進める。返り値＝コマを返した（別スレッドの段を待った）回数。</summary>
        private static int AdvanceByFrames()
        {
            var waits = 0;
            for (var s = HomeState.Current.AdvanceWeekSteps(); s.MoveNext();)
            {
                Assert.IsTrue(GameClock.Advancing, "途中のコマでは週送り中の印が立っている（画面を切り替えない）");
                if (s.Current is Task t) { waits++; Task.WaitAny(t); }
            }
            return waits;
        }

        [Test]
        public void SummerRetireWeek_ReturnsFramesWhileAiSchoolsGrow_AndEndsTheSame()
            => AssertSameAsAtOnce(BeforeSummerRetire);

        [Test]
        public void YearChange_ReturnsFramesWhileAiSchoolsAdvance_AndEndsTheSame()
            => AssertSameAsAtOnce(LastWeek);

        private static void AssertSameAsAtOnce(int week)
        {
            StartAt(week);
            var before = Fingerprint();
            HomeState.Current.AdvanceWeek();
            var atOnce = Fingerprint();
            Assert.AreNotEqual(before, atOnce, "前提: 週が進んだ");

            StartAt(week);
            Assert.AreEqual(before, Fingerprint(), "前提: 同じ所から始めている");
            Assert.GreaterOrEqual(AdvanceByFrames(), 1, "AI校の処理を待つ間にコマを返す");
            Assert.IsFalse(GameClock.Advancing);
            Assert.IsTrue(atOnce == Fingerprint(), "コマを返しながら進めた結果が、一気に進めた結果と違う");
        }

        [Test]
        public void OrdinaryWeek_DoesNotWait()
        {
            StartAt(1);
            Assert.AreEqual(0, AdvanceByFrames());
            Assert.IsFalse(GameClock.Advancing);
        }

        /// <summary>途中でやめても「週送り中」の印を残さない（残ると画面が切り替わらなくなる）。</summary>
        [Test]
        public void StoppingInTheMiddle_ClearsAdvancing()
        {
            StartAt(BeforeSummerRetire);
            var steps = GameClock.AdvanceSteps();
            Assert.IsFalse(GameClock.Advancing, "まだ始めていない");
            Assert.IsTrue(steps.MoveNext());
            Assert.IsTrue(GameClock.Advancing);
            Task.WaitAny((Task)steps.Current);   // 次のテストへ別スレッドの仕事を残さない
            ((System.IDisposable)steps).Dispose();
            Assert.IsFalse(GameClock.Advancing);
        }
    }
}
