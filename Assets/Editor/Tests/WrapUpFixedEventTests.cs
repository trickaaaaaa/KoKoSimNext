using System.Linq;
using KokoSim.Engine.Saves;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>大会の後始末で着いた週の固定イベントが積まれる（issue #2495）。甲子園に出た年は夏合宿を出さない。</summary>
    public class WrapUpFixedEventTests
    {
        [SetUp]
        public void SetUp()
        {
            SaveGameIO.ResetForNewGame();
            EventService.Clear();
        }

        [TearDown]
        public void TearDown() => EventService.Clear();

        private static void At(int week) => GameClock.Restore(new SaveState { YearIndex = 2, Week = week });

        [Test]
        public void SummerCampWeek_QueuesCamp_OnlyOncePerYear()
        {
            At(18);
            EventService.RunFixedWeek(skipSummerCamp: false);
            Assert.AreEqual(1, EventService.Pending.Count(e => e.Id == EventService.SummerCampEventId));
            EventService.RunFixedWeek(skipSummerCamp: false);
            Assert.AreEqual(1, EventService.Pending.Count(e => e.Id == EventService.SummerCampEventId), "同じ年に二度出た");
        }

        [Test]
        public void SummerCampWeek_KoshienYear_QueuesNoCamp()
        {
            At(18);
            EventService.RunFixedWeek(skipSummerCamp: true);
            Assert.AreEqual(0, EventService.Pending.Count(e => e.Id == EventService.SummerCampEventId));
        }

        [Test]
        public void GraduationWeek_QueuesGraduation()
        {
            At(49);
            EventService.RunFixedWeek(skipSummerCamp: false);
            Assert.AreEqual(1, EventService.Pending.Count(e => e.Id == "graduation"));
        }
    }
}
