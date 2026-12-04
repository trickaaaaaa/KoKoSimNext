using System;
using System.Globalization;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 内野手の降下区間の捕球（issue #1904）。角度8〜12°・初速125〜140km/h の打球は内野手の頭を越えてすぐ落ちる
/// （頂点 2.6〜5.3m）。通り道のライナー捕球（#1135）は飛球の上昇区間しか見ず、着地点基準の判定は着地点まで
/// 背走する時間で測るため、落ちてくる途中のグラブの届く高さで迎えれば間に合う球まで安打にしていた（実測 .99）。
/// 内野手だけ降下区間も走査する。到達・予算の式は上昇区間と同じ＝人の脚力と反応の範囲を超えない。
/// </summary>
public sealed class InfieldDescendingCatchTests
{
    private readonly ITestOutputHelper _out;
    public InfieldDescendingCatchTests(ITestOutputHelper output) => _out = output;

    private static readonly Aerodynamics Aero = new();
    private static readonly FieldGeometry Field = new();
    private static readonly FieldingCoefficients On = new() { ErrorBaseProb = 0, FlyErrorBaseProb = 0 };
    private static readonly FieldingCoefficients Off = On with { InfieldDescendingCatchHeightM = 0.0 };

    private static FieldingPlay Resolve(double evKmh, double laDeg, double bearingDeg, FieldingCoefficients coeff)
        => FieldingResolver.ResolveDetailed(
            new BattedBall { ExitVelocityMps = evKmh / 3.6, LaunchAngleDeg = laDeg, BearingDeg = bearingDeg },
            Field, Aero, BatterAttributes.LeagueAverage, Field.StandardAlignment(), coeff, new Xoshiro256Random(7));

    private static bool IsHit(FieldingPlay p)
        => p.Result is BattedBallResult.Single or BattedBallResult.Double or BattedBallResult.Triple or BattedBallResult.HomeRun;

    /// <summary>遊撃の頭上を越える 130km/h・10° は、降下区間で遊撃が迎えて捕る（無効にすると安打）。
    /// 捕球点は遊撃の定位置より後ろ・体は脚力の範囲で間に合っている。</summary>
    [Fact]
    public void ShortstopCatchesTheBallComingDownBehindHim()
    {
        var ss = Field.StandardAlignment().First(f => f.Position == FieldPosition.Shortstop);
        var bearing = Math.Atan2(ss.Location.X, ss.Location.Z) * 180.0 / Math.PI;

        var off = Resolve(130.0, 10.0, bearing, Off);
        Assert.True(IsHit(off), $"無効時に安打でない（{off.Result}）＝前提が崩れている");

        var on = Resolve(130.0, 10.0, bearing, On);
        Assert.Equal(BattedBallResult.Out, on.Result);
        Assert.Equal(FieldPosition.Shortstop, on.FielderRole);
        var cx = on.LandingX; var cz = on.LandingZ;
        var dx = cx - ss.Location.X; var dz = cz - ss.Location.Z;
        var dist = Math.Sqrt(dx * dx + dz * dz);
        var catchRange = Math.Sqrt(cx * cx + cz * cz);
        var ssRange = Math.Sqrt(ss.Location.X * ss.Location.X + ss.Location.Z * ss.Location.Z);
        Assert.True(catchRange > ssRange, $"捕球点 {catchRange:F1}m が遊撃の定位置 {ssRange:F1}m より手前");
        // 人の足: 反応のあと脚力で走って間に合う（判定と同じ式＝ここを超える捕球は絵で瞬間移動になる）。
        var run = on.FieldedAtSeconds!.Value - ss.Attributes.ReactionDelaySeconds;
        Assert.True(dist <= run * ss.Attributes.SprintSpeedMps + 1e-9,
            string.Format(CultureInfo.InvariantCulture, "{0:F1}m を {1:F2}s で走る＝脚力 {2:F2} m/s 超", dist, run, ss.Attributes.SprintSpeedMps));
    }

    /// <summary>
    /// 再現（issue #1904）: 標準守備位置で、角度8〜12°・初速125〜140km/h・方位±40°の格子の安打率。
    /// 降下区間の捕球が無いとほぼ全部安打、あると内野手が迎えに行ける分だけ下がる。
    /// </summary>
    [Fact]
    public void BandHitShare_DropsWhenInfieldersMeetTheBallOnTheWayDown()
    {
        double Share(FieldingCoefficients c)
        {
            int hits = 0, n = 0;
            for (var ev = 125.0; ev < 140.0; ev += 2.5)
                for (var la = 8.0; la < 12.0; la += 1.0)
                    for (var b = -40.0; b <= 40.0; b += 2.0)
                    {
                        n++;
                        if (IsHit(Resolve(ev, la, b, c))) hits++;
                    }
            return (double)hits / n;
        }
        var off = Share(Off);
        var on = Share(On);
        _out.WriteLine(string.Format(CultureInfo.InvariantCulture, "格子の安打率: 無効 {0:F3} → 有効 {1:F3}", off, on));
        Assert.True(off >= 0.90, $"無効時 {off:F3}（再現の前提が崩れている）");
        Assert.True(on <= off - 0.10, $"有効 {on:F3} が無効 {off:F3} から十分下がっていない");
        Assert.True(on >= 0.50, $"有効 {on:F3}＝取りすぎ（現実の目安を大きく下回る）");
    }

    /// <summary>外野手は降下区間の走査に入らない（背走の捕球は着地点基準＋OutfieldCatchReachFactor で校正済み）。
    /// 外野手しかいない守備では、高めの外野フライの捕否が降下区間の設定で変わらない。</summary>
    [Fact]
    public void OutfieldersAreNotScannedOnTheWayDown()
    {
        var only = Field.StandardAlignment().Where(f => f.Position is FieldPosition.LeftField
            or FieldPosition.CenterField or FieldPosition.RightField).ToList();
        for (var ev = 120.0; ev <= 160.0; ev += 5.0)
            for (var la = 8.0; la <= 30.0; la += 2.0)
                for (var b = -40.0; b <= 40.0; b += 5.0)
                {
                    var ball = new BattedBall { ExitVelocityMps = ev / 3.6, LaunchAngleDeg = la, BearingDeg = b };
                    var a = FieldingResolver.ResolveDetailed(ball, Field, Aero, BatterAttributes.LeagueAverage, only, On, new Xoshiro256Random(7));
                    var z = FieldingResolver.ResolveDetailed(ball, Field, Aero, BatterAttributes.LeagueAverage, only, Off, new Xoshiro256Random(7));
                    Assert.Equal(z.Result, a.Result);
                    Assert.Equal(z.FieldedAtSeconds, a.FieldedAtSeconds);
                }
    }
}
