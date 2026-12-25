using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Career;
using KokoSim.Engine.Career.Draft;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>転任しても前の学校の状態が付いてこない（issue #2559）。</summary>
    public class TransferSchoolStateTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
        }

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static bool Open(School target)
        {
            ManagerTransferService.Restore(new SaveState
            {
                ManagerTransferPending = true,
                ManagerTransferKind = (int)TransferEventKind.BecameFreeAgent,
                ManagerTransferCandidates = new List<TransferCandidate>
                {
                    new TransferCandidate(target.Id, target.Name, target.PrefectureId, target.DistrictId, target.Strength, target.Fame),
                },
            });
            return ManagerTransferService.Confirm(target.Id);
        }

        private static void Dirty()
        {
            GameSession.Current.AddCohesion(-10);
            GameSession.Current.AddPendingMatchPressure(5);
            TrainingBoostService.Add("test_club", 1.1, 4, 0);
            NationService.YearLedger.Add(NationService.ManagerSchoolId, 4);
            NationService.YearLedger.SetChampion(NationService.ManagerSchoolId);
        }

        [Test]
        public void Transfer_ResetsSchoolState_AndMovesLedgerToOldSchool()
        {
            var target = NationService.Nation.Schools.First();
            Dirty();
            Assert.AreNotEqual(0.0, GameSession.Current.CohesionDelta, "前提: ΔU が動いている");

            Assert.IsTrue(Open(target));

            Assert.AreEqual(0.0, GameSession.Current.CohesionDelta);
            Assert.AreEqual(0, GameSession.Current.PendingMatchPressure);
            Assert.IsFalse(TrainingBoostService.Active.Any(b => b.PlayerId == 0));
            Assert.AreEqual(0, NationService.YearLedger.WinsOf(NationService.ManagerSchoolId));
            var oldId = NationService.YearLedger.ChampionId;
            Assert.AreNotEqual(NationService.ManagerSchoolId, oldId, "王者は旧校のIDへ");
            Assert.AreEqual(4, NationService.YearLedger.WinsOf(oldId));
        }

        [Test]
        public void Transfer_DoesNotFlagArrivingRosterAsNewDraftCandidates_AndKeepsHistory()
        {
            var target = NationService.Nation.Schools.OrderByDescending(x => x.Strength).First();
            DraftService.RefreshBands();   // 旧校の基準
            var history = DraftService.History;

            Assert.IsTrue(Open(target));
            Assert.IsTrue(DraftService.Evaluate().Any(e => e.Band != DraftRankBand.None),
                "前提: 転任先に候補級の選手が居る");
            DraftService.RefreshBands();   // 転任後の最初の週送り

            Assert.AreEqual(0, DraftService.PendingChanges.Count, "転任時点の候補は候補入りにならない");
            Assert.AreEqual(0, DraftService.DrainChanges().Count, "通知（会話の元）も0件");
            Assert.AreSame(history, DraftService.History, "教え子名鑑は消えない");
        }

        [Test]
        public void Transfer_StillFlagsPlayerWhoBecomesCandidateAfterwards()
        {
            var target = NationService.Nation.Schools.OrderByDescending(x => x.Strength).First();
            Assert.IsTrue(Open(target));
            var cand = DraftService.Evaluate().First(e => e.Band != DraftRankBand.None);

            // 転任後の基準から1人だけ「圏外だった」ことにする＝転任後に本当に候補入りした選手
            var f = typeof(DraftService).GetField("_bands", BindingFlags.NonPublic | BindingFlags.Static);
            var bands = (Dictionary<int, DraftRankBand>)f.GetValue(null);
            bands[cand.PlayerId] = DraftRankBand.None;
            DraftService.RefreshBands();

            Assert.AreEqual(1, DraftService.PendingChanges.Count);
            Assert.AreEqual(cand.PlayerId, DraftService.PendingChanges[0].PlayerId);
        }

        [Test]
        public void Stay_KeepsSchoolState()
        {
            Dirty();
            ManagerTransferService.Restore(new SaveState
            {
                ManagerTransferPending = true,
                ManagerTransferKind = (int)TransferEventKind.BecameFreeAgent,
                ManagerTransferCandidates = new List<TransferCandidate>(),
            });
            Assert.IsTrue(ManagerTransferService.Confirm(null));

            Assert.AreNotEqual(0.0, GameSession.Current.CohesionDelta);
            Assert.AreEqual(5, GameSession.Current.PendingMatchPressure);
            Assert.IsTrue(TrainingBoostService.Active.Any(b => b.PlayerId == 0));
            Assert.AreEqual(4, NationService.YearLedger.WinsOf(NationService.ManagerSchoolId));
        }
    }
}
