using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>大会の開幕の幕（設計書06 §3.10c・2026-12-30 オーナー決定「A 入場行進の幕」）。</summary>
    public class TournamentOpeningTests
    {
        private const string Uxml = "Assets/UI/Components/TournamentOpening.uxml";
        private int _closed;
        private UiPanelForTest _panel;

        [SetUp]
        public void SetUp()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            _closed = 0;
        }

        [TearDown]
        public void TearDown()
        {
            _panel?.Dispose();
            _panel = null;
            TournamentOpeningView.ShowPhotosForCapture();
            SaveGameIO.ResetForNewGame();
        }

        private TournamentOpeningView Open(TournamentOpeningFacts facts)
        {
            _panel = new UiPanelForTest(Uxml, 1600, 900);
            _panel.Content.AddToClassList("to-host");
            var view = new TournamentOpeningView(_panel.Content, () => _closed++);
            Assert.IsTrue(view.Open(facts, Color.red));
            _panel.Layout();
            return view;
        }

        private static TournamentOpeningFacts Longest() => new TournamentOpeningFacts
        {
            Season = "2028年　夏", Name = "明治神宮野球大会（高校の部）全国の部", Schools = 189, GoalLabel = "北信越大会へ",
            GoalSchools = 16, FirstMatch = "10月28日", Opponent = "東海大付属相模原高校", OpponentGrade = "S",
            Stadium = Stadium.Yokohama, StadiumLabel = "決勝　横浜スタジアム",
        };

        private Label L(string name) => _panel.Content.Q<Label>(name);
        private bool Shown(string name) => _panel.Content.Q(name).resolvedStyle.display == DisplayStyle.Flex;

        [Test]
        public void SummerFacts_ComeFromTheTournamentThatJustOpened()
        {
            TournamentEntry.Enter(TournamentKind.Summer);
            var s = GameSession.Current;
            var f = TournamentOpeningFacts.Current("2026年　夏");
            StringAssert.EndsWith(f.Name, s.Title);
            StringAssert.DoesNotContain("年", f.Name, "年は上の段に出す");
            Assert.AreEqual(s.Field.Count, f.Schools);
            Assert.AreEqual("", f.GoalLabel, "甲子園へ1校は当たり前なので書かない（2026-12-30 オーナー指示）");
            Assert.AreEqual(s.NextMatchDateLabel, f.FirstMatch);
            Assert.AreEqual(s.Runner.NextOpponent.Name, f.Opponent);
            Assert.AreEqual(OpponentRank.Of(s.Runner.NextOpponent).ToString(), f.OpponentGrade);
        }

        [Test]
        public void AutumnDistrictFacts_CountTheSchoolsThatReachThePrefecturalTournament()
        {
            TournamentEntry.Enter(TournamentKind.Autumn);
            Assert.AreEqual(TournamentKind.AutumnDistrict, GameSession.Current.Kind, "前提: 地区予選のある県");
            var league = (KokoSim.Engine.Nation.Tournaments.BlockLeagueRunner)GameSession.Current.Runner;
            var f = TournamentOpeningFacts.Current("");
            Assert.AreEqual("県大会へ", f.GoalLabel);
            Assert.AreEqual(league.BuildBlockViews().Count * league.AdvancePerBlock, f.GoalSchools);
            Assert.Less(f.GoalSchools, f.Schools);
            StringAssert.EndsWith("　秋", HomeState.Current.BannerTop);
        }

        [Test]
        public void OutsideATournament_NothingOpens()
        {
            Assert.IsNull(TournamentOpeningFacts.Current(""));
            var host = new VisualElement();
            Assert.IsFalse(new TournamentOpeningView(null, null).Open(Longest(), Color.red));
            Assert.AreEqual(0, host.childCount);
        }

        [Test]
        public void ClosesByItself_Once()
        {
            var view = Open(Longest());
            for (var t = 0f; t < TournamentOpeningView.HoldUntil; t += 1f / 60f) view.Tick(1f / 60f);
            Assert.IsTrue(view.IsOpen);
            for (var t = 0f; t < 1f; t += 1f / 60f) view.Tick(1f / 60f);
            Assert.IsFalse(view.IsOpen);
            Assert.AreEqual(1, _closed);
            Assert.IsFalse(Shown(_panel.Content.name) && _panel.Content.resolvedStyle.display == DisplayStyle.Flex);
        }

        [Test]
        public void PressClosesAtOnce()
        {
            var view = Open(Longest());
            view.Tick(1f / 60f);
            using (var e = PointerDownEvent.GetPooled())
            {
                e.target = L("to-name");
                _panel.Content.panel.visualTree.SendEvent(e);
            }
            Assert.IsFalse(view.IsOpen);
            Assert.AreEqual(1, _closed);
        }

        [Test]
        public void UndecidedPartsAreLeftOut()
        {
            var f = Longest();
            f.GoalLabel = "";
            f.Opponent = "";
            f.OpponentGrade = "";
            Open(f);
            Assert.IsFalse(Shown("to-goal-box"));
            Assert.IsFalse(Shown("to-opponent-box"));
            Assert.IsTrue(Shown("to-first"));
        }

        [Test]
        public void TheBackgroundIsTheStadiumOfTheFinal()
        {
            string Of(TournamentKind kind, int prefecture, int? host = null)
            {
                var s = TournamentOpeningFacts.FinalStadium(kind, prefecture, host);
                return StadiumPhotos.NameOf(s.Model) + "/" + TournamentOpeningFacts.LabelOf(s);
            }
            Assert.AreEqual("StadiumPhoto_yokohama/決勝　横浜スタジアム", Of(TournamentKind.Summer, 13));
            Assert.AreEqual("StadiumPhoto_jingu/決勝　明治神宮野球場", Of(TournamentKind.Summer, 12));
            Assert.AreEqual("StadiumPhoto_koshien/" + DisplayNames.Current.Koshien, Of(TournamentKind.SummerKoshien, 13));
            Assert.AreEqual("StadiumPhoto_koshien/" + DisplayNames.Current.Koshien, Of(TournamentKind.SenbatsuKoshien, 13));
            Assert.AreEqual("StadiumPhoto_jingu/決勝　明治神宮野球場", Of(TournamentKind.Jingu, 13));
            Assert.AreEqual("StadiumPhoto_standard/", Of(TournamentKind.AutumnDistrict, 13), "地区予選は市営球場");
            StringAssert.StartsWith("StadiumPhoto_standard/決勝　", Of(TournamentKind.Autumn, 13), "秋は保土ケ谷＝専用のモデルが無い");
        }

        [Test]
        public void EveryFinalHasItsPicture()
        {
            var seen = new HashSet<string>();
            foreach (TournamentKind kind in System.Enum.GetValues(typeof(TournamentKind)))
                for (var p = 0; p < 47; p++)
                {
                    var stadium = TournamentOpeningFacts.FinalStadium(kind, p, p);
                    if (!seen.Add(StadiumPhotos.NameOf(stadium.Model))) continue;
                    var picture = StadiumPhotos.Load(stadium);
                    Assert.IsNotNull(picture, stadium.Name + " の絵が無い（KokoSim/Duel/球場の全景の絵を焼く）");
                    Assert.AreEqual((1920, 512), (picture.width, picture.height), stadium.Name);
                    Object.DestroyImmediate(picture);
                }
            Assert.AreEqual(49, seen.Count, "47都道府県（東京は神宮）＋甲子園・神宮・汎用");
        }

        [Test]
        public void WithoutThePicture_TheFieldLinesTakeItsPlace()
        {
            Open(Longest());
            Assert.IsTrue(Shown("to-stadium"));
            Assert.IsFalse(Shown("to-lines"));
            Assert.IsNotNull(_panel.Content.Q("to-photo").style.backgroundImage.value.texture);
            _panel.Dispose();

            TournamentOpeningView.HidePhotosForCapture();
            Open(Longest());
            Assert.IsFalse(Shown("to-stadium"));
            Assert.IsTrue(Shown("to-lines"));
            Assert.IsFalse(Shown("to-band"));
            _panel.Layout();
            var mound = _panel.Content.Q("to-lines").worldBound;   // マウンドの丸の上端
            Assert.LessOrEqual(_panel.Content.Q<Label>(className: "to-open").worldBound.yMax, mound.y + mound.height * (1.12f - 0.522f) - 74f, "開幕の字がマウンドに重なる");
        }

        [Test]
        public void ThePictureIsThrownAwayWhenTheCurtainCloses()
        {
            var view = Open(Longest());
            var picture = _panel.Content.Q("to-photo").style.backgroundImage.value.texture;
            for (var t = 0f; t < 4f; t += 1f / 60f) view.Tick(1f / 60f);
            Assert.IsFalse(view.IsOpen);
            Assert.IsTrue(picture == null, "絵がメモリに残っている");
        }

        [Test]
        public void TheWebTrialLeavesThePicturesOut()
            => CollectionAssert.Contains(KokoSim.UnityEditorTools.WebDemoBuild.WebExcludedResourceDirs, StadiumPhotos.ResourceDir);

        [TestCase(true)]
        [TestCase(false)]
        public void LongestTextsFitOnScreen(bool photo)
        {
            if (!photo) TournamentOpeningView.HidePhotosForCapture();
            Open(Longest());
            foreach (var l in _panel.Content.Query<Label>().ToList().Where(l => l.resolvedStyle.display == DisplayStyle.Flex))
            {
                var b = l.worldBound;
                Assert.GreaterOrEqual(b.width + 0.6f, UiPanelForTest.NeededWidth(l), l.name + " が欠ける");
                Assert.IsTrue(b.xMin >= 24f && b.xMax <= 1576f, l.name + " が画面の外 " + b);
            }
        }
    }
}
