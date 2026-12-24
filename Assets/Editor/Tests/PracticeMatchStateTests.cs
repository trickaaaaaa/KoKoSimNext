using KokoSim.Unity.Practice;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>練習試合画面の状態（issue #2637）。一覧の選択と詳細が同じ持ち主で揃い、断られた文は週が変わると消える。</summary>
    public class PracticeMatchStateTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [Test]
        public void View_CarriesSelectedSchoolId_MatchingDetail()
        {
            var state = new PracticeMatchState();
            var v0 = state.BuildView();
            Assert.AreEqual(int.MinValue, v0.SelectedSchoolId);
            Assert.IsNull(v0.Selected);

            var id = v0.Opponents[0].SchoolId;
            state.Select(id);
            var v1 = state.BuildView();
            Assert.AreEqual(id, v1.SelectedSchoolId);
            Assert.IsNotNull(v1.Selected);

            // 開き直した新しい State は未選択＝一覧も詳細も揃って未選択。
            var fresh = new PracticeMatchState().BuildView();
            Assert.AreEqual(int.MinValue, fresh.SelectedSchoolId);
            Assert.IsNull(fresh.Selected);
        }
    }
}
