using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Tournament;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 全国の大会に別の県の同じ校名の学校が2校出たとき、名簿・トーナメント表・パンフレットがそれぞれ自分の学校を指すか
    /// （issue #2489）。校名で学校を引くと、2校目を押しても1校目の選手が出て、パンフレットからは2校目が抜けていた。
    /// </summary>
    public class SameNameSchoolsTests
    {
        private School _first, _second;

        [SetUp]
        public void EnterKoshienWithTwoSchoolsOfTheSameName()
        {
            SaveGameIO.ResetForNewGame();
            // 生成された全国に、県をまたいだ同名校が実際にいる。その2校を出場させる。
            var pair = NationService.Nation.Schools.Where(s => s.Id != NationService.ManagerSchoolId)
                .GroupBy(s => s.Name).Select(g => g.GroupBy(s => s.PrefectureId).Select(p => p.First()).ToList())
                .First(g => g.Count >= 2);
            _first = pair[0];
            _second = pair[1];
            var others = NationService.Nation.Schools
                .Where(s => s.PrefectureId != _first.PrefectureId && s.PrefectureId != _second.PrefectureId && s.Name != _first.Name)
                .GroupBy(s => s.PrefectureId).Select(g => g.First()).Take(6);
            var field = new List<School> { _first, _second };
            field.AddRange(others);

            var runner = new TournamentRunner(field, _first, new NationCoefficients(), new Xoshiro256Random(4242),
                new TournamentSchedule(), "検証大会", new PlayerMatchResolver());
            GameSession.Current.EnterTournament(TournamentKind.SummerKoshien, "検証大会", runner, field);
        }

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static List<string> RosterOf(int schoolId)
            => TournamentPreviewState.BuildSchoolDetail(schoolId).Members.Select(m => m.Number + m.Name).ToList();

        [Test]
        public void SchoolDetail_ShowsTheChosenSchool_NotTheFirstOneOfThatName()
        {
            Assert.AreEqual(_first.Name, _second.Name, "前提: 同じ校名の2校");

            var a = TournamentPreviewState.BuildSchoolDetail(_first.Id);
            var b = TournamentPreviewState.BuildSchoolDetail(_second.Id);

            Assert.AreEqual(_first.Id, a.SchoolId);
            Assert.AreEqual(_second.Id, b.SchoolId);
            CollectionAssert.AreNotEqual(RosterOf(_first.Id), RosterOf(_second.Id), "2校の選手は別");
        }

        [Test]
        public void Entrants_HaveOneRowPerSchool_WithItsOwnIdAndPrefecture()
        {
            var v = new TournamentPreviewState().Build();

            var rows = v.Entrants.Where(e => e.SchoolName == _first.Name).ToList();
            CollectionAssert.AreEquivalent(new[] { _first.Id, _second.Id }, rows.Select(r => r.SchoolId).ToList());
            Assert.AreEqual(2, rows.Select(r => r.RegionName).Distinct().Count(), "代表の県が別");
            Assert.AreEqual(8, v.Entrants.Select(e => e.SchoolId).Distinct().Count());
        }

        [Test]
        public void BracketLeaves_LeadToTheirOwnSchool()
        {
            var bracket = Bracket(NewspaperBracketElement.Metrics);
            var tierOf = TournamentPreviewState.BracketTierLookup();

            var leaves = bracket.Leaves.Where(l => l.Name == _first.Name).ToList();
            CollectionAssert.AreEquivalent(new int?[] { _first.Id, _second.Id }, leaves.Select(l => l.SchoolId).ToList());
            foreach (var l in leaves)
                Assert.AreEqual(TournamentPreviewState.BuildSchoolDetail(l.SchoolId.Value).TierLetter, tierOf(l.SchoolId),
                    "表のランクと校別詳細のランクが同じ学校のもの");
        }

        [Test]
        public void Pamphlet_ListsBothSchools_AndLinksEachLeafToItsOwnRoster()
        {
            var v = new TournamentPreviewState().Build();
            var bracket = Bracket(TournamentPamphletHtml.Metrics);
            var schools = TournamentPreviewState.BuildPamphletSchools(v, bracket);

            Assert.AreEqual(8, schools.Count, "同名の2校目も載る");
            foreach (var s in schools)
                CollectionAssert.AreEqual(RosterOf(s.Block.SchoolId), s.Block.Members.Select(m => m.Number + m.Name).ToList());

            var html = TournamentPamphletHtml.Render(v, bracket, schools);
            foreach (var id in new[] { _first.Id, _second.Id })
            {
                var at = schools.FindIndex(s => s.Block.SchoolId == id);
                StringAssert.IsMatch("<a href=\"#s-" + at + "\"><text class=\"leaf[^>]*>" + _first.Name + "</text>", html);
            }
        }

        private static NewspaperBracket Bracket(NewspaperBracketMetrics metrics)
            => NewspaperBracketLayout.Build(
                NationService.DisplayBracket(GameSession.Current.Display.Runner.BuildBracketView()), metrics);
    }
}
