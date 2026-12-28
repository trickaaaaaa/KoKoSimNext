using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 年度替わり・節目成長の学校ごとの処理を並列にしても、逐次と1ビットも変わらない（issue #3151・不変条件#2）。
/// 学校ごとのロスターは互いの状態を読み書きしない＝順序に依らない。
/// </summary>
public sealed class NationRostersParallelTests
{
    private const int SchoolCount = 80;

    private static School MakeSchool(int id)
        => new() { Id = id, Name = $"校{id}", PrefectureId = 1 + id % 47, Strength = 35 + id % 50, Fame = 50 };

    private static readonly JsonSerializerOptions Json = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    private static string Fingerprint(NationRosters nr)
    {
        var sb = new StringBuilder();
        foreach (var r in nr.Snapshot())
        {
            sb.Append(r.SchoolId).Append(':').Append(r.NextPlayerId).Append('\n');
            foreach (var p in r.Players.OrderBy(p => p.Id))
            {
                sb.Append(p.Id).Append('|').Append(p.Grade).Append('|').Append(p.PendingBudget.ToString("R"))
                  .Append('|').Append(p.PendingPitchBudget.ToString("R")).Append('|')
                  .Append(JsonSerializer.Serialize(p.Snapshot, Json)).Append('\n');
            }
        }
        return sb.ToString();
    }

    private static string Run(bool parallel, bool dropSomeSchools = false)
    {
        var schools = Enumerable.Range(1, SchoolCount).Select(MakeSchool).ToDictionary(s => s.Id);
        var nr = new NationRosters(new AiRosterDeps { SeedMix = 77 });
        nr.BootstrapAll(schools.Values, 2);
        School? ById(int id) => (!dropSomeSchools || id % 5 != 0) && schools.TryGetValue(id, out var s) ? s : null;

        var log = new List<string>();
        for (var year = 2; year <= 4; year++)
        {
            foreach (var s in schools.Values) AiRosterCycle.RetireGraduates(nr.GetOrBootstrap(s, year));
            nr.ApplyGrowthNodeExisting(AiGrowthNode.Summer, ById, year, parallel);
            nr.ApplyGrowthNodeExisting(AiGrowthNode.Autumn, ById, year, parallel);
            nr.ApplyGrowthNodeExisting(AiGrowthNode.Winter, ById, year, parallel);
            log.Add(Fingerprint(nr));
            nr.BeginExistingYear(ById, year + 1, parallel);
            log.Add(Fingerprint(nr));
        }
        return string.Join("\n#\n", log);
    }

    [Fact]
    public void ParallelAndSequential_ProduceIdenticalRosters()
    {
        var seq = Run(parallel: false);
        var par = Run(parallel: true);
        Assert.Equal(seq.Length, par.Length);
        Assert.True(seq == par, "並列の結果が逐次と違う");
    }

    [Fact]
    public void Parallel_IsRepeatable()
        => Assert.True(Run(parallel: true) == Run(parallel: true));

    /// <summary>学校が引けない（一部の学校だけ計画・年度替わりを飛ばす）経路も、逐次と1ビット一致する。</summary>
    [Fact]
    public void UnresolvedSchools_ParallelMatchesSequential()
        => Assert.True(Run(parallel: false, dropSomeSchools: true) == Run(parallel: true, dropSomeSchools: true));
}
