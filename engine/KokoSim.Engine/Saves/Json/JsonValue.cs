using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace KokoSim.Engine.Saves.Json;

/// <summary>
/// セーブ専用の最小 JSON DOM（設計書20-draft §5 改訂・issue #507）。外部依存なし
/// （<c>System.Text.Json</c> も YamlDotNet も使わない）＝Unity(IL2CPP) からもそのまま呼べ、
/// リフレクションを一切使わないので AOT ストリップに強い。<see cref="Debugging.TraceJson"/> と同じく
/// 「フィールド名の単一ソースは呼び出し側の明示マッピング」方針で、往復（parse↔write）の等価を保証する。
///
/// <para>数値は<b>元のトークン文字列</b>のまま保持し、型付きゲッタが要求時にパースする。これにより
/// ulong（母種シード＝2^53超）や double の丸め損失を避け、往復で1ビットも変えない（不変条件#2 決定論）。
/// 書き出す double は round-trippable な <c>G17</c> で整形する。</para>
/// </summary>
public abstract class JsonValue
{
    /// <summary>文字列を JSON としてパースする（末尾に余分なトークンがあれば例外）。</summary>
    public static JsonValue Parse(string text) => JsonParser.Parse(text);

    /// <summary>この値を JSON 文字列へ書き出す。</summary>
    public abstract void Write(StringBuilder sb);

    public override string ToString()
    {
        var sb = new StringBuilder(256);
        Write(sb);
        return sb.ToString();
    }

    /// <summary>
    /// 数値として読む。書くとき NaN/∞ は null になる（<see cref="Of(double)"/>）ので、null は 0 として読む
    /// ＝1個の異常値でセーブ全体を「復元に失敗」にしない（issue #1225）。
    /// </summary>
    public double ToDouble() => this switch
    {
        JsonNumber n => n.AsDouble(),
        JsonNull => 0.0,
        _ => throw new InvalidCastException($"JSON value is not a number: {GetType().Name}"),
    };

    public JsonObject AsObject() => (JsonObject)this;
    public JsonArray AsArray() => (JsonArray)this;

    // --- 生成ヘルパ（暗黙変換は使わず明示的に。null は JsonNull へ寄せる） ---
    public static JsonValue Of(string? s) => s is null ? JsonNull.Instance : new JsonString(s);
    public static JsonValue Of(bool b) => new JsonBool(b);
    public static JsonValue Of(int v) => JsonNumber.FromLong(v);
    public static JsonValue Of(long v) => JsonNumber.FromLong(v);
    public static JsonValue Of(ulong v) => JsonNumber.Integer(v, false);

    /// <summary>double は round-trippable（G17）で整形。NaN/∞ は JSON にできないので null。</summary>
    public static JsonValue Of(double v) =>
        double.IsNaN(v) || double.IsInfinity(v)
            ? JsonNull.Instance
            : new JsonNumber(v.ToString("G17", CultureInfo.InvariantCulture));
}

/// <summary>
/// 順序保存のオブジェクト（キー挿入順で書き出す＝差分比較のノイズを減らす）。
///
/// <para>セーブは数十万個の小さなオブジェクト（選手1人・成績1行）でできているので、1個ごとに
/// Dictionary を持つと Unity(Mono) で生成だけで秒単位かかる（issue #660 実測: 24MB のセーブで
/// パース4.1秒・書き出し4.3秒）。キーと値は並べて持ち、キーが <see cref="IndexThreshold"/> を
/// 超えたオブジェクトだけ索引（Dictionary）を作る。小さいオブジェクトの線形探索は索引より速い。</para>
/// </summary>
public sealed class JsonObject : JsonValue
{
    /// <summary>この数を超えたら索引を作る。読み手はほぼ書いた順にキーを引くので、前に見つけた位置の次から探せば
    /// 線形でもほぼ1回で当たる（issue #2191）。索引は数十キーを超える大きなオブジェクトにだけ作る。</summary>
    private const int IndexThreshold = 32;

    private string[] _keys;
    private JsonValue[] _values;
    private int _count;
    private int _lastHit = -1;
    private Dictionary<string, int>? _index;

    public JsonObject() : this(4) { }

    /// <summary>キーの数が分かっているときに、ちょうどの大きさで作る（読み手用・issue #2191）。</summary>
    internal JsonObject(int capacity)
    {
        _keys = capacity == 0 ? Array.Empty<string>() : new string[capacity];
        _values = capacity == 0 ? Array.Empty<JsonValue>() : new JsonValue[capacity];
    }

    public IReadOnlyList<string> Keys => new ArraySegment<string>(_keys, 0, _count);
    public int Count => _count;
    public bool Has(string key) => IndexOf(key) >= 0;

    public JsonValue this[string key] =>
        IndexOf(key) is var i and >= 0 ? _values[i] : throw new KeyNotFoundException($"JSON key not found: {key}");

