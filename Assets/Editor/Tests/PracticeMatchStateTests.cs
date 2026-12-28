using KokoSim.Unity.Practice;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>練習試合画面の状態（issue #2637）。一覧の選択と詳細が同じ持ち主で揃い、断られた文は週が変わると消える。</summary>
    public class PracticeMatchStateTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            // 新規ゲームのたびに母種を引き直すので、固定しないと断る相手が実行ごとに変わる（OtherDistrictBrowserTests と同じやり方）。
            GameSeed.Reset(20261228UL);
            NationService.Reset();
        }

        [Test]
        public void View_SelectedSchoolId_MatchesDetail_AndReopenedStateIsUnselected()
        {
            var state = new PracticeMatchState();
            var v0 = state.BuildView();
            Assert.AreEqual(int.MinValue, v0.SelectedSchoolId);
            Assert.IsNull(v0.Selected);
            Assert.AreEqual("相手校を選んでください", v0.ActionLabel);

            var id = v0.Opponents[0].SchoolId;
            state.Select(id);
            var v1 = state.BuildView();
            Assert.AreEqual(id, v1.SelectedSchoolId);
            Assert.IsNotNull(v1.Selected);
            Assert.AreNotEqual("相手校を選んでください", v1.ActionLabel);

            // タブを往復＝コントローラが新しい State を作る。View の選択（行の色の出どころ）・詳細・ボタンが一緒に未選択へ戻る。
            var v2 = new PracticeMatchState().BuildView();
            Assert.AreEqual(int.MinValue, v2.SelectedSchoolId);
            Assert.IsNull(v2.Selected);
            Assert.AreEqual("相手校を選んでください", v2.ActionLabel);
        }

        [Test]
        public void RejectionMessage_DisappearsWhenWeekChanges()
        {
            var state = new PracticeMatchState();
            var rows = state.BuildView().Opponents;

            // 断られる相手を探す（母種を SetUp で固定しているので、断る相手は毎回同じ）。
            var declined = false;
            foreach (var r in rows)
            {
                state.Select(r.SchoolId);
                state.Request();
                var v = state.BuildView();
                if (v.StatusText.Contains("断られた")) { declined = true; break; }
            }
            Assert.IsTrue(declined, "断られる相手が見つからなかった（母種を固定しているので不具合）");

            Assert.IsTrue(state.BuildView().StatusText.Contains("断られた"));

            GameClock.Advance(1);
            var next = state.BuildView();
            Assert.IsFalse(next.StatusText.Contains("断られた"), next.StatusText);
            Assert.AreEqual("週1回まで", next.StatusText);
        }
    }
}
