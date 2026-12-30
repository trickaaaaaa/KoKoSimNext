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
            view.Open(Page(10), national: true, shots: null, ring: null);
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
            view.Open(Page(9) with { Tone = ChampionTone.Streak }, false, null, null);   // 前の紙面の色が残らないこと
            view.Open(Page(9) with { Tone = tone }, false, null, null);
            var root = host.Q("cp-root");
            Assert.That((root.ClassListContains("cp--again"), root.ClassListContains("cp--streak")), Is.EqualTo((again, streak)));
        }

        // ── 勝ち方で形の変わる紙面 ──

        private static readonly ChampionLayout[] Layouts = (ChampionLayout[])System.Enum.GetValues(typeof(ChampionLayout));

        private static ChampionExtraPage Sample(ChampionLayout layout, bool longest = false) => ChampionExtra.Compose(ChampionPaperSamples.For(layout, longest).Input);

        private static ChampionPaperView NewView(out VisualElement host)
        {
            host = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/Components/ChampionPaper.uxml").Instantiate();
            return new ChampionPaperView(host, () => { });
        }

        /// <summary>どの紙面も組めて、選ばれた1枚だけが出る（前に出した紙面は残らない）。空の見出しが無い。</summary>
        [TestCaseSource(nameof(Layouts))]
        public void EveryLayout_ShowsItsOwnPageOnly(ChampionLayout layout)
        {
            Show(layout, longest: false);
            if (layout != ChampionLayout.Hero) Show(layout, longest: true);
        }

        private static void Show(ChampionLayout layout, bool longest)
        {
            var page = Sample(layout, longest);
            Assert.That(page.Layout, Is.EqualTo(layout), "見本の試合が、狙った紙面になる");
            var view = NewView(out var host);
            view.Open(Sample(layout == ChampionLayout.Team ? ChampionLayout.Hero : ChampionLayout.Team), true, null, null);
            view.Open(page, true, null, null);
            var on = Layouts.Where(l => host.Q(ChampionPaperView.PageName(l)).ClassListContains("cpp--on")).ToArray();
            Assert.That(on, Is.EqualTo(new[] { layout }));
            foreach (var l in host.Q(ChampionPaperView.PageName(layout)).Query<Label>().ToList())
                Assert.That(string.IsNullOrEmpty(l.text) && !MayBeEmpty(l), Is.False, "空の文字: " + l.name + " " + string.Join(" ", l.GetClasses()));

            // 打線の表の、位置や打順の無い行（見出し・計）
            static bool MayBeEmpty(Label l) => l.ClassListContains("cpp-rout__c") || l.name == "long";
        }

        [Test]
        public void Members_ListsEveryoneOnTheBench()
        {
            NewView(out var host).Open(Sample(ChampionLayout.Members), true, null, null);
            Assert.That(host.Query(className: "cpp-members__row").ToList().Count, Is.EqualTo(20));
            Assert.That(host.Q("list-l").childCount, Is.EqualTo(10));
        }

        [Test]
        public void Streak_RaisesTheNewestFlagHighest()
        {
            NewView(out var host).Open(Sample(ChampionLayout.Streak), true, null, null);
            var flags = host.Query(className: "cpp-streak__flag").ToList();
            Assert.That(flags.Select(f => f.Q<Label>().text), Is.EqualTo(new[] { "2026", "2027", "2028" }));
            Assert.That(flags.Select(f => f[0].style.height.value.value), Is.Ordered.Ascending);
        }

        [Test]
        public void Shutout_LinesUpAZeroForEveryInning()
        {
            NewView(out var host).Open(Sample(ChampionLayout.Shutout), true, null, null);
            var runs = host.Query<Label>(className: "cpp-shutout__runs").ToList();
            Assert.That(runs.Select(l => l.text), Is.EqualTo(Enumerable.Repeat("0", 9)));
        }

        [Test]
        public void Rout_AddsUpTheLineup()
        {
            NewView(out var host).Open(Sample(ChampionLayout.Rout), true, null, null);
            var rows = host.Query(className: "cpp-rout__row").ToList();
            Assert.That(rows.Count, Is.EqualTo(11), "見出し・9人・計");
            Assert.That(rows.Last().Query<Label>().ToList().Select(l => l.text), Is.EqualTo(new[] { "", "", "計", "43", "20", "16" }));
            Assert.That(host.Q<Label>("own").text + host.Q<Label>("opp").text, Is.EqualTo("16-1"));
        }

        /// <summary>横の見出しは、入りきらないときだけ小さくし、寄せる側へそろえる。</summary>
        [TestCase(300f, 400f, TextAnchor.MiddleLeft, 100f, 0f)]
        [TestCase(300f, 400f, TextAnchor.MiddleRight, 100f, 100f)]
        [TestCase(300f, 400f, TextAnchor.MiddleCenter, 100f, 50f)]
        [TestCase(800f, 400f, TextAnchor.MiddleRight, 50f, 0f)]
        public void Headline_ShrinksOnlyWhenItDoesNotFit(float natural, float width, TextAnchor align, float size, float left)
        {
            var fit = NewspaperHeadline.FitRow(natural, 100f, width, align);
            Assert.That((fit.Size, fit.Left), Is.EqualTo((size, left)));
        }

        /// <summary>横書きの記事は、枠に入る文までで切り、行の頭に句読点を置かない。</summary>
        [Test]
        public void Prose_KeepsWholeSentences_AndGluesPunctuation()
        {
            Assert.That(ChampionPaperView.Prose(new[] { "勝った（三年）。", "打った。" }, 100), Is.EqualTo("勝った（三<nobr>年）。</nobr>打っ<nobr>た。</nobr>"));
            Assert.That(ChampionPaperView.Prose(new[] { "あいう。", "えおか。" }, 7), Is.EqualTo("あい<nobr>う。</nobr>"));
            Assert.That(ChampionPaperView.Prose(new[] { "あいう。" }, 2), Is.EqualTo("あい<nobr>う。</nobr>"), "最初の文は必ず入れる");
        }

        // ── 写真 ──

        /// <summary>
        /// 試合のどこで撮っても、打つ瞬間が同じ形になる。姿勢の刻みの端数を持ち越すと1コマずれ、優勝の場面の後は打者の体の動きが切れたままになる。
        /// </summary>
        [Test]
        public void SwingPhoto_IsTheSameWheneverItIsTaken()
        {
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(960, 600);
            var hands = new List<Vector3>();
            for (int k = 0; k < 8; k++)
            {
                for (int i = 0; i < 6; i++) rig.Tick(0.0301f + k * 0.0011f);
                if (k == 4)
                {
                    rig.BeginChampionScene(20, true);
                    for (int i = 0; i < 60; i++) rig.Tick(0.017f);
                }
                foreach (var s in rig.ShootSwingPhotos(90, 133, null, null, false, false, DuelStageRig.SwingThrough)) { s.Release(); Object.DestroyImmediate(s); }
                hands.Add(rig.BatterAnimator.GetBoneTransform(HumanBodyBones.LeftHand).position);
            }
            for (int k = 1; k < hands.Count; k++) Assert.That(Vector3.Distance(hands[k], hands[0]), Is.LessThan(0.02f), k + "回目の手の位置");
        }

        /// <summary>輪が映っている間は、組み直さずにその場で撮る。撮ったら場面を畳む。</summary>
        [Test]
        public void RingPhoto_UsesTheSceneAlreadyOnScreen()
        {
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(960, 600);
            rig.BeginChampionScene(20, true);
            Assert.That(rig.RingIsUp, Is.False, "まだ走っている途中");
            for (int i = 0; i < 600 && !rig.RingIsUp; i++) rig.Tick(1f / 30f);
            Assert.That(rig.RingIsUp, Is.True);
            float before = rig.WalkoffCelebrateSeconds;
            var photo = rig.ShootRingPhoto(512, 250, null, null, 20, DuelStageRig.RingView.Team);
            try
            {
                Assert.That(photo, Is.Not.Null);
                Assert.That(before, Is.GreaterThan(0f));
                Assert.That(rig.HeroInPhotoForCapture.x, Is.InRange(0.35f, 0.65f));
                Assert.That(rig.WalkoffSceneActive, Is.False);
            }
            finally { if (photo != null) { photo.Release(); Object.DestroyImmediate(photo); } }
        }

        /// <summary>紙面ごとの写真が撮れて、写す選手が枠の中にいる。左投げ・左打ちは左右が入れ替わる。撮り終わったら試合の画質へ戻る。</summary>
        [TestCase("team", false, 0.35f, 0.65f)]
        [TestCase("streak", false, 0.35f, 0.65f)]
        [TestCase("sky", false, 0.3f, 0.7f)]
        [TestCase("stadium", false, 0.2f, 0.6f)]
        [TestCase("stride", false, 0.5f, 0.8f)]
        [TestCase("stride", true, 0.2f, 0.5f)]
        [TestCase("stride-side", false, 0.5f, 0.8f)]
        [TestCase("release", false, 0.6f, 0.9f)]
        [TestCase("release", true, 0.1f, 0.4f)]
        [TestCase("release-side", false, 0.5f, 0.9f)]
        [TestCase("swing", false, 0.25f, 0.75f)]
        [TestCase("swing", true, 0.25f, 0.75f)]
        public void PagePhoto_KeepsThePlayerInTheFrame(string kind, bool left, float from, float to)
        {
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
            rig.EnsureSize(960, 600);
            for (int i = 0; i < 6; i++) rig.Tick(1f / 30f);
            RenderTexture[] shots = kind switch
            {
                "team" => new[] { rig.ShootRingPhoto(1024, 500, null, null, 20, DuelStageRig.RingView.Team) },
                "streak" => new[] { rig.ShootRingPhoto(1024, 350, null, null, 20, DuelStageRig.RingView.Streak) },
                "sky" => new[] { rig.ShootRingPhoto(500, 500, null, null, 20, DuelStageRig.RingView.Sky) },
                "stadium" => new[] { rig.ShootStadiumPhoto(1024, 335, null, null, left, false) },
                "swing" => rig.ShootSwingPhotos(338, 498, null, null, left, false, DuelStageRig.SwingSequence),
                _ => new[] { rig.ShootPitcherSidePhoto(480, 480, null, null, left, kind.EndsWith("-side"), kind.StartsWith("release")) },
            };
            try
            {
                Assert.That(shots, Has.Length.EqualTo(kind == "swing" ? 4 : 1).And.None.Null);
                var head = rig.HeroInPhotoForCapture;
                Assert.That(head.x, Is.InRange(from, to), "頭の横の位置");
                Assert.That(head.y, Is.InRange(0.2f, 0.95f), "頭の縦の位置");
                Assert.That(rig.WalkoffSceneActive, Is.False);
                Assert.That((rig.Target.width, rig.Target.height), Is.EqualTo((960, 600)), "試合の画質へ戻す");
            }
            finally { foreach (var s in shots ?? new RenderTexture[0]) if (s != null) { s.Release(); Object.DestroyImmediate(s); } }
        }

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
