using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Unity.Components;
using KokoSim.Unity.Players;
using KokoSim.Unity.Practice;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>練習試合の相手校の6角形（issue #3461）。軸の名前と数字が、図の線に重ならず、枠の中に収まる。</summary>
    public class PracticeRadarLayoutTests
    {
        private static readonly string[] Sheets =
        {
            "Assets/UI/tokens.uss", "Assets/UI/KokoSimTheme.uss", "Assets/UI/Components/components.uss",
            "Assets/UI/Components/scorebook.uss", "Assets/UI/PracticeMatch.uss", "Assets/Editor/Tests/PracticeRadarLayoutTests.uss",
        };
        private static readonly string[] Names = { "打撃力", "投手力", "守備力", "機動力", "選手層", "精神力" };

        private EditorWindow _window;

        [SetUp]
        public void SetUp()
        {
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(50, 50, 800, 400);
            _window.ShowPopup();
        }

        [TearDown]
        public void TearDown()
        {
            if (_window != null) _window.Close();
            LogAssert.ignoreFailingMessages = false;
        }

        // 数字は1桁から3桁まで（相手校の戦力は100を超えることがある）。
        [TestCase(7)]
        [TestCase(48)]
        [TestCase(102)]
        public void AxisLabels_StayInsideTheFrame_AndOffTheChart(int value)
        {
            var root = new VisualElement { style = { width = 546 } };   // 右のカードの中身の幅
            foreach (var c in new[] { "root", "ui-root", "sbk" }) root.AddToClassList(c);
            foreach (var s in Sheets) root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(s));
            var host = new VisualElement();
            host.AddToClassList("pm-radar");
            root.Add(host);
            _window.rootVisualElement.Add(root);

            PracticeMatchController.BuildRadar(host).SetData(
                Names.Select(n => new RadarAxis { Label = n, Value01 = value / 100f, ValueText = value.ToString() }).ToList(), "C");
            Layout();
            Layout();

            var frame = host.worldBound;
            Assert.That(frame.height, Is.EqualTo(190f).Within(1f), "前提: 枠の高さ");
            var nodes = host.Query<VisualElement>(className: "radar-axis").ToList();
            Assert.AreEqual(6, nodes.Count);
            var chart = Outline(frame);
            var bad = new List<string>();
            for (var i = 0; i < nodes.Count; i++)
            {
                var r = nodes[i].worldBound;
                Assert.That(r.width, Is.GreaterThan(40f), "前提: 名前と数字の幅が測れている");
                if (r.xMin < frame.xMin || r.xMax > frame.xMax || r.yMin < frame.yMin || r.yMax > frame.yMax) bad.Add(Names[i] + " が枠からはみ出す " + r);
                if (chart.Any(p => r.Contains(p))) bad.Add(Names[i] + " が図に重なる " + r);
            }
            Assert.IsEmpty(bad, string.Join(" / ", bad));
        }

        /// <summary>図のいちばん外の線を細かく刻んだ点。</summary>
        private static List<Vector2> Outline(Rect frame)
        {
            var radius = Mathf.Min(frame.width, frame.height) * PracticeMatchController.RadiusFactor;
            var points = new List<Vector2>();
            for (var i = 0; i < 6; i++)
            {
                var a = RadarChart.AxisPoint(frame.center.x, frame.center.y, radius, i, 6);
                var b = RadarChart.AxisPoint(frame.center.x, frame.center.y, radius, (i + 1) % 6, 6);
                for (var t = 0; t < 50; t++) points.Add(Vector2.Lerp(a, b, t / 50f));
            }
            return points;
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
