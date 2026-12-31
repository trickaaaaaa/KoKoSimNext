using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Monkey;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 2アウトのスクイズは、一塁で打者をアウトにすれば点が入らない＝守備はアウトにしやすいほうへ投げる（issue #3538）。
/// 以前はアウト数を見ず、2アウトでも約3割が本塁へ投げ、そのうちアウトにできたのは約2割だけだった。
/// </summary>
public sealed class SqueezeTwoOutThrowTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static readonly KokoSim.Engine.Match.Fielding.FieldingCoefficients FieldingCoeff = new();
    private static readonly IReadOnlyList<Fielder> Fielders = Field.StandardAlignment();

    private static List<SqueezeOutcome> Rolled(int outs, Player batter, Player runner, int trials = 8000, BaserunningCoefficients? c = null)
    {
        var rng = new Xoshiro256Random(3538);
        var list = new List<SqueezeOutcome>();
        for (var i = 0; i < trials; i++)
        {
            var o = SqueezeResolver.Resolve(batter, runner, PitcherAttributes.LeagueAverage, 0.0, 0.0, null, null, Field, Fielders, FieldingCoeff,
                0.0, c ?? C, rng, outs);
            if (o.BuntFielding is not null) list.Add(o);
        }
        return list;
    }

    [Fact]
    public void WithTwoOuts_TheDefenseTakesTheSureOutAtFirst()
    {
        var batter = new Player { Bunt = 70, Speed = 50 };
        var slow = new Player { Baserunning = 1, Speed = 1 };
        var one = Rolled(1, batter, slow);
        var two = Rolled(2, batter, slow);
        Assert.True(one.Count(o => o.ThrewHome) > one.Count / 5, "1アウトでは足の遅い走者を本塁で狙うはず");
        // 本塁のほうがアウトにしやすい打球（投手の正面など）だけ本塁へ投げる
        Assert.True(two.Count(o => o.ThrewHome) < one.Count(o => o.ThrewHome));
        double OutRate(List<SqueezeOutcome> l) => l.Count(o => o.BatterOut || o.RunnerOut) / (double)l.Count;
        Assert.True(OutRate(two) > OutRate(one) + 0.05, $"アウトを取れた割合 1アウト {OutRate(one):P0}・2アウト {OutRate(two):P0}");
    }

    [Fact]
    public void WithNoneOrOneOut_TheChoiceIsUnchanged()
    {
        var batter = new Player { Bunt = 70, Speed = 50 };
        var slow = new Player { Baserunning = 1, Speed = 1 };
        Assert.Equal(Rolled(0, batter, slow), Rolled(1, batter, slow));
    }

    [Theory]
    [InlineData(0.20, 0.10, 1, true)]    // 1アウト: 一塁が確かでも、点を防ぐには本塁しかない
    [InlineData(0.20, 0.10, 2, false)]   // 2アウト: 一塁のほうが確か
    [InlineData(0.20, 0.60, 2, true)]    // 2アウト: 打者の足が速く一塁は間に合わない＝本塁のほうがまし
    [InlineData(0.95, 0.99, 2, false)]   // 本塁がまず間に合わないなら、一塁も苦しくても一塁へ
    public void ThrowsHome_ComparesTheChancesOnlyWithTwoOuts(double homeSafe, double firstSafe, int outs, bool expected)
        => Assert.Equal(expected, SqueezeResolver.ThrowsHome(homeSafe, firstSafe, outs, C));

    [Theory]
    [InlineData(ForcedOutcome.SqueezeHomeOut)]
    [InlineData(ForcedOutcome.SqueezeHomeSafe)]
    public void ForcedHomeThrows_StillGoHomeWithTwoOuts(ForcedOutcome force)
    {
        var plays = Rolled(2, new Player { Bunt = 70, Speed = 50 }, new Player { Speed = 50, Baserunning = 50 }, trials: 300, c: ForcedOutcomes.Apply(C, force));
        Assert.True(plays.Count > 100);
        Assert.All(plays, o => Assert.True(o.ThrewHome));
    }

    /// <summary>試合の側がアウト数を渡していること（渡し忘れると、2アウトでも約3割が本塁へ投げる）。</summary>
    [Fact]
    public void InGames_TwoOutSqueezes_RarelyScore()
    {
        var plays = new ConcurrentBag<(int Runs, bool Home)>();
        Parallel.For(0, 500, g =>
        {
            var rng = new Xoshiro256Random(77000UL + (ulong)g);
            var a = StrengthTeamFactory.Create(15 + g * 7 % 80, "先", rng) with { Tactics = new BuntMadBrain() };
            var h = StrengthTeamFactory.Create(15 + g * 13 % 80, "後", rng) with { Tactics = new BuntMadBrain() };
            foreach (var e in GameEngine.Play(a, h, new GameContext { CaptureTimelines = true }, rng).Log)
                if (e is { OutsBefore: 2, Timeline: not null, PitchLog: { Count: > 0 } l } && l[^1] is { Sign: PitchBattingOverride.Squeeze, Kind: PitchKind.InPlay }
                    && e.Timeline.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Throw) is { } t)
                    plays.Add((e.RunsScored, t.ToBase == "home"));
        });
        Assert.True(plays.Count > 80, $"2アウトのスクイズが少なすぎる {plays.Count}");
        Assert.True(plays.Count(p => p.Home) < plays.Count * 0.05, $"{plays.Count}本中 {plays.Count(p => p.Home)}本が本塁へ投げた");
        Assert.True(plays.Count(p => p.Runs > 0) < plays.Count * 0.20, $"{plays.Count}本中 {plays.Count(p => p.Runs > 0)}本で得点");
    }
}
