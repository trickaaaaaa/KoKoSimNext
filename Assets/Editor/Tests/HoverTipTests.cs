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
        public void Set_RootClassMissing_FallsBackToUiRootAndReplacesText()
        {
            var screen = new VisualElement();
            screen.AddToClassList("ui-root");
            var row = new VisualElement();
            screen.Add(row);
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
