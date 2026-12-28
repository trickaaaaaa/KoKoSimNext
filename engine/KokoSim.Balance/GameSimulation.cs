using System.Globalization;
using System.Text;
using KokoSim.Config;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;

namespace KokoSim.Balance;

/// <summary>1万試合シミュレーションと得点分布・試合時間の集計（Phase 2 DoD）。</summary>
public static partial class GameSimulation
{
    // 試合時間の推定係数（1球あたり秒 ＋ ハーフイニングの合間）。
    private const double SecondsPerPitch = 22.0;
    private const double SecondsPerHalfInningBreak = 75.0;

    // 球種別集計（設計書15 Phase E-4）の配列長。PitchType enum の要素数。
    private static readonly int PitchTypeCount = System.Enum.GetValues(typeof(PitchType)).Length;

    // 守備位置別・フライ/ゴロ別の失策内訳（issue #532）用の配列長。FieldPosition enum の要素数。
    private static readonly int FieldPositionCount = System.Enum.GetValues(typeof(FieldPosition)).Length;

    // 外野の添字（外野失策シェアの分子）。
    private static readonly int[] OutfieldPositionIndices =
    {
        (int)FieldPosition.LeftField, (int)FieldPosition.CenterField, (int)FieldPosition.RightField,
    };

    private static readonly FieldPosition[] FieldSlots =
    {
        FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
        FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField,
        FieldPosition.CenterField, FieldPosition.RightField,
    };

    public sealed record Stats
    {
        public int Games { get; init; }
        public int[] RunsPerTeamHistogram { get; init; } = new int[30];
        public long TotalTeamRuns { get; init; }
        public long TotalPitches { get; init; }
        public long TotalInnings { get; init; }
        public int HomeWins { get; init; }
        public int Ties { get; init; }
        public int ExtraInningGames { get; init; }
        public int Shutouts { get; init; }

        // ===== 先攻/後攻を分けた集計（issue #536）=====
        // 既存の TotalTeamRuns / Shutouts は両軍を畳んだ値なので、**非対称マッチ**（格下 vs 格上）では
        // 「どちらが取れなかったのか」が消える。強度を指定して回す計測（teamFactory）はここを見る。
        /// <summary>先攻の総得点。</summary>
        public long TotalAwayTeamRuns { get; init; }
        /// <summary>後攻の総得点。</summary>
        public long TotalHomeTeamRuns { get; init; }
        /// <summary>先攻が0点に抑えられた試合数。</summary>
        public int AwayShutoutGames { get; init; }
        /// <summary>後攻が0点に抑えられた試合数。</summary>
        public int HomeShutoutGames { get; init; }
        /// <summary>先攻がコールドで負けた試合数（MercyRuleEnabled の試合だけ非0・Q29）。</summary>
        public int AwayMercyLossGames { get; init; }
        /// <summary>先攻が完封されたコールド負けの試合数（「8−0」型・Q29）。</summary>
        public int AwayMercyShutoutLossGames { get; init; }
        /// <summary>先攻がコールドで勝った試合数。</summary>
        public int AwayMercyWinGames { get; init; }
        /// <summary>先攻の総安打。</summary>
        public long TotalAwayHits { get; init; }
        /// <summary>後攻の総安打。</summary>
        public long TotalHomeHits { get; init; }
        public long TotalPitcherChanges { get; init; }
        public long TotalHomePlayOuts { get; init; }
        public long TotalThirdPlayOuts { get; init; }
        /// <summary>併殺打の総数（両軍計・全試合計。GIDP, Issue #369）。</summary>
        public long TotalDoublePlays { get; init; }
        /// <summary>失策総数（両軍計・全試合計。issue #123: 試合単位の失策率の校正用）。</summary>
        public long TotalErrors { get; init; }

        // ===== design-14 第1段（P1）新プレー発生数（両軍計・全試合計） =====
        public long TotalFieldersChoice { get; init; }
        public long TotalDroppedThirdStrike { get; init; }
        public long TotalErrorExtraAdvance { get; init; }
        /// <summary>失策の打席の走者アウト・捕球ミス時の二塁走者の帰趨（両軍計・全試合計。issue #903）。</summary>
        public long TotalErrorPlayRunnerOuts { get; init; }
        public long TotalCatchErrorSecondRunner { get; init; }
        public long TotalCatchErrorSecondRunnerOutAtThird { get; init; }
        public long TotalCatchErrorSecondRunnerHeld { get; init; }
        public long TotalIntentionalWalks { get; init; }
        public long TotalDoubleStealThirdBreaks { get; init; }
        public long TotalWildPitches { get; init; }
        public long TotalStealAttempts { get; init; }
        public long TotalStealSuccesses { get; init; }
        public long TotalStealThirdAttempts { get; init; }
        public long TotalStealThirdSuccesses { get; init; }
        /// <summary>一・二塁の重盗を仕掛けた球の数と、2人とも生きた球の数（issue #2430）。</summary>
        public long TotalDoubleStealAttempts { get; init; }
        public long TotalDoubleStealSuccesses { get; init; }
        public long TotalSacrificeBunts { get; init; }
        public long TotalSacrificeBuntSuccesses { get; init; }
        /// <summary>バント経路（犠打/セーフティ）での封殺（ForceOutAtSecond/Third/Home 合算,
        /// issue bunt-no-take-on-ball-pitches）。分母は<see cref="TotalSacrificeBunts"/>と同じ。</summary>
        public long TotalBuntForceOuts { get; init; }
        /// <summary>バント内野安打（オールセーフ含む, issue #1092）。分母は<see cref="TotalSacrificeBunts"/>と同じ。</summary>
        public long TotalBuntInfieldHits { get; init; }
        /// <summary>スクイズでボールが実際にプレーされた回数（ウエスト/ファウル/空振りは含まない）。</summary>
        public long TotalSqueezeBallInPlay { get; init; }
        /// <summary>スクイズでボールが実際にプレーされ、かつ三塁走者が本塁で刺された回数。</summary>
        public long TotalSqueezeRunnerOutAtHome { get; init; }
        /// <summary>1球采配（設計書15 Phase C）の帯校正用: 三振/四球/本塁打は1球判断の影響を最も受ける。</summary>
        public long TotalStrikeOuts { get; init; }
        /// <summary>三振のうち見逃し（最終球が振らずに入った CalledStrike）だったもの。見逃し三振率の調査用。
        /// useTacticsBrain=true のときだけ2ストライク時のForceSwing矯正が乗るため、useTacticsBrainの有無で
        /// この値を比較すると矯正の実効果が測れる。</summary>
        public long TotalLookingStrikeOuts { get; init; }
        /// <summary>見逃し三振の最終球のゾーン内の位置の内訳（issue #1967）。添字0=真ん中(縁への近さ&lt;1/3)・
        /// 1=中間(1/3〜2/3)・2=縁(2/3以上)、<see cref="Field.StrikeZone.EdgeProximity"/> を3分割。
        /// オーナー方針「見逃し三振は基本いいところに投げられた球」の実測用。</summary>
        public long[] LookingStrikeoutsByZoneThird { get; init; } = new long[3];
        /// <summary>2ストライクで来たゾーン内球の数（上と同じ3分割）。<see cref="TwoStrikeZoneTakesByThird"/> の分母。</summary>
        public long[] TwoStrikeZonePitchesByThird { get; init; } = new long[3];
        /// <summary>2ストライクで来たゾーン内球のうち見送り（CalledStrike）だった数（上と同じ3分割）。</summary>
        public long[] TwoStrikeZoneTakesByThird { get; init; } = new long[3];
        public long TotalWalks { get; init; }
        public long TotalHitBatters { get; init; }
        public long TotalHomeRuns { get; init; }
        public long TotalPlateAppearances { get; init; }

