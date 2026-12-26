using System.Linq;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 約束「代打を出さない」の警告は、この試合のスタメンの子にだけ出る（途中出場なら破りにならない・issue #3065）。
    /// 交代画面が呼ぶ <see cref="ScoutPromiseTracker.BreaksWhenPinchHitFor"/> の入口を、公式戦の最中で確かめる。
    /// </summary>
    public class PinchHitPromiseStarterTests
    {
        [SetUp]
        public void SetUp() => SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);

        [TearDown]
        public void TearDown() => SaveGameIO.ResetForNewGame();

        [Test]
        public void Warns_OnlyForStarter_DuringOfficialTournament()
        {
            var p = RosterService.Roster.First(x => x.Grade == 1);
            p.Promise = ScoutPromiseKind.NoPinchHitter;
            p.PromiseStatus = ScoutPromiseStatus.Active;
            TournamentEntry.Enter(TournamentKind.Summer);
            Assert.IsTrue(ScoutPromiseTracker.InOfficialTournament, "公式戦の最中にならなかった");

            Assert.IsTrue(ScoutPromiseTracker.BreaksWhenPinchHitFor(p.Id, isStarter: true), "スタメンなら警告");
            Assert.IsFalse(ScoutPromiseTracker.BreaksWhenPinchHitFor(p.Id, isStarter: false), "途中出場なら警告しない");
        }
    }
}
