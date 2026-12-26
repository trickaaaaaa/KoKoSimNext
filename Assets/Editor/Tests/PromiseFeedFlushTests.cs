using System.Linq;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>主将の指名・背番号の確定で決着した約束の知らせは、週送りを待たず通知欄へ入る（issue #3012）。</summary>
    public class PromiseFeedFlushTests
    {
        [SetUp]
        public void Setup() => ScoutPromiseTracker.Reset();

        [TearDown]
        public void TearDown() => ScoutPromiseTracker.Reset();

        // 通知欄の中身（私的な _feed を読む＝見せる側の取り出し口は画面の view.Feed のみ）
        private static System.Collections.Generic.IEnumerable<string> Texts(HomeState h)
        {
            var f = typeof(HomeState).GetField("_feed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return ((System.Collections.Generic.List<FeedItem>)f.GetValue(h)).Select(i => i.Text).ToList();
        }

        [Test]
        public void Flush_MovesNoticesToFeed_AndDoesNotDuplicateOnSecondCall()
        {
            var home = HomeState.Current;
            var p = new DevelopingPlayer { Name = "約束太郎" };
            var before = Texts(home).Count(t => t.Contains("約束太郎"));
            ScoutPromiseTracker.AddNoticeForTest(new ScoutPromiseOutcome(p, ScoutPromiseKind.Captain, false));

            home.FlushPromiseFeed();
            Assert.That(Texts(home).Count(t => t.Contains("約束太郎")), Is.EqualTo(before + 1));

            home.FlushPromiseFeed();   // 週送りの RunPromiseFeed と同じ取り出し＝空なので増えない
            Assert.That(Texts(home).Count(t => t.Contains("約束太郎")), Is.EqualTo(before + 1));
            Assert.That(ScoutPromiseTracker.DrainNotices(), Is.Empty);
        }

        [Test]
        public void UniformNumberConfirm_FlushesPromiseNoticesToFeed_WithoutAdvancingWeek()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            var home = HomeState.Current;
            var p = new DevelopingPlayer { Name = "背番号次郎" };
            ScoutPromiseTracker.AddNoticeForTest(new ScoutPromiseOutcome(p, ScoutPromiseKind.Captain, false));
            UniformNumberService.Confirm();
            Assert.That(Texts(home).Count(t => t.Contains("背番号次郎")), Is.EqualTo(1));
            Assert.That(ScoutPromiseTracker.DrainNotices(), Is.Empty);
        }
    }
}