        /// <summary>本塁打の出方（issue #1014）: 1試合（両軍計）の本塁打数の分布・打球の初速/角度・フェンス上の余裕。</summary>
        public HomeRunProfile HomeRunProfile { get; init; } = new();

        // ===== 球種別の空振り率・チェイス率（設計書15 Phase E-4）=====
        // PitchType の enum 添字（長さ = PitchTypeCount）。すべて整数集計＝並列マージ順に依らず決定論。
        // 空振り率 = 空振り(SwingingStrike) / スイング(SwingingStrike+Foul+InPlay)。
        // チェイス率 = ゾーン外でスイングした球 / ゾーン外の球（見え方と実軌道のズレの効きを球種別に見る）。
        public long[] SwingsByPitchType { get; init; } = new long[PitchTypeCount];
        public long[] WhiffsByPitchType { get; init; } = new long[PitchTypeCount];
        public long[] OutOfZoneByPitchType { get; init; } = new long[PitchTypeCount];
        public long[] ChasesByPitchType { get; init; } = new long[PitchTypeCount];

        public double WhiffRateOf(PitchType type) =>
            SwingsByPitchType[(int)type] > 0 ? (double)WhiffsByPitchType[(int)type] / SwingsByPitchType[(int)type] : 0;
        public double ChaseRateOf(PitchType type) =>
            OutOfZoneByPitchType[(int)type] > 0 ? (double)ChasesByPitchType[(int)type] / OutOfZoneByPitchType[(int)type] : 0;

        // ===== 守備位置別・フライ/ゴロ別の失策内訳（issue #532: 外野フライ落球の偏りを測る）=====
        // FieldPosition enum の添字。整数集計＝並列マージ順に依らず決定論。機会＝その位置が処理した打球
        // （InPlayOut または ReachedOnError。安打で終わった打球は含まない。ただし外野手のファンブル＝安打＋失策は
        // 機会と失策の両方に数える・issue #811）、失策＝そのうち ReachedOnError またはファンブル。
        // ファンブルしなかった安打は機会に入らないので、外野のゴロの率は失策のしやすさを表さない。
        public long[] FlyChancesByPos { get; init; } = new long[FieldPositionCount];
        public long[] FlyErrorsByPos { get; init; } = new long[FieldPositionCount];
        public long[] GroundChancesByPos { get; init; } = new long[FieldPositionCount];
        public long[] GroundErrorsByPos { get; init; } = new long[FieldPositionCount];
        /// <summary>走塁中の悪送球の失策（issue #2602・<see cref="PlayLogEntry.ThrowErrors"/>）の送球者の位置別。
        /// 打球の機会に紐づかないので、フライ・ゴロの列（落球率・ゴロ失策率の分母）には混ぜず別の列で持つ。</summary>
        public long[] ThrowErrorsByPos { get; init; } = new long[FieldPositionCount];

        /// <summary>ログから数えた失策総数（両軍計・全試合。フライ落球＋ゴロ失策＋走塁中の悪送球）。外野シェアの分母。</summary>
        public long TotalLoggedErrors
        {
            get
            {
                long sum = 0;
                for (var i = 0; i < FlyErrorsByPos.Length; i++) sum += FlyErrorsByPos[i] + GroundErrorsByPos[i] + ThrowErrorsByPos[i];
                return sum;
            }
        }

        /// <summary>外野（左中右翼）の失策総数（フライ落球＋ゴロ失策）。issue #532 の外野シェアの分子。</summary>
        public long OutfieldErrors
        {
            get
            {
                long sum = 0;
                foreach (var i in OutfieldPositionIndices) sum += FlyErrorsByPos[i] + GroundErrorsByPos[i] + ThrowErrorsByPos[i];
                return sum;
            }
        }

        /// <summary>外野失策シェア（外野失策÷全失策）。issue #532: 修正前 0.393。目標帯 0.05–0.20。</summary>
        public double OutfieldErrorShare => TotalLoggedErrors > 0 ? (double)OutfieldErrors / TotalLoggedErrors : 0;

        public double AverageRunsPerTeam => Games > 0 ? (double)TotalTeamRuns / (Games * 2) : 0;
        /// <summary>本塁クロスプレー憤死/試合（両軍計。設計書12 §3 F2の参考指標）。</summary>
        public double AverageHomePlayOutsPerGame => Games > 0 ? (double)TotalHomePlayOuts / Games : 0;
        /// <summary>三塁憤死/試合（両軍計。単打の一塁→三塁レース, Issue #89の参考指標）。</summary>
        public double AverageThirdPlayOutsPerGame => Games > 0 ? (double)TotalThirdPlayOuts / Games : 0;
        /// <summary>併殺打/試合（両軍計。GIDP, Issue #369）。</summary>
        public double DoublePlaysPerGame => Games > 0 ? (double)TotalDoublePlays / Games : 0;
        /// <summary>失策数/試合（両軍計。issue #123: 甲子園実測≈2.1〜2.7）。</summary>
        public double ErrorsPerGame => Games > 0 ? (double)TotalErrors / Games : 0;
        public double AveragePitchesPerGame => Games > 0 ? (double)TotalPitches / Games : 0;
        public double AverageInnings => Games > 0 ? (double)TotalInnings / Games : 0;
        public double HomeWinRate => Games > 0 ? (double)HomeWins / Games : 0;
        public double ExtraInningRate => Games > 0 ? (double)ExtraInningGames / Games : 0;
        public double AverageMinutes =>
            (AveragePitchesPerGame * SecondsPerPitch + AverageInnings * 2 * SecondsPerHalfInningBreak) / 60.0;

