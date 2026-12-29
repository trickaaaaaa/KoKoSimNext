using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>記録の［戦績］の「大会」の列。どの大会と回戦の組み合わせでも、字が隣の相手校に隠れない。</summary>
    public class RecordsMatchColumnTests
    {
        private static readonly string[] Sheets =
        {
            "Assets/UI/tokens.uss", "Assets/UI/KokoSimTheme.uss", "Assets/UI/Components/components.uss",
            "Assets/UI/Components/scorebook.uss", "Assets/UI/RecordsScreen.uss", "Assets/Editor/Tests/RecordsMatchColumnTests.uss",
        };

        private EditorWindow _window;

        [TearDown]
        public void Cleanup()
        {
            if (_window != null) _window.Close();
            _window = null;
            LogAssert.ignoreFailingMessages = false;
        }

        [Test]
        public void CupAndRound_FitTheColumn_ForEveryCombination()
        {
            var rounds = new[]
            {
                "1回戦", "10回戦", "準々決勝", "準決勝", "決勝", "リーグ第3戦",
                BracketMatch.ThirdPlaceRoundName, "出場校決定戦",
            };
            var root = Build();
            var labels = new List<Label>();
            foreach (TournamentKind kind in Enum.GetValues(typeof(TournamentKind)))
                foreach (var round in rounds)
                {
                    var row = new VisualElement();
                    row.AddToClassList("rc-mt");
                    var cup = new Label(TournamentKindNames.Of(kind) + " " + round);
                    cup.AddToClassList("rc-mt__cup");
                    row.Add(cup);
                    var opponent = new Label("伊勢原東高校");
                    opponent.AddToClassList("rc-mt__opp");
                    row.Add(opponent);
                    root.Add(row);
                    labels.Add(cup);
                }
            for (var i = 0; i < 3; i++) Layout();

            var bad = new List<string>();
            foreach (var l in labels)
            {
                var need = l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                Assert.That(need, Is.GreaterThan(30f), "前提: 文字の幅が測れている " + l.text);
                if (need > l.contentRect.width) bad.Add(l.text + " 必要 " + need.ToString("F0") + " > 列 " + l.contentRect.width.ToString("F0"));
            }
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

        private VisualElement Build()
        {
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(20, 20, 800, 400);
            _window.ShowPopup();
            var root = new VisualElement { style = { width = 1540 } };
            foreach (var c in new[] { "ui-root", "sbk", "rc-test" }) root.AddToClassList(c);
            foreach (var s in Sheets) root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(s));
            _window.rootVisualElement.Add(root);
            return root;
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
