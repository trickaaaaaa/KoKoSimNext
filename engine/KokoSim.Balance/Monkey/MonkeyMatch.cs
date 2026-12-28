using System.Diagnostics;
using System.Text;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;

namespace KokoSim.Balance.Monkey;

internal enum AbilityMode { Average, Random, Min, Max }
internal enum BrainKind { None, Standard, Ai, Random }

internal sealed record TeamSpec(
    string Name, AbilityMode Mode, int Reserves, bool AllPitches, PitcherArchetype? Archetype,
    BrainKind Brain, int AiSense, int AiTier, SchoolStyle Style, ulong BuildSeed, bool TwoWay = false);

/// <summary>試合ケースの条件一式（設計書26 §4）。シードから導き、縮小の印で単純化する。</summary>
internal sealed record MatchSpec(
    int RegulationInnings, int MaxInnings, bool Mercy, bool TieBreak, int TieBreakStart, int WeeklyLimit,
    FieldGeometry Field, bool Weather, bool Dh, TeamSpec Away, TeamSpec Home,
    RandomMoves Moves, double Activity, double IllegalRate, ulong GameSeed)
{
    /// <summary>怪我と足つりが次々に起きる試合にするか（強制交代の壊れ方を探す・issue #3305）。</summary>
    public bool HurtOften { get; init; }

    public string Describe()
    {
        var sb = new StringBuilder();
        sb.Append(RegulationInnings).Append("回制(上限").Append(MaxInnings).Append(')');
        if (Dh) sb.Append(" DH");
        if (TieBreak) sb.Append(" タイブレーク").Append(TieBreakStart);
        if (Mercy) sb.Append(" コールド");
        if (WeeklyLimit != int.MaxValue) sb.Append(" 球数上限").Append(WeeklyLimit);
        if (Weather) sb.Append(" 天候");
        if (HurtOften) sb.Append(" 怪我多発");
        sb.Append(" 球場").Append(Field.LeftFenceM.ToString("F0")).Append('/').Append(Field.CenterFenceM.ToString("F0"))
          .Append('/').Append(Field.RightFenceM.ToString("F0")).Append('/').Append(Field.FenceHeightM.ToString("F1"));
        if (Field.Indoor) sb.Append("(屋内)");
        sb.Append(" | 先攻 ").Append(Describe(Away)).Append(" | 後攻 ").Append(Describe(Home));
        if (IllegalRate > 0) sb.Append(" | 不正手率").Append(IllegalRate.ToString("F2"));
        return sb.ToString();
    }

    private string Describe(TeamSpec t)
    {
        var brain = t.Brain switch
        {
            BrainKind.Random => $"Random(活発{Activity:F2},手{(int)Moves:x})",
            BrainKind.Ai => $"Ai({t.AiSense}/{t.AiTier}/{t.Style})",
            _ => t.Brain.ToString(),
        };
        return $"{t.Mode}・控え{t.Reserves}・{brain}" + (t.Archetype is { } a ? $"・{a}" : "") + (t.AllPitches ? "・全球種" : "")
               + (Dh && t.TwoWay ? "・投手兼DH" : "");
    }
}

/// <summary>試合ケースの条件の導出・チーム編成・実行（設計書26 §4 M1/M2）。</summary>
internal static class MonkeyMatch
{
    // 1回の試合で投球窓がこれを超えたら「終わらない」とみなす。正常な試合は延長込みでも数千どまり。
    internal const int DefaultMaxPitchWindows = 60_000;
    private const int MaxPlateAppearances = 4_000;

    /// <summary>縮小が試す単純化の印（先頭ほど先に試す）。</summary>
    public static readonly string[] SimplifyCodes =
    {
        "nohurt", "notwoway", "nodh", "stdfield", "nowx", "nolimit", "notie", "nomercy", "reg9", "avg", "stdpitch", "norand-away", "norand-home",
        "mv-offense", "mv-defense", "mv-timeout", "mv-pinchhit", "mv-pinchrun", "mv-defensivesub", "mv-swap",
        "mv-releasedh", "mv-pitchingchange", "mv-pitchaction", "act=0.15", "res0",
    };

