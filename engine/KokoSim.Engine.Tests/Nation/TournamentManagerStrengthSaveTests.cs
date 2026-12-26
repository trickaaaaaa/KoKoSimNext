using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>大会に入ったときの自校の強さがセーブを往復する（issue #3012）。項目の無い旧セーブも読める。</summary>
public sealed class TournamentManagerStrengthSaveTests
{
    [Fact]
    public void ManagerStrength_RoundTrips()
    {
        var json = TournamentSaves.ToJson(new TournamentSaveState { Title = "t", ManagerStrength = 47.25 });
        var back = TournamentSaves.FromJson(JsonValue.Parse(json.ToString()))!;
        Assert.Equal(47.25, back.ManagerStrength);
    }

    [Fact]
    public void WithoutManagerStrength_KeyIsAbsent_AndReadsAsNull()
    {
        var json = TournamentSaves.ToJson(new TournamentSaveState { Title = "t" });
        Assert.DoesNotContain("managerStrength", json.ToString());   // 旧版と同じ形
        Assert.Null(TournamentSaves.FromJson(JsonValue.Parse(json.ToString()))!.ManagerStrength);
    }
}
