using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>一・三塁・内野前進の内野ゴロ（issue #2568）。無死は二塁へ投げず本塁の勝負を先に見る。</summary>
public sealed class InfieldInFirstAndThirdTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();

    private static HomePlayContext Grounder(
        DefenseDepth depth, FieldPosition role, double x, double z, double fieldedAt = 1.3, double batterToFirst = 4.3)
        => new(Field,
            new HomePlaySituation(new Vector3D(x, 0, z), fieldedAt, new Player { ArmStrength = 50 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.5, depth, IsFly: false, BatterToFirstSeconds: batterToFirst, FielderRole: role);

    private static (int Runs, int ExtraOuts, bool BatterSafe, System.Collections.Generic.IReadOnlyList<RunnerMove> Moves) Play(
        HomePlayContext home, int outs, IRandomSource rng, int speed = 50)
    {
        var bases = new BaseState
        {
            First = new Player { Speed = speed, Baserunning = speed },
            Third = new Player { Speed = speed, Baserunning = speed },
        };
        var (runs, extra, _, safe, _, moves) = BaserunningModel.ApplyDetailed(
            bases, PlateAppearanceResult.InPlayOut, new Player { Speed = 50 }, outs, C, rng, collectMoves: true, home);
        return (runs, extra, safe, moves);
    }

    [Fact]
    public void NoOuts_InfieldIn_AverageRunner_HoldsAtThirdAndNeverForcesAtSecond()
    {
        // 送るかどうかは乱数を引かずに決まる＝全員50の三塁走者は毎回自重（本塁の勝負で見送る）。
        var rng = new Xoshiro256Random(2568);
        for (var i = 0; i < 400; i++)
        {
            var r = Play(Grounder(DefenseDepth.In, FieldPosition.SecondBase, 8, 28), outs: 0, rng);
            Assert.DoesNotContain(r.Moves, m => m.Out && m.ToBase == 2);
            Assert.DoesNotContain(r.Moves, m => m.FromBase == 3);
            Assert.Equal(0, r.Runs);
        }
    }

    [Fact]
    public void NoOuts_InfieldIn_FastRunner_ChallengesHome_NeverForcesAtSecond()
    {
        // 快足の三塁走者は本塁へ突入＝生還も本塁アウトも出る。二塁へは投げない。
        var rng = new Xoshiro256Random(25683);
        int scored = 0, gunned = 0;
        for (var i = 0; i < 400; i++)
        {
            var r = Play(Grounder(DefenseDepth.In, FieldPosition.SecondBase, 0, 35), outs: 0, rng, speed: 85);
            Assert.DoesNotContain(r.Moves, m => m.Out && m.ToBase == 2);
            var lead = r.Moves.FirstOrDefault(m => m.FromBase == 3);
            if (lead is null) continue;
            if (lead.Out) gunned++; else scored++;
        }
        Assert.True(scored > 0, "快足の走者が一度も生還しない（本塁の勝負が消えている）");
        Assert.True(gunned > 0, "快足の走者が一度も本塁で刺されない（本塁の勝負が消えている）");
    }

    [Fact]
    public void NoOuts_NormalDepth_StillTurnsTheDoublePlay()
    {
        var rng = new Xoshiro256Random(25681);
        int forced = 0;
        for (var i = 0; i < 400; i++)
        {
            var r = Play(Grounder(DefenseDepth.Normal, FieldPosition.SecondBase, 8, 28), outs: 0, rng);
            if (r.Moves.Any(m => m.Out && m.FromBase == 1)) forced++;
        }
        Assert.True(forced > 100, $"通常守備の併殺が消えている（{forced}/400）");
    }

    [Fact]
    public void OneOut_InfieldIn_EasyDoublePlay_EndsTheInningWithoutARun()
    {
        var rng = new Xoshiro256Random(25682);
        int dp = 0, n = 400;
        for (var i = 0; i < n; i++)
        {
            var r = Play(Grounder(DefenseDepth.In, FieldPosition.Shortstop, -4, 37, fieldedAt: 1.2, batterToFirst: 5.0), outs: 1, rng, speed: 80);
            if (1 + r.ExtraOuts + (r.BatterSafe ? 0 : 1) < 3) continue;
            dp++;
            Assert.Equal(0, r.Runs);
        }
        Assert.True(dp > n * 0.7, $"確実な併殺を取っていない（{dp}/{n}）");
    }
}
