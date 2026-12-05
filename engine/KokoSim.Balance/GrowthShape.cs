using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using KokoSim.Config;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Balance;

/// <summary>
/// 育成の形の検査（設計書25 段階7・issue #2065）。新入生を練習の当て方（お任せ／1つのメニューに集中など）ごとに
/// <see cref="SeasonEngine"/> の週次育成（実ゲームと同じ <see cref="DevelopmentModel.TrainWeekPlan"/>）で育て、
/// 入学時と卒業時の能力を台帳（<see cref="AbilityCatalog"/>）の全能力で写す。そこから
/// ①能力どうしの相関（入学時・卒業時・差）②尖った型（ノーコン速球派など）が残る割合 ③尖った育て方と丸い育て方の試合での強さ
/// を出す。
///
/// <para>能力は台帳の <see cref="AbilityDefinition.Covers"/> から読む（<see cref="Read"/>）＝台帳に1行足せば相関の表と型の検査に自動で入る。
/// 解決式・係数は変えない（測るだけ）。</para>
///
/// <para>決定論: 学校 i は根の乱数の <c>Fork(i)</c> で回す。練習の当て方は乱数の引き方を変えない
/// （育成の式は乱数を使わず、怪我・成長イベントは週ごとの独立ストリーム）ので、どの当て方でも同じ新入生が入る
/// （<see cref="Cohort.EntryFingerprint"/> が一致することをテストが見張る）。</para>
/// </summary>
public static class GrowthShape
{
    /// <summary>
    /// 練習の当て方。<paramref name="PlanFor"/>（本人・同じ年に入った同じ学校の新入生・週の練習時間・生成の係数）は新入生ごとに
    /// 入学時に1回だけ呼ばれ、その計画で卒業まで育てる。
    /// </summary>
    public sealed record Regimen(string Id, string Label,
        Func<DevelopingPlayer, IReadOnlyList<DevelopingPlayer>, int, RosterCoefficients, TrainingPlan> PlanFor);

    /// <summary>お任せ（練習計画を組まない＝<see cref="TrainingPlan.Default"/>）。丸い育て方の基準。</summary>
    public static readonly Regimen Auto = new("auto", "お任せ", (_, _, _, _) => TrainingPlan.Default);

    /// <summary>指定したメニューだけを等分で練習する当て方（1つなら集中育成）。</summary>
    public static Regimen Only(params TrainingMenu[] menus)
    {
        if (menus.Length == 0) throw new ArgumentException("メニューが要る", nameof(menus));
        var id = "only:" + string.Join("+", menus);
        var label = string.Join("＋", menus.Select(MenuLabel)) + "だけ";
        return new Regimen(id, label, (_, _, budget, _) => new TrainingPlan
        {
            Preset = TrainingPreset.Custom,
            // 1つにつき週の練習時間ぶんを置く＝合計が超えた分は TrainingPresets が等分に縮める（1つならそのまま）。
            Allocations = menus.Select(m => new MenuAllocation(m, budget)).ToArray(),
        });
    }

    /// <summary>打撃系だけ（ミート打撃・長打打撃・選球・筋力トレを等分）。</summary>
    public static readonly Regimen BattingOnly =
        Only(TrainingMenu.Batting, TrainingMenu.PowerHitting, TrainingMenu.PlateDiscipline, TrainingMenu.Strength) with
        {
            Id = "batting_group", Label = "打撃系だけ",
        };

    /// <summary>
    /// 長所に集中（尖った育て方）: 入学時に同じ年・同じ学校の同じ役割（投手寄り／野手寄り）の新入生の中でいちばん順位の高い能力
    /// （投手寄りなら球速・制球・キレ、野手寄りならミート・パワー・選球眼・走力・肩・守備）を主効果に持つメニュー1つだけを3年続ける。
    /// 素の Lv でなく順位で選ぶのは、能力ごとに生成の分布が違う（素の Lv だと走力・肩に偏る）ため。
    /// </summary>
    public static readonly Regimen Strengths = new("strengths", "長所に集中", (p, classmates, budget, c) =>
    {
        var menu = StrengthMenu(p, classmates, c);
        return new TrainingPlan { Preset = TrainingPreset.Custom, Allocations = new[] { new MenuAllocation(menu, budget) } };
    });

