using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// センバツの選考発表のあと、開幕までの間に転任したときの出場権（issue #2464）。出場権は学校に付く＝
    /// 旧校が選ばれていれば旧校が、転任先が選ばれていれば自校が出る。
    /// </summary>
    public class SenbatsuTransferTests
    {
        private const int OtherPrefectureId = 20;

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
        }

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static School TargetIn(int prefectureId)
            => NationService.Nation.Schools.First(s => s.PrefectureId == prefectureId);

        /// <summary>32校の控え。自校・転任先を含めるかを選ぶ（残りは他県の学校）。</summary>
        private static List<int> Field(bool manager, int? targetId)
        {
            var ids = new List<int>();
            if (manager) ids.Add(NationService.ManagerSchoolId);
            if (targetId is { } t) ids.Add(t);
            ids.AddRange(NationService.Nation.Schools
                .Where(s => s.PrefectureId != NationService.DefaultPrefectureId && s.PrefectureId != OtherPrefectureId)
                .Take(32 - ids.Count).Select(s => s.Id));
            return ids;
        }

        private static void Transfer(School target)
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
            Assert.IsTrue(ManagerTransferService.Confirm(target.Id), "転任が確定しない");
        }

        /// <summary>第46週（3月1週）の転任判定の時点へ時計を合わせる（退任年度＝いまの年度になる）。</summary>
        private static void AtProspectConfirmWeek()
        {
            GameClock.Restore(new SaveState { Week = 46, YearIndex = 3 });
        }

        [Test]
        public void LeftBeforeOpening_SenbatsuRowUsesNewSchool_SummerRowKeepsOld()
        {
            var target = TargetIn(OtherPrefectureId);
            var oldName = NationService.ManagerSchoolDisplayName;
            AtProspectConfirmWeek();
            GameSession.Current.SetPendingSenbatsuField(Field(manager: false, targetId: target.Id), "");
            SenbatsuEntry.Announce();

            Transfer(target);

            var h = GameSession.Current.PostingHistory;
            var now = NationService.ManagerSchoolDisplayName;
            Assert.AreNotEqual(oldName, now);
            Assert.AreEqual(now, h.SchoolNameAtSenbatsu(3, now), "センバツの行が旧校のまま");
            Assert.AreEqual(oldName, h.SchoolNameAt(3, now), "同じ年度の夏・秋の行は旧校のまま");
        }

        [Test]
        public void LeftAfterSenbatsu_SenbatsuRowKeepsOldSchool()
        {
            var target = TargetIn(OtherPrefectureId);
            var oldName = NationService.ManagerSchoolDisplayName;
            // 開幕待ちの32校が残っていない（センバツは旧校のまま戦い終えた）
            AtProspectConfirmWeek();

            Transfer(target);

            var h = GameSession.Current.PostingHistory;
            var now = NationService.ManagerSchoolDisplayName;
            Assert.AreEqual(oldName, h.SchoolNameAtSenbatsu(3, now), "旧校で戦ったセンバツが新校の名前になった");
        }

        [TestCase(NationService.DefaultPrefectureId)]
        [TestCase(OtherPrefectureId)]
        public void SelectedOldSchool_PlaysAfterTheManagerLeft(int targetPrefectureId)
        {
            var field = Field(manager: true, targetId: null);
            GameSession.Current.SetPendingSenbatsuField(field, "");
            GameSession.Current.SetSenbatsuCenturyIds(new[] { NationService.ManagerSchoolId });
            GameSession.Current.SetSenbatsuPlacings(new[] { new KokoSim.Engine.Nation.Tournaments.SchoolPlacing(NationService.ManagerSchoolId, 3, 40) });
            SenbatsuEntry.Announce();

            Transfer(TargetIn(targetPrefectureId));

            Assert.IsFalse(GameSession.Current.PendingSenbatsuOpeningHasManager, "転任先が前の学校の出場権をもらった");
            var oldSchoolId = GameSession.Current.PendingSenbatsuOpeningFieldIds[0];
            Assert.AreEqual(new[] { oldSchoolId }, GameSession.Current.SenbatsuCenturyIds.ToArray(), "21世紀枠の印は旧校に付く");
            Assert.AreEqual(oldSchoolId, GameSession.Current.SenbatsuPlacings.Single().SchoolId, "秋の結果も旧校に付く");
            StringAssert.StartsWith("検証", NationService.SchoolById(oldSchoolId).Name);

            SenbatsuEntry.OpenIfPending();

            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode, "自校は出ない");
            Assert.IsTrue(GameSession.Current.HasSpectatedSenbatsu);
            Assert.AreEqual(32, GameSession.Current.SenbatsuField.Count);
            Assert.IsTrue(GameSession.Current.SenbatsuField.Any(s => s.Id == oldSchoolId), "旧校が大会から消えた");
        }

        [TestCase(NationService.DefaultPrefectureId)]
        [TestCase(OtherPrefectureId)]
        public void SelectedTargetSchool_PlaysAsTheManagersSchool(int targetPrefectureId)
        {
            var target = TargetIn(targetPrefectureId);
            GameSession.Current.SetPendingSenbatsuField(Field(manager: false, targetId: target.Id), "");
            SenbatsuEntry.Announce();

            Transfer(target);
            Assert.IsTrue(GameSession.Current.PendingSenbatsuOpeningHasManager);

            // 開幕までの間に保存→読み込みを挟んでも同じ
            var state = new SaveState();
            GameSession.Current.Capture(state);
            GameSession.Current.Restore(state);
            SenbatsuEntry.OpenIfPending();

            Assert.IsTrue(GameSession.Current.InTournament, "選ばれた学校へ移ったのに出場できない");
            Assert.AreEqual(TournamentKind.SenbatsuKoshien, GameSession.Current.Kind);
            Assert.AreEqual(32, GameSession.Current.Field.Count, "32校のうち1校が消えた");
            Assert.AreEqual(1, GameSession.Current.Field.Count(s => s.Id == NationService.ManagerSchoolId));
        }

        [Test]
        public void BothSelected_BothPlay()
        {
            var target = TargetIn(OtherPrefectureId);
            GameSession.Current.SetPendingSenbatsuField(Field(manager: true, targetId: target.Id), "");
            SenbatsuEntry.Announce();

            Transfer(target);
            var oldSchoolId = GameSession.Current.PendingSenbatsuOpeningFieldIds[0];
            SenbatsuEntry.OpenIfPending();

            Assert.IsTrue(GameSession.Current.InTournament);
            Assert.AreEqual(32, GameSession.Current.Field.Count);
            Assert.IsTrue(GameSession.Current.Field.Any(s => s.Id == oldSchoolId));
        }
    }
}