        // ===== design-14 P1 新プレー発生率/試合（両軍計） =====
        public double FieldersChoicePerGame => Games > 0 ? (double)TotalFieldersChoice / Games : 0;
        public double DroppedThirdStrikePerGame => Games > 0 ? (double)TotalDroppedThirdStrike / Games : 0;
        public double ErrorExtraAdvancePerGame => Games > 0 ? (double)TotalErrorExtraAdvance / Games : 0;
        public double ErrorPlayRunnerOutsPerGame => Games > 0 ? (double)TotalErrorPlayRunnerOuts / Games : 0;
        public double IntentionalWalksPerGame => Games > 0 ? (double)TotalIntentionalWalks / Games : 0;
        public double DoubleStealThirdBreaksPerGame => Games > 0 ? (double)TotalDoubleStealThirdBreaks / Games : 0;
        public double WildPitchesPerGame => Games > 0 ? (double)TotalWildPitches / Games : 0;
        public double StealAttemptsPerGame => Games > 0 ? (double)TotalStealAttempts / Games : 0;
        public double StealAttemptsPerTeamGame => StealAttemptsPerGame / 2.0;
        public double StealSuccessRate => TotalStealAttempts > 0 ? (double)TotalStealSuccesses / TotalStealAttempts : 0;
        public double StealThirdSuccessRate => TotalStealThirdAttempts > 0 ? (double)TotalStealThirdSuccesses / TotalStealThirdAttempts : 0;
        // 一・二塁の重盗の後ろの走者は、送球されずに必ず二塁へ着く（成功1回につき盗塁1つ）＝二盗の勝負には数えない。
        public long TotalStealSecondAttempts => TotalStealAttempts - TotalStealThirdAttempts - TotalDoubleStealSuccesses;
        public double DoubleStealsPerGame => Games > 0 ? (double)TotalDoubleStealAttempts / Games : 0;
        public double DoubleStealSuccessRate => TotalDoubleStealAttempts > 0 ? (double)TotalDoubleStealSuccesses / TotalDoubleStealAttempts : 0;
        public double StealSecondSuccessRate => TotalStealSecondAttempts > 0
            ? (double)(TotalStealSuccesses - TotalStealThirdSuccesses - TotalDoubleStealSuccesses) / TotalStealSecondAttempts : 0;
        public double SacrificeBuntsPerGame => Games > 0 ? (double)TotalSacrificeBunts / Games : 0;
        /// <summary>1チーム1試合に成功した送りバント（スクイズは含まない）。</summary>
        public double SacrificeHitsPerTeam => Games > 0 ? (double)TotalSacrificeBuntSuccesses / (2 * Games) : 0;
        public double SacrificeBuntSuccessRate =>
            TotalSacrificeBunts > 0 ? (double)TotalSacrificeBuntSuccesses / TotalSacrificeBunts : 0;
        /// <summary>バント経路の封殺率（issue bunt-no-take-on-ball-pitches）。</summary>
        public double BuntForceOutRate =>
            TotalSacrificeBunts > 0 ? (double)TotalBuntForceOuts / TotalSacrificeBunts : 0;
        /// <summary>バント経路の内野安打率（オールセーフ含む, issue #1092）。</summary>
        public double BuntInfieldHitRate =>
            TotalSacrificeBunts > 0 ? (double)TotalBuntInfieldHits / TotalSacrificeBunts : 0;
        /// <summary>スクイズでボールが実際にプレーされたときの、三塁走者の本塁封殺率。</summary>
        public double SqueezeRunnerOutAtHomeRate =>
            TotalSqueezeBallInPlay > 0 ? (double)TotalSqueezeRunnerOutAtHome / TotalSqueezeBallInPlay : 0;
        public double StrikeoutRate => TotalPlateAppearances > 0 ? (double)TotalStrikeOuts / TotalPlateAppearances : 0;
        /// <summary>見逃し三振率（打席あたり）。K% の内訳。</summary>
        public double LookingStrikeoutRate => TotalPlateAppearances > 0 ? (double)TotalLookingStrikeOuts / TotalPlateAppearances : 0;
        /// <summary>三振に占める見逃しの割合（実野球はおよそ3割前後が参考値。design未定義のためこのゲームの目標帯は無い）。</summary>
        public double LookingStrikeoutShare => TotalStrikeOuts > 0 ? (double)TotalLookingStrikeOuts / TotalStrikeOuts : 0;
        /// <summary>見逃し三振のうち、最終球がゾーン内のこの位置帯（0=真ん中/1=中間/2=縁）だった割合（issue #1967）。</summary>
        public double LookingStrikeoutShareOfThird(int third) =>
            TotalLookingStrikeOuts > 0 ? (double)LookingStrikeoutsByZoneThird[third] / TotalLookingStrikeOuts : 0;
        /// <summary>2ストライクでこの位置帯（0=真ん中/1=中間/2=縁）のゾーン内球が来たときの見送り率（issue #1967）。</summary>
        public double TwoStrikeZoneTakeRateOfThird(int third) =>
            TwoStrikeZonePitchesByThird[third] > 0 ? (double)TwoStrikeZoneTakesByThird[third] / TwoStrikeZonePitchesByThird[third] : 0;
        public double WalkRate => TotalPlateAppearances > 0 ? (double)TotalWalks / TotalPlateAppearances : 0;
        public double HitByPitchRate => TotalPlateAppearances > 0 ? (double)TotalHitBatters / TotalPlateAppearances : 0;
        public double HomeRunRate => TotalPlateAppearances > 0 ? (double)TotalHomeRuns / TotalPlateAppearances : 0;
    }

    /// <summary>
    /// <paramref name="useTacticsBrain"/>=true で両チームに <see cref="StandardTacticsBrain"/>（YAML係数駆動）を
    /// 付与する（design-14 第1段の敬遠・重盗は采配Brainが盗塁/敬遠を選ばない限り発火しないため）。
    /// 既定 false は従来通り無指示＝Brainなしの試合（K/9・BB/9等の既存帯はこちらで校正済み、非破壊）。
    /// </summary>
    /// <param name="applyWeather">
    /// true で試合ごとの天候（気温）モデル（Issue #120）を有効にする。既定 false＝天候オフ＝従来のベースライン挙動
    /// （既存 games_10k 帯はこちらで校正済み・非破壊）。夏場の乱打効果は applyWeather:true の専用回帰で測る。
    /// </param>
    /// <param name="teamFactory">
    /// チーム生成の差し替え口（issue #536）。既定 null＝<see cref="GenerateTeam"/>＝全能力 N(50,12) クランプ[20,88] の
    /// 合成チーム同士＝**既存の全帯（games_10k 系）はこの経路で校正済み**。ここが null の間は乱数消費列を
    /// 1ビットも変えない。強度を指定した非対称マッチ（低ティア帯の得点環境）を測るときだけ差す。
    /// 引数は (試合ローカルの乱数, チーム名, 先攻か)。
    /// </param>
    public static Stats Run(int games, ulong seed, string? coefficientsPath = null, FieldGeometry? field = null,
        bool useTacticsBrain = false, bool applyWeather = false,
        Func<IRandomSource, string, bool, Team>? teamFactory = null,
        Func<GameContext, GameContext>? contextTransform = null)
    {
        var ctx = BuildContext(coefficientsPath, field);
        // 天候は既定オフ。coefficients.yaml に weather ブロックがあっても applyWeather:false の間は剥がして従来挙動に固定する。
        ctx = ApplyWeatherChoice(ctx, applyWeather);
        // 係数ファイルの外から文脈を差し替える口（表示→物理の効きの掃引など。既定 null＝従来と1ビットも変えない）。
        if (contextTransform is not null) ctx = contextTransform(ctx);
        var brain = useTacticsBrain ? new StandardTacticsBrain(ctx.Tactics, ctx.Baserunning) : null;
        var root = new Xoshiro256Random(seed);

        // 決定論を保った並列化（統計テスト高速化）:
        // 1) 各試合の乱数ストリームは逐次 Fork で事前確定（i→シード対応は逐次実行と同一）
        // 2) 集計は全て整数加算（可換・結合的）→ 実行順序・スレッド数に依らず同シード同結果
        // 3) ctx は不変 record、チーム生成・試合状態は試合ローカル → データ競合なし
        var forks = new IRandomSource[games];
        for (var i = 0; i < games; i++)
        {
            forks[i] = root.Fork((ulong)i);
        }

        var total = new Accumulator();
        Parallel.For(0, games,
            () => new Accumulator(),
            (i, _, local) =>
            {
                var g = forks[i];
                var away = (teamFactory is null ? GenerateTeam(g, "遠征校") : teamFactory(g, "遠征校", true))
                    with { Tactics = brain };
                var home = (teamFactory is null ? GenerateTeam(g, "地元校") : teamFactory(g, "地元校", false))
                    with { Tactics = brain };
                var r = GameEngine.Play(away, home, ctx, g);
                local.Add(r, ctx.RegulationInnings, ctx.StrikeZone, ctx.Field);
                return local;
            },
            local => { lock (total) total.Merge(local); });

        return total.ToStats(games);
    }

