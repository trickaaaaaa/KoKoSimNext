using System.Globalization;
using System.Text;
using KokoSim.Config;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Balance;

/// <summary>
/// 能力の組み合わせの掃引（設計書25 段階5）。2つの能力を 20/80 の四隅で測り、**片方の能力の 20→80 の向きが、もう片方が
/// 20 でも 80 でも変わらないこと**を見張る（頭打ち・二重に効く・相手が強いと向きが変わる、は1つずつ振る掃引では見えない）。
/// 効きの縮み方（相方が高いときの効き÷低いときの効き）はレポートに出すだけで判定しない。
///
/// <para>組は data/balance-targets.yaml の <c>ability_sensitivity.pairs</c>。<c>opponent:</c> を付けた能力は、能力を変えたチームの
/// 相手側（全員50のチーム）に当てる（例: 相手投手の最速）。向きの期待は <c>abilities.&lt;id&gt;</c> の offense／defense（得点）と
/// metrics（指標）をそのまま使う。相手側の能力は、能力を持つチームの得点＝こちらの失点（攻撃）／得点（守備）に読み替える。
/// 指標は能力を変えたチームのものなので、相手側の能力では見ない。</para>
/// </summary>
public static class AbilityPairSweep
{
    /// <summary>組の片側の能力（台帳の1行＋どちらのチームに当てるか）。</summary>
    public sealed record Side(AbilityDefinition Ability, bool Opponent)
    {
        public string Key => (Opponent ? AbilityPairSpec.OpponentPrefix : "") + Ability.Id;
        public string Label => (Opponent ? "相手の" : "") + Ability.Label;
    }

    /// <summary>四隅の実測（<c>At(aHigh, bHigh)</c>）。</summary>
    public sealed record PairResult(AbilityPairSpec Spec, Side A, Side B,
        AbilitySweep.Cell LL, AbilitySweep.Cell LH, AbilitySweep.Cell HL, AbilitySweep.Cell HH)
    {
        public AbilitySweep.Cell At(bool aHigh, bool bHigh) => (aHigh, bHigh) switch
        {
            (false, false) => LL, (false, true) => LH, (true, false) => HL, _ => HH,
        };
    }

    public sealed record Result(int Games, ulong Seed, IReadOnlyList<PairResult> Pairs);

    /// <summary>
    /// 組の1辺を台帳から引く。知らない Id・<c>opponent:</c> を両辺に付けた組は例外（書き間違いを黙って通さない）。
    /// 台帳に無い Id は特殊能力の有無（<see cref="AbilitySweep.Skills"/> の Id。低=なし／高=あり）として引く
    /// （隠し能力と特殊能力の重なりを見る組・#2045 の打球方向のくせ×つなぎの打撃）。下ごしらえの要る特殊能力は組にできない。
    /// </summary>
    public static (Side A, Side B) Resolve(AbilityPairSpec spec)
    {
        static Side One(string key)
        {
            var opponent = key.StartsWith(AbilityPairSpec.OpponentPrefix, StringComparison.Ordinal);
            var id = opponent ? key[AbilityPairSpec.OpponentPrefix.Length..] : key;
            var def = AbilityCatalog.All.FirstOrDefault(a => a.Id == id) ?? SkillSide(id)
                ?? throw new UsageException($"pairs: 能力の台帳に無い Id: {key}（使える Id: {string.Join(", ", AbilityCatalog.All.Select(a => a.Id))}・特殊能力 {string.Join(", ", AbilitySweep.Skills.Select(s => s.Condition.Id))}）");
            return new Side(def, opponent);
        }
        var a = One(spec.A);
        var b = One(spec.B);
        if (a.Key == b.Key) throw new UsageException($"pairs: 同じ能力どうしの組: {spec.Key}");
        if (a.Opponent && b.Opponent) throw new UsageException($"pairs: 両方が相手側の組（能力を変えたチームが無い）: {spec.Key}");
        return (a, b);
    }

    /// <summary>特殊能力の有無の条件を組の1辺にする（台帳の行の形に写す）。無い Id は null。下ごしらえの要るものは例外。</summary>
    private static AbilityDefinition? SkillSide(string id)
    {
        var c = AbilitySweep.Skills.Select(s => s.Condition).FirstOrDefault(c => c.Id == id);
        if (c is null) return null;
        if (c.Prelude is not null || c.OpponentPrelude is not null || c.TeamPrelude is not null)
            throw new UsageException($"pairs: 下ごしらえの要る特殊能力は組にできない: {id}");
        return new AbilityDefinition(c.Id, c.Label, AbilityVisibility.Shown, c.Scope, AbilityEntry.None,
            c.Low, c.High, c.Unit, c.Apply, Array.Empty<string>(), c.Low, c.High);
    }