    private int IndexOf(string key)
    {
        if (_index != null) return _index.TryGetValue(key, out var i) ? i : -1;
        var n = _count;
        if (n == 0) return -1;
        // 前に見つけた位置の次から一周する（順に読むときはここで1回で当たる）。
        var start = _lastHit + 1;
        if (start >= n) start = 0;
        for (var k = 0; k < n; k++)
        {
            var i = start + k;
            if (i >= n) i -= n;
            if (string.Equals(_keys[i], key, StringComparison.Ordinal)) { _lastHit = i; return i; }
        }
        return -1;
    }

    // --- 追加（フルエント。同じキーは上書き＝順序は初回位置を維持） ---
    public JsonObject Add(string key, JsonValue value)
    {
        var at = IndexOf(key);
        if (at >= 0) { _values[at] = value; return this; }
        if (_count == _keys.Length)
        {
            var cap = Math.Max(4, _keys.Length * 2);
            Array.Resize(ref _keys, cap);
            Array.Resize(ref _values, cap);
        }
        _keys[_count] = key;
        _values[_count] = value;
        _count++;
        if (_index != null) _index[key] = _count - 1;
        else if (_count > IndexThreshold)
        {
            _index = new Dictionary<string, int>(_count * 2, StringComparer.Ordinal);
            for (var i = 0; i < _count; i++) _index[_keys[i]] = i;
        }
        return this;
    }

    public JsonObject Add(string key, string? value) => Add(key, Of(value));
    public JsonObject Add(string key, bool value) => Add(key, Of(value));
    public JsonObject Add(string key, int value) => Add(key, Of(value));
    public JsonObject Add(string key, long value) => Add(key, Of(value));
    public JsonObject Add(string key, ulong value) => Add(key, Of(value));
    public JsonObject Add(string key, double value) => Add(key, Of(value));

    // --- 型付きゲッタ（欠損は KeyNotFound で早期に気づく。任意項目は Has で分岐） ---
    private JsonValue Get(string key) => this[key];

    public bool IsNull(string key) => Get(key) is JsonNull;
    public string? Str(string key) => Get(key) is JsonString s ? s.Value : null;
    public bool Bool(string key) => ((JsonBool)Get(key)).Value;
    public int Int(string key) => ((JsonNumber)Get(key)).AsInt();
    public long Long(string key) => ((JsonNumber)Get(key)).AsLong();
    public ulong ULong(string key) => ((JsonNumber)Get(key)).AsULong();
    public double Double(string key) => Get(key).ToDouble();
    public JsonObject Obj(string key) => (JsonObject)Get(key);
    public JsonArray Arr(string key) => (JsonArray)Get(key);

    public override void Write(StringBuilder sb)
    {
        sb.Append('{');
        for (var i = 0; i < _count; i++)
        {
            if (i > 0) sb.Append(',');
            JsonString.WriteEscaped(sb, _keys[i]);
            sb.Append(':');
            _values[i].Write(sb);
        }
        sb.Append('}');
    }
}

/// <summary>順序保存の配列。</summary>
public sealed class JsonArray : JsonValue
{
    private readonly List<JsonValue> _items;

    public JsonArray() => _items = new List<JsonValue>();

    /// <summary>要素の数が分かっているときに、ちょうどの大きさで作る（読み手用・issue #2191）。</summary>
    internal JsonArray(int capacity) => _items = new List<JsonValue>(capacity);

    public IReadOnlyList<JsonValue> Items => _items;
    public int Count => _items.Count;
    public JsonValue this[int index] => _items[index];

    public JsonArray Add(JsonValue value)
    {
        _items.Add(value);
        return this;
    }

    /// <summary>要素の差し替え（旧版セーブの移行用）。</summary>
    public void Set(int index, JsonValue value) => _items[index] = value;

    // --- 型付きゲッタ（添字版。JsonObject の同名ゲッタと同じ規則。issue #1992の位置固定配列で使う） ---
    public bool IsNull(int i) => this[i] is JsonNull;
    public string? Str(int i) => this[i] is JsonString s ? s.Value : null;
    public bool Bool(int i) => ((JsonBool)this[i]).Value;
    public int Int(int i) => ((JsonNumber)this[i]).AsInt();
    public long Long(int i) => ((JsonNumber)this[i]).AsLong();
    public ulong ULong(int i) => ((JsonNumber)this[i]).AsULong();
    public double Double(int i) => this[i].ToDouble();
    public JsonObject Obj(int i) => (JsonObject)this[i];
    public JsonArray Arr(int i) => (JsonArray)this[i];

    public override void Write(StringBuilder sb)
    {
        sb.Append('[');
        for (var i = 0; i < _items.Count; i++)
        {
            if (i > 0) sb.Append(',');
            _items[i].Write(sb);
        }
        sb.Append(']');
    }
}

