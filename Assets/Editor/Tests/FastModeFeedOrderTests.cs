using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>高速試合モードの速報で、交代・伝令の行が打席結果と時系列で並ぶこと（issue #2968）。</summary>
    public class FastModeFeedOrderTests
    {
        private static List<PlayLogEntry> Log(int n)
        {
            var l = new List<PlayLogEntry>();
            for (var i = 0; i < n; i++) l.Add(new PlayLogEntry(1, true, "打者" + i, PlateAppearanceResult.Strikeout, 0));
            return l;
        }

        private static (FastModeFeed feed, VisualElement host) Make()
        {
            var board = new VisualElement();
            var host = new VisualElement { name = "fm-feed" };
            board.Add(host);
            return (new FastModeFeed(board), host);
        }

        // 新しいものが上＝Insert(0) なので、子の逆順が時系列
        private static List<string> Lines(VisualElement host) =>
            host.Children().Select(c => ((Label)c).text).Reverse().ToList();

        [Test]
        public void NoteBeforePa_IsPlacedJustBeforeThatPaResult()
        {
            var (feed, host) = Make();
            feed.AddNoteAt(2, "NOTE");
            feed.AppendLines(Log(4));
            var lines = Lines(host);
            Assert.AreEqual(5, lines.Count);
            Assert.AreEqual("NOTE", lines[2]);
            Assert.That(lines[3], Does.Contain("打者2"));
            Assert.That(lines[1], Does.Contain("打者1"));
        }

        [Test]
        public void NotesStaySortedByPosition_AndTailNoteGoesLast()
        {
            var (feed, host) = Make();
            feed.AddNoteAt(3, "B");
            feed.AddNoteAt(1, "A");
            feed.AddNoteAt(99, "Z");
            feed.AppendLines(Log(4));
            var lines = Lines(host);
            Assert.AreEqual("A", lines[1]);
            Assert.AreEqual("B", lines[4]);
            Assert.AreEqual("Z", lines[lines.Count - 1]);
        }

        [Test]
        public void NoteBeforeTheShownResults_IsDropped()
        {
            var (feed, host) = Make();
            feed.AppendLines(Log(3));
            feed.AddNoteAt(1, "OLD");
            feed.AddNoteAt(3, "NEW");
            feed.AppendLines(Log(4));
            var lines = Lines(host);
            Assert.IsFalse(lines.Contains("OLD"), "出し終えた打席より前の交代は出さない");
            Assert.AreEqual("NEW", lines[3]);
        }
    }
}
