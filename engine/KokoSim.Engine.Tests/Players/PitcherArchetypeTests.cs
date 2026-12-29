using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Players;

/// <summary>
/// 球速の Level→km/h 変換と球質タイプ（本格派/技巧派/軟投派）を検証する。
/// 狙いは「球速＝投手の良さ」をやめ、<b>同じ投手総合に速球派と技巧派が併存する</b>こと。
/// </summary>
public sealed class PitcherArchetypeTests
{
    private static School Sch(int id, double strength)
        => new() { Id = id, Name = "テスト校", PrefectureId = 0, Strength = strength };

    private static IEnumerable<Player> PitchersOf(Team t)
        => t.BattingOrder.Concat(t.Reserves).Where(p => p.Position == FieldPosition.Pitcher);

    /// <summary>
    /// 実戦計測は本番と同じ data/coefficients.yaml で回す（C#既定値と YAML の乖離は #402 で解消済みで、
    /// 一致は CoefficientsDefaultsConsistencyTests が固定する。ここは YAML を直接読む経路の確認を兼ねる）。
    /// </summary>
    private static GameContext YamlContext()
    {
        var b = KokoSim.Config.CoefficientsLoader.LoadFromFile(
            TestData.Find("coefficients.yaml"));
        return new GameContext
        {
            Aerodynamics = b.Aerodynamics, Pitching = b.Pitching, Batting = b.Batting,
            Fielding = b.Fielding, Baserunning = b.Baserunning, Fatigue = b.Fatigue,
            Form = b.Form, Skills = b.Skills, Pressure = b.Pressure, Tactics = b.Tactics,
        };
    }

    /// <summary>
    /// 型のオフセットを載せた投手の1試合あたり失点と奪三振率を実測する。
    /// 決定論を保った並列化（GameSimulation.Run と同じ作法。issue #361）: 試合ごとの乱数シードは
    /// 添字から確定、チーム生成は試合ローカル、集計は整数部分和（可換・結合的）→
    /// スレッド数・実行順に依らず逐次実行と同一の値になる（不変条件#2）。
    /// </summary>
    private static (double RunsAllowed, double StrikeoutRate) MeasureArchetype(
        PitcherArchetype a, GameContext ctx, int games, int defenseLevel = 55, int baseLv = 68)
    {
        var c = new PitcherArchetypeCoefficients();
        var (av, ac, ast, ar) = PitcherArchetypes.Apply(a, baseLv, baseLv, baseLv, baseLv, c);   // 生成と同じ当て方
        int L(double x) => (int)MathUtil.Clamp(System.Math.Round(x), 10, 99);

        long runs = 0, k = 0, bf = 0;
        System.Threading.Tasks.Parallel.For(0, games,
            () => (Runs: 0L, K: 0L, Bf: 0L),
            (i, _, local) =>
            {
                var mine = FixedTeam(L(av), L(ac), L(ast), L(ar), "自", defenseLevel);
                var foe = FixedTeam(baseLv, baseLv, baseLv, baseLv, "敵");
                var r = GameEngine.Play(foe, mine, ctx, new Xoshiro256Random((ulong)(i * 7919 + 13)));
                local.Runs += r.AwayRuns;
                foreach (var line in r.HomePitching) { local.K += line.StrikeOuts; local.Bf += line.BattersFaced; }
                return local;
            },
            local =>
            {
                System.Threading.Interlocked.Add(ref runs, local.Runs);
                System.Threading.Interlocked.Add(ref k, local.K);
                System.Threading.Interlocked.Add(ref bf, local.Bf);
            });
        return ((double)runs / games, (double)k / System.Math.Max(1, bf));
    }

    // ===== 変換式（不変条件#1: 表示層→物理層は一箇所集約） =====

    [Fact]
    public void VelocityFromLevel_MatchesLeagueAverage_AtLevel50()
    {
        // PitcherAttributes.LeagueAverage の記述「球速132km/h, 各50」と一致すること。
        Assert.Equal(132.0, PitcherAttributes.VelocityKmhFromPhysicalLevel(50), 1);
        Assert.Equal(PitcherAttributes.LeagueAverage.MaxVelocityKmh,
            PitcherAttributes.VelocityKmhFromPhysicalLevel(50), 1);
    }

