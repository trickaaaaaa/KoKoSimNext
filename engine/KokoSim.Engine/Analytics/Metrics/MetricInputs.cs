using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Splits;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Analytics.Metrics;

/// <summary>
/// 打撃の基本の数。切り口が無ければ既存のカウンタ（全期間）、あれば記録から数える。
/// 本人の得点は試合単位でしか持たないので、打席・球の条件がある切り口では null。
/// </summary>
public sealed record BattingCounts
{
    public int Games { get; init; }
    public int PlateAppearances { get; init; }
    public int AtBats { get; init; }
    public int Hits { get; init; }
    public int Doubles { get; init; }
    public int Triples { get; init; }
    public int HomeRuns { get; init; }
    public int Rbi { get; init; }
    public int? Runs { get; init; }
    public int Walks { get; init; }
    public int HitByPitches { get; init; }
    public int StrikeOuts { get; init; }
    public int SacrificeFlies { get; init; }
    public int SacrificeHits { get; init; }
    public int StolenBases { get; init; }
    public int CaughtStealing { get; init; }
    public int TotalBases => Hits + Doubles + 2 * Triples + 3 * HomeRuns;

    public static BattingCounts From(BattingStatLine s) => new()
    {
        Games = s.Games, PlateAppearances = s.PlateAppearances, AtBats = s.AtBats, Hits = s.Hits, Doubles = s.Doubles,
        Triples = s.Triples, HomeRuns = s.HomeRuns, Rbi = s.Rbi, Runs = s.Runs, Walks = s.Walks, HitByPitches = s.HitByPitches,
        StrikeOuts = s.StrikeOuts, SacrificeFlies = s.SacrificeFlies, SacrificeHits = s.SacrificeHits, StolenBases = s.StolenBases, CaughtStealing = s.CaughtStealing,
    };

    /// <summary>打席の記録から数える（試合数・盗塁は打席の外なので渡す）。</summary>
    public static BattingCounts From(IReadOnlyList<PlateAppearanceEvent> pas, int games = 0, int steals = 0, int caught = 0)
    {
        int Of(PlateAppearanceResult r) => pas.Count(p => p.Result == r);
        return new BattingCounts
        {
            Games = games, PlateAppearances = pas.Count, AtBats = pas.Count(p => p.IsAtBat),
            Hits = pas.Count(p => p.Result is { } r && r.IsHit()),
            Doubles = Of(PlateAppearanceResult.Double), Triples = Of(PlateAppearanceResult.Triple), HomeRuns = Of(PlateAppearanceResult.HomeRun),
            Rbi = pas.Sum(p => p.Rbi), Walks = Of(PlateAppearanceResult.Walk), HitByPitches = Of(PlateAppearanceResult.HitByPitch),
            StrikeOuts = Of(PlateAppearanceResult.Strikeout), SacrificeFlies = pas.Count(p => p.SacFly), SacrificeHits = pas.Count(p => p.SacBunt),
            StolenBases = steals, CaughtStealing = caught,
        };
    }
}

/// <summary>投球の基本の数。失点・自責点は記録に無い（走者の責任投手は試合の中でしか決まらない）ので、記録から数えたとき null。</summary>
public sealed record PitchingCounts
{
    public int Games { get; init; }
    public int GamesStarted { get; init; }
    public int Outs { get; init; }
    public int BattersFaced { get; init; }
    public int Hits { get; init; }
    public int HomeRuns { get; init; }
    public int Walks { get; init; }
    public int HitBatters { get; init; }
    public int StrikeOuts { get; init; }
    public int? Runs { get; init; }
    public int? EarnedRuns { get; init; }

    public static PitchingCounts From(PitchingStatLine s) => new()
    {
        Games = s.Games, GamesStarted = s.GamesStarted, Outs = s.Outs, BattersFaced = s.BattersFaced, Hits = s.Hits, HomeRuns = s.HomeRunsAllowed,
        Walks = s.Walks, HitBatters = s.HitBatters, StrikeOuts = s.StrikeOuts, Runs = s.Runs, EarnedRuns = s.EarnedRuns,
    };
}

