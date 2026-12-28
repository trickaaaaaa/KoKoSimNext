using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Member;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 大会中（自校が残っている間）は背番号・ベンチ入りを変えられない。大会の前・自校が負けたあと・大会と大会の間は変えられる
    /// （issue #1749・設計書05 §1.2）。
    /// </summary>
    public class UniformNumberLockTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        private static School Sch(int id, double strength) => new School { Id = id, Name = "校" + id, PrefectureId = 0, Strength = strength };

        private static (TournamentRunner runner, List<School> field) NewRunner(double managerStrength, double othersStrength)
        {
            var field = new List<School> { Sch(1, managerStrength) };
            for (var i = 0; i < 7; i++) field.Add(Sch(100 + i, othersStrength));
            var r = new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(42),
                new TournamentSchedule(), "テスト大会");
            return (r, field);
        }

        private static int[] Numbers() => RosterService.Active.Select(p => p.UniformNumber).ToArray();

        public enum Op { Swap, PoolSwap, Place, Clear, Auto }

        private static int IndexOfNumber(int n) => RosterService.Active.Select((p, i) => (p, i)).First(t => t.p.UniformNumber == n).i;

        private static int BenchedOutIndex() => RosterService.Active.Select((p, i) => (p, i)).First(t => t.p.UniformNumber == 0).i;

        /// <summary>
        /// 新規ゲームの背番号は「自動で振る」と同じ並びなので、そのままだと自動で振っても何も変わらない。
        /// 枠1の選手とベンチ外の選手を入れ替えて、自動で振った並びと違う状態にしておく。
        /// </summary>
        private static void Scramble()
        {
            Assume.That(RosterService.Active.Count(p => p.UniformNumber == 0), Is.GreaterThan(0));
            var state = new MemberSettingState();
            state.ClickSlot(1);
            state.ClickPool(BenchedOutIndex());
        }

        private static void Apply(MemberSettingState state, Op op)
        {
            switch (op)
            {
                case Op.Swap: state.ClickSlot(1); state.ClickPool(BenchedOutIndex()); break;   // 枠から掴んでベンチ外と入れ替え
                // 一覧だけで入れ替え（枠を先に押さない）＝ ClickPool のロックだけを見る。Swap は枠を掴む所で止まるので見張れない
                case Op.PoolSwap: state.ClickPool(IndexOfNumber(1)); state.ClickPool(BenchedOutIndex()); break;
                case Op.Place: state.ClickSlot(1); state.ClickSlot(2); break;                   // 枠から掴んで別の枠へ置く
                case Op.Clear: state.ClearSlot(3); break;                                       // 外す
                case Op.Auto: state.AutoAssign(); break;                                        // 自動で振る
            }
        }

        [Test]
        public void BeforeTournament_EachOperationChangesNumbers([Values] Op op)
        {
            Scramble();
            var state = new MemberSettingState();
            Assert.IsFalse(state.Locked);
            var before = Numbers();
            Apply(state, op);
            Assert.AreNotEqual(before, Numbers(), "大会の前は " + op + " で背番号が変わるはず");
        }

        [Test]
        public void DuringTournament_EachOperationChangesNothing([Values] Op op)
        {
            Scramble();
            var scrambled = Numbers();
            var (runner, field) = NewRunner(99, 30);
            GameSession.Current.EnterTournament(TournamentKind.Summer, "テスト大会", runner, field);
            Assert.IsTrue(GameSession.Current.UniformNumbersLocked);
            var state = new MemberSettingState();
            Assert.IsTrue(state.Locked);
            Assume.That(RosterService.Active.Any(p => p.UniformNumber == 0));
            var before = Numbers();
            CollectionAssert.AreEqual(scrambled, before, "前提: 入れ替えた並びのまま大会に入る（自動で振った並びではない）");

            Apply(state, op);

            Assert.AreEqual(before, Numbers(), "大会中に " + op + " で背番号が変わった");
            Assert.IsTrue(state.BuildView().Locked);
        }

        [Test]
        public void AfterManagerLoses_OperationsWorkAgain()
        {
            var (runner, field) = NewRunner(1, 99);
            GameSession.Current.EnterTournament(TournamentKind.Summer, "テスト大会", runner, field);
            while (!runner.Finished) runner.PlayNextPlayerMatch();

            Assert.IsFalse(GameSession.Current.UniformNumbersLocked);
            var state = new MemberSettingState();
            var before = Numbers();
            state.ClearSlot(3);
            Assert.AreNotEqual(before, Numbers());
        }

        [Test]
        public void EnteringTournament_FillsVacantBenchSlotsFirst()
        {
            var roster = RosterService.Active;
            Assume.That(roster.Count, Is.GreaterThan(UniformNumberAssigner.BenchSize));
            new MemberSettingState().ClearSlot(5);
            Assert.IsFalse(roster.Any(p => p.UniformNumber == 5));

            var (runner, field) = NewRunner(99, 30);
            GameSession.Current.EnterTournament(TournamentKind.Summer, "テスト大会", runner, field);

            Assert.AreEqual(UniformNumberAssigner.BenchSize, roster.Count(p => p.UniformNumber > 0), "ベンチ入りが20人そろっていない");
            Assert.IsTrue(UniformNumberAssigner.Validate(roster), "背番号が重複している");
        }

        [Test]
        public void AfterLoadRestore_StaysLocked([Values] Op op)
        {
            Scramble();
            var (runner, field) = NewRunner(99, 30);
            GameSession.Current.EnterTournament(TournamentKind.Summer, "テスト大会", runner, field);
            var saved = new TournamentSaveState
            {
                Kind = TournamentKind.Summer,
                Title = "テスト大会",
                TournamentDay = 0,
                FieldSchoolIds = field.Select(s => s.Id).ToList(),
                Runner = runner.CaptureState(),
            };
            GameSession.Current.ResetForNewGame();
            Assert.IsFalse(GameSession.Current.UniformNumbersLocked);

            GameSession.Current.RestoreTournament(saved, runner, field);

            Assert.IsTrue(GameSession.Current.UniformNumbersLocked);
            var before = Numbers();
            Apply(new MemberSettingState(), op);
            Assert.AreEqual(before, Numbers(), "ロード後に " + op + " で背番号が変わった");
        }
    }
}
