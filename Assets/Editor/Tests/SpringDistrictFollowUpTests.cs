using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 春・秋の地区予選の取りこぼし（issue #2362）。転任で予選免除が付いてこない・免除校が県大会に入る・
    /// 勝ち抜き戦の地区予選で県大会進出を決めたら「県大会進出」と出る・地区予選のあとの県大会の日付が開幕日へ戻らない。
    /// </summary>
    public class SpringDistrictFollowUpTests
    {
        private static int SaitamaId => PrefectureNames.IdOf("saitama");
        private static int KyotoId => PrefectureNames.IdOf("kyoto");

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", SaitamaId, 0);
        }

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        /// <summary>今年度の春に使う免除校の控えを据える（セーブの読み込みと同じ口）。</summary>
        private static void SetExempt(params int[] ids)
        {
            var state = new SaveState { SpringExemptIds = ids.ToList(), SpringExemptYear = GameClock.YearIndex };
            GameSession.Current.Restore(state);
        }

        [Test]
        public void Transfer_WithinThePrefecture_MovesTheExemptionToTheOldSchool()
        {
            var other = NationService.PrefectureSchools.First().Id;
            const int oldSchool = 999_001;
            SetExempt(NationService.ManagerSchoolId, other);

            GameSession.Current.HandOverSpringExempt(oldSchool, targetSchoolId: 999_002, samePrefecture: true);

            CollectionAssert.DoesNotContain(GameSession.Current.SpringExemptIdsThisYear, NationService.ManagerSchoolId,
                "新しい自校に前の学校の免除が付いてくる");
            CollectionAssert.AreEquivalent(new[] { oldSchool, other }, GameSession.Current.SpringExemptIdsThisYear);
        }

        [Test]
        public void Transfer_AcrossPrefectures_ClearsTheExemption()
        {
            SetExempt(NationService.ManagerSchoolId, NationService.PrefectureSchools.First().Id);

            GameSession.Current.HandOverSpringExempt(999_001, targetSchoolId: 999_002, samePrefecture: false);

            CollectionAssert.IsEmpty(GameSession.Current.SpringExemptIdsThisYear);
        }

        [Test]
        public void ExemptSchools_AndTheExemptManager_EnterThePrefectureTournament()
        {
            Assume.That(DistrictPlanProvider.SpringExemptTopOf(SaitamaId), Is.GreaterThan(0), "前提: 埼玉は春の予選免除がある");
            var exemptAi = NationService.PrefectureSchools.First(s => s.DistrictId == 1).Id;
            SetExempt(NationService.ManagerSchoolId, exemptAi);

            var field = DistrictEntry.SpringFieldWhenManagerExempt(GameClock.YearIndex);

            Assert.IsTrue(field.Any(s => s.Id == NationService.ManagerSchoolId), "免除された自校が県大会に出ない");
            Assert.IsTrue(field.Any(s => s.Id == exemptAi), "免除された学校が県大会に出ない");
            Assert.AreEqual(field.Count, field.Select(s => s.Id).Distinct().Count(), "同じ学校が二重に入っている");
        }

        [Test]
        public void ManagerIsNotExempt_AfterTransferringToAnotherPrefecture()
        {
            SetExempt(NationService.ManagerSchoolId);

            GameSession.Current.HandOverSpringExempt(999_001, targetSchoolId: 999_002, samePrefecture: false);
            NationService.SetSchoolIdentity("検証", KyotoId, 0);

            CollectionAssert.DoesNotContain(GameSession.Current.SpringExemptIdsThisYear, NationService.ManagerSchoolId);
        }

        [Test]
        public void KnockoutDistrict_RunnerUpAdvances_ButAFirstRoundLoserDoesNot()
        {
            var ai = NationService.PrefectureSchools.Take(40).Select(s => s.Id).ToList();
            var take = DistrictPlanProvider.SpringAdvanceForDistrict(SaitamaId, 0, new HashSet<int>());
            Assume.That(take, Is.InRange(2, 15), "前提: 進出校数が準優勝以上〜初戦敗退の間にある");
            Assume.That(ai.Count, Is.GreaterThanOrEqualTo(32), "前提: 埼玉は32校以上ある");

            // 決勝・準決勝だけ（自校は準優勝）
            var runnerUp = new List<BracketMatch>
            {
                Match("決勝", 1, ai[0], NationService.ManagerSchoolId),
                Match("準決勝", 2, ai[0], ai[1]),
                Match("準決勝", 2, NationService.ManagerSchoolId, ai[2]),
            };
            Assert.AreEqual(true, GameSession.Current.DistrictKnockoutQualified(TournamentKind.SpringDistrict, false, runnerUp));

            // 5ラウンドの表（32校）で、自校は1回戦（残り5）敗退＝上位16校の外。勝者は常に番号の若い校
            var teams = ai.Take(32).ToList();
            teams[16] = NationService.ManagerSchoolId;
            var deep = new List<BracketMatch>();
            for (var remaining = 1; remaining <= 5; remaining++)
                for (var i = 0; i < (1 << (remaining - 1)); i++)
                    deep.Add(Match("R" + remaining, remaining, teams[i], teams[i + (1 << (remaining - 1))]));
            Assert.AreEqual(false, GameSession.Current.DistrictKnockoutQualified(TournamentKind.SpringDistrict, false, deep));
        }

        [Test]
        public void KnockoutDistrict_IsUnknownWhileTheRestOfTheBracketIsUnresolved_AndOutsideDistricts()
        {
            var ai = NationService.PrefectureSchools.Take(3).Select(s => s.Id).ToList();
            var matches = new List<BracketMatch> { Match("決勝", 1, ai[0], NationService.ManagerSchoolId) };

            Assert.IsNull(GameSession.Current.DistrictKnockoutQualified(TournamentKind.SpringDistrict, true, matches));
            Assert.IsNull(GameSession.Current.DistrictKnockoutQualified(TournamentKind.Spring, false, matches));
        }

        [Test]
        public void WrapUpSummary_SaysPrefectureTournamentQualifiedForADistrictKnockout()
        {
            var w = new TournamentWrapUp("2026年 春季埼玉県地区予選（東部地区）", 6, false, TournamentKind.SpringDistrict);

            var (qualified, good) = HomeState.WrapUpSummary(w, true);
            StringAssert.EndsWith("県大会進出", qualified);
            Assert.IsTrue(good);

            var (lost, bad) = HomeState.WrapUpSummary(w, false);
            StringAssert.EndsWith("敗退", lost);
            Assert.IsFalse(bad);

            var (cup, _) = HomeState.WrapUpSummary(new TournamentWrapUp("2026年 夏", 9, false, TournamentKind.Summer), null);
            StringAssert.EndsWith("敗退", cup, "地区予選でない大会は従来どおり");
        }

        [Test]
        public void SingleDistrictPrefecture_HasNoDistrictChoice_AndTheTournamentIsCalledTheFirstStage()
        {
            Assume.That(DistrictPlanProvider.DistrictsOf(KyotoId), Is.EqualTo(1), "前提: 京都は地区が1つ");
            NationService.SetSchoolIdentity("検証", KyotoId, 0);

            var title = TournamentEntry.TournamentTitle(TournamentKind.SpringDistrict);

            StringAssert.EndsWith("春季京都府大会 1次戦", title);
            StringAssert.DoesNotContain("地区予選", title);
        }

        [Test]
        public void PrefectureTournamentAfterADistrict_StartsTheDayAfterTheDistrictFinal_AndSurvivesSaveLoad()
        {
            var field = new List<School> { new School { Id = NationService.ManagerSchoolId, Name = "検証", PrefectureId = SaitamaId, Strength = 60 } };
            for (var i = 0; i < 7; i++)
                field.Add(new School { Id = 500 + i, Name = "校" + i, PrefectureId = SaitamaId, Strength = 30 + i * 5 });
            var runner = new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(7UL),
                TournamentEntry.Schedule, "春季埼玉県大会");

            GameSession.Current.EnterTournament(TournamentKind.Spring, "春季埼玉県大会", runner, field, startOffsetDays: 9);

            var open = TournamentDate.OpeningOf(TournamentEntry.Schedule, TournamentKind.Spring);
            var shifted = GameSession.Current.DateOf(TournamentKind.Spring, 0);
            Assert.AreEqual(TournamentDate.AddDays(open.Month, open.Day, 9), shifted, "県大会の開幕日が地区予選の最終日の翌日以降へずれていない");

            var state = new SaveState();
            GameSession.Current.Capture(state);
            Assert.AreEqual(9, state.Tournament.StartOffsetDays);

            SaveGameIO.ResetForNewGame();
            GameSession.Current.RestoreTournament(state.Tournament, runner, field);
            Assert.AreEqual(shifted, GameSession.Current.DateOf(TournamentKind.Spring, 0));
        }

        private static BracketMatch Match(string round, int roundsRemaining, int winnerId, int loserId)
            => new BracketMatch(round, roundsRemaining, "W" + winnerId, "L" + loserId, winnerId, loserId, 5, 2, false);
    }
}
