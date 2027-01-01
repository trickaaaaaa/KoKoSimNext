using KokoSim.Engine.Analytics.Metrics;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace KokoSim.Config;

/// <summary>統計回帰の許容帯（1指標）。</summary>
public sealed record Band(double Min, double Max)
{
    public bool Contains(double v) => v >= Min && v <= Max;
}

/// <summary>data/balance-targets.yaml の Phase 1（1万打席）許容帯。</summary>
public sealed record BalanceTargets
{
    public required Band BattingAverage { get; init; }
    public required Band StrikeoutRate { get; init; }
    public required Band WalkRate { get; init; }
    public required Band HomeRunRate { get; init; }

    // ===== 長打の量と配分（Issue #24）。塁打数を幾何と走力から決めるようにした結果の帯 =====
    /// <summary>長打率 SLG。</summary>
    public Band Slugging { get; init; } = new(0.320, 0.480);
    /// <summary>二塁打率（打席あたり）。</summary>
    /// <remarks>下限 0.035→0.032（2026-12-07 オーナー承認・issue #2142。seed 7 で 3.41%）。</remarks>
    public Band DoubleRate { get; init; } = new(0.032, 0.065);
    /// <summary>三塁打率（打席あたり）。</summary>
    public Band TripleRate { get; init; } = new(0.002, 0.015);
    /// <summary>二塁打÷本塁打。長打の「種類の配分」が壊れていないことを直接見る指標（実野球はおよそ2〜2.5）。</summary>
    public Band DoublesPerHomeRun { get; init; } = new(2, 9);
}

/// <summary>Phase 2（試合）の許容帯。</summary>
public sealed record GameTargets
{
    public required Band RunsPerTeam { get; init; }
    public required Band PitchesPerGame { get; init; }
    public required Band MinutesPerGame { get; init; }
    public required Band InningsPerGame { get; init; }
    /// <summary>本塁クロスプレー憤死/試合の参考帯（設計書12 §3 F2, Q9）。広め＝得点帯と競合させない warn 相当。</summary>
    /// <remarks>上限 0.50→0.55（2026-12-07 オーナー承認・issue #2142。CI seed42 0.501）。</remarks>
    public Band HomePlayOutsPerGame { get; init; } = new(0.12, 0.55);
    /// <summary>
    /// 単打の二塁走者が還る率（機会の中）のアウト数別の帯（issue #2333・2026-12-13 オーナー決定）。
    /// 目標は 0アウト5割・1アウト6割・2アウト8割（MLB 2000〜2006 の 41%/53%/76% より、高校は外野の肩が弱いぶん少し高め）。
    /// </summary>
    public Band SingleSecondScoresNoOut { get; init; } = new(0.40, 0.62);
    public Band SingleSecondScoresOneOut { get; init; } = new(0.52, 0.74);
    public Band SingleSecondScoresTwoOut { get; init; } = new(0.68, 0.88);
    /// <summary>単打の二塁走者が三塁で止まった率（機会の中・アウト数別, issue #2368）。</summary>
    public Band SingleSecondHeldNoOut { get; init; } = new(0.34, 0.56);
    public Band SingleSecondHeldOneOut { get; init; } = new(0.19, 0.41);
    public Band SingleSecondHeldTwoOut { get; init; } = new(0.05, 0.25);
    /// <summary>三塁憤死/試合の参考帯（単打の一塁→三塁レース, Issue #89, 設計書12 §3.5）。広め＝warn 相当。</summary>
    public Band ThirdPlayOutsPerGame { get; init; } = new(0.02, 0.45);
    /// <summary>併殺打/試合の参考帯（両軍計。GIDP, Issue #369。物理レース化後。実測≈1.06）。</summary>
    public Band DoublePlayPerGame { get; init; } = new(0.9, 1.80);

    /// <summary>失策数/試合（両軍計）。乱数生成母平均≈3.4（弱小裾の大量失策込み・中央値C50同士は≈2.4）。issue #123で新設。</summary>
    public Band ErrorsPerGame { get; init; } = new(1.8, 3.6);

    /// <summary>外野失策シェア（外野失策÷全失策。issue #532）。修正前0.393＝フライ捕球に難度が無かった。実野球はおよそ1割。</summary>
    public Band OutfieldErrorShare { get; init; } = new(0.05, 0.22);

    // ===== design-14 第1段（P1）新プレー発生率/試合（両軍計）。采配Brain不要＝無指示でも発生する常時系 =====
    public Band FieldersChoicePerGame { get; init; } = new(0.10, 1.35);
    public Band DroppedThirdStrikePerGame { get; init; } = new(0.02, 0.40);
    /// <summary>失策連鎖/試合。失策総数に比例するため issue #123 で 0.02〜0.40 → 0.10〜0.80 へ拡張。</summary>
    public Band ErrorExtraAdvancePerGame { get; init; } = new(0.10, 0.80);
    /// <summary>暴投・パスボール/試合の参考帯（design-14 P2-8, 設計書15 Phase D-3）。</summary>
    public Band WildPitchPerGame { get; init; } = new(0.15, 1.00);
}

/// <summary>design-14 第1段（P1）のうち采配Brain（KokoSim.Balance の GameSimulation --tactics）が
/// 盗塁/敬遠を選ばない限り発生しないプレーの許容帯。games_10k_tactics セクション。</summary>
public sealed record GameTacticsTargets
{
    public required Band RunsPerTeam { get; init; }
    public Band IntentionalWalkPerGame { get; init; } = new(0.01, 0.3);
    public Band DoubleStealThirdBreakPerGame { get; init; } = new(0.0, 0.05);
    /// <summary>一・二塁の重盗を仕掛けた回数/試合（両軍計・issue #2430）。</summary>
    public Band DoubleStealPerGame { get; init; } = new(0.005, 0.05);
    /// <summary>単独盗塁（二盗・三盗・本盗計）の企図/試合。issue steal-thresholds-unreachable（2026-08-27）:
    /// 采配閾値が解決式の到達可能上限を超えていて長らく実質0件だった。
    /// 今の実測は1チーム 1.48／1.49 回/試合（#2169 後・2000試合×seed42/7）。#838 のオーナー目標（1チーム1.0〜2.0回/試合）。
    /// この帯だけ両軍計ではなく**1チームあたり**で測る（<c>GameSimStats.StealAttemptsPerTeamGame</c>）。
    /// 経緯は data/balance-targets.yaml の steal_attempt_per_game を見る。</summary>
    public Band StealAttemptPerGame { get; init; } = new(1.0, 2.0);
    /// <summary>単独盗塁の成功率。解決式（<see cref="Match.Game.StealResolver"/>）の今の実測は 73.0／74.6%
    /// （#2169 後・2000試合×seed42/7）。下限を 0.60 に上げ、成功率4割台の「損な盗塁」で赤になるようにした（#2702）。
    /// 経緯は data/balance-targets.yaml の steal_attempt_per_game を見る。</summary>
    public Band StealSuccessRate { get; init; } = new(0.60, 0.80);
    // 1球采配（設計書15 Phase C-2）: 追い込まれ矯正/3-0待て/決め球切替の影響を最も受ける指標。
    public Band StrikeoutRate { get; init; } = new(0.13, 0.23);
    public Band WalkRate { get; init; } = new(0.06, 0.11);
    /// <summary>死球率（打席あたり・issue #3434）。実際の夏の地方大会は約2.5%。この条件では 3.5% と高めに出る（経緯は data/balance-targets.yaml）。</summary>
    public Band HitByPitchRate { get; init; } = new(0.025, 0.045);
    public Band HomeRunRate { get; init; } = new(0.003, 0.01);
    /// <summary>バント経路の封殺率（ForceOutAtSecond/Third/Home合算）。打球の物理レースで処理点・処理時刻・
    /// 処理野手を決めるようになった（issue #1092）。オーナー決定（2026-11-17）: 高校野球の犠打企図あたり
    /// 封殺5〜10%・内野安打5〜10%・残りが犠打成功（70〜80%）＋小フライ/ファウルで打席継続。</summary>
    public Band BuntForceOutRate { get; init; } = new(0.04, 0.13);
    /// <summary>バント経路の犠打成功率（打者アウト・走者進塁）。オーナー決定の目安70〜80%（issue #1092）。</summary>
    public Band SacrificeBuntSuccessRate { get; init; } = new(0.68, 0.82);
    /// <summary>1チーム1試合の犠打（スクイズは含まない・issue #3435）。</summary>
    public Band SacrificeHitsPerTeam { get; init; } = new(1.15, 1.70);
    /// <summary>バント経路の内野安打率（オールセーフ含む）。オーナー決定の目安5〜10%（issue #1092）。</summary>
    public Band BuntInfieldHitRate { get; init; } = new(0.025, 0.11);
    /// <summary>スクイズでボールが実際にプレーされたときの三塁走者の本塁封殺率。同上、ゆるいスモークテスト帯。</summary>
    public Band SqueezeRunnerOutAtHomeRate { get; init; } = new(0.0, 0.05);
}

