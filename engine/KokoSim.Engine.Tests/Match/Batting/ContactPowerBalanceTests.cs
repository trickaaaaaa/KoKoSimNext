using System;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Balance;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// ミートとパワーの釣り合い（issue #3565）。合計が同じなら、ミート型は打率と三振の少なさ、パワー型は長打で勝ち、得点は近い。
/// 以前はパワーに代償が無く、打率でもパワー型が上だった（「高ミート低パワーの選手が全然打たない」）。
/// </summary>
public sealed class ContactPowerBalanceTests
{
    private static readonly BattingCoefficients C = new();
    private static readonly PitchTrajectoryFeatures Features = new(0.0, 0.3, 0.45);
    private static readonly PitchPlan Plan = new() { Type = PitchType.Fastball, AimX = 0.0, AimY = 0.5, VelocityKmh = 132.0, Stuff = 0.0 };

    private static BatterAttributes Batter(int contact, int power) => BatterAttributes.LeagueAverage with { Contact = contact, Power = power };

    private static double Whiff(int contact, int power) => ContactModel.WhiffProbability(Batter(contact, power), Plan, Features, inZone: true, C);

    /// <summary>フェアの打球の質の平均。</summary>
    private static double Quality(int contact, int power)
    {
        var rng = new Xoshiro256Random(11);
        var (sum, n) = (0.0, 0);
        for (var i = 0; i < 20000; i++)
            if (ContactModel.Resolve(Batter(contact, power), Plan, Features, true, C, rng).Ball is { ContactQuality: { } q }) { sum += q; n++; }
        return sum / n;
    }

    [Fact]
    public void Power_AddsWhiffs_AndMissesTheSweetSpot_WhileContactDoesTheOpposite()
    {
        Assert.True(Whiff(50, 75) > Whiff(50, 60) && Whiff(50, 60) > Whiff(50, 50), "パワーが上がっても空振りが増えない");
        Assert.True(Whiff(75, 50) < Whiff(50, 50) && Whiff(50, 50) < Whiff(30, 50), "ミートが上がっても空振りが減らない");
        Assert.True(Quality(50, 75) < Quality(50, 50) - 0.02, "パワーが上がっても芯を外さない");
        Assert.True(Quality(75, 50) > Quality(50, 50) + 0.05, "ミートが上がっても芯で捉えない");
    }

    /// <summary>
    /// 平均以下の打者には何も効かない。平均より下にも効かせると「パワーが低いほど芯に当たる」得が付き、パワーを低めに作る相手校だけが強くなる
    /// （開始直後の自校のコールド負けが約2ポイント増えた）。
    /// </summary>
    [Theory]
    [InlineData(50, 50)]
    [InlineData(50, 30)]
    [InlineData(35, 45)]
    [InlineData(28, 20)]
    public void BattersAtOrBelowAverage_AreNotMovedByTheTrade(int contact, int power)
    {
        var none = C with { WhiffContactAboveSlope = 0.0, WhiffPowerAboveSlope = 0.0, QualityContactAboveSlope = 0.0, QualityPowerAboveSlope = 0.0 };
        Assert.Equal(ContactModel.WhiffProbability(Batter(contact, power), Plan, Features, true, none), Whiff(contact, power), 15);
        for (var seed = 1UL; seed <= 200; seed++)
        {
            var now = ContactModel.Resolve(Batter(contact, power), Plan, Features, true, C, new Xoshiro256Random(seed)).Ball;
            var before = ContactModel.Resolve(Batter(contact, power), Plan, Features, true, none, new Xoshiro256Random(seed)).Ball;
            Assert.Equal(before?.ExitVelocityMps, now?.ExitVelocityMps);
        }
    }

    [Fact]
    public void ContactSideOfTheTrade_OutweighsThePowerCost_SoARoundHitterStillGainsFromBoth()
    {
        // 両方上げれば空振りは減り、芯でも捉える＝パワーを鍛えると損、にはしない
        Assert.True(Whiff(70, 70) < Whiff(50, 50));
        Assert.True(Quality(70, 70) > Quality(50, 50));
    }

    /// <summary>
    /// 同じ打者を9人並べ、Cランク（表示65）の投手と当てる。表示のミート／パワーを入れ替えただけの組で比べる。
    /// 直す前: 73/43 は .275・4.5点、43/73 は .290・5.7点。88/28 は .285・4.3点、28/88 は .322・8.0点。
    /// </summary>
    [Theory]
    [Trait("Category", "Heavy")]
    [InlineData(73, 43, 0.008, 0.0, 1.20)]
    [InlineData(88, 28, 0.010, 0.05, 1.35)]
    public void SwappingContactAndPower_ChangesTheStyle_NotTheRuns(int high, int low, double averageEdge, double sluggingEdge, double maxRunsRatio)
    {
        var contact = Hit(high, low);
        var power = Hit(low, high);
        var label = $"ミート型 {contact} ／ パワー型 {power}";
        Assert.True(contact.Average > power.Average + averageEdge, "打率でミート型が勝っていない " + label);
        Assert.True(power.Slugging > contact.Slugging + sluggingEdge, "長打率でパワー型が勝っていない " + label);
        Assert.True(contact.StrikeOuts < power.StrikeOuts - 0.05, "三振がミート型のほうが少なくない " + label);
        var ratio = power.Runs / contact.Runs;
        Assert.True(ratio < maxRunsRatio && ratio > 1.0 / maxRunsRatio, $"得点が離れすぎ {ratio:F2}倍 " + label);
    }

    private sealed record Line(double Average, double Slugging, double StrikeOuts, double Runs)
    {
        public override string ToString() => $"打率{Average:F3} 長打{Slugging:F3} 三振{StrikeOuts:P0} 得点{Runs:F2}";
    }

    private static Line Hit(int contact, int power)
    {
        const int games = 1500;
        var ctx = GameSimulation.BuildContext(null);
        var team = AbilitySweep.UniformTeam("自校");
        team = team with { BattingOrder = team.BattingOrder.Select(p => p with { Contact = contact, Power = power }).ToList() };
        Player Pitcher(Player p) => p with
        {
            Pitching = p.Pitching with
            {
                MaxVelocityKmh = PitcherAttributes.VelocityKmhFromLevel(65), Control = 65, PitchRank = 65,
                StaminaPitches = PitcherAttributes.StaminaPitchesFromLevel(65),
            },
        };
        var opponent = AbilitySweep.UniformTeam("相手校");
        opponent = opponent with { BattingOrder = opponent.BattingOrder.Select(Pitcher).ToList(), Reserves = opponent.Reserves.Select(Pitcher).ToList() };
        var results = new GameResult[games];
        Parallel.For(0, games, g => results[g] = GameEngine.Play(team, opponent, ctx, new Xoshiro256Random(4000UL + (ulong)g)));
        var lines = results.SelectMany(r => r.AwayBatting).ToList();
        double Sum(Func<BattingLine, int> f) => lines.Sum(l => (long)f(l));
        var atBats = Sum(l => l.AtBats);
        return new Line(Sum(l => l.Hits) / atBats, Sum(l => l.Hits + l.Doubles + 2 * l.Triples + 3 * l.HomeRuns) / atBats,
            Sum(l => l.StrikeOuts) / Sum(l => l.PlateAppearances), results.Average(r => (double)r.AwayRuns));
    }
}
