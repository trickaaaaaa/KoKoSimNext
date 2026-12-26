using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>issue #2511: 送りバントの打席で走者が盗塁死して塁が空いたら、以降の球にバントの上書きを掛けない。</summary>
public sealed class SacrificeBuntRunnerGoneTests
{
    private static Player Pos(FieldPosition pos) => new() { Position = pos, Contact = 50, Power = 50, Bunt = 50 };

    private sealed class BuntThenStealBrain : ITacticsBrain, IPitchTacticsBrain
    {
        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => OffensiveSign.SacrificeBunt;
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => DefensiveTactics.Default;
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng) => null;
        public PitchTacticsDirective? CallPitchAction(in PitchTacticsSituation s, IRandomSource rng) => null;
    }

    private static Team TeamOf(string name, ITacticsBrain? brain) => new()
    {
        Name = name,
        BattingOrder = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        },
        PitcherSlot = 8,
        Tactics = brain,
    };

    [Fact]
    public void AfterRunnerIsCaughtStealing_NextPitchIsNotBunted()
    {
        var checkedAny = 0;
        for (var seed = 1; seed <= 40; seed++)
        {
            var prog = new MatchProgression(TeamOf("A", new BuntThenStealBrain()), TeamOf("H", null),
                new GameContext { CaptureTimelines = true, CapturePitches = true },
                20261100UL + (ulong)seed, new ScenarioStart { Inning = 8, IsTop = true, Outs = 0, OnFirst = true });
            prog.ForceNext(ForcedOutcome.StealCaught);
            var guard = 0;
            var stolen = false;
            while (guard++ < 12)
            {
                var r = prog.AdvancePitch();
                if (r != AdvancePitchResult.Pitch) break;
                var lp = prog.LastPitch;
                if (lp is null) continue;   // 采配窓
                if (lp.StealPlay is not null && !lp.BaseFirst && !lp.BaseSecond && !lp.BaseThird)
                {
                    stolen = true;
                    continue;
                }
                if (!stolen) continue;
                if (lp.PitchNumberInPa > 1)
                {
                    // 塁が空いたあとの球は送りバントの構えにならない
                    Assert.NotEqual(PitchBattingOverride.Bunt, lp.Pitch.BattingSign);
                    checkedAny++;
                }
                if (lp.EndsPlateAppearance) break;
            }
        }
        Assert.True(checkedAny > 0, "盗塁死のあとの球を1つも観測できなかった");
    }

    // ===== issue #2512: 2アウトからのバントは犠打にしない（公認野球規則 9.08(a)） =====

    private sealed class AlwaysBuntBrain : ITacticsBrain, IPitchTacticsBrain
    {
        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => OffensiveSign.SacrificeBunt;
        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => DefensiveTactics.Default;
        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng) => null;
        public PitchTacticsDirective? CallPitchAction(in PitchTacticsSituation s, IRandomSource rng) => null;
    }

    /// <summary>最初の打席が終わるまで進め、攻撃側（アウェイ）の犠打数を返す。
    /// 犠打か打数かは <c>RecordBatting</c> が同じ印で分けるので、2アウトで犠打0なら打数に入っている（#2512）。</summary>
    private static int SacrificesInFirstPa(int outs, ulong seed)
    {
        var away = TeamOf("A", new AlwaysBuntBrain());
        var prog = new MatchProgression(away, TeamOf("H", null),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, seed,
            new ScenarioStart { Inning = 8, IsTop = true, Outs = outs, OnFirst = true });
        for (var guard = 0; guard < 30; guard++)
        {
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) break;
            if (prog.LastPitch is { EndsPlateAppearance: true }) break;
        }
        var sh = 0;
        foreach (var p in away.BattingOrder) sh += prog.TodayBattingOf(true, p)?.SacrificeHits ?? 0;
        return sh;
    }

    [Fact]
    public void TwoOuts_BuntIsNeverASacrifice()
    {
        for (var seed = 1UL; seed <= 60; seed++)
            Assert.Equal(0, SacrificesInFirstPa(2, 20261200UL + seed));
    }

    [Fact]
    public void LessThanTwoOuts_BuntSacrificeIsStillCounted()
    {
        var total = 0;
        for (var seed = 1UL; seed <= 60; seed++)
            total += SacrificesInFirstPa(0, 20261200UL + seed);
        Assert.True(total > 0, "0アウトの送りバントで犠打が1つも付かなかった");
    }
}
