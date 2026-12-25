using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// トンネルの絵（issue #2285・表示専用）。オーナーの体感「横に動いて打球に触れるか触れないかのところで後ろへ逸らし、
/// 『ヒットか？』と思うとエラーと出る」への手当て: 抜かれる内野手は球より先に捕球点（球の線の上）へ着いて構え、
/// 球は抜かれた瞬間（エラーの時刻）にちょうどその点を通り、抜かれた後は追わずにその場で振り返る（オーナー指示 2026-12-12）。
/// </summary>
public sealed class TunnelPictureTests
{
    private static readonly FieldGeometry Field = new();
    private const double ContactAt = 0.85;   // TimelineBuilder の接触時刻（private const と同値・既存テストと同じ書き方）

    private static readonly FieldingCoefficients AlwaysTunnel = new()
    {
        ErrorBaseProb = 1.0, ErrorMaxProb = 1.0, CatchErrorLateralSlope = 0.0, ThrowErrorBaseProb = 0.0, TunnelShareProb = 1.0, TunnelShareZeroLateralM = 0.0,
        OutfieldFumbleBaseProb = 0.0, CatchFumbleScatterSigmaM = 1_000_000.0,
    };

    private static FieldingPlay Grounder(FieldingCoefficients coeff, double bearingDeg)
        => FieldingResolver.ResolveDetailed(
            new BattedBall { ExitVelocityMps = 30.0, LaunchAngleDeg = 3.0, BearingDeg = bearingDeg },
            Field, new Aerodynamics(), BatterAttributes.LeagueAverage,
            Field.StandardAlignment(new FielderAttributes { Fielding = 50 }), coeff, new Xoshiro256Random(777));

    private static PlayTimeline Build(FieldingPlay p) => TimelineBuilder.BuildBattedBall(
        p, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(p));

    private static (double X, double Z) PositionAt(PlayTimeline tl, FieldPosition role, double t)
    {
        var start = tl.FielderStarts![role];
        double x = start.X, z = start.Z;
        foreach (var m in tl.Moves.Where(m => m.Role == role).OrderBy(m => m.T0))
        {
            if (t >= m.T1) { x = m.To.X; z = m.To.Z; continue; }
            if (t <= m.T0) break;
            var u = (t - m.T0) / (m.T1 - m.T0);
            return (x + (m.To.X - x) * u, z + (m.To.Z - z) * u);   // 端点だけ見るので線形で足りる
        }
        return (x, z);
    }

    [Theory]
    [InlineData(-18.0)]
    [InlineData(-30.0)]
    [InlineData(12.0)]
    public void BallPassesTheCatchPointAtTheErrorTime_AndTheInfielderIsAlreadyThere(double bearing)
    {
        var p = Grounder(AlwaysTunnel, bearing);
        Assert.Equal(FieldingErrorKind.Tunnel, p.ErrorKind);
        var tl = Build(p);
        var errT = Assert.Single(tl.Judgements, j => j.Kind == JudgementKind.Error).T;
        var role = p.ErrorFielderRole!.Value;

        // 球: 抜かれる区間は捕球点で終わり、その時刻がエラーの時刻。次の区間がそこから外野へ続く
        var pass = Assert.Single(tl.Ball, b => b.MissedBy is not null);
        Assert.Equal(role, pass.MissedBy);
        Assert.Equal(errT, pass.T1, 6);
        Assert.Equal(p.ClosestApproachX!.Value, pass.To.X, 6);
        Assert.Equal(p.ClosestApproachZ!.Value, pass.To.Z, 6);
        Assert.Contains(tl.Ball, b => b.Kind == BallSegmentKind.Roll && System.Math.Abs(b.T0 - errT) < 1e-6
                                      && System.Math.Abs(b.From.X - pass.To.X) < 1e-6 && System.Math.Abs(b.From.Z - pass.To.Z) < 1e-6);

        // 野手: 球が通る瞬間、体は捕球点（球の線の上）に居る＝脇へずれていない
        var (x, z) = PositionAt(tl, role, errT);
        Assert.True(System.Math.Abs(x - pass.To.X) < 0.05 && System.Math.Abs(z - pass.To.Z) < 0.05,
            $"球が通る瞬間に捕球点に居ない: ({x:F2},{z:F2}) vs ({pass.To.X:F2},{pass.To.Z:F2})");
    }

    [Fact]
    public void AfterBeingBeaten_TheInfielderStaysAndOnlyTurns()
    {
        var p = Grounder(AlwaysTunnel, -18.0);
        var tl = Build(p);
        var errT = Assert.Single(tl.Judgements, j => j.Kind == JudgementKind.Error).T;
        var role = p.ErrorFielderRole!.Value;
        var after = tl.Moves.Where(m => m.Role == role && m.T0 > errT - 1e-6).ToList();
        // 追わない（球の行く方へ走る Chase のレッグを積まない）。振り返りは 3D の向きだけで出す
        Assert.DoesNotContain(after, m => m.Task == FielderTask.Chase);
        // 抜かれた直後は構えたまま留まる（次の役割へ動き出すのは振り返りの間を置いてから）
        Assert.All(after, m => Assert.True(m.T0 >= errT + 0.3 - 1e-6, $"抜かれた直後に動き出した: T0={m.T0:F2} err={errT:F2}"));
    }

    [Fact]
    public void ThroughInfieldHit_KeepsTheOneRollSegment()
    {
        // 安打（#1940 の絵）は触らない: 球の区間は本塁→回収点の1本のまま・捕り損ねの印も無い
        // 実際に内野を抜ける打球を走査で探す（角度固定だと係数の変更で抜けなくなり、黙って素通りした）
        var coeff = new FieldingCoefficients { ErrorBaseProb = 0.0, ErrorMinProb = 0.0, ErrorMaxProb = 0.0, IrregularBounceProb = 0.0 };
        FieldingPlay? hit = null;
        for (var exit = 26.0; exit <= 46.0 && hit is null; exit += 4.0)
        for (var launch = -10.0; launch <= 8.0 && hit is null; launch += 3.0)
        for (var bearing = -40.0; bearing <= 40.0 && hit is null; bearing += 5.0)
        {
            var play = FieldingResolver.ResolveDetailed(
                new BattedBall { ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing },
                Field, new Aerodynamics(), BatterAttributes.LeagueAverage,
                Field.StandardAlignment(new FielderAttributes { Fielding = 50 }), coeff, new Xoshiro256Random(777));
            if (play.ThroughInfield) hit = play;
        }
        Assert.True(hit is not null, "前提: 内野を抜ける打球が見つからない");
        Assert.NotEqual(BattedBallResult.Error, hit!.Result);
        var tl = Build(hit);
        Assert.DoesNotContain(tl.Ball, b => b.MissedBy is not null);
    }
}
