using System;
using System.Threading;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Debugging;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// デバッグ開始（issue #2039）。4つの場面それぞれで、入った直後の状態（大会の種別・結果モーダル待ち・控え）と、
    /// プレイヤーが OK を押した（結果を閉じた）あとに本番どおりの会話が積まれることを確かめる。
    /// 手順は <see cref="DebugStartFlow"/> の IEnumerator をここで手で回す（本番は <c>LoadingJob</c> が毎コマ進める）。
    /// 県大会・地区大会を実際に最後まで解くので1本あたり数分かかる。
    /// </summary>
    [Category("Heavy")]
    public class DebugStartTests
    {
        private const int FukuokaId = 39;     // 九州（地区大会を開く地区）
        private const int KanagawaId = 13;

        [SetUp]
        public void SetUp() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void TearDown()
        {
            EventService.Clear();
            SaveGameIO.ResetForNewGame();
        }

        private static DebugStartReport Run(DebugStartRequest req)
        {
            var report = new DebugStartReport();
            var steps = DebugStartFlow.Run(req, report);
            var deadline = DateTime.UtcNow.AddMinutes(14);
            while (steps.MoveNext())
            {
                if (steps.Current is Func<bool> until)
                {
                    while (!until())
                    {
                        Pump();
                        Assert.Less(DateTime.UtcNow, deadline, "裏処理が戻らない");
                    }
                }
                else Pump();
                Assert.Less(DateTime.UtcNow, deadline, "場面に着かない");
            }
            return report;
        }

        private static void Pump()
        {
            MainThreadDispatcher.Drain();
            BackgroundWork.Pump();
            Thread.Sleep(1);
        }

        /// <summary>結果モーダルの OK（本番は HomeDashboardController.OnResultOk が裏処理で回す）。</summary>
        private static void PressResultOk()
        {
            var done = false;
            Assert.IsTrue(BackgroundGameOp.Run(() => HomeState.Current.DismissResult(), () => done = true));
            while (!done) Pump();
            while (BackgroundSims.AnyRunning) Pump();
        }

        private static bool HasQueued(string eventId)
        {
            foreach (var e in EventService.Pending) if (e.Id == eventId) return true;
            return false;
        }

        private static void AssertWaitingOnChampionResult(TournamentKind kind)
        {
            Assert.IsTrue(GameSession.Current.ResultPending, "結果モーダル待ちで止まる");
            Assert.IsNotNull(GameSession.Current.LastOutcome);
            Assert.IsTrue(GameSession.Current.LastOutcome.IsChampion, "優勝した直後");
            Assert.IsNotNull(GameSession.Current.PendingTournamentWrapUp);
            Assert.AreEqual(kind, GameSession.Current.PendingTournamentWrapUp.Kind);
            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode, "大会は終わっている（後始末はOKを押してから）");
        }

        [Test, Timeout(900000)]
        public void Koshien_StopsAfterPrefectureFinal_AndOkEntersKoshienWithDonationAndDraw()
        {
            var report = Run(new DebugStartRequest { Scene = DebugStartScene.Koshien, PrefectureId = KanagawaId });

            Assert.IsTrue(report.Succeeded, report.Error);
            AssertWaitingOnChampionResult(TournamentKind.Summer);

            PressResultOk();

            Assert.IsTrue(GameSession.Current.InTournament);
            Assert.AreEqual(TournamentKind.SummerKoshien, GameSession.Current.Kind);
            Assert.IsTrue(HasQueued("koshien_berth_donation"));
            Assert.IsTrue(HasQueued("koshien_draw"));
        }

        [Test, Timeout(900000)]
        public void Regional_StopsAfterAutumnPrefectureFinal_AndOkQueuesQualifiedScene()
        {
            var report = Run(new DebugStartRequest { Scene = DebugStartScene.Regional, PrefectureId = FukuokaId });

            Assert.IsTrue(report.Succeeded, report.Error);
            AssertWaitingOnChampionResult(TournamentKind.Autumn);

            PressResultOk();

            Assert.IsTrue(HasQueued(RegionalQualifyScene.RegionalEventId), "地区大会へ進む会話");
            Assert.IsTrue(
                GameSession.Current.PendingRegionalOpeningFieldIds.Count > 0
                || (GameSession.Current.InTournament && GameSession.Current.Kind == TournamentKind.Regional),
                "地区大会は開幕待ちか、すぐ開幕している");
        }

        [Test, Timeout(900000)]
        public void Jingu_StopsAfterRegionalFinal_AndOkQueuesQualifiedScene()
        {
            var report = Run(new DebugStartRequest { Scene = DebugStartScene.Jingu, PrefectureId = FukuokaId });

            Assert.IsTrue(report.Succeeded, report.Error);
            AssertWaitingOnChampionResult(TournamentKind.Regional);

            PressResultOk();

            Assert.IsTrue(HasQueued(RegionalQualifyScene.JinguEventId), "神宮大会へ進む会話");
            Assert.IsTrue(
                GameSession.Current.PendingJinguOpeningFieldIds.Count > 0
                || (GameSession.Current.InTournament && GameSession.Current.Kind == TournamentKind.Jingu),
                "神宮大会は開幕待ちか、すぐ開幕している");
        }

        [Test, Timeout(900000)]
        [TestCase(DebugSenbatsuResult.Selected, "senbatsu_berth_donation")]
        [TestCase(DebugSenbatsuResult.NotSelected, SenbatsuAnnounceScene.NotSelectedEventId)]
        [TestCase(DebugSenbatsuResult.Century, SenbatsuAnnounceScene.CenturySelectedEventId)]
        public void Senbatsu_StopsOneWeekBeforeAnnouncement_AndAnnouncementMatchesChosenResult(
            DebugSenbatsuResult result, string expectedEventId)
        {
            var report = Run(new DebugStartRequest
            {
                Scene = DebugStartScene.Senbatsu, PrefectureId = FukuokaId, SenbatsuResult = result,
            });

            Assert.IsTrue(report.Succeeded, report.Error);
            var announceWeek = new SeasonCalendar().SenbatsuAnnounceWeek;
            Assert.AreEqual(announceWeek - 1, GameClock.Week, "選考発表の1週前");
            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode);
            Assert.AreEqual(32, GameSession.Current.PendingSenbatsuFieldIds.Count);
            Assert.AreEqual(result != DebugSenbatsuResult.NotSelected,
                GameSession.Current.PendingSenbatsuFieldIds.Contains(NationService.ManagerSchoolId));
            Assert.IsFalse(EventService.HasPending, "発表より前の会話は残さない");

            HomeState.Current.AdvanceWeek();   // 発表週へ

            Assert.AreEqual(announceWeek, GameClock.Week);
            Assert.IsTrue(HasQueued(expectedEventId), expectedEventId);
        }
    }
}
