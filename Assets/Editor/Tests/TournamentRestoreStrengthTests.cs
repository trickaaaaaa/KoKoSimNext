using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>大会の途中で読み直しても、自校の強さは入場時のまま（issue #3012）。</summary>
    public class TournamentRestoreStrengthTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [Test]
        public void Capture_CarriesTheStrengthOfTheManagerSchoolInTheField()
        {
            var manager = new School { Id = NationService.ManagerSchoolId, Name = "自校", PrefectureId = 0, Strength = 63.5 };
            var others = Enumerable.Range(1, 7).Select(i => new School { Id = i, Name = "校" + i, PrefectureId = 0, Strength = 40 + i }).ToList();
            var field = new[] { manager }.Concat(others).ToList();
            var runner = new TournamentRunner(field, manager, new NationCoefficients(), new Xoshiro256Random(3),
                new TournamentSchedule(), "テスト大会");
            var gs = GameSession.Current;
            gs.RestoreTournament(new TournamentSaveState
            {
                Kind = TournamentKind.Summer, Title = "テスト大会",
                FieldSchoolIds = field.Select(s => s.Id).ToList(), Runner = runner.CaptureState(),
            }, runner, field);

            var saved = new SaveState();
            gs.Capture(saved);
            Assert.That(saved.Tournament, Is.Not.Null);
            Assert.That(saved.Tournament.ManagerStrength, Is.EqualTo(63.5));
        }
    }
}