    [Fact]
    public void VelocityFromLevel_SpansRealisticHighSchoolRange()
    {
        var lo = PitcherAttributes.VelocityKmhFromPhysicalLevel(20);
        var top = PitcherAttributes.VelocityKmhFromPhysicalLevel(99);

        Assert.InRange(lo, 112, 122);    // 弱小校の投手
        // 全国級の剛腕: Lv99＝156.8（issue #908 で Lv90 から上を伸ばし Lv100＝158。現実の高校生の最速は 154〜158）。
        // 何人がそこへ届くかは生成側（AI校の天井）で合わせる＝VelocityDistributionByTierTests。
        Assert.InRange(top, 155, 158);
        // 上限に張り付かず最上位帯でも差が残る（旧式は Lv80 以上が全部155で潰れていた）。
        Assert.True(PitcherAttributes.VelocityKmhFromPhysicalLevel(99) > PitcherAttributes.VelocityKmhFromPhysicalLevel(85));
        Assert.True(PitcherAttributes.VelocityKmhFromPhysicalLevel(85) > PitcherAttributes.VelocityKmhFromPhysicalLevel(70));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(50)]
    [InlineData(80)]
    [InlineData(99)]
    public void VelocityLevel_RoundTrips(int level)
        => Assert.Equal(level, PitcherAttributes.LevelFromVelocityKmh(
            PitcherAttributes.VelocityKmhFromLevel(level)));

    [Fact]
    public void StaminaLevel_RoundTrips()
        => Assert.Equal(64, PitcherAttributes.LevelFromStaminaPitches(
            PitcherAttributes.StaminaPitchesFromLevel(64)));

    // ===== ① 相手校の球速に個体差がある（旧実装は強さの決定関数だった） =====

    [Fact]
    public void AiSchoolAces_HaveVelocitySpread_AtEqualTeamStrength()
    {
        var aces = Enumerable.Range(1, 120)
            .Select(id => StrengthTeamFactory.ForSchool(Sch(id, 70), 1))
            .Select(t => t.BattingOrder[t.PitcherSlot].Pitching!.MaxVelocityKmh)
            .ToList();

        // 同じ強さでも球速はばらつく（＝同じ強さの学校のエースが全員同じ球速にならない）。
        Assert.True(aces.Distinct().Count() > 20, $"球速の種類が少なすぎる: {aces.Distinct().Count()}");
        // 下限 15→12（issue #908・2026-11-14）: AI校の球速の天井で Lv90（146.4km/h）より上を寝かせた＝強さ70の校で
        // まれに出ていた 149.6km/h が 146〜147 に収まり、幅が 15 超→13.8 に縮んだ（150km/h超は全国で年10人台の狙い）。
        Assert.True(aces.Max() - aces.Min() > 12, $"球速の幅が狭すぎる: {aces.Max() - aces.Min():F1}km/h");
    }

    [Fact]
    public void AiSchoolAces_AreNotAllFlamethrowers()
    {
        // 県上位（強さ72）でも150km/h超は少数派であること（高校野球としての妥当性）。
        var aces = Enumerable.Range(1, 200)
            .Select(id => StrengthTeamFactory.ForSchool(Sch(id, 72), 1))
            .Select(t => t.BattingOrder[t.PitcherSlot].Pitching!.MaxVelocityKmh)
            .ToList();

        var over150 = aces.Count(v => v >= 150) / (double)aces.Count;
        Assert.InRange(over150, 0.0, 0.30);
        Assert.InRange(aces.Average(), 132, 148);
    }

    // ===== ③ 球質タイプ =====

