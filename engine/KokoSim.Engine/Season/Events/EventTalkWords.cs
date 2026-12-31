using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace KokoSim.Engine.Season.Events;

/// <summary>会話の文の中で、色を付ける言葉の種類（設計書06 §3.10・issue #3573）。</summary>
public enum TalkWord
{
    /// <summary>ふつうの文（色を付けない）。</summary>
    Plain,
    /// <summary>人の名前。</summary>
    Person,
    /// <summary>数字（「11本」「2−11」のように、数え方まで含む）。</summary>
    Number,
    /// <summary>学校と大会の名前。</summary>
    Place,
}

/// <summary>文の一部分と、その種類。</summary>
public readonly record struct TalkSpan(string Text, TalkWord Word);

/// <summary>
/// 会話の文を、色を付ける言葉で切り分ける（issue #3573・2026-12-31 オーナー決定「文章が全て黒だから、色分けしてポップに」）。
/// 何色にするかは画面が決める。
///
/// <para>名前と学校・大会は<b>差し込み語</b>（<see cref="EventTextFormat"/>）から分かる＝文の側に印を書かない。
/// 数字は文を作り終えてから探す（「全治{weeks}週間」のように、数え方が文の側にある）。</para>
/// </summary>
public static class EventTalkWords
{
    private static readonly HashSet<string> People = new() { "player", "other", "manager", "drafted", "missed" };
    private static readonly HashSet<string> Places = new() { "school", "school_full", "rival", "region" };

    /// <summary>名前のすぐ後ろに続く「大会」「高校」は、名前の一部として塗る（「{region}地区大会」）。</summary>
    private static readonly Regex PlaceTail = new("^((地区)?大会|高校)");

    /// <summary>大敗した試合の1行（「選手権神奈川大会1回戦、箱根丘高校に3−13」）。相手が分からなければ「に」の前が無い。</summary>
    private static readonly Regex LostGame = new("^(?<where>[^、]+)、((?<school>.+)に)?(?<score>[0-9]+−[0-9]+)$");

    private static readonly Regex Numbers = new(
        "[+＋]?[0-9０-９]+([.．,，][0-9０-９]+)*([−〜～/・][0-9０-９]+)?(?![0-9０-９]*世紀)"
        + "(km/h|キロ|メートル|センチ|万円|円|割|％|%|打数|安打|打点|打席|奪三振|三振|四死球|四球|失点|得点|点差|点|イニング|回戦|回|球|本|個|人|名|つ|枠|倍"
        + "|年間|年生|年|か月|ヶ月|月|週間|週|日|時間|時|分|秒|勝|敗|位|番|歳|校|試合)?目?");

    /// <summary>
    /// <paramref name="template"/> に差し込み語を入れて切り分ける。つなげると <see cref="EventTextFormat.Apply"/> と同じ文になる。
    /// </summary>
    public static IReadOnlyList<TalkSpan> Split(string template, IReadOnlyDictionary<string, string>? values)
    {
        if (string.IsNullOrEmpty(template)) return System.Array.Empty<TalkSpan>();
        var text = new StringBuilder(template.Length);
        var words = new List<TalkWord>(template.Length);   // 1字ごとの種類
        void Put(string s, TalkWord w)
        {
            text.Append(s);
            for (var k = 0; k < s.Length; k++) words.Add(w);
        }

        for (var i = 0; i < template.Length;)
        {
            var close = template[i] == '{' ? template.IndexOf('}', i + 1) : -1;
            if (close < 0) { Put(template.Substring(i, 1), TalkWord.Plain); i++; continue; }
            var key = template.Substring(i + 1, close - i - 1);
            var whole = template.Substring(i, close - i + 1);
            var value = EventTextFormat.Apply(whole, values);
            i = close + 1;
            if (value == whole) { Put(value, TalkWord.Plain); continue; }   // 知らない語はそのまま残る
            if (key == "loss_game" && LostGame.Match(value) is { Success: true } game)
            {
                var school = game.Groups["school"].Value;
                Put(game.Groups["where"].Value, TalkWord.Place);
                Put("、", TalkWord.Plain);
                if (school.Length > 0) { Put(school, TalkWord.Place); Put("に", TalkWord.Plain); }
                Put(game.Groups["score"].Value, TalkWord.Number);
                continue;
            }
            // 大会名（{koshien} など）は、呼び出し元が渡す値でなく表（DisplayNames）から入る。
            var place = Places.Contains(key) || values?.ContainsKey(key) != true;
            Put(value, People.Contains(key) ? TalkWord.Person : place ? TalkWord.Place : TalkWord.Plain);
            if (place && !People.Contains(key) && PlaceTail.Match(template.Substring(i)) is { Success: true } tail)
            {
                Put(tail.Value, TalkWord.Place);
                i += tail.Length;
            }
        }

        var full = text.ToString();
        foreach (System.Text.RegularExpressions.Match m in Numbers.Matches(full))
        {
            var free = true;
            for (var k = m.Index; k < m.Index + m.Length; k++) free &= words[k] == TalkWord.Plain;
            for (var k = m.Index; free && k < m.Index + m.Length; k++) words[k] = TalkWord.Number;
        }

        var spans = new List<TalkSpan>();
        for (var from = 0; from < full.Length;)
        {
            var to = from + 1;
            while (to < full.Length && words[to] == words[from]) to++;
            spans.Add(new TalkSpan(full.Substring(from, to - from), words[from]));
            from = to;
        }
        return spans;
    }
}
