using System;
using System.Collections.Generic;
using System.Text;

namespace KokoSim.Engine.Saves.Binary;

/// <summary>
/// 詰めたバイト列の値1つ（issue #2192）。型の印＋中身。読み手は印を見て読むので、知らない項目は読み飛ばせる。
/// 整数はジグザグの可変長、小数は、仮数の整数÷10^桁（桁0〜6）でビット単位に戻るならその形、戻らなければ 8 バイトをそのまま（往復で1ビットも変えない）、文字は塊ごとの文字の表の番号。
/// </summary>
internal enum BlobTag : byte
{
    Null = 0,
    Int = 1,
    Double = 2,
    String = 3,
    List = 4,
    /// <summary>短い小数（仮数の整数 ÷ 10^桁）。仮数÷10^桁が元の小数とビット単位で同じときだけ使う。</summary>
    Decimal = 5,
}

/// <summary>読んだ値1つ。<see cref="Absent"/> は「その項目がセーブに無い」（古い版・まだ無い能力）。</summary>
internal readonly struct BlobValue
{
    public readonly BlobTag Tag;
    public readonly bool Present;
    public readonly long Int;
    public readonly double Double;
    public readonly string? String;
    public readonly BlobValue[]? List;

    private BlobValue(BlobTag tag, long i, double d, string? s, BlobValue[]? list)
    {
        Tag = tag;
        Present = true;
        Int = i;
        Double = d;
        String = s;
        List = list;
    }

    public static readonly BlobValue Absent = default;
    public static readonly BlobValue Null = new(BlobTag.Null, 0, 0, null, null);
    public static BlobValue OfInt(long v) => new(BlobTag.Int, v, 0, null, null);
    public static BlobValue OfDouble(double v) => new(BlobTag.Double, 0, v, null, null);
    public static BlobValue OfString(string s) => new(BlobTag.String, 0, 0, s, null);
    public static BlobValue OfList(BlobValue[] l) => new(BlobTag.List, 0, 0, null, l);

    public bool IsNullOrAbsent => !Present || Tag == BlobTag.Null;

    public int AsInt(int fallback) => !Present ? fallback : Tag switch
    {
        BlobTag.Int => checked((int)Int),
        BlobTag.Double => checked((int)Double),
        _ => throw new FormatException($"整数が来るはずの所に {Tag}"),
    };

    public double AsDouble(double fallback) => !Present ? fallback : Tag switch
    {
        BlobTag.Double => Double,
        BlobTag.Int => Int,
        BlobTag.Null => 0.0,   // JSON と同じ（NaN/∞ は null で書かれ、0 として読む＝issue #1225）
        _ => throw new FormatException($"数値が来るはずの所に {Tag}"),
    };

    public string? AsString() => !Present ? null : Tag switch
    {
        BlobTag.String => String,
        BlobTag.Null => null,
        _ => throw new FormatException($"文字が来るはずの所に {Tag}"),
    };
}

/// <summary>
/// 詰めたバイト列を書く（issue #2192）。文字は表に集め、<see cref="ToArray"/> で「文字の表＋本体」にする
/// ＝読み手は表を先に読んでから本体を1回なめる。
/// </summary>
internal sealed class BlobWriter
{
    private readonly List<byte> _body = new(4096);
    private readonly Dictionary<string, int> _strings = new(StringComparer.Ordinal);
    private readonly List<string> _table = new();

    public void Null() => _body.Add((byte)BlobTag.Null);

    public void Int(long v)
    {
        _body.Add((byte)BlobTag.Int);
        VarInt(_body, v);
    }

    /// <summary>10の累乗（桁0〜6）。読み手も同じ表で割る＝同じ小数に戻る。</summary>
    internal static readonly double[] Pow10 = { 1, 10, 100, 1000, 10000, 100000, 1000000 };

    public void Double(double v)
    {
        // 短く書ける小数（130.59 など）は「仮数の整数＋桁」で書く。戻した値がビット単位で同じときだけ（-0 は除く）。
        if (!double.IsNaN(v) && !double.IsInfinity(v) && Math.Abs(v) < 1e12 && !(v == 0 && double.IsNegative(v)))
        {
            for (var k = 0; k < Pow10.Length; k++)
            {
                var m = Math.Round(v * Pow10[k]);
                if (BitConverter.DoubleToInt64Bits(m / Pow10[k]) != BitConverter.DoubleToInt64Bits(v)) continue;
                if (k == 0) { Int((long)m); return; }
                _body.Add((byte)BlobTag.Decimal);
                VarInt(_body, k);
                VarInt(_body, (long)m);
                return;
            }
        }
        _body.Add((byte)BlobTag.Double);
        var bits = BitConverter.DoubleToInt64Bits(v);
        for (var i = 0; i < 8; i++) _body.Add((byte)(bits >> (8 * i)));
    }

    public void String(string? s)
    {
        if (s is null) { Null(); return; }
        if (!_strings.TryGetValue(s, out var index))
        {
            index = _table.Count;
            _table.Add(s);
            _strings.Add(s, index);
        }
        _body.Add((byte)BlobTag.String);
        VarInt(_body, index);
    }