    [Fact]
    public void Archetypes_AppearWithConfiguredShares()
    {
        var c = new PitcherArchetypeCoefficients();
        var types = Enumerable.Range(1, 300)
            .SelectMany(id => PitchersOf(StrengthTeamFactory.ForSchool(Sch(id, 68), 1)))
            .Select(p => p.Pitching!.Archetype)
            .ToList();

        Assert.All(types, t => Assert.NotNull(t));   // 生成時の型が保持されている
        double Share(PitcherArchetype a) => types.Count(t => t == a) / (double)types.Count;

        Assert.InRange(Share(PitcherArchetype.Power), c.PowerShare - 0.06, c.PowerShare + 0.06);
        Assert.InRange(Share(PitcherArchetype.Finesse), c.FinesseShare - 0.06, c.FinesseShare + 0.06);
        Assert.InRange(Share(PitcherArchetype.SoftToss), c.SoftTossShare - 0.05, c.SoftTossShare + 0.05);
        // 尖った型（issue #908・各3%）
        Assert.InRange(Share(PitcherArchetype.Flamethrower), c.FlamethrowerShare - 0.025, c.FlamethrowerShare + 0.025);
        Assert.InRange(Share(PitcherArchetype.Pinpoint), c.PinpointShare - 0.025, c.PinpointShare + 0.025);
        Assert.InRange(Share(PitcherArchetype.BreakingBallArtist), c.BreakingBallArtistShare - 0.025, c.BreakingBallArtistShare + 0.025);
    }

    /// <summary>
    /// ★issue #908（オーナー決定「1＋2」）: 剛腕の制球は学校の水準に連動しつつ、どこでも荒れ球（G〜E）。
    /// 足し算（旧 −22）だと強豪校は地力が 99 に溢れて制球77（B）になっていた。
    /// </summary>
    [Theory]
    [InlineData(45, "G")]
    [InlineData(68, "E")]   // F→E: issue #3434（2026-12-28 オーナー決定。四死球を増やして剛腕だけ損をした分を戻す）
    [InlineData(80, "E")]
    [InlineData(99, "D")]
    public void Flamethrower_Control_IsWildAtEverySchoolLevel(int baseLevel, string rank)
    {
        var (_, control, _, _) = PitcherArchetypes.Apply(PitcherArchetype.Flamethrower, baseLevel, baseLevel, baseLevel, baseLevel,
            new PitcherArchetypeCoefficients());
        Assert.Equal(rank, Tiers.FromStrength(control).ToString());
    }

    [Fact]
    public void Flamethrower_Control_DoesNotOverflowThroughAiGrowth()
    {
        // 強豪校の逆算配分は毎年最大 +40 を積む。地力側に足して 99 で切ってから割合を掛け直すので、制球は 99×割合 を超えない。
        var rc = new KokoSim.Engine.Season.RosterCoefficients();
        var p = new Player
        {
            Name = "剛腕", Position = FieldPosition.Pitcher,
            Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50, Speed = 50, ArmStrength = 50,
            ThrowAccuracy = 50, Fielding = 50, Catching = 50, Bunt = 50, Steal = 50, Baserunning = 50,
            Pitching = new PitcherAttributes
            {
                MaxVelocityKmh = PitcherAttributes.VelocityKmhFromLevel(95), Control = 44, PitchRank = 99,
                StaminaPitches = PitcherAttributes.StaminaPitchesFromLevel(80), Archetype = PitcherArchetype.Flamethrower,
            },
        };
        var grown = AiRosterCycle.BumpTo(AiRosterCycle.BumpTo(p, 40, rc), 40, rc);
        Assert.InRange(grown.Pitching.Control, 50, (int)System.Math.Round(99 * rc.Archetypes.FlamethrowerControlFactor));
        // 型を持たない投手は従来どおり 99 まで伸びる
        var plain = AiRosterCycle.BumpTo(p with { Pitching = p.Pitching with { Archetype = null } }, 80, rc);
        Assert.Equal(99, plain.Pitching.Control);
    }