/// <summary>
/// 県内の寡占（issue prefecture-dominance・2026-08-18）。集計モデル（ChampionsOnly＝実ゲームの他県裏試合と同じ部品）で
/// 全国4000校×20年を回し、49地区それぞれの「最多優勝校の優勝回数」の分布を固定する。帯4本は大会も勢力図も測らないので、
/// 「同じ校が27大会連続優勝」は帯が全部緑のまま起きた。現実の県（20年で最多校 5〜7回・聖光学院/明徳級で13〜16）に寄せる。
/// </summary>
public sealed record NationDominanceTargets
{
    /// <summary>49地区の最多優勝校の回数（20年）の中央値。校正前 8〜9。</summary>
    public Band MaxChampionCountMedian { get; init; } = new(3, 7);
    /// <summary>最多優勝校が10回以上（20年の半分）の地区数。校正前 15〜17/49。</summary>
    public Band RegionsWithTenPlus { get; init; } = new(0, 8);
    /// <summary>49地区の最多優勝校の回数の最大（一強の尾）。校正前 19〜20（＝20年全部）。</summary>
    public Band MaxChampionCountMax { get; init; } = new(0, 17);
    /// <summary>県1位の圧縮後の強さ vs 2位（初期）の単試合勝率＝集計モデルの平均。校正前 0.85 前後。</summary>
    public Band TopTwoWinProbabilityMean { get; init; } = new(0.55, 0.78);
}

/// <summary>
/// コールドあり（県大会の決勝以外と同じ MercyRuleEnabled）での自校の負け方（issue #983・OPEN-QUESTIONS Q29）。
/// 既存の帯はすべて9回制の測定でコールドを一度も回していない。<b>係数は動かさず、悪くなったら気づけるようにする見張り</b>。
/// 自校＝ProspectGenerator の開始直後ロスターを先攻に置く（<see cref="LowTierTargets"/> と同じ経路）。
/// </summary>
public sealed record LowTierMercyTargets
{
    /// <summary>自校がコールドで負ける率（ほぼ互角の相手＝強度40）。</summary>
    // issue #2057（2026-12-07・オーナー承認）: 上限 0.12→0.15。main でも 9.9–10.7%・#2057 は 10.1–11.7%、コールド勝ちも同じく増えている（data/balance-targets.yaml 参照）。
    public Band MercyLossRateVsE40 { get; init; } = new(0.02, 0.15);
    /// <summary>自校がコールドで負ける率（強度45）。issue の例＝「E(45) 相手のコールド負け ≤15%」。</summary>
    public Band MercyLossRateVsE45 { get; init; } = new(0.05, 0.23);   // #2056: 上限 20→22%・#3495: 22→23%（2026-12-30 オーナー承認）（第1陣 #2043 全体の上限）／#2066: 22→23%（乱数の揺れ・main でも際）／#2118: 23→22% に戻した（σ を下げた後 5シード最大 18.8%）
    /// <summary>自校がコールドで負ける率（1ティア上＝強度50）。</summary>
    public Band MercyLossRateVsD50 { get; init; } = new(0.12, 0.38);
    /// <summary>自校が完封されたコールドで負ける率（「8−0」型・強度45）。</summary>
    public Band MercyShutoutLossRateVsE45 { get; init; } = new(0.01, 0.07);
}

/// <summary>
/// 低ティア・非対称マッチの許容帯（issue #536 / #578 Step 4・tiers_low セクション）。
///
/// <para>既存4帯は「平均的なチーム同士」だけを測っているので、格差マッチの体験は帯が全部緑のまま壊れる
/// （#536 の実測）。ここが守るのは<b>体験そのもの</b>＝開始直後の自校が格上に完封される率と、
/// 表示1ティアあたりの得点の落ち方。</para>
/// </summary>
public sealed record LowTierTargets
{
    /// <summary>自校の得点（ほぼ互角の相手＝強度40）。</summary>
    public Band ManagerRunsVsE40 { get; init; } = new(5, 9.0);   // #2054: 8.0→8.5／#2118: 8.5→8.0 に戻した（σ を下げた後 5シード最大 7.21）／#2250: 8.0→9.0（2026-12-10 オーナー判断・5シード最大 8.46）
    /// <summary>自校の得点（1ティア上＝強度50）。</summary>
    public Band ManagerRunsVsD50 { get; init; } = new(2.8, 5.4);
    /// <summary>自校の得点（2ティア上＝強度60）。</summary>
    /// <remarks>下限 1.6→1.5（2026-12-06 オーナー承認・issue #2131。seed2024 で 1.53）→1.6 へ戻した（2026-12-07 オーナー承認・issue #2142）。</remarks>
    public Band ManagerRunsVsC60 { get; init; } = new(1.6, 3.6);
    /// <summary>自校が完封される率（1ティア上）。校正前 0.212。</summary>
    /// <remarks>上限 0.20→0.14（2026-12-07 オーナー承認・issue #2142。満初速の折れ線と内野手の加速 6.0 で 2000試合 11.7%）。</remarks>
    public Band ManagerShutoutRateVsD50 { get; init; } = new(0.02, 0.14);
    /// <summary>自校が完封される率（2ティア上）。校正前 0.403。</summary>
    /// <remarks>上限 0.32→0.34（2026-12-06 オーナー承認・issue #2131。seed2024 で 32.3%）→0.32 へ戻した（2026-12-07 オーナー承認・issue #2142。2000試合 26.8%）。</remarks>
    public Band ManagerShutoutRateVsC60 { get; init; } = new(0.08, 0.32);
    /// <summary>表示1ティア（強度10ポイント）ごとの得点比＝勾配。校正前 0.42 / 校正後 0.61–0.67。</summary>
    /// <remarks>下限 0.52→0.50（2026-12-06 オーナー承認・issue #2131。seed2024 で 0.516）→0.52 へ戻した（2026-12-07 オーナー承認・issue #2142）。</remarks>
    public Band RunsRatioPerTier { get; init; } = new(0.48, 0.80);   // #2250: 0.52→0.48（2026-12-10 オーナー判断・5シード最小 0.506）
}

