using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 裏試合フルシム化の標準実装（設計書05 §1.4 / #43）。両校の永続ロスター（<see cref="NationRosters"/>）から
/// Team を組み、<see cref="GameEngine.Play"/> で1球単位に解決し、ボックススコアを全国通算成績へ畳み込む。
/// 敵AI采配（<see cref="IEnemyBrainFactory"/>）を注入すれば全校の継投・交代も駆動する（既定 null＝無指示）。
/// </summary>
public sealed class BackgroundMatchResolver : IBackgroundMatchResolver, IReplayDeferringResolver
{
    private readonly NationRosters _rosters;
    private readonly GameContext _ctx;
    private readonly NationTournamentStats? _stats;
    private readonly int _yearIndex;
    private readonly ModernRules? _modernRules;
    private readonly int? _calendarYear;
    private readonly IEnemyBrainFactory? _brains;
    private readonly System.Action<int, int, GameResult>? _onMatch;
    private readonly System.Action? _afterMatch;
    private readonly bool _useRegionalStadiumTier;
    private readonly bool _summerStadiums;
    private readonly bool _prefectureFinalStadiums;
    private readonly int? _venuePrefectureId;
    private readonly IMatchReplayCollector? _replays;

    /// <summary>
    /// 球場抽選の専用ストリームid（設計書13）。自校の試合（Shell の PlayerMatchResolver）と同じ値＝
    /// 同じ流儀で引く。Fork は親状態を進めないので、本編の乱数列（<c>rng.Fork(2)</c>）は変わらない。
    /// </summary>
    private const ulong StadiumStreamId = TournamentForkKeys.StadiumDraw;

    /// <param name="onMatch">
    /// 解決した各裏試合の (先攻校ID, 後攻校ID, 結果) を受け取る任意コールバック（記録の解像度2層, Q15未決2）。
    /// Shell が自校関与＋注目試合のボックススコア/継投履歴を選択保存するのに使う（null＝記録なし＝成績のみ）。
    /// </param>
    /// <param name="afterMatch">
    /// 各裏試合を1つ解決し終えるたびに呼ぶ任意フック（#208）。Shell の背景ワーカーが「試合と試合の合間で
    /// スロットル状態を見てスピン待機／即継続する」ために使う＝ライブ観戦中はここで即座に手を止められ、
    /// 県丸ごとを走り切ってしまわない（stop-the-world GC の連発を止める）。結果・乱数には触れない＝決定論不変。
    /// </param>
    /// <param name="useRegionalStadiumTier">
    /// 県大会（夏・秋）の汎用ティア球場を使うか（issue #636・設計書13 §1）。true なら試合ごとのラウンド
    /// （<see cref="TournamentMatchContext.RoundsRemaining"/>）から <see cref="RegionalStadiumTier"/> で球場を決め、
    /// 自校の試合と同じラウンドで同じティアの球場を使う。既定 false＝<paramref name="ctx"/> の Field のまま
    /// （甲子園・センバツ・地区大会・神宮・展望用の打ち直しなど、県大会の本戦でない呼び出し）。
    /// </param>
    /// <param name="summerStadiums">
    /// 夏の県大会か（issue #956）。<see cref="RegionalStadiumTier"/> へそのまま渡す＝神奈川の横浜スタジアムは夏だけ。
    /// </param>
    /// <param name="prefectureFinalStadiums">
    /// 準決勝・決勝を県の決勝球場（<see cref="RegionalStadiumTier.FinalStadiumFor"/>）で戦うか。既定 true（夏・秋の県大会）。
    /// 秋季地区予選は false＝県を渡さず汎用の県営級（Shell の MatchStadium と同じ・2026-11-15 決定27・issue #1020）。
    /// </param>
    /// <param name="venuePrefectureId">
    /// 球場を決める県を試合の学校に依らず固定する（地区大会＝その年の開催県・issue #1860）。null なら後攻校の県。
    /// 地区大会は他県の校が集まるので、準決勝・決勝の球場は開催県のもの（<c>prefectureFinalStadiums</c> が true のときだけ効く）。
    /// </param>
    /// <param name="replays">
    /// 注目試合の再生データの受け口（issue #1580）。試合ごとに残す理由を尋ね、残す試合だけ解いた入力
    /// （開始乱数状態・両チーム・試合設定）を渡す。null＝残さない。結果・乱数には触れない＝決定論不変。
    /// </param>
    public BackgroundMatchResolver(
        NationRosters rosters, GameContext ctx, int yearIndex,
        NationTournamentStats? stats = null, ModernRules? modernRules = null, int? calendarYear = null,
        IEnemyBrainFactory? brains = null, System.Action<int, int, GameResult>? onMatch = null,
        System.Action? afterMatch = null, bool useRegionalStadiumTier = false, bool summerStadiums = false,
        bool prefectureFinalStadiums = true, IMatchReplayCollector? replays = null, int? venuePrefectureId = null)
    {
        _rosters = rosters;
        _ctx = ctx;
        _stats = stats;
        _yearIndex = yearIndex;
        _modernRules = modernRules;
        _calendarYear = calendarYear;
        _brains = brains;
        _onMatch = onMatch;
        _afterMatch = afterMatch;
        _useRegionalStadiumTier = useRegionalStadiumTier;
        _summerStadiums = summerStadiums;
        _prefectureFinalStadiums = prefectureFinalStadiums;
        _venuePrefectureId = venuePrefectureId;
        _replays = replays;
    }

