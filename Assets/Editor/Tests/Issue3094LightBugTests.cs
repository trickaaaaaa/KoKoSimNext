using KokoSim.Engine.Nation;
using KokoSim.Unity.Players;
using KokoSim.Unity.Records;
using KokoSim.Unity.Scout;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>まとめ issue #3094（Unity のデータ画面の軽いバグ）の再現テスト。</summary>
    public class Issue3094LightBugTests
    {
        [TestCase(69.6, "69")]
        [TestCase(70.0, "70")]
        [TestCase(0.4, "0")]
        public void FundsText_FloorsSoShownAmountIsAlwaysAffordable(double funds, string text)
            => Assert.That(FundsText.Floor(funds), Is.EqualTo(text));

        [Test]
        public void SlotWord_ShowsUsedOverSlots()
            => Assert.That(ScoutState.SlotWordFor(1, 3), Is.EqualTo("スカウト枠 1／3人"));

        [Test]
        public void PlayerSelection_ClampTo_BringsIndexBackIntoShrunkRoster()
        {
            PlayerSelection.Index = 27;
            Assert.That(PlayerSelection.ClampTo(18), Is.EqualTo(17));
            Assert.That(PlayerSelection.Index, Is.EqualTo(17));
            Assert.That(PlayerSelection.ClampTo(0), Is.EqualTo(0));
            PlayerSelection.Index = 0;
        }

        private static SchoolRecord Rec(string summer, int? summerYear, string spring, int? springYear)
        {
            var r = new SchoolRecord();
            var t = typeof(SchoolRecord);
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            t.GetProperty("SummerAppearanceLabel", F).SetValue(r, summer);
            t.GetProperty("SpringAppearanceLabel", F).SetValue(r, spring);
            t.GetProperty("LastSummerYear", F).SetValue(r, summerYear);
            t.GetProperty("LastSpringYear", F).SetValue(r, springYear);
            return r;
        }

        [Test]
        public void LastKoshien_NoneSpringOnlySummerOnlyAndBoth()
        {
            Assert.That(RecordsScreenController.LastKoshienValue(Rec("", null, "", null)), Is.EqualTo("―"));
            Assert.That(RecordsScreenController.LastKoshienValue(Rec("", null, "初出場", 2027)), Is.EqualTo("春 初出場"));
            Assert.That(RecordsScreenController.LastKoshienValue(Rec("初出場", 2027, "", null)), Is.EqualTo("夏 初出場"));
            Assert.That(RecordsScreenController.LastKoshienValue(Rec("S", 2026, "P", 2027)), Is.EqualTo("春 P"));
            Assert.That(RecordsScreenController.LastKoshienValue(Rec("S", 2027, "P", 2026)), Is.EqualTo("夏 S"));
            Assert.That(RecordsScreenController.LastKoshienValue(Rec("S", 2027, "P", 2027)), Is.EqualTo("夏 S"));
        }
    }
}
