using System.Globalization;
using System.Text;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;

namespace KokoSim.Balance;

/// <summary>
/// 試合の経路で、センター方向のゴロがどれだけ内野を抜けるかを走者の状況別・守備の配置別に測る（issue #2249）。
/// <c>grounder-gap-profile</c> は打席だけを回す（走者なし・守備の指示なし）ので、走者一塁の併殺態勢（#2122）や
/// 内野前進が入らない。ここでは <see cref="GameSimulation.Run"/> と同じ試合（同じ Fork・同じチーム生成）を回し、
/// 試合の記録（<see cref="PlayLogEntry"/>）から打球の向き・分類・処理野手・塁とアウトを読む。
///
/// <para><b>測るだけ</b>＝係数・解決式を触らない。<c>--brain none</c> は <c>simulate-games</c>（帯の経路）と
/// 1試合ずつ同じ試合になる。反実仮想（<c>--no-runner-alignment</c>）だけは文脈の寄せ量を0にして回す
/// （<see cref="TacticsCoefficients.DoublePlayLateralShiftM"/> 等。測定のこの実行の中だけ）。</para>
///
/// <para>「抜けた」の定義: ゴロ系（Grounder/Bouncer）で、記録の処理野手（<see cref="PlayLogEntry.FieldedBy"/>）が外野手。
/// 記録は失策なら失策を犯した野手を優先するので、内野手のトンネルは「抜けた」に入らない
/// （<see cref="FieldingPlay.ThroughInfield"/> そのものは記録に無い）。</para>
/// </summary>
public static class GrounderGapGames
{
    public enum BrainKind { None, Standard, Ai }

    /// <summary>向きの幅（センター0°から±この値未満）。</summary>
    public static readonly double[] Windows = { 5.0, 10.0, 15.0 };

    /// <summary>走者の状況（塁の占有を 一=1, 二=2, 三=4 のビットで）。</summary>
    public static string BasesLabel(int mask) => mask switch
    {
        0 => "なし",
        1 => "一塁",
        2 => "二塁",
        4 => "三塁",
        3 => "一二塁",
        5 => "一三塁",
        6 => "二三塁",
        7 => "満塁",
        _ => "?",
    };

    /// <summary>
    /// 決着球の内野の配置の区分（<see cref="RunnerAlignment.Adjust"/>・<see cref="StandardTacticsBrain.CallDefense"/> の条件を写したもの）。
    /// </summary>
    public enum Alignment
    {
        /// <summary>寄せ無し（走者なし・三塁だけ・二死一塁以外で一塁が空き等）。</summary>
        Standard,
        /// <summary>併殺態勢（走者一塁・二塁空き・2死未満）＝二遊間が二塁寄り＋前・一塁手ベース付き。</summary>
        DoublePlay,
        /// <summary>併殺態勢＋二塁けん制（一二塁・満塁・2死未満）。</summary>
        DoublePlayAndPickoff,
        /// <summary>二塁けん制のみ（走者二塁で併殺態勢でない＝一塁空き、または2死）。遊撃手だけ二塁寄り。</summary>
        PickoffOnly,
        /// <summary>一塁手のベース付きのみ（一塁・一三塁の2死）。</summary>
        FirstBaseHoldOnly,
        /// <summary>内野前進（采配の条件に当たる場面。AI は一部だけ前進する）。</summary>
        InfieldIn,
        /// <summary>バントシフト（送りバントが見込める場面。二遊間は定位置・併殺態勢も一塁手のベース付きも無し）。</summary>
        BuntShift,
    }

    public static string AlignmentLabel(Alignment a, BrainKind brain) => a switch
    {
        Alignment.Standard => "定位置（寄せ無し）",
        Alignment.DoublePlay => "併殺態勢（一塁/一三塁・2死未満）",
        Alignment.DoublePlayAndPickoff => "併殺態勢＋二塁けん制（一二塁/満塁・2死未満）",
        Alignment.PickoffOnly => "二塁けん制のみ（遊撃だけ二塁寄り）",
        Alignment.FirstBaseHoldOnly => "一塁手ベース付きのみ（一塁/一三塁・2死）",
        Alignment.BuntShift => "バントシフト（無死・走者一/二塁・終盤の僅差・非力でバントの利く打者）",
        Alignment.InfieldIn => brain == BrainKind.Ai
            ? "内野前進の条件（AIは一部だけ前進・残りは下の寄せ）"
            : "内野前進（三塁あり・2死未満・8回以降・守備側リード1点以内）",
        _ => "?",
    };

