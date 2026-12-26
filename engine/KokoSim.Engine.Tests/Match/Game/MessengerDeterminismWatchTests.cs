using System.Linq;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 伝令役の人選（issue #716）の見張り（issue #721・#3090）。2本ある:
/// ① 係数が試合に届いている検査＝伝令役の係数を中立にすると、500シードのどれかで digest が変わる（シードを広く取る）。
/// ② ベースラインの見張りが効いている検査＝messenger カードのベースラインと同じシード（1〜50）のうち、中立にすると
///   digest が変わる本数を数え、0本なら「シードを選び直す」と知らせる（0本だと人選の変更が指紋に出ない）。
/// 他のカードは控えが中立で、この差が出ない。
/// </summary>
public sealed class MessengerDeterminismWatchTests
{
    [Fact]
    public void MessengerFactor_ReachesTheGame_Over500Seeds()
    {
        var neutral = new GameContext
        {
            Tactics = new TacticsCoefficients { MessengerFactorMin = 1.0, MessengerFactorMax = 1.0 },
        };
        // 決定論ゲート共通の50シード（DeterminismCards.Seeds）だけに固定すると、伝令役と無関係な
        // エンジン変更（打球判定の校正等）が試合全体のRNG消費列をずらすだけで「たまたまこの50本には
        // 伝令役が利く分岐点が無い」という偽陰性になりうる（issue #1135対応時に実際に発生・幅を広げた
        // 500シードでは34本が分岐=見張り自体は健全）。見張りの対象はこのテスト専用に広く取る。
        var changed = Enumerable.Range(1, 500)
            .Select(i => (ulong)i)
            .AsParallel()
            .Any(seed => GameResultDigest.Sha256Of(DeterminismCards.RunMessenger(seed, new GameContext()))
                        != GameResultDigest.Sha256Of(DeterminismCards.RunMessenger(seed, neutral)));
        Assert.True(changed, "伝令役の係数を中立にしても digest が1つも変わらない＝人選が試合に届いていない（見張りが効かない）");
    }

    [Fact]
    public void MessengerCard_BaselineSeeds_BranchOnTheMessengerFactor()
    {
        var neutral = new GameContext
        {
            Tactics = new TacticsCoefficients { MessengerFactorMin = 1.0, MessengerFactorMax = 1.0 },
        };
        var branching = DeterminismCards.Seeds()
            .AsParallel()
            .Count(seed => GameResultDigest.Sha256Of(DeterminismCards.RunMessenger(seed, new GameContext()))
                           != GameResultDigest.Sha256Of(DeterminismCards.RunMessenger(seed, neutral)));
        Assert.True(branching >= 1,
            "messenger カードのベースライン（シード1〜50）に、伝令役の人選で結果が分かれる試合が1本も無い。"
            + "このカードでは人選の変更が指紋に出ない＝messenger カードのシードを選び直すこと（issue #3090）");
    }

    [Fact]
    public void AvgCard_ReservesAreNeutral_SoMessengerFactorIsAlwaysOne()
    {
        // 既存カードの控えは中立＝伝令役の係数は誰でも1.0（だから messenger カードが要る）。
        var t = DeterminismCards.Team("A");
        var c = new TacticsCoefficients();
        var pc = new KokoSim.Engine.Players.PersonalityCoefficients();
        foreach (var r in t.Reserves)
            Assert.Equal(1.0, TimeoutMessenger.Factor(r, t.BattingOrder[8], toPitcher: true, c, pc), 10);
    }
}
