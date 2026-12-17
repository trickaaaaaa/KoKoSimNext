using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;
using static KokoSim.Engine.Match.Game.EarnedRunEvent;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>自責点の数え直しの台帳（規則 9.16・issue #1934）を、塁の動きを直接与えて確かめる。</summary>
public sealed class EarnedRunLedgerTests
{
    private static readonly IReadOnlyList<Player> Lineup = DeterminismCards.Team("A").BattingOrder;
    private static readonly Player A = Lineup[0], B = Lineup[1], C = Lineup[2], D = Lineup[3], Starter = Lineup[7], Reliever = Lineup[8];

    private sealed class Half
    {
        public readonly Dictionary<Player, int> Earned = new() { [Starter] = 0, [Reliever] = 0 };
        public readonly Dictionary<Player, Player> Owner = new();
        private readonly EarnedRunLedger _ledger;
        private BaseState _bases = new();
        public Half() { _ledger = new EarnedRunLedger((x, y) => x.Equals(y), p => Earned[p]++); _ledger.Enter(Starter, _bases, 0); }

        public Half Do(EarnedRunEvent kind, Player? batter, Player? first, Player? second, Player? third,
            Player[]? home = null, int hit = 0, int outs = 0, Dictionary<Player, int>? withoutError = null)
        {
            _bases = new BaseState { First = first, Second = second, Third = third };
            _ledger.Apply(kind, batter, hit, _bases, home ?? Array.Empty<Player>(), p => Owner.TryGetValue(p, out var o) ? o : Starter, outs,
                withoutError);
            return this;
        }
        public Half Relieve(int outs) { _ledger.Enter(Reliever, _bases, outs); return this; }
        public int Er => Earned[Starter];
    }

    /// <summary>単打で出て、二塁へ進んだところから始める。</summary>
    private static Half OnSecond() => new Half().Do(Hit, A, A, null, null, hit: 1).Do(Running, null, null, A, null);

    [Theory]
    [InlineData(Running, 1)]      // 暴投
    [InlineData(PassedBall, 0)]   // 捕逸
    public void RunOnABatteryMiss_IsEarnedOnlyForAWildPitch(EarnedRunEvent kind, int er)
        => Assert.Equal(er, OnSecond().Do(Running, null, null, null, A).Do(kind, null, null, null, null, new[] { A }).Er);

    /// <summary>捕逸で進んだ分が無くても、後の安打で還れたなら自責点。</summary>
    [Fact]
    public void PassedBallAdvance_ThenAHitThatWouldHaveScoredHimAnyway_IsEarned()
    {
        Assert.Equal(0, OnSecond().Do(PassedBall, null, null, null, A).Do(Out, B, null, null, null, new[] { A }, outs: 1).Er);   // 犠飛
        Assert.Equal(1, OnSecond().Do(PassedBall, null, null, null, A).Do(Hit, B, null, B, null, new[] { A }, hit: 2).Er);       // 二塁打
    }

    /// <summary>還った時点では自責点でなくても、その後の安打で還れたはずなら、さかのぼって自責点になる。</summary>
    [Fact]
    public void ARunScoredOnAPassedBall_BecomesEarned_WhenALaterHitWouldHaveScoredIt()
    {
        var h = OnSecond().Do(Running, null, null, null, A).Do(PassedBall, null, null, null, null, new[] { A });
        Assert.Equal(0, h.Er);
        h.Do(Hit, B, B, null, null, hit: 1);
        Assert.Equal(1, h.Er);
        h.Do(Hit, C, C, B, null, hit: 1);
        Assert.Equal(1, h.Er);   // 二重に数えない
    }

    /// <summary>3アウトのはずの後の安打では、さかのぼらない。</summary>
    [Fact]
    public void NothingBecomesEarned_AfterTheWouldBeThirdOut()
    {
        var h = OnSecond().Do(PassedBall, null, null, null, A).Do(Out, B, null, null, null, new[] { A }, outs: 1)
            .Do(Error, C, C, null, null).Do(Out, D, C, null, null, outs: 1).Do(Hit, B, null, null, null, new[] { C, B }, hit: 4);
        Assert.Equal(0, h.Er);
    }

    /// <summary>失策の打席でそのまま生還した走者は、失策が無ければ三塁に残っていた。</summary>
    [Fact]
    public void RunOnTheErrorItself_IsUnearned_UntilAHitWouldHaveScoredIt()
    {
        var h = OnSecond().Do(Running, null, null, null, A).Do(Error, B, B, null, null, new[] { A });
        Assert.Equal(0, h.Er);
        Assert.Equal(1, h.Do(Hit, C, C, null, B, hit: 1).Er);
    }