    [Fact]
    public void PowerPitchers_ThrowHarder_ButFinesseHasBetterControl()
    {
        var pitchers = Enumerable.Range(1, 300)
            .SelectMany(id => PitchersOf(StrengthTeamFactory.ForSchool(Sch(id, 68), 1)))
            .ToList();

        double AvgVelocity(PitcherArchetype a) => pitchers
            .Where(p => p.Pitching!.Archetype == a).Average(p => p.Pitching!.MaxVelocityKmh);
        double AvgControl(PitcherArchetype a) => pitchers
            .Where(p => p.Pitching!.Archetype == a).Average(p => p.Pitching!.Control);

        // 球速が型を分ける主軸（本格派 > 技巧派 > 軟投派）。
        Assert.True(AvgVelocity(PitcherArchetype.Power) > AvgVelocity(PitcherArchetype.Finesse) + 5);
        Assert.True(AvgVelocity(PitcherArchetype.Finesse) > AvgVelocity(PitcherArchetype.SoftToss));
        // 制球は逆順だが差は小さい。球速を物理層へ接続した後も制球（与四球）の失点価値は球速の約4倍あり、
        // 大きく振ると本格派が一方的に不利になるため（実測で校正済み・Archetypes_AreBalanceNeutral_InActualGames 参照）。
        Assert.True(AvgControl(PitcherArchetype.SoftToss) > AvgControl(PitcherArchetype.Power) + 3);
        Assert.True(AvgControl(PitcherArchetype.Finesse) > AvgControl(PitcherArchetype.Power));
    }

    /// <summary>
    /// ★型は<b>実戦で</b>バランス中立: 型を変えても1試合あたりの失点がほぼ揃うこと。
    /// 合成式（球速.40/制球.25…）の加重和で0になることを見る"式の中立"は循環論法なので採らない
    /// ＝オフセットは式に合わせて設計したのだから式では必ず0になる。実際に試合を回して確かめる。
    /// 球速を物理層へ接続した後（issue #14）も制球（与四球）の失点価値は球速の約4倍あり、
    /// 素朴な「球速+12/制球-10」では本格派が明確に不利になる。その再発を防ぐ回帰。
    /// 帯（spread &lt; 0.70）: issue #123（守備力連動の失策強化）で 0.25→0.50 へ緩め、判定境界の校正項を
    /// 物理層のもたつきへ移した際（一塁の絵と判定の一致）に 0.50→0.70 へ再度緩めた。どちらも機構は同じで、
    /// <b>守備が払う秒／失策はインプレー打球に比例する</b>ため、打たせて取る型（軟投/技巧）ほど失点が増える
    /// （#123 実測: バランス4.36 / 本格4.44 / 技巧4.56 / 軟投4.64 ＝ spread 0.28。
    /// もたつき導入後の実測: バランス3.04 / 本格3.01 / 技巧3.26 / 軟投3.63 ＝ spread 0.62）。
    /// これは隣接テスト PowerPitchers_StrikeOutMore_AndDependLessOnDefense が設計意図として持つ
    /// 「打たせて取る＝守備依存」の自然な延長で、型の順位が壊れる異常ではない
    /// （オフセット再校正ではなく帯緩和で許容＝オーナー判断 2026-07-23 / 2026-08-14）。
    /// ⚠ 帯と実測の差は 0.08 しか無い＝ここが赤くなったら「また少し緩める」ではなく、
    /// 打たせて取る型の失点が設計として許容できる幅かをオーナーに確認すること。
    /// </summary>
    [Fact]
    [Trait("Category", "Heavy")]   // 型7種×2400試合のフルエンジン実測（issue #1260 で 400→2400）
    public void Archetypes_AreBalanceNeutral_InActualGames()
    {
        var ctx = YamlContext();
        var runsAllowed = new Dictionary<PitcherArchetype, double>();
        foreach (PitcherArchetype a in System.Enum.GetValues(typeof(PitcherArchetype)))
            runsAllowed[a] = MeasureArchetype(a, ctx, games: 2400).RunsAllowed;
        var text = string.Join(" / ", runsAllowed.Select(kv => $"{PitcherArchetypes.Label(kv.Key)}{kv.Value:F2}"));

        // 剛腕だけは中立の例外（issue #908・オーナー決定 2026-11-14）: 制球G・F（割合0.55。issue #1988 で 0.58＋キレ+30・issue #3434 で 0.60＋球速+30）では球速もキレもほぼ上限まで
        // 上げても揃わない＝「平均すると少し弱いが、当たる日は三振の山」。強すぎず・弱すぎずを別に見張る
        // （実測 Lv68: 基準3.50 / 剛腕3.79。issue #976 後: 基準3.39 / 剛腕3.63）。
        var neutral = runsAllowed.Where(kv => kv.Key != PitcherArchetype.Flamethrower).Select(kv => kv.Value).ToList();
        var spread = neutral.Max() - neutral.Min();
        Assert.True(spread < 0.70, "型ごとの失点差が大きすぎる（実戦でバランス中立でない）: " + text);
        var flameGap = runsAllowed[PitcherArchetype.Flamethrower] - runsAllowed[PitcherArchetype.Balanced];
        // 符号を固定する（issue #976・オーナー決定 2026-11-15）: 剛腕はバランス型より**少し弱い**（失点が多い）こと。
        // 本塁打の校正で三振の多い型が相対的に強くなり −0.07 まで来ていたので、キレの上乗せ +30→+3 で戻した
        // （実測 400試合 +0.25・旧下限 −0.10 は「強い側」を許していた）。
        // 下限は 0.0＝符号が正であることだけ守る（issue #1260・オーナー決定 案A'）。400試合のサンプル誤差は1型あたり
        // ±0.1 程度で、0.05 の余白は見分けられない（実測 2400試合 +0.06〜+0.12・400試合では −0.09〜−0.01 も出た）。
        // 400試合では符号すら安定しないので試合数を 2400 に増やした（オーナー決定 案B・2026-11-23）。
        Assert.True(flameGap is > 0.0 and < 0.80, $"剛腕の失点がバランス型から外れすぎ（{flameGap:+0.00;-0.00}・少し弱い＝正であること）: " + text);
    }

