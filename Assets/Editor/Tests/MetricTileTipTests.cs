using System.IO;
using System.Text.RegularExpressions;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Unity.Components;
using KokoSim.Unity.NewGame;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>issue #3066: 指標タイルの説明（英字の名前だけ）と、UXML に大会の実名が残らないこと。</summary>
    public class MetricTileTipTests
    {
        private static string TipOf(string id)
        {
            var def = MetricCatalog.Default[id];
            var tile = new MetricTileView();
            tile.SetMetric(def, new MetricValue(id, 1.0, null, null, MetricState.Normal), new AnalyticsCoefficients());
            return HoverTip.TextOf(tile);
        }

        [TestCase("A7")]  // 本塁打
        [TestCase("A8")]  // 打点
        [TestCase("D2")]  // 防御率
        public void Tile_WithJapaneseOnlyName_HasNoTip(string id) => Assert.AreEqual("", TipOf(id));

        [TestCase("A15")] // OPS
        [TestCase("D14")] // WHIP
        [TestCase("D8")]  // K/9
        [TestCase("A12")] // 打率 AVG
        public void Tile_WithLatinName_HasTip(string id) => Assert.IsNotEmpty(TipOf(id));

        /// <summary>読み方のある指標は、説明の下に1文ずつ改行して出る。無い指標は今までどおり1行（issue #3671）。</summary>
        [Test]
        public void Tip_ShowsTheReadingUnderTheDescription_OneSentencePerLine()
        {
            foreach (var id in MetricReadings.Ids)
            {
                var def = MetricCatalog.Default[id]; var lines = TipOf(id).Split('\n');
                Assert.AreEqual(def.Description, lines[0], id); Assert.AreEqual(def.Reading, string.Concat(lines).Substring(def.Description.Length), id);
                Assert.That(lines.Length, Is.InRange(2, 3), id); for (var i = 1; i < lines.Length; i++) StringAssert.EndsWith("。", lines[i], id);
            }
            Assert.AreEqual(MetricCatalog.Default["D14"].Description, TipOf("D14"));
        }

        [Test]
        public void UxmlDisplayText_HasNoRealTournamentName()
        {
            var dir = Path.Combine(Application.dataPath, "UI");
            foreach (var file in Directory.GetFiles(dir, "*.uxml", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(file) == "ComponentGallery.uxml") continue;
                var text = Regex.Replace(File.ReadAllText(file), "<!--.*?-->", "", RegexOptions.Singleline);
                foreach (Match m in Regex.Matches(text, "\\btext=\"([^\"]*)\""))
                    Assert.IsFalse(m.Groups[1].Value.Contains("甲子園"), Path.GetFileName(file) + " の表示文字に実名: " + m.Groups[1].Value);
            }
        }

        [Test]
        public void StrongAimText_UsesTheGivenTournamentName()
        {
            StringAssert.Contains("聖地も夢ではない", StartStrengthSelectController.StrongAimText("聖地"));
        }
    }
}