    /// <summary>能力を2つ当てたチームの組（能力を変えたチーム・相手）。値は台帳の物差し（Lv か km/h）。</summary>
    public static (Team Focus, Team Opponent) BuildTeams(Side a, double valueA, Side b, double valueB)
    {
        var focus = AbilitySweep.UniformTeam("自校");
        var opponent = AbilitySweep.UniformTeam("相手校");
        foreach (var (side, v) in new[] { (a, valueA), (b, valueB) })
        {
            var def = side.Ability;
            if (side.Opponent) opponent = AbilitySweep.Mutate(opponent, def.Scope, p => def.Apply(p, v));
            else focus = AbilitySweep.Mutate(focus, def.Scope, p => def.Apply(p, v));
        }
        return (focus, opponent);
    }

    /// <summary>
    /// 四隅を測る。<paramref name="only"/> を渡すと、その Id の能力を含む組だけ（<c>opponent:</c> は外して比べる）。
    /// 四隅のシードは同じ（共通乱数）。指標も集める。<paramref name="useSpecGames"/> なら yaml の組の <c>games:</c>
    /// （issue #2216）を優先し、無い組は <paramref name="games"/>。結果の <see cref="Result.Games"/> は既定の試合数で、組ごとの試合数は隅の Cell が持つ。
    /// </summary>
    public static Result Run(IReadOnlyList<AbilityPairSpec> pairs, int games, ulong seed, string? coefficientsPath = null,
        IReadOnlySet<string>? only = null, IReadOnlyCollection<string>? splitKeys = null, bool useSpecGames = false)
    {
        // 打ち間違いの Id は何も測らず「向きの変化: なし」になる（issue #1232 と同じ・#3092）ので、知らない Id は止める。
        if (only is not null)
        {
            var known = AbilityCatalog.All.Select(a => a.Id)
                .Concat(pairs.SelectMany(p => { var (x, y) = Resolve(p); return new[] { x.Ability.Id, y.Ability.Id }; })).ToHashSet();
            var unknown = only.Where(id => !known.Contains(id)).ToList();
            if (unknown.Count > 0)
                throw new UsageException($"--only に知らない能力 Id: {string.Join(", ", unknown)}（使える Id: {string.Join(", ", known)}）");
        }
        var results = new List<PairResult>(pairs.Count);
        foreach (var spec in pairs)
        {
            var (a, b) = Resolve(spec);
            if (only is not null && !only.Contains(a.Ability.Id) && !only.Contains(b.Ability.Id)) continue;
            AbilitySweep.Cell Corner(bool aHigh, bool bHigh)
            {
                var va = aHigh ? a.Ability.High : a.Ability.Low;
                var vb = bHigh ? b.Ability.High : b.Ability.Low;
                var (focus, opponent) = BuildTeams(a, va, b, vb);
                return AbilitySweep.Measure(spec.Key, $"{a.Label} {va:0} × {b.Label} {vb:0}", 0, focus, opponent,
                    useSpecGames ? spec.Games ?? games : games, seed, coefficientsPath, metrics: true, splitKeys: splitKeys);
            }
            results.Add(new PairResult(spec, a, b, Corner(false, false), Corner(false, true), Corner(true, false), Corner(true, true)));
        }
        return new Result(games, seed, results);
    }

    // ── 判定 ──

    /// <summary>
    /// 1つの能力の 20→80 の効き（相方が低い／高いとき）。<see cref="Delta"/> は 高−低 の生の差、<see cref="Noise"/> はその揺れ（1σ）、
    /// <see cref="Expect"/> は期待の向き。<see cref="Measure"/> は <c>offense</c>／<c>defense</c>（得点）か <c>metric:指標Id</c>。
    /// </summary>
    public sealed record Effect(string Ability, string Measure, bool PartnerHigh, double Delta, double Noise, SensitivityDirection Expect)
    {
        /// <summary>期待の向きに動いた量（正＝期待どおり）。</summary>
        public double Along => Expect == SensitivityDirection.Up ? Delta : -Delta;
    }

