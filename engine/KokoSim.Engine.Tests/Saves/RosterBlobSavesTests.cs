using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Binary;
using KokoSim.Engine.Saves.Json;
using Xunit;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>
/// 全国ロスターの詰めたバイト列（v61・issue #2192）。中身が往復で変わらないことは、今までの書き方
/// （<see cref="AiRosterSaves.SchoolRosterToJson"/>＝キー付きの JSON）で書いた文字列を前後で突き合わせて確かめる。
/// </summary>
public sealed class RosterBlobSavesTests
{
    private const int Year = 4;

    private static List<AiSchoolRoster> Rosters(int schools = 6)
    {
        var nation = SaveTestFixtures.BuildNation();
        var rosters = new NationRosters(new AiRosterDeps());
        foreach (var s in nation.InPrefecture(13).Take(schools)) rosters.GetOrBootstrap(s, Year);
        return rosters.Snapshot().ToList();
    }

    private static string Legacy(IEnumerable<AiSchoolRoster> rosters)
        => string.Join("\n", rosters.OrderBy(r => r.SchoolId).Select(r => AiRosterSaves.SchoolRosterToJson(r).ToString()));

    [Fact]
    public void RoundTrip_KeepsEveryPlayerExactly()
    {
        var rosters = Rosters();
        var json = RosterBlobSaves.ToJson(rosters);
        var back = RosterBlobSaves.FromJson(JsonValue.Parse(json.ToString()).AsObject());
        Assert.Equal(Legacy(rosters), Legacy(back));
        Assert.Equal(rosters.OrderBy(r => r.SchoolId).Select(r => r.NextPlayerId), back.Select(r => r.NextPlayerId));
        // 生成された名簿は隠し能力・球種・スキルを持つ（往復の検査が空回りしていない）。
        Assert.Contains(back.SelectMany(r => r.Players), p => p.Snapshot.Hidden.Count > 0);
        Assert.Contains(back.SelectMany(r => r.Players), p => p.Snapshot.Pitching.Repertoire is { Count: > 0 });
        // 隠し能力は投手能力の写しにも同じものが入る（Player.WithHidden と同じ）。
        Assert.All(back.SelectMany(r => r.Players), p => Assert.Equal(p.Snapshot.Hidden, p.Snapshot.Pitching.Hidden));
    }

    /// <summary>
    /// 球質タイプの上乗せを当てた割合（#2535）が、詰めたバイト列・今までの JSON・再生データが使うキー付きの JSON の3つとも往復する。
    /// 落ちると全量差し引きになる。
    /// </summary>
    [Fact]
    public void PitcherArchetypeWeight_SurvivesAllFormats()
    {
        var rosters = Rosters(2);
        var src = rosters[0].Players[0];
        var snap = src.Snapshot with
        {
            Pitching = src.Snapshot.Pitching with { Archetype = PitcherArchetype.Flamethrower, ArchetypeWeight = 0.6 },
        };
        var aps = new int[Enum.GetValues(typeof(FieldPosition)).Length];
        for (var i = 0; i < aps.Length; i++) aps[i] = src.Aptitudes[i];
        var typed = new AiPlayer(src.Id, src.EnrollmentYearIndex, aps, src.Phenom, src.Grade, snap);
        var players = rosters[0].Players.ToList();
        players[0] = typed;
        var swapped = new List<AiSchoolRoster> { new(rosters[0].SchoolId, players, rosters[0].NextPlayerId) };

        var viaBlob = RosterBlobSaves.FromJson(JsonValue.Parse(RosterBlobSaves.ToJson(swapped).ToString()).AsObject());
        Assert.Equal(PitcherArchetype.Flamethrower, viaBlob[0].Players[0].Snapshot.Pitching.Archetype);
        Assert.Equal(0.6, viaBlob[0].Players[0].Snapshot.Pitching.ArchetypeWeight, 1e-9);

        var viaJson = AiRosterSaves.SchoolRosterFromJson(JsonValue.Parse(AiRosterSaves.SchoolRosterToJson(swapped[0]).ToString()).AsObject());
        Assert.Equal(PitcherArchetype.Flamethrower, viaJson.Players[0].Snapshot.Pitching.Archetype);
        Assert.Equal(0.6, viaJson.Players[0].Snapshot.Pitching.ArchetypeWeight, 1e-9);

        var viaKeyed = PlayerSaves.PlayerFromJson(JsonValue.Parse(PlayerSaves.ToJson(snap).ToString()).AsObject());
        Assert.Equal(PitcherArchetype.Flamethrower, viaKeyed.Pitching.Archetype);
        Assert.Equal(0.6, viaKeyed.Pitching.ArchetypeWeight, 1e-9);
    }

