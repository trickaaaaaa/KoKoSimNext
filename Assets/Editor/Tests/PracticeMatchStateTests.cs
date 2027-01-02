using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Practice;
using KokoSim.Unity.MatchResult;
using KokoSim.Unity.Practice;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>練習試合画面の中身（設計書06 §3.3c・2026-12-30 オーナー決定）。目的ごとの顔ぶれ・断られた印・勝敗・注目選手。</summary>
    public class PracticeMatchStateTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            // 新規ゲームのたびに母種を引き直すので、固定しないと断る相手が実行ごとに変わる（OtherDistrictBrowserTests と同じやり方）。
            GameSeed.Reset(20261228UL);
            NationService.Reset();
        }

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static PracticeMatchView View(PracticeAim aim)
        {
            var state = new PracticeMatchState();
            state.SelectAim(aim);
            return state.BuildView();
        }

        private static School SchoolOf(PracticeCard c) => NationService.SchoolById(c.SchoolId);

        private static double Accept(School s) => ManagerService.Practice.AcceptChance(
            ManagerService.Manager, NationService.ManagerSchool(), s,
            PracticeMatchState.OwnTier(NationService.ManagerSchool()), OpponentRank.Of(s));

        // ── 目的ごとの顔ぶれ ──

        [Test]
        public void EachAim_ShowsEightSchoolsThatFitIt()
        {
            var own = PracticeMatchState.OwnTier(NationService.ManagerSchool());
            var pref = NationService.PrefectureSchools;

            var even = View(PracticeAim.EvenMatch).Cards;
            var stronger = View(PracticeAim.Stronger).Cards;
            var pitching = View(PracticeAim.GoodPitching).Cards;
            var batting = View(PracticeAim.StrongBatting).Cards;
            foreach (var cards in new[] { even, stronger, pitching, batting })
            {
                Assert.AreEqual(8, cards.Count);
                Assert.AreEqual(8, cards.Select(c => c.SchoolId).Distinct().Count());
                Assert.IsTrue(cards.All(c => pref.Any(s => s.Id == c.SchoolId) && c.PrefectureName == ""));
            }
            Assert.IsTrue(stronger.All(c => OpponentRank.Of(SchoolOf(c)) > own));
            Assert.IsTrue(pitching.Concat(batting).All(c => c.AcceptPercent >= 40), "受けてくれそうな学校から選ぶ");
            Assert.IsTrue(pitching.All(c => c.Highlights[0].Label == "投手力"));
            Assert.IsTrue(batting.All(c => c.Highlights[0].Label == "打撃力"));
            // 県内でいちばん投手力（打撃力）の高い、受けてくれそうな学校が先頭にいる
            var likely = pref.Where(s => Accept(s) >= 0.4 - 1e-9).Select(OpponentRank.ProfileOf).ToList();
            Assert.AreEqual(likely.Max(s => s.Pitching), OpponentRank.ProfileOf(SchoolOf(pitching[0])).Pitching, 1e-9);
            Assert.AreEqual(likely.Max(s => s.Batting), OpponentRank.ProfileOf(SchoolOf(batting[0])).Batting, 1e-9);
        }

        [Test]
        public void Card_ShowsTheTeamThatReallyPlays()
        {
            foreach (var c in View(PracticeAim.EvenMatch).Cards)
            {
                var st = OpponentRank.ProfileOf(SchoolOf(c));
                Assert.AreEqual((Tiers.DisplayPoints(st.Overall), Tiers.FromDisplayed(st.Overall).ToString()), (c.Overall, c.TierLetter));
                Assert.AreEqual((int)System.Math.Round(Accept(SchoolOf(c)) * 100), c.AcceptPercent);
                var team = PlayerMatchResolver.PeekOpponentTeam(SchoolOf(c));
                Assert.AreEqual(2, c.KeyPlayers.Count);
                Assert.AreEqual((team.StartingPitcher ?? team.BattingOrder[team.PitcherSlot]).Name, c.KeyPlayers[0].Name);
                Assert.IsTrue(team.BattingOrder.Any(p => p.Name == c.KeyPlayers[1].Name));
            }
        }

        [Test]
        public void Away_IsOfferedOnlyInAContractYear_AndFallsBackWhenItEnds()
        {
            Assert.IsFalse(View(PracticeAim.EvenMatch).Tabs.Any(t => t.Aim == PracticeAim.Away));
            ManagerService.Contracts.SetLevel("expedition", 1);
            var state = new PracticeMatchState();
            state.SelectAim(PracticeAim.Away);
            var v = state.BuildView();
            Assert.AreEqual(PracticeAim.Away, v.Aim);
            Assert.IsTrue(v.Tabs.Any(t => t.Aim == PracticeAim.Away));
            Assert.AreEqual(8, v.Cards.Count);
            Assert.IsTrue(v.Cards.All(c => c.PrefectureName != "" && SchoolOf(c).PrefectureId != NationService.PrefectureId));

            ManagerService.Contracts.SetLevel("expedition", 0);
            v = state.BuildView();
            Assert.AreEqual(PracticeAim.EvenMatch, v.Aim, "契約が切れたら最初の目的へ戻る");
            Assert.IsTrue(v.Cards.All(c => c.PrefectureName == ""));
        }

        // ── 申し込み ──

        /// <summary>断られるまで順に申し込む。母種を固定しているので毎回同じ学校。</summary>
        private static (PracticeMatchState State, int SchoolId) RequestUntilRefused()
        {
            var state = new PracticeMatchState();
            state.SelectAim(PracticeAim.Stronger);
            foreach (var c in state.BuildView().Cards)
            {
                state.Request(c.SchoolId);
                if (state.BuildView().Cards.First(x => x.SchoolId == c.SchoolId).Refused) return (state, c.SchoolId);
                GameSession.Current.ClearPracticeMatchFlow();
            }
            Assert.Fail("断られる相手が見つからなかった（母種を固定しているので不具合）");
            return default;
        }

        [Test]
        public void Refused_StaysMarkedForTheWeek_EvenAfterReopeningTheScreen()
        {
            var (state, id) = RequestUntilRefused();
            var funds = ManagerService.Manager.Funds;
            var before = state.BuildView().Cards.Select(c => c.SchoolId).ToList();
            var reopened = View(PracticeAim.Stronger);
            var card = reopened.Cards.First(c => c.SchoolId == id);
            Assert.IsTrue(card.Refused, "画面を開き直しても残る");
            Assert.IsFalse(card.CanRequest);
            CollectionAssert.AreEqual(before, reopened.Cards.Select(c => c.SchoolId), "断られても並びは変わらない");
            Assert.IsTrue(reopened.Cards.Any(c => c.CanRequest), "ほかの学校には申し込める");

            state.Request(id);   // もう一度押しても何も起きない
            Assert.IsNull(GameSession.Current.PracticeOpponent);
            Assert.AreEqual(funds, ManagerService.Manager.Funds, "断られても費用はかからない");

            GameClock.Advance(1);
            Assert.IsFalse(View(PracticeAim.Stronger).Cards.Any(c => c.Refused), "週が変わったら印が消える");
        }

        // 印を付けて押せなくしてよいのは、同じ週なら何度申し込んでも結果が同じだから
        [Test]
        public void TheAnswer_IsTheSameHoweverManyTimesWeAskInAWeek()
        {
            var own = NationService.ManagerSchool();
            var week = ManagerService.AbsoluteWeek;
            foreach (var c in View(PracticeAim.Stronger).Cards)
            {
                var answers = Enumerable.Range(0, 5).Select(_ => ManagerService.Practice.TryAccept(
                    ManagerService.Manager, own, SchoolOf(c), week, GameSession.PracticeMatchRng(c.SchoolId, week),
                    PracticeMatchState.OwnTier(own), OpponentRank.Of(SchoolOf(c))).Accepted).Distinct().ToList();
                Assert.AreEqual(1, answers.Count, c.Name);
            }
        }

        [Test]
        public void AfterThisWeeksGame_OrWithoutFunds_NothingCanBeRequested()
        {
            var open = View(PracticeAim.EvenMatch);
            Assert.IsTrue(open.WeekOpen && open.Cards.All(c => c.CanRequest));
            Assert.AreEqual("あと2試合", open.WeekText);
            Assert.AreEqual((2, 2), (open.WeekSlots, open.WeekRemaining));

            // 週に2試合まで（issue #3662）。1試合した後も、まだ申し込める。
            ManagerService.Practice.Restore(ManagerService.AbsoluteWeek, 1);
            var once = View(PracticeAim.EvenMatch);
            Assert.IsTrue(once.WeekOpen && once.Cards.All(c => c.CanRequest));
            Assert.AreEqual("あと1試合", once.WeekText);
            Assert.AreEqual((2, 1), (once.WeekSlots, once.WeekRemaining));

            ManagerService.Practice.Restore(ManagerService.AbsoluteWeek, 2);
            var played = View(PracticeAim.EvenMatch);
            Assert.IsFalse(played.WeekOpen);
            Assert.AreEqual((2, 0), (played.WeekSlots, played.WeekRemaining));
            Assert.AreEqual("試合済み", played.WeekText);
            Assert.IsFalse(played.Cards.Any(c => c.CanRequest || c.Refused));

            ManagerService.Practice.Restore(null);
            ManagerService.Manager.Funds = 0;
            var poor = View(PracticeAim.EvenMatch);
            Assert.IsTrue(poor.WeekOpen && poor.FundsShort);
            Assert.IsFalse(poor.Cards.Any(c => c.CanRequest));
        }

        // ── 勝敗と大会の成績 ──

        /// <summary>この学校と練習試合を1つ最後まで行う（週の枠は戻す）。断られたら null。</summary>
        private static GameResult Play(int schoolId)
        {
            var g = GameSession.Current;
            ManagerService.Practice.Restore(null);
            g.EnterPracticeMatchFlow(NationService.SchoolById(schoolId), ManagerService.AbsoluteWeek);
            var o = g.BeginPracticeMatch();
            if (o?.Live == null)
            {
                g.ClearPracticeMatchFlow();
                return null;
            }
            var result = o.Live.Progression.FinishRemaining();
            g.CompletePracticeMatch(result);
            ManagerService.Practice.Restore(null);
            return result;
        }

        [Test]
        public void PlayedGames_ShowUpAsTheLastMeeting_TheSeasonRecord_AndTheRevengeList()
        {
            Assert.IsEmpty(View(PracticeAim.Revenge).Cards);
            Assert.AreEqual("負けた相手はいない", View(PracticeAim.Revenge).EmptyText);

            // 2段以上格上の学校と4試合する＝負けが必ず混ざる（断られたら次の学校へ）
            var own = PracticeMatchState.OwnTier(NationService.ManagerSchool());
            var lost = new List<int>();
            var played = 0;
            foreach (var s in NationService.PrefectureSchools.Where(s => OpponentRank.Of(s) >= own + 2).ToList())
            {
                if (played == 4) break;
                var r = Play(s.Id);
                if (r == null) continue;
                played++;
                var season = View(PracticeAim.EvenMatch).Season;
                Assert.AreEqual(played, season.Count);
                if (season.Last() != GameOutcome.Loss) continue;
                lost.Insert(0, s.Id);

                var card = View(PracticeAim.Revenge).Cards[0];
                Assert.AreEqual(s.Id, card.SchoolId);
                var score = card.LastScore.Split('-').Select(int.Parse).ToArray();
                CollectionAssert.AreEquivalent(new[] { r.AwayRuns, r.HomeRuns }, score);
                Assert.AreEqual(GameOutcome.Loss, card.LastOutcome);
                Assert.Less(score[0], score[1], "自校の点が先");
            }
            Assert.AreEqual(4, played, "前提: 4試合できた");
            Assert.IsNotEmpty(lost, "前提: 負けた試合がある");
            CollectionAssert.AreEqual(lost, View(PracticeAim.Revenge).Cards.Select(c => c.SchoolId), "最近負けた順");
        }

        [Test]
        public void Cup_IsTheBestOfTheLastThreePrefectureTournaments()
        {
            var ids = NationService.PrefectureSchools.Select(s => s.Id).ToList();
            var g = GameSession.Current;
            Assert.AreEqual(("", 0), PracticeMatchState.CupOf(ids[0]), "まだ大会が無い");
            g.SetSpectatedAutumnPlacement(ids);
            Assert.AreEqual(("秋の優勝", 1), PracticeMatchState.CupOf(ids[0]));
            Assert.AreEqual(("秋の準優勝", 2), PracticeMatchState.CupOf(ids[1]));
            Assert.AreEqual(("秋のベスト4", 3), PracticeMatchState.CupOf(ids[3]));
            Assert.AreEqual(("秋のベスト8", 0), PracticeMatchState.CupOf(ids[4]));

            g.SetSpectatedSpringPlacement(Enumerable.Reverse(ids.Take(8)).ToList());   // 春は逆の順
            Assert.AreEqual(("秋の優勝", 1), PracticeMatchState.CupOf(ids[0]), "春はベスト8");
            Assert.AreEqual(("春の優勝", 1), PracticeMatchState.CupOf(ids[7]));
            Assert.AreEqual(("秋のベスト4", 3), PracticeMatchState.CupOf(ids[2]), "春はベスト8");
        }
    }
}