    /// <summary>長所に集中で選ぶメニュー（入学時の能力の、同じ役割の同期の中での順位で決める。同点は先の候補）。</summary>
    public static TrainingMenu StrengthMenu(DevelopingPlayer p, IReadOnlyList<DevelopingPlayer> classmates, RosterCoefficients c)
    {
        var pitcher = PitcherRoleResolver.LeansPitcher(p, c);
        var candidates = pitcher
            ? new[] { TrainingMenu.VelocityTraining, TrainingMenu.Pitching, TrainingMenu.BreakingBall }
            : new[]
            {
                TrainingMenu.Batting, TrainingMenu.PowerHitting, TrainingMenu.PlateDiscipline, TrainingMenu.BaseRunning,
                TrainingMenu.Throwing, DefenseGroups.HomeMenu(p, null),
            };
        var peers = classmates.Where(q => PitcherRoleResolver.LeansPitcher(q, c) == pitcher).ToList();
        if (!peers.Contains(p)) peers.Add(p);
        var best = candidates[0];
        var bestRank = double.MinValue;
        foreach (var m in candidates)
        {
            var kind = TrainingMenus.Effects(m).Main!.Value;
            var mine = p.Level(kind);
            var below = peers.Count(q => q.Level(kind) < mine);
            var equal = peers.Count(q => q.Level(kind) == mine);
            var rank = (below + 0.5 * equal) / peers.Count;
            if (rank > bestRank) { best = m; bestRank = rank; }
        }
        return best;
    }

    private static string MenuLabel(TrainingMenu m) => m switch
    {
        TrainingMenu.Batting => "ミート打撃",
        TrainingMenu.PowerHitting => "長打打撃",
        TrainingMenu.PlateDiscipline => "選球練習",
        TrainingMenu.Strength => "筋力トレ",
        TrainingMenu.BaseRunning => "走塁練習",
        TrainingMenu.InfieldDefense => "内野守備",
        TrainingMenu.OutfieldDefense => "外野守備",
        TrainingMenu.CatcherDefense => "捕手守備",
        TrainingMenu.Throwing => "遠投・送球",
        TrainingMenu.Pitching => "投げ込み",
        TrainingMenu.BreakingBall => "変化球練習",
        TrainingMenu.Running => "ランニング",
        TrainingMenu.VelocityTraining => "球速練習",
        TrainingMenu.Bunt => "バント練習",
        _ => m.ToString(),
    };

    /// <summary>yaml の focus（メニュー名の並び）から当て方を作る。</summary>
    public static Regimen FromFocus(IReadOnlyList<string> focus)
        => Only(focus.Select(f => Enum.TryParse<TrainingMenu>(f.Trim(), out var m)
            ? m
            : throw new ArgumentException($"growth_shape の focus に TrainingMenu に無い名前: {f}")).ToArray());

    // ── 1人ぶんの記録 ──

    /// <summary>
    /// 新入生1人の入学時と卒業時（最後の年の週ループの後）の能力。並びは <see cref="AbilityCatalog.All"/> と同じ。
    /// 読めない値（変化球を持たない投手のキレなど）は NaN。<paramref name="Pitcher"/> は入学時に投手寄りか。
    /// </summary>
    public sealed record Sample(int School, bool Pitcher, double[] Entry, double[] Graduation);

    /// <summary>1つの当て方で育てた結果。<paramref name="Teams"/> は学校ごとの最後の年のチーム（3学年全員・同じ当て方で育てた）。</summary>
    public sealed record Cohort(Regimen Regimen, IReadOnlyList<Sample> Samples, IReadOnlyList<Team>? Teams)
    {
        /// <summary>入学時の能力の指紋（当て方によらず同じ新入生が入ったかの確認用）。</summary>
        public long EntryFingerprint
        {
            get
            {
                unchecked
                {
                    long h = 17;
                    foreach (var s in Samples)
                        foreach (var v in s.Entry)
                            h = h * 31 + (double.IsNaN(v) ? 7 : BitConverter.DoubleToInt64Bits(v));
                    return h;
                }
            }
        }
    }

    /// <summary>
    /// <paramref name="schools"/> 校の新入生（1年目に入った学年）を <paramref name="regimen"/> で <paramref name="years"/> 年育てる。
    /// 練習計画はすべての学年の新入生に当てる（チームの強さを比べるとき、上級生も同じ当て方で育っている）。
    /// </summary>
    public static Cohort Grow(Regimen regimen, int schools, int years, ulong seed, SeasonContext? baseContext = null,
        bool buildTeams = false)
    {
        if (years < 1) throw new ArgumentOutOfRangeException(nameof(years), "1年以上");
        var ctx0 = baseContext ?? new SeasonContext();
        var budget = ctx0.ResolveFacility().BudgetMinutes;
        var root = new Xoshiro256Random(seed);
        var forks = new IRandomSource[schools];
        for (var i = 0; i < schools; i++) forks[i] = root.Fork((ulong)i);

        var perSchool = new IReadOnlyList<Sample>[schools];
        var teams = buildTeams ? new Team[schools] : null;
        Parallel.For(0, schools, i =>
        {
            var tracked = new List<(DevelopingPlayer P, bool Pitcher, double[] Entry)>();
            var samples = new List<Sample>();
            var ctx = ctx0 with
            {
                YearStarted = (year, rollover) =>
                {
                    foreach (var p in rollover.Newcomers)
                    {
                        p.Plan = regimen.PlanFor(p, rollover.Newcomers, budget, ctx0.Roster);
                        if (year == 1) tracked.Add((p, PitcherRoleResolver.LeansPitcher(p, ctx0.Roster), ReadAll(p)));
                    }
                },
                YearEnded = (year, roster) =>
                {
                    if (year != years) return;
                    // 能力そのものを比べるため、怪我・スランプの一時的な下げは外して読む（シムはこの年で終わる）。
                    foreach (var p in roster)
                    {
                        p.Injury = InjurySeverity.None;
                        p.SlumpWeeks = 0;
                    }
                    foreach (var (p, pitcher, entry) in tracked) samples.Add(new Sample(i, pitcher, entry, ReadAll(p)));
                    if (teams is not null) teams[i] = RosterTeamBuilder.Build(roster.ToList(), $"学校{i}");
                },
            };
            SeasonEngine.Run(years, ctx, forks[i]);
            perSchool[i] = samples;
        });
        return new Cohort(regimen, perSchool.SelectMany(s => s).ToList(), teams);
    }

