using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>1試合の結果（ボックススコア要約＋速報記録）。</summary>
public sealed record GameResult
{
    public required string AwayName { get; init; }
    public required string HomeName { get; init; }
    public required int AwayRuns { get; init; }
    public required int HomeRuns { get; init; }
    public required int InningsPlayed { get; init; }
    /// <summary>コールドゲーム（マーシールール）成立で打ち切られたか（設計書05 §1.3, OPEN-QUESTIONS Q18）。</summary>
    public bool MercyEnded { get; init; }
    public required int TotalPitches { get; init; }
    public required int PitcherChanges { get; init; }
    /// <summary>選手交代の回数（代打・代走・守備固め・DH解除。設計書09 §6, 無指示/控え空なら0）。</summary>
    public int AwaySubstitutions { get; init; }
    public int HomeSubstitutions { get; init; }
    /// <summary>本塁クロスプレーで刺された走者の総数（両軍計。バックホーム憤死, 設計書12 §3 F2。統計参考値）。</summary>
    public int HomePlayOuts { get; init; }
    /// <summary>単打の一塁→三塁レースで三塁憤死した走者の総数（両軍計。Issue #89, 設計書12 §3.5。統計参考値）。</summary>
    public int ThirdPlayOuts { get; init; }
    /// <summary>併殺打の総数（両軍計。GIDP＝二塁封殺＋打者一塁アウト, Issue #369。統計参考値）。</summary>
    public int DoublePlayCount { get; init; }

    // ===== design-14 第1段（P1）新プレー発生数（両軍計。統計参考値） =====
    public int FieldersChoiceCount { get; init; }
    /// <summary>併殺を狙わず先の走者だけを封殺し、打者を一塁に残した数（両軍計・issue #797。統計参考値）。</summary>
    public int LeadRunnerForceOnlyCount { get; init; }
    public int DroppedThirdStrikeCount { get; init; }
    public int ErrorExtraAdvanceCount { get; init; }
    /// <summary>失策出塁の打席で塁上の走者がアウトになった数（両軍計・issue #903。統計参考値）。</summary>
    public int ErrorPlayRunnerOuts { get; init; }
    /// <summary>拾い直せず確定した捕球ミスで、非フォースの二塁走者がいた打席数（両軍計・issue #903。統計参考値）。</summary>
    public int CatchErrorSecondRunnerCount { get; init; }
    /// <summary>うち二塁走者が三塁を狙って刺された数（issue #903）。</summary>
    public int CatchErrorSecondRunnerOutAtThird { get; init; }
    /// <summary>うち二塁走者が二塁に留まった数（issue #903）。</summary>
    public int CatchErrorSecondRunnerHeld { get; init; }
    public int IntentionalWalkCount { get; init; }
    public int DoubleStealThirdBreakCount { get; init; }
    public int WildPitchCount { get; init; }

    /// <summary>イニング別得点（先攻/後攻）。要素数はチームが攻撃したイニング数。</summary>
    public IReadOnlyList<int> AwayLineScore { get; init; } = Array.Empty<int>();
    public IReadOnlyList<int> HomeLineScore { get; init; } = Array.Empty<int>();
    public int AwayHits { get; init; }
    public int HomeHits { get; init; }
    public int AwayErrors { get; init; }
    public int HomeErrors { get; init; }

    /// <summary>打席ごとのプレー記録（テキスト速報用）。</summary>
    public IReadOnlyList<PlayLogEntry> Log { get; init; } = Array.Empty<PlayLogEntry>();

    /// <summary>継投ログ（issue #209 表現。継投・投野交代・野手登板）。観測専用＝決定論digestには含めない。</summary>
    public IReadOnlyList<PitchingChangeEvent> PitchingChangeLog { get; init; } = Array.Empty<PitchingChangeEvent>();

    /// <summary>交代ログ（代打・代走・守備固め・投手交代・コンバート・DH解除を種別付きで, issue #920）。
    /// 観測専用＝決定論digest・統計帯には含めない（<see cref="GameProgress.Substitutions"/> の差分観測）。</summary>
    public IReadOnlyList<SubstitutionEvent> SubstitutionLog { get; init; } = Array.Empty<SubstitutionEvent>();

    /// <summary>采配AIが送った伝令のログ（issue #1739。攻撃／守備・伝令役・何打席目の頭か）。観測専用＝乱数を使わず、
    /// 決定論digest・統計帯には含めない（<see cref="GameProgress.Timeouts"/>）。プレイヤー自身の伝令は含まない（画面が自前で流す）。</summary>
    public IReadOnlyList<TimeoutEvent> TimeoutLog { get; init; } = Array.Empty<TimeoutEvent>();

    /// <summary>未決着で終わった打席の球（設計書24 §9・issue #1908）。観測専用＝決定論digestには含めない。</summary>
    public IReadOnlyList<UnresolvedPlateAppearance> UnresolvedPlateAppearances { get; init; } = Array.Empty<UnresolvedPlateAppearance>();

    /// <summary>盗塁の企図（起きた順・両軍。設計書24 §9・issue #1908）。観測専用＝決定論digestには含めない。</summary>
    public IReadOnlyList<StealAttemptEvent> StealLog { get; init; } = Array.Empty<StealAttemptEvent>();

    /// <summary>盗塁死を除く、打席の外の走塁アウト（設計書24 §9・issue #1909）。観測専用＝決定論digestには含めない。</summary>
    public IReadOnlyList<RunnerOutEvent> RunnerOutLog { get; init; } = Array.Empty<RunnerOutEvent>();

    /// <summary>個人打撃成績（打順順9人）。</summary>
    public IReadOnlyList<BattingLine> AwayBatting { get; init; } = Array.Empty<BattingLine>();
    public IReadOnlyList<BattingLine> HomeBatting { get; init; } = Array.Empty<BattingLine>();
    /// <summary>個人投手成績（登板順）。</summary>
    public IReadOnlyList<PitchingLine> AwayPitching { get; init; } = Array.Empty<PitchingLine>();
    public IReadOnlyList<PitchingLine> HomePitching { get; init; } = Array.Empty<PitchingLine>();
    /// <summary>登板ごとの投手成績（実際の登板順・同じ投手が戻れば別の行。issue #1693）。観測専用＝digest・統計には含めない。
    /// 同じ投手の行の合計は <see cref="AwayPitching"/>／<see cref="HomePitching"/> の1行と一致する。</summary>
    public IReadOnlyList<PitchingLine> AwayPitchingAppearances { get; init; } = Array.Empty<PitchingLine>();
    public IReadOnlyList<PitchingLine> HomePitchingAppearances { get; init; } = Array.Empty<PitchingLine>();

    /// <summary>表示用の投手成績。登板ごとの行があればそれ、無ければ（抽象シム等）1人1行の累計。</summary>
    public IReadOnlyList<PitchingLine> PitchingForDisplay(bool away)
    {
        var stints = away ? AwayPitchingAppearances : HomePitchingAppearances;
        return stints.Count > 0 ? stints : away ? AwayPitching : HomePitching;
    }
    /// <summary>個人守備成績（失策があった選手のみ。issue #91）。合計は AwayErrors/HomeErrors と一致する。</summary>
    public IReadOnlyList<FieldingLine> AwayFielding { get; init; } = Array.Empty<FieldingLine>();
    public IReadOnlyList<FieldingLine> HomeFielding { get; init; } = Array.Empty<FieldingLine>();

    /// <summary>
    /// バッテリーごとの守備アウト数（設計書23 §2.3・issue #933。ID を持つ選手だけ）。自校の積み重ねの記録
    /// （<see cref="Season.BatteryLedger.AddGame"/>）の材料。観測データ＝決定論digestには含めない。
    /// </summary>
    public IReadOnlyList<BatteryOutsLine> AwayBatteryOuts { get; init; } = Array.Empty<BatteryOutsLine>();
    public IReadOnlyList<BatteryOutsLine> HomeBatteryOuts { get; init; } = Array.Empty<BatteryOutsLine>();

    /// <summary>
    /// 選手×守備位置ごとの守備アウト数（issue #1636。ID を持つ選手だけ・指名打者は数えない）。自校の守った位置の適性の育ち
    /// （<see cref="Season.MatchGrowthModel.ApplyFieldingAptitude"/>）の材料。観測データ＝決定論digestには含めない。
    /// </summary>
    public IReadOnlyList<FieldingOutsLine> AwayFieldingOuts { get; init; } = Array.Empty<FieldingOutsLine>();
    public IReadOnlyList<FieldingOutsLine> HomeFieldingOuts { get; init; } = Array.Empty<FieldingOutsLine>();

    /// <summary>采配の集計（盗塁・犠打・スクイズ。無指示＝全ゼロ）。設計書09/11。</summary>
    public TacticsTally AwayTactics { get; init; } = new();
    public TacticsTally HomeTactics { get; init; } = new();

    /// <summary>
    /// 試合中に発生した怪我（設計書03 §3.5, 両軍・発生順）。
    /// 自校分は試合後に <see cref="Season.MatchInjuryLedger"/> がロスターへ反映する。
    /// </summary>
    public IReadOnlyList<MatchInjuryEvent> Injuries { get; init; } = Array.Empty<MatchInjuryEvent>();

    /// <summary>
    /// 怪我・足つりが試合へどう効いたか（残った・代わった・痛みを押した。両軍・起きた順・issue #3305）。
    /// 観測専用＝決定論digestには含めない（<see cref="GameProgress.Ailments"/>）。
    /// </summary>
    public IReadOnlyList<MatchAilmentEvent> Ailments { get; init; } = Array.Empty<MatchAilmentEvent>();

    /// <summary>
    /// デバッグの強制発動（設計書17 §6.1, F4）を1回でも使ったか。真の試合は<b>結果が人為的</b>なので、
    /// 決定論ゲート（digest）にも統計集計にも入れてはいけない。既定 false＝通常の試合。
    /// </summary>
    public bool HasForcedOutcomes { get; init; }

    /// <summary>注入シナリオid（設計書17 §3.4）。非nullなら開始状態が baseline と違う＝digest対象外。</summary>
    public string? ScenarioId { get; init; }

    /// <summary>項目が多いので自動生成に任せない（ブラウザ版のコンパイルが通らない。LargeRecordHashCodeTests）。等値比較は record のまま。</summary>
    public override int GetHashCode() => GetType().GetHashCode();

    public bool HomeWon => HomeRuns > AwayRuns;
    public bool Tied => HomeRuns == AwayRuns;
    public int TotalRuns => AwayRuns + HomeRuns;
    public int RunDifferential => Math.Abs(HomeRuns - AwayRuns);

    /// <summary>
    /// サヨナラ勝ちで終局したか（issue #863）。後攻が最終回（延長含む）の裏で勝ち越して終わった試合のみ。
    /// コールドゲーム（<see cref="MercyEnded"/>）はルール上「サヨナラ」と呼ばないので除く。
    /// 既にリードして裏の攻撃を行わずに終わった「サヨナラでない後攻勝ち」は、その回の
    /// <see cref="HomeLineScore"/> が記録されない（裏を省略する）ため <see cref="AwayLineScore"/> より
    /// 1少なくなり、ここで自然に false になる（<see cref="GameEngine"/> の打ち切り判定の構造上、後攻が
    /// 最終回以降の裏で勝ち越した瞬間は必ず即座に試合が終わる＝「3アウトを消化してから後攻が勝ち越す」
    /// 経路は存在しない。打席途中の打ち切りも含め全経路がこの性質を満たす）。
    /// </summary>
    public bool WalkoffWin => HomeWon && !MercyEnded && HomeLineScore.Count == AwayLineScore.Count;
}

/// <summary>1チームの采配集計（設計書09/11。記録のみ＝試合結果に影響しない）。</summary>
public sealed record TacticsTally(
    int StealAttempts = 0, int StealSuccesses = 0, int SacrificeBunts = 0, int SacrificeBuntSuccesses = 0,
    int Squeezes = 0,
    // 封殺率の実測用（issue bunt-no-take-on-ball-pitches）: BuntForceOuts はバント経路
    // （ForceOutAtSecond/Third/Home）の合算、SqueezeBallInPlay/SqueezeRunnerOutAtHome はスクイズで
    // ボールが実際にプレーされた回数とそのうち三塁走者が本塁で刺された回数。
    int BuntForceOuts = 0, int SqueezeBallInPlay = 0, int SqueezeRunnerOutAtHome = 0,
    // 三盗の内数（issue #949 の実測用）。
    int StealThirdAttempts = 0, int StealThirdSuccesses = 0,
    // バント内野安打（オールセーフ含む, issue #1092）。分母は SacrificeBunts と同じ。
    int BuntInfieldHits = 0,
    // 一・二塁の重盗（issue #2430 の実測用）。仕掛けた球の数＝個人の盗塁企図の内数ではない。
    int DoubleStealAttempts = 0, int DoubleStealSuccesses = 0);

/// <summary>
/// 試合エンジン（設計書01 §3）。イニング進行・走塁・得点・継投・疲労・采配（設計書09）を統括する。
/// 9イニング標準、同点なら延長（上限あり）、後攻勝ち越しでサヨナラ終了。決定論。
/// Team.Tactics が null（無指示）の間はサイン・指示の分岐を一切通らず、従来の挙動・統計帯と完全一致する。
/// </summary>
public static partial class GameEngine
{
    // ── バッチ実行（従来API）。全打席を一括で消化する。統計・バランス・裏試合の監督戦はこれ。 ──
    // 内部は Steps(...) を drain するだけ＝対話進行と単一コードパス（決定論ゲートで前後一致を固定）。
    public static GameResult Play(
        Team awayTeam, Team homeTeam, GameContext ctx, IRandomSource rng,
        IReadOnlyDictionary<Player, int>? awayPriorWeekPitches = null,
        IReadOnlyDictionary<Player, int>? homePriorWeekPitches = null,
        IReadOnlyDictionary<Player, double>? awayPitchRecovery = null,
        IReadOnlyDictionary<Player, double>? homePitchRecovery = null)
    {
        var p = NewProgress(
            awayTeam, homeTeam, ctx, rng, awayPriorWeekPitches, homePriorWeekPitches,
            awayPitchRecovery: awayPitchRecovery, homePitchRecovery: homePitchRecovery);
        foreach (var _ in Steps(p)) { /* drain */ }
        return BuildResult(p);
    }

    // ── ステップ実行（外部が1打席ずつ引く。采配を挟む対話進行の土台） ──

    /// <summary>
    /// 試合の進行状態を新規に用意する（TeamState 構築・球数予算・当日の出来 dayForm 抽選まで）。
    /// dayForm 抽選で rng を消費する順序は従来 Play と同一。以降の rng 消費は打席解決で起きる。
    /// </summary>
    /// <param name="scenarioStart">
    /// 場面ジャンプの開始局面（設計書17 §3.4, F2）。null=通常どおり1回表の頭から。
    /// </param>
    /// <param name="awayPitchRecovery">
    /// 試合間の回復モデル（設計書02 §1.1e-2, issue #41 本流配線）で調整済みの実効目安投球数（先攻チーム分）。
    /// null=素の目安投球数のまま（従来挙動と完全一致・Balance CLI 等は常にこちら）。チームごとに別辞書にするのは、
    /// <see cref="Player"/> が値等価の record で、1つの辞書へ merge すると別校の選手が偶然全属性一致したとき
    /// 同一キーに潰れかねないため（校内は背番号が一意なので同一チーム内では衝突しない）。
    /// </param>
    /// <param name="homePitchRecovery">同上（後攻チーム分）。</param>
    /// <param name="awayPriorWeekPitches">
    /// 週間球数制限（設計書05 §1.3）の持ち越し球数＝この試合より前の直近1週間に投げた球数（先攻チーム分）。
    /// null=持ち越しなし（＝単一試合では上限に届かない＝従来挙動と完全一致）。
    /// <b>チームごとに別辞書</b>にするのは <paramref name="awayPitchRecovery"/> と同じ理由（Player の値等価衝突）。
    /// </param>
    /// <param name="homePriorWeekPitches">同上（後攻チーム分）。</param>
    public static GameProgress NewProgress(
        Team awayTeam, Team homeTeam, GameContext ctx, IRandomSource rng,
        IReadOnlyDictionary<Player, int>? awayPriorWeekPitches = null,
        IReadOnlyDictionary<Player, int>? homePriorWeekPitches = null,
        Debugging.ScenarioStart? scenarioStart = null,
        IReadOnlyDictionary<Player, double>? awayPitchRecovery = null,
        IReadOnlyDictionary<Player, double>? homePitchRecovery = null)
    {
        // 試合ごとの天候（気温）モデル（Issue #120）。専用Forkストリームで気温を1回引き、空気密度・投手消耗を
        // 派生させた ctx に差し替える。Fork は親 rng の状態を進めない＝以降の乱数順・決定論は不変。
        // Weather が null／無効なら ctx はそのまま（従来挙動と完全一致）。
        ctx = WeatherModel.ApplyForMatch(ctx, rng);
        // 試合ごとの風（issue #1614）。気温と同じく専用Forkストリームで1回引き、FieldGeometry.Wind を差し替える。
        // Weather が無効（または屋内）なら ctx はそのまま＝風も従来挙動と完全一致（WindModel.ApplyForMatch 内で判定）。
        ctx = WindModel.ApplyForMatch(ctx, rng);

        // デバッグ観測（設計書17 §4, F1）。既定オフ＝この分岐に入らず従来と完全に同じ経路。
        // ヘッダは「まだ1回も引いていない乱数状態」を持つ必要があるので、dayForm 抽選より前に組む。
        // 塩（issue #1855）を混ぜる前の状態を控える＝再現は同じ ctx.MatchSalt で同じ差し替えを辿る。
        var preSaltRng = rng;
        // ロードの塩（issue #1855）: 天候・風は塩の前の乱数から引き終えた。ここから先（当日の出来・1球ごとの解決）だけ差し替える。
        if (ctx.MatchSalt != 0UL) rng = rng.Fork(MatchSaltStreamId ^ ctx.MatchSalt);
        Debugging.GameTraceHeader? traceHeader = null;
        if (ctx.TracingEnabled)
        {
            traceHeader = BuildTraceHeader(awayTeam, homeTeam, ctx, preSaltRng, scenarioStart);
            // 値は素通しのデコレータ（設計書17 §4.5）。包んでも乱数列は1ビットも変わらない。
            rng = new Debugging.CountingRandomSource(rng);
            // AI校の思考の可視化（設計書17 §5 P4）。判断内訳の文字列を組ませるだけで判断は変えない。
            if (awayTeam.Tactics is IExplainTactics ax) ax.ExplainDecisions = true;
            if (homeTeam.Tactics is IExplainTactics hx) hx.ExplainDecisions = true;
        }

        var away = new TeamState(awayTeam, ctx.Batting.AbilityEffect.DeltaInt);
        var home = new TeamState(homeTeam, ctx.Batting.AbilityEffect.DeltaInt);
        // 球数制限（設計書05 §1.3）。既定 WeeklyPitchLimit=MaxValue＝無効＝従来の継投挙動と完全一致。
        // 持ち越しはチームごとに別辞書（SetPitchRecovery/SetDayForm と同じ理由＝Player が値等価の record）。
        away.SetWeeklyPitchBudget(ctx.WeeklyPitchLimit, awayPriorWeekPitches);
        home.SetWeeklyPitchBudget(ctx.WeeklyPitchLimit, homePriorWeekPitches);
        // 試合間の回復モデル（設計書02 §1.1e-2）。既定 null＝素の目安投球数のまま＝従来挙動と完全一致。
        away.SetPitchRecovery(awayPitchRecovery);
        home.SetPitchRecovery(homePitchRecovery);
        // 気温による実効目安球数の縮小（issue #1071）。ResolvedWeather が立つのは Weather が有効かつ屋外のときだけ
        // （WeatherModel.ApplyForMatch）＝それ以外は既定1.0のまま＝従来挙動と完全一致。両チーム同じ気温なので同じ倍率。
        var weatherStaminaFactor = ctx.ResolvedWeather is { } weatherSample
            ? WeatherModel.StaminaPitchFactor(weatherSample.TemperatureC, ctx.Weather!)
            : 1.0;
        away.SetWeatherStaminaFactor(weatherStaminaFactor);
        home.SetWeatherStaminaFactor(weatherStaminaFactor);
        // 連戦で戻りきっていない先発は、開始時から疲れを溜めた状態で始める（issue #2060・回復の注入が無ければ0）。
        away.BeginWithRecoveryDeficit();
        home.BeginWithRecoveryDeficit();

        // 試合限りの好不調（設計書02 §3.3b）: 試合開始時に全選手へ当日の揺らぎを付与。
        // 大半は微小・スパイクは十数試合に一度。事前に見えない（投げて/打って初めて分かる）。
        // チームごとに別辞書で TeamState へ持たせる（issue dayform-dictionary-shared-across-teams）:
        // SetPitchRecovery と同じ理由＝Player が値等価の record なので、1つの辞書へ merge すると
        // 別校の選手が偶然全属性一致したとき同一キーに潰れかねない（校内は背番号が一意なので
        // 同一チーム内では衝突しない）。
        var (awayDayForm, homeDayForm) = SampleDayForms(awayTeam, homeTeam, ctx, rng);
        ApplyUnderdogSurge(awayTeam, homeTeam, awayDayForm, homeDayForm, ctx, rng);
        away.SetDayForm(awayDayForm);
        home.SetDayForm(homeDayForm);

        var progress = new GameProgress(awayTeam, homeTeam, away, home, ctx, rng);
        if (scenarioStart is not null) ApplyScenarioStart(progress, scenarioStart);
        if (traceHeader is not null) ctx.TraceSink!.OnGameStart(traceHeader);
        return progress;
    }

    /// <summary>
    /// 場面ジャンプ（設計書17 §3.4）の適用。スコア・打順・投手球数など「打席に入る前から決まっている状態」を
    /// ここで注ぐ。塁・アウト・カウントは半イニングのローカル状態なので <see cref="PlayHalfSteps"/> 側で消費する。
    /// </summary>
    private static void ApplyScenarioStart(GameProgress p, Debugging.ScenarioStart s)
    {
        s.Validate();
        p.Inning = s.Inning;
        p.Away.Runs = s.AwayScore;
        p.Home.Runs = s.HomeScore;

        // ラインスコアは「注入した点は初回に入った」ものとして埋める（開始局面の再現が目的で、
        // イニング別得点の内訳までは宣言していないため）。表示の桁だけ実イニング数に合わせる。
        SeedLineScore(p.Away, s.AwayScore, s.IsTop ? s.Inning - 1 : s.Inning);
        SeedLineScore(p.Home, s.HomeScore, s.Inning - 1);

        // 打順は攻撃側のみ動かす（守備側は次に攻撃へ回るとき1番から）。
        var offense = p.OffenseOf(s.IsTop);
        for (var i = 1; i < s.BatterOrder; i++) offense.NextBatter();

        if (s.PitcherFatiguePitches > 0) p.OffenseOf(!s.IsTop).AddPitches(s.PitcherFatiguePitches, 1.0);

        p.PendingScenarioStart = s;
        p.ScenarioSkipsFirstTop = !s.IsTop;
    }

    private static void SeedLineScore(TeamState t, int runs, int completedInnings)
    {
        for (var i = 0; i < completedInnings; i++) t.RecordInningRuns(i == 0 ? runs : 0);
        // まだ1回も攻撃していない側（1回から始める場面）は、注入した点を最初に記録される半回へ持ち越す＝R と回別の合計を食い違わせない。
        if (completedInnings == 0) t.CarryRunsIntoFirstInning(runs);
    }

    /// <summary>観測ヘッダ（設計書17 §4.1）。再現に必要な最小情報（RNG状態・対戦カード指紋）を先頭に置く。</summary>
    private static Debugging.GameTraceHeader BuildTraceHeader(
        Team awayTeam, Team homeTeam, GameContext ctx, IRandomSource rng, Debugging.ScenarioStart? scenarioStart)
    {
        var raw = Debugging.CountingRandomSource.UnwrapAll(rng);
        var stateHex = "";
        if (raw is Xoshiro256Random xo)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var w in xo.CaptureState())
                sb.Append(w.ToString("x16", System.Globalization.CultureInfo.InvariantCulture));
            stateHex = sb.ToString();
        }
        return new Debugging.GameTraceHeader
        {
            AwayName = awayTeam.Name,
            HomeName = homeTeam.Name,
            RngStateHex = stateHex,
            FixtureFingerprint = Debugging.ReproToken.Fingerprint(awayTeam, homeTeam, ctx, scenarioStart),
            Seed = ctx.TraceSeed,
            CoefficientsId = ctx.TraceCoefficientsId,
            ScenarioId = ctx.ScenarioId,
            RegulationInnings = ctx.RegulationInnings,
            TieBreakEnabled = ctx.TieBreakEnabled,
            MercyRuleEnabled = ctx.MercyRuleEnabled,
        };
    }

    /// <summary>
    /// 打球を処理した野手の守備の内訳（見えない能力・issue #2071）を1球トレースに載せる。入力は見える守備と内訳3つの Lv（差を足した値）、
    /// 途中は内訳が効く量（反応の遅れ秒・走路の倍率・内野の握り替えの倍率）。どれも純関数＝乱数を使わない（観測専用）。
    /// </summary>
    private static void TraceFieldingBreakdown(Debugging.PitchTrace rec, Player fielder, Match.Fielding.FieldingCoefficients fc)
    {
        rec.Inputs.Add("fielding", fielder.Fielding);
        rec.Inputs.Add(Players.HiddenTraitCatalog.FieldingFirstStep.Id, fielder.FieldingPart(Players.HiddenTraitCatalog.FieldingFirstStep, fc.AbilityEffect.DeltaInt));
        rec.Inputs.Add(Players.HiddenTraitCatalog.FieldingRoute.Id, fielder.FieldingPart(Players.HiddenTraitCatalog.FieldingRoute, fc.AbilityEffect.DeltaInt));
        rec.Inputs.Add(Players.HiddenTraitCatalog.FieldingTransfer.Id, fielder.FieldingPart(Players.HiddenTraitCatalog.FieldingTransfer, fc.AbilityEffect.DeltaInt));
        var a = fielder.ToFielder(fc.AbilityEffect);
        rec.Mids.Add("fielder_reaction_s", a.ReactionDelaySeconds);
        rec.Mids.Add("fielder_route_factor", Match.Fielding.FieldingResolver.RouteFactor(a, fc));
        rec.Mids.Add("fielder_transfer_factor", a.TransferFactor(fc.InfieldTransferFieldingSlope, fc.InfieldTransferFactorMin));
    }

    /// <summary>観測レコード上の選手識別子。成績集計と同じ SourceId を優先し、無ければ名前。</summary>
    private static string TraceIdOf(Player p)
        => p.SourceId is { } id ? "#" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) : p.Name;

    /// <summary>塁占有の短縮表記（"---" / "1-3" / "123"）。観測専用。</summary>
    private static string BaseOccupancy(bool first, bool second, bool third)
        => new string(new[] { first ? '1' : '-', second ? '2' : '-', third ? '3' : '-' });

    /// <summary>打順のパワーの平均（表示能力・敵AIの外野後退の相対基準用。issue #976 追補）。乱数不使用。</summary>
    private static double MeanPower(IReadOnlyList<Player> lineup)
    {
        if (lineup.Count == 0) return 0.0;
        var sum = 0;
        foreach (var p in lineup) sum += p.Power;
        return (double)sum / lineup.Count;
    }

    /// <summary>
    /// 打席境界と1球ごとの境界（<see cref="GameStepKind.Pitch"/>・設計書15）で <see cref="GameStep"/> を yield する進行イテレータ（設計書09 の采配窓の土台）。
    /// バッチ Play はこれを drain するだけ。yield は乱数を消費しないので、drain 結果は従来 Play と一致する。
    /// </summary>
    public static IEnumerable<GameStep> Steps(GameProgress p)
    {
        var ctx = p.Ctx;
        for (; ; p.Inning++)
        {
            // 延長は伝令がそれ以前の回数に関係なく1イニングにつき1回だけ（設計書09 §3, 高校野球特別規則 15）。
            if (p.Inning > ctx.RegulationInnings)
            {
                p.Away.ResetExtraInningTimeouts();
                p.Home.ResetExtraInningTimeouts();
            }

            // 表: 先攻(away)攻撃 / 後攻(home)守備
            // 場面ジャンプで「裏から始める」と宣言されたときだけ、最初の1回に限り表を飛ばす（設計書17 §3.4）。
            if (p.ScenarioSkipsFirstTop) p.ScenarioSkipsFirstTop = false;
            else foreach (var s in PlayHalfSteps(p, p.Away, p.Home, walkoff: null, isTop: true)) yield return s;

            // 規定回未満でも、表を終えた時点で後攻が既にコールド差でリードしていれば裏は行わず終了する
            // （規定回以降の「後攻リードで裏を省く」は下の既存判定に任せる＝挙動不変。issue #537）。
            if (ctx.MercyRuleEnabled && p.Inning < ctx.RegulationInnings
                && p.Home.Runs > p.Away.Runs && IsMercy(p.Inning, p.Away.Runs, p.Home.Runs, ctx.MercyRule))
            {
                p.MercyEnded = true;
                break;
            }

            // 最終回以降、後攻が既にリードなら裏の攻撃はしない。
            if (p.Inning >= ctx.RegulationInnings && p.Home.Runs > p.Away.Runs) break;

            // 裏: 後攻(home)攻撃 / 先攻(away)守備。最終回以降はサヨナラ判定。
            //
            // issue #633: コールドも「点差がついた時点で打ち切る」（設計書05 §1.3）。判定が半回の
            // 境目（表の後のコールド判定と裏の後のコールド判定）にしか無かったため、裏の攻撃中に点差が開いてもその半回を
            // 3アウトまで消化していた。サヨナラと同じ器＝打席の決着ごとに評価される述語へ相乗りさせる。
            //
            // 表には入れない: 先攻がコールド差をつけても**その回の裏は行ってから**終わるのが実際の
            // ルールで、表の中で打ち切ると後攻の攻撃機会を奪う（表の後のコールド判定の「表を終えた時点で後攻が既に
            // リードなら裏を省く」はそのまま維持）。
            //
            // MercyEnded と break はここでは触らない。半回を早く抜けた後に既存の裏の後のコールド判定が
            // そのまま拾う（二重に break を足すと表の分岐と食い違う）。
            var allowWalkoff = p.Inning >= ctx.RegulationInnings;
            var stopBottomHalf = allowWalkoff || ctx.MercyRuleEnabled
                ? () => p.Home.Runs > p.Away.Runs
                        && (allowWalkoff
                            || IsMercy(p.Inning, p.Away.Runs, p.Home.Runs, ctx.MercyRule))
                : (Func<bool>?)null;
            foreach (var s in PlayHalfSteps(p, p.Home, p.Away,
                walkoff: stopBottomHalf, isTop: false, truncateAtWalkoff: allowWalkoff,
                // 規定回未満の裏はコールドの点差に届いた時点で打席の途中でも打ち切る（issue #2516）。
                truncateAtMercy: !allowWalkoff && ctx.MercyRuleEnabled)) yield return s;

            // 規定回以降で決着していれば終了。
            if (p.Inning >= ctx.RegulationInnings && p.Home.Runs != p.Away.Runs) break;
            // 延長上限（引き分け許容）。
            if (p.Inning >= ctx.MaxInnings) break;
            if (ctx.MercyRuleEnabled && IsMercy(p.Inning, p.Away.Runs, p.Home.Runs, ctx.MercyRule))
            {
                p.MercyEnded = true;
                break;
            }
        }
    }

    /// <summary>
    /// 直前に確定した打席（<see cref="GameProgress.CurrentOuts"/>／<see cref="GameProgress.CurrentIsTop"/>）の直後に、
    /// （打席の途中の采配窓では前の打席の状態を読む＝その半回の頭で交代待ちは判定済みなので、ここでは使い道が無い）
    /// <see cref="Steps"/> がもう打席を出さず試合を終えるか（issue #2518）。サヨナラ・規定回以降の決着・延長上限・
    /// コールド（打席の途中で打ち切る裏／表を終えた時点の後攻リード）・後攻リードで裏を省く、を
    /// <see cref="Steps"/> の終了条件と同じ形で答える。副作用・乱数消費なし。
    /// </summary>
    internal static bool IsGameOverAfterPlate(GameProgress p)
    {
        var ctx = p.Ctx;
        var away = p.Away.Runs;
        var home = p.Home.Runs;
        var halfEnded = p.CurrentOuts >= 3;
        if (p.CurrentIsTop)
        {
            if (!halfEnded) return false;   // 表の途中・表の終わりで先攻のコールド差は裏を行ってから
            if (ctx.MercyRuleEnabled && p.Inning < ctx.RegulationInnings && home > away && IsMercy(p.Inning, away, home, ctx.MercyRule)) return true;
            return p.Inning >= ctx.RegulationInnings && home > away;   // 裏を省く
        }
        var allowWalkoff = p.Inning >= ctx.RegulationInnings;
        if (home > away && (allowWalkoff || (ctx.MercyRuleEnabled && IsMercy(p.Inning, away, home, ctx.MercyRule)))) return true;
        if (!halfEnded) return false;
        if (allowWalkoff && home != away) return true;
        if (p.Inning >= ctx.MaxInnings) return true;
        return ctx.MercyRuleEnabled && IsMercy(p.Inning, away, home, ctx.MercyRule);
    }

    /// <summary>進行状態から最終 GameResult を組む（バッチ drain 後・対話完走後のどちらでも使える）。</summary>
    public static GameResult BuildResult(GameProgress p)
    {
        var result = BuildResultCore(p);
        // 観測の終端（設計書17 §4.2）。BuildResult は複数回呼ばれうるので一度だけ流す。
        if (p.Ctx.TracingEnabled && !p.TraceEndEmitted)
        {
            p.TraceEndEmitted = true;
            p.Ctx.TraceSink!.OnGameEnd(result);
        }
        return result;
    }

    private static GameResult BuildResultCore(GameProgress p)
    {
        var away = p.Away;
        var home = p.Home;
        return new GameResult
        {
            AwayName = p.AwayTeam.Name,
            HomeName = p.HomeTeam.Name,
            AwayRuns = away.Runs,
            HomeRuns = home.Runs,
            InningsPlayed = p.Inning,
            MercyEnded = p.MercyEnded,
            TotalPitches = p.TotalPitches,
            PitcherChanges = away.PitcherChanges + home.PitcherChanges,
            AwaySubstitutions = away.Substitutions,
            HomeSubstitutions = home.Substitutions,
            HomePlayOuts = away.HomePlayOuts + home.HomePlayOuts,
            ThirdPlayOuts = away.ThirdPlayOuts + home.ThirdPlayOuts,
            DoublePlayCount = away.DoublePlayCount + home.DoublePlayCount,
            FieldersChoiceCount = away.FieldersChoiceCount + home.FieldersChoiceCount,
            LeadRunnerForceOnlyCount = away.LeadRunnerForceOnlyCount + home.LeadRunnerForceOnlyCount,
            DroppedThirdStrikeCount = away.DroppedThirdStrikeCount + home.DroppedThirdStrikeCount,
            ErrorExtraAdvanceCount = away.ErrorExtraAdvanceCount + home.ErrorExtraAdvanceCount,
            ErrorPlayRunnerOuts = away.ErrorPlayRunnerOuts + home.ErrorPlayRunnerOuts,
            CatchErrorSecondRunnerCount = away.CatchErrorSecondRunnerCount + home.CatchErrorSecondRunnerCount,
            CatchErrorSecondRunnerOutAtThird = away.CatchErrorSecondRunnerOutAtThird + home.CatchErrorSecondRunnerOutAtThird,
            CatchErrorSecondRunnerHeld = away.CatchErrorSecondRunnerHeld + home.CatchErrorSecondRunnerHeld,
            IntentionalWalkCount = away.IntentionalWalkCount + home.IntentionalWalkCount,
            DoubleStealThirdBreakCount = away.DoubleStealThirdBreakCount + home.DoubleStealThirdBreakCount,
            WildPitchCount = away.WildPitchCount + home.WildPitchCount,
            AwayLineScore = away.InningRuns,
            HomeLineScore = home.InningRuns,
            AwayHits = away.Hits,
            HomeHits = home.Hits,
            AwayErrors = away.Errors,
            HomeErrors = home.Errors,
            Log = p.Log,
            PitchingChangeLog = p.PitchingChanges,
            SubstitutionLog = p.Substitutions,
            TimeoutLog = p.Timeouts,
            UnresolvedPlateAppearances = p.UnresolvedPlateAppearances,
            StealLog = p.StealLog,
            RunnerOutLog = p.RunnerOutLog,
            AwayBatting = away.BuildBattingLines(),
            HomeBatting = home.BuildBattingLines(),
            AwayPitching = away.BuildPitchingLines(),
            HomePitching = home.BuildPitchingLines(),
            AwayPitchingAppearances = away.BuildPitchingAppearanceLines(),
            HomePitchingAppearances = home.BuildPitchingAppearanceLines(),
            AwayFielding = away.BuildFieldingLines(),
            HomeFielding = home.BuildFieldingLines(),
            AwayBatteryOuts = away.BuildBatteryOutsLines(),
            HomeBatteryOuts = home.BuildBatteryOutsLines(),
            AwayFieldingOuts = away.BuildFieldingOutsLines(),
            HomeFieldingOuts = home.BuildFieldingOutsLines(),
            AwayTactics = TallyOf(away),
            HomeTactics = TallyOf(home),
            Injuries = p.Injuries,
            Ailments = p.Ailments,
            // デバッグ注入の痕跡（設計書17 §3.4/§6.1）。どちらかが立った試合は digest・統計集計から外す。
            HasForcedOutcomes = p.ForcedCount > 0,
            ScenarioId = p.Ctx.ScenarioId,
        };
    }

    private static TacticsTally TallyOf(TeamState t)
        => new(t.StealAttempts, t.StealSuccesses, t.SacrificeBunts, t.SacrificeBuntSuccesses, t.Squeezes,
            t.BuntForceOuts, t.SqueezeBallInPlay, t.SqueezeRunnerOutAtHome,
            t.StealThirdAttempts, t.StealThirdSuccesses, t.BuntInfieldHits,
            t.DoubleStealAttempts, t.DoubleStealSuccesses);

    /// <summary>当日の出来のうち「控えの残り」を引く専用ストリーム（主乱数を消費しない Fork）。</summary>
    private const ulong ReserveDayFormStreamId = 0x5245_5344_4159_464DUL;

    /// <summary>格下の上振れ（issue #2185）の Fork 用ストリーム番号。</summary>
    private const ulong UnderdogSurgeStreamId = 0x2185_5552_4745UL;

    /// <summary>
    /// 格下の上振れ（issue #2185・2026-12-08 オーナー決定 V2）: 両校の強さがあり差があるとき、差に比例した割合で
    /// 格下のチーム全員（控えを含む）の当日の出来に同じ量を足す。強い方は下げない。専用 Fork の乱数だけを使う＝
    /// 本流の乱数列は進まない（起きない試合・強さの無い試合は今と1ビットも同じ）。
    /// </summary>
    private static void ApplyUnderdogSurge(
        Team awayTeam, Team homeTeam, Dictionary<Player, double> awayDayForm, Dictionary<Player, double> homeDayForm,
        GameContext ctx, IRandomSource rng)
    {
        if (awayTeam.SchoolStrength is not { } a || homeTeam.SchoolStrength is not { } h || a == h) return;
        var gap = System.Math.Abs(a - h);
        if (Players.FormModel.UnderdogSurgeProb(gap, ctx.Form) <= 0.0) return;
        var surge = Players.FormModel.SampleUnderdogSurge(gap, rng.Fork(UnderdogSurgeStreamId), ctx.Form);
        if (surge == 0.0) return;
        var weak = a < h ? awayDayForm : homeDayForm;
        foreach (var p in new List<Player>(weak.Keys)) weak[p] += surge;
    }

    // ロードの塩（issue #1855）で試合の乱数を差し替える専用ストリーム識別子（"SALT"）。
    private const ulong MatchSaltStreamId = 0x53_41_4C_54_00_00_00_00UL;

    /// <summary>
    /// 打順＋先発＋控え全員の当日の出来をサンプリング（順序固定＝決定論）。
    /// チームごとに別辞書を返す（issue dayform-dictionary-shared-across-teams）＝
    /// <see cref="TeamState.SetPitchRecovery"/> と同じ理由（値等価の <see cref="Player"/> record を
    /// 1本の辞書へ merge すると別校の選手が偶然全属性一致したとき同一キーに潰れかねない）。
    /// 抽選順は先攻→後攻で従来と1ビットも変えない。
    /// 控えのうち代打・代走の野手や <c>Position</c> が投手でない救援（issue #1289）は、主乱数ではなく
    /// Fork した専用ストリームで引く＝主乱数の消費順が1語も動かず、その控えが出場しない試合は従来と同一
    /// （出場した試合だけ結果が変わる）。
    /// </summary>
    private static (Dictionary<Player, double> Away, Dictionary<Player, double> Home) SampleDayForms(
        Team awayTeam, Team homeTeam, GameContext ctx, IRandomSource rng)
    {
        // ムラっけ（設計書10）は当日の出来の振れ幅を拡大。スキルなしは倍率1.0で従来と同一。
        double Sample(Player p, IRandomSource r) => Players.FormModel.SampleDayForm(
            r, ctx.Form, SkillModel.DayFormVarianceFactor(p.Skills, ctx.Skills));

        Dictionary<Player, double> SampleTeam(Team team)
        {
            var map = new Dictionary<Player, double>();
            foreach (var p in team.BattingOrder) map[p] = Sample(p, rng);
            // DH制の先発投手は打順外（設計書09 §6）なので個別にサンプリング。
            if (team.UsesDh && team.StartingPitcher is not null)
            {
                map[team.StartingPitcher] = Sample(team.StartingPitcher, rng);
            }
            // 控えは1本の名簿（issue #381）。Position が投手の控えは従来どおり主乱数から名簿順に引く。
            foreach (var p in team.Reserves)
                if (p.Position == Field.FieldPosition.Pitcher) map[p] = Sample(p, rng);
            return map;
        }

        var away = SampleTeam(awayTeam);
        var home = SampleTeam(homeTeam);

        // 残りの控え（代打・代走・守備固めの野手、Position が投手でない救援）。投手役は Position でなく
        // 創発で決まる（design-01 §1.1b）ので、Position による選別をせず全員に配る（design-02 §3.3b）。
        void DealToRestOfReserves(Team team, Dictionary<Player, double> map, ulong salt)
        {
            var stream = rng.Fork(ReserveDayFormStreamId ^ salt);
            foreach (var p in team.Reserves)
                if (!map.ContainsKey(p)) map[p] = Sample(p, stream);
        }
        DealToRestOfReserves(awayTeam, away, 0UL);
        DealToRestOfReserves(homeTeam, home, 1UL);
        return (away, home);
    }

    private static IEnumerable<GameStep> PlayHalfSteps(
        GameProgress p, TeamState offense, TeamState defense, Func<bool>? walkoff, bool isTop,
        bool truncateAtWalkoff = false, bool truncateAtMercy = false)
    {
        // 従来 PlayHalf の本体をそのまま踏襲（yield 挿入と totalPitches の状態化のみ）。エイリアスで差分最小化。
        var ctx = p.Ctx;
        var rng = p.Rng;
        var log = p.Log;
        var inning = p.Inning; // 半イニングは単一イニング内で完結（p.Inning は Steps が進める）
        // チームの勢い（issue #863）: offense/defense は p.Away/p.Home のどちらかの参照なので、
        // どちらの Team（AwayTeam/HomeTeam）の MomentumLevel かを参照一致で引く。試合中は不変。
        var offenseMomentum = ReferenceEquals(offense, p.Away) ? p.AwayTeam.MomentumLevel : p.HomeTeam.MomentumLevel;
        var defenseMomentum = ReferenceEquals(defense, p.Away) ? p.AwayTeam.MomentumLevel : p.HomeTeam.MomentumLevel;
        // 士気の土台（issue #1270 M1）。自校だけが持つ（null＝0＝恒等）。試合中は不変。
        var offenseTeam = ReferenceEquals(offense, p.Away) ? p.AwayTeam : p.HomeTeam;
        var defenseTeam = ReferenceEquals(defense, p.Away) ? p.AwayTeam : p.HomeTeam;
        var offenseMorale = PressureModel.MoraleMitigation(offenseTeam.Morale, ctx.Pressure);
        var defenseMorale = PressureModel.MoraleMitigation(defenseTeam.Morale, ctx.Pressure);
        // 自校側だけのプレッシャー加点（取材の後の公式戦・issue #1467 P2）。0なら恒等。
        var offenseExtraPressure = offenseTeam.ExtraPressure;
        var defenseExtraPressure = defenseTeam.ExtraPressure;

        // お見合いの起きやすさは守備側の結束で動く（設計書23 §3.4 ⑥）。結束は半回の途中で動かないので頭で1回だけ掛ける。U=50 なら同一参照。
        var mixupFielding = Cohesion.ApplyFlyMixup(ctx.Fielding, Cohesion.FlyMixupMultiplier(defense.CohesionValue(ctx.Cohesion), ctx.Cohesion));
        if (!ReferenceEquals(mixupFielding, ctx.Fielding)) ctx = ctx with { Fielding = mixupFielding };

        // 打席の途中で試合を打ち切る場面か（サヨナラ＝規定回以降の裏／コールド＝規定回未満の裏・issue #2516）。
        var truncate = truncateAtWalkoff || truncateAtMercy;
        // 打ち切りに要る得点（サヨナラ＝勝ち越しの1点／コールド＝点差に届く点数）。走者の得点の数え止めに使う。
        // コールドの点差に届く n が無い回（規定回の手前すぎる等）は null＝数え止めも安打の種類の読み替えも掛けない。
        int? RunsNeeded()
        {
            var lead = Math.Max(1, defense.Runs - offense.Runs + 1);
            if (truncateAtWalkoff) return lead;
            for (var n = lead; n < lead + 40; n++)
                if (IsMercy(inning, defense.Runs, offense.Runs + n, ctx.MercyRule)) return n;
            return null;
        }

        var bases = new BaseState();
        var outs = 0;
        var runsThisHalf = 0;
        // issue #1601 ②: 守備側がエラーした後、その回の間だけ失策の起きやすさが結束 U で動く。
        // 半イニング内で使い切り（次の半イニングはまた false から）＝「その回の終わりまで」。
        var hadErrorThisHalf = false;
        // 失策の種類が増えても漏れないよう、打席の頭で守備側の失策数が増えていたら立てる（issue #2514）。
        var errorsSeenThisHalf = defense.Errors;
        // 自責点（規則 9.16・issue #1934）: 失策と捕逸が無かった回を並べて数え直す。失点は責任投手へ今までどおり付け、
        // 自責点はこの台帳だけが足す（台帳は読むだけ＝試合の進行・乱数に触れない）。
        var ledger = new EarnedRunLedger(defense.IsSamePerson, pitcher => defense.ChargeRuns(pitcher, 0, -1));
        p.EarnedRuns = ledger;
        // まだ台帳に渡していない、打席の外で還った走者。
        var ranHome = new List<Player>();
        // 引き継ぎ走者の責任投手（issue inherited-runner-run-attribution）: 走者→出塁させた投手。
        // 台帳と同じ寿命（半イニング）・同じ場所で持つ。GameProgress に置くのは代走の差し替え
        // （SubstitutionCommands.PinchRun＝対話采配）からも引き継ぎを書けるようにするため。
        var responsible = p.RunnerResponsibility;
        responsible.Clear();
        // 直前の打席を投げた投手（Pa() で「未登録の走者＝この打席で出塁した打者走者」の責任投手にする）。
        Player? paPitcher = null;

        // デバッグ観測（設計書17 §4）。既定 null＝以降の観測分岐はすべて素通り＝従来と完全一致。
        var traceSink = p.TraceSink;
        var rngStats = p.RngStats;
        // 強制発動（設計書17 §6.1）がこの打席で効いたか（観測レコードに刻む）。Pa() から読むためループ外に置く。
        var forcedThisPa = false;

        // 完了した打席の境界を通知するヘルパ（将来は投球単位へ細分化）。log.Count-1＝直前に追記した打席。
        // 併せて局面スナップショット（塁・アウト・表裏）を GameProgress へ載せる＝対話UIの交代seam（観測のみ）。
        GameStep Pa()
        {
            p.CurrentBases = bases;
            p.CurrentOuts = outs;
            p.CurrentIsTop = isTop;
            // 打席で出塁した打者走者の責任投手＝この打席を投げた投手。塁上で未登録の走者は打者走者だけ
            // （タイブレーク/場面ジャンプの走者は半イニング頭で、代走は差し替え時に登録済み）。
            if (paPitcher is not null)
            {
                if (bases.First is { } r1 && !responsible.ContainsKey(r1)) responsible[r1] = paPitcher;
                if (bases.Second is { } r2 && !responsible.ContainsKey(r2)) responsible[r2] = paPitcher;
                if (bases.Third is { } r3 && !responsible.ContainsKey(r3)) responsible[r3] = paPitcher;
            }
            // 打席の観測レコード（設計書17 §4.1）。この時点で outs は当該打席ぶんを加算済み。
            if (traceSink is not null && log.Count > 0)
            {
                var last = log[log.Count - 1];
                traceSink.OnPlateAppearance(new Debugging.PaTrace
                {
                    Inning = last.Inning,
                    IsTop = last.IsTop,
                    BatterId = last.BatterSourceId is { } bid
                        ? "#" + bid.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : last.BatterName,
                    Result = last.Result,
                    Rbi = last.Rbi,
                    OutsAfter = outs,
                    Pitches = last.Pitches,
                    RunnerSummary = BaseOccupancy(last.BaseFirstAfter, last.BaseSecondAfter, last.BaseThirdAfter),
                    Forced = forcedThisPa,
                });
            }
            return new(GameStepKind.PlateAppearance, inning, isTop, log.Count - 1);
        }

        // 打席の後の継投判断。続けられない選手がいる間は、その交代（次の打席の前）が済んでから判断する（issue #3305）。
        var reliefWaits = false;
        void RelieveAfterPa()
        {
            if (defense.NextToLeave() is not null) { reliefWaits = true; return; }
            MaybeChangePitcher(p, defense, offense, ctx, rng, inning, isTop, log.Count, runsThisHalf, outs);
        }

        // 1球ごとの采配窓（設計書15 §2.2）。各投球の「前」に yield する。LogIndex はこの打席が確定したら
        // 載る添字（log.Count）。乱数は消費しないので挟んでも結果は不変。1球ごとの采配窓として使っている（PA単位でしか進まない消費側は読み飛ばす）。
        GameStep Pitch() => new(GameStepKind.Pitch, inning, isTop, log.Count);

        // 半イニングの頭（継投判断・タイブレーク/場面ジャンプの座席・守備固め・入替・1球指示予約の掃除）。
        // 切り出しのみで挙動は従来のインラインと完全一致（issue #1641）。
        var (tieBreak, pendingBalls, pendingStrikes) =
            InitializeHalfInning(p, offense, defense, ctx, rng, inning, isTop, bases, responsible, ref outs);
        ledger.Enter(defense.CurrentPitcher, bases, outs, placed: true);

        // 打席を確定せずに終わった半回（盗塁死など）で起きた怪我を、次の打席の前に反映する（issue #3305）。
        if (p.UnsettledInjuries.Count > 0) SettleAilments(p, offense, defense, ctx, rng, inning, isTop, outs, bases);

        while (outs < 3)
        {
            // 選手交代（設計書09 §6, 攻撃側）: 代走→代打。控え空/無指示なら素通り＝従来と完全一致。
            ReplaceForcedOut(p, ctx, rng, inning, isTop);   // 怪我・足つりで続けられない選手（issue #3305）
            if (reliefWaits) { reliefWaits = false; RelieveAfterPa(); }
            MaybeOffenseSubs(p, offense, defense, ctx, rng, inning, isTop, outs, bases);

            // 采配窓の観測（設計書15 Phase D-1 のUI採用）: これから投げる1球の局面。乱数は消費しない。
            Timeline.Playback.LiveAtBat LiveAtBatOf(Player b, Player pit, int balls, int strikes, int pitchNumberInPa) => new()
            {
                Inning = inning,
                IsTop = isTop,
                AwayScore = p.Away.Runs,
                HomeScore = p.Home.Runs,
                Outs = outs,
                BaseFirst = bases.First is not null,
                BaseSecond = bases.Second is not null,
                BaseThird = bases.Third is not null,
                Balls = balls,
                Strikes = strikes,
                PitchNumberInPa = pitchNumberInPa,
                BatterOrder = offense.CurrentBatterOrder,
                BatterName = b.Name,
                BatterSourceId = b.SourceId,
                BatterBats = b.Bats,
                BatterPosition = b.Position,
                BatterNumber = b.UniformNumber,
                BatterConditionValue = b.ConditionValue,
                PitcherName = pit.Name,
                PitcherSourceId = pit.SourceId,
                PitcherThrows = pit.Throws,
                PitcherStyle = pit.Pitching.Style,
                BatterLegLift = BatterLegLifts.For(b),
                PitcherNumber = pit.UniformNumber,
                PitcherConditionValue = pit.ConditionValue,
                BatterIsPinchHitter = offense.IsFreshPinchHitter(b),
            };

            // 打席の頭の采配窓（まだ1球も投げていない窓）。**投手・打者を束縛する前**に開く（2026-08-15）。
            // 旧実装は束縛（実効能力の計算・AtBatSession.Begin）を済ませてから窓を開いていたため、この窓で
            // 行った継投・代打はこの打席に届かず次の打席から効いた（監督報告「一人目の打者の間、前の投手が
            // 投げている」）。GameReplay は決定列を打席境界＝この窓と同じ位置で適用するので、順序を揃えることで
            // Save/Load 往復とも一致する。yield は乱数非消費＝一括 Play・AI駆動のシムは1ビットも変わらない。
            // **打席の頭でも埋まる**のが肝で、これが無いとUIは1球目を投げるまで打者を知れず、打席の頭で
            // サインを受け付けられない。
            if (ctx.CapturePitches)
            {
                // この窓までに起きた交代（AIの守備固め・代打・代走・継投）を交代ログへ（issue #920。観測専用）。
                p.ObserveSubstitutions(inning, isTop);
                p.LiveAtBat = LiveAtBatOf(offense.PeekBatter(), defense.CurrentPitcher, pendingBalls, pendingStrikes, 1);
            }
            yield return Pitch();
            EnforceForcedSubs(p, ctx, rng, inning, isTop);   // 人選されないまま進んだ強制交代（issue #3305）

            offense.PaStartRuns = offense.Runs;   // 打席中に入った得点を数える起点（issue #2985）
            var batter = offense.PeekBatter();
            var batterOrder = offense.CurrentBatterOrder; // ライブ観戦のスタメン列ハイライト用（打順消費前に採取）
            var currentPitcher = defense.CurrentPitcher; // 成績計上用の投手アイデンティティ
            paPitcher = currentPitcher;
            p.PaPitcher = currentPitcher;
            // 打者一巡: 打席に立つ選手は塁上に居ないので、前の出塁で残った責任投手を忘れる
            // （残すと救援のときに出た同じ選手の生還が先発へ付く）。
            responsible.Remove(batter);
            ledger.Enter(currentPitcher, bases, outs);

            Player? walkOwner = null;
            // 走者の責任投手（issue inherited-runner-run-attribution）: 登録があればその投手、無ければ
            // 今の投手（＝この打席で出た打者走者）。生還時の失点・自責点はこの投手へ付ける。
            Player ResponsibleFor(Player runner)
                => responsible.TryGetValue(runner, out var owner) ? owner : currentPitcher;
            // 打席の外（重盗・暴投/捕逸）で生還した走者の失点を責任投手へ付ける（sign=-1 は巻き戻し）。
            void ChargeRunnerScored(Player runner, int sign = 1)
            {
                defense.ChargeRuns(ResponsibleFor(runner), sign, sign);
                if (sign > 0) ranHome.Add(runner); else ranHome.Remove(runner);
            }
            // 打席の外の走塁（盗塁・挟殺・暴投）を台帳へ。何も動いていなければ何も起きない。
            // 三塁走者が還れば守備側の負けが決まる場面か（issue #2435）。守備の采配と内野ゴロの送球先が同じ判定を読む。
            bool RunFromThirdEndsGame()
                => truncateAtWalkoff && offense.Runs == defense.Runs && outs < 2 && bases.Third is not null;
            void SyncRunning(EarnedRunEvent kind = EarnedRunEvent.Running)
            {
                ledger.Apply(kind, null, 0, bases, ranHome, ResponsibleFor);
                ranHome.Clear();
            }
            // 走者が封殺される間に打者が残った: 引き継ぎ走者なら、残った打者の得点は前の投手が負う（規則 9.16(g)）。
            void InheritOnForce(Player? pre1, Player? pre2, Player? pre3, IReadOnlyList<Player> scorers)
            {
                if (bases.First is null || !bases.First.Equals(batter)) return;
                foreach (var r in new[] { pre3, pre2, pre1 })
                {
                    if (r is null || r.Equals(bases.Second) || r.Equals(bases.Third) || scorers.Contains(r)) continue;
                    responsible[batter] = ResponsibleFor(r);
                    return;
                }
            }

            // 試合中の受傷（設計書03 §3.5・issue #29 B）。判定はすべて Fork した専用ストリームなので
            // 本体の乱数順・試合結果は不変。この打席で起きた分をタイムラインのキャプションにも載せる。
            List<MatchInjuryEvent>? paInjuries = null;
            // 選手への反映（能力の低下・強制交代）は打席が確定した所でまとめて行う（SettleAilments・issue #3305）。
            void Hurt(Player victim, MatchInjuryEvent? e)
            {
                if (e is null) return;
                p.UnsettledInjuries.Add((victim, p.Injuries.Count));
                p.Injuries.Add(e);
                (paInjuries ??= new List<MatchInjuryEvent>()).Add(e);
            }

            // 強制発動（設計書17 §6.1, F4）: 予約があればこの打席で一度だけ効く。既定 None＝以降すべて素通り。
            //  - 打席結果を固定する種別 → AtBatSession が投球ループごとスキップする
            //  - 稀プレー種別        → 該当ゲートの確率を1.0にした1打席コピーの走塁係数で解く
            var force = p.ConsumeForcedOutcome();
            forcedThisPa = force != Debugging.ForcedOutcome.None;
            var paBaserunning = forcedThisPa
                ? Debugging.ForcedOutcomes.Apply(ctx.Baserunning, force)
                : ctx.Baserunning;
            var forcedPaResult = Debugging.ForcedOutcomes.ToPlateAppearance(force);
            // バントの解決は打席の中（AtBatSession→BuntResolver）で打席文脈の走塁係数を読むので、
            // バント系（BuntInPlay・SqueezeHome*・Bunt*Line・BuntForceOutAtSecond・WildBuntForce）は強制した走塁係数を、
            // 守備の失策系・もたつき系・拾い直し系は強制した守備係数を打席文脈へ渡す。それ以外は従来どおり同一参照＝乱数順・結果は不変。
            // FieldingError は捕球の失策確率だけを寄せた守備係数を打席文脈へ渡す（打球の物理は通す）。
            var paCtx = force switch
            {
                Debugging.ForcedOutcome.BuntInPlay or Debugging.ForcedOutcome.SqueezeHomeOut or Debugging.ForcedOutcome.SqueezeHomeSafe
                    or Debugging.ForcedOutcome.BuntFirstBaseLine or Debugging.ForcedOutcome.BuntThirdBaseLine
                    or Debugging.ForcedOutcome.BuntForceOutAtSecond or Debugging.ForcedOutcome.WildBuntForce
                    => ctx with { Baserunning = paBaserunning },
                Debugging.ForcedOutcome.FieldingError or Debugging.ForcedOutcome.TunnelError
                    or Debugging.ForcedOutcome.OutfieldFumble or Debugging.ForcedOutcome.LongOutfieldFumble
                    or Debugging.ForcedOutcome.InfieldFumbleRecoveredOut or Debugging.ForcedOutcome.FirstBaseReceiveError
                    or Debugging.ForcedOutcome.InfieldFlyCaught or Debugging.ForcedOutcome.InfieldFlyDropped
                    => ctx with { Fielding = Debugging.ForcedOutcomes.ApplyFielding(ctx.Fielding, force) },
                Debugging.ForcedOutcome.SlowHandleGrounder => ctx with { Fielding = Debugging.ForcedOutcomes.ApplySlowHandle(ctx.Fielding) },
                // 併殺の転送の悪送球の撮影（issue #2327 A2）: 打球の処理での失策は起こさない（もたつきも0）
                Debugging.ForcedOutcome.WildPivotDoublePlay or Debugging.ForcedOutcome.LateRelayToFirst => ctx with { Fielding = Debugging.ForcedOutcomes.ApplySlowHandle(ctx.Fielding, 0.0) },
                Debugging.ForcedOutcome.RecoveredWildThrowGrounder => ctx with { Fielding = Debugging.ForcedOutcomes.ApplyRecoveredWildThrow(ctx.Fielding) },
                Debugging.ForcedOutcome.WildThrowFirstGrounder => ctx with { Fielding = Debugging.ForcedOutcomes.ApplyWildThrowFirst(ctx.Fielding) },
                Debugging.ForcedOutcome.VerySlowHandleGrounder => ctx with
                {
                    Fielding = Debugging.ForcedOutcomes.ApplySlowHandle(ctx.Fielding, Debugging.ForcedOutcomes.VerySlowHandleJitterSeconds),
                },
                _ => ctx,
            };
            // issue #1601 ②: この回で守備側が既にエラーをしていたら、結束 U（AI校も U0 で効く）に応じた
            // 倍率を失策の基準確率へ掛ける。恒等（mult=1.0）なら ApplyErrorStreak が同一参照を返すので、
            // エラーが出ていない大多数の打席は従来と1ビットも変わらない。
            if (defense.Errors > errorsSeenThisHalf) hadErrorThisHalf = true;
            errorsSeenThisHalf = defense.Errors;
            if (hadErrorThisHalf)
            {
                var errorStreakMult = Cohesion.ErrorStreakMultiplier(defense.CohesionValue(ctx.Cohesion), ctx.Cohesion);
                paCtx = paCtx with { Fielding = Cohesion.ApplyErrorStreak(paCtx.Fielding, errorStreakMult) };
            }

            // プレッシャー指数（設計書02 §3）: 状況から自動算出。采配判断にも渡す。
            var pressureIdx = PressureModel.Compute(new PressureSituation(
                ctx.PressureStageBonus, inning, Math.Abs(offense.Runs - defense.Runs),
                bases.Second is not null, bases.Third is not null,
                bases.RunnerCount == 3, ctx.RetirementOnLine), ctx.Pressure);

            // 采配（設計書09）: 攻守の監督判断。無指示（Brain=null）なら分岐ごと素通り＝従来と完全一致。
            var sign = OffensiveSign.Swing;
            var defTactics = DefensiveTactics.Default;
            // 打席頭のスナップショット。1球采配（設計書15 §2.3）の Base としても使う。打撃・スコア等は
            // 打席内で不変だが、塁上/アウト数は盗塁の毎球判定（設計書15 Phase D-2d）により打席途中で
            // 変わりうるため、毎球ループの先頭（下）で都度作り直す。
            // Brain が両方nullなら未構築のまま。
            // ⚠ 「未構築なら以降 IPitchTacticsBrain 判定も必ずfalse」は成り立たない。打席の**途中**で
            //    brain が差し込まれうるからで、実際 MatchProgression.SkipDelegateToAi（スキップ委任）が
            //    OverrideTactics でそれをやる。未構築の situation は Batter が null なので、そのまま
            //    1球采配へ渡すと StandardTacticsBrain.CallPitchAction の s.Base.Batter で NRE になる
            //    （＝スキップが例外で落ち、押した側からは「試合が進まない」としか見えない）。
            //    構築済みかを下の1球采配の入口で見張る（両チームとも brain 無しの試合だけが該当し、
            //    既存経路では brain がある＝必ず構築済みなので RNG 消費も結果も1ビットも変わらない）。
            var situation = default(TacticsSituation);
            var situationBuilt = offense.Tactics is not null || defense.Tactics is not null;
            if (situationBuilt)
            {
                situation = new TacticsSituation(
                    inning, ctx.RegulationInnings, outs, offense.Runs - defense.Runs,
                    bases.First, bases.Second, bases.Third, batter, currentPitcher, defense.Catcher,
                    pressureIdx, defense.PitcherRattled,
                    offense.OffenseTimeoutsLeft, defense.DefenseTimeoutsLeft, tieBreak)
                {
                    OffenseLineupMeanPower = MeanPower(offense.CurrentLineup),
                    RunFromThirdEndsGame = RunFromThirdEndsGame(),
                };

                if (defense.Tactics is not null)
                {
                    // 采配の判断は本流rngを直接引かず専用Forkストリームから（issue #1644）。判断ロジックを
                    // 変えてもForkした側の消費量が変わるだけで、本流の列・以降の打席結果は1ビットも動かない。
                    defTactics = defense.Tactics.CallDefense(
                        situation, rng.Fork(TacticsCallStreamId(inning, isTop, log.Count, CallDefenseSalt)));
                    // 守備伝令（マウンドへ, §3）: 動揺を解除し、負補正を数打席のあいだ緩和。
                    if (defense.Tactics.CallDefenseTimeout(
                            situation, rng.Fork(TacticsCallStreamId(inning, isTop, log.Count, CallDefenseTimeoutSalt)))
                        && defense.TryUseDefenseTimeout())
                    {
                        defense.ClearRattled();
                        // 伝令役の人選（issue #716/#860 B）: 乱数を使わない＝RNG列は不変。主将を渡すと
                        // ベンチの主将が通常上限1.4超えの係数で自然に最有力候補になる。
                        var defMessenger = TimeoutMessenger.AiPick(
                            defense.AvailableReserves, currentPitcher, toPitcher: true,
                            defense.TimeoutSense(ctx.Tactics.TimeoutSenseNeutral), ctx.Tactics, ctx.Personalities,
                            defense.Captain, ctx.Batting.AbilityEffect.DeltaInt);
                        defense.StartDefenseCalm(ctx.Tactics.TimeoutDurationPa, defMessenger);
                        p.RecordTimeout(inning, isTop, ReferenceEquals(defense, p.Away), isOffense: false, log.Count, defMessenger);
                    }
                }

                if (offense.Tactics is not null)
                {
                    // 内野の深さ読み（設計書12 §5.2・issue #1491）: 守備の指示（プレイヤーの常時方針込み）が決まった後の
                    // 深さを攻撃側へ見せる。守備→攻撃の順で呼んでいるので、読むだけ（乱数非消費）。
                    situation = situation with
                    {
                        // プレイヤーの札（1球の口の予約）も重ねて見せる（issue #2465）。消費はしない＝この球に効くのは下の投球ループ。
                        OpponentInfield = defense.PreviewDefense(defTactics).Infield,
                        // 盗塁の見込みを実際の判定（下の二盗・三盗の解決）と同じ条件で読む（issue #2169・#2175）。読むだけ＝乱数非消費。
                        OpponentFirstBaseHeld = !defense.PreviewDefense(defTactics).BuntShift,
                        OpponentSecondBaseCover = defense.PlayerAtPosition(SecondBaseCover.CovererFor(
                            batter.Bats.EffectiveBats(defense.CurrentPitcher.Throws) == Handedness.Left)),   // 二盗の受け手（issue #3628）
                        OpponentThirdBaseCover = defense.PlayerAtPosition(Field.FieldPosition.ThirdBase),
                        OpponentReadMultiplier = defense.ReadMultiplier,
                    };
                    // 攻撃伝令（打者へ, §3）: 打者の緊張を数打席のあいだ緩和。本流rng非引用（issue #1644）。
                    if (offense.Tactics.CallOffenseTimeout(
                            situation, rng.Fork(TacticsCallStreamId(inning, isTop, log.Count, CallOffenseTimeoutSalt)))
                        && offense.TryUseOffenseTimeout())
                    {
                        var offMessenger = TimeoutMessenger.AiPick(
                            offense.AvailableReserves, batter, toPitcher: false,
                            offense.TimeoutSense(ctx.Tactics.TimeoutSenseNeutral), ctx.Tactics, ctx.Personalities,
                            offense.Captain, ctx.Batting.AbilityEffect.DeltaInt);
                        offense.StartOffenseCalm(ctx.Tactics.TimeoutDurationPa, offMessenger);
                        p.RecordTimeout(inning, isTop, ReferenceEquals(offense, p.Away), isOffense: true, log.Count, offMessenger);
                    }
                    sign = offense.Tactics.CallOffense(
                        situation, rng.Fork(TacticsCallStreamId(inning, isTop, log.Count, CallOffenseSalt)));
                    // 約束の見張り（設計書04 §2.4）: 「バントさせないで」の打者へはバント・スクイズのサインを出さない。
                    // brain の判断（乱数の消費）はそのままで、結果だけ強攻に読み替える。見張りが無ければ素通り。
                    if (offense.PromiseGuard?.BlocksBunt(batter) == true
                        && sign is OffensiveSign.SacrificeBunt or OffensiveSign.SafetyBunt or OffensiveSign.Squeeze)
                        sign = OffensiveSign.Swing;
                    // ゴロゴー（issue #3521）: スクイズ・バントを出した打席では使わない（そちらの解決が先）。
                    if (ContactPlayRules.IsAvailable(bases.Third is not null, outs)
                        && sign is not (OffensiveSign.Squeeze or OffensiveSign.SacrificeBunt or OffensiveSign.SafetyBunt)
                        && offense.Tactics.CallContactPlay(situation, rng.Fork(TacticsCallStreamId(inning, isTop, log.Count, CallContactPlaySalt))))
                        offense.SetContactPlay(true);
                }
            }

            // プレイヤーの采配指示（2026-07-31）: brain の判断より常に優先する。brain 呼び出しの**後**に
            // 置くのが肝で、こうすると brain 側のRNG消費が指示の有無で変わらない＝同シードの乱数順が保たれる。
            // 未設定ならフィールド読み取りだけでRNGを1発も引かない（＝AI駆動のシム・統計帯は完全に不変）。
            defTactics = defense.ApplyStandingDefense(defTactics);
            // プレイヤーの申告敬遠（issue #1473）: 打席の頭の窓で押されていれば、brain の敬遠と同じ経路（下の
            // IntentionalWalk）でこの打席を投球なしの四球にする。brain 呼び出しの後で読むだけ＝乱数非消費。
            // 打席の途中で押された敬遠は投球ループの頭で拾う（manualIntentionalWalk）。
            var manualIntentionalWalk = defense.ConsumePendingIntentionalWalk();
            if (manualIntentionalWalk) defTactics = defTactics with { IntentionalWalk = true };
            // 手動の攻撃サイン（エンドラン）は打席頭でなく**采配窓（各投球の直前）で消費する**（issue #492 B）。
            // 旧来はここで消費していたが、UI の采配窓はエンジンがこの地点を通り過ぎた後に開くため、いま見ている
            // 打席には構造上効かなかった。sign（brain の判断）は従来どおり打席頭で確定し、手動エンドランだけを
            // 下の投球ループで毎球評価する（無指示ならフィールド読み取りのみ＝RNG非消費・帯不変）。

            // 敬遠（design-14 P1-3・§2.5-a）: 決まっていれば攻撃側のサイン（バント/スクイズ等）は
            // 一切発動しない（打席解決全体が無条件四球に置き換わるため）。CallOffense 自体の
            // RNG消費は温存し、その後続処理だけを打たない＝統一ステッパ化後も従来の乱数順と一致させる。
            if (defTactics.IntentionalWalk) sign = OffensiveSign.Swing;

            // 実効能力の構築（補正係数はすべて物理層変換の前段で適用＝パイプライン不変）。
            // ギアの消耗は「その球に実際に使ったギア」で数える（issue #2461）。ギアごとの球数を控えて最後に掛ける＝
            // 打席を通して同じギアなら「球数×倍率」の1回の掛け算と同じ値（采配AI同士の試合は1ビットも変わらない）。
            int pushedPitches = 0, coastedPitches = 0, normalPitches = 0;
            p.PaPitchesCommitted = 0;   // 打席の途中で継投したとき前の投手へ確定させた球数（issue #2957）
            void CountGear(PitcherGear gear, int pitches)
            {
                if (gear == PitcherGear.Push) pushedPitches += pitches;
                else if (gear == PitcherGear.Coast) coastedPitches += pitches;
                else normalPitches += pitches;
            }
            double PaFatiguePitches()
                => pushedPitches * ctx.Pitching.GearPushStaminaFactor
                    + coastedPitches * ctx.Pitching.GearCoastStaminaFactor + normalPitches;
            // チーム別疲労係数（issue #55, 監督傾向, 決定4: B-1）。傾向なしのチームは ctx.Fatigue そのもの
            // （＝従来と完全一致・帯不変）。変えるのは継投の余裕の倍率だけ（issue #1047）なので、エース酷使でも
            // 実効能力の算出結果は ctx.Fatigue と同値＝変わるのは継投「時期」（ShouldRelieve）だけ。
            var fatigue = defense.FatigueFor(ctx.Fatigue);
            // 投手・打者の実効能力（疲労→調子→スキル→プレッシャー）。**純関数の連鎖で乱数非消費**。
            // 打席頭と、采配窓で継投・代打が入ったときの束縛し直し（RebindMatchup）が同じ式を通る＝一箇所に置く
            // （切り出し先は BuildEffectiveMatchup・issue #1641。式そのものは従来のインラインと完全一致）。
            (PitcherAttributes Pitcher, BatterAttributes BatterBase, SkillPlayMods PlayMods) EffectiveMatchup()
                => BuildEffectiveMatchup(ctx, currentPitcher, defense, fatigue, batter, offense, inning, bases,
                    pressureIdx, offenseExtraPressure, defenseExtraPressure, offenseMorale, defenseMorale,
                    offenseMomentum, defenseMomentum);
            var (pitcher, batterBase, playMods) = EffectiveMatchup();
            // ここまで（調子・スキル・プレッシャー）が打席内で不変な実効打者能力の土台。以降のサイン補正
            // （エンドラン/得点圏）と打撃姿勢は毎球評価しうる（issue #492）ので、土台を控えておき
            // 球ごとに BatterFor(...) で組み直す。無指示なら毎球の値は打席頭の値とビット単位で一致する。
            var batterAttrs = batterBase;

            // --- バントサイン（設計書02 §4.3・設計書15 Phase D-2b）: AtBatSession の投球ループへ統一。
            // 2ストライクに達するまで毎球バント試行を上書きし、決着しなければ実カウントを保ったまま
            // 強攻へ切り替わる（旧: カウントを0-0にリセットして別解決していたのを解消）。
            var buntSign = sign is OffensiveSign.SacrificeBunt or OffensiveSign.SafetyBunt && bases.RunnerCount > 0
                ? sign : (OffensiveSign?)null;
            // バント/敬遠のいずれも、以降のヒットエンドラン判定・得点圏補正には関与しない
            // （実際に強攻へ落ち着くのは投球ループ内で確定するが、sign の見た目はここで前倒しして揃える）。
            if (buntSign is not null) sign = OffensiveSign.Swing;

            // --- スクイズサイン（設計書02 §4.4・設計書09 §1・設計書15 Phase D-2c）: AtBatSession の投球ループへ
            // 統一。ウエスト読み合いは1球で即決着するため、この上書きは最初の1球にしか渡さない（下の1球采配ブロック）。
            // 結果判定は従来通り SqueezeResolver のまま（ここでは前倒しでウエスト確率だけ計算する）。
            var squeezeSign = sign == OffensiveSign.Squeeze && bases.Third is not null ? sign : (OffensiveSign?)null;
            var squeezeThirdRunner = bases.Third;
            // ウエストを読まれる確率（設計書02 §4.4）。現在の局面（捕手・アウト・点差）から都度求める純関数。
            // 読みは盗塁のピッチアウトと同じ入口＝捕手リード＋投手センス（投手系の効き・issue #2615）。守備は読まない。
            // 打席頭の brain スクイズは頭の値で1回だけ計算（＝従来と完全一致）、手動スクイズ（issue #492 C）は
            // 打席途中に押されうるので下の投球ループで球ごとに取り直す。
            // 守備が采配AIなら采配能力・ティアで読む力が変わる（設計書11 §1・§2・issue #1490。標準采配は×1.0）。
            double SqueezeWasteNow() => StealReadModel.SqueezeWasteProbability(
                ctx.Batting.AbilityEffect.Pitching(defense.Catcher.Lead),
                ctx.Batting.AbilityEffect.Pitching(currentPitcher.PitcherSense),
                outs == 1 && Math.Abs(offense.Runs - defense.Runs) <= 1,
                ctx.Tactics, defense.ReadMultiplier);
            var squeezeWaste = squeezeSign is null ? 0.0 : SqueezeWasteNow();
            if (squeezeSign is not null)
            {
                offense.RecordSqueeze(); // 試行の記録は結果に関わらず一度だけ（旧: SqueezeResolver呼び出し直後と同じ扱い）。
                sign = OffensiveSign.Swing;
            }

            // --- エンドラン/得点圏の打撃補正（設計書09 §1。パイプライン不変） ---
            // brain のエンドラン判断は従来どおり打席頭で確定（＝打席全体に効く既定）。手動エンドラン（issue #492 B）は
            // 投球ループで毎球評価し、エンドランが効いた球だけ BatterFor(..., endrun:true) で補正する。
            var brainHitAndRun = sign == OffensiveSign.HitAndRun
                && HitAndRunRules.IsAvailable(bases.First is not null, bases.Second is not null, bases.Third is not null);
            // 得点圏補正の適用可否は打席頭で確定（塁状況スナップショット）＝AI駆動のシムは従来と完全一致。
            var chanceApplies = sign == OffensiveSign.Swing
                && (bases.Second is not null || bases.Third is not null)
                && batter.ChanceHitFactor != 1.0;

            // 実効打者能力を「この球のサイン状態（エンドランの有無）＋打撃姿勢」で組み立てる純関数（issue #492）。
            // 打席頭の既定は BatterFor(打席頭の姿勢, brainHitAndRun) で、旧来のインライン計算とビット単位で一致する
            // （順序: エンドラン→得点圏→姿勢）。毎球これを呼び直すが、状態が変わらなければ同じ値になる。
            BatterAttributes BatterFor(BattingApproach approach, bool endrun)
            {
                var b = batterBase;
                if (endrun)
                    b = b with
                    {
                        Contact = ClampAbility(b.Contact * (1.0 + ctx.Tactics.HitAndRunContactBoost)),
                        Power = ClampAbility(b.Power * (1.0 - ctx.Tactics.HitAndRunPowerPenalty)),
                        LaunchTendency = ClampAbility(b.LaunchTendency * (1.0 - ctx.Tactics.HitAndRunLaunchPenalty)),
                    };
                else if (chanceApplies)
                    // 性格④（設計書01 §1.1）: 得点圏の強攻。目立ちたがりは長打質(Power)上振れ、自己犠牲はやや堅実。
                    b = b with { Power = ClampAbility(b.Power * batter.ChanceHitFactor) };
                return BattingApproachModel.Apply(b, approach, ctx.Tactics);
            }

            // 打席頭の既定（=1球目に効く値）。以降は投球ループが毎球 BatterFor を呼び直す。
            batterAttrs = BatterFor(offense.BattingApproach, brainHitAndRun);
            // 一塁走者のスタート種別（設計書12 §4, Q10決定）: エンドランは接触と同時に飛び出すコンタクト始動。
            // 投球ループが「その球でエンドランが効いたか」で毎球更新し、打席確定時（打球解決）に最後の値を使う。
            var r1Start = brainHitAndRun ? StartType.Contact : StartType.Normal;
            // 一塁走者が投球と同時に走っていた（盗塁企図が打球で巻き戻された。issue #626）か。打球が空中で
            // 捕られると始動種別によらず飛び出しの勝負になる（issue fly-out-runner-dp-table-and-doubled-off-depiction）。
            var r1StealBreak = false;
            // 二塁走者の三盗・重盗で本塁へ走った三塁走者も同じ（issue #1138）。打球が内野ゴロなら読む遅れ無しで
            // 次塁へ向かい、空中で捕られれば元の塁へ戻れるかの勝負になる。
            var r2StealBreak = false;
            var r3StealBreak = false;
            var r2Contact = brainHitAndRun && bases.Second is not null;   // 二塁走者もエンドランで投球と同時に走る（issue #2617）
            var fullCount = default(PitchStartRunners);   // 2アウト・フルカウントで自動で走った走者（issue #3567）。投球ループが毎球入れ直す

            // 打順消費（設計書15 Phase D-2e）: 打席が実際に確定した時点まで遅らせる（下の squeezeAbandoned/
            // stealEndedHalf ガード直後）。ここでは進めない＝Peekのみでこの打者を握ったまま投球ループへ入る。

            // 守備指示→初期守備位置（陣形の効果は幾何＝物理から出る, §2.1）。基準配置を控えておき、陣形を
            // 1球単位で上書き（issue #492）するときはこの基準から組み直す。
            var baseAlignment = defense.DefensiveAlignment(ctx.Field, ctx.Fielding.AbilityEffect);
            // 初期守備位置（設計書09 §2.1）: 打者の左右 → 守備指示 → 走者状況（一塁手のベース付き・併殺態勢・二塁けん制 issue #2122）の
            // 順に重ねる純関数＝効果は物理からそのまま出る。打者・投手・塁・アウトは呼んだ時点のもの（代打・継投・盗塁に追従する）。
            // runnerGoing＝一塁走者がサイン（エンドラン・盗塁）でスタートし、二塁が空いている球。二遊間の1人が二塁カバーへ動いた所で打たれる
            // （issue #3628）。盗塁は投球より先に解決して塁が動いているので、走る前の塁（一塁に走者・二塁は空き）で組む。
            IReadOnlyList<Field.Fielder> AlignFielders(DefensiveTactics tactics, bool runnerGoing = false)
            {
                var left = batter.Bats.EffectiveBats(defense.CurrentPitcher.Throws) == Handedness.Left;
                var onFirst = bases.First is not null || runnerGoing;
                var aligned = RunnerAlignment.Adjust(
                    AlignmentTactics.Adjust(
                        BatterSideAlignment.Adjust(baseAlignment, left, onFirst, outs, tactics, ctx.Tactics), tactics, ctx.Tactics),
                    onFirst, bases.Second is not null && !runnerGoing, outs, tactics, ctx.Tactics);
                return runnerGoing ? SecondBaseCover.AtContact(aligned, left, ctx.Tactics, ctx.Fielding) : aligned;
            }
            var fielders = AlignFielders(defTactics);
            // 守備陣の実体の控え（issue #2510）。窓で守備固め・守備位置の入替があると _lineup の実体が替わる＝
            // 参照を比べて、打者・投手が同じでも野手の能力（baseAlignment・捕手リード・フレーミング）を組み直す。
            var lineupSnapshot = defense.CurrentLineup.ToArray();
            bool DefenseLineupChanged()
            {
                var cur = defense.CurrentLineup;
                for (var i = 0; i < lineupSnapshot.Length; i++)
                    if (!ReferenceEquals(cur[i], lineupSnapshot[i])) return true;
                return false;
            }
            // 打席文脈（守備配置・配球方針・捕手リード・スキル）。打席頭と束縛し直し（RebindMatchup）が同じ式を通る。
            AtBatContext BuildAtBatContext()
            {
                var directive = defTactics.Policy == PitchPolicy.Auto
                    ? (PitchDirective?)null
                    : ctx.Tactics.DirectiveFor(defTactics.Policy, batter.Bats.EffectiveBats(currentPitcher.Throws));
                // 捕手リード（設計書01 §2①）: 良い配球で球威を引き出す。
                var catcherLeadLv = ctx.Batting.AbilityEffect.Pitching(defense.Catcher.Lead);
                // バッテリーの相性（設計書23 §2.4）: 実効リードに 1 + k1×K。K=0 で恒等・乱数不使用。
                var catcherLead = BatteryChemistry.ApplyToLead(catcherLeadLv, defense.BatteryK(currentPitcher, ctx.Chemistry), ctx.Chemistry);
                var built = paCtx.ToAtBatContext(fielders, runnersOn: bases.RunnerCount > 0,
                    gear: defTactics.Gear, directive: directive, takeFirstPitch: sign == OffensiveSign.Take,
                    skills: playMods, catcherLead: catcherLead, intentionalWalk: defTactics.IntentionalWalk,
                    // 慣れ（設計書02 §2.3b）: この打者がこの試合でこの投手と対戦した打席数。継投で0へ戻る。
                    familiarityPa: offense.PriorPlateAppearancesAgainst(batter, currentPitcher),
                    // 球種の慣れ（設計書02 §2.3b 案A・issue #836）: この打者×この投手の球種ごとの見慣れ度。
                    // 投手が変われば新しいトラッカー＝0から（PitchFamiliarityTrackerFor が継投リセットを担う）。
                    pitchFamiliarity: offense.PitchFamiliarityTrackerFor(batter, currentPitcher),
                    pitcherThrows: currentPitcher.Throws,
                    // 対左投手経験（設計書02 §2.3「左のプレミア」・issue #1072）: 対戦投手が左投げのときだけ、
                    // 打者の永続的な対左経験（Player.LeftExperiencePa）から経験不足を計算する。右投手は常に0
                    // ＝1ビットも変わらない（issue 完了条件）。
                    leftExperienceDeficit: currentPitcher.Throws == Handedness.Left
                        ? Batting.ContactModel.LeftExperienceDeficit(batter.LeftExperiencePa, ctx.Batting)
                        : 0.0,
                    // 投手センス（設計書01 §1.3・issue #1472）: 配球の選び分けに足す。効き Pitching 通し（不変条件#1）。
                    pitcherSense: ctx.Batting.AbilityEffect.Pitching(currentPitcher.PitcherSense),
                    // 横手の見慣れなさ（設計書02 §2.2・issue #1974）: 対戦投手が横手×打者と同じ側のときだけ1。
                    // それ以外（上手投手・反対側の打者）は常に0＝1ビットも変わらない。「同じ側か」は打者の左右対応（#2050）・
                    // 投手の左右の得意・苦手（#2073）と同じ判定（SameSidePitcher.IsSameSide）を読む。
                    sidearmUnfamiliarity: currentPitcher.Pitching.Style == ThrowingStyle.Sidearm
                        && Batting.SameSidePitcher.IsSameSide(batter.Bats, currentPitcher.Throws)
                        ? 1.0
                        : 0.0,
                    // フレーミング（捕手の隠し能力・issue #2072）: 際どい球の見送りの判定に足す[logit]。持っていない捕手は0（平均）。
                    catcherFraming: defense.Catcher.Hidden.Get(HiddenTraitCatalog.CatcherFraming),
                    // 分析の記録用（この球を受けた捕手）。判定には使わない。
                    catcherSourceId: defense.Catcher.SourceId);
                // 初球に指定の結果を起こす強制（ファウル・内野を抜ける安打・悪送球など19種・issue #1074 の撮影用）。それ以外は同一参照＝乱数順・結果は不変
                return force is Debugging.ForcedOutcome.ChasedFoulFly or Debugging.ForcedOutcome.BigFoul
                               or Debugging.ForcedOutcome.GroundFoul or Debugging.ForcedOutcome.HighFoul or Debugging.ForcedOutcome.LinerFoul
                               or Debugging.ForcedOutcome.LineFoulThird or Debugging.ForcedOutcome.LineFoulFirst or Debugging.ForcedOutcome.LineFoulFly or Debugging.ForcedOutcome.BackstopFoul
                               or Debugging.ForcedOutcome.ThroughInfieldLeft or Debugging.ForcedOutcome.ThroughInfieldMiddle
                               or Debugging.ForcedOutcome.ThroughInfieldRight or Debugging.ForcedOutcome.SlowHandleGrounder
                               or Debugging.ForcedOutcome.VerySlowHandleGrounder or Debugging.ForcedOutcome.InfieldLineOut
                               or Debugging.ForcedOutcome.RecoveredWildThrowGrounder or Debugging.ForcedOutcome.WildThrowFirstGrounder
                               or Debugging.ForcedOutcome.WildThrowHome or Debugging.ForcedOutcome.WildThrowThird
                               or Debugging.ForcedOutcome.WildPivotDoublePlay or Debugging.ForcedOutcome.WildReturnThrow
                               or Debugging.ForcedOutcome.LateRelayToFirst
                               or Debugging.ForcedOutcome.RunningThrowThird or Debugging.ForcedOutcome.RunningThrowShort
                               or Debugging.ForcedOutcome.BareHandThird or Debugging.ForcedOutcome.BareHandShort
                               or Debugging.ForcedOutcome.OutfieldFumble or Debugging.ForcedOutcome.LongOutfieldFumble
                               or Debugging.ForcedOutcome.InfieldFlyCaught or Debugging.ForcedOutcome.InfieldFlyDropped
                    ? built with { ForcedFirstPitch = force }
                    : built;
            }
            var abCtx = BuildAtBatContext();

            // 通常打席の投球ループ（設計書15 §2.1）: AtBatSession を1球ずつ回し、各投球の前に采配窓を yield する。
            // 一括 ResolveDetailed と実装・RNG消費が完全一致（yield は乱数非消費）＝バッチ Play と対話進行は同一結果。
            var session = AtBatSession.Begin(batterAttrs, pitcher, abCtx, batterPlayer: batter,
                thirdBaseRunner: squeezeThirdRunner, firstBaseRunner: bases.First, secondBaseRunner: bases.Second,
                squeezeWasteProbability: squeezeWaste,
                initialBalls: pendingBalls, initialStrikes: pendingStrikes,
                forcedResult: forcedPaResult);
            pendingBalls = pendingStrikes = 0; // 途中カウントは場面ジャンプ直後の1打席にだけ効く

            List<MidPlateAppearanceChange>? paChanges = null;
            // 2ストライク以上で代打に替わった打者（issue #3064・規則 9.15(b)）: その打席が三振なら、三振と打数は退いた打者に付く。
            // 続けて代打を送っても、2ストライクになった時点の打者のまま（??= で最初の1人だけ控える）。
            Player? strikeoutOwner = null;
            // 最後に投げた球の直前の局面（未決着で終わった打席の記録用・issue #1908）。
            (int Outs, bool First, bool Second, bool Third, int OffenseRuns, int DefenseRuns) beforeLastPitch = default;

            // 未決着で終わった打席の球を控える（issue #1908・観測専用）。1球も投げていなければ何もしない。
            void RecordUnresolved()
            {
                if (session.PitchLog.Count == 0) return;
                var b = beforeLastPitch;
                p.UnresolvedPlateAppearances.Add(new UnresolvedPlateAppearance(
                    inning, isTop, log.Count,
                    batter.Name, batter.SourceId, batter.Bats, batterOrder, batter.UniformNumber,
                    currentPitcher.Name, currentPitcher.SourceId, currentPitcher.Throws, currentPitcher.UniformNumber,
                    b.Outs, b.First, b.Second, b.Third, b.OffenseRuns, b.DefenseRuns,
                    session.PitchLog,
                    paChanges ?? (IReadOnlyList<MidPlateAppearanceChange>)Array.Empty<MidPlateAppearanceChange>()));
            }

            // 盗塁の企図を控える（issue #1908・観測専用）。RecordSteal と対で呼び、取り消し（UndoSteal）では末尾を外す。
            void LogSteal(Player runner, StealTarget target, bool success, bool pitchout)
                => p.StealLog.Add(new StealAttemptEvent(
                    inning, isTop, log.Count, session.PitchCount + 1, target, success, pitchout,
                    PlayerRef(runner), PlayerRef(currentPitcher), PlayerRef(defense.Catcher)));

            // 打席の外の走塁アウトを控える（issue #1909・観測専用）。盗塁死以外の RecordRunnerOut と対で呼ぶ。
            void LogRunnerOut(Player runner, RunnerOutKind kind, int pitchNumber)
                => p.RunnerOutLog.Add(new RunnerOutEvent(
                    inning, isTop, log.Count, pitchNumber, kind, PlayerRef(runner), PlayerRef(currentPitcher)));

            // 采配窓で継投・代打が入ったとき（プレイヤーの手動交代。AI・一括シムはここへ来ない＝帯不変）、
            // この打席の投手・打者を差し替えて実効能力・打席文脈・AtBatSession を組み直す。頭の窓は上で束縛より
            // 前に開いたので通常ここへは来ないが、打席途中の窓（クリック中断→交代）では毎回ここで拾う＝
            // 新投手が同じカウントから同じ打者に投げ続ける（球数・疲労は交代までを前の投手へ確定・残りが新投手。対戦・安打・四球は打席を終えた投手に付く）。
            // 乱数は一切消費しない（EffectiveMatchup / BuildAtBatContext はすべて純関数）。
            void RebindMatchup()
            {
                // 打席途中の交代の記録（issue #1908・観測専用）。守備位置の書き換えで実体だけ替わった同じ選手は数えない。
                var nextBatter = offense.PeekBatter();
                var nextPitcher = defense.CurrentPitcher;
                // 打者有利のカウント（2-0・2-1・3-0・3-1・3-2）で継投して四球なら、その走者は前の投手が負う（規則 9.16(h)）。
                if (!defense.IsSamePerson(currentPitcher, nextPitcher))
                {
                    walkOwner = session.Balls >= 2 && session.Balls > session.Strikes ? walkOwner ?? currentPitcher : walkOwner;
                    // ここまでの球数と疲労（ギア込み）は前の投手のもの。前の投手のスティントと登板記録へ確定させ、
                    // 打席の終わりは残りの球だけを新投手へ積む（issue #2957・設計書09 §6.2）。
                    var thrown = session.PitchCount - p.PaPitchesCommitted;
                    if (thrown > 0)
                    {
                        defense.CommitMidPaPitches(currentPitcher, thrown, PaFatiguePitches());
                        p.PaPitchesCommitted = session.PitchCount;
                        pushedPitches = coastedPitches = normalPitches = 0;
                    }
                    (paChanges ??= new()).Add(new MidPlateAppearanceChange(
                        session.PitchCount + 1, IsPitcher: true, PlayerRef(currentPitcher), PlayerRef(nextPitcher),
                        currentPitcher.Throws));
                }
                var batterChanged = !offense.IsSamePerson(batter, nextBatter);
                if (batterChanged && session.Strikes >= 2 && strikeoutOwner is null)
                {
                    strikeoutOwner = batter;
                }
                if (batterChanged)
                    (paChanges ??= new()).Add(new MidPlateAppearanceChange(
                        session.PitchCount + 1, IsPitcher: false, PlayerRef(batter), PlayerRef(nextBatter),
                        batter.Bats));
                batter = offense.PeekBatter();
                currentPitcher = defense.CurrentPitcher;
                paPitcher = currentPitcher;
                p.PaPitcher = currentPitcher;
                responsible.Remove(batter);
                SyncRunning();
                ledger.Enter(currentPitcher, bases, outs);
                if (situationBuilt)
                    situation = situation with { Batter = batter, Pitcher = currentPitcher, Catcher = defense.Catcher };
                (pitcher, batterBase, playMods) = EffectiveMatchup();
                // 得点圏の強攻補正は打者の性格で決まる（上の chanceApplies と同じ式・同じ sign 状態）
                chanceApplies = sign == OffensiveSign.Swing
                    && (bases.Second is not null || bases.Third is not null)
                    && batter.ChanceHitFactor != 1.0;
                batterAttrs = BatterFor(offense.BattingApproach, brainHitAndRun);
                baseAlignment = defense.DefensiveAlignment(ctx.Field, ctx.Fielding.AbilityEffect);   // 投野交代・守備交代で野手が代わりうる
                lineupSnapshot = defense.CurrentLineup.ToArray();
                fielders = AlignFielders(defTactics);
                abCtx = BuildAtBatContext();
                session.RebindMatchup(batterAttrs, pitcher, abCtx, batter, batterChanged);
            }

            // 打者・投手は同じまま、野手だけが替わったとき（守備固め・守備位置の入替）。守備の配置と打席文脈だけを組み直す。
            // 打者・投手の束縛（walkOwner・paChanges・責任投手の台帳）には触れない。乱数は使わない（issue #2510）。
            void RebindDefense()
            {
                baseAlignment = defense.DefensiveAlignment(ctx.Field, ctx.Fielding.AbilityEffect);
                lineupSnapshot = defense.CurrentLineup.ToArray();
                fielders = AlignFielders(defTactics);
                if (situationBuilt)
                    situation = situation with { Catcher = defense.Catcher };
                abCtx = BuildAtBatContext();
                session.RebindMatchup(batterAttrs, pitcher, abCtx, batter);
            }

            // 采配ラベル（観測専用・設計書17 §4.1）。sign はバント/スクイズ/敬遠で Swing へ畳まれた後なので、
            // 畳む前の別名（buntSign/squeezeSign/IntentionalWalk）から表示用に復元する。
            var paSignLabel = traceSink is null ? null
                : defTactics.IntentionalWalk ? "IntentionalWalk"
                : squeezeSign?.ToString() ?? buntSign?.ToString()
                  ?? (sign != OffensiveSign.Swing ? sign.ToString() : null);

            // 最後に投げた球で実際に効いていた守備指示と野手の配置。打席の決着（本塁の判定・バントの絵）はこれを見る
            // （issue #2462・#2465）。1球の指示が無ければ打席の頭の守備指示と同じもの。
            var ballTactics = defTactics;
            var ballFielders = fielders;

            var squeezeAbandoned = false;
            var stealEndedHalf = false;
            var walkoffMidPa = false;
            var batteryMissEndedPa = false;   // 打席を終わらせた球で暴投・捕逸が起きたか（同じ1球を振り逃げで二重に解かない・issue #1206）
            var stealVacatedFirst = false;     // 直近の球の投球の時点で一塁が埋まっていて2アウト未満だったか（盗塁・エンドラン・スクイズで空いても打者は振り逃げできない・issue #2421/#2469）
            var lastPitchRunnerPutOut = false; // 最後の球で捕手が送球して走者を刺したか（盗塁死・エンドラン憤死・スクイズ挟殺）。真なら振り逃げの結果は捨てる（抽選は引く・#2998）
            var atHeadWindow = true;   // 打席の頭の窓は束縛の前（上）で開いた
            while (!session.IsComplete)
            {
                // 打席途中の采配窓（各投球の手前）。頭の窓は上で開いてあるので1周目は開かない。
                if (!atHeadWindow)
                {
                    if (ctx.CapturePitches)
                        p.LiveAtBat = LiveAtBatOf(batter, currentPitcher, session.Balls, session.Strikes, session.PitchCount + 1);
                    yield return Pitch();
                }
                atHeadWindow = false;
                // 窓で継投・代打が入っていたら、この球からその選手で解決する（上の RebindMatchup の項）。
                if (!ReferenceEquals(offense.PeekBatter(), batter) || !ReferenceEquals(defense.CurrentPitcher, currentPitcher))
                    RebindMatchup();
                else if (DefenseLineupChanged())
                    RebindDefense();

                // プレイヤーの申告敬遠（issue #1473）: 打席の途中（カウントの途中）で押されたら、この球を投げる前に
                // 打席を四球で終える（申告制＝ここから先は1球も投げない）。打席の頭で押された敬遠もここで確定する。
                // 盗塁・1球指示・暴投など「投げる球」に付く処理へは進まない。プレイヤーの操作でしか通らない分岐で、
                // ThrowNextPitch の敬遠は乱数を引かない＝AI 駆動のシムは1ビットも変わらない。
                if (!manualIntentionalWalk && !defTactics.IntentionalWalk && defense.ConsumePendingIntentionalWalk())
                {
                    manualIntentionalWalk = true;
                    defTactics = defTactics with { IntentionalWalk = true };
                    abCtx = BuildAtBatContext();
                    session.RebindMatchup(batterAttrs, pitcher, abCtx, batter);
                }
                if (manualIntentionalWalk)
                {
                    // 同じ球に重ねた1球の予約は投げないので捨てる（次の打席へ持ち越さない）。読み書きのみ＝乱数非消費。
                    defense.ConsumePendingPitchout();
                    offense.ConsumePendingOffensiveSign();
                    offense.ConsumePendingPitchBattingOverride();
                    offense.ConsumePendingSteal();
                    defense.ConsumePendingPitchDefenseOverride(); // 投げなかった球の守備指示も捨てる（次の打者に持ち越さない・#2998）
                    session.ThrowNextPitch(rng);
                    continue;
                }

                // 観測（設計書17 §4）: この球の乱数消費を測るため、采配窓を抜けた直後の値を控える。
                var drawsAtPitchStart = rngStats?.Draws ?? 0;
                var tracesBeforePitch = session.PitchTraces.Count;
                PitchPolicy? tracePolicy = null;
                string? traceCandidates = null;

                // 塁上/アウト数は盗塁の毎球判定（下）で打席途中に変わりうるため、brain へ渡す前に
                // 毎球作り直す（打者・スコア差等その他のフィールドは打席内不変なので変えない）。
                if (situationBuilt)
                {
                    situation = situation with
                    {
                        Outs = outs, ScoreDiff = offense.Runs - defense.Runs,
                        OnFirst = bases.First, OnSecond = bases.Second, OnThird = bases.Third,
                    };
                    // 打席の途中で敷いた・解いた守備も相手の采配AIに見せる（issue #2465）。札が無ければ打席の頭と同じ値。
                    if (offense.Tactics is not null)
                    {
                        var shown = defense.PreviewDefense(defTactics);
                        situation = situation with { OpponentInfield = shown.Infield, OpponentFirstBaseHeld = !shown.BuntShift };
                    }
                }

                // 1球采配（設計書15 §2.3, C-1 seam）: brain が IPitchTacticsBrain を実装している時だけ
                // 判断RNGをFork隔離して問い合わせる。非実装ならこの分岐自体に入らずRNGを1発も引かない
                // （no-opゲート）。1球指示は打席頭の方針を単純上書きし、次球は方針へ復帰する（Q12-3）。
                // バント方針（設計書15 Phase D-2b）: 2ストライク未満のあいだ既定として効く「方針」の扱い。
                // スクイズ（設計書15 Phase D-2c）: ウエスト読み合いは1球固定なので最初の1球にしか渡さない。
                // brain/手動の1球指示（下）が常に優先し、2ストライク到達後は既定に戻らず自動的に強攻へ。
                PitchBattingOverride? battingOverride = squeezeSign is not null && session.PitchCount == 0
                    ? PitchBattingOverride.Squeeze
                    : buntSign switch
                    {
                        OffensiveSign.SafetyBunt when session.Strikes < 2 => PitchBattingOverride.SafetyBunt,
                        // 送りバントは走者がいるあいだだけ（盗塁死などで塁が空いたら普通に打つ・issue #2511）。
                        OffensiveSign.SacrificeBunt when session.Strikes < 2 && bases.RunnerCount > 0 => PitchBattingOverride.Bunt,
                        _ => null,
                    };
                Tactics.PitchDirective? pitchOverride = null;
                PitcherGear? gearOverride = null;
                // 盗塁を試みるか＋始動種別＋狙う塁（設計書15 Phase D-2d／issue #67で三盗へ拡張。単独本盗は不採用・#788）。
                // 旧来は打席頭で一度きりだったが、毎球の独立試行へ置き換えたため任意の球の前で発動しうる
                // （解決式は StealResolver 等の従来のまま、下の盗塁ブロックで解決する）。
                StartType? stealAttempt = null;
                var stealTarget = StealTarget.Second;
                if (situationBuilt && offense.Tactics is IPitchTacticsBrain offensePitchBrain)
                {
                    var pSituation = new PitchTacticsSituation(
                        situation, session.Balls, session.Strikes, session.PitchCount, session.LastPitchKind);
                    var d = offensePitchBrain.CallPitchAction(
                        pSituation, rng.Fork(PitchStreamId(inning, isTop, log.Count, session.PitchCount, 0xB47_0000UL)));
                    // brain が何も言わなければ（Batting=null）方針側の既定（バント等, 設計書15 Phase D-2b）を
                    // 保つ。以前は battingOverride の既定が常にnullだったため無条件代入でも無害だったが、
                    // バント方針という非null既定が加わったことで「上書きは値がある時だけ」に変更が必要になった。
                    if (d?.Batting is { } brainBatting
                        && !(offense.PromiseGuard?.BlocksBunt(batter) == true
                             && brainBatting is PitchBattingOverride.Bunt or PitchBattingOverride.SafetyBunt
                                 or PitchBattingOverride.Squeeze))
                        battingOverride = brainBatting;   // 約束の見張り: 「バントさせないで」の打者へのバント指示は採らない
                    stealAttempt = d?.StealAttempt;
                    stealTarget = d?.StealTarget ?? StealTarget.Second;
                    traceCandidates = d?.Explanation; // 観測専用（設計書17 §5 P4）。判断には使わない。
                }
                // 手動の盗塁指示（2026-07-31）: brain より優先。**盗塁の解決より前**で消費しないと
                // その球には間に合わない（打撃の手動指示は解決順の都合で下の別ブロックのまま）。
                var stealOrdered = false;   // この球の盗塁が、プレイヤーの指示か（采配AIの盗塁は打者の見送りを決めない・issue #3523）
                if (offense.ConsumePendingSteal() is { } manualSteal)
                {
                    stealAttempt = manualSteal.Start;
                    stealTarget = manualSteal.Target;
                    stealOrdered = true;
                }
                if (situationBuilt && defense.Tactics is IPitchTacticsBrain defensePitchBrain)
                {
                    var pSituation = new PitchTacticsSituation(
                        situation, session.Balls, session.Strikes, session.PitchCount, session.LastPitchKind);
                    var d = defensePitchBrain.CallPitchAction(
                        pSituation, rng.Fork(PitchStreamId(inning, isTop, log.Count, session.PitchCount, 0xDEF5_0000UL)));
                    if (d?.Policy is { } policyOverride)
                    {
                        pitchOverride = ctx.Tactics.DirectiveFor(policyOverride, batter.Bats.EffectiveBats(currentPitcher.Throws));
                        tracePolicy = policyOverride; // 観測専用
                    }
                    gearOverride = d?.Gear;
                }

                // 強制発動の走塁系（設計書17 §6.1, F4）: 采配Brainが無くても盗塁企図そのものを起こす。
                // 成否は下の StealResolver をスキップして固定する（DoubleSteal はゲート確率1.0側で効く）。
                if (forcedThisPa && Debugging.ForcedOutcomes.ForcesStealAttempt(force) && session.PitchCount == 0
                    && bases.First is not null && bases.Second is null)
                {
                    stealAttempt ??= StartType.Normal;
                }
                // 三盗の強制（issue #1790 の撮影用）: 二塁に走者・三塁が空きの StealSuccess/StealCaught だけ三盗を起こす。
                // 一塁も埋まっていれば重盗（issue #2429）。戻し送球の悪送球（#2359）は従来どおり二塁のみ在塁でだけ走らせる。
                else if (forcedThisPa && (force is Debugging.ForcedOutcome.StealSuccess or Debugging.ForcedOutcome.StealCaught
                        || force == Debugging.ForcedOutcome.WildReturnThrow && bases.First is null)
                    && session.PitchCount == 0 && bases.Second is not null && bases.Third is null)
                {
                    stealAttempt ??= StartType.Normal;
                    stealTarget = StealTarget.Third;
                }
                // 申告敬遠の打席（敵AI・委任が打席の頭で決めたもの）は1球も投げない＝走者が投球に合わせて走る機会が無い。
                // 以前はここを素通りして「投げない球」で盗塁を解いていた（観測の盗塁ログが投球0の四球の打席の1球目を指して
                // 壊れていた。issue #1904 の作業中に、係数変更で乱数の道筋が動いて表に出た）。
                if (defTactics.IntentionalWalk) stealAttempt = null;

                // プレイヤーの1球の守備指示（配球・ギア・陣形・バントシフト。設計書15 Phase C-3・issue #492）。brain の判断より優先。
                // 盗塁の解決より前に読む＝一塁手がベースに付いているかが、この球の陣形で決まる（issue #2465）。
                // 読み書きのみで乱数を使わない＝順番を前へ動かしても乱数の並びは変わらない。
                var (manualPolicy, manualGear, manualInfield, manualOutfield, manualBuntShift) = defense.ConsumePendingPitchDefenseOverride();
                if (manualPolicy is { } mp)
                {
                    pitchOverride = ctx.Tactics.DirectiveFor(mp, batter.Bats.EffectiveBats(currentPitcher.Throws));
                    tracePolicy = mp; // 観測専用
                }
                if (manualGear is { } mg) gearOverride = mg;
                // 打席の途中で常時方針が変わった（高速モードへ入った等・issue #2466）: 打席の頭で当てた分との差だけを拾う。
                var standing = defense.ApplyStandingDefense(defTactics);
                if (manualPolicy is null && standing.Policy != defTactics.Policy)
                {
                    pitchOverride = ctx.Tactics.DirectiveFor(standing.Policy, batter.Bats.EffectiveBats(currentPitcher.Throws));
                    tracePolicy = standing.Policy;
                }
                if (manualGear is null && standing.Gear != defTactics.Gear) gearOverride = standing.Gear;
                // この球に効く守備指示の単一ソース。野手の配置・一塁手のベース付き・本塁の判定・ギアの消耗は全部これを見る
                // （上書きも方針の変更も無ければ defTactics と同じ中身）。
                var dt = (manualInfield is not null || manualOutfield is not null || manualBuntShift is not null || gearOverride is not null)
                    ? standing with
                    {
                        Infield = manualInfield ?? standing.Infield,
                        Outfield = manualOutfield ?? standing.Outfield,
                        // バントシフト（issue #1473）: 一・三塁手のチャージ＝初期守備位置の差し替え（効果は物理から出る）
                        BuntShift = manualBuntShift ?? standing.BuntShift,
                        Gear = gearOverride ?? standing.Gear,
                    }
                    : standing;
                ballTactics = dt;

                // 盗塁の再生データ（issue #485）: 盗塁企図が「実際の走塁勝負」で解決した球にだけ載る観測。
                // CaptureTimelines が真のときだけ組む＝統計シム・裏試合はゼロコスト・乱数消費ゼロ（BuildBattedBall と同作法）。
                Timeline.Playback.PlaybackPlay? stealPlay = null;
                // 盗塁・エンドラン・スクイズ挟殺の絵に、動かない走者も塁に立たせる（issue #2571）。塁が動く前の控え。
                var pitchRunnersBefore = new Timeline.TimelineBuilder.RunnersOnBase(bases.First, bases.Second, bases.Third);

                // issue #626: 盗塁が無効になる球（ファウル＝ボールデッド／打球＝打球優先）のための控え。
                // 盗塁は実球より前に完全解決する構造で、その球が無効だったと判るのは投げた後になる。
                // 解決順・乱数消費順は<b>一切動かさず</b>、適用結果だけを後から巻き戻す（不変条件#2）。
                var steal0First = bases.First;
                var steal0Second = bases.Second;
                var steal0Third = bases.Third;
                var steal0Outs = outs;
                var steal0Runs = offense.Runs;
                var steal0RunsThisHalf = runsThisHalf;
                Player? stealRecRunner = null;      // RecordSteal した走者（取り消し対象）
                // この球でスタートを切った走者の元の塁（bit1=一塁 / bit2=二塁 / bit3=三塁。issue #696・観測専用）。
                // 盗塁は打球・ファウルで巻き戻しても「走った」事実は残る＝巻き戻しでは消さない。
                var runnersStartedMask = 0;
                var stealToSecondThisPitch = false;   // この球で一塁走者だけが二盗を試みた（二塁は空いていた・issue #3628）
                // 2アウト・フルカウントは、詰まっている走者が指示なしで走る（issue #3567）。投げる前の塁で決める＝同じ球に盗塁の指示が重なって
                // も走者は1人ずつ（この状況の盗塁は、三振・四球・ファウル・打球のどれでも取り消される）。乱数を引かない。
                fullCount = FullCountStart.Runners(outs, session.Balls, session.Strikes,
                    bases.First is not null, bases.Second is not null, bases.Third is not null,
                    SkillModel.QuickDeliveryOffsetSeconds(currentPitcher.Skills, ctx.Skills));
                var stealRecSuccess = false;
                var stealRecThird = false;          // 取り消し対象が三盗か（集計の内数を対で戻すため）
                Player? stealRecScorer = null;      // 重盗で得点した走者（帰属の取り消し対象）
                Player? stealTrailer = null;        // 一・二塁の重盗で二塁へ走った一塁走者（盗塁が付くのは先頭の走者が生きたときだけ・issue #2429）
                StealVerdict? stealVerdict = null;  // 盗塁の走者・守備の秒（後逸と重なった球の絵に使う・issue #2421）
                var stealQuickOffset = 0.0;
                var stealStood = false;             // 盗塁の結果がこの球で取り消されずに残ったか
                // エンドランの憤死・スクイズの挟殺で走者がアウトになった球（issue #2469）: 捕手が送球した球なので、
                // 同じ球で暴投・捕逸は起こさない（後逸の抽選は引いたうえで結果だけ捨てる＝乱数の順序は不変）。
                var runnerPutOutThisPitch = false;
                // 走者の憤死で3アウト目になった球（issue #779）。盗塁死・エンドランの憤死は投球と同時に
                // 起きる＝その球は実際に投げる。半回はこの球の観測（LivePitch）を出してから終える。
                var runnerOutEndsHalf = false;
                var stealDoubleBreak = false;       // 重盗の三塁ブレイクを数えたか
                // プレイヤーのウエスト（issue #1473）: この球を外す。3ボールなら外さない（四球になる。AI の読みと同じ規則）。
                // 読み書きだけ＝乱数非消費。盗塁が重なれば下の盗塁解決へピッチアウトとして渡る。
                var manualPitchout = defense.ConsumePendingPitchout() && StealReadModel.CanPitchout(session.Balls);
                var pitchoutThisPitch = manualPitchout;  // この球がピッチアウトか（issue #986: ボール1つとして数える）
                StartType? stealStartApplied = null; // 実際に走った始動種別（打球の球でだけ活かす）
                // この球で盗塁を試みた走者と始動（1球トレースに出遅れ秒を載せる・issue #2052。観測専用）。
                Player? traceStealRunner = null;
                var traceStealStart = StartType.Normal;

                // 盗塁/重盗（設計書02 §4.2・設計書09 §1・design-14 P1-4・設計書15 Phase D-2d）:
                // カウントは消費せず（実球はこの後も通常どおり投げる）、この球の前に走者だけが動く。
                // StealReadModel.RollPitchout→StealResolver→重盗ロールの呼び出し順は
                // 旧来の打席頭一括判定と不変。3アウト目ならこの打席は未決着のまま次イニングへ
                // （スクイズの挟殺と同じ扱い＝設計書15 Phase D-2c の squeezeAbandoned を踏襲）。
                // 狙える塁の判定は StealTargets が単一ソース（issue #622）。UI の可否・ラベルも同じ式を引く
                // ＝「押せたのに engine が解決しない指示」を構造的に作らない。各分岐に残っている
                // `bases.X is { }` は判定の重複ではなく**コンパイラへの非null証明**（走者をそのまま
                // 盗塁解決へ渡すため。式が bool 経由になると null 解析が届かない）。
                var stealFeasible = StealTargets.FromBases(
                    bases.First is not null, bases.Second is not null, bases.Third is not null);

                // 手動の攻撃サイン（エンドラン）の予約はここで受け取る（読み書きのみ＝乱数非消費。使うのは下のエンドラン判定）。
                var manualSign = offense.ConsumePendingOffensiveSign();
                // ウエストとエンドランが重なった球（issue #1473・2026-11-23 オーナー判断）: 外した球で捕手が優位なまま、
                // 走り出した一塁走者を二塁で判定する＝盗塁と同じ解決（ピッチアウト付き）へ流す。打者は外された球に
                // 当てられない（ボール1つ）。走者が二塁で決着するので、この球ではエンドランの補正・強制スイングは掛からない。
                // プレイヤーのウエストでしか通らない＝AI 同士の試合は1ビットも変わらない。
                if (manualPitchout && stealAttempt is null && stealFeasible == StealTarget.Second
                    && (brainHitAndRun || manualSign == OffensiveSign.HitAndRun) && bases.First is not null)
                {
                    stealAttempt = StartType.Normal;
                    stealTarget = StealTarget.Second;
                }

                if (stealAttempt is { } stealStart && stealTarget == StealTarget.Second
                    && stealFeasible == StealTarget.Second && bases.First is { })
                {
                    // 走塁勝負に入る一塁走者と、重盗で本塁生還する三塁走者（成立時のみ）を絵のために控える
                    // （下で bases.First は二塁移動 or アウトで、bases.Third は生還で null になる）。表示専用。
                    var secondStealer = bases.First!;
                    Player? doubleScorer = null;
                    // G3: 守備の読み → ピッチアウト（設計書09 §1, 12 §5）。捕手リード＋投手センス vs 意外性で
                    // 読み切れば捕手が優位に立ち刺されやすい。始動種別は采配（G3b）＝ギャンブルは好ジャンプだが
                    // 意表ゆえ読まれにくい一方、読まれると最も無防備。
                    // 抽選は常に引く（乱数順を動かさない）が、3ボールなら外せない（四球になるため・issue #986）。
                    var pitchout = StealReadModel.RollPitchout(
                        bases.First, defense.Catcher, currentPitcher, stealStart, paBaserunning, rng, defense.ReadMultiplier)
                        && StealReadModel.CanPitchout(session.Balls)
                        && !(forcedThisPa && force == Debugging.ForcedOutcome.WildReturnThrow)   // 撮影用: 初球を打たせる（抽選は引く）
                        || manualPitchout;   // プレイヤーのウエスト（抽選は上で必ず引く＝乱数順は不変）
                    pitchoutThisPitch = pitchout;
                    // 強制発動（F4）は抽選をスキップして成否を固定する。ここだけ乱数の消費順が変わるが、
                    // 強制した試合は HasForcedOutcomes で digest・統計から丸ごと外れるので影響が漏れない。
                    // 非強制時 paBaserunning は ctx.Baserunning と同一参照＝従来の乱数順・結果に不変。
                    // 送球の逸れ（issue #841）の受け手＝二塁カバーの野手（右打者なら二塁手・左打者なら遊撃手。issue #3628）。BuildSteal の絵も同じ。
                    var secondCoverer = SecondBaseCover.CovererFor(batter.Bats.EffectiveBats(defense.CurrentPitcher.Throws) == Handedness.Left);
                    var secondBaseReceiver = defense.PlayerAtPosition(secondCoverer);
                    // クイック○×（issue #907）: 投手ごとのクイックの秒の差。スキルなしは0＝従来と同じ。
                    var quickOffset = SkillModel.QuickDeliveryOffsetSeconds(currentPitcher.Skills, ctx.Skills);
                    // 一塁手のベース付き（issue #2122）: 二塁は stealFeasible==Second で既に空と分かっている。
                    // バントシフトでチャージしているときだけ付かない（RunnerAlignment と同じ条件）。
                    var firstBaseHeldForSteal = !dt.BuntShift;
                    var steal = force switch
                    {
                        Debugging.ForcedOutcome.StealSuccess => StealResolver.Forced(
                            bases.First, defense.Catcher, paBaserunning, StealResult.Safe, pitchout, stealStart,
                            receiver: secondBaseReceiver, pitcherQuickOffsetSeconds: quickOffset, firstBaseHeld: firstBaseHeldForSteal),
                        Debugging.ForcedOutcome.StealCaught => StealResolver.Forced(
                            bases.First, defense.Catcher, paBaserunning, StealResult.CaughtStealing, pitchout, stealStart,
                            receiver: secondBaseReceiver, pitcherQuickOffsetSeconds: quickOffset, firstBaseHeld: firstBaseHeldForSteal),
                        _ => StealResolver.ResolveVerdict(
                            bases.First, defense.Catcher, paBaserunning, rng, pitchout, stealStart,
                            receiver: secondBaseReceiver, pitcherQuickOffsetSeconds: quickOffset, firstBaseHeld: firstBaseHeldForSteal),
                    };
                    var safe = steal.Safe;
                    offense.RecordSteal(bases.First, safe);
                    LogSteal(secondStealer, StealTarget.Second, safe, pitchout);
                    stealVerdict = steal; stealQuickOffset = quickOffset;
                    stealRecRunner = secondStealer; stealRecSuccess = safe;   // issue #626: 巻き戻し対象
                    traceStealRunner = secondStealer; traceStealStart = stealStart;
                    runnersStartedMask |= 1 << 1;
                    stealToSecondThisPitch = true;
                    stealStartApplied = stealStart;
                    // 全力疾走・スライディング（設計書03 §3.5）: 盗塁企図ごとに走者が受傷しうる。
                    if (bases.First is { } slider)
                    {
                        Hurt(slider, MatchInjuryModel.Roll(
                            InjuryScene.Sliding, ctx.MatchInjury.SlidingProb, slider, offense.Name, isTop,
                            inning, isTop, log.Count, rng, ctx.MatchInjury, ctx.Skills, ctx.InjuryCatalog,
                            sub: session.PitchCount));
                    }
                    if (safe)
                    {
                        bases.Second = bases.First;
                    }
                    else
                    {
                        outs++;
                        defense.RecordRunnerOut(currentPitcher); // 盗塁死も投球回に数える（下の巻き戻しと対）
                    }
                    bases.First = null;

                    // 一・三塁の重盗（design-14 P1-4）: 二盗の送球中に三塁走者も本塁を狙う。既定は
                    // DoubleStealThirdBreakProb=0.12（issue #402 で正値化・#1275 で校正）。0（無効）にすると分岐自体に入らずrng消費ゼロ＝単独二盗と完全一致。
                    // 投げた塁（二塁）だけがアウト対象という原則から、成立時の三塁走者は無条件生還。
                    // issue #619: 未消費の手動スクイズ予約があるときは三塁走者を
                    // 走らせない（同じ球で三塁走者がスクイズと重盗の両方に使われるのを防ぐ）。
                    // DoubleStealThirdBreakProb=0（無効）のときは従来どおりこの分岐に入らず乱数消費ゼロ。
                    // 一塁走者の盗塁死が3アウト目なら、三塁走者の本塁到達は認めない（issue #1206）。
                    if (bases.Third is not null && paBaserunning.DoubleStealThirdBreakProb > 0.0
                        && outs < 3
                        && offense.PendingPitchBattingOverride != PitchBattingOverride.Squeeze
                        && MathUtil.Chance(paBaserunning.DoubleStealThirdBreakProb, rng))
                    {
                        offense.DoubleStealThirdBreakCount++;
                        stealDoubleBreak = true;         // issue #626: 巻き戻し対象
                        runnersStartedMask |= 1 << 3;
                        offense.Runs += 1;
                        runsThisHalf += 1;
                        if (bases.Third is { } dsScorer)
                        {
                            offense.RecordRun(dsScorer); // 得点帰属（issue #77）
                            ChargeRunnerScored(dsScorer); // 失点は責任投手へ
                            doubleScorer = dsScorer;     // 重盗の絵（issue #485）
                            stealRecScorer = dsScorer;   // issue #626: 巻き戻し対象
                        }
                        bases.Third = null;
                    }

                    // 再生データ（issue #485）: 二盗の走塁勝負＋（成立時）重盗の三塁走者生還を絵にする。
                    if (ctx.CaptureTimelines)
                        stealPlay = Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(
                            Timeline.TimelineBuilder.BuildSteal(
                                secondStealer, defense.Catcher, steal.Result,
                                paBaserunning, ctx.Field, StealTarget.Second, pitchout, stealStart, doubleScorer,
                                steal.RunnerSeconds, steal.DefenseSeconds, steal.ThrowScatter, quickOffset,
                                before: pitchRunnersBefore, tagSeconds: steal.TagSeconds, secondCoverer: secondCoverer));

                    // 3アウト目の盗塁死でもこの球は投げる（issue #779）。成否はこの球の結果で決まる（下）。
                    if (outs >= 3) runnerOutEndsHalf = true;
                }
                // 三盗（issue #67）と、一・二塁の重盗（issue #2429）。塁状況が排他なので一・三塁の重盗とは無競合。
                // 重盗の捕手は先頭の走者を刺しに三塁へ投げる＝勝負は三盗と同じ。一塁走者は送球されず、無条件で二塁へ進む。
                else if (stealAttempt is { } thirdStart && stealTarget == StealTarget.Third
                    && stealFeasible == StealTarget.Third && bases.Second is { })
                {
                    var thirdStealer = bases.Second!; // 三盗の走者（下で bases.Second は三塁移動 or アウトで null）
                    var pitchout = StealReadModel.RollPitchout(
                        bases.Second, defense.Catcher, currentPitcher, thirdStart, paBaserunning, rng, defense.ReadMultiplier)
                        && StealReadModel.CanPitchout(session.Balls)
                        // 撮影用の戻し送球の悪送球（issue #2359）は初球のライナーを打たせる＝外さない（抽選は上で必ず引く）
                        && !(forcedThisPa && force == Debugging.ForcedOutcome.WildReturnThrow)
                        || manualPitchout;   // プレイヤーのウエスト（抽選は上で必ず引く＝乱数順は不変）
                    pitchoutThisPitch = pitchout;
                    // 送球の逸れ（issue #841）の受け手＝三塁カバーの三塁手（BuildSteal の三盗送球と同じ約束）。
                    var thirdBaseReceiver = defense.PlayerAtPosition(Field.FieldPosition.ThirdBase);
                    var thirdQuickOffset = SkillModel.QuickDeliveryOffsetSeconds(currentPitcher.Skills, ctx.Skills);
                    var steal = force switch
                    {
                        Debugging.ForcedOutcome.StealSuccess => StealResolver.Forced(
                            bases.Second, defense.Catcher, paBaserunning, StealResult.Safe, pitchout, thirdStart, StealTarget.Third,
                            receiver: thirdBaseReceiver, pitcherQuickOffsetSeconds: thirdQuickOffset),
                        Debugging.ForcedOutcome.StealCaught => StealResolver.Forced(
                            bases.Second, defense.Catcher, paBaserunning, StealResult.CaughtStealing, pitchout, thirdStart, StealTarget.Third,
                            receiver: thirdBaseReceiver, pitcherQuickOffsetSeconds: thirdQuickOffset),
                        _ => StealResolver.ResolveVerdict(
                            bases.Second, defense.Catcher, paBaserunning, rng, pitchout, thirdStart, StealTarget.Third,
                            receiver: thirdBaseReceiver, pitcherQuickOffsetSeconds: thirdQuickOffset),
                    };
                    var safe = steal.Safe;
                    offense.RecordSteal(bases.Second, safe, third: true);
                    LogSteal(thirdStealer, StealTarget.Third, safe, pitchout);
                    stealTrailer = bases.First;
                    if (stealTrailer is not null)
                    {
                        offense.RecordDoubleSteal(safe);
                        // 公認野球規則 9.07(d): 重盗で1人でも刺されたら、ほかの走者に盗塁は付けない。
                        if (safe)
                        {
                            offense.RecordSteal(stealTrailer, success: true);
                            LogSteal(stealTrailer, StealTarget.Second, success: true, pitchout);
                        }
                        runnersStartedMask |= 1 << 1;
                        stealStartApplied = thirdStart;   // 打球になった球で、一塁走者も投球と同時に走っていたことを走塁へ渡す
                    }
                    stealVerdict = steal; stealQuickOffset = thirdQuickOffset;
                    stealRecRunner = thirdStealer; stealRecSuccess = safe; stealRecThird = true;   // issue #626: 巻き戻し対象
                    traceStealRunner = thirdStealer; traceStealStart = thirdStart;
                    runnersStartedMask |= 1 << 2;
                    if (bases.Second is { } thirdSlider)
                    {
                        Hurt(thirdSlider, MatchInjuryModel.Roll(
                            InjuryScene.Sliding, ctx.MatchInjury.SlidingProb, thirdSlider, offense.Name, isTop,
                            inning, isTop, log.Count, rng, ctx.MatchInjury, ctx.Skills, ctx.InjuryCatalog,
                            sub: session.PitchCount));
                    }
                    if (safe) { bases.Third = bases.Second; }
                    else { outs++; defense.RecordRunnerOut(currentPitcher); } // 三盗死も投球回に数える
                    bases.Second = stealTrailer;
                    bases.First = null;
                    // 再生データ（issue #485）: 三盗の走塁勝負を絵にする（送球先＝三塁・受け手＝三塁手）。
                    if (ctx.CaptureTimelines)
                        stealPlay = Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(
                            Timeline.TimelineBuilder.BuildSteal(
                                thirdStealer, defense.Catcher, steal.Result,
                                paBaserunning, ctx.Field, StealTarget.Third, pitchout, thirdStart,
                                doubleStealScorer: null, steal.RunnerSeconds, steal.DefenseSeconds, steal.ThrowScatter,
                                thirdQuickOffset, stealTrailer, pitchRunnersBefore, steal.TagSeconds));
                    if (outs >= 3) runnerOutEndsHalf = true;   // issue #779: この球は投げる
                }
                // 単独の本盗は採用しない（issue #788・2026-11-08 監督決定）＝三塁のみ在塁では StealTargets が null を返し、
                // ここまで来ない。一・三塁の重盗で三塁走者が本塁を突くプレーは二盗の分岐の中に残っている。

                // 手動1球指示（設計書15 Phase C-3）: ITacticsBrain を経由しないプレイヤー操作。
                // 予約されていれば brain の判断より常に優先する（「1球指示は方針を単純上書き」の指示元が
                // brain でも手動でも同じ扱い）。予約なし（未セット）ならフィールド読み取りのみでRNG非消費。
                if (offense.ConsumePendingPitchBattingOverride() is { } manualBatting) battingOverride = manualBatting;
                // くさい所（issue #872）: 打席頭の方針・1球指示の配球ウェイトに縁狙いを重ねる。押していなければ何もしない
                // （＝警戒しない打席は配球の乱数を1発も増やさない）。敬遠の打席は投げないのでここへ来ない。
                if (defTactics.PitchAround || defense.PitchAround)
                {
                    pitchOverride = (pitchOverride ?? abCtx.Directive ?? PitchDirective.Identity)
                        with { Edge = ctx.Tactics.EdgeAimFor(batter.Bats.EffectiveBats(currentPitcher.Throws)) };
                    tracePolicy ??= defTactics.Policy;
                }

                // 手動の攻撃サイン（エンドラン）を毎球評価（issue #492 B）。無指示ならフィールド読み取りのみ
                // ＝RNG非消費。ここは1球分の消費でしかないが、Unity側（MatchLiveController）が打席が
                // 終わるまで毎球これを再予約し続けることで「1打席」持続する（design-09 §1.2）。
                // brain・手動どちらも「いま一塁に走者がいるか」を毎球見直す＝打席途中の（独立の）盗塁企図
                // で走者が抜けたら、以降の球は補正もスイング強制もかからない（brainHitAndRun は打席頭の
                // 判断値のまま据え置くが、有効化の可否は毎球の bases.First で判定し直す）。
                var manualEndrun = manualSign == OffensiveSign.HitAndRun;
                // 満塁ではエンドランを効かせない（issue #1234・HitAndRunRules が単一ソース。采配カードも同じ式で出し分ける）。
                var endrunThisPitch = (brainHitAndRun || manualEndrun)
                    && HitAndRunRules.IsAvailable(bases.First is not null, bases.Second is not null, bases.Third is not null);
                r1Start = endrunThisPitch ? StartType.Contact : StartType.Normal;
                r2Contact = endrunThisPitch && bases.Second is not null;   // 一・二塁のエンドラン（issue #2617）
                r1StealBreak = false;
                r2StealBreak = false;
                r3StealBreak = false;
                // 「打者は必ず当てにいく」（設計書09 §1）: 見送りを許さない強制スイング。squeeze/bunt・
                // brain/手動の1球指示が既に何か決めていればそちらを優先し、無指示のときだけ埋める
                // （既存のbuntSign既定と同じ「値がある時だけ上書き」の流儀）。
                if (endrunThisPitch && battingOverride is null) battingOverride = PitchBattingOverride.ForceSwing;

                // 実効打者能力とスイング頻度をこの球の状態（姿勢＋エンドラン）で組み直す（issue #492）。
                // 無指示なら打席頭の値とビット単位で一致（BatterFor は同じ純関数・DecideSwing/ContactModel は
                // 確率値によらず必ず引く）＝AI駆動のシム・統計帯は不変。
                var batterAttrsPitch = BatterFor(offense.BattingApproach, endrunThisPitch);

                // 待球策: ストライクが2つ未満のあいだは、ゾーン内でも必ず見送る（2ストライクから通常）。
                // 優先順は 1球指示（強制スイング/見送り）＞サイン（バント・スクイズ・エンドラン）＞待球策。
                // 上の指示が何か決めていれば battingOverride が非nullなので触らない。
                // 見送りは既存の forcedTake と同じ経路＝乱数を引かない。
                if (session.Strikes < 2)
                {
                    var workCount = offense.BattingApproach == BattingApproach.WorkCount && battingOverride is null;
                    var takeOrdered = battingOverride == PitchBattingOverride.ForceTake;
                    if (workCount) battingOverride = PitchBattingOverride.ForceTake;
                    // 相手バッテリーは振ってこないと気づき、ストライクを置きにくる（issue #3687）。1球ずつの「待て」は、続けたときだけ気づかれる。
                    if (workCount || takeOrdered && offense.TakeOrders.NoticedOverall(ctx.Tactics))
                        pitchOverride = BattingApproachModel.PitcherAgainstWorkCount(
                            pitchOverride ?? abCtx.Directive ?? PitchDirective.Identity, ctx.Tactics);
                    // ボール先行で待つと気づかれたカウントには、真ん中寄りの直球を投げてくる（issue #3694）。相手は次に打ってくるかまでは
                    // 分からない＝この球に「待て」が出ていなくても同じ（そこで「直球狙え」に切り替えると得をする）。
                    if (!workCount && offense.TakeOrders.NoticedWhenAhead(session.Balls, session.Strikes, ctx.Tactics))
                        pitchOverride = BattingApproachModel.PitcherAgainstAheadTakes(
                            pitchOverride ?? abCtx.Directive ?? PitchDirective.Identity, ctx.Tactics);
                    offense.TakeOrders.Note(workCount || takeOrdered, session.Balls, session.Strikes, ctx.Tactics);
                }

                // 盗塁の指示（issue #3523・オーナー指示 2026-12-30）: 走者が走った球は、2ストライクになるまで見送る。振ると約3球に1球は
                // ファウルか打球になり、盗塁が取り消される（PitchPlayRules.StealVoided）。同じ球に打ち方の指示があればそちらが優先。
                // 待球策と同じ経路＝乱数を引かない。
                if (stealOrdered && runnersStartedMask != 0 && battingOverride is null && session.Strikes < 2)
                    battingOverride = PitchBattingOverride.ForceTake;

                // 陣形（前進守備/長打警戒）＋走者状況（issue #2122）を毎球評価: 守備指示の上書き・塁状況の
                // 変化（盗塁成功・盗塁死等）をこの球の野手配列へ反映する。基準配置から毎球組み直す＝
                // 判定が使う配置と絵が常に一致する（上書きが無く塁状況・アウト数も打席頭と同じ球では、
                // AlignmentTactics/RunnerAlignment とも入力をそのまま返すので実質 no-op）。
                // 一塁走者だけが二塁へ走った球（一・二塁のエンドラン・重盗は扱わない。2アウト・フルカウントの自動スタートでは動かさない）。
                var runnerGoing = stealToSecondThisPitch || (endrunThisPitch && bases.First is not null && bases.Second is null);
                IReadOnlyList<Field.Fielder>? fieldersOverride = AlignFielders(dt, runnerGoing);
                ballFielders = fieldersOverride;

                // スクイズの三塁走者を毎球取り直す（issue #492 C）。手動スクイズ（brain の squeezeSign 経由でない）は
                // 打席途中に押されうるので、この球の三塁走者と外し確率を渡す＝打席頭スナップショットの null に
                // よる例外を起こさない。brain スクイズ（squeezeSign 非null）は打席頭の値のまま＝従来と完全一致。
                Player? sqThirdOverride = null;
                double? sqWasteOverride = null;
                if (battingOverride == PitchBattingOverride.Squeeze && squeezeSign is null)
                {
                    // issue #619: 予約を消費した時点で三塁が空なら、スクイズが成立しない場面なので
                    // 無指示（強攻）へ落とす。盗塁の解決は手動指示の消費より前に走るため、
                    // 「窓を開けた時は三塁走者が居たのに、投球の直前に本盗・重盗で消えた」が起こりうる。
                    // ここで落とさないと ①両方nullで AtBatSession が例外を投げて試合が止まる
                    // ②打席頭スナップショット（_thirdBaseRunner）が生きていると、もう三塁に居ない走者で
                    // スクイズが解決される（幽霊走者）— のどちらかになる。
                    // 無指示へ落とす経路は SqueezeWasteNow（純計算）も RecordSqueeze も通らない＝乱数消費ゼロ。
                    if (bases.Third is null)
                    {
                        battingOverride = null;
                    }
                    else
                    {
                        sqThirdOverride = bases.Third;
                        sqWasteOverride = SqueezeWasteNow();
                        offense.RecordSqueeze(); // 手動スクイズの試行を記録（brain は打席頭で記録済み）
                    }
                }

                // ウエストとスクイズが重なった（issue #1473）: 外した球はスクイズの解決で「外された」に確定させる
                //（SqueezeResolver の Wasted＝ボール1つ＋飛び出した三塁走者の挟殺。設計書09 §1「ウエストで挟殺の大惨事」）。
                // ピッチアウトの経路（ボールにするだけ）へは流さない。プレイヤーのウエストに加え、守備が盗塁を読んで外した球
                // （StealReadModel.RollPitchout）でも同じ（issue #3064）＝バントできない球に飛び出した三塁走者は挟殺される。
                // 2アウトで同じ球の盗塁死が3アウト目になるときは SqueezeRundownAllowed が挟殺を止める（4アウトにならない）。
                if (pitchoutThisPitch && battingOverride == PitchBattingOverride.Squeeze && bases.Third is not null)
                {
                    sqWasteOverride = 1.0;
                    pitchoutThisPitch = false;
                }

                // エンドランの一塁走者・スクイズの三塁走者も、投球と同時にスタートを切る（issue #696・観測専用）。
                if (endrunThisPitch && bases.First is not null) runnersStartedMask |= 1 << 1;
                if (battingOverride == PitchBattingOverride.Squeeze && bases.Third is not null) runnersStartedMask |= 1 << 3;

                // 狙い球（issue #3683）: 追い込まれたら普通の打ち方に戻す。
                if (session.Strikes >= 2) offense.SetPitchSit(PitchSit.None);

                var countBeforePitch = session.PitchCount;
                var pitchRes = session.ThrowNextPitch(rng, battingOverride, pitchOverride, gearOverride,
                    batterOverride: batterAttrsPitch,
                    fieldersOverride: fieldersOverride, thirdRunnerOverride: sqThirdOverride,
                    squeezeWasteOverride: sqWasteOverride, basesNow: bases, pitchout: pitchoutThisPitch, outsNow: outs,
                    sit: offense.PitchSit,
                    swingLean: BattingApproachModel.SwingLeanFor(offense.BattingApproach, session.Strikes, ctx.Tactics));
                // 2ストライクになった瞬間に下ろす＝次の球の窓では、札がもう消えている。
                if (session.Strikes >= 2) offense.SetPitchSit(PitchSit.None);
                CountGear(dt.Gear, session.PitchCount - countBeforePitch);

                beforeLastPitch = (steal0Outs, steal0First is not null, steal0Second is not null, steal0Third is not null,
                    steal0Runs, defense.Runs);

                // 上で適用した盗塁の結果（塁・アウト・得点・記録・ログ）だけをこの球の前へ戻す。乱数は既に引き終わっており動かさない。
                void UndoStealOnThisPitch()
                {
                    bases.First = steal0First;
                    bases.Second = steal0Second;
                    bases.Third = steal0Third;
                    outs = steal0Outs;
                    offense.Runs = steal0Runs;
                    runsThisHalf = steal0RunsThisHalf;
                    offense.UndoSteal(stealRecRunner!, stealRecSuccess, stealRecThird);
                    p.StealLog.RemoveAt(p.StealLog.Count - 1);   // この球で積んだ1件
                    if (stealTrailer is not null) offense.RecordDoubleSteal(stealRecSuccess, -1);
                    if (stealTrailer is not null && stealRecSuccess)   // 重盗の成功は2人ぶん記録している（issue #2429）
                    {
                        offense.UndoSteal(stealTrailer, success: true);
                        p.StealLog.RemoveAt(p.StealLog.Count - 1);
                    }
                    // 盗塁死を上で投球回に計上済みなら、それも対で戻す（outs は steal0Outs へ戻している）。
                    if (!stealRecSuccess) defense.RecordRunnerOut(currentPitcher, -1);
                    if (stealRecScorer is not null)
                    {
                        offense.UndoRun(stealRecScorer);
                        ChargeRunnerScored(stealRecScorer, -1); // 責任投手の失点も対で戻す
                    }
                    if (stealDoubleBreak) offense.DoubleStealThirdBreakCount--;
                }

                // 盗塁の取り消し（issue #626）: 投げた球が「盗塁が成立しない球」だったら、上で適用した
                // 盗塁の結果だけを巻き戻す。乱数は既に引き終わっており順序も量も変えない（不変条件#2）。
                //
                //  - Foul   … ボールデッド。走者は元の塁へ戻り、企図そのものが無かったことになる
                //  - InPlay … 打球優先。盗塁は記録されず、走者は打球の解決（BaserunningModel.ApplyDetailed）で進む。
                //             スタートを切っていた分は r1Start へ渡して走塁の有利として活かす
                //
                // ファウルチップ（実ルールではインプレーで盗塁が成立する）は PitchKind に区別が無いため
                // 当面 Foul へ一括する（2026-08-13 監督判断。OPEN-QUESTIONS 参照）。
                // 三盗（二塁走者）・重盗で本塁へ走った三塁走者も、投球と同時に走っていた事実を r2StealBreak /
                // r3StealBreak で走塁モデルへ渡す（issue #1138）。ゴロなら読む遅れ無しで進塁し、空中で捕られれば飛び出しの勝負になる。
                //  - HitByPitch … 死球はその時点でボールデッド（issue #1144）。ファウルと同じく走者は元の塁へ戻り、
                //             打者への一塁の付与（押し出し）だけで塁が動く。四球の球の盗塁成功は塁の動きと重盗の生還を残し、盗塁の記録だけ消す（issue #2982・下の四球の項）
                //  - 3アウト目の盗塁死で、この球が打席を終わらせた（三振・四球・死球）… 打席の決着が先に立つ
                //             （三振が3アウト目／四球・死球は走者に安全進塁権）＝盗塁死は成立しない（issue #779）
                //  - 四球の球での二盗死・重盗死（issue #1206）… 打者に一塁が与えられると一塁走者は二塁への安全進塁権を
                //             得る＝刺されない。三盗は二塁走者が詰められていない（一塁が空き）ので、そのまま成立する。
                //             一・二塁の重盗は二塁走者も詰められている＝三塁への安全進塁権があるので、刺されない（issue #2429）
                //  - 2アウトからの三振は三振が3アウト目＝盗塁の成功・重盗の得点は成立しない（issue #2953・規則5.08(a)）。
                //             振り逃げの成立は後逸の抽選が扱う（2アウトでは DroppedThirdStrikeDecides で後逸扱いにならない＝盗塁は無かったことにする）
                // 両立の判定は PitchPlayRules に集めてある（issue #2984）。ここでは「1球の事実」を組んで渡すだけ。
                stealStood = stealRecRunner is not null;
                PitchPlayFacts PitchFacts() => new()
                {
                    FirstOccupiedAtPitch = steal0First is not null,
                    OutsAtPitch = steal0Outs,
                    OutsNow = outs,
                    RunnersNow = bases.RunnerCount,
                    Kind = session.LastPitchKind,
                    EndsPlateAppearance = pitchRes.EndsPlateAppearance,
                    Pitchout = pitchoutThisPitch,
                    LoggedPitchout = session.PitchLog.Count > 0 && session.PitchLog[^1].Pitchout,
                    StealAttempted = stealRecRunner is not null,
                    StealSuccess = stealRecSuccess,
                    StealStood = stealStood,
                    RunnerOutEndsHalf = runnerOutEndsHalf,
                    RunnerPutOut = runnerPutOutThisPitch,
                };
                if (PitchPlayRules.StealVoided(PitchFacts()))
                {
                    stealStood = false;
                    UndoStealOnThisPitch();
                    stealPlay = null;   // 絵にも出さない＝同じ球のファウル打球の再生へ落ちる
                    runnerOutEndsHalf = false;
                    if (session.LastPitchKind == AtBat.PitchKind.InPlay
                        && stealStartApplied is { } appliedStart)
                    {
                        r1Start = appliedStart;
                        r1StealBreak = true;   // stealStartApplied は一塁走者が走ったとき（二盗・一二塁の重盗）だけ立つ
                    }
                    if (session.LastPitchKind == AtBat.PitchKind.InPlay)
                    {
                        if (stealRecThird) r2StealBreak = true;          // 三盗の二塁走者
                        if (stealDoubleBreak) r3StealBreak = true;       // 重盗で本塁へ走った三塁走者（巻き戻しで三塁へ戻っている）
                    }
                }

                // 後逸の抽選（この球で1回だけ）。確率・着弾コース・第3ストライクの扱いは下の「暴投・パスボール」の項。
                // 引くか・成立するかは PitchPlayRules（issue #2984）、確率の式は BaserunningModel.BatteryMissProbabilities。
                double wpProb = 0.0, pbProb = 0.0;
                bool RollBatteryMiss()
                {
                    var facts = PitchFacts();
                    if (!PitchPlayRules.RollsBatteryMiss(facts)
                        || (paBaserunning.WildPitchProb <= 0.0 && paBaserunning.PassedBallProb <= 0.0)) return false;
                    (wpProb, pbProb) = BaserunningModel.BatteryMissProbabilities(
                        paBaserunning, pitcher.Control, ctx.Fielding.AbilityEffect.Fielding(defense.Catcher.Catching));
                    // 着弾コースのゲート（issue #525・監督判断 2026-08-07）: 捕手が捕り損ねうる球（低い球/大きく
                    // 外れた球）だけを対象にする。ゾーン内の捕れる球は構造的に対象外＝捕れる球が後逸にならない。
                    // 判定式は BaserunningModel.CanBatteryMiss に集約。Chance は対象球ごとに必ず1回引き、コースの
                    // ゲート・両立の判定はその後段に置く（乱数消費の位置と回数を球の行き先で変えない）。
                    return MathUtil.Chance(wpProb + pbProb, rng)
                        && PitchPlayRules.BatteryMissStands(facts, BaserunningModel.CanBatteryMiss(
                            session.PitchLog[^1].LocationX, session.PitchLog[^1].LocationY, ctx.StrikeZone, paBaserunning));
                }

                // 投球の時点で一塁が埋まっていて2アウト未満なら、走者が盗塁・エンドラン・スクイズで動いても
                // 三振の打者はアウト（規則 5.05(a)(2)・issue #2469）。
                stealVacatedFirst = PitchPlayRules.FirstBlockedForStrikeout(PitchFacts());

                // 盗塁した球の後逸（issue #2421）: 逸らした捕手は塁へ投げられない＝盗塁死も重盗も無かったことにし、
                // 盗塁成功として走者を1つ進める。後逸ぶんの進塁は下の「暴投・パスボール」が足す。
                bool? missThisPitch = null;
                if (stealStood)
                {
                    missThisPitch = RollBatteryMiss();
                    if (missThisPitch == true)
                    {
                        // ログは元の1件の成否だけを直す（LogSteal は「次に投げる球」の番号を付けるので、投げた後に積み直すと1球ずれる）。
                        // 重盗は先頭の走者・後ろの走者の順に積んである。
                        var stealEvent = p.StealLog[p.StealLog.Count - (stealTrailer is not null && stealRecSuccess ? 2 : 1)];
                        UndoStealOnThisPitch();
                        offense.RecordSteal(stealRecRunner!, success: true, third: stealRecThird);
                        p.StealLog.Add(stealEvent with { Success = true });
                        if (stealTrailer is not null)
                        {
                            offense.RecordDoubleSteal(success: true);
                            offense.RecordSteal(stealTrailer, success: true);
                            p.StealLog.Add(stealEvent with { Target = StealTarget.Second, Success = true, Runner = PlayerRef(stealTrailer) });
                        }
                        if (stealRecThird) { bases.Third = bases.Second; bases.Second = bases.First; bases.First = null; }
                        else { bases.Second = bases.First; bases.First = null; }
                        stealPlay = null;            // 盗塁の送球は無い。絵は後逸の1本にまとめる
                        runnerOutEndsHalf = false;
                    }
                }

                // 四球の球で成立した盗塁（issue #2982・オーナー決定 2026-12-25）: 一塁が埋まっていた投球で四球になったら、
                // 一塁走者の進塁は四球によるもの＝盗塁の記録（企図・成功・重盗の数・企図ログ）だけを消す。
                // 塁の動きと重盗の三塁走者の生還（得点・責任投手）は残す。一塁が空いた単独の三盗は従来どおり成立。
                if (stealStood && stealRecSuccess && steal0First is not null && pitchRes.EndsPlateAppearance
                    && session.LastPitchKind == AtBat.PitchKind.Ball)
                {
                    offense.UndoSteal(stealRecRunner!, success: true, stealRecThird);
                    p.StealLog.RemoveAt(p.StealLog.Count - 1);
                    if (stealTrailer is not null)
                    {
                        offense.RecordDoubleSteal(success: true, -1);
                        offense.UndoSteal(stealTrailer, success: true);
                        p.StealLog.RemoveAt(p.StealLog.Count - 1);
                    }
                }

                // エンドランの空振り（設計書09 §1: 「空振り→走者憤死」）: 打席を終わらせるかに関わらず、
                // スタートを切った一塁走者はこの球が空振りに終わるたび憤死の危機を負う（旧実装は「打席を
                // 終わらせた最後の球が三振だった場合」だけを見ていたが、Fix Bで空振り自体が増えるため
                // 2ストライク未満の途中の空振りも同じリスクを持たせる。盗塁ブロックと同じ「即座にoutsへ
                // 計上しRecordRunnerOutで投球回へ計上、3死目なら半回を終える」idiomへ揃える）。
                // ただし2アウトからの空振り三振は三振が3アウト目＝走者の憤死は起きない（issue #779）。
                if (endrunThisPitch && bases.First is not null && PitchPlayRules.HitAndRunCaughtContest(PitchFacts()))
                {
                    // 捕手の送球先（issue #1234・2026-11-24 オーナー判断）: 二塁が空なら二塁で一塁走者と、一・二塁なら
                    // 三塁で先頭の二塁走者と勝負する（旧実装は一・二塁で一塁走者を抽選なしで憤死させ、二塁走者は止めていた）。
                    // 勝負は盗塁と同じ物理の秒比較から、空振りした分の不利（HitAndRunCaughtPenalty）を引いて上下限で挟む。
                    // 一・二塁の一塁走者は送球されないので、勝負の成否にかかわらず二塁へ進む。満塁はここへ来ない（IsAvailable）。
                    var hrTarget = HitAndRunRules.CaughtThrowTarget(bases.Second is not null);
                    var caughtRunner = hrTarget == StealTarget.Third ? bases.Second! : bases.First;
                    var hrCoverer = SecondBaseCover.CovererFor(batter.Bats.EffectiveBats(defense.CurrentPitcher.Throws) == Handedness.Left);
                    var hrReceiver = defense.PlayerAtPosition(hrTarget == StealTarget.Third ? Field.FieldPosition.ThirdBase : hrCoverer);
                    var hrQuickOffset = SkillModel.QuickDeliveryOffsetSeconds(currentPitcher.Skills, ctx.Skills);
                    var stealSafeProb = StealResolver.SuccessProbability(
                            caughtRunner, defense.Catcher, paBaserunning,
                            target: hrTarget,
                            receiver: hrReceiver,
                            pitcherQuickOffsetSeconds: hrQuickOffset,
                            firstBaseHeld: hrTarget == StealTarget.Second && !dt.BuntShift)
                            - ctx.Tactics.HitAndRunCaughtPenalty;
                    var caughtSafe = MathUtil.Chance(
                        MathUtil.Clamp(stealSafeProb, ctx.Tactics.HitAndRunCaughtSafeMin, ctx.Tactics.HitAndRunCaughtSafeMax), rng);
                    if (hrTarget == StealTarget.Third)
                    {
                        if (caughtSafe) bases.Third = caughtRunner;
                        else { outs++; defense.RecordRunnerOut(currentPitcher); }
                        bases.Second = bases.First;
                    }
                    else if (caughtSafe)
                    {
                        bases.Second = caughtRunner;
                    }
                    else
                    {
                        outs++;
                        defense.RecordRunnerOut(currentPitcher);
                    }
                    bases.First = null;
                    if (!caughtSafe) { LogRunnerOut(caughtRunner, RunnerOutKind.HitAndRun, session.PitchCount); runnerPutOutThisPitch = true; }

                    // 再生データ（issue #1051）: 憤死・進塁の走塁勝負を普通の二盗と同じ絵で見せる。成否は上の抽選で
                    // 確定済み＝ここは乱数を引かない。秒は判定の期待値（StealResolver.Forced＝ゆらぎ0・送球の逸れは
                    // 期待値）から組み、確定した結果と食い違うときだけ最小の差へ寄せる（アウトなら送球が先、
                    // セーフなら走者が先）。スタートはエンドラン＝打者の始動に合わせた StartType.Contact。
                    if (ctx.CaptureTimelines)
                    {
                        var hrResult = caughtSafe ? StealResult.Safe : StealResult.CaughtStealing;
                        var hrTimes = StealResolver.Forced(
                            caughtRunner, defense.Catcher, paBaserunning, hrResult,
                            startType: StartType.Contact, target: hrTarget, receiver: hrReceiver, pitcherQuickOffsetSeconds: hrQuickOffset,
                            firstBaseHeld: hrTarget == StealTarget.Second && !dt.BuntShift);
                        stealPlay = Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(
                            Timeline.TimelineBuilder.BuildSteal(
                                caughtRunner, defense.Catcher, hrResult,
                                paBaserunning, ctx.Field, hrTarget, pitchout: false, StartType.Contact,
                                doubleStealScorer: null, hrTimes.RunnerSeconds, hrTimes.DefenseSeconds,
                                throwScatter: null, hrQuickOffset,
                                // 一・二塁のエンドランは一塁走者も二塁へ進む（三塁へ投げた＝送球されない）。その進塁レッグも描く。
                                trailingRunner: hrTarget == StealTarget.Third ? pitchRunnersBefore.First : null,
                                before: pitchRunnersBefore, secondCoverer: hrCoverer));
                    }

                    if (outs >= 3) runnerOutEndsHalf = true;   // 観測を出してから半回を終える（issue #779）
                }

                // スクイズ不成立（ウエスト／バント空振り）で飛び出した三塁走者の挟殺（設計書15 Phase D-2c・issue #1061）:
                // 三塁走者を除去しアウトを足す。**1球観測（p.LastPitch）を組む前**に済ませる＝その球の観測に
                // 挟殺後の塁・アウトが載る。結果は従来どおりアウト確定（三塁へ戻れる確率は帯に響くので別件）。
                // 打席は原則続行（次球からは強攻）。2ストライクからの空振りで三振が確定した球では、三振が
                // 3アウト目になるなら走者のアウトは起きない（エンドランの憤死・issue #779 と同じく打席の決着が先）。
                // ファウルはボールデッドで走者は三塁へ戻る＝ここへは来ない（AtBatSession が通知しない）。
                // 再生データは乱数を引かず組む（BuildSqueezeRundown は純関数）。
                Timeline.Playback.PlaybackPlay? squeezeRundownPlay = null;
                var squeezeEndsHalf = false;
                if (pitchRes.SqueezeRunnerCaughtAtThird && bases.Third is { } rundownRunner
                    && missThisPitch != true   // 盗塁の球が後逸になったら捕手は送球できない＝挟殺も起きない（#2998 C）
                    && PitchPlayRules.SqueezeRundownAllowed(PitchFacts()))   // 同じ球の盗塁死が3アウト目なら挟殺は起きない（issue #2954）
                {
                    bases.Third = null;
                    outs++;
                    defense.RecordRunnerOut(currentPitcher); // スクイズ挟殺も投球回に数える
                    LogRunnerOut(rundownRunner, RunnerOutKind.SqueezeRundown, session.PitchCount);
                    runnerPutOutThisPitch = true;
                    if (ctx.CaptureTimelines)
                    {
                        squeezeRundownPlay = Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(
                            Timeline.TimelineBuilder.BuildSqueezeRundown(
                                rundownRunner, defense.Catcher, waste: session.LastPitchKind == AtBat.PitchKind.Ball,
                                paBaserunning, ctx.Field, pitchRunnersBefore));
                    }
                    squeezeEndsHalf = outs >= 3;
                }
                lastPitchRunnerPutOut = runnerPutOutThisPitch || (stealStood && !stealRecSuccess && missThisPitch != true);

                // 1球ぶんの観測（設計書15 Phase D-1 のUI採用）: 投げ終えた球と、その時点の局面・対戦を控える。
                // 打席が確定する前に1球ずつ絵にするための供給口で、MatchProgression.AdvancePitch と対で使う。
                // 既に解決済みの値の写しだけ＝乱数を1回も追加消費しない（EmitPitchTrace と同じ位置・同じ流儀）。
                if (ctx.CapturePitches && session.PitchLog.Count > 0)
                {
                    var rec = session.PitchLog[session.PitchLog.Count - 1];
                    p.LastPitch = new Timeline.Playback.LivePitch
                    {
                        Pitch = Timeline.Playback.PitchTokenFactory.From(rec, ctx,
                            bases.First is not null, bases.Second is not null, bases.Third is not null,
                            fullCount, new Timeline.TimelineBuilder.RunnersOnBase(bases.First, bases.Second, bases.Third)),
                        EndsPlateAppearance = pitchRes.EndsPlateAppearance,
                        // 塁・アウトはこの球を投げ終えた時点の実状態（盗塁・盗塁死で打席途中に動く）。
                        Outs = outs,
                        BaseFirst = bases.First is not null,
                        BaseSecond = bases.Second is not null,
                        BaseThird = bases.Third is not null,
                        // 得点も同じく「この球を投げ終えた時点」（issue #628）。本盗の生還はこの球より前に
                        // 解決済みなのでここに乗る。暴投・捕逸はこの後に判定するので、そちらで with し直す。
                        AwayScore = p.Away.Runs,
                        HomeScore = p.Home.Runs,
                        PitchNumberInPa = session.PitchCount,
                        // この球の前に盗塁が解決していれば、その再生データを載せる（issue #485）。
                        // 打席途中の盗塁はこの1球観測が唯一の運び口（打球は Current.Play が運ぶ）。
                        StealPlay = stealPlay,
                        RunnersStarted = runnersStartedMask,
                        FullCountStarted = fullCount,
                        // スクイズ不成立で三塁走者が挟殺された再生データ（issue #1061）。
                        SqueezeRundownPlay = squeezeRundownPlay,
                    };
                }

                // 1球の観測レコードを完成させて流す（設計書17 §4.1）。打席解決層が埋めた意図・実着弾・打者判断へ、
                // 試合層しか知らない局面・状態・采配・RNG消費を足す。乱数は1回も追加消費しない。
                void EmitPitchTrace()
                {
                    if (traceSink is null) return;
                    var traces = session.PitchTraces;
                    if (traces.Count <= tracesBeforePitch) return; // 敬遠など1球も投げずに確定した打席
                    var rec = traces[traces.Count - 1] with
                    {
                        Inning = inning,
                        IsTop = isTop,
                        Outs = outs,
                        BatterId = TraceIdOf(batter),
                        PitcherId = TraceIdOf(currentPitcher),
                        PitchNoInGame = p.TotalPitches + session.PitchCount,
                        PressureIndex = pressureIdx,
                        Rattled = defense.PitcherRattled,
                        PitchingFatigue = (int)System.Math.Round(defense.FatiguePitches),
                        EffectiveVelocityCeilingKmh = pitcher.MaxVelocityKmh,
                        EffectiveControl = pitcher.Control,
                        FamiliarityPa = abCtx.FamiliarityPa,
                        Gear = gearOverride ?? defTactics.Gear,
                        Policy = tracePolicy ?? defTactics.Policy,
                        ChosenSign = battingOverride?.ToString() ?? paSignLabel,
                        SignCandidatesCsv = traceCandidates,
                        RngStreamId = rngStats?.LastForkStreamId ?? 0UL,
                        RngDrawsInPitch = (int)((rngStats?.Draws ?? 0) - drawsAtPitchStart),
                        Forced = forcedThisPa,
                    };
                    if (traceStealRunner is { } stealer)
                    {
                        // 盗塁（見えない能力・issue #2052）: 走った走者の盗塁と、スタートの出遅れ秒（純関数・乱数を使わない）。
                        rec.Inputs.Add("steal", stealer.Steal);
                        rec.Mids.Add("steal_start_delay_s", StealResolver.StartDelaySeconds(stealer, paBaserunning, traceStealStart));
                    }
                    if (session.IsComplete && session.Result.Play is { FielderRole: { } fieldedBy }
                        && defense.PlayerAtPosition(fieldedBy) is { } tracedFielder)
                        TraceFieldingBreakdown(rec, tracedFielder, ctx.Fielding);
                    traceSink.OnPitch(rec);
                }

                // 盗塁死・エンドランの憤死で3アウト目（issue #779）: 投げた球の観測（盗塁の再生データ込み）を
                // 載せてから半回を終える。打席は未決着＝この打者が次の回の先頭（カウントは0-0から）。
                // 旧実装は投球より前に半回を抜けていたため、UI へ1球も届かず、いきなり攻守交代していた。
                // 例外: 一塁が空いたままの四球の球（二塁走者の三盗死・issue #3064）は取り消されず残る＝打席は四球で決着する。
                // 四球は記録し、半回は3アウトで終わる（次の回は次の打者から）。下の通常経路が打順を進めて四球を確定させる。
                if (runnerOutEndsHalf && outs >= 3 && !pitchRes.EndsPlateAppearance) { stealEndedHalf = true; EmitPitchTrace(); break; }

                // 3アウト目になった挟殺（issue #1061）: 投げた球の観測（挟殺の再生データ込み）を載せてから半回を終える。
                // 打席は未決着＝この打者が次の回の先頭（盗塁死で3アウトになる場合と同じ扱い）。
                if (squeezeEndsHalf) { squeezeAbandoned = true; EmitPitchTrace(); break; }

                // 暴投・パスボール（design-14 P2-8, 設計書15 Phase D-3）: 走者ありの各投球のうち、実際に
                // キャッチャーへ到達/通過した球（Ball/CalledStrike/SwingingStrike。Foul/InPlayは打者が
                // 触れた球なので対象外）で、低確率のバッテリーミスにより全走者が1つ進塁する（三塁走者は生還）。
                // 実際に暴投・捕逸が起きるのは、そのうち捕手が捕り損ねうる着弾コースの球（低い/大きく外れた）
                // だけ＝ゾーン内の捕れる球では起きない（issue #525・下の CanBatteryMiss ゲート）。
                // 暴投=投手責/パスボール=捕手責は意味上分けるが、記録は合算1カウントに簡略化（design-14の割り切り）。
                // 既定0（WildPitchProb=PassedBallProb=0）では走者の有無・投球結果によらず分岐自体に入らずrng消費ゼロ。
                // ピッチアウトは捕手が立って構えた球＝後逸の対象にしない（issue #986）。
                // 第3ストライクで打席が終わる球（issue #1206）: 一塁が空いている／2アウトなら捕り損ねは振り逃げの判定
                // （下の DropThirdStrikeReach）が引き受ける＝ここで走者を進めると、同じ1球で全走者が2つ進んだり、
                // 3アウト目の三振の後に走者が生還したりする。暴投で進むのは打者がアウトのままの（一塁が埋まっていて
                // 2アウト未満の）三振だけ。乱数は従来どおり対象球ごとに引く（ゲートは Chance の後段）。
                SyncRunning();
                var batteryMissed = missThisPitch ?? RollBatteryMiss();
                if (batteryMissed)
                {
                    batteryMissEndedPa = pitchRes.EndsPlateAppearance;
                    // 進塁前の走者配置を控える（issue #487の絵はこの写しから組む。ApplyBatteryMiss は
                    // bases を直接書き換えるので、呼び出し後には「誰から誰へ動いたか」が取れない）。
                    var wpFirst = bases.First;
                    var wpSecond = bases.Second;
                    var wpScorer = bases.Third; // 暴投/捕逸で生還するのは三塁走者（issue #77 得点帰属）
                    var wpRuns = BaserunningModel.ApplyBatteryMiss(bases);
                    offense.Runs += wpRuns;
                    runsThisHalf += wpRuns;
                    if (wpRuns > 0 && wpScorer is not null)
                    {
                        offense.RecordRun(wpScorer);
                        ChargeRunnerScored(wpScorer); // 失点は責任投手へ
                    }
                    SyncRunning(BatteryMissKind(wpProb, pbProb, rng, inning, isTop, log.Count, session.PitchCount));
                    offense.WildPitchCount++;
                    // 再生データ（issue #487）: この球は暴投判定が投球後に走るため p.LastPitch を
                    // 既に構築済み（EmitPitchTrace 手前の CapturePitches ブロック）＝with で追加する。
                    // 乱数を追加消費しない（BuildBatteryMiss は純関数）。
                    if (ctx.CaptureTimelines && p.LastPitch is { } lpForBatteryMiss)
                        p.LastPitch = lpForBatteryMiss with
                        {
                            BatteryMissPlay = Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(
                                WithThrowScatter(Timeline.TimelineBuilder.BuildBatteryMiss(
                                    wpFirst, wpSecond, wpScorer, defense.CurrentPitcher, defense.Catcher, paBaserunning, ctx.Field,
                                    stealStood ? new Timeline.BatteryMissSteal(
                                        stealRecThird ? StealTarget.Third : StealTarget.Second, stealVerdict!.Value.RunnerSeconds,
                                        paBaserunning.PitcherQuickSeconds + stealQuickOffset, stealDoubleBreak,
                                        stealTrailer is null ? null : StealResolver.RunnerTimeSeconds(
                                            stealTrailer, paBaserunning, stealStartApplied ?? StartType.Normal, StealTarget.Second)) : null),
                                    System.Array.Empty<Match.Timeline.ThrowScatterAssigner.JudgedThrow>(), defense, ctx, rng, (ulong)log.Count * 16 + 2)!),
                        };
                }

                // 後逸で動いた塁も揃える（LivePitch は後逸の前に組んである・issue #2421）。
                if (batteryMissed && ctx.CapturePitches && p.LastPitch is { } lpBases)
                    p.LastPitch = lpBases with
                    {
                        BaseFirst = bases.First is not null, BaseSecond = bases.Second is not null, BaseThird = bases.Third is not null,
                    };

                // 得点を「この球を投げ終えた時点」へ揃え直す（issue #628）。LivePitch を組んだ後にも
                // その球ぶんの得点が入りうる（いまは暴投・捕逸での生還）ので、投球ごとの処理を
                // すべて終えたここで一度だけ上書きする＝発生源が増えても取りこぼさない。
                // 観測（CapturePitches）の担当なので CaptureTimelines のオン/オフとは無関係。乱数不使用。
                if (ctx.CapturePitches && p.LastPitch is { } lpScore
                    && (lpScore.AwayScore != p.Away.Runs || lpScore.HomeScore != p.Home.Runs))
                    p.LastPitch = lpScore with { AwayScore = p.Away.Runs, HomeScore = p.Home.Runs };

                // この1球ぶんの観測を流す（暴投判定まで含めて「この球の窓」の乱数消費に数える）。
                EmitPitchTrace();

                // サヨナラは打席の途中でも成立する（issue #642）。本盗・重盗・暴投/捕逸で勝ち越した球で
                // 試合は終わる＝この打席は未決着のまま打ち切る（3アウト目の盗塁死と同じ扱い）。
                // 旧実装は打席の決着後にしか判定せず、勝ち越した後も同じ打席で得点が積み増せた。
                // 打席が同じ球で決着した場合（四球と同時の暴投等）は打席を確定させる＝下の通常経路へ。
                if (truncate && walkoff is not null && walkoff() && !session.IsComplete)
                {
                    walkoffMidPa = true;
                    break;
                }
            }
            if (walkoffMidPa)
            {
                defense.AddPitchesWithFatigue(session.PitchCount - p.PaPitchesCommitted, PaFatiguePitches());
                defense.RecordUnresolvedPitches(currentPitcher, session.PitchCount - p.PaPitchesCommitted);
                RecordUnresolved();
                p.TotalPitches += session.PitchCount;
                p.CurrentBases = bases;
                p.CurrentOuts = outs;
                p.CurrentIsTop = isTop;
                offense.RecordInningRuns(runsThisHalf);
                yield break;
            }
            if (squeezeAbandoned || stealEndedHalf)
            {
                // 打席は未決着でも投げた球は投手の球数に数える（issue #779。サヨナラ打ち切りと同じ扱い）。
                defense.AddPitchesWithFatigue(session.PitchCount - p.PaPitchesCommitted, PaFatiguePitches());
                defense.RecordUnresolvedPitches(currentPitcher, session.PitchCount - p.PaPitchesCommitted);
                RecordUnresolved();
                p.TotalPitches += session.PitchCount;
                // 局面スナップショットも3アウトで締める（issue #1050）。打席未決着で半回を抜けるこの経路は Pa() を
                // 通らないため、更新しないと次の半回の最初の打席が決着するまで「前の半回の途中」のまま残り、
                // 交代パネル（SubstitutionOptions/IsOnOffense）が攻守を逆に判定していた。観測のみ・乱数非消費。
                p.CurrentBases = bases;
                p.CurrentOuts = outs;
                p.CurrentIsTop = isTop;
                continue;
            }

            // 打順消費（設計書15 Phase D-2e・旧Q13）: 打席が実際に確定した時のみ1回だけ進める。三塁走者/一塁
            // 走者の挟殺・盗塁死で3アウト目になり打席未決着のまま終わる場合は上のcontinueで抜けるため
            // ここへ来ない＝中断された打者自身が次イニング先頭になる（次打席は新規AtBatSessionなのでカウントは
            // 自動的に0-0からリセットされる）。旧実装はこの呼び出しをAtBatSession開始前（投球ループへ入る前）に
            // 無条件で行っていたため、3アウト目中断時に「次の打者」が誤って次イニング先頭になっていた
            // （バント/スクイズが決着する打席では、決着後の分岐内でも二重にNextBatter()を呼んでおり、
            // 打者を1人分余計に飛ばしていた。ここへ一本化したことで両方解消）。
            offense.NextBatter();
            var res = session.Result;
            // ゴロゴー（issue #3521）: この打席の打球に効かせ、次の打席へは持ち越さない。
            var contactPlay = offense.ContactPlay && ContactPlayRules.IsAvailable(bases.Third is not null, outs);
            offense.SetContactPlay(false);
            offense.SetPitchSit(PitchSit.None);   // 狙い球（issue #3683）も次の打席へ持ち越さない
            SyncRunning();
            // FieldingError は野手が捕りにいく打球でだけ効く＝失策が起きなかった打席（三振・四球・外野へ抜けた安打・本塁打等）
            // なら次の打席へ予約を持ち越す（デバッグ経路専用）。
            if (force == Debugging.ForcedOutcome.FieldingError && res.Play?.Result != Match.Fielding.BattedBallResult.Error)
                p.ForceNext(force);
            // TunnelError も同じ作法（トンネルにならなかった打席なら次へ持ち越す・issue #2285 の撮影用）
            if (force == Debugging.ForcedOutcome.TunnelError && res.Play?.ErrorKind != Match.Fielding.FieldingErrorKind.Tunnel)
                p.ForceNext(force);
            // 外野手のファンブルも同じ作法（issue #2393 の撮影用）
            if (force is Debugging.ForcedOutcome.OutfieldFumble or Debugging.ForcedOutcome.LongOutfieldFumble
                && res.Play?.ErrorKind != Match.Fielding.FieldingErrorKind.Fumble)
                p.ForceNext(force);
            // 内野手の弾き（拾い直してアウト・一塁手の捕球ミス）も同じ作法（issue #2594 の撮影用）
            if (force == Debugging.ForcedOutcome.InfieldFumbleRecoveredOut
                && !(res.Play?.Result == Match.Fielding.BattedBallResult.Out && res.Play.RecoveredCatchScatterM is not null && !res.Play.UnassistedPutout))
                p.ForceNext(force);
            defense.AddPitchesWithFatigue(res.Pitches - p.PaPitchesCommitted, PaFatiguePitches());
            p.TotalPitches += res.Pitches;

            // 死球（設計書03 §3.5）: 当たり所によっては骨折・打撲。
            if (res.Result == PlateAppearanceResult.HitByPitch)
            {
                Hurt(batter, Debugging.ForcedOutcomes.InjuryOf(force) is { } forcedInjury
                    ? new MatchInjuryEvent(inning, isTop, InjuryScene.HitByPitch, offense.Name, batter.Name, batter.SourceId,
                        batter.UniformNumber, forcedInjury, isTop)
                    : MatchInjuryModel.Roll(
                    InjuryScene.HitByPitch, ctx.MatchInjury.HitByPitchProb, batter, offense.Name, isTop,
                    inning, isTop, log.Count, rng, ctx.MatchInjury, ctx.Skills, ctx.InjuryCatalog));
            }

            // 投球過多（設計書03 §3.5）: スタミナ目安を大きく超えて投げ続けた投手の肩肘。
            if (defense.FatiguePitches
                > defense.EffectiveBaseStamina(currentPitcher) + ctx.MatchInjury.OveruseOverPitches)
            {
                Hurt(currentPitcher, MatchInjuryModel.Roll(
                    InjuryScene.Overuse, ctx.MatchInjury.OveruseProb, currentPitcher, defense.Name, !isTop,
                    inning, isTop, log.Count, rng, ctx.MatchInjury, ctx.Skills, ctx.InjuryCatalog));
            }

            // バント決着（設計書15 Phase D-2b）: セッションがバント経路で確定した場合、塁の付け替えは
            // BaserunningModel.ApplyBunt（押し出し込み・封殺された走者は外す）に一本化している。
            // 満塁なら押し出された三塁走者が生還する（3アウト目が封殺・打者アウトなら得点は認めない）。
            // 2アウトからの小フライは、捕った時点で3アウト＝一塁走者を刺すプレーは無い（送球も2回目の宣告も出さない・issue #3533）。
            if (outs >= 2 && res.BuntOutcome == BuntResult.PopOutDoubledOff) res = res with { BuntOutcome = BuntResult.PopOut };
            if (outs >= 2 && res.Squeeze is { Bunt: BuntResult.PopOutDoubledOff } popped) res = res with { Squeeze = popped with { Bunt = BuntResult.PopOut } };
            if (res.BuntOutcome is { } buntOutcome)
            {
                if (buntOutcome is BuntResult.ForceOutAtSecond or BuntResult.ForceOutAtThird or BuntResult.ForceOutAtHome)
                    offense.RecordBuntForceOut();
                if (buntOutcome == BuntResult.InfieldHit) offense.RecordBuntInfieldHit();
                var buntOuts = buntOutcome switch
                {
                    BuntResult.PopOutDoubledOff => 2, // 小フライ＋一塁走者併殺（design-09「小フライ併殺」）
                    BuntResult.PopOut or BuntResult.SacrificeSuccess
                        or BuntResult.ForceOutAtSecond or BuntResult.ForceOutAtThird or BuntResult.ForceOutAtHome => 1,
                    _ => 0,
                };
                buntOuts = Math.Min(buntOuts, 3 - outs);   // 2アウトからの併殺でも3アウト目まで（issue #1206）
                // タイムライン用に進塁前の走者を控える（ApplyBunt は bases を直接書き換えるため、
                // 呼び出し後には「誰が動いたか」が取れない。issue #490）。
                var buntPreFirst = bases.First;
                var buntPreSecond = bases.Second;
                var buntPreThird = bases.Third;
                // 封殺の送球が抜けた（issue #2327 A4）: 全員生きて1つずつ余分に進む。生還は最大2人（二塁・三塁走者）。
                var buntWild = buntOutcome.IsWildForce();
                Player? buntScorer = null;
                bool buntAdvanced;
                IReadOnlyList<Player> buntWildScorers = System.Array.Empty<Player>();
                if (buntWild)
                {
                    buntWildScorers = BaserunningModel.ApplyBuntWildForce(bases, batter);
                    buntAdvanced = true;
                }
                else (buntScorer, buntAdvanced) = BaserunningModel.ApplyBunt(bases, batter, buntOutcome);
                // 誰も進まなかった打者アウトは犠打ではない（三塁走者だけ・二三塁など）。
                // 前の走者を刺しにいった送球の失策で全員が生きたときも犠打（公認野球規則 9.08(b)・issue #2327 A4）。
                // 2アウトからの凡打は犠打にしない＝打数に入る（公認野球規則 9.08(a)・issue #2512）。
                // 前の走者を刺しにいって全員セーフ（野選）も犠打（issue #2614）。安打にも被安打にもしない。
                var buntForceFailed = buntOutcome == BuntResult.InfieldHit && res.BuntFielding is { ForceAttemptBase: > 0 };
                var isSacBunt = (buntOutcome == BuntResult.SacrificeSuccess || buntWild || buntForceFailed) && buntAdvanced && outs < 2;
                offense.RecordSacrificeBunt(isSacBunt);
                var buntRuns = 0;
                if (buntScorer is not null)
                {
                    if (outs + buntOuts < 3) buntRuns = 1;
                    else BaserunningModel.HoldAtThird(bases, buntScorer); // 3アウト目が封殺・打者アウト＝生還は認めない
                }
                else
                {
                    buntRuns = buntWildScorers.Count; // 抜けた送球ではアウトが増えない
                    // サヨナラの打ち切り（issue #2360・規則 5.08(b)）: 抜けた送球で2人還っても、勝ち越しの走者が本塁に達した時点で
                    // 試合終了＝それより後の走者の得点は認めない。走者は前から順に還る（ApplyBuntWildForce は三塁走者が先）。
                    if (truncate && RunsNeeded() is { } needRuns)
                    {
                        var walkoffNeed = Math.Max(0, needRuns);
                        if (buntRuns > walkoffNeed)
                        {
                            buntRuns = walkoffNeed;
                            buntWildScorers = buntWildScorers.Take(walkoffNeed).ToArray();
                        }
                    }
                }
                // 押し出しの得点（スクイズと同じ帰属: 得点・自責・引き継ぎ走者は責任投手へ）。
                var buntUnearned = buntRuns;   // 自責点は台帳が足す
                var buntScorers = buntRuns == 0 ? System.Array.Empty<Player>()
                    : buntScorer is not null ? new[] { buntScorer } : buntWildScorers.ToArray();
                InheritOnForce(buntPreFirst, buntPreSecond, buntPreThird, buntScorers);
                var buntOwnRuns = buntRuns;
                if (buntRuns > 0)
                {
                    offense.Runs += buntRuns;
                    runsThisHalf += buntRuns;
                    foreach (var scorer in buntScorers)
                    {
                        offense.RecordRun(scorer);
                        if (!ResponsibleFor(scorer).Equals(currentPitcher))
                        {
                            defense.ChargeRuns(ResponsibleFor(scorer), 1, 1);
                            buntOwnRuns--;
                            buntUnearned--;
                        }
                    }
                }
                // バント打球のタイムライン（issue #490）: 判定（BuntResolver）はそのまま、結果から逆算した絵。
                // CaptureTimelines のときだけ組む＝統計シム・裏試合はゼロコスト・乱数消費ゼロ（他Buildと同作法）。
                var buntTimeline = ctx.CaptureTimelines
                    ? Timeline.TimelineBuilder.BuildBunt(
                        batter, ballFielders, buntOutcome,
                        buntPreFirst, buntPreSecond, buntPreThird,
                        bases.First, bases.Second, bases.Third,
                        paBaserunning, ctx.Field,
                        batterSide: batter.Bats.EffectiveBats(currentPitcher.Throws),
                        fielding: res.BuntFielding, safetyBunt: res.BuntSafety, fieldingCoeff: paCtx.Fielding)
                    : null;
                buntTimeline = WithThrowScatter(buntTimeline,
                    res.BuntThrowScatter is { } buntThrow
                        ? new[] { new Match.Timeline.ThrowScatterAssigner.JudgedThrow(BuntThrowBase(buntOutcome, res.BuntFielding), buntThrow) }
                        : System.Array.Empty<Match.Timeline.ThrowScatterAssigner.JudgedThrow>(),
                    defense, ctx, rng, (ulong)log.Count * 16 + 5);
                // 抜けた封殺の送球の絵（issue #2327 A4）: 受け手が捕り損ねて後ろへ抜ける区間と「エラー」。表示専用・乱数不使用。
                if (buntWild && buntTimeline is not null)
                    buntTimeline = Match.Timeline.TimelineBuilder.AppendWildBuntForce(
                        buntTimeline, ctx.Field, buntOutcome, res.BuntThrowScatter);
                var buntErrorRole = buntWild && res.BuntFielding is { } wildFielding ? wildFielding.Fielder : default;
                ledger.Apply(BuntEvent(res.Result), batter, 1, bases, buntScorers, ResponsibleFor, BatterOuts(bases, batter));
                FinishPlateAppearance(offense, defense, currentPitcher, batter,
                    res.Result, buntRuns, buntOuts, res.Pitches, inning, isTop, log, ctx, midPaCommitted: p.PaPitchesCommitted,
                    pitcherRuns: buntOwnRuns, unearnedRuns: buntUnearned,
                    timeline: buntTimeline,
                    outsBefore: outs,
                    baseFirstBefore: buntPreFirst is not null, baseSecondBefore: buntPreSecond is not null, baseThirdBefore: buntPreThird is not null,
                    baseFirstAfter: bases.First is not null, baseSecondAfter: bases.Second is not null, baseThirdAfter: bases.Third is not null,
                    batterOrder: batterOrder, pitchLog: res.PitchLog,
                    errorFielder: buntWild ? defense.PlayerAtPosition(buntErrorRole) : null, errorRole: buntErrorRole,
                    errorKind: buntWild ? Match.Fielding.FieldingErrorKind.Throw : null,
                    rbi: buntWild ? 0 : null,
                    isSacBunt: isSacBunt, changes: paChanges, strikeoutOwner: strikeoutOwner);
                outs += buntOuts;
                if (walkoff?.Invoke() == true)
                {
                    offense.RecordInningRuns(runsThisHalf);
                    yield return Pa();
                    yield break;
                }
                SettleAilments(p, offense, defense, ctx, rng, inning, isTop, outs, bases, batter, currentPitcher, res, force);
                RelieveAfterPa();   // 試合が終わった後には継投判断をしない（issue #1206）
                yield return Pa();
                continue;
            }

            // スクイズ決着（設計書15 Phase D-2c）: セッションがスクイズ経路で確定した場合。ここに来るのは
            // SacrificeSuccess/InfieldHit/ForceOutAtSecond/ForceOutAtThird/PopOut のみ（ウエストを読まれた場合、
            // または送りバント自体が Foul/MissedBunt で不成立だった場合はいずれも三塁走者が挟殺されるだけで
            // 打席は終わらず、AtBatSession が PitchResolution.SqueezeRunnerCaughtAtThird で通知して打席続行
            // させる＝上のインラインブロックで処理済み）。ボールが実際にプレーされたケース（Sacrifice/
            // InfieldHit/ForceOutAtSecond/ForceOutAtThird）だけ、三塁走者は sq.RunnerOut で生還/本塁封殺の
            // どちらかに決着する（issue bunt-no-take-on-ball-pitches の④＝design-02 §4.4「三塁走者スタート」の実装）。
            if (res.Squeeze is { } sq)
            {
                var sqScorer = bases.Third; // スクイズで生還するのは三塁走者（issue #77 得点帰属。null化の前に捕捉）
                // 本塁へ投げた処理（ForceOutAtHome）は三塁走者のアウト＝RunnerOut で数える（二重に数えない。issue #1258）。
                var sqOuts = (sq.BatterOut ? 1 : 0)
                    + (sq.Bunt is BuntResult.ForceOutAtSecond or BuntResult.ForceOutAtThird ? 1 : 0)
                    + (sq.Bunt == BuntResult.PopOutDoubledOff ? 1 : 0) // 一塁走者の併殺（design-09「小フライ併殺」）
                    + (sq.RunnerOut ? 1 : 0);
                sqOuts = Math.Min(sqOuts, 3 - outs);   // 2アウトからでも3アウト目まで（issue #1206）
                // 3アウト目が打者アウト・封殺なら三塁走者の生還は認めない（規則5.08(a)。バントの押し出しと同じ扱い）。
                var sqRuns = outs + sqOuts < 3 ? sq.Runs : 0;
                // タイムライン用に進塁前の走者を控える（issue #490。バントと同じ理由）。
                var sqPreFirst = bases.First;
                var sqPreSecond = bases.Second;
                var sqPreThird = bases.Third;
                if (sq.Bunt is BuntResult.SacrificeSuccess or BuntResult.InfieldHit
                    or BuntResult.ForceOutAtSecond or BuntResult.ForceOutAtThird
                    or BuntResult.ForceOutAtHome or BuntResult.FieldersChoice)
                {
                    offense.RecordSqueezeBallInPlay(sq.RunnerOut); // 実測用（issue bunt-no-take-on-ball-pitches）
                    bases.Third = null; // 三塁走者は生還（sq.Runs=1）または本塁で封殺（sq.RunnerOut）＝いずれも退場
                    // 三塁走者は上で本塁の裁定が済んでいる（bases.Third=null）＝押し出しは一・二塁だけを見る。
                    BaserunningModel.ApplyBunt(bases, batter, sq.Bunt);
                }
                // 小フライ併殺（PopOutDoubledOff）: 三塁走者は動かず（小フライは走者釘付け）、一塁走者だけ退場。
                else if (sq.Bunt == BuntResult.PopOutDoubledOff)
                {
                    bases.First = null;
                }
                // 小フライ（PopOut）は走者（三塁含め）釘付けのまま。

                if (sqRuns == 0 && sq.Runs > 0 && sqScorer is not null) BaserunningModel.HoldAtThird(bases, sqScorer);   // 得点にならない＝三塁走者は本塁に届いていない
                offense.Runs += sqRuns;
                runsThisHalf += sqRuns;
                var sqUnearnedRuns = sqRuns;   // 自責点は台帳が足す
                var sqScorers = sqRuns > 0 && sqScorer is not null ? new[] { sqScorer } : System.Array.Empty<Player>();
                InheritOnForce(sqPreFirst, sqPreSecond, sqPreThird, sqScorers);
                if (sqRuns > 0 && sqScorer is not null) offense.RecordRun(sqScorer);
                // 生還する三塁走者が引き継ぎ走者なら失点は責任投手へ（今の投手の行には積まない）。
                var sqOwnRuns = sqRuns;
                if (sqRuns > 0 && sqScorer is not null && !ResponsibleFor(sqScorer).Equals(currentPitcher))
                {
                    defense.ChargeRuns(ResponsibleFor(sqScorer), sqRuns, sqUnearnedRuns);
                    sqOwnRuns = 0;
                    sqUnearnedRuns = 0;
                }
                // スクイズのタイムライン（issue #490）: バントと同じビルダーを使い回す（三塁走者の生還は
                // pre/post の突き合わせで自然に描かれる）。
                var sqTimeline = ctx.CaptureTimelines
                    ? Timeline.TimelineBuilder.BuildBunt(
                        batter, ballFielders, sq.Bunt,
                        sqPreFirst, sqPreSecond, sqPreThird,
                        bases.First, bases.Second, bases.Third,
                        paBaserunning, ctx.Field, isSqueeze: true,
                        batterSide: batter.Bats.EffectiveBats(currentPitcher.Throws),
                        fielding: sq.BuntFielding, homeThrow: sq.ThrewHome, fieldingCoeff: paCtx.Fielding)
                    : null;
                sqTimeline = WithThrowScatter(sqTimeline,
                    sq.BuntThrowScatter is { } sqThrow
                        ? new[] { new Match.Timeline.ThrowScatterAssigner.JudgedThrow(sq.ThrewHome ? 4 : BuntThrowBase(sq.Bunt, sq.BuntFielding), sqThrow) }
                        : System.Array.Empty<Match.Timeline.ThrowScatterAssigner.JudgedThrow>(),
                    defense, ctx, rng, (ulong)log.Count * 16 + 4);
                ledger.Apply(BuntEvent(res.Result), batter, 1, bases, sqScorers, ResponsibleFor, BatterOuts(bases, batter));
                FinishPlateAppearance(offense, defense, currentPitcher, batter,
                    res.Result, sqRuns, sqOuts, res.Pitches, inning, isTop, log, ctx, midPaCommitted: p.PaPitchesCommitted,
                    pitcherRuns: sqOwnRuns,
                    timeline: sqTimeline,
                    outsBefore: outs,
                    baseFirstBefore: sqPreFirst is not null, baseSecondBefore: sqPreSecond is not null, baseThirdBefore: sqPreThird is not null,
                    baseFirstAfter: bases.First is not null, baseSecondAfter: bases.Second is not null, baseThirdAfter: bases.Third is not null,
                    batterOrder: batterOrder, pitchLog: res.PitchLog, unearnedRuns: sqUnearnedRuns,
                    isSacBunt: IsSqueezeSacrifice(sq.Bunt, sqRuns, outs), changes: paChanges, strikeoutOwner: strikeoutOwner);
                outs += sqOuts;
                if (walkoff?.Invoke() == true)
                {
                    offense.RecordInningRuns(runsThisHalf);
                    yield return Pa();
                    yield break;
                }
                SettleAilments(p, offense, defense, ctx, rng, inning, isTop, outs, bases, batter, currentPitcher, res, force);
                RelieveAfterPa();   // 試合が終わった後には継投判断をしない（issue #1206）
                yield return Pa();
                continue;
            }

            // 打席前の塁状況を観測（塁ダイヤ／静止走者トークン用。追加記録のみ・判定不変, #3/#4）。
            var preFirst = bases.First is not null;
            var preSecond = bases.Second is not null;
            var preThird = bases.Third is not null;

            // インフィールドフライ（issue #3531）: 走者とアウト数を見て宣告する。落ちても打者はアウト＝下の走塁は動かさない。
            res = InfieldFlyRule.Apply(res, preFirst, preSecond, outs, ctx.Fielding);

            // エンドランの空振り（憤死の危機。設計書09 §1）は投球ループ内（毎球）で判定・解決済み
            // （上のブロック）。旧実装は「打席を終わらせた最後の球だけ」を特別扱いしてここで
            // extraOutsFromSign へ積んでいたが、途中の空振りにも同じリスクを持たせたため
            // 一般の outs++（RecordRunnerOut）へ統合し、ここでの二重判定は廃止した。

            // 本塁クロスプレー（バックホーム憤死, 設計書12 §3, F2）: この打球の外野処理点・肩から
            // 送り判定＋時間の勝負で本塁生還を解く。幾何が無ければ null＝従来の確率テーブルへフォールバック。
            HomePlayContext? homePlay = null;
            if (res.Play is { FielderThrowSpeedMps: { } arm } fp)
            {
                // 送球の起点は「回収点」（安打では着地後の転がりの終端＝Issue #24）。転がりを解かない
                // 経路は null＝着地点フォールバックなので従来と一致する（Issue #315）。
                // こぼれ球を拾い直せずに確定した捕球ミス（issue #816）は、こぼれた瞬間（FieldedAtSeconds）
                // でなく拾い直しを終えた時刻（CatchErrorReadyAtSeconds）をクロックの起点にする。ここを直さないと
                // 「弾いた直後にどこへでも送球できる」という誤った前提になり、塁上の走者がこぼれ球を見て
                // 次塁を狙う判断（下の TryHome）が常に守備有利に出てしまう（本 issue の主眼）。
                // 中継に入る野手（issue #2359・#2360）。絵の陣形と同じ表・同じ処理点で引く＝中継の悪送球の失策と、
                // 中継する送球の逸れ（精度）を、絵で中継に入った野手に揃える。本塁へ送球がある打席は必ず走者がいる。
                var relayRole = (ctx.Formations ?? Timeline.FormationTable.Default)
                    .CutoffRoleAt(fp.FieldedX ?? fp.LandingX, fp.FieldedZ ?? fp.LandingZ, runnersOn: true);
                var relayThrowAccuracy = relayRole is { } rr && defense.PlayerAtPosition(rr) is { } relayMan
                    ? relayMan.ToFielder(ctx.Baserunning.AbilityEffect).ThrowAccuracy : 50;
                var homePlaySituation = new HomePlaySituation(
                    new Vector3D(fp.FieldedX ?? fp.LandingX, 0, fp.FieldedZ ?? fp.LandingZ),
                    fp.CatchErrorReadyAtSeconds ?? ((fp.FieldedAtSeconds ?? fp.HangTimeSeconds) + (fp.FlyDropRecoverSeconds ?? 0.0)),
                    arm,
                    fp.FielderFielding,
                    // バックホーム悪送球（2026-08-30）: 処理野手のThrowAccuracy。下の errorThrowAccuracy
                    // （失策連鎖用）と同じ取り方＝未処理球では既定50。
                    fp.FielderThrowAccuracy,
                    RelayThrowAccuracy: relayThrowAccuracy);
                // aggression は中立固定（校風/ティア/采配の三層写像は残Q10）。
                // 守備の内野深さ（G1）＝ゴロ凡打の三塁走者判定へ「前進で刺す/後退で献上」を反映。
                // ThrowArriveSeconds（一塁送球到達時刻）はゴロ凡打の進塁打（Issue #318）分岐Cの転送起点。
                // BatterToFirstSeconds（打者走者の一塁到達）は併殺の転送レース（Issue #369）の二段目。
                // 併殺ピボットの中継球速（issue⑦: 従来 RelayThrowSpeedMps 固定で二塁手/遊撃手の地肩が
                // 併殺成立率に無効だった）。二塁カバーへ実際に入るのは「処理した側と逆の中堅手」
                // （FormationTable の全ゾーンでこの対応＝遊撃手/三塁手が処理→二塁手がカバー、それ以外
                // （二塁手/一塁手/投手/捕手）が処理→遊撃手がカバー）。判定層はゾーン表を持たないので、
                // 処理役から同じ対応を導く（DefensiveFormation.BuildGenericRules と等価）。
                var dpPivotRole = Match.Timeline.DoublePlayPivots.For(fp.FielderRole);
                var dpPivotArm = defense.PlayerAtPosition(dpPivotRole)?.ToFielder(ctx.Baserunning.AbilityEffect).ThrowSpeedMps;
                // 併殺の転送の送球精度（issue #2360）: 逸れと悪送球はピボットに入った野手の精度で引く（以前は50の直書き）。
                var dpPivotAccuracy = defense.PlayerAtPosition(dpPivotRole)?.ToFielder(ctx.Baserunning.AbilityEffect).ThrowAccuracy;
                // 併殺の転送の握り替え（issue #2616）: これもピボットに入った野手の値（処理野手の値ではない）。
                var dpPivotTransfer = defense.PlayerAtPosition(dpPivotRole)?.ToFielder(ctx.Baserunning.AbilityEffect).Transfer;
                // 自己フォース（Q31）の一段目は処理野手自身が対象塁へ走り込む動き（issue #1273）。送球（肩）でなく
                // 処理した本人の脚（SprintSpeedMps）＝その野手の Speed 由来。null＝単体テスト等で未配線のときは
                // BaserunningCoefficients.SelfForceFielderSprintSpeedMps（league average）へフォールバックする。
                var selfForceSprintSpeedMps = fp.FielderRole is { } processingRole
                    ? defense.PlayerAtPosition(processingRole)?.ToFielder(ctx.Baserunning.AbilityEffect).SprintSpeedMps
                    : null;
                homePlay = new HomePlayContext(
                    ctx.Field, homePlaySituation, ctx.Tactics, 0.5, ballTactics.Infield, fp.IsFly,
                    fp.ThrowArriveSeconds, fp.BatterToFirstSeconds, dpPivotArm,
                    FielderRole: fp.FielderRole,
                    // 拾い直せず確定した捕球ミス（issue #903）: 二塁走者が三塁を狙うかを時間勝負で決める合図。
                    UnrecoveredCatchError: fp.CatchErrorReadyAtSeconds is not null,
                    // フライの読み（issue #1130）: フェアの飛球・ライナー（空中で捕る／落ちる）だけ。落下点（捕球点）・
                    // 落ちる（捕られる）時刻・捕球の余裕。ファウルフライは塁上の走者が離れない＝読まない。
                    // 内野に落ちて内野手が拾った打球（issue #3696）も、落ちるまでは捕られるかもしれない＝塁に付いて待つ。
                    FlyRead: (fp.IsFly || fp.DroppedInInfield) && fp is { FoulFly: false, CatchMarginSeconds: { } catchMargin }
                        ? new FlyReadSituation(new Vector3D(fp.LandingX, 0, fp.LandingZ), fp.HangTimeSeconds, catchMargin, fp.DroppedInInfield)
                        : null,
                    SelfForceSprintSpeedMps: selfForceSprintSpeedMps,
                    // 中継に入る野手（issue #2359）。絵の陣形と同じ表・同じ処理点で引く＝中継の悪送球の失策が、
                    // 絵で中継に入った野手に付く。本塁へ送球がある打席は必ず走者がいる（runnersOn: true）。
                    RelayRole: relayRole,
                    DoublePlayPivotThrowAccuracy: dpPivotAccuracy,
                    RunEndsGame: RunFromThirdEndsGame(),
                    DoublePlayPivotTransfer: dpPivotTransfer,
                    // 塁へ走りながら捕ったら、その勢いのまま踏みに行く（絵の AppendSelfForceDoublePlayThrows も同じ値を読む）。
                    FielderRunVelocity: fp.RunVelocityAfterCatch);
            }

            // 打席前の走者（野選の責任投手・打点に使う）。この後 ApplyDetailed が bases を書き換えるため先に控える。
            var preFirstPlayer = bases.First;
            var preSecondPlayer = bases.Second;
            var preThirdPlayer = bases.Third;
            // 三塁走者が読んだ内野の深さ（得点が入る前の状況で決める。判定の R3Depth と同じ・issue #3520）
            var infieldRead = RunFromThirdEndsGame() ? DefenseDepth.In : ballTactics.Infield;
            var outsBefore = outs;
            // 本塁クロスプレーの受傷候補（設計書03 §3.5）。刺された走者を個別に特定する経路が無いため、
            // 本塁を狙う可能性が最も高い先行走者を候補にする（観測用の近似。判定には一切使わない）。
            var leadRunnerBefore = bases.Third ?? bases.Second ?? bases.First;

            // 走塁詳細（走者の動き）はタイムライン捕捉時のみ収集（判定・乱数順は同一）。
            // 内野ゴロの送球エラーは、守備が選んだ送球に当てる（issue #3568）。エラーが無ければどこへ投げたかを、塁の写しと
            // 枝分かれした乱数で先に解く（本流の乱数も塁も動かさない）。以前はどんな場面でも一塁への悪送球になっていた。
            if (homePlay is { } errorHome && InfieldErrorThrow.Applies(res, preFirst || preSecond || preThird, outs))
            {
                var trial = BaserunningModel.ApplyDetailed(
                    new BaseState { First = bases.First, Second = bases.Second, Third = bases.Third },
                    PlateAppearanceResult.InPlayOut, batter, outs, paBaserunning, rng.Fork(ThrowChoiceStreamId(inning, isTop, log.Count)),
                    collectMoves: true, errorHome, r1Start, errorKind: null, r1StealBreak: r1StealBreak, r2StealBreak: r2StealBreak,
                    r3StealBreak: r3StealBreak, r2Contact: r2Contact, r3Contact: contactPlay);
                var choice = InfieldErrorThrow.ChoiceOf(trial.Moves, trial.BatterSafeOnFc);
                (res, var relayWild) = InfieldErrorThrow.Retarget(res, choice, errorHome, paBaserunning, ctx.Fielding, ballFielders,
                    bases.First is { } forced
                        ? HomePlayResolver.RunnerTimeSeconds(forced, 1, 2, ctx.Field, paBaserunning, paBaserunning.DoublePlayR1StartDelaySeconds) : null);
                if (relayWild) homePlay = errorHome with { SelfForceRelayWild = true };
            }
            // 失策連鎖（design-14 P1-6b）の送球精度連動用: 失策を犯した野手の ThrowAccuracy（未処理球では既定50）。
            var errorThrowAccuracy = res.Play?.FielderThrowAccuracy ?? 50;
            // 失策種別（issue #629）: 連鎖は悪送球にだけ乗る。強制結果（設計書17 §6.1）は物理層を
            // 1回も回さない＝res.Play ごと無く種別も取れないので、注入で連鎖を再現できるよう悪送球とみなす
            // （実試合の失策は必ず FieldingResolver 由来の Play を持つので、この既定へは落ちない）。
            var errorKind = res.Play?.ErrorKind
                ?? (res.Result == PlateAppearanceResult.ReachedOnError ? Match.Fielding.FieldingErrorKind.Throw : null);
            // collectMoves は常に true（GameEngine は自校の詳細試合専用＝裏試合は通らない, RNG中立）。
            // 得点帰属（issue #77）に本塁到達 RunnerMove を使うため、観戦しない試合でも moves を収集する。
            // 走塁係数は paBaserunning（設計書17 §6.1, F4）。非強制時は ctx.Baserunning と同一参照＝従来と不変。
            // 外野手が安打を弾いた球（issue #3527）: 弾かなかった場合を同じ乱数で解き直して比べるので、引いた乱数を控えておく。
            var fumble = homePlay is not null && res.Play is { ErrorKind: Match.Fielding.FieldingErrorKind.Fumble, UnfumbledResult: not null } ? res.Play : null;
            // 打った球で走っていた走者（自動スタート・エンドラン・盗塁）は、早く出た分だけ先の塁へ行きやすい（設計書12 §4.7.4）。
            var pitchStart = FullCountStart.WithSigns(fullCount, r1StealBreak || r1Start == StartType.Contact, r2StealBreak || r2Contact, r3StealBreak,
                SkillModel.QuickDeliveryOffsetSeconds(currentPitcher.Skills, ctx.Skills));
            var tape = fumble is null ? null : new RandomTape(rng);
            var cleanBases = fumble is null ? null : new BaseState { First = bases.First, Second = bases.Second, Third = bases.Third };
            var (runs, extraOuts, baseOuts, batterSafeOnFc, errorExtraAdvanceOccurred, runnerMoves) = BaserunningModel.ApplyDetailed(
                bases, res.Result, batter, outs, paBaserunning, tape ?? rng, collectMoves: true,
                homePlay, r1Start, errorThrowAccuracy, errorKind, r1StealBreak, r2StealBreak, r3StealBreak,
                plainOut: res.CutOffAtPitchLimit || res.Play is { InfieldFlyDropped: true }, r2Contact: r2Contact, r3Contact: contactPlay, pitchStart: pitchStart);
            if (fumble is not null)
            {
                var clean = BaserunningModel.ApplyDetailed(
                    cleanBases!, OutfieldFumbleRule.CleanResult(fumble.UnfumbledResult!.Value), batter, outs, paBaserunning,
                    tape!.Replay(FumbleReplayStreamId(inning, isTop, log.Count)), collectMoves: true,
                    homePlay!.Value with { Situation = homePlay.Value.Situation with { BallFieldedAtSeconds = fumble.OutfieldFumbleAtSeconds!.Value } },
                    r1Start, errorThrowAccuracy, errorKind: null, r1StealBreak, r2StealBreak, r3StealBreak, r2Contact: r2Contact, r3Contact: contactPlay, pitchStart: pitchStart);
                // だれも余分に進んでいなければ失策ではない（規則 9.12）。印を外せば、失策数・自責点・「エラー」の表示がまとめて付かない。
                if (!OutfieldFumbleRule.CostABase(new[] { batter, preFirstPlayer, preSecondPlayer, preThirdPlayer }, bases, runnerMoves, cleanBases!, clean.Moves))
                    res = OutfieldFumbleRule.WithoutError(res);
            }
            // 外野ゴロ（issue #1130）: 落ちたフライの単打で、待った一塁走者が二塁で封殺された＝打者に安打は付かない
            // （フォースアウトが成立した打球は安打にしない・公認野球規則 9.05(b)）。記録上は野選の凡打として扱う。
            // 走塁の解決は済んでいる＝ここから下の数え方（打者アウトの有無・成績・記録）だけが変わる。
            // 走塁中の悪送球（issue #2327）: 送球が逸れて走者が進んだら、送球者に失策を1つずつ付ける（打者の記録は安打のまま＝判断事項①A）。
            // 記録は打席の締め（FinishPlateAppearance）でまとめて行う＝打席の記録と分析の記録にも同じ数が載る。
            var throwErrors = runnerMoves.Where(m => m.WildThrowBy is not null)
                .Select(m => m.WildThrowBy!.Value).ToArray();
            var outfieldForceOut = res.Result is PlateAppearanceResult.Single or PlateAppearanceResult.ReachedOnError && batterSafeOnFc;
            // 落球の外野ゴロ封殺（#3064）は失策でなく野選＝失策の記録・失策出塁の打点規則は読み替え後の値で見る。
            var reachedOnErrorRecord = res.Result == PlateAppearanceResult.ReachedOnError && !outfieldForceOut;
            var paResult = outfieldForceOut ? PlateAppearanceResult.InPlayOut : res.Result;
            var homeOuts = baseOuts.Home; // 本塁クロスプレー憤死（統計参考値）
            var thirdOuts = baseOuts.Third; // 単打の一塁→三塁レース憤死（Issue #89。統計参考値）
            // サヨナラの打ち切り（issue #642・公認野球規則 5.08(b)）: 最終回以降の裏は、勝ち越しの走者が
            // 本塁に達した時点で試合終了＝それより後の走者の得点は認めない。例外は本塁打だけ（全員の得点を
            // 認める）。本塁へは前の走者から順に還るとみなし、勝ち越しに要る人数だけを得点にする。
            // 得点帰属・打点・投手の失点はすべて下の countedScorers から数える＝スコアと個人成績を揃える。
            // 走塁の解決（乱数消費）は打ち切りの前に済んでいる＝決着後の数え方だけが変わる。
            // 絵（runnerMoves）は触らない＝勝ち越し後の走者が本塁へ向かう絵は残る（表示側は別途）。
            var runsNeeded = truncate ? RunsNeeded() : null;
            int? walkoffCap = runsNeeded is { } need && res.Result != PlateAppearanceResult.HomeRun
                ? Math.Max(0, need)
                : null;
            var countedScorers = ScorersCountedAtWalkoff(runnerMoves, walkoffCap);
            if (walkoffCap is { } cap && runs > cap) runs = cap;
            if (runsNeeded is { } needForHit)
                paResult = WalkoffHitResult(paResult, runnerMoves, needForHit);
            offense.Runs += runs;
            runsThisHalf += runs;

            if (res.Result == PlateAppearanceResult.Walk && walkOwner is not null) responsible[batter] = walkOwner;
            if (batterSafeOnFc)
                InheritOnForce(preFirstPlayer, preSecondPlayer, preThirdPlayer, countedScorers.Select(m => m.Runner).ToArray());
            // 本塁到達（ToBase>=4・非アウト）した走者へ得点を帰属（issue #77）。自責点は台帳が足す。
            // 失点の帰属（issue inherited-runner-run-attribution）: 走者ごとに責任投手を引き、今の投手の
            // 分（ownRuns）だけを打席の投手行へ、引き継ぎ走者の分は責任投手へ直接付ける。
            var unearnedRunsThisPa = 0;
            var ownRunsThisPa = 0;
            foreach (var m in countedScorers)
            {
                offense.RecordRun(m.Runner);
                var owner = ResponsibleFor(m.Runner);
                if (owner.Equals(currentPitcher))
                {
                    ownRunsThisPa++;
                    unearnedRunsThisPa++;
                }
                else
                {
                    defense.ChargeRuns(owner, 1, 1);
                }
            }
            if (errorExtraAdvanceOccurred) offense.ErrorExtraAdvanceCount++; // 失策連鎖（design-14 P1-6。統計参考値）
            if (reachedOnErrorRecord)
            {
                // 失策の打席の走者の帰趨（issue #903。統計参考値・判定には使わない）
                offense.ErrorPlayRunnerOuts += extraOuts;
                if (res.Play?.CatchErrorReadyAtSeconds is not null && preSecondPlayer is not null && preFirstPlayer is null)
                {
                    offense.CatchErrorSecondRunnerCount++;
                    RunnerMove? r2Move = null;
                    foreach (var m in runnerMoves)
                        if (ReferenceEquals(m.Runner, preSecondPlayer)) { r2Move = m; break; }
                    if (r2Move is null) offense.CatchErrorSecondRunnerHeld++;
                    else if (r2Move.Out && r2Move.ToBase == 3) offense.CatchErrorSecondRunnerOutAtThird++;
                }
            }

            // 本塁クロスプレー（設計書03 §3.5・設計書12 §3）: 走者と捕手の接触。どちらが負傷するかも
            // Fork した専用ストリームで決める（本体の乱数順に触れない）。
            if (homeOuts > 0 && ctx.MatchInjury.HomeCollisionProb > 0.0)
            {
                var pick = rng.Fork(MatchInjuryModel.StreamId(
                    inning, isTop, log.Count, Players.InjuryScene.HomeCollision, sub: 1));
                var catcherHurt = MathUtil.Chance(ctx.MatchInjury.HomeCollisionCatcherShare, pick);
                var victim = catcherHurt ? defense.Catcher : leadRunnerBefore;
                if (victim is not null)
                {
                    Hurt(victim, MatchInjuryModel.Roll(
                        Players.InjuryScene.HomeCollision, ctx.MatchInjury.HomeCollisionProb, victim,
                        catcherHurt ? defense.Name : offense.Name, catcherHurt ? !isTop : isTop,
                        inning, isTop, log.Count, rng, ctx.MatchInjury, ctx.Skills, ctx.InjuryCatalog));
                }
            }

            // フェンス激突（設計書03 §3.5・設計書13）: フェンス際まで追って捕った外野手。
            if (ctx.MatchInjury.FenceCrashProb > 0.0
                && res.Play is { IsFly: true, FielderRole: { } role } fpc
                && fpc.Result == Match.Fielding.BattedBallResult.Out
                && IsOutfield(role))
            {
                var fenceDist = ctx.Field.WallDistance(fpc.BearingDeg * Math.PI / 180.0);
                if (fenceDist - fpc.RangeM <= ctx.MatchInjury.FenceCrashMarginM
                    && defense.PlayerAtPosition(role) is { } outfielder)
                {
                    Hurt(outfielder, MatchInjuryModel.Roll(
                        Players.InjuryScene.FenceCrash, ctx.MatchInjury.FenceCrashProb, outfielder, defense.Name, !isTop,
                        inning, isTop, log.Count, rng, ctx.MatchInjury, ctx.Skills, ctx.InjuryCatalog));
                }
            }

            // タイムラインへ走者レッグを合成（CHANGELOG 32: 走者進塁の動きも再生対象）。
            var timeline = ComposePlateAppearanceTimeline(
                res, runnerMoves, batterSafeOnFc, ctx, paBaserunning, defense,
                preFirst, preSecond, preThird, preFirstPlayer, preSecondPlayer, preThirdPlayer, outsBefore, extraOuts,
                infieldRead, fullCount);

            // 振り逃げ（第3ストライク不捕球, design-14 P1-2）: 一塁空き or 2アウトの三振でのみ判定。
            // 0 を渡す(DropThirdStrikeReachProb=0・無効)と分岐自体に入らずrng消費ゼロ。投手にはKを計上したまま
            // 打者はアウトにしない（PlateAppearanceResult自体は Strikeout のまま変えない＝打数1・無安打は自動的に満たす）。
            // 着弾コースのゲート（issue #525・監督判断 2026-08-07）: 暴投・捕逸と同じ条件を振り逃げにも掛ける。
            // 第3ストライクが捕手の捕り損ねうる球（低い/大きく外れた球）のときだけ成立＝ゾーン内で見逃した/空振り
            // した「捕れる球」では起きない。暴投・捕逸と同じく rng（Chance）は従来どおり対象三振ごとに1回引き、
            // コースのゲートは Chance の後段（&& の第2項）に置く＝乱数消費の位置と回数を従来と揃える。
            var droppedThirdStrikeReached = false;
            var droppedThirdStrikePassedBall = false;
            Player? dtsFirst = null, dtsSecond = null, dtsThird = null;
            var rbiRuns = runs; // 振り逃げで生還した走者は打点にしない（打席ログの得点には数える）
            // 悪送球が無かった場合の塁（issue #2360・規則 9.04(b)(1)・9.16）: 悪送球で還った走者と、その押し上げで還った走者は
            // 打点にも犠飛にも自責点にもしない。走者ごとに一番手前の塁（同じ走者が送球で1つ、押し上げで1つ進むことがある）。
            var withoutErrorBase = WithoutErrorBases(runnerMoves, batter, paResult);
            var wildScoredRuns = countedScorers.Count(m => !m.Runner.Equals(batter) && withoutErrorBase.ContainsKey(m.Runner));
            rbiRuns -= wildScoredRuns;
            // 失策出塁（規則 9.04）: 2アウト前に限り、三塁走者が本来還れた場面だけ打点。それ以外の得点は打点にしない。
            if (reachedOnErrorRecord)
            {
                rbiRuns = 0;
                if (outs < 2)
                    foreach (var m in countedScorers)
                        if (preThirdPlayer is not null && m.Runner.Equals(preThirdPlayer)) rbiRuns++;
            }
            if (PitchPlayRules.RollsDroppedThirdStrike(
                    res.Result == PlateAppearanceResult.Strikeout, bases.First is not null, outs, stealVacatedFirst, batteryMissEndedPa)
                && paBaserunning.DropThirdStrikeReachProb > 0.0)
            {
                var reachProb = MathUtil.Clamp(
                    paBaserunning.DropThirdStrikeReachProb
                    - (ctx.Fielding.AbilityEffect.Fielding(defense.Catcher.Catching) - 50) * paBaserunning.DropThirdStrikeCatchingSlope,
                    0.0, 0.95);
                if (MathUtil.Chance(reachProb, rng)
                    && !lastPitchRunnerPutOut
                    && session.PitchLog.Count > 0
                    // 最後の球が見逃し・空振りのストライクのときだけ（2ストライクからのバントのファウルはボールデッド＝振り逃げにならない・issue #2955）
                    && PitchPlayRules.DroppedThirdStrikeStands(session.LastPitchKind, BaserunningModel.CanBatteryMiss(
                        session.PitchLog[^1].LocationX, session.PitchLog[^1].LocationY, ctx.StrikeZone, paBaserunning)))
                {
                    droppedThirdStrikeReached = true;
                    // 暴投か捕逸か（自責点だけが見る）。分け方は投球ごとの判定と同じ比。
                    var (dtsWp, dtsPb) = BaserunningModel.BatteryMissProbabilities(
                        paBaserunning, pitcher.Control, ctx.Fielding.AbilityEffect.Fielding(defense.Catcher.Catching));
                    droppedThirdStrikePassedBall = BatteryMissKind(
                        dtsWp, dtsPb, rng, inning, isTop, log.Count, session.PitchCount) == EarnedRunEvent.PassedBall;
                    // 振り逃げは捕手が球を逸らしたときにしか成立しない（上のコースのゲート＝暴投・捕逸と同じ）ので、
                    // 先に暴投と同じ ApplyBatteryMiss で走者を1つずつ進め（三塁走者は生還）、そのあと打者を一塁へ置く
                    // （issue #1142）。ApplyBatteryMiss は一塁を空けるので、2アウトで一塁が埋まっていても
                    // 走者は消えない（issue #525 の走者保存則）。満塁なら押し出しと同じ結果になり二重には進まない。
                    // 得点は暴投の分岐と同じ帰属（RecordRun・責任投手の失点）。この打席の打点には数えない。
                    // 乱数は引かない（どちらも純粋な塁の付け替え）。
                    dtsFirst = bases.First;
                    dtsSecond = bases.Second;
                    dtsThird = bases.Third;
                    var dtsRuns = BaserunningModel.ApplyBatteryMiss(bases);
                    BaserunningModel.AwardFirstBase(bases, batter);
                    if (dtsRuns > 0 && dtsThird is not null)
                    {
                        offense.Runs += dtsRuns;
                        runsThisHalf += dtsRuns;
                        offense.RecordRun(dtsThird);
                        ChargeRunnerScored(dtsThird);
                        runs += dtsRuns; // 打席ログの得点（走者保存則）。スコア・失点は上で加算済み＝二重にしない
                    }
                    offense.DroppedThirdStrikeCount++;
                    // 再生データ（issue #488）: この球は三振確定後の後処理として判定されるため p.LastPitch を
                    // 既に構築済み（この打席の最終球＝CapturePitches ブロックで既に控えている）＝with で追加する。
                    // 乱数を追加消費しない（BuildDropThirdStrike は純関数）。
                    if (ctx.CaptureTimelines && p.LastPitch is { } lpForDropThirdStrike)
                        p.LastPitch = lpForDropThirdStrike with
                        {
                            DropThirdStrikePlay = Timeline.Playback.PlayTimelineAdapter.ToPlaybackPlay(
                                WithThrowScatter(Timeline.TimelineBuilder.BuildDropThirdStrike(batter, defense.Catcher, paBaserunning, ctx.Field,
                                    dtsFirst, dtsSecond, dtsThird),
                                    System.Array.Empty<Match.Timeline.ThrowScatterAssigner.JudgedThrow>(), defense, ctx, rng, (ulong)log.Count * 16 + 3)!),
                        };
                }
            }

            var batterOut = BaserunningModel.IsBatterOut(paResult, batterSafeOnFc, droppedThirdStrikeReached);
            var outsThisPa = (batterOut ? 1 : 0) + extraOuts;
            ledger.Apply(EventOf(paResult, res.Play?.ErrorKind, droppedThirdStrikePassedBall, droppedThirdStrikeReached),
                batter, paResult switch { PlateAppearanceResult.Double => 2, PlateAppearanceResult.Triple => 3, PlateAppearanceResult.HomeRun => 4,
                    _ => paResult.IsHit() ? 1 : 0 },
                bases, countedScorers.Select(m => m.Runner).Concat(ranHome).ToArray(), ResponsibleFor, batterOut ? 1 : 0,
                withoutErrorBase.Count > 0 ? withoutErrorBase : null);
            ranHome.Clear();

            offense.HomePlayOuts += homeOuts; // 本塁クロスプレー憤死（F2外野＋G1内野ゴロ, 統計参考値）
            offense.ThirdPlayOuts += thirdOuts; // 単打の一塁→三塁レース憤死（Issue #89, 統計参考値）
            // 先の走者を封殺するだけ（issue #797）は野選ではない（記録上は「二ゴロ（封殺）」）＝別に数える
            var forceOnlyOut = false;
            foreach (var m in runnerMoves) if (m.ForceOnly) { forceOnlyOut = true; break; }
            if (forceOnlyOut) offense.LeadRunnerForceOnlyCount++;
            else if (batterSafeOnFc) offense.FieldersChoiceCount++; // 野選（FC, design-14 P1-1。統計参考値）
            // 併殺打（GIDP, Issue #369）: 二塁封殺（1→2 Out）成立かつ打者一塁アウト（野選でない）の内野ゴロ。
            // AppendDoublePlayThrows は野選（FC）でも呼ぶ（打者を実際の結末へ描き直すため）が、
            // この集計は従来どおり !batterSafeOnFc だけを併殺打として数える。
            if (!batterSafeOnFc && res.Play is { IsFly: false })
            {
                foreach (var m in runnerMoves)
                {
                    if (m.Out && m.FromBase == 1 && m.ToBase == 2)
                    {
                        offense.DoublePlayCount++;
                        rbiRuns = 0; // 併殺打（フォースの併殺）の得点は打点にしない（規則 9.04(b)）
                        break;
                    }
                }
                // 打者がアウトで、ほかに封殺された走者がいる（三塁を踏んで一塁へ送る 5-5-3・本塁送球後の転送を含む）併殺も
                // フォースの併殺＝得点は打点にしない（規則 9.04(b)(1)・issue #2513）。DoublePlayCount は従来の範囲のまま。
                if (batterOut && runnerMoves.Any(m => m.Out && m.Force && !m.Runner.Equals(batter))) rbiRuns = 0;
            }

            // 打席解決後の塁状況（塁ダイヤを結果へ更新, #4）。outs はこの後 outsThisPa を加算する前の値。
            var postFirst = bases.First is not null;
            var postSecond = bases.Second is not null;
            var postThird = bases.Third is not null;

            // 受傷をタイムラインのキャプションへ載せる（設計書03 §3.5 の表示接続）。
            // タイムライン捕捉オフ（統計シム）では timeline が null なので何も起きない＝ゼロコスト。
            if (timeline is not null && paInjuries is not null)
            {
                var caps = new List<Match.Timeline.TimelineCaption>(timeline.Captions);
                foreach (var e in paInjuries)
                {
                    caps.Add(new Match.Timeline.TimelineCaption(timeline.Duration, e.Caption(ctx.InjuryCatalog)));
                }
                timeline = timeline with { Captions = caps };
            }

            // 失策の個人帰属（issue #91）: 守備位置から当該選手を引く。守備位置は必ず埋まっている
            // ため通常は解決できるが、万一 null でもチーム計（AddError相当）は FinishPlateAppearance 側で必ず加算する。
            // ⚠ トンネル（issue #632）は<b>処理野手が回収する外野手</b>なので FielderRole では別人に付く。
            // 失策は抜かれた内野手（ErrorFielderRole）に付ける（他の種別では null＝FielderRole と同じ）。
            // 外野手のファンブル（issue #811。だれかが余分に進んだときだけ印が残っている・#3527）は <see cref="PlateAppearanceResult.ReachedOnError"/> ではなく
            // 安打（Single/Double/Triple）のまま＝「安打＋失策」を両立させるため、Result でなく
            // Play.ErrorKind で判定してチーム失策数・個人失策数に加算する。
            Player? errorFielder = null;
            Match.Field.FieldPosition errorRole = default;
            var thisPaHadError = reachedOnErrorRecord
                || res.Play?.ErrorKind == Match.Fielding.FieldingErrorKind.Fumble;
            if (thisPaHadError && (res.Play?.ErrorFielderRole ?? res.Play?.FielderRole) is { } eRole)
            {
                errorRole = eRole;
                errorFielder = defense.PlayerAtPosition(eRole);
            }
            // issue #1601 ②: この回の残りの打席から失策の起きやすさが結束 U で動く（倍率の適用は次の打席頭）。
            if (thisPaHadError) hadErrorThisHalf = true;

            // 犠飛（issue #68）: フライ捕球の打席で、タッチアップにより走者が生還した場合。3アウト目の凡打では
            // ApplyInPlayOut が即座に (0 runs) を返す（アウトカウント確認は現状 outs>=2 ガード）ため、
            // ここで runs>0 を見るだけで「3アウト目ではない」ことも保証される＝AB非算入の対象を安全に絞れる。
            // 外野ゴロ（#1130）は捕っていない＝犠飛ではない。
            var isSacFly = res.Result == PlateAppearanceResult.InPlayOut && homePlay is { IsFly: true } && runs - wildScoredRuns > 0;

            timeline = WithThrowScatter(timeline,
                Match.Timeline.ThrowScatterAssigner.FromBattedBall(res.Play, runnerMoves),
                defense, ctx, rng, (ulong)log.Count * 16 + 6);
            // 外野ゴロ（#1130）は安打でない＝実況も「ライトゴロ」等に差し替える（表示専用）。
            if (outfieldForceOut && timeline is not null && res.Play is { } forcePlay)
                timeline = timeline with { Result = Match.Timeline.TimelineBuilder.DescribeOutfieldForceOut(forcePlay) };
            FinishPlateAppearance(offense, defense, currentPitcher, batter,
                paResult, runs, outsThisPa, res.Pitches, inning, isTop, log, ctx, timeline,
                // 一塁が空いた三盗死が3アウト目になった四球（issue #3064）だけ、ここで outs が3になっている。
                // 記録のアウト数は「決着した球の直前」＝2で残し、回が終わったことは別の印で伝える（issue #3290）。
                Math.Min(outsBefore, 2), preFirst, preSecond, preThird, postFirst, postSecond, postThird,
                batterOrder, res.PitchLog, errorFielder, errorRole, isSacFly, unearnedRunsThisPa,
                pitcherRuns: ownRunsThisPa,
                play: res.Play, rbi: rbiRuns,
                intentionalWalk: defTactics.IntentionalWalk || force == Debugging.ForcedOutcome.IntentionalWalk,
                changes: paChanges, throwErrors: throwErrors, midPaCommitted: p.PaPitchesCommitted,
                strikeoutOwner: strikeoutOwner, runnerOutEndedHalf: outsBefore >= 3);
            // 一塁手の捕球ミスも同じ作法。受けそこないと決まっても、野手が本塁・二塁などへ投げた打席では失策にならない（#3572）
            // ＝記録に残った失策で見る。
            if (force == Debugging.ForcedOutcome.FirstBaseReceiveError && p.Log[^1].ErrorKind != Match.Fielding.FieldingErrorKind.Receive)
                p.ForceNext(force);
            // 敬遠（design-14 P1-3・設計書15 Phase D-2a）: 統一ステッパ経由でも、四球の内訳として別記録する。
            if (defTactics.IntentionalWalk) offense.IntentionalWalkCount++;

            outs += outsThisPa;

            if (walkoff?.Invoke() == true)
            {
                offense.RecordInningRuns(runsThisHalf);
                yield return Pa();
                yield break;
            }
            SettleAilments(p, offense, defense, ctx, rng, inning, isTop, outs, bases, batter, currentPitcher, res, force);
            RelieveAfterPa();   // 試合が終わった後には継投判断をしない（issue #1206）
            yield return Pa();
        }

        offense.RecordInningRuns(runsThisHalf);
    }

    /// <summary>
    /// 打席の決着の絵（タイムライン）へ走者レッグ・送球の連鎖を合成する（CHANGELOG 32・issue #2984 で PlayHalfSteps から切り出した）。
    /// 表示専用: 判定済みの値（打席の結果・走者の動き）から絵を組むだけで、乱数を引かず、塁・アウト・記録を一切書き換えない。
    /// 捕捉オフ（<see cref="AtBatResult.Timeline"/> が null）なら何もせず null を返す。
    /// </summary>
    private static Match.Timeline.PlayTimeline? ComposePlateAppearanceTimeline(
        AtBatResult res, IReadOnlyList<RunnerMove> runnerMoves, bool batterSafeOnFc,
        GameContext ctx, BaserunningCoefficients paBaserunning, TeamState defense,
        bool preFirst, bool preSecond, bool preThird,
        Player? preFirstPlayer, Player? preSecondPlayer, Player? preThirdPlayer, int outsBefore, int extraOuts,
        DefenseDepth infield, PitchStartRunners fullCount)
    {
        var timeline = res.Timeline;
        // 悪送球を拾い直してアウト（issue #1735）: 走者がいても、併殺・封殺・転送などで最初の送球を差し替える
        // 経路が無ければ逸れた球を拾い直す絵のまま。差し替える経路があれば一塁へ正着する普通の送球を土台にする。
        if (res.TimelineWithoutRecoveredThrow is { } plainFirstThrow
            && (batterSafeOnFc || runnerMoves.Any(m => m.Out || m.SelfForceDoublePlayLead || m.FirstBaseSelfForceTag
                                                       || m.ForceOnly || m.HomeForceRelay || m.HomeRelaySkipped)))
            timeline = plainFirstThrow;
        if (timeline is not null)
        {
            if (runnerMoves.Count > 0)
            {
                // フライ捕球なら捕球時刻を渡す＝進塁する走者は全員タッチアップ（捕球起点）になる。
                var flyCaughtAt = res.Play is { IsFly: true, Result: Match.Fielding.BattedBallResult.Out } caughtFly
                    ? caughtFly.FieldedAtSeconds ?? caughtFly.HangTimeSeconds   // 接触からの秒（TagUpCatchAtSeconds と同じ基準）
                    : (double?)null;
                // 失策の連鎖（design-14 P1-6）で同一走者に積まれた続きの move は、失策の瞬間より前に
                // 走り出させない（issue error-extra-advance-phantom-runner）。悪送球＝一塁へ届くはずだった時刻。
                var errorAt = res.Play is { Result: Match.Fielding.BattedBallResult.Error } chainErrPlay
                    ? chainErrPlay.ErrorAtSeconds
                      ?? (chainErrPlay.ErrorKind == Match.Fielding.FieldingErrorKind.Throw
                          ? chainErrPlay.ErrorThrow?.ArriveSeconds ?? chainErrPlay.ThrowArriveSeconds : null)
                    : null;
                timeline = Match.Timeline.TimelineBuilder.AppendRunnerLegs(
                    timeline, runnerMoves, ctx.Field, paBaserunning, ctx.Fielding, flyCaughtAt, errorAt);

                // 併殺(二塁封殺)かつ内野ゴロなら、ボールの送球連鎖を 6-4-3 型に差し替える（設計書12 §2, F1 Slice 3）。
                // 野選（FC, design-14 P1-1）も同じ二塁封殺 RunnerMove を積む。BuildBattedBall は二塁封殺・
                // 野選の区別を知らずに「打」レッグ・判定を一塁アウトとして作ってしまっている（打球の基礎
                // 解決＝直接送球1本の前提で組むため）ので、FCでも呼んで実際の結末（打者セーフ）へ
                // 描き直す（issue double-play-throw-pace-and-second-out-call の追加報告。以前は !batterSafeOnFc
                // で除外していたため、野選が「打者も一塁アウト＝併殺成立」に誤って見えていた）。
                var hasForceAtSecond = false;
                RunnerMove? selfForceLead = null;
                RunnerMove? firstBaseSelfForceTag = null;
                var forceOnlyDraw = false;   // 先の走者を封殺するだけ＝一塁へ転送しない（issue #797）
                foreach (var m in runnerMoves)
                {
                    // SelfForceDoublePlayLead を先に見る: 二塁の自己フォース（issue #1549・6-6-3/4-4-3）は
                    // 対象走者・対象塁が標準の二塁封殺ルートと同じ一塁走者・二塁のまま（FromBase=1/ToBase=2/
                    // Force=true も同じ形）＝Force だけでは区別できない。三塁/本塁の自己フォース代替と同じ
                    // SelfForceDoublePlayLead フラグで先に拾い、取れなければ標準の二塁封殺（Force）、
                    // それも無ければ一塁手自己フォース→二塁タッチ（issue 3-6-tag-double-play・同じ
                    // FromBase=1/ToBase=2 でも Force=false）の順で判定する。
                    if (m.SelfForceDoublePlayLead) selfForceLead = m;
                    else if (m.Out && m.FromBase == 1 && m.ToBase == 2 && m.Force) hasForceAtSecond = true;
                    else if (m.FirstBaseSelfForceTag) firstBaseSelfForceTag = m;
                    if (m.ForceOnly) forceOnlyDraw = true;
                }
                if (hasForceAtSecond && res.Play is { IsFly: false } dpPlay)
                {
                    // 打者走者の一塁到達（"打"レッグ終端）を食い違いガードのアンカーにする。
                    var batterArrive = timeline.Duration;
                    foreach (var leg in timeline.Runners)
                    {
                        if (leg.Label == "打") { batterArrive = leg.T1; break; }
                    }
                    // 判定側（BaserunningModel.ResolveDoublePlay）と同じ値を渡す＝絵と判定が同じ秒で組まれる
                    // （issue double-play-throw-pace-and-second-out-call 案B/C）。
                    var pivotSprintSpeedByRole = new Dictionary<Field.FieldPosition, double>
                    {
                        [Field.FieldPosition.SecondBase] =
                            defense.PlayerAtPosition(Field.FieldPosition.SecondBase)?.ToFielder(ctx.Baserunning.AbilityEffect).SprintSpeedMps
                                ?? new FielderAttributes().SprintSpeedMps,
                        [Field.FieldPosition.Shortstop] =
                            defense.PlayerAtPosition(Field.FieldPosition.Shortstop)?.ToFielder(ctx.Baserunning.AbilityEffect).SprintSpeedMps
                                ?? new FielderAttributes().SprintSpeedMps,
                        // 一塁手が処理した併殺（3-6-3）で投げ終えてから一塁へ戻る脚・投手の一塁カバーの脚（issue #1853・表示専用）
                        [Field.FieldPosition.FirstBase] =
                            defense.PlayerAtPosition(Field.FieldPosition.FirstBase)?.ToFielder(ctx.Baserunning.AbilityEffect).SprintSpeedMps
                                ?? new FielderAttributes().SprintSpeedMps,
                        [Field.FieldPosition.Pitcher] =
                            defense.PlayerAtPosition(Field.FieldPosition.Pitcher)?.ToFielder(ctx.Baserunning.AbilityEffect).SprintSpeedMps
                                ?? new FielderAttributes().SprintSpeedMps,
                    };
                    // 中継球速（issue⑦）: 絵側の二塁カバー役は AppendDoublePlayThrows 内部の実際の陣形
                    // （CoverRoleAt）で決まる＝2B/SSどちらが来ても引けるよう両方を渡す。判定側
                    // （HomePlayContext.DoublePlayPivotArmMps）とは別経路の辞書だが、実際に選ばれる役
                    // （二塁手/遊撃手のどちらが処理側と反対か）は同じ対応（DefensiveFormation）から
                    // 出るので値は一致する。
                    var pivotThrowSpeedByRole = new Dictionary<Field.FieldPosition, double>
                    {
                        [Field.FieldPosition.SecondBase] =
                            defense.PlayerAtPosition(Field.FieldPosition.SecondBase)?.ToFielder(ctx.Baserunning.AbilityEffect).ThrowSpeedMps
                                ?? new FielderAttributes().ThrowSpeedMps,
                        [Field.FieldPosition.Shortstop] =
                            defense.PlayerAtPosition(Field.FieldPosition.Shortstop)?.ToFielder(ctx.Baserunning.AbilityEffect).ThrowSpeedMps
                                ?? new FielderAttributes().ThrowSpeedMps,
                    };
                    // 転送の握り替え（issue #2616）も判定側と同じく二塁に入った野手の値。
                    var pivotTransferByRole = new Dictionary<Field.FieldPosition, int>
                    {
                        [Field.FieldPosition.SecondBase] =
                            defense.PlayerAtPosition(Field.FieldPosition.SecondBase)?.ToFielder(ctx.Baserunning.AbilityEffect).Transfer
                                ?? new FielderAttributes().Transfer,
                        [Field.FieldPosition.Shortstop] =
                            defense.PlayerAtPosition(Field.FieldPosition.Shortstop)?.ToFielder(ctx.Baserunning.AbilityEffect).Transfer
                                ?? new FielderAttributes().Transfer,
                    };
                    timeline = Match.Timeline.TimelineBuilder.AppendDoublePlayThrows(
                        timeline, dpPlay, ctx.Field, batterArrive, ctx.Baserunning,
                        pivotSprintSpeedByRole, batterOut: !batterSafeOnFc,
                        pivotThrowSpeedByRole: pivotThrowSpeedByRole, relayToFirst: !forceOnlyDraw,
                        wildPivot: runnerMoves.Any(m => m.FromBase == 0 && m.WildThrowBy is not null),
                        pivotTransferByRole: pivotTransferByRole);
                }
                // 併殺の代替ルート（二塁/三塁/本塁の自己フォース, issue #1549・Q31）: 遊撃手/二塁手/三塁手/
                // 捕手/投手が自打球を自分でベースへ運んで封殺→一塁へ自己送球。上の二塁封殺(hasForceAtSecond)
                // とは互いに排他（BaserunningModel.ResolveDoublePlay がどちらか一方の経路しか選ばないため。
                // 二塁の自己フォースは対象塁も二塁のままだが、SelfForceDoublePlayLead を上で先に拾うので
                // hasForceAtSecond 側へは吸われない）。
                else if (selfForceLead is { } sfl && res.Play is { IsFly: false } sfPlay)
                {
                    var batterArrive = timeline.Duration;
                    foreach (var leg in timeline.Runners)
                    {
                        if (leg.Label == "打") { batterArrive = leg.T1; break; }
                    }
                    // 自分で運ぶ秒は判定と同じ本人の脚（HomePlayContext.SelfForceSprintSpeedMps と同じ出所・issue #1549）。
                    var sfSprint = sfPlay.FielderRole is { } sfRole
                        ? defense.PlayerAtPosition(sfRole)?.ToFielder(ctx.Baserunning.AbilityEffect).SprintSpeedMps
                        : null;
                    timeline = Match.Timeline.TimelineBuilder.AppendSelfForceDoublePlayThrows(
                        timeline, sfPlay, ctx.Field, batterArrive, sfl.ToBase, ctx.Baserunning,
                        batterOut: !batterSafeOnFc, relayToFirst: !forceOnlyDraw, selfForceSprintSpeedMps: sfSprint,
                        wildRelay: runnerMoves.Any(m => m.FromBase == 0 && m.WildThrowBy is not null));
                }
                // 併殺の代替ルート（一塁手の自己フォース→二塁タッチ, issue 3-6-tag-double-play）:
                // 一塁手が自打球を自分で一塁へ運んでフォース（送球なし）→二塁へ送球して一塁走者にタッチ。
                // 上の二塁封殺(hasForceAtSecond)・三塁/本塁の自己フォース(selfForceLead)とは互いに排他
                // （BaserunningModel.ResolveDoublePlay がどちらか一方の経路しか選ばないため）。
                else if (firstBaseSelfForceTag is { } fbt && res.Play is { IsFly: false } fbtPlay)
                {
                    // 一塁へ走り込む秒は判定と同じ本人の脚（issue #1549）。
                    var fbtSprint = defense.PlayerAtPosition(Field.FieldPosition.FirstBase)
                        ?.ToFielder(ctx.Baserunning.AbilityEffect).SprintSpeedMps;
                    timeline = Match.Timeline.TimelineBuilder.AppendFirstBaseSelfForceTagThrows(
                        timeline, fbtPlay, ctx.Field, ctx.Baserunning, runnerOut: fbt.Out,
                        selfForceSprintSpeedMps: fbtSprint);
                }

                // 飛び出しの勝負（フライ捕球→一塁走者が戻る vs 戻し送球）: 戻し送球を描く
                // （issue fly-out-runner-dp-table-and-doubled-off-depiction）。走者レッグは AppendRunnerLegs が積む。
                if (res.Play is { IsFly: true } doPlay)
                {
                    timeline = Match.Timeline.TimelineBuilder.AppendDoubledOffThrow(
                        timeline, doPlay, runnerMoves, ctx.Field, paBaserunning);
                }
            }

            // 打席前から塁上にいて動かなかった走者を静止トークンで描く（#3）。移動走者とは二重に描かない。
            // 2アウトのフライアウトはタッチアップ不要のため、静止させず接触直後にスタートさせる（#299）。
            // 2アウトのゴロアウトもフォースの有無に関係なく全走者が走り、打者が一塁でアウトになる時刻で止まる（#625・#2245）。
            // 1アウトからのゴロの併殺でチェンジになるときも、残りの走者を走らせて3アウト目の時刻で止める（#3488）。
            timeline = Match.Timeline.TimelineBuilder.AppendHeldRunners(
                timeline, preFirst, preSecond, preThird,
                preFirstPlayer, preSecondPlayer, preThirdPlayer,
                runnerMoves, ctx.Field, outsBefore, res.Play, paBaserunning, endsInning: outsBefore + extraOuts + (batterSafeOnFc ? 0 : 1) >= 3, infield: infield, fullCount: fullCount);

            // ゴロの進塁打で二塁走者が三塁で刺された（issue #801）: 打者を取った一塁から三塁へ転送する。
            // 判定はこの転送との勝負で決まっているのに、絵には一塁への送球しか無かった。
            if (res.Play is { IsFly: false } advPlay
                && runnerMoves.Any(m => m.FromBase == 2 && m.ToBase == 3 && m.Out && !m.Force))
            {
                var advTarget = Match.Timeline.TimelineBuilder.ResolveOutfieldReturnTarget(runnerMoves, advPlay.Result);
                if (advTarget.RunnerOut && advTarget.BaseName == "third")
                    timeline = Match.Timeline.TimelineBuilder.AppendAdvanceRelayToThird(
                        timeline, advPlay, ctx.Field, advTarget.AnchorLabel, paBaserunning);
            }

            // バックホーム: 本塁で憤死した走者、または外野安打で生還した走者がいれば送球連鎖
            // （外野→中継→本塁）を描く（設計書12 §3, F2 Slice D＋#7 セーフ生還も描く）。
            var homeThrowAdded = false;
            // 三塁への悪送球（issue #2327）: 走者は三塁を回って還る＝動きは1本（一→本）にまとまり、上の返球の向き先の
            // 決め方では本塁や二塁へ投げる絵になる。実際の送球は三塁へ行った＝三塁へ返球を描き、下で悪送球に描き替える。
            if (res.Play is { } thirdWildPlay
                && runnerMoves.Any(m => m.WildThrowBy is not null && m.ToBase == 3 && m.DoubledOffThrowArriveSeconds is null))
            {
                timeline = Match.Timeline.TimelineBuilder.AppendOutfieldReturnThrow(
                    timeline, thirdWildPlay, ctx.Field, "third", 0.0, ctx.Fielding, paBaserunning, runnerOut: false,
                    runnerMoves.Any(m => m.FromBase > 0));
                homeThrowAdded = true;
            }
            // 本塁の自己フォース併殺（Q31）は本塁への球（運び／捕手への送球）を AppendSelfForceDoublePlayThrows が
            // 既に描いている＝ここでもう1本描くと、同じ瞬間に2本の球が本塁へ向かう（issue #830 で表に出た）
            var selfForceAtHome = runnerMoves.Any(m => m.SelfForceDoublePlayLead && m.ToBase == 4 && m.Out);
            homeThrowAdded |= selfForceAtHome;
            // 戻し送球を使った打席（抜けた＝issue #2327 A3・抜けなくても同じ＝issue #2621）: 送球は戻った走者の塁へ行った（AppendDoubledOffThrow が描く）＝本塁への
            // 返球は描かない。抜けた走者自身が還った場合だけでなく、別の走者がタッチアップで還った場合も（issue #2359）。
            homeThrowAdded |= runnerMoves.Any(m => m.DoubledOffThrowArriveSeconds is not null && (m.WildThrowBy is not null || (m.FromBase is >= 1 and <= 3 && m.ToBase == m.FromBase)));
            if (res.Play is { FielderThrowSpeedMps: not null } bhPlay && !selfForceAtHome && !homeThrowAdded)
            {
                var (outAtHome, safeAtHome) = FindHomeArrivals(timeline, runnerMoves);
                if (outAtHome is { } o)
                {
                    timeline = Match.Timeline.TimelineBuilder.AppendBackHomeThrows(
                        timeline, bhPlay, ctx.Field, o.T1, runnerOut: true, paBaserunning,
                        forceAtHome: runnerMoves.Any(m => m.ToBase == 4 && m.Out && m.Force),
                        tagScatter: runnerMoves.FirstOrDefault(m => m.ToBase == 4 && m.Out && !m.Force)?.ThrowScatter);
                    homeThrowAdded = true;
                    // 本封→一封（issue #741）: 本塁封殺のあと捕手が一塁へ転送した。打者の生死は判定どおり。
                    if (runnerMoves.Any(m => m.HomeForceRelay || m.HomeRelaySkipped))
                    {
                        var batterArrive = timeline.Duration;
                        foreach (var leg in timeline.Runners)
                            if (leg.Label == "打") { batterArrive = leg.T1; break; }
                        // タッチで刺したとき（Force でない）は、走者が着いてから転送する／間に合わない見込みなら投げない（issue #2573）。
                        var relayMove = runnerMoves.First(m => m.HomeForceRelay || m.HomeRelaySkipped);
                        timeline = Match.Timeline.TimelineBuilder.AppendHomeForceRelay(
                            timeline, ctx.Field, batterArrive, batterOut: !batterSafeOnFc, paBaserunning,
                            runnerArriveAnchor: relayMove.Force ? null : o.T1, throwToFirst: !relayMove.HomeRelaySkipped, play: bhPlay);
                    }
                }
                else if (safeAtHome is { } fcHome && batterSafeOnFc && res.Result == PlateAppearanceResult.InPlayOut
                    && bhPlay is { IsFly: false } && !HasOutAtOtherBase(runnerMoves))
                {
                    // 本塁へ投げてセーフ＝打者は野選で一塁セーフ（一塁へは投げていない）。issue #1240。
                    timeline = Match.Timeline.TimelineBuilder.AppendHomeSafeFieldersChoice(
                        timeline, bhPlay, ctx.Field, fcHome.T1, paBaserunning, SafeAtHomeScatter(runnerMoves));
                    homeThrowAdded = true;
                }
                else if (safeAtHome is { } s && (bhPlay.RangeM > Field.FieldGeometry.OutfieldBoundaryM || bhPlay.ThroughInfield)
                    && !HasOutAtOtherBase(runnerMoves))
                {
                    // 外野安打での生還は際どくなくても返球を描く（ボールが外野で死なない, #7）。
                    // ただし同じ打球で本塁以外（三塁等）に憤死した走者がいるなら、実際の送球は
                    // そちら（1プレー1送球＝BaserunningModel の outThrowUsed）へ行っている＝
                    // ここで本塁への演出用送球を描くと、実際にアウトを取った送球が下のブロックで
                    // 握りつぶされてしまう（issue outfield-hit-home-safe-and-third-out-throw-missing）。
                    timeline = Match.Timeline.TimelineBuilder.AppendBackHomeThrows(
                        timeline, bhPlay, ctx.Field, s.T1, runnerOut: false, paBaserunning, tagScatter: SafeAtHomeScatter(runnerMoves),
                        safeChance: SafeAtHomeChance(runnerMoves));
                    homeThrowAdded = true;
                }
            }

            // 本塁送球が無い外野安打は、先頭走者の到達塁へ返球してボールを内野へ戻す（#6）。
            // 狙う塁は**走塁結果から**決める（issue #627）。打者の塁打数だけで決めていた頃は、単打で
            // 一塁走者が三塁まで進んでも二塁へ返していた。返球到達のアンカーも同じ走者のレッグ終端に
            // 揃える＝打者走者に紐付けると「三塁へ投げるが打者の一塁到達に合わせて着く」ことになる。
            // トンネル（issue #632）も外野まで球が行く＝返球しないと外野手が球を持ったまま棒立ちになる
            // （issue #629 ③と同じ症状）。ただしお手玉・悪送球・フライ落球は「拾い直し」を持つので、
            // 下の AppendErrorReturnThrow が投げる＝二重に積まないよう ErrorPickupAt が無い失策だけを拾う。
            // 浅い打球（46m以下）でも、他の塁で走者を刺したならその送球は実在する＝必ず描く（issue #801:
            // 一・二塁の単打で一塁走者が三塁で刺されたのに、送球が1本も無いまま 7.6 秒でアウトになっていた）。
            if (!homeThrowAdded && res.Play is { } ofHit
                && (ofHit.RangeM > Field.FieldGeometry.OutfieldBoundaryM || ofHit.ThroughInfield || HasOutAtOtherBase(runnerMoves))
                && (ofHit.Result is Match.Fielding.BattedBallResult.Single
                        or Match.Fielding.BattedBallResult.Double or Match.Fielding.BattedBallResult.Triple
                    || (ofHit.Result == Match.Fielding.BattedBallResult.Error && timeline.ErrorPickupAt is null)))
            {
                var returnTo = Match.Timeline.TimelineBuilder.ResolveOutfieldReturnTarget(runnerMoves, ofHit.Result);
                var runnerArrive = 0.0;
                foreach (var leg in timeline.Runners)
                    if (leg.Label == returnTo.AnchorLabel && leg.T1 > runnerArrive) runnerArrive = leg.T1;
                // 中継しきい値は肩連動（issue #526）＝判定と同じ係数を渡して絵と食い違わせない
                // 走者ありで外野手が転がる球を捕る打席は走りながら掬う（issue #1079・表示専用。塁上の走者＝打者走者以外）。
                // 捕る瞬間に球が転がっているかは AppendOutfieldReturnThrow が球の区間で見る（外野前で弾んだライナーも含む）
                var runThrough = runnerMoves.Any(m => m.FromBase > 0);
                timeline = Match.Timeline.TimelineBuilder.AppendOutfieldReturnThrow(
                    timeline, ofHit, ctx.Field, returnTo.BaseName, runnerArrive, ctx.Fielding, paBaserunning,
                    returnTo.RunnerOut, runThrough);
                // 刺した送球が「間ゼロ」でも走者より遅れて着く分は、走者を送球の到達へ揃える（issue #801・#685 と同じ）。
                if (returnTo.RunnerOut)
                    timeline = Match.Timeline.TimelineBuilder.AlignTaggedRunnerToThrow(
                        timeline, returnTo.BaseName, returnTo.AnchorLabel);
            }

            // 外野フライのタッチアップで別の走者が進塁を刺された（issue #685）: 捕った外野手からその塁へ投げる。
            // 生還者がいると上の本塁返球は「他塁の憤死あり」で外れ、外野返球は安打専用なので、どこにも
            // 入らず球が1本も返らないまま走者がアウトになっていた。1プレー1送球＝刺した塁へ投げる。
            // 既に送球を積んだプレー（飛び出しの戻し送球）では AppendOutfieldReturnThrow 側が二重に投げない。
            if (!homeThrowAdded && res.Play is { IsFly: true, Result: Match.Fielding.BattedBallResult.Out } tagPlay
                && HasOutAtOtherBase(runnerMoves))
            {
                var tagTarget = Match.Timeline.TimelineBuilder.ResolveOutfieldReturnTarget(runnerMoves, tagPlay.Result);
                if (tagTarget.RunnerOut)
                {
                    var runnerArrive = 0.0;
                    foreach (var leg in timeline.Runners)
                        if (leg.Label == tagTarget.AnchorLabel && leg.T1 > runnerArrive) runnerArrive = leg.T1;
                    timeline = Match.Timeline.TimelineBuilder.AppendOutfieldReturnThrow(
                        timeline, tagPlay, ctx.Field, tagTarget.BaseName, runnerArrive, ctx.Fielding, paBaserunning,
                        runnerOut: true);
                    timeline = Match.Timeline.TimelineBuilder.AlignTaggedRunnerToThrow(
                        timeline, tagTarget.BaseName, tagTarget.AnchorLabel);
                }
            }

            // 失策でこぼれた球を拾った野手は内野へ投げ返す（issue #629 ③）。積まないと、拾った野手が
            // 球を持ったまま棒立ちで、走者が本塁まで走り抜けるのを眺めている絵になる。
            // 本塁クロスプレーを描いた打席では投げない＝上の AppendBackHomeThrows と二重にならない。
            if (!homeThrowAdded && res.Play is { } errPlay && timeline.ErrorPickupAt is not null)
            {
                // 同じ打球で本塁以外（三塁等）に憤死した走者がいるなら、実際の送球はそちらへ行っている
                // （issue outfield-hit-home-safe-and-third-out-throw-missing の続報）。以前は拾い直した
                // 野手を無条件で二塁/投手へ機械的に投げ返していたため、実際にアウトを取った送球が
                // 「棒立ち防止」の演出用送球に握りつぶされて消えていた。
                var errReturn = Match.Timeline.TimelineBuilder.ResolveOutfieldReturnTarget(runnerMoves, errPlay.Result);
                string? outAtOtherBaseName = null;
                var outAtOtherBaseArrive = 0.0;
                if (errReturn.RunnerOut)
                {
                    outAtOtherBaseName = errReturn.BaseName;
                    foreach (var leg in timeline.Runners)
                        if (leg.Label == errReturn.AnchorLabel && leg.T1 > outAtOtherBaseArrive) outAtOtherBaseArrive = leg.T1;
                }
                timeline = Match.Timeline.TimelineBuilder.AppendErrorReturnThrow(
                    timeline, errPlay, ctx.Field, outAtOtherBaseName, outAtOtherBaseArrive);
                // 刺した送球が走者より遅れて着く分は、走者を送球の到達へ揃える（issue #903。#801/#685 と同じ）。
                // 捕球ミスで二塁走者が三塁を狙って刺される場面は、絵の拾い直し（追いかけの脚）が判定の時計
                // （CatchErrorReadyAtSeconds）より遅れることがあり、揃えないと「球が届く前にアウト」になる。
                if (outAtOtherBaseName is not null)
                    timeline = Match.Timeline.TimelineBuilder.AlignTaggedRunnerToThrow(
                        timeline, outAtOtherBaseName, errReturn.AnchorLabel);
            }

            // 本塁・三塁への悪送球（issue #2327）: 判定で逸れた送球を、受け手が捕り損ねて後ろへ抜ける絵に描き替え、
            // 「エラー」の判定を立てる。受け手は絵の送球の宛先の野手（issue #2359）で、下の対応は宛先が無いときの
            // 塁の担当（本塁＝捕手・三塁＝三塁手）。表示専用・乱数不使用。
            foreach (var wildMove in runnerMoves)
            {
                if (wildMove.WildThrowBy is null) continue;
                // 送球が向かった塁: 戻し送球（issue #2327 A2/A3）は走者が戻った塁。本塁・三塁への勝負はその塁。打者（併殺の転送）は一塁。
                var wildBase = wildMove.DoubledOffThrowArriveSeconds is not null
                        ? wildMove.FromBase switch { 1 => "first", 2 => "second", _ => "third" }
                    : wildMove.ToBase == 4 ? "home"
                    : wildMove.ToBase == 3 ? "third"
                    : wildMove.FromBase == 0 ? "first"
                    : null;
                if (wildBase is null) continue;
                var wildReceiver = wildBase switch
                {
                    "home" => Field.FieldPosition.Catcher,
                    "third" => Field.FieldPosition.ThirdBase,
                    "second" => Field.FieldPosition.SecondBase,
                    _ => Field.FieldPosition.FirstBase,
                };
                timeline = Match.Timeline.TimelineBuilder.AppendWildThrowAtBase(
                    timeline, ctx.Field, wildBase, wildReceiver,
                    wildMove.ThrowScatter,
                    Match.Timeline.TimelineBuilder.RunnerLabelOf(runnerMoves, wildMove.Runner)
                        ?? (wildMove.FromBase == 0 ? "打" : $"走{wildMove.FromBase}"));
            }

            // 外野への単打で一塁に止まる打者走者は、一塁を回って返球が内野へ戻ったら一塁へ戻る（issue #1765）。
            // 返球の送球が全部積まれたあとに足す＝戻る時刻を外野からの返球の到達から決めるため（表示専用）。
            if (res.Play is { } roundPlay)
                timeline = Match.Timeline.TimelineBuilder.AppendBatterOverrunRound(timeline, roundPlay, ctx.Field);

            // 決着後の定位置戻りは、その野手が受ける・投げる最後の送球の後まで遅らせる（issue #2572・表示専用）。
            // 送球が全部積まれたあとに1回通す＝返球の受け手が球の届く前に定位置へ戻らない。
            timeline = Match.Timeline.TimelineBuilder.DelayReturnLegsPastThrows(timeline);
            timeline = Match.Timeline.TimelineBuilder.BringReceiversBackInTime(timeline);
            timeline = Match.Timeline.TimelineBuilder.KeepCoverOffTakenBag(timeline, ctx.Field);
        }
        return timeline;
    }

    /// <summary>暴投か捕逸か（規則 9.16・issue #1934 案A）: 起きた後に2つの確率の比で分ける。本流の乱数は進めない。</summary>
    private static EarnedRunEvent BatteryMissKind(
        double wildPitch, double passedBall, IRandomSource rng, int inning, bool isTop, int paIndex, int pitchNumber)
        => wildPitch + passedBall > 0.0
           && MathUtil.Chance(passedBall / (wildPitch + passedBall), rng.Fork(PitchStreamId(inning, isTop, paIndex, pitchNumber, BatteryMissSalt)))
            ? EarnedRunEvent.PassedBall : EarnedRunEvent.Running;

    private const ulong BatteryMissSalt = 0x9B16_0000UL;

    /// <summary>
    /// 悪送球が無かった場合の塁を走者ごとに集める（issue #2360）。走者は move の <see cref="RunnerMove.WithoutErrorBase"/> の一番手前。
    /// 打者は、悪送球がこの打席にあれば安打の塁数（凡打・野選なら一塁）まで＝悪送球の間に進んだぶんを数えない。悪送球が無ければ空。
    /// </summary>
    internal static Dictionary<Player, int> WithoutErrorBases(IReadOnlyList<RunnerMove> moves, Player batter, PlateAppearanceResult result)
    {
        var bases = new Dictionary<Player, int>();
        var wild = false;
        foreach (var m in moves)
        {
            if (m.WildThrowBy is not null || m.PushedByThrowError) wild = true;
            if (m.WithoutErrorBase is not { } b) continue;
            bases[m.Runner] = bases.TryGetValue(m.Runner, out var prev) ? Math.Min(prev, b) : b;
        }
        if (wild)
            bases[batter] = result switch
            {
                PlateAppearanceResult.Double => 2,
                PlateAppearanceResult.Triple => 3,
                PlateAppearanceResult.HomeRun => 4,
                _ => 1,
            };
        return bases;
    }

    private static EarnedRunEvent BuntEvent(PlateAppearanceResult r)
        => r.IsHit() ? EarnedRunEvent.Hit : r == PlateAppearanceResult.ReachedOnError ? EarnedRunEvent.Error : EarnedRunEvent.Out;

    private static int BatterOuts(BaseState bases, Player batter)
        => batter.Equals(bases.First) || batter.Equals(bases.Second) || batter.Equals(bases.Third) ? 0 : 1;

    internal static EarnedRunEvent EventOf(
        PlateAppearanceResult r, Match.Fielding.FieldingErrorKind? error, bool passedBall, bool droppedThirdStrike)
        => r switch
        {
            PlateAppearanceResult.ReachedOnError => EarnedRunEvent.Error,
            PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch => EarnedRunEvent.Walk,
            _ when r.IsHit() => error == Match.Fielding.FieldingErrorKind.Fumble ? EarnedRunEvent.FumbledHit : EarnedRunEvent.Hit,
            _ => passedBall ? EarnedRunEvent.PassedBall : droppedThirdStrike ? EarnedRunEvent.Running : EarnedRunEvent.Out,
        };

    /// <summary>
    /// 打席で本塁に還った走者のうち、得点として数えるもの（issue #642）。<paramref name="cap"/> が null なら
    /// 全員、値があれば前の走者（出発した塁が先の走者）から順に cap 人まで＝サヨナラの勝ち越し点で打ち切る。
    /// </summary>
    internal static IReadOnlyList<RunnerMove> ScorersCountedAtWalkoff(IReadOnlyList<RunnerMove> moves, int? cap)
    {
        var scorers = new List<RunnerMove>();
        foreach (var m in moves)
            if (m.ToBase >= 4 && !m.Out) scorers.Add(m);
        if (cap is not { } c || scorers.Count <= c) return scorers;
        // 前の走者から（FromBase の大きい順）。同じ塁からの出発は無いので安定性は要らない。
        scorers.Sort((a, b) => b.FromBase.CompareTo(a.FromBase));
        scorers.RemoveRange(c, scorers.Count - c);
        return scorers;
    }

    /// <summary>
    /// サヨナラ打の塁打の記録（公認野球規則 9.06(f)）: 勝ち越しの走者が進んだ塁数までしか打者に塁打を認めない
    /// （三塁走者が二塁打で還れば単打）。<paramref name="needRuns"/> は勝ち越しに要る得点。単打・二塁打・三塁打だけが対象
    /// （本塁打は全員の得点を認める）。勝ち越しの走者は前の走者から数えた needRuns 人目。
    /// </summary>
    internal static PlateAppearanceResult WalkoffHitResult(
        PlateAppearanceResult result, IReadOnlyList<RunnerMove> moves, int needRuns)
    {
        var batterBases = result switch
        {
            PlateAppearanceResult.Single => 1,
            PlateAppearanceResult.Double => 2,
            PlateAppearanceResult.Triple => 3,
            _ => 0,
        };
        if (batterBases == 0 || needRuns < 1) return result;
        var scorers = new List<RunnerMove>();
        foreach (var m in moves)
            if (m.ToBase >= 4 && !m.Out) scorers.Add(m);
        if (scorers.Count < needRuns) return result;
        scorers.Sort((a, b) => b.FromBase.CompareTo(a.FromBase));
        var credited = Math.Min(batterBases, 4 - scorers[needRuns - 1].FromBase);
        return credited switch
        {
            <= 1 => PlateAppearanceResult.Single,
            2 => PlateAppearanceResult.Double,
            _ => PlateAppearanceResult.Triple,
        };
    }

    /// <summary>
    /// 打席の絵の送球へ逸れを載せる（issue #859。<see cref="Match.Timeline.ThrowScatterAssigner"/>）。判定が引いた逸れは
    /// 同じ塁へ向かう送球へ、判定の無い送球は試合の乱数を進めない別の流れ（<see cref="IRandomSource.Fork"/>）から。
    /// <paramref name="salt"/> はその打席・その絵で流れを変えるための値（同じ値なら同じ逸れ＝決定論）。
    /// </summary>
    private static Match.Timeline.PlayTimeline? WithThrowScatter(
        Match.Timeline.PlayTimeline? timeline, IEnumerable<Match.Timeline.ThrowScatterAssigner.JudgedThrow> judged,
        TeamState defense, GameContext ctx, IRandomSource rng, ulong salt)
    {
        if (timeline is null) return null;
        return Match.Timeline.ThrowScatterAssigner.Assign(
            timeline, judged, ctx.Field,
            role => role is { } r && defense.PlayerAtPosition(r) is { } pl
                ? pl.ToFielder(ctx.Baserunning.AbilityEffect).ThrowAccuracy
                : 50,
            rng.Fork(0x859_0000_0000UL ^ salt),
            ctx.Fielding, ctx.Baserunning);
    }

    /// <summary>
    /// 半イニングの頭（issue #1641・PlayHalfSteps 分割の第一弾）: 守備側の半回頭の継投判断、タイブレーク／
    /// 場面ジャンプの走者・アウト・カウントの座席、守備固め・守備位置入替、1球指示予約の掃除をまとめる。
    /// PlayHalfSteps のインラインをそのまま切り出しただけで、RNG消費の順序・回数・結果は一切変えない。
    /// </summary>
    private static (bool TieBreak, int PendingBalls, int PendingStrikes) InitializeHalfInning(
        GameProgress p, TeamState offense, TeamState defense, GameContext ctx, IRandomSource rng,
        int inning, bool isTop, BaseState bases, Dictionary<Player, Player> responsible, ref int outs)
    {
        // 前の半回の最後の打席で続けられなくなった選手を、ほかの采配より先に代える（issue #3305）。
        ReplaceForcedOut(p, ctx, rng, inning, isTop);

        // イニング頭は投手が落ち着いて入り直す（動揺はイニングを跨がない）。
        defense.ClearRattled();
        offense.NoteClock(inning);
        defense.NoteClock(inning);

        // 守備に就く半回の頭の継投（issue #1052・2026-11-17 ユーザー確認）。3アウト直後には継投を判断せず
        // （MaybeChangePitcher の outs>=3 は素通り）、ここ＝最初の打者を迎える前・この半回の乱数を引く前で判断する。
        // ①攻撃中に投手へ代打を送っていたら、その代打がそのまま投手に就く（投手不在のまま半回を始めない）。
        // ②続けて継投判断（回の頭から新しい投手）。チーム最初の守備（1回）は先発の頭なので判断しない。
        if (defense.TakeMoundFromPinchHitter()) p.RecordPitchingChange(defense, isTop);
        if (inning > 1)
            MaybeChangePitcher(p, defense, offense, ctx, rng, inning, isTop, p.Log.Count, runsThisHalf: 0, outs: 0, halfHead: true);

        // タイブレーク（設計書09 §7）: 無死一・二塁＋前打席からの継続打順で開始。
        var tieBreak = ctx.TieBreakEnabled && inning >= ctx.TieBreakStartInning;
        if (tieBreak)
        {
            bases.Second = offense.PreviousBatter(2);
            bases.First = offense.PreviousBatter(1);
        }

        // 場面ジャンプ（設計書17 §3.4）: 最初の半イニングだけ、宣言された塁・アウト・カウントから始める。
        // タイブレークより後に置く＝両方指定されたらシナリオの宣言が勝つ（デバッグの意図が最優先）。
        var pendingBalls = 0;
        var pendingStrikes = 0;
        if (p.ConsumeScenarioStart() is { } seeded)
        {
            outs = seeded.Outs;
            // 走者はタイブレークと同じ流儀で「直前の打者たち」を置く（誰を置くかを宣言せずに済ませる割り切り）。
            // 走者を1人も宣言せず、かつタイブレークの回なら、エンジンが置く無死一・二塁をそのまま残す
            // （タイブレークの回に走者なしで始まる局面は実戦に無い＝「走者を置かずにエンジンの配線を通す」ための口）。
            if (!tieBreak || seeded.OnFirst || seeded.OnSecond || seeded.OnThird)
            {
                bases.Third = seeded.OnThird ? offense.PreviousBatter(3) : null;
                bases.Second = seeded.OnSecond ? offense.PreviousBatter(2) : null;
                bases.First = seeded.OnFirst ? offense.PreviousBatter(1) : null;
            }
            pendingBalls = seeded.Balls;
            pendingStrikes = seeded.Strikes;
            // 半回頭の ClearRattled の後に注ぐ（先に注ぐと消える）。守備側投手が動揺した状態で始める（issue #1178）。
            if (seeded.PitcherRattled) defense.StartRattled();
        }
        // タイブレーク／場面ジャンプで最初から塁にいる走者は、この半イニングの頭の投手の責任にする。
        if (bases.First is { } seededFirst) responsible[seededFirst] = defense.CurrentPitcher;
        if (bases.Second is { } seededSecond) responsible[seededSecond] = defense.CurrentPitcher;
        if (bases.Third is { } seededThird) responsible[seededThird] = defense.CurrentPitcher;

        // 盗塁死などで打席の途中に終わった回の指示を、次の攻撃へ持ち越さない（issue #3521）。三塁に走者がいる所から始まる場面
        // （シナリオの途中開始）だけは、1球目の前に押した指示を残す。
        if (!ContactPlayRules.IsAvailable(bases.Third is not null, outs)) offense.SetContactPlay(false);
        offense.SetPitchSit(PitchSit.None);   // 狙い球（issue #3683）も同じ

        // 局面スナップショットを半回の頭で更新する（issue #2467）。更新が打席の決着と半回の終わりだけだと、最初の窓
        // （タイブレークの先頭打者の1球目の前）で塁・アウト・表裏が前の半回の「3アウト」のまま残り、交代パネルが
        // 塁上の走者を出さない。走者を置いた後・最初の窓を開く前に入れる（観測のみ・乱数を使わない）。
        // 読み側（IsOnOffense 等）は「3アウト＝次の半回の攻守」を見ていたので、頭で outs<3・今の表裏を入れても同じ攻守を返す。
        p.CurrentBases = bases;
        p.CurrentOuts = outs;
        p.CurrentIsTop = isTop;

        // 守備固め（設計書09 §6）: イニング頭に守備側が控えを起用。控え空/無指示なら素通り＝従来一致。
        MaybeDefensiveSub(defense, offense, ctx, rng, inning, isTop, p.Log.Count, bases);

        // 守備位置の入替（設計書09 §2.3, issue #255）: 交代を挟んだ後の並びに対して組み替える。
        // 既定Brain（Standard／無指示）は常に「動かさない」を返すので従来一致。
        MaybeDefenseSwap(defense, offense, ctx, rng, inning, isTop);

        // DH解除（設計書09 §6, issue #1492）: 守備位置を固めた後の並びに対して判断する。
        // 既定Brain（Standard／無指示）は常に「解除しない」を返すので従来一致。
        MaybeReleaseDh(defense, offense, ctx, rng, inning, isTop);

        // issue #619: 1球指示の予約は半回をまたがない。盗塁死が3アウト目になった球は
        // 予約を消費しないまま半回が終わる（stealEndedHalf）ため、消さないと次の攻撃回の
        // 先頭打者へ持ち越される。予約は「押した次の1球」の寿命なので、ここで捨てるのが正しい。
        // 読み書きのみで乱数を消費しない＝無指示のシム・統計帯は不変。
        offense.SetPendingPitchBattingOverride(null);
        offense.SetPendingSteal(null, StealTarget.Second);
        offense.ConsumePendingOffensiveSign();
        defense.SetPendingPitchDefenseOverride(null, null);
        // issue #2471: 申告敬遠・ウエストの予約も半回をまたがない。3アウト目になる球（盗塁死・挟殺）を描いている間に
        // 押された予約は、守備だったチームに残ったまま次の半回で「次に守る回の先頭打者」へ効いてしまう。予約は
        // 押した側（直前の半回の守備側＝いまの攻撃側）に積まれているので、両チームとも捨てる。最初の窓は掃除の後に開く＝
        // 窓で押した予約は消えない（再生も窓の決定は Pitch 窓で当てる）。読み書きのみで乱数を使わない。
        offense.SetPendingIntentionalWalk(false);
        offense.SetPendingPitchout(false);
        defense.SetPendingIntentionalWalk(false);
        defense.SetPendingPitchout(false);
        // 際どい所（issue #872→#1473）はほかの構えと同じく解除するまで続く＝半回をまたいで残す（ここでは下ろさない）。

        return (tieBreak, pendingBalls, pendingStrikes);
    }

    /// <summary>
    /// 実効能力の構築（issue #1641・PlayHalfSteps 分割の第一弾）: 疲労→調子→スキル→プレッシャー（主将/動揺/
    /// 伝令/相性/勢い）を純関数の連鎖で適用する。乱数は一切消費しない。打席頭と、采配窓で継投・代打が入った
    /// ときの束縛し直し（RebindMatchup）の両方からこの1関数を呼ぶ＝式は一箇所にしかない。
    /// </summary>
    private static (PitcherAttributes Pitcher, BatterAttributes BatterBase, SkillPlayMods PlayMods) BuildEffectiveMatchup(
        GameContext ctx, Player currentPitcher, TeamState defense, FatigueCoefficients fatigue,
        Player batter, TeamState offense, int inning, BaseState bases, int pressureIdx,
        int offenseExtraPressure, int defenseExtraPressure, double offenseMorale, double defenseMorale,
        int offenseMomentum, int defenseMomentum)
    {
        // 表示→物理の効き（設計書21）: 投手は制球・キレを Lv で寝かせる（球速の反応は PitchSelection・スタミナは据え置き）。
        var pit = PitchingFatigue.Effective(
            ctx.Batting.AbilityEffect.Pitcher(currentPitcher.Pitching), defense.FatiguePitches, fatigue,
            defense.EffectiveBaseStamina(currentPitcher));
        // 調子・当日の出来（設計書02 §3.3/§3.3b）。
        pit = Players.FormModel.ApplyPitcher(pit, currentPitcher.Condition, defense.DayFormOf(currentPitcher), ctx.Form);
        // 表示→物理の効き（設計書21）は ToBatter の中＝ここが打者側の唯一の入口。
        var bat = Players.FormModel.ApplyBatter(batter.ToBatter(ctx.Batting.AbilityEffect), batter.Condition, offense.DayFormOf(batter), ctx.Form);

        // スキル（設計書10）: 目慣れ/尻上がり/打者一巡は試合内の登板・打席累積で効く。行動特性・球質は playMods へ。
        // 立ち上がり難はイニング、火消しは途中登板（この試合で継投済みなら、いまの投手は先発でないとみなす。ただしコンバート継投（issue #235）の後は
        // 先発がマウンドへ戻れるので、厳密には CurrentPitcherIsStarter と一致しない）、つなぎの打撃は走者の有無で効く（issue #907）。
        var priorPa = offense.PriorPlateAppearances(batter);
        var priorBf = defense.PriorBattersFaced(currentPitcher);
        var inRelief = defense.PitcherChanges > 0;
        bat = SkillModel.ApplyBatter(bat, batter.Skills, priorPa, ctx.Skills);
        pit = SkillModel.ApplyPitcher(pit, currentPitcher.Skills, priorBf, ctx.Skills, inning, inRelief);
        var mods = SkillModel.PlayMods(batter.Skills, currentPitcher.Skills, priorBf, ctx.Skills,
            inning, inRelief, runnersOn: bases.RunnerCount > 0);

        // チャンス○×（得点圏）・ピンチ○×（得点圏 or 終盤の接戦）: プレッシャー倍率の振れに掛かる側
        // （設計書10 §0.1・issue #907）。場面外・スキルなしは None＝従来と1ビットも変わらない。
        var risp = bases.Second is not null || bases.Third is not null;
        var pinch = risp || (inning >= ctx.Pressure.LateInningFrom
                             && Math.Abs(offense.Runs - defense.Runs) <= ctx.Pressure.CloseScoreDiff);
        var batterTrait = risp ? SkillModel.BatterPressureTrait(batter.Skills) : PressureTrait.None;
        var pitcherTrait = pinch ? SkillModel.PitcherPressureTrait(currentPitcher.Skills) : PressureTrait.None;

        // 実効ミート・制球に掛かる倍率（プレッシャー→主将→動揺→伝令→相性→勢い）は double のまま掛け合わせ、
        // 最後に1回だけ整数へ丸める（段ごとに丸めると 制球50×1.008＝50.4→50 のように小さな効きが消え、順序でも結果が変わる・issue #1241）。
        // 倍率の順序・乱数不使用は従来のまま。

        // プレッシャー×精神力（設計書02 §3）: 緩和=伝令、負側増幅=疲労・動揺。精神力50なら恒等。
        var pitcherFatigueOver = defense.FatiguePitches > defense.EffectiveBaseStamina(currentPitcher);
        var pitMul = PressureModel.Multiplier(
            ctx.Batting.AbilityEffect.Phys(currentPitcher.Mental), PressureModel.WithSideBonus(pressureIdx, defenseExtraPressure, ctx.Pressure), ctx.Pressure,
            defense.MitigationFor(offense: false, ctx.Tactics, ctx.Skills), pitcherFatigueOver,
            defense.PitcherRattled ? ctx.Tactics.RattledNegativeAmplify : 1.0, pitcherTrait, ctx.Skills,
            defenseMorale);
        var batMul = PressureModel.Multiplier(
            ctx.Batting.AbilityEffect.Phys(batter.Mental), PressureModel.WithSideBonus(pressureIdx, offenseExtraPressure, ctx.Pressure), ctx.Pressure,
            offense.MitigationFor(offense: true, ctx.Tactics, ctx.Skills), trait: batterTrait, skills: ctx.Skills,
            moraleMitigation: offenseMorale);

        // 主将（設計書09 §8.1, issue #860 A）: 在場なら常時チーム全員を底上げ。退場すると次打席で消える。
        // ベンチでも底上げの3割（CaptainBenchFactor）は残る＝Bの伝令ボーナスと両取り可（2026-11-10 監督決定）。
        // 精神力に関係なく効く＝プレッシャーのMultiplierとは別枠（恒等倍率1.0が既定）。
        pitMul *= defense.CaptainPresenceMultiplier(ctx.Tactics, ctx.Skills);
        batMul *= offense.CaptainPresenceMultiplier(ctx.Tactics, ctx.Skills);

        // 動揺と伝令の手応え（issue #714）。どちらも精神力に関係なく効く＝伝令を送る意味が見える大きさ。
        // 動揺: 制球が落ちる。伝令の効果窓: 守備=制球／攻撃=ミートが上がる（大一番ほど・采配と素直さで増減）。
        // 伝令役がベンチの主将なら通常上限1.4を超える（issue #860 B・TimeoutMessenger.Factor）。スタメンの主将は上乗せなし（#2305）。
        // 乱数は使わない＝RNG列は不変（結果は効果の分だけ変わる）。
        if (defense.PitcherRattled && ctx.Tactics.RattledControlPenalty > 0.0)
            pitMul *= 1.0 - ctx.Tactics.RattledControlPenalty;
        if (defense.DefenseCalmPa > 0)
            pitMul *= PressureModel.CalmMultiplier(pressureIdx,
                defense.TimeoutSense(ctx.Tactics.TimeoutSenseNeutral),
                ctx.Personalities.CoachingReceptivity(currentPitcher.Receptiveness), ctx.Tactics,
                TimeoutMessenger.Factor(defense.DefenseMessenger, currentPitcher, toPitcher: true,
                    ctx.Tactics, ctx.Personalities, defense.DefenseMessengerIsBenchCaptain ? defense.DefenseMessenger : null,
                    ctx.Batting.AbilityEffect.DeltaInt)
                // 結束（設計書23 §3.4）: 伝令の効きに 1 + c1×(U−50)/50。U=50 で恒等。
                * Cohesion.MessengerMultiplier(defense.CohesionValue(ctx.Cohesion), ctx.Cohesion));
        if (offense.OffenseCalmPa > 0)
            batMul *= PressureModel.CalmMultiplier(pressureIdx,
                offense.TimeoutSense(ctx.Tactics.TimeoutSenseNeutral),
                ctx.Personalities.CoachingReceptivity(batter.Receptiveness), ctx.Tactics,
                TimeoutMessenger.Factor(offense.OffenseMessenger, batter, toPitcher: false,
                    ctx.Tactics, ctx.Personalities, offense.OffenseMessengerIsBenchCaptain ? offense.OffenseMessenger : null,
                    ctx.Batting.AbilityEffect.DeltaInt)
                * Cohesion.MessengerMultiplier(offense.CohesionValue(ctx.Cohesion), ctx.Cohesion));

        // チームの勢い（issue #863）: 格上撃破・サヨナラ・終盤の逆転勝ちで上がった段階ぶん、
        // 攻撃側はミート・守備側は制球に小さな倍率をかける（伝令の落ち着きと同じ経路）。乱数不使用。
        // 段階0（AI校・裏試合・統計シムは常にこちら）なら恒等＝帯不変。
        // バッテリーの相性（設計書23 §2.4）: ピンチ（プレッシャー指数が高い場面）だけ制球に倍率（pinch_control_per_k=0.20＝最大+20%）。
        // 勢い（#863・最大+6%）より大きい（Q52 で引き上げ）。K=0・圧が低い場面では恒等。乱数不使用。
        pitMul *= BatteryChemistry.PinchControlMultiplier(
            defense.BatteryK(currentPitcher, ctx.Chemistry), pressureIdx, ctx.Pressure.MaxIndex, ctx.Chemistry);

        if (offenseMomentum > 0) batMul *= MomentumModel.Multiplier(offenseMomentum, ctx.Momentum);
        if (defenseMomentum > 0) pitMul *= MomentumModel.Multiplier(defenseMomentum, ctx.Momentum);

        pit = PressureModel.ApplyPitcher(pit, pitMul);
        bat = PressureModel.ApplyBatter(bat, batMul);

        return (pit, bat, mods);
    }

    /// <summary>
    /// スクイズの打席が犠打になるか（issue #3064・規則 9.08(b)）。2アウト前に限る。成功（<see cref="BuntResult.SacrificeSuccess"/>）に加え、
    /// 本塁へ投げて間に合わず三塁走者が生還した形（<see cref="BuntResult.FieldersChoice"/>＝打者は一塁で普通にアウトにできた形）も犠打で、
    /// 打数に入れない（送りバントの封殺失敗と同じ規則）。元の結果が内野安打（<see cref="BuntResult.InfieldHit"/>）の形は安打のまま。
    /// 本塁へ投げずに別の塁で封殺した形（ForceOutAtSecond 等）は、これまでどおり犠打にしない（FC として打数）。
    /// </summary>
    internal static bool IsSqueezeSacrifice(BuntResult bunt, int runs, int outsBefore)
        => outsBefore < 2 && (bunt == BuntResult.SacrificeSuccess || (bunt == BuntResult.FieldersChoice && runs > 0));

    /// <summary>バント処理の送球の行き先（塁番号）。結果から決まる（封殺の塁／それ以外は一塁）。</summary>
    private static int BuntThrowBase(BuntResult bunt, BuntResolver.BuntFielding? fielding = null)
        => bunt.ForceBase() is var b and > 0 ? b
            : bunt == BuntResult.InfieldHit && fielding is { ForceAttemptBase: > 0 } f ? f.ForceAttemptBase : 1;

    /// <summary>
    /// 成績画面の物理データ（設計書06 §3.2b）: 打球の初速・角度・本塁打の飛距離と、投げた球の球速を控える。
    /// 1球ごとの解決済みの値の写しを積むだけ＝乱数・判定に触れない観測専用。
    /// </summary>
    private static void RecordPhysicalStats(
        TeamState offense, TeamState defense, Player pitcher, Player batter,
        IReadOnlyList<AtBat.PitchRecord>? pitchLog, Match.Fielding.FieldingPlay? play)
    {
        if (pitchLog is not { Count: > 0 }) return;
        foreach (var pr in pitchLog) defense.RecordPitchSpeed(pitcher, pr.VelocityKmh);
        var last = pitchLog[^1];
        if (last.Kind != PitchKind.InPlay || last.BattedBall is not { } ball) return;
        double? hrDistance = play is { Result: Match.Fielding.BattedBallResult.HomeRun } ? play.RangeM : null;
        offense.RecordBattedBall(batter, ball, hrDistance);
    }

    /// <summary>速報・成績・動揺・伝令窓・投手との対戦回数（慣れ）の更新（共通後処理）。動揺・伝令の残り・慣れは以降の打席の結果に効くので、省略や順序の変更をしない。</summary>
    private static void FinishPlateAppearance(
        TeamState offense, TeamState defense, Player pitcher, Player batter,
        PlateAppearanceResult result, int runs, int outsThisPa, int pitches,
        int inning, bool isTop, List<PlayLogEntry> log, GameContext ctx,
        Match.Timeline.PlayTimeline? timeline = null,
        int outsBefore = 0,
        bool baseFirstBefore = false, bool baseSecondBefore = false, bool baseThirdBefore = false,
        bool baseFirstAfter = false, bool baseSecondAfter = false, bool baseThirdAfter = false,
        int batterOrder = 0,
        IReadOnlyList<AtBat.PitchRecord>? pitchLog = null,
        Player? errorFielder = null,
        Match.Field.FieldPosition errorRole = default,
        bool isSacFly = false,
        int unearnedRuns = 0,
        Match.Fielding.FieldingPlay? play = null,
        int midPaCommitted = 0,
        bool isSacBunt = false,
        int? pitcherRuns = null,
        int? rbi = null,
        bool intentionalWalk = false,
        IReadOnlyList<MidPlateAppearanceChange>? changes = null,
        IReadOnlyList<Match.Field.FieldPosition>? throwErrors = null,
        Match.Fielding.FieldingErrorKind? errorKind = null,
        Player? strikeoutOwner = null,
        bool runnerOutEndedHalf = false)
    {
        // 走塁中の悪送球の失策（issue #2327）: 送球者の守備位置ごとに1つ。
        var throwErrorLines = new List<ThrowErrorRecord>();
        if (throwErrors is not null)
            foreach (var role in throwErrors)
            {
                var thrower = defense.PlayerAtPosition(role);
                defense.RecordFieldingError(thrower, role);
                throwErrorLines.Add(new ThrowErrorRecord(role, thrower?.SourceId));
            }
        // 打球の処理の帰属（FieldedBy と同じ規則: 失策では失策を犯した野手）。打球の守備解決が無い失策出塁（送りバントの
        // 封殺の送球が抜けた・issue #2360）は、呼び出し側が渡した失策の野手と種類を記録に載せる＝分析の記録が野手なしにならない。
        var fieldedBy = play?.ErrorFielderRole ?? play?.FielderRole
            ?? (result == PlateAppearanceResult.ReachedOnError && errorFielder is not null ? errorRole : null);
        var loggedErrorKind = play?.ErrorKind ?? errorKind;
        if (result.IsHit()) offense.AddHit();
        // 外野手のファンブル（issue #811）は安打のまま失策も記録する＝「安打＋失策」の両立。
        if (result == PlateAppearanceResult.ReachedOnError
            || play?.ErrorKind == Match.Fielding.FieldingErrorKind.Fumble)
        {
            defense.RecordFieldingError(errorFielder, errorRole);
        }
        // 2ストライクから代打に替わった打席の三振は退いた打者の記録（規則 9.15(b)・issue #3064）。個人成績（打席・打数・三振）だけを
        // 付け替え、打席の記録（PlayLogEntry の打者・分析の記録）は実際に打席を終えた代打のまま（球を見た打者の記録として残す）。
        offense.RecordBatting(result == PlateAppearanceResult.Strikeout && strikeoutOwner is not null ? strikeoutOwner : batter,
            result, rbi ?? runs, isSacFly, isSacBunt);
        offense.RecordMatchup(batter, pitcher);   // 慣れの蓄積（設計書02 §2.3b）
        RecordPhysicalStats(offense, defense, pitcher, batter, pitchLog, play);
        // 打席確定球の球種（issue #180）: インプレーで終わった打席のみ末尾の PitchRecord が決め球。
        PitchType? decisivePitch = pitchLog is { Count: > 0 } pl && pl[^1].Kind == PitchKind.InPlay
            ? pl[^1].PitchType
            : null;
        // pitcherRuns＝この打席の投手に付ける失点（引き継ぎ走者の分は呼び出し側が責任投手へ付けた後）。
        // 省略時は runs 全部＝走者の由来を持たない経路（バント等・得点なし）向け。
        defense.RecordPitching(pitcher, result, pitcherRuns ?? runs, outsThisPa, pitches - midPaCommitted, decisivePitch, unearnedRuns);
        // 動揺からの立ち直り（設計書23 §2.4）: 相性 K が高いバッテリーは自然回復に要るアウトが1つ少ない。
        // 結束（設計書23 §3.4）: 動揺の発生閾値に ±1 の段（U≥70 で動揺しにくく、U<30 でしやすい）。
        defense.NotePitchingResult(result, Math.Max(1, ctx.Tactics.RattledThresholdFor(ctx.Batting.AbilityEffect.Phys(pitcher.Mental))
                + Cohesion.RattledThresholdStep(defense.CohesionValue(ctx.Cohesion), ctx.Cohesion)),
            outsThisPa, BatteryChemistry.RecoveryOuts(ctx.Tactics.RattledRecoveryOuts,
                defense.BatteryK(pitcher, ctx.Chemistry), ctx.Chemistry),
            Math.Max(runs, offense.Runs - offense.PaStartRuns));
        defense.NoteBatteryOuts(pitcher, outsThisPa);
        defense.NoteFieldingOuts(pitcher, outsThisPa);
        offense.TickOffenseCalm();
        defense.TickDefenseCalm();
        log.Add(new PlayLogEntry(inning, isTop, batter.Name, result, runs, timeline,
            pitches, outsBefore,
            baseFirstBefore, baseSecondBefore, baseThirdBefore,
            baseFirstAfter, baseSecondAfter, baseThirdAfter,
            batterOrder,
            batter.SourceId, batter.Bats, batter.Position,
            pitcher.SourceId, pitcher.Name, pitcher.Throws,
            batter.UniformNumber, pitcher.UniformNumber,
            pitchLog,
            batter.ConditionValue, pitcher.ConditionValue,
            // 打球観測（本日成績の略記列用）: 既に確定した FieldingPlay の値を写すだけ＝判定・乱数順・digest不変。
            // ⚠ 失策の記録は「処理した野手」ではなく「失策を犯した野手」に付く。トンネル（issue #632）は
            // 球を回収するのが外野手なので、ErrorFielderRole を優先しないと「左失」（＝外野失策）になる。
            fieldedBy, play?.IsFly ?? false, play?.Class, play?.BearingDeg,
            outsThisPa, isSacFly, isSacBunt,
            loggedErrorKind, play?.WildThrowScatterM, play?.RecoveredThrowScatterM is not null,
            // issue #1014: 本塁打のフェンス上の通過高さ（写すだけ＝判定・乱数順・digest不変）。
            play?.FenceCrossHeightM,
            intentionalWalk)
        {
            // 投法の写し（3D の腕の振り・issue #1974）。判定・乱数順・digest不変。
            PitcherStyle = pitcher.Pitching.Style,
            BatterLegLift = BatterLegLifts.For(batter),
            // 走塁中の悪送球の失策（issue #2327）。
            ThrowErrors = throwErrorLines,
            RunnerOutEndedHalf = runnerOutEndedHalf,
            // 分析用の写し（設計書24 §9・issue #1908）。
            LandingX = play?.LandingX,
            LandingZ = play?.LandingZ,
            RangeM = play?.RangeM,
            HangTimeSeconds = play?.HangTimeSeconds,
            FoulFly = play?.FoulFly ?? false,
            MixupBy = play?.MixupBy,
            MixupWith = play?.MixupWith,
            InfieldFly = play?.InfieldFlyCallAtSeconds is null ? InfieldFlyCall.None : play.InfieldFlyDropped ? InfieldFlyCall.Dropped : InfieldFlyCall.Caught,
            ErrorThrowBase = result == PlateAppearanceResult.ReachedOnError
                && play is { ErrorKind: Match.Fielding.FieldingErrorKind.Throw or Match.Fielding.FieldingErrorKind.Receive }
                ? play.ErrorThrow?.Base ?? 1 : null,
            FieldedBySourceId = fieldedBy is { } pos ? defense.PlayerAtPosition(pos)?.SourceId : null,
            AverageMarginSeconds = play?.AverageMarginSeconds,
            AverageResponsible = play?.AverageResponsible,
            AverageResponsibleSourceId = play?.AverageResponsible is { } avgPos ? defense.PlayerAtPosition(avgPos)?.SourceId : null,
            OffenseRunsBefore = offense.Runs - runs,   // 得点は呼び出しの前に加算済み
            DefenseRunsBefore = defense.Runs,
            Rbi = rbi ?? runs,
            Changes = changes ?? Array.Empty<MidPlateAppearanceChange>(),
        });
    }

    /// <summary>記録に載せる選手の写し（観測専用）。</summary>
    private static SubstitutionPlayer PlayerRef(Player player) => new(player.SourceId, player.UniformNumber, player.Name);

    // 丸めない（issue #1631）: エンドラン・チャンスの倍率は、ここに届くまでの実効ミート・パワー・弾道
    // （プレッシャー等の倍率chain）がすでに丸めていない double。ここで int に丸めると小さな効きが消える。
    private static double ClampAbility(double v) => Math.Clamp(v, 1.0, 100.0);

    /// <summary>外野手か（フェンス激突の対象判定用）。</summary>
    private static bool IsOutfield(Match.Field.FieldPosition pos)
        => pos is Match.Field.FieldPosition.LeftField
               or Match.Field.FieldPosition.CenterField
               or Match.Field.FieldPosition.RightField;

    /// <summary>
    /// バックホームを描く相手を走者レッグから選ぶ（設計書12 §3, F2 Slice D＋#7）。
    /// <c>outAtHome</c>＝本塁で憤死した走者、<c>safeAtHome</c>＝生還した走者（複数なら最後に還る走者）。
    /// <para>生還は**判定で得点が記録されたときだけ**数える（issue #780）。2アウトのフライアウトでは塁上の
    /// 走者を「打った瞬間にスタートし捕球で止まる」レッグで描く（#299）ので、滞空が長いと三塁走者の
    /// レッグが捕球前に本塁へ届く。レッグの終点だけで拾うと、3アウトでプレーが終わっているのに
    /// 外野手が本塁へ送球する絵になっていた。</para>
    /// </summary>
    internal static (Match.Timeline.RunnerLeg? OutAtHome, Match.Timeline.RunnerLeg? SafeAtHome) FindHomeArrivals(
        Match.Timeline.PlayTimeline timeline, IReadOnlyList<RunnerMove> moves)
    {
        var scored = false;
        foreach (var m in moves)
            if (m.ToBase == 4 && !m.Out) { scored = true; break; }

        Match.Timeline.RunnerLeg? safeAtHome = null;
        foreach (var leg in timeline.Runners)
        {
            var toHome = Math.Abs(leg.To.X) < 0.5 && Math.Abs(leg.To.Z) < 0.5;
            if (!toHome) continue;
            if (leg.OutAtEnd) return (leg, null);
            if (!scored) continue;
            // 複数生還するプレーでは**最後に還る走者**に送球を合わせる（issue
            // match-picture-vs-safe-out-verdict）。走者レッグは三塁走者→二塁走者→一塁走者の順に
            // 積まれるので、先に見つかったものを採ると<b>いちばん早く還る走者</b>に固定され、
            // 後から還る走者は捕手がボールを持ったあとに悠々とホームインする絵になっていた
            // （実測 300試合で189件・中央値0.82秒・最大1.76秒の先着）。外野返球の枝と同じ形。
            if (safeAtHome is null || leg.T1 > safeAtHome.T1) safeAtHome = leg;
        }
        return (null, safeAtHome);
    }

    /// <summary>
    /// 本塁のタッチの勝負に勝って還った走者の、送球の逸れ（issue #3550）。勝負をしていない生還・悪送球（後ろへ抜けた球）は null
    /// ＝絵は従来の秒のまま。
    /// </summary>
    private static Match.Fielding.ThrowScatterModel.Scatter? SafeAtHomeScatter(IReadOnlyList<RunnerMove> moves)
        => moves.Any(m => m.WildThrowBy is not null) ? null : moves.LastOrDefault(m => m.ToBase == 4 && !m.Out && m.ThrowScatter is not null)?.ThrowScatter;

    /// <summary>本塁の勝負に勝って還った走者の、判定の上での生還の見込み。選ぶ走者は <see cref="SafeAtHomeScatter"/> と同じ。</summary>
    private static double? SafeAtHomeChance(IReadOnlyList<RunnerMove> moves)
        => moves.Any(m => m.WildThrowBy is not null) ? null : moves.LastOrDefault(m => m.ToBase == 4 && !m.Out && m.HomeSafeChance is not null)?.HomeSafeChance;

    /// <summary>
    /// 本塁以外（三塁等）で憤死した走者がこの打球にいるか（issue
    /// outfield-hit-home-safe-and-third-out-throw-missing）。<see cref="BaserunningModel"/> は1プレー1送球
    /// （<c>outThrowUsed</c>）なので、本塁以外で憤死した走者がいれば実際の送球はそちらへ行っており、
    /// 本塁への安全な生還は無条件（送球なし）だったということになる。
    /// </summary>
    private static bool HasOutAtOtherBase(IReadOnlyList<RunnerMove> moves)
    {
        foreach (var m in moves)
            if (m.Out && m.ToBase != 4) return true;
        return false;
    }

    /// <summary>
    /// 継投判断（設計書11 §4, issue #209）。打席境界ごとに呼ぶ。采配Brainがあれば <see cref="ITacticsBrain.CallPitchingChange"/>
    /// に委ね（Standard＝従来の疲労球数トリガーそのまま／AI＝高度トリガー＋三層を被せる）、無指示（Brain=null）なら
    /// 従来の engine 直判定を完全に踏襲する（＝帯不変）。判断RNGは専用Forkストリームで引くため試合結果RNGを進めない
    /// （不変条件#2・裏試合帯不変）。采配AIは候補の一覧（<c>ReliefCandidatesForAi</c>）から指名する。
    /// <para>3アウト直後（<paramref name="outs"/>≥3）は判断しない＝攻守交代（issue #1052・2026-11-17 ユーザー確認）。
    /// 回の切れ目の継投は、そのチームが守備に就く半回の頭（<paramref name="halfHead"/>）で判断する。</para>
    /// </summary>
    private static void MaybeChangePitcher(
        GameProgress p, TeamState defense, TeamState offense, GameContext ctx, IRandomSource rng,
        int inning, bool isTop, int paIndex, int runsThisHalf, int outs, bool halfHead = false)
    {
        if (outs >= 3) return;
        defense.NoteInning(inning);
        var fatigue = defense.FatigueFor(ctx.Fatigue);
        var staminaTarget = defense.EffectiveBaseStamina(defense.CurrentPitcher);
        var fatigueTriggered = PitchingFatigue.ShouldRelieve(
            defense.CurrentPitcher, defense.FatiguePitches, fatigue, staminaTarget);
        var atWeekly = defense.CurrentPitcherAtWeeklyLimit();

        var changed = false;
        if (defense.Tactics is { } brain)
        {
            // 継投人選の候補＝控え全員＋在フィールドのレギュラー野手（issue #209 Phase B/C）。
            // 在フィールド野手が選ばれたら RelieveWith が投野交代で守備穴を backfill する。
            // 約束の見張り（設計書04 §2.4）: 登板させると約束を破る子は候補から外す（見張りが無ければ従来の候補そのもの）。
            var candidates = defense.ReliefCandidatesForAi(fatigue, inning);
            var sit = new PitchingChangeSituation(
                inning, ctx.RegulationInnings, outs,
                defense.Runs - offense.Runs, runsThisHalf, defense.PitcherRattled,
                fatigueTriggered, atWeekly, defense.FatiguePitches, staminaTarget,
                fatigue.RelievePitchMargin, candidates.Count > 0, candidates,
                // コンバート継投（issue #255 B-1）の判断材料。既定Brainは参照しない＝恒等。
                defense.CurrentPitcher, defense.CurrentLineup, SwappableSlotsOf(defense), defense.UsesDh,
                defense.PitcherChangedInInning(inning), defense.CurrentPitcherIsStarter);
            var forked = rng.Fork(halfHead ? ReliefHeadStreamId(inning, isTop, paIndex) : ReliefStreamId(inning, isTop, paIndex));
            if (brain.CallPitchingChange(sit, forked) is { } decision)
            {
                // ConvertTo 指定はコンバート継投＝元投手をその守備位置へ回して Reliever を登板（issue #255）。
                // Reliever 指定だけならその投手を指名（横断ランキング）。在フィールド野手なら投野交代で backfill。
                // どちらも null は engine 既定＝名簿順で最初の投手枠の控え（StandardTacticsBrain／無指示は常に null＝
                // 従来挙動と1ビットも変わらない＝帯不変）。
                changed = decision switch
                {
                    { Reliever: { } blocked } when defense.PromiseGuard?.BlocksPitching(blocked) == true
                        => defense.TryChangePitcherKeepingPromises(ctx.ReliefBackfill),
                    // 見張りがあるときは控えから守備を補充しない（補充の控えが約束の子になりうる）。無ければ従来どおり。
                    { ConvertTo: { } to, Reliever: { } r } => defense.ConvertPitcherAndRelieve(to, r)
                                                              || defense.RelieveWith(r, ctx.ReliefBackfill,
                                                                  allowBenchBackfill: defense.PromiseGuard is null),
                    { Reliever: { } reliever } => defense.RelieveWith(reliever, ctx.ReliefBackfill,
                        allowBenchBackfill: defense.PromiseGuard is null),
                    _ => defense.TryChangePitcherKeepingPromises(ctx.ReliefBackfill),
                };
            }
        }
        else if (!ctx.PlayerControlsPitcherChanges && (fatigueTriggered || atWeekly))
        {
            // PlayerControlsPitcherChanges が真の自校だけは何もしない：疲労のみ（fatigueTriggered）は
            // 目安に過ぎないので自動交代せずプレイヤーの采配権のまま、atWeekly はルール上の強制だが
            // engine で機械的に選ばず MatchProgression.PendingForcedPitcherChange 側で人選待ちにする。
            // 既定（false＝裏試合・統計シム・既存テスト）はここに来ず従来どおり1ビットも変わらない。
            changed = defense.TryChangePitcherKeepingPromises(ctx.ReliefBackfill);
        }

        // 交代が成立した時だけ観測ログへ積む（issue #209 表現。観測専用＝決定論・帯には影響しない）。
        if (changed) p.RecordPitchingChange(defense, isTop);
    }

    /// <summary>継投判断RNG用Fork streamId（issue #209）。1球采配/怪我/天候とは別saltで衝突を避ける。</summary>
    private static ulong ReliefStreamId(int inning, bool isTop, int paIndex)
        => 0xC0FFEE_2090_0000UL ^ ((ulong)(uint)inning << 32) ^ ((isTop ? 1UL : 0UL) << 31) ^ (ulong)(uint)paIndex;

    /// <summary>半回の頭の継投判断（issue #1052）のFork streamId。打席後の判断（<see cref="ReliefStreamId"/>）と
    /// 同じ (inning, isTop, paIndex) でも重ならないよう、どちらも使わない最上位ビットを立てる。</summary>
    private static ulong ReliefHeadStreamId(int inning, bool isTop, int paIndex)
        => ReliefStreamId(inning, isTop, paIndex) ^ (1UL << 63);

    /// <summary>1球采配（設計書15 §2.3）の判断RNG用Fork streamId。inning/半イニング/PA添字/球数から
    /// 決定論的に導出し、末尾に攻守を分けるsaltを混ぜる（同じ球でも攻撃側・守備側で別ストリーム）。</summary>
    private static ulong PitchStreamId(int inning, bool isTop, int paIndex, int pitchNumber, ulong salt)
        => salt ^ ((ulong)(uint)inning << 48) ^ ((isTop ? 1UL : 0UL) << 47)
                ^ ((ulong)(uint)paIndex << 16) ^ (ulong)(uint)pitchNumber;

    // ===== issue #1644: 采配の判断（半イニング頭・打席頭）は本流rngを直接引かず専用Forkストリームから引く。
    // 判断ロジックを変えても、Forkした側の消費量が変わるだけで本流の列・ほかの打席の結果は1ビットも動かない
    // （Fork() 自体は本流の状態を消費しない＝continuationは不変）。PitchStreamId と同じ (inning,isTop,paIndex) の
    // 詰め方を再利用し、pitchNumber は使わない（常に0）・salt だけ呼び先ごとに変えて重ならないようにする。

    private static ulong TacticsCallStreamId(int inning, bool isTop, int paIndex, ulong salt)
        => PitchStreamId(inning, isTop, paIndex, pitchNumber: 0, salt);

    /// <summary>外野手が弾かなかった場合の解き直しで、控えた乱数が足りないときに使う列（issue #3527）。本流は進めない。</summary>
    private static ulong FumbleReplayStreamId(int inning, bool isTop, int paIndex)
        => PitchStreamId(inning, isTop, paIndex, pitchNumber: 0, FumbleReplaySalt);

    private const ulong FumbleReplaySalt = 0xF0B1_3527_0000UL;

    /// <summary>送球エラーの打席で、守備がどこへ投げたかを先に解くときの列（issue #3568）。本流は進めない。</summary>
    private static ulong ThrowChoiceStreamId(int inning, bool isTop, int paIndex)
        => PitchStreamId(inning, isTop, paIndex, pitchNumber: 0, ThrowChoiceSalt);

    private const ulong ThrowChoiceSalt = 0x7420_3568_0000UL;
    private const ulong CallDefenseSalt = 0xCA1D_0000UL;          // 守備指示（CallDefense）
    private const ulong CallDefenseTimeoutSalt = 0xCA1D_7000UL;   // 守備伝令（CallDefenseTimeout）
    private const ulong CallOffenseTimeoutSalt = 0x0FFE_0000UL;   // 攻撃伝令（CallOffenseTimeout）
    private const ulong CallOffenseSalt = 0x0FF5_0000UL;          // 攻撃サイン（CallOffense）
    private const ulong CallContactPlaySalt = 0x3521_0000UL;      // ゴロゴー（CallContactPlay）
    private const ulong DefensiveSubSalt = 0xD5B0_0000UL;         // 守備固め（CallDefensiveSub, 半イニング頭）
    private const ulong PinchRunSalt = 0x91C2_0000UL;             // 代走（CallPinchRun）
    private const ulong PinchHitSalt = 0x91C3_0000UL;             // 代打（CallPinchHit）

    // ===== 選手交代（設計書09 §6, C-2）。控えが非空かつBrainありの時だけ判断＝既定オフで従来一致。 =====

    /// <summary>
    /// 守備側のイニング頭の守備固め判断。判断RNGは専用Forkストリームで引くため本流rngを進めない
    /// （issue #1644・不変条件#2）。<paramref name="paIndex"/> はこの半イニング開始時点の打席数
    /// （<c>p.Log.Count</c>）で、継投の半回頭判断（<see cref="ReliefHeadStreamId"/>）と同じ値を使うがsaltが別なので重ならない。
    /// </summary>
    private static void MaybeDefensiveSub(
        TeamState defense, TeamState offense, GameContext ctx, IRandomSource rng,
        int inning, bool isTop, int paIndex, BaseState bases)
    {
        if (defense.Tactics is null || defense.Reserves.Count == 0) return;
        var sit = SubSituationFor(defense, offense, ctx, inning, outs: 0, bases);
        var forked = rng.Fork(TacticsCallStreamId(inning, isTop, paIndex, DefensiveSubSalt));
        if (defense.Tactics.CallDefensiveSub(sit, forked) is { } d && defense.PromiseGuard?.BlocksEntry(d.Sub) != true)
        {
            defense.DefensiveSub(d.Out, d.Sub);
        }
    }

    /// <summary>
    /// 守備側のイニング頭の守備位置入替（コンバート）判断（issue #255, 設計書09 §2.3）。
    /// 交代回数を消費しない手なので<b>控えが居なくても</b>問い合わせる（守備固めと違い Bench 条件が無い）。
    /// 判断RNGは継投と同じく専用Forkストリームで引くため試合結果RNGを進めない（不変条件#2・裏試合帯不変）。
    /// 既定Brain（Standard／無指示）は常に null を返すので、従来の試合結果と1ビットも変わらない。
    /// </summary>
    private static void MaybeDefenseSwap(
        TeamState defense, TeamState offense, GameContext ctx, IRandomSource rng, int inning, bool isTop)
    {
        if (defense.Tactics is null) return;
        var sit = new Tactics.DefenseSwapSituation(
            inning, ctx.RegulationInnings, defense.Runs - offense.Runs,
            defense.CurrentLineup, SwappableSlotsOf(defense));
        var forked = rng.Fork(DefenseSwapStreamId(inning, isTop));
        if (defense.Tactics.CallDefenseSwap(sit, forked) is { } d)
        {
            defense.SwapDefensivePositions(d.SlotA, d.SlotB);
        }
    }

    /// <summary>
    /// 守備側のイニング頭のDH解除判断（issue #1492, 設計書09 §6）。DH制のときだけ問い合わせる。
    /// 判断RNGは専用Forkストリームで引くため試合結果RNGを進めない（不変条件#2・裏試合帯不変）。
    /// 既定Brain（Standard／無指示）は常に null を返すので、従来の試合結果と1ビットも変わらない。
    /// </summary>
    private static void MaybeReleaseDh(
        TeamState defense, TeamState offense, GameContext ctx, IRandomSource rng, int inning, bool isTop)
    {
        if (defense.Tactics is null || !defense.UsesDh) return;
        var sit = new Tactics.DhReleaseSituation(
            inning, ctx.RegulationInnings, defense.Runs - offense.Runs,
            defense.CurrentLineup, SwappableSlotsOf(defense), defense.DhSlot, defense.CurrentPitcher);
        var forked = rng.Fork(DhReleaseStreamId(inning, isTop));
        if (defense.Tactics.CallReleaseDh(sit, forked) is { } at)
        {
            defense.ReleaseDh(at);
        }
    }

    /// <summary>DH解除の判断RNG用Fork streamId（issue #1492）。継投・守備位置入替・1球采配・怪我とは別saltにする。</summary>
    private static ulong DhReleaseStreamId(int inning, bool isTop)
        => 0xD11E_1EA5_0000UL ^ ((ulong)(uint)inning << 32) ^ (isTop ? 1UL : 0UL);

    /// <summary>守備位置入替の判断RNG用Fork streamId（issue #255）。継投・1球采配・怪我とは別saltにする。</summary>
    private static ulong DefenseSwapStreamId(int inning, bool isTop)
        => 0xD3F5_5AA9_0000UL ^ ((ulong)(uint)inning << 32) ^ (isTop ? 1UL : 0UL);

    /// <summary>打順スロットごとの「守備位置を動かせるか」（投手枠・DH枠は false）。</summary>
    private static bool[] SwappableSlotsOf(TeamState team)
    {
        var flags = new bool[team.CurrentLineup.Count];
        for (var i = 0; i < flags.Length; i++) flags[i] = team.IsSwappableDefenseSlot(i);
        return flags;
    }

    /// <summary>
    /// 攻撃側の打席頭の代走・代打判断（代走が先＝走者を確定してから打者を替える）。判断RNGは専用Fork
    /// ストリームで引くため本流rngを進めない（issue #1644・不変条件#2）。
    /// </summary>
    private static void MaybeOffenseSubs(
        GameProgress p, TeamState offense, TeamState defense, GameContext ctx, IRandomSource rng,
        int inning, bool isTop, int outs, BaseState bases)
    {
        if (offense.Tactics is null || offense.Reserves.Count == 0) return;
        var paIndex = p.Log.Count;

        // 代走: 塁上の鈍足走者を速い控えへ。塁の参照も差し替える。
        if (offense.Tactics.CallPinchRun(
                SubSituationFor(offense, defense, ctx, inning, outs, bases),
                rng.Fork(TacticsCallStreamId(inning, isTop, paIndex, PinchRunSalt)))
            is { } r && offense.PromiseGuard?.BlocksEntry(r.Sub) != true
            && offense.PinchRunFor(r.Runner, r.Sub, out var inserted))
        {
            // 塁上の参照は engine が実際に打順へ入れた実体へ揃える（ここで組み直すと打順の実体とズレる）。
            if (bases.First == r.Runner) bases.First = inserted;
            else if (bases.Second == r.Runner) bases.Second = inserted;
            else if (bases.Third == r.Runner) bases.Third = inserted;
            // 代走は元走者の責任投手を引き継ぐ（issue inherited-runner-run-attribution）。
            if (inserted is not null) p.TransferRunnerResponsibility(r.Runner, inserted);
        }

        // 代打: 次打者を厚い控えへ（投手枠はStandard側で除外）。
        if (offense.Reserves.Count > 0
            && offense.Tactics.CallPinchHit(
                SubSituationFor(offense, defense, ctx, inning, outs, bases),
                rng.Fork(TacticsCallStreamId(inning, isTop, paIndex, PinchHitSalt)))
            is { } sub
            // 約束の見張り: 「代打を出さないで」のスタメンの打者へは送らない（途中出場の子は破りにならない・試合後の判定と同じ）／「1年夏は出さないで」の控えは出さない。
            && !(offense.PromiseGuard is { } guard
                 && (guard.BlocksEntry(sub)
                     || (guard.BlocksPinchHitFor(offense.PeekBatter()) && offense.StartedGame(offense.PeekBatter())))))
        {
            offense.PinchHitNext(sub);
        }
    }

    /// <summary>交代判断用の状況スナップショット（team 視点の得失点差）。</summary>
    private static SubstitutionSituation SubSituationFor(
        TeamState team, TeamState opponent, GameContext ctx, int inning, int outs, BaseState bases)
    {
        var upcoming = team.PeekBatter();
        var upcomingIsPitcher = !team.UsesDh && upcoming == team.CurrentPitcher;
        return new SubstitutionSituation(
            inning, ctx.RegulationInnings, outs, team.Runs - opponent.Runs,
            bases.First, bases.Second, bases.Third, upcoming, upcomingIsPitcher,
            team.CurrentLineup, team.EligibleReserves)
        {
            PitcherThrows = opponent.CurrentPitcher?.Throws,   // 左右の相性（プラトーン）判断用
            DefenseSlotSwappable = SwappableSlotsOf(team),
            DhPlayer = team.UsesDh ? team.CurrentLineup[team.DhSlot] : null,
        };
    }

    /// <summary>コールドゲーム（マーシールール）判定（設計書05 §1.3, OPEN-QUESTIONS Q18）。internal はテスト専用。</summary>
    internal static bool IsMercy(int inning, int away, int home, MercyRuleCoefficients c)
    {
        var diff = Math.Abs(home - away);
        return (inning >= c.EarlyInning && diff >= c.EarlyDiff) || (inning >= c.LateInning && diff >= c.LateDiff);
    }
}

/// <summary>
/// 試合進行の境界。打席が1つ完了した境界（PlateAppearance）と、1球ごとの境界（Pitch・設計書15）を持つ。
/// 伝令（Timeout）など打席途中の采配窓は、必要になれば <see cref="GameStepKind"/> へ足す。
/// </summary>
public enum GameStepKind
{
    /// <summary>打席が1つ確定した境界。</summary>
    PlateAppearance,

    /// <summary>
    /// 1球ごとの境界（カウント間サイン・伝令の采配窓, 設計書15 §2.2）。通常打席の各投球の「前」に yield される。
    /// yield は乱数を消費しないので、この境界を挟んでも結果は従来と1ビットも変わらない。1球ごとの采配窓として
    /// 使っている（カウント間サイン・伝令）。PA単位でしか進まない消費側はこの境界を読み飛ばす。
    /// </summary>
    Pitch,
    // 将来拡張: Timeout（伝令）, ...
}

/// <param name="LogIndex">この境界で確定した打席の <see cref="GameProgress.Log"/> 上の添字。</param>
public sealed record GameStep(GameStepKind Kind, int Inning, bool IsTop, int LogIndex);

/// <summary>
/// 試合の進行状態（打席単位ステップ実行の器）。<see cref="GameEngine.NewProgress"/> で用意し、
/// <see cref="GameEngine.Steps"/> で1打席ずつ進める。バッチ <see cref="GameEngine.Play"/> も同じ状態を
/// drain する（単一コードパス）。采配を挟む対話進行は、打席間にこの状態（攻撃側の控え起用など）を読み書きする。
/// </summary>
public sealed class GameProgress
{
    public Team AwayTeam { get; }
    public Team HomeTeam { get; }
    public TeamState Away { get; }
    public TeamState Home { get; }
    public GameContext Ctx { get; }
    public IRandomSource Rng { get; }

    /// <summary>現在のイニング（Steps が進める）。</summary>
    public int Inning { get; set; } = 1;
    /// <summary>コールドゲーム（マーシールール）成立で打ち切られたか。</summary>
    public bool MercyEnded { get; set; }
    /// <summary>両軍累計球数。</summary>
    public int TotalPitches { get; set; }

    /// <summary>いまの打席で、途中の継投により前の投手へ確定済みの球数（打席頭で0・issue #2957）。</summary>
    public int PaPitchesCommitted { get; set; }

    /// <summary>いまの打席で球を投げている投手（打席頭と継投の束縛し直しで更新。観測用・issue #2957）。</summary>
    public Player? PaPitcher { get; set; }
    /// <summary>打席の速報記録（打席確定ごとに追記される）。</summary>
    public List<PlayLogEntry> Log { get; } = new();
    /// <summary>試合中に発生した怪我（設計書03 §3.5）。抽選は Fork した専用ストリーム＝乱数順には影響しない。</summary>
    public List<MatchInjuryEvent> Injuries { get; } = new();
    /// <summary>まだ選手へ反映していない怪我（受傷者と <see cref="Injuries"/> の添字）。打席の確定で空になる。</summary>
    internal List<(Player Victim, int Index)> UnsettledInjuries { get; } = new();
    /// <summary>
    /// 怪我・足つりが試合へどう効いたか（起きた順・issue #3305）。画面は「前に読んだ件数」からの増分を知らせる。
    /// 交代の下書きを取り消すと再生し直すので、件数が減ることがある。観測専用。
    /// </summary>
    public List<MatchAilmentEvent> Ailments { get; } = new();
    /// <summary>未決着で終わった打席の球（issue #1908）。観測専用。</summary>
    public List<UnresolvedPlateAppearance> UnresolvedPlateAppearances { get; } = new();
    /// <summary>盗塁の企図（issue #1908）。観測専用。</summary>
    public List<StealAttemptEvent> StealLog { get; } = new();
    /// <summary>盗塁死を除く、打席の外の走塁アウト（issue #1909）。観測専用。</summary>
    public List<RunnerOutEvent> RunnerOutLog { get; } = new();
    /// <summary>継投のログ（issue #209 表現。継投・投野交代・野手登板の各1件）。観測専用＝試合結果・決定論には影響しない。</summary>
    public List<PitchingChangeEvent> PitchingChanges { get; } = new();

    /// <summary>
    /// 直前に投げた1球の観測（設計書15 Phase D-1 のUI採用）。<see cref="GameContext.CapturePitches"/> が
    /// 真のときだけ毎球書き換わる。観測専用＝読み書きとも乱数を消費せず、結果・digest・統計帯に影響しない。
    /// </summary>
    public Timeline.Playback.LivePitch? LastPitch { get; set; }

    /// <summary>
    /// これから投げる1球の局面（設計書15 Phase D-1 のUI採用）。采配窓ごと＝各投球の手前で書き換わり、
    /// <b>打席の頭でも埋まる</b>。<see cref="GameContext.CapturePitches"/> が真のときだけ。観測専用。
    /// </summary>
    public Timeline.Playback.LiveAtBat? LiveAtBat { get; set; }

    /// <summary>
    /// 守備側 <paramref name="defense"/> の直近の継投（<see cref="TeamState.LastPitchingChange"/>）を、
    /// 現イニング・攻守を付けて <see cref="PitchingChanges"/> ログへ積む（issue #209 表現）。交代確定直後に呼ぶ。
    /// <paramref name="isTop"/> は起きた半イニング（表＝先攻の攻撃）。観測専用。
    /// </summary>
    public void RecordPitchingChange(TeamState defense, bool isTop)
    {
        if (defense.LastPitchingChange is { } change)
            PitchingChanges.Add(new PitchingChangeEvent(Inning, isTop, ReferenceEquals(defense, Away), change)
            {
                SubstitutionsBefore = Substitutions.Count,
            });
    }

    /// <summary>
    /// 選手交代のログ（issue #920 交代テロップ）。代打・代走・守備交代・継投・守備位置の変更・DH解除を、
    /// 起きた瞬間ごと・チームごとに1件ずつ積む。<see cref="GameContext.CapturePitches"/> が真のときだけ記録する
    /// 観測専用＝乱数を使わず、試合結果・決定論digest・統計帯に影響しない。
    /// </summary>
    public List<SubstitutionEvent> Substitutions { get; } = new();

    /// <summary>
    /// 采配AIが送った伝令のログ（issue #1739）。<see cref="RecordTimeout"/> が打席の頭の采配で積む観測専用データで、
    /// 乱数を使わず試合結果・決定論digest・統計帯に影響しない。
    /// </summary>
    public List<TimeoutEvent> Timeouts { get; } = new();

    /// <summary>采配AIの伝令を <see cref="Timeouts"/> へ積む。<paramref name="plateAppearance"/>＝その伝令を送った打席の <see cref="Log"/> 上の添字（0始まり）。</summary>
    public void RecordTimeout(int inning, bool isTop, bool teamIsAway, bool isOffense, int plateAppearance, Player? messenger)
        => Timeouts.Add(new TimeoutEvent(inning, isTop, teamIsAway, isOffense, plateAppearance,
            messenger is null ? null : new SubstitutionPlayer(messenger.SourceId, messenger.UniformNumber, messenger.Name)));

    // 前回見たときの両校の出場選手（交代の差分取りの基準）。CapturePitches のときだけ持つ。
    private LineupPicture? _awayPicture, _homePicture;

    /// <summary>
    /// 前回からの交代を <see cref="Substitutions"/> へ積む（<paramref name="inning"/>/<paramref name="isTop"/> は
    /// これから進む半イニング）。エンジンは打席の頭の采配窓の直前（AIの交代の後）、交代コマンドは適用の直後に呼ぶ。
    /// </summary>
    public void ObserveSubstitutions(int inning, bool isTop)
    {
        if (_awayPicture is null || _homePicture is null) return;
        _awayPicture = Observe(Away, _awayPicture, inning, isTop, teamIsAway: true);
        _homePicture = Observe(Home, _homePicture, inning, isTop, teamIsAway: false);
    }

    /// <summary>
    /// 打席境界・采配窓で行った交代を積む（半イニングは直近の打席から導く＝3アウト直後は次の半イニング）。
    /// </summary>
    public void ObserveSubstitutions()
    {
        var halfEnded = CurrentOuts >= 3;
        var isTop = halfEnded ? !CurrentIsTop : CurrentIsTop;
        var inning = halfEnded && !CurrentIsTop ? Inning + 1 : Inning;
        ObserveSubstitutions(inning, isTop);
    }

    private LineupPicture Observe(TeamState team, LineupPicture prev, int inning, bool isTop, bool teamIsAway)
    {
        var cur = LineupPicture.Of(team);
        var entries = LineupPicture.Diff(prev, cur, team);
        if (entries.Count == 0) return cur;
        var (pitcherOut, pitcherIn) = LineupPicture.PitcherChange(prev, cur);
        Substitutions.Add(new SubstitutionEvent(inning, isTop, teamIsAway, entries) { PlateAppearance = Log.Count, PitcherOut = pitcherOut, PitcherIn = pitcherIn });
        return cur;
    }

    public GameProgress(Team awayTeam, Team homeTeam, TeamState away, TeamState home,
        GameContext ctx, IRandomSource rng)
    {
        AwayTeam = awayTeam;
        HomeTeam = homeTeam;
        Away = away;
        Home = home;
        Ctx = ctx;
        Rng = rng;
        away.BindMatchInjuries(Injuries);
        home.BindMatchInjuries(Injuries);
        if (ctx.CapturePitches)
        {
            _awayPicture = LineupPicture.Of(away);
            _homePicture = LineupPicture.Of(home);
        }
    }

    /// <summary>攻撃側の TeamState（isTop=true なら先攻 away）。対話采配の適用先判定に使う。</summary>
    public TeamState OffenseOf(bool isTop) => isTop ? Away : Home;

    // ===== 打席境界の局面スナップショット（観測seam。打席が確定するたび更新される） =====
    // 対話進行（MatchProgression）の交代UIが「今この瞬間、誰が塁にいて何アウトか」を知るために使う。
    // 書き込みは打席の確定のたびに行い、PlayHalfSteps の半回の頭と、打席が決着せずに半回が終わったときにも行う。乱数を消費しないので試合結果には一切影響しない。
    /// <summary>直近に更新した時点（半回の頭・打席の確定・打席が決着せず半回が終わったとき）の塁状況（未進行なら null）。代走の塁差し替えもこの実体に対して行う。</summary>
    public BaseState? CurrentBases { get; internal set; }
    /// <summary>直近に確定した打席の直後のアウト数（3ならその半イニングは終了済み＝塁上は無効）。</summary>
    public int CurrentOuts { get; internal set; }
    /// <summary>直近に確定した打席が表（先攻の攻撃）だったか。交代対象チームの攻守判定に使う。</summary>
    public bool CurrentIsTop { get; internal set; } = true;

    // ===== 引き継ぎ走者の責任投手（issue inherited-runner-run-attribution・野球規則 9.16(g)） =====
    // 走者 → その走者を出塁させた投手。生還時の失点・自責点はこの投手へ付ける（救援は自分が出した走者と
    // 打者走者ぶんだけ）。半イニング内で使い切り（PlayHalfSteps の頭で空にする）。記録のみ＝乱数非消費・
    // 試合進行には一切影響しない。代走は元走者の責任投手を引き継ぐ（<see cref="TransferRunnerResponsibility"/>）。
    /// <summary>走者→責任投手（今の半イニングぶん）。走者の実体は塁上の参照と同じ（record の値等価で引く）。</summary>
    internal Dictionary<Player, Player> RunnerResponsibility { get; } = new();

    /// <summary>今の半イニングの自責点の台帳（代走の引き継ぎに使う）。</summary>
    internal EarnedRunLedger? EarnedRuns { get; set; }

    /// <summary>代走: 元走者 <paramref name="from"/> の責任投手を、塁に入る <paramref name="to"/> へ引き継ぐ。</summary>
    internal void TransferRunnerResponsibility(Player from, Player to)
    {
        EarnedRuns?.Replace(from, to);
        if (RunnerResponsibility.TryGetValue(from, out var pitcher))
        {
            RunnerResponsibility.Remove(from);
            RunnerResponsibility[to] = pitcher;
        }
    }

    // ===== デバッグ観測（設計書17 §4, F1）。すべて観測専用で試合結果には影響しない。 =====

    /// <summary>観測の出口（<see cref="GameContext.TracingEnabled"/> が偽なら null）。</summary>
    public Debugging.IDebugTraceSink? TraceSink => Ctx.TracingEnabled ? Ctx.TraceSink : null;

    /// <summary>乱数消費の集計器（観測時のみ非null）。</summary>
    public Debugging.CountingRandomSource.Counter? RngStats
        => (Rng as Debugging.CountingRandomSource)?.Stats;

    /// <summary><see cref="GameEngine.BuildResult"/> の OnGameEnd を一度だけ流すためのフラグ。</summary>
    internal bool TraceEndEmitted { get; set; }

    // ===== 強制発動（設計書17 §6.1, F4）=====
    // 唯一「結果を変える」層。予約は次の1打席に対して一度きり効く（1球采配の override と同型）。

    private Debugging.ForcedOutcome _pendingForce;

    /// <summary>これまでに強制発動が実際に効いた回数。1回でも非ゼロなら digest・統計集計から外す。</summary>
    public int ForcedCount { get; private set; }

    /// <summary>次の1打席に効く強制発動を予約する（デバッグ経路専用）。</summary>
    public void ForceNext(Debugging.ForcedOutcome outcome) => _pendingForce = outcome;

    /// <summary>予約された強制発動を取り出す（取り出したら解除＝一度きり）。</summary>
    internal Debugging.ForcedOutcome ConsumeForcedOutcome()
    {
        var f = _pendingForce;
        if (f != Debugging.ForcedOutcome.None)
        {
            _pendingForce = Debugging.ForcedOutcome.None;
            ForcedCount++;
        }
        return f;
    }

    // ===== 場面ジャンプ（設計書17 §3.4, F2）=====

    /// <summary>最初の半イニングで消費する開始局面（塁・アウト・カウント）。消費後は null。</summary>
    internal Debugging.ScenarioStart? PendingScenarioStart { get; set; }

    /// <summary>「裏から始める」宣言のとき、最初の1回だけ表の攻撃を飛ばす。</summary>
    internal bool ScenarioSkipsFirstTop { get; set; }

    internal Debugging.ScenarioStart? ConsumeScenarioStart()
    {
        var s = PendingScenarioStart;
        PendingScenarioStart = null;
        return s;
    }
}