    public static MatchSpec Derive(MonkeyCase c)
    {
        var rng = new Xoshiro256Random(c.Seed ^ 0x4D41_5443_4800_0000UL);
        var illegal = c.Kind == MonkeyKind.Illegal;

        var reg = rng.NextDouble() < 0.7 ? 9 : 7;
        var max = new[] { reg, reg + 3, 15 }[rng.NextInt(0, 3)];
        var tieBreak = rng.NextDouble() < 0.3;
        var tieStart = reg + 1 + rng.NextInt(0, 3);
        var limit = rng.NextDouble() < 0.7 ? int.MaxValue : rng.NextInt(15, 151);
        var field = new FieldGeometry();
        if (rng.NextDouble() >= 0.6)
            field = new FieldGeometry
            {
                LeftFenceM = 85 + rng.NextDouble() * 20, RightFenceM = 85 + rng.NextDouble() * 20,
                CenterFenceM = 105 + rng.NextDouble() * 25, FenceHeightM = 1.5 + rng.NextDouble() * 4.5,
                Indoor = rng.NextDouble() < 0.1,
            };
        var activity = new[] { 0.15, 0.35, 0.7, 1.0 }[rng.NextInt(0, 4)];
        var moves = RandomMoves.All;

        var away = DeriveTeam("先攻", rng, illegal ? BrainKind.Random : (BrainKind?)null);
        var home = DeriveTeam("後攻", rng, null);

        var spec = new MatchSpec(
            reg, max, rng.NextDouble() < 0.3, tieBreak, tieStart, limit, field, rng.NextDouble() < 0.25,
            rng.NextDouble() < 0.35, away, home, moves, activity, illegal ? 0.3 : 0.0, rng.NextUInt64());
        // 4試合に1試合は怪我と足つりを多発させる。乱数は追加で引かない（ほかの条件の並びを変えない）。
        spec = spec with { HurtOften = (spec.GameSeed & 3UL) == 0 };
        return Simplify(spec, c);
    }

    private static TeamSpec DeriveTeam(string name, Xoshiro256Random rng, BrainKind? forced)
    {
        var mode = rng.NextInt(0, 100) switch { < 25 => AbilityMode.Average, < 65 => AbilityMode.Random, < 80 => AbilityMode.Min, _ => AbilityMode.Max };
        var reserves = rng.NextInt(0, 100) switch
        {
            < 15 => 0,
            < 30 => 9,
            < 60 => rng.NextInt(1, 4),
            _ => rng.NextInt(4, 13),
        };
        var brain = forced ?? rng.NextInt(0, 100) switch { < 15 => BrainKind.None, < 35 => BrainKind.Standard, < 55 => BrainKind.Ai, _ => BrainKind.Random };
        var archetype = rng.NextDouble() < 0.5 ? (PitcherArchetype?)null : Pick<PitcherArchetype>(rng);
        var allPitches = rng.NextDouble() < 0.3;
        var sense = rng.NextInt(1, 101);
        var tier = rng.NextInt(1, 7);
        var style = Pick<SchoolStyle>(rng);
        var buildSeed = rng.NextUInt64();
        // 4校に1校は先発投手が DH を兼ねる（大谷ルール・設計書09 §6.2b）。DH制のときだけ効く。乱数は追加で引かない。
        return new TeamSpec(name, mode, reserves, allPitches, archetype, brain, sense, tier, style, buildSeed,
            TwoWay: (buildSeed & 3UL) == 0);
    }

    private static T Pick<T>(IRandomSource rng) where T : struct, Enum
    {
        var values = (T[])Enum.GetValues(typeof(T));
        return values[rng.NextInt(0, values.Length)];
    }

