using System.Linq;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 試合画面の左右の欄の投手の行（issue #2394）。打順の行と同じ背番号の箱が、名前と球数の間に入る。
    /// </summary>
    public class PitcherRowNumberTests
    {
        private static VisualElement Row(int number) => MatchLiveController.PitcherRow(
            new LivePitcherToday(null, number, "佐藤　一郎", Handedness.Right, 0, 0, 0, 0), 87, out _);

        [Test]
        public void ShowsUniformNumber_BetweenNameAndPitchCount()
        {
            var cells = Row(11).Children().ToList();
            var name = cells.FindIndex(c => c.ClassListContains("mside-pitcher__name"));
            var num = cells.FindIndex(c => c.ClassListContains("mside-num"));
            var count = cells.FindIndex(c => c.ClassListContains("mside-pitcher__count"));

            Assert.AreEqual("11", ((Label)cells[num]).text);
            Assert.AreEqual(name + 1, num);
            Assert.AreEqual(num + 1, count);
        }

        [Test]
        public void FollowsThePitcherItIsGiven()
        {
            Assert.AreEqual("1", Row(1).Q<Label>(className: "mside-num").text);
            Assert.AreEqual("18", Row(18).Q<Label>(className: "mside-num").text);
        }
    }
}
