using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using KokoSim.Config;

namespace KokoSim.Balance.Calibration;

/// <summary>
/// YAML の係数のパスから、同じ値を持つ C# 既定（<c>public double X { get; init; } = 値;</c>）の場所を探す（issue #2069 の --apply）。
///
/// <para>やり方は <c>CoefficientsYamlValuesReachModelTests</c>（issue #1212）と同じ目印の値: YAML のその葉だけを目印の値へ
/// 書き換えて読み、係数束の中で目印が現れたプロパティ（型と名前）を拾う。次に engine/ の C# から、その型を宣言する
/// ファイルの中の同名プロパティの初期値の行を探す。見つかった行がちょうど1つなら書き換えられる。
/// DTO で名前が変わる係数（control_to_sigma.intercept_cm → ControlSigmaInterceptCm）も、名前の推測に頼らず当たる。</para>
/// </summary>
public static class CSharpDefaultLocator
{
    /// <summary>目印の値（2進で正確に表せる値）。</summary>
    private const double Sentinel = 987654.125;

    public sealed record Location(string File, int Line, string TypeName, string PropertyName, string Literal);

    public sealed record Lookup(Location? Found, string? Problem);

    public static Lookup Find(string coefficientsYaml, string path, string engineSourceRoot)
    {
        IReadOnlyList<(Type Type, string Property)> owners;
        try
        {
            var marked = YamlScalarPatcher.Write(coefficientsYaml, path, Sentinel.ToString("R", CultureInfo.InvariantCulture));
            var bundle = CoefficientsLoader.Parse(marked);
            owners = OwnersOf(bundle);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return new Lookup(null, $"目印の値で読み込めない（{e.GetType().Name}: {e.Message}）");
        }
        if (owners.Count == 0) return new Lookup(null, "YAML の値が係数束のどこにも届かない");
        var distinct = owners.Select(o => (o.Type.Name, o.Property)).Distinct().ToList();
        if (distinct.Count > 1)
            return new Lookup(null, "値が複数のプロパティに入る: " + string.Join(", ", distinct.Select(d => $"{d.Name}.{d.Property}")));

        var (typeName, prop) = distinct[0];
        var decl = new Regex($@"\b(class|record|struct)\s+{Regex.Escape(typeName)}\b");
        var propLine = new Regex($@"\b{Regex.Escape(prop)}\s*\{{\s*get;\s*(init|set);\s*\}}\s*=\s*(?<lit>-?[0-9][0-9_]*(\.[0-9_]+)?([eE][-+]?[0-9]+)?[dDfF]?)\s*;");
        var hits = new List<Location>();
        foreach (var file in Directory.EnumerateFiles(engineSourceRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(file);
            if (!decl.IsMatch(text)) continue;
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var m = propLine.Match(lines[i]);
                if (m.Success) hits.Add(new Location(file, i + 1, typeName, prop, m.Groups["lit"].Value));
            }
        }
        return hits.Count switch
        {
            1 => new Lookup(hits[0], null),
            0 => new Lookup(null, $"{typeName}.{prop} の初期値の行（= 数値リテラル;）が見つからない"),
            _ => new Lookup(null, $"{typeName}.{prop} の候補が {hits.Count} 行: "
                + string.Join(", ", hits.Select(h => $"{h.File}:{h.Line}"))),
        };
    }

    /// <summary>見つけた行のリテラルを書き換える。型が float なら f を付ける。整数リテラルだった double には .0 を付けない書式を避ける。</summary>
    public static void Rewrite(Location loc, string formatted)
    {
        var lines = File.ReadAllText(loc.File).Split('\n');
        var line = lines[loc.Line - 1];
        var idx = line.IndexOf(loc.Literal, line.IndexOf(loc.PropertyName, StringComparison.Ordinal), StringComparison.Ordinal);
        if (idx < 0) throw new InvalidOperationException($"{loc.File}:{loc.Line} の書き換え位置が見つからない");
        var suffix = loc.Literal.Length > 0 && char.IsLetter(loc.Literal[^1]) ? loc.Literal[^1].ToString() : "";
        var lit = formatted.Contains('.') || suffix.Length > 0 ? formatted : formatted + ".0";
        lines[loc.Line - 1] = line[..idx] + lit + suffix + line[(idx + loc.Literal.Length)..];
        File.WriteAllText(loc.File, string.Join("\n", lines));
    }

    private static List<(Type, string)> OwnersOf(object root)
    {
        var acc = new List<(Type, string)>();
        Walk(root, acc, new HashSet<object>(ReferenceEqualityComparer.Instance), 0);
        return acc;
    }

    private static void Walk(object? o, List<(Type, string)> acc, HashSet<object> visited, int depth)
    {
        if (o is null || depth > 8) return;
        var t = o.GetType();
        if (t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal)) return;
        if (!(t.Namespace?.StartsWith("KokoSim", StringComparison.Ordinal) ?? false)) return;
        if (!t.IsValueType && !visited.Add(o)) return;
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0 || !p.CanRead) continue;
            object? v;
            try { v = p.GetValue(o); } catch { continue; }
            if (v is double d && d == Sentinel) acc.Add((p.DeclaringType ?? t, p.Name));
            else if (v is float f && Math.Abs(f - Sentinel) < 0.5) acc.Add((p.DeclaringType ?? t, p.Name));
            else Walk(v, acc, visited, depth + 1);
        }
    }
}
