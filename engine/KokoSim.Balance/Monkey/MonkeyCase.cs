using System.Globalization;

namespace KokoSim.Balance.Monkey;

public enum MonkeyKind { Match, Illegal, Save, Nation }

/// <summary>
/// モンキーテストの1ケース＝「種類＋シード＋縮小の印」。このトークン1本から試合の条件・采配・突然変異まで全部を作り直せる
/// （設計書26 §2）。形式: <c>mk1:&lt;kind&gt;:&lt;seed16桁16進&gt;[:&lt;code&gt;,&lt;code&gt;...]</c>。
/// <see cref="Codes"/> は縮小（<see cref="MonkeyRunner.Shrink"/>）が「この条件を単純にしても壊れる」と確かめた単純化の印。
/// 試合の中の場面を指す設計書17の再現トークン（k1）は、レポートに別途添える。
/// </summary>
public sealed record MonkeyCase(MonkeyKind Kind, ulong Seed, IReadOnlyList<string> Codes)
{
    public const string Version = "mk1";

    public MonkeyCase(MonkeyKind kind, ulong seed) : this(kind, seed, Array.Empty<string>()) { }

    public bool Has(string code) => Codes.Contains(code);

    /// <summary>"name=value" 形式の印の値（無ければ null）。</summary>
    public string? Value(string name)
    {
        var prefix = name + "=";
        foreach (var c in Codes)
            if (c.StartsWith(prefix, StringComparison.Ordinal)) return c[prefix.Length..];
        return null;
    }

    public MonkeyCase With(string code) => this with { Codes = Codes.Append(code).ToArray() };

    public override string ToString()
    {
        var head = $"{Version}:{Kind.ToString().ToLowerInvariant()}:{Seed:x16}";
        return Codes.Count == 0 ? head : head + ":" + string.Join(",", Codes);
    }

    public static bool TryParse(string? text, out MonkeyCase result)
    {
        result = new MonkeyCase(MonkeyKind.Match, 0UL);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split(':');
        if (parts.Length is < 3 or > 4 || parts[0] != Version) return false;
        if (!Enum.TryParse<MonkeyKind>(parts[1], ignoreCase: true, out var kind)) return false;
        if (parts[2].Length != 16
            || !ulong.TryParse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var seed)) return false;
        var codes = parts.Length == 4
            ? parts[3].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : Array.Empty<string>();
        result = new MonkeyCase(kind, seed, codes);
        return true;
    }

    /// <summary>ベースのシードと連番から、ケースごとの独立したシードを作る（SplitMix64）。</summary>
    public static ulong SeedFor(ulong baseSeed, long index)
    {
        var z = baseSeed + (ulong)(index + 1) * 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

public enum FailureSeverity
{
    /// <summary>エンジンの不具合。CI を赤にする。</summary>
    Bug,
    /// <summary>未決の方針に関わる観察（不正な手への反応など）。レポートに出すだけで CI は赤にしない。</summary>
    Observation,
}

/// <summary>見つかった不具合1件。<see cref="Signature"/> が同じものを1つにまとめる鍵。</summary>
public sealed record MonkeyFailure(string Signature, string Detail, FailureSeverity Severity = FailureSeverity.Bug);

/// <summary>1ケースの結果。<see cref="Repro"/> は試合ケースだけが持つ設計書17の再現トークン（k1・試合開始時点）。</summary>
public sealed record CaseOutcome(
    MonkeyCase Case, IReadOnlyList<MonkeyFailure> Failures, string Description, string? Repro, TimeSpan Elapsed,
    int IllegalMoves = 0)
{
    public bool HasBug => Failures.Any(f => f.Severity == FailureSeverity.Bug);
}