    [Fact]
    public void SaveCodec_WritesTheBlob_AndReadsItBack()
    {
        var rosters = Rosters(3);
        var json = SaveCodec.Serialize(new SaveState { NationRosters = rosters });
        Assert.IsType<JsonObject>(JsonValue.Parse(json).AsObject()["nationRosters"]);
        Assert.True(SaveCodec.TryDeserialize(json, out var s, out var err), err);
        Assert.Equal(Legacy(rosters), Legacy(s.NationRosters));
        Assert.Equal(json, SaveCodec.Serialize(s));
    }

    /// <summary>v60 以前（名簿が配列）のセーブも今までどおり読める。</summary>
    [Fact]
    public void OldArrayForm_StillLoads()
    {
        var rosters = Rosters(3);
        var root = JsonValue.Parse(SaveCodec.Serialize(new SaveState { NationRosters = rosters })).AsObject();
        var legacy = new JsonArray();
        foreach (var r in rosters.OrderBy(r => r.SchoolId)) legacy.Add(AiRosterSaves.SchoolRosterToJson(r));
        root.Add("nationRosters", legacy);
        root.Add("version", 60);
        Assert.True(SaveCodec.TryDeserialize(root.ToString(), out var s, out var err), err);
        Assert.Equal(Legacy(rosters), Legacy(s.NationRosters));
    }

    /// <summary>知らない項目は読み飛ばし、無い項目は既定値で読む（項目を足しても版を上げずに済む）。</summary>
    [Fact]
    public void UnknownField_IsSkipped_AndMissingField_ReadsTheDefault()
    {
        var rosters = Rosters(2);
        var o = RosterBlobSaves.ToJson(rosters);
        var fields = o.Arr("fields");
        var at = Enumerable.Range(0, fields.Count).Single(i => fields.Str(i) == "contact");
        fields.Set(at, JsonValue.Of("aFieldFromTheFuture"));

        var back = RosterBlobSaves.FromJson(JsonValue.Parse(o.ToString()).AsObject());

        var defaults = new Player();
        Assert.All(back.SelectMany(r => r.Players), p => Assert.Equal(defaults.Contact, p.Snapshot.Contact));
        // ほかの項目はずれない。
        var original = rosters.OrderBy(r => r.SchoolId).SelectMany(r => r.Players).ToList();
        var read = back.SelectMany(r => r.Players).ToList();
        Assert.Equal(original.Select(p => p.Snapshot.Power), read.Select(p => p.Snapshot.Power));
        Assert.Equal(original.Select(p => p.Snapshot.Name), read.Select(p => p.Snapshot.Name));
    }

