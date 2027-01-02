using System.Collections.Generic;
using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 低ティア・非対称マッチの統計回帰（issue #536 / #578 Step 4・不変条件#5）。
///
/// <para><b>既存4帯はここを守れない。</b> <c>games_10k</c> の入力は全能力 N(50,12) の
/// 「平均的なチーム同士」で、ティアも非対称マッチアップも入力に無い。実際 #536 では
/// 「開始直後の自校が1〜2ティア上に一方的にやられる（完封され率 21〜40%）」が
/// <b>帯を全部緑にしたまま</b>起きていた。しかも <see cref="Nation.StrengthTeamFactory"/> と
/// <see cref="ProspectGenerator"/> はどちらも既存4帯の経路を通らない
/// （メモ「帯はロスター生成を測っていない」）。</para>
///
/// <para>ここが守るのは<b>体験そのもの</b>＝実プレイと同じ組み合わせ（開始直後の自校 vs 相手校）での
/// 完封され率と、表示1ティアあたりの得点の落ち方。校正前（#578 着手前）の値は
/// D(50) 2.50点・21.2% ／ C(60) 1.39点・40.3% ／ 勾配0.42 で、下の帯を<b>3指標とも</b>外れる
/// ＝ティア圧縮を戻したり球速の価値を上げ過ぎたりすれば赤くなる。</para>
/// </summary>
[Trait("Category", "Heavy")]   // 自校 vs 3強度 × 400試合のフルエンジン実測（約20秒）
public sealed class LowTierRegressionTests
{
    /// <summary>ほぼ互角(40) / 1ティア上(50) / 2ティア上(60)。勾配は 40→50→60 の比で見る。</summary>
    private static readonly double[] Ladder = { 40.0, 50.0, 60.0 };

    /// <summary>D(50) の完封され率を判定する試合数（issue #2090。400試合だと揺れ ±1.8pt で、当時の上限 0.20 に余裕が無かった。いまの上限は 0.14）。</summary>
    private const int ShutoutGamesVsD50 = 2000;

    /// <summary>C(60) の完封され率を判定する試合数。400試合だと、10シードで 24.7〜31.2%（main）と揺れ、上限 0.32 の際に来る
    /// （平均 28.0%→28.5% しか動いていない変更で、seed2024 だけが 33.0% になった）。2000試合なら 28.0%／29.6%。</summary>
    private const int ShutoutGamesVsC60 = 2000;

    /// <summary>E(45) の完封コールド負け率を判定する試合数（issue #2983。800試合だとシードごとの揺れが ±1pt で、上限 0.07 の際を行き来した）。</summary>
    private const int MercyShutoutGamesVsE45 = 2000;

    /// <summary>E(45) 相手のコールド負け率を測る試合数（揺れ約0.6ポイント）。</summary>
    private const int MercyLossGamesVsE45 = 3200;
    private const int MercyLossGamesVsD50 = 3200;