/// <summary>
/// 1つの問い合わせに対する計算の材料。範囲と切り口を通した後の打席・球・打球と、基本の数を持つ。
/// 指標の定義はここだけを読む（台帳やカウンタを直接触らない）。
/// </summary>
public sealed class MetricInputs
{
    public AnalyticsCoefficients Coefficients { get; private set; } = new();
    /// <summary>問い合わせた選手の ID（守備の指標が「本人が処理したか」を見る）。</summary>
    public int PlayerId { get; private set; }
    public StrikeZone Zone { get; private set; } = new();

    /// <summary>打撃の基本の数。</summary>
    public BattingCounts Batting { get; private set; } = new();
    /// <summary>投球の基本の数。</summary>
    public PitchingCounts Pitching { get; private set; } = new();
    /// <summary>失策数。</summary>
    public int Errors { get; private set; }
    /// <summary>記録の試合だけから数えた投球の基本の数（カウンタに無い失策出塁と組み合わせる指標が使う）。</summary>
    public PitchingCounts RecordedPitching { get; private set; } = new();

    /// <summary>打者として終えた打席（記録）。</summary>
    public IReadOnlyList<PlateAppearanceEvent> Pas { get; private set; } = new List<PlateAppearanceEvent>();
    /// <summary>打席で受けた球（バントの構え・ピッチアウトを除く＝R4）。</summary>
    public IReadOnlyList<PitchEvent> Seen { get; private set; } = new List<PitchEvent>();
    /// <summary>打った打球（フェアのインプレー打球。バント・ファウルを除く＝R5）と、立った打席側。</summary>
    public IReadOnlyList<(BattedBallEvent Ball, Handedness Side)> Balls { get; private set; } = new List<(BattedBallEvent, Handedness)>();

    /// <summary>投手として終えた打席（対戦打者。記録）。球種が指定されていれば、その球種で終わった打席だけ。</summary>
    public IReadOnlyList<PlateAppearanceEvent> Faced { get; private set; } = new List<PlateAppearanceEvent>();
    /// <summary>打たれた打球（<see cref="Faced"/> の打球。R5＝<see cref="Balls"/> と同じ数え方）と、打者が立った打席側。</summary>
    public IReadOnlyList<(BattedBallEvent Ball, Handedness Side)> FacedBalls { get; private set; } = new List<(BattedBallEvent, Handedness)>();
    /// <summary>投げた球（R4）。球種が指定されていれば、その球種だけ。</summary>
    public IReadOnlyList<PitchEvent> Thrown { get; private set; } = new List<PitchEvent>();
    /// <summary>投げた球の回転数[rpm]（<see cref="Thrown"/> のうち、その試合の見出しに投手×球種の行がある球だけ）。記録の値＝<see cref="Match.Pitching.PitchSpinModel"/> の値。</summary>
    public IReadOnlyList<double> ThrownSpinRpm { get; private set; } = new List<double>();
    /// <summary>投げた球とその回転数の組（<see cref="ThrownSpinRpm"/> と同じ球。回転あたりの変化量＝E11・F15）。</summary>
    public IReadOnlyList<(PitchEvent Pitch, double Rpm)> ThrownSpins { get; private set; } = new List<(PitchEvent, double)>();
    /// <summary>投げた球と、その試合の見出しにある投手の投げ方の行（<see cref="Thrown"/> のうち行がある球だけ。E3・E6〜E8）。</summary>
    public IReadOnlyList<(PitchEvent Pitch, PitcherReleaseLine Release)> ThrownReleases { get; private set; } = new List<(PitchEvent, PitcherReleaseLine)>();
    /// <summary>投げた球の総数（R4・全球種）。</summary>
    public int AllThrown { get; private set; }

