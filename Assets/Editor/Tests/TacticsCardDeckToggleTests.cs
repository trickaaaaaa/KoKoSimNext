using System.Collections.Generic;
using KokoSim.Unity.Components;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 采配カードの選択と解除（issue #3030）。既定カードは置かない＝同じカードをもう一度押すと消え、
    /// 同じグループの別カードへ移ると前のカードの解除が通る。
    /// </summary>
    public class TacticsCardDeckToggleTests
    {
        private readonly List<string> _log = new();
        private TacticsCardDeck _deck;

        private SignDef Def(string id, string group) => new SignDef
        {
            Id = id, Label = id, Offense = true, Group = group,
            OnSelect = () => _log.Add("+" + id),
            OnClear = () => _log.Add("-" + id),
        };

        [SetUp]
        public void SetUp()
        {
            _log.Clear();
            _deck = new TacticsCardDeck();
            _deck.SetDefs(new[] { Def("a", "g1"), Def("b", "g1"), Def("c", "g2") });
        }

        [Test]
        public void SelectTwice_ClearsTheCard()
        {
            _deck.Select("a");
            _deck.Select("a");
            CollectionAssert.AreEqual(new[] { "+a", "-a" }, _log);
        }

        [Test]
        public void MovingToAnotherCardInSameGroup_ClearsThePreviousOne()
        {
            _deck.Select("a");
            _deck.Select("b");
            CollectionAssert.AreEqual(new[] { "+a", "-a", "+b" }, _log);
        }

        [Test]
        public void DifferentGroups_AreIndependent()
        {
            _deck.Select("a");
            _deck.Select("c");
            CollectionAssert.AreEqual(new[] { "+a", "+c" }, _log);
        }
    }
}
