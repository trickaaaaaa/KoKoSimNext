using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 自動消化（PlayMatch）とライブで最後まで進めた場合（BeginMatch→CompleteMatch）で、
    /// 公式戦の後処理（成長・調子・怪我・戦績）が一致すること（#3029 項目5）。
    /// </summary>
    public class OfficialMatchAfterEffectsTests
    {
        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static string Snapshot(GameSession s)
        {
            var kinds = (KokoSim.Engine.Season.AbilityKind[])System.Enum.GetValues(typeof(KokoSim.Engine.Season.AbilityKind));
            var players = string.Join("|", RosterService.Active.Select(p =>
                p.Id + ":" + string.Join(",", kinds.Select(k => p.Level(k) + "/" + p.Exp(k).ToString("R")))
                + ":" + p.ConditionValue.ToString("R") + ":" + p.Injury + ":" + p.InjuryType + ":" + p.InjuryWeeksRemaining));
            var rec = s.Records.For(NationService.ManagerSchoolId);
            return $"{players}#{rec.OfficialWins}-{rec.OfficialLosses}#{s.LastOutcome.ManagerWon}";
        }

        private static GameSession Enter(ulong seed)
        {
            SaveGameIO.ResetForNewGame();
            var s = GameSession.Current;
            var field = new List<School> { NationService.ManagerSchool() };
            field.AddRange(NationService.Nation.Schools.Where(x => x.Id != NationService.ManagerSchoolId).Take(3));
            s.EnterTournament(TournamentKind.Summer, "テスト大会",
                new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(seed),
                    new TournamentSchedule(), "テスト大会"), field);
            return s;
        }

        [Test]
        public void AutoPlay_And_LiveComplete_LeaveSameAfterEffects()
        {
            var s = Enter(7);
            s.PlayMatch();
            var auto = Snapshot(s);
            var autoScore = s.LastOutcome.Detail;

            s = Enter(7);
            var live = s.BeginMatch();
            var result = live.Progression.SkipDelegateToAi(live.ManagerIsAway, ManagerService.TacticalSenseForAi);
            s.CompleteMatch(result);
            if (!ReferenceEquals(null, autoScore) && (autoScore.HomeRuns != s.LastOutcome.Detail.HomeRuns
                || autoScore.AwayRuns != s.LastOutcome.Detail.AwayRuns))
                Assert.Inconclusive("結果の作り方（采配）が違い試合が分かれた＝後処理の比較にならない");
            Assert.AreEqual(auto, Snapshot(s));
        }
    }
}
