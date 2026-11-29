using KokoSim.Unity.Home;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>結果の画面を閉じたあとの順番（issue #1845）。優勝で次の大会へ連鎖しても、試合後の会話が開幕バナーより先に出る。</summary>
    public class ResultFollowUpTests
    {
        [Test]
        public void ChampionChainedToNextTournament_OpensConversationBeforeBanner()
        {
            Assert.AreEqual(ResultFollowUpStep.Event, ResultFollowUp.Decide(false, true, true));
        }

        [Test]
        public void ConversationClosed_ContinuesToBannerWhenPending()
        {
            Assert.IsTrue(ResultFollowUp.AfterNovelClosed(true));
            Assert.IsFalse(ResultFollowUp.AfterNovelClosed(false));
        }

        [Test]
        public void NoConversation_BannerComesNext()
        {
            Assert.AreEqual(ResultFollowUpStep.Banner, ResultFollowUp.Decide(false, false, true));
        }

        [Test]
        public void MidTournamentWin_OpensConversationOnly()
        {
            Assert.AreEqual(ResultFollowUpStep.Event, ResultFollowUp.Decide(false, true, false));
        }

        [Test]
        public void NewTeamFlow_WinsOverEverything()
        {
            Assert.AreEqual(ResultFollowUpStep.NewTeamFlow, ResultFollowUp.Decide(true, true, true));
        }

        [Test]
        public void NothingPending_None()
        {
            Assert.AreEqual(ResultFollowUpStep.None, ResultFollowUp.Decide(false, false, false));
        }
    }
}
