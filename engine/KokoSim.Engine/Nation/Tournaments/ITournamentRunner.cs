using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 対話で進める大会の進行体の共通の口（issue #772）。勝ち抜き戦（<see cref="TournamentRunner"/>）と
/// 地区予選のブロックリーグ戦（<see cref="BlockLeagueRunner"/>）を、Shell（GameSession・ホーム・大会タブ）が
/// 同じ手順で進められるようにする。
///
/// <para>契約（両実装で同じ）:</para>
/// <list type="bullet">
/// <item>自校の試合で止まる（<see cref="NextOpponent"/>・<see cref="NextMatchDay"/>）。自校が出ない試合は背景で解く</item>
/// <item><see cref="PlayNextPlayerMatch"/>（一括）と <see cref="BeginNextPlayerMatch"/>→<see cref="CompleteNextPlayerMatch"/>
///   （ライブ観戦）は同じ大会展開になる（決定論）</item>
/// <item><see cref="Finished"/> になったら自校の大会は終わり。残りの裏試合は <see cref="BracketResolutionPending"/> の間
///   <see cref="StepBracketResolution"/> で刻む</item>
/// <item>試合と試合の間だけ <see cref="CaptureState"/> で保存できる</item>
/// </list>
/// </summary>
public interface ITournamentRunner
{
    string Title { get; }
    /// <summary>自校がまだ大会に残っているか（勝ち抜き戦＝未敗退。リーグ戦＝全節を消化するまで真）。</summary>
    bool PlayerActive { get; }
    /// <summary>自校が優勝したか（リーグ戦には優勝が無い＝常に偽）。</summary>
    bool IsChampion { get; }
    /// <summary>自校にとって大会が終了したか。</summary>
    bool Finished { get; }
    string? ChampionName { get; }
    School? NextOpponent { get; }
    /// <summary>次戦の試合日（大会開幕からの相対日）。</summary>
    int NextMatchDay { get; }
    /// <summary>出場校数（日程表の日割りの母数）。</summary>
    int FieldSize { get; }
    int TotalRounds { get; }
    /// <summary>次戦の呼び名（「準決勝」「リーグ第2戦」等）。</summary>
    string RoundName { get; }
    /// <summary>
    /// 次戦の残りラウンド数（決勝=1・準決勝=2…。試合に渡す <see cref="TournamentMatchContext.RoundsRemaining"/> と同じ値）。
    /// 次戦が無ければ null。ホーム画面が次戦の球場（屋内なら天気を出さない・issue #1020）を引くのに使う。
    /// </summary>
    int? NextMatchRoundsRemaining { get; }

    PlayerMatchOutcome PlayNextPlayerMatch();
    LivePlayerMatch BeginNextPlayerMatch();
    PlayerMatchOutcome CompleteNextPlayerMatch(GameResult result);
    bool HasPendingLiveMatch { get; }
    LivePlayerMatch ResumePendingLiveMatch();

    /// <summary>試合ログ（通算戦績の集計キー）＋表の形。リーグ戦は節ごとの対戦を「ラウンド」として返す。</summary>
    TournamentBracketView BuildBracketView();
    /// <summary>
    /// 現ラウンドの自校非関与カードを先に解いてメモ化 resolver を温める。<paramref name="maxParallelism"/> は
    /// 同時に解くカード数（既定1＝逐次）。カードごとに独立 Fork・ランナー状態は読み取り専用なので、
    /// 並列でも結果は逐次と一致する（BackgroundPrefetchTests）。
    /// </summary>
    void PrefetchCurrentRoundBackgroundCards(int maxParallelism = 1);
    /// <summary>
    /// <see cref="PrefetchCurrentRoundBackgroundCards"/> の中身を1カード＝1つの仕事に分けて返す（呼び元が好きな
    /// 刻みで回せる＝ブラウザ版はコマごとに少しずつ回す・#1588）。乱数の Fork はここで済ませるので、
    /// 返した仕事をどの順・どの刻みで回しても結果は同じ。状況により空。
    /// </summary>
    IReadOnlyList<Action> CurrentRoundPrefetchJobs();
    /// <summary>
    /// 自校の山に関係しない裏カードを、次のラウンド以降まで先に解く先読みを作る（issue #2240・<see cref="BracketLookahead"/>）。
    /// メインスレッドで呼ぶ（樹形図・球数の台帳の写し・乱数の Fork をここで取る）。返したものは背景スレッドで回してよい。
    /// 解く結果は本解決と同じ（BackgroundPrefetchTests）。先読みできない（集計モデル・自校の大会が終わった・観戦中・
    /// 解くカードが無い・リーグ戦）なら null。
    /// </summary>
    BracketLookahead? CreateLookahead();

