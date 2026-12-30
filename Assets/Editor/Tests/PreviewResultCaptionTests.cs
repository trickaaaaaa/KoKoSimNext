using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Practice;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Tournament;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 大会展望の「九州大会優勝」「福岡県大会ベスト8」と6角形（issue #3428）。センバツぶんは選考のときに控えてセーブに載る
    /// （元の順位は選考発表で消える）。
    /// </summary>
    public class PreviewResultCaptionTests
    {
        private static readonly int Fukuoka = PrefectureNames.IdOf("fukuoka");

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", Fukuoka, null);
        }

        [TearDown]
        public void Cleanup()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
        }

        /// <summary>地区ごとに、県の上位から順位付きの出場校を作る（実際の大会は解かない）。</summary>
        private static List<int> Placement(string region, int perPrefecture)
            => Enumerable.Range(0, PrefectureNames.JisOrder.Count).Where(p => PrefectureNames.RegionOf(p) == region)
                .SelectMany(p => NationService.Nation.InPrefecture(p).OrderByDescending(s => s.Strength).Take(perPrefecture))
                .OrderByDescending(s => s.Strength).Select(s => s.Id).ToList();

        /// <summary>他県の秋の県大会の順位（強い順の16校）。21世紀枠の2校はここから選ばれる（試合は解かない）。</summary>
        private static List<AutumnPrefectureResult> OtherPrefectures()
            => Enumerable.Range(0, PrefectureNames.JisOrder.Count).Where(p => p != Fukuoka).Select(p =>
            {
                var schools = NationService.Nation.InPrefecture(p).OrderByDescending(s => s.Strength).ToList();
                return new AutumnPrefectureResult(p, PrefectureNames.JapaneseOf(p), PrefectureNames.RegionOf(p),
                    schools.Take(16).Select(s => s.Id).ToList(), schools.Count);
            }).ToList();

        /// <summary>前の進行の他県の順位は、新しく始めたら残らない（issue #3497）。</summary>
        [Test]
        public void OtherPrefecturesPlacings_DoNotSurviveANewGame()
        {
            AutumnBackgroundSim.SetResultsForTest(OtherPrefectures());
            Assert.AreEqual(46, AutumnBackgroundSim.PrefectureResults.Count, "前提");
            SaveGameIO.ResetForNewGame();
            Assert.IsEmpty(AutumnBackgroundSim.PrefectureResults);
        }

        [Test]
        public void Selection_KeepsTheAutumnPlacings_ThroughTheAnnouncementAndASave()
        {
            var autumn = OtherPrefectures();
            AutumnBackgroundSim.SetResultsForTest(autumn);
            var mine = Placement("kyushu", 2);
            mine.Insert(1, NationService.ManagerSchoolId);   // 自校は九州大会の準優勝
            var others = PrefectureNames.RegionRomaji.Distinct().Where(r => r != "kyushu")
                .Select(r => new RegionalResult(r, Placement(r, r is "tokyo" or "hokkaido" ? 16 : 3), true)).ToList();

            SenbatsuEntry.ContinueFrom("kyushu", mine, others, "kanto", GameClock.YearIndex);
            var field = GameSession.Current.PendingSenbatsuFieldIds.ToList();
            Assert.AreEqual(32, field.Count);
            CollectionAssert.Contains(field, NationService.ManagerSchoolId, "前提: 自校が選ばれている");
            var century = GameSession.Current.SenbatsuCenturyIds;
            Assert.AreEqual(2, century.Count, "21世紀枠");
            CollectionAssert.IsSubsetOf(century, autumn.SelectMany(r => r.PlacementIds), "21世紀枠は、用意した他県の順位から選ばれる");

            void Check(string when)
            {
                Assert.AreEqual("九州大会準優勝", Caption(NationService.ManagerSchool()), when + ": 自校");
                Assert.AreEqual("九州大会優勝", Caption(NationService.SchoolById(mine[0])), when);
                foreach (var r in others)
                    Assert.AreEqual(PrefectureNames.RegionDisplayName(r.Region) + "大会優勝", Caption(NationService.SchoolById(r.PlacementIds[0])), when);
            }

            Check("選考の直後");
            SenbatsuEntry.Announce();
            Check("選考発表のあと（自地区の順位は消えている）");
            var save = SaveGameIO.Capture();
            SaveGameIO.ResetForNewGame();
            Assert.IsEmpty(GameSession.Current.SenbatsuPlacings, "新しく始めたら前の控えは残らない");
            SaveGameIO.Restore(save);
            Check("読み直したあと");

            save.SenbatsuPlacings = new List<SchoolPlacing>();   // 項目の無い古いセーブ
            SaveGameIO.Restore(save);
            Assert.AreEqual("", Caption(NationService.SchoolById(mine[0])), "控えが無ければ何も出さない");
        }

        private static string Caption(School s) => TournamentPreviewState.ResultCaption(TournamentKind.SenbatsuKoshien, s);

        [Test]
        public void CenturySchool_ShowsThePrefecturalTournament()
        {
            var school = NationService.Nation.InPrefecture(Fukuoka).First();
            GameSession.Current.SetSenbatsuCenturyIds(new[] { school.Id });
            GameSession.Current.SetSenbatsuPlacings(new[] { new SchoolPlacing(school.Id, 6, 60) });
            Assert.AreEqual("福岡県大会ベスト8", Caption(school));
        }

        [Test]
        public void AutumnRegional_ShowsThePrefecturalResult_AndSummerKoshienShowsNothing()
        {
            var ids = NationService.Nation.InPrefecture(Fukuoka).Take(8).Select(s => s.Id).ToList();
            ids.Insert(0, NationService.ManagerSchoolId);
            GameSession.Current.SetSpectatedAutumnPlacement(ids);

            Assert.AreEqual("福岡大会優勝", TournamentPreviewState.ResultCaption(TournamentKind.Regional, NationService.ManagerSchool()));
            Assert.AreEqual("福岡大会準優勝", TournamentPreviewState.ResultCaption(TournamentKind.Regional, NationService.SchoolById(ids[1])));
            Assert.AreEqual("九州大会優勝", TournamentPreviewState.ResultCaption(TournamentKind.Jingu, NationService.ManagerSchool()));
            Assert.AreEqual("", TournamentPreviewState.ResultCaption(TournamentKind.SummerKoshien, NationService.ManagerSchool()));
            Assert.IsNull(TournamentPreviewState.ResultCaption(TournamentKind.Summer, NationService.ManagerSchool()), "県大会は試合数のまま");
        }

        [Test]
        public void TagLine_LeavesNoSeparator_WhenThereIsNoResult()
        {
            Assert.AreEqual("総合 A", new TournamentPreviewState.RosterBlock { Tag = "総合 A", StatsCaption = "" }.TagLine);
            Assert.AreEqual("総合 A ／ 九州大会優勝", new TournamentPreviewState.RosterBlock { Tag = "総合 A", StatsCaption = "九州大会優勝" }.TagLine);
        }

        /// <summary>同じ学校の6角形が、練習試合の相手画面と大会展望で同じ形（軸の順・ラベル・長さ）。大会展望は数字を出さない。</summary>
        [Test]
        public void Hexagon_MatchesThePracticeOpponentScreen()
        {
            var practice = new PracticeMatchState().BuildView().Cards[0];
            var opponent = NationService.SchoolById(practice.SchoolId);
            var field = NationService.PrefectureSchools.Where(s => s.Id != opponent.Id).Take(15).ToList();
            field.Add(opponent);
            var year = GameSession.Current.Year;
            var excerpt = TournamentPreviewBuilder.BuildRosterFor(opponent, field, berths: 2, yearIndex: year,
                teamProvider: (s, y) => PlayerMatchResolver.PeekOpponentTeam(s), strengthCoefficients: TeamStrengthCoeff.Default);
            var preview = TeamRadarAxes.WithoutNumbers(excerpt.Strength);

            CollectionAssert.AreEqual(new[] { "打撃力", "投手力", "守備力", "機動力", "選手層", "精神力" }, preview.Select(a => a.Label).ToArray());
            CollectionAssert.AreEqual(practice.Radar.Select(a => (a.Label, a.Value01)).ToArray(),
                preview.Select(a => (a.Label, a.Value01)).ToArray());
            Assert.IsTrue(preview.All(a => a.ValueText == ""), "大会展望に数字が出ている");
        }
    }
}