    /// <summary>小数は往復で1ビットも変わらない（短い小数を整数＋桁で書く道も、8 バイトの道も）。</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.1)]
    [InlineData(130.59)]
    [InlineData(2.6249998211860657)]
    [InlineData(-0.01195609430013369)]
    [InlineData(0.30000000000000004)]
    [InlineData(1e-300)]
    [InlineData(123456789012345.0)]
    [InlineData(double.MaxValue)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-5.0)]
    public void Doubles_RoundTripBitForBit(double v)
    {
        var w = new BlobWriter();
        w.Double(v);
        var r = new BlobReader(w.ToArray());
        var back = r.Value().AsDouble(double.NaN);
        Assert.Equal(BitConverter.DoubleToInt64Bits(v), BitConverter.DoubleToInt64Bits(back));
        Assert.True(r.AtEnd);
    }

    /// <summary>-0 は短い道に乗せず 8 バイトで書く（InlineData では 0.0 と同じ扱いになるので別に置く）。</summary>
    [Fact]
    public void NegativeZero_RoundTripsBitForBit() => Doubles_RoundTripBitForBit(-0.0);

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(63L)]
    [InlineData(-64L)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void Integers_RoundTrip(long v)
    {
        var w = new BlobWriter();
        w.Int(v);
        Assert.Equal(v, new BlobReader(w.ToArray()).Value().Int);
    }

    /// <summary>壊れた塊はセーブ全体を「読めないセーブ」にする（例外で落ちない）。</summary>
    [Fact]
    public void CorruptBlob_FailsTheLoad_WithoutThrowing()
    {
        var root = JsonValue.Parse(SaveCodec.Serialize(new SaveState { NationRosters = Rosters(1) })).AsObject();
        var school = root.Obj("nationRosters").Arr("schools").Obj(0);
        var bytes = Convert.FromBase64String(school.Str("blob")!);
        school.Add("blob", Convert.ToBase64String(bytes.Take(bytes.Length / 2).ToArray()));
        Assert.False(SaveCodec.TryDeserialize(root.ToString(), out _, out var err));
        Assert.False(string.IsNullOrEmpty(err));
    }

    private static byte[] DeepNest(int depth)
    {
        var b = new List<byte> { 0x00 };                       // 文字の表0件
        for (var i = 0; i < depth; i++) { b.Add(0x04); b.Add(0x02); }   // 要素1つの並び
        b.Add(0x00);
        return b.ToArray();
    }

    /// <summary>深い入れ子は FormatException（StackOverflow でゲームごと落ちない・#2555）。</summary>
    [Fact]
    public void DeepNesting_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() => RosterBlobSaves.SchoolFromBytes(DeepNest(50000), Array.Empty<int>()));
        // 上限ちょうどは読める。
        var r = new BlobReader(DeepNest(BlobReader.MaxDepth));
        r.Value();
        Assert.True(r.AtEnd);
        Assert.Throws<FormatException>(() => new BlobReader(DeepNest(BlobReader.MaxDepth + 1)).Value());
    }

    /// <summary>文字の表の数・選手の人数が残りバイト数を超える塊は FormatException。</summary>
    [Fact]
    public void HugeCounts_ThrowFormatException()
    {
        var huge = new byte[] { 0x80, 0x80, 0x80, 0x80, 0x08 };   // 2^30
        Assert.Throws<FormatException>(() => new BlobReader(huge));
        // 表0件・見出しは Null・人数が巨大。
        var players = new List<byte> { 0x00, 0x00 };
        players.AddRange(huge);
        Assert.Throws<FormatException>(() => RosterBlobSaves.SchoolFromBytes(players.ToArray(), Array.Empty<int>()));
    }

    /// <summary>文字の長さが int の上限付近でも、足し算が桁あふれせず FormatException になる（#3002-7）。</summary>
    [Fact]
    public void HugeStringLength_ThrowsFormatException_NotArgumentOutOfRange()
    {
        var bytes = new byte[] { 0x02, 0xFE, 0xFF, 0xFF, 0xFF, 0x0F };   // 表1件・長さが int.MaxValue
        Assert.Throws<FormatException>(() => new BlobReader(bytes));
    }

    /// <summary>塊が深い入れ子のセーブは、例外で落ちず「読めないセーブ」になる。</summary>
    [Fact]
    public void DeepNestedBlob_FailsTheLoad_WithoutThrowing()
    {
        var root = JsonValue.Parse(SaveCodec.Serialize(new SaveState { NationRosters = Rosters(1) })).AsObject();
        var school = root.Obj("nationRosters").Arr("schools").Obj(0);
        school.Add("blob", Convert.ToBase64String(DeepNest(50000)));
        Assert.False(SaveCodec.TryDeserialize(root.ToString(), out _, out var err));
        Assert.False(string.IsNullOrEmpty(err));
    }

    /// <summary>デバッグ用の書き出し（Balance の save-json）は、名簿をキー付きの配列に戻す。</summary>
    [Fact]
    public void ReadableJson_ExpandsTheRosters()
    {
        var rosters = Rosters(2);
        var readable = JsonValue.Parse(SaveCodec.ToReadableJson(SaveCodec.Serialize(new SaveState { NationRosters = rosters }))).AsObject();
        var arr = Assert.IsType<JsonArray>(readable["nationRosters"]);
        // 選手の能力は名前のキー付き（配列でない）・隠し能力は選手ごとに出て学校の見出しは無い。
        var first = arr.Items.First().AsObject().Arr("players").Items.First().AsObject();
        var snap = Assert.IsType<JsonObject>(first["snapshot"]);
        Assert.True(snap.Has("contact") && snap.Has("power"));
        Assert.All(arr.Items, v => Assert.False(v.AsObject().Has("hk")));
        // 書き出したものも読める（v60 までの形）。
        Assert.True(SaveCodec.TryDeserialize(readable.ToString(), out var s, out var err), err);
        Assert.Equal(Legacy(rosters), Legacy(s.NationRosters));
    }

    /// <summary>隠し能力をまとめて作る道は、1つずつ足す道と同じものを作る（順でない・重複のある並びは足す道に落ちる）。</summary>
    [Theory]
    [InlineData("a,b,c")]
    [InlineData("c,a,b")]
    [InlineData("a,a,b")]
    [InlineData("")]
    public void HiddenTraits_FromSorted_MatchesWith(string list)
    {
        var ids = list.Length == 0 ? Array.Empty<string>() : list.Split(',');
        var values = ids.Select((_, i) => 0.5 + i).ToArray();
        var expected = HiddenTraits.Empty;
        for (var i = 0; i < ids.Length; i++) expected = expected.With(ids[i], values[i]);
        var actual = HiddenTraits.FromSorted(ids, values);
        Assert.Equal(expected, actual);
        Assert.Equal(expected.ToFingerprint(), actual.ToFingerprint());
        Assert.Throws<ArgumentException>(() => HiddenTraits.FromSorted(new[] { "a" }, new[] { double.NaN }));
    }
}