    // ── 能力の読み取り（台帳の Covers から） ──

    /// <summary>試合で使う形（<see cref="RosterTeamBuilder.ToPlayer"/>）へ写して、台帳の全能力を読む。守備は一番得意な守備位置で読む。</summary>
    public static double[] ReadAll(DevelopingPlayer dp)
    {
        var pos = BestFieldPosition(dp);
        var player = RosterTeamBuilder.ToPlayer(dp, pos);
        return AbilityCatalog.All.Select(a => Read(a, player)).ToArray();
    }

    private static FieldPosition BestFieldPosition(DevelopingPlayer dp)
    {
        var best = FieldPosition.CenterField;
        var bestApt = int.MinValue;
        foreach (FieldPosition pos in Enum.GetValues(typeof(FieldPosition)))
        {
            if (pos == FieldPosition.Pitcher) continue;
            var apt = dp.Aptitude(pos);
            if (apt > bestApt) { best = pos; bestApt = apt; }
        }
        return best;
    }

    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> PropertyCache = new();

    /// <summary>
    /// 能力 <paramref name="a"/> の今の値を <paramref name="p"/> から読む。<see cref="AbilityDefinition.Covers"/> のうち最初の数値の
    /// プロパティ（<c>Player.X</c>／<c>PitcherAttributes.X</c>）を読む。<c>PitchSlot.X</c> は台帳の当て方
    /// （<see cref="AbilityDefinition.Apply"/>）が書き換える持ち球だけの平均（ストレートの球威・変化球のキレ）。無ければ NaN。
    /// 読めない能力（数値のプロパティが無い）は例外＝台帳に足した能力が黙って抜けない。
    /// </summary>
    public static double Read(AbilityDefinition a, Player p)
    {
        foreach (var cover in a.Covers)
        {
            var dot = cover.IndexOf('.');
            var typeName = cover[..dot];
            var prop = cover[(dot + 1)..];
            if (typeName == nameof(PitchSlot)) return ReadSlots(a, p, prop);
            object target = typeName switch
            {
                nameof(Player) => p,
                nameof(PitcherAttributes) => p.Pitching,
                _ => throw new InvalidOperationException($"育成の形: {a.Id} の Covers の型 {typeName} を読めない"),
            };
            var pi = Property(target.GetType(), prop);
            if (pi is null || !IsNumeric(pi.PropertyType)) continue;
            return Convert.ToDouble(pi.GetValue(target), CultureInfo.InvariantCulture);
        }
        throw new InvalidOperationException($"育成の形: {a.Id} の Covers に数値のプロパティが無い（{string.Join(", ", a.Covers)}）");
    }

    private static double ReadSlots(AbilityDefinition a, Player p, string prop)
    {
        var pi = Property(typeof(PitchSlot), prop)
                 ?? throw new InvalidOperationException($"育成の形: PitchSlot.{prop} が無い（{a.Id}）");
        // 台帳の当て方で低い値・高い値を当てて、値が変わる持ち球＝この能力の持ち球とみなす。
        var lo = a.Apply(p, a.Low).Pitching.EffectiveRepertoire;
        var hi = a.Apply(p, a.High).Pitching.EffectiveRepertoire;
        var own = p.Pitching.EffectiveRepertoire;
        double sum = 0;
        var n = 0;
        for (var i = 0; i < own.Count && i < lo.Count && i < hi.Count; i++)
        {
            var l = Convert.ToDouble(pi.GetValue(lo[i]), CultureInfo.InvariantCulture);
            var h = Convert.ToDouble(pi.GetValue(hi[i]), CultureInfo.InvariantCulture);
            if (l == h) continue;
            sum += Convert.ToDouble(pi.GetValue(own[i]), CultureInfo.InvariantCulture);
            n++;
        }
        return n > 0 ? sum / n : double.NaN;
    }

    private static PropertyInfo? Property(Type t, string name)
        => PropertyCache.GetOrAdd((t, name), k => k.Item1.GetProperty(k.Item2, BindingFlags.Public | BindingFlags.Instance));

