using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Stats;
using Xunit;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>通算成績の0の欄を書かない（issue #2190）。省いた形も旧い全部書いた形も同じ成績に戻ること。</summary>
public sealed class StatsSavesZeroOmitTests
{
    private static StatBook MakeBook()
    {
        var book = new StatBook();
        var batter = book.GetOrCreate(1);
        batter.Batting.Restore(10, 40, 35, 12, 3, 1, 2, 9, 4, 1, 7, 2, 1, 6, 0);
        batter.Batting.RestorePhysical(30, 2400.5, 310.25, 151.5, 98.0, 3, 4, 1);

        var pitcher = book.GetOrCreate(2);
        pitcher.Pitching.Restore(5, 3, 60, 80, 20, 9, 8, 30, 6, 1, 700, 2);
        pitcher.Pitching.RestorePhysical(400, 56000.5, 148.0, 12, 21);
        pitcher.Pitching.RestorePitchType(PitchType.Slider, 20, 4, 0);
        pitcher.Pitching.RestorePitchType(PitchType.Fork, 10, 0, 1);
        pitcher.Fielding.Restore(2);

        book.GetOrCreate(3);   // 全部0の選手（出場なし）
        return book;
    }

    private static string Dump(StatBook b) => StatsSaves.BookToJson(b).ToString();

    [Fact]
    public void ZeroFields_AreNotWritten()
    {
        var json = StatsSaves.BookToJson(MakeBook());
        var players = json.Arr("players");

        var batter = players.Obj(0);
        Assert.True(batter.Has("bat"));
        Assert.False(batter.Has("pit"));
        Assert.False(batter.Has("fld"));
        Assert.False(batter.Obj("bat").Has("sf"));   // 0の欄はキーごと無い
        Assert.True(batter.Obj("bat").Has("hr"));

        var pitcher = players.Obj(1);
        Assert.False(pitcher.Has("bat"));
        Assert.Equal(2, pitcher.Obj("pit").Arr("byPitch").Count);
        Assert.False(pitcher.Obj("pit").Arr("byPitch").Obj(0).Has("hr"));

        var idle = players.Obj(2);
        Assert.Equal(new[] { "id" }, idle.Keys);
    }

    [Fact]
    public void OmittedForm_RoundTripsToSameStats()
    {
        var original = MakeBook();
        var loaded = new StatBook();
        StatsSaves.RestoreBookInto(loaded, (JsonObject)JsonValue.Parse(Dump(original)));

        Assert.Equal(Dump(original), Dump(loaded));
        var b = loaded.Get(1)!.Batting;
        Assert.Equal(2, b.HomeRuns);
        Assert.Equal(151.5, b.MaxExitVelocityKmh);
        Assert.Equal(0, loaded.Get(1)!.Pitching.Games);
        var p = loaded.Get(2)!.Pitching;
        Assert.Equal(700, p.Pitches);
        Assert.Equal(2, p.BattingAgainstByPitch.Count);
        Assert.Equal(1, p.BattingAgainstByPitch[PitchType.Fork].HomeRuns);
        Assert.Equal(2, loaded.Get(2)!.Fielding.Errors);
        Assert.NotNull(loaded.Get(3));
        Assert.Equal(0, loaded.Get(3)!.Batting.PlateAppearances);
    }

    [Fact]
    public void OldFullForm_StillLoads()
    {
        const string old =
            "{\"players\":[" +
            "{\"id\":1,\"bat\":{\"g\":10,\"pa\":40,\"ab\":35,\"h\":12,\"2b\":3,\"3b\":1,\"hr\":2,\"rbi\":9,\"bb\":4,\"hbp\":1,\"so\":7,\"sb\":2,\"cs\":1,\"r\":6,\"sf\":0,\"sh\":0,\"bbn\":30,\"evs\":2400.5,\"las\":310.25,\"mev\":151.5,\"lhr\":98,\"mh\":3,\"mrbi\":4,\"mhr\":1}," +
            "\"pit\":{\"g\":0,\"gs\":0,\"outs\":0,\"bf\":0,\"h\":0,\"r\":0,\"er\":0,\"so\":0,\"bb\":0,\"hb\":0,\"np\":0,\"hra\":0,\"vn\":0,\"vs\":0,\"mv\":0,\"mso\":0,\"mouts\":0,\"byPitch\":[]}," +
            "\"fld\":{\"e\":0}}," +
            "{\"id\":2,\"bat\":{\"g\":0,\"pa\":0,\"ab\":0,\"h\":0,\"2b\":0,\"3b\":0,\"hr\":0,\"rbi\":0,\"bb\":0,\"hbp\":0,\"so\":0,\"sb\":0,\"cs\":0,\"r\":0,\"sf\":0}," +
            "\"pit\":{\"g\":5,\"gs\":3,\"outs\":60,\"bf\":80,\"h\":20,\"r\":9,\"er\":8,\"so\":30,\"bb\":6,\"hb\":1,\"np\":700,\"hra\":2,\"vn\":400,\"vs\":56000.5,\"mv\":148,\"mso\":12,\"mouts\":21," +
            "\"byPitch\":[{\"type\":\"Slider\",\"ab\":20,\"h\":4,\"hr\":0},{\"type\":\"Fork\",\"ab\":10,\"h\":0,\"hr\":1}]}," +
            "\"fld\":{\"e\":2}}," +
            "{\"id\":3,\"bat\":{\"g\":0,\"pa\":0,\"ab\":0,\"h\":0,\"2b\":0,\"3b\":0,\"hr\":0,\"rbi\":0,\"bb\":0,\"hbp\":0,\"so\":0,\"sb\":0,\"cs\":0,\"r\":0,\"sf\":0}," +
            "\"pit\":{\"g\":0,\"gs\":0,\"outs\":0,\"bf\":0,\"h\":0,\"r\":0,\"er\":0,\"so\":0,\"bb\":0,\"hb\":0,\"np\":0,\"hra\":0,\"byPitch\":[]},\"fld\":{\"e\":0}}" +
            "]}";

        var loaded = new StatBook();
        StatsSaves.RestoreBookInto(loaded, (JsonObject)JsonValue.Parse(old));
        Assert.Equal(Dump(MakeBook()), Dump(loaded));
    }
}
