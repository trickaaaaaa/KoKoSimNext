using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>相手校ランクの控えは新規開始・ロードで捨てる（issue #2561）。</summary>
    public class OpponentRankCacheTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static School Opponent() =>
            NationService.Nation.Schools.First(s => s.Id != NationService.ManagerSchoolId);

        [Test]
        public void ProfileOf_SameWeek_ReturnsCachedValue()
        {
            var school = Opponent();
            Assert.AreSame(OpponentRank.ProfileOf(school), OpponentRank.ProfileOf(school), "同じ年・週は控えを返す");
        }

        [Test]
        public void ResetForNewGame_RecomputesRankInSameYearAndWeek()
        {
            var school = Opponent();
            var before = OpponentRank.ProfileOf(school);
            SaveGameIO.ResetForNewGame();   // 年・週は同じ1年目4月1週に戻るが、別の進行
            var after = OpponentRank.ProfileOf(Opponent());
            Assert.AreNotSame(before, after, "新規開始で控えを捨て、計算し直す");
        }

        [Test]
        public void Restore_RecomputesRankInSameYearAndWeek()
        {
            var state = SaveGameIO.Capture();
            var before = OpponentRank.ProfileOf(Opponent());
            SaveGameIO.Restore(state);   // 同じ年・週の別セーブを読んだつもり
            var after = OpponentRank.ProfileOf(Opponent());
            Assert.AreNotSame(before, after, "ロードで控えを捨て、計算し直す");
        }
    }
}