    private static bool IsNumeric(Type t)
        => t == typeof(int) || t == typeof(double) || t == typeof(float) || t == typeof(long);

    // ── 相関 ──

    /// <summary>
    /// 能力どうしのピアソン相関（並びは <see cref="AbilityCatalog.All"/>）。NaN の値を持つ選手はその組だけ外す。
    /// どちらかの値がばらつかない（全員同じ）組は NaN。
    /// </summary>
    public static double[,] Correlation(IReadOnlyList<double[]> rows)
    {
        var k = rows.Count > 0 ? rows[0].Length : AbilityCatalog.All.Count;
        var r = new double[k, k];
        for (var a = 0; a < k; a++)
        {
            r[a, a] = 1;
            for (var b = a + 1; b < k; b++)
            {
                double n = 0, sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
                foreach (var row in rows)
                {
                    var x = row[a];
                    var y = row[b];
                    if (double.IsNaN(x) || double.IsNaN(y)) continue;
                    n++; sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y;
                }
                var vx = n * sxx - sx * sx;
                var vy = n * syy - sy * sy;
                var v = n < 3 || vx <= 1e-9 || vy <= 1e-9 ? double.NaN : (n * sxy - sx * sy) / Math.Sqrt(vx * vy);
                r[a, b] = v;
                r[b, a] = v;
            }
            if (rows.All(row => double.IsNaN(row[a]))) r[a, a] = double.NaN;
        }
        return r;
    }

    /// <summary>能力の組1つの相関（入学時・卒業時）。</summary>
    public sealed record PairCorrelation(string A, string B, double Entry, double Graduation)
    {
        /// <summary>|r| の強まり（卒業時 − 入学時）。</summary>
        public double Rise => Math.Abs(Graduation) - Math.Abs(Entry);
    }

    /// <summary>全組の相関（a &lt; b）。</summary>
    public static IReadOnlyList<PairCorrelation> Pairs(Cohort c)
    {
        var entry = Correlation(c.Samples.Select(s => s.Entry).ToList());
        var grad = Correlation(c.Samples.Select(s => s.Graduation).ToList());
        var ids = AbilityCatalog.All.Select(a => a.Id).ToArray();
        var list = new List<PairCorrelation>();
        for (var a = 0; a < ids.Length; a++)
            for (var b = a + 1; b < ids.Length; b++)
                list.Add(new PairCorrelation(ids[a], ids[b], entry[a, b], grad[a, b]));
        return list;
    }

    /// <summary>
    /// 相関の見張り（表示のみ・設計書25 段階7）。台帳に後から足した能力（<see cref="CorrelationWatch.Baseline"/> に無い Id）が、
    /// どれかの能力と卒業時 |r| ≥ MaxAbsR、または入学時より MaxRise 以上強まった組。
    /// </summary>
    public static IReadOnlyList<PairCorrelation> WatchHits(IReadOnlyList<PairCorrelation> pairs, CorrelationWatch w)
    {
        var baseline = new HashSet<string>(w.Baseline);
        return pairs.Where(p => !baseline.Contains(p.A) || !baseline.Contains(p.B))
            .Where(p => !double.IsNaN(p.Graduation)
                        && (Math.Abs(p.Graduation) >= w.MaxAbsR || (!double.IsNaN(p.Entry) && p.Rise >= w.MaxRise)))
            .ToList();
    }

    // ── 尖った型 ──

    /// <summary>型の母集団（投手の能力を含む型＝入学時に投手寄りの選手／それ以外＝野手寄りの選手）。</summary>
    public static bool IsPitcherArchetype(GrowthArchetypeSpec spec)
        => spec.High.Concat(spec.Low).Any(id => AbilityCatalog.Get(id).Scope is AbilityScope.Pitchers or AbilityScope.Battery);

    /// <summary>型の割合（入学時・卒業時）と母集団の人数。</summary>
    public sealed record ArchetypeShare(GrowthArchetypeSpec Spec, string Regimen, int Population, int EntryCount, int GraduationCount)
    {
        public double Entry => Population > 0 ? (double)EntryCount / Population : double.NaN;
        public double Graduation => Population > 0 ? (double)GraduationCount / Population : double.NaN;
        /// <summary>残る割合（卒業時の割合 ÷ 入学時の割合）。入学時に1人もいなければ NaN。</summary>
        public double Survival => EntryCount > 0 ? (double)GraduationCount / EntryCount : double.NaN;
    }

