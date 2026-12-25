using System.Globalization;
using System.Text.RegularExpressions;

namespace KokoSim.Balance.Calibration;

/// <summary>
/// data/coefficients.yaml の数値1つを、ドット区切りのパス（例: pitching.control_to_sigma.intercept_cm）で読み書きする（issue #2069）。
/// 行のテキストを直接書き換えるので、コメント・並び・書式はそのまま残る（YAML を読み直して書き出すとコメントが消える）。
/// ブロック形式の mapping の葉だけを扱う。シーケンスの中（"- " の下）とフロー形式（{ ... }）は対象外。
/// </summary>
public static class YamlScalarPatcher
{
    private static readonly Regex KeyLine = new(@"^(?<indent> *)(?<key>[A-Za-z0-9_]+):(?<rest>.*)$", RegexOptions.Compiled);

    private readonly record struct Hit(int Line, int ValueStart, int ValueLength, string Value);

    public static double Read(string yaml, string path)
    {
        var lines = SplitLines(yaml);
        var hit = Find(lines, path);
        if (!double.TryParse(hit.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            throw new ArgumentException($"{path} の値 '{hit.Value}' は数値でない");
        return v;
    }

    /// <summary>値を書式済みの文字列 <paramref name="formatted"/> に差し替えたテキストを返す。</summary>
    public static string Write(string yaml, string path, string formatted)
    {
        var lines = SplitLines(yaml);
        var hit = Find(lines, path);
        var line = lines[hit.Line];
        lines[hit.Line] = line[..hit.ValueStart] + formatted + line[(hit.ValueStart + hit.ValueLength)..];
        return string.Join("\n", lines);
    }

    /// <summary>行番号（1始まり）。差分の表示用。</summary>
    public static int LineNumber(string yaml, string path) => Find(SplitLines(yaml), path).Line + 1;

    private static string[] SplitLines(string yaml) => yaml.Split('\n');

    /// <summary>
    /// 末尾のキー名が <paramref name="name"/> の葉のパス（重複していれば全部）。名前だけで係数を指す道具が、
    /// 同名の節違いを区別するのに使う（issue #2996）。
    /// </summary>
    public static IReadOnlyList<string> PathsEndingWith(string yaml, string name)
    {
        var result = new List<string>();
        Scan(SplitLines(yaml), full => full.Split('.')[^1] == name, (full, _) => result.Add(full));
        return result;
    }

    private static Hit Find(string[] lines, string path)
    {
        Hit? found = null;
        Scan(lines, full => full == path, (_, hit) =>
        {
            if (found is not null) throw new ArgumentException($"{path} が YAML に2回ある");
            found = hit;
        });
        return found ?? throw new ArgumentException($"{path} が YAML に無い（ブロック形式の mapping の葉だけを扱う）");
    }

    private static void Scan(string[] lines, Func<string, bool> match, Action<string, Hit> onHit)
    {
        var stack = new List<(int Indent, string Key)>();
        int? seqIndent = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].TrimEnd('\r');
            var trimmed = raw.TrimStart(' ');
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            var indent = raw.Length - trimmed.Length;

            if (seqIndent is { } si)
            {
                if (indent > si || (indent == si && trimmed.StartsWith('-'))) continue;
                seqIndent = null;
            }
            if (trimmed.StartsWith('-'))
            {
                seqIndent = indent;
                continue;
            }

            var m = KeyLine.Match(raw);
            if (!m.Success) continue;
            while (stack.Count > 0 && stack[^1].Indent >= indent) stack.RemoveAt(stack.Count - 1);
            var key = m.Groups["key"].Value;
            var rest = m.Groups["rest"].Value;
            var restStart = m.Groups["rest"].Index;
            var valueText = StripComment(rest);
            if (valueText.Trim().Length == 0)
            {
                stack.Add((indent, key));   // 子を持つ mapping
                continue;
            }
            var full = string.Join(".", stack.Select(s => s.Key).Append(key));
            if (!match(full)) continue;
            var lead = valueText.Length - valueText.TrimStart(' ').Length;
            var value = valueText.Trim();
            onHit(full, new Hit(i, restStart + lead, value.Length, value));
        }
    }

    /// <summary>行末コメント（空白＋#）を除いた値の部分。値の先頭の空白は残す（位置の計算に使う）。</summary>
    private static string StripComment(string rest)
    {
        for (var i = 0; i < rest.Length; i++)
        {
            if (rest[i] == '#' && (i == 0 || rest[i - 1] == ' ')) return rest[..i].TrimEnd(' ');
        }
        return rest.TrimEnd(' ', '\r');
    }
}
