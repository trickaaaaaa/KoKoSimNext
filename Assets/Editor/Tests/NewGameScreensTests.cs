using System.IO;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.NewGame;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>「はじめから」の県選択と強さ選択（設計書06 §3.0a・2026-12-30 オーナー決定）。</summary>
    public class NewGameScreensTests
    {
        private UiPanelForTest _panel;

        [TearDown]
        public void TearDown()
        {
            _panel?.Dispose();
            _panel = null;
            SaveGameIO.ResetForNewGame();
        }

        [Test]
        public void PrefectureProfile_CountsTheSchoolsOfTheGeneratedNation()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            for (var i = 0; i < 47; i++)
            {
                var p = PrefectureProfile.Of(i);
                Assert.AreEqual(NationService.Nation.InPrefecture(i).Count(), p.Schools, p.Name);
                Assert.AreEqual(i == 0 || i == 12 ? 2 : 1, p.GoalSchools, p.Name + " の夏の代表");
                Assert.AreNotEqual(p.Name, p.Region);
                Assert.IsNotEmpty(p.Stadium, p.Name);
            }
            Assert.AreEqual(1f, Enumerable.Range(0, 47).Max(i => PrefectureProfile.Of(i).SchoolsRatio), 1e-6f);
            Assert.AreEqual(47, Enumerable.Range(0, 47).Select(i => PrefectureProfile.Of(i).Stadium == "" ? "" : PrefectureProfile.Of(i).Name).Distinct().Count());
        }

        [Test]
        public void EveryRegionHasItsOwnColor()
        {
            var uss = File.ReadAllText("Assets/UI/PrefectureSelect.uss");
            var regions = Enumerable.Range(0, 47).Select(PrefectureNames.RegionOf).Distinct().ToList();
            var colors = regions.Select(r =>
            {
                var m = System.Text.RegularExpressions.Regex.Match(uss, "--pms-r-" + r + ": (#[0-9A-F]{6});");
                Assert.IsTrue(m.Success, r + " の色が無い");
                return m.Groups[1].Value;
            }).ToList();
            Assert.AreEqual(regions.Count, colors.Distinct().Count());
        }

        [Test]
        public void LongestPrefectureTextsFitInTheCard()
        {
            _panel = new UiPanelForTest("Assets/UI/PrefectureSelect.uxml", 1600, 900);
            var stadium = _panel.Content.Q<Label>("pms-stadium");
            var name = _panel.Content.Q<Label>("pms-name");
            var ok = _panel.Content.Q<Button>("pms-ok");
            for (var i = 0; i < 47; i++)
            {
                var p = PrefectureProfile.Of(i);
                stadium.text = p.Stadium;
                stadium.EnableInClassList("pms-stadium--long", p.Stadium.Length > 12);
                name.text = p.Name;
                _panel.Layout();
                Assert.LessOrEqual(UiPanelForTest.NeededWidth(stadium), 466f, p.Stadium);
                Assert.LessOrEqual(UiPanelForTest.NeededWidth(name), 466f, p.Name);
            }
            Assert.LessOrEqual(ok.worldBound.yMax, 890f, "決定のボタンが画面の外");
            Assert.LessOrEqual(stadium.worldBound.yMax, ok.worldBound.yMin - 16f, "紹介がボタンに重なる");
        }

        /// <summary>6角形は、その強さで実際に始めた部員の力。才能中心を動かしたら、ここが知らせる。</summary>
        [Test]
        public void StrengthShapes_MatchWhatTheGameReallyStartsWith([Values] StartStrength strength)
        {
            var sum = new double[6];
            var n = 0;
            foreach (var prefecture in new[] { 13, 21, 24 })   // 学校の多い県・中くらい・少ない県
                for (ulong seed = 1; seed <= 4; seed++, n++)
                {
                    SaveGameIO.StartNewSchool("舞鶴", prefecture, null, seed, strength);
                    var real = Values(TeamStrengthProfile.Compute(RosterService.Active, TeamStrengthCoeff.Default));
                    for (var i = 0; i < 6; i++) sum[i] += real[i];
                }
            var drawn = Values(StartStrengthShapes.Of(strength));
            for (var i = 0; i < 6; i++) Assert.AreEqual(sum[i] / n, drawn[i], 5.0, strength + " の " + i + " 番目の軸");
        }

        private static double[] Values(TeamStrength s) => new[] { s.Batting, s.Pitching, s.Defense, s.Mobility, s.Depth, s.Mental };
    }
}
