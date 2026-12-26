using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 「分岐の外では1ビットも変わらない」を試合エンジンを通して固定する（issue #3090 項目3・元 #2611）。
/// 同じ呼び出しを2回比べるだけだと分岐が消えても緑になるので、変える入力（対左経験・天候）だけを変えた2試合の指紋
/// （<see cref="GameResultDigest"/>）を比べる。「変わるべき側で変わる」対照も同じテストに置く＝検査が効いている証拠。
/// </summary>
public sealed class GateIdentityTests
{
    private static readonly ulong[] Seeds = { 1, 2, 3, 4, 5, 6 };

    private static Team WithBatters(Team t, System.Func<Player, Player> f)
        => t with
        {
            BattingOrder = t.BattingOrder.Select(f).ToList(),
            Reserves = t.Reserves.Select(f).ToList(),
        };

    private static string Digest(Team away, Team home, ulong seed)
        => GameResultDigest.Canonical(GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(seed)));

    /// <summary>相手投手の投げ手を全員そろえる（先発もリリーフも）。</summary>
    private static Team Throwing(Team t, Handedness h) => WithBatters(t, p => p with { Throws = h });

    [Fact]
    public void RightHandedOpponent_LeftExperienceDoesNotChangeTheGame()
    {
        var inexperienced = WithBatters(DeterminismCards.Team("A"), p => p with { LeftExperiencePa = 0.0 });
        var home = Throwing(DeterminismCards.Team("H"), Handedness.Right);
        foreach (var seed in Seeds)
            Assert.Equal(
                Digest(DeterminismCards.Team("A"), home, seed),
                Digest(inexperienced, home, seed));
    }

    [Fact]
    public void LeftHandedOpponent_LeftExperienceChangesTheGame()
    {
        // 対照: 左投手に替えると、同じ「対左経験0」の差が結果に出る（右投手側の恒等性の検査が効いている証拠）。
        var inexperienced = WithBatters(DeterminismCards.Team("A"), p => p with { LeftExperiencePa = 0.0 });
        var home = Throwing(DeterminismCards.Team("H"), Handedness.Left);
        var differing = Seeds.Count(seed =>
            Digest(DeterminismCards.Team("A"), home, seed) != Digest(inexperienced, home, seed));
        Assert.True(differing >= Seeds.Length / 2, $"左投手相手で指紋が変わった試合が {differing}/{Seeds.Length} しか無い");
    }

    [Fact]
    public void WeatherOff_IsBitIdenticalToNoWeather_AndOnDiffers()
    {
        // 天候の係数が文脈に載っていても applyWeather:false なら、天候なしの文脈と1ビットも変わらない。
        var withBlock = new GameContext { Weather = new WeatherCoefficients { Enabled = true } };
        var off = KokoSim.Balance.GameSimulation.ApplyWeatherChoice(withBlock, applyWeather: false);
        var on = KokoSim.Balance.GameSimulation.ApplyWeatherChoice(withBlock, applyWeather: true);
        var differing = 0;
        foreach (var seed in Seeds)
        {
            var baseline = GameResultDigest.Canonical(
                GameEngine.Play(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), new Xoshiro256Random(seed)));
            var offResult = GameResultDigest.Canonical(
                GameEngine.Play(DeterminismCards.Team("A"), DeterminismCards.Team("H"), off, new Xoshiro256Random(seed)));
            var onResult = GameResultDigest.Canonical(
                GameEngine.Play(DeterminismCards.Team("A"), DeterminismCards.Team("H"), on, new Xoshiro256Random(seed)));
            Assert.Equal(baseline, offResult);
            if (baseline != onResult) differing++;
        }
        Assert.True(differing >= 1, "天候オンでは結果が変わるはず（対照）");
    }
}
