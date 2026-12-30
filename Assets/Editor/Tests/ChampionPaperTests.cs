using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Components;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 優勝の号外の紙面（縦書きの割り付け・大見出しの長さ・得点表・写真）。文の中身は engine の ChampionExtraTests が見張る。
    /// 回し方: python3 tools/run-editmode-tests.py ChampionPaperTests
    /// </summary>
    public class ChampionPaperTests
    {
        private const float Size = 10f;

        private static List<VerticalArticle.Glyph> Arrange(string[] text, int columns, int rows, out int used)
            => VerticalArticle.Arrange(text, new Vector2(Size + (columns - 1) * Size * 1.5f, rows * Size), Size, out used);

        // ── 縦書き ──

        [Test]
        public void Article_RunsDownThenLeft_WithAnIndent()
        {
            var g = Arrange(new[] { "あいうえお" }, columns: 2, rows: 4, out var used);
            Assert.That(used, Is.EqualTo(1));
            Assert.That(new string(g.Select(x => x.C).ToArray()), Is.EqualTo("　あいうえお"));
            Assert.That(g[1].At.y, Is.EqualTo(Size), "1字下げて始まる");
            Assert.That(g[4].At.x, Is.LessThan(g[3].At.x), "次の列は左");
            Assert.That(g[4].At.y, Is.EqualTo(0f));
        }

        [Test]
        public void Article_KeepsPunctuationOffTheTopOfAColumn()
        {
            var g = Arrange(new[] { "あいう。えお" }, columns: 2, rows: 4, out _);
            var stop = g.First(x => x.C == '。');
            Assert.That(stop.At.x, Is.EqualTo(g[3].At.x), "句点は前の列の下へはみ出させる");
            Assert.That(stop.At.y, Is.EqualTo(4 * Size));

            g = Arrange(new[] { "あいうっえ" }, columns: 2, rows: 4, out _);
            var small = g.First(x => x.C == 'っ');
            Assert.That(small.At.y, Is.EqualTo(Size), "小さい字は、前の1字ごと次の列へ送る");
            Assert.That(g.First(x => x.C == 'う').At, Is.EqualTo(new Vector2(small.At.x, 0f)));
        }

        [Test]
        public void Article_DropsWholeSentencesFromTheEnd_WhenTheBoxIsFull()
        {
            var g = Arrange(new[] { "あいう。", "えおかきくけこ。" }, columns: 2, rows: 4, out var used);
            Assert.That(used, Is.EqualTo(1));
            Assert.That(g.Last().C, Is.EqualTo('。'), "文の途中で切らない");
            Assert.That(Arrange(new string[0], 2, 4, out used), Is.Empty);
            Assert.That(used, Is.EqualTo(0));
        }

        // ── 大見出し ──

        [TestCase("遠藤", 2f)]
        [TestCase("11K完投", 3f)]
        [TestCase("決勝2ラン", 5f)]
        [TestCase("宮前商工 初の甲子園", 9.5f)]
        public void Headline_CountsARunOfLettersAsOneCell(string text, float cells)
            => Assert.That(NewspaperHeadline.LengthOf(text), Is.EqualTo(cells).Within(1e-3f));

        [Test]
        public void Paper_SpinsInAndLandsAlmostStraight()
        {
            ChampionPaperView.SpinAt(0f, out var scale, out var degrees, out var opacity);
            Assert.That(scale, Is.LessThan(0.1f)); Assert.That(degrees, Is.LessThan(-360f)); Assert.That(opacity, Is.EqualTo(0f));
            ChampionPaperView.SpinAt(ChampionPaperView.SpinSeconds, out scale, out degrees, out opacity);
            Assert.That(scale, Is.EqualTo(1f).Within(1e-3f)); Assert.That(Mathf.Abs(degrees), Is.LessThan(1f)); Assert.That(opacity, Is.EqualTo(1f));
        }

        // ── 紙面 ──

        private static ChampionExtraPage Page(int innings) => new ChampionExtraPage
        {
            TopLead = "同点の九回", TopAccent = "最後は空振り三振", SideHeadline = "宮前商工 初の甲子園", Hero = new ChampionHero(true, 1, "遠藤", "11K完投"),
            MainTitle = "最後まで投げ切る", MainText = new[] { "本文。" }, SubTitle = "七回に勝ち越し", SubText = new string[0],
            Away = new ChampionLine("青雲学院", Enumerable.Repeat("0", innings).ToArray(), 2),
            Home = new ChampionLine("いちき串木野中央", Enumerable.Repeat("0", innings - 1).Append("2×").ToArray(), 3),
            Batteries = "（青）桑原―中村　（宮）遠藤―山縣", LongHits = "▽二塁打　杉浦（宮）", Congratulation = "祝 甲子園出場",
            Road = new[] { new ChampionRoadGame("準決勝", "秦野台", 2, 1), new ChampionRoadGame("決勝", "青雲学院", 3, 2) },
        };

        [Test]
        public void Paper_FillsTheTable_AndLeavesOutAnEmptyArticle()
        {
            var host = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/Components/ChampionPaper.uxml").Instantiate();
            int next = 0;
            var view = new ChampionPaperView(host, () => next++);
            Assert.That(view.IsOpen, Is.False);
            view.Open(Page(10), "2028年\n7月28日", national: true, photo: null, ring: null);
            Assert.That(view.IsOpen, Is.True);
            var rows = host.Query(className: "cp-score__row").ToList();
            Assert.That(rows.Count, Is.EqualTo(2));
            foreach (var row in rows) Assert.That(row.childCount, Is.EqualTo(12), "校名・10回・合計");
            Assert.That(rows.Select(r => r[10].ClassListContains("cp-score__c--wide")), Is.All.True, "2字入る回は、上下そろえて広げる");
            Assert.That(rows.Select(r => r[9].ClassListContains("cp-score__c--wide")), Is.All.False);
            Assert.That(host.Query(className: "cp-road__g").ToList().Count, Is.EqualTo(2));
            Assert.That(host.Q("cp-sub-box").style.display.value, Is.EqualTo(DisplayStyle.None), "書くことが無い記事の枠は出さない");
            Assert.That(host.Q("cp-cup-l").ClassListContains("cp-cup--national"), Is.True);
            view.Close();
            Assert.That(view.IsOpen, Is.False);
            Assert.That(next, Is.EqualTo(0));
        }

        [TestCase(ChampionTone.First, false, false)]
        [TestCase(ChampionTone.Again, true, false)]
        [TestCase(ChampionTone.Streak, false, true)]
        public void Paper_ChangesItsColors_WithTheKindOfTitle(ChampionTone tone, bool again, bool streak)
        {
            var host = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/Components/ChampionPaper.uxml").Instantiate();
            var view = new ChampionPaperView(host, () => { });
            view.Open(Page(9) with { Tone = ChampionTone.Streak }, "", false, null, null);   // 前の紙面の色が残らないこと
            view.Open(Page(9) with { Tone = tone }, "", false, null, null);
            var root = host.Q("cp-root");
            Assert.That((root.ClassListContains("cp--again"), root.ClassListContains("cp--streak")), Is.EqualTo((again, streak)));
        }

        // ── 写真 ──

        /// <summary>主役の写真が撮れて、利き手がどちらでも主役が枠の中にいる。撮り終わったら、喜びの場面は残らない。</summary>
        [TestCase(true, false)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void HeroPhoto_KeepsTheHeroInTheFrame(bool pitcher, bool left)
        {
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(960, 600);
            for (int i = 0; i < 6; i++) rig.Tick(1f / 30f);
            var photo = pitcher ? rig.ShootPitcherPhoto(860, 587, null, null, left, false, 18) : rig.ShootBatterPhoto(860, 587, null, null, left, false);
            try
            {
                Assert.That(photo, Is.Not.Null);
                Assert.That((photo.width, photo.height), Is.EqualTo((860, 587)));
                var head = rig.HeroInPhotoForCapture;
                Assert.That(head.x, Is.InRange(0.15f, 0.62f), "主役の頭の横の位置（右側は大見出しが重なる）");
                Assert.That(head.y, Is.InRange(0.30f, 0.85f), "主役の頭の縦の位置");
                Assert.That(rig.WalkoffSceneActive, Is.False);
                Assert.That((rig.Target.width, rig.Target.height), Is.EqualTo((960, 600)), "試合の画質へ戻す");
            }
            finally { if (photo != null) { photo.Release(); Object.DestroyImmediate(photo); } }
        }
    }
}
