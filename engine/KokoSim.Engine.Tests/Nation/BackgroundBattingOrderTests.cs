using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Replay;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 相手校の打順の調子による並べ替え（issue #48）が、自校の相手としても他校どうしの裏試合でも同じ入口
/// （<see cref="EnemyAiFactory.PrepareTeam"/>）を通ること（issue #2988・設計書11 §5）。
/// 同じ学校・同じ年度なら、自校の相手としての打順（Shell の PlayerMatchResolver.BuildOpponentTeam と同じ式）と
/// 裏試合で実際に使われた打順が一致する。
/// </summary>
public sealed class BackgroundBattingOrderTests
{
    private const ulong SeedMix = 0xABCDEF12_3456789AUL;
    private const int YearIndex = 2;

    private sealed class Collector : IMatchReplayCollector
    {
        public readonly List<MatchReplayRecord> Records = new();
        public NotableReason Evaluate(School away, School home) => NotableReason.Koshien;
        public void Collect(MatchReplayRecord record) => Records.Add(record);
    }

    private static School Sch(int id)
        => new()
        {
            Id = id, Name = $"校{id}", PrefectureId = 13, Strength = 40 + (id * 37) % 45,
            TacticalSense = 40 + (id * 17) % 55,
        };

    private static IEnumerable<string> Order(Team t) => t.BattingOrder.Select(p => $"{p.UniformNumber}:{p.Name}");

    [Fact]
    public void BackgroundMatch_UsesSameBattingOrder_AsOpponentOfManagerTeam()
    {
        var deps = new AiRosterDeps { SeedMix = SeedMix };
        var collector = new Collector();
        var bg = new BackgroundMatchResolver(
            new NationRosters(deps), new GameContext(), YearIndex, brains: new EnemyAiBrainFactory(), replays: collector);
        var expectedRosters = new NationRosters(deps);

        var reorderedCount = 0;
        for (var i = 0; i < 40; i++)
        {
            var away = Sch(3000 + 2 * i);
            var home = Sch(3001 + 2 * i);
            bg.Resolve(away, home, new Xoshiro256Random((ulong)(i + 1)));
            var record = collector.Records[^1];

            foreach (var (school, spec) in new[] { (away, record.Away), (home, record.Home) })
            {
                var raw = expectedRosters.TeamFor(school, YearIndex, null, null, null);
                // 自校の相手としての組み方（PlayerMatchResolver.BuildOpponentTeam と同じ入口・同じ種）。
                var expected = EnemyAiFactory.PrepareTeam(
                    raw, EnemyAiFactory.BrainFor(school), school.Id, YearIndex, SeedMix);
                Assert.Equal(Order(expected), Order(spec.Team));
                Assert.Equal(expected.StartingPitcher?.Name, spec.Team.StartingPitcher?.Name);
                if (!Order(expected).SequenceEqual(Order(raw))) reorderedCount++;
            }
        }

        // 並べ替えが一度も起きないと上の一致は能力順どうしの一致にすぎない＝裏試合でも実際に並べ替わっていること。
        Assert.True(reorderedCount > 0, "調子による並べ替えが1校も起きなかった");
    }
}