    [Theory]
    [InlineData(42UL)]
    [InlineData(2024UL)]
    public void LowTierMatchups_StayWithinTargetBands(ulong seed)
    {
        var targets = BalanceTargetsLoader.LoadLowTierFromFile(
            TestData.Find("balance-targets.yaml"));
        var coeffPath = TestData.Find("coefficients.yaml");

        // レポート（out/tier-matchup-*.md）と同じ経路で測る＝帯が守るものと目で見るものを一致させる。
        var cells = TierMatchupSimulation.MeasureManagerLadder(
            games: 400, seed, coeffPath, new RosterCoefficients(), Ladder);

        var e40 = cells[0];
        var d50 = cells[1];
        var c60 = cells[2];

        Assert.True(targets.ManagerRunsVsE40.Contains(e40.AwayRunsPerGame),
            $"自校の得点 vs E(40) {e40.AwayRunsPerGame:F2} が帯外");
        Assert.True(targets.ManagerRunsVsD50.Contains(d50.AwayRunsPerGame),
            $"自校の得点 vs D(50) {d50.AwayRunsPerGame:F2} が帯外");
        Assert.True(targets.ManagerRunsVsC60.Contains(c60.AwayRunsPerGame),
            $"自校の得点 vs C(60) {c60.AwayRunsPerGame:F2} が帯外");

        // 体験の主指標。校正前は 21.2% / 40.3% で、どちらも帯の上限を大きく超える。
        // D(50) の完封され率だけは D(50) のセルを 2000試合で測り直して判定する（issue #2090・2026-12-06 オーナー決定）。
        // 400試合の揺れ ±1.8pt では当時の上限 0.20（いまは 0.14）に余裕が無く、特殊能力の抽選の並びが変わっただけで seed2024 が 20.75% で赤くなった
        // （同じ seed の main は 16.75%・2000試合なら seed7 で main 16.05%／#2090 後 16.35%）。2000試合なら揺れは ±0.8pt 程度。
        // 2000試合の実測（#2090 後）: seed2024 17.65%・得点 3.00／seed42 16.05%・得点 3.02。
        // セルのシードは強度ごとに独立（seed+9000+強度）なので、ほかのセル・得点の判定・勾配は 400試合のまま変わらない。
        var d50Wide = TierMatchupSimulation.MeasureManagerLadder(
            games: ShutoutGamesVsD50, seed, coeffPath, new RosterCoefficients(), new[] { 50.0 })[0];
        Assert.True(targets.ManagerShutoutRateVsD50.Contains(d50Wide.AwayShutoutRate),
            $"自校の完封され率 vs D(50) {d50Wide.AwayShutoutRate:P1}（{ShutoutGamesVsD50}試合）が帯外");
        // C(60) も同じ理由で 2000試合で測り直す（得点と勾配は 400試合のまま）。
        var c60Wide = TierMatchupSimulation.MeasureManagerLadder(
            games: ShutoutGamesVsC60, seed, coeffPath, new RosterCoefficients(), new[] { 60.0 })[0];
        Assert.True(targets.ManagerShutoutRateVsC60.Contains(c60Wide.AwayShutoutRate),
            $"自校の完封され率 vs C(60) {c60Wide.AwayShutoutRate:P1}（{ShutoutGamesVsC60}試合）が帯外");

        // 勾配＝表示1ティア（強度10ポイント）ごとの得点比。40→50 と 50→60 の平均で見る
        // （片方だけだと、その1マスの乱数の癖と勾配の変化が区別できない）。
        var ratio = 0.5 * (d50.AwayRunsPerGame / e40.AwayRunsPerGame
                           + c60.AwayRunsPerGame / d50.AwayRunsPerGame);
        Assert.True(targets.RunsRatioPerTier.Contains(ratio),
            $"1ティアあたりの得点比 {ratio:F3} が帯外（校正前 0.42・校正後 0.61–0.67）");
    }

    /// <summary>
    /// コールドありの負け方の見張り（issue #983・Q29）。上の帯も games_10k 系も9回制の測定で、実戦（県大会の決勝以外）の
    /// コールドを一度も回していない。係数は動かさず、E(45) 相手のコールド負けなどが悪化したら赤くなる。
    /// </summary>
    [Theory]
    [InlineData(42UL)]
    [InlineData(2024UL)]
    public void LowTierMercyMatchups_StayWithinTargetBands(ulong seed)
    {
        var targets = BalanceTargetsLoader.LoadLowTierMercyFromFile(
            TestData.Find("balance-targets.yaml"));
        var coeffPath = TestData.Find("coefficients.yaml");

        var cells = TierMatchupSimulation.MeasureManagerLadder(
            games: 800, seed, coeffPath, new RosterCoefficients(), new[] { 40.0 }, mercy: true);
        var e40 = cells[0];

        Assert.True(targets.MercyLossRateVsE40.Contains(e40.AwayMercyLossRate),
            $"自校のコールド負け率 vs E(40) {e40.AwayMercyLossRate:P1} が帯外");
        // E(45) だけは 3200試合で測り直す（2026-12-30 オーナー承認・#3495）。800試合だと1シードの揺れが1.2ポイントあり、
        // 実力値 21.5% でも seed2024 が 22.4% と揺れで上限をまたいだ。
        var e45Loss = TierMatchupSimulation.MeasureManagerLadder(
            games: MercyLossGamesVsE45, seed, coeffPath, new RosterCoefficients(), new[] { 45.0 }, mercy: true)[0];
        Assert.True(targets.MercyLossRateVsE45.Contains(e45Loss.AwayMercyLossRate),
            $"自校のコールド負け率 vs E(45) {e45Loss.AwayMercyLossRate:P1}（{MercyLossGamesVsE45}試合）が帯外");
        // D(50) も同じ理由で 3200試合で測り直す（#3677）。800試合×12シードの平均は main 35.5%→#3677 後 35.7% で変わらないのに、
        // 1シードの揺れが1.6ポイントあり、seed2024 が 36.5→38.4% と上限 38% をまたいだ。
        var d50Loss = TierMatchupSimulation.MeasureManagerLadder(
            games: MercyLossGamesVsD50, seed, coeffPath, new RosterCoefficients(), new[] { 50.0 }, mercy: true)[0];
        Assert.True(targets.MercyLossRateVsD50.Contains(d50Loss.AwayMercyLossRate),
            $"自校のコールド負け率 vs D(50) {d50Loss.AwayMercyLossRate:P1}（{MercyLossGamesVsD50}試合）が帯外");
        // 完封コールド負け率だけは E(45) のセルを 2000試合で測り直して判定する（issue #2983・2026-12-26 オーナー決定）。
        // 800試合×20シードの平均は #2983 の前後とも 4.7% だが、seed42 は 6.9%→7.6% と揺れで上限をまたいだ。
        // 2000試合の実測（#2983 後）: seed42 6.25%／seed2024 4.40%。セルのシードは強度ごとに独立なので、ほかの判定は変わらない。
        var e45Wide = TierMatchupSimulation.MeasureManagerLadder(
            games: MercyShutoutGamesVsE45, seed, coeffPath, new RosterCoefficients(), new[] { 45.0 }, mercy: true)[0];
        Assert.True(targets.MercyShutoutLossRateVsE45.Contains(e45Wide.AwayMercyShutoutLossRate),
            $"自校の完封コールド負け率 vs E(45) {e45Wide.AwayMercyShutoutLossRate:P1}（{MercyShutoutGamesVsE45}試合）が帯外");
    }