    public const int AlignmentCount = 7;

    /// <summary>寄せ量の一時的な上書き（null の項目は係数のまま）。</summary>
    public sealed record ShiftOverride(
        double? DoublePlayLateralM = null, double? DoublePlayForwardM = null,
        double? PickoffLateralM = null, double? ShortstopMaxLateralM = null);

    /// <summary>掃引の比較用の1行（Markdown の表の行）。</summary>
    public static string SummaryRow(Profile p, string label)
    {
        var c = CultureInfo.InvariantCulture;
        var w5 = p.ByWindow[0];
        var w15 = p.ByWindow[2];
        var dp5 = p.ByAlignment[0 * AlignmentCount + (int)Alignment.DoublePlay];
        var dpk5 = p.ByAlignment[0 * AlignmentCount + (int)Alignment.DoublePlayAndPickoff];
        var pk5 = p.ByAlignment[0 * AlignmentCount + (int)Alignment.PickoffOnly];
        return string.Create(c,
            $"| {label} | {Rate(w15.ThroughHits, p.Games):F2} | {Rate(w15.ThroughHits, 2L * p.Games):F2} | {Rate(w5.Through, w5.Grounders):P1} | "
            + $"{Rate(dp5.Through, dp5.Grounders):P1} | {Rate(dpk5.Through, dpk5.Grounders):P1} | {Rate(pk5.Through, pk5.Grounders):P1} | "
            + $"{Rate(p.AllGrounderHits, p.AllGrounders):P1} | {Rate(p.DpSitGrounderHits, p.DpSitGrounders):P1} | "
            + $"{Rate(p.DpSitDoublePlays, p.DpSitPa):P1} | {Rate(p.DoublePlays, p.Games):F3} | {Rate(p.Hits, p.Games):F2} | {Rate(p.Runs, p.Games):F2} |");
    }

    public const string SummaryHeader =
        "| 寄せ量 | 二遊間を抜けたゴロ安打/試合（両軍） | 同（1チーム） | ±5° 抜けた割合（全体） | ±5° 抜けた割合（併殺態勢） | 同（併殺＋けん制） | 同（二塁けん制のみ） | ゴロ全体の安打率 | 併殺の場面のゴロ安打率 | 併殺の場面の併殺率（/打席） | 併殺/試合 | 安打/試合 | 得点/試合 |\n"
        + "|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|";
    public const int BinCount = 18;          // −45〜+45° を 5°刻み
    public const double BinWidthDeg = 5.0;

    /// <summary>1区分の集計（ゴロ系だけ）。</summary>
    public sealed class Cell
    {
        public long Grounders, Through, Hits, ThroughHits, Errors;
        public void Add(bool through, bool hit, bool error)
        {
            Grounders++;
            if (through) Through++;
            if (hit) Hits++;
            if (through && hit) ThroughHits++;
            if (error) Errors++;
        }
        public void Merge(Cell o)
        {
            Grounders += o.Grounders; Through += o.Through; Hits += o.Hits; ThroughHits += o.ThroughHits; Errors += o.Errors;
        }
    }

