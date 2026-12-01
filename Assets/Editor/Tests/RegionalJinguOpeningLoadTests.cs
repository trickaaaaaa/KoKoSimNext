using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 地区大会・神宮大会の開幕待ちの間に終了→ロードしたとき、その後の神宮大会・センバツ選考が消えないこと（issue #1847）。
    /// 全国裏試合の結果（<see cref="AutumnBackgroundSim"/>）はセーブに載らない＝母種を変えて「手元に今年の結果が無い」状態を作る。
    /// </summary>
    public class RegionalJinguOpeningLoadTests
    {
        private const ulong SeedA = 0x1847UL;

        [SetUp]
        public void NewGame()
        {
            // 選出校の地区大会成績の打ち直し（数百試合）を省く。組み合わせ・選考には関わらない。
            BackgroundWork.ResetForTests();
            BackgroundWork.SimulateBrowser = true;
            SaveGameIO.ResetForNewGame();
            GameSeed.Reset(SeedA);
            NationService.Reset();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
        }

        [TearDown]
        public void Cleanup()
        {
            BackgroundWork.SimulateBrowser = false;
            BackgroundWork.ResetForTests();
            SaveGameIO.ResetForNewGame();
        }

        private static Dictionary<int, int[]> Placements()
            => AutumnBackgroundSim.PrefectureResults.ToDictionary(r => r.PrefectureId, r => r.PlacementIds.ToArray());

        private static double TotalContact()
            => NationService.Rosters.Snapshot().Sum(r => r.Players.Sum(p => (double)p.Snapshot.Contact));

        // 別の母種の結果で手元を塗りつぶす（起動し直した直後と同じく「今年の結果が無い」状態）。
        private static void LoseResults()
        {
            AutumnBackgroundSim.Start(NationService.Nation, NationService.Rosters, NationService.TournamentStats,
                new NationCoefficients(), TournamentEntry.Schedule, 1, SeasonClock.SeasonBaseYear,
                NationService.PrefectureId, SeedA ^ 0xFFFFUL, new EnemyAiBrainFactory(), collectGarbage: false);
            AutumnBackgroundSim.EnsureCompleted();
        }

        // 自校の出ない地区大会・神宮大会を控える（自県の順位は他県の学校を借りず、自県の先頭4校で作る）。
        private static List<int> MyPrefectureTop()
        {
            var ids = NationService.Nation.Schools
                .Where(x => x.PrefectureId == NationService.PrefectureId && x.Id != NationService.ManagerSchoolId)
                .Take(4).Select(x => x.Id).ToList();
            GameSession.Current.SetSpectatedAutumnPlacement(ids);
            return ids;
        }

        [Test]
        public void RecomputedResults_AreTheSame_EvenAfterTheAutumnGrowthNode()
        {
            // 成長が空振りしないよう、他県の学校の選手を実際に生成し、夏の節目で成長予算を積んでおく。
            foreach (var pref in NationService.Nation.Schools.GroupBy(x => x.PrefectureId))
                foreach (var school in pref.Take(3)) NationService.Rosters.GetOrBootstrap(school, 1);
            NationService.ApplyAiGrowthNode(AiGrowthNode.Summer, 1);
            TournamentEntry.EnsureAutumnBackgroundResults(1);
            var before = Placements();
            var abilityBefore = TotalContact();
            Assert.Greater(before.Count, 40);

            // 控えの間（第24〜31週）に入る秋の節目成長。ここで順位が動くと、積み直しが保存前と食い違う。
            NationService.ApplyAiGrowthNode(AiGrowthNode.Autumn, 1);
            Assert.Greater(TotalContact(), abilityBefore, "成長が空振りしている＝このテストが何も確かめていない");
            LoseResults();
            TournamentEntry.EnsureAutumnBackgroundResults(1);

            CollectionAssert.AreEquivalent(before.Keys, Placements().Keys);
            foreach (var kv in Placements()) CollectionAssert.AreEqual(before[kv.Key], kv.Value, $"県{kv.Key}の順位");
        }

        [Test]
        public void JinguOpening_AfterLoad_StillSelectsTheSenbatsuField()
        {
            var mine = MyPrefectureTop();
            TournamentEntry.EnsureAutumnBackgroundResults(1);
            var myRegion = PrefectureNames.RegionOf(NationService.PrefectureId);
            var field = new List<int> { mine[0] };
            field.AddRange(JinguEntry.ComputeOtherRegions(myRegion, 1)
                .Where(r => r.ChampionToJingu && r.HasChampion).Select(r => r.ChampionId));

            GameSession.Current.SetPendingJinguOpening(field, "検証", 1, mine);
            JinguEntry.OpenIfPending();
            var expected = GameSession.Current.PendingSenbatsuFieldIds.ToArray();
            Assert.AreEqual(32, expected.Length);

            GameSession.Current.SetPendingSenbatsuField(new int[0], "");
            GameSession.Current.SetPendingJinguOpening(field, "検証", 1, mine);
            LoseResults();
            JinguEntry.OpenIfPending();

            CollectionAssert.AreEqual(expected, GameSession.Current.PendingSenbatsuFieldIds.ToArray());
        }

        [Test]
        public void RegionalOpening_AfterLoad_StillLeadsToJingu()
        {
            var mine = MyPrefectureTop();
            TournamentEntry.EnsureAutumnBackgroundResults(1);
            GameSession.Current.SetPendingRegionalOpening(mine, "検証", 1);
            RegionalEntry.OpenIfPending();   // 自校は出ない＝同期で解いて神宮へ渡す（神宮は第31週まで控える）
            var expected = GameSession.Current.PendingJinguOpeningFieldIds.ToArray();
            Assert.Greater(expected.Length, 2, "他地区の王者が居ない＝神宮大会が消える");

            GameSession.Current.ClearPendingJinguOpening();
            LoseResults();
            GameSession.Current.SetPendingRegionalOpening(mine, "検証", 1);
            RegionalEntry.OpenIfPending();

            CollectionAssert.AreEqual(expected, GameSession.Current.PendingJinguOpeningFieldIds.ToArray());
        }

        [Test]
        public void StaleOpening_FromAnotherYear_IsDiscarded()
        {
            var two = MyPrefectureTop().Take(2).ToList();
            GameSession.Current.SetPendingRegionalOpening(two, "去年", 99);
            GameSession.Current.SetPendingJinguOpening(two, "去年", 99, two);

            Assert.IsFalse(RegionalEntry.OpenIfPending());
            Assert.IsFalse(JinguEntry.OpenIfPending());

            Assert.IsEmpty(GameSession.Current.PendingRegionalOpeningFieldIds);
            Assert.IsEmpty(GameSession.Current.PendingJinguOpeningFieldIds);
            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode);
            Assert.IsNull(GameSession.Current.LastRegionalMatches, "去年の地区大会を解いている");
            Assert.IsEmpty(GameSession.Current.PendingSenbatsuFieldIds, "去年の神宮大会からセンバツを選考している");
        }
    }
}
