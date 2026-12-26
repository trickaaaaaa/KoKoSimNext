using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Tournament;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 他県の学校と当たる大会（地区大会・神宮大会・甲子園・センバツ）だけ、相手校の県名を
    /// ホームの次戦カードと大会展望の名簿に出す（issue #1848）。県内だけの大会では出さない。
    /// </summary>
    public class OpponentPrefectureTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static School School(int id, int prefectureId, string name) =>
            new School { Id = id, Name = name, PrefectureId = prefectureId, Strength = 50 };

        [TestCase(TournamentKind.Regional, true)]
        [TestCase(TournamentKind.SpringRegional, true)]
        [TestCase(TournamentKind.Jingu, true)]
        [TestCase(TournamentKind.SummerKoshien, true)]
        [TestCase(TournamentKind.SenbatsuKoshien, true)]
        [TestCase(TournamentKind.Summer, false)]
        [TestCase(TournamentKind.Autumn, false)]
        [TestCase(TournamentKind.AutumnDistrict, false)]
        [TestCase(TournamentKind.Spring, false)]
        public void Shown_OnlyForTournamentsAgainstOtherPrefectures(TournamentKind kind, bool expected)
            => Assert.AreEqual(expected, OpponentPrefecture.Shown(kind));

        [Test]
        public void RankLabel_PutsPrefectureBeforeRank_OnlyWhenShown()
        {
            var ibaraki = School(900, 7, "常陽学院");
            var name = PrefectureNames.JapaneseOf(7);
            Assert.AreEqual(name + "・ランク", OpponentPrefecture.RankLabel(TournamentKind.Regional, ibaraki));
            Assert.AreEqual("ランク", OpponentPrefecture.RankLabel(TournamentKind.Autumn, ibaraki));
        }

        [TestCase(TournamentKind.Regional)]
        [TestCase(TournamentKind.Jingu)]
        public void Preview_OpenFieldTournaments_ListEntrantsWithPrefecture(TournamentKind kind)
        {
            EnterWithField(kind, FieldFromThreePrefectures());
            var v = new TournamentPreviewState().Build();

            Assert.IsNotNull(v);
            Assert.AreEqual(3, v.Entrants.Count, "出場校の名簿が出る");
            foreach (var e in v.Entrants)
            {
                var school = GameSession.Current.Field.First(s => s.Name == e.SchoolName);
                Assert.AreEqual(PrefectureNames.JapaneseOf(school.PrefectureId), e.RegionName, e.SchoolName + " の県名");
                Assert.IsEmpty(e.AppearanceLabel, "出場歴の文言は無い大会");
            }
            var order = v.Entrants.Select(e => e.RegionOrder).ToList();
            CollectionAssert.AreEqual(order.OrderBy(o => o).ToList(), order, "県ID順（北→南）");
        }

        [TestCase(TournamentKind.Summer)]
        [TestCase(TournamentKind.Autumn)]
        public void Preview_InPrefectureTournaments_HasNoEntrants(TournamentKind kind)
        {
            EnterWithField(kind, FieldFromThreePrefectures());
            var v = new TournamentPreviewState().Build();

            Assert.IsNotNull(v);
            Assert.IsEmpty(v.Entrants, "県内だけの大会は名簿を出さない");
        }

        [Test]
        public void HomeNextMatchCard_ShowsPrefectureFirst_ForRegional_NotForPrefecture()
        {
            TournamentEntry.Enter(TournamentKind.Summer);
            var s = GameSession.Current;
            Assume.That(!s.Runner.Finished && s.Runner.NextOpponent != null, "前提: 次戦の相手が居る");
            var opponent = s.Runner.NextOpponent;
            var prefecture = PrefectureNames.JapaneseOf(opponent.PrefectureId);

            var inPrefecture = HomeState.Current.BuildView();
            Assert.AreEqual("ランク", inPrefecture.AwayRankLabel, "県大会では県名を付けない");
            Assert.AreEqual(OpponentRank.Of(opponent).ToString(), inPrefecture.AwayRankGrade);

            s.EnterTournament(TournamentKind.Regional, "秋季地区大会", s.Runner, s.Field);
            var regional = HomeState.Current.BuildView();
            Assert.AreEqual(prefecture + "・ランク", regional.AwayRankLabel, "地区大会は県名が先");
            Assert.AreEqual(OpponentRank.Of(opponent).ToString(), regional.AwayRankGrade);
        }

        private static System.Collections.Generic.List<School> FieldFromThreePrefectures()
        {
            var schools = NationService.Nation.Schools;
            var picked = new System.Collections.Generic.List<School>();
            foreach (var s in schools)
            {
                if (picked.All(p => p.PrefectureId != s.PrefectureId)) picked.Add(s);
                if (picked.Count == 3) break;
            }
            return picked;
        }

        private static void EnterWithField(TournamentKind kind, System.Collections.Generic.List<School> field)
        {
            TournamentEntry.Enter(TournamentKind.Summer);
            var s = GameSession.Current;
            s.EnterTournament(kind, "検証大会", s.Runner, field);
        }
    }
}
