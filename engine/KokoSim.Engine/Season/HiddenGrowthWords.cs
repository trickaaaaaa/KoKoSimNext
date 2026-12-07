using System.Collections.Generic;

namespace KokoSim.Engine.Season;

/// <summary>語彙の種類（data/hidden-growth-words.yaml の置き場の末尾）。</summary>
public enum HiddenWordLine
{
    FeedSmall,    // 「少し」の通知フィードの1行
    ResultBig,    // 「はっきり」の通知フィードの1行＝ノベルの最終行の結果行
    PhraseSmall,  // 覚醒・大舞台の結果行に並べる言い切り（少し・主語なし）
    PhraseBig,    // 同（はっきり）
}

/// <summary>
/// 見えない能力の伸びの言葉（data/hidden-growth-words.yaml・issue #2068）。言葉は <see cref="HiddenGrowthWordModel.KeyOf"/> と
/// <see cref="HiddenWordLine"/> で引く。文は <c>{player}</c> を含みうる。データ駆動（不変条件#4）。
/// </summary>
public sealed class HiddenGrowthWords
{
    private readonly IReadOnlyDictionary<string, string> _lines;

    public HiddenGrowthWords(IReadOnlyDictionary<string, string> lines) => _lines = lines;

    /// <summary>YAML に書かれた置き場の名前（網羅テスト用）。</summary>
    public IEnumerable<string> Keys => _lines.Keys;

    public static string KeyOf(HiddenGrowthKind kind, HiddenWordLine line) => HiddenGrowthWordModel.KeyOf(kind) + "." + line switch
    {
        HiddenWordLine.FeedSmall => "feed_small",
        HiddenWordLine.ResultBig => "result_big",
        HiddenWordLine.PhraseSmall => "phrase_small",
        _ => "phrase_big",
    };

    /// <summary>文。置き場が無ければ空文字（YAML を読めなかったときは画面に何も出さず、進行は止めない）。</summary>
    public string Line(HiddenGrowthKind kind, HiddenWordLine line)
        => _lines.TryGetValue(KeyOf(kind, line), out var s) ? s : "";

    public static HiddenGrowthWords Empty { get; } = new(new Dictionary<string, string>());
}

/// <summary>
/// data/hidden-growth-words.yaml の純パーサ（IO・依存なし＝不変条件#3）。構文は <see cref="ScoutBlurbPhrasesParser"/> と同じ部分集合
/// （置き場ごとに <c>- "文"</c> が1行。複数あれば最初の1本）。
/// </summary>
public static class HiddenGrowthWordsParser
{
    public static HiddenGrowthWords Parse(string yaml)
    {
        var lines = new Dictionary<string, string>();
        string? key = null;
        foreach (var raw in yaml.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.StartsWith("- "))
            {
                if (key != null && !lines.ContainsKey(key)) lines[key] = Unquote(line.Substring(2).Trim());
                continue;
            }
            if (line.EndsWith(":"))
            {
                var k = line.Substring(0, line.Length - 1).Trim();
                key = k == "words" ? null : k;
            }
        }
        return new HiddenGrowthWords(lines);
    }

    private static string Unquote(string s)
        => s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"' ? s.Substring(1, s.Length - 2) : s;
}
