using System.Collections.Generic;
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
    /// <summary>
    /// 大会を抜けたあとの週次抽選の種は、大会内経過日が残っていても0日目と同じ（issue #2503・#1855）。
    /// 残ると、セーブ→ロード（経過日0）した場合と抽選が変わる。
    /// </summary>
    public class WeeklySeedAfterTournamentTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        private static School Sch(int id) => new School { Id = id, Name = "校" + id, PrefectureId = 0, Strength = 50 };

        [Test]
        public void AfterLeavingTournament_SeedDayIsZero_AndEventRngMatchesDayZero()
        {
            var field = Enumerable.Range(1, 8).Select(Sch).ToList();
            var runner = new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(42),
                new TournamentSchedule(), "テスト大会");
            var gs = GameSession.Current;
            var baseline = EventService.Rng().NextInt(0, int.MaxValue);

            gs.RestoreTournament(new TournamentSaveState
            {
                Kind = TournamentKind.Summer, Title = "テスト大会", TournamentDay = 18,
                FieldSchoolIds = field.Select(s => s.Id).ToList(), Runner = runner.CaptureState(),
            }, runner, field);
            Assert.AreEqual(18, gs.SeedDay, "大会中は経過日が種に入る（練習週ごとに別の抽選）");
            Assert.AreNotEqual(baseline, EventService.Rng().NextInt(0, int.MaxValue));

            // 大会を抜けても TournamentDay が残る状態（Mode だけ戻る）
            typeof(GameSession).GetProperty("Mode").GetSetMethod(true).Invoke(gs, new object[] { GameMode.Normal });
            Assert.AreEqual(18, gs.TournamentDay);
            Assert.AreEqual(0, gs.SeedDay);
            Assert.AreEqual(baseline, EventService.Rng().NextInt(0, int.MaxValue));
        }
    }
}
