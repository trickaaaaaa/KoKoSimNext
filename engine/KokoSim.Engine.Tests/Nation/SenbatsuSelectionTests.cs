using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// センバツ選考の関東・東京の比較枠（関東4・東京1＋比較枠1・issue #1852）。
/// 関東5位と東京準優勝を「負けた試合の点差が小さい→強さ→ID」で比べ、神宮枠が付くときは漏れた方を先に取る。
/// </summary>
public sealed class SenbatsuSelectionTests
{
    private static readonly SenbatsuBerths Berths = new();

    private static School Sch(int id, double strength = 50) => new()
    {
        Id = id, Name = $"校{id}", PrefectureId = 0, Strength = strength,
    };

    // 関東は100番台（100〜107）、東京は200番台（200〜203）。順位表の並び＝ id の昇順。
    private static Dictionary<string, IReadOnlyList<School>> Placements(
        double kanto5thStrength = 50, double tokyoRunnerUpStrength = 50)
    {
        var kanto = Enumerable.Range(100, 8).Select(i => Sch(i, i == 104 ? kanto5thStrength : 50)).ToList();
        var tokyo = Enumerable.Range(200, 4).Select(i => Sch(i, i == 201 ? tokyoRunnerUpStrength : 50)).ToList();
        return new Dictionary<string, IReadOnlyList<School>> { ["kanto"] = kanto, ["tokyo"] = tokyo };
    }

    private static List<int> Ids(IEnumerable<School> field) => field.Select(s => s.Id).OrderBy(i => i).ToList();

    [Fact]
    public void Berths_KantoFour_TokyoOne_SharedOne_TotalSix()
    {
        Assert.Equal(4, Berths.GeneralFor("kanto"));
        Assert.Equal(1, Berths.GeneralFor("tokyo"));
        Assert.Equal(1, Berths.KantoTokyoShared);
        var field = SenbatsuSelection.Select(Placements(), Berths);
        Assert.Equal(6, field.Count);
    }

    [Fact]
    public void Shared_KantoFifthWins_WhenItsLossMarginIsSmaller()
    {
        var margins = new Dictionary<int, int> { [104] = 1, [201] = 5 };
        var field = SenbatsuSelection.Select(Placements(), Berths, lossMargins: margins);
        Assert.Equal(new[] { 100, 101, 102, 103, 104, 200 }, Ids(field));
    }

    [Fact]
    public void Shared_TokyoRunnerUpWins_WhenItsLossMarginIsSmaller()
    {
        var margins = new Dictionary<int, int> { [104] = 4, [201] = 1 };
        var field = SenbatsuSelection.Select(Placements(), Berths, lossMargins: margins);
        Assert.Equal(new[] { 100, 101, 102, 103, 200, 201 }, Ids(field));
    }

    [Fact]
    public void Shared_EqualMargins_FallsBackToStrengthThenId()
    {
        var margins = new Dictionary<int, int> { [104] = 2, [201] = 2 };
        var tokyoStronger = SenbatsuSelection.Select(Placements(kanto5thStrength: 40, tokyoRunnerUpStrength: 60), Berths, lossMargins: margins);
        Assert.Contains(201, tokyoStronger.Select(s => s.Id));
        Assert.DoesNotContain(104, tokyoStronger.Select(s => s.Id));

        var kantoStronger = SenbatsuSelection.Select(Placements(kanto5thStrength: 60, tokyoRunnerUpStrength: 40), Berths, lossMargins: margins);
        Assert.Contains(104, kantoStronger.Select(s => s.Id));

        // 強さも同じなら学校IDの小さい方（関東5位 104 ＜ 東京準優勝 201）。
        var tied = SenbatsuSelection.Select(Placements(), Berths, lossMargins: margins);
        Assert.Contains(104, tied.Select(s => s.Id));
        Assert.DoesNotContain(201, tied.Select(s => s.Id));
    }

    [Fact]
    public void Shared_WithoutMargins_UsesStrengthThenId()
    {
        var field = SenbatsuSelection.Select(Placements(kanto5thStrength: 40, tokyoRunnerUpStrength: 60), Berths);
        Assert.Contains(201, field.Select(s => s.Id));
    }

    [Theory]
    [InlineData("kanto")]
    [InlineData("tokyo")]
    public void Jingu_OnKantoOrTokyo_TakesBothKantoFifthAndTokyoRunnerUp(string jinguRegion)
    {
        var margins = new Dictionary<int, int> { [104] = 1, [201] = 5 };
        var field = SenbatsuSelection.Select(Placements(), Berths, jinguRegion, margins);
        Assert.Equal(new[] { 100, 101, 102, 103, 104, 200, 201 }, Ids(field));   // 7校＝6＋神宮枠
    }

    [Fact]
    public void Jingu_OnOtherRegion_DoesNotChangeTheSharedBerth()
    {
        var placements = Placements();
        placements["kinki"] = Enumerable.Range(300, 8).Select(i => Sch(i)).ToList();
        var margins = new Dictionary<int, int> { [104] = 1, [201] = 5 };
        var without = SenbatsuSelection.Select(placements, Berths, null, margins);
        var with = SenbatsuSelection.Select(placements, Berths, "kinki", margins);
        Assert.Equal(without.Count + 1, with.Count);
        Assert.Contains(300 + Berths.GeneralFor("kinki"), with.Select(s => s.Id));
        Assert.Equal(
            without.Where(s => s.Id < 300).Select(s => s.Id).OrderBy(i => i),
            with.Where(s => s.Id < 300).Select(s => s.Id).OrderBy(i => i));
    }

    [Fact]
    public void Shared_OnlyKantoPresent_TakesKantoFifth()
    {
        var placements = new Dictionary<string, IReadOnlyList<School>>
        {
            ["kanto"] = Enumerable.Range(100, 8).Select(i => Sch(i)).ToList(),
        };
        Assert.Equal(new[] { 100, 101, 102, 103, 104 }, Ids(SenbatsuSelection.Select(placements, Berths)));
    }

    [Fact]
    public void Select_IsDeterministic()
    {
        var margins = new Dictionary<int, int> { [104] = 2, [201] = 2 };
        var a = SenbatsuSelection.Select(Placements(), Berths, "tokyo", margins).Select(s => s.Id).ToList();
        var b = SenbatsuSelection.Select(Placements(), Berths, "tokyo", margins).Select(s => s.Id).ToList();
        Assert.Equal(a, b);
    }
}
