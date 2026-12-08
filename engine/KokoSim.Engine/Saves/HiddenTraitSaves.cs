using System;
using System.Collections.Generic;
using System.Globalization;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves.Json;

namespace KokoSim.Engine.Saves;

/// <summary>
/// 隠し能力（親 issue #2043）の JSON 往復。<b>能力の Id をキーにして書く＝セーブの版数を上げない</b>:
/// 定義表に行が増えても、古いセーブの選手は「その能力を持っていない」と読め、読み込み後に
/// <see cref="HiddenTraitSaveFill"/> が欠けた行だけ決定論的に埋める。定義表から消えた能力も埋めの段で捨てる。
/// ここは定義表を見ない（持っているものをそのまま往復する）。
///
/// <para>自校の選手・再生データはキー付きのオブジェクト、全国ロスター（4万人）は学校ごとに Id の並びを1回だけ書き、
/// 選手は値の配列だけを持つ（<see cref="AiRosterSaves"/>）。値は往復で1ビットも変わらない最短の表記で書く。</para>
/// </summary>
internal static class HiddenTraitSaves
{
    /// <summary>{"Id": 値, …}（Id の序数順）。</summary>
    public static JsonObject ToJson(HiddenTraits t)
    {
        var o = new JsonObject();
        foreach (var (id, v) in t.Entries) o.Add(id, Number(v));
        return o;
    }

    public static HiddenTraits FromJson(JsonObject o)
    {
        var t = HiddenTraits.Empty;
        foreach (var id in o.Keys)
            if (!o.IsNull(id)) t = t.With(id, o.Double(id));
        return t;
    }

    /// <summary>何人かぶんの Id の並び（和集合・序数順）。全国ロスターの学校ごとの見出し。</summary>
    public static IReadOnlyList<string> Header(IEnumerable<HiddenTraits> all)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var t in all)
            foreach (var (id, _) in t.Entries) set.Add(id);
        return new List<string>(set);
    }

    public static JsonArray HeaderToJson(IReadOnlyList<string> header)
    {
        var a = new JsonArray();
        foreach (var id in header) a.Add(JsonValue.Of(id));
        return a;
    }

    public static IReadOnlyList<string> HeaderFromJson(JsonArray a)
    {
        var list = new List<string>(a.Count);
        for (var i = 0; i < a.Count; i++) list.Add(a.Str(i) ?? throw new FormatException("隠し能力の見出しに文字列でない要素"));
        return list;
    }

    /// <summary>見出しの順に値を並べる（持っていない能力は null）。</summary>
    public static JsonArray ValuesToJson(HiddenTraits t, IReadOnlyList<string> header)
    {
        var a = new JsonArray();
        foreach (var id in header) a.Add(t.TryGet(id, out var v) ? Number(v) : JsonNull.Instance);
        return a;
    }

    public static HiddenTraits ValuesFromJson(JsonArray a, IReadOnlyList<string> header)
    {
        if (a.Count != header.Count)
            throw new FormatException($"隠し能力の値の数（{a.Count}）が見出し（{header.Count}）と合わない");
        // まとめて作る（1つずつ With で足すと能力の数だけ配列を作り直す・issue #2192）。
        var n = 0;
        for (var i = 0; i < header.Count; i++) if (!a.IsNull(i)) n++;
        var ids = new string[n];
        var values = new double[n];
        for (int i = 0, k = 0; i < header.Count; i++)
        {
            if (a.IsNull(i)) continue;
            ids[k] = header[i];
            values[k++] = a.Double(i);
        }
        return HiddenTraits.FromSorted(ids, values);
    }

    /// <summary>往復で同じ値に戻る最短の表記（15桁で戻らなければ17桁）。ランタイムによらず同じ文字列になる。</summary>
    private static JsonValue Number(double v)
    {
        var s = v.ToString("G15", CultureInfo.InvariantCulture);
        if (double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture) != v)
            s = v.ToString("G17", CultureInfo.InvariantCulture);
        return new JsonNumber(s);
    }
}