    public sealed class Profile
    {
        public int Games;
        public long PlateAppearances;
        public long AllGrounders;
        public long AllGrounderHits;
        public long AllGrounderErrors;
        /// <summary>ゴロ系の安打で中堅手が処理した数（向きを問わない「センター前のゴロ安打」）。</summary>
        public long CenterFieldedGrounderHits;
        /// <summary>[window] 全体。</summary>
        public Cell[] ByWindow = NewCells(3);
        /// <summary>[window, bases(8), outsBucket(2: 0-1死 / 2死)]。</summary>
        public Cell[] ByBases = NewCells(3 * 8 * 2);
        /// <summary>[window, alignment]。</summary>
        public Cell[] ByAlignment = NewCells(3 * AlignmentCount);
        /// <summary>[bin, alignment]（5°刻み）。</summary>
        public Cell[] ByBin = NewCells(BinCount * AlignmentCount);
        /// <summary>[bases(8)] 打席数（ゴロ以外も含む・場面の頻度）。</summary>
        public long[] PaByBases = new long[8];
        /// <summary>[alignment] 打席数。</summary>
        public long[] PaByAlignment = new long[AlignmentCount];
        /// <summary>[bases(8)] 全ゴロ数（向きを問わない）。</summary>
        public long[] GroundersByBases = new long[8];
        /// <summary>[window, hand(0=右,1=左)]。</summary>
        public Cell[] ByHand = NewCells(3 * 2);
        /// <summary>併殺（<see cref="GameResult.DoublePlayCount"/>）の合計。</summary>
        public long DoublePlays;
        /// <summary>得点の合計（両軍）。</summary>
        public long Runs;
        /// <summary>安打の合計（両軍・打席の記録から）。</summary>
        public long Hits;
        /// <summary>併殺態勢の場面（一塁あり・2死未満）の打席・ゴロ・ゴロの安打・併殺（打席で2アウト以上増えた）。</summary>
        public long DpSitPa, DpSitGrounders, DpSitGrounderHits, DpSitDoublePlays;

        public void Merge(Profile o)
        {
            Games += o.Games;
            PlateAppearances += o.PlateAppearances;
            AllGrounders += o.AllGrounders;
            AllGrounderHits += o.AllGrounderHits;
            AllGrounderErrors += o.AllGrounderErrors;
            CenterFieldedGrounderHits += o.CenterFieldedGrounderHits;
            MergeCells(ByWindow, o.ByWindow);
            MergeCells(ByBases, o.ByBases);
            MergeCells(ByAlignment, o.ByAlignment);
            MergeCells(ByBin, o.ByBin);
            MergeCells(ByHand, o.ByHand);
            for (var i = 0; i < 8; i++) { PaByBases[i] += o.PaByBases[i]; GroundersByBases[i] += o.GroundersByBases[i]; }
            for (var i = 0; i < AlignmentCount; i++) PaByAlignment[i] += o.PaByAlignment[i];
            DoublePlays += o.DoublePlays; Runs += o.Runs; Hits += o.Hits;
            DpSitPa += o.DpSitPa; DpSitGrounders += o.DpSitGrounders;
            DpSitGrounderHits += o.DpSitGrounderHits; DpSitDoublePlays += o.DpSitDoublePlays;
        }

        private static void MergeCells(Cell[] a, Cell[] b) { for (var i = 0; i < a.Length; i++) a[i].Merge(b[i]); }
    }

    private static Cell[] NewCells(int n)
    {
        var a = new Cell[n];
        for (var i = 0; i < n; i++) a[i] = new Cell();
        return a;
    }

    /// <summary>
    /// 決着球の内野の配置を区分する。<paramref name="buntShift"/> は <see cref="StandardTacticsBrain.IsBuntThreat"/> の判定（<c>bunt_shift_prob</c> は1として数える）。<paramref name="infieldIn"/> は采配（Standard）の内野前進の条件。
    /// 采配なし（<see cref="BrainKind.None"/>）では内野前進は出ない。
    /// </summary>
    public static Alignment Classify(bool onFirst, bool onSecond, bool onThird, int outs, int inning,
        int offenseRunsBefore, int defenseRunsBefore, BrainKind brain, TacticsCoefficients c,
        bool buntShift = false)
    {
        if (brain != BrainKind.None)
        {
            // バントシフト中は寄せ・ベース付きをやめる（RunnerAlignment.Adjust）＝併殺態勢などに数えない。
            // 三塁走者がいる場面ではバント好機にならないので、内野前進とは重ならない。
            if (buntShift) return Alignment.BuntShift;
            var defenseLead = defenseRunsBefore - offenseRunsBefore;
            if (onThird && outs < 2 && inning >= c.InfieldInFromInning && defenseLead <= c.InfieldInMaxLead)
                return Alignment.InfieldIn;
        }
        var dp = onFirst && outs < 2;
        var pickoff = onSecond;
        if (dp && pickoff) return Alignment.DoublePlayAndPickoff;
        if (dp) return Alignment.DoublePlay;
        if (pickoff) return Alignment.PickoffOnly;
        if (onFirst) return Alignment.FirstBaseHoldOnly; // 一塁・一三塁の2死
        return Alignment.Standard;
    }

