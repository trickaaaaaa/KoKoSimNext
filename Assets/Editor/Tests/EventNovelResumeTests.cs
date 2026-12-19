using System.Linq;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>会話の途中で画面を離れても、戻ると離れた行の続きから読める（issue #2408）。</summary>
    public class EventNovelResumeTests
    {
        private VisualElement _root;
        private Label _say;
        private int _closed;

        [SetUp]
        public void SetUp()
        {
            SaveGameIO.ResetForNewGame();
            EventService.Clear();
            _closed = 0;
            _root = new VisualElement();
            _say = new Label { name = "ev-say" };
            _root.Add(_say);
            _root.Add(new VisualElement { name = "ev-choices" });
        }

        [TearDown]
        public void TearDown() => EventService.Clear();

        // ホームの OnEnable と同じ＝部品を作り直して開く。
        private EventNovelView Open()
        {
            var view = new EventNovelView(_root, () => _closed++);
            Assert.IsTrue(view.OpenNext());
            return view;
        }

        private static PresentedEvent Talk(string id, params string[] says) => new PresentedEvent
        {
            Id = id,
            Lines = says.Select(s => new PresentedLine { Who = "", Name = "", Say = s }).ToList(),
        };

        [Test]
        public void LeavingMidConversation_ResumesAtTheSameLine()
        {
            EventService.PushPresented(Talk("a", "一", "二", "三"));
            EventService.PushPresented(Talk("b", "四", "五"));
            var view = Open();
            view.Advance();
            Assert.AreEqual("二", _say.text);
            view.Dispose();

            view = Open();
            Assert.AreEqual("二", _say.text, "離れた行から続く");
            view.Advance();
            view.Dispose();

            view = Open();
            Assert.AreEqual("三", _say.text, "最後の行で離れても戻らない");
            view.Advance();
            Assert.AreEqual("四", _say.text, "次の会話は1行目から");
            view.Advance();
            view.Advance();
            Assert.AreEqual(1, _closed);
            Assert.IsFalse(EventService.HasPending);
        }

        [Test]
        public void LeavingBeforeOrAfterChoice_KeepsTheChoiceAndAppliesItOnce()
        {
            Assert.IsTrue(EventService.PushChoiceEvent("grade_friction", 0.0));
            var e = EventService.Peek();
            var view = Open();
            while (e.CurrentLine < e.Lines.Count - 1) view.Advance();
            var lastBefore = e.CurrentLine;
            view.Dispose();

            view = Open();
            Assert.AreEqual(lastBefore, e.CurrentLine, "選ぶ前に離れても選択肢の行のまま");
            Assert.IsTrue(e.AwaitingChoice);
            Assert.Greater(_root.Q<VisualElement>("ev-choices").childCount, 0, "選択肢が出ている");

            view.Choose(e.Choices[0].Stance);
            var count = e.Lines.Count;
            Assert.AreEqual(lastBefore + 1, e.CurrentLine);
            view.Dispose();

            view = Open();
            Assert.AreEqual(lastBefore + 1, e.CurrentLine, "結果の行で離れても続きから");
            Assert.IsFalse(e.AwaitingChoice, "選び直しにならない");
            Assert.AreEqual(count, e.Lines.Count);
            view.Dispose();
        }
    }
}