    /// <summary>
    /// 型の割合を数える。母集団の中で、high の能力がすべて上位 <paramref name="quantile"/>、low の能力がすべて下位 <paramref name="quantile"/>
    /// に入る選手の数。順位は同じ値を中間順位で数える（同点が多い入学時の Lv でも上位・下位の幅がずれない）。
    /// 入学時と卒業時は、それぞれの時点の母集団の分布で上位・下位を決める（同じ選手の集団を追う）。
    /// </summary>
    public static ArchetypeShare Share(Cohort c, GrowthArchetypeSpec spec, double quantile)
    {
        var pitcher = IsPitcherArchetype(spec);
        var hi = spec.High.Select(Index).ToArray();
        var lo = spec.Low.Select(Index).ToArray();
        var all = hi.Concat(lo).ToArray();
        var pop = c.Samples.Where(s => s.Pitcher == pitcher
                                       && all.All(k => !double.IsNaN(s.Entry[k]) && !double.IsNaN(s.Graduation[k]))).ToList();
        int Count(Func<Sample, double[]> at)
        {
            var hiRanks = hi.Select(k => Percentiles(pop.Select(s => at(s)[k]).ToArray())).ToArray();
            var loRanks = lo.Select(k => Percentiles(pop.Select(s => at(s)[k]).ToArray())).ToArray();
            var n = 0;
            for (var i = 0; i < pop.Count; i++)
                if (hiRanks.All(r => r[i] >= 1 - quantile) && loRanks.All(r => r[i] <= quantile)) n++;
            return n;
        }
        return new ArchetypeShare(spec, c.Regimen.Label, pop.Count, Count(s => s.Entry), Count(s => s.Graduation));
    }

    /// <summary>中間順位の百分位（0〜1）＝（自分より小さい人数＋同じ値の人数の半分）÷人数。</summary>
    public static double[] Percentiles(double[] values)
    {
        var n = values.Length;
        var sorted = values.OrderBy(v => v).ToArray();
        var result = new double[n];
        for (var i = 0; i < n; i++)
        {
            var below = LowerBound(sorted, values[i]);
            var equal = UpperBound(sorted, values[i]) - below;
            result[i] = (below + 0.5 * equal) / n;
        }
        return result;
    }