    /// <summary>
    /// 守備（H1〜H4）: 平均的な野手での担当がこの選手だった打球（平均の余裕があるものだけ・ファウルフライを除く）と、その打席。
    /// 担当は守備位置で決まる（<see cref="BattedBallEvent.ResponsibleId"/>）＝本人の上手い下手で分母が動かない。
    /// </summary>
    public IReadOnlyList<(PlateAppearanceEvent Pa, BattedBallEvent Ball)> Responsible { get; private set; } = new List<(PlateAppearanceEvent, BattedBallEvent)>();
    /// <summary>守備（H5・H6）: この選手が実際に処理した打球（ファウルフライを除く）と、その打席。</summary>
    public IReadOnlyList<(PlateAppearanceEvent Pa, BattedBallEvent Ball)> Handled { get; private set; } = new List<(PlateAppearanceEvent, BattedBallEvent)>();
    /// <summary>
    /// 捕手（H8・issue #2072）: 捕手として受けた球（<see cref="PitchEvent.CatcherId"/> が本人）。際どい球の判定を受けた見送りは
    /// <see cref="PitchEvent.EdgeStrikeProbability"/> が null でない球。
    /// </summary>
    public IReadOnlyList<PitchEvent> Received { get; private set; } = new List<PitchEvent>();
    /// <summary>捕手として受けた盗塁の企図と、そのうちの盗塁死（H7）。</summary>
    public int StealAttemptsAgainst { get; private set; }
    public int CaughtStealingByCatcher { get; private set; }
    /// <summary>守備の記録（担当・処理・盗塁の企図）がある試合の数。</summary>
    public int FieldingGames { get; private set; }

    /// <summary>相手校のティア（打席ごと＝打者／対戦打者ごと＝投手。自校の選手だけ）。</summary>
    public IReadOnlyList<int> BattingOpponentTiers { get; private set; } = new List<int>();
    public IReadOnlyList<int> PitchingOpponentTiers { get; private set; } = new List<int>();

    /// <summary>バントの構えの球か（<see cref="PitchEvent.Sign"/> に球ごとに残っている）。</summary>
    public static bool IsBunt(PitchEvent p)
        => p.Sign is PitchBattingOverride.Bunt or PitchBattingOverride.SafetyBunt or PitchBattingOverride.Squeeze;

    /// <summary>選球眼系・球質系の分母に入る球か（R4。強制された球は除かない）。</summary>
    /// <summary>打席の初球を投げた（受けた）のが本人か。打席途中の交代で、交代前の選手の初球が交代後の選手に入らないための判定（issue #2536）。</summary>
    public static bool FirstPitchIsOf(PlateAppearanceEvent pa, int playerId, bool pitcher)
        => (pitcher ? pa.Pitches[0].PitcherId : pa.Pitches[0].BatterId) == playerId;

    /// <summary>先発＝守備側の最初の打席の最初の球を投げた投手。球が無ければ打席の投手（issue #2536）。</summary>
    public static int? StarterOf(PlateAppearanceEvent? first)
        => first is null ? null : first.Pitches.Count > 0 ? first.Pitches[0].PitcherId : first.PitcherId;

    public static bool IsCounted(PitchEvent p) => !p.Pitchout && !IsBunt(p);

    /// <summary>横変化を「投げ手側が＋」にそろえた値[m]（左投手と右投手を同じ向きで比べる）。</summary>
    public static double ArmSideBreakM(PitchEvent p) => p.PitcherThrows == Handedness.Left ? p.HorizontalBreakM : -p.HorizontalBreakM;

    public bool InZone(PitchEvent p) => Zone.Contains(p.LocationX, p.LocationY);
    public static bool IsSwing(PitchEvent p) => p.Kind is PitchKind.SwingingStrike or PitchKind.Foul or PitchKind.InPlay;
    public static bool IsContact(PitchEvent p) => p.Kind is PitchKind.Foul or PitchKind.InPlay;
    public static bool IsStrike(PitchEvent p) => p.Kind == PitchKind.CalledStrike || IsSwing(p);