    /// <summary>ゾーン内の位置をEdgeProximity（中心0〜縁上1）で3分割する（issue #1967。0=真ん中&lt;1/3・1=中間・2=縁≥2/3）。</summary>
    private static int ZoneThird(double edgeProximity) => edgeProximity < 1.0 / 3.0 ? 0 : edgeProximity < 2.0 / 3.0 ? 1 : 2;

    /// <summary>並列集計用の部分和（整数のみ＝マージ順に依らず決定論）。</summary>
    private sealed class Accumulator
    {
        public readonly int[] Hist = new int[30];
        public long TotalRuns, TotalPitches, TotalInnings, TotalChanges, TotalHomePlayOuts, TotalThirdPlayOuts, TotalErrors;
        public long TotalDoublePlays;
        public long TotalFc, TotalDropThird, TotalErrorExtra, TotalIntentionalWalks, TotalDoubleSteal;
        public long TotalErrorRunnerOuts, TotalCeR2, TotalCeR2Out, TotalCeR2Held;
        public long TotalWildPitches;
        public long TotalStealAttempts, TotalStealSuccesses, TotalStealThirdAttempts, TotalStealThirdSuccesses, TotalDoubleStealAttempts, TotalDoubleStealSuccesses;
        public long TotalSacrificeBunts, TotalSacrificeBuntSuccesses;
        public long TotalBuntForceOuts, TotalBuntInfieldHits, TotalSqueezeBallInPlay, TotalSqueezeRunnerOutAtHome;
        public long TotalStrikeOuts, TotalWalks, TotalHitBatters, TotalHomeRuns, TotalPlateAppearances;
        public long TotalLookingStrikeOuts;
        // ゾーン内の位置3分割（issue #1967）。0=真ん中/1=中間/2=縁。
        public readonly long[] LookingStrikeoutsByZoneThird = new long[3];
        public readonly long[] TwoStrikeZonePitchesByThird = new long[3];
        public readonly long[] TwoStrikeZoneTakesByThird = new long[3];
        public int HomeWins, Ties, Extra, Shutouts;
        // 先攻/後攻を分けた集計（issue #536）。TotalHomeRuns は本塁打の意味で先約済みなので
        // 後攻の「得点」は TotalHomeRunsScored と名を分ける。
        public long TotalAwayRuns, TotalHomeRunsScored, TotalAwayHits, TotalHomeHits;
        public int AwayShutouts, HomeShutouts;
        public int AwayMercyLosses, AwayMercyShutoutLosses, AwayMercyWins;
        // 球種別（設計書15 Phase E-4）: enum 添字。
        public readonly long[] Swings = new long[PitchTypeCount];
        public readonly long[] Whiffs = new long[PitchTypeCount];
        public readonly long[] OutOfZone = new long[PitchTypeCount];
        public readonly long[] Chases = new long[PitchTypeCount];
        // 守備位置別・フライ/ゴロ別の失策内訳（issue #532）。FieldPosition enum の添字。
        public readonly long[] FlyChances = new long[FieldPositionCount];
        public readonly long[] FlyErrors = new long[FieldPositionCount];
        public readonly long[] GroundChances = new long[FieldPositionCount];
        public readonly long[] GroundErrors = new long[FieldPositionCount];
        public readonly long[] ThrowErrors = new long[FieldPositionCount];
        // 本塁打の出方（issue #1014）。
        public readonly HomeRunProfile Hr = new();

        public void Add(GameResult r, int regulationInnings, StrikeZone zone, FieldGeometry field)
        {
            Hr.AddGame(r, field);
            TotalRuns += r.AwayRuns + r.HomeRuns;
            TotalPitches += r.TotalPitches;
            TotalInnings += r.InningsPlayed;
            TotalChanges += r.PitcherChanges;
            TotalHomePlayOuts += r.HomePlayOuts;
            TotalThirdPlayOuts += r.ThirdPlayOuts;
            TotalDoublePlays += r.DoublePlayCount;
            TotalErrors += r.AwayErrors + r.HomeErrors;
            TotalFc += r.FieldersChoiceCount;
            TotalDropThird += r.DroppedThirdStrikeCount;
            TotalErrorExtra += r.ErrorExtraAdvanceCount;
            TotalErrorRunnerOuts += r.ErrorPlayRunnerOuts;
            TotalCeR2 += r.CatchErrorSecondRunnerCount;
            TotalCeR2Out += r.CatchErrorSecondRunnerOutAtThird;
            TotalCeR2Held += r.CatchErrorSecondRunnerHeld;
            TotalIntentionalWalks += r.IntentionalWalkCount;
            TotalDoubleSteal += r.DoubleStealThirdBreakCount;
            TotalWildPitches += r.WildPitchCount;
            TotalStealAttempts += r.AwayTactics.StealAttempts + r.HomeTactics.StealAttempts;
            TotalStealSuccesses += r.AwayTactics.StealSuccesses + r.HomeTactics.StealSuccesses;
            TotalStealThirdAttempts += r.AwayTactics.StealThirdAttempts + r.HomeTactics.StealThirdAttempts;
            TotalStealThirdSuccesses += r.AwayTactics.StealThirdSuccesses + r.HomeTactics.StealThirdSuccesses;
            TotalDoubleStealAttempts += r.AwayTactics.DoubleStealAttempts + r.HomeTactics.DoubleStealAttempts;
            TotalDoubleStealSuccesses += r.AwayTactics.DoubleStealSuccesses + r.HomeTactics.DoubleStealSuccesses;
            TotalSacrificeBunts += r.AwayTactics.SacrificeBunts + r.HomeTactics.SacrificeBunts;
            TotalSacrificeBuntSuccesses += r.AwayTactics.SacrificeBuntSuccesses + r.HomeTactics.SacrificeBuntSuccesses;
            TotalBuntForceOuts += r.AwayTactics.BuntForceOuts + r.HomeTactics.BuntForceOuts;
            TotalBuntInfieldHits += r.AwayTactics.BuntInfieldHits + r.HomeTactics.BuntInfieldHits;
            TotalSqueezeBallInPlay += r.AwayTactics.SqueezeBallInPlay + r.HomeTactics.SqueezeBallInPlay;
            TotalSqueezeRunnerOutAtHome += r.AwayTactics.SqueezeRunnerOutAtHome + r.HomeTactics.SqueezeRunnerOutAtHome;
            foreach (var p in r.AwayPitching) { TotalStrikeOuts += p.StrikeOuts; TotalWalks += p.Walks; TotalHitBatters += p.HitBatters; }
            foreach (var p in r.HomePitching) { TotalStrikeOuts += p.StrikeOuts; TotalWalks += p.Walks; TotalHitBatters += p.HitBatters; }
            TotalPlateAppearances += r.Log.Count;
            foreach (var e in r.Log)
            {
                if (e.Result == KokoSim.Engine.Match.AtBat.PlateAppearanceResult.HomeRun) TotalHomeRuns++;
                if (e.Result.IsLookingStrikeout(e.PitchLog))
                {
                    TotalLookingStrikeOuts++;
                    // 見送った最終球のゾーン内の位置（issue #1967）。IsLookingStrikeoutがtrueの時点でPitchLogは非null・非空。
                    var last = e.PitchLog![^1];
                    LookingStrikeoutsByZoneThird[ZoneThird(zone.EdgeProximity(last.LocationX, last.LocationY))]++;
                }

                // 守備位置別・フライ/ゴロ別の失策内訳（issue #532）。処理野手が確定した打球（凡打 or 失策出塁）を
                // フライ/ゴロ別に機会として数え、ReachedOnError を失策として数える。安打で終わった打球は機会に含めない。
                // 外野手のファンブル（issue #811）は安打のまま失策が成立する（ErrorKind==Fumble）ので、
                // Result では拾えない＝ErrorKind でも機会・失策を数える（安打扱いの打球をここだけ例外的に含む）。
                var isFumble = e.ErrorKind == FieldingErrorKind.Fumble;
                if (e.FieldedBy is { } pos
                    && (e.Result is KokoSim.Engine.Match.AtBat.PlateAppearanceResult.InPlayOut
                        or KokoSim.Engine.Match.AtBat.PlateAppearanceResult.ReachedOnError
                        || isFumble))
                {
                    var pi = (int)pos;
                    var isError = e.Result == KokoSim.Engine.Match.AtBat.PlateAppearanceResult.ReachedOnError || isFumble;
                    if (e.BattedIsFly) { FlyChances[pi]++; if (isError) FlyErrors[pi]++; }
                    else { GroundChances[pi]++; if (isError) GroundErrors[pi]++; }
                }

                // 走塁中の悪送球の失策（issue #2602）。打者の記録とは別に送球者へ付く＝別の列で数える。
                foreach (var t in e.ThrowErrors) ThrowErrors[(int)t.Role]++;

                // 球種別の空振り率・チェイス率（設計書15 Phase E-4）。PitchLog は AtBatSession 経由の打席にのみ載る。
                if (e.PitchLog is null) continue;
                foreach (var p in e.PitchLog)
                {
                    var t = (int)p.PitchType;
                    var swung = p.Kind is KokoSim.Engine.Match.AtBat.PitchKind.SwingingStrike
                        or KokoSim.Engine.Match.AtBat.PitchKind.Foul
                        or KokoSim.Engine.Match.AtBat.PitchKind.InPlay;
                    if (swung) Swings[t]++;
                    if (p.Kind == KokoSim.Engine.Match.AtBat.PitchKind.SwingingStrike) Whiffs[t]++;

                    // 2ストライクで来たゾーン内球の位置別見送り率（issue #1967）。
                    if (p.StrikesBefore >= 2 && zone.Contains(p.LocationX, p.LocationY))
                    {
                        var third = ZoneThird(zone.EdgeProximity(p.LocationX, p.LocationY));
                        TwoStrikeZonePitchesByThird[third]++;
                        if (p.Kind == KokoSim.Engine.Match.AtBat.PitchKind.CalledStrike) TwoStrikeZoneTakesByThird[third]++;
                    }

                    if (!zone.Contains(p.LocationX, p.LocationY))
                    {
                        OutOfZone[t]++;
                        if (swung) Chases[t]++;
                    }
                }
            }
            if (r.HomeWon) HomeWins++;
            if (r.Tied) Ties++;
            if (r.InningsPlayed > regulationInnings) Extra++;
            if (r.AwayRuns == 0 || r.HomeRuns == 0) Shutouts++;
            // 先攻/後攻を分けた集計（issue #536）。非対称マッチで「どちらが取れなかったか」を残す。
            TotalAwayRuns += r.AwayRuns;
            TotalHomeRunsScored += r.HomeRuns;
            if (r.AwayRuns == 0) AwayShutouts++;
            if (r.HomeRuns == 0) HomeShutouts++;
            if (r.MercyEnded)
            {
                if (r.AwayRuns < r.HomeRuns)
                {
                    AwayMercyLosses++;
                    if (r.AwayRuns == 0) AwayMercyShutoutLosses++;
                }
                else if (r.AwayRuns > r.HomeRuns) AwayMercyWins++;
            }
            TotalAwayHits += r.AwayHits;
            TotalHomeHits += r.HomeHits;
            Hist[Math.Min(r.AwayRuns, Hist.Length - 1)]++;
            Hist[Math.Min(r.HomeRuns, Hist.Length - 1)]++;
        }

