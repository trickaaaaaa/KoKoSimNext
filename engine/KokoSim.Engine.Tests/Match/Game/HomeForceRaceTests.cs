using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 満塁の内野ゴロで本塁へ投げたとき、本塁はフォース＝捕手は捕ってベースを踏むだけ（issue #2447）。
/// タッチ用の秒と校正項（<see cref="HomePlayResolver.HomeParams"/>）で解くと走者が約1.6秒得をして、
/// 送球が先に着いてもセーフになっていた。
/// </summary>
public sealed class HomeForceRaceTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private readonly ITestOutputHelper _out;
    public HomeForceRaceTests(ITestOutputHelper output) => _out = output;

    private static HomePlayContext Grounder(bool runEndsGame, DefenseDepth depth)
        => new(Field,
            new HomePlaySituation(new Vector3D(-9, 0, 34), 1.5, new Player { ArmStrength = 55 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.5, depth, IsFly: false, BatterToFirstSeconds: 4.3,
            FielderRole: FieldPosition.Shortstop, RunEndsGame: runEndsGame);

    /// <summary>遊撃手の正面のゴロ。送球（捕ってベースを踏むまで）が三塁走者より0.5秒以上早い＝ほぼ必ず本塁封殺。</summary>
    [Theory]
    [InlineData(true, DefenseDepth.Normal)]    // サヨナラの場面（#2435）
    [InlineData(false, DefenseDepth.In)]       // 内野前進
    public void BasesLoaded_ThrowClearlyFirst_IsAForceOutAtHome(bool runEndsGame, DefenseDepth depth)
    {
        var home = Grounder(runEndsGame, depth);
        var runner = new Player { Speed = 50, Baserunning = 50 };
        var margin = HomePlayResolver.Margin(runner, 3, home.Situation, Field, C,
            HomePlayResolver.HomeForceParams(C), C.HomeGrounderStartDelaySeconds);
        Assert.True(margin < -0.5, $"この場面は送球が0.5秒以上早いはず（margin {margin:F2}）");

        var rng = new Xoshiro256Random(2447);
        int outs = 0, wild = 0;
        const int n = 400;
        for (var i = 0; i < n; i++)
        {
            var bases = new BaseState
            {
                First = new Player { Speed = 50, Baserunning = 50 },
                Second = new Player { Speed = 50, Baserunning = 50 },
                Third = runner,
            };
            var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player { Speed = 50 }, 0, C, rng, collectMoves: true, home);
            var lead = moves.Single(m => m.FromBase == 3);
            if (lead.Out) { outs++; Assert.True(lead.Force); }
            else if (lead.WildThrowBy is not null) wild++;   // 悪送球で生きた＝勝負には勝っている（失策）
        }
        var raceSafe = n - outs - wild;
        _out.WriteLine($"margin {margin:F2}s 本塁封殺 {outs}/{n} 悪送球 {wild} 勝負に勝って生還 {raceSafe}");
        // margin −1.47秒・幅 0.45 の logistic で生還は約4%。直す前（タッチ用の秒と校正項）は約6割が生還していた。
        Assert.True(raceSafe <= n * 0.08, $"送球が先に着くのに本塁でアウトにならない: 生還 {raceSafe}/{n}");
    }
}
