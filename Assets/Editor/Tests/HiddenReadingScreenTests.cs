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
                Assert.AreEqual(row.Potential ?? "？", hidden["才能上限"].Value, row.Name);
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

        [Test]
        public void KnownPotential_FollowsLaterRises()
        {
            var p = RosterService.Active[0];
            p.PotentialKnown = true;
            foreach (var k in AbilityKinds.All) p.SetCap(k, 45);
            Assert.AreEqual("E", HiddenOf(p.Name)["才能上限"].Value);
            foreach (var k in AbilityKinds.All) p.SetCap(k, 85);
            Assert.AreEqual("A", HiddenOf(p.Name)["才能上限"].Value);
        }
    }
}
