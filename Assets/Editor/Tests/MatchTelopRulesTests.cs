using KokoSim.Unity.Match.Telops;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>試合テロップを出すか・いつ出すかの判定（MatchLiveController から切り出した純関数）。</summary>
    public class MatchTelopRulesTests
    {
        // ── 高速から戻したときの攻守交代の見出し（issue #2419） ──

        [TestCase(1, false, 1, true, true, TestName = "LaterHalf_BottomAfterTop")]
        [TestCase(2, true, 1, false, true, TestName = "LaterHalf_NextInning")]
        [TestCase(3, true, 3, true, false, TestName = "LaterHalf_SameHalf")]
        [TestCase(1, true, 1, false, false, TestName = "LaterHalf_EarlierHalfOfSameInning")]
        [TestCase(1, false, 2, true, false, TestName = "LaterHalf_PreviousInning")]
        public void LaterHalf(int inning, bool isTop, int shownInning, bool shownIsTop, bool expected)
            => Assert.AreEqual(expected, MatchTelopRules.IsLaterHalf(inning, isTop, shownInning, shownIsTop));

        // ── 高速モードの掲示板の回（issue #2425） ──

        [TestCase(2, false, 3, true, 3, true, TestName = "FastBoardHalf_EnteredDuringFirstBatterOfTop")]
        [TestCase(3, true, 3, false, 3, false, TestName = "FastBoardHalf_EnteredDuringFirstBatterOfBottom")]
        [TestCase(3, true, 3, true, 3, true, TestName = "FastBoardHalf_EnteredAfterFirstBatter")]
        [TestCase(5, false, 3, true, 5, false, TestName = "FastBoardHalf_AdvancedPastTheShownHalf")]
        [TestCase(1, true, 0, false, 1, true, TestName = "FastBoardHalf_NothingShownYet")]
        public void FastBoardHalf(int lastInning, bool lastIsTop, int shownInning, bool shownIsTop, int inning, bool isTop)
            => Assert.AreEqual((inning, isTop), MatchTelopRules.FastBoardHalf(lastInning, lastIsTop, shownInning, shownIsTop));

        /// <summary>回・表裏は、攻守の札・伝令・交代と同じ半回（これから始まる半回）になる。得点は掲示板へ出した値。</summary>
        [TestCase(3, true, 3, true, false, 3, false, TestName = "3回表が終わった＝3回裏")]
        [TestCase(3, false, 3, false, true, 4, true, TestName = "3回裏が終わった＝4回表")]
        [TestCase(7, false, 7, false, false, 7, false, TestName = "半回の途中＝そのまま")]
        [TestCase(2, false, 3, true, true, 3, true, TestName = "半回の頭で高速に入った＝映していた半回")]
        public void FastTimeoutSituation_ShowsTheHalfTheActionsApplyTo(
            int lastInning, bool lastIsTop, int shownInning, bool shownIsTop, bool nextIsTop, int inning, bool isTop)
            => Assert.AreEqual((inning, isTop, 5, 3),
                MatchTelopRules.FastTimeoutSituation(lastInning, lastIsTop, shownInning, shownIsTop, nextIsTop, 5, 3));

        // ── タイブレーク ──

        private static bool TieBreak(bool alreadyShown = false, bool capture = false, bool fast = false,
            bool isTop = true, int pitchNumber = 1, bool startInning = true, bool halfStarted = false)
            => MatchTelopRules.ShouldShowTieBreak(alreadyShown, capture, fast, isTop, pitchNumber, startInning, halfStarted);

        [Test]
        public void TieBreak_ShownAtTheHeadOfTheStartInningTop()
            => Assert.IsTrue(TieBreak());

        [Test]
        public void TieBreak_OncePerGame()
            => Assert.IsFalse(TieBreak(alreadyShown: true));

        [Test]
        public void TieBreak_NotInFastModeOrCapture()
        {
            Assert.IsFalse(TieBreak(fast: true));
            Assert.IsFalse(TieBreak(capture: true));
        }

        [Test]
        public void TieBreak_NotInTheBottomNorMidPlateAppearanceNorOtherInnings()
        {
            Assert.IsFalse(TieBreak(isTop: false));
            Assert.IsFalse(TieBreak(pitchNumber: 2));
            Assert.IsFalse(TieBreak(startInning: false));
        }

        [Test]
        public void TieBreak_NotWhenTheHalfAlreadyHadAPlateAppearance()
            => Assert.IsFalse(TieBreak(halfStarted: true), "高速のまま入って強制継投で高速が解けた次の打者に出ない");

        // ── サヨナラの判定 ──

        [Test]
        public void Walkoff_HomeLeadsInTheBottomOfTheRegulationInning()
            => Assert.IsTrue(MatchTelopRules.IsWalkoffAtGameEnd(true, false, 9, 9, 3, 2));

        [Test]
        public void Walkoff_ExtraInningsToo()
            => Assert.IsTrue(MatchTelopRules.IsWalkoffAtGameEnd(true, false, 11, 9, 5, 4));

        [Test]
        public void Walkoff_NotBeforeTheRegulationInningOrInTheTop()
        {
            Assert.IsFalse(MatchTelopRules.IsWalkoffAtGameEnd(true, false, 8, 9, 3, 2), "8回裏");
            Assert.IsFalse(MatchTelopRules.IsWalkoffAtGameEnd(true, true, 9, 9, 3, 2), "表の終わり（先攻が勝ち越した側ではない）");
        }

        [Test]
        public void Walkoff_NotWhenHomeDoesNotLead()
        {
            Assert.IsFalse(MatchTelopRules.IsWalkoffAtGameEnd(true, false, 9, 9, 2, 2));
            Assert.IsFalse(MatchTelopRules.IsWalkoffAtGameEnd(true, false, 9, 9, 1, 2));
            Assert.IsFalse(MatchTelopRules.IsWalkoffAtGameEnd(false, false, 9, 9, 3, 2), "まだ1つも窓を開いていない");
        }

        [Test]
        public void Sayonara_NotQueuedForDelegatedOrFastEnd()
        {
            Assert.IsTrue(MatchTelopRules.ShouldQueueSayonara(true, false, true, true));
            Assert.IsFalse(MatchTelopRules.ShouldQueueSayonara(false, false, true, true), "委任で終わった");
            Assert.IsFalse(MatchTelopRules.ShouldQueueSayonara(true, true, true, true), "高速で終わった");
            Assert.IsFalse(MatchTelopRules.ShouldQueueSayonara(true, false, false, true), "器が無い");
            Assert.IsFalse(MatchTelopRules.ShouldQueueSayonara(true, false, true, false), "サヨナラの決着でない");
        }

        // ── 出す順: 判定・得点・ホームラン → サヨナラ → ゲームセット ──

        [Test]
        public void Sayonara_WaitsForJudgementScoreHomeRunAndIntentionalWalk()
        {
            Assert.IsTrue(MatchTelopRules.CanPlaySayonara(true, true, false, false, false, false));
            Assert.IsFalse(MatchTelopRules.CanPlaySayonara(true, true, true, false, false, false), "得点");
            Assert.IsFalse(MatchTelopRules.CanPlaySayonara(true, true, false, true, false, false), "ホームラン");
            Assert.IsFalse(MatchTelopRules.CanPlaySayonara(true, true, false, false, true, false), "判定テロップ");
            Assert.IsFalse(MatchTelopRules.CanPlaySayonara(true, true, false, false, false, true), "申告敬遠");
        }

        [Test]
        public void Sayonara_NeedsAGameSetReservationAndASayonaraReservation()
        {
            Assert.IsFalse(MatchTelopRules.CanPlaySayonara(false, true, false, false, false, false));
            Assert.IsFalse(MatchTelopRules.CanPlaySayonara(true, false, false, false, false, false));
        }

        [Test]
        public void GameSet_WaitsForSayonaraToBePlayedAndGone()
        {
            Assert.IsTrue(MatchTelopRules.CanShowGameSet(true, false, false, true, false, false));
            Assert.IsFalse(MatchTelopRules.CanShowGameSet(true, false, false, true, true, false), "サヨナラがまだ出ていない");
            Assert.IsFalse(MatchTelopRules.CanShowGameSet(true, false, false, true, false, true), "サヨナラの表示中");
        }

        [Test]
        public void GameSet_WaitsForScoreHomeRunAndTheWalkoffScene()
        {
            Assert.IsFalse(MatchTelopRules.CanShowGameSet(true, true, false, true, false, false), "得点");
            Assert.IsFalse(MatchTelopRules.CanShowGameSet(true, false, true, true, false, false), "ホームラン");
            Assert.IsFalse(MatchTelopRules.CanShowGameSet(true, false, false, false, false, false), "サヨナラの場面の喜び");
            Assert.IsFalse(MatchTelopRules.CanShowGameSet(false, false, false, true, false, false), "予約なし");
        }

        [Test]
        public void Order_SayonaraComesBeforeGameSet()
        {
            // 同じ状態（サヨナラ予約あり）で、サヨナラが出せる間はゲームセットは出せない
            Assert.IsTrue(MatchTelopRules.CanPlaySayonara(true, true, false, false, false, false));
            Assert.IsFalse(MatchTelopRules.CanShowGameSet(true, false, false, true, true, false));
            // サヨナラを出して消えた後でゲームセットが出せる
            Assert.IsFalse(MatchTelopRules.CanPlaySayonara(true, false, false, false, false, false));
            Assert.IsTrue(MatchTelopRules.CanShowGameSet(true, false, false, true, false, false));
        }

        /// <summary>試合が終わった後に結果画面へ進めるのは「ゲームセット」だけ（プレイボールの間に委任すると、優勝の場面を飛ばしていた）。</summary>
        [Test]
        public void OnlyGameSet_HandsTheMatchOver()
        {
            Assert.That(MatchTelopRules.TelopEndsTheMatch(GameTelopKind.GameSet, gameOver: true), Is.True);
            Assert.That(MatchTelopRules.TelopEndsTheMatch(GameTelopKind.PlayBall, gameOver: true), Is.False);
            Assert.That(MatchTelopRules.TelopEndsTheMatch(GameTelopKind.TieBreak, gameOver: true), Is.False);
            Assert.That(MatchTelopRules.TelopEndsTheMatch(GameTelopKind.GameSet, gameOver: false), Is.False);
        }
    }
}
