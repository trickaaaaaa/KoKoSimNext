using System.Linq;
using KokoSim.Unity.Components;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>表の値の書体（issue #3445）。値は太字の主役、空欄と不明は脇役。</summary>
    public class ValueClassTests
    {
        [TestCase("12", "f-num-bd")]
        [TestCase(".000", "f-num-bd")]
        [TestCase("—", "f-minor")]
        [TestCase("―", "f-minor")]
        [TestCase("？", "f-minor")]
        public void ValueClass_MakesOnlyRealValuesBold(string text, string expected)
            => Assert.AreEqual(expected, UiComponents.ValueClass(text));

        [Test]
        public void BoxRow_BoldsNumbersInDataRowsOnly()
        {
            var cells = new[] { ("1", "mark"), ("桜丘高校", "name"), ("3", "num") };
            string[] Bold(bool header) => UiComponents.BoxRow(cells, header).Query<Label>(className: "f-num-bd").ToList().Select(l => l.text).ToArray();
            CollectionAssert.AreEqual(new[] { "3" }, Bold(false));
            CollectionAssert.IsEmpty(Bold(true));
        }
    }
}
