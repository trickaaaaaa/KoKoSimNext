using System.IO;
using System.Text.RegularExpressions;
using KokoSim.Unity.Components;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>説明の吹き出し（issue #2585）。UI Toolkit の tooltip はエディタ専用なので、実行時コードに代入を残さない。</summary>
    public class HoverTipTests
    {
        [Test]
        public void Host_IsTheScreenRoot_NotASmallPartInsideIt()
        {
            // 画面(ui-root) ＞ ポップアップの幕(ui-root) ＞ 行：幕でなく画面に置く
            var screen = new VisualElement(); screen.AddToClassList("ui-root");
            var scrim = new VisualElement(); scrim.AddToClassList("ui-root"); screen.Add(scrim);
            var row = new VisualElement(); scrim.Add(row);
            Assert.AreSame(screen, HoverTip.Host(row), "root が無い画面では、いちばん外側の ui-root に置く");

            var outer = new VisualElement(); outer.AddToClassList("root"); outer.Add(screen);
            Assert.AreSame(outer, HoverTip.Host(row), "root がある画面では root に置く");
        }

        [Test]
        public void Set_Twice_ReplacesTheText_AndEmptyClearsIt()
        {
            var row = new VisualElement();
            HoverTip.Set(row, "a");
            HoverTip.Set(row, "b");   // 二重登録せず文字だけ替わる
            Assert.AreEqual("b", HoverTip.TextOf(row));
            HoverTip.Set(row, "");
            Assert.AreEqual("", HoverTip.TextOf(row));
        }

        [Test]
        public void NoTooltipAssignmentInRuntimeCode()
        {
            var root = Path.Combine(Application.dataPath);
            var rx = new Regex(@"(?<![\w])\.?tooltip\s*=[^=]");
            foreach (var f in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var rel = f.Replace('\\', '/');
                if (rel.Contains("/Editor/")) continue;
                foreach (var line in File.ReadAllLines(f))
                {
                    var t = line.TrimStart();
                    if (t.StartsWith("//") || t.StartsWith("///")) continue;
                    Assert.IsFalse(rx.IsMatch(line), rel + ": " + line.Trim());
                }
            }
        }
    }
}
