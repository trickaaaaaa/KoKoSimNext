using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 能力の組み合わせ（設計書25 段階5・issue #1983）。2つの能力を 20/80 の四隅で測り、片方の 20→80 の向きがもう片方の水準で
/// 変わらないことを見張る。実測は Heavy（<see cref="PairDirections_DoNotReverse"/>）、判定の式・組の読み方・チームの作り方は日常ループ。
/// 既知の逆転は known_defects に <c>ability: a+b</c>・<c>side: pair</c> で載せる（直ったのに外し忘れると赤）。
/// </summary>
public sealed class AbilityPairTests
{
    private const int Games = 500;
    private const ulong Seed = 42UL;

    private static AbilitySensitivityTargets LoadTargets()
        => BalanceTargetsLoader.LoadAbilitySensitivityFromFile(BalanceRegressionTests.FindDataFile("balance-targets.yaml"));

    /// <summary>
    /// <c>KOKOSIM_ABILITY_SHARD=k/n</c> で組を割って回せる（issue #2174。いまの CI は割らずに1本＝ability-pairs）。yaml の pairs の並びの
    /// k 番目、k+n 番目、… の組だけを測る。未設定は全部（手元）。組ごとの測定は互いに依存しない（同じシード）＝分けても結果は同じ。
    /// </summary>
    internal static IReadOnlyList<AbilityPairSpec> OwnedPairs(IReadOnlyList<AbilityPairSpec> pairs, string? shard)
    {
        var (index, count) = AbilityShard.Parse(shard);
        return pairs.Where((_, i) => i % count == index - 1).ToList();
    }

    private static readonly Lazy<(AbilitySensitivityTargets Targets, IReadOnlyList<AbilityPairSpec> Owned, AbilityPairSweep.Result Result)> Sweep = new(() =>
    {
        var targets = LoadTargets();
        var owned = OwnedPairs(targets.Pairs, Environment.GetEnvironmentVariable(AbilityShard.EnvName));
        // 1隅あたりの試合数は組ごと（yaml の games:・無ければ Games・issue #2216）。
        return (targets, owned, AbilityPairSweep.Run(owned, Games, Seed, splitKeys: AbilitySweep.SplitMetricKeys(targets), useSpecGames: true));
    });

    [Trait("Category", "Heavy")]   // 組 × 四隅 × 500試合（一部の組は 250・指標つき）。CI は組を割って回す
    [Fact]
    public void PairDirections_DoNotReverse()
    {
        var (targets, owned, result) = Sweep.Value;
        Assert.Equal(owned.Count, result.Pairs.Count);
        Assert.All(result.Pairs, p => Assert.NotEmpty(AbilityPairSweep.Effects(p, targets)));   // 測るものが無い組は素通りになる
        var reversals = AbilityPairSweep.Reversals(result, targets);

        var newOnes = reversals.Where(x => x.KnownIssue is null)
            .Select(x => $"{x.Pair}: {x.Effect.Ability} {x.Effect.Measure}（相方が{(x.Effect.PartnerHigh ? "高い" : "低い")}とき {x.Effect.Delta:+0.000;-0.000}・揺れ {x.Effect.Noise:0.000}・期待 {x.Effect.Expect}）")
            .ToList();
        Assert.True(newOnes.Count == 0,
            "相方の水準で向きが変わった能力（新しい穴）:\n" + string.Join("\n", newOnes)
            + "\n既知の不具合なら known_defects に ability: a+b・side: pair で issue 番号付きで載せる。");

        // 外し忘れの判定は、その組を測ったシャードだけ（yaml の pairs に無い組の既知は 1 番目のシャード）。
        var ownedKeys = owned.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var allKeys = targets.Pairs.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var firstShard = AbilityShard.Parse(Environment.GetEnvironmentVariable(AbilityShard.EnvName)).Index == 1;
        var stale = targets.KnownDefects
            .Where(d => d.Side == AbilityPairSweep.KnownSide && (ownedKeys.Contains(d.Ability) || (firstShard && !allKeys.Contains(d.Ability))))
            .Where(d => reversals.All(x => x.Pair != d.Ability))
            .Select(d => $"{d.Ability}（#{d.Issue}）").ToList();
        Assert.True(stale.Count == 0, "known_defects の組み合わせの逆転がもう起きていない。外す:\n" + string.Join("\n", stale));
    }

    // ── 以下は日常ループ（fast） ──

