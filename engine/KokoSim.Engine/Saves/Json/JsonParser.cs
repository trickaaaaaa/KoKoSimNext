using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace KokoSim.Engine.Saves.Json;

/// <summary>
/// 最小の再帰下降 JSON パーサ（issue #507）。外部依存なし。数値は<b>トークン文字列のまま</b>
/// <see cref="JsonNumber"/> に格納し、型変換は取り出し側に委ねる（往復で丸めない）。
/// 壊れた入力は <see cref="JsonParseException"/> を投げる（呼び出し側＝<see cref="SaveCodec"/> が
/// 版チェックの前段でこれを捕まえ、例外で落ちず「読めないセーブ」として弾く）。
/// </summary>
internal sealed class JsonParser
{
    /// <summary>入れ子の深さの上限。再帰下降なので、深い入力は StackOverflow（catch 不能）で落ちる前にここで弾く。実セーブは10段に届かない。</summary>
    internal const int MaxDepth = 128;

    private readonly string _s;
    private int _i;
    private int _depth;

    private JsonParser(string s) => _s = s;

    public static JsonValue Parse(string text)
    {
        if (text is null) throw new JsonParseException("入力が null");
        var p = new JsonParser(text);
        p.SkipWhitespace();
        var v = p.ParseValue();
        p.SkipWhitespace();
        if (p._i != p._s.Length) throw new JsonParseException($"末尾に余分なトークン（位置 {p._i}）");
        return v;
    }

    private JsonValue ParseValue()
    {
        SkipWhitespace();
        if (_i >= _s.Length) throw new JsonParseException("値が来る前に入力終端");
        var c = _s[_i];
        switch (c)
        {
            case '{':
            {
                Enter();
                var o = ParseObject();
                _depth--;
                return o;
            }
            case '[':
            {
                Enter();
                var a = ParseArray();
                _depth--;
                return a;
            }
            case '"': return new JsonString(ParseString());
            case 't': Expect("true"); return new JsonBool(true);
            case 'f': Expect("false"); return new JsonBool(false);
            case 'n': Expect("null"); return JsonNull.Instance;
            default:
                if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                throw new JsonParseException($"予期しない文字 '{c}'（位置 {_i}）");
        }
    }

    private void Enter()
    {
        if (++_depth > MaxDepth) throw new JsonParseException($"入れ子が深すぎる（上限 {MaxDepth}・位置 {_i}）");
    }

    // 読みかけの要素の置き場（issue #2191）。入れ子の分も積み、閉じたときにちょうどの大きさの部品へ移す
    // ＝伸ばしながら作り直す確保をしない。
    private readonly List<string> _keyStack = new();
    private readonly List<JsonValue> _valueStack = new();

    private JsonObject ParseObject()
    {
        _i++; // '{'
        SkipWhitespace();
        if (Peek() == '}') { _i++; return new JsonObject(0); }
        var baseAt = _valueStack.Count;
        var keyBase = _keyStack.Count;
        while (true)
        {
            SkipWhitespace();
            if (Peek() != '"') throw new JsonParseException($"オブジェクトのキーは文字列（位置 {_i}）");
            var key = ParseKey();
            SkipWhitespace();
            if (Peek() != ':') throw new JsonParseException($"キーの後に ':' が無い（位置 {_i}）");
            _i++;
            var val = ParseValue();
            _keyStack.Add(key);
            _valueStack.Add(val);
            SkipWhitespace();
            var n = Next();
            if (n == '}') break;
            if (n != ',') throw new JsonParseException($"',' または '}}' が必要（位置 {_i}）");
        }
        var count = _valueStack.Count - baseAt;
        var obj = new JsonObject(count);
        for (var k = 0; k < count; k++) obj.Add(_keyStack[keyBase + k], _valueStack[baseAt + k]);
        _keyStack.RemoveRange(keyBase, count);
        _valueStack.RemoveRange(baseAt, count);
        return obj;
    }

    private JsonArray ParseArray()
    {
        _i++; // '['
        SkipWhitespace();
        if (Peek() == ']') { _i++; return new JsonArray(0); }
        var baseAt = _valueStack.Count;
        while (true)
        {
            _valueStack.Add(ParseValue());
            SkipWhitespace();
            var n = Next();
            if (n == ']') break;
            if (n != ',') throw new JsonParseException($"',' または ']' が必要（位置 {_i}）");
        }
        var count = _valueStack.Count - baseAt;
        var arr = new JsonArray(count);
        for (var k = 0; k < count; k++) arr.Add(_valueStack[baseAt + k]);
        _valueStack.RemoveRange(baseAt, count);
        return arr;
    }

