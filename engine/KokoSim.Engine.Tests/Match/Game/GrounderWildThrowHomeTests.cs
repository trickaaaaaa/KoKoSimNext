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
/// 内野ゴロで本塁へ投げた送球が逸れて三塁走者が還ったとき（issue #2360・判断事項③A）: 残る走者は1つずつ進み、打者は野選で生きて
/// 二塁が空いていればもう1つ進む。以前は満塁・前進守備の枝だけ打者が投げてもいない一塁でアウトになり、ほかの枝は一塁止まりだった。
/// </summary>
public sealed class GrounderWildThrowHomeTests
{
    private static readonly FieldGeometry Field = new();

    /// <summary>三遊間寄りの深いゴロ（遊撃手が1.9秒で処理・肩は弱め）。三塁走者を本塁へ送り、本塁で際どくなる打球。</summary>
    private static HomePlayContext DeepGrounder(DefenseDepth depth) => new(Field,
        new HomePlaySituation(new Vector3D(-14, 0, 36), 1.9, new Player { ArmStrength = 40 }.ToFielder().ThrowSpeedMps),
        new TacticsCoefficients(), 0.5, depth, IsFly: false, ThrowArriveSeconds: 3.4, BatterToFirstSeconds: 3.9,
        FielderRole: FieldPosition.Shortstop);

    /// <summary>本塁への送球が必ず逸れる（走者が勝つ勝負でも逸れる）。</summary>
    private static readonly BaserunningCoefficients AlwaysWild = new()
        { RelayThrowErrorBaseProb = 1.0, WildThrowOnSafeHomeRaceProb = 1.0, RelayThrowErrorAccuracySlope = 0.0 };

    [Theory]
    [InlineData("123", 1, "R1", "R2")]   // 満塁（本塁封殺の枝）: 二塁は押し上げた一塁走者で埋まる＝打者は一塁
    [InlineData("3", 2, null, null)]     // 三塁だけ（前進守備）: 打者は二塁まで
    [InlineData("23", 2, null, "R2")]    // 二三塁（前進守備）: 二塁走者は三塁へ、打者は二塁まで
    public void WildThrowHome_BatterLives_AndMovesUpWhenSecondIsFree(string runners, int batterBase, string? onSecond, string? onThird)
    {
        var rng = new Xoshiro256Random(5);
        var seen = 0;
        for (var i = 0; i < 2000 && seen < 3; i++)
        {
            Player r1 = new() { Name = "R1" }, r2 = new() { Name = "R2" }, r3 = new() { Name = "R3", Speed = 70 }, batter = new() { Name = "B" };
            var bases = new BaseState
            {
                First = runners.Contains('1') ? r1 : null, Second = runners.Contains('2') ? r2 : null, Third = r3,
            };
            var (runs, outs, _, batterSafeOnFc, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, batter, 1, AlwaysWild, rng, collectMoves: true, DeepGrounder(DefenseDepth.In));
            if (!moves.Any(m => m.WildThrowBy is not null && m.FromBase == 3)) continue;
            seen++;
            Assert.Equal(1, runs);
            Assert.Equal(0, outs);
            Assert.True(batterSafeOnFc);
            Assert.Same(batter, batterBase == 2 ? bases.Second : bases.First);
            if (onSecond is not null) Assert.Equal(onSecond, bases.Second?.Name);
            Assert.Equal(onThird, bases.Third?.Name);
            // 打者の move は1本だけ（二重に置かない）
            Assert.Single(moves, m => ReferenceEquals(m.Runner, batter));
        }
        Assert.True(seen > 0, "本塁への悪送球の打席が出ない（打球を見直す）");
    }
}
