using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Training;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>練習設定の細かい不具合の見張り（#3016）。</summary>
    public class TrainingPlanLightBugTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [Test]
        public void RevertAfterTakingBackDelegation_RestoresManualPlan()
        {
            var state = new TrainingPlanState();
            var roster = RosterService.Active;
            var manual = new TrainingPlan
            {
                Preset = TrainingPreset.Custom,
                Allocations = new List<MenuAllocation> { new MenuAllocation(TrainingMenu.Batting, 3) },
            };
            roster[0].Plan = manual;
            roster[0].DelegatePlan();

            state.SelectPlayer(0);   // 委任中に開く＝控えはバランス型
            state.BeginEdit();
            state.ToggleDelegate(0);   // 外すと手動の配分が戻る
            Assert.AreSame(manual, roster[0].Plan);

            state.AdjustMinutes(0, TrainingMenu.Bunt, +2);
            Assert.IsTrue(state.RevertSelected());
            Assert.AreSame(manual, roster[0].Plan, "元に戻すが委任用のバランス型になった");
        }
    }
}