        public void Merge(Accumulator o)
        {
            for (var i = 0; i < Hist.Length; i++) Hist[i] += o.Hist[i];
            TotalRuns += o.TotalRuns;
            TotalPitches += o.TotalPitches;
            TotalInnings += o.TotalInnings;
            TotalChanges += o.TotalChanges;
            TotalHomePlayOuts += o.TotalHomePlayOuts;
            TotalThirdPlayOuts += o.TotalThirdPlayOuts;
            TotalDoublePlays += o.TotalDoublePlays;
            TotalErrors += o.TotalErrors;
            TotalFc += o.TotalFc;
            TotalDropThird += o.TotalDropThird;
            TotalErrorExtra += o.TotalErrorExtra;
            TotalErrorRunnerOuts += o.TotalErrorRunnerOuts;
            TotalCeR2 += o.TotalCeR2;
            TotalCeR2Out += o.TotalCeR2Out;
            TotalCeR2Held += o.TotalCeR2Held;
            TotalIntentionalWalks += o.TotalIntentionalWalks;
            TotalDoubleSteal += o.TotalDoubleSteal;
            TotalWildPitches += o.TotalWildPitches;
            TotalStealAttempts += o.TotalStealAttempts;
            TotalStealSuccesses += o.TotalStealSuccesses;
            TotalStealThirdAttempts += o.TotalStealThirdAttempts;
            TotalStealThirdSuccesses += o.TotalStealThirdSuccesses;
            TotalDoubleStealAttempts += o.TotalDoubleStealAttempts;
            TotalDoubleStealSuccesses += o.TotalDoubleStealSuccesses;
            TotalSacrificeBunts += o.TotalSacrificeBunts;
            TotalSacrificeBuntSuccesses += o.TotalSacrificeBuntSuccesses;
            TotalBuntForceOuts += o.TotalBuntForceOuts;
            TotalBuntInfieldHits += o.TotalBuntInfieldHits;
            TotalSqueezeBallInPlay += o.TotalSqueezeBallInPlay;
            TotalSqueezeRunnerOutAtHome += o.TotalSqueezeRunnerOutAtHome;
            TotalStrikeOuts += o.TotalStrikeOuts;
            TotalLookingStrikeOuts += o.TotalLookingStrikeOuts;
            for (var i = 0; i < 3; i++)
            {
                LookingStrikeoutsByZoneThird[i] += o.LookingStrikeoutsByZoneThird[i];
                TwoStrikeZonePitchesByThird[i] += o.TwoStrikeZonePitchesByThird[i];
                TwoStrikeZoneTakesByThird[i] += o.TwoStrikeZoneTakesByThird[i];
            }
            TotalWalks += o.TotalWalks;
            TotalHitBatters += o.TotalHitBatters;
            TotalHomeRuns += o.TotalHomeRuns;
            TotalPlateAppearances += o.TotalPlateAppearances;
            for (var i = 0; i < PitchTypeCount; i++)
            {
                Swings[i] += o.Swings[i];
                Whiffs[i] += o.Whiffs[i];
                OutOfZone[i] += o.OutOfZone[i];
                Chases[i] += o.Chases[i];
            }
            for (var i = 0; i < FieldPositionCount; i++)
            {
                FlyChances[i] += o.FlyChances[i];
                FlyErrors[i] += o.FlyErrors[i];
                GroundChances[i] += o.GroundChances[i];
                GroundErrors[i] += o.GroundErrors[i];
                ThrowErrors[i] += o.ThrowErrors[i];
            }
            HomeWins += o.HomeWins;
            Ties += o.Ties;
            Extra += o.Extra;
            Shutouts += o.Shutouts;
            TotalAwayRuns += o.TotalAwayRuns;
            TotalHomeRunsScored += o.TotalHomeRunsScored;
            TotalAwayHits += o.TotalAwayHits;
            TotalHomeHits += o.TotalHomeHits;
            AwayShutouts += o.AwayShutouts;
            HomeShutouts += o.HomeShutouts;
            AwayMercyLosses += o.AwayMercyLosses;
            AwayMercyShutoutLosses += o.AwayMercyShutoutLosses;
            AwayMercyWins += o.AwayMercyWins;
            Hr.Merge(o.Hr);
        }

