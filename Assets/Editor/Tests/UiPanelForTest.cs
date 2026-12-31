using System;
using NUnit.Framework;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>ゲームと同じ見た目の指定で部品を組み、配置（位置・文字の幅）を測るための窓。使い終わったら Dispose する。</summary>
    public sealed class UiPanelForTest : IDisposable
    {
        private static readonly string[] Sheets =
        {
            "Assets/UI/tokens.uss", "Assets/UI/KokoSimTheme.uss", "Assets/UI/Components/components.uss",
            "Assets/UI/Components/scorebook.uss", "Assets/Editor/Tests/ScoutBoardTests.uss",
        };

        private readonly EditorWindow _window;

        /// <param name="uxml">画面いっぱいに出す部品。</param>
        public UiPanelForTest(string uxml, int width, int height)
        {
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(20, 20, 800, 400);
            _window.ShowPopup();
            var root = new VisualElement { style = { position = Position.Absolute, width = width, height = height } };
            root.AddToClassList("ui-root");
            root.AddToClassList("sbk");
            foreach (var s in Sheets) root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(s));
            Content = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(uxml).Instantiate();
            Content.style.flexGrow = 1;
            root.Add(Content);
            _window.rootVisualElement.Add(root);
        }

        public VisualElement Content { get; }

        /// <summary>予約された処理と配置計算を進める（窓の描画を待たない）。</summary>
        public void Layout()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var panel = _window.rootVisualElement.panel;
            var type = panel.GetType();
            var scheduler = type.GetProperty("scheduler", any)?.GetValue(panel);
            for (var i = 0; i < 4; i++)
            {
                scheduler?.GetType().GetMethod("UpdateScheduledEvents", any)?.Invoke(scheduler, null);
                type.GetMethod("ValidateLayout", any).Invoke(panel, null);
            }
        }

        /// <summary>文字が要る幅[px]。文字があるのに測れない（0）なら、書体が使えていない＝欠けの検査が素通りするので落とす。</summary>
        public static float NeededWidth(TextElement l)
        {
            var w = l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
            if (!string.IsNullOrWhiteSpace(l.text)) Assert.Greater(w, 0f, "文字の幅が測れていない（-unity-text-generator: standard が効いていない）: " + l.text);
            return w;
        }

        public void Dispose()
        {
            _window.Close();
            LogAssert.ignoreFailingMessages = false;
        }
    }
}
