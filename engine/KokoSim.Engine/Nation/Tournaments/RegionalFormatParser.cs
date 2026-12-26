using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// data/pref-formats/regional-tournaments.yaml を読む純パーサ（IO・YamlDotNet依存なし＝不変条件#3）。
/// Unity は KokoSim.Config（YamlDotNet）を持たないため、Resources の同じ YAML（DataFiles）をこれで読み、
/// Balance/CLI/テストが使う <see cref="KokoSim.Config"/> の完全ロードと**同じ値**（<see cref="RegionalFormatSet"/>）
/// を返す（<see cref="PrefFormatDistrictParser"/> と同型。正典は data/ のまま＝不変条件#4）。
///
/// <para>見る構造は3階層のみ: <c>regions:</c> 配下の各 <c>- region: xxx</c> ブロック、その中の
/// スカラーキー（<c>single_prefecture</c>/<c>host_prefecture_bonus</c>/<c>champion_to_jingu</c>）と
/// インラインマップ（<c>{ k: v, ... }</c>）、および <c>biennial_rotation:</c> 直下の
/// <c>odd_year:</c>/<c>even_year:</c>（インラインマップ）、および <c>playoff:</c> 直下の
/// <c>from_year:</c>/<c>candidate_rank:</c>/<c>berths_per_pref:</c>（出場校決定戦）。<c>notes:</c> は読み捨てる。</para>
/// </summary>
public static class RegionalFormatParser
{
    public static RegionalFormatSet Parse(string yaml)
    {
        var regions = new List<RegionalFormat>();

        string? region = null;
        var singlePrefecture = false;
        var hostPrefectureBonus = false;
        var hostBonusBerths = 1;
        var championToJingu = true;
        var fixedBerths = new Dictionary<string, int>();
        var berthsPerPref = new Dictionary<string, int>();
        Dictionary<string, int>? oddYear = null;
        Dictionary<string, int>? evenYear = null;
        var hostByYear = new Dictionary<int, string>();
        var hostRotation = new List<string>();
        int? playoffFromYear = null;
        var playoffBerths = new Dictionary<string, int>();
        var playoffRank = 3;
        RegionalDrawRule draw = RegionalDrawRule.Default;
        var inDraw = false;
        var drawIndent = -1;

        var regionIndent = -1;   // "- region:" の後続キー（berths_per_pref 等）の字下げ段
        var inBiennial = false;
        var biennialIndent = -1; // odd_year/even_year の字下げ段
        var inNotes = false;
        var inPlayoff = false;
        var playoffIndent = -1;

        void CloseRegion()
        {
            if (region == null) return;
            regions.Add(new RegionalFormat
            {
                Region = region,
                SinglePrefecture = singlePrefecture,
                HostPrefectureBonus = hostPrefectureBonus,
                HostBonusBerths = hostBonusBerths,
                ChampionToJingu = championToJingu,
                FixedBerths = fixedBerths,
                BerthsPerPref = berthsPerPref,
                OddYearBerths = oddYear,
                EvenYearBerths = evenYear,
                HostByYear = hostByYear,
                HostRotation = hostRotation,
                Playoff = playoffFromYear is { } fy
                    ? new RegionalPlayoffRule { FromYear = fy, BerthsPerPref = playoffBerths, CandidateRank = playoffRank }
                    : null,
                Draw = draw,
            });
            region = null;
            draw = RegionalDrawRule.Default;
            inDraw = false;
            singlePrefecture = false;
            hostPrefectureBonus = false;
            hostBonusBerths = 1;
            championToJingu = true;
            fixedBerths = new Dictionary<string, int>();
            berthsPerPref = new Dictionary<string, int>();
            oddYear = null;
            evenYear = null;
            hostByYear = new Dictionary<int, string>();
            hostRotation = new List<string>();
            playoffFromYear = null;
            playoffBerths = new Dictionary<string, int>();
            playoffRank = 3;
            inBiennial = false;
            inNotes = false;
            inPlayoff = false;
        }

        foreach (var raw in yaml.Replace("\r\n", "\n").Split('\n'))
        {
            var line = StripComment(raw);
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            var indent = LeadingSpaces(line);

            if (indent == 0) { continue; } // "regions:" 自身。何もしない。

            // 新しいリージョンブロックの開始。
            if (trimmed.StartsWith("- region:"))
            {
                CloseRegion();
                regionIndent = indent + 2; // "- " のぶんだけ内側がリージョン自身のキー段
                var (_, regionName) = Split(trimmed.Substring(1).Trim());
                region = regionName;
                continue;
            }
            if (region == null) continue; // リージョン開始前のゴミ行は無視

            if (indent < regionIndent) { CloseRegion(); continue; }

            if (inBiennial)
            {
                if (indent >= biennialIndent)
                {
                    var (bk, bv) = Split(trimmed);
                    if (bk == "odd_year") oddYear = ParseInlineIntMap(bv);
                    else if (bk == "even_year") evenYear = ParseInlineIntMap(bv);
                    continue;
                }
                inBiennial = false; // 段が戻った＝biennial_rotation ブロック終了
            }
            if (inPlayoff)
            {
                if (indent >= playoffIndent)
                {
                    var (pk, pv) = Split(trimmed);
                    if (pk == "from_year" && int.TryParse(pv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fromYear)) playoffFromYear = fromYear;
                    else if (pk == "candidate_rank" && int.TryParse(pv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rank)) playoffRank = rank;
                    else if (pk == "berths_per_pref") playoffBerths = ParseInlineIntMap(pv);
                    continue;
                }
                inPlayoff = false; // 段が戻った＝playoff ブロック終了
            }
            if (inDraw)
            {
                if (indent >= drawIndent)
                {
                    var (dk, dv) = Split(trimmed);
                    draw = dk switch
                    {
                        "champions_seeded" => draw with { ChampionsSeeded = dv == "true" },
                        "host_champion_seeded" => draw with { HostChampionSeeded = dv == "true" },
                        "avoid_same_pref_first_match" => draw with { AvoidSamePrefFirstMatch = dv == "true" },
                        "avoid_champions_first_match" => draw with { AvoidChampionsFirstMatch = dv == "true" },
                        "separate" => draw with { Separations = ParseSeparations(dv) },
                        _ => draw,
                    };
                    continue;
                }
                inDraw = false; // 段が戻った＝draw ブロック終了
            }
            if (inNotes)
            {
                if (indent > regionIndent) continue; // notes: の箇条書き行
                inNotes = false;
            }
            if (indent != regionIndent) continue; // 想定外の深い段（あれば読み捨てる）

            var (k, v) = Split(trimmed);
            if (k == null) continue;
            switch (k)
            {
                case "single_prefecture": singlePrefecture = v == "true"; break;
                case "host_prefecture_bonus": hostPrefectureBonus = v == "true"; break;
                case "host_bonus_berths": hostBonusBerths = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                case "champion_to_jingu": championToJingu = v == "true"; break;
                case "fixed": fixedBerths = ParseInlineIntMap(v); break;
                case "berths_per_pref": berthsPerPref = ParseInlineIntMap(v); break;
                case "host_by_year": hostByYear = ParseInlineYearMap(v); break;
                case "host_rotation": hostRotation = ParseInlineList(v); break;
                case "biennial_rotation": inBiennial = true; biennialIndent = regionIndent + 2; break;
                case "playoff": inPlayoff = true; playoffIndent = regionIndent + 2; break;
                case "draw": inDraw = true; drawIndent = regionIndent + 2; break;
                case "notes": inNotes = true; break;
            }
        }
        CloseRegion();

        return new RegionalFormatSet(regions);
    }

