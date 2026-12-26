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

        [Test]
        public void RestoreRunner_UsesSavedStrength_NotRecomputedFromRoster()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            TournamentEntry.Enter(TournamentKind.Summer);
            var gs = GameSession.Current;
            Assume.That(gs.InTournament, "前提: 大会に入っている");
            var saved = new SaveState();
            gs.Capture(saved);
            var t = saved.Tournament;
            Assume.That(t.ManagerStrength.HasValue, "前提: 入場時の強さが載っている");

            // 入場後に部員の総合が動いた状態を、保存値と食い違う値で作る（現在の部員からは出ない値）
            t.ManagerStrength = t.ManagerStrength.Value + 17.0;
            TournamentEntry.RestoreRunner(t);

            var manager = GameSession.Current.Field.First(sc => sc.Id == NationService.ManagerSchoolId);
            Assert.That(manager.Strength, Is.EqualTo(t.ManagerStrength.Value));
        }

        [Test]
        public void RestoreRunner_OldSaveWithoutStrength_RecomputesAsBefore()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            TournamentEntry.Enter(TournamentKind.Summer);
            var saved = new SaveState();
            GameSession.Current.Capture(saved);
            var t = saved.Tournament;
            t.ManagerStrength = null;
            TournamentEntry.RestoreRunner(t);
            var manager = GameSession.Current.Field.First(sc => sc.Id == NationService.ManagerSchoolId);
            Assert.That(manager.Strength, Is.GreaterThan(0));
        }
    }
}
