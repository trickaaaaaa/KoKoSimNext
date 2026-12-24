using System.Linq;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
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

        // ---- 本物の後始末（HomeState.DismissResult）を通す ----

        /// <summary>大会が終わって結果を閉じるところから、夏合宿の週をまたぐまで。</summary>
        private static void DismissTournamentAcrossTheCampWeek(TournamentKind kind, bool champion)
        {
            var camp = new SeasonCalendar().SummerCampWeek;
            At(camp - 1);
            typeof(GameSession).GetProperty(nameof(GameSession.PendingTournamentWrapUp))
                .SetValue(GameSession.Current, new TournamentWrapUp("試験の大会", 14, champion, kind));
            EventService.Clear();
            HomeState.Current.DismissResult();
            Assert.GreaterOrEqual(GameClock.Week, camp, "前提: 夏合宿の週まで進む");
        }

        /// <summary>甲子園に出た年: 合宿は聞かれず、見送り扱い＝結束の上乗せも合宿費も残らない（オーナー決定）。</summary>
        [Test]
        public void KoshienYear_SkipsTheCamp_WithoutCohesionOrCost()
        {
            var before = GameSession.Current.CohesionDelta;
            DismissTournamentAcrossTheCampWeek(TournamentKind.SummerKoshien, champion: false);

            Assert.AreEqual(0, EventService.Pending.Count(e => e.Id == EventService.SummerCampEventId), "合宿を聞かれた");
            Assert.IsTrue(GameSession.Current.CampSkips.Summer, "見送り扱いになっていない＝年度末に合宿費が引かれる");
            Assert.LessOrEqual(GameSession.Current.CohesionDelta, before + 1e-9, "合宿の結束の上乗せが残っている");
        }

        /// <summary>甲子園に出ていない大会の後始末で合宿の週に入ったら、合宿を聞く。</summary>
        [Test]
        public void OtherTournament_AsksAboutTheCamp()
        {
            DismissTournamentAcrossTheCampWeek(TournamentKind.SpringRegional, champion: false);
            Assert.AreEqual(1, EventService.Pending.Count(e => e.Id == EventService.SummerCampEventId), "合宿を聞かれない");
            Assert.IsFalse(GameSession.Current.CampSkips.Summer);
        }
    }
}
