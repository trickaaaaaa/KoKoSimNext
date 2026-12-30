using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Debugging;

/// <summary>RandomTacticsBrain が振る手の種類（縮小で「手を減らす」ために1種類ずつ切れる）。</summary>
[Flags]
public enum RandomMoves
{
    None = 0,
    Offense = 1 << 0,
    Defense = 1 << 1,
    Timeout = 1 << 2,
    PinchHit = 1 << 3,
    PinchRun = 1 << 4,
    DefensiveSub = 1 << 5,
    Swap = 1 << 6,
    ReleaseDh = 1 << 7,
    PitchingChange = 1 << 8,
    PitchAction = 1 << 9,
    All = (1 << 10) - 1,
}

/// <summary>
/// モンキーテスト用の采配（設計書26 §4・issue #2077）。采配の入口（<see cref="ITacticsBrain"/>・
/// <see cref="IPitchTacticsBrain"/>）の全部を乱数で埋めて、エンジンの采配まわりを乱打する。
///
/// <para>既定は<b>合法な手だけ</b>を返す（候補は状況が渡した控え・走者・守備枠から選ぶ）。
/// <see cref="IllegalRate"/> が正のときは、その確率で<b>わざと不正な手</b>（控えにいない選手での代打・
/// 出場済みの選手の再出場・同じ枠同士の入替・範囲外の枠など）を返す。不正な手を受けたエンジンがどう振る舞うべきかは
/// 未決（OPEN-QUESTIONS）なので、ここは「起こす」だけで判定しない。</para>
///
/// <para>判断の乱数は呼び出しごとにエンジンが渡す Fork だけから引く＝同じ試合は同じ手を返す（不変条件#2）。
/// 内部状態（<see cref="IllegalMovesIssued"/>・出場済みの記録）は観測用で、合法な手の選択には使わない。</para>
/// </summary>
public sealed class RandomTacticsBrain : ITacticsBrain, IPitchTacticsBrain
{
    /// <summary>采配を振る頻度の目安（0〜1）。高いほど毎打席いろいろ指示する。</summary>
    public double Activity { get; }

    /// <summary>各判断点で不正な手を返す確率（0〜1）。0＝合法な手だけ。</summary>
    public double IllegalRate { get; }

    /// <summary>振る手の種類。切った種類は常に「何もしない」を返す。</summary>
    public RandomMoves Moves { get; }

    /// <summary>これまでに返した不正な手の数（観測用）。</summary>
    public int IllegalMovesIssued { get; private set; }

    // 一度でも打順に入った選手（退いた選手を「出場済み」として再投入する不正な手に使う）。
    private readonly List<Player> _everInLineup = new();

    public RandomTacticsBrain(double activity = 0.35, double illegalRate = 0.0, RandomMoves moves = RandomMoves.All)
    {
        Activity = activity;
        IllegalRate = illegalRate;
        Moves = moves;
    }

    private bool On(RandomMoves m) => (Moves & m) != 0;

    private bool Chance(IRandomSource rng, double p) => rng.NextDouble() < p;
    private bool Illegal(IRandomSource rng) => IllegalRate > 0.0 && rng.NextDouble() < IllegalRate;

    private static T Pick<T>(IReadOnlyList<T> list, IRandomSource rng) => list[rng.NextInt(0, list.Count)];

    private static T PickEnum<T>(IRandomSource rng) where T : struct, Enum
    {
        var values = (T[])Enum.GetValues(typeof(T));
        return values[rng.NextInt(0, values.Length)];
    }

    private void Observe(IReadOnlyList<Player> lineup)
    {
        foreach (var p in lineup)
            if (!_everInLineup.Contains(p)) _everInLineup.Add(p);
    }

    private static Player Ghost(IRandomSource rng) => new()
    {
        Name = "幽霊" + rng.NextInt(0, 1000).ToString(System.Globalization.CultureInfo.InvariantCulture),
        UniformNumber = 99,
        Position = FieldPosition.CenterField,
    };

    // ---- 打席頭の判断 ----

    public bool CallContactPlay(in TacticsSituation s, IRandomSource rng) => On(RandomMoves.Offense) && Chance(rng, Activity);

