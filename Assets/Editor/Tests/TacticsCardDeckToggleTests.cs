using System.Collections.Generic;
using KokoSim.Unity.Components;
using NUnit.Framework;
using UnityEngine.UIElements;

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

        /// <summary>攻撃の14枚（いちばん長い「セーフティ」を含む）が盤面の幅に収まり、名前が帯からはみ出さない（issue #3683）。</summary>
        [Test]
        public void FourteenCards_FitInOneRow_WithReadableNames()
        {
            var defs = new List<SignDef>();
            for (var i = 0; i < 14; i++)
            {
                var d = Def("h" + i, "h" + i);
                d.Stance = i >= 7;
                d.CardLabel = i == 3 ? "セーフティ\nバント" : i == 8 ? "変化球\n狙え" : "ゴロゴー";
                defs.Add(d);
            }
            _deck.SetPhase(true);
            _deck.SetDefs(defs);
            var total = 16f;   // 塊の間
            foreach (var row in _deck.Query(className: "tcards__inner").ToList()) total += row.style.width.value.value;
            Assert.That(total, Is.LessThanOrEqualTo(TacticsCardDeck.MaxHandWidth).And.GreaterThan(1000f));
            foreach (var name in _deck.Query<Label>(className: "tcard__name").ToList())
            {
                var longest = 0;
                foreach (var line in name.text.Split('\n')) longest = System.Math.Max(longest, line.Length);
                var size = name.style.fontSize.value.value;
                Assert.That(size, Is.GreaterThanOrEqualTo(longest >= 5 ? 11f : 14f), name.text);
                Assert.That(size * longest * 85f / 84f, Is.LessThanOrEqualTo(name.style.width.value.value), name.text);
            }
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