        public Stats ToStats(int games) => new()
        {
            Games = games,
            RunsPerTeamHistogram = Hist,
            TotalTeamRuns = TotalRuns,
            TotalPitches = TotalPitches,
            TotalInnings = TotalInnings,
            HomeWins = HomeWins,
            Ties = Ties,
            ExtraInningGames = Extra,
            Shutouts = Shutouts,
            TotalAwayTeamRuns = TotalAwayRuns,
            TotalHomeTeamRuns = TotalHomeRunsScored,
            AwayShutoutGames = AwayShutouts,
            HomeShutoutGames = HomeShutouts,
            AwayMercyLossGames = AwayMercyLosses,
            AwayMercyShutoutLossGames = AwayMercyShutoutLosses,
            AwayMercyWinGames = AwayMercyWins,
            TotalAwayHits = TotalAwayHits,
            TotalHomeHits = TotalHomeHits,
            TotalPitcherChanges = TotalChanges,
            TotalHomePlayOuts = TotalHomePlayOuts,
            TotalThirdPlayOuts = TotalThirdPlayOuts,
            TotalDoublePlays = TotalDoublePlays,
            TotalErrors = TotalErrors,
            TotalFieldersChoice = TotalFc,
            TotalDroppedThirdStrike = TotalDropThird,
            TotalErrorExtraAdvance = TotalErrorExtra,
            TotalErrorPlayRunnerOuts = TotalErrorRunnerOuts,
            TotalCatchErrorSecondRunner = TotalCeR2,
            TotalCatchErrorSecondRunnerOutAtThird = TotalCeR2Out,
            TotalCatchErrorSecondRunnerHeld = TotalCeR2Held,
            TotalIntentionalWalks = TotalIntentionalWalks,
            TotalDoubleStealThirdBreaks = TotalDoubleSteal,
            TotalWildPitches = TotalWildPitches,
            TotalStealAttempts = TotalStealAttempts,
            TotalStealSuccesses = TotalStealSuccesses,
            TotalStealThirdAttempts = TotalStealThirdAttempts,
            TotalStealThirdSuccesses = TotalStealThirdSuccesses,
            TotalDoubleStealAttempts = TotalDoubleStealAttempts,
            TotalDoubleStealSuccesses = TotalDoubleStealSuccesses,
            TotalSacrificeBunts = TotalSacrificeBunts,
            TotalSacrificeBuntSuccesses = TotalSacrificeBuntSuccesses,
            TotalBuntForceOuts = TotalBuntForceOuts,
            TotalBuntInfieldHits = TotalBuntInfieldHits,
            TotalSqueezeBallInPlay = TotalSqueezeBallInPlay,
            TotalSqueezeRunnerOutAtHome = TotalSqueezeRunnerOutAtHome,
            TotalStrikeOuts = TotalStrikeOuts,
            TotalLookingStrikeOuts = TotalLookingStrikeOuts,
            LookingStrikeoutsByZoneThird = LookingStrikeoutsByZoneThird,
            TwoStrikeZonePitchesByThird = TwoStrikeZonePitchesByThird,
            TwoStrikeZoneTakesByThird = TwoStrikeZoneTakesByThird,
            TotalWalks = TotalWalks,
            TotalHitBatters = TotalHitBatters,
            TotalHomeRuns = TotalHomeRuns,
            TotalPlateAppearances = TotalPlateAppearances,
            SwingsByPitchType = Swings,
            WhiffsByPitchType = Whiffs,
            OutOfZoneByPitchType = OutOfZone,
            ChasesByPitchType = Chases,
            FlyChancesByPos = FlyChances,
            FlyErrorsByPos = FlyErrors,
            GroundChancesByPos = GroundChances,
            GroundErrorsByPos = GroundErrors,
            ThrowErrorsByPos = ThrowErrors,
            HomeRunProfile = Hr,
        };
    }

    /// <summary>
    /// --weather の選択を文脈へ反映する（issue #2997）。false＝天候を剥がす（従来）。true＝係数ファイルに weather が無くても
    /// C#既定の8月の気温（YAML と同じ値）を入れる＝係数ファイルの有無によらず夏の気温で測る。
    /// </summary>
    public static GameContext ApplyWeatherChoice(GameContext ctx, bool applyWeather)
    {
        if (!applyWeather) return ctx with { Weather = null };
        return ctx.Weather is null ? ctx with { Weather = WeatherModel.ForMonth(8) } : ctx;
    }

    public static GameContext BuildContext(string? coefficientsPath, FieldGeometry? field = null)
    {
        var geom = field ?? new FieldGeometry();
        if (coefficientsPath is null) return new GameContext { Field = geom };
        var b = CoefficientsLoader.LoadFromFile(coefficientsPath);
        return new GameContext
        {
            Aerodynamics = b.Aerodynamics,
            Mound = b.Mound,
            Pitching = b.Pitching,
            Batting = b.Batting,
            Fielding = b.Fielding,
            Baserunning = b.Baserunning,
            Fatigue = b.Fatigue,
            PitchRecovery = b.PitchRecovery,
            Momentum = b.Momentum,
            MercyRule = b.MercyRule,
            ReliefBackfill = b.ReliefBackfill,
            // Issue #120/#803/#971: 天候（月別気温）モデル。null＝weather ブロック無し＝無効。
            // Heavy の summer 帯（games_10k_summer）は夏の甲子園（8月）想定なので8月ぶんを使う（従来と同値）。
            Weather = b.Weather?.ForMonth(8),
            Wind = b.Wind,   // issue #1614: Weather が有効な試合（--weather）だけで実際に効く
            Form = b.Form,
            Skills = b.Skills,
            Pressure = b.Pressure,
            Tactics = b.Tactics,
            Personalities = b.Personalities,
            Chemistry = b.BatteryChemistry,
            Cohesion = b.Cohesion,
            MatchInjury = b.MatchInjury,   // 試合中の受傷（抽選は Fork 隔離。起きた試合だけ、能力の低下と強制交代で結果が変わる）
            Cramp = b.Cramp,
            Field = geom,
        };
    }

    private static int Ability(IRandomSource rng)
        => (int)MathUtil.Clamp(Math.Round(rng.NextGaussian(50, 12)), 20, 88);

    /// <summary>
    /// 母集団は今の物差し（物理Lv・平均50）で引き、選手には表示Lv（−Δ）で載せる（issue #1080）。試合の入口が +Δ して戻す＝
    /// 帯の母集団は物差しを下げる前と同じ。弾道は物差しの外なので素のまま。
    /// </summary>
    private static int Disp(int physical) => physical - AbilityScale.Delta;

    // issue game-sim-all-right-handed-batters: 打席の左右を実ロスターと揃える（AtBatSimulation.SampleBats が
    // 単一ソース）。それ以前は全員右打ちで、打球方向（issue #262）が三塁・遊撃側へ偏って games_10k 系の
    // 帯がその母集団で校正されていた。
    private static Player GeneratePositionPlayer(IRandomSource rng, FieldPosition pos) => new()
    {
        Name = pos.ToString(),
        Position = pos,
        Contact = Disp(Ability(rng)),
        Power = Disp(Ability(rng)),
        LaunchTendency = Ability(rng),
        Discipline = Disp(Ability(rng)),
        Speed = Disp(Ability(rng)),
        ArmStrength = Disp(Ability(rng)),
        Fielding = Disp(Ability(rng)),
        Catching = Disp(Ability(rng)),
        Bats = AtBatSimulation.SampleBats(rng),
    };