    /// <summary>
    /// 生成選手には選手IDが無く、ログの BatterSourceId から打者を引けない。測定側で振る（乱数は引かない＝試合は変わらない）。
    /// </summary>
    internal static Team WithSourceIds(Team t, int firstId)
    {
        var id = firstId;
        return t with
        {
            BattingOrder = t.BattingOrder.Select(p => p with { SourceId = id++ }).ToArray(),
            Reserves = t.Reserves.Select(p => p with { SourceId = id++ }).ToArray(),
        };
    }

    private static Dictionary<int, Player> BattersBySource(Team t)
    {
        var d = new Dictionary<int, Player>();
        foreach (var p in t.BattingOrder.Concat(t.BenchEntry))
            if (p.SourceId is { } id) d.TryAdd(id, p);
        return d;
    }

    private static bool IsOutfield(FieldPosition? p)
        => p is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField;

    /// <summary>
    /// 試合を回して集計する。<paramref name="noRunnerAlignment"/> で併殺態勢・二塁けん制の寄せ量を0にした反実仮想を回す
    /// （一塁手のベース付きは残る＝二遊間には関係しない）。
    /// </summary>
    public static Profile Run(int games, ulong seed, BrainKind brainKind, bool noRunnerAlignment,
        string? coefficientsPath = null, ShiftOverride? shift = null)
    {
        var ctx = GameSimulation.BuildContext(coefficientsPath) with { Weather = null };
        if (shift is { } o)
        {
            // 測定のこの実行の中だけの一時的な上書き（issue #2249 続き）。data/ と C# 既定は変えない。
            ctx = ctx with
            {
                Tactics = ctx.Tactics with
                {
                    DoublePlayLateralShiftM = o.DoublePlayLateralM ?? ctx.Tactics.DoublePlayLateralShiftM,
                    DoublePlayForwardShiftM = o.DoublePlayForwardM ?? ctx.Tactics.DoublePlayForwardShiftM,
                    DoublePlayShortstopLateralShiftM = o.DoublePlayLateralM ?? ctx.Tactics.DoublePlayShortstopLateralShiftM,
                    DoublePlayShortstopForwardShiftM = o.DoublePlayForwardM ?? ctx.Tactics.DoublePlayShortstopForwardShiftM,
                    SecondBasePickoffLateralShiftM = o.PickoffLateralM ?? ctx.Tactics.SecondBasePickoffLateralShiftM,
                    ShortstopMaxLateralShiftTowardSecondM = o.ShortstopMaxLateralM ?? ctx.Tactics.ShortstopMaxLateralShiftTowardSecondM,
                },
            };
        }
        if (noRunnerAlignment)
        {
            ctx = ctx with
            {
                Tactics = ctx.Tactics with
                {
                    DoublePlayLateralShiftM = 0.0,
                    DoublePlayForwardShiftM = 0.0,
                    DoublePlayShortstopLateralShiftM = 0.0,
                    DoublePlayShortstopForwardShiftM = 0.0,
                    SecondBasePickoffLateralShiftM = 0.0,
                },
            };
        }
        var standardBrain = brainKind == BrainKind.Standard ? new StandardTacticsBrain(ctx.Tactics, ctx.Baserunning) : null;
        var root = new Xoshiro256Random(seed);
        var forks = new IRandomSource[games];
        for (var i = 0; i < games; i++) forks[i] = root.Fork((ulong)i);

        var total = new Profile();
        var gate = new object();
        Parallel.For(0, games,
            () => new Profile(),
            (i, _, local) =>
            {
                var g = forks[i];
                ITacticsBrain? awayBrain = brainKind switch
                {
                    BrainKind.Standard => standardBrain,
                    BrainKind.Ai => new AiTacticsBrain(new AiProfile(TacticalSense: 50, TierRank: 3, SchoolStyle.TotalBaseball)),
                    _ => null,
                };
                ITacticsBrain? homeBrain = brainKind switch
                {
                    BrainKind.Standard => standardBrain,
                    BrainKind.Ai => new AiTacticsBrain(new AiProfile(TacticalSense: 50, TierRank: 3, SchoolStyle.TotalBaseball)),
                    _ => null,
                };
                var away = WithSourceIds(GameSimulation.GenerateTeam(g, "遠征校"), 1) with { Tactics = awayBrain };
                var home = WithSourceIds(GameSimulation.GenerateTeam(g, "地元校"), 1001) with { Tactics = homeBrain };
                var r = GameEngine.Play(away, home, ctx, g);
                AddGame(local, r, brainKind, ctx, away, home);
                return local;
            },
            local => { lock (gate) total.Merge(local); });
        return total;
    }

