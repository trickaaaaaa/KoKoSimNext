using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 試合間の回復モデル本流配線（設計書02 §1.1e-2, issue #41）。<see cref="PitchRecoveryModel"/> 自体は
/// <c>PitchRecoveryTests</c> で検証済み。ここでは <see cref="GameEngine.Play"/> の pitchRecovery 引数が
/// 実際に継投判断・実効能力へ反映されること、既定（null）では従来挙動・統計帯を一切変えないことを固定する。
/// PitchLimitTests（球数制限, 設計書05 §1.3）と同型の検証形。
/// </summary>
public sealed class PitchRecoveryWiringTests
{
    private static (Team Away, Team Home, Player HomeStarter) Teams(ulong seed)
    {
        var rng = new Xoshiro256Random(seed);
        var away = StrengthTeamFactory.Create(52, "A", rng);
        var home = StrengthTeamFactory.Create(52, "B", rng);
        return (away, home, home.BattingOrder[home.PitcherSlot]);
    }

    [Fact]
    public void PitchRecovery_WithLowEffectiveStamina_ForcesEarlyRelief()
    {
        var (away, home, starter) = Teams(5);
        // 連戦で実効目安が30球まで落ちた想定（素の目安は100前後）。マージン25を足しても55球前後で継投。
        var recovery = new Dictionary<Player, double> { [starter] = 30.0 };
        var degraded = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(9), homePitchRecovery: recovery);
        var fresh = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(9));

        Assert.True(degraded.HomePitching[0].Pitches < 70,
            $"実効目安30で降板した先発の球数が多すぎる: {degraded.HomePitching[0].Pitches}");
        Assert.True(fresh.HomePitching[0].Pitches > degraded.HomePitching[0].Pitches + 20,
            $"回復劣化なし({fresh.HomePitching[0].Pitches})が劣化あり({degraded.HomePitching[0].Pitches})より十分多くない");
        Assert.True(degraded.HomePitching.Count >= 2, "継投が発生していない（先発のみ）");
    }

    [Fact]
    public void NoPitchRecovery_BandUnchanged()
    {
        // 既定（pitchRecovery=null）なら試合は1ビットも変わらない＝帯保護（Balance CLI 等は常にこちら）。
        var (away, home, _) = Teams(5);
        var baseline = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(9));
        var withNullRecovery = GameEngine.Play(
            away, home, new GameContext(), new Xoshiro256Random(9),
            awayPriorWeekPitches: null, homePriorWeekPitches: null,
            awayPitchRecovery: null, homePitchRecovery: null);

        Assert.Equal(baseline.AwayRuns, withNullRecovery.AwayRuns);
        Assert.Equal(baseline.HomeRuns, withNullRecovery.HomeRuns);
        Assert.Equal(baseline.TotalPitches, withNullRecovery.TotalPitches);
        Assert.Equal(baseline.PitcherChanges, withNullRecovery.PitcherChanges);
        Assert.Equal(baseline.HomePitching[0].Pitches, withNullRecovery.HomePitching[0].Pitches);
    }

    [Fact]
    public void EmptyPitchRecoveryDictionary_BehavesSameAsNull()
    {
        // 空辞書（対象投手が誰も登録されていない）も従来挙動と一致する＝素の目安投球数へフォールバック。
        var (away, home, _) = Teams(5);
        var baseline = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(9));
        var withEmpty = GameEngine.Play(
            away, home, new GameContext(), new Xoshiro256Random(9),
            homePitchRecovery: new Dictionary<Player, double>());

        Assert.Equal(baseline.HomePitching[0].Pitches, withEmpty.HomePitching[0].Pitches);
        Assert.Equal(baseline.PitcherChanges, withEmpty.PitcherChanges);
    }

    [Fact]
    public void PitchRecovery_IsDeterministic()
    {
        var (away, home, starter) = Teams(5);
        var recovery = new Dictionary<Player, double> { [starter] = 40.0 };
        var a = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(3), homePitchRecovery: recovery);
        var b = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(3), homePitchRecovery: recovery);
        Assert.Equal(a.HomeRuns, b.HomeRuns);
        Assert.Equal(a.AwayRuns, b.AwayRuns);
        Assert.Equal(a.HomePitching[0].Pitches, b.HomePitching[0].Pitches);
        Assert.Equal(a.PitcherChanges, b.PitcherChanges);
    }

    [Fact]
    public void TeamState_RecoveryDeficit_IsRawMinusEffective_AndTankStaysRaw()
    {
        // issue #2060（A2）: 連戦の消耗はタンク（目安）を縮めず、開始時の疲れ（欠け）として持つ。
        var (away, home, starter) = Teams(11);
        var state = new TeamState(home);
        Assert.Equal(0.0, state.RecoveryDeficitPitches(starter));

        state.SetPitchRecovery(new Dictionary<Player, double> { [starter] = 42.0 });
        Assert.Equal(starter.Pitching.StaminaPitches, state.EffectiveBaseStamina(starter));
        Assert.Equal(starter.Pitching.StaminaPitches - 42.0, state.RecoveryDeficitPitches(starter), 9);

        // 別の投手（辞書未登録）は欠けなし。
        var reliever = home.Reserves[0];
        Assert.Equal(0.0, state.RecoveryDeficitPitches(reliever));

        state.SetPitchRecovery(null);
        Assert.Equal(0.0, state.RecoveryDeficitPitches(starter));
    }

    [Fact]
    public void StartingPitcher_BeginsTired_StaminaBarMatchesEffectiveOverRaw()
    {
        // 戻りきっていない先発は、1球目の前からスタミナバーが「実効÷素の目安」まで欠けている（issue #2060・2026-12-06 オーナー決定）。
        var (_, home, starter) = Teams(11);
        var state = new TeamState(home);
        state.SetPitchRecovery(new Dictionary<Player, double> { [starter] = 42.0 });
        state.BeginWithRecoveryDeficit();

        Assert.Equal(0, state.PitchesThrown);
        Assert.Equal(starter.Pitching.StaminaPitches - 42.0, state.FatiguePitches, 9);
        Assert.Equal(42.0 / starter.Pitching.StaminaPitches, state.LivePitcherLine().StaminaRemaining, 9);
    }

    [Fact]
    public void StartingPitcher_FullyRested_BeginsFresh()
    {
        var (_, home, starter) = Teams(11);
        var state = new TeamState(home);
        state.SetPitchRecovery(new Dictionary<Player, double> { [starter] = starter.Pitching.StaminaPitches });
        state.BeginWithRecoveryDeficit();
        Assert.Equal(0.0, state.FatiguePitches);
        Assert.Equal(1.0, state.LivePitcherLine().StaminaRemaining);
    }

    [Fact]
    public void TiredStarter_ReachesReliefAtSamePitchCount_ButTiresEarlier()
    {
        // 継投の判定に届く球数は、タンクを縮めていた今までと同じ（実効目安＋マージン）。違うのは開始時から疲れが溜まっていること＝
        // 実効目安の手前から球が落ち始める（バテ始めはタンク×OnsetRatio＝素の目安の6割の疲れで来る）。
        var (_, home, starter) = Teams(11);
        var fatigue = new FatigueCoefficients();
        var raw = starter.Pitching.StaminaPitches;
        const double effective = 30.0;
        var state = new TeamState(home);
        state.SetPitchRecovery(new Dictionary<Player, double> { [starter] = effective });
        state.BeginWithRecoveryDeficit();

        var stamina = state.EffectiveBaseStamina(starter);
        // 継投の線（目安−マージン）までに投げられる球数＝実効目安−マージン（今までと同じ）。
        Assert.Equal(effective - fatigue.RelievePitchMargin, stamina - fatigue.RelievePitchMargin - state.FatiguePitches, 9);

        // 1球目からもう落ち始めている（素の目安の6割より多く欠けている投手）。
        Assert.True(raw - effective > raw * fatigue.OnsetRatio);
        var (velDrop, _) = PitchingFatigue.Drops(state.FatiguePitches, stamina, fatigue);
        Assert.True(velDrop > 0.0, $"開始時に球速が落ちていない（疲れ {state.FatiguePitches:F1} / 目安 {stamina:F1}）");
    }
}
