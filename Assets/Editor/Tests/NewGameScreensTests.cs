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
                Assert.AreNotEqual(p.Name, p.Region);
                Assert.IsNotEmpty(p.Stadium, p.Name);
            }
            Assert.AreEqual(1f, Enumerable.Range(0, 47).Max(i => PrefectureProfile.Of(i).SchoolsRatio), 1e-6f);
            Assert.AreEqual(47, Enumerable.Range(0, 47).Select(i => PrefectureProfile.Of(i).Stadium == "" ? "" : PrefectureProfile.Of(i).Name).Distinct().Count());
        }

        [TestCase(13, "地区予選=7地区・4校ずつのリーグ戦 県大会へ=各組の上位2校 関東大会へ=上位2校")]
        [TestCase(22, "地区予選=5地区・勝ち抜き戦 県大会へ=各地区の上位6校 東海大会へ=上位3校")]
        [TestCase(33, "地区予選=4地区・勝ち抜き戦 県大会へ=合わせて32校 中国大会へ=上位3校")]
        [TestCase(39, "県大会=予選なし・全校の勝ち抜き戦 九州大会へ=上位2校")]
        [TestCase(25, "府大会=予選なし・全校の勝ち抜き戦 近畿大会へ=上位2校＋決定戦の勝者")]
        [TestCase(26, "府大会=予選なし・全校の勝ち抜き戦 近畿大会へ=上位3校")]
        [TestCase(0, "支部予選=10支部・勝ち抜き戦 全道大会へ=各支部の上位3校 神宮大会へ=優勝校")]
        [TestCase(12, "地区予選=2地区・勝ち抜き戦 都大会へ=合わせて62校 神宮大会へ=優勝校")]
        public void AutumnFormat_IsTheOneTheGamePlays(int prefecture, string expected)
            => Assert.AreEqual(expected, string.Join(" ", PrefectureProfile.Of(prefecture).Autumn.Select(a => a.Label + "=" + a.Text)));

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
            var steps = _panel.Content.Q("pms-autumn");
            for (var i = 0; i < 47; i++)
            {
                var p = PrefectureProfile.Of(i);
                stadium.text = p.Stadium;
                stadium.EnableInClassList("pms-stadium--long", p.Stadium.Length > 12);
                name.text = p.Name;
                steps.Clear();
                foreach (var (label, text) in p.Autumn)
                {
                    var row = new VisualElement();
                    row.AddToClassList("pms-step");
                    var k = new Label(label);
                    k.AddToClassList("pms-step__k");
                    var v = new Label(text);
                    v.AddToClassList("pms-step__v");
                    v.AddToClassList("f-body-bd");
                    row.Add(k);
                    row.Add(v);
                    steps.Add(row);
                }
                _panel.Layout();
                foreach (var row in steps.Children())
                {
                    Assert.LessOrEqual(UiPanelForTest.NeededWidth((Label)row[0]), 150f, p.Name);
                    Assert.LessOrEqual(UiPanelForTest.NeededWidth((Label)row[1]), 316f, p.Name);
                }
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
