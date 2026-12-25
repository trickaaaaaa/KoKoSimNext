using KokoSim.Unity.Components;
using KokoSim.Unity.Saves;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>システムタブの週送り後にトップバーの日付が描き直される（issue #2930・#1527 の残り）。</summary>
    public class SaveSlotsTopBarTests
    {
        [Test]
        public void FillTopBar_WritesDateAndAdvanceLabel()
        {
            var root = new VisualElement();
            var date = new Label { name = "tb-date", text = "古い日付" };
            var advance = new Button { name = "advance", text = "" };
            root.Add(date);
            root.Add(advance);

            SaveSlotsController.FillTopBar(root);

            Assert.AreEqual(ScoreboardStrip.DateNow(), date.text);
            Assert.IsNotEmpty(advance.text);
        }
    }
}
