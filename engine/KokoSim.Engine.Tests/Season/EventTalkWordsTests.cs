using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Engine.Season.Events;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>会話の文のうち、色を付ける言葉（設計書06 §3.10・issue #3573）。</summary>
public sealed class EventTalkWordsTests
{
    private static readonly Dictionary<string, string> Values = new()
    {
        ["player"] = "大川　迅", ["other"] = "高梨　悠翔", ["manager"] = "田中", ["school"] = "桜丘", ["school_full"] = "桜丘高校", ["count"] = "12",
        ["weeks"] = "3", ["region"] = "関東", ["rival"] = "東海大相撲高校", ["drafted"] = "大川　迅、森　煌生", ["mvp_deed"] = "4打数3安打、2打点",
        ["loss_game"] = "選手権神奈川大会1回戦、箱根丘高校に3−13", ["loss_fact1"] = "打たれたヒットが11本、四死球が16個です。",
        ["loss_fact2"] = "いちばん取られたのは1回の6点です。", ["loss_voice"] = "1回は、タイムを取らないままでした。", ["injury"] = "肩の張り",
    };

    /// <summary>色の付く所だけを「種類:言葉」で並べる。</summary>
    private static string Words(string say)
        => string.Join(" ", EventTalkWords.Split(say, Values).Where(s => s.Word != TalkWord.Plain).Select(s => s.Word + ":" + s.Text));

    [Theory]
    [InlineData("主将の一言には弱いんですよ、{player}くん。", "Person:大川　迅")]
    [InlineData("{player}と{other}が並んで走っている。", "Person:大川　迅 Person:高梨　悠翔")]
    [InlineData("{loss_fact1}", "Number:11本 Number:16個")]
    [InlineData("{loss_fact2}", "Number:1回 Number:6点")]
    [InlineData("{loss_game}。週が明けて、主将が来た。", "Place:選手権神奈川大会1回戦 Place:箱根丘高校 Number:3−13")]
    [InlineData("全治{weeks}週間です。", "Number:3週間")]
    [InlineData("{count}名。今日から部室が狭くなりますね。", "Number:12名")]
    [InlineData("{region}地区大会の出場が決まりました。", "Place:関東地区大会")]
    [InlineData("{school_full}の野球部。", "Place:桜丘高校")]
    [InlineData("{mvp_deed}の活躍。", "Number:4打数3安打 Number:2打点")]
    [InlineData("1週間が進みます。球速が+2km/h。", "Number:1週間 Number:+2km/h")]
    [InlineData("今週3回目です。2人目の1年生。", "Number:3回目 Number:2人目 Number:1年生")]
    [InlineData("3年生は引退して、1・2年生の新チームに。", "Number:3年生 Number:1・2年生")]
    [InlineData("監督、21世紀枠です。うちが選ばれました。", "")]   // 枠の名前なので数字として塗らない
    [InlineData("{injury}があるみたいです。", "")]
    [InlineData("監督、今年の一年、声だけは立派です。", "")]
    [InlineData("{unknown_word}はそのまま。", "")]
    public void TheRightWordsArePicked(string say, string expected) => Assert.Equal(expected, Words(say));

    [Fact]
    public void TournamentNamesFromTheTable_ArePlaces()
    {
        var spans = EventTalkWords.Split("{koshien}の土だ。", Values);
        Assert.Equal(TalkWord.Place, spans[0].Word);
        Assert.Equal(EventTextFormat.Apply("{koshien}", Values), spans[0].Text);
    }

    [Fact]
    public void LostGame_WithoutAnOpponentName_StillFindsTheScore()
    {
        var v = new Dictionary<string, string> { ["loss_game"] = "練習試合、2−11" };
        Assert.Equal(new[] { new TalkSpan("練習試合", TalkWord.Place), new TalkSpan("、", TalkWord.Plain), new TalkSpan("2−11", TalkWord.Number) },
            EventTalkWords.Split("{loss_game}", v));
    }

    /// <summary>切り分けても文は1字も変わらない（events.yaml の全部のせりふ・値を渡した時も渡さない時も）。</summary>
    [Fact]
    public void EveryLine_JoinsBackToTheSameSentence()
    {
        var says = EventTableParser.Parse(File.ReadAllText(TestData.Find("events.yaml")))
            .SelectMany(e => e.Variants.Concat(e.Outcomes.Select(o => o.Script))).SelectMany(s => s.Lines).Select(l => l.Say).ToList();
        Assert.True(says.Count > 1000);
        foreach (var say in says)
            foreach (var values in new[] { Values, null })
                Assert.Equal(EventTextFormat.Apply(say, values), string.Concat(EventTalkWords.Split(say, values).Select(s => s.Text)));
        // 色の付く行が、差し込み語のある行の数だけはある（切り分けが黙って空振りしていない）
        Assert.True(says.Count(s => EventTalkWords.Split(s, Values).Any(x => x.Word != TalkWord.Plain)) > 200);
    }

    [Fact]
    public void Empty_IsEmpty() => Assert.Empty(EventTalkWords.Split("", Values));
}
