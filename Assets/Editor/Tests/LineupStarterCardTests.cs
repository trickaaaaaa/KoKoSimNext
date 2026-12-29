using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Unity.Lineup;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>オーダー画面の先発投手カード。怪我・約束の札が、投打の字や成績に重ならず、カードに収まる。</summary>
    public class LineupStarterCardTests
    {
        private static readonly string[] Sheets =
        {
            "Assets/UI/tokens.uss", "Assets/UI/KokoSimTheme.uss", "Assets/UI/Components/components.uss",
            "Assets/UI/Components/scorebook.uss", "Assets/UI/LineupSetting.uss", "Assets/Editor/Tests/LineupStarterCardTests.uss",
        };

        private EditorWindow _window;

        [TearDown]
        public void Cleanup()
        {
            if (_window != null) _window.Close();
            _window = null;
            LogAssert.ignoreFailingMessages = false;
        }

        // 札なし／怪我だけ／約束だけ／両方。成績は桁の多い投手にする
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void Texts_NeverOverlap_AndStayInsideTheCard(bool injured, bool promised)
        {
            var v = new LineupSettingView
            {
                HasStartingPitcher = true, StartingPitcherName = "小笠原　龍之介", StartingPitcherNumber = 1, StartingPitcherIsCaptain = true,
                StartingPitcherGradeYear = 3, StartingPitcherHandLabel = "右投右打",
                StartingPitcherEraText = "12.18", StartingPitcherInningsText = "100⅔", StartingPitcherStrikeoutsText = "124",
            };
            if (injured) v.StartingPitcherInjury = new InjuryChipView { Head = "炎症・中度／あと", RowHead = "中度・あと", Digits = "12", Unit = "週" };
            if (promised) v.StartingPitcherPromise = new PromiseChipView { Label = "1年から試合に出す", Breaks = true };

            var card = Build(v);
            var texts = card.Query<Label>().ToList().Where(l => l.text != "").ToList();
            Assert.That(texts.Count, Is.GreaterThan(8), "前提: 字が並んでいる");
            var bad = new List<string>();
            var frame = card.worldBound;
            foreach (var l in texts)
            {
                var need = l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                // 背番号と守備位置の札（1文字・大きさは決まっている）は、この窓では幅を測れない。重なりだけを見る
                if (l.text.Length > 1) Assert.That(need, Is.GreaterThan(0f), "前提: 文字の幅が測れている " + l.text);
                if (need > l.contentRect.width + 1f) bad.Add("「" + l.text + "」 必要 " + need.ToString("F0") + " > 欄 " + l.contentRect.width.ToString("F0"));
                var r = l.worldBound;
                if (r.xMin < frame.xMin || r.xMax > frame.xMax || r.yMin < frame.yMin || r.yMax > frame.yMax) bad.Add("「" + l.text + "」がカードからはみ出す " + r + " / " + frame);
            }
            for (var i = 0; i < texts.Count; i++)
                for (var j = i + 1; j < texts.Count; j++)
                    if (Ink(texts[i]).Overlaps(Ink(texts[j]))) bad.Add("「" + texts[i].text + "」と「" + texts[j].text + "」が重なる");
            Assert.IsEmpty(bad, string.Join("\n", bad));
            Assert.AreEqual(injured ? 1 : 0, card.Query(className: "sbk-injury").ToList().Count);
            Assert.AreEqual(promised ? 1 : 0, card.Query(className: "sbk-promise").ToList().Count);
        }

        /// <summary>行の高さには字の無い余白があるので、上下3px・左右1pxを除いて比べる。</summary>
        private static Rect Ink(VisualElement e)
        {
            var r = e.worldBound;
            return new Rect(r.x + 1f, r.y + 3f, r.width - 2f, r.height - 6f);
        }

        private VisualElement Build(LineupSettingView v)
        {
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(20, 20, 800, 200);
            _window.ShowPopup();
            var root = new VisualElement { style = { width = 620 } };   // 左の列（スタメン）の幅
            foreach (var c in new[] { "root", "ui-root", "sbk", "lu-root" }) root.AddToClassList(c);
            foreach (var s in Sheets) root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(s));
            root.style.paddingLeft = root.style.paddingRight = 0;
            var card = LineupSettingController.StartingPitcherCard(v);
            root.Add(card);
            _window.rootVisualElement.Add(root);
            for (var i = 0; i < 4; i++) Layout();
            Assert.That(card.worldBound.width, Is.EqualTo(620f).Within(1f), "前提: カードの幅");
            Assert.That(card.worldBound.height, Is.EqualTo(60f).Within(1f), "前提: カードの高さ");
            return card;
        }

        /// <summary>予約された処理と配置計算を1回ぶん進める（窓の描画を待たない）。</summary>
        private void Layout()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var panel = _window.rootVisualElement.panel;
            var type = panel.GetType();
            var scheduler = type.GetProperty("scheduler", any)?.GetValue(panel);
            scheduler?.GetType().GetMethod("UpdateScheduledEvents", any)?.Invoke(scheduler, null);
            type.GetMethod("ValidateLayout", any).Invoke(panel, null);
        }
    }
}