    private static MatchSpec Simplify(MatchSpec s, MonkeyCase c)
    {
        if (c.Has("nohurt")) s = s with { HurtOften = false };
        if (c.Has("notwoway")) s = s with { Away = s.Away with { TwoWay = false }, Home = s.Home with { TwoWay = false } };
        if (c.Has("nodh")) s = s with { Dh = false };
        if (c.Has("stdfield")) s = s with { Field = new FieldGeometry() };
        if (c.Has("nowx")) s = s with { Weather = false };
        if (c.Has("nolimit")) s = s with { WeeklyLimit = int.MaxValue };
        if (c.Has("notie")) s = s with { TieBreak = false };
        if (c.Has("nomercy")) s = s with { Mercy = false };
        if (c.Has("reg9")) s = s with { RegulationInnings = 9, MaxInnings = Math.Max(s.MaxInnings, 9) };
        if (c.Has("avg")) s = s with { Away = s.Away with { Mode = AbilityMode.Average }, Home = s.Home with { Mode = AbilityMode.Average } };
        if (c.Has("stdpitch"))
            s = s with { Away = s.Away with { Archetype = null, AllPitches = false }, Home = s.Home with { Archetype = null, AllPitches = false } };
        if (c.Has("norand-away") && s.Away.Brain == BrainKind.Random) s = s with { Away = s.Away with { Brain = BrainKind.None } };
        if (c.Has("norand-home") && s.Home.Brain == BrainKind.Random) s = s with { Home = s.Home with { Brain = BrainKind.None } };
        if (c.Has("res0")) s = s with { Away = s.Away with { Reserves = 0 }, Home = s.Home with { Reserves = 0 } };
        foreach (var flag in Enum.GetValues<RandomMoves>())
        {
            if (flag is RandomMoves.None or RandomMoves.All) continue;
            if (c.Has("mv-" + flag.ToString().ToLowerInvariant())) s = s with { Moves = s.Moves & ~flag };
        }
        if (c.Value("act") is { } act) s = s with { Activity = double.Parse(act, System.Globalization.CultureInfo.InvariantCulture) };
        return s;
    }

    // ---- 編成 ----

    private static int Level(AbilityMode mode, IRandomSource rng) => mode switch
    {
        AbilityMode.Min => 1,
        AbilityMode.Max => 99,
        AbilityMode.Random => rng.NextInt(20, 81),
        _ => AbilityScale.AverageDisplay,
    };

    private static Player MakePlayer(TeamSpec t, FieldPosition pos, string name, int number, IRandomSource rng)
    {
        var m = t.Mode;
        var p = new Player
        {
            Name = name, UniformNumber = number, Position = pos,
            Contact = Level(m, rng), Power = Level(m, rng), LaunchTendency = m == AbilityMode.Average ? 50 : rng.NextInt(1, 100),
            Discipline = Level(m, rng), Speed = Level(m, rng), ArmStrength = Level(m, rng), ThrowAccuracy = Level(m, rng),
            Fielding = Level(m, rng), Catching = Level(m, rng), Lead = Level(m, rng), Bunt = Level(m, rng),
            Steal = Level(m, rng), Baserunning = Level(m, rng), Mental = Level(m, rng),
            Throws = rng.NextDouble() < 0.2 ? Handedness.Left : Handedness.Right,
            Bats = Pick<Handedness>(rng),
            Grade = rng.NextInt(1, 4),
        };
        if (m == AbilityMode.Random && rng.NextDouble() < 0.3)
            p = p with { Skills = new SkillSet(new[] { Pick<Skill>(rng), Pick<Skill>(rng) }) };
        if (pos == FieldPosition.Pitcher) p = p with { Pitching = MakePitching(t, rng) };
        return p;
    }

