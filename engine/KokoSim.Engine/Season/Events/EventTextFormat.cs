using System.Collections.Generic;
using System.Text;

namespace KokoSim.Engine.Season.Events;

/// <summary>
/// 会話文の差し込み語（issue #609）。<c>{player}</c> のような語を実際の名前へ置き換える。
///
/// <para><b>未知の語はそのまま残す</b>（消さない）。消すと data/events.yaml の書き間違いが
/// 「文が少し短い」だけになって絵からも読み取れなくなる。残せば必ず目に付く。
/// 使ってよい語は <see cref="KnownKeys"/> が正典で、データ側の全文言が
/// この集合に収まっていることをテストで固定する。</para>
/// </summary>
public static class EventTextFormat
{
    /// <summary>
    /// 差し込み語として書いてよいキー（data/events.yaml のヘッダと対応）。
    /// 大会名の差し込み語（<c>{koshien}</c> など）は <see cref="DisplayNames.Keys"/> から足す（issue #1319）。
    /// </summary>
    public static readonly IReadOnlyList<string> KnownKeys = BuildKnownKeys();

    private static IReadOnlyList<string> BuildKnownKeys()
    {
        var keys = new List<string>
        {
            "player", "school", "school_full", "manager", "count", "injury", "weeks", "other",
            // 合宿の説明（issue #1482）。費用[万円]・期間[週]・経験値の倍率。合宿のイベントだけが渡す。
            "camp_cost", "camp_weeks", "camp_mult",
            // 監督成長イベント（issue #1483）。伸びた指導力の分野 {area}・その分野で学んだこと {lesson}・
            // 名将の学校名 {rival}・講習会の費用[万円] {seminar_cost}・上がる量 {seminar_boost}。
            "area", "lesson", "rival", "seminar_cost", "seminar_boost",
            // 大敗からの学び（issue #3571）。どの試合か {loss_game}・記録から作った報告 {loss_fact1}{loss_fact2}・選手の一言 {loss_voice}。
            // 言えることが無い語は空で渡り、その行は出ない。mgr_big_loss_* だけが渡す。
            "loss_game", "loss_fact1", "loss_fact2", "loss_voice",
            // 名伯楽が付く年数 {mentor_years}（issue #1679）。mgr_mentor だけが渡す。
            "mentor_years",
            // ドラフトの場面（issue #1731）。指名された者の名前（順位順）{drafted}・指名されなかった者の名前 {missed}。draft_scene_* だけが渡す。
            "drafted", "missed",
            // 今日のMVP（issue #1745）。活躍の一文 {mvp_deed}（「4打数3安打、2打点」など）。postgame_mvp だけが渡す。
            "mvp_deed",
            // 秋の地区大会の名（issue #1846）。「関東」「近畿」など。regional_qualified / regional_playoff / jingu_qualified だけが渡す。
            "region",
            // 地区予選の季節（issue #2362）。「春季」「秋季」。district_league_qualified / district_qualified だけが渡す。
            "season",
            // 3年契約の夏の目標（issue #3638）。「ベスト16」など。contract_talk_* だけが渡す。
            "contract_target",
        };
        foreach (var (k, _) in DisplayNames.Keys) keys.Add(k);
        return keys;
    }

    /// <summary>
    /// 差し込み語を置換する。<paramref name="values"/> に無いキーは大会名の表（<see cref="DisplayNames.Current"/>）を引き、
    /// それにも無ければ <c>{key}</c> のまま残す。
    /// </summary>
    public static string Apply(string text, IReadOnlyDictionary<string, string>? values)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('{') < 0) return text;

        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '{') { sb.Append(text[i]); continue; }
            var close = text.IndexOf('}', i + 1);
            if (close < 0) { sb.Append(text, i, text.Length - i); break; }

            var key = text.Substring(i + 1, close - i - 1);
            if (values != null && values.TryGetValue(key, out var v)) sb.Append(v);
            else if (DisplayNames.Current.TryGet(key, out var name)) sb.Append(name);
            else sb.Append(text, i, close - i + 1);
            i = close;
        }
        return sb.ToString();
    }

    /// <summary>文中の差し込み語を列挙する（データ検査用）。</summary>
    public static IReadOnlyList<string> KeysIn(string text)
    {
        var keys = new List<string>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '{') continue;
            var close = text.IndexOf('}', i + 1);
            if (close < 0) break;
            keys.Add(text.Substring(i + 1, close - i - 1));
            i = close;
        }
        return keys;
    }
}
