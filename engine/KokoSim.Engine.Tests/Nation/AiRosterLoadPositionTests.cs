using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>#2959: ロードの前後で AI校の控え野手の守備位置（と打順）が一致する。</summary>
public sealed class AiRosterLoadPositionTests
{
    [Fact]
    public void TeamFor_BenchAndOrder_MatchAfterSaveLoad()
    {
        var deps = new AiRosterDeps();
        var before = new NationRosters(deps);
        var after = new NationRosters(deps);
        var schools = Enumerable.Range(1, 40)
            .Select(i => new School { Id = i, Name = "架空" + i, PrefectureId = 1 + i % 47, Strength = 35 + i, Fame = 40 })
            .ToList();
        foreach (var s in schools) before.GetOrBootstrap(s, 2);

        var json = JsonValue.Parse(RosterBlobSaves.ToJson(before.Snapshot()).ToString()).AsObject();
        foreach (var r in RosterBlobSaves.FromJson(json)) after.RestoreRoster(r);

        foreach (var s in schools)
        {
            var a = before.PeekTeamFor(s, 2);
            var b = after.PeekTeamFor(s, 2);
            Assert.Equal(
                a.BattingOrder.Concat(a.Reserves).Select(p => (p.SourceId, p.UniformNumber, p.Position)),
                b.BattingOrder.Concat(b.Reserves).Select(p => (p.SourceId, p.UniformNumber, p.Position)));
        }
    }
}
