using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Unity.Components;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>打者HUDの守備位置の色が、オーダー画面のチップと同じ（2026-12-31 オーナー指示）。</summary>
    public class HudPositionColorTests
    {
        [Test]
        public void EveryPosition_HasTheSameColorsAsTheOrderScreen()
        {
            using var panel = new UiPanelForTest("Assets/UI/Components/YearSummary.uxml", 1600, 900);
            var all = System.Enum.GetValues(typeof(FieldPosition)).Cast<FieldPosition>().Where(p => FieldPositionNames.Kanji2(p).Length > 0).ToList();
            Assert.AreEqual(10, all.Count, "前提: 9つの守備位置と指名打者");
            var pairs = new List<(FieldPosition Pos, VisualElement Hud, PositionChip Order)>();
            foreach (var p in all)
            {
                var hud = MatchLiveController.HudPosChip(p);
                var order = new PositionChip(FieldPositionNames.Abbr(p));
                panel.Content.Add(hud);
                panel.Content.Add(order);
                pairs.Add((p, hud, order));
            }
            panel.Layout();
            foreach (var (pos, hud, order) in pairs)
            {
                var text = hud.Q<Label>(className: "mhud-cp__t");
                Assert.AreEqual(FieldPositionNames.Kanji2(pos), text.text);
                Assert.AreEqual(order.resolvedStyle.backgroundColor, hud.resolvedStyle.backgroundColor, pos + " の地の色");
                Assert.AreEqual(order.resolvedStyle.color, text.resolvedStyle.color, pos + " の字の色");
                Assert.Greater(hud.resolvedStyle.backgroundColor.a, 0.99f, pos + " に地の色が無い");
            }
            Assert.AreEqual(5, pairs.Select(x => (Color32)x.Hud.resolvedStyle.backgroundColor).Distinct().Count(), "投・捕・内野・外野・指の5色");
        }
    }
}