public sealed class JsonString : JsonValue
{
    public string Value { get; }
    public JsonString(string value) => Value = value;

    public override void Write(StringBuilder sb) => WriteEscaped(sb, Value);

    /// <summary>JSON文字列リテラル（引用符込み）を書く。<see cref="Debugging.TraceJson.Str"/> と同じ規則。</summary>
    public static void WriteEscaped(StringBuilder sb, string s)
    {
        sb.Append('"');
        // 速い道: 逃がす文字が無ければ丸ごと足す（セーブの文字列はほぼ全部これ。1字ずつ Append すると
        // Mono で書き出しが秒単位になる＝issue #660）
        var plain = true;
        foreach (var c in s)
            if (c == '"' || c == '\\' || c < 0x20) { plain = false; break; }
        if (plain) { sb.Append(s).Append('"'); return; }
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }
}

/// <summary>
/// 数値。往復で丸めない（issue #507）。整数は読んだときに値（符号＋絶対値の ulong）で持ち、文字列は要るまで作らない
/// （セーブは数百万個の整数でできていて、1個ごとに文字列を切り出すと Unity(Mono) で秒単位かかる＝issue #2191）。
/// 小数・指数と、書き方が正規でない整数（先頭の0・"-0"・ulong に収まらない桁）は元のトークン文字列のまま持つ。
/// どちらで持っても、書き出す文字と型付きゲッタの返す値は「元のトークン文字列から読んだとき」と同じ。
/// </summary>
public sealed class JsonNumber : JsonValue
{
    private string? _token;
    private readonly ulong _magnitude;
    private readonly bool _negative;
    private readonly bool _isInteger;

    public JsonNumber(string token) => _token = token;

    /// <summary>正規の整数（先頭の0なし・"-0" なし）を値で持つ。</summary>
    internal JsonNumber(ulong magnitude, bool negative)
    {
        _magnitude = magnitude;
        _negative = negative && magnitude != 0;
        _isInteger = true;
    }

    // よく出る小さな整数（成績の0や能力の値）は部品を使い回す（issue #2191）。値は変わらないので共有してよい。
    private const int SmallCount = 1024;
    private static readonly JsonNumber[] Small = BuildSmall();

    private static JsonNumber[] BuildSmall()
    {
        var a = new JsonNumber[SmallCount];
        for (var i = 0; i < SmallCount; i++) a[i] = new JsonNumber((ulong)i, false);
        return a;
    }

    /// <summary>正規の整数の部品（小さい非負の値は使い回す）。</summary>
    internal static JsonNumber Integer(ulong magnitude, bool negative) =>
        !negative && magnitude < SmallCount ? Small[magnitude] : new JsonNumber(magnitude, negative);

    internal static JsonNumber FromLong(long v) =>
        v < 0 ? new JsonNumber(unchecked((ulong)(-(v + 1))) + 1UL, true) : Integer((ulong)v, false);

    /// <summary>元のトークン文字列（整数を値で持っているときは、正規の書き方で作る）。</summary>
    public string Token => _token ??= (_negative ? "-" : "") + _magnitude.ToString(CultureInfo.InvariantCulture);

    public int AsInt() => _isInteger ? checked((int)AsLong()) : int.Parse(Token, NumberStyles.Integer, CultureInfo.InvariantCulture);

    public long AsLong()
    {
        if (!_isInteger) return long.Parse(Token, NumberStyles.Integer, CultureInfo.InvariantCulture);
        if (!_negative) return checked((long)_magnitude);
        // -2^63 まで（long.Parse と同じ範囲）。
        if (_magnitude > 9223372036854775808UL) throw new OverflowException();
        return unchecked(-(long)_magnitude);
    }

    public ulong AsULong()
    {
        if (!_isInteger) return ulong.Parse(Token, NumberStyles.Integer, CultureInfo.InvariantCulture);
        if (_negative) throw new OverflowException();
        return _magnitude;
    }

    public double AsDouble()
    {
        if (!_isInteger)
            return double.Parse(Token, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
        // 2^53 以下は正確。それを超える桁は文字列から読む（double.Parse と同じ丸めにそろえる）。
        if (_magnitude <= 9007199254740992UL) return _negative ? -(double)_magnitude : _magnitude;
        return double.Parse(Token, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
    }

    public override void Write(StringBuilder sb)
    {
        if (_token != null) { sb.Append(_token); return; }
        if (_negative) sb.Append('-');
        sb.Append(_magnitude);
    }
}

public sealed class JsonBool : JsonValue
{
    public bool Value { get; }
    public JsonBool(bool value) => Value = value;
    public override void Write(StringBuilder sb) => sb.Append(Value ? "true" : "false");
}

public sealed class JsonNull : JsonValue
{
    public static readonly JsonNull Instance = new();
    private JsonNull() { }
    public override void Write(StringBuilder sb) => sb.Append("null");
}
