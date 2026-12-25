using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>歴代大会の県Id 0（北海道）を「不明」と取り違えない（issue #2928）。</summary>
public sealed class TournamentHistoryPrefectureTests
{
    private const int Kanagawa = 13;

    private static TournamentHistoryEntry E(int pref) =>
        new(1, TournamentKind.Summer, "3回戦", false, 1, "x", pref);

    [Fact]
    public void Hokkaido_BakedZero_StaysHokkaidoAfterTransfer()
        => Assert.Equal(0, TournamentHistoryPrefecture.Resolve(E(0), hasTransferred: true, Kanagawa));

    [Fact]
    public void Unknown_ReadsAsCurrentPrefecture()
    {
        Assert.Equal(Kanagawa, TournamentHistoryPrefecture.Resolve(E(TournamentHistoryEntry.UnknownPrefecture), true, Kanagawa));
        Assert.Equal(Kanagawa, TournamentHistoryPrefecture.Resolve(E(TournamentHistoryEntry.UnknownPrefecture), false, Kanagawa));
    }

    [Fact]
    public void LegacyZero_WithoutTransfer_ReadsAsCurrentPrefecture()
        => Assert.Equal(Kanagawa, TournamentHistoryPrefecture.Resolve(E(0), hasTransferred: false, Kanagawa));

    [Fact]
    public void BakedPrefecture_IsKept()
        => Assert.Equal(12, TournamentHistoryPrefecture.Resolve(E(12), true, Kanagawa));

    [Fact]
    public void Save_DistinguishesZeroFromUnknown_AndOldSaveWithoutPrefIsUnknown()
    {
        var h = new TournamentHistory();
        h.Add(E(0));
        h.Add(E(TournamentHistoryEntry.UnknownPrefecture));
        var json = TournamentHistorySaves.ToJson(h).ToString();
        var loaded = new TournamentHistory();
        TournamentHistorySaves.RestoreInto(loaded, (JsonArray)JsonValue.Parse(json));
        Assert.Equal(0, loaded.Entries[0].PrefectureId);
        Assert.Equal(TournamentHistoryEntry.UnknownPrefecture, loaded.Entries[1].PrefectureId);

        var old = "[{\"year\":1,\"kind\":\"Summer\",\"reached\":\"3回戦\",\"champion\":false,\"championId\":1,\"championName\":\"x\"}]";
        var oldLoaded = new TournamentHistory();
        TournamentHistorySaves.RestoreInto(oldLoaded, (JsonArray)JsonValue.Parse(old));
        Assert.Equal(TournamentHistoryEntry.UnknownPrefecture, oldLoaded.Entries[0].PrefectureId);
    }
}
