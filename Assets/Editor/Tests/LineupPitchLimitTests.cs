using System.Linq;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Lineup;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>週の球数上限に達した投手は、公式戦の先発に選べない（issue #2476・オーナー決定 2026-12-23）。</summary>
    public class LineupPitchLimitTests
    {
        [SetUp]
        public void SetUp()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            TournamentEntry.Enter(TournamentKind.Summer);
            Assume.That(GameSession.Current.InTournament, "前提: 大会に入っている");
        }

        [TearDown]
        public void TearDown() => SaveGameIO.ResetForNewGame();

        /// <summary>その部員に、次の試合の前日までに投げた球数を付ける（本番と同じ台帳・同じキー）。</summary>
        private static void Pitched(DevelopingPlayer p, int pitches)
        {
            var next = GameSession.Current.Runner.PeekNextMatchContext();
            Assert.IsNotNull(next, "前提: 次の試合が決まっている");
            next.Context.Ledger.Record(PitcherLedgerKey.For(true, next.Manager.Id, p.Id, p.UniformNumber), pitches, next.Context.MatchDay - 1);
        }

        private static DevelopingPlayer StarterOf(LineupSettingState s)
            => RosterService.Active[s.BuildView().StartingPitcherIndex];

        [Test]
        public void SpentAce_IsReplacedWhenTheScreenOpens_AndCannotBeConfirmedAsStarter()
        {
            var ace = StarterOf(new LineupSettingState());
            Pitched(ace, PlayerMatchResolver.WeeklyPitchLimit);

            var state = new LineupSettingState();
            Assert.AreNotEqual(ace.Id, StarterOf(state).Id, "上限の投手が先発のまま開いた");
            Assert.IsTrue(state.CanConfirm, "代わりの先発では確定できる");

            // 控えのエースを先発に指名し直すと、確定できず理由が出る
            var aceIndex = RosterService.Active.ToList().FindIndex(p => p.Id == ace.Id);
            state.ClickStartingPitcher();
            state.ClickBench(aceIndex);
            Assert.AreEqual(ace.Id, StarterOf(state).Id, "前提: エースを先発に入れた");
            Assert.IsFalse(state.CanConfirm, "上限の投手のまま確定できる");
            StringAssert.Contains("球数制限", state.BuildView().WarnText);
        }

        [Test]
        public void OneBallBelowTheLimit_CanStart()
        {
            var ace = StarterOf(new LineupSettingState());
            Pitched(ace, PlayerMatchResolver.WeeklyPitchLimit - 1);
            var state = new LineupSettingState();
            Assert.AreEqual(ace.Id, StarterOf(state).Id);
            Assert.IsTrue(state.CanConfirm);
        }

        [Test]
        public void EveryoneSpent_DoesNotBlockTheGame()
        {
            foreach (var p in RosterService.Active) Pitched(p, PlayerMatchResolver.WeeklyPitchLimit);
            Assert.IsTrue(new LineupSettingState().CanConfirm, "全員が上限だと試合に進めない");
        }

        /// <summary>スタメン画面を通らない委任の試合でも、上限の投手を先発させない。</summary>
        [Test]
        public void DelegatedMatch_DoesNotStartTheSpentPitcher()
        {
            var team = PlayerMatchResolver.BuildManagerTeam("舞鶴");
            var starter = team.StartingPitcher ?? team.BattingOrder[team.PitcherSlot];
            Pitched(RosterService.Active.First(p => p.Id == starter.SourceId), PlayerMatchResolver.WeeklyPitchLimit);

            team = PlayerMatchResolver.BuildManagerTeam("舞鶴");
            var next = team.StartingPitcher ?? team.BattingOrder[team.PitcherSlot];
            Assert.AreNotEqual(starter.SourceId, next.SourceId);
        }
    }
}
