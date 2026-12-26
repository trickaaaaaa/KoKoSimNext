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

        /// <summary>本番と同じ入口（PlayerMatchResolver つきの夏大会）に入る。母種は固定。</summary>
        private static GameSession Enter()
        {
            SaveGameIO.ResetForNewGame();
            GameSeed.Reset(0x3029UL);
            TournamentEntry.Enter(TournamentKind.Summer);
            return GameSession.Current;
        }

        [Test]
        public void AutoPlay_And_LiveComplete_LeaveSameAfterEffects()
        {
            var s = Enter();
            s.PlayMatch();
            var auto = Snapshot(s);
            var autoDetail = s.LastOutcome.Detail;
            Assert.IsNotNull(autoDetail, "詳細シムで回った自校戦のはず");

            s = Enter();
            s.BeginMatch();
            // 采配の作り方（自動／委任）は経路で違うので、自動消化で出た試合の中身をそのままライブの終局として戻す。
            s.CompleteMatch(autoDetail);
            Assert.AreEqual(auto, Snapshot(s));
        }
    }
}
