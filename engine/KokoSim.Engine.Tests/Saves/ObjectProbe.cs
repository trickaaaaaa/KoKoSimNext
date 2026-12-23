using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>
/// 項目の載せ忘れを見つける部品（issue #2610）。セーブ・複製・再生データの見張りが、項目を手で並べた一覧だと、
/// 足した項目を一覧へ足し忘れたときも緑のままになる。ここでは型から項目を引き、中身を全部文字へ落として比べる。
/// </summary>
internal static class ObjectProbe
{
    private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>書き込める公開プロパティ（init も含む）。</summary>
    public static IReadOnlyList<PropertyInfo> Writable(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && p.SetMethod is { IsPublic: true }).ToList();

    /// <summary>
    /// 中身を「場所 = 値」の行へ落とす。フィールドを（非公開も）たどるので、公開の口が無い状態の違いも出る。
    /// 辞書と集合は順序に依存しない形へ並べる。
    /// </summary>
    public static SortedDictionary<string, string> Dump(object? root)
    {
        var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Walk("", root, lines, new HashSet<object>(ReferenceEqualityComparer.Instance));
        return lines;
    }

    /// <summary>2つの中身の違い（場所と両方の値）。空＝同じ。</summary>
    public static List<string> Diff(object? expected, object? actual, Func<string, bool>? ignore = null)
    {
        var a = Dump(expected);
        var b = Dump(actual);
        return a.Keys.Union(b.Keys).Where(k => ignore is null || !ignore(k))
            .Where(k => !a.TryGetValue(k, out var x) || !b.TryGetValue(k, out var y) || x != y)
            .Select(k => $"{k}: {(a.TryGetValue(k, out var x) ? x : "(なし)")} → {(b.TryGetValue(k, out var y) ? y : "(なし)")}")
            .ToList();
    }

    private static void Walk(string path, object? o, SortedDictionary<string, string> lines, HashSet<object> above)
    {
        if (o is null) { lines[path] = "null"; return; }
        var t = o.GetType();
        if (Leaf(o) is { } text) { lines[path] = text; return; }
        if (o is Delegate) { lines[path] = "(delegate)"; return; }
        if (!t.IsValueType && !above.Add(o)) { lines[path] = "(循環)"; return; }
        try
        {
            if (o is IDictionary dict)
            {
                lines[path + ".Count"] = dict.Count.ToString(CultureInfo.InvariantCulture);
                foreach (DictionaryEntry e in dict) Walk($"{path}[{KeyText(e.Key)}]", e.Value, lines, above);
                return;
            }
            if (IsSet(t))
            {
                var items = ((IEnumerable)o).Cast<object?>().Select(KeyText).OrderBy(x => x, StringComparer.Ordinal);
                lines[path] = "{" + string.Join(",", items) + "}";
                return;
            }
            if (o is IEnumerable seq && (t.IsArray || t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true))
            {
                var i = 0;
                foreach (var x in seq) Walk($"{path}[{i++}]", x, lines, above);
                lines[path + ".Count"] = i.ToString(CultureInfo.InvariantCulture);
                return;
            }
            for (var cur = t; cur is not null && cur != typeof(object) && cur != typeof(ValueType); cur = cur.BaseType)
                foreach (var f in cur.GetFields(InstanceFields))
                    Walk(path + "." + Clean(f.Name), f.GetValue(o), lines, above);
        }
        finally { if (!t.IsValueType) above.Remove(o); }
    }

    private static string? Leaf(object o) => o switch
    {
        string s => "\"" + s + "\"",
        double d => (d == 0.0 ? 0.0 : d).ToString("R", CultureInfo.InvariantCulture),   // −0 と 0 は同じ扱い
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        Enum e => e.ToString(),
        IFormattable v when o.GetType().IsPrimitive || o is decimal => v.ToString(null, CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        Type t => t.FullName!,
        _ => null,
    };

    // 鍵がレコードや選手のこともある＝中身を1行にして鍵にする
    private static string KeyText(object? k)
        => k is null ? "null" : Leaf(k) ?? string.Join(";", Dump(k).Select(x => x.Key + "=" + x.Value));

    private static bool IsSet(Type t)
        => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISet<>));

    private static string Clean(string field)
        => field.StartsWith("<", StringComparison.Ordinal) ? field[1..field.IndexOf('>')] : field;

    /// <summary>
    /// いまの値と違う値を作る。単純な型はここで作り、型ごとの値が要るもの（レコード・台帳など）は
    /// <paramref name="byType"/> から引く。作れない型は例外＝足した人が値を用意するまで赤になる。
    /// </summary>
    public static object Different(Type type, object? current, IReadOnlyDictionary<Type, object> byType)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (byType.TryGetValue(t, out var given)) return given;
        if (t == typeof(string)) return current + "x";
        if (t == typeof(bool)) return !(bool)(current ?? false);
        if (t == typeof(int)) return (int)(current ?? 0) + 7;
        if (t == typeof(ulong)) return (ulong)(current ?? 0UL) + 7UL;
        if (t == typeof(double)) return (double)(current ?? 0.0) + 1.25;
        if (t.IsEnum) return Enum.GetValues(t).Cast<object>().Last(v => !v.Equals(current));
        if (t == typeof(List<int>)) return new List<int> { 3, 1, 2 };
        if (t == typeof(List<double>)) return new List<double> { 1.5, -2.25 };
        if (t == typeof(List<string>)) return new List<string> { "あ", "い" };
        if (t == typeof(Dictionary<int, int>)) return new Dictionary<int, int> { [5] = 9, [2] = 4 };
        throw new InvalidOperationException($"{t} の「既定と違う値」の作り方が無い。byType に足す");
    }
}