    // キーの使い回し（issue #2191）。セーブのキーは数十種類しかないのに、数百万回出てくる。
    // エスケープの無いキーは、同じ文字列を前に切り出していればそれを返す（文字を比べるだけで確保しない）。
    private const int KeyCacheSize = 1024;   // 2の累乗
    private const int MaxCachedKeyLength = 32;
    private readonly string?[] _keyCache = new string?[KeyCacheSize];

    private string ParseKey()
    {
        var start = _i + 1;
        uint h = 2166136261;
        for (var j = start; j < _s.Length && j - start <= MaxCachedKeyLength; j++)
        {
            var c = _s[j];
            if (c == '\\') break;
            if (c == '"')
            {
                var len = j - start;
                var slot = (int)(h & (KeyCacheSize - 1));
                var hit = _keyCache[slot];
                if (hit is not null && hit.Length == len && string.CompareOrdinal(_s, start, hit, 0, len) == 0)
                {
                    _i = j + 1;
                    return hit;
                }
                // 初めて見るキーは string.Intern で読み手のリテラル（"pa" 等）と同じ実体にする＝比べるとき参照で一致する。
                var key = string.Intern(_s.Substring(start, len));
                _keyCache[slot] = key;
                _i = j + 1;
                return key;
            }
            h = (h ^ c) * 16777619;
        }
        return ParseString();
    }

    private string ParseString()
    {
        _i++; // opening quote
        // 速い道: 閉じ引用符までにエスケープが無ければ切り出すだけ（セーブの文字列はほぼ全部これ。
        // 1個ごとに StringBuilder を作ると Mono でパースが秒単位になる＝issue #660）
        for (var j = _i; j < _s.Length; j++)
        {
            var cj = _s[j];
            if (cj == '\\') break;
            if (cj == '"')
            {
                var plain = _s.Substring(_i, j - _i);
                _i = j + 1;
                return plain;
            }
        }
        var sb = new StringBuilder();
        while (true)
        {
            if (_i >= _s.Length) throw new JsonParseException("文字列が閉じられていない");
            var c = _s[_i++];
            if (c == '"') break;
            if (c == '\\')
            {
                if (_i >= _s.Length) throw new JsonParseException("エスケープが不完全");
                var e = _s[_i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (_i + 4 > _s.Length) throw new JsonParseException("\\u エスケープが不完全");
                        var hex = _s.Substring(_i, 4);
                        if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                            throw new JsonParseException($"不正な \\u エスケープ: {hex}");
                        sb.Append((char)code);
                        _i += 4;
                        break;
                    default: throw new JsonParseException($"不正なエスケープ '\\{e}'");
                }
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    private JsonNumber ParseNumber()
    {
        var start = _i;
        var negative = Peek() == '-';
        if (negative) _i++;
        // 速い道（issue #2191）: 正規の整数は読みながら値にする＝文字列を切り出さない。
        var digitsStart = _i;
        ulong mag = 0;
        var fits = true;
        while (_i < _s.Length)
        {
            var c = _s[_i];
            if (c < '0' || c > '9') break;
            var d = (ulong)(c - '0');
            if (mag > (ulong.MaxValue - d) / 10UL) fits = false;
            else mag = mag * 10UL + d;
            _i++;
        }
        var digits = _i - digitsStart;
        var isPlainInteger = true;
        while (_i < _s.Length)
        {
            var c = _s[_i];
            if ((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') { _i++; isPlainInteger = false; }
            else break;
        }
        // 正規＝桁がある・先頭の0は "0" だけ・"-0" でない・ulong に収まる。それ以外は元の文字列のまま持つ（往復で同じ文字を書く）。
        if (isPlainInteger && fits && digits > 0
            && (digits == 1 || _s[digitsStart] != '0')
            && !(negative && mag == 0))
            return JsonNumber.Integer(mag, negative);
        return new JsonNumber(_s.Substring(start, _i - start));
    }

    private void Expect(string literal)
    {
        if (_i + literal.Length > _s.Length || _s.Substring(_i, literal.Length) != literal)
            throw new JsonParseException($"'{literal}' が必要（位置 {_i}）");
        _i += literal.Length;
    }

    private char Peek() => _i < _s.Length ? _s[_i] : '\0';

    private char Next()
    {
        if (_i >= _s.Length) throw new JsonParseException("入力終端");
        return _s[_i++];
    }

    private void SkipWhitespace()
    {
        while (_i < _s.Length)
        {
            var c = _s[_i];
            if (c == ' ' || c == '\t' || c == '\n' || c == '\r') _i++;
            else break;
        }
    }
}

/// <summary>JSON として壊れている入力（版チェックより手前で弾く）。</summary>
public sealed class JsonParseException : Exception
{
    public JsonParseException(string message) : base(message) { }
}
