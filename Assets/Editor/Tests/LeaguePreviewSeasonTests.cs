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
    /// 地区予選がブロックリーグ戦の県（神奈川）の大会展望（issue #2600）。秋も春も同じリーグ戦だが、春は3年生に
    /// 夏が残っていて2年生は最上級生ではない＝結びとリードを大会の種類で分ける。「有力校」などリーグ戦の言い方は同じ。
    /// </summary>
    public class LeaguePreviewSeasonTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", PrefectureNames.IdOf("kanagawa"), 0);
        }

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static TournamentPreviewState.View BuildLeaguePreview(TournamentKind kind)
        {
            var manager = NationService.ManagerSchool();
            var field = new List<School> { manager };
            field.AddRange(NationService.PrefectureSchools.Where(s => s.Id != manager.Id).Take(15));
            var blocks = field.Select((s, i) => (s, i)).GroupBy(x => x.i / 4)
                .Select(g => (IReadOnlyList<School>)g.Select(x => x.s).ToList()).ToList();
            var runner = new BlockLeagueRunner(blocks, manager, 2, new NationCoefficients(), new Xoshiro256Random(7),
                TournamentEntry.Schedule, "横浜地区予選");
            GameSession.Current.EnterTournament(kind, "横浜地区予選", runner, field);
            return new TournamentPreviewState().Build();
        }

        [TestCase(TournamentKind.SpringDistrict, "player.tail.g2", "player.tail.g3spring")]
        [TestCase(TournamentKind.AutumnDistrict, "player.tail.senior2", "player.tail.g3")]
        public void NotableTails_FollowTheSeason(TournamentKind kind, string secondYear, string thirdYear)
        {
            var v = BuildLeaguePreview(kind);

            Assert.IsTrue(v.IsLeague);
            Assert.AreEqual("有力校", v.ContendersHeading);
            var upper = v.Notables.Where(n => n.Grade >= 2).ToList();
            Assert.IsNotEmpty(upper, "2・3年生の注目選手が居ない（確かめられていない）");
            foreach (var n in upper)
            {
                var pool = PreviewPhrasesProvider.Default.Pool(n.Grade == 3 ? thirdYear : secondYear);
                Assert.IsTrue(pool.Any(t => n.Blurb.EndsWith(t)), n.Grade + "年「" + n.Blurb + "」");
            }
        }

        [Test]
        public void SpringLead_DoesNotTalkAboutTheNewTeam()
        {
            StringAssert.DoesNotContain("新チーム", BuildLeaguePreview(TournamentKind.SpringDistrict).Lead);
        }
    }
}
