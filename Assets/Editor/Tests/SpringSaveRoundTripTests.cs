using System.Collections.Generic;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 春季大会⑦（issue #1818）: 春季県大会の順位（<see cref="GameSession.LastSpringPlacementIds"/>）と
    /// 夏のシード用の春の順位（<see cref="GameSession.SpringSeedRanks"/>）がセーブ→ロードを挟んでも消えないこと。
    /// 以前はどちらも「セーブには載せない」コメント付きの一時値で、ロードを挟むと
    /// 春季地区大会へ繋がらなくなる／夏のシードが強さ順へ戻るという実害があった（計画書 design-05-spring-tournament-plan §7）。
    /// </summary>
    public class SpringSaveRoundTripTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        [Test]
        public void LastSpringPlacementIds_RoundTripsThroughSaveAndLoad()
        {
            var placement = new List<int> { NationService.ManagerSchoolId, 3848, 3867 };
            GameSession.Current.SetLastSpringPlacementIdsForTest(placement);

            var state = new SaveState();
            GameSession.Current.Capture(state);

            SaveGameIO.ResetForNewGame();   // 別セッションのつもりで一旦リセットしてから読み直す
            GameSession.Current.Restore(state);

            CollectionAssert.AreEqual(placement, GameSession.Current.LastSpringPlacementIds);
        }

        [Test]
        public void SpringSeedRanks_RoundTripsThroughSaveAndLoad()
        {
            var ranks = new Dictionary<int, int> { [NationService.ManagerSchoolId] = 0, [3848] = 1 };
            GameSession.Current.SetSpringSeedRanks(2, ranks);

            var state = new SaveState();
            GameSession.Current.Capture(state);

            SaveGameIO.ResetForNewGame();
            GameSession.Current.Restore(state);

            Assert.AreEqual(2, GameSession.Current.SpringSeedRanksYear);
            CollectionAssert.AreEquivalent(ranks, GameSession.Current.SpringSeedRanks);
        }

        [Test]
        public void OldSave_WithoutSpringFields_RestoresAsUnset()
        {
            var state = new SaveState();   // 旧セーブ相当（issue #1818 の新フィールドが無い＝既定の空）

            GameSession.Current.Restore(state);

            Assert.IsNull(GameSession.Current.LastSpringPlacementIds);
            Assert.IsNull(GameSession.Current.SpringSeedRanks);
            Assert.AreEqual(0, GameSession.Current.SpringSeedRanksYear);
        }

        /// <summary>
        /// 実害の再現: 春季県大会で敗退した直後（地区大会の出場枠判定の前）にセーブ→ロードを挟んでも、
        /// 出場枠に入っていれば春季地区大会へ繋がる（<see cref="SpringRegionalEntry.EnterAfterPrefectureTournament"/>）。
        /// </summary>
        [Test]
        public void LastSpringPlacementIds_SurvivesSaveLoad_SoRegionalEntryStillChains()
        {
            // 自校が優勝（先頭）＝ほぼ必ず出場枠に入る体を作る。
            var placement = new List<int> { NationService.ManagerSchoolId, 3848, 3867, 3851 };
            GameSession.Current.SetLastSpringPlacementIdsForTest(placement);

            var state = new SaveState();
            GameSession.Current.Capture(state);
            SaveGameIO.ResetForNewGame();
            GameSession.Current.Restore(state);

            Assert.IsNotNull(GameSession.Current.LastSpringPlacementIds,
                "ロード後に春季県大会の順位が消えている＝地区大会への連鎖が切れる");

            // 連鎖そのもの: 復元した順位で地区大会の判定を呼ぶと、自校が出場校に入って（即入場か開幕待ちの控えへ）進む。
            GameClock.Restore(new SaveState { Week = 4, YearIndex = 1 });
            var entered = SpringRegionalEntry.EnterAfterPrefectureTournament(TournamentKind.Spring);
            var pending = GameSession.Current.PendingSpringRegionalOpeningFieldIds;
            var chained = entered || (pending != null && pending.Contains(NationService.ManagerSchoolId));
            Assert.IsTrue(chained, "復元した春季県大会の順位から春季地区大会へ連鎖し、自校が出場校（または開幕待ちの控え）に入る");
        }

        /// <summary>
        /// 実害の再現: 春季県大会終了直後（夏の県大会が始まる前）にセーブ→ロードを挟んでも、
        /// 夏のシードが春の順位を引き続き反映する（<see cref="SpringSeeding.RanksForSummer"/> の年度一致判定）。
        /// </summary>
        [Test]
        public void SpringSeedRanks_SurvivesSaveLoad_SoSummerSeedingStillReflectsSpring()
        {
            var yearIndex = GameClock.YearIndex;
            var ranks = new Dictionary<int, int> { [NationService.ManagerSchoolId] = 0, [3848] = 1 };
            GameSession.Current.SetSpringSeedRanks(yearIndex, ranks);

            var state = new SaveState();
            GameSession.Current.Capture(state);
            SaveGameIO.ResetForNewGame();
            GameSession.Current.Restore(state);

            var restored = SpringSeeding.RanksForSummer();
            Assert.IsNotNull(restored, "ロード後に夏のシードが春の順位を見失っている＝強さ順へ落ちる");
            CollectionAssert.AreEquivalent(ranks, restored);
        }
    }
}