    /// <summary>
    /// ★issue #14 ①④: 本格派は<b>自力で</b>アウトを取る（奪三振が明確に多い）ため守備力への依存が小さく、
    /// 技巧派・軟投派は打たせて取る（インプレー打球が多い）ため失点が守備力に大きく左右される。
    /// 「守備型チームは技巧派が生きる／守備が穴なら本格派が要る」という編成の駆け引きの土台を固定する。
    /// </summary>
    [Fact]
    [Trait("Category", "Heavy")]   // 型3種×（守備が弱い8000試合＋強い1500試合）のフルエンジン実測
    public void PowerPitchers_StrikeOutMore_AndDependLessOnDefense()
    {
        const int games = 1500;
        // 奪三振率の差は1500試合だと約0.24ポイント揺れる。実力値は対軟投派 3.2〜3.4・対技巧派 2.7〜2.8（14000試合・2026-12-30）で、
        // 3.0・2.5 の境目に揺れだけで触れた。線は変えず、奪三振率を見る側の試合数で解く
        const int strikeoutGames = 8000;
        const int weakDefense = 20;
        const int strongDefense = 90;
        var ctx = YamlContext();

        var power = MeasureArchetype(PitcherArchetype.Power, ctx, strikeoutGames, weakDefense);
        var powerStrong = MeasureArchetype(PitcherArchetype.Power, ctx, games, strongDefense);
        var finesse = MeasureArchetype(PitcherArchetype.Finesse, ctx, strikeoutGames, weakDefense);
        var finesseStrong = MeasureArchetype(PitcherArchetype.Finesse, ctx, games, strongDefense);
        var softToss = MeasureArchetype(PitcherArchetype.SoftToss, ctx, strikeoutGames, weakDefense);
        var softTossStrong = MeasureArchetype(PitcherArchetype.SoftToss, ctx, games, strongDefense);

        // ① 速球＝空振りが取れる: 本格派の奪三振率が技巧派・軟投派を明確に上回る。
        // 対技巧派は 0.03→0.025（issue #2445・オーナー決定 2026-12-21）: 抜けた変化球は制球の低い本格派ほど多く、
        // 三振が少し多めに減る（実測 1500試合: 23.00% vs 19.91% ＝ +3.09 → 22.29% vs 19.39% ＝ +2.90）。
        // 抜ける前から余裕は 0.09 しか無かった。本格派が約15%多く三振を取る関係は残っている。
        Assert.True(power.StrikeoutRate > finesse.StrikeoutRate + 0.025,
            $"本格派の奪三振率が技巧派を上回らない: {power.StrikeoutRate:P2} vs {finesse.StrikeoutRate:P2}");
        Assert.True(power.StrikeoutRate > softToss.StrikeoutRate + 0.03,
            $"本格派の奪三振率が軟投派を上回らない: {power.StrikeoutRate:P2} vs {softToss.StrikeoutRate:P2}");

        // ④ 打たせて取る＝守備依存: 守備を振ったときの失点変化が本格派より大きい。
        var powerSwing = power.RunsAllowed - powerStrong.RunsAllowed;
        var contactSwing = ((finesse.RunsAllowed - finesseStrong.RunsAllowed)
            + (softToss.RunsAllowed - softTossStrong.RunsAllowed)) / 2.0;
        Assert.True(contactSwing > powerSwing + 0.10,
            $"打たせて取る型の守備依存が本格派より大きくない: 技巧/軟投{contactSwing:F3} vs 本格{powerSwing:F3}");
    }