    private static void AddGame(Profile p, GameResult r, BrainKind brain, GameContext ctx, Team away, Team home)
    {
        var c = ctx.Tactics;
        // 打者の能力（バントシフトの判定用）。表の攻撃側は先攻＝遠征校。控えから出た打者も引けるように両方持つ。
        var awayBatters = BattersBySource(away);
        var homeBatters = BattersBySource(home);
        // 打線の平均パワー（采配は「いまの9人」で見る。ここは先発の9人で近似＝控えが出た後だけわずかにずれる）。
        double awayMeanPower = away.BattingOrder.Average(b => b.Power), homeMeanPower = home.BattingOrder.Average(b => b.Power);
        p.Games++;
        p.DoublePlays += r.DoublePlayCount;
        p.Runs += r.AwayRuns + r.HomeRuns;
        foreach (var e in r.Log)
        {
            p.PlateAppearances++;
            if (e.Result.IsHit()) p.Hits++;
            var dpSituation = e.BaseFirstBefore && e.OutsBefore < 2;
            if (dpSituation)
            {
                p.DpSitPa++;
                if (e.OutsThisPa >= 2) p.DpSitDoublePlays++;
                if (e.BattedClass is BattedBallClass.Grounder or BattedBallClass.Bouncer)
                {
                    p.DpSitGrounders++;
                    if (e.Result.IsHit()) p.DpSitGrounderHits++;
                }
            }
            var mask = (e.BaseFirstBefore ? 1 : 0) | (e.BaseSecondBefore ? 2 : 0) | (e.BaseThirdBefore ? 4 : 0);
            var buntShift = false;
            if (brain != BrainKind.None && e.BatterSourceId is { } sid
                && (e.IsTop ? awayBatters : homeBatters).TryGetValue(sid, out var batter))
            {
                buntShift = StandardTacticsBrain.IsBuntThreat(c,
                    e.BaseFirstBefore, e.BaseSecondBefore, e.BaseThirdBefore, e.OutsBefore,
                    e.OffenseRunsBefore - e.DefenseRunsBefore, batter.Power, e.IsTop ? awayMeanPower : homeMeanPower);
            }
            var align = Classify(e.BaseFirstBefore, e.BaseSecondBefore, e.BaseThirdBefore, e.OutsBefore, e.Inning,
                e.OffenseRunsBefore, e.DefenseRunsBefore, brain, c, buntShift);
            p.PaByBases[mask]++;
            p.PaByAlignment[(int)align]++;

            if (e.BattedClass is not (BattedBallClass.Grounder or BattedBallClass.Bouncer)) continue;
            if (e.BattedBearingDeg is not { } bearing) continue;

            var through = IsOutfield(e.FieldedBy);
            var hit = e.Result.IsHit();
            var error = e.Result == PlateAppearanceResult.ReachedOnError;
            p.AllGrounders++;
            p.GroundersByBases[mask]++;
            if (hit) p.AllGrounderHits++;
            if (error) p.AllGrounderErrors++;
            if (hit && e.FieldedBy == FieldPosition.CenterField) p.CenterFieldedGrounderHits++;

            var bin = (int)Math.Floor((bearing + 45.0) / BinWidthDeg);
            if (bin >= 0 && bin < BinCount) p.ByBin[bin * AlignmentCount + (int)align].Add(through, hit, error);

            var hand = e.BatterBats.EffectiveBats(e.PitcherThrows) == Handedness.Left ? 1 : 0;
            var outsBucket = e.OutsBefore >= 2 ? 1 : 0;
            for (var w = 0; w < Windows.Length; w++)
            {
                if (Math.Abs(bearing) >= Windows[w]) continue;
                p.ByWindow[w].Add(through, hit, error);
                p.ByBases[(w * 8 + mask) * 2 + outsBucket].Add(through, hit, error);
                p.ByAlignment[w * AlignmentCount + (int)align].Add(through, hit, error);
                p.ByHand[w * 2 + hand].Add(through, hit, error);
            }
        }
    }