    /// <summary>
    /// 同じ県を離す回戦（<c>separate: [1-2:final, 1-3:semifinal, same:final:except_host]</c>・issue #2332）。
    /// 「順位-順位」または same（同じ県のどの学校どうしでも）、回戦は final（決勝まで当たらない）／semifinal（準決勝まで）、
    /// 末尾の except_host は開催県に当てない。読めない項目は飛ばす。
    /// </summary>
    public static IReadOnlyList<RegionalSeparation> ParseSeparations(string value)
    {
        var list = new List<RegionalSeparation>();
        var t = value.Trim();
        if (t.Length < 2 || t[0] != '[' || t[t.Length - 1] != ']') return list;
        foreach (var item in t.Substring(1, t.Length - 2).Split(','))
        {
            var parts = item.Trim().Trim('"', '\'').Split(':');
            if (parts.Length < 2) continue;
            int a = 0, b = 0;
            if (parts[0] != "same")
            {
                var r = parts[0].Split('-');
                if (r.Length != 2 || !int.TryParse(r[0], out a) || !int.TryParse(r[1], out b)) continue;
            }
            var level = parts[1] switch { "final" => 1, "semifinal" => 2, _ => 0 };
            if (level == 0) continue;
            list.Add(new RegionalSeparation(a, b, level, parts.Length >= 3 && parts[2] == "except_host"));
        }
        return list;
    }

    /// <summary>インラインマップ <c>{ aomori: 3, iwate: 3 }</c> → 県名(ローマ字)→枠数。</summary>
    private static Dictionary<string, int> ParseInlineIntMap(string value)
    {
        var map = new Dictionary<string, int>();
        foreach (var (k, v) in SplitInlineMap(value))
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) map[k] = n;
        return map;
    }

    /// <summary>インラインリスト <c>[ yamanashi, tochigi ]</c> → 県名(ローマ字)の並び。</summary>
    private static List<string> ParseInlineList(string value)
    {
        var t = value.Trim();
        if (t.StartsWith("[")) t = t.Substring(1);
        if (t.EndsWith("]")) t = t.Substring(0, t.Length - 1);
        return t.Split(',').Select(x => x.Trim().Trim('"', '\'')).Where(x => x.Length > 0).ToList();
    }

    /// <summary>インラインマップ <c>{ 2025: iwate, 2026: gunma }</c> → 年→県名(ローマ字)。</summary>
    private static Dictionary<int, string> ParseInlineYearMap(string value)
    {
        var map = new Dictionary<int, string>();
        foreach (var (k, v) in SplitInlineMap(value))
            if (int.TryParse(k, NumberStyles.Integer, CultureInfo.InvariantCulture, out var year)) map[year] = v;
        return map;
    }

    private static IEnumerable<(string Key, string Value)> SplitInlineMap(string value)
    {
        var inner = value.Trim();
        if (inner.StartsWith("{")) inner = inner.Substring(1);
        if (inner.EndsWith("}")) inner = inner.Substring(0, inner.Length - 1);
        if (inner.Trim().Length == 0) yield break;

        foreach (var entry in inner.Split(','))
        {
            var (k, v) = Split(entry.Trim());
            if (k != null) yield return (k, v);
        }
    }

    private static string StripComment(string line)
    {
        var i = line.IndexOf('#');
        return i < 0 ? line : line.Substring(0, i);
    }

    private static (string? Key, string Value) Split(string trimmed)
    {
        var colon = trimmed.IndexOf(':');
        if (colon < 0) return (null, "");
        return (trimmed.Substring(0, colon).Trim(), trimmed.Substring(colon + 1).Trim());
    }

    private static int LeadingSpaces(string line)
    {
        var n = 0;
        while (n < line.Length && line[n] == ' ') n++;
        return n;
    }
}