    /// <summary>
    /// ★issue #908: 剛腕は「四球も三振も多い」＝試合が荒れる。精密機械は四球が少ない。
    /// 実測（2026-11-14・Lv68・1200試合）: 基準 K17.8%/BB6.9% ／ 剛腕 K27.1%/BB10.3% ／ 精密機械 K13.2%/BB6.0%。
    /// 持ち球は実際の投手と同じ一覧・同じ重みの抽選（issue #3255）: 全員を「スライダー＋フォーク」に固定すると、フォークの三振が
    /// もともと三振の少ない基準の投手にほど大きく乗り、実際の試合には無い条件で差が縮む（固定で4.7pt・抽選で5.4pt）。
    /// </summary>
    [Fact]
    [Trait("Category", "Heavy")]   // 型3種×800試合のフルエンジン実測
    public void Flamethrowers_WalkAndStrikeOutMore_PinpointsWalkLess()
    {
        var ctx = YamlContext();
        // 800試合だと奪三振率の差の揺れが約0.35ポイントあり、実力値 5.7ポイント（8000試合・2026-12-30）でも 5.0 の境目に触れた。線は変えず試合数で解く
        const int games = 3200;
        var balanced = MeasureRates(PitcherArchetype.Balanced, ctx, games);
        var flame = MeasureRates(PitcherArchetype.Flamethrower, ctx, games);
        var pin = MeasureRates(PitcherArchetype.Pinpoint, ctx, games);
        Assert.True(flame.K > balanced.K + 0.05, $"剛腕の奪三振率 {flame.K:P1} vs 基準 {balanced.K:P1}");
        Assert.True(flame.Bb > balanced.Bb + 0.015, $"剛腕の四球率 {flame.Bb:P1} vs 基準 {balanced.Bb:P1}");
        Assert.True(pin.Bb < balanced.Bb - 0.005, $"精密機械の四球率 {pin.Bb:P1} vs 基準 {balanced.Bb:P1}");
    }

    private static (double K, double Bb) MeasureRates(PitcherArchetype a, GameContext ctx, int games, int baseLv = 68)
    {
        var (av, ac, ast, ar) = PitcherArchetypes.Apply(a, baseLv, baseLv, baseLv, baseLv, new PitcherArchetypeCoefficients());
        int L(double x) => (int)MathUtil.Clamp(System.Math.Round(x), 10, 99);
        long k = 0, bb = 0, bf = 0;
        System.Threading.Tasks.Parallel.For(0, games,
            () => (K: 0L, Bb: 0L, Bf: 0L),
            (i, _, local) =>
            {
                var mine = FixedTeam(L(av), L(ac), L(ast), L(ar), "自", repertoire: DrawnRepertoire(L(ar), i));
                var foe = FixedTeam(baseLv, baseLv, baseLv, baseLv, "敵", repertoire: DrawnRepertoire(baseLv, i + 500_000));
                var r = GameEngine.Play(foe, mine, ctx, new Xoshiro256Random((ulong)(i * 7919 + 13)));
                foreach (var line in r.HomePitching) { local.K += line.StrikeOuts; local.Bb += line.Walks; local.Bf += line.BattersFaced; }
                return local;
            },
            local =>
            {
                System.Threading.Interlocked.Add(ref k, local.K);
                System.Threading.Interlocked.Add(ref bb, local.Bb);
                System.Threading.Interlocked.Add(ref bf, local.Bf);
            });
        return ((double)k / bf, (double)bb / bf);
    }

