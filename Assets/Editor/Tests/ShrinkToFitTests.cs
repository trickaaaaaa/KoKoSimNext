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
        private static readonly string[] Names = { "岡本　龍之介", "柳田　空", "長谷川　龍之介" };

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

        // 画面の倍率（1600×900 を基準にした比）。文字の幅は画素の単位へ丸められるので、境目は倍率で変わる。0.8＝1280×720。
        private static readonly float[] Scales = { 0.8f, 1f, 1.2f, 1.6f };

        [Test]
        public void ShrinkToFit_SettlesAtOneSize() => AssertSettles(label => UiComponents.ShrinkToFit(label, MinFont));

        /// <summary>
        /// 画面に載せてから呼んでも、幅が広がったら元の大きさへ戻る。親の幅の見張りが、載せる前に呼んだときしか付かず、
        /// 開いた直後の狭い幅で縮んだまま残ることがあった（#3445）。
        /// </summary>
        [Test]
        public void AttachedRow_GrowsBack_WhenTheRoomWidens()
        {
            var (label, row) = Row("長谷川　龍之介", 40f);
            // 中身の幅のまま（行が広がっても、名前の要素の幅は変わらない）
            label.style.flexGrow = 0;
            label.style.flexBasis = StyleKeyword.Auto;
            _window.rootVisualElement.Add(row);
            Layout();
            UiComponents.ShrinkToFit(label, MinFont);
            row.style.width = 41f + SiblingWidth;
            for (var i = 0; i < 6; i++) Layout();
            Assert.That(label.resolvedStyle.fontSize, Is.EqualTo(MinFont), "前提: 狭い幅では縮む");
            row.style.width = 200f + SiblingWidth;
            for (var i = 0; i < 6; i++) Layout();
            Assert.That(label.resolvedStyle.fontSize, Is.EqualTo(BaseFont), "広がったら元の大きさ");
        }

        private void AssertSettles(System.Action<Label> attach)
        {
            var flickers = new List<string>();
            int full = 0, shrunk = 0;
            foreach (var scale in Scales)
            {
                SetScale(scale);
                foreach (var text in Names)
                for (var room = 30f; room <= 140f; room += 0.5f)
                {
                    var before = _struggles;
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
                    if (sizes.Count > 1 || _struggles > before)
                        flickers.Add($"倍率{scale} {text} 幅{room}: {string.Join("／", sizes)}・収まらない{_struggles - before}回");

                    var size = label.resolvedStyle.fontSize;
                    Assert.That(size, Is.InRange(MinFont, BaseFont), text);
                    if (size >= BaseFont) full++;
                    else shrunk++;
                    // 行の幅は画素の単位へ丸められる＝指定した値でなく、配置された幅と比べる。
                    var actualRoom = row.contentRect.width - row[1].layout.width;
                    if (size >= BaseFont && Width(label) > actualRoom + 0.01f)
                        flickers.Add($"倍率{scale} {text} 幅{actualRoom}: 入らないのに縮んでいない");
                    row.RemoveFromHierarchy();
                }
            }
            Assert.That(full, Is.GreaterThan(50), "入る名前は元の大きさのまま");
            Assert.That(shrunk, Is.GreaterThan(50), "入らない名前は縮む");
            Assert.IsEmpty(flickers, "大きさが行き来する: " + string.Join(" / ", flickers));
        }

        private static float Width(Label label) => label.MeasureTextSize(label.text, 0, VisualElement.MeasureMode.Undefined,
            0, VisualElement.MeasureMode.Undefined).x;

        /// <summary>ホームの故障者の行と同じ形（残りの幅を取る名前＋固定幅の欄）。</summary>
        private static (Label Label, VisualElement Row) Row(string text, float room)
        {
            // 縦は中央寄せ＝字の大きさで名前の高さが変わり、縮める処理がもう一度呼ばれる（行き来はここで回り続ける）。
            var row = new VisualElement
                { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, width = room + SiblingWidth, height = 32 } };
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

        private void SetScale(float scale)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var panel = _window.rootVisualElement.panel;
            panel.GetType().GetProperty("scale", any).SetValue(panel, scale);
            Assert.AreEqual(scale, (float)panel.GetType().GetProperty("scale", any).GetValue(panel), 1e-4f);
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
