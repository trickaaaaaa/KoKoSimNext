using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace KokoSim.Engine.Players;

/// <summary>
/// 隠し能力の値の入れ物（親 issue #2043・設計書25 §2.7）。<b>能力の Id → 値</b>の小さな表で、
/// どの能力を持つかは <see cref="HiddenTraitCatalog"/>（定義表）が決める。
///
/// <para><b>持っていない能力は平均の値（<see cref="HiddenTraitDefinition.Neutral"/>）として読む</b>＝手で作った選手・
/// テストの素体・隠し能力を足す前のセーブの再生データは、解決式から見て平均の選手と同じ（新しい項は平均で0になる形にする
/// ＝今と1ビットも変わらない）。「持っているか」（<see cref="Has"/>）は読み込み後の埋め（<c>HiddenTraitSaveFill</c>）が使う。</para>
///
/// <para>不変（書き換えは <see cref="With"/> で写しを作る）。並びは Id の序数順で固定＝等価・指紋・セーブが挿入順に依存しない。</para>
/// </summary>
public sealed class HiddenTraits : IEquatable<HiddenTraits>
{
    /// <summary>何も持っていない（すべて平均の値で読む）。</summary>
    public static readonly HiddenTraits Empty = new(Array.Empty<string>(), Array.Empty<double>());

    private readonly string[] _ids;
    private readonly double[] _values;

    private HiddenTraits(string[] ids, double[] values)
    {
        _ids = ids;
        _values = values;
    }

    /// <summary>持っている能力の数。</summary>
    public int Count => _ids.Length;

    /// <summary>持っている能力（Id の序数順）。</summary>
    public IEnumerable<KeyValuePair<string, double>> Entries
    {
        get
        {
            for (var i = 0; i < _ids.Length; i++) yield return new KeyValuePair<string, double>(_ids[i], _values[i]);
        }
    }

    /// <summary>この能力を持っているか（値が平均と同じでも、持っていれば true）。</summary>
    public bool Has(string id) => IndexOf(id) >= 0;

    /// <summary>値。持っていなければ定義の平均の値。</summary>
    public double Get(HiddenTraitDefinition def) => TryGet(def.Id, out var v) ? v : def.Neutral;

    /// <summary>値を取り出す（持っていなければ false）。</summary>
    public bool TryGet(string id, out double value)
    {
        var i = IndexOf(id);
        value = i >= 0 ? _values[i] : 0.0;
        return i >= 0;
    }

    /// <summary>1つ書き換えた（無ければ足した）写しを返す。</summary>
    public HiddenTraits With(string id, double value)
    {
        if (string.IsNullOrEmpty(id)) throw new ArgumentException("隠し能力の Id が空", nameof(id));
        if (double.IsNaN(value) || double.IsInfinity(value)) throw new ArgumentException($"隠し能力 {id} の値が有限でない: {value}");
        var i = IndexOf(id);
        if (i >= 0)
        {
            if (_values[i].Equals(value)) return this;
            var vs = (double[])_values.Clone();
            vs[i] = value;
            return new HiddenTraits(_ids, vs);
        }
        var at = ~i;
        var ids = new string[_ids.Length + 1];
        var values = new double[_values.Length + 1];
        Array.Copy(_ids, 0, ids, 0, at);
        Array.Copy(_values, 0, values, 0, at);
        ids[at] = id;
        values[at] = value;
        Array.Copy(_ids, at, ids, at + 1, _ids.Length - at);
        Array.Copy(_values, at, values, at + 1, _values.Length - at);
        return new HiddenTraits(ids, values);
    }

    /// <summary>1つ外した写しを返す（定義表から消えた能力を読み込みで捨てる）。</summary>
    public HiddenTraits Without(string id)
    {
        var i = IndexOf(id);
        if (i < 0) return this;
        if (_ids.Length == 1) return Empty;
        var ids = new string[_ids.Length - 1];
        var values = new double[_values.Length - 1];
        Array.Copy(_ids, 0, ids, 0, i);
        Array.Copy(_values, 0, values, 0, i);
        Array.Copy(_ids, i + 1, ids, i, _ids.Length - i - 1);
        Array.Copy(_values, i + 1, values, i, _values.Length - i - 1);
        return new HiddenTraits(ids, values);
    }

    /// <summary>Id→値の並びから作る（同じ Id が2度あれば後ろが勝つ）。</summary>
    public static HiddenTraits Of(IEnumerable<KeyValuePair<string, double>> entries)
    {
        var t = Empty;
        foreach (var (id, v) in entries) t = t.With(id, v);
        return t;
    }

    /// <summary>
    /// Id と値の並びからまとめて作る（セーブの読み込み用・issue #2192）。<see cref="With"/> を1つずつ重ねると能力の数だけ
    /// 配列を作り直す（20個で40本）＝Unity の GC に重い。Id が序数順・重複なしならそのまま持つ（配列は渡したものを使う
    /// ＝呼び手は後で書き換えない。<paramref name="ids"/> は選手の間で共有してよい）。順でなければ1つずつ足す道に落とす＝結果は同じ。
    /// </summary>
    internal static HiddenTraits FromSorted(string[] ids, double[] values)
    {
        if (ids.Length != values.Length) throw new ArgumentException($"隠し能力の Id（{ids.Length}）と値（{values.Length}）の数が合わない");
        if (ids.Length == 0) return Empty;
        for (var i = 0; i < ids.Length; i++)
        {
            if (string.IsNullOrEmpty(ids[i])) throw new ArgumentException("隠し能力の Id が空", nameof(ids));
            if (double.IsNaN(values[i]) || double.IsInfinity(values[i]))
                throw new ArgumentException($"隠し能力 {ids[i]} の値が有限でない: {values[i]}");
            if (i > 0 && string.CompareOrdinal(ids[i - 1], ids[i]) >= 0)
            {
                var t = Empty;
                for (var k = 0; k < ids.Length; k++) t = t.With(ids[k], values[k]);
                return t;
            }
        }
        return new HiddenTraits(ids, values);
    }

    /// <summary>指紋用の文字列（<c>id=値;</c> を Id の序数順・値は不変カルチャの往復表記）。空なら空文字列。</summary>
    public string ToFingerprint()
    {
        if (_ids.Length == 0) return string.Empty;
        var sb = new StringBuilder();
        for (var i = 0; i < _ids.Length; i++)
            sb.Append(_ids[i]).Append('=').Append(_values[i].ToString("R", CultureInfo.InvariantCulture)).Append(';');
        return sb.ToString();
    }

    private int IndexOf(string id) => Array.BinarySearch(_ids, id, StringComparer.Ordinal);

    public bool Equals(HiddenTraits? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || other._ids.Length != _ids.Length) return false;
        for (var i = 0; i < _ids.Length; i++)
            if (!string.Equals(_ids[i], other._ids[i], StringComparison.Ordinal) || !_values[i].Equals(other._values[i]))
                return false;
        return true;
    }

    public override bool Equals(object? obj) => obj is HiddenTraits t && Equals(t);

    public override int GetHashCode()
    {
        var h = new HashCode();
        for (var i = 0; i < _ids.Length; i++)
        {
            h.Add(_ids[i], StringComparer.Ordinal);
            h.Add(_values[i]);
        }
        return h.ToHashCode();
    }

    public override string ToString() => _ids.Length == 0 ? "HiddenTraits(なし)" : $"HiddenTraits({ToFingerprint()})";
}
