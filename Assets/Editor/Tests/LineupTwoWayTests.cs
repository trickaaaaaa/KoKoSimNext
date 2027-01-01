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

        /// <summary>DHなしから切り替えの「投手兼DH」を1回押すだけで兼任になる。投手の打順は動かない。</summary>
        [Test]
        public void SwitchFromNoDh_MakesTwoWay_AndKeepsTheBattingOrder()
        {
            var state = new LineupSettingState();
            Assert.AreEqual(LineupDhMode.Off, state.DhMode);
            var before = state.BuildView().Rows.Select(r => r.PlayerIndex).ToArray();
            var pitcherRow = state.BuildView().Rows.FindIndex(r => r.PosKanji == "投");

            state.SetDhMode(LineupDhMode.TwoWay);

            var view = state.BuildView();
            CollectionAssert.AreEqual(before, view.Rows.Select(r => r.PlayerIndex).ToArray(), "打順は動かない");
            Assert.IsTrue(view.Rows[pitcherRow].IsTwoWay, "投手の行が兼任の行になる");
            AssertTwoWay(state);
        }

        /// <summary>DHありから押すと、それまでの DH は控えへ戻り、先発投手がその打順に入る。</summary>
        [Test]
        public void SwitchFromDh_SendsTheOldDhToTheBench()
        {
            var state = new LineupSettingState();
            state.SetDhMode(LineupDhMode.On);
            var dh = state.BuildView().Rows.First(r => r.IsDhSlot);

            state.SetDhMode(LineupDhMode.TwoWay);

            AssertTwoWay(state);
            var view = state.BuildView();
            Assert.AreEqual(dh.Order, view.Rows.First(r => r.IsTwoWay).Order);
            Assert.IsTrue(view.Bench.Any(b => b.Index == dh.PlayerIndex));
        }

        /// <summary>兼任をやめる: DHありなら別の選手が DH に入って投手は打順の外へ、DHなしなら投手がその打順のまま打つ。</summary>
        [Test]
        public void SwitchBack_ToDh_Or_ToNoDh()
        {
            var state = new LineupSettingState();
            state.SetDhMode(LineupDhMode.TwoWay);
            var row = state.BuildView().Rows.First(r => r.IsTwoWay);

            state.SetDhMode(LineupDhMode.On);
            Assert.AreEqual(LineupDhMode.On, state.DhMode);
            var spec = state.ToLineupSpec();
            Assert.IsFalse(spec.BattingOrder.Any(s => ReferenceEquals(s.Player, spec.StartingPitcher)), "投手は打順の外");
            Assert.IsTrue(state.CanConfirm);

            state.SetDhMode(LineupDhMode.TwoWay);
            state.SetDhMode(LineupDhMode.Off);
            Assert.AreEqual(LineupDhMode.Off, state.DhMode);
            var back = state.BuildView().Rows[row.Order - 1];
            Assert.AreEqual(row.PlayerIndex, back.PlayerIndex);
            Assert.AreEqual("投", back.PosKanji);
            Assert.IsTrue(state.CanConfirm);
        }

        /// <summary>兼任の行も、ほかの行と同じ「行→行」で打順を動かせる（1番・投手兼DH にできる）。</summary>
        [Test]
        public void TwoWayRow_MovesToLeadoff()
        {
            var state = new LineupSettingState();
            state.SetDhMode(LineupDhMode.TwoWay);
            var row = state.BuildView().Rows.First(r => r.IsTwoWay);
            var target = row.Order == 1 ? 5 : 1;

            state.ClickRow(row.Order - 1);
            state.ClickRow(target - 1);

            Assert.AreEqual(target, state.BuildView().Rows.First(r => r.IsTwoWay).Order);
            Assert.AreEqual(row.PlayerIndex, state.BuildView().Rows[target - 1].PlayerIndex);
            AssertTwoWay(state);
        }

        /// <summary>
        /// 兼任のまま人を替える6つの押し方。どれも「兼任の行にいる人＝先発投手」のまま人だけが替わる
        /// ＝同じ選手が2行に入らず、切り替えも勝手に動かず、押して何も起きない操作も無い。
        /// </summary>
        [TestCase("card-row")]
        [TestCase("row-card")]
        [TestCase("pos-pos")]
        [TestCase("card-bench")]
        [TestCase("bench-card")]
        [TestCase("bench-row")]
        [TestCase("row-bench")]
        public void TwoWay_ChangingTheMan_KeepsTwoWay(string how)
        {
            var state = new LineupSettingState();
            state.SetDhMode(LineupDhMode.TwoWay);
            var view = state.BuildView();
            var two = view.Rows.First(r => r.IsTwoWay);
            var slot = two.Order - 1;
            var other = slot == 3 ? 4 : 3;
            var otherPlayer = view.Rows[other].PlayerIndex;
            var bench = view.Bench.First().Index;

            switch (how)
            {
                case "card-row": state.ClickStartingPitcher(); state.ClickRow(other); break;
                case "row-card": state.ClickRow(other); state.ClickStartingPitcher(); break;
                case "pos-pos": state.ClickPosition(slot); state.ClickPosition(other); break;
                case "card-bench": state.ClickStartingPitcher(); state.ClickBench(bench); break;
                case "bench-card": state.ClickBench(bench); state.ClickStartingPitcher(); break;
                case "bench-row": state.ClickBench(bench); state.ClickRow(slot); break;
                case "row-bench": state.ClickRow(slot); state.ClickBench(bench); break;
            }

            AssertTwoWay(state);
            var expected = how.Contains("bench") ? bench : otherPlayer;
            Assert.AreEqual(expected, state.BuildView().Rows.First(r => r.IsTwoWay).PlayerIndex, "選んだ選手が投手兼DHになる");
        }

        private static void AssertTwoWay(LineupSettingState state)
        {
            Assert.AreEqual(LineupDhMode.TwoWay, state.DhMode);
            Assert.IsTrue(state.CanConfirm);
            var spec = state.ToLineupSpec();
            Assert.AreEqual(9, spec.BattingOrder.Select(s => s.Player).Distinct().Count(), "同じ選手が2行に入らない");
            Assert.AreSame(spec.StartingPitcher, spec.BattingOrder[spec.DhSlot].Player);
            Assert.IsTrue(new TeamState(RosterTeamBuilder.BuildFromLineup(spec)).IsTwoWay, "試合でも投手兼DH");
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
