using System.Collections.Generic;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Training;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>週テンプレートと委任が、画面の開き直し・セーブの読み込みで消えない（issue #2583）。</summary>
    public class TrainingPlanPersistenceTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static TrainingPlanState Arrange(out TrainingPlan manual)
        {
            var state = new TrainingPlanState();
            state.SetPreset(0, TrainingPreset.DefenseFocus);
            state.SelectPlayer(0);
            state.SaveTemplate();
            state.SetPreset(1, TrainingPreset.SluggerDevelopment);
            manual = RosterService.Active[1].Plan;
            state.ToggleDelegate(1);
            return state;
        }

        [Test]
        public void ReopeningTheScreen_KeepsTemplatesAndDelegation()
        {
            Arrange(out var manual);

            var reopened = new TrainingPlanState();   // 画面は開くたびに状態を作り直す

            CollectionAssert.AreEqual(new[] { "テンプレ1" }, reopened.BuildView().Templates);
            Assert.IsTrue(reopened.IsDelegated(1), "委任の印が外れた");
            reopened.ToggleDelegate(1);
            Assert.AreSame(manual, RosterService.Active[1].Plan, "委任を外しても、前の手動の配分に戻らない");
        }

        [Test]
        public void SaveAndLoad_KeepsTemplatesAndDelegation()
        {
            Arrange(out var manual);
            var json = SaveCodec.Serialize(SaveGameIO.Capture());
            SaveGameIO.ResetForNewGame();
            Assert.IsEmpty(TrainingTemplateService.All, "はじめからで前の進行のテンプレートが残った");

            Assert.IsTrue(SaveCodec.TryDeserialize(json, out var state, out var error), error);
            SaveGameIO.Restore(state);

            var reopened = new TrainingPlanState();
            CollectionAssert.AreEqual(new[] { "テンプレ1" }, reopened.BuildView().Templates);
            Assert.IsTrue(reopened.IsDelegated(1));
            reopened.ToggleDelegate(1);
            Assert.AreEqual(manual.Preset, RosterService.Active[1].Plan.Preset);
        }

        [Test]
        public void CancellingTheModal_PutsTheDelegationBack()
        {
            var state = Arrange(out var manual);
            state.SelectPlayer(1);
            state.BeginEdit();
            state.ToggleDelegate(1);   // 外して
            state.SetPreset(1, TrainingPreset.DefenseFocus);
            state.CancelEdit();        // 決定せずに閉じる

            Assert.IsTrue(state.IsDelegated(1));
            state.ToggleDelegate(1);
            Assert.AreSame(manual, RosterService.Active[1].Plan);
        }

        [Test]
        public void RemovedNumbersAreReused_WithoutDuplicates()
        {
            var plan = new TrainingPlan();
            TrainingTemplateService.Add(plan);
            TrainingTemplateService.Add(plan);
            TrainingTemplateService.Remove("テンプレ1");
            TrainingTemplateService.Add(plan);
            TrainingTemplateService.Add(plan);

            var names = new List<string>();
            foreach (var t in TrainingTemplateService.All) names.Add(t.Name);
            CollectionAssert.AreEqual(new[] { "テンプレ2", "テンプレ1", "テンプレ3" }, names);
        }
    }
}
