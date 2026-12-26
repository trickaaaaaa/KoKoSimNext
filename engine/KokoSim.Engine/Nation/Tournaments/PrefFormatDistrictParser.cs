using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// data/pref-formats/&lt;県&gt;.yaml から**県内地区の情報**（地区数・名前・重み・進出校数・推薦・春の規則）を抜く純パーサ（IO・依存なし＝不変条件#3）。
/// 実ゲームが県別 YAML を読む唯一の入口。新設校スタート（issue #585）の地区選択などが要る値だけを返し、
/// 大会フォーマット全体（<see cref="PrefFormat"/>）を Unity 側で組む必要はない。
///
/// 正典は <c>data/pref-formats/</c> のまま（不変条件#4）。Balance/CLI は Config 層の完全ロードを、
/// Unity は Resources の同じ YAML（DataFiles）をこのパーサで読む＝**同じファイルの同じ値**を見る。
/// <see cref="DistrictPlan.Build"/> が完全ロードから作る「県Id→地区数」と同じ意味の値を返す。
///
/// 見るのは次のキー（これ以外は読まない）:
///   - 先頭の <c>pref: kanagawa</c>（ローマ字県名）
///   - 先頭の <c>districts:</c>（地区の実名）・<c>district_weights:</c>（地区の学校数の重み）
///   - 地区予選のステージの <c>advance_total:</c>（県の進出校数の合計。地区の学校数で按分。issue #1819）
///   - 先頭の <c>spring:</c> 配下の <c>advance_total:</c>・<c>exempt_autumn_top:</c>（春の地区予選）
///   - <c>district_assignment: geographic</c>（地理固定割でなければ地区は無い＝0）
///   - <c>stages:</c> の中で <c>type: group_split</c> かつ <c>grouping: geographic</c> のステージの <c>groups: N</c>
///   - 同ステージの <c>advance_per_group: N</c>（各地区から県大会へ進む校数。null/無し＝1。issue #688）
///   - 先頭の <c>seed_exemption: true</c>（夏の代表校を県大会へ推薦するか。issue #688）
///   - 同ステージの <c>child:</c> 配下の <c>type: round_robin</c>＋<c>teams_per_group: N</c>＋<c>advance: N</c>
///     （地区の中を N 校ブロックのリーグ戦にする県・ブロックごとの進出数。issue #772）
/// ステージ自身のキーと <c>child:</c> 配下のキーは字下げ段で区別する（取り違えない）。
/// </summary>
public static class PrefFormatDistrictParser
{
    /// <summary>秋季地区予選の規則（県内地区数・各地区の進出校数・夏代表の推薦）。地区が無い県は Districts=0。</summary>
    /// <para><see cref="Names"/> は YAML の <c>districts:</c>（地区の実名・地区Id順）。数が <see cref="Districts"/> と
    /// 食い違う県は名前を持たない扱い（空）＝表示側は番号で出す（issue #725）。</para>
    public sealed record AutumnDistrictRule(string Pref, int Districts, int AdvancePerDistrict, bool SeedExemption,
        IReadOnlyList<string>? Names = null, int TeamsPerBlock = 0, int AdvancePerBlock = 0,
        IReadOnlyList<double>? Weights = null, int? AdvanceTotal = null, SpringDistrictRule? Spring = null)
    {
        /// <summary>春の地区予選の地区数（issue #1819）。春の定義が無い県は0。秋に地区予選が無い県（岐阜・三重・京都）は
        /// <c>districts:</c> の数。</summary>
        public int SpringDistricts => Spring is null ? 0 : Districts > 0 ? Districts : Names?.Count ?? 0;

        /// <summary>学校に付ける地区の数（秋か春のどちらかで地区予選がある県）。0＝地区を持たない。</summary>
        public int PlanDistricts => Districts > 0 ? Districts : SpringDistricts;

        /// <summary>
        /// 春の地区 <paramref name="districtId"/> から春季県大会へ進む校数。春の合計があれば地区の学校数で按分し、
        /// 無ければ秋と同じ数（<see cref="AdvanceOf"/>）。
        /// </summary>
        public int SpringAdvanceOf(int districtId, IReadOnlyList<int> districtSizes)
        {
            if (Spring?.AdvanceTotal is not { } total) return AdvanceOf(districtId, districtSizes);
            var alloc = DistrictAdvance.Allocate(total, districtSizes);
            return districtId >= 0 && districtId < alloc.Length ? alloc[districtId] : 0;
        }

        /// <summary>
        /// 地区 <paramref name="districtId"/> から県大会へ進む校数。<see cref="AdvanceTotal"/> があれば地区の学校数
        /// <paramref name="districtSizes"/>（地区Id順）で按分し（<see cref="DistrictAdvance.Allocate"/>）、無ければ
        /// <see cref="AdvancePerDistrict"/>（issue #1819）。
        /// </summary>
        public int AdvanceOf(int districtId, IReadOnlyList<int> districtSizes)
        {
            if (AdvanceTotal is not { } total) return AdvancePerDistrict;
            var alloc = DistrictAdvance.Allocate(total, districtSizes);
            return districtId >= 0 && districtId < alloc.Length ? alloc[districtId] : 0;
        }

        /// <summary>地区予選が「地区の中のブロックごとのリーグ戦」か（神奈川・issue #772）。偽＝地区ごとの1トーナメント。</summary>
        public bool IsBlockLeague => TeamsPerBlock >= 2;

        /// <summary>地区Id の実名。名前を持たない県・範囲外は null。</summary>
        public string? NameOf(int districtId)
            => Names != null && Names.Count == PlanDistricts && districtId >= 0 && districtId < Names.Count
                ? Names[districtId]
                : null;
    }

