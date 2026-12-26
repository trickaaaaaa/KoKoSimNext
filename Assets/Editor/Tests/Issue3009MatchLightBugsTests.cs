using System.Globalization;
using System.Threading;
using KokoSim.Bootstrap;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>軽いバグ Unity Match（2/3）（issue #3009）の見張り。</summary>
    public class Issue3009MatchLightBugsTests
    {
        // 項目3: 判定テロップを撮影用に出したとき、入りが終わった「止めて見せる」コマ（不透明度1・拡大率1）になる
        [Test]
        public void ShowCallForCapture_ShowsOpaqueFullSizeFace()
        {
            var el = new Match2DPlaybackElement();
            el.ShowCallForCapture("tl-call-out");
            var face = el.Q(className: "tl-call-out");
            Assert.IsNotNull(face);
            Assert.AreEqual(1f, face.style.opacity.value, 1e-4f);
            Assert.AreEqual(1f, face.style.scale.value.value.x, 1e-4f);
            Assert.AreEqual("tl-call-out", el.JudgementFaceForCapture);
        }

        // 項目8: 小数点にカンマを使う地域設定でも、起動時の固定の後は「.342」「2.14」
        [Test]
        public void StatFormats_IgnoreCommaDecimalCulture_AfterBootstrap()
        {
            var oldCur = Thread.CurrentThread.CurrentCulture;
            var oldDef = CultureInfo.DefaultThreadCurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                CultureBootstrap.Apply();
                Assert.AreEqual(".342", MatchLiveStatsProvider.Avg(0.342));
                Assert.AreEqual("1.42", MatchLiveStatsProvider.LiveEra(null, 2, 38));
                Assert.AreEqual("1.50", (1.5).ToString("0.00"));   // 固定していない書式の所にも効く
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = oldCur;
                CultureInfo.DefaultThreadCurrentCulture = oldDef;
            }
        }

        // 項目8: 書式を直接固定した所は、起動時の固定が無くても崩れない
        [Test]
        public void AvgAndEra_AreInvariantEvenUnderDeDe()
        {
            var old = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.AreEqual(".342", MatchLiveStatsProvider.Avg(0.342));
                Assert.AreEqual("1.42", MatchLiveStatsProvider.LiveEra(null, 2, 38));
            }
            finally { Thread.CurrentThread.CurrentCulture = old; }
        }
    }
}
