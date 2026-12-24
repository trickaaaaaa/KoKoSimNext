using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>練習試合で出た怪我は、練習試合から戻った時点で通知フィードに出る。公式戦のあとには出ない（issue #2499）。</summary>
    public class PracticeMatchInjuryFeedTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        [Test]
        public void PracticeMatchInjury_IsFedOnReturn_AndNotAgain()
        {
            var notices = (List<MatchInjuryOutcome>)typeof(GameSession)
                .GetField("_injuryNotices", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(GameSession.Current);
            notices.Add(new MatchInjuryOutcome(
                9999, "テスト選手", MatchInjuryOutcomeKind.Occurred, default(InjuryType), default(InjurySite),
                default(InjurySeverity), 3));

            var state = HomeState.Current;
            var before = state.BuildView().Feed.Count(f => f.Text.Contains("テスト選手"));
            state.PushPracticeMatchFeed();
            Assert.AreEqual(before + 1, state.BuildView().Feed.Count(f => f.Text.Contains("テスト選手")), "練習試合の後に1行出る");

            Assert.IsEmpty(GameSession.Current.DrainInjuryNotices(), "公式戦の PushMatchFeed に持ち越さない");
            state.PushPracticeMatchFeed();
            Assert.AreEqual(before + 1, state.BuildView().Feed.Count(f => f.Text.Contains("テスト選手")), "二重に出ない");
        }
    }
}