/// <summary>
/// 投打差の格子（issue matchup-gap-saturation-k-rate・matchup_grid セクション）。
/// <c>atbat_10k</c> は平均同士（N(50,12)）しか測らず、A/S投手 vs E/F打線の裾（24奪三振試合）が帯を全部緑のまま通る。
/// 格子は Balance の <c>AtBatSimulation.RunMatchupGrid</c>（投手=球速/制球/キレ同レベル・打者=ミート/選球眼同レベル）。
/// </summary>
public sealed record MatchupGridTargets
{
    /// <summary>A投手(80) vs F打者(30) の K%。線形時 65%（歴史的試合が平均になる）→ soft-cap 後 ≈44%。</summary>
    public Band StrikeoutRateP80B30 { get; init; } = new(0.30, 0.48);
    /// <summary>A投手(80) vs E打者(45) の K%。</summary>
    public Band StrikeoutRateP80B45 { get; init; } = new(0.28, 0.46);
    /// <summary>S投手(90) vs F打者(30) の K%（裾の天井）。</summary>
    public Band StrikeoutRateP90B30 { get; init; } = new(0.32, 0.52);
    /// <summary>互角（P50 vs B45）の K%＝飽和が互角近傍を動かしていないこと。</summary>
    public Band StrikeoutRateP50B45 { get; init; } = new(0.15, 0.28);
    /// <summary>F投手(35) vs B打者(75) の被打率（逆側の裾。パワー50固定）。</summary>
    public Band AverageP35B75 { get; init; } = new(0.26, 0.44);
    /// <summary>A投手(80) vs F打者(30) の被打率（格下でも「当たれば飛ぶ」余地）。</summary>
    public Band AverageP80B30 { get; init; } = new(0.110, 0.220);
    /// <summary>A投手(80) vs F打者(30) の BB%（下限＝四球が消えない。issue walk-rate-floor-vs-elite-pitcher）。</summary>
    public Band WalkRateP80B30 { get; init; } = new(0.02, 0.08);
    /// <summary>S投手(90) vs B打者(75) の BB%。</summary>
    public Band WalkRateP90B75 { get; init; } = new(0.03, 0.13);
    /// <summary>互角（P50 vs B45）の BB%＝隅狙いが互角近傍を動かしていないこと。</summary>
    public Band WalkRateP50B45 { get; init; } = new(0.06, 0.10);
}

/// <summary>
/// 期待する向き。Up＝能力を上げると増える／Down＝減る／Invariant＝変わらない（指標の期待だけ・issue #2119。
/// 効かないはずの所＝例: 腕の振りは対ストレートの空振り PC7@G15 を動かさない、を yaml で見張る）。
/// </summary>
public enum SensitivityDirection { Up, Down, Invariant }

/// <summary>片側（攻撃＝自軍得点／守備＝相手得点）の期待。<see cref="MinRuns"/>＝20→80 で期待する向きに最低これだけ動く。</summary>
public sealed record SideExpectation(SensitivityDirection Expect, double MinRuns);

/// <summary>
/// 指標の期待（設計書25 段階3）。<see cref="Min"/>＝20→80 で期待する向きに最低これだけ動く（指標の単位＝率なら 0.05＝5ポイント）。
/// 指標は能力を変えたチームを1人として数える（打者の指標＝そのチームが打ったとき、投手の指標＝そのチームの投手が投げたとき）。
/// <para><see cref="SensitivityDirection.Invariant"/>（不変・issue #2119）は <see cref="Min"/> を使わず、20→80 の差の絶対値が
/// <see cref="MaxAbs"/> 以下であることを期待する（yaml は <c>{ expect: invariant, max_abs: … }</c>）。</para>
/// </summary>
public sealed record MetricExpectation(SensitivityDirection Expect, double Min, double MaxAbs = 0)
{
    /// <summary>「変わらない」の期待か。向きを読む検査（段の逆転・組み合わせ・読み取りの主指標）はこの期待を飛ばす。</summary>
    public bool IsInvariant => Expect == SensitivityDirection.Invariant;

    /// <summary>不変の期待（20→80 の差の絶対値が <paramref name="maxAbs"/> 以下）。</summary>
    public static MetricExpectation Invariant(double maxAbs) => new(SensitivityDirection.Invariant, 0, maxAbs);
}

/// <summary>1能力の期待。無い側は検査しない。</summary>
public sealed record AbilityExpectation
{
    public SideExpectation? Offense { get; init; }
    public SideExpectation? Defense { get; init; }
    /// <summary>指標の期待（鍵＝MetricCatalog の指標 Id）。</summary>
    public IReadOnlyDictionary<string, MetricExpectation> Metrics { get; init; } = new Dictionary<string, MetricExpectation>();
    /// <summary>能力感度（Heavy）でこの能力を測る試合数（yaml の <c>games:</c>・issue #2216）。null＝検査の既定（1000）。
    /// 一番きわどい判定の余裕が 3σ 残る最小の試合数を段（250/500/750/1000）に切り上げた値。余裕は <c>ability-sweep --margins</c> で出す。</summary>
    public int? Games { get; init; }
}

/// <summary>既知の不具合で今は満たせない項目（除外リスト）。直ったら外す＝外し忘れは検査が赤くする。</summary>
public sealed record KnownDefect(string Ability, string Side, int Issue, string Note);

/// <summary>
/// 能力の組み合わせの1組（設計書25 段階5・<c>pairs:</c>）。鍵は台帳の Id。<c>opponent:</c> を前に付けると、
/// その能力を能力を変えたチームの<b>相手側</b>に当てる（例: <c>opponent:pitcher_velocity</c>＝相手投手の最速）。
/// </summary>
public sealed record AbilityPairSpec(string A, string B)
{
    /// <summary>相手側を表す接頭辞。</summary>
    public const string OpponentPrefix = "opponent:";

    /// <summary>known_defects の鍵（<c>a+b</c>）。</summary>
    public string Key => A + "+" + B;

    /// <summary>この組で向きを判定しないところ（野球として正しい逆向き・理由つき）。レポートには値を出したまま「対象外」と書く。</summary>
    public IReadOnlyList<PairExemption> Exempt { get; init; } = Array.Empty<PairExemption>();

    /// <summary>この組の1隅あたりの試合数（yaml の <c>games:</c>・issue #2216）。null＝検査の既定（500）。</summary>
    public int? Games { get; init; }
}

/// <summary>
/// 組の判定から外す1か所（<c>pairs[].exempt</c>）。<see cref="Ability"/> は組の a か b の鍵、<see cref="Measure"/> は
/// <c>offense</c>／<c>defense</c>／<c>metric:指標Id</c>、<see cref="PartnerHigh"/> は相方の水準（yaml では <c>partner: low|high</c>）。
/// </summary>
public sealed record PairExemption(string Ability, string Measure, bool PartnerHigh, string Reason);

/// <summary>
/// 極端な値の健全範囲（設計書25 段階5・<c>extremes:</c>）。台帳の能力を表示1／99にしたチームと全員50のチームを戦わせ、
/// <b>どちらのチームの</b>打率・K%・BB%・本塁打率・1試合の得点もこの範囲に収まる（壊れた値＝NaN・全員三振・毎打席本塁打を捕まえる網）。
/// </summary>
public sealed record ExtremeTargets
{
    public Band BattingAverage { get; init; } = new(0, 1);
    public Band StrikeoutRate { get; init; } = new(0, 1);
    public Band WalkRate { get; init; } = new(0, 1);
    public Band HomeRunRate { get; init; } = new(0, 1);
    public Band RunsPerGame { get; init; } = new(0, 100);
    /// <summary>全能力を同時に極端にしたチームの範囲（<c>all:</c>）。無ければ上の範囲をそのまま使う。</summary>
    public ExtremeTargets? All { get; init; }
}