    internal static MetricInputs Build(
        AnalyticsEventStore store, PlayerStatStore? ownStats, AnalyticsCoefficients c, StrikeZone zone, AnalyticsQuery q)
    {
        var (school, id) = (q.Player.SchoolId, q.Player.PlayerId);
        // 自校の選手は、その試合当時の学年表（OwnGrades）に載っている試合だけ見る＝入学前・引退後の年を飛ばす（issue #2537）。
        // 学年表が空の記録（旧セーブ）は今までどおり見る。
        var games = store.Games.Where(g => q.Scope.Includes(g)
            && (g.Header.SchoolId == school || g.Header.OpponentId == school)
            && !(g.Header.SchoolId == school && g.Header.OwnGrades.Count > 0 && !g.Header.OwnGrades.ContainsKey(id))).ToList();
        // 出場した試合（打者＝終えた打席がある／投手＝投げた球か対戦打者がある）を新しい順に数える。
        bool IsAway(GameEventLog g) => (g.Header.SchoolId == school) == g.Header.ManagerIsAway;
        bool Batted(GameEventLog g) => g.PlateAppearances.Any(p => p.IsResolved && p.IsTop == IsAway(g) && p.BatterId == id);
        bool Pitched(GameEventLog g) => g.PlateAppearances.Any(p => p.IsTop != IsAway(g)
            && ((p.IsResolved && p.PitcherId == id) || p.Pitches.Any(x => x.PitcherId == id)));
        SplitContext ContextOf(System.Func<GameEventLog, bool> appeared)
            => new(q.Player, c, zone: zone, recency: () => games.Select((g, i) => (g, i)).Where(x => appeared(x.g))
                .OrderByDescending(x => x.g.Header.Year).ThenByDescending(x => x.g.Header.Sequence).ThenByDescending(x => x.i)
                .Select((x, n) => (x.g, n)).ToDictionary(x => x.g, x => x.n, ReferenceComparer.Instance));
        var batCtx = ContextOf(Batted);
        var pitCtx = ContextOf(Pitched);
        bool Pa(SplitContext ctx, PlateAppearanceEvent p) => q.Splits.All(s => s.PassesPa(ctx, p));
        bool Pit(SplitContext ctx, PlateAppearanceEvent pa, PitchEvent p) => q.Splits.All(s => s.PassesPitch(ctx, pa, p));
        // 打席に紐づかない出来事（1球も投げていない打席の走塁アウト）は、打席・球の条件が無い切り口でだけ数える。
        var paless = q.Splits.All(s => s.Pa is null && s.Pitch is null);
        bool PaAt(SplitContext ctx, GameEventLog g, int index) => index < 0 ? paless : Pa(ctx, g.PlateAppearances[index]);

        List<PlateAppearanceEvent> pas = new(), faced = new();
        List<PitchEvent> seen = new(), thrown = new();
        var thrownSpin = new List<(PitchEvent, double)>();
        var thrownRelease = new List<(PitchEvent, PitcherReleaseLine)>();
        var balls = new List<(BattedBallEvent, Handedness)>();
        var responsible = new List<(PlateAppearanceEvent, BattedBallEvent)>();
        var handled = new List<(PlateAppearanceEvent, BattedBallEvent)>();
        var received = new List<PitchEvent>();
        int stealsAgainst = 0, caughtByCatcher = 0, fieldGames = 0;
        List<int> batTiers = new(), pitTiers = new();
        int batGames = 0, pitGames = 0, starts = 0, steals = 0, caught = 0, errors = 0, outs = 0, all = 0, scored = 0, allowed = 0, earned = 0;
        foreach (var g in games)
        {
            var away = IsAway(g);
            var own = g.Header.SchoolId == school;
            var (batOk, pitOk) = (q.Splits.All(s => s.PassesGame(batCtx, g)), q.Splits.All(s => s.PassesGame(pitCtx, g)));
            var (batted, pitched, fielded) = (false, false, false);
            Dictionary<PitchType, double>? spins = null;
            PitcherReleaseLine? release = null;
            var releaseLooked = false;
            foreach (var pa in g.PlateAppearances)
            {
                if (pa.IsTop == away)
                {
                    if (!batOk) continue;
                    foreach (var p in pa.Pitches)
                        if (p.BatterId == id && IsCounted(p) && Pit(batCtx, pa, p)) seen.Add(p);
                    if (!pa.IsResolved || pa.BatterId != id || !Pa(batCtx, pa)) continue;
                    batted = true;
                    pas.Add(pa);
                    if (pa.BattedBall is { FoulFly: false } b) balls.Add((b, pa.BatterSide));
                    if (own) batTiers.Add((int)g.Header.OpponentTier);
                }
                else
                {
                    // 守備（H1〜H6）。切り口は打者の側の文脈で通す（守備だけの出場はまれ・出場の新しさは打席で数える）。
                    if (batOk && pa.IsResolved && pa.BattedBall is { FoulFly: false } fb && (fb.ResponsibleId == id || fb.FielderId == id)
                        && Pa(batCtx, pa))
                    {
                        fielded = true;
                        if (fb.ResponsibleId == id && fb.AverageMarginSeconds is not null) responsible.Add((pa, fb));
                        if (fb.FielderId == id) handled.Add((pa, fb));
                    }
                    // 捕手（H8）: 受けた球。切り口は守備と同じく打者の側の文脈で通す。
                    if (batOk)
                        foreach (var p in pa.Pitches)
                            if (p.CatcherId == id && Pit(batCtx, pa, p)) { received.Add(p); fielded = true; }
                    if (!pitOk) continue;
                    foreach (var p in pa.Pitches)
                    {
                        if (p.PitcherId != id || !Pit(pitCtx, pa, p)) continue;
                        pitched = true;
                        if (!IsCounted(p)) continue;
                        all++;
                        if (q.PitchType is not null && p.Type != q.PitchType) continue;
                        thrown.Add(p);
                        spins ??= SpinsOf(g, away, id);
                        if (spins.TryGetValue(p.Type, out var rpm)) thrownSpin.Add((p, rpm));
                        if (!releaseLooked) { release = ReleaseOf(g, away, id); releaseLooked = true; }
                        if (release is { } rl) thrownRelease.Add((p, rl));
                    }
                    if (!pa.IsResolved || pa.PitcherId != id || !Pa(pitCtx, pa)) continue;
                    pitched = true;
                    outs += pa.Outs;
                    if (own) pitTiers.Add((int)g.Header.OpponentTier);
                    // 球種で終わった打席＝最後の球がその球種（申告敬遠は球で終わっていない）。
                    if (q.PitchType is null
                        || (!pa.IntentionalWalk && pa.Pitches.Count > 0 && pa.Pitches[pa.Pitches.Count - 1].Type == q.PitchType))
                        faced.Add(pa);
                }
            }
            foreach (var s in g.BaseRunning)
            {
                if (batOk && s.IsTop == away && s.RunnerId == id && PaAt(batCtx, g, s.PaIndex)) { if (s.Success) steals++; else caught++; }
                if (pitOk && s.IsTop != away && s.PitcherId == id && !s.Success && PaAt(pitCtx, g, s.PaIndex)) { outs++; pitched = true; }
                if (batOk && s.IsTop != away && s.CatcherId == id && PaAt(batCtx, g, s.PaIndex))
                {
                    stealsAgainst++;
                    if (!s.Success) caughtByCatcher++;
                    fielded = true;
                }
            }
            foreach (var o in g.RunnerOuts)
                if (pitOk && o.IsTop != away && o.PitcherId == id && PaAt(pitCtx, g, o.PaIndex)) { outs++; pitched = true; }
            foreach (var e in g.Fielding)
                if (batOk && e.IsTop != away && e.FielderId == id && PaAt(batCtx, g, e.PaIndex)) errors++;
            foreach (var l in g.Runs)
            {
                if (l.IsAway != away || l.PlayerId != id) continue;
                if (batOk) scored += l.Scored;
                if (pitOk) { allowed += l.Allowed; earned += l.EarnedAllowed; }
            }
            if (batted) batGames++;
            if (fielded) fieldGames++;
            if (pitched)
            {
                pitGames++;
                if (StarterOf(g.PlateAppearances.FirstOrDefault(pa => pa.IsTop != away)) == id) starts++;
            }
        }

        var (batLine, pitLine, fieldLine) = q.Splits.Count == 0 ? CountersOf(ownStats, q) : (null, null, null);
        var facedCounts = BattingCounts.From(faced);
        // 得点・失点・自責点は試合ごとにしか持たない＝場面で割る切り口と球種別では「なし」。
        var byGame = paless && q.PitchType is null;
        var recorded = new PitchingCounts
        {
            Games = pitGames, GamesStarted = starts, Outs = outs, BattersFaced = faced.Count, Hits = facedCounts.Hits, HomeRuns = facedCounts.HomeRuns,
            Walks = facedCounts.Walks, HitBatters = facedCounts.HitByPitches, StrikeOuts = facedCounts.StrikeOuts,
            Runs = byGame ? allowed : (int?)null, EarnedRuns = byGame ? earned : (int?)null,
        };
        return new MetricInputs
        {
            Coefficients = c, Zone = zone, PlayerId = id,
            Batting = batLine is not null ? BattingCounts.From(batLine) : BattingCounts.From(pas, batGames, steals, caught) with { Runs = paless ? scored : (int?)null },
            Pitching = pitLine is not null ? PitchingCounts.From(pitLine) : recorded, RecordedPitching = recorded,
            Errors = fieldLine?.Errors ?? errors,
            Pas = pas, Seen = seen, Balls = balls, Faced = faced, Thrown = thrown, AllThrown = all,
            FacedBalls = faced.Where(p => p.BattedBall is { FoulFly: false }).Select(p => (p.BattedBall!, p.BatterSide)).ToList(),
            ThrownSpins = thrownSpin, ThrownSpinRpm = thrownSpin.Select(x => x.Item2).ToList(), ThrownReleases = thrownRelease,
            BattingOpponentTiers = batTiers, PitchingOpponentTiers = pitTiers,
            Responsible = responsible, Handled = handled, Received = received,
            StealAttemptsAgainst = stealsAgainst, CaughtStealingByCatcher = caughtByCatcher, FieldingGames = fieldGames,
        };
    }