    [Fact]
    public void OwnedPairs_SplitTheYamlPairsWithoutGapsOrOverlaps()
    {
        var pairs = LoadTargets().Pairs;
        Assert.Equal(pairs, OwnedPairs(pairs, null));
        const int n = 3;
        var parts = Enumerable.Range(1, n).Select(k => OwnedPairs(pairs, $"{k}/{n}")).ToList();
        Assert.Equal(pairs.Count, parts.Sum(p => p.Count));
        Assert.Equal(pairs.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal),
            parts.SelectMany(p => p).Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void YamlPairs_ResolveToCatalogAbilities_WithExpectationsToJudge()
    {
        var targets = LoadTargets();
        Assert.NotEmpty(targets.Pairs);
        foreach (var spec in targets.Pairs)
        {
            var (a, b) = AbilityPairSweep.Resolve(spec);   // 台帳に無い Id・同じ能力どうし・両辺が相手側は例外
            foreach (var side in new[] { a, b })
            {
                // 特殊能力の有無（単位 skill）は相方として置くだけでよい（向きは台帳の能力の側で見る）
                if (side.Ability.Unit == AbilitySweep.SkillUnit) continue;
                // 向きの期待が1つも無い能力の組は、赤にしようが無い（組を書く意味が無い）
                var ok = targets.Abilities.TryGetValue(side.Ability.Id, out var e) && (e.Offense is not null || e.Defense is not null || e.Metrics.Count > 0);
                Assert.True(ok, $"pairs の {spec.Key}: {side.Key} の向きの期待（abilities.{side.Ability.Id}）が無い");
            }
        }
    }

    [Fact]
    public void Resolve_RejectsUnknownAbilities_SameAbilityTwice_AndOpponentOnBothSides()
    {
        Assert.ThrowsAny<ArgumentException>(() => AbilityPairSweep.Resolve(new AbilityPairSpec("contact", "nope")));
        Assert.ThrowsAny<ArgumentException>(() => AbilityPairSweep.Resolve(new AbilityPairSpec("contact", "contact")));
        Assert.ThrowsAny<ArgumentException>(() => AbilityPairSweep.Resolve(new AbilityPairSpec("opponent:contact", "opponent:power")));
        var (a, b) = AbilityPairSweep.Resolve(new AbilityPairSpec("contact", "opponent:pitcher_velocity"));
        Assert.False(a.Opponent);
        Assert.True(b.Opponent);
    }

    [Fact]
    public void Resolve_TakesASkillWithoutPreludeAsAnOffOnSide()
    {
        // 特殊能力の有無も組の1辺にできる（#2045: 打球方向のくせ×つなぎの打撃）。低=なし／高=あり。
        var (a, b) = AbilityPairSweep.Resolve(new AbilityPairSpec("pull_tendency", "skill_team_batting"));
        Assert.Equal(AbilitySweep.SkillUnit, b.Ability.Unit);
        var (focus, _) = AbilityPairSweep.BuildTeams(a, a.Ability.Low, b, b.Ability.High);
        Assert.All(focus.BattingOrder, p => Assert.True(p.Skills.Has(Skill.TeamBatting)));
        var (none, _) = AbilityPairSweep.BuildTeams(a, a.Ability.Low, b, b.Ability.Low);
        Assert.All(none.BattingOrder, p => Assert.False(p.Skills.Has(Skill.TeamBatting)));
        // 下ごしらえの要る特殊能力（チャンス○は精神力20の打線）は組にしない
        Assert.ThrowsAny<ArgumentException>(() => AbilityPairSweep.Resolve(new AbilityPairSpec("contact", "skill_clutch_hitter")));
    }

    [Fact]
    public void BuildTeams_PutsOpponentAbilitiesOnTheOtherTeam()
    {
        var (a, b) = AbilityPairSweep.Resolve(new AbilityPairSpec("contact", "opponent:pitcher_velocity"));
        var (focus, opponent) = AbilityPairSweep.BuildTeams(a, 80, b, 150);

        var disp80 = AbilityCatalog.Disp(80);
        Assert.All(focus.BattingOrder, p => Assert.Equal(disp80, p.Contact));
        Assert.All(opponent.BattingOrder, p => Assert.Equal(AbilityCatalog.Disp(50), p.Contact));
        // 最速は投手にだけ。相手側に当て、自分の投手は基準のまま
        var basePitcher = AbilitySweep.UniformTeam("基準").BattingOrder.Single(p => p.Position == FieldPosition.Pitcher).Pitching.MaxVelocityKmh;
        Assert.Equal(150, opponent.BattingOrder.Single(p => p.Position == FieldPosition.Pitcher).Pitching.MaxVelocityKmh);
        Assert.Equal(basePitcher, focus.BattingOrder.Single(p => p.Position == FieldPosition.Pitcher).Pitching.MaxVelocityKmh);
    }

    [Fact]
    public void BuildTeams_AppliesBothAbilitiesToTheSameTeam()
    {
        var (a, b) = AbilityPairSweep.Resolve(new AbilityPairSpec("pitcher_control", "pitcher_sharpness"));
        var (focus, _) = AbilityPairSweep.BuildTeams(a, 80, b, 20);
        var pitcher = focus.BattingOrder.Single(p => p.Position == FieldPosition.Pitcher).Pitching;
        Assert.Equal(AbilityCatalog.Disp(80), pitcher.Control);
        Assert.All(pitcher.EffectiveRepertoire.Where(s => s.Type != PitchType.Fastball), s => Assert.Equal(AbilityCatalog.Disp(20), s.Sharpness));
    }

    // ── 判定の式（手で組んだセル） ──

    private const string Yaml = """
        ability_sensitivity:
          abilities:
            contact:
              offense: { expect: up, min_runs: 2.0 }
              metrics:
                C4: { expect: up, min: 0.05 }
            pitcher_velocity:
              defense: { expect: down, min_runs: 0.4 }
          pairs:
            - { a: contact, b: "opponent:pitcher_velocity" }
          known_defects:
            - { ability: "contact+opponent:pitcher_velocity", side: pair, issue: 1, note: テスト }
        """;

    private static AbilitySweep.Cell Cell(double runsFor, double runsAgainst, double? c4 = null, double c4Se = 0.005)
    {
        const int games = 1000;
        var metrics = c4 is { } v
            ? new AbilityMetricMatrix.MetricSet(
                new Dictionary<string, MetricValue> { ["C4"] = new("C4", v, null, null, MetricState.Normal) },
                new Dictionary<string, double> { ["C4"] = c4Se })
            : null;
        return new AbilitySweep.Cell("x", "x", 0, games,
            new AbilitySweep.Totals { Runs = (long)(runsFor * games) }, new AbilitySweep.Totals { Runs = (long)(runsAgainst * games) }, 0, 0, metrics);
    }

    private static AbilityPairSweep.PairResult Pair(AbilitySweep.Cell ll, AbilitySweep.Cell lh, AbilitySweep.Cell hl, AbilitySweep.Cell hh)
    {
        var spec = new AbilityPairSpec("contact", "opponent:pitcher_velocity");
        var (a, b) = AbilityPairSweep.Resolve(spec);
        return new AbilityPairSweep.PairResult(spec, a, b, ll, lh, hl, hh);
    }

    private static AbilityPairSweep.Result Result(AbilityPairSweep.PairResult p) => new(1000, 1, new[] { p });

    [Fact]
    public void Effects_ReadOpponentAbilitiesFromTheHolderSide()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml);
        // 軸 A＝ミート（行 L/H）× 軸 B＝相手の最速（列 L/H）。相手の最速が 低→高 で自軍得点が 5→3 に減る＝守備（失点を減らす）の向きどおり。
        var p = Pair(Cell(5, 4), Cell(3, 4), Cell(7, 4), Cell(5, 4));
        var effects = AbilityPairSweep.Effects(p, t);