    /// <summary>ファンブルで余分に進んだ分は無かったことにする。</summary>
    [Fact]
    public void OutfieldFumble_CountsOnlyTheBasesOfTheHit()
    {
        // 一塁走者が単打＋ファンブルで生還（失策が無ければ二塁止まり）。
        var h = new Half().Do(Hit, A, A, null, null, hit: 1).Do(FumbledHit, B, null, B, null, new[] { A }, hit: 1);
        Assert.Equal(0, h.Er);
        // 打者Bも一塁のはずだった＝次の単打では、A も B もまだ還れない。
        Assert.Equal(0, h.Do(Hit, C, C, null, B, hit: 1).Er);
        // その次が二塁打なら、三塁まで来ていた A だけが還れた（一塁からの B はまだ三塁）。
        Assert.Equal(1, new Half().Do(Hit, A, A, null, null, hit: 1).Do(FumbledHit, B, null, B, null, new[] { A }, hit: 1)
            .Do(Hit, C, null, C, null, new[] { B }, hit: 2).Er);
        // 三塁走者は単打だけで還れた＝自責点。
        Assert.Equal(1, OnSecond().Do(Running, null, null, null, A).Do(FumbledHit, B, null, B, null, new[] { A }, hit: 1).Er);
    }

    /// <summary>失策の走者を封殺して残った打者は、失策が無ければアウトだった。自分で出た走者の封殺なら自責点になりうる。</summary>
    [Fact]
    public void BatterReachingOnAForceOfAnErrorRunner_IsUnearned()
    {
        Assert.Equal(1, new Half().Do(Error, A, A, null, null).Do(Out, B, B, null, null).Do(Hit, C, null, null, null, new[] { B, C }, hit: 4).Er);   // C だけ
        Assert.Equal(2, new Half().Do(Hit, A, A, null, null, hit: 1).Do(Out, B, B, null, null).Do(Hit, C, null, null, null, new[] { B, C }, hit: 4).Er);
    }

    /// <summary>失策の走者が走塁死しても、アウトは二重に数えない（失策のときに数えてある）。</summary>
    [Fact]
    public void ErrorRunnerCaughtStealing_IsNotASecondOut()
    {
        var h = new Half().Do(Error, A, A, null, null).Do(Running, null, null, null, null).Do(Out, B, null, null, null, outs: 1)
            .Do(Hit, C, null, null, null, new[] { C }, hit: 4);
        Assert.Equal(1, h.Er);   // 失策1＋凡打1＝2アウト
    }

    /// <summary>自分で出た走者の走塁死は、無かった回でもアウト。</summary>
    [Fact]
    public void CleanRunnerCaughtStealing_IsAnOut()
    {
        var h = new Half().Do(Hit, A, A, null, null, hit: 1).Do(Running, null, null, null, null).Do(Out, B, null, null, null, outs: 1)
            .Do(Error, C, C, null, null).Do(Hit, D, null, null, null, new[] { C, D }, hit: 4);
        Assert.Equal(0, h.Er);
    }

    [Theory]
    [InlineData(Running, 2)]      // 暴投の振り逃げ＝自責点
    [InlineData(PassedBall, 1)]   // 捕逸の振り逃げ＝打者はアウトだったもの
    public void DroppedThirdStrike_DependsOnWhoseMissItWas(EarnedRunEvent kind, int er)
        => Assert.Equal(er, new Half().Do(kind, A, A, null, null).Do(Hit, B, null, null, null, new[] { A, B }, hit: 4).Er);

    /// <summary>四死球は、無かった回で押し出されるときだけ進む。</summary>
    [Fact]
    public void Walk_MovesOnlyForcedRunners()
    {
        // 二塁の走者が捕逸で三塁へ。満塁の押し出しで実際は還るが、無かった回でも二塁から押し出されて三塁まで。
        var h = OnSecond().Do(PassedBall, null, null, null, A).Do(Walk, B, B, null, A).Do(Walk, C, C, B, A).Do(Walk, D, D, C, B, new[] { A });
        Assert.Equal(1, h.Er);
        // 一塁が埋まっていない四球では動かない。
        Assert.Equal(0, OnSecond().Do(PassedBall, null, null, null, A).Do(Walk, B, B, null, A).Do(Out, C, B, null, null, new[] { A }, outs: 1).Er);
    }

