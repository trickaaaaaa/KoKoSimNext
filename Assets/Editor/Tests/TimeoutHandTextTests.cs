using KokoSim.Engine.Players;
using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// タイム画面の投打の表記（issue #2248）。試合中の画面は「右投右打」だけで、投法（オーバースロー等）は出さない。
    /// </summary>
    public class TimeoutHandTextTests
    {
        [Test]
        public void HandText_HasNoThrowingStyle()
        {
            Assert.AreEqual("右投右打", TimeoutPopupModel.HandText(Handedness.Right, Handedness.Right));
            Assert.AreEqual("左投左打", TimeoutPopupModel.HandText(Handedness.Left, Handedness.Left));
        }

        /// <summary>対戦欄の名前は、姓と名の間の全角の空白を半角に詰める（#3014 項目9）。</summary>
        [Test]
        public void NameText_NarrowsTheFullWidthSpace()
        {
            Assert.AreEqual("長谷川 龍之介", TimeoutPopupView.NameText("長谷川　龍之介"));
            Assert.AreEqual("", TimeoutPopupView.NameText(null));
        }
    }
}