/// <summary>能力感度の期待（issue #840・ability_sensitivity セクション）。</summary>
public sealed record AbilitySensitivityTargets
{
    /// <summary>隣り合う水準の比較で許す雑音幅[点]（最速の梯子の逆転判定）。</summary>
    public double NoiseRuns { get; init; } = 0.25;
    public IReadOnlyDictionary<string, AbilityExpectation> Abilities { get; init; }
        = new Dictionary<string, AbilityExpectation>();
    public IReadOnlyList<KnownDefect> KnownDefects { get; init; } = Array.Empty<KnownDefect>();
    /// <summary>最速100→150km/h で相手得点が最低これだけ下がる。</summary>
    public double VelocityLadderMinDrop { get; init; } = 0.5;
    /// <summary>変化球なし→変化球2本で相手得点が最低これだけ下がる。</summary>
    public double RepertoireMinDrop { get; init; } = 0.3;
    /// <summary>
    /// 「効いていない」の検査（設計書25 §2.4）から外す能力（鍵＝台帳の Id → 理由）。均一チーム同士では効く状況が無い
    /// （効く場面＝掃引の場面で測る）、効きが1000試合の揺れより小さい、効きが指標に無い量（継投の回数・失策）に出る、のどれか。
    /// 理由の無い指定は読み込みで拒む。
    /// </summary>
    public IReadOnlyDictionary<string, string> InertExempt { get; init; } = new Dictionary<string, string>();
    /// <summary>組み合わせで測る能力の組（設計書25 段階5）。</summary>
    public IReadOnlyList<AbilityPairSpec> Pairs { get; init; } = Array.Empty<AbilityPairSpec>();
    /// <summary>極端な値の健全範囲（設計書25 段階5）。無ければ極端な値の検査はしない。</summary>
    public ExtremeTargets? Extremes { get; init; }
    /// <summary>極端な値の1条件あたりの試合数（yaml の <c>extremes.games</c>・issue #2216）。null＝検査の既定（200）。</summary>
    public int? ExtremeGames { get; init; }
    /// <summary>極端な値で、既定と違う試合数で測る能力（yaml の <c>extremes.games_by_ability</c>・鍵＝台帳の Id か <c>all</c>）。</summary>
    public IReadOnlyDictionary<string, int> ExtremeGamesByAbility { get; init; } = new Dictionary<string, int>();
}

/// <summary>
/// 尖った型の1行（設計書25 段階7・issue #2065・<c>growth_shape.archetypes</c>）。<see cref="High"/>／<see cref="Low"/> は台帳の Id で、
/// 母集団の中で上位／下位 <see cref="GrowthShapeTargets.Quantile"/> に入る選手をこの型と数える。<see cref="Focus"/> はこの型を伸ばす
/// 集中育成のメニュー名（<c>TrainingMenu</c>。複数なら等分）。
/// </summary>
public sealed record GrowthArchetypeSpec(string Id, string Label, IReadOnlyList<string> High, IReadOnlyList<string> Low,
    IReadOnlyList<string> Focus);

/// <summary>相関の見張り（表示のみ・設計書25 段階7）。<see cref="Baseline"/> に無い台帳の Id＝後から足した能力だけが将来の赤の対象。</summary>
public sealed record CorrelationWatch(double MaxAbsR, double MaxRise, IReadOnlyList<string> Baseline);

/// <summary>育成の形の期待（設計書25 段階7・issue #2065・<c>growth_shape</c> セクション）。</summary>
public sealed record GrowthShapeTargets
{
    /// <summary>型の上位／下位の幅（0.25＝上位25%・下位25%）。</summary>
    public double Quantile { get; init; } = 0.25;
    /// <summary>残る割合（卒業時の割合 ÷ 入学時の割合）の下限。</summary>
    public double MinSurvival { get; init; } = 0.5;
    public CorrelationWatch CorrelationWatch { get; init; } = new(0.7, 0.3, Array.Empty<string>());
    public IReadOnlyList<GrowthArchetypeSpec> Archetypes { get; init; } = Array.Empty<GrowthArchetypeSpec>();
    /// <summary>長所に集中とお任せの強さの差の基準（issue #2086）。null＝検査しない。</summary>
    public FocusVsAutoTarget? FocusVsAuto { get; init; }
}

/// <summary>
/// 長所に集中（メニュー1つだけ）とお任せの勝率差（集中 − お任せ・全員50の基準チームとの対戦）の基準（issue #2086・設計書25 段階7）。
/// <see cref="Seeds"/> の平均の差の絶対値が <see cref="MaxWinGap"/> 以下なら合格。
/// </summary>
public sealed record FocusVsAutoTarget(double MaxWinGap, int Schools, int GamesPerSchool, IReadOnlyList<ulong> Seeds);