    /// <summary>ストレート＋変化球2つ。球種は実際の投手と同じ一覧・同じ重みで引き、ランクはそろえる（game ごとに決まる）。</summary>
    private static PitchSlot[] DrawnRepertoire(int rankLv, int game)
    {
        var c = new RosterCoefficients();
        var rng = new Xoshiro256Random((ulong)(game * 104_729 + 7));
        var pool = new List<PitchType>(PitchSlot.BreakingTypes);
        var slots = new List<PitchSlot> { PitchSlot.FastballOf(rankLv) };
        for (var k = 0; k < 2; k++)
        {
            var i = ProspectGenerator.WeightedIndex(pool, c, rng.NextDouble());
            slots.Add(new PitchSlot { Type = pool[i], Power = rankLv, Sharpness = rankLv });
            pool.RemoveAt(i);
        }
        return slots.ToArray();
    }

    // 能力を指定した投手＋固定打線のチーム（実測の対照条件をそろえるため）。repertoire を渡さなければスライダー＋フォーク。
    private static Team FixedTeam(
        int velLv, int ctrlLv, int stamLv, int rankLv, string name, int defenseLv = 55, PitchSlot[]? repertoire = null)
    {
        Player Bat(FieldPosition pos) => new()
        {
            Name = pos.ToString(), Position = pos,
            Contact = 55, Power = 55, LaunchTendency = 50, Discipline = 55,
            Speed = 55, ArmStrength = defenseLv, ThrowAccuracy = defenseLv,
            Fielding = defenseLv, Catching = defenseLv,
            Bunt = 55, Steal = 55, Baserunning = 55,
        };
        var pitcher = new Player
        {
            Name = name + "P", Position = FieldPosition.Pitcher,
            Contact = 30, Power = 30, LaunchTendency = 50, Discipline = 50,
            Speed = 50, ArmStrength = 50, ThrowAccuracy = 50, Fielding = defenseLv, Catching = defenseLv,
            Bunt = 50, Steal = 50, Baserunning = 50,
            Pitching = new PitcherAttributes
            {
                MaxVelocityKmh = PitcherAttributes.VelocityKmhFromLevel(velLv),
                Control = ctrlLv,
                StaminaPitches = PitcherAttributes.StaminaPitchesFromLevel(stamLv),
                PitchRank = rankLv,
                Repertoire = repertoire ?? new[]
                {
                    PitchSlot.FastballOf(rankLv),
                    new PitchSlot { Type = PitchType.Slider, Power = rankLv, Sharpness = rankLv },
                    new PitchSlot { Type = PitchType.Fork, Power = rankLv, Sharpness = rankLv },
                },
            },
        };
        var order = new List<Player>
        {
            Bat(FieldPosition.Catcher), Bat(FieldPosition.FirstBase),
            Bat(FieldPosition.SecondBase), Bat(FieldPosition.ThirdBase),
            Bat(FieldPosition.Shortstop), Bat(FieldPosition.LeftField),
            Bat(FieldPosition.CenterField), Bat(FieldPosition.RightField),
            pitcher,
        };
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = new[] { pitcher with { Name = name + "R1" }, pitcher with { Name = name + "R2" } },
        };
    }

    [Fact]
    public void Sample_IsDeterministic()
    {
        var c = new PitcherArchetypeCoefficients();
        var a = PitcherArchetypes.Sample(new Xoshiro256Random(99), c);
        var b = PitcherArchetypes.Sample(new Xoshiro256Random(99), c);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Labels_AreJapanese()
    {
        Assert.Equal("本格派", PitcherArchetypes.Label(PitcherArchetype.Power));
        Assert.Equal("技巧派", PitcherArchetypes.Label(PitcherArchetype.Finesse));
        Assert.Equal("軟投派", PitcherArchetypes.Label(PitcherArchetype.SoftToss));
        Assert.Equal("バランス型", PitcherArchetypes.Label(PitcherArchetype.Balanced));
    }
}
