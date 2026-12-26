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

    /// <summary>
    /// 役割ごとのお任せ（比較用・issue #2085）: 入学時に投手寄りなら投手お任せ（<see cref="TrainingPreset.PitcherAuto"/>）、
    /// 野手寄りなら野手お任せ（<see cref="TrainingPreset.BatterAuto"/>）。役割はこのハーネスの中だけで LeansPitcher で決める
    /// （実ゲームは投手らしさで練習を変えない・issue #680）。
    /// </summary>
    public static readonly Regimen RoleAuto = new("role_auto", "役割ごとのお任せ", (p, _, _, c) => new TrainingPlan
    {
        Preset = PitcherRoleResolver.LeansPitcher(p, c) ? TrainingPreset.PitcherAuto : TrainingPreset.BatterAuto,
    });

    /// <summary>
    /// バランス型の土台（<see cref="TrainingPresets.BalancedBase"/>＝球速・変化球を足す前）に球速練習・変化球練習を足す当て方
    /// （比較用・issue #2085）。足す量は週の練習時間 300 分のときの分（<paramref name="velocityMinutes"/>・<paramref name="breakingMinutes"/>・
    /// 10 分刻み）で、施設で時間が増えたら同じ割合で増やす。土台は足した分だけ縮めて土台の重みで配る。
    /// 今のお任せ（球速20分・変化球10分）は <c>BalancedMix(20, 10)</c> と 300 分で同じ配分になる（テストが見張る）。
    /// </summary>
    public static Regimen BalancedMix(int velocityMinutes, int breakingMinutes)
    {
        var id = $"mix:{velocityMinutes}:{breakingMinutes}";
        var label = $"土台＋球速{velocityMinutes}分・変化球{breakingMinutes}分";
        return new Regimen(id, label, (p, _, budget, _) =>
        {
            int Scaled(int minutes) => (int)Math.Round(minutes * budget / 300.0 / TrainingPresets.StepMinutes) * TrainingPresets.StepMinutes;
            var vel = Scaled(velocityMinutes);
            var brk = Scaled(breakingMinutes);
            var allocations = TrainingPresets.ResolveTable(TrainingPresets.BalancedBase, budget - vel - brk, DefenseGroups.HomeMenu(p, null)).ToList();
            if (vel > 0) allocations.Add(new MenuAllocation(TrainingMenu.VelocityTraining, vel));
            if (brk > 0) allocations.Add(new MenuAllocation(TrainingMenu.BreakingBall, brk));
            return new TrainingPlan { Preset = TrainingPreset.Custom, Allocations = allocations };
        });
    }

    /// <summary>
    /// 週300分のときの配分をそのまま書いた当て方（比較用・issue #2085）。<paramref name="minutes"/> のメニュー名は
    /// <see cref="TrainingMenu"/> の名前か <c>Defense</c>（本人のふだんの守備練習）。施設で時間が変わったら同じ割合で増減する（10分刻み）。
    /// </summary>
    public static Regimen FixedPlan(string label, IReadOnlyList<(string Menu, int Minutes)> minutes)
    {
        var id = "plan:" + string.Join(",", minutes.Select(m => $"{m.Menu}={m.Minutes}"));
        foreach (var (menu, _) in minutes)
            if (menu != "Defense" && !Enum.TryParse<TrainingMenu>(menu, out _))
                throw new UsageException($"--plan のメニューが TrainingMenu に無い: {menu}");
        return new Regimen(id, label, (p, _, budget, _) =>
        {
            var allocations = minutes
                .Select(m => new MenuAllocation(
                    m.Menu == "Defense" ? DefenseGroups.HomeMenu(p, null) : Enum.Parse<TrainingMenu>(m.Menu),
                    (int)Math.Round(m.Minutes * budget / 300.0 / TrainingPresets.StepMinutes) * TrainingPresets.StepMinutes))
                .Where(a => a.Minutes > 0)
                .ToArray();
            return new TrainingPlan { Preset = TrainingPreset.Custom, Allocations = allocations };
        });
    }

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
    /// <paramref name="LevelGain"/> は練習で伸びる能力（<see cref="AbilityKind"/>・弾道を除く）の Lv の伸びの合計、
    /// <paramref name="CappedKinds"/> は卒業時に才能上限に届いた能力の数（尖った育て方が弱い原因の切り分け用）。
    /// </summary>
    public sealed record Sample(int School, bool Pitcher, double[] Entry, double[] Graduation, int LevelGain = 0, int CappedKinds = 0);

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
    /// <param name="liftCaps">才能上限を外して育てる（切り分けの試しだけ・新入生の上限を入学時に十分高くする）。</param>
    public static Cohort Grow(Regimen regimen, int schools, int years, ulong seed, SeasonContext? baseContext = null,
        bool buildTeams = false, bool liftCaps = false)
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
            var tracked = new List<(DevelopingPlayer P, bool Pitcher, double[] Entry, int LevelSum)>();
            var samples = new List<Sample>();
            var ctx = ctx0 with
            {
                YearStarted = (year, rollover) =>
                {
                    foreach (var p in rollover.Newcomers)
                    {
                        p.Plan = regimen.PlanFor(p, rollover.Newcomers, budget, ctx0.Roster);
                        if (liftCaps)
                            foreach (var k in AbilityKinds.All)
                                if (k != AbilityKind.LaunchTendency) p.SetCap(k, LiftedCap);
                        if (year == 1) tracked.Add((p, PitcherRoleResolver.LeansPitcher(p, ctx0.Roster), ReadAll(p), LevelSum(p)));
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
                    foreach (var (p, pitcher, entry, levelSum) in tracked)
                        samples.Add(new Sample(i, pitcher, entry, ReadAll(p), LevelSum(p) - levelSum, CappedKinds(p)));
                    if (teams is not null) teams[i] = RosterTeamBuilder.Build(roster.ToList(), $"学校{i}");
                },
            };
            SeasonEngine.Run(years, ctx, forks[i]);
            perSchool[i] = samples;
        });
        return new Cohort(regimen, perSchool.SelectMany(s => s).ToList(), teams);
    }

    /// <summary>才能上限を外す試しで置く上限（表示Lv。試合の形へ写すときは物差しの天井で頭打ちになる）。</summary>
    public const int LiftedCap = 999;

    /// <summary>練習で伸びる能力（弾道は型なので除く）の Lv の合計。</summary>
    private static int LevelSum(DevelopingPlayer p)
        => AbilityKinds.All.Where(k => k != AbilityKind.LaunchTendency).Sum(p.Level);

    /// <summary>才能上限に届いた能力（弾道を除く）の数。</summary>
    private static int CappedKinds(DevelopingPlayer p)
        => AbilityKinds.All.Count(k => k != AbilityKind.LaunchTendency && p.Level(k) >= p.Cap(k));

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
            // 隠し能力（設計書25 §2.7）: 定義表の値（持っていなければ平均の値）。
            if (typeName == nameof(HiddenTraits) && HiddenTraitCatalog.Find(prop) is { } hd) return p.Hidden.Get(hd);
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
    /// <param name="Judged">赤の判定に使う行か（集中育成＝yaml の focus だけ。お任せ・役割ごとのお任せは表示のみ・2026-12-05 オーナー決定）。</param>
    public sealed record ArchetypeShare(GrowthArchetypeSpec Spec, string Regimen, int Population, int EntryCount, int GraduationCount,
        bool Judged = false)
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
    public static ArchetypeShare Share(Cohort c, GrowthArchetypeSpec spec, double quantile, bool judged = false)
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
        return new ArchetypeShare(spec, c.Regimen.Label, pop.Count, Count(s => s.Entry), Count(s => s.Graduation), judged);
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

    /// <summary>試合の強さ（1つの当て方）。全員50の基準チームと戦った1試合の得点・失点・勝率と、基準の当て方（お任せ）の自分との直接対決。</summary>
    public sealed record Strength(string Regimen, int Games, double RunsFor, double RunsAgainst, double WinRate,
        int HeadToHeadGames, double HeadToHeadRunsFor, double HeadToHeadRunsAgainst, double HeadToHeadWinRate)
    {
        /// <summary>基準チームとの得失点差/試合。</summary>
        public double RunDiff => RunsFor - RunsAgainst;
    }

    /// <summary>
    /// 同じ学校（同じ新入生）を当て方ごとに育てたチームを、それぞれ全員50の基準チームと <paramref name="gamesPerSchool"/> 試合ずつ
    /// 戦わせる（同じ試合番号には同じ乱数＝当て方の差だけが残る）。<paramref name="others"/> は <paramref name="baseline"/> との直接対決もする。
    /// 先頭が <paramref name="baseline"/> の行（直接対決は NaN）。
    /// </summary>
    public static IReadOnlyList<Strength> CompareStrength(Cohort baseline, IReadOnlyList<Cohort> others, int gamesPerSchool, ulong seed,
        string? coefficientsPath = null)
    {
        var all = new[] { baseline }.Concat(others).ToList();
        if (all.Any(c => c.Teams is null)) throw new ArgumentException("チームを作って育てた結果が要る（buildTeams: true）");
        var ctx = GameSimulation.BuildContext(coefficientsPath) with { Weather = null };
        var brain = new StandardTacticsBrain(ctx.Tactics, ctx.Baserunning);
        var reference = AbilitySweep.UniformTeam("基準") with { Tactics = brain };
        var schools = baseline.Teams!.Count;
        var total = schools * gamesPerSchool;
        var root = new Xoshiro256Random(seed ^ 0x6A0F_5EED_0000UL);
        var forks = new IRandomSource[total];
        for (var i = 0; i < total; i++) forks[i] = root.Fork((ulong)i);

        // 行 k: [0..3]=対 基準の (得点, 失点, 勝ち×2, 試合)、[4..7]=対 お任せの直接対決
        var n = all.Count;
        var sums = new long[n, 8];
        Parallel.For(0, total, () => new long[n, 8], (g, _, local) =>
        {
            var s = g / gamesPerSchool;
            var away = g % 2 == 0;
            var b = baseline.Teams![s] with { Tactics = brain };
            for (var k = 0; k < n; k++)
            {
                var t = k == 0 ? b : all[k].Teams![s] with { Tactics = brain };
                Add(local, k, 0, Play(t, reference, away, ctx, forks[g].Fork(0)));
                if (k > 0) Add(local, k, 4, Play(t, b, away, ctx, forks[g].Fork((ulong)k)));
            }
            return local;
        }, local =>
        {
            lock (sums)
                for (var x = 0; x < n; x++)
                    for (var y = 0; y < 8; y++) sums[x, y] += local[x, y];
        });

        static (int For, int Against) Play(Team me, Team other, bool meAway, GameContext ctx, IRandomSource rng)
        {
            var r = meAway ? GameEngine.Play(me, other, ctx, rng) : GameEngine.Play(other, me, ctx, rng);
            return meAway ? (r.AwayRuns, r.HomeRuns) : (r.HomeRuns, r.AwayRuns);
        }

        static void Add(long[,] t, int row, int at, (int For, int Against) r)
        {
            t[row, at] += r.For;
            t[row, at + 1] += r.Against;
            t[row, at + 2] += r.For > r.Against ? 2 : r.For == r.Against ? 1 : 0;   // 引き分けは半分
            t[row, at + 3]++;
        }

        double Per(int row, int col, int at) => sums[row, at + 3] > 0 ? (double)sums[row, col] / sums[row, at + 3] : double.NaN;
        double Win(int row, int at) => sums[row, at + 3] > 0 ? sums[row, at + 2] / (2.0 * sums[row, at + 3]) : double.NaN;
        return all.Select((c, k) => new Strength(c.Regimen.Label, (int)sums[k, 3], Per(k, 0, 0), Per(k, 1, 0), Win(k, 0),
            (int)sums[k, 7], Per(k, 4, 4), Per(k, 5, 4), Win(k, 4))).ToList();
    }

    // ── 尖った育て方が弱い原因の切り分け（2026-12-05 オーナー決定 3） ──

    /// <summary>
    /// 必要exp を Lv によらず一定にした育成の係数（試すだけ・係数は変えない）。一定の値は今の曲線の
    /// <paramref name="referenceLevel"/>（物理Lv）での必要exp＝その Lv より下は今より遅く、上は今より速く伸びる。
    /// 同じ曲線を使う守備位置適性の伸びも一緒に一定になる。
    /// </summary>
    public static SeasonContext FlatExp(SeasonContext ctx, int referenceLevel = 50)
        => ctx with
        {
            Training = ctx.Training with { LevelUpBase = ctx.Training.RequiredExp(referenceLevel), LevelUpGrowth = 1.0 },
        };

    /// <summary>
    /// 能力1つの効きの曲線: 台帳の能力を掃引の5段（20/35/50/65/80・最速は110〜150km/h）にした均一チームと全員50のチームの得失点差/試合。
    /// <see cref="X"/> は <see cref="Read"/> と同じ単位（表示Lv・km/h）に直した段の値。
    /// </summary>
    public sealed record EffectCurve(AbilityDefinition Ability, double[] X, double[] RunDiff)
    {
        /// <summary>上半分（50→80）の傾き ÷ 下半分（20→50）の傾き。1 より小さいほど高いところで頭打ち。</summary>
        public double UpperToLower
        {
            get
            {
                var mid = X.Length / 2;
                var lower = (RunDiff[mid] - RunDiff[0]) / (X[mid] - X[0]);
                var upper = (RunDiff[^1] - RunDiff[mid]) / (X[^1] - X[mid]);
                return Math.Abs(lower) < 1e-9 ? double.NaN : upper / lower;
            }
        }

        /// <summary>値 x での得失点差。<paramref name="linear"/> なら両端を結ぶ直線（頭打ちが無いときの効き）、そうでなければ段をつなぐ折れ線。範囲の外は端の傾きで延ばす。</summary>
        public double At(double x, bool linear)
        {
            if (linear) return RunDiff[0] + (x - X[0]) * (RunDiff[^1] - RunDiff[0]) / (X[^1] - X[0]);
            var i = 0;
            while (i < X.Length - 2 && x > X[i + 1]) i++;
            return RunDiff[i] + (x - X[i]) * (RunDiff[i + 1] - RunDiff[i]) / (X[i + 1] - X[i]);
        }
    }

    /// <summary>台帳の能力の効きの曲線を測る（能力×指標の5段の表と同じ掃引・得失点差だけ）。</summary>
    public static IReadOnlyList<EffectCurve> MeasureCurves(IEnumerable<AbilityDefinition> abilities, int games, ulong seed,
        string? coefficientsPath = null)
    {
        var uniform = AbilitySweep.UniformTeam("自校");
        var opponent = AbilitySweep.UniformTeam("相手校");
        var list = new List<EffectCurve>();
        foreach (var a in abilities)
        {
            var cond = AbilitySweep.FromAbility(a);
            var levels = AbilitySweep.Levels(cond);
            var probe = a.Scope is AbilityScope.Pitchers or AbilityScope.Battery ? uniform.BattingOrder[8] : uniform.BattingOrder[0];
            var x = levels.Select(v => Read(a, a.Apply(probe, v))).ToArray();
            var rd = levels.Select(v =>
            {
                var cell = AbilitySweep.Measure(a.Id, a.Label, v, AbilitySweep.Mutate(uniform, a.Scope, p => a.Apply(p, v)), opponent,
                    games, seed, coefficientsPath);
                return cell.RunsFor - cell.RunsAgainst;
            }).ToArray();
            list.Add(new EffectCurve(a, x, rd));
        }
        return list;
    }

    /// <summary>
    /// 伸びから見込む得失点差: 役割ごと（野手寄り＝全員の能力、投手寄り＝投手の能力）に、選手1人の伸びを「チーム全員（投手なら投手全員）が
    /// この伸び」とみなした得失点差の平均を足したもの（チームの強さの目安。単位は点/試合）。
    /// </summary>
    public static double PredictedGain(Cohort c, IReadOnlyList<EffectCurve> curves, bool linear)
    {
        double Role(bool pitcher)
        {
            var mine = curves.Where(k => (k.Ability.Scope is AbilityScope.Pitchers or AbilityScope.Battery) == pitcher
                                         && (pitcher || k.Ability.Scope == AbilityScope.AllPlayers)).ToList();
            var xs = c.Samples.Where(s => s.Pitcher == pitcher).Select(s => mine.Sum(k =>
            {
                var i = Index(k.Ability.Id);
                var e = s.Entry[i];
                var g = s.Graduation[i];
                return double.IsNaN(e) || double.IsNaN(g) ? 0 : k.At(g, linear) - k.At(e, linear);
            })).ToList();
            return xs.Count > 0 ? xs.Average() : 0;
        }
        return Role(false) + Role(true);
    }

    /// <summary>切り分けの1行（1つの当て方・必要expの曲線ごと）。</summary>
    public sealed record DiagnosisRow(string Regimen, string Variant, double LevelGainFielder, double LevelGainPitcher,
        double CappedFielder, double CappedPitcher, double PredictedLinear, double PredictedCurve, Strength Strength);

    /// <summary>
    /// 切り分けの結果。<see cref="Rows"/> は 今のままと試し（必要exp一定は <c>FlatExpReferenceLevels</c> の数だけ・才能上限なし・その組み合わせ）ごとに、
    /// お任せ・長所に集中の2行ずつ（既定で10行）。並びは 今のまま／必要exp一定（Lv50）／必要exp一定（Lv35）／才能上限なし／必要exp一定（Lv35）＋才能上限なし。
    /// <list type="bullet">
    /// <item>① 必要expの増え方の寄与 ≈ 実測の差（お任せ−集中の得失点差）− 必要expを一定にしたときの実測の差</item>
    /// <item>② 効きの頭打ちの寄与 ≈ 折れ線で見込んだ差 − 直線で見込んだ差（今の必要exp）</item>
    /// <item>③ 才能上限（集中すると上限に届いて exp が無駄になる）の寄与 ≈ 実測の差 − 才能上限を外したときの実測の差</item>
    /// </list>
    /// </summary>
    public sealed record Diagnosis(IReadOnlyList<EffectCurve> Curves, IReadOnlyList<DiagnosisRow> Rows)
    {
        /// <summary>試しの数（今の曲線を含む）。行は試しごとに お任せ・集中 の2行。</summary>
        public int Variants => Rows.Count / 2;
        /// <summary>試し <paramref name="variant"/> での実測の差（お任せ − 集中の得失点差）。</summary>
        public double Gap(int variant) => Rows[variant * 2].Strength.RunDiff - Rows[variant * 2 + 1].Strength.RunDiff;
        public double ActualGap => Gap(0);
        public double PredictedGapLinear => Rows[0].PredictedLinear - Rows[1].PredictedLinear;
        public double PredictedGapCurve => Rows[0].PredictedCurve - Rows[1].PredictedCurve;
        public double SaturationShare => PredictedGapCurve - PredictedGapLinear;
        /// <summary>頭打ちが無いときの実測の差の見込み（実測の差 × 直線の見込みの差 ÷ 折れ線の見込みの差）。</summary>
        public double ActualGapWithoutSaturation => ActualGap * PredictedGapLinear / PredictedGapCurve;
    }

    private static DiagnosisRow DiagRow(Cohort c, string variant, IReadOnlyList<EffectCurve> curves, Strength strength)
    {
        double Mean(bool pitcher, Func<Sample, double> f)
        {
            var xs = c.Samples.Where(s => s.Pitcher == pitcher).Select(f).ToList();
            return xs.Count > 0 ? xs.Average() : double.NaN;
        }
        return new DiagnosisRow(c.Regimen.Label, variant, Mean(false, s => s.LevelGain), Mean(true, s => s.LevelGain),
            Mean(false, s => s.CappedKinds), Mean(true, s => s.CappedKinds),
            PredictedGain(c, curves, linear: true), PredictedGain(c, curves, linear: false), strength);
    }

    // ── 型の判定（Heavy）: 集中育成だけ・複数シードの平均 ──

    /// <summary>型1つの、集中育成で育てたときの残る割合（シードごと）とその平均。</summary>
    public sealed record SeedAverage(GrowthArchetypeSpec Spec, string Regimen, IReadOnlyList<ArchetypeShare> PerSeed)
    {
        public double Survival => PerSeed.Average(s => s.Survival);
    }

    /// <summary>
    /// 各型を yaml の focus で育て、残る割合をシードごとに数えて平均する（Heavy の判定・2026-12-05 オーナー決定＝2000校×2シードの平均）。
    /// 同じ focus の型は1回の育成を使い回す。
    /// </summary>
    public static IReadOnlyList<SeedAverage> FocusSurvival(GrowthShapeTargets t, int schools, IReadOnlyList<ulong> seeds,
        int years = 3, SeasonContext? ctx = null)
    {
        var grown = new Dictionary<(string, ulong), Cohort>();
        Cohort Get(Regimen r, ulong seed)
        {
            if (!grown.TryGetValue((r.Id, seed), out var c)) grown[(r.Id, seed)] = c = Grow(r, schools, years, seed, ctx);
            return c;
        }
        return t.Archetypes.Select(a =>
        {
            var r = FromFocus(a.Focus);
            return new SeedAverage(a, r.Label, seeds.Select(seed => Share(Get(r, seed), a, t.Quantile, judged: true)).ToList());
        }).ToList();
    }

    // ── 長所に集中とお任せの強さの差（Heavy・issue #2086） ──

    /// <summary>1シードぶんの、お任せと長所に集中の強さ（全員50の基準チームとの対戦）。</summary>
    public sealed record FocusVsAutoSeed(ulong Seed, Strength Auto, Strength Focus)
    {
        /// <summary>勝率差（集中 − お任せ）。</summary>
        public double WinGap => Focus.WinRate - Auto.WinRate;
    }

    /// <summary>
    /// お任せと長所に集中で同じ学校（同じ新入生）を育て、全員50の基準チームと戦わせた勝率をシードごとに出す（issue #2086・目標は
    /// yaml の <c>growth_shape.focus_vs_auto</c>）。<see cref="Run"/> の強さの比較と同じ物差し。
    /// </summary>
    public static IReadOnlyList<FocusVsAutoSeed> FocusVsAuto(FocusVsAutoTarget t, int years = 3, SeasonContext? ctx = null)
        => t.Seeds.Select(seed =>
        {
            var auto = Grow(Auto, t.Schools, years, seed, ctx, buildTeams: true);
            var focus = Grow(Strengths, t.Schools, years, seed, ctx, buildTeams: true);
            var st = CompareStrength(auto, new[] { focus }, t.GamesPerSchool, seed);
            return new FocusVsAutoSeed(seed, st[0], st[1]);
        }).ToList();

    // ── まとめて回す（CLI） ──

    public sealed record Options
    {
        public int Schools { get; init; } = 400;
        public int Years { get; init; } = 3;
        public ulong Seed { get; init; } = 42;
        /// <summary>強さの比較で1校あたり戦わせる試合数（基準チーム・直接対決それぞれ）。0 なら比べない。</summary>
        public int GamesPerSchool { get; init; } = 10;
        /// <summary>原因の切り分けで効きの曲線を測る試合数（1段あたり）。0 なら切り分けない（強さの比較も要る）。</summary>
        public int DiagnoseGames { get; init; } = 400;
        /// <summary>必要expを一定にする試しの基準の物理Lv（その Lv の今の必要expで一定にする）。</summary>
        public IReadOnlyList<int> FlatExpReferenceLevels { get; init; } = new[] { 50, 35 };
        /// <summary>Heavy と同じ判定（集中育成の残る割合の複数シード平均）をレポートに出すときの学校数。0 なら出さない。</summary>
        public int JudgeSchools { get; init; }
        public IReadOnlyList<ulong> JudgeSeeds { get; init; } = new[] { 42UL, 7UL };
        public string? CoefficientsPath { get; init; }
        /// <summary>バランス型に球速・変化球を足す量の候補（週300分のときの分・issue #2085）。強さの比較にも入れる。</summary>
        public IReadOnlyList<(int Velocity, int Breaking)> Mixes { get; init; } = Array.Empty<(int, int)>();
        /// <summary>週300分のときの配分を書いた比べる当て方（<see cref="FixedPlan"/>・issue #2085）。強さの比較にも入れる。</summary>
        public IReadOnlyList<(string Label, IReadOnlyList<(string Menu, int Minutes)> Minutes)> Plans { get; init; }
            = Array.Empty<(string, IReadOnlyList<(string, int)>)>();
    }

    public sealed record Result(Options Options, GrowthShapeTargets Targets, IReadOnlyList<Cohort> Cohorts,
        IReadOnlyList<ArchetypeShare> Shares, IReadOnlyList<Strength>? StrengthComparison, Diagnosis? Diagnosis = null,
        IReadOnlyList<SeedAverage>? Judged = null);

    /// <summary>見る当て方の一覧（お任せ・役割ごとのお任せ・球速だけ・投げ込みだけ・変化球だけ・打撃系だけ・型ごとの集中育成・長所に集中。同じ Id は1つに）。</summary>
    public static IReadOnlyList<Regimen> Regimens(GrowthShapeTargets t)
    {
        var list = new List<Regimen>
        {
            Auto, RoleAuto, Only(TrainingMenu.VelocityTraining), Only(TrainingMenu.Pitching), Only(TrainingMenu.BreakingBall), BattingOnly,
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
        var mixes = o.Mixes.Select(m => BalancedMix(m.Velocity, m.Breaking))
            .Concat(o.Plans.Select(p => FixedPlan(p.Label, p.Minutes))).ToList();
        var withTeams = new[] { Auto.Id, RoleAuto.Id, Strengths.Id }.Concat(mixes.Select(m => m.Id)).ToArray();
        foreach (var r in Regimens(targets).Concat(mixes))
            cohorts.Add(Grow(r, o.Schools, o.Years, o.Seed, ctx, o.GamesPerSchool > 0 && withTeams.Contains(r.Id)));
        Cohort Of(string id) => cohorts.First(c => c.Regimen.Id == id);
        var auto = Of(Auto.Id);
        var shares = new List<ArchetypeShare>();
        foreach (var a in targets.Archetypes)
        {
            shares.Add(Share(auto, a, targets.Quantile));
            shares.Add(Share(Of(RoleAuto.Id), a, targets.Quantile));
            foreach (var m in mixes) shares.Add(Share(Of(m.Id), a, targets.Quantile));
            shares.Add(Share(Of(FromFocus(a.Focus).Id), a, targets.Quantile, judged: true));
        }
        var judged = o.JudgeSchools > 0 ? FocusSurvival(targets, o.JudgeSchools, o.JudgeSeeds, o.Years, ctx) : null;
        if (o.GamesPerSchool <= 0) return new Result(o, targets, cohorts, shares, null, null, judged);

        var strength = CompareStrength(auto, new[] { Of(RoleAuto.Id), Of(Strengths.Id) }.Concat(mixes.Select(m => Of(m.Id))).ToList(),
            o.GamesPerSchool, o.Seed, o.CoefficientsPath);
        Diagnosis? diagnosis = null;
        if (o.DiagnoseGames > 0)
        {
            // 試し: ① 必要expを一定（基準の Lv ごと）③ 才能上限なし。どれも同じ新入生を育て直す。
            var trials = o.FlatExpReferenceLevels
                .Select(lv => (Name: $"必要exp一定（Lv{lv}の値）", Ctx: FlatExp(ctx, lv), LiftCaps: false))
                .Append((Name: "才能上限なし", Ctx: ctx, LiftCaps: true))
                .Append((Name: $"必要exp一定（Lv{o.FlatExpReferenceLevels[^1]}の値）＋才能上限なし", Ctx: FlatExp(ctx, o.FlatExpReferenceLevels[^1]), LiftCaps: true))
                .ToList();
            var trialCohorts = trials.Select(t => (t.Name,
                Auto: Grow(Auto, o.Schools, o.Years, o.Seed, t.Ctx, buildTeams: true, liftCaps: t.LiftCaps),
                Focus: Grow(Strengths, o.Schools, o.Years, o.Seed, t.Ctx, buildTeams: true, liftCaps: t.LiftCaps))).ToList();
            // 曲線を測るのは、どれかの当て方で平均1以上伸びる能力だけ（伸びない能力は差に効かない）。
            var compared = new[] { auto, Of(Strengths.Id) }.Concat(trialCohorts.SelectMany(t => new[] { t.Auto, t.Focus })).ToList();
            var grown = AbilityCatalog.All.Where(a =>
            {
                var pitcher = a.Scope is AbilityScope.Pitchers or AbilityScope.Battery;
                return compared.Any(c => Math.Abs(MeanGain(c, a.Id, pitcher)) >= 1.0);
            }).ToList();
            var curves = MeasureCurves(grown, o.DiagnoseGames, o.Seed, o.CoefficientsPath);
            var rows = new List<DiagnosisRow>
            {
                DiagRow(auto, "今のまま", curves, strength[0]),
                DiagRow(Of(Strengths.Id), "今のまま", curves, strength[2]),
            };
            foreach (var t in trialCohorts)
            {
                var st = CompareStrength(t.Auto, new[] { t.Focus }, o.GamesPerSchool, o.Seed, o.CoefficientsPath);
                rows.Add(DiagRow(t.Auto, t.Name, curves, st[0]));
                rows.Add(DiagRow(t.Focus, t.Name, curves, st[1]));
            }
            diagnosis = new Diagnosis(curves, rows);
        }
        return new Result(o, targets, cohorts, shares, strength, diagnosis, judged);
    }

    /// <summary>残る割合が基準を満たすか。計算できない値（入学時の該当者0人＝NaN）は不合格（画面・レポート・Heavy が全部これを通す・issue #2997）。</summary>
    public static bool Passes(double survival, double minSurvival) => !double.IsNaN(survival) && survival >= minSurvival;

    /// <summary>不合格の理由。残る割合が計算できない（入学時の該当者0人）ときだけ理由を返す。</summary>
    public static string NoteIfUncomputable(double survival) => double.IsNaN(survival) ? "（入学時の該当者0人）" : "";

    /// <summary>判定の行（集中育成）のうち、残る割合が基準を下回った型。お任せ・役割ごとのお任せの行は表示のみなので見ない。</summary>
    public static IReadOnlyList<ArchetypeShare> Failures(IReadOnlyList<ArchetypeShare> shares, double minSurvival)
        => shares.Where(s => s.Judged && !Passes(s.Survival, minSurvival)).ToList();

    // ── レポート ──

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    private static string Label(string id) => AbilityCatalog.Get(id).Label;

    private static string R(double v) => double.IsNaN(v) ? "—" : v.ToString("+0.00;-0.00;0.00", C);

    private static string Pct(double v) => double.IsNaN(v) ? "—" : (v * 100).ToString("0.0", C) + "%";

    private static string Num(double v, string f = "0.00") => double.IsNaN(v) ? "—" : v.ToString(f, C);

    public static string Report(Result r)
    {
        var sb = new StringBuilder();
        var o = r.Options;
        var auto = r.Cohorts.First(c => c.Regimen.Id == Auto.Id);
        var pitchers = auto.Samples.Count(s => s.Pitcher);
        sb.AppendLine("# 育成の形（設計書25 段階7・issue #2065）");
        sb.AppendLine();
        sb.AppendLine(C, $"- 係数: {o.CoefficientsPath ?? "C#既定"}");
        sb.AppendLine(C, $"- 学校 {o.Schools} 校 × 1年目の新入生を {o.Years} 年（seed {o.Seed}）。新入生 {auto.Samples.Count} 人（入学時に投手寄り {pitchers} 人・野手寄り {auto.Samples.Count - pitchers} 人）");
        sb.AppendLine("- 育成は SeasonEngine の週次育成（実ゲームと同じ式）。能力は台帳（AbilityCatalog）の全能力を、試合で使う形（ToPlayer・怪我/スランプの下げは外す・守備は一番得意な位置）で読む");
        sb.AppendLine(C, $"- 型の上位／下位＝母集団の中の上位／下位 {r.Targets.Quantile * 100:0}%。残る割合＝卒業時の割合 ÷ 入学時の割合。赤の判定は集中育成の行だけ（基準 {r.Targets.MinSurvival:0.0#} 以上・Heavy は 2000校×2シードの平均）。お任せ・役割ごとのお任せは表示のみ");
        sb.AppendLine("- 役割ごとのお任せ＝投手寄りは投手お任せ・野手寄りは野手お任せ（比較用・#2085）");
        if (o.Plans.Count > 0)
            sb.AppendLine("- 配分の名前の行（--plan）＝週300分のときの配分をそのまま書いた当て方（#2085）: "
                          + string.Join("／", o.Plans.Select(p => p.Label + "＝" + string.Join("・", p.Minutes.Select(m => $"{m.Menu} {m.Minutes}")))));
        if (o.Mixes.Count > 0)
            sb.AppendLine("- 土台＋球速N分・変化球M分＝バランス型の土台（球速・変化球を足す前）に週300分あたりの分を足した当て方（--mix・#2085）。今のお任せは 土台＋球速20分・変化球10分");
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
            var verdict = !s.Judged ? "表示のみ" : Passes(s.Survival, r.Targets.MinSurvival) ? "○" : "**×**" + NoteIfUncomputable(s.Survival);
            sb.AppendLine(C, $"| {s.Spec.Label} | {cond} | {(IsPitcherArchetype(s.Spec) ? "投手" : "野手")} {s.Population} | {s.Regimen} | {Pct(s.Entry)}（{s.EntryCount}） | {Pct(s.Graduation)}（{s.GraduationCount}） | {Num(s.Survival)} | {verdict} |");
        }
        sb.AppendLine();
        if (r.Judged is { } judged)
        {
            sb.AppendLine(C, $"Heavy と同じ判定（集中育成・{r.Options.JudgeSchools}校 × seed {string.Join("・", r.Options.JudgeSeeds)} の平均）:");
            sb.AppendLine();
            sb.AppendLine("| 型 | 育て方 | シードごと（入学時→卒業時＝残る割合） | 平均 | 判定 |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var j in judged)
                sb.AppendLine(C, $"| {j.Spec.Label} | {j.Regimen} | {string.Join("／", j.PerSeed.Select(s => $"{Pct(s.Entry)}→{Pct(s.Graduation)}＝{Num(s.Survival)}"))} | {Num(j.Survival)} | {(Passes(j.Survival, r.Targets.MinSurvival) ? "○" : "**×**" + NoteIfUncomputable(j.Survival))} |");
            sb.AppendLine();
        }

        // 2. 強さの比較
        if (r.StrengthComparison is { } sc)
        {
            sb.AppendLine("## 2. 尖った育て方と丸い育て方の強さ");
            sb.AppendLine();
            sb.AppendLine("同じ学校（同じ新入生）を当て方ごとに3学年とも育て、最後の年の部員全員から組んだチームを比べる。");
            sb.AppendLine("長所に集中＝入学時に同期の同じ役割の中でいちばん順位の高い能力を伸ばすメニュー1つだけ。損かどうかの基準は決めていない（判断は監督）。");
            sb.AppendLine();
            AppendStrengthTable(sb, sc);
        }

        if (r.Diagnosis is { } d) AppendDiagnosis(sb, d);

        // 4. 相関（お任せ）
        var pairs = Pairs(auto);
        sb.AppendLine("## 4. 能力どうしの相関（お任せ）");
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

        // 5. 当て方ごとの相関の変化
        sb.AppendLine("## 5. 練習の当て方ごとの相関の変化（入学時より |r| が強まった上位5組）");
        sb.AppendLine();
        foreach (var c in r.Cohorts.Where(c => c.Regimen.Id != Auto.Id))
        {
            var top = Pairs(c).Where(p => !double.IsNaN(p.Rise)).OrderByDescending(p => p.Rise).Take(5);
            sb.AppendLine("- " + c.Regimen.Label + ": " + string.Join("、", top.Select(p => $"{Label(p.A)}×{Label(p.B)} {R(p.Entry)}→{R(p.Graduation)}")));
        }
        sb.AppendLine();

        // 6. メニュー→能力の写像
        sb.AppendLine("## 6. 当て方ごとの能力の伸び（卒業時 − 入学時の平均・投手は投手寄り、ほかは野手寄りの選手）");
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

        // 7. 全表
        sb.AppendLine("## 7. 相関の全表（お任せ・上三角＝卒業時／下三角＝入学時）");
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

    private static void AppendStrengthTable(StringBuilder sb, IReadOnlyList<Strength> rows)
    {
        sb.AppendLine("| 育て方 | 対 全員50（試合） | 得点 | 失点 | 得失点差 | 勝率 | 対 お任せ（試合） | 得点 | 失点 | 勝率 |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|");
        foreach (var s in rows)
        {
            var h2h = s.HeadToHeadGames > 0
                ? FormattableString.Invariant($"{s.HeadToHeadGames} | {s.HeadToHeadRunsFor:0.00} | {s.HeadToHeadRunsAgainst:0.00} | {s.HeadToHeadWinRate:0.000}")
                : "— | — | — | —";
            sb.AppendLine(C, $"| {s.Regimen} | {s.Games} | {s.RunsFor:0.00} | {s.RunsAgainst:0.00} | {s.RunDiff:+0.00;-0.00} | {s.WinRate:0.000} | {h2h} |");
        }
        sb.AppendLine();
    }

    private static void AppendDiagnosis(StringBuilder sb, Diagnosis d)
    {
        sb.AppendLine("## 3. 尖った育て方が弱い原因の切り分け（お任せ vs 長所に集中）");
        sb.AppendLine();
        sb.AppendLine("候補は ① 必要exp が Lv とともに増える（100×1.04^Lv）ので集中は割高 ② 能力の効きが高いところで頭打ち（#1988）。切り分けの途中で ③ 才能上限（集中すると上限に届き、その後の exp が無駄になる）も見つかったので一緒に測る。係数は変えていない（試しはこのハーネスの中だけ）。");
        sb.AppendLine("- ① 必要exp を Lv によらず一定（今の曲線の、ある物理Lv での値）にして同じ新入生を育て直す（守備位置適性も同じ曲線なので一緒に一定になる）");
        sb.AppendLine("- ② 能力×指標の5段の表と同じ掃引で能力ごとの効きの曲線（均一チームの得失点差）を測り、選手の伸びを「折れ線（頭打ち込み）」と「両端を結ぶ直線（頭打ちなし）」で得失点差に直して比べる（見込みの単位は「チーム全員（投手は投手全員）がこの伸び」の得失点差/試合）");
        sb.AppendLine("- ③ 新入生の才能上限を外して同じ新入生を育て直す");
        sb.AppendLine();
        sb.AppendLine("| 育て方 | 試し | Lv の伸びの合計（野手／投手） | 才能上限に届いた能力の数（野手／投手） | 見込み（直線） | 見込み（折れ線） | 実測の得失点差（対 全員50） |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var row in d.Rows)
            sb.AppendLine(C, $"| {row.Regimen} | {row.Variant} | {row.LevelGainFielder:0.0}／{row.LevelGainPitcher:0.0} | {row.CappedFielder:0.00}／{row.CappedPitcher:0.00} | {row.PredictedLinear:+0.00;-0.00} | {row.PredictedCurve:+0.00;-0.00} | {row.Strength.RunDiff:+0.00;-0.00} |");
        sb.AppendLine();
        string Share(double part, double whole) => Num(part / whole * 100, "0") + "%";
        sb.AppendLine("| 項目 | 実測の差（お任せ − 集中の得失点差/試合） | 今のままとの差（寄与） |");
        sb.AppendLine("|---|---|---|");
        sb.AppendLine(C, $"| 今のまま | {d.ActualGap:+0.00;-0.00} | — |");
        for (var v = 1; v < d.Variants; v++)
            sb.AppendLine(C, $"| {d.Rows[v * 2].Variant} | {d.Gap(v):+0.00;-0.00} | {d.ActualGap - d.Gap(v):+0.00;-0.00}（{Share(d.ActualGap - d.Gap(v), d.ActualGap)}） |");
        sb.AppendLine(C, $"| ② 効きの頭打ちなし（見込みの比で換算） | {d.ActualGapWithoutSaturation:+0.00;-0.00} | {d.ActualGap - d.ActualGapWithoutSaturation:+0.00;-0.00}（{Share(d.ActualGap - d.ActualGapWithoutSaturation, d.ActualGap)}）。見込みの差 直線 {d.PredictedGapLinear:+0.00;-0.00}／折れ線 {d.PredictedGapCurve:+0.00;-0.00} |");
        sb.AppendLine();
        sb.AppendLine("①〜③は重なり合う（①を直すと集中した能力が上限に早く届く、など）ので、足して100%にはならない。");
        sb.AppendLine();
        sb.AppendLine("効きの曲線（均一チームの得失点差/試合。上÷下＝50→80 の傾き ÷ 20→50 の傾き。1 より小さいほど高いところで頭打ち）:");
        sb.AppendLine();
        sb.AppendLine("| 能力 | 段（読む単位） | 得失点差 | 上÷下 |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var k in d.Curves)
            sb.AppendLine(C, $"| {k.Ability.Label} | {string.Join(" / ", k.X.Select(x => x.ToString("0", C)))} | {string.Join(" / ", k.RunDiff.Select(v => v.ToString("+0.00;-0.00;0.00", C)))} | {Num(k.UpperToLower)} |");
        sb.AppendLine();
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
