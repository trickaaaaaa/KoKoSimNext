using System.Linq;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Training;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 練習設定のモーダルで、変化球練習の「鍛える球種」を選ぶチップ（設計書03 §3.1・issue #2067 案A）。
    /// 選択肢は「均等＋変化球ごと」で、並びとランクは球種チャートと同じ。変化球が2つ未満なら出さない。
    /// 委任中は変えられず、「決定」以外で閉じたら開いた時点へ戻る（#1534 と同じ）。
    /// </summary>
    public class BreakingBallFocusChipsTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        private static int IndexWithBreakingBalls(int atLeast)
        {
            var roster = RosterService.Active;
            for (var i = 0; i < roster.Count; i++) if (roster[i].LearnedPitches.Count >= atLeast) return i;
            return -1;
        }

        [Test]
        public void Options_AreEvenPlusEachBreakingBall_InChartOrder()
        {
            var idx = IndexWithBreakingBalls(2);
            Assume.That(idx, Is.GreaterThanOrEqualTo(0), "変化球2つ以上の投手がいない");
            var state = new TrainingPlanState();
            state.SelectPlayer(idx);
            var v = state.BuildView();

            var charted = v.SelPitches.Where(d => !d.IsFastball).ToList();
            Assert.AreEqual(charted.Count + 1, v.FocusOptions.Count);
            Assert.IsNull(v.FocusOptions[0].Type);
            Assert.AreEqual("均等", v.FocusOptions[0].Jp);
            Assert.IsTrue(v.FocusOptions[0].Selected, "未指定なら均等が選ばれている");
            for (var i = 0; i < charted.Count; i++)
            {
                Assert.AreEqual(charted[i].Type, v.FocusOptions[i + 1].Type);
                Assert.AreEqual(charted[i].Kire, v.FocusOptions[i + 1].Grade, "ランクが球種チャートと違う");
            }
        }

        [Test]
        public void Choosing_SetsFocusAndMarksTheChip()
        {
            var idx = IndexWithBreakingBalls(2);
            Assume.That(idx, Is.GreaterThanOrEqualTo(0));
            var state = new TrainingPlanState();
            state.SelectPlayer(idx);
            var target = state.BuildView().FocusOptions[2].Type;

            state.SetBreakingBallFocus(idx, target);

            Assert.AreEqual(target, RosterService.Active[idx].BreakingBallFocus);
            var v = state.BuildView();
            Assert.AreEqual(1, v.FocusOptions.Count(o => o.Selected));
            Assert.IsTrue(v.FocusOptions[2].Selected);

            state.SetBreakingBallFocus(idx, null);
            Assert.IsNull(RosterService.Active[idx].BreakingBallFocus);
        }

        [Test]
        public void FewerThanTwoBreakingBalls_ShowsNoChoice()
        {
            var roster = RosterService.Active;
            var idx = -1;
            for (var i = 0; i < roster.Count; i++) if (roster[i].LearnedPitches.Count < 2) { idx = i; break; }
            Assume.That(idx, Is.GreaterThanOrEqualTo(0));
            var state = new TrainingPlanState();
            state.SelectPlayer(idx);
            Assert.AreEqual(0, state.BuildView().FocusOptions.Count);
        }

        [Test]
        public void Delegated_CannotChange()
        {
            var idx = IndexWithBreakingBalls(2);
            Assume.That(idx, Is.GreaterThanOrEqualTo(0));
            var state = new TrainingPlanState();
            state.SelectPlayer(idx);
            var target = state.BuildView().FocusOptions[1].Type;
            if (!state.IsDelegated(idx)) state.ToggleDelegate(idx);

            state.SetBreakingBallFocus(idx, target);

            Assert.IsNull(RosterService.Active[idx].BreakingBallFocus);
        }

        /// <summary>
        /// 選んだ週も「この配分での伸び」にキレの伸びが出る（経験値は共有の PitchRank でなく選んだ球種へ入る。
        /// 見込みが共有の PitchRank しか見ないと0に見える＝実機の撮影で見つけた）。
        /// </summary>
        [Test]
        public void Focused_StillShowsSharpnessGrowth()
        {
            var idx = IndexWithBreakingBalls(2);
            Assume.That(idx, Is.GreaterThanOrEqualTo(0));
            var state = new TrainingPlanState();
            state.SelectPlayer(idx);
            state.SetPreset(idx, TrainingPreset.Custom);
            state.SetMinutes(idx, TrainingMenu.BreakingBall, 150);
            var even = state.BuildView().SelectedGrowth.First(g => g.Kind == AbilityKind.PitchRank);
            Assume.That(even.Grows, "均等でもキレが伸びない週（練習不可の週など）");

            state.SetBreakingBallFocus(idx, state.BuildView().FocusOptions[1].Type);
            var focused = state.BuildView().SelectedGrowth.First(g => g.Kind == AbilityKind.PitchRank);

            Assert.IsTrue(focused.Grows, "鍛える球種を選ぶとキレの伸びが0に見える");
            Assert.AreEqual(even.Amount, focused.Amount, even.Amount * 0.5, "選んでも量は均等とほぼ同じのはず（合計は同じ）");
        }

        [Test]
        public void CancelEdit_RestoresFocus()
        {
            var idx = IndexWithBreakingBalls(2);
            Assume.That(idx, Is.GreaterThanOrEqualTo(0));
            var state = new TrainingPlanState();
            state.SelectPlayer(idx);
            var target = state.BuildView().FocusOptions[1].Type;

            state.BeginEdit();
            state.SetBreakingBallFocus(idx, target);
            state.CancelEdit();

            Assert.IsNull(RosterService.Active[idx].BreakingBallFocus, "「決定」以外で閉じたのに鍛える球種が残った");
        }
    }
}