    /// <summary>並びの始まり。続けて <paramref name="count"/> 個の値を書く。</summary>
    public void List(int count)
    {
        _body.Add((byte)BlobTag.List);
        VarInt(_body, count);
    }

    /// <summary>印の無い数（並びの数・人数などの枠）。</summary>
    public void Count(int n) => VarInt(_body, n);

    public byte[] ToArray()
    {
        var head = new List<byte>(_table.Count * 8 + 8);
        VarInt(head, _table.Count);
        foreach (var s in _table)
        {
            var b = Encoding.UTF8.GetBytes(s);
            VarInt(head, b.Length);
            head.AddRange(b);
        }
        var all = new byte[head.Count + _body.Count];
        head.CopyTo(all, 0);
        _body.CopyTo(all, head.Count);
        return all;
    }

    private static void VarInt(List<byte> buf, long v)
    {
        var u = (ulong)((v << 1) ^ (v >> 63));   // ジグザグ（負の小さな数も短く）
        while (u >= 0x80)
        {
            buf.Add((byte)(u | 0x80));
            u >>= 7;
        }
        buf.Add((byte)u);
    }
}

/// <summary>詰めたバイト列を読む（<see cref="BlobWriter"/> の逆）。壊れた入力は <see cref="FormatException"/>。</summary>
internal sealed class BlobReader
{
    private readonly byte[] _b;
    private int _p;
    private int _depth;
    private readonly string[] _table;

    /// <summary>並びの入れ子の上限。正規の形は3段なので十分に余裕を見て16（深い入れ子でスタックを使い切らない・#2555）。</summary>
    internal const int MaxDepth = 16;

    public BlobReader(byte[] bytes)
    {
        _b = bytes;
        var n = Count();
        if (n > _b.Length - _p) throw new FormatException("文字の表の数が壊れている");   // 1件に最低1バイト要る
        _table = new string[n];
        for (var i = 0; i < n; i++)
        {
            var len = Count();
            if (len < 0 || len > _b.Length - _p) throw new FormatException("文字の表が壊れている");
            _table[i] = Encoding.UTF8.GetString(_b, _p, len);
            _p += len;
        }
    }

    public bool AtEnd => _p >= _b.Length;

    public int Count()
    {
        var v = VarInt();
        if (v < 0 || v > int.MaxValue) throw new FormatException("数が壊れている");
        return (int)v;
    }

    public BlobValue Value()
    {
        if (_p >= _b.Length) throw new FormatException("値の前に終わった");
        var tag = (BlobTag)_b[_p++];
        switch (tag)
        {
            case BlobTag.Null: return BlobValue.Null;
            case BlobTag.Int: return BlobValue.OfInt(VarInt());
            case BlobTag.Double:
            {
                if (_p + 8 > _b.Length) throw new FormatException("小数の途中で終わった");
                long bits = 0;
                for (var i = 0; i < 8; i++) bits |= (long)_b[_p + i] << (8 * i);
                _p += 8;
                return BlobValue.OfDouble(BitConverter.Int64BitsToDouble(bits));
            }
            case BlobTag.Decimal:
            {
                var k = Count();
                if (k >= BlobWriter.Pow10.Length) throw new FormatException("小数の桁が壊れている");
                var m = VarInt();
                return BlobValue.OfDouble(m / BlobWriter.Pow10[k]);
            }
            case BlobTag.String:
            {
                var index = Count();
                if (index >= _table.Length) throw new FormatException("文字の番号が表の外");
                return BlobValue.OfString(_table[index]);
            }
            case BlobTag.List:
            {
                var n = Count();
                if (n > _b.Length - _p) throw new FormatException("並びの数が壊れている");
                if (++_depth > MaxDepth) throw new FormatException("並びの入れ子が深すぎる");
                var items = n == 0 ? Array.Empty<BlobValue>() : new BlobValue[n];
                for (var i = 0; i < n; i++) items[i] = Value();
                _depth--;
                return BlobValue.OfList(items);
            }
            default: throw new FormatException($"知らない印 {(byte)tag}");
        }
    }

    private long VarInt()
    {
        ulong u = 0;
        var shift = 0;
        while (true)
        {
            if (_p >= _b.Length) throw new FormatException("数の途中で終わった");
            if (shift > 63) throw new FormatException("数が長すぎる");
            var b = _b[_p++];
            u |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
        }
        return (long)(u >> 1) ^ -(long)(u & 1);
    }
}

/// <summary>列挙の名前→値の表（型ごとに1回作る）。<see cref="EnumJson.Read{T}"/> と同じ規則（未知名は既定値）。</summary>
internal static class EnumNames<T> where T : struct, Enum
{
    private static readonly Dictionary<string, T> Map = Build();

    private static Dictionary<string, T> Build()
    {
        var d = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (T v in Enum.GetValues(typeof(T))) d[v.ToString()] = v;
        return d;
    }

    public static T Read(string? name)
        => name is null ? default : Map.TryGetValue(name, out var v) ? v : EnumJson.Read<T>(name);

    public static T? ReadNullable(string? name)
        => name is null ? null : Map.TryGetValue(name, out var v) ? v : EnumJson.ReadNullable<T>(name);
}