    /// <summary>
    /// 春の地区予選の規則（YAML の <c>spring:</c>・issue #1819）。地区は秋と同じ割り方（秋に地区予選が無い県は
    /// <c>districts:</c>）。<see cref="AdvanceTotal"/> が無ければ秋と同じ進出数。<see cref="ExemptAutumnTop"/> は
    /// 前年秋の県大会の上位何校が地区予選を免除されて春季県大会から出るか（0＝免除なし）。
    /// </summary>
    public sealed record SpringDistrictRule(int? AdvanceTotal, int ExemptAutumnTop);

    /// <summary>1県ぶんの YAML から (ローマ字県名, 学校に付ける地区数) を返す。地区が無い県は0。</summary>
    public static (string Pref, int Districts) Parse(string yaml)
    {
        var r = ParseRule(yaml);
        return (r.Pref, r.PlanDistricts);
    }

    /// <summary>1県ぶんの YAML から秋季地区予選の規則を返す（地区が無い県は Districts=0・Advance=1・Seed=false）。</summary>
    public static AutumnDistrictRule ParseRule(string yaml)
    {
        string pref = "";
        var names = new List<string>();
        var weights = new List<double>();
        var geographic = false;
        var seedExemption = false;
        var foundAdvance = 1;
        int? stageAdvance = null;
        int? stageAdvanceTotal = null, foundAdvanceTotal = null;
        // spring: 配下（issue #1819）。キーが1つも無くても「spring:」があれば春の地区予選がある。
        var inSpring = false;
        var hasSpring = false;
        int? springAdvanceTotal = null;
        var springExemptTop = 0;

        // stages: 配下のステージ1件ぶんの状態。ステージの区切り（"- " 始まり）で確定・リセットする。
        var inStages = false;
        var stageIndent = -1;
        // stages: 直下のリスト項目（"- "）の字下げ。これと同じ段の "-" だけがステージの始まりで、
        // 入れ子のリストの "-" はステージを閉じない。
        var stageItemIndent = -1;
        string? stageType = null, stageGrouping = null;
        int? stageGroups = null;
        var found = 0;
        // child: 配下（ステージより深い段）。ブロックのリーグ戦の県だけが使う（issue #772）。
        var inChild = false;
        string? childType = null;
        int? childTeams = null, childAdvance = null;
        var foundTeamsPerBlock = 0;
        var foundAdvancePerBlock = 0;

        void CloseStage()
        {
            if (stageGrouping is not null && stageGrouping is not ("geographic" or "draw"))
                throw new System.IO.InvalidDataException($"{pref}: 未知の grouping: '{stageGrouping}'（geographic／draw）");
            if (stageType == "group_split" && stageGrouping is null)
                throw new System.IO.InvalidDataException($"{pref}: group_split には grouping が要る（geographic／draw）");
            if (found == 0 && stageType == "group_split" && stageGrouping == "geographic" && stageGroups is { } g)
            {
                found = g;
                foundAdvance = System.Math.Max(1, stageAdvance ?? 1);
                foundAdvanceTotal = stageAdvanceTotal;
                if (childType == "round_robin" && childTeams is { } t && t >= 2)
                {
                    foundTeamsPerBlock = t;
                    foundAdvancePerBlock = System.Math.Max(1, childAdvance ?? stageAdvance ?? 1);
                }
            }
            stageType = null; stageGrouping = null; stageGroups = null; stageAdvance = null; stageAdvanceTotal = null;
            inChild = false; childType = null; childTeams = null; childAdvance = null;
        }

        foreach (var raw in yaml.Replace("\r\n", "\n").Split('\n'))
        {
            var line = StripComment(raw);
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;

            var indent = LeadingSpaces(line);

            if (indent == 0)
            {
                CloseStage();
                inStages = false;
                inSpring = false;
                stageIndent = -1;
                stageItemIndent = -1;
                var (k0, v0) = Split(trimmed);
                if (k0 == null) continue;
                if (k0 == "pref") pref = v0;
                else if (k0 == "districts") names = ParseInlineList(v0);
                else if (k0 == "district_weights")
                    weights = ParseInlineList(v0)
                        .Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN)
                        .ToList();
                else if (k0 == "district_assignment")
                {
                    if (v0 is not ("geographic" or "draw" or "none"))
                        throw new System.IO.InvalidDataException($"{pref}: 未知の district_assignment: '{v0}'（geographic／draw／none）");
                    geographic = v0 == "geographic";
                }
                else if (k0 == "seed_exemption") seedExemption = v0 == "true";
                else if (k0 == "stages") inStages = true;
                else if (k0 == "spring") { inSpring = true; hasSpring = true; }
                continue;
            }

            if (inSpring)
            {
                var (sk, sv) = Split(trimmed);
                if (sk == "advance_total"
                    && int.TryParse(sv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sat)) springAdvanceTotal = sat;
                else if (sk == "exempt_autumn_top"
                         && int.TryParse(sv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sex)) springExemptTop = sex;
                continue;
            }

            if (!inStages) continue;

            // ステージの開始（"- name: 地区予選" / "- type: knockout"）。
            if (trimmed.StartsWith("-") && (stageItemIndent < 0 || indent == stageItemIndent))
            {
                stageItemIndent = indent;
                CloseStage();
                stageIndent = indent + 2;   // "- " のぶんだけ内側がステージ自身のキー段
                trimmed = trimmed.Substring(1).Trim();
                if (trimmed.Length == 0) continue;
            }
            else if (indent > stageIndent)
            {
                // child: 配下（ステージ自身より深い段）。それ以外の入れ子（loser_bracket 等）は見ない
                if (!inChild) continue;
                var (ck, cv) = Split(trimmed);
                if (ck == "type") childType = cv;
                else if (ck == "teams_per_group"
                         && int.TryParse(cv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ct)) childTeams = ct;
                else if (ck == "advance"
                         && int.TryParse(cv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ca)) childAdvance = ca;
                continue;
            }
            else if (indent != stageIndent)
            {
                continue;   // ステージより浅い段は見ない
            }

            var (k, v) = Split(trimmed);
            if (k == null) continue;
            inChild = k == "child";
            switch (k)
            {
                case "type": stageType = v; break;
                case "grouping": stageGrouping = v; break;
                case "advance_per_group":
                    if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var adv)) stageAdvance = adv;
                    break;
                case "advance_total":
                    if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var at)) stageAdvanceTotal = at;
                    break;
                case "groups":
                    if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) stageGroups = n;
                    break;
            }
        }
        CloseStage();

        var spring = hasSpring ? new SpringDistrictRule(springAdvanceTotal, springExemptTop) : null;
        var planCount = found > 0 ? found : spring != null ? names.Count : 0;
        return geographic
            ? new AutumnDistrictRule(pref, found, foundAdvance, seedExemption, names, foundTeamsPerBlock, foundAdvancePerBlock,
                weights.Count == planCount && weights.All(w => w > 0) ? weights : null, foundAdvanceTotal, spring)
            : new AutumnDistrictRule(pref, 0, 1, false);
    }

    /// <summary>複数県ぶんの YAML テキストから「県Id → 地区数」を作る（地区0の県は載せない）。</summary>
    public static IReadOnlyDictionary<int, int> BuildPlan(IEnumerable<string> yamlTexts)
    {
        var map = new Dictionary<int, int>();
        foreach (var text in yamlTexts)
        {
            var (pref, districts) = Parse(text);
            if (districts <= 0) continue;
            var id = PrefectureNames.IdOf(pref);
            if (id >= 0) map[id] = districts;
        }
        return map;
    }

    /// <summary>複数県ぶんの YAML テキストから「県Id → 秋季地区予選の規則」を作る（地区0の県は載せない）。</summary>
    public static IReadOnlyDictionary<int, AutumnDistrictRule> BuildRules(IEnumerable<string> yamlTexts)
    {
        var map = new Dictionary<int, AutumnDistrictRule>();
        foreach (var text in yamlTexts)
        {
            var rule = ParseRule(text);
            if (rule.PlanDistricts <= 0) continue;   // 秋か春のどちらかで地区予選がある県だけ
            var id = PrefectureNames.IdOf(rule.Pref);
            if (id >= 0) map[id] = rule;
        }
        return map;
    }

    /// <summary>複数県ぶんの YAML テキストから「県Id → 地区ごとの規模比率」を作る（重みの無い・不正な県は載せない）。</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<double>> BuildWeights(IEnumerable<string> yamlTexts)
    {
        var map = new Dictionary<int, IReadOnlyList<double>>();
        foreach (var text in yamlTexts)
        {
            var rule = ParseRule(text);
            if (rule.PlanDistricts <= 0 || rule.Weights is null) continue;
            var id = PrefectureNames.IdOf(rule.Pref);
            if (id >= 0) map[id] = rule.Weights;
        }
        return map;
    }

    /// <summary>インライン配列 <c>[a, b, c]</c> を要素の並びにする（引用符は外す）。配列でなければ空。</summary>
    private static List<string> ParseInlineList(string v)
    {
        var t = v.Trim();
        if (t.Length < 2 || t[0] != '[' || t[t.Length - 1] != ']') return new List<string>();
        return t.Substring(1, t.Length - 2)
            .Split(',')
            .Select(x => x.Trim().Trim('"', '\''))
            .Where(x => x.Length > 0)
            .ToList();
    }

    // 行末コメントを落とす。引用符の中の # と、直前が空白でない # は値の一部として残す（YAML と同じ）。
    private static string StripComment(string line)
    {
        var quote = '\0';
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; }
            else if (c == '"' || c == '\'') quote = c;
            else if (c == '#' && (i == 0 || char.IsWhiteSpace(line[i - 1]))) return line.Substring(0, i);
        }
        return line;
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