    private static double Rate(long a, long b) => b > 0 ? (double)a / b : 0.0;

    public static string ToMarkdown(Profile p, BrainKind brain, bool noRunnerAlignment, ulong seed)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        var brainLabel = brain switch
        {
            BrainKind.None => "采配なし（simulate-games 既定＝帯の経路と同じ試合）",
            BrainKind.Standard => "両軍 StandardTacticsBrain（simulate-games --tactics と同じ）",
            _ => "両軍 AiTacticsBrain（采配50・ティア3・型なし）",
        };
        sb.AppendLine(c, $"## {brainLabel}{(noRunnerAlignment ? "／反実仮想：併殺態勢・二塁けん制の寄せ量0" : "")}");
        sb.AppendLine();
        sb.AppendLine(c, $"seed {seed}・{p.Games}試合・{p.PlateAppearances}打席（1試合 {Rate(p.PlateAppearances, p.Games):F1}打席）。"
                         + $"ゴロ系 {p.AllGrounders}（安打率 {Rate(p.AllGrounderHits, p.AllGrounders):P1}・失策出塁 {Rate(p.AllGrounderErrors, p.AllGrounders):P1}）。");
        sb.AppendLine(c, $"中堅手が処理したゴロの安打（向き問わず）: 1試合（両軍） {Rate(p.CenterFieldedGrounderHits, p.Games):F2}本・1チーム {Rate(p.CenterFieldedGrounderHits, 2L * p.Games):F2}本。");
        sb.AppendLine();