    private static int LowerBound(double[] a, double v)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi) { var m = (lo + hi) / 2; if (a[m] < v) lo = m + 1; else hi = m; }
        return lo;
    }

    private static int UpperBound(double[] a, double v)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi) { var m = (lo + hi) / 2; if (a[m] <= v) lo = m + 1; else hi = m; }
        return lo;
    }

    /// <summary>台帳の並びでの添字。</summary>
    public static int Index(string id)
    {
        var def = AbilityCatalog.Get(id);
        for (var i = 0; i < AbilityCatalog.All.Count; i++)
            if (ReferenceEquals(AbilityCatalog.All[i], def)) return i;
        throw new InvalidOperationException(id);
    }

    /// <summary>投手寄り（<paramref name="pitcher"/>）または野手寄りの選手の、能力 <paramref name="id"/> の平均の伸び（卒業時 − 入学時）。</summary>
    public static double MeanGain(Cohort c, string id, bool pitcher)
    {
        var k = Index(id);
        var xs = c.Samples.Where(s => s.Pitcher == pitcher && !double.IsNaN(s.Entry[k]) && !double.IsNaN(s.Graduation[k]))
            .Select(s => s.Graduation[k] - s.Entry[k]).ToList();
        return xs.Count > 0 ? xs.Average() : double.NaN;
    }

    // ── 試合での強さ ──

    /// <summary>試合の強さの比較（1つの当て方）。基準チーム（全員50）と戦った1試合の得点・失点と、お任せ版の自分との直接対決。</summary>
    public sealed record Strength(string Regimen, int Games, double RunsFor, double RunsAgainst, double WinRate,
        int HeadToHeadGames, double HeadToHeadRunsFor, double HeadToHeadRunsAgainst, double HeadToHeadWinRate);

    /// <summary>
    /// 同じ学校（同じ新入生）を <paramref name="focus"/> と <paramref name="auto"/> で育てたチームを、それぞれ全員50の基準チームと
    /// <paramref name="gamesPerSchool"/> 試合ずつ戦わせ（同じ試合の乱数を両方に使う）、さらに直接対決させる。
    /// </summary>
    public static (Strength Auto, Strength Focus) CompareStrength(Cohort auto, Cohort focus, int gamesPerSchool, ulong seed,
        string? coefficientsPath = null)
    {
        if (auto.Teams is null || focus.Teams is null) throw new ArgumentException("チームを作って育てた結果が要る（buildTeams: true）");
        var ctx = GameSimulation.BuildContext(coefficientsPath) with { Weather = null };
        var brain = new StandardTacticsBrain(ctx.Tactics, ctx.Baserunning);
        var reference = AbilitySweep.UniformTeam("基準") with { Tactics = brain };
        var schools = auto.Teams.Count;
        var total = schools * gamesPerSchool;
        var root = new Xoshiro256Random(seed ^ 0x6A0F_5EED_0000UL);
        var forks = new IRandomSource[total];
        for (var i = 0; i < total; i++) forks[i] = root.Fork((ulong)i);

        // [0]=お任せ vs 基準, [1]=集中 vs 基準, [2]=集中 vs お任せ（直接対決）。各 (得点, 失点, 勝ち, 試合)
        var sums = new long[3, 4];
        Parallel.For(0, total, () => new long[3, 4], (g, _, local) =>
        {
            var s = g / gamesPerSchool;
            var a = auto.Teams[s] with { Tactics = brain };
            var f = focus.Teams[s] with { Tactics = brain };
            var away = g % 2 == 0;
            // 対 基準の2試合は同じ乱数の列（Fork(0) を2回＝同じ状態の写し）で回す＝育て方の差だけが残る。
            Add(local, 0, Play(a, reference, away, ctx, forks[g].Fork(0)));
            Add(local, 1, Play(f, reference, away, ctx, forks[g].Fork(0)));
            Add(local, 2, Play(f, a, away, ctx, forks[g].Fork(1)));
            return local;
        }, local =>
        {
            lock (sums)
                for (var x = 0; x < 3; x++)
                    for (var y = 0; y < 4; y++) sums[x, y] += local[x, y];
        });

        static (int For, int Against) Play(Team me, Team other, bool meAway, GameContext ctx, IRandomSource rng)
        {
            var r = meAway ? GameEngine.Play(me, other, ctx, rng) : GameEngine.Play(other, me, ctx, rng);
            return meAway ? (r.AwayRuns, r.HomeRuns) : (r.HomeRuns, r.AwayRuns);
        }

        static void Add(long[,] t, int row, (int For, int Against) r)
        {
            t[row, 0] += r.For;
            t[row, 1] += r.Against;
            t[row, 2] += r.For > r.Against ? 2 : r.For == r.Against ? 1 : 0;   // 引き分けは半分
            t[row, 3]++;
        }

        double Per(int row, int col) => sums[row, 3] > 0 ? (double)sums[row, col] / sums[row, 3] : double.NaN;
        double Win(int row) => sums[row, 3] > 0 ? sums[row, 2] / (2.0 * sums[row, 3]) : double.NaN;
        var h2h = (int)sums[2, 3];
        return (
            new Strength(auto.Regimen.Label, (int)sums[0, 3], Per(0, 0), Per(0, 1), Win(0),
                h2h, Per(2, 1), Per(2, 0), 1 - Win(2)),
            new Strength(focus.Regimen.Label, (int)sums[1, 3], Per(1, 0), Per(1, 1), Win(1),
                h2h, Per(2, 0), Per(2, 1), Win(2)));
    }

    // ── まとめて回す（CLI） ──

    public sealed record Options
    {
        public int Schools { get; init; } = 400;
        public int Years { get; init; } = 3;
        public ulong Seed { get; init; } = 42;
        /// <summary>強さの比較で1校あたり戦わせる試合数（基準チーム・直接対決それぞれ）。0 なら比べない。</summary>
        public int GamesPerSchool { get; init; } = 10;
        public string? CoefficientsPath { get; init; }
    }

    public sealed record Result(Options Options, GrowthShapeTargets Targets, IReadOnlyList<Cohort> Cohorts,
        IReadOnlyList<ArchetypeShare> Shares, (Strength Auto, Strength Focus)? StrengthComparison);

    /// <summary>見る当て方の一覧（お任せ・型ごとの集中育成・球速だけ・投げ込みだけ・変化球だけ・打撃系だけ・長所に集中。同じ Id は1つに）。</summary>
    public static IReadOnlyList<Regimen> Regimens(GrowthShapeTargets t)
    {
        var list = new List<Regimen>
        {
            Auto, Only(TrainingMenu.VelocityTraining), Only(TrainingMenu.Pitching), Only(TrainingMenu.BreakingBall), BattingOnly,
        };
        foreach (var a in t.Archetypes) list.Add(FromFocus(a.Focus));
        list.Add(Strengths);
        return list.GroupBy(r => r.Id).Select(g => g.First()).ToList();
    }

    public static SeasonContext BuildContext(string? coefficientsPath)
    {
        var ctx = new SeasonContext();
        if (coefficientsPath is null) return ctx;
        var b = CoefficientsLoader.LoadFromFile(coefficientsPath);
        return ctx with { Training = b.Training, Roster = b.Roster, Personalities = b.Personalities };
    }

    public static Result Run(Options o, GrowthShapeTargets targets)
    {
        var ctx = BuildContext(o.CoefficientsPath);
        var cohorts = new List<Cohort>();
        foreach (var r in Regimens(targets))
        {
            var teams = o.GamesPerSchool > 0 && (r.Id == Auto.Id || r.Id == Strengths.Id);
            cohorts.Add(Grow(r, o.Schools, o.Years, o.Seed, ctx, teams));
        }
        var auto = cohorts.First(c => c.Regimen.Id == Auto.Id);
        var shares = new List<ArchetypeShare>();
        foreach (var a in targets.Archetypes)
        {
            shares.Add(Share(auto, a, targets.Quantile));
            var focusId = FromFocus(a.Focus).Id;
            shares.Add(Share(cohorts.First(c => c.Regimen.Id == focusId), a, targets.Quantile));
        }
        (Strength, Strength)? strength = null;
        if (o.GamesPerSchool > 0)
            strength = CompareStrength(auto, cohorts.First(c => c.Regimen.Id == Strengths.Id), o.GamesPerSchool, o.Seed,
                o.CoefficientsPath);
        return new Result(o, targets, cohorts, shares, strength);
    }

    /// <summary>残る割合が基準を下回った型（お任せ・集中育成のどちらか）。</summary>
    public static IReadOnlyList<ArchetypeShare> Failures(IReadOnlyList<ArchetypeShare> shares, double minSurvival)
        => shares.Where(s => double.IsNaN(s.Survival) || s.Survival < minSurvival).ToList();

    // ── レポート ──

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    private static string Label(string id) => AbilityCatalog.Get(id).Label;

    private static string R(double v) => double.IsNaN(v) ? "—" : v.ToString("+0.00;-0.00;0.00", C);

    private static string Pct(double v) => double.IsNaN(v) ? "—" : (v * 100).ToString("0.0", C) + "%";

    public static string Report(Result r)
    {
        var sb = new StringBuilder();
        var o = r.Options;
        var auto = r.Cohorts.First(c => c.Regimen.Id == Auto.Id);
        var pitchers = auto.Samples.Count(s => s.Pitcher);
        sb.AppendLine("# 育成の形（設計書25 段階7・issue #2065）");
        sb.AppendLine();
        sb.AppendLine(C, $"- 学校 {o.Schools} 校 × 1年目の新入生を {o.Years} 年（seed {o.Seed}）。新入生 {auto.Samples.Count} 人（入学時に投手寄り {pitchers} 人・野手寄り {auto.Samples.Count - pitchers} 人）");
        sb.AppendLine("- 育成は SeasonEngine の週次育成（実ゲームと同じ式）。能力は台帳（AbilityCatalog）の全能力を、試合で使う形（ToPlayer・怪我/スランプの下げは外す・守備は一番得意な位置）で読む");
        sb.AppendLine(C, $"- 型の上位／下位＝母集団の中の上位／下位 {r.Targets.Quantile * 100:0}%。残る割合＝卒業時の割合 ÷ 入学時の割合（基準 {r.Targets.MinSurvival:0.0#} 以上）");
        sb.AppendLine("- 相関は全員（投手寄り・野手寄りを混ぜた）のピアソン相関。表示のみで赤にしない（2026-12-05 オーナー決定）");
        sb.AppendLine();

        // 1. 尖った型
        sb.AppendLine("## 1. 尖った型の割合");
        sb.AppendLine();
        sb.AppendLine("| 型 | 条件 | 母集団 | 育て方 | 入学時 | 卒業時 | 残る割合 | 判定 |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var s in r.Shares)
        {
            var cond = string.Join("・", s.Spec.High.Select(id => Label(id) + "↑").Concat(s.Spec.Low.Select(id => Label(id) + "↓")));
            var verdict = double.IsNaN(s.Survival) ? "—" : s.Survival >= r.Targets.MinSurvival ? "○" : "**×**";
            sb.AppendLine(C, $"| {s.Spec.Label} | {cond} | {(IsPitcherArchetype(s.Spec) ? "投手" : "野手")} {s.Population} | {s.Regimen} | {Pct(s.Entry)}（{s.EntryCount}） | {Pct(s.Graduation)}（{s.GraduationCount}） | {s.Survival:0.00} | {verdict} |");
        }
        sb.AppendLine();

        // 2. 強さの比較
        if (r.StrengthComparison is { } sc)
        {
            sb.AppendLine("## 2. 尖った育て方と丸い育て方の強さ");
            sb.AppendLine();
            sb.AppendLine("同じ学校（同じ新入生）を、お任せと「長所に集中」（入学時にいちばん高い能力を伸ばすメニュー1つだけ）で3学年とも育て、");
            sb.AppendLine("最後の年の部員全員から組んだチームを比べる。損かどうかの基準は決めていない（判断は監督）。");
            sb.AppendLine();
            sb.AppendLine("| 育て方 | 対 全員50（試合） | 得点 | 失点 | 勝率 | 直接対決（試合） | 得点 | 失点 | 勝率 |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
            foreach (var s in new[] { sc.Auto, sc.Focus })
                sb.AppendLine(C, $"| {s.Regimen} | {s.Games} | {s.RunsFor:0.00} | {s.RunsAgainst:0.00} | {s.WinRate:0.000} | {s.HeadToHeadGames} | {s.HeadToHeadRunsFor:0.00} | {s.HeadToHeadRunsAgainst:0.00} | {s.HeadToHeadWinRate:0.000} |");
            sb.AppendLine();
        }

        // 3. 相関（お任せ）
        var pairs = Pairs(auto);
        sb.AppendLine("## 3. 能力どうしの相関（お任せ）");
        sb.AppendLine();
        var hits = WatchHits(pairs, r.Targets.CorrelationWatch);
        sb.AppendLine(FormattableString.Invariant($"見張り（表示のみ）: 台帳に後から足した能力（baseline に無い Id）で、卒業時 |r| ≥ {r.Targets.CorrelationWatch.MaxAbsR:0.0#} または入学時より {r.Targets.CorrelationWatch.MaxRise:0.0#} 以上強まった組 — ")
                         + (hits.Count == 0 ? "なし" : string.Join("、", hits.Select(h => $"{h.A}×{h.B}（{R(h.Entry)}→{R(h.Graduation)}）"))));
        var newIds = AbilityCatalog.All.Select(a => a.Id).Where(id => !r.Targets.CorrelationWatch.Baseline.Contains(id)).ToList();
        sb.AppendLine();
        sb.AppendLine("後から足した能力（baseline に無い）: " + (newIds.Count == 0 ? "なし" : string.Join("、", newIds)));
        sb.AppendLine();
        AppendPairTable(sb, "### 卒業時 |r| の大きい順（上位30）",
            pairs.Where(p => !double.IsNaN(p.Graduation)).OrderByDescending(p => Math.Abs(p.Graduation)).Take(30));
        AppendPairTable(sb, "### 入学時より強まった順（上位15）",
            pairs.Where(p => !double.IsNaN(p.Rise)).OrderByDescending(p => p.Rise).Take(15));
        AppendPairTable(sb, "### 入学時より弱まった順（上位10）",
            pairs.Where(p => !double.IsNaN(p.Rise)).OrderBy(p => p.Rise).Take(10));

        // 4. 当て方ごとの相関の変化
        sb.AppendLine("## 4. 練習の当て方ごとの相関の変化（入学時より |r| が強まった上位5組）");
        sb.AppendLine();
        foreach (var c in r.Cohorts.Where(c => c.Regimen.Id != Auto.Id))
        {
            var top = Pairs(c).Where(p => !double.IsNaN(p.Rise)).OrderByDescending(p => p.Rise).Take(5);
            sb.AppendLine("- " + c.Regimen.Label + ": " + string.Join("、", top.Select(p => $"{Label(p.A)}×{Label(p.B)} {R(p.Entry)}→{R(p.Graduation)}")));
        }
        sb.AppendLine();

        // 5. メニュー→能力の写像
        sb.AppendLine("## 5. 当て方ごとの能力の伸び（卒業時 − 入学時の平均・投手は投手寄り、ほかは野手寄りの選手）");
        sb.AppendLine();
        sb.Append("| 能力 |");
        foreach (var c in r.Cohorts) sb.Append(' ').Append(c.Regimen.Label).Append(" |");
        sb.AppendLine();
        sb.Append("|---|");
        foreach (var _ in r.Cohorts) sb.Append("---|");
        sb.AppendLine();
        foreach (var a in AbilityCatalog.All)
        {
            var pitcher = a.Scope is AbilityScope.Pitchers or AbilityScope.Battery;
            sb.Append("| ").Append(a.Label).Append(pitcher ? "（投手）" : "").Append(" |");
            foreach (var c in r.Cohorts) sb.Append(' ').Append(MeanGain(c, a.Id, pitcher).ToString("+0.0;-0.0;0.0", C)).Append(" |");
            sb.AppendLine();
        }
        sb.AppendLine();

        // 6. 全表
        sb.AppendLine("## 6. 相関の全表（お任せ・上三角＝卒業時／下三角＝入学時）");
        sb.AppendLine();
        var ids = AbilityCatalog.All.Select(a => a.Id).ToArray();
        var entry = Correlation(auto.Samples.Select(s => s.Entry).ToList());
        var grad = Correlation(auto.Samples.Select(s => s.Graduation).ToList());
        sb.Append("| |");
        for (var j = 0; j < ids.Length; j++) sb.Append(' ').Append(j + 1).Append(" |");
        sb.AppendLine();
        sb.Append("|---|");
        for (var j = 0; j < ids.Length; j++) sb.Append("---|");
        sb.AppendLine();
        for (var i = 0; i < ids.Length; i++)
        {
            sb.Append(C, $"| {i + 1} {ids[i]} |");
            for (var j = 0; j < ids.Length; j++)
                sb.Append(' ').Append(i == j ? "·" : R(i < j ? grad[i, j] : entry[i, j])).Append(" |");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static void AppendPairTable(StringBuilder sb, string title, IEnumerable<PairCorrelation> rows)
    {
        sb.AppendLine(title);
        sb.AppendLine();
        sb.AppendLine("| 能力A | 能力B | 入学時 r | 卒業時 r | 差（|r|） |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var p in rows)
            sb.AppendLine(C, $"| {Label(p.A)} | {Label(p.B)} | {R(p.Entry)} | {R(p.Graduation)} | {R(p.Rise)} |");
        sb.AppendLine();
    }
}