        var vel = effects.Single(e => e.Ability == "opponent:pitcher_velocity" && !e.PartnerHigh);
        Assert.Equal("defense", vel.Measure);
        Assert.Equal(-2.0, vel.Delta, 6);                   // 自軍得点 5→3（ミートが低いとき）
        Assert.True(vel.Along > 0);
        var contact = effects.Single(e => e.Ability == "contact" && e.Measure == "offense" && e.PartnerHigh);
        Assert.Equal(2.0, contact.Delta, 6);                // 相手の最速が高いとき 自軍得点 3→5
        Assert.DoesNotContain(effects, e => e.Ability.StartsWith("opponent:") && e.Measure.StartsWith("metric:"));
    }

    [Fact]
    public void Report_ShowsNoValueForASideWithoutStdErr_InsteadOfThrowing()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml.Replace("known_defects:", "known_defects_unused:"));
        // 相方が高い側（LH・HH）だけ指標の揺れが無い
        var highMissing = Pair(Cell(5, 4, 0.50), Cell(5, 4), Cell(7, 4, 0.60), Cell(7, 4));
        var text = AbilityPairSweep.Report(Result(highMissing), t);
        Assert.Contains("値なし", text);
        Assert.Contains("C4", text);
        // 低い側だけ欠けた場合も、行は黙って消えない
        var lowMissing = Pair(Cell(5, 4), Cell(5, 4, 0.50), Cell(7, 4), Cell(7, 4, 0.60));
        var text2 = AbilityPairSweep.Report(Result(lowMissing), t);
        Assert.Contains("値なし", text2);
        Assert.Contains("C4", text2);
    }

    [Fact]
    public void Effects_SkipInvariantMetrics()
    {
        // 不変の期待（issue #2119）は向きが無いので、組み合わせの向きの変化に数えない
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml.Replace("C4: { expect: up, min: 0.05 }", "C4: { expect: invariant, max_abs: 0.01 }"));
        var p = Pair(Cell(5, 4, 0.50), Cell(5, 4, 0.50), Cell(7, 4, 0.60), Cell(7, 4, 0.40));
        var effects = AbilityPairSweep.Effects(p, t);
        Assert.DoesNotContain(effects, e => e.Measure == "metric:C4");
        Assert.Contains(effects, e => e.Ability == "contact" && e.Measure == "offense");
    }

    [Fact]
    public void Reversals_FlagADirectionThatFlipsBeyondTheNoise()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml.Replace("known_defects:", "known_defects_unused:"));
        // ミートの 20→80 が、相手の最速が低いとき +2.0・高いとき −1.0（揺れは 1000試合で約 0.14 ＝3σ 約 0.43）
        var p = Pair(Cell(5, 4), Cell(5, 4), Cell(7, 4), Cell(4, 4));
        var rev = AbilityPairSweep.Reversals(Result(p), t);

        var r = Assert.Single(rev);
        Assert.Equal("contact+opponent:pitcher_velocity", r.Pair);
        Assert.Equal("contact", r.Effect.Ability);
        Assert.True(r.Effect.PartnerHigh);
        Assert.Null(r.KnownIssue);
    }

    [Fact]
    public void Reversals_IgnoreShrinkingAndSmallWobbles_AndAttachKnownIssues()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml);
        // 縮んでも向きが同じなら赤ではない（+2.0 → +0.1）。揺れの中の逆向き（−0.2 ＜ 3σ）も赤にしない
        var shrink = Pair(Cell(5, 4), Cell(5, 4), Cell(7, 4), Cell(5.1, 4));
        Assert.Empty(AbilityPairSweep.Reversals(Result(shrink), t));
        var wobble = Pair(Cell(5, 4), Cell(5, 4), Cell(7, 4), Cell(4.8, 4));
        Assert.Empty(AbilityPairSweep.Reversals(Result(wobble), t));

        // 既知の不具合は issue 番号が付く
        var flipped = Pair(Cell(5, 4), Cell(5, 4), Cell(7, 4), Cell(3, 4));
        Assert.Equal(1, Assert.Single(AbilityPairSweep.Reversals(Result(flipped), t)).KnownIssue);
    }

    [Fact]
    public void Reversals_JudgeMetricsWithTheirOwnNoise()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml.Replace("known_defects:", "known_defects_unused:"));
        // C4 の 20→80 が、相方が低いとき +0.10・高いとき −0.03（揺れ √2×0.005≈0.007 の3倍＝0.021 を超える）
        var p = Pair(Cell(5, 4, 0.50), Cell(5, 4, 0.50), Cell(7, 4, 0.60), Cell(7, 4, 0.47));
        var rev = AbilityPairSweep.Reversals(Result(p), t).Where(x => x.Effect.Measure == "metric:C4").ToList();
        Assert.Single(rev);
        Assert.True(rev[0].Effect.PartnerHigh);
    }

    [Fact]
    public void Shrink_IsTheRatioOfTheEffectsAlongTheExpectedDirection()
    {
        var low = new AbilityPairSweep.Effect("x", "offense", false, -2.0, 0.1, SensitivityDirection.Down);
        var high = new AbilityPairSweep.Effect("x", "offense", true, -0.5, 0.1, SensitivityDirection.Down);
        Assert.Equal(0.25, AbilityPairSweep.Shrink(low, high)!.Value, 6);
        Assert.Null(AbilityPairSweep.Shrink(low with { Delta = 0 }, high));
    }

    [Fact]
    public void Run_IsDeterministic_AndFillsAllFourCorners()
    {
        var pairs = new[] { new AbilityPairSpec("contact", "opponent:pitcher_velocity") };
        var a = AbilityPairSweep.Run(pairs, 8, 5UL);
        var b = AbilityPairSweep.Run(pairs, 8, 5UL);
        var p = Assert.Single(a.Pairs);
        foreach (var hi in new[] { false, true })
            foreach (var hj in new[] { false, true })
            {
                Assert.Equal(p.At(hi, hj).Focus.Runs, b.Pairs[0].At(hi, hj).Focus.Runs);
                Assert.True(p.At(hi, hj).Focus.PlateAppearances > 0);
                Assert.NotNull(p.At(hi, hj).Metrics);
            }
    }

    [Fact]
    public void KnownDefectProblems_ChecksPairKeysAndExtremeSides()
    {
        string Problems(string defect) => string.Join("|", AbilitySweep.KnownDefectProblems(
            BalanceTargetsLoader.ParseAbilitySensitivity($$"""
                ability_sensitivity:
                  pairs:
                    - { a: contact, b: power }
                  known_defects:
                    - {{defect}}
                """)));

        Assert.Equal("", Problems("{ ability: \"contact+power\", side: pair, issue: 1, note: x }"));
        Assert.Contains("pairs に無い組", Problems("{ ability: \"power+contact\", side: pair, issue: 1, note: x }"));
        Assert.Equal("", Problems("{ ability: discipline, side: extreme_high, issue: 1, note: x }"));
        Assert.Equal("", Problems("{ ability: all, side: extreme_low, issue: 1, note: x }"));
        Assert.Contains("台帳に無い能力", Problems("{ ability: nope, side: extreme_low, issue: 1, note: x }"));
    }
    /// <summary>pairs[].exempt: 野球として正しい逆向きを、組・能力・測るもの・相方の水準を絞って判定から外す（理由つき）。</summary>
    [Fact]
    public void Exempt_SkipsOnlyTheNamedCorner()
    {
        var spec = BalanceTargetsLoader.ParseAbilitySensitivity("""
            ability_sensitivity:
              pairs:
                - a: power
                  b: launch
                  exempt:
                    - { ability: launch, measure: offense, partner: low, reason: x }
            """).Pairs.Single();
        var x = Assert.Single(spec.Exempt);
        Assert.Equal(new PairExemption("launch", "offense", false, "x"), x);

        AbilityPairSweep.Effect E(string ability, string measure, bool partnerHigh)
            => new(ability, measure, partnerHigh, -1.0, 0.1, SensitivityDirection.Up);
        Assert.True(AbilityPairSweep.IsExempt(spec, E("launch", "offense", false)));
        Assert.False(AbilityPairSweep.IsExempt(spec, E("launch", "offense", true)));      // 相方が高いときは見る
        Assert.False(AbilityPairSweep.IsExempt(spec, E("launch", "metric:B15", false)));  // 指標の向きは見る
        Assert.False(AbilityPairSweep.IsExempt(spec, E("power", "offense", false)));

        // 実際の yaml: パワー×弾道で外すのは「パワーが低いときの弾道の得点」だけ
        var yaml = LoadTargets().Pairs.Single(p => p.Key == "power+launch");
        Assert.Equal(new[] { ("launch", "offense", false) }, yaml.Exempt.Select(e => (e.Ability, e.Measure, e.PartnerHigh)).ToArray());
    }

    [Theory]
    [InlineData("{ ability: contact, measure: offense, partner: low, reason: x }")]   // 組に無い能力
    [InlineData("{ ability: launch, measure: runs, partner: low, reason: x }")]       // 測るものの書き方
    [InlineData("{ ability: launch, measure: offense, partner: mid, reason: x }")]    // 相方の水準
    [InlineData("{ ability: launch, measure: offense, partner: low }")]               // 理由が無い
    public void Exempt_RejectsMalformedEntries(string entry)
        => Assert.ThrowsAny<Exception>(() => BalanceTargetsLoader.ParseAbilitySensitivity($$"""
            ability_sensitivity:
              pairs:
                - a: power
                  b: launch
                  exempt:
                    - {{entry}}
            """));
}
