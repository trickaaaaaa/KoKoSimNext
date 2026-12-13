using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 春季地区大会の地区は枠の表（data/spring-regional-tournaments.yaml）から引く（issue #1819）。
    /// 春の東京は都大会が地区大会を兼ねず関東大会に出る。北海道は全道大会が最上位。
    /// </summary>
    public class SpringRegionalBerthsTests
    {
        [Test]
        public void Tokyo_PlaysTheSpringKantoTournament()
        {
            var fmt = RegionalFormatProvider.SpringFormatFor(PrefectureNames.IdOf("tokyo"));
            Assert.AreEqual("kanto", fmt.Region);
            CollectionAssert.Contains(RegionalFormatProvider.SpringPrefectureIds(fmt).ToList(), PrefectureNames.IdOf("tokyo"));
        }

        [Test]
        public void Hokkaido_HasNoSpringRegionalTournament()
        {
            Assert.IsTrue(RegionalFormatProvider.SpringFormatFor(PrefectureNames.IdOf("hokkaido")).SinglePrefecture);
        }

        [Test]
        public void EveryOtherPrefecture_IsInTheSpringRegionOfItsBerthTable()
        {
            for (var id = 0; id < PrefectureNames.JisOrder.Count; id++)
            {
                if (PrefectureNames.JisOrder[id] == "hokkaido") continue;
                var fmt = RegionalFormatProvider.SpringFormatFor(id);
                Assert.IsFalse(fmt.SinglePrefecture, PrefectureNames.JisOrder[id]);
                CollectionAssert.Contains(RegionalFormatProvider.SpringPrefectureIds(fmt).ToList(), id, PrefectureNames.JisOrder[id]);
            }
        }
    }
}