    /// <summary>その試合でその投手が投げうる球種ごとの回転数。</summary>
    private static Dictionary<PitchType, double> SpinsOf(GameEventLog g, bool isAway, int playerId)
    {
        var map = new Dictionary<PitchType, double>();
        foreach (var s in g.Header.Spins)
            if (s.IsAway == isAway && s.PlayerId == playerId) map.TryAdd(s.Type, s.Rpm);
        return map;
    }

    /// <summary>その試合のその投手の投げ方の行（無ければ null）。</summary>
    private static PitcherReleaseLine? ReleaseOf(GameEventLog g, bool isAway, int playerId)
    {
        foreach (var l in g.Header.Releases)
            if (l.IsAway == isAway && l.PlayerId == playerId) return l;
        return null;
    }

    /// <summary>既存の成績カウンタ（自校の選手だけ）。無ければ null＝記録から数える。</summary>
    private static (BattingStatLine?, PitchingStatLine?, FieldingStatLine?) CountersOf(PlayerStatStore? stats, AnalyticsQuery q)
    {
        if (stats is null || q.Player.SchoolId != MatchRecordBook.ManagerKey) return (null, null, null);
        if (q.Scope.ScopeKind != AnalyticsScopeKind.Tournament)
        {
            var s = (q.Scope.ScopeKind == AnalyticsScopeKind.Career ? stats.Career : stats.Official).Get(q.Player.PlayerId);
            return (s?.Batting, s?.Pitching, s?.Fielding);
        }
        // 大会別アーカイブ。秋は県・地区・神宮が1枠に合算されていて大会1つぶんに分けられない＝記録から数える。守備は持っていない。
        TournamentSlot? slot = q.Scope.Kind switch
        {
            Season.TournamentKind.Summer => TournamentSlot.SummerPref,
            Season.TournamentKind.SummerKoshien => TournamentSlot.SummerKoshien,
            Season.TournamentKind.SenbatsuKoshien => TournamentSlot.Senbatsu,
            _ => null,
        };
        foreach (var key in stats.Archive.Keys)
            if (key.Slot == slot && stats.Archive.Get(key, q.Player.PlayerId) is { } a && a.Year == q.Scope.Year)
                return (a.Batting, a.Pitching, null);
        return (null, null, null);
    }

    /// <summary>試合を中身でなく実体で引く（record の等値比較は重く、同じ中身の2試合も別の試合）。</summary>
    private sealed class ReferenceComparer : IEqualityComparer<GameEventLog>
    {
        public static readonly ReferenceComparer Instance = new();
        public bool Equals(GameEventLog? x, GameEventLog? y) => ReferenceEquals(x, y);
        public int GetHashCode(GameEventLog g) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(g);
    }
}
