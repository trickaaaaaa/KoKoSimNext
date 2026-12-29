using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Players;
using KokoSim.Unity.Scout;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>スカウトや気づきで分かった隠しパラメータが、選手画面に同じ言葉で残る（issue #3455）。</summary>
    public class HiddenReadingScreenTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static Dictionary<string, HiddenParam> HiddenOf(string name)
        {
            var index = RosterService.Active.ToList().FindIndex(p => p.Name == name);
            Assert.GreaterOrEqual(index, 0, name + " が入部していない");
            return new PlayerDetailState().BuildView(index).Hidden.ToDictionary(h => h.Key);
        }

        [Test]
        public void AfterJoining_TheScreenShowsExactlyWhatTheScoutsHadFound()
        {
            var joinYear = GameClock.YearIndex + 1;
            Assert.IsTrue(ProspectService.Confirm(joinYear));
            // スカウトで獲った子も同じ学年に混ぜる（受動枠の末尾と差し替わる）
            var recruit = ProspectGenerator.Intake(joinYear + 50, new RosterCoefficients(), new Xoshiro256Random(77)).First();
            ProspectService.AbsorbScouted(new[] { new ScoutCandidate { Player = recruit } });

            var reports = ProspectService.Current.Reports;
            Assert.GreaterOrEqual(reports.Count, 3, "前提: 予定者が3人以上いる");
            Assert.IsTrue(reports.Last().Recruited);
            for (var i = 0; i < reports.Count; i++)
            {
                // 一部だけ・なし・全部（スカウトの子は全部）
                var all = i == reports.Count - 1;
                reports[i].KnowsGrowthType = all || i % 3 == 1;
                reports[i].KnowsPotential = all || i % 3 == 2;
                reports[i].KnowsPersonality = all || i % 3 == 1;
                reports[i].KnowsInjuryResistance = all || i % 3 == 2;
            }
            var before = new ScoutState().BuildView().Rows;
            Assert.AreEqual(reports.Count, before.Count, "前提: スカウト画面に入部予定者が並んでいる");
            Assert.IsTrue(before.Any(r => r.GrowthType != null) && before.Any(r => r.GrowthType == null));

            RosterService.AdvanceYear(joinYear);

            foreach (var row in before)
            {
                var hidden = HiddenOf(row.Name);
                Assert.AreEqual(row.GrowthType ?? "？", hidden["成長タイプ"].Value, row.Name);
                Assert.AreEqual(row.Potential ?? "？", hidden[HiddenParameters.PotentialLabel].Value, row.Name);
                Assert.AreEqual(row.Personality ?? "？", hidden["性格"].Value, row.Name);
                Assert.AreEqual(row.InjuryResistance ?? "？", hidden["故障耐性"].Value, row.Name);
                Assert.AreEqual(row.Personality != null, hidden["性格"].Axes.All(a => a.SeenHigh.HasValue), row.Name);
                Assert.IsTrue(hidden["成長タイプ"].Fields.All(f => !f.Known), "分野ごとの見立ては気づきでしか付かない");
            }
        }

        [Test]
        public void GrowthTypeInsight_ShowsUpUnderTheGrowthTypeRow()
        {
            var p = RosterService.Active[0];
            Assert.IsTrue(HiddenOf(p.Name)["成長タイプ"].Fields.All(f => f.Value == "？"));
            p.SetGrowthTypeReading("pitching", GrowthType.Late);
            p.SetGrowthTypeReading("defense", GrowthType.Early);

            var growth = HiddenOf(p.Name)["成長タイプ"];
            Assert.IsFalse(growth.Known, "基本の型はスカウトでしか分からない");
            CollectionAssert.AreEqual(new[] { ("投手", "晩成"), ("打撃", "？"), ("守備", "早熟") }, growth.Fields.Select(f => (f.Key, f.Value)).ToArray());
        }

        [TestCase(1.0, TestName = "Insight_Right_NoticeAndScreenAgree")]
        [TestCase(0.0, TestName = "Insight_Misread_NoticeAndScreenAgree")]
        public void Insight_NoticeAndScreenAgree(double accuracy)
        {
            var p = RosterService.Active[0];
            var c = new InsightCoefficients
            {
                BaseWeeklyProb = 1.0, AccuracyBase = accuracy, AccuracyPerTalentEye = 0, AccuracyMax = 1.0,
                RecentGrowthTopicProb = 0, HiddenSkillTopicProb = 0, PersonalityTopicProb = 0, PitcherSenseTopicProb = 0,
                AbilityGrowthAptitudeTopicProb = 0, GrowthTypeTopicProb = 0, PotentialTopicProb = 0.5, InjuryResistanceTopicProb = 1.0,
            };
            var words = new Dictionary<string, string> { ["強い"] = "体が強い", ["普通"] = "体の強さは普通", ["弱い"] = "けがをしやすい" };
            var rng = new Xoshiro256Random(9);
            var seen = new HashSet<InsightTopic>();
            for (var week = 0; week < 30; week++)
            {
                var notice = InsightModel.Week(new[] { p }, 50, rng, c).Single();
                var text = KokoSim.Unity.Home.HomeState.InsightText(notice);
                var hidden = HiddenOf(p.Name);
                seen.Add(notice.Topic);
                if (notice.Topic == InsightTopic.Potential)
                    StringAssert.Contains(hidden[HiddenParameters.PotentialLabel].Value, text);
                else
                    StringAssert.Contains(words[hidden["故障耐性"].Value], text);
            }
            CollectionAssert.AreEquivalent(new[] { InsightTopic.Potential, InsightTopic.InjuryResistance }, seen);
        }

        [TestCase(45, "すごく高い")]
        [TestCase(30, "高い")]
        [TestCase(23, "普通")]
        [TestCase(12, "低い")]
        [TestCase(3, "すごく低い")]
        public void PitcherSense_NoticeAndScreenUseTheSameWord(int sense, string word)
        {
            var p = RosterService.Active[0];
            p.PitcherSense = sense;
            var c = new InsightCoefficients
            {
                BaseWeeklyProb = 1.0, AccuracyBase = 1.0, AccuracyPerTalentEye = 0, AccuracyMax = 1.0,
                RecentGrowthTopicProb = 0, HiddenSkillTopicProb = 0, PersonalityTopicProb = 0, PitcherSenseTopicProb = 1.0,
            };
            var notice = InsightModel.Week(new[] { p }, 50, new Xoshiro256Random(9), c).Single();
            Assert.AreEqual(p.Name + "の投手センスは" + word + "かもしれない。", KokoSim.Unity.Home.HomeState.InsightText(notice));
            Assert.AreEqual(word, HiddenOf(p.Name)["投手センス"].Value);
        }

        [Test]
        public void KnownPotential_FollowsLaterRises()
        {
            var p = RosterService.Active[0];
            p.PotentialKnown = true;
            foreach (var k in AbilityKinds.All) p.SetCap(k, 45);
            Assert.AreEqual("平均的な選手", HiddenOf(p.Name)["将来性"].Value);
            foreach (var k in AbilityKinds.All) p.SetCap(k, 85);
            Assert.AreEqual("全国を代表する選手", HiddenOf(p.Name)["将来性"].Value);
        }
    }
}