        sb.AppendLine("### 向きの幅別（全場面）");
        sb.AppendLine();
        sb.AppendLine("| 向き | ゴロ | 抜けた | 抜けた割合 | 安打 | 安打率 | 安打率（失策込み） | 全ゴロに占める割合 | 抜けた安打/試合（両軍） | 抜けた安打/試合（1チーム） |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        for (var w = 0; w < Windows.Length; w++)
        {
            var x = p.ByWindow[w];
            sb.AppendLine(c, $"| ±{Windows[w]:F0}° | {x.Grounders} | {x.Through} | {Rate(x.Through, x.Grounders):P1} | {x.Hits} | {Rate(x.Hits, x.Grounders):P1} | "
                             + $"{Rate(x.Hits + x.Errors, x.Grounders):P1} | {Rate(x.Grounders, p.AllGrounders):P1} | "
                             + $"{Rate(x.ThroughHits, p.Games):F2} | {Rate(x.ThroughHits, 2L * p.Games):F2} |");
        }
        sb.AppendLine();

        sb.AppendLine("### 打席の左右別（±5° / ±15°）");
        sb.AppendLine();
        sb.AppendLine("| 打席 | ±5° ゴロ | 抜けた割合 | 安打率 | ±15° ゴロ | 抜けた割合 | 安打率 |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        for (var h = 0; h < 2; h++)
        {
            var a = p.ByHand[0 * 2 + h];
            var b = p.ByHand[2 * 2 + h];
            sb.AppendLine(c, $"| {(h == 0 ? "右打者" : "左打者")} | {a.Grounders} | {Rate(a.Through, a.Grounders):P1} | {Rate(a.Hits, a.Grounders):P1} | "
                             + $"{b.Grounders} | {Rate(b.Through, b.Grounders):P1} | {Rate(b.Hits, b.Grounders):P1} |");
        }
        sb.AppendLine();

        sb.AppendLine("### 内野の配置別（決着球の塁・アウトから区分）");
        sb.AppendLine();
        sb.AppendLine("| 配置 | 打席の割合 | ±5° ゴロ | 抜けた割合 | 安打率 | ±10° ゴロ | 抜けた割合 | 安打率 | ±15° ゴロ | 抜けた割合 | 安打率 | ±15°の抜けた安打/試合（両軍） |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        for (var a = 0; a < AlignmentCount; a++)
        {
            if (p.PaByAlignment[a] == 0) continue;
            var cells = new StringBuilder();
            for (var w = 0; w < Windows.Length; w++)
            {
                var x = p.ByAlignment[w * AlignmentCount + a];
                cells.Append(c, $"{x.Grounders} | {Rate(x.Through, x.Grounders):P1} | {Rate(x.Hits, x.Grounders):P1} | ");
            }
            var x15 = p.ByAlignment[2 * AlignmentCount + a];
            sb.AppendLine(c, $"| {AlignmentLabel((Alignment)a, brain)} | {Rate(p.PaByAlignment[a], p.PlateAppearances):P1} | {cells}{Rate(x15.ThroughHits, p.Games):F2} |");
        }
        sb.AppendLine();

        sb.AppendLine("### 走者の状況別（アウト数で2つに分ける）");
        sb.AppendLine();
        sb.AppendLine("| 走者 | アウト | ±5° ゴロ | 抜けた割合 | 安打率 | ±15° ゴロ | 抜けた割合 | 安打率 | ±15°の抜けた安打/試合（両軍） |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|");
        int[] order = { 0, 1, 2, 4, 3, 5, 6, 7 };
        foreach (var mask in order)
        {
            for (var ob = 0; ob < 2; ob++)
            {
                var a5 = p.ByBases[(0 * 8 + mask) * 2 + ob];
                var a15 = p.ByBases[(2 * 8 + mask) * 2 + ob];
                if (a15.Grounders == 0) continue;
                sb.AppendLine(c, $"| {BasesLabel(mask)} | {(ob == 0 ? "0-1死" : "2死")} | {a5.Grounders} | {Rate(a5.Through, a5.Grounders):P1} | {Rate(a5.Hits, a5.Grounders):P1} | "
                                 + $"{a15.Grounders} | {Rate(a15.Through, a15.Grounders):P1} | {Rate(a15.Hits, a15.Grounders):P1} | {Rate(a15.ThroughHits, p.Games):F2} |");
            }
        }
        sb.AppendLine();
        sb.AppendLine("走者の状況ごとの打席数（場面の頻度）: "
                      + string.Join("・", order.Select(m => $"{BasesLabel(m)} {Rate(p.PaByBases[m], p.PlateAppearances).ToString("P1", c)}")));
        sb.AppendLine();

        sb.AppendLine("### 5°刻み（定位置 と 併殺態勢 を並べる）");
        sb.AppendLine();
        sb.AppendLine("| 方位角（＋一塁側） | 定位置 ゴロ | 抜けた割合 | 安打率 | 併殺態勢 ゴロ | 抜けた割合 | 安打率 | 併殺態勢＋けん制 ゴロ | 抜けた割合 | 安打率 |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        for (var bin = 0; bin < BinCount; bin++)
        {
            var lo = -45.0 + bin * BinWidthDeg;
            var s = p.ByBin[bin * AlignmentCount + (int)Alignment.Standard];
            var d = p.ByBin[bin * AlignmentCount + (int)Alignment.DoublePlay];
            var dk = p.ByBin[bin * AlignmentCount + (int)Alignment.DoublePlayAndPickoff];
            sb.AppendLine(c, $"| {lo:F0}〜{lo + BinWidthDeg:F0}° | {s.Grounders} | {Rate(s.Through, s.Grounders):P1} | {Rate(s.Hits, s.Grounders):P1} | "
                             + $"{d.Grounders} | {Rate(d.Through, d.Grounders):P1} | {Rate(d.Hits, d.Grounders):P1} | "
                             + $"{dk.Grounders} | {Rate(dk.Through, dk.Grounders):P1} | {Rate(dk.Hits, dk.Grounders):P1} |");
        }
        sb.AppendLine();
        return sb.ToString();
    }
}
