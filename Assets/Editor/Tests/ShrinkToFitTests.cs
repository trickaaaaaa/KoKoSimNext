using System.Collections.Generic;
using System.Reflection;
using KokoSim.Unity.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 入らない名前を縮める処理（issue #2440）。幅が境目の名前でも、大きさが1回で決まって行き来しない。
    /// 本物の書体と配置計算で、行の幅を 0.5px ずつ変えて調べる（境目の幅は書体で決まるので、1点では見張れない）。
    /// </summary>
    public class ShrinkToFitTests
    {
        private const float BaseFont = 14f, MinFont = 11f, SiblingWidth = 100f;
        private const string SheetPath = "Assets/Editor/Tests/ShrinkToFitTests.uss";
        private static readonly string[] Names = { "岡本　龍之介", "柳田　空", "勅使河原　龍之介" };

        private EditorWindow _window;
        private int _struggles;

        // 1回の配置計算の中で行き来すると、外からは大きさが変わって見えない。そのときに出るエラーを数える。
        private void CountStruggle(string message, string stack, LogType type)
        {
            if (message.StartsWith("Layout update is struggling")) _struggles++;
        }

        [SetUp]
        public void SetUp()
        {
            LogAssert.ignoreFailingMessages = true;   // 行き来は下の数で判定する（配置計算のエラーは大量に出うる）
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(50, 50, 600, 300);
            _window.ShowPopup();
            _struggles = 0;
            Application.logMessageReceived += CountStruggle;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= CountStruggle;
            if (_window != null) _window.Close();
            LogAssert.ignoreFailingMessages = false;
        }

        [Test]
        public void ShrinkToFit_SettlesAtOneSize() => AssertSettles(label => UiComponents.ShrinkToFit(label, MinFont));

        [Test]
        public void ShrinkGroupToFit_SettlesAtOneSize()
            => AssertSettles(label => UiComponents.ShrinkGroupToFit(new List<Label> { label }, _window.rootVisualElement, MinFont));

        private void AssertSettles(System.Action<Label> attach)
        {
            var flickers = new List<string>();
            int full = 0, shrunk = 0;
            foreach (var text in Names)
                for (var room = 30f; room <= 140f; room += 0.5f)
                {
                    var (label, row) = Row(text, room);
                    attach(label);
                    _window.rootVisualElement.Add(row);
                    for (var i = 0; i < 6; i++) Layout();

                    // 落ち着いたはずの後の大きさ。行き来していれば2種類以上になる。
                    var sizes = new HashSet<float>();
                    for (var i = 0; i < 6; i++)
                    {
                        Layout();
                        sizes.Add(label.resolvedStyle.fontSize);
                    }
                    if (sizes.Count > 1) flickers.Add($"{text} 幅{room}: {string.Join("／", sizes)}");

                    var size = label.resolvedStyle.fontSize;
                    Assert.That(size, Is.InRange(MinFont, BaseFont), text);
                    if (size >= BaseFont) full++;
                    else shrunk++;
                    if (size >= BaseFont && Width(label) > room + 0.01f) flickers.Add($"{text} 幅{room}: 入らないのに元の大きさへ戻る");
                    row.RemoveFromHierarchy();
                }
            Assert.That(full, Is.GreaterThan(50), "入る名前は元の大きさのまま");
            Assert.That(shrunk, Is.GreaterThan(50), "入らない名前は縮む");
            Assert.IsEmpty(flickers, "大きさが行き来する: " + string.Join(" / ", flickers));
            Assert.AreEqual(0, _struggles, "配置計算が収まらない回数");
        }

        private static float Width(Label label) => label.MeasureTextSize(label.text, 0, VisualElement.MeasureMode.Undefined,
            0, VisualElement.MeasureMode.Undefined).x;

        /// <summary>ホームの故障者の行と同じ形（残りの幅を取る名前＋固定幅の欄）。</summary>
        private static (Label Label, VisualElement Row) Row(string text, float room)
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, width = room + SiblingWidth, height = 32 } };
            var label = new Label(text)
            {
                style =
                {
                    flexGrow = 1, flexBasis = 0, minWidth = 0, overflow = Overflow.Hidden,
                    marginLeft = 0, marginRight = 0, paddingLeft = 0, paddingRight = 0,
                },
            };
            // 大きさは USS で決める（縮める処理は、インライン指定が無いときの大きさを基準に控える）。
            label.AddToClassList("hm-inj__n");
            label.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>("Assets/UI/tokens.uss"));
            label.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(SheetPath));
            row.Add(label);
            row.Add(new VisualElement { style = { width = SiblingWidth, flexShrink = 0 } });
            return (label, row);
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
