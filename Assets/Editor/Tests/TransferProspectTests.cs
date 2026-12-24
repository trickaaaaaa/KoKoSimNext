using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>転任した年の入部予定者（issue #2542）。確定週以降の転任で名簿が作り直され、旧校と別の学年になる。</summary>
    public class TransferProspectTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
        }

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static void SetWeek(int week)
        {
            var s = new SaveState { Week = week, YearIndex = GameClock.YearIndex };
            GameClock.Restore(s);
        }

        private static void Transfer()
        {
            var target = NationService.Nation.Schools.First(s => s.PrefectureId != NationService.DefaultPrefectureId);
            ManagerTransferService.Restore(new SaveState
            {
                ManagerTransferPending = true,
                ManagerTransferKind = (int)TransferEventKind.BecameFreeAgent,
                ManagerTransferCandidates = new List<TransferCandidate>
                {
                    new TransferCandidate(target.Id, target.Name, target.PrefectureId, target.DistrictId, target.Strength, target.Fame),
                },
            });
            Assert.IsTrue(ManagerTransferService.Confirm(target.Id), "転任が確定しない");
        }

        [Test]
        public void TransferAtConfirmWeek_BuildsProspectsForNextYear()
        {
            SetWeek(46);
            var year = GameClock.YearIndex;
            Transfer();
            Assert.IsTrue(ProspectService.HasPending, "転任先の入部予定者が出ていない");
            Assert.AreEqual(year + 1, ProspectService.Current.YearIndex);
            Assert.IsNotEmpty(ProspectService.Current.Players);
        }

        [Test]
        public void TransferBeforeConfirmWeek_LeavesProspectsEmpty()
        {
            SetWeek(30);
            Transfer();
            Assert.IsFalse(ProspectService.HasPending, "確定週より前の転任で予定者を作ってはいけない");
        }

        [Test]
        public void TransferSalt_GivesDifferentClassFromOldSchool()
        {
            SetWeek(46);
            var next = GameClock.YearIndex + 1;
            var before = RosterService.YearRng(next).NextUInt64();
            Transfer();
            var after = RosterService.YearRng(next).NextUInt64();
            Assert.AreNotEqual(before, after, "転任先でも旧校と同じ乱数列になっている");
        }

        [Test]
        public void WithoutTransfer_YearRngIsUnchanged()
        {
            const int year = 3;
            var expected = new KokoSim.Engine.Core.Xoshiro256Random(GameSeed.Master ^ (0x5535_0000UL ^ (ulong)year)).NextUInt64();
            Assert.AreEqual(expected, RosterService.YearRng(year).NextUInt64(), "転任していない進行の乱数列が変わった");
        }

        [Test]
        public void ProspectsShownAfterTransfer_JoinInApril()
        {
            SetWeek(46);
            var next = GameClock.YearIndex + 1;
            Transfer();
            var shown = ProspectService.Current.Players.Select(p => p.Name).ToList();
            Assert.IsNotEmpty(shown);
            RosterService.AdvanceYear(next);
            var joined = RosterService.Roster.Where(p => p.Grade == 1).Select(p => p.Name).ToList();
            CollectionAssert.AreEquivalent(shown, joined, "3月に見せた予定者がそのまま入部していない");
        }
    }
}
