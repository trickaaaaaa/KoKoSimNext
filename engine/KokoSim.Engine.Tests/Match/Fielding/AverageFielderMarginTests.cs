using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 平均的な野手での余裕と担当（issue #2071・設計書24 §3.3）。守備位置はそのままで能力を全部50にした野手で同じ打球を解き直す。
/// 乱数は引かない＝判定・乱数の並びは変わらない（決定論の指紋で見る）。
/// </summary>
public sealed class AverageFielderMarginTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly Aerodynamics Aero = new();

    /// <summary>打球の総当たり（方向×角度×初速）。</summary>
    private static IEnumerable<BattedBall> Balls()
    {
        for (var bearing = -40.0; bearing <= 40.0; bearing += 10.0)
            for (var launch = -12.0; launch <= 60.0; launch += 6.0)
                for (var kmh = 80.0; kmh <= 170.0; kmh += 30.0)
                    yield return new BattedBall { ExitVelocityMps = kmh / 3.6, LaunchAngleDeg = launch, BearingDeg = bearing };
    }

    private static List<Fielder> WithAll(int level)
        => Field.StandardAlignment().Select(f => f with
        {
            Attributes = new FielderAttributes { Fielding = level, Speed = level, ArmStrength = level, ThrowAccuracy = level, Catching = level },
        }).ToList();

    /// <summary>
    /// 全員が平均（50）で、もたつき・送球の逸れを切ったとき、平均的な野手での余裕は実際の判定の余裕と同じ
    /// （ゴロ＝一塁の判定の余裕の符号違い・フライ＝捕球の余裕）。担当は実際に処理した守備位置。
    /// 本体の解決の式と、解き直しの式がずれていないことの見張り。
    /// </summary>
    [Fact]
    public void AllAverage_NoJitter_MatchesTheActualMargins()
    {
        var coeff = new FieldingCoefficients { InfieldHandleJitterMeanSeconds = 0.0, ThrowErrorBaseProb = 0.0 };
        var fielders = Field.StandardAlignment().ToList();
        int grounders = 0, flies = 0;
        foreach (var ball in Balls())
        {
            var play = FieldingResolver.ResolveDetailed(ball, Field, Aero, BatterAttributes.LeagueAverage, fielders, coeff, new Xoshiro256Random(11));
            if (play.JudgementMarginSeconds is { } judgement)
            {
                Assert.NotNull(play.AverageMarginSeconds);
                Assert.Equal(-judgement, play.AverageMarginSeconds!.Value, 9);
                Assert.Equal(play.FielderRole, play.AverageResponsible);
                grounders++;
            }
            else if (play.IsFly && play.CatchMarginSeconds is { } catchMargin && play.Result != BattedBallResult.HomeRun)
            {
                if (play.AverageMarginSeconds is null)
                {
                    // グラブの届かない高さで柵に当たった打球だけは誰の担当でもない（着地点＝柵の上）。
                    Assert.Equal(Field.FenceDistance(ball.BearingDeg * Math.PI / 180.0), play.RangeM, 6);
                    continue;
                }
                Assert.Equal(catchMargin, play.AverageMarginSeconds!.Value, 9);
                if (catchMargin >= 0) Assert.Equal(play.FielderRole, play.AverageResponsible);
                flies++;
            }
        }
        Assert.True(grounders > 10 && flies > 40, $"ゴロ {grounders}・フライ {flies}");
    }

    /// <summary>平均的な野手での余裕は、守っている野手の上手い下手で変わらない（打球の難しさだけを表す）。乱数の並びも変わらない。</summary>
    [Fact]
    public void Margin_DoesNotDependOnTheActualFielders()
    {
        var coeff = new FieldingCoefficients();
        var good = WithAll(85);
        var poor = WithAll(20);
        var compared = 0;
        foreach (var ball in Balls())
        {
            var a = FieldingResolver.ResolveDetailed(ball, Field, Aero, BatterAttributes.LeagueAverage, good, coeff, new Xoshiro256Random(5));
            var b = FieldingResolver.ResolveDetailed(ball, Field, Aero, BatterAttributes.LeagueAverage, poor, coeff, new Xoshiro256Random(5));
            // 通り道のライナーを片方だけが捕ると、もう片方はゴロの経路でイレギュラーを引く＝跳ね方（打球の性質）が違いうる。両方とも同じ経路のものだけ比べる。
            if (a.JudgementMarginSeconds is null != b.JudgementMarginSeconds is null || a.IsFly != b.IsFly) continue;
            Assert.Equal(a.AverageMarginSeconds, b.AverageMarginSeconds);
            Assert.Equal(a.AverageResponsible, b.AverageResponsible);
            compared++;
        }
        Assert.True(compared > 100, $"比べた打球 {compared}");
    }

    /// <summary>内野を抜けた打球の余裕は負（最も惜しかった内野手の届かなさ）、本塁打には余裕が無い。</summary>
    [Fact]
    public void ThroughTheInfield_IsNegative_HomeRunHasNone()
    {
        var coeff = new FieldingCoefficients();
        var fielders = Field.StandardAlignment().ToList();
        int through = 0, homers = 0;
        foreach (var ball in Balls())
        {
            var play = FieldingResolver.ResolveDetailed(ball, Field, Aero, BatterAttributes.LeagueAverage, fielders, coeff, new Xoshiro256Random(3));
            if (play.Result == BattedBallResult.HomeRun) { Assert.Null(play.AverageMarginSeconds); homers++; }
            if (play.ThroughInfield && play.ErrorKind is null && play.AverageResponsible is { } role)
            {
                Assert.True(play.AverageMarginSeconds < 0, $"内野を抜けたのに余裕 {play.AverageMarginSeconds}");
                Assert.Contains(role, new[] { FieldPosition.Pitcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop });
                through++;
            }
        }
        Assert.True(through > 5 && homers > 1, $"抜けた {through}・本塁打 {homers}");
    }
}