    private static Player GeneratePitcher(IRandomSource rng, string name)
    {
        var velo = MathUtil.Clamp(rng.NextGaussian(132, 6), 118, 150);
        var control = Ability(rng);
        var staminaLevel = Ability(rng);
        var pitchRank = Ability(rng);
        return new Player
        {
            Name = name,
            Position = FieldPosition.Pitcher,
            Contact = Disp(Ability(rng) / 2), // 投手は打撃控えめ
            Power = Disp(Ability(rng) / 2),
            LaunchTendency = Ability(rng),
            Discipline = Disp(Ability(rng)),
            Speed = Disp(Ability(rng)),
            ArmStrength = Disp(Ability(rng)),
            Fielding = Disp(Ability(rng)),
            Catching = Disp(Ability(rng)),
            Bats = AtBatSimulation.SampleBats(rng),
            Pitching = new PitcherAttributes
            {
                MaxVelocityKmh = velo,
                Control = Disp(control),
                StaminaPitches = PitcherAttributes.StaminaPitchesFromPhysicalLevel(staminaLevel),
                PitchRank = Disp(pitchRank),
                Repertoire = new[]
                {
                    PitchSlot.FastballOf(Disp(pitchRank)),
                    new PitchSlot { Type = PitchType.Slider, Power = Disp(pitchRank), Sharpness = Disp(pitchRank) },
                    new PitchSlot { Type = PitchType.Fork, Power = Disp(pitchRank), Sharpness = Disp(pitchRank) },
                },
            },
        };
    }

