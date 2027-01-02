using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 内野に落ちたフライ・ライナーを内野手が拾ったら、ゴロと同じに投げる（issue #3696・design-12）。
/// 以前は「捕れないフライ＝安打」で送球を考えず、打者の2秒以上前に拾った内野手が球を持ったまま立っていた（約4試合に1回）。
/// </summary>
public sealed class DroppedInInfieldTests
{
    private readonly ITestOutputHelper _out;
    public DroppedInInfieldTests(ITestOutputHelper output) => _out = output;

    private static readonly FieldGeometry Field = new();
    private static readonly Aerodynamics Aero = new();

    /// <summary>失策と、もたつきの揺れを切った守備。落ちた打球の競走だけを見る。</summary>
    private static readonly FieldingCoefficients Clean = new() { ErrorBaseProb = 0, ThrowErrorBaseProb = 0, InfieldHandleJitterMeanSeconds = 0 };

    private static IEnumerable<FieldingPlay> Drops(BatterAttributes batter)
    {
        for (var ev = 12.0; ev <= 36.0; ev += 1.0)
            for (var angle = 10.0; angle <= 40.0; angle += 2.0)
                for (var bearing = -36.0; bearing <= 36.0; bearing += 6.0)
                {
                    var play = FieldingResolver.ResolveDetailed(
                        new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = angle, BearingDeg = bearing }, Field, Aero, batter, Field.StandardAlignment(), Clean, new Xoshiro256Random(1));
                    if (play.DroppedInInfield) yield return play;
                }
    }

    [Fact]
    public void AnInfielderWhoPicksItUp_ThrowsToFirst_AndTheRaceDecides()
    {
        var plays = Drops(BatterAttributes.LeagueAverage).ToList();
        _out.WriteLine($"{plays.Count}本 アウト {plays.Count(p => p.Result == BattedBallResult.Out)}本");
        Assert.True(plays.Count >= 20, "内野に落ちる打球が走査範囲に少ない");
        Assert.All(plays, p =>
        {
            Assert.False(p.IsFly);
            Assert.True(p.FielderRole is not (FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField), "外野手が拾った打球まで変わっている");
            Assert.NotNull(p.ThrowArriveSeconds);
            Assert.True(p.FieldedAtSeconds >= p.HangTimeSeconds - 1e-9, "落ちる前に拾っている");
            // 間に合えばアウト・間に合わなければ安打（ゴロの内野安打と同じ線）
            var beaten = p.ThrowArriveSeconds!.Value + Clean.ForceOutMarginSeconds <= p.BatterToFirstSeconds;
            Assert.Equal(beaten ? BattedBallResult.Out : BattedBallResult.Single, p.Result);
        });
        Assert.Contains(plays, p => p.Result == BattedBallResult.Out);
    }

    /// <summary>落ちて拾うまでに時間の掛かる打球は、足の速い打者なら今までどおり安打になる。</summary>
    [Fact]
    public void AFasterBatter_BeatsMoreOfTheThrows()
    {
        double OutShare(double speed) { var l = Drops(BatterAttributes.LeagueAverage with { Speed = speed }).ToList(); return l.Count(p => p.Result == BattedBallResult.Out) / (double)l.Count; }
        double slow = OutShare(10), fast = OutShare(95); _out.WriteLine($"アウトの割合 遅い打者 {slow:P0}・速い打者 {fast:P0}");
        Assert.True(slow > fast, $"足の速さが効いていない（遅い {slow:P0}・速い {fast:P0}）");
    }

    /// <summary>実試合: 内野手が拾った単打で、球を持ったまま終わるものが無い（一塁へ投げるか、自分でベースへ運ぶ）。</summary>
    [Fact]
    public void InGames_NoInfielderStandsHoldingTheBall_OnASingle()
    {
        int singles = 0, drops = 0; var idle = new List<string>();
        foreach (var (id, e) in Plays(120))
        {
            if (e.FieldedBy is not { } f || f is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField) continue;
            if (!e.BattedIsFly && e.BattedClass is BattedBallClass.Liner or BattedBallClass.Fly && !e.BattedIsFly) drops++;
            if (e.Result != PlateAppearanceResult.Single) continue;
            singles++; if (!e.Timeline!.Ball.Any(b => b.Kind is BallSegmentKind.Throw or BallSegmentKind.Carry)) idle.Add(id);
        }
        _out.WriteLine($"内野手が拾った単打 {singles}・落ちた打球 {drops}・投げない {idle.Count}");
        Assert.True(idle.Count == 0, $"投げずに終わる単打: {string.Join(" ", idle)}");
        Assert.True(singles >= 60 && drops >= 15, "標本不足");
    }

    /// <summary>
    /// 走者は落ちるかどうかを知らない（issue #3677）: 2アウトまでの走者は、ゴロのように打った直後（0.3秒）から走らず、落ちると分かるまで待つ。
    /// 拾った野手が球に届くのは、落ちた後。
    /// </summary>
    [Fact]
    public void InGames_RunnersWait_AndFieldersReachTheBallInTime()
    {
        int runners = 0; var early = new List<string>(); var late = new List<string>();
        foreach (var (id, e) in Plays(160))
        {
            if (e.BattedIsFly || e.BattedClass is not (BattedBallClass.Liner or BattedBallClass.Fly) || e.FieldedBy is not { } f) continue;
            var tl = e.Timeline!; if (tl.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Flight) is null) continue;   // 低いライナーは、前からゴロの処理
            // 拾う野手は、球が着いた時刻には拾う所に居る（遅れて着くと、体が球に触る前に投げる絵になる）
            if (tl.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Throw) is { } th && th.FromRole == f)
            {
                var held = tl.Ball.TakeWhile(b => b != th).Last().T1; var leg = tl.Moves.FirstOrDefault(m => m.Role == f && m.Task is FielderTask.FieldBall && m.T1 > TimelineBuilder.ContactAt);
                Assert.True(tl.Ball.Zip(tl.Ball.Skip(1)).All(p => p.Second.T0 >= p.First.T0 - 1e-9), $"{id}: 球の区間が時刻の順でない");
                if (leg is not null && leg.T1 > held + 1e-6) late.Add($"{id} {leg.T1 - held:F2}秒");
            }
            if (e.OutsBefore >= 2) continue;
            foreach (var g in tl.Runners.Where(r => r.Label.StartsWith("走")).GroupBy(r => r.Label))
            {
                var go = g.OrderBy(r => r.T0).LastOrDefault(r => System.Math.Abs(r.To.X - r.From.X) + System.Math.Abs(r.To.Z - r.From.Z) > 10 && !r.Returning); if (go is null) continue;
                runners++; if (go.T0 < TimelineBuilder.ContactAt + 0.45) early.Add($"{id} {g.Key} {go.T0 - TimelineBuilder.ContactAt:F2}秒");
            }
        }
        _out.WriteLine($"走った走者 {runners}・早すぎる {early.Count}・投げ始めた後に着く野手 {late.Count}");
        Assert.True(runners >= 10, "標本不足");
        Assert.True(early.Count == 0, $"落ちるのを知っていたように走る: {string.Join(" / ", early)}"); Assert.True(late.Count == 0, $"球より後に着く: {string.Join(" / ", late)}");
    }

    private static IEnumerable<(string Id, PlayLogEntry E)> Plays(int games)
    {
        for (ulong g = 1; g <= (ulong)games; g++)
        {
            var rng = new Xoshiro256Random(g); var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), new GameContext { CaptureTimelines = true }, g);
            while (prog.Advance()) if (prog.PlayLog[^1] is { Timeline.Ball.Count: > 0 } e) yield return ($"g{g}p{prog.PlayLog.Count}", e);
        }
    }
}