    private static PitcherAttributes MakePitching(TeamSpec t, IRandomSource rng)
    {
        var m = t.Mode;
        var a = PitcherAttributes.LeagueAverage with
        {
            MaxVelocityKmh = m switch { AbilityMode.Min => 105.0, AbilityMode.Max => 158.0, AbilityMode.Random => 118.0 + rng.NextDouble() * 32.0, _ => 132.0 },
            Control = Level(m, rng),
            PitchRank = Level(m, rng),
            StaminaPitches = m switch { AbilityMode.Min => 40.0, AbilityMode.Max => 150.0, AbilityMode.Random => 60.0 + rng.NextDouble() * 80.0, _ => 100.5 },
            Style = m == AbilityMode.Random ? Pick<ThrowingStyle>(rng) : ThrowingStyle.Overhand,
            Archetype = t.Archetype,
        };
        return a;
    }

    private static readonly FieldPosition[] Fielders =
    {
        FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
        FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
    };

    private static Team BuildTeam(MatchSpec spec, TeamSpec t, bool dh, ITacticsBrain? brain)
    {
        var rng = new Xoshiro256Random(t.BuildSeed);
        string N(int i) => $"{t.Name}{i:D2}";
        var order = new List<Player>();
        for (var i = 0; i < 8; i++) order.Add(MakePlayer(t, Fielders[i], N(i + 1), i + 1, rng));
        var starter = MakePlayer(t, FieldPosition.Pitcher, N(9), 9, rng);
        Player? startingPitcher = null;
        var dhSlot = -1;
        if (dh)
        {
            var designatedHitter = MakePlayer(t, FieldPosition.DesignatedHitter, N(10), 10, rng);
            // 投手兼DH（大谷ルール）は、DH の打順に先発投手その人を同じ実体で入れる（Position は投手のまま）。
            order.Add(t.TwoWay ? starter : designatedHitter);
            startingPitcher = starter;
            dhSlot = 8;
        }
        else order.Add(starter);

        var reserves = new List<Player>();
        for (var i = 0; i < t.Reserves; i++)
        {
            // 投手を先に2人（控えが少なければあるだけ）、残りは守備位置を巡らせる。
            var pos = i < 2 ? FieldPosition.Pitcher : Fielders[(i - 2) % Fielders.Length];
            reserves.Add(MakePlayer(t, pos, N(20 + i), 20 + i, rng));
        }

        var team = new Team
        {
            Name = t.Name,
            BattingOrder = order,
            PitcherSlot = 8,
            DhSlot = dhSlot,
            StartingPitcher = startingPitcher,
            Reserves = TeamReserves.Merge(reserves.Where(p => p.Position == FieldPosition.Pitcher).ToList(),
                reserves.Where(p => p.Position != FieldPosition.Pitcher).ToList()),
            Tactics = brain,
        };
        return t.AllPitches ? DebugMatchFactory.WithAllPitchTypes(team) : team;
    }

    private static ITacticsBrain? BrainFor(MatchSpec spec, TeamSpec t) => t.Brain switch
    {
        BrainKind.None => null,
        BrainKind.Standard => new StandardTacticsBrain(),
        BrainKind.Ai => new AiTacticsBrain(new AiProfile(t.AiSense, t.AiTier, t.Style)),
        _ => new RandomTacticsBrain(spec.Activity, spec.IllegalRate, spec.Moves),
    };

    private static GameContext BuildContext(MatchSpec s, bool capturePitches)
    {
        var field = s.Field;
        return new GameContext
        {
            RegulationInnings = s.RegulationInnings,
            MaxInnings = s.MaxInnings,
            MercyRuleEnabled = s.Mercy,
            TieBreakEnabled = s.TieBreak,
            TieBreakStartInning = s.TieBreakStart,
            WeeklyPitchLimit = s.WeeklyLimit,
            Field = field,
            Weather = s.Weather || s.HurtOften ? new WeatherCoefficients { Enabled = true } : null,
            CapturePitches = capturePitches,
            MatchInjury = s.HurtOften
                ? new MatchInjuryCoefficients { HitByPitchProb = 0.5, HomeCollisionProb = 0.8, FenceCrashProb = 0.5, FenceCrashMarginM = 12, SlidingProb = 0.2, OveruseProb = 0.2, OveruseOverPitches = -40 }
                : new MatchInjuryCoefficients(),
            Cramp = s.HurtOften
                ? new MatchCrampCoefficients { FromInning = 1, LateSpanInnings = 1, PitcherProb = 0.03, BatterProb = 0.1, FielderProb = 0.1 }
                : new MatchCrampCoefficients(),
        };
    }

