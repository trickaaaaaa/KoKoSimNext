using System.Linq;
using System.Text.RegularExpressions;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// スカウトの会話・チュートリアルが、候補リストの届く時期（<see cref="SeasonCalendar.RecruitListWeek"/>）と
/// 食い違う月名を言わないこと（issue #2598。以前は「10月」と書いて実際は9月だった）。
/// </summary>
public sealed class ScoutListMonthTextTests
{
    [Fact]
    public void ScoutConversationsAndTutorial_NeverNameAMonthOtherThanListMonth()
    {
        var cal = new SeasonCalendar();
        var (listMonth, _, _) = cal.DateOf(cal.RecruitListWeek);
        var ids = new[]
        {
            ScoutPitch.FieldAskEventId, ScoutPitch.FieldDoneEventId, ScoutPitch.DeclinedEventId,
            ScoutPitch.FirstOfferEventId, ScoutPitch.FirstDeclinedEventId, ScoutPitch.OfferEventId,
            ScoutMilestones.ChooseFieldEventId, "tutorial_scouting",
        };
        var events = EventTableTests.RepositoryEvents();
        foreach (var id in ids)
        {
            var e = events.Single(x => x.Id == id);
            var texts = new[] { e.Text }.Concat(e.Variants.SelectMany(v => v.Lines).Select(l => l.Say));
            // リストの届く時期を言う文だけを見る（「4月に入部」など別の月は正しい）
            foreach (var t in texts.SelectMany(x => (x ?? "").Split('。')).Where(x => x.Contains("リスト")))
                foreach (System.Text.RegularExpressions.Match m in Regex.Matches(t ?? "", @"(\d+)月"))
                    Assert.True(int.Parse(m.Groups[1].Value) == listMonth,
                        $"{id}: 「{m.Value}」は届く月（{listMonth}月）と違う: {t}");
        }
    }
}
