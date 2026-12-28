using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Analytics;
using KokoSim.Unity.Member;
using KokoSim.Unity.Practice;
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

        [Test]
        public void PracticeMatch_OwnTier_FollowsDisplayedPoints_NotRawStrength()
        {
            SaveGameIO.ResetForNewGame();
            GameSeed.Reset(20261228UL);
            NationService.Reset();
            var own = NationService.ManagerSchool();
            own.Strength = 49.6;   // 表示点は四捨五入で 50 → D。丸める前の 49.6 だと E になる
            Assert.That(Tiers.DisplayPoints(own.Strength), Is.EqualTo(50));
            Assert.That(PracticeMatchState.OwnTier(own), Is.EqualTo(Tiers.FromStrength(50)));
            Assert.That(PracticeMatchState.OwnTier(own), Is.Not.EqualTo(own.Tier));
            var label = new PracticeMatchState().BuildView().OwnLabel;
            Assert.That(label, Does.EndWith("総合 " + Tiers.FromStrength(50) + "（50）"));
        }

        [Test]
        public void MemberSetting_SlotRankForNumber1_MatchesComparePitchingTier()
        {
            SaveGameIO.ResetForNewGame();
            GameSeed.Reset(20261228UL);
            NationService.Reset();
            foreach (var p in RosterService.Active)
                Assert.That(MemberSettingState.SlotRank(p, 1),
                    Is.EqualTo(PlayerStrengthProfile.Compute(p, TeamStrengthCoeff.Default).PitchingTier.ToString()), p.Name);
        }

        [Test]
        public void CompareIndexOf_FollowsIdAndDropsDepartedPlayer()
        {
            SaveGameIO.ResetForNewGame();
            GameSeed.Reset(20261228UL);
            NationService.Reset();
            var roster = RosterService.Active;
            Assert.That(PlayerAnalyticsController.CompareIndexOf(roster, -1), Is.EqualTo(-1));
            Assert.That(PlayerAnalyticsController.CompareIndexOf(roster, roster[3].Id), Is.EqualTo(3));
            // 名簿が入れ替わっても Id で引く（添字3の人が抜けたら、残りの添字が詰まっても別人にならない）
            var shrunk = roster.Where((_, i) => i != 3).ToList();
            Assert.That(PlayerAnalyticsController.CompareIndexOf(shrunk, roster[3].Id), Is.EqualTo(-1));
            Assert.That(PlayerAnalyticsController.CompareIndexOf(shrunk, roster[4].Id), Is.EqualTo(3));
        }
    }
}
