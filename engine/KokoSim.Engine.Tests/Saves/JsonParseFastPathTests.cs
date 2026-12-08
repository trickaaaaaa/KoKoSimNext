using System;
using System.Collections.Generic;
using System.Globalization;
using KokoSim.Engine.Saves.Json;
using Xunit;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>
/// JSON を読む部品の速い道（issue #2191）。整数を値で持つ・小さな整数の部品を使い回す・キーを使い回す・
/// ちょうどの大きさで作る・前に見つけた位置の次からキーを探す。どれも「元のトークン文字列から読んだとき」と
/// 同じ値・同じ書き出しになることを固定する（往復で丸めない＝issue #507）。
/// </summary>
public sealed class JsonParseFastPathTests
{
    private static JsonNumber Num(string token) => (JsonNumber)JsonValue.Parse(token);

    /// <summary>書き出す文字が元のトークンと同じ（正規の整数も、正規でない書き方も、小数・指数も）。</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("1023")]
    [InlineData("1024")]
    [InlineData("-9223372036854775808")]
    [InlineData("9223372036854775807")]
    [InlineData("18446744073709551615")]
    [InlineData("18446744073709551616")]   // ulong を超える
    [InlineData("007")]                    // 正規でない（先頭の0）
    [InlineData("-0")]                     // 正規でない
    [InlineData("0.1")]
    [InlineData("0.10000000000000001")]
    [InlineData("-2.5E-05")]
    [InlineData("1e3")]
    [InlineData("1.7976931348623157E+308")]
    public void Token_And_Write_Match_TheOriginalText(string token)
    {
        var n = Num(token);
        Assert.Equal(token, n.Token);
        Assert.Equal(token, n.ToString());
        Assert.Equal("[" + token + "]", JsonValue.Parse("[" + token + "]").ToString());
    }

    /// <summary>型付きゲッタの値・例外が、元の文字列を Parse したときと同じ。</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("2147483647")]
    [InlineData("2147483648")]
    [InlineData("-2147483648")]
    [InlineData("-2147483649")]
    [InlineData("9007199254740993")]       // 2^53+1（double で丸まる）
    [InlineData("-9223372036854775808")]
    [InlineData("-9223372036854775809")]
    [InlineData("9223372036854775808")]
    [InlineData("18446744073709551615")]
    [InlineData("12345678901234567890")]
    [InlineData("007")]
    [InlineData("-0")]
    public void Getters_Match_ParsingTheToken(string token)
    {
        var n = Num(token);
        Same(() => int.Parse(token, NumberStyles.Integer, CultureInfo.InvariantCulture), n.AsInt);
        Same(() => long.Parse(token, NumberStyles.Integer, CultureInfo.InvariantCulture), n.AsLong);
        Same(() => ulong.Parse(token, NumberStyles.Integer, CultureInfo.InvariantCulture), n.AsULong);
        Same(() => double.Parse(token, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture), n.AsDouble);
    }

    private static void Same<T>(Func<T> expected, Func<T> actual)
    {
        T e;
        try { e = expected(); }
        catch (Exception ex)
        {
            Assert.Throws(ex.GetType(), () => actual());
            return;
        }
        Assert.Equal(e, actual());
    }

    [Fact]
    public void Writers_ProduceTheSameText_AsBefore()
    {
        Assert.Equal("-9223372036854775808", JsonValue.Of(long.MinValue).ToString());
        Assert.Equal("-2147483648", JsonValue.Of(int.MinValue).ToString());
        Assert.Equal("18446744073709551615", JsonValue.Of(ulong.MaxValue).ToString());
        Assert.Equal("0", JsonValue.Of(0).ToString());
        Assert.Equal("1023", JsonValue.Of(1023L).ToString());
        Assert.Equal("1024", JsonValue.Of(1024UL).ToString());
    }

    /// <summary>小さな整数は同じ部品を使い回す（確保を減らす）。値は変わらない。</summary>
    [Fact]
    public void SmallIntegers_ShareOneInstance()
    {
        var a = JsonValue.Parse("[5,5,1023,1024,1024]").AsArray();
        Assert.Same(a[0], a[1]);
        Assert.Same(a[2], JsonValue.Of(1023));
        Assert.NotSame(a[3], a[4]);
        Assert.Equal(5, a.Int(0));
    }

    /// <summary>同じキーは同じ文字列の実体（読み手のリテラルとも同じ）。</summary>
    [Fact]
    public void Keys_AreReused_AndInterned()
    {
        var a = JsonValue.Parse("[{\"pa\":1},{\"pa\":2}]").AsArray();
        Assert.Same(a.Obj(0).Keys[0], a.Obj(1).Keys[0]);
        Assert.Same("pa", a.Obj(0).Keys[0]);
    }

    /// <summary>キーを書いた順でなく引いても、無いキーを引いても、正しく答える（前に見つけた位置の次から探す）。</summary>
    [Fact]
    public void Lookup_InAnyOrder_IsCorrect()
    {
        var keys = new List<string>();
        var json = "{";
        for (var i = 0; i < 24; i++) { keys.Add("k" + i); json += (i > 0 ? "," : "") + "\"k" + i + "\":" + i; }
        var o = JsonValue.Parse(json + "}").AsObject();
        var order = new[] { 23, 0, 5, 4, 4, 22, 23, 1, 12, 11, 10 };
        foreach (var i in order) Assert.Equal(i, o.Int("k" + i));
        Assert.False(o.Has("k24"));
        Assert.Equal(7, o.Int("k7"));
    }

    /// <summary>重複キーは上書き（位置は初回のまま）。入れ子の中のオブジェクトと配列が取り違えられない。</summary>
    [Fact]
    public void DuplicateKeys_And_Nesting_KeepTheirPlaces()
    {
        var json = "{\"a\":1,\"b\":[{\"x\":[1,{\"y\":2}],\"z\":3},[4,[5]]],\"a\":9,\"c\":{}}";
        var o = JsonValue.Parse(json).AsObject();
        Assert.Equal(3, o.Count);
        Assert.Equal(9, o.Int("a"));
        Assert.Equal("{\"a\":9,\"b\":[{\"x\":[1,{\"y\":2}],\"z\":3},[4,[5]]],\"c\":{}}", o.ToString());
    }

    /// <summary>エスケープのあるキー・長いキーは使い回しの外（従来の道）でも同じに読める。</summary>
    [Fact]
    public void EscapedAndLongKeys_StillParse()
    {
        var longKey = new string('k', 60);
        var o = JsonValue.Parse("{\"a\\\"b\":1,\"" + longKey + "\":2}").AsObject();
        Assert.Equal(1, o.Int("a\"b"));
        Assert.Equal(2, o.Int(longKey));
    }
}