    public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng)
    {
        if (!On(RandomMoves.Offense)) return OffensiveSign.Swing;
        if (!Chance(rng, Activity)) return OffensiveSign.Swing;
        var legal = new List<OffensiveSign> { OffensiveSign.Swing, OffensiveSign.Take, OffensiveSign.SafetyBunt };
        var runnerOn = s.OnFirst is not null || s.OnSecond is not null || s.OnThird is not null;
        if (runnerOn && s.Outs < 2) legal.Add(OffensiveSign.SacrificeBunt);
        if (s.OnThird is not null && s.Outs < 2) legal.Add(OffensiveSign.Squeeze);
        if (s.OnFirst is not null) legal.Add(OffensiveSign.HitAndRun);
        return Pick(legal, rng);
    }

    public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng)
    {
        if (!On(RandomMoves.Defense)) return DefensiveTactics.Default;
        if (!Chance(rng, Activity)) return DefensiveTactics.Default;
        return new DefensiveTactics
        {
            Infield = PickEnum<DefenseDepth>(rng),
            Outfield = PickEnum<DefenseDepth>(rng),
            BuntShift = Chance(rng, 0.2),
            Policy = PickEnum<PitchPolicy>(rng),
            Gear = PickEnum<PitcherGear>(rng),
            IntentionalWalk = Chance(rng, 0.05),
            PitchAround = Chance(rng, 0.1),
        };
    }

    public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => On(RandomMoves.Timeout) && Chance(rng, 0.1);

    public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => On(RandomMoves.Timeout) && Chance(rng, 0.1);

    // ---- 選手交代 ----

    public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng)
    {
        if (!On(RandomMoves.PinchHit)) return null;
        Observe(s.Lineup);
        if (!Chance(rng, Activity * 0.4)) return null;
        if (Illegal(rng)) return IllegalPlayer(s.Lineup, s.Reserves, rng);
        return s.Reserves.Count == 0 ? null : Pick(s.Reserves, rng);
    }

    public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng)
    {
        if (!On(RandomMoves.PinchRun)) return null;
        Observe(s.Lineup);
        if (!Chance(rng, Activity * 0.4)) return null;
        var runners = new List<Player>(3);
        if (s.OnFirst is { } a) runners.Add(a);
        if (s.OnSecond is { } b) runners.Add(b);
        if (s.OnThird is { } c) runners.Add(c);
        if (Illegal(rng))
        {
            // 塁上にいない選手を走者に、または試合に出ている選手を代走に。
            var notRunner = runners.Count > 0 && Chance(rng, 0.5) ? runners[0] : s.UpcomingBatter;
            return (notRunner, IllegalPlayer(s.Lineup, s.Reserves, rng));
        }
        if (runners.Count == 0 || s.Reserves.Count == 0) return null;
        return (Pick(runners, rng), Pick(s.Reserves, rng));
    }

    public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng)
    {
        if (!On(RandomMoves.DefensiveSub)) return null;
        Observe(s.Lineup);
        if (!Chance(rng, Activity * 0.4)) return null;
        if (Illegal(rng))
        {
            var outgoing = Chance(rng, 0.5) ? Ghost(rng) : Pick(s.Lineup, rng);
            return (outgoing, IllegalPlayer(s.Lineup, s.Reserves, rng));
        }
        var slots = SwappableSlots(s.DefenseSlotSwappable, s.Lineup.Count);
        if (slots.Count == 0 || s.Reserves.Count == 0) return null;
        return (s.Lineup[Pick(slots, rng)], Pick(s.Reserves, rng));
    }

    /// <summary>強制交代（issue #3305）: 候補から1人をでたらめに選ぶ。不正な手では名簿にいない選手か「選ばない」を返す。</summary>
    public Player? CallForcedSub(in ForcedSubSituation s, IRandomSource rng)
    {
        if (Illegal(rng))
        {
            IllegalMovesIssued++;
            return Chance(rng, 0.5) ? Ghost(rng) : null;
        }
        return Pick(s.Candidates, rng);
    }

    public (int SlotA, int SlotB)? CallDefenseSwap(in DefenseSwapSituation s, IRandomSource rng)
    {
        if (!On(RandomMoves.Swap)) return null;
        Observe(s.Lineup);
        if (!Chance(rng, Activity * 0.3)) return null;
        if (Illegal(rng))
        {
            IllegalMovesIssued++;
            return rng.NextInt(0, 3) switch
            {
                0 => (3, 3),                               // 同じ枠どうし
                1 => (-1, rng.NextInt(0, 9)),              // 範囲外
                _ => (rng.NextInt(0, 9), 9 + rng.NextInt(0, 5)),
            };
        }
        var slots = SwappableSlots(s.Swappable, s.Lineup.Count);
        if (slots.Count < 2) return null;
        var a = Pick(slots, rng);
        int b;
        do { b = Pick(slots, rng); } while (b == a);
        return (a, b);
    }

    public FieldPosition? CallReleaseDh(in DhReleaseSituation s, IRandomSource rng)
    {
        if (!On(RandomMoves.ReleaseDh)) return null;
        Observe(s.Lineup);
        if (!Chance(rng, Activity * 0.3)) return null;
        if (Illegal(rng))
        {
            IllegalMovesIssued++;
            return Chance(rng, 0.5) ? FieldPosition.Pitcher : FieldPosition.DesignatedHitter;
        }
        var slots = SwappableSlots(s.Swappable, s.Lineup.Count);
        return slots.Count == 0 ? null : s.Lineup[Pick(slots, rng)].Position;
    }

    public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng)
    {
        if (!On(RandomMoves.PitchingChange)) return null;
        if (DefenseLineupOrNull(s) is { } lineup) Observe(lineup);
        var forced = s.FatigueTriggered || s.AtWeeklyLimit;
        if (!Chance(rng, forced ? 0.7 : Activity * 0.12)) return null;
        var reason = s.AtWeeklyLimit ? PitchingChangeReason.WeeklyLimit
            : s.FatigueTriggered ? PitchingChangeReason.Fatigue
            : PickEnum<PitchingChangeReason>(rng);

        if (Illegal(rng))
        {
            IllegalMovesIssued++;
            var bad = rng.NextInt(0, 3) switch
            {
                0 => Ghost(rng),
                1 => s.CurrentPitcher ?? Ghost(rng),
                _ => _everInLineup.Count > 0 ? Pick(_everInLineup, rng) : Ghost(rng),
            };
            return new PitchingChangeDecision(reason, bad);
        }

        if (!s.ReliefAvailable || s.ReliefCandidates.Count == 0) return null;
        // 既定の人選（null）／指名／コンバート継投の3通りを混ぜる。
        var kind = rng.NextInt(0, 10);
        if (kind < 3) return new PitchingChangeDecision(reason);
        var reliever = Pick(s.ReliefCandidates, rng);
        if (kind == 9 && !s.UsesDh && s.DefenseLineup is { } lu && s.SwappableSlots is { } sw)
        {
            var slots = SwappableSlots(sw, lu.Count);
            if (slots.Count > 0) return new PitchingChangeDecision(reason, reliever, lu[Pick(slots, rng)].Position);
        }
        return new PitchingChangeDecision(reason, reliever);
    }

    private static IReadOnlyList<Player>? DefenseLineupOrNull(in PitchingChangeSituation s) => s.DefenseLineup;

    private static List<int> SwappableSlots(IReadOnlyList<bool>? flags, int count)
    {
        var slots = new List<int>(count);
        for (var i = 0; i < count; i++)
            if (flags is null || (i < flags.Count && flags[i])) slots.Add(i);
        return slots;
    }

    // 不正な選手: 幽霊（誰のロスターにもいない）・今試合に出ている選手・すでに退いた選手のどれか。
    private Player IllegalPlayer(IReadOnlyList<Player> lineup, IReadOnlyList<Player> reserves, IRandomSource rng)
    {
        IllegalMovesIssued++;
        var gone = new List<Player>();
        foreach (var p in _everInLineup)
        {
            var inLineup = false;
            foreach (var l in lineup) if (ReferenceEquals(l, p)) { inLineup = true; break; }
            if (!inLineup) gone.Add(p);
        }
        return rng.NextInt(0, 3) switch
        {
            0 => Ghost(rng),
            1 => Pick(lineup, rng),
            _ => gone.Count > 0 ? Pick(gone, rng) : Ghost(rng),
        };
    }

    // ---- 1球采配 ----

    public PitchTacticsDirective? CallPitchAction(in PitchTacticsSituation s, IRandomSource rng)
    {
        if (!On(RandomMoves.PitchAction)) return null;
        if (!Chance(rng, Activity)) return null;

        PitchBattingOverride? batting = null;
        var b = s.Base;
        var roll = rng.NextInt(0, 6);
        if (roll == 0) batting = PitchBattingOverride.ForceSwing;
        else if (roll == 1) batting = PitchBattingOverride.ForceTake;
        else if (roll == 2 && s.Strikes < 2) batting = PitchBattingOverride.SafetyBunt;
        else if (roll == 3 && s.Strikes < 2 && (b.OnFirst is not null || b.OnSecond is not null) && b.Outs < 2)
            batting = PitchBattingOverride.Bunt;
        else if (roll == 4 && s.PitchNumber == 0 && b.OnThird is not null && b.Outs < 2)
            batting = PitchBattingOverride.Squeeze;

        StartType? steal = null;
        var target = StealTarget.Second;
        if (Chance(rng, 0.25))
        {
            if (b.OnFirst is not null && b.OnSecond is null) { steal = PickEnum<StartType>(rng); target = StealTarget.Second; }
            else if (b.OnSecond is not null && b.OnThird is null) { steal = PickEnum<StartType>(rng); target = StealTarget.Third; }
        }

        return new PitchTacticsDirective(
            Batting: batting,
            Policy: Chance(rng, 0.5) ? PickEnum<PitchPolicy>(rng) : null,
            Gear: Chance(rng, 0.3) ? PickEnum<PitcherGear>(rng) : null,
            StealAttempt: steal,
            StealTarget: target);
    }
}
