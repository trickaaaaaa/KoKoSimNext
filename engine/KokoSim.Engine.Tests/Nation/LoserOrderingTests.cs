using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 同じ回で負けた学校の並べ方（負けた相手の最終順位→点差→強さ→ID・issue #1852）。
/// 裏で解く大会（<see cref="Knockout.Run"/>）と自校が出た大会（<see cref="KnockoutPlacement.FromMatches"/>）が同じ順位になること。
/// </summary>
public sealed class LoserOrderingTests
{
    private static readonly NationCoefficients Coeff = new();

    private static School Sch(int id, double strength = 50) => new()
    {
        Id = id, Name = $"校{id}", PrefectureId = 0, Strength = strength,
    };

    private static BracketMatch M(int roundsRemaining, int winnerId, int loserId, int winnerScore, int loserScore, bool third = false)
        => new(third ? BracketMatch.ThirdPlaceRoundName : $"R{roundsRemaining}", roundsRemaining,
            $"校{winnerId}", $"校{loserId}", winnerId, loserId, winnerScore, loserScore, ManagerInvolved: false);

    private static IReadOnlyDictionary<int, int> Ranks(params int[] idsInOrder)
        => idsInOrder.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);

    [Fact]
    public void Order_LostToHigherRankedOpponent_IsAbove_EvenWithBiggerMargin()
    {
        // 校10＝優勝(0位)に10点差で負け、校11＝準優勝(1位)に1点差で負け。相手の順位が先＝校10が上。
        var losses = new[]
        {
            new RoundLoss(Sch(11), WinnerId: 2, Margin: 1),
            new RoundLoss(Sch(10), WinnerId: 1, Margin: 10),
        };
        var ordered = LoserOrdering.Order(losses, Ranks(1, 2)).Select(s => s.Id).ToList();
        Assert.Equal(new[] { 10, 11 }, ordered);
    }

    [Fact]
    public void Order_SameOpponentRank_SmallerMarginIsAbove()
    {
        var losses = new[]
        {
            new RoundLoss(Sch(10, strength: 90), WinnerId: 1, Margin: 5),
            new RoundLoss(Sch(11, strength: 10), WinnerId: 1, Margin: 1),
        };
        var ordered = LoserOrdering.Order(losses, Ranks(1)).Select(s => s.Id).ToList();
        Assert.Equal(new[] { 11, 10 }, ordered);   // 強さより点差
    }

    [Fact]
    public void Order_FullyTied_FallsBackToStrengthThenId()
    {
        var losses = new[]
        {
            new RoundLoss(Sch(12, strength: 50), WinnerId: 1, Margin: 3),
            new RoundLoss(Sch(10, strength: 50), WinnerId: 1, Margin: 3),
            new RoundLoss(Sch(11, strength: 60), WinnerId: 1, Margin: 3),
        };
        var ordered = LoserOrdering.Order(losses, Ranks(1)).Select(s => s.Id).ToList();
        Assert.Equal(new[] { 11, 10, 12 }, ordered);
    }

    [Fact]
    public void FromMatches_QuarterfinalLosers_OrderedByOpponentRankThenMargin()
    {
        // 8校。優勝1・準優勝2。準決勝: 1が3に、2が4に勝つ。準々決勝: 1が5(差1)、3が6(差4)、2が7(差1)、4が8(差2)に勝つ。
        var matches = new List<BracketMatch>
        {
            M(3, 1, 5, 3, 2), M(3, 3, 6, 5, 1), M(3, 2, 7, 4, 3), M(3, 4, 8, 5, 3),
            M(2, 1, 3, 4, 1), M(2, 2, 4, 2, 1),
            M(1, 1, 2, 3, 2),
        };
        var byId = Enumerable.Range(1, 8).ToDictionary(i => i, i => Sch(i, strength: i));   // 強さは番号が大きいほど高い
        var placement = KnockoutPlacement.FromMatches(matches, id => byId[id]).Select(s => s.Id).ToList();

        Assert.Equal(new[] { 1, 2 }, placement.Take(2));
        Assert.Equal(new[] { 3, 4 }, placement.Skip(2).Take(2));            // 準決勝: 優勝校に負けた3が上
        // 準々決勝: 相手の順位 1(優勝)→2(準優勝)→3→4 の順。優勝校に負けた5、準優勝校に負けた7、3に負けた6、4に負けた8。
        Assert.Equal(new[] { 5, 7, 6, 8 }, placement.Skip(4));
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(13, false)]
    [InlineData(16, true)]
    [InlineData(24, true)]
    [InlineData(32, false)]
    public void KnockoutRun_AndFromMatches_GiveTheSamePlacementAndMargins(int entrants, bool thirdPlace)
    {
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var field = Enumerable.Range(0, entrants).Select(i => Sch(i + 1, strength: 40 + (i * 7) % 31)).ToList();
            var rng = new Xoshiro256Random(seed);
            var recorder = new TournamentRecorder(StadiumPlan.None, rng.Fork(1));
            var knock = Knockout.Run(field, Coeff, rng, thirdPlaceMatch: thirdPlace, recorder: recorder);

            // 記録を BracketMatch へ写す（点差は勝者の得点にそのまま入れる）。3位決定戦は記録の最後に積まれる。
            var records = recorder.Records.ToList();
            var matches = records.Select((r, i) => M(
                r.RoundsRemaining, r.Winner.Id, r.Loser.Id, r.Margin, 0,
                third: thirdPlace && i == records.Count - 1)).ToList();
            var byId = field.ToDictionary(s => s.Id);
            var fromMatches = KnockoutPlacement.FromMatches(matches, id => byId[id]);

            Assert.Equal(knock.Placement.Select(s => s.Id), fromMatches.Select(s => s.Id));
            Assert.Equal(
                knock.LossMargins.OrderBy(kv => kv.Key).ToList(),
                KnockoutPlacement.LossMargins(matches).OrderBy(kv => kv.Key).ToList());
        }
    }

    [Fact]
    public void KnockoutRun_IsDeterministic()
    {
        List<int> Run()
        {
            var field = Enumerable.Range(0, 16).Select(i => Sch(i + 1, strength: 40 + (i * 5) % 23)).ToList();
            return Knockout.Run(field, Coeff, new Xoshiro256Random(9), thirdPlaceMatch: true)
                .Placement.Select(s => s.Id).ToList();
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void KnockoutRun_QuarterfinalLosers_NeverRankBelowAnyLoserWhoLostToALowerRankedOpponent()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var field = Enumerable.Range(0, 16).Select(i => Sch(i + 1, strength: 40 + (i * 3) % 29)).ToList();
            var rng = new Xoshiro256Random(seed);
            var recorder = new TournamentRecorder(StadiumPlan.None, rng.Fork(1));
            var knock = Knockout.Run(field, Coeff, rng, thirdPlaceMatch: true, recorder: recorder);
            var rank = knock.Placement.Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);

            var quarterLosses = recorder.Records.Where(r => r.RoundsRemaining == 3).ToList();
            var ordered = quarterLosses.OrderBy(r => rank[r.Loser.Id]).ToList();
            // 順位が上の準々決勝敗者ほど、負けた相手の順位が上か（同じなら点差が小さい）。
            for (var i = 1; i < ordered.Count; i++)
            {
                var a = ordered[i - 1];
                var b = ordered[i];
                var ra = rank[a.Winner.Id];
                var rb = rank[b.Winner.Id];
                Assert.True(ra < rb || (ra == rb && a.Margin <= b.Margin),
                    $"seed={seed}: 校{a.Loser.Id}(相手{ra}位・差{a.Margin}) が 校{b.Loser.Id}(相手{rb}位・差{b.Margin}) より上");
            }
        }
    }
}