    public GameResult Resolve(School away, School home, IRandomSource rng, TournamentMatchContext? context = null)
    {
        var result = ResolveDeferringReplay(away, home, rng, context, out var replay);
        if (replay is not null) PublishReplay(replay);
        return result;
    }

    /// <inheritdoc/>
    public void PublishReplay(MatchReplayRecord replay) => _replays?.Collect(replay);

    /// <inheritdoc/>
    public GameResult ResolveDeferringReplay(
        School away, School home, IRandomSource rng, TournamentMatchContext? context, out MatchReplayRecord? replay)
    {
        replay = null;
        var awayAceRest = AceRestContext.From(context, home.Tier);
        var homeAceRest = AceRestContext.From(context, away.Tier);
        // 学校の強さは格下の上振れ（issue #2185）が読む。
        var awayTeam = WithBrain(_rosters.TeamFor(away, _yearIndex, _modernRules, _calendarYear, awayAceRest), away)
            with { SchoolStrength = away.Strength };
        var homeTeam = WithBrain(_rosters.TeamFor(home, _yearIndex, _modernRules, _calendarYear, homeAceRest), home)
            with { SchoolStrength = home.Strength };
        // 試合間の回復モデル（設計書02 §1.1e-2）。裏試合は自校非関与＝両校とも (校ID, 背番号) キー。
        var (awayRecovery, homeRecovery) = PitchRecoveryLookup.ForMatch(
            context, _ctx.PitchRecovery,
            PitchRecoveryLookup.AllPlayers(awayTeam), p => PitcherLedgerKey.ForOpponent(away.Id, p.UniformNumber),
            PitchRecoveryLookup.AllPlayers(homeTeam), p => PitcherLedgerKey.ForOpponent(home.Id, p.UniformNumber));
        // コールドの有無は大会側が試合ごとに決める（自校の試合と同じ判定・issue #3433）。大会に紐付かない一戦は渡された設定のまま。
        var baseCtx = context is null || context.MercyRule == _ctx.MercyRuleEnabled
            ? _ctx : _ctx with { MercyRuleEnabled = context.MercyRule };
        var ctx = _useRegionalStadiumTier
            // 県大会は両校とも同じ県＝後攻校の県で準決勝・決勝の球場を決める（東京は神宮・issue #904、神奈川の夏は横浜スタジアム・issue #956）
            ? baseCtx with { Field = RegionalStadiumTier.For(context?.RoundsRemaining, rng.Fork(StadiumStreamId),
                _prefectureFinalStadiums ? _venuePrefectureId ?? home.PrefectureId : null, _summerStadiums) }
            : baseCtx;
        var matchRng = rng.Fork(2);
        // 注目試合は開始前の乱数状態を控える（Fork は新しい乱数源＝控えても本流・試合の乱数列は動かない）。
        var replayReasons = _replays?.Evaluate(away, home) ?? NotableReason.None;
        var replayState = replayReasons != NotableReason.None ? (matchRng as Core.Xoshiro256Random)?.CaptureState() : null;
        var result = GameEngine.Play(
            awayTeam, homeTeam, ctx, matchRng, awayPitchRecovery: awayRecovery, homePitchRecovery: homeRecovery);
        // 再生データは積まずに返す（積むのは Resolve＝ランナーが記録したとき・issue #2240）。
        if (replayState is not null)
            replay = MatchReplayFactory.ForBackground(
                away, home, awayTeam, homeTeam, ctx, replayState, awayRecovery, homeRecovery, result, replayReasons, context);
        _stats?.FoldMatch(away.Id, home.Id, result);
        _onMatch?.Invoke(away.Id, home.Id, result);
        _afterMatch?.Invoke();   // #208: 試合の合間でワーカーがスロットル（Paused=停止）を反映できる継ぎ目。
        return result;
    }

    /// <summary>
    /// 采配を差し、打順の並べ替え（調子）まで自校の相手と同じ入口で仕上げる（issue #2988・設計書11 §5）。
    /// 並べ替えの乱数は学校ID＋年度＋母種の専用ストリーム＝試合の乱数列は動かない。
    /// </summary>
    private Team WithBrain(Team team, School school)
        => _brains is null ? team : _brains.PrepareTeam(team, school, _yearIndex, _rosters.Deps.SeedMix);
}

/// <summary>
/// 学校ごとの敵AI采配ブレインを供給する継ぎ目（設計書11 / #40）。エンジンは敵AIの実装（EnemyAiFactory は
/// Shell 側にある）に依存しないため、注入で疎結合に保つ。null なら無指示（従来の裏試合挙動）。
/// </summary>
public interface IEnemyBrainFactory
{
    Match.Tactics.ITacticsBrain? BrainFor(School school);

    /// <summary>
    /// 学校のチームを試合に出す形へ仕上げる（采配を差し、打順を調子で並べ替える・issue #2988）。
    /// 自校の相手（Shell の PlayerMatchResolver）と同じ <see cref="EnemyAiFactory.PrepareTeam"/> を通すこと＝
    /// 同じ学校・同じ年度なら自校の相手としても裏試合でも同じ打順になる（設計書11 §5）。
    /// </summary>
    Team PrepareTeam(Team team, School school, int yearIndex, ulong seedMix);
}
