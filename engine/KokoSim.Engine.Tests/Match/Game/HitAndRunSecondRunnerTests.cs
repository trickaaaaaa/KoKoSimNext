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
/// 一・二塁のエンドランでは二塁走者も投球と同時に走る（issue #2617）。
/// 一塁走者の Contact 始動と同じく、ゴロの読む遅れが無く、空中で捕られれば飛び出しの勝負になる。
/// 三盗の印（r2StealBreak）と違い、リードの上乗せは付かない。
/// </summary>
public sealed class HitAndRunSecondRunnerTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();

    private static HomePlayContext FirstBaseGrounder()
        => new(Field,
            new HomePlaySituation(new Vector3D(9, 0, 40), 1.4, new Player { ArmStrength = 50 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.5, DefenseDepth.Normal, IsFly: false, ThrowArriveSeconds: 3.0);

    private static HomePlayContext LinerCatch()
        => new(Field,
            new HomePlaySituation(new Vector3D(0, 0, 15), 0.5, new Player { ArmStrength = 30 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.5, DefenseDepth.Normal, IsFly: true);

    [Fact]
    public void GroundBall_SecondRunnerHasNoStartDelay_WhenSecondRunnerGoes()
    {
        var rng = new Xoshiro256Random(3);
        var r2 = new Player { Speed = 60, Baserunning = 60 };
        var bases = new BaseState { Second = r2 };
        var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
            bases, PlateAppearanceResult.InPlayOut, new Player(), 1, C, rng, collectMoves: true, FirstBaseGrounder(),
            r2Contact: true);
        var mv = Assert.Single(moves, m => m is { FromBase: 2, ToBase: 3 });
        Assert.Equal(C.StealBreakGrounderStartDelaySeconds, mv.ExtraStartDelaySeconds, 9);
    }

    [Fact]
    public void CaughtLiner_SecondRunnerWhoWentJoinsDoubledOffRace_ButNotWhenStaying()
    {
        int Races(bool contact)
        {
            var rng = new Xoshiro256Random(5);
            var n = 0;
            for (var i = 0; i < 3000; i++)
            {
                var bases = new BaseState { Second = new Player { Speed = 50 } };
                var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                    bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: true, LinerCatch(),
                    r2Contact: contact);
                n += moves.Count(m => m is { FromBase: 2, ToBase: 2 });
            }
            return n;
        }
        Assert.True(Races(true) > 0, "エンドランの二塁走者がライナーで飛び出しの勝負にならない");
        Assert.Equal(0, Races(false));
    }

    [Fact]
    public void CaughtLiner_OnlyOneReturnThrowPerBall_WithFirstAndSecondRunning()
    {
        var rng = new Xoshiro256Random(9);
        for (var i = 0; i < 2000; i++)
        {
            var bases = new BaseState { First = new Player { Speed = 50 }, Second = new Player { Speed = 50 } };
            var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: true, LinerCatch(),
                StartType.Contact, r2Contact: true);
            Assert.True(moves.Count(m => m is { Out: true, FromBase: 1 or 2, ToBase: 1 or 2 } && m.FromBase == m.ToBase) <= 1);
        }
    }
}