    /// <summary>回の途中から投げた投手は、その前の失策で逃したアウトの恩恵を受けない（9.16(i)）。</summary>
    [Fact]
    public void Reliever_DoesNotGetTheBenefitOfEarlierErrors()
    {
        var h = new Half().Do(Out, A, null, null, null, outs: 1).Do(Out, B, null, null, null, outs: 1).Do(Error, C, C, null, null).Relieve(outs: 2);
        h.Owner[D] = Reliever;
        h.Do(Hit, D, null, null, null, new[] { C, D }, hit: 4);
        Assert.Equal((0, 1), (h.Earned[Starter], h.Earned[Reliever]));
    }

    /// <summary>救援の登板後の失策は、救援の得点にも効く。</summary>
    [Fact]
    public void Reliever_GetsTheBenefitOfErrorsBehindHim()
    {
        var h = new Half().Do(Out, A, null, null, null, outs: 1).Do(Out, B, null, null, null, outs: 1).Relieve(outs: 2);
        h.Owner[C] = h.Owner[D] = Reliever;
        h.Do(Error, C, C, null, null).Do(Hit, D, null, null, null, new[] { C, D }, hit: 4);
        Assert.Equal((0, 0), (h.Earned[Starter], h.Earned[Reliever]));
    }

    /// <summary>単打でも三塁に残った走者は、失策が無かった回でも三塁に残る。</summary>
    [Fact]
    public void RunnerWhoHeldOnAHit_IsNotMovedPastHisRealBase()
    {
        var h = OnSecond().Do(Running, null, null, null, A).Do(Hit, B, B, null, A, hit: 1);
        Assert.Equal(0, h.Do(PassedBall, null, null, B, null, new[] { A }).Er);
        // 暴投で還れば自責点（三塁にいたことを見失わない）。
        Assert.Equal(1, OnSecond().Do(Running, null, null, null, A).Do(Hit, B, B, null, A, hit: 1).Do(Running, null, null, B, null, new[] { A }).Er);
    }

    /// <summary>失策が無ければ3アウト目だった犠飛の得点は自責点でない（アウトが先）。</summary>
    [Fact]
    public void SacrificeFlyThatWouldHaveBeenTheThirdOut_IsUnearned()
    {
        Half Third() => new Half().Do(Hit, A, null, null, A, hit: 3).Do(Out, B, null, null, A, outs: 1);
        Assert.Equal(1, Third().Do(Out, D, null, null, null, new[] { A }, outs: 1).Er);
        Assert.Equal(0, Third().Do(Error, C, C, null, A).Do(Out, D, C, null, null, new[] { A }, outs: 1).Er);
    }

    /// <summary>
    /// 単打で二塁走者が本塁へ向かい、バックホームが逸れて還った（issue #2360）: 悪送球が無ければ三塁止まり＝自責点にしない。
    /// 後の安打で還れたはずなら、さかのぼって自責点になる。
    /// </summary>
    [Fact]
    public void RunScoredOnAWildThrowHome_IsUnearned_UntilALaterHitWouldHaveScoredIt()
    {
        var h = OnSecond().Do(Hit, B, B, null, null, new[] { A }, hit: 1, withoutError: new() { [A] = 3, [B] = 1 });
        Assert.Equal(0, h.Er);
        h.Do(Hit, C, C, B, null, hit: 1);   // 単打：三塁にいたはずの走者は還れた
        Assert.Equal(1, h.Er);
    }

    /// <summary>悪送球で押し上げられて還った走者も、悪送球が無かった場合の塁より先へ進めない（issue #2360）。</summary>
    [Fact]
    public void RunnerPushedHomeByAWildThrow_IsUnearned()
    {
        // 三塁に A、単打で打者 B。三塁への悪送球（別の走者）で A が押し上げられて還った＝A は三塁止まりの扱いだが
        // 単打なら三塁走者は還れる＝自責点。二塁にいた C が押し上げで還った（悪送球が無ければ三塁）＝自責点にしない。
        var h = new Half().Do(Hit, A, A, null, null, hit: 1).Do(Running, null, null, null, A)
            .Do(Walk, C, C, null, A).Do(Running, null, null, C, A);
        Assert.Equal(0, h.Er);
        h.Do(Hit, B, B, null, null, new[] { A, C }, hit: 1, withoutError: new() { [C] = 3, [B] = 1 });
        Assert.Equal(1, h.Er);
    }
}
