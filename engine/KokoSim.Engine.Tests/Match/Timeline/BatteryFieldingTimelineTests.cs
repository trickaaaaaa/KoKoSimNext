using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Tests.Monkey;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 投手・捕手が処理するゴロとバントの絵（設計書18 §4.5-54）。棒立ちで球を待つ・当たった瞬間から小走りで引き伸ばす、を戻さない。
/// 実際の試合の打球で見る。
/// </summary>
public sealed class BatteryFieldingTimelineTests
{
    private readonly ITestOutputHelper _out;
    public BatteryFieldingTimelineTests(ITestOutputHelper output) => _out = output;

    private static readonly double Peak = PlaybackEvaluator.PeakSpeedFactor(MoveProfile.Trapezoid);

    /// <summary>（処理した野手・走り・球が着く時刻・走る距離・送球・打者の到達）。</summary>
    private static List<(FieldPosition Who, FielderMove Leg, double Fielded, double Dist, BallSegment Throw, double Batter, string Id)> Plays(bool bunt)
    {
        var list = new List<(FieldPosition, FielderMove, double, double, BallSegment, double, string)>();
        for (var g = 0; g < (bunt ? 30 : 160); g++)
        {
            var rng = new Xoshiro256Random(61000UL + (ulong)g);
            var a = StrengthTeamFactory.Create(35 + g % 31, "A", rng); var h = StrengthTeamFactory.Create(35 + g * 7 % 31, "H", rng);
            if (bunt) { a = a with { Tactics = new BuntMadBrain() }; h = h with { Tactics = new BuntMadBrain() }; }
            foreach (var e in GameEngine.Play(a, h, new GameContext { CaptureTimelines = true }, rng).Log)
            {
                if (e.Timeline is not { } t || (bunt ? !BuntChecks.IsBunt(e) : e.BattedIsFly || e.Result != PlateAppearanceResult.InPlayOut || e.ThrowRecovered)) continue;
                var th = t.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Throw);
                if (th?.FromRole is not (FieldPosition.Pitcher or FieldPosition.Catcher) || th.ToBase != "first") continue;
                var who = th.FromRole.Value;
                var fielded = t.Ball.TakeWhile(b => b != th).Last().T1;
                if (t.Moves.FirstOrDefault(m => m.Role == who && m.Task == FielderTask.FieldBall && m.T0 >= TimelineBuilder.ContactAt - 1e-9) is not { } leg) continue;
                var from = t.Moves.LastOrDefault(m => m.Role == who && m.T1 <= TimelineBuilder.ContactAt + 1e-9)?.To ?? (t.FielderStarts is { } s && s.TryGetValue(who, out var p) ? p : leg.To);
                var batter = t.Runners.First(r => r.Label == "打").T1;
                list.Add((who, leg, fielded, Math.Sqrt(Math.Pow(leg.To.X - from.X, 2) + Math.Pow(leg.To.Z - from.Z, 2)), th, batter, $"g{g} {e.Inning}回 {t.Result} {who}"));
            }
        }
        return list;
    }

    [Fact]
    public void Grounders_ThePitcherDoesNotStandAndWait()
    {
        var plays = Plays(bunt: false).Where(p => p.Who == FieldPosition.Pitcher && p.Throw.T0 > p.Fielded + 0.05).ToList();
        var waits = plays.Select(p => p.Fielded - p.Leg.T1).ToList();
        _out.WriteLine($"{plays.Count}本 0.5秒以上待つ {waits.Count(w => w >= 0.5)}本");
        Assert.True(plays.Count >= 60);
        Assert.True(waits.Count(w => w >= 0.5) <= plays.Count * 0.12, "先に着いて棒立ちになる投手が多い");
        Assert.All(plays, p => Assert.True(p.Leg.T1 <= p.Fielded + 1e-6, $"{p.Id}: 球より後に着く"));
        // 投げ終わる前に走り出さない（反応より前には動かない）
        Assert.All(plays, p => Assert.True(p.Leg.T0 >= Math.Min(TimelineBuilder.ContactAt + 0.2, p.Fielded - 0.2), $"{p.Id}: 当たって{p.Leg.T0 - TimelineBuilder.ContactAt:F2}秒で走り出した"));
    }

    [Fact]
    public void Bunts_TheBatteryReactsFirst_ThenRunsAtAHumanPace()
    {
        var plays = Plays(bunt: true);
        foreach (var k in plays.GroupBy(p => p.Who)) _out.WriteLine($"{k.Key} {k.Count()}本 平均の速さ {k.Average(p => p.Dist / (p.Leg.T1 - p.Leg.T0)):F1}m/s 走り出し {k.Average(p => p.Leg.T0 - TimelineBuilder.ContactAt):F2}秒");
        Assert.True(plays.Count(p => p.Who == FieldPosition.Pitcher) >= 200 && plays.Count(p => p.Who == FieldPosition.Catcher) >= 60);
        foreach (var p in plays)
        {
            var avg = p.Dist / (p.Leg.T1 - p.Leg.T0);
            Assert.True(p.Leg.T1 <= p.Fielded + 1e-6, $"{p.Id}: 球を拾うより後に着く");
            Assert.True(avg * Peak <= 9.0, $"{p.Id}: 最高 {avg * Peak:F1}m/s");
            Assert.True(p.Dist < 2.0 || avg >= 3.5, $"{p.Id}: 平均 {avg:F1}m/s の小走り");
        }
        Assert.True(plays.Average(p => p.Leg.T0 - TimelineBuilder.ContactAt) > 0.25, "当たった瞬間から走り出している");
    }

    /// <summary>余裕があるときだけ投げるのを遅らせ、それでも打者より0.75秒は先に着く。球の速さは肩のまま。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EasyOuts_AreThrownWithoutHurry_ButNeverClose(bool bunt)
    {
        var plays = Plays(bunt).Where(p => p.Id.Contains("犠打成功") || !bunt).ToList();
        Assert.True(plays.Count >= 60);
        var leads = plays.Select(p => p.Batter - p.Throw.T1).OrderBy(x => x).ToList();
        _out.WriteLine($"{plays.Count}本 打者より先に着く 真ん中 {leads[leads.Count / 2]:F2}秒");
        Assert.True(leads[leads.Count / 2] is > 0.5 and < 1.15, "余裕のある送球を急いで投げている（または際どくしすぎた）");
        Assert.All(plays, p => Assert.True(p.Throw.T0 >= p.Fielded - 1e-6, $"{p.Id}: 捕る前に投げた"));
    }
}