    /// <summary>組の効きを全部出す（期待が書いてある測るものだけ）。</summary>
    public static IReadOnlyList<Effect> Effects(PairResult p, AbilitySensitivityTargets targets)
    {
        var list = new List<Effect>();
        var runsNoise = AbilityMetricMatrix.RunsDiffStdErr(p.LL.Games);
        foreach (var (side, other, isA) in new[] { (p.A, p.B, true), (p.B, p.A, false) })
        {
            if (!targets.Abilities.TryGetValue(side.Ability.Id, out var exp)) continue;
            foreach (var partnerHigh in new[] { false, true })
            {
                var low = isA ? p.At(false, partnerHigh) : p.At(partnerHigh, false);
                var high = isA ? p.At(true, partnerHigh) : p.At(partnerHigh, true);
                // 能力を持つチームから見た得点・失点（相手側の能力なら読み替える）
                double Own(AbilitySweep.Cell c) => side.Opponent ? c.RunsAgainst : c.RunsFor;
                double Against(AbilitySweep.Cell c) => side.Opponent ? c.RunsFor : c.RunsAgainst;
                if (exp.Offense is { } off)
                    list.Add(new Effect(side.Key, "offense", partnerHigh, Own(high) - Own(low), runsNoise, off.Expect));
                if (exp.Defense is { } def)
                    list.Add(new Effect(side.Key, "defense", partnerHigh, Against(high) - Against(low), runsNoise, def.Expect));
                if (side.Opponent) continue;
                foreach (var (metricId, m) in exp.Metrics)
                {
                    if (m.IsInvariant) continue;   // 向きの無い期待（不変・issue #2119）は組の向きの変化を見ない
                    if (AbilitySweep.MetricOf(low, metricId) is not { } lv || AbilitySweep.MetricOf(high, metricId) is not { } hv) continue;
                    if (AbilitySweep.StdErrOf(low, metricId) is not { } sl || AbilitySweep.StdErrOf(high, metricId) is not { } sh) continue;
                    list.Add(new Effect(side.Key, AbilitySweep.MetricSide(metricId), partnerHigh, hv - lv, Math.Sqrt(sl * sl + sh * sh), m.Expect));
                }
            }
        }
        return list;
    }

    /// <summary>向きが変わった1件（相方の水準が違うと、期待と逆向きに揺れの3倍を超えて動いた）。</summary>
    public sealed record Reversal(string Pair, Effect Effect, int? KnownIssue);

    /// <summary>
    /// 向きの変化（設計書25 段階5）: 期待の向きと逆に、揺れの <see cref="AbilityMetricMatrix.MovedZ"/> 倍を超えて動いたところ。
    /// 揺れの無い（値が出た組が足りない）指標は <see cref="Effects"/> が出さないので比べない。
    /// 既知の不具合は組の鍵（<c>a+b</c>）・side <c>pair</c> で載せる。
    /// </summary>
    public static IReadOnlyList<Reversal> Reversals(Result r, AbilitySensitivityTargets targets, double noiseZ = AbilityMetricMatrix.MovedZ)
    {
        var list = new List<Reversal>();
        foreach (var p in r.Pairs)
        {
            var known = targets.KnownDefects.FirstOrDefault(d => d.Ability == p.Spec.Key && d.Side == KnownSide);
            foreach (var e in Effects(p, targets))
            {
                if (IsExempt(p.Spec, e)) continue;
                if (-e.Along > noiseZ * e.Noise) list.Add(new Reversal(p.Spec.Key, e, known?.Issue));
            }
        }
        return list;
    }

    /// <summary>yaml の <c>exempt</c> に書いた、判定しないところか。</summary>
    public static bool IsExempt(AbilityPairSpec spec, Effect e)
        => spec.Exempt.Any(x => x.Ability == e.Ability && x.Measure == e.Measure && x.PartnerHigh == e.PartnerHigh);

    /// <summary>known_defects の side（組ごと）。</summary>
    public const string KnownSide = "pair";

    /// <summary>効きの縮み方＝相方が高いときの効き÷低いときの効き（期待の向きに動いた量どうし）。低いときが 0 なら null。</summary>
    public static double? Shrink(Effect low, Effect high) => Math.Abs(low.Along) > 1e-12 ? high.Along / low.Along : null;

    // ── レポート ──

    public static string Report(Result r, AbilitySensitivityTargets? targets = null)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        string Name(string id) => MetricCatalog.Default.Definitions.Any(d => d.Id == MetricKeys.MetricIdOf(id)) ? $"{id} {MetricKeys.NameOf(MetricCatalog.Default, id)}" : id;
        // 得点は能力を持つチームの攻撃（得点）・守備（失点）。相手側の能力なら、自軍から見ると得点と失点が入れ替わる。
        string MeasureLabel(Effect e) => e.Measure switch
        {
            "offense" => e.Ability.StartsWith(AbilityPairSpec.OpponentPrefix, StringComparison.Ordinal) ? "相手得点" : "自軍得点",
            "defense" => e.Ability.StartsWith(AbilityPairSpec.OpponentPrefix, StringComparison.Ordinal) ? "自軍得点" : "相手得点",
            _ => e.Measure.StartsWith("metric:", StringComparison.Ordinal) ? Name(e.Measure["metric:".Length..]) : e.Measure,
        };
        string Num(string m, double v) => v.ToString(m is "offense" or "defense" ? "+0.00;-0.00;0.00" : "+0.000;-0.000;0.000", c);

