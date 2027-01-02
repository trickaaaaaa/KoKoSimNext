using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Debugging;
using KokoSim.Unity.Lineup;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>練習試合のAチーム（ベンチ入り）とBチーム（部員全員）・週2試合（issue #3662・2027-01-02 オーナー決定）。</summary>
    public class PracticeTeamsTests
    {
        [SetUp]
        public void SetUp()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            ManagerService.Manager.Funds = 100;
            PracticeMatchSeeds.FillRoster();   // 始めたばかりの学校は部員10人＝ベンチ外がいないので、いちばん多い人数にする
            Assert.Greater(Unregistered.Count, 9, "前提: ベンチ外の部員が足りない");
        }

        [TearDown]
        public void TearDown() => SaveGameIO.ResetForNewGame();

        private static List<DevelopingPlayer> Unregistered => RosterService.Active.Where(p => p.UniformNumber == 0).ToList();

        private static int[] IdsOf(LineupSpec s) => s.BattingOrder.Select(b => b.Player.Id).ToArray();
        private static int[] IdsOf(LineupSettingState s) => IdsOf(s.ToLineupSpec());

        private static School Opponent => NationService.PrefectureSchools
            .Where(s => s.Id != NationService.ManagerSchool().Id).OrderBy(s => s.Strength).First();

        private static void EnterPractice() => GameSession.Current.EnterPracticeMatchFlow(Opponent, ManagerService.AbsoluteWeek);

        private static int[] BattingOrderOnTheField() => PlayerMatchResolver.BuildManagerTeam("自校")
            .BattingOrder.Select(p => p.SourceId ?? -1).ToArray();

        [Test]
        public void TeamA_PicksFromTheBenchOnly_AndTeamB_PicksFromEveryone()
        {
            var a = new LineupSettingState(PracticeTeam.A).ToLineupSpec();
            Assert.IsTrue(a.BattingOrder.Select(s => s.Player).Concat(a.Reserves).All(p => p.UniformNumber >= 1));

            var b = new LineupSettingState(PracticeTeam.B).ToLineupSpec();
            CollectionAssert.AreEquivalent(RosterService.Active.Select(p => p.Id),
                b.BattingOrder.Select(s => s.Player).Concat(b.Reserves).Select(p => p.Id), "部員全員がスタメンか控えに居る");
            Assert.IsTrue(b.BattingOrder.All(s => s.Player.UniformNumber == 0), "初めて開いたときは、ふだん出ない部員から並べる");
        }

        /// <summary>始めたばかりの学校（部員10人・ベンチ外なし）でも、Bチームを組んで決められる。</summary>
        [Test]
        public void TeamB_CanBeMade_EvenWhenEveryoneIsRegistered()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            Assert.IsEmpty(Unregistered, "前提: 全員がベンチ入り");
            EnterPractice();
            var b = new LineupSettingState(PracticeTeam.B);
            Assert.IsTrue(b.CanConfirm);
            GameSession.Current.ConfirmLineup(b.ToLineupSpec(), PracticeTeam.B);
            CollectionAssert.AreEqual(IdsOf(b), BattingOrderOnTheField());
        }

        /// <summary>同じ選手を両方のチームに入れてよい。</summary>
        [Test]
        public void TheSamePlayer_CanBeInBothTeams()
        {
            EnterPractice();
            var a = new LineupSettingState(PracticeTeam.A);
            var shared = a.ToLineupSpec().BattingOrder[0].Player;
            var b = new LineupSettingState(PracticeTeam.B);
            b.ClickBench(RosterService.Active.ToList().IndexOf(shared));
            b.ClickRow(3);
            Assert.IsTrue(b.CanConfirm);
            Assert.AreEqual(shared.Id, IdsOf(b)[3]);
            Assert.AreEqual(shared.Id, IdsOf(a)[0]);
        }

        /// <summary>決めたとおりの打順・守備位置で出る。自動の編成へ黙って替わらない。</summary>
        [Test]
        public void TeamB_PlaysExactlyAsConfirmed_AndNeverLeaksIntoOfficialGames()
        {
            var session = GameSession.Current;
            session.ConfirmLineup(new LineupSettingState().ToLineupSpec(), PracticeTeam.A);
            var official = session.Lineup;
            var officialMemory = session.LastLineup;
            var aIds = IdsOf(official);

            EnterPractice();
            var b = new LineupSettingState(PracticeTeam.B);
            b.ClickRow(0);
            b.ClickRow(5);   // 1番と6番を入れ替える
            var bIds = IdsOf(b);
            session.ConfirmLineup(b.ToLineupSpec(), PracticeTeam.B);
            CollectionAssert.AreEqual(bIds, BattingOrderOnTheField());

            Assert.AreSame(official, session.Lineup, "公式戦のスタメンは動かない");
            Assert.AreSame(officialMemory, session.LastLineup, "前回のスタメンと、守備練習で伸ばす位置も動かない");

            session.ClearPracticeMatchFlow();
            CollectionAssert.AreEqual(aIds, BattingOrderOnTheField(), "練習試合が終われば、公式戦のスタメンに戻る");
            EnterPractice();
            Assert.AreEqual(PracticeTeam.A, session.PracticeTeam, "次の練習試合はAチームから始まる");
        }

        /// <summary>Aチームで練習試合をしたら、今までどおり公式戦と同じ記憶が更新される。</summary>
        [Test]
        public void TeamA_SharesItsMemoryWithOfficialGames()
        {
            EnterPractice();
            var a = new LineupSettingState(PracticeTeam.A);
            a.ClickRow(0);
            a.ClickRow(4);
            GameSession.Current.ConfirmLineup(a.ToLineupSpec(), PracticeTeam.A);
            GameSession.Current.ClearPracticeMatchFlow();
            CollectionAssert.AreEqual(IdsOf(a), IdsOf(new LineupSettingState()));
        }

        [Test]
        public void BothTeams_ComeBackAsLastConfirmed_EvenAfterSaveAndLoad()
        {
            EnterPractice();
            var a = new LineupSettingState(PracticeTeam.A);
            a.ClickRow(1);
            a.ClickRow(2);
            GameSession.Current.ConfirmLineup(a.ToLineupSpec(), PracticeTeam.A);
            var b = new LineupSettingState(PracticeTeam.B);
            b.SetDhMode(LineupDhMode.On);
            b.ClickRow(0);
            b.ClickRow(7);
            GameSession.Current.ConfirmLineup(b.ToLineupSpec(), PracticeTeam.B);
            GameSession.Current.ClearPracticeMatchFlow();
            var (aIds, bIds) = (IdsOf(a), IdsOf(b));
            CollectionAssert.AreNotEqual(aIds, bIds);

            Assert.IsTrue(SaveCodec.TryDeserialize(SaveCodec.Serialize(SaveGameIO.Capture()), out var back, out var err), err);
            SaveGameIO.Restore(back);

            CollectionAssert.AreEqual(aIds, IdsOf(new LineupSettingState(PracticeTeam.A)));
            var again = new LineupSettingState(PracticeTeam.B);
            CollectionAssert.AreEqual(bIds, IdsOf(again));
            Assert.AreEqual(LineupDhMode.On, again.DhMode);
        }

        /// <summary>引退・転任で顔ぶれが変わったら、両方とも白紙に戻る（前のチームの並びを半端に引き継がない・#955）。</summary>
        [Test]
        public void ForgetLineups_ClearsBothTeams()
        {
            EnterPractice();
            GameSession.Current.ConfirmLineup(new LineupSettingState(PracticeTeam.B).ToLineupSpec(), PracticeTeam.B);
            GameSession.Current.ConfirmLineup(new LineupSettingState(PracticeTeam.A).ToLineupSpec(), PracticeTeam.A);
            GameSession.Current.ForgetLineups();
            Assert.IsNull(GameSession.Current.LastLineup);
            Assert.IsNull(GameSession.Current.LastPracticeBLineup);
        }

        /// <summary>
        /// 1週間に2試合（2試合目はBチーム）を最後まで行い、3試合目は始まらない。同じ学校と続けて戦っても別の試合になり、
        /// ベンチ外の部員の成績と分析の記録が残る。
        /// </summary>
        [Test]
        public void TwoMatchesInOneWeek_TheSecondWithTeamB_LeaveRecordsForUnregisteredPlayers()
        {
            var session = GameSession.Current;
            var week = ManagerService.AbsoluteWeek;
            var opponent = NationService.PrefectureSchools.Where(s => s.Id != NationService.ManagerSchool().Id)
                .OrderBy(s => s.Strength).First(s => ManagerService.Practice.TryAccept(
                    ManagerService.Manager, NationService.ManagerSchool(), s, week, GameSession.PracticeMatchRng(s.Id, week),
                    KokoSim.Unity.Practice.PracticeMatchState.OwnTier(NationService.ManagerSchool()), OpponentRank.Of(s)).Accepted);
            var games = session.Analytics.Games.Count;
            var weather = new List<double>();
            int[] bIds = null;
            foreach (var team in new[] { PracticeTeam.A, PracticeTeam.B })
            {
                session.EnterPracticeMatchFlow(opponent, week);
                weather.Add(KokoSim.Engine.Practice.PracticeMatchScheduler.MatchRngAfterAcceptance(
                    GameSession.PracticeMatchRng(opponent.Id, week), session.PracticeGameInWeek).NextDouble());
                var spec = new LineupSettingState(team).ToLineupSpec();
                if (team == PracticeTeam.B) bIds = IdsOf(spec);
                session.ConfirmLineup(spec, team);
                var outcome = session.BeginPracticeMatch();
                Assert.IsNotNull(outcome.Live, team + "チームの試合が始まらない: " + outcome.Rejection);
                session.CompletePracticeMatch(outcome.Live.Progression.FinishRemaining());
            }
            Assert.AreNotEqual(weather[0], weather[1], "同じ週の2試合目は別の試合");
            Assert.AreEqual(games + 2, session.Analytics.Games.Count);

            foreach (var id in bIds)
                Assert.Greater(session.Stats.Career.Get(id)?.Batting.PlateAppearances ?? 0, 0, "ベンチ外のスタメンの打席が残らない: " + id);

            session.EnterPracticeMatchFlow(opponent, week);
            Assert.AreEqual(KokoSim.Engine.Practice.PracticeMatchRejection.WeekFull, session.BeginPracticeMatch().Rejection);
        }
    }
}