    bool BracketResolutionPending { get; }
    int RemainingBracketRounds { get; }
    void StepBracketResolution();
    void DrainBracketResolution();

    bool CanCaptureState { get; }
    TournamentRunnerState CaptureState();

    /// <summary>
    /// 自校の次戦に実際に効く天気（状態＋気温）を、試合を解決せずに覗く（表示用, Issue #803）。
    /// 後で <see cref="PlayNextPlayerMatch"/>／<see cref="BeginNextPlayerMatch"/> が辿るのと同一の
    /// Fork鎖（本流rng→対戦カードのFork→試合Fork→天候Fork）を辿るだけで、rng を1つも消費しない
    /// （Fork は親の状態を進めない, 不変条件#2）＝覗いた値と実際に試合へ適用される値は常に一致する
    /// （<see cref="WeatherModel.SampleForMatch"/> 参照。UIで抽選し直さない契約）。
    /// 次戦相手が未確定（<see cref="Finished"/> 等）なら null。
    /// </summary>
    WeatherSample? PeekNextMatchWeather(WeatherCoefficients coefficients);

    /// <summary>
    /// 自校の次戦に実際に効く風を覗く（試合前画面の表示用, issue #1810）。<see cref="PeekNextMatchWeather"/> と同じ Fork 鎖で
    /// rng を消費しない。<paramref name="field"/> は実試合に渡る球場の寸法（風の癖を持つ球場かどうかで向きの分布が変わる）。
    /// 屋内・風/天気が無効・次戦相手が未確定なら null（＝無風扱い）。
    /// </summary>
    WindSample? PeekNextMatchWind(WeatherCoefficients weather, WindCoefficients wind, FieldGeometry field);

    /// <summary>
    /// 自校の次戦で <see cref="IPlayerMatchResolver"/>（Resolve／BeginLive）に渡される試合 rng そのものを、
    /// 試合を解決せずに覗く（試合開始前の画面の球場表示用）。<see cref="PeekNextMatchWeather"/> と同じ Fork 鎖の
    /// 途中までを返すだけで、本流 rng を1つも消費しない（Fork は親の状態を進めない, 不変条件#2）。
    /// 返した rng から引くのは呼び出し側の自由（毎回新しい Fork なので何度覗いても同じ列になる）。
    /// 次戦相手が未確定なら null。
    /// </summary>
    IRandomSource? PeekNextPlayerMatchRng();

    /// <summary>
    /// 自校の次戦で <see cref="IPlayerMatchResolver"/>（Resolve／BeginLive）に渡される試合の文脈（残りの回戦数・試合日・
    /// 球数の台帳・温存の塩）を、試合を解決せずに覗く（試合開始前の画面＝オーダー交換で、相手の先発を実際の試合と
    /// 同じエース温存の判断で組むため。issue #2279）。<see cref="PeekNextPlayerMatchRng"/> と同じく本流 rng を消費しない。
    /// 台帳は runner が持つ実物（写しではない）＝覗いた時点の登板が入っている。温存の判断に使う自校（ティア）も、
    /// 試合で resolver に渡る runner の自校そのものを返す。次戦相手が未確定なら null。
    /// </summary>
    NextMatchPeek? PeekNextMatchContext();
}

/// <summary>
/// 自校の次戦で resolver に渡る自校と試合の文脈（<see cref="ITournamentRunner.PeekNextMatchContext"/>・issue #2279）。
/// </summary>
public sealed record NextMatchPeek(School Manager, TournamentMatchContext Context);
