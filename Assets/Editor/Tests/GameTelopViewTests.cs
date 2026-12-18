using KokoSim.Unity.Match.Telops;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>プレイボール／ゲームセット／タイブレーク（GameTelopView）の差し替え。</summary>
    public class GameTelopViewTests
    {
        private static readonly Color Accent = new Color32(0xc0, 0x1c, 0x2c, 0xff);

        private static (GameTelopView view, VisualElement barLeft, VisualElement barRight) Build()
        {
            var root = new VisualElement();
            string[] names =
            {
                "gt-dim", "gt-lines", "gt-line-1", "gt-line-2", "gt-line-3", "gt-line-4", "gt-line-5",
                "gt-group", "gt-shadow", "gt-extrude", "gt-face", "gt-sub", "gt-bar-left", "gt-bar-right",
            };
            foreach (var n in names) root.Add(new VisualElement { name = n });
            return (new GameTelopView(root), root.Q<VisualElement>("gt-bar-left"), root.Q<VisualElement>("gt-bar-right"));
        }

        [Test]
        public void GameSet_AfterPlayBall_ReleasesTheSchoolColorOnTheBars()
        {
            var (view, left, right) = Build();

            view.Play(GameTelopKind.PlayBall, Accent);
            Assert.AreEqual(Accent, left.style.backgroundColor.value);
            Assert.AreEqual(Accent, right.style.backgroundColor.value);

            view.Play(GameTelopKind.GameSet, Accent);
            Assert.AreEqual(StyleKeyword.Null, left.style.backgroundColor.keyword, "ゲームセットの横棒にスクールカラーが残る");
            Assert.AreEqual(StyleKeyword.Null, right.style.backgroundColor.keyword);
            Assert.IsTrue(left.ClassListContains("tl-gs-bar"));
        }

        [Test]
        public void TieBreak_AfterGameSet_TakesTheSchoolColorAgain()
        {
            var (view, left, right) = Build();
            view.Play(GameTelopKind.GameSet, Accent);
            view.Play(GameTelopKind.TieBreak, Accent);
            Assert.AreEqual(Accent, left.style.backgroundColor.value);
            Assert.AreEqual(Accent, right.style.backgroundColor.value);
            Assert.IsTrue(left.ClassListContains("tl-tb-bar"));
            Assert.IsFalse(left.ClassListContains("tl-gs-bar"));
        }
    }
}