    internal static Team GenerateTeam(IRandomSource rng, string name)
    {
        var order = new List<Player>(9);
        foreach (var pos in FieldSlots)
        {
            order.Add(GeneratePositionPlayer(rng, pos));
        }
        order.Add(GeneratePitcher(rng, name + "先発")); // スロット8＝投手

        var bullpen = new List<Player>
        {
            GeneratePitcher(rng, name + "中継ぎ"),
            GeneratePitcher(rng, name + "抑え"),
        };

        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8, Reserves = bullpen };
    }

    /// <param name="bands">balance-targets.yaml の games_10k の帯（null＝帯の表示は「参考」のみ。issue #3092）。</param>
    public static string Report(Stats s, ulong seed, GameTargets? bands = null)
    {
        var sb = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        sb.AppendLine("# KokoSim 試合エンジン 統計レポート（Phase 2）");
        sb.AppendLine();
        sb.AppendLine(c, $"- シード: {seed} / 試合数: {s.Games}");
        sb.AppendLine();
        sb.AppendLine("| 指標 | 値 | 目標帯 |");
        sb.AppendLine("|---|---|---|");
        sb.AppendLine(c, $"| 平均得点/チーム | {s.AverageRunsPerTeam:F2} | {BandText.Num(bands?.RunsPerTeam, "0.0")} |");
        sb.AppendLine(c, $"| 平均球数/試合 | {s.AveragePitchesPerGame:F0} | {BandText.Num(bands?.PitchesPerGame, "0")} |");
        sb.AppendLine(c, $"| 推定試合時間(分) | {s.AverageMinutes:F0} | {BandText.Num(bands?.MinutesPerGame, "0")} |");
        sb.AppendLine(c, $"| 平均イニング | {s.AverageInnings:F2} | {BandText.Num(bands?.InningsPerGame, "0.0")} |");
        sb.AppendLine(c, $"| 後攻勝率 | {s.HomeWinRate:P1} | 参考 |");
        sb.AppendLine(c, $"| 延長試合率 | {s.ExtraInningRate:P1} | 参考 |");
        sb.AppendLine(c, $"| 完封試合率 | {(double)s.Shutouts / s.Games:P1} | 参考 |");
        sb.AppendLine(c, $"| 平均継投数/試合 | {(double)s.TotalPitcherChanges / s.Games:F2} | 参考 |");
        sb.AppendLine(c, $"| 本塁憤死/試合 | {s.AverageHomePlayOutsPerGame:F3} | {BandText.Num(bands?.HomePlayOutsPerGame, "0.00")} |");
        sb.AppendLine(c, $"| 三塁憤死/試合 | {s.AverageThirdPlayOutsPerGame:F3} | {BandText.Num(bands?.ThirdPlayOutsPerGame, "0.00")} |");
        sb.AppendLine(c, $"| 併殺打/試合（両軍計） | {s.DoublePlaysPerGame:F3} | {BandText.Num(bands?.DoublePlayPerGame, "0.00")} |");
        sb.AppendLine(c, $"| 失策数/試合（両軍計） | {s.ErrorsPerGame:F2} | {BandText.Num(bands?.ErrorsPerGame, "0.0")} |");
        sb.AppendLine(c, $"| 外野失策シェア | {s.OutfieldErrorShare:P1} | {BandText.Pct(bands?.OutfieldErrorShare)} |");
        sb.AppendLine(c, $"| 三振率（打席あたり） | {s.StrikeoutRate:P2} | 参考 |");
        sb.AppendLine(c, $"| うち見逃し三振率（打席あたり） | {s.LookingStrikeoutRate:P2} | 参考（目標帯未設定） |");
        sb.AppendLine(c, $"| 見逃し三振の割合（三振に占める） | {s.LookingStrikeoutShare:P1} | 参考（実野球はおよそ3割前後） |");
        sb.AppendLine(c, $"| 四球率（打席あたり） | {s.WalkRate:P2} | 参考 |");
        sb.AppendLine(c, $"| 死球率（打席あたり） | {s.HitByPitchRate:P2} | 参考 |");
        sb.AppendLine(c, $"| 本塁打率（打席あたり） | {s.HomeRunRate:P2} | 参考 |");
        sb.AppendLine();
        sb.AppendLine("### 見逃し三振・2ストライクの見送りのゾーン内の位置内訳（issue #1967）");
        sb.AppendLine();
        sb.AppendLine("| ゾーン内の位置 | 見逃し三振に占める割合 | 2ストライクのゾーン内球の見送り率 |");
        sb.AppendLine("|---|---|---|");
        string[] thirdLabels = { "真ん中（縁への近さ1/3未満）", "中間（1/3〜2/3）", "縁（2/3以上）" };
        for (var i = 0; i < 3; i++)
        {
            sb.AppendLine(c, $"| {thirdLabels[i]} | {s.LookingStrikeoutShareOfThird(i):P1} | {s.TwoStrikeZoneTakeRateOfThird(i):P2} |");
        }
        sb.AppendLine();
        sb.AppendLine("## 1試合（両軍計）の本塁打数の分布（issue #1014）");
        sb.AppendLine();
        sb.Append(s.HomeRunProfile.PerGameMarkdown());
        sb.AppendLine();
        sb.AppendLine("### 本塁打の打球（初速・角度・フェンス上の余裕）");
        sb.AppendLine();
        sb.Append(s.HomeRunProfile.BattedBallMarkdown());
        sb.AppendLine();
        sb.AppendLine("## design-14 第1段（P1）新プレー発生率（両軍計/試合）");
        sb.AppendLine();
        sb.AppendLine("| プレー | 値/試合 |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(c, $"| 野選（FC） | {s.FieldersChoicePerGame:F3} |");
        sb.AppendLine(c, $"| 振り逃げ | {s.DroppedThirdStrikePerGame:F3} |");
        sb.AppendLine(c, $"| 失策連鎖 | {s.ErrorExtraAdvancePerGame:F3} |");
        sb.AppendLine(c, $"| 失策の打席の走者アウト | {s.ErrorPlayRunnerOutsPerGame:F3} |");
        sb.AppendLine(c, $"| 捕球ミス×非フォース二塁走者（件数: 計/三塁で刺殺/二塁に留まる） | {s.TotalCatchErrorSecondRunner}/{s.TotalCatchErrorSecondRunnerOutAtThird}/{s.TotalCatchErrorSecondRunnerHeld} |");
        sb.AppendLine(c, $"| 敬遠 | {s.IntentionalWalksPerGame:F3} |");
        sb.AppendLine(c, $"| 一・三塁重盗 | {s.DoubleStealThirdBreaksPerGame:F3} |");
        sb.AppendLine(c, $"| 暴投・パスボール | {s.WildPitchesPerGame:F3} |");
        sb.AppendLine(c, $"| 盗塁成功率（参考） | {s.StealSuccessRate:P1}（試行 {s.TotalStealAttempts}） |");
        sb.AppendLine(c, $"| うち二盗 | {s.StealSecondSuccessRate:P1}（試行 {s.TotalStealSecondAttempts}） |");
        sb.AppendLine(c, $"| うち三盗（一・二塁の重盗の先頭の走者を含む） | {s.StealThirdSuccessRate:P1}（試行 {s.TotalStealThirdAttempts}） |");
        sb.AppendLine(c, $"| 一・二塁重盗 | {s.DoubleStealsPerGame:F3}・成功率 {s.DoubleStealSuccessRate:P1}（試行 {s.TotalDoubleStealAttempts}） |");
        sb.AppendLine(c, $"| 犠打（1チーム1試合・参考） | {s.SacrificeHitsPerTeam:F2} |");
        sb.AppendLine(c, $"| 犠打成功率（参考） | {s.SacrificeBuntSuccessRate:P1}（試行 {s.TotalSacrificeBunts}） |");
        sb.AppendLine(c, $"| バント封殺率（参考） | {s.BuntForceOutRate:P1}（試行 {s.TotalSacrificeBunts}） |");
        sb.AppendLine(c, $"| バント内野安打率（参考） | {s.BuntInfieldHitRate:P1}（試行 {s.TotalSacrificeBunts}） |");
        sb.AppendLine(c, $"| スクイズ本塁封殺率（参考） | {s.SqueezeRunnerOutAtHomeRate:P1}（試行 {s.TotalSqueezeBallInPlay}） |");
        sb.AppendLine();
        sb.AppendLine("## 守備位置別・フライ/ゴロ別 失策内訳（issue #532）");
        sb.AppendLine();
        sb.AppendLine(c,
            $"- 外野失策シェア: {s.OutfieldErrorShare:P1}（外野失策 {s.OutfieldErrors} / 全失策 {s.TotalLoggedErrors}）目標帯 {BandText.Pct(bands?.OutfieldErrorShare)}");
        sb.AppendLine("- 機会＝その位置が処理した打球（凡打 or 失策出塁。安打で終わった打球は除く）／落球・失策＝そのうち ReachedOnError");
        sb.AppendLine("- 外野手のファンブル（安打＋失策）は、機会と失策の両方に数える。ファンブルしなかった安打は機会に入らないので、外野のゴロの率は失策のしやすさを表さない（「-」。件数は残す）");
        sb.AppendLine();
        sb.AppendLine("| 守備位置 | フライ機会 | 落球 | 率 | ゴロ機会 | 失策 | 率 |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        long totFlyCh = 0, totFlyErr = 0, totGrCh = 0, totGrErr = 0;
        foreach (var pos in ReportPositions)
        {
            var pi = (int)pos;
            var flyCh = s.FlyChancesByPos[pi];
            var flyErr = s.FlyErrorsByPos[pi];
            var grCh = s.GroundChancesByPos[pi];
            var grErr = s.GroundErrorsByPos[pi];
            totFlyCh += flyCh; totFlyErr += flyErr; totGrCh += grCh; totGrErr += grErr;
            var isOutfield = pos is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField;
            var grRate = isOutfield ? "-" : Rate(grErr, grCh).ToString("P2", c);
            sb.AppendLine(c,
                $"| {PositionName(pos)} | {flyCh} | {flyErr} | {Rate(flyErr, flyCh):P2} | {grCh} | {grErr} | {grRate} |");
        }
        sb.AppendLine(c,
            $"| 合計 | {totFlyCh} | {totFlyErr} | {Rate(totFlyErr, totFlyCh):P2} | {totGrCh} | {totGrErr} | {Rate(totGrErr, totGrCh):P2} |");
        sb.AppendLine();
        sb.AppendLine("## 球種別の空振り率・チェイス率（設計書15 Phase E-4）");
        sb.AppendLine();
        sb.AppendLine("- 空振り率 = 空振り / スイング（当てにいって空を切った割合）");
        sb.AppendLine("- チェイス率 = ゾーン外でのスイング / ゾーン外の球（釣られ率）");
        sb.AppendLine();
        sb.AppendLine("| 球種 | 空振り率 | チェイス率 | スイング数 | ゾーン外球数 |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (PitchType t in System.Enum.GetValues(typeof(PitchType)))
        {
            var swings = s.SwingsByPitchType[(int)t];
            if (swings == 0) continue; // 生成レパートリーに無い球種は出さない
            sb.AppendLine(c,
                $"| {PitchTypeName(t)} | {s.WhiffRateOf(t):P1} | {s.ChaseRateOf(t):P1} | {swings} | {s.OutOfZoneByPitchType[(int)t]} |");
        }
        sb.AppendLine();
        sb.AppendLine("## チーム得点分布（各試合の両チーム得点）");
        var total = s.Games * 2.0;
        for (var r = 0; r < 15; r++)
        {
            var pct = s.RunsPerTeamHistogram[r] / total;
            var bar = new string('#', (int)Math.Round(pct * 100));
            sb.AppendLine(c, $"- {r,2}点: {pct,6:P1} {bar}");
        }
        return sb.ToString();
    }

    /// <summary>失策内訳レポートの守備位置の並び（issue #532。投→捕は最後）。</summary>
    private static readonly FieldPosition[] ReportPositions =
    {
        FieldPosition.Pitcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
        FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField,
        FieldPosition.CenterField, FieldPosition.RightField, FieldPosition.Catcher,
    };

    private static double Rate(long errors, long chances) => chances > 0 ? (double)errors / chances : 0.0;

    /// <summary>守備位置の日本語表示名（失策内訳レポート用）。</summary>
    private static string PositionName(FieldPosition p)
        => FieldPositionNames.Kanji2(p) is { Length: > 0 } s ? s : p.ToString();

    /// <summary>球種の日本語表示名（用語集準拠）。</summary>
    private static string PitchTypeName(PitchType t) => t switch
    {
        PitchType.Fastball => "ストレート",
        PitchType.TwoSeam => "ツーシーム",
        PitchType.Cutter => "カットボール",
        PitchType.Slider => "スライダー",
        PitchType.Curve => "カーブ",
        PitchType.Fork => "フォーク",
        PitchType.Changeup => "チェンジアップ",
        PitchType.Shuuto => "シュート",
        PitchType.Sinker => "シンカー",
        PitchType.SlowCurve => "スローカーブ",
        PitchType.Sweeper => "スイーパー",
        _ => t.ToString(),
    };
}