    /// <summary>新しいブレーン実体で組んだ対戦（実行のたびに作り直す＝ブレーンの内部状態を持ち越さない）。</summary>
    private static (Team Away, Team Home, GameContext Ctx) Build(MatchSpec s, bool capturePitches)
        => (BuildTeam(s, s.Away, s.Dh, BrainFor(s, s.Away)),
            BuildTeam(s, s.Home, s.Dh, BrainFor(s, s.Home)),
            BuildContext(s, capturePitches));

    // ---- 実行 ----

    private sealed class NonTerminationException(string message) : Exception(message);

    private static GameResult RunStepwise(MatchSpec s, bool pokeIllegalApi, List<MonkeyFailure> live, bool illegalKind, int maxPitchWindows, Action<int>? onIllegalMoves = null)
    {
        var (away, home, ctx) = Build(s, capturePitches: true);
        var prog = new MatchProgression(away, home, ctx, s.GameSeed);
        var rosterNames = new[]
        {
            away.BenchEntry.Select(p => p.Name).ToHashSet(),
            home.BenchEntry.Select(p => p.Name).ToHashSet(),
        };
        var poke = pokeIllegalApi ? new Xoshiro256Random(s.GameSeed ^ 0x0BAD_C0DE_0000UL) : null;
        var windows = 0;
        var pas = 0;
        var seen = new HashSet<string>();
        while (true)
        {
            if (++windows > maxPitchWindows) throw new NonTerminationException($"投球窓が {maxPitchWindows} を超えても試合が終わらない");
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r == AdvancePitchResult.AwaitingForcedPitcherChange) throw new NonTerminationException("継投待ちで進行が止まった");
            if (r == AdvancePitchResult.AwaitingForcedSub) throw new NonTerminationException("怪我・足つりの交代待ちで進行が止まった");
            if (r != AdvancePitchResult.PlateAppearance) continue;
            if (++pas > MaxPlateAppearances) throw new NonTerminationException($"打席が {MaxPlateAppearances} を超えても試合が終わらない");

            foreach (var side in new[] { true, false })
            {
                var o = prog.SubstitutionOptions(side);
                foreach (var viol in MatchInvariants.CheckLineup(side ? "先攻" : "後攻", o.Lineup, o.UsesDh, o.CurrentPitcher, o.IsTwoWay))
                    if (seen.Add(viol.Name))
                        live.Add(illegalKind
                            ? new("illegal-effect:" + viol.Name, $"{viol.Detail}（{pas}打席目の後）", FailureSeverity.Observation)
                            : new(viol.Name, $"{viol.Detail}（{pas}打席目の後）", FailureSeverity.Bug));
                if (illegalKind)
                {
                    var names = rosterNames[side ? 0 : 1];
                    var foreign = o.Lineup.FirstOrDefault(p => !names.Contains(p.Name));
                    if (foreign is not null && seen.Add("illegal-accepted:foreign-player"))
                        live.Add(new("illegal-accepted:foreign-player", $"{(side ? "先攻" : "後攻")}の打順に名簿外の選手 {foreign.Name} が入った（{pas}打席目の後）", FailureSeverity.Observation));
                }
            }
            if (poke is not null && !prog.IsFinished)
            {
                PokeIllegalApi(prog, poke, live, seen);
                PokeDhMoves(prog, poke, live, seen);
            }
        }
        onIllegalMoves?.Invoke(IllegalMovesOf(away) + IllegalMovesOf(home));
        return prog.BuildResult();
    }

    private static int IllegalMovesOf(Team t) => (t.Tactics as RandomTacticsBrain)?.IllegalMovesIssued ?? 0;

    /// <summary>
    /// DH まわりの守備交代（野手の登板・DH の登板・DH 解除・コンバート継投。元の投手を守備に残す②③を含む）を
    /// 画面と同じ入口（<see cref="MatchProgression"/>）から撃つ。大谷ルールの試合で engine が拒む（<c>TwoWayRefusalFor</c>）はずの手を
    /// 受けたら不具合（画面と engine の規則の食い違い・issue #2361）。例外・編成の崩れは通常の検査が拾う。
    /// </summary>
    private static void PokeDhMoves(MatchProgression prog, IRandomSource rng, List<MonkeyFailure> live, HashSet<string> seen)
    {
        if (rng.NextDouble() >= 0.4) return;
        var side = rng.NextDouble() < 0.5;
        var o = prog.SubstitutionOptions(side);
        if (o.IsOffense || o.IsFinished || !o.UsesDh) return;
        var swappable = o.SwappableSlots;
        if (swappable.Count == 0) return;
        var fielder = o.Lineup[swappable[rng.NextInt(0, swappable.Count)]];
        var (op, call) = rng.NextInt(0, 7) switch
        {
            0 => (TwoWayOp.PromoteFielder, new Func<bool>(() => prog.SwapPitcherWithFielder(side, fielder))),
            1 => (TwoWayOp.PromoteFielderPitcherStays, () => prog.SwapPitcherWithFielder(side, fielder, starterToField: true)),
            2 => (TwoWayOp.DhToMound, () => prog.PromoteDhToMound(side)),
            3 => (TwoWayOp.DhToMoundPitcherStays, () => prog.PromoteDhToMound(side, fielder.Position)),
            4 => (TwoWayOp.DhWithdraw, () => prog.ReleaseDh(side, null)),
            5 => (TwoWayOp.DhToField, () => prog.ReleaseDh(side, fielder.Position)),
            _ => (TwoWayOp.ConvertPitcher, () => o.Reserves.Count > 0 && prog.ConvertPitcherAndRelieve(side, fielder.Position, o.Reserves[rng.NextInt(0, o.Reserves.Count)])),
        };
        var refusal = o.TwoWayRefusalFor(op);
        if (call() && refusal != TwoWayRefusal.None && seen.Add("twoway-refusal-ignored:" + op))
            live.Add(new("twoway-refusal-ignored:" + op, $"{op} が受理された（大谷ルールの拒否理由 {refusal} のはずが通った）", FailureSeverity.Bug));
    }

    private static void PokeIllegalApi(MatchProgression prog, IRandomSource rng, List<MonkeyFailure> live, HashSet<string> seen)
    {
        if (rng.NextDouble() >= 0.35) return;
        var side = rng.NextDouble() < 0.5;
        var ghost = new Player { Name = "幽霊", UniformNumber = 99, Position = FieldPosition.CenterField };
        var lineup = prog.SubstitutionOptions(side).Lineup;
        var inGame = lineup[rng.NextInt(0, lineup.Count)];
        var (api, call) = rng.NextInt(0, 8) switch
        {
            0 => ("PinchHit(ghost)", new Func<bool>(() => prog.PinchHit(side, ghost))),
            1 => ("PinchHit(in-game)", () => prog.PinchHit(side, inGame)),
            2 => ("PinchRun(ghost)", () => prog.PinchRun(side, rng.NextInt(0, 3), ghost)),
            3 => ("ChangePitcher(ghost)", () => prog.ChangePitcher(side, ghost)),
            4 => ("DefensiveSub(ghost,ghost)", () => prog.DefensiveSub(side, ghost, ghost)),
            5 => ("SwapDefensivePositions(same)", () => prog.SwapDefensivePositions(side, 2, 2)),
            6 => ("DefenseAssign(out-of-range)", () => prog.DefenseAssign(side, 99, ghost)),
            _ => ("SwapDefensivePositions(out-of-range)", () => prog.SwapDefensivePositions(side, -1, 50)),
        };
        try
        {
            if (call() && seen.Add("illegal-accepted:" + api))
                live.Add(new("illegal-accepted:" + api, $"{api} が受理された（false を期待）", FailureSeverity.Observation));
        }
        catch (Exception e)
        {
            var sig = $"illegal-exception:{api}:{e.GetType().Name}";
            if (seen.Add(sig)) live.Add(new(sig, e.Message, FailureSeverity.Observation));
        }

        // 伝令の回数超過: 上限まで使い切ったら以降は必ず Unavailable。
        var calls = 0;
        while (calls < 20 && prog.CallTimeout(side) != MatchProgression.PlayerTimeoutResult.Unavailable) calls++;
        if (calls >= 20 && seen.Add("illegal-accepted:timeout-over-limit"))
            live.Add(new("illegal-accepted:timeout-over-limit", "伝令が20回呼んでも Unavailable にならない", FailureSeverity.Observation));
        if (prog.OffenseTimeoutsLeft(side) < 0 || prog.DefenseTimeoutsLeft(side) < 0)
            live.Add(new("timeouts-negative", "伝令の残り回数が負", FailureSeverity.Bug));
    }

    public static CaseOutcome Run(MonkeyCase c, int maxPitchWindows = DefaultMaxPitchWindows)
    {
        var sw = Stopwatch.StartNew();
        var spec = Derive(c);
        var illegalKind = c.Kind == MonkeyKind.Illegal;
        var failures = new List<MonkeyFailure>();
        string? repro = null;

        try
        {
            var (a, h, ctx0) = Build(spec, capturePitches: true);
            repro = new MatchProgression(a, h, ctx0, spec.GameSeed).ReproToken()?.ToString();
        }
        catch (Exception e) { failures.Add(Classify("setup", e, illegalKind)); }

        GameResult? stepped = null, batch = null;
        var illegalMoves = 0;   // 最初の1球ずつの実行で乱数采配が出した不正な手の数（配線が切れると0になる）
        Guarded(failures, "stepwise", illegalKind, () => stepped = RunStepwise(spec, pokeIllegalApi: false, failures, illegalKind, maxPitchWindows, n => illegalMoves = n));
        Guarded(failures, "batch", illegalKind, () =>
        {
            var (away, home, ctx) = Build(spec, capturePitches: false);
            batch = GameEngine.Play(away, home, ctx, new Xoshiro256Random(spec.GameSeed));
            // 不正な手を受けた試合の整合の崩れは「不正な手が効いてしまった」観察（方針が未決・OPEN-QUESTIONS）。
            foreach (var v in MatchInvariants.Check(batch, ctx))
                failures.Add(illegalKind
                    ? new("illegal-effect:" + v.Name, v.Detail, FailureSeverity.Observation)
                    : new(v.Name, v.Detail, FailureSeverity.Bug));
        });
        Guarded(failures, "replay", illegalKind, () =>
        {
            var (away, home, ctx) = Build(spec, capturePitches: false);
            var again = GameEngine.Play(away, home, ctx, new Xoshiro256Random(spec.GameSeed));
            if (batch is not null && MatchInvariants.Canonical(again) != MatchInvariants.Canonical(batch))
                failures.Add(new("nondeterministic", "同じシードで2回解いた結果が違う", FailureSeverity.Bug));
        });
        if (stepped is not null && batch is not null && MatchInvariants.Canonical(stepped) != MatchInvariants.Canonical(batch))
            failures.Add(new("stepwise-vs-batch", FirstDifference(stepped, batch), FailureSeverity.Bug));

        if (illegalKind)
        {
            // 不正な手をエンジンの公開API（MatchProgression）へ直接も撃つ。受理・例外は未決の方針なので観察として記録する。
            var live = new List<MonkeyFailure>();
            string? first = null;
            for (var pass = 0; pass < 2; pass++)
            {
                var passLive = new List<MonkeyFailure>();
                GameResult? r = null;
                Guarded(failures, "poke", true, () => r = RunStepwise(spec, pokeIllegalApi: true, passLive, true, maxPitchWindows));
                if (pass == 0) live.AddRange(passLive);
                if (r is null) break;
                if (pass == 0)
                {
                    // DH の操作（PromoteDhToMound 等）を撃った試合の結果も整合の検査に掛ける（#3321・#3002 項目4）。
                    // 受理された手が試合を壊したら「不正な手が効いた」観察として残す（方針は通常ケースと同じく未決）。
                    Guarded(failures, "poke-invariants", true, () =>
                    {
                        var (_, _, pokeCtx) = Build(spec, capturePitches: false);
                        foreach (var v in MatchInvariants.Check(r!, pokeCtx))
                            live.Add(new("illegal-effect:poke:" + v.Name, v.Detail, FailureSeverity.Observation));
                    });
                }
                var canon = MatchInvariants.Canonical(r);
                if (first is null) first = canon;
                else if (first != canon) failures.Add(new("nondeterministic", "不正な手を撃った試合を同じシードで2回解いた結果が違う", FailureSeverity.Bug));
            }
            failures.AddRange(live);
        }

        return new CaseOutcome(c, Dedupe(failures), spec.Describe(), repro, sw.Elapsed, illegalMoves);
    }

    private static List<MonkeyFailure> Dedupe(List<MonkeyFailure> failures)
        => failures.GroupBy(f => f.Signature).Select(g => g.First()).ToList();

    private static void Guarded(List<MonkeyFailure> failures, string stage, bool illegalKind, Action body)
    {
        try { body(); }
        catch (Exception e) { failures.Add(Classify(stage, e, illegalKind)); }
    }

    private static string FirstDifference(GameResult a, GameResult b)
    {
        var x = MatchInvariants.Canonical(a).Split('\n');
        var y = MatchInvariants.Canonical(b).Split('\n');
        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
            if (x[i] != y[i]) return $"{i + 1}行目 1球ずつ「{x[i]}」/ 一括「{y[i]}」";
        return $"行数が違う（1球ずつ {x.Length} / 一括 {y.Length}）";
    }

    /// <summary>例外の署名。型と、KokoSim.Engine 側の最上位フレームで同じ不具合をまとめる。</summary>
    internal static MonkeyFailure Classify(string stage, Exception e, bool illegalKind)
    {
        if (e is NonTerminationException)
            return new("non-termination", e.Message, FailureSeverity.Bug);
        var frame = TopEngineFrame(e);
        var sig = $"exception:{e.GetType().Name}@{frame}";
        // 不正な手を撃っている試合の例外は、「例外を投げてよいか」が未決の方針なので観察にとどめる。
        var severity = illegalKind ? FailureSeverity.Observation : FailureSeverity.Bug;
        return new(sig, $"[{stage}] {e.GetType().Name}: {e.Message}", severity);
    }

    internal static string TopEngineFrame(Exception e)
    {
        var inner = e;
        while (inner.InnerException is not null) inner = inner.InnerException;
        foreach (var f in new StackTrace(inner).GetFrames())
        {
            var m = f.GetMethod();
            var type = m?.DeclaringType;
            if (type?.FullName is { } n && n.StartsWith("KokoSim.Engine", StringComparison.Ordinal))
                return $"{type.Name}.{m!.Name}";
        }
        return "unknown";
    }

    /// <summary>試合ケースの条件の文章（回数・球場・両校の能力と采配。レポート用）。</summary>
    public static string Describe(MonkeyCase c) => Derive(c).Describe();
}
