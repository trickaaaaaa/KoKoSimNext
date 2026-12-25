using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>自校の試合の士気は、画面のチーム状態と同じ結束 U を見る（issue #1603）。監督の信頼度はもう入力ではない。</summary>
    public class ManagerTeamMoraleTests
    {
        [SetUp]
        public void SetUp() => SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);

        [TearDown]
        public void TearDown() => SaveGameIO.ResetForNewGame();

        [Test]
        public void Morale_IsCohesion_NotTrust()
        {
            ManagerService.Manager.Trust = 5.0;
            var team = PlayerMatchResolver.BuildManagerTeam(NationService.ManagerSchoolName);
            Assert.IsTrue(team.Morale.HasValue);
            Assert.AreEqual(ChemistryDisplay.CohesionOf(team), team.Morale.Value, 1e-9);

            ManagerService.Manager.Trust = 95.0;
            var again = PlayerMatchResolver.BuildManagerTeam(NationService.ManagerSchoolName);
            Assert.AreEqual(team.Morale.Value, again.Morale.Value, 1e-9, "信頼度を変えても士気は動かない");
        }

        /// <summary>スタメン未確定でも、確定したときと同じ顔ぶれ（ベンチ入りだけ）で結束が決まる（issue #2960）。</summary>
        [Test]
        public void UnsetLineup_UsesRegisteredMembersOnly_AndCohesionMatchesConfirmed()
        {
            GameSession.Current.Lineup = null;
            var unset = PlayerMatchResolver.BuildManagerTeam(NationService.ManagerSchoolName);
            var members = unset.BattingOrder.Concat(unset.Reserves).ToList();
            Assert.IsFalse(members.Any(p => p.UniformNumber < 1), "ベンチ外（背番号0）が入らない");

            // 未確定の並びをそのまま確定したスタメンとして保存し直しても、結束は変わらない。
            var byId = RosterService.Active.ToDictionary(p => p.Id);
            var slots = unset.BattingOrder
                .Select(p => new KokoSim.Engine.Season.LineupSlot(byId[p.SourceId.Value], p.Position)).ToList();
            GameSession.Current.Lineup = new KokoSim.Engine.Season.LineupSpec(
                slots, unset.PitcherSlot, Reserves: unset.Reserves.Select(p => byId[p.SourceId.Value]).ToList());
            var confirmed = PlayerMatchResolver.BuildManagerTeam(NationService.ManagerSchoolName);
            Assert.AreEqual(ChemistryDisplay.CohesionOf(confirmed), ChemistryDisplay.CohesionOf(unset), 1e-9);
        }
    }
}