    /// <summary>
    /// 帯の意味を固定する: <b>表示→物理の効き（設計書21）を恒等に戻すと赤くなる</b>こと。帯を置いただけで実は何も
    /// 守っていない（どんな係数でも通る幅だった）という失敗を防ぐ回帰。
    /// 2026-08-19 以前は「ティア圧縮を外す」で同じことを確かめていたが、圧縮は恒等が既定になり、勾配を寝かせる役は
    /// <c>ability_effect</c>（全員対称）へ移ったので、寝かせない世界＝効き 1.0 で測る。
    /// </summary>
    [Fact]
    public void Bands_WouldCatch_TheUnmutedGradient()
    {
        var targets = BalanceTargetsLoader.LoadLowTierFromFile(
            TestData.Find("balance-targets.yaml"));
        var coeffPath = TestData.Find("coefficients.yaml");

        // 効き 1.0（寝かせない）＝設計書21 以前の物理層に戻した世界。生成は既定（圧縮恒等）のまま。
        var cells = TierMatchupSimulation.MeasureManagerLadder(
            games: 400, 42UL, coeffPath, new RosterCoefficients(), Ladder,
            effect: KokoSim.Engine.Players.AbilityEffectCoefficients.Identity);

        var failures = new List<string>();
        if (!targets.ManagerRunsVsD50.Contains(cells[1].AwayRunsPerGame)) failures.Add("得点vsD50");
        if (!targets.ManagerShutoutRateVsD50.Contains(cells[1].AwayShutoutRate)) failures.Add("完封され率vsD50");
        if (!targets.ManagerShutoutRateVsC60.Contains(cells[2].AwayShutoutRate)) failures.Add("完封され率vsC60");

        // 1つ以上（2026-11-13 オーナー判断・#859）。以前は2つ以上だったが、得点vsD50 は効きを外しても
        // 帯の下限 2.8 の際（main でも1200試合で 2.72〜2.76）に留まり、乱数の流れ次第で通る／落ちるだけだった。
        // 完封され率vsC60 は効きを外すと 54〜60%（上限32%）と大きく外れる＝見張りはこれで十分働く。
        Assert.True(failures.Count >= 1,
            "効きを恒等に戻しても帯が緑のまま＝帯が広すぎて何も守っていない。"
            + $"実測: 得点vsD50={cells[1].AwayRunsPerGame:F2} / 完封vsD50={cells[1].AwayShutoutRate:P1}"
            + $" / 完封vsC60={cells[2].AwayShutoutRate:P1}");
    }
}
