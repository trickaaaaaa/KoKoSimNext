using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 夏のシードを春季県大会の結果で決める（issue #1816・春季大会計画 §4）。
/// 「春の順位があれば順位、無ければ強さ」＝<see cref="SeedRanking"/> が抽選と大会展望の単一の序列。
/// </summary>
public sealed class SpringSeedRankingTests
{
    private static School Sch(int id, double strength)
        => new() { Id = id, Name = $"校{id}", PrefectureId = 0, Strength = strength };

    /// <summary>強さは 1番が最強 → 16番が最弱（強さ順 = 校ID順）。</summary>
    private static List<School> Field16()
        => Enumerable.Range(1, 16).Select(i => Sch(i, 100 - i * 4)).ToList();

    private static IRandomSource Draw(ulong seed) => new Xoshiro256Random(seed).Fork(TournamentDraw.DrawStreamId);

    [Fact]
    public void Order_WithoutSpringRanks_IsStrengthOrder()
    {
        var field = Field16().AsEnumerable().Reverse().ToList();
        Assert.Equal(Enumerable.Range(1, 16), SeedRanking.Order(field).Select(s => s.Id));
        Assert.Equal(Enumerable.Range(1, 16), SeedRanking.Order(field, new Dictionary<int, int>()).Select(s => s.Id));
    }

    [Fact]
    public void Order_PutsSpringRankAheadOfStrength()
    {
        // 春は最弱の16番校が優勝・最強の1番校が最下位だった
        var ranks = Field16().OrderByDescending(s => s.Id).Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);
        Assert.Equal(Enumerable.Range(1, 16).Reverse(), SeedRanking.Order(Field16(), ranks).Select(s => s.Id));
    }

    [Fact]
    public void Order_UnrankedSchool_GoesLast_EvenIfStrongest()
    {
        // 辞退した自校（id=1・最強）は順位を持たない＝他校が順位を持つ県で最後尾（ノーシード）
        var ranks = Field16().Where(s => s.Id != 1).Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var order = SeedRanking.Order(Field16(), ranks);
        Assert.Equal(1, order[^1].Id);
        Assert.Equal(2, order[0].Id);
    }

    [Fact]
    public void Order_RanksOfOtherPrefectures_AreIgnoredWhenNoEntrantHasOne()
    {
        // 春の順位が（別県の校にだけ）あって出場校の誰も持たない＝従来どおり強さ順
        var ranks = new Dictionary<int, int> { [999] = 0 };
        Assert.Equal(Enumerable.Range(1, 16), SeedRanking.Order(Field16(), ranks).Select(s => s.Id));
    }

    [Fact]
    public void Order_TiesBreakDeterministically_ByStrengthThenId()
    {
        var field = new List<School> { Sch(3, 50), Sch(2, 50), Sch(1, 60) };
        Assert.Equal(new[] { 1, 2, 3 }, SeedRanking.Order(field, new Dictionary<int, int>()).Select(s => s.Id));
        // 順位を持たない校どうしは強さ→ID
        var ranks = new Dictionary<int, int> { [3] = 0 };
        Assert.Equal(new[] { 3, 1, 2 }, SeedRanking.Order(field, ranks).Select(s => s.Id));
    }

    [Fact]
    public void RanksFromPlacement_IsZeroBasedChampionFirst()
    {
        var ranks = SeedRanking.RanksFromPlacement(new[] { 7, 3, -1 });
        Assert.Equal(0, ranks[7]);
        Assert.Equal(1, ranks[3]);
        Assert.Equal(2, ranks[-1]);
    }

    [Fact]
    public void Arrange_SeedsFollowSpringRank_NotStrength()
    {
        // 16校ならシード2校＝標準シード位置（スロット0と15）。春の1位・2位が最強校でなくそこへ入る
        var field = Field16();
        var ranks = new Dictionary<int, int> { [16] = 0, [15] = 1 };
        var slots = TournamentDraw.Arrange(field, Draw(5), springRanks: ranks);
        var order = TournamentEngine.SeedOrder(16);
        Assert.Equal(16, slots[System.Array.IndexOf(order, 1)]!.Id);
        Assert.Equal(15, slots[System.Array.IndexOf(order, 2)]!.Id);
    }

    [Fact]
    public void Arrange_WithoutSpringRanks_IsUnchanged()
    {
        var field = Field16();
        // 春の順位なし＝強さ順の従来どおりの並び。今の並び（スロット順の校ID）を書いて固定する。
        var before = TournamentDraw.Arrange(field, Draw(5));
        Assert.Equal(new[] { 1, 14, 5, 16, 7, 11, 13, 15, 2, 6, 9, 12, 4, 3, 10, 8 }, before.Select(s => s?.Id ?? -1));
        Assert.Equal(1, before[0]!.Id);   // 強さ順なら最強校が第1シード
    }

    [Fact]
    public void Arrange_DeclinedManager_IsNotSeeded_EvenWhenStrongest()
    {
        // 自校(id=-1)が最強でも、辞退して順位を持たなければシードに入らない（春の順位を持つ校が先に埋める）
        var field = Field16().Select(s => s.Id == 1 ? Sch(-1, 100) : s).ToList();
        var ranks = field.Where(s => s.Id != -1).Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var seedCount = TournamentDraw.SeedCountFor(field.Count);
        var seededIds = new HashSet<int>(SeedRanking.Order(field, ranks).Take(seedCount).Select(s => s.Id));
        Assert.DoesNotContain(-1, seededIds);

        var slots = TournamentDraw.Arrange(field, Draw(9), springRanks: ranks);
        var order = TournamentEngine.SeedOrder(16);
        Assert.NotEqual(-1, slots[System.Array.IndexOf(order, 1)]!.Id);
        Assert.NotEqual(-1, slots[System.Array.IndexOf(order, 2)]!.Id);
    }

    [Fact]
    public void Runner_SeedsTheBracketBySpringRank()
    {
        var field = Field16();
        var ranks = new Dictionary<int, int> { [16] = 0, [15] = 1 };
        TournamentRunner Make(IReadOnlyDictionary<int, int>? r) => new(
            field, field[0], new NationCoefficients(), new Xoshiro256Random(11), new TournamentSchedule(),
            "夏", springRanks: r);

        // 初戦の最初のカードの上枠＝第1シードの標準位置
        var seeded = Make(ranks).BuildBracketView().Rounds[0].Cards;
        Assert.Equal(16, seeded[0].Top.SchoolId);
        var plain = Make(null).BuildBracketView().Rounds[0].Cards;
        Assert.Equal(1, plain[0].Top.SchoolId);
    }

    [Fact]
    public void Preview_SeedOrder_MatchesTheDraw()
    {
        var field = Field16();
        var ranks = new Dictionary<int, int> { [16] = 0, [15] = 1 };
        var p = TournamentPreviewBuilder.Build("夏の県大会", field, berths: 1, "甲子園", springRanks: ranks);
        Assert.Equal("校16", p.Contenders.First(c => c.Seed == 1).Name);
        var plain = TournamentPreviewBuilder.Build("夏の県大会", field, berths: 1, "甲子園");
        Assert.Equal("校1", plain.Contenders.First(c => c.Seed == 1).Name);
    }
}
