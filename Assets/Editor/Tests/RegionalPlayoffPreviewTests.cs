using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Tournament;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 近畿の出場校決定戦（2校の一発勝負）の大会展望（issue #3013）。勝って進むのは秋季地区大会＝本番の地区大会の文
    /// 「明治神宮大会へ」「地区の頂点」を出さない。
    /// </summary>
    public class RegionalPlayoffPreviewTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        [Test]
        public void PlayoffPreview_NamesTheRegionalTournament_NotJingu()
        {
            var region = PrefectureNames.RegionOf(NationService.PrefectureId);
            var opponent = NationService.Nation.Schools.First(s => s.Id != NationService.ManagerSchoolId);
            RegionalEntry.StartPlayoff(region, 1, opponent);

            var v = new TournamentPreviewState().Build();

            Assert.IsNotNull(v);
            var expected = "秋季" + PrefectureNames.RegionDisplayName(region) + "大会";
            StringAssert.Contains(expected, v.Meta);
            StringAssert.Contains(expected, v.Lead);
            // 書き出すパンフレットも同じ文（リードは view.Lead をそのまま載せる）。
            var bracket = NewspaperBracketLayout.Build(
                NationService.DisplayBracket(GameSession.Current.Display.Runner.BuildBracketView()), TournamentPamphletHtml.Metrics);
            var html = TournamentPamphletHtml.Render(v, bracket, TournamentPreviewState.BuildPamphletSchools(v, bracket));
            StringAssert.Contains(expected, html);
            StringAssert.DoesNotContain("明治神宮", html);
            StringAssert.DoesNotContain("地区の頂点", html);
            foreach (var text in new[] { v.Meta, v.Lead })
            {
                StringAssert.DoesNotContain("明治神宮", text);
                StringAssert.DoesNotContain("地区の頂点", text);
            }
        }
    }
}