        sb.AppendLine();
        sb.AppendLine("# 能力の組み合わせ（設計書25 段階5）");
        sb.AppendLine();
        sb.AppendLine($"- 1隅あたり {r.Games} 試合・シード {r.Seed}。2つの能力を 20/80（最速は 110/150km/h）の四隅で測る。「相手の〜」は相手チームに当てる。");
        sb.AppendLine("- 差＝片方の能力を 20→80 にしたときの変化（相方が 低い／高い とき）。相手側の能力の得点は、能力を持つチームから見た得点・失点に読み替えた。");
        sb.AppendLine($"- 縮み＝相方が高いときの差÷低いときの差（期待の向きに動いた量どうし。1＝変わらない・0＝消える・負＝向きが逆）。**判定はしない**。");
        sb.AppendLine($"- 向きの変化＝期待と逆向きに揺れの {AbilityMetricMatrix.MovedZ:0} 倍を超えて動いたもの（これだけ赤）。");
        sb.AppendLine();

        if (targets is null) return sb.ToString();
        var reversals = Reversals(r, targets);
        foreach (var p in r.Pairs)
        {
            sb.AppendLine($"## {p.A.Label} × {p.B.Label}");
            sb.AppendLine();
            sb.AppendLine("| 能力 | 測るもの | 期待 | 相方が低いとき | 相方が高いとき | 縮み | 向きの変化 |");
            sb.AppendLine("|---|---|---|---|---|---|---|");
            var effects = Effects(p, targets);
            // 低い側・高い側の鍵（能力・測るもの）を合わせて行にする。片側だけ揺れが無い指標も「値なし」で出す（issue #2996）
            var keys = effects.Select(e => (e.Ability, e.Measure)).Distinct().ToList();
            foreach (var (ability, measure) in keys)
            {
                var low = effects.FirstOrDefault(e => !e.PartnerHigh && e.Ability == ability && e.Measure == measure);
                var high = effects.FirstOrDefault(e => e.PartnerHigh && e.Ability == ability && e.Measure == measure);
                var any = (low ?? high)!;
                var shrink = low is not null && high is not null && Shrink(low, high) is { } s ? s.ToString("0.00", c) : "-";
                var rev = reversals.Where(x => x.Pair == p.Spec.Key && x.Effect.Ability == ability && x.Effect.Measure == measure).ToList();
                var exempt = (low is not null && IsExempt(p.Spec, low)) || (high is not null && IsExempt(p.Spec, high));
                var mark = exempt && rev.Count == 0 ? "対象外" : rev.Count == 0 ? "-" : rev[0].KnownIssue is { } n ? $"あり（既知 #{n}）" : "**あり（新しい穴）**";
                var label = (p.A.Key == ability ? p.A : p.B).Label;
                sb.AppendLine($"| {label} | {MeasureLabel(any)} | {(any.Expect == SensitivityDirection.Up ? "↑" : "↓")} | {(low is null ? "値なし" : Num(measure, low.Delta))} | {(high is null ? "値なし" : Num(measure, high.Delta))} | {shrink} | {mark} |");
            }
            sb.AppendLine();
        }
        sb.AppendLine(reversals.Count == 0
            ? "- 向きの変化: なし"
            : "- 向きの変化: " + string.Join("、", reversals.Select(x =>
                $"{x.Pair} {x.Effect.Ability} {MeasureLabel(x.Effect)}（相方が{(x.Effect.PartnerHigh ? "高い" : "低い")}とき {Num(x.Effect.Measure, x.Effect.Delta)}・揺れ {x.Effect.Noise.ToString("0.000", c)}）{(x.KnownIssue is { } n ? $"（既知 #{n}）" : "")}")));
        var stale = targets.KnownDefects.Where(d => d.Side == KnownSide && reversals.All(x => x.Pair != d.Ability) && r.Pairs.Any(p => p.Spec.Key == d.Ability)).ToList();
        if (stale.Count > 0) sb.AppendLine("- もう起きていない既知の不具合（外す）: " + string.Join("、", stale.Select(d => $"{d.Ability}（#{d.Issue}）")));
        return sb.ToString();
    }
}
