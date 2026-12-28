using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Tournament;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 予選の成績を裏で打ち直している途中の学校は、紹介文の材料に成績を使わない（issue #3427）。甲子園を開いた直後に
    /// 「県予選 未登板」「2試合の失点を3に抑えた」と、途中の数字を大会の成績として書いていた。
    /// </summary>
    public class PreviewReplayingStatsTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", PrefectureNames.IdOf("kanagawa"), 0);
        }

        [TearDown]
        public void Cleanup()
        {
            NationBackgroundSim.SetThrottle(NationBackgroundSim.SimThrottle.Normal);
            KoshienQualifierStatsSim.EnsureCompleted();
            SaveGameIO.ResetForNewGame();
        }

        [Test]
        public void HalfReplayedQualifier_IsNotUsedForTheBlurb_UntilItIsFinished()
        {
            var field = NationService.PrefectureSchools.Where(s => s.Id != NationService.ManagerSchoolId).Take(3).ToList();
            var champion = field[0].Id;
            var path = new List<ChampionMatchup> { new ChampionMatchup(field[1].Id, 2), new ChampionMatchup(field[2].Id, 1) };
            var result = new PrefectureResult(field[0].PrefectureId, "検証", field[0].Name,
                ChampionId: champion, ChampionPath: path, EntrantCount: 4);
            var year = GameSession.Current.Year;
            var stats = NationService.TournamentStats;
            const TournamentPreviewState.StatScope Scope = TournamentPreviewState.StatScope.PrefQualifier;

            // 裏の計算を止めたまま始め、1試合だけ帳簿に積む＝途中の状態
            NationBackgroundSim.SetThrottle(NationBackgroundSim.SimThrottle.Paused);
            KoshienQualifierStatsSim.Start(new[] { result }, year, 1UL);
            var resolver = new BackgroundMatchResolver(NationService.Rosters, new GameContext(), year, stats: null,
                modernRules: null, calendarYear: SeasonClock.SeasonBaseYear, brains: new EnemyAiBrainFactory());
            QualifierStatsSim.ReplayPath(champion, path.Take(1).ToList(), NationService.SchoolById, resolver,
                stats.FoldPrefQualifier, TournamentEntry.Schedule, 2, year, new Xoshiro256Random(1));

            Assert.IsNotNull(NationService.StatsLookup.PrefQualifierBook(champion), "途中の成績が積まれていない（確かめられていない）");
            Assert.IsNull(TournamentPreviewState.BlurbBookFor(champion, Scope), "途中の成績を紹介文に使っている");

            NationBackgroundSim.SetThrottle(NationBackgroundSim.SimThrottle.Boost);
            KoshienQualifierStatsSim.EnsureCompleted();

            Assert.IsNotNull(TournamentPreviewState.BlurbBookFor(champion, Scope), "打ち直しが終わっても成績を使わない");
        }

        [Test]
        public void ReplayingSchools_ForgetsASchool_WhenItIsFinished()
        {
            var s = new ReplayingSchools();
            s.Begin(new[] { 3, 5 });
            s.Finish(3);

            Assert.IsFalse(s.Contains(3));
            Assert.IsTrue(s.Contains(5));

            s.Begin(new[] { 7 });
            Assert.IsFalse(s.Contains(5), "前の年の学校が残っている");
        }
    }
}
