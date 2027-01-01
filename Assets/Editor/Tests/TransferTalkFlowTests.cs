using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Saves;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>学校を選ぶ画面の前に出す校長との会話（issue #3630）。1回だけ出て、読み終えたら選ぶ画面へ進める。</summary>
    public class TransferTalkFlowTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            EventService.Clear();
        }

        [TearDown]
        public void CleanUp()
        {
            ManagerTransferService.Clear();
            EventService.Clear();
        }

        private static void Open(TransferEventKind kind)
        {
            var s = NationService.Nation.Schools.First(x => x.PrefectureId == NationService.PrefectureId);
            ManagerTransferService.Open(new TransferResult(kind,
                new List<TransferCandidate> { new TransferCandidate(s.Id, s.Name, s.PrefectureId, s.DistrictId, s.Strength, s.Fame) },
                CanStay: kind != TransferEventKind.ForcedTransfer));
        }

        [TestCase(TransferEventKind.TeacherInvited, 1, TransferTalk.InvitedByKoshien)]
        [TestCase(TransferEventKind.TeacherInvited, 0, TransferTalk.InvitedByFame)]
        [TestCase(TransferEventKind.ForcedTransfer, 0, TransferTalk.Forced)]
        [TestCase(TransferEventKind.FreeAgentOffer, 0, TransferTalk.Offer)]
        public void Talk_ComesOnce_ThenTheOfferIsStillWaiting(TransferEventKind kind, int koshien, string expected)
        {
            ManagerService.Manager.KoshienAppearances = koshien;
            Open(kind);
            Assert.That(EventService.HasPending, Is.False, "判定のときには積まない（間に年度のまとめが入る）");

            Assert.That(ManagerTransferService.RaiseTalk(), Is.True);
            Assert.That(EventService.Peek().Id, Is.EqualTo(expected));
            Assert.That(ManagerTransferService.TalkWaiting, Is.True);
            Assert.That(ManagerTransferService.RaiseTalk(), Is.False, "途中で画面を離れて戻っても、もう1つは積まない");
            Assert.That(EventService.Mark(), Is.EqualTo(1));

            EventService.Complete();
            Assert.That(ManagerTransferService.TalkWaiting, Is.False);
            Assert.That(ManagerTransferService.Pending, Is.True, "読み終えても、選ぶ画面はまだ待っている");
            Assert.That(ManagerTransferService.RaiseTalk(), Is.False);
            var view = ManagerTransferService.BuildView();
            Assert.That(view.Offers.Count, Is.EqualTo(1));
            Assert.That(view.Lead.Contains("今の学校に残ることもできます"), Is.EqualTo(kind != TransferEventKind.ForcedTransfer));
            Assert.That(view.StayLabel, Is.EqualTo(kind == TransferEventKind.TeacherInvited ? "教員のままでいる" : "残る"));
        }

        /// <summary>就任の誘いを断ると教員のまま。受けるとフリー監督（オーナー決定 2027-01-01）。フリーの監督が誘いを断っても、フリーのまま。</summary>
        [Test]
        public void DecliningTheInvitation_KeepsTheManagerATeacher()
        {
            var m = ManagerService.Manager;
            Assume.That(m.Status, Is.EqualTo(ManagerStatus.Teacher));
            Open(TransferEventKind.TeacherInvited);
            Assert.That(ManagerTransferService.Confirm(null), Is.True);
            Assert.That(ManagerTransferService.Pending, Is.False);
            Assert.That(m.Status, Is.EqualTo(ManagerStatus.Teacher));
            Assert.That(m.FreeInviteDeclined, Is.True);

            Open(TransferEventKind.TeacherInvited);
            var target = ManagerTransferService.BuildView().Offers[0].SchoolId;
            Assert.That(ManagerTransferService.Confirm(target), Is.True);
            Assert.That(ManagerService.Manager.Status, Is.EqualTo(ManagerStatus.Free));

            Open(TransferEventKind.FreeAgentOffer);
            ManagerTransferService.Confirm(null);
            Assert.That(ManagerService.Manager.Status, Is.EqualTo(ManagerStatus.Free));
        }

        [Test]
        public void NoDecision_NoTalk()
        {
            ManagerTransferService.Open(TransferResult.Stayed);
            Assert.That(ManagerTransferService.RaiseTalk(), Is.False);
            Assert.That(EventService.HasPending, Is.False);
        }

        /// <summary>先に溜まっている会話があっても、転任の会話を先に読む（会話のすぐ後に選ぶ画面が続く）。</summary>
        [Test]
        public void Talk_GoesAheadOfOtherWaitingTalks()
        {
            EventService.PushMilestone("media_coverage");
            Open(TransferEventKind.FreeAgentOffer);
            ManagerTransferService.RaiseTalk();
            Assert.That(EventService.Peek().Id, Is.EqualTo(TransferTalk.Offer));
        }

        /// <summary>会話を入れても、判定の結果（種別・候補の並び）は変わらない。</summary>
        [Test]
        public void Talk_DoesNotTouchTheDecision()
        {
            Open(TransferEventKind.TeacherInvited);
            var before = new SaveState(); ManagerTransferService.Capture(before);
            ManagerTransferService.RaiseTalk();
            var after = new SaveState(); ManagerTransferService.Capture(after);
            Assert.That(after.ManagerTransferKind, Is.EqualTo(before.ManagerTransferKind));
            Assert.That(after.ManagerTransferCandidates, Is.EqualTo(before.ManagerTransferCandidates));
        }

        /// <summary>会話を読んだ後のセーブ＝読み直しても会話は出ず、そのまま選ぶ画面へ。会話を入れる前の版のセーブ＝1回だけ会話を出して進む。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void Restored_NeverRepeatsTheTalk_AndNeverGetsStuck(bool talked)
        {
            Open(TransferEventKind.ForcedTransfer);
            var s = new SaveState(); ManagerTransferService.Capture(s);
            s.ManagerTransferTalked = talked;
            ManagerTransferService.Restore(s);

            Assert.That(ManagerTransferService.Pending, Is.True);
            Assert.That(ManagerTransferService.RaiseTalk(), Is.EqualTo(!talked));
            if (!talked) EventService.Complete();
            Assert.That(ManagerTransferService.RaiseTalk(), Is.False);
            Assert.That(ManagerTransferService.BuildView().Offers.Count, Is.EqualTo(1));
        }
    }
}
