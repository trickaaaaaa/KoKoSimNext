using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 春季地区大会（<see cref="SpringRegionalEntry"/>）の裏試合（他県の県大会）は自地区の都道府県だけに絞る。
    /// 他地区は一切解かない（issue #1815・計画書 design-05-spring-tournament-plan §3.1）。
    /// </summary>
    public class SpringRegionalEntryFieldTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        [Test]
        public void BuildField_OnlyContainsSchoolsFromSelfRegion()
        {
            // 新規ゲームの既定は神奈川（関東・単独県大会ではない地区）。
            var myPrefId = NationService.PrefectureId;
            var fmt = RegionalFormatProvider.SpringFormatFor(myPrefId);
            var myRegion = fmt?.Region;
            Assume.That(fmt, Is.Not.Null, "前提: 既定の地区に春季地区大会の枠配分がある");
            Assume.That(fmt.SinglePrefecture, Is.False, "前提: 既定の地区は県大会が地区大会を兼ねない（複数県の絞り込みを検査できる）");

            // 自地区＝春の枠の表に載っている県（春の関東は東京を含む・issue #1819）。
            var regionPrefectures = RegionalFormatProvider.SpringPrefectureIds(fmt).ToHashSet();
            Assert.Greater(regionPrefectures.Count, 1, "前提: 自地区は複数県から成る");

            var yearIndex = 1;
            var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            var myPlacement = new List<int> { NationService.ManagerSchoolId };

            var field = SpringRegionalEntry.BuildField(myRegion, fmt, calendarYear, myPlacement, yearIndex);

            Assert.IsNotEmpty(field, "地区大会の出場校が組めている");
            Assert.IsTrue(field.Any(s => s.Id != NationService.ManagerSchoolId), "自校以外の出場校が1校以上いる（自校だけだと下の検査が空振りする）");
            foreach (var school in field)
            {
                if (school.Id == NationService.ManagerSchoolId) continue;   // 自校は県IDがプレイヤーの本拠地のまま
                CollectionAssert.Contains(regionPrefectures, school.PrefectureId,
                    school.Name + "（県ID " + school.PrefectureId + "）が自地区外から混ざった");
            }
        }
    }
}
