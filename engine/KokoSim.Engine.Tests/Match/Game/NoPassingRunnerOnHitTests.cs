using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 安打で、前の走者が塁に残っているのに後ろの走者が追い越して生還しない（issue #2567・設計書12 §3.5）。
/// 検査: 得点した走者より前の塁に居た走者が、塁上に残っていない（得点・アウト・押し出しのどれかで片付く）。
/// </summary>
public sealed class NoPassingRunnerOnHitTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();

    /// <summary>外野前に落ちるフライ（読みあり）。落下点・滞空・処理・肩・際どさを振る。</summary>
    private static HomePlayContext Context(double x, double z, double fieldedAt, int arm, double aggression, double catchMargin)
    {
        var landing = new Vector3D(x, 0, z);
        var situation = new HomePlaySituation(
            new Vector3D(x + 1, 0, z + 2), fieldedAt, new Player { ArmStrength = arm }.ToFielder().ThrowSpeedMps);
        return new HomePlayContext(Field, situation, new TacticsCoefficients(), aggression, DefenseDepth.Normal, IsFly: true,
            FlyRead: new FlyReadSituation(landing, fieldedAt - 0.3, catchMargin));
    }

    private static int CountPassing(PlateAppearanceResult result, bool r1, bool r2, bool r3, out int scoredTotal)
    {
        var passing = 0; scoredTotal = 0;
        for (var seed = 0; seed < 1500; seed++)
        {
            var rng = new Xoshiro256Random((ulong)(seed + 1));
            var bases = new BaseState();
            var runners = new Player?[4];
            if (r1) bases.First = runners[1] = new Player { Speed = 50, Baserunning = 50 };
            if (r2) bases.Second = runners[2] = new Player { Speed = 50, Baserunning = 50 };
            if (r3) bases.Third = runners[3] = new Player { Speed = 50, Baserunning = 50 };
            var home = Context(x: seed % 3 * 10 - 10, z: 40 + seed % 7 * 4, fieldedAt: 3.3 + seed % 5 * 0.2, arm: 40 + seed % 4 * 10, aggression: 0.3 + seed % 3 * 0.3, catchMargin: -0.6 + seed % 4 * 0.2);
            var res = BaserunningModel.ApplyDetailed(bases, result, new Player(), 0, C, rng, collectMoves: true, home);
            scoredTotal += res.Runs;
            var onBase = new[] { bases.First, bases.Second, bases.Third };
            foreach (var m in res.Moves.Where(m => m.ToBase == 4 && !m.Out))
                for (var b = m.FromBase + 1; b <= 3; b++)
                    if (runners[b] is { } ahead && onBase.Any(p => ReferenceEquals(p, ahead))) passing++;
        }
        return passing;
    }

    [Theory]
    [InlineData(PlateAppearanceResult.Single, false, true, true)]
    [InlineData(PlateAppearanceResult.Single, true, true, true)]
    [InlineData(PlateAppearanceResult.Single, true, false, true)]
    [InlineData(PlateAppearanceResult.Double, true, true, false)]
    [InlineData(PlateAppearanceResult.Double, true, true, true)]
    [InlineData(PlateAppearanceResult.Double, true, false, true)]
    public void ScoredRunner_NeverPassesRunnerStillOnBase(PlateAppearanceResult result, bool r1, bool r2, bool r3)
    {
        Assert.Equal(0, CountPassing(result, r1, r2, r3, out var scored));
        Assert.True(scored > 0, "検査が空振りしていない（得点が出る場面が含まれる）");
    }
}
