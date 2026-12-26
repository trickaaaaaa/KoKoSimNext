using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 決定論ゲートの "varied" カード（issue #2711）が、能力・特殊能力・校風の使い方の変更を見張れているか。
/// tools/needs-heavy.sh は「試合の解決（Match/）だけの変更で指紋が不変なら Heavy 不要」と判定する＝指紋に効いていない
/// 能力の使い方を変えた変更は、Heavy も回らずに main へ入る。
/// </summary>
public sealed class VariedCardCoverageTests
{
    private readonly ITestOutputHelper _out;
    public VariedCardCoverageTests(ITestOutputHelper output) => _out = output;

    /// <summary>変わるまで最大この数だけ試合を比べる（指紋と同じ50シードまで。issue #2479 で当たりが12の外へ動いた）。</summary>
    private const ulong MaxSeeds = 50;

    /// <summary>1試合の中では結果に出ない能力（理由つき）。ここに無い能力が効かなくなったら赤くなる。</summary>
    private static readonly Dictionary<string, string> NotInOneGame = new()
    {
        ["pitcher_recovery"] = "連戦の回復にだけ効く（単一試合には前の登板が無い）",
    };

    private static bool Changes(System.Func<Player, int, Player>? edit,
        SchoolStyle away = SchoolStyle.SmallBall, SchoolStyle home = SchoolStyle.AceDependent)
    {
        for (ulong seed = 1; seed <= MaxSeeds; seed++)
            if (GameResultDigest.Sha256Of(DeterminismCards.RunVaried(seed, edit, away, home))
                != GameResultDigest.Sha256Of(DeterminismCards.RunShared("varied", seed)))
                return true;
        return false;
    }

    private static int IndexOf(string id) => AbilityCatalog.All.Select((a, i) => (a, i)).First(x => x.a.Id == id).i;

    /// <summary>台帳の能力を1つずつ動かす（低い側と高い側を入れ替える）と、指紋が変わる。</summary>
    [Fact]
    public void EveryAbility_MovesTheDigest()
    {
        var silent = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, AbilityCatalog.All.Count, k =>
        {
            if (!Changes((p, i) => DeterminismCards.WithAbility(p, k, 1.0 - DeterminismCards.VariedShare(i, k))))
                silent.Add(AbilityCatalog.All[k].Id);
        });
        _out.WriteLine("動かない能力: " + string.Join(", ", silent.OrderBy(x => x)));
        Assert.Equal(NotInOneGame.Keys.OrderBy(x => x), silent.OrderBy(x => x));
    }

    /// <summary>能力の取り違え（値を2つの能力で入れ替える＝コードが読む能力を取り違えたのと同じ）で、指紋が変わる。</summary>
    [Theory]
    [InlineData("arm", "fielding")]
    [InlineData("fielding", "catching")]
    [InlineData("contact", "discipline")]
    [InlineData("speed", "baserunning")]
    [InlineData("pitcher_control", "pitcher_sense")]
    public void SwappingTwoAbilities_MovesTheDigest(string a, string b)
    {
        int ia = IndexOf(a), ib = IndexOf(b);
        Assert.True(Changes((p, i) => DeterminismCards.WithAbility(
            DeterminismCards.WithAbility(p, ia, DeterminismCards.VariedShare(i, ib)), ib, DeterminismCards.VariedShare(i, ia))));
    }

    /// <summary>特殊能力を外すと指紋が変わる。</summary>
    [Fact]
    public void Skills_MoveTheDigest() => Assert.True(Changes((p, _) => p with { Skills = SkillSet.Empty }));

    /// <summary>どちらの校の校風も指紋に効いている。</summary>
    [Fact]
    public void SchoolStyles_MoveTheDigest()
    {
        Assert.True(Changes(null, away: SchoolStyle.Standard), "先攻の校風が効いていない");
        Assert.True(Changes(null, home: SchoolStyle.Standard), "後攻の校風が効いていない");
    }

    /// <summary>選手どうしでも、同じ選手の中の能力どうしでも、値が揃っていない（取り違えが指紋に出る前提）。</summary>
    [Fact]
    public void Values_AreSpreadOut()
    {
        for (var k = 0; k < AbilityCatalog.All.Count; k++)
        {
            var shares = Enumerable.Range(0, DeterminismCards.VariedTeamSize * 2).Select(i => DeterminismCards.VariedShare(i, k)).ToList();
            Assert.Equal(shares.Count, shares.Distinct().Count());
        }
        for (var i = 0; i < DeterminismCards.VariedTeamSize * 2; i++)
        {
            var shares = Enumerable.Range(0, AbilityCatalog.All.Count).Select(k => DeterminismCards.VariedShare(i, k)).ToList();
            Assert.Equal(shares.Count, shares.Distinct().Count());
        }
    }
}