public static class BalanceTargetsLoader
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    public static BalanceTargets LoadFromFile(string path) => Parse(File.ReadAllText(path));

    public static BalanceTargets Parse(string yaml)
    {
        var a = Root(yaml).Atbat10k ?? throw new InvalidDataException("atbat_10k セクションがありません。");
        var d = new BalanceTargets { BattingAverage = default!, StrikeoutRate = default!, WalkRate = default!, HomeRunRate = default! };
        return new BalanceTargets
        {
            BattingAverage = Req(a.BattingAverage, "atbat_10k.batting_average"),
            StrikeoutRate = Req(a.StrikeoutRate, "atbat_10k.strikeout_rate"),
            WalkRate = Req(a.WalkRate, "atbat_10k.walk_rate"),
            HomeRunRate = Req(a.HomeRunRate, "atbat_10k.home_run_rate"),
            Slugging = a.Slugging?.ToBand() ?? d.Slugging,
            DoubleRate = a.DoubleRate?.ToBand() ?? d.DoubleRate,
            TripleRate = a.TripleRate?.ToBand() ?? d.TripleRate,
            DoublesPerHomeRun = a.DoublesPerHomeRun?.ToBand() ?? d.DoublesPerHomeRun,
        };
    }

    public static GameTargets LoadGameFromFile(string path) => ParseGame(File.ReadAllText(path));

    public static GameTargets ParseGame(string yaml)
    {
        var g = Root(yaml).Games10k ?? throw new InvalidDataException("games_10k セクションがありません。");
        var d = new GameTargets { RunsPerTeam = default!, PitchesPerGame = default!, MinutesPerGame = default!, InningsPerGame = default! };
        return new GameTargets
        {
            RunsPerTeam = Req(g.RunsPerTeam, "games_10k.runs_per_team"),
            PitchesPerGame = Req(g.PitchesPerGame, "games_10k.pitches_per_game"),
            MinutesPerGame = Req(g.MinutesPerGame, "games_10k.minutes_per_game"),
            InningsPerGame = Req(g.InningsPerGame, "games_10k.innings_per_game"),
            HomePlayOutsPerGame = g.HomePlayOutsPerGame?.ToBand() ?? d.HomePlayOutsPerGame,
            SingleSecondScoresNoOut = g.SingleSecondScoresNoOut?.ToBand() ?? d.SingleSecondScoresNoOut,
            SingleSecondScoresOneOut = g.SingleSecondScoresOneOut?.ToBand() ?? d.SingleSecondScoresOneOut,
            SingleSecondScoresTwoOut = g.SingleSecondScoresTwoOut?.ToBand() ?? d.SingleSecondScoresTwoOut,
            SingleSecondHeldNoOut = g.SingleSecondHeldNoOut?.ToBand() ?? d.SingleSecondHeldNoOut,
            SingleSecondHeldOneOut = g.SingleSecondHeldOneOut?.ToBand() ?? d.SingleSecondHeldOneOut,
            SingleSecondHeldTwoOut = g.SingleSecondHeldTwoOut?.ToBand() ?? d.SingleSecondHeldTwoOut,
            ThirdPlayOutsPerGame = g.ThirdPlayOutsPerGame?.ToBand() ?? d.ThirdPlayOutsPerGame,
            DoublePlayPerGame = g.DoublePlayPerGame?.ToBand() ?? d.DoublePlayPerGame,
            ErrorsPerGame = g.ErrorsPerGame?.ToBand() ?? d.ErrorsPerGame,
            OutfieldErrorShare = g.OutfieldErrorShare?.ToBand() ?? d.OutfieldErrorShare,
            FieldersChoicePerGame = g.FieldersChoicePerGame?.ToBand() ?? d.FieldersChoicePerGame,
            DroppedThirdStrikePerGame = g.DroppedThirdStrikePerGame?.ToBand() ?? d.DroppedThirdStrikePerGame,
            ErrorExtraAdvancePerGame = g.ErrorExtraAdvancePerGame?.ToBand() ?? d.ErrorExtraAdvancePerGame,
            WildPitchPerGame = g.WildPitchPerGame?.ToBand() ?? d.WildPitchPerGame,
        };
    }

    /// <summary>
    /// 夏場の天候（気温）モデル有効時の許容帯（Issue #120, games_10k_summer セクション）。
    /// 一般帯（games_10k）を土台に、games_10k_summer で上書きできるのは得点・球数・イニングの3つだけ（未指定は一般帯を流用）。
    /// ほかの指標を書くと束縛で例外になる（GamesSummerDto）。
    /// </summary>
    public static GameTargets LoadGameSummerFromFile(string path) => ParseGameSummer(File.ReadAllText(path));

    public static GameTargets ParseGameSummer(string yaml)
    {
        var baseTargets = ParseGame(yaml);
        var s = Root(yaml).Games10kSummer;
        if (s is null) return baseTargets;
        return baseTargets with
        {
            RunsPerTeam = s.RunsPerTeam?.ToBand() ?? baseTargets.RunsPerTeam,
            PitchesPerGame = s.PitchesPerGame?.ToBand() ?? baseTargets.PitchesPerGame,
            InningsPerGame = s.InningsPerGame?.ToBand() ?? baseTargets.InningsPerGame,
        };
    }

    public static GameTacticsTargets LoadGameTacticsFromFile(string path) => ParseGameTactics(File.ReadAllText(path));

    public static GameTacticsTargets ParseGameTactics(string yaml)
    {
        var g = Root(yaml).Games10kTactics
            ?? throw new InvalidDataException("games_10k_tactics セクションがありません。");
        var d = new GameTacticsTargets { RunsPerTeam = default! };
        return new GameTacticsTargets
        {
            RunsPerTeam = Req(g.RunsPerTeam, "games_10k_tactics.runs_per_team"),
            IntentionalWalkPerGame = g.IntentionalWalkPerGame?.ToBand() ?? d.IntentionalWalkPerGame,
            DoubleStealThirdBreakPerGame = g.DoubleStealThirdBreakPerGame?.ToBand() ?? d.DoubleStealThirdBreakPerGame,
            DoubleStealPerGame = g.DoubleStealPerGame?.ToBand() ?? d.DoubleStealPerGame,
            StealAttemptPerGame = g.StealAttemptPerGame?.ToBand() ?? d.StealAttemptPerGame,
            StealSuccessRate = g.StealSuccessRate?.ToBand() ?? d.StealSuccessRate,
            StrikeoutRate = g.StrikeoutRate?.ToBand() ?? d.StrikeoutRate,
            WalkRate = g.WalkRate?.ToBand() ?? d.WalkRate,
            HitByPitchRate = g.HitByPitchRate?.ToBand() ?? d.HitByPitchRate,
            HomeRunRate = g.HomeRunRate?.ToBand() ?? d.HomeRunRate,
            BuntForceOutRate = g.BuntForceOutRate?.ToBand() ?? d.BuntForceOutRate,
            SacrificeBuntSuccessRate = g.SacrificeBuntSuccessRate?.ToBand() ?? d.SacrificeBuntSuccessRate,
            SacrificeHitsPerTeam = g.SacrificeHitsPerTeam?.ToBand() ?? d.SacrificeHitsPerTeam,
            BuntInfieldHitRate = g.BuntInfieldHitRate?.ToBand() ?? d.BuntInfieldHitRate,
            SqueezeRunnerOutAtHomeRate = g.SqueezeRunnerOutAtHomeRate?.ToBand() ?? d.SqueezeRunnerOutAtHomeRate,
        };
    }

    public static AbilitySensitivityTargets LoadAbilitySensitivityFromFile(string path)
        => ParseAbilitySensitivity(File.ReadAllText(path));

    public static AbilitySensitivityTargets ParseAbilitySensitivity(string yaml)
    {
        var t = Root(yaml).AbilitySensitivity;
        if (t is null) return new AbilitySensitivityTargets();
        var d = new AbilitySensitivityTargets();

        static SideExpectation? Side(SideDto? s, string where)
        {
            if (s is null) return null;
            var dir = s.Expect?.ToLowerInvariant() switch
            {
                "up" => SensitivityDirection.Up,
                "down" => SensitivityDirection.Down,
                _ => throw new InvalidDataException($"ability_sensitivity.{where}.expect は up か down: '{s.Expect}'"),
            };
            // 下限の書き忘れ・書き間違い（min と取り違え等）は黙って0にせず弾く（0は明記すれば今も通る・issue #3090）。
            if (s.MinRuns is not { } minRuns)
                throw new InvalidDataException($"ability_sensitivity.{where}: up／down には min_runs（期待する向きに最低これだけ動く得点）が要る");
            return new SideExpectation(dir, minRuns);
        }

        // 指標の期待: up／down は min（期待する向きに最低これだけ動く）、invariant は max_abs（差の絶対値の上限・issue #2119）。
        // 取り違え（invariant に min・up に max_abs）は黙って無視せず弾く。
        static MetricExpectation Metric(MetricDto m, string where)
        {
            if (m.Expect?.ToLowerInvariant() == "invariant")
            {
                if (m.Min is not null)
                    throw new InvalidDataException($"ability_sensitivity.{where}: invariant は min でなく max_abs で書く");
                if (m.MaxAbs is not { } maxAbs || !(maxAbs > 0))
                    throw new InvalidDataException($"ability_sensitivity.{where}: invariant には正の max_abs（20→80 の差の絶対値の上限）が要る");
                return MetricExpectation.Invariant(maxAbs);
            }
            var dir = m.Expect?.ToLowerInvariant() switch
            {
                "up" => SensitivityDirection.Up,
                "down" => SensitivityDirection.Down,
                _ => throw new InvalidDataException($"ability_sensitivity.{where}.expect は up か down か invariant: '{m.Expect}'"),
            };
            if (m.MaxAbs is not null)
                throw new InvalidDataException($"ability_sensitivity.{where}: max_abs は invariant だけに書く（up／down は min）");
            if (m.Min is not { } min)
                throw new InvalidDataException($"ability_sensitivity.{where}: up／down には min（期待する向きに最低これだけ動く値）が要る");
            return new MetricExpectation(dir, min);
        }

        // 試合数（issue #2216）: 書いたなら正の整数。
        static int? Games(int? g, string where)
            => g is { } n && n <= 0 ? throw new InvalidDataException($"ability_sensitivity.{where}: 試合数は正の整数（{n}）") : g;

        var catalog = MetricCatalog.Default;
        var abilities = new Dictionary<string, AbilityExpectation>();
        foreach (var (id, a) in t.Abilities ?? new Dictionary<string, AbilityDto>())
        {
            var metrics = new Dictionary<string, MetricExpectation>();
            foreach (var (metricId, m) in a.Metrics ?? new Dictionary<string, MetricDto>())
            {
                // 「指標×切り口」のキー（例 PC7@G16・設計書25 §2.3）は指標の番号と切り口の両方を確かめる。
                if (!catalog.Definitions.Any(x => x.Id == MetricKeys.MetricIdOf(metricId)))
                    throw new InvalidDataException($"ability_sensitivity.{id}.metrics.{metricId}: MetricCatalog に無い指標 Id");
                try { MetricKeys.Parse(metricId); }
                catch (ArgumentException e) { throw new InvalidDataException($"ability_sensitivity.{id}.metrics.{metricId}: {e.Message}"); }
                metrics[metricId] = Metric(m, $"{id}.metrics.{metricId}");
            }
            abilities[id] = new AbilityExpectation
            {
                Offense = Side(a.Offense, id + ".offense"),
                Defense = Side(a.Defense, id + ".defense"),
                Metrics = metrics,
                Games = Games(a.Games, $"abilities.{id}.games"),
            };
        }
        var exempt = new Dictionary<string, string>();
        foreach (var (id, reason) in t.InertExempt ?? new Dictionary<string, string>())
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidDataException($"ability_sensitivity.inert_exempt.{id}: 理由が要る");
            exempt[id] = reason;
        }
        var pairs = new List<AbilityPairSpec>();
        foreach (var p in t.Pairs ?? new List<PairDto>())
        {
            if (string.IsNullOrWhiteSpace(p.A) || string.IsNullOrWhiteSpace(p.B))
                throw new InvalidDataException("ability_sensitivity.pairs: a と b が要る");
            var spec = new AbilityPairSpec(p.A.Trim(), p.B.Trim());
            var exempts = new List<PairExemption>();
            foreach (var x in p.Exempt ?? new List<PairExemptDto>())
            {
                var ability = x.Ability?.Trim() ?? "";
                if (ability != spec.A && ability != spec.B)
                    throw new InvalidDataException($"ability_sensitivity.pairs.{spec.Key}.exempt: ability は a か b（{ability}）");
                var measure = x.Measure?.Trim() ?? "";
                if (measure != "offense" && measure != "defense" && !measure.StartsWith("metric:", StringComparison.Ordinal))
                    throw new InvalidDataException($"ability_sensitivity.pairs.{spec.Key}.exempt: measure は offense／defense／metric:指標Id（{measure}）");
                var partner = x.Partner?.Trim();
                if (partner != "low" && partner != "high")
                    throw new InvalidDataException($"ability_sensitivity.pairs.{spec.Key}.exempt: partner は low か high（{partner}）");
                if (string.IsNullOrWhiteSpace(x.Reason))
                    throw new InvalidDataException($"ability_sensitivity.pairs.{spec.Key}.exempt: 理由が要る");
                exempts.Add(new PairExemption(ability, measure, partner == "high", x.Reason.Trim()));
            }
            pairs.Add(spec with { Exempt = exempts, Games = Games(p.Games, $"pairs.{spec.Key}.games") });
        }
        static ExtremeTargets? Extremes(ExtremesDto? e)
        {
            if (e is null) return null;
            if (e.All is { } all && (all.Games is not null || all.GamesByAbility is not null))
                throw new InvalidDataException("ability_sensitivity.extremes.all: 試合数は extremes.games／games_by_ability（鍵 all）に書く");
            var x = new ExtremeTargets();
            return new ExtremeTargets
            {
                BattingAverage = e.BattingAverage?.ToBand() ?? x.BattingAverage,
                StrikeoutRate = e.StrikeoutRate?.ToBand() ?? x.StrikeoutRate,
                WalkRate = e.WalkRate?.ToBand() ?? x.WalkRate,
                HomeRunRate = e.HomeRunRate?.ToBand() ?? x.HomeRunRate,
                RunsPerGame = e.RunsPerGame?.ToBand() ?? x.RunsPerGame,
                All = Extremes(e.All),
            };
        }
        var extremes = Extremes(t.Extremes);
        var extremeGamesByAbility = new Dictionary<string, int>();
        foreach (var (id, g) in t.Extremes?.GamesByAbility ?? new Dictionary<string, int>())
            extremeGamesByAbility[id] = Games(g, $"extremes.games_by_ability.{id}")!.Value;
        return new AbilitySensitivityTargets
        {
            Pairs = pairs,
            Extremes = extremes,
            ExtremeGames = Games(t.Extremes?.Games, "extremes.games"),
            ExtremeGamesByAbility = extremeGamesByAbility,
            NoiseRuns = t.NoiseRuns ?? d.NoiseRuns,
            Abilities = abilities,
            KnownDefects = (t.KnownDefects ?? new List<KnownDefectDto>())
                .Select(k => new KnownDefect(k.Ability ?? "", k.Side ?? "", k.Issue, k.Note ?? ""))
                .ToList(),
            VelocityLadderMinDrop = t.VelocityLadderMinDrop ?? d.VelocityLadderMinDrop,
            RepertoireMinDrop = t.RepertoireMinDrop ?? d.RepertoireMinDrop,
            InertExempt = exempt,
        };
    }

    public static GrowthShapeTargets LoadGrowthShapeFromFile(string path) => ParseGrowthShape(File.ReadAllText(path));

    public static GrowthShapeTargets ParseGrowthShape(string yaml)
    {
        var t = Root(yaml).GrowthShape;
        if (t is null) return new GrowthShapeTargets();
        var d = new GrowthShapeTargets();
        var archetypes = new List<GrowthArchetypeSpec>();
        foreach (var a in t.Archetypes ?? new List<GrowthArchetypeDto>())
        {
            if (string.IsNullOrWhiteSpace(a.Id))
                throw new InvalidDataException("growth_shape.archetypes: id が要る");
            if ((a.High?.Count ?? 0) + (a.Low?.Count ?? 0) < 2)
                throw new InvalidDataException($"growth_shape.archetypes.{a.Id}: high と low を合わせて2つ以上要る（尖りは2つの能力の差）");
            if ((a.Focus?.Count ?? 0) == 0)
                throw new InvalidDataException($"growth_shape.archetypes.{a.Id}: focus（集中育成のメニュー）が要る");
            archetypes.Add(new GrowthArchetypeSpec(a.Id.Trim(), a.Label ?? a.Id,
                a.High ?? new List<string>(), a.Low ?? new List<string>(), a.Focus!));
        }
        var w = t.CorrelationWatch;
        return new GrowthShapeTargets
        {
            Quantile = t.Quantile ?? d.Quantile,
            MinSurvival = t.MinSurvival ?? d.MinSurvival,
            CorrelationWatch = w is null
                ? d.CorrelationWatch
                : new CorrelationWatch(w.MaxAbsR ?? d.CorrelationWatch.MaxAbsR, w.MaxRise ?? d.CorrelationWatch.MaxRise,
                    w.Baseline ?? new List<string>()),
            Archetypes = archetypes,
            FocusVsAuto = t.FocusVsAuto is { } f
                ? new FocusVsAutoTarget(
                    f.MaxWinGap ?? throw new InvalidDataException("growth_shape.focus_vs_auto: max_win_gap が要る"),
                    f.Schools ?? 400, f.GamesPerSchool ?? 10,
                    f.Seeds is { Count: > 0 } seeds ? seeds : new List<ulong> { 42UL })
                : null,
        };
    }

    public static LowTierTargets LoadLowTierFromFile(string path) => ParseLowTier(File.ReadAllText(path));

    public static LowTierTargets ParseLowTier(string yaml)
    {
        var t = Root(yaml).TiersLow;
        if (t is null) return new LowTierTargets();
        var d = new LowTierTargets();
        return new LowTierTargets
        {
            ManagerRunsVsE40 = t.ManagerRunsVsE40?.ToBand() ?? d.ManagerRunsVsE40,
            ManagerRunsVsD50 = t.ManagerRunsVsD50?.ToBand() ?? d.ManagerRunsVsD50,
            ManagerRunsVsC60 = t.ManagerRunsVsC60?.ToBand() ?? d.ManagerRunsVsC60,
            ManagerShutoutRateVsD50 = t.ManagerShutoutRateVsD50?.ToBand() ?? d.ManagerShutoutRateVsD50,
            ManagerShutoutRateVsC60 = t.ManagerShutoutRateVsC60?.ToBand() ?? d.ManagerShutoutRateVsC60,
            RunsRatioPerTier = t.RunsRatioPerTier?.ToBand() ?? d.RunsRatioPerTier,
        };
    }

    public static LowTierMercyTargets LoadLowTierMercyFromFile(string path) => ParseLowTierMercy(File.ReadAllText(path));

    public static LowTierMercyTargets ParseLowTierMercy(string yaml)
    {
        var t = Root(yaml).TiersLowMercy;
        if (t is null) return new LowTierMercyTargets();
        var d = new LowTierMercyTargets();
        return new LowTierMercyTargets
        {
            MercyLossRateVsE40 = t.MercyLossRateVsE40?.ToBand() ?? d.MercyLossRateVsE40,
            MercyLossRateVsE45 = t.MercyLossRateVsE45?.ToBand() ?? d.MercyLossRateVsE45,
            MercyLossRateVsD50 = t.MercyLossRateVsD50?.ToBand() ?? d.MercyLossRateVsD50,
            MercyShutoutLossRateVsE45 = t.MercyShutoutLossRateVsE45?.ToBand() ?? d.MercyShutoutLossRateVsE45,
        };
    }

    public static MatchupGridTargets LoadMatchupGridFromFile(string path) => ParseMatchupGrid(File.ReadAllText(path));

    public static MatchupGridTargets ParseMatchupGrid(string yaml)
    {
        var t = Root(yaml).MatchupGrid;
        if (t is null) return new MatchupGridTargets();
        var d = new MatchupGridTargets();
        return new MatchupGridTargets
        {
            StrikeoutRateP80B30 = t.StrikeoutRateP80B30?.ToBand() ?? d.StrikeoutRateP80B30,
            StrikeoutRateP80B45 = t.StrikeoutRateP80B45?.ToBand() ?? d.StrikeoutRateP80B45,
            StrikeoutRateP90B30 = t.StrikeoutRateP90B30?.ToBand() ?? d.StrikeoutRateP90B30,
            StrikeoutRateP50B45 = t.StrikeoutRateP50B45?.ToBand() ?? d.StrikeoutRateP50B45,
            AverageP35B75 = t.AverageP35B75?.ToBand() ?? d.AverageP35B75,
            AverageP80B30 = t.AverageP80B30?.ToBand() ?? d.AverageP80B30,
            WalkRateP80B30 = t.WalkRateP80B30?.ToBand() ?? d.WalkRateP80B30,
            WalkRateP90B75 = t.WalkRateP90B75?.ToBand() ?? d.WalkRateP90B75,
            WalkRateP50B45 = t.WalkRateP50B45?.ToBand() ?? d.WalkRateP50B45,
        };
    }

    public static NationDominanceTargets LoadNationDominanceFromFile(string path) => ParseNationDominance(File.ReadAllText(path));

    public static NationDominanceTargets ParseNationDominance(string yaml)
    {
        var t = Root(yaml).NationDominance;
        if (t is null) return new NationDominanceTargets();
        var d = new NationDominanceTargets();
        return new NationDominanceTargets
        {
            MaxChampionCountMedian = t.MaxChampionCountMedian?.ToBand() ?? d.MaxChampionCountMedian,
            RegionsWithTenPlus = t.RegionsWithTenPlus?.ToBand() ?? d.RegionsWithTenPlus,
            MaxChampionCountMax = t.MaxChampionCountMax?.ToBand() ?? d.MaxChampionCountMax,
            TopTwoWinProbabilityMean = t.TopTwoWinProbabilityMean?.ToBand() ?? d.TopTwoWinProbabilityMean,
        };
    }

    private static RootDto Root(string yaml)
    {
        var root = Deserializer.Deserialize<RootDto>(yaml)
            ?? throw new InvalidDataException("balance-targets.yaml が空です。");
        ValidateBands(root, "");
        return root;
    }

    /// <summary>必須の帯。無ければ鍵の名前つきで止める（NullReferenceException にしない）。</summary>
    private static Band Req(BandDto? b, string key)
        => b?.ToBand() ?? throw new InvalidDataException($"{key} がありません。");

    /// <summary>
    /// 書いてある帯は min と max の両方が要り、min &lt;= max であること（片方の書き忘れが 0 になって通るのを防ぐ）。
    /// セクション配下の BandDto を反射で全部回し、鍵の名前（例 games_10k.runs_per_team）つきで例外にする。
    /// </summary>
    private static void ValidateBands(object? dto, string path)
    {
        if (dto is null) return;
        foreach (var prop in dto.GetType().GetProperties())
        {
            var v = prop.GetValue(dto);
            if (v is null) continue;
            var yamlName = prop.GetCustomAttributes(typeof(YamlMemberAttribute), false)
                               .OfType<YamlMemberAttribute>().FirstOrDefault()?.Alias
                           ?? UnderscoredNamingConvention.Instance.Apply(prop.Name);
            var key = path.Length == 0 ? yamlName : path + "." + yamlName;
            if (v is BandDto band)
            {
                if (band.Min is null || band.Max is null)
                    throw new InvalidDataException($"{key}: min と max の両方が要る（{(band.Min is null ? "min" : "max")} がありません）。");
                if (band.Min > band.Max)
                    throw new InvalidDataException($"{key}: min が max より大きい（min={band.Min}, max={band.Max}）。");
            }
            else if (prop.PropertyType.DeclaringType == typeof(BalanceTargetsLoader))
            {
                ValidateBands(v, key);
            }
        }
    }

    private sealed class RootDto
    {
        [YamlMember(Alias = "atbat_10k")]
        public AtBatDto? Atbat10k { get; set; }

        [YamlMember(Alias = "games_10k")]
        public GamesDto? Games10k { get; set; }

        [YamlMember(Alias = "games_10k_tactics")]
        public GamesTacticsDto? Games10kTactics { get; set; }

        [YamlMember(Alias = "games_10k_summer")]
        public GamesSummerDto? Games10kSummer { get; set; }

        [YamlMember(Alias = "tiers_low")]
        public TiersLowDto? TiersLow { get; set; }
        [YamlMember(Alias = "tiers_low_mercy")]
        public TiersLowMercyDto? TiersLowMercy { get; set; }

        [YamlMember(Alias = "matchup_grid")]
        public MatchupGridDto? MatchupGrid { get; set; }

        [YamlMember(Alias = "nation_dominance")]
        public NationDominanceDto? NationDominance { get; set; }

        [YamlMember(Alias = "ability_sensitivity")]
        public AbilitySensitivityDto? AbilitySensitivity { get; set; }

        [YamlMember(Alias = "growth_shape")]
        public GrowthShapeDto? GrowthShape { get; set; }
    }

    private sealed class GrowthShapeDto
    {
        public double? Quantile { get; set; }
        public double? MinSurvival { get; set; }
        public CorrelationWatchDto? CorrelationWatch { get; set; }
        public List<GrowthArchetypeDto>? Archetypes { get; set; }
        public FocusVsAutoDto? FocusVsAuto { get; set; }
    }

    private sealed class FocusVsAutoDto
    {
        public double? MaxWinGap { get; set; }
        public int? Schools { get; set; }
        public int? GamesPerSchool { get; set; }
        public List<ulong>? Seeds { get; set; }
    }

    private sealed class CorrelationWatchDto
    {
        [YamlMember(Alias = "max_abs_r")]
        public double? MaxAbsR { get; set; }
        public double? MaxRise { get; set; }
        public List<string>? Baseline { get; set; }
    }

    private sealed class GrowthArchetypeDto
    {
        public string? Id { get; set; }
        public string? Label { get; set; }
        public List<string>? High { get; set; }
        public List<string>? Low { get; set; }
        public List<string>? Focus { get; set; }
    }

    private sealed class AbilitySensitivityDto
    {
        public double? NoiseRuns { get; set; }
        public Dictionary<string, AbilityDto>? Abilities { get; set; }
        public List<KnownDefectDto>? KnownDefects { get; set; }
        public double? VelocityLadderMinDrop { get; set; }
        public double? RepertoireMinDrop { get; set; }
        public Dictionary<string, string>? InertExempt { get; set; }
        public List<PairDto>? Pairs { get; set; }
        public ExtremesDto? Extremes { get; set; }
    }

    private sealed class PairDto
    {
        public string? A { get; set; }
        public string? B { get; set; }
        public List<PairExemptDto>? Exempt { get; set; }
        public int? Games { get; set; }
    }

    private sealed class PairExemptDto
    {
        public string? Ability { get; set; }
        public string? Measure { get; set; }
        public string? Partner { get; set; }
        public string? Reason { get; set; }
    }

    private sealed class ExtremesDto
    {
        public BandDto? BattingAverage { get; set; }
        public BandDto? StrikeoutRate { get; set; }
        public BandDto? WalkRate { get; set; }
        public BandDto? HomeRunRate { get; set; }
        public BandDto? RunsPerGame { get; set; }
        public ExtremesDto? All { get; set; }
        public int? Games { get; set; }
        public Dictionary<string, int>? GamesByAbility { get; set; }
    }

    private sealed class AbilityDto
    {
        public SideDto? Offense { get; set; }
        public SideDto? Defense { get; set; }
        public Dictionary<string, MetricDto>? Metrics { get; set; }
        public int? Games { get; set; }
    }

    private sealed class MetricDto
    {
        public string? Expect { get; set; }
        public double? Min { get; set; }
        public double? MaxAbs { get; set; }
    }

    private sealed class SideDto
    {
        public string? Expect { get; set; }
        public double? MinRuns { get; set; }
    }

    private sealed class KnownDefectDto
    {
        public string? Ability { get; set; }
        public string? Side { get; set; }
        public int Issue { get; set; }
        public string? Note { get; set; }
    }

    private sealed class NationDominanceDto
    {
        public BandDto? MaxChampionCountMedian { get; set; }
        public BandDto? RegionsWithTenPlus { get; set; }
        public BandDto? MaxChampionCountMax { get; set; }
        public BandDto? TopTwoWinProbabilityMean { get; set; }
    }

    private sealed class MatchupGridDto
    {
        public BandDto? StrikeoutRateP80B30 { get; set; }
        public BandDto? StrikeoutRateP80B45 { get; set; }
        public BandDto? StrikeoutRateP90B30 { get; set; }
        public BandDto? StrikeoutRateP50B45 { get; set; }
        public BandDto? AverageP35B75 { get; set; }
        public BandDto? AverageP80B30 { get; set; }
        public BandDto? WalkRateP80B30 { get; set; }
        public BandDto? WalkRateP90B75 { get; set; }
        public BandDto? WalkRateP50B45 { get; set; }
    }

    private sealed class TiersLowMercyDto
    {
        public BandDto? MercyLossRateVsE40 { get; set; }
        public BandDto? MercyLossRateVsE45 { get; set; }
        public BandDto? MercyLossRateVsD50 { get; set; }
        public BandDto? MercyShutoutLossRateVsE45 { get; set; }
    }

    private sealed class TiersLowDto
    {
        public BandDto? ManagerRunsVsE40 { get; set; }
        public BandDto? ManagerRunsVsD50 { get; set; }
        public BandDto? ManagerRunsVsC60 { get; set; }
        public BandDto? ManagerShutoutRateVsD50 { get; set; }
        public BandDto? ManagerShutoutRateVsC60 { get; set; }
        public BandDto? RunsRatioPerTier { get; set; }
    }

    private sealed class AtBatDto
    {
        public BandDto? BattingAverage { get; set; }
        public BandDto? StrikeoutRate { get; set; }
        public BandDto? WalkRate { get; set; }
        public BandDto? HomeRunRate { get; set; }
        public BandDto? Slugging { get; set; }
        public BandDto? DoubleRate { get; set; }
        public BandDto? TripleRate { get; set; }
        // YAML 鍵は doubles_per_homerun（UnderscoredNamingConvention だと doubles_per_home_run になり束縛されず、
        // C#既定 1.30–2.60 が黙って使われていた。2026-08-18 に本塁打帯の再校正で発覚）。
        [YamlMember(Alias = "doubles_per_homerun")]
        public BandDto? DoublesPerHomeRun { get; set; }
    }

    /// <summary>
    /// games_10k_summer の受け皿。上書きできるのは得点・球数・イニングの3つだけ（読む側のテストがある帯だけ）。
    /// 型を GamesDto と分けてあるので、ほかの指標を書くと束縛の段階で赤になる（黙って捨てない。issue #3065）。
    /// </summary>
    private sealed class GamesSummerDto
    {
        public BandDto? RunsPerTeam { get; set; }
        public BandDto? PitchesPerGame { get; set; }
        public BandDto? InningsPerGame { get; set; }
    }

    private sealed class GamesDto
    {
        public BandDto? RunsPerTeam { get; set; }
        public BandDto? PitchesPerGame { get; set; }
        public BandDto? MinutesPerGame { get; set; }
        public BandDto? InningsPerGame { get; set; }
        public BandDto? HomePlayOutsPerGame { get; set; }
        public BandDto? SingleSecondScoresNoOut { get; set; }
        public BandDto? SingleSecondScoresOneOut { get; set; }
        public BandDto? SingleSecondScoresTwoOut { get; set; }
        public BandDto? SingleSecondHeldNoOut { get; set; }
        public BandDto? SingleSecondHeldOneOut { get; set; }
        public BandDto? SingleSecondHeldTwoOut { get; set; }
        public BandDto? ThirdPlayOutsPerGame { get; set; }
        public BandDto? DoublePlayPerGame { get; set; }
        public BandDto? ErrorsPerGame { get; set; }
        public BandDto? OutfieldErrorShare { get; set; }
        public BandDto? FieldersChoicePerGame { get; set; }
        public BandDto? DroppedThirdStrikePerGame { get; set; }
        public BandDto? ErrorExtraAdvancePerGame { get; set; }
        public BandDto? WildPitchPerGame { get; set; }
    }

    private sealed class GamesTacticsDto
    {
        public BandDto? RunsPerTeam { get; set; }
        public BandDto? IntentionalWalkPerGame { get; set; }
        public BandDto? DoubleStealThirdBreakPerGame { get; set; }
        public BandDto? DoubleStealPerGame { get; set; }
        public BandDto? StealAttemptPerGame { get; set; }
        public BandDto? StealSuccessRate { get; set; }
        public BandDto? StrikeoutRate { get; set; }
        public BandDto? WalkRate { get; set; }
        public BandDto? HitByPitchRate { get; set; }
        public BandDto? HomeRunRate { get; set; }
        public BandDto? BuntForceOutRate { get; set; }
        public BandDto? SacrificeBuntSuccessRate { get; set; }
        public BandDto? SacrificeHitsPerTeam { get; set; }
        public BandDto? BuntInfieldHitRate { get; set; }
        public BandDto? SqueezeRunnerOutAtHomeRate { get; set; }
    }

    private sealed class BandDto
    {
        public double? Min { get; set; }
        public double? Max { get; set; }
        // Root() の ValidateBands を通ったあとだけ呼ぶ（min／max は必ずある）。
        public Band ToBand() => new(Min!.Value, Max!.Value);
    }
}
