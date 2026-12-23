using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 校風「全員野球」の采配の分岐（issue #2478・設計書11 §3）。早めの継投がどのティアでも発火すること、係数を0にすれば
/// 型なしと同じになること、ほかの校風には効かないことを見る。回数の倍率は <see cref="TotalBaseballFrequencyTests"/>（Heavy）。
/// </summary>
public sealed class TotalBaseballStyleTests
{
    private static readonly EnemyAiCoefficients Ai = new();

    /// <summary>崩れ・動揺・僅差終盤のどれにも当たらない（6点差・失点なし）、疲れだけの場面。</summary>
    private static PitchingChangeSituation Tired(int inning, double fatiguePitches)
        => new(inning, 9, 0, 6, 0, false, false, false, fatiguePitches, StaminaTarget: 90, RelieveMargin: 25,
            ReliefAvailable: true, new[] { new Player { Name = "控え", Position = KokoSim.Engine.Match.Field.FieldPosition.Pitcher } });

    private static AiTacticsBrain Brain(SchoolStyle style, int tierRank, EnemyAiCoefficients? ai = null)
        => new(new AiProfile(100, tierRank, style), aiCoeff: ai);

    /// <summary>種を変えて100回問い合わせた発火の数（采配能力100＝ほぼ外さない）。</summary>
    private static int Fires(AiTacticsBrain brain, PitchingChangeSituation s)
        => Enumerable.Range(1, 100).Count(seed => brain.CallPitchingChange(s, new Xoshiro256Random((ulong)seed)) is not null);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void EarlierRelief_FiresAtEveryTier_ButNotForStandard(int tierRank)
    {
        // 基本トリガーは 90+25=115 球。全員野球はそれより TotalBaseballReliefPitchesEarlier 球早い。
        var at = 115 - Ai.TotalBaseballReliefPitchesEarlier;
        var from = Ai.TotalBaseballReliefFromInning;
        var total = Brain(SchoolStyle.TotalBaseball, tierRank);

        Assert.True(Fires(total, Tired(from, at)) > 80);
        Assert.Equal(PitchingChangeReason.Fatigue, Enumerable.Range(1, 100)
            .Select(seed => total.CallPitchingChange(Tired(from, at), new Xoshiro256Random((ulong)seed))).First(d => d is not null)!.Value.Reason);
        Assert.Equal(0, Fires(total, Tired(from, at - 1)));       // 球数がまだ
        Assert.Equal(0, Fires(total, Tired(from - 1, at + 40)));  // 回がまだ
        Assert.Equal(0, Fires(Brain(SchoolStyle.Standard, tierRank), Tired(from, at)));
    }

    /// <summary>全員野球の係数をぜんぶ「型なしと同じ」にしたもの。</summary>
    private static EnemyAiCoefficients Off => new()
    {
        TotalBaseballPinchHitInningEarlier = 0, TotalBaseballPinchHitCeilingRelax = 0, TotalBaseballPinchHitImprovementRelax = 0,
        TotalBaseballPinchRunInningEarlier = 0, TotalBaseballPinchRunSpeedCeilingRelax = 0,
        TotalBaseballReliefPitchesEarlier = 0,
    };

    private const int Games = 16;

    private static string[] Digests(SchoolStyle style, EnemyAiCoefficients ai)
    {
        var digests = new string[Games];
        Parallel.For(0, Games, g =>
        {
            var rng = new Xoshiro256Random(0xB2_0000UL + (ulong)g);
            School S(int id) => new() { Id = id, Name = "T", PrefectureId = 0, Strength = 55, Style = style, TacticalSense = 50 };
            var away = StrengthTeamFactory.Create(55, "A", rng) with { Tactics = EnemyAiFactory.BrainFor(S(1), aiCoeff: ai) };
            var home = StrengthTeamFactory.Create(55, "H", rng) with { Tactics = EnemyAiFactory.BrainFor(S(2), aiCoeff: ai) };
            digests[g] = GameResultDigest.Sha256Of(GameEngine.Play(away, home, new GameContext(), rng));
        });
        return digests;
    }

    /// <summary>全員野球の係数は、ほかの校風の試合を1つも変えない。全員野球も、係数を0にすれば型なしと同じ試合になる。</summary>
    [Fact]
    public void Coefficients_TouchOnlyTotalBaseball()
    {
        foreach (var style in new[] { SchoolStyle.Standard, SchoolStyle.SmallBall, SchoolStyle.PowerHitting, SchoolStyle.DefensiveMinded, SchoolStyle.AceDependent })
            Assert.Equal(Digests(style, Off), Digests(style, Ai));

        var standard = Digests(SchoolStyle.Standard, Ai);
        Assert.Equal(standard, Digests(SchoolStyle.TotalBaseball, Off));
        Assert.NotEqual(standard, Digests(SchoolStyle.TotalBaseball, Ai));   // 係数が効いている（検査の空振り防止）
    }
}
