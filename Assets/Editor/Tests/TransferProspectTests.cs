using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>転任した年の入部予定者（issue #2542）。確定週以降の転任で名簿が作り直され、旧校と別の学年になる。</summary>
    public class TransferProspectTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
        }

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static void SetWeek(int week)
        {
            var s = new SaveState { Week = week, YearIndex = GameClock.YearIndex };
            GameClock.Restore(s);
        }

        private static void Transfer()
        {
            var target = NationService.Nation.Schools.First(s => s.PrefectureId != NationService.DefaultPrefectureId);
            ManagerTransferService.Restore(new SaveState
            {
                ManagerTransferPending = true,
                ManagerTransferKind = (int)TransferEventKind.BecameFreeAgent,
                ManagerTransferCandidates = new List<TransferCandidate>
                {
                    new TransferCandidate(target.Id, target.Name, target.PrefectureId, target.DistrictId, target.Strength, target.Fame),
                },
            });
            Assert.IsTrue(ManagerTransferService.Confirm(target.Id), "転任が確定しない");
        }

        [Test]
        public void TransferAtConfirmWeek_BuildsProspectsForNextYear()
        {
            SetWeek(46);
            var year = GameClock.YearIndex;
            Transfer();
            Assert.IsTrue(ProspectService.HasPending, "転任先の入部予定者が出ていない");
            Assert.AreEqual(year + 1, ProspectService.Current.YearIndex);
            Assert.IsNotEmpty(ProspectService.Current.Players);
        }

        [Test]
        public void TransferBeforeConfirmWeek_LeavesProspectsEmpty()
        {
            SetWeek(30);
            Transfer();
            Assert.IsFalse(ProspectService.HasPending, "確定週より前の転任で予定者を作ってはいけない");
        }

        [Test]
        public void TransferSalt_GivesDifferentClassFromOldSchool()
        {
            SetWeek(46);
            var next = GameClock.YearIndex + 1;
            var before = RosterService.YearRng(next).NextUInt64();
            Transfer();
            var after = RosterService.YearRng(next).NextUInt64();
            Assert.AreNotEqual(before, after, "転任先でも旧校と同じ乱数列になっている");
        }

        /// <summary>転任していない進行の年度替わりの乱数（塩を入れる前の式そのまま）の1つ目。</summary>
        private static ulong PlainYearRngHead(int year)
            => new KokoSim.Engine.Core.Xoshiro256Random(GameSeed.Master ^ (0x5535_0000UL ^ (ulong)year)).NextUInt64();

        [Test]
        public void WithoutTransfer_YearRngIsUnchanged()
        {
            const int year = 3;
            Assert.AreEqual(PlainYearRngHead(year), RosterService.YearRng(year).NextUInt64(), "転任していない進行の乱数列が変わった");
        }

        [Test]
        public void ProspectsShownAfterTransfer_JoinInApril()
        {
            SetWeek(46);
            var next = GameClock.YearIndex + 1;
            Transfer();
            var shown = ProspectService.Current.Players.Select(p => p.Name).ToList();
            Assert.IsNotEmpty(shown);
            RosterService.AdvanceYear(next);
            var joined = RosterService.Roster.Where(p => p.Grade == 1).Select(p => p.Name).ToList();
            CollectionAssert.AreEquivalent(shown, joined, "3月に見せた予定者がそのまま入部していない");
        }

        // ===== セーブ・ロードを挟む（塩はセーブに載り、ロードで必ずセーブの値へ戻る） =====

        private static string Save() => SaveCodec.Serialize(SaveGameIO.Capture());

        private static void Load(string json)
        {
            Assert.IsTrue(SaveCodec.TryDeserialize(json, out var state, out var error), error);
            SaveGameIO.Restore(state);
        }

        /// <summary>4月へ進め、新入生の顔ぶれと能力・2、3年生の見えているスキルを読む。</summary>
        private static (List<string> Joined, List<string> Skills) AdvanceAndRead(int year)
        {
            RosterService.AdvanceYear(year);
            var joined = RosterService.Roster.Where(p => p.Grade == 1)
                .Select(p => p.Id + " " + p.Name + " " + string.Join(",", AbilityKinds.All.Select(k => p.Level(k)))).ToList();
            var skills = RosterService.Roster.Where(p => p.Grade == 2 || p.Grade == 3)
                .Select(p => p.Id + " " + string.Join(",", p.Skills.Visible.OrderBy(k => k))).ToList();
            return (joined, skills);
        }

        /// <summary>転任 → セーブ → 起動し直してロード → 4月。ロードを挟まずに進めたときと同じになる。</summary>
        [Test]
        public void SaveAndLoadAfterTransfer_AprilIsTheSame()
        {
            SetWeek(46);
            var next = GameClock.YearIndex + 1;
            Transfer();
            // 全員に体質の負スキルを見える形で持たせる＝4月の克服の抽選（年度替わりの乱数を使うもう1つの所）を必ず起こす
            foreach (var p in RosterService.Roster)
                p.Skills = new SkillSet(new[] { Skill.Lazy, Skill.InjuryProne });
            var shown = ProspectService.Current.Players.Select(p => p.Name).ToList();
            var salted = RosterService.YearRng(next).NextUInt64();
            var json = Save();
            var straight = AdvanceAndRead(next);

            SaveGameIO.ResetForNewGame();   // 起動し直した状態
            Load(json);

            CollectionAssert.AreEqual(shown, ProspectService.Current.Players.Select(p => p.Name).ToList(), "ロードで予定者の名簿が変わった");
            Assert.AreEqual(salted, RosterService.YearRng(next).NextUInt64(), "ロードで転任の塩が抜けた");
            var loaded = AdvanceAndRead(next);
            CollectionAssert.AreEqual(straight.Joined, loaded.Joined, "ロードを挟むと新入生が変わる");
            CollectionAssert.AreEqual(straight.Skills, loaded.Skills, "ロードを挟むと克服の結果が変わる");
        }

        /// <summary>転任する前のセーブへ戻したら、転任していない進行のまま（翌年の新入生も変わらない）。</summary>
        [Test]
        public void LoadingASaveFromBeforeTheTransfer_DropsTheSalt()
        {
            SetWeek(45);
            var next = GameClock.YearIndex + 1;
            var json = Save();
            ProspectService.Confirm(next);
            var expected = ProspectService.Current.Players.Select(p => p.Name).ToList();

            SetWeek(46);
            Transfer();
            Load(json);   // タイトルへ戻らず、そのまま読み直す

            Assert.AreEqual(PlainYearRngHead(next), RosterService.YearRng(next).NextUInt64(), "転任する前のセーブに転任の塩が残った");
            ProspectService.Confirm(next);
            CollectionAssert.AreEqual(expected, ProspectService.Current.Players.Select(p => p.Name).ToList(),
                "転任していないのに翌年の新入生が変わった");
        }

        [Test]
        public void NewGameAfterTransfer_DropsTheSalt()
        {
            SetWeek(46);
            var next = GameClock.YearIndex + 1;
            Transfer();
            SaveGameIO.ResetForNewGame();
            Assert.AreEqual(PlainYearRngHead(next), RosterService.YearRng(next).NextUInt64(), "新規開始に前の進行の塩が残った");
        }
    }
}
