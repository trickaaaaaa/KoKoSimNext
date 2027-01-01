using KokoSim.Config;
using KokoSim.Engine.Career;
using KokoSim.Engine.Season.Events;
using Xunit;

namespace KokoSim.Engine.Tests.Career;

/// <summary>転任の判定の後、学校を選ぶ画面の前に出す校長との会話（設計書04 §1.3・issue #3630）。</summary>
public sealed class TransferTalkTests
{
    private static readonly CareerCoefficients C = new();
    private static readonly IReadOnlyList<GameEvent> Table = EventTableParser.Parse(File.ReadAllText(TestData.Find("events.yaml")));

    [Theory]
    [InlineData(TransferEventKind.TeacherInvited, 1, TransferTalk.InvitedByKoshien)]
    [InlineData(TransferEventKind.TeacherInvited, 3, TransferTalk.InvitedByKoshien)]
    [InlineData(TransferEventKind.TeacherInvited, 0, TransferTalk.InvitedByFame)]
    [InlineData(TransferEventKind.ForcedTransfer, 0, TransferTalk.Forced)]
    [InlineData(TransferEventKind.FreeAgentOffer, 2, TransferTalk.Offer)]
    [InlineData(TransferEventKind.None, 1, null)]
    public void EachSceneHasItsOwnTalk(TransferEventKind kind, int koshien, string? expected)
        => Assert.Equal(expected, TransferTalk.EventIdOf(kind, koshien, C));

    private static IReadOnlyList<(string Id, string Text)> Talks(string id)
    {
        var e = Table.Single(x => x.Id == id);
        Assert.Equal(EventKind.System, e.Kind);
        return e.Variants.Select(v => (id, string.Join("\n", v.Lines.Select(l => l.Say)))).ToList();
    }

    /// <summary>
    /// 教員への就任の誘いは、どの文でも4つ（ほかの県からの監督就任の誘い・受けると教員を離れる・受けると辞令の転任が無くなる・
    /// 教員のままでいてよい）を伝える。「フリー監督になりました」と告げない（オーナー指示 2027-01-01）。
    /// </summary>
    [Theory]
    [InlineData(TransferTalk.InvitedByKoshien)]
    [InlineData(TransferTalk.InvitedByFame)]
    public void Invitation_AlwaysTellsTheFourThings_AndNeverAnnouncesAPromotion(string id)
    {
        var talks = Talks(id);
        Assert.True(talks.Count >= 3, "断った後もまた来るので3通り以上");
        foreach (var (_, t) in talks)
        {
            var flat = t.Replace("\n", " ");
            Assert.Contains("ほかの県の学校", t); Assert.Matches("就任の誘い", t);
            Assert.Contains("教員を離れ", t);
            Assert.Matches("辞令.*(ことはありません|なくなります|来ない)", flat);
            Assert.Contains("教員のまま", t);
            Assert.DoesNotContain("フリー", t); Assert.DoesNotContain("昇格", t); Assert.DoesNotContain("初めて", t);
            Assert.Equal(id == TransferTalk.InvitedByKoshien, t.Contains("{koshien}"));   // 理由は、甲子園か評判かで言い分ける
        }
    }

    /// <summary>強制の転任は、転任が決まった・断れない・部員と別れる、を伝える。</summary>
    [Fact]
    public void ForcedTransfer_TellsItCannotBeRefused_AndThePlayersStay()
    {
        foreach (var (_, t) in Talks(TransferTalk.Forced))
        {
            Assert.Matches("(転任|移っていただきます)", t);
            Assert.Matches("(変えられない|断れません|お断りはできません)", t);
            Assert.Matches("部員たち.*(お別れ|この学校に残ります)", t);
        }
    }

    /// <summary>毎年の誘いは何度も起きるので3通り以上。どれも、誘いが来たことと残ってよいことを伝える。</summary>
    [Fact]
    public void Offers_HaveAtLeastThreeShortTalks()
    {
        var talks = Talks(TransferTalk.Offer);
        Assert.True(talks.Count >= 3);
        Assert.Equal(talks.Count, talks.Select(t => t.Text).Distinct().Count());
        foreach (var (_, t) in talks) { Assert.Matches("(残|続けて)", t); Assert.Matches("(監督|先生に来てほしい|誘い)", t); Assert.InRange(t.Split('\n').Length, 2, 3); }
    }

    /// <summary>監督には喋らせない。内部の言葉（名声・信頼度・確率）と数字は出さない。</summary>
    [Fact]
    public void Talks_NeverPutWordsInTheManagersMouth_NorShowInnerValues()
    {
        foreach (var id in TransferTalk.AllEventIds)
        {
            var e = Table.Single(x => x.Id == id);
            Assert.DoesNotContain(e.Variants.SelectMany(v => v.Lines), l => l.Who == "manager");
            foreach (var l in e.Variants.SelectMany(v => v.Lines))
            {
                Assert.DoesNotContain("名声", l.Say); Assert.DoesNotContain("信頼度", l.Say); Assert.DoesNotContain("確率", l.Say);
                Assert.DoesNotMatch("[0-9０-９]", l.Say);
            }
        }
    }
}
