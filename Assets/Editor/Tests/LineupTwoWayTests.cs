using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Lineup;
using KokoSim.Unity.Match;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 大谷ルール（公認野球規則5.11(b)・設計書09 §6.2b・issue #2330）のスタメン設定と交代の説明文。
    /// 先発投手を選んで「指」の行を押すと投手兼DHになり、試合では TeamState が投手兼DHとして扱う。
    /// </summary>
    public class LineupTwoWayTests
    {
        [SetUp]
        public void SetUp() => SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);

        [TearDown]
        public void TearDown() => SaveGameIO.ResetForNewGame();

        private static LineupSettingState TwoWayState(out int dhSlot)
        {
            var state = new LineupSettingState();
            state.ToggleDh();
            dhSlot = state.ToLineupSpec().DhSlot;
            Assert.GreaterOrEqual(dhSlot, 0);
            state.ClickStartingPitcher();
            state.ClickRow(dhSlot);
            return state;
        }

        [Test]
        public void PickStartingPitcherThenDhRow_MakesTwoWay_AndTheGameSeesIt()
        {
            var state = TwoWayState(out var dhSlot);
            var spec = state.ToLineupSpec();
            Assert.AreSame(spec.StartingPitcher, spec.BattingOrder[dhSlot].Player, "DH の打順に先発投手その人");
            Assert.IsFalse(spec.Reserves.Contains(spec.StartingPitcher));

            var team = RosterTeamBuilder.BuildFromLineup(spec);
            Assert.IsTrue(new TeamState(team).IsTwoWay);
        }

        [Test]
        public void TwoWay_SwapWithAnotherRow_IsRefused_SoNoOneIsListedTwice()
        {
            var state = TwoWayState(out var dhSlot);
            var other = dhSlot == 0 ? 1 : 0;

            state.ClickStartingPitcher();
            state.ClickRow(other);                         // 先発投手を別の行と入れ替えようとする
            state.ClickRow(other);                         // 行を選び、
            state.ClickStartingPitcher();                  // 先発カードと入れ替えようとする
            state.ClickPosition(dhSlot);
            state.ClickPosition(other);                    // 「指」を守備位置と入れ替えようとする

            var spec = state.ToLineupSpec();
            Assert.AreEqual(9, spec.BattingOrder.Select(s => s.Player).Distinct().Count());
            Assert.AreEqual(dhSlot, spec.DhSlot);
            Assert.AreSame(spec.StartingPitcher, spec.BattingOrder[dhSlot].Player);
        }

        [Test]
        public void TwoWay_BenchToDhRow_EndsTwoWay()
        {
            var state = TwoWayState(out var dhSlot);
            var view = state.BuildView();
            var bench = view.Bench.First().Index;
            state.ClickBench(bench);
            state.ClickRow(dhSlot);

            var spec = state.ToLineupSpec();
            Assert.AreNotSame(spec.StartingPitcher, spec.BattingOrder[dhSlot].Player);
            Assert.IsFalse(new TeamState(RosterTeamBuilder.BuildFromLineup(spec)).IsTwoWay);
        }

        [Test]
        public void StarterStaysNotes_NameWhoLeaves()
        {
            Player Make(string name, int number) => new Player { Name = name, UniformNumber = number, Grade = 2 };
            var promote = SubstitutionDisplay.PromoteFielderDhStarterStays(
                Make("内野 守", 6), Make("先発 投", 1), FieldPosition.Shortstop, Make("指名 打", 10));
            Assert.AreEqual("6 内野 守 がマウンドへ、 1 先発 投 は 遊 を守る。DHの 10 指名 打 は退場（以降DHなし）",
                SubstitutionDisplay.Plain(promote));

            var dhUp = SubstitutionDisplay.DhToMoundStarterStays(
                Make("指名 打", 10), Make("先発 投", 1), FieldPosition.LeftField, Make("外野 手", 7));
            Assert.AreEqual("DHの 10 指名 打 が登板し、 1 先発 投 は 左 を守る。 左 の 7 外野 手 は退場（以降DHなし）",
                SubstitutionDisplay.Plain(dhUp));
        }
    }
}
