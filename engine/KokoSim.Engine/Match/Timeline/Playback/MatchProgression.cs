using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Timeline.Playback;

/// <summary>
/// 1打席の観戦データ（対話進行の逐次供給）。タイムラインがある打球/盗塁のみ <see cref="Play"/> が非null。
/// 三振・四球などタイムラインを持たない打席は Play=null で、UI は結果テキストだけを短く見せる。
/// </summary>
public sealed class LivePlateAppearance
{
    public required int Inning { get; init; }
    public required bool IsTop { get; init; }
    public required int AwayScore { get; init; }
    public required int HomeScore { get; init; }
    public required string BatterName { get; init; }
    public required int RunsScored { get; init; }
    public required PlateAppearanceResult Result { get; init; }
    public PlaybackPlay? Play { get; init; }
    /// <summary>申告敬遠で終えた打席か（結果は <see cref="PlateAppearanceResult.Walk"/>＝成績は四球。表示の言い分けだけに使う）。</summary>
    public bool IntentionalWalk { get; init; }

    // ── 中継風カウント表示用（#4）。すべて観測データで結果には影響しない ──
    /// <summary>投球列（B/S を1球ずつ点灯させる。実データ優先・記録が無い打席だけ結果と整合する合成＝独立シード）。</summary>
    public PitchSequence PitchSeq { get; init; } = PitchSequence.Empty;
    /// <summary>打席開始時のアウト数（0-2）。</summary>
    public int OutsBefore { get; init; }
    /// <summary>打席前の塁占有（塁ダイヤ初期表示）。</summary>
    public bool BaseFirstBefore { get; init; }
    public bool BaseSecondBefore { get; init; }
    public bool BaseThirdBefore { get; init; }
    /// <summary>打席解決後の塁占有（塁ダイヤを結果へ更新）。</summary>
    public bool BaseFirstAfter { get; init; }
    public bool BaseSecondAfter { get; init; }
    public bool BaseThirdAfter { get; init; }

    // ── 現在の対戦（マッチアップHUD＋スタメン列ハイライト用）。すべて観測データで結果には影響しない ──
    /// <summary>この打者の打順（1-9。攻撃側列のハイライト用）。</summary>
    public int BatterOrder { get; init; }
    /// <summary>打者の選手ID（自校のみ。相手校は null）。通算・背番号の join キー。</summary>
    public int? BatterSourceId { get; init; }
    /// <summary>打者の左右打。</summary>
    public Players.Handedness BatterBats { get; init; }
    /// <summary>打者の守備位置（相手校の背番号フォールバック用）。</summary>
    public Field.FieldPosition BatterPosition { get; init; }
    /// <summary>対戦投手の選手ID（自校のみ。相手校は null）。</summary>
    public int? PitcherSourceId { get; init; }
    /// <summary>対戦投手名。</summary>
    public string PitcherName { get; init; } = "";
    /// <summary>対戦投手の左右投。</summary>
    public Players.Handedness PitcherThrows { get; init; }
    /// <summary>対戦投手の投法（3D の腕の振りの切り替え用・issue #1974）。</summary>
    public Players.ThrowingStyle PitcherStyle { get; init; }
    /// <summary>打者の足の上げ方（3D の表示専用）。</summary>
    public Players.BatterLegLift BatterLegLift { get; init; }
    /// <summary>打者の背番号（0=番号なし）。</summary>
    public int BatterNumber { get; init; }
    /// <summary>対戦投手の背番号（0=番号なし）。</summary>
    public int PitcherNumber { get; init; }
    /// <summary>打者の調子の真値（連続値。相手校の観測誤認は Shell 側, issue #47）。</summary>
    public double BatterConditionValue { get; init; }
    /// <summary>対戦投手の調子の真値（連続値）。</summary>
    public double PitcherConditionValue { get; init; }
}

/// <summary>設計書15 Phase D-1: <see cref="MatchProgression.AdvancePitch"/> が止まった境界の種類。</summary>
public enum AdvancePitchResult
{
    /// <summary>1球ごとの采配窓（<see cref="GameStepKind.Pitch"/>）で止まった。まだ打席は確定していない。</summary>
    Pitch,
    /// <summary>打席が確定した（<see cref="MatchProgression.Current"/> が更新された）。</summary>
    PlateAppearance,
    /// <summary>試合が終了した。</summary>
    Finished,
    /// <summary>
    /// 週間球数制限に達した自校投手がいて、プレイヤーが交代先を選ぶまで進めない
    /// （<see cref="MatchProgression.PendingForcedPitcherChange"/> が真の間）。
    /// </summary>
    AwaitingForcedPitcherChange,
    /// <summary>
    /// 怪我・足つりで続けられない自校の選手がいて、プレイヤーが代わりを選ぶまで進めない
    /// （<see cref="MatchProgression.PendingForcedSub"/> が非 null の間・issue #3305）。
    /// </summary>
    AwaitingForcedSub,
}

/// <summary>
/// 進行の位置（確定した打席数・いまの打席で通った采配窓の数。<see cref="MatchProgression.Position"/>）。
/// 同じ試合の中で「あれから進んだか」を比べるための値＝位置が同じなら1球も1打席も進んでいない。
/// </summary>
public readonly record struct ProgressPosition(int PlateAppearances, int PitchWindows);

/// <summary>
/// 実試合を「打席単位で解決→再生→采配窓→次」で進める逐次供給ドライバ（設計書09 采配進行の土台）。
/// <see cref="GameEngine.Steps"/> を1打席ずつ引き、各打席を <see cref="LivePlateAppearance"/> として供給する。
/// 采配（今回は代打）は打席間に注入し、<see cref="Save"/> で保存できる決定列として記録する。
/// 「スキップ」は残りを委任AI（設計書11）へ委ねて一括解決する。バッチ Play とは単一コードパスで、
/// 采配なしで全打席進めれば結果はバッチと完全一致する（＝MatchProgressionSteppingTests で保証）。
/// Unity 非依存で dotnet テスト可能。
/// </summary>
public sealed partial class MatchProgression
{
    private GameProgress _p;
    private IEnumerator<GameStep> _steps;
    // シークで戻した後に残っている決定（元の位置に来たら当てる。issue #2519）。null＝無い。
    private Dictionary<(int AtStep, int PitchIndex), List<GameDecision>>? _pending;
    private int _pendingPa;
    private int _pendingPitch;
    private readonly List<GameDecision> _decisions = new();
    private readonly ulong _seed;
    private readonly bool _seedable;   // seed ベースで構築＝Save() で中断保存できるか
    private readonly ulong[]? _rngState; // 注入乱数の開始状態（設計書17 §3.2, F0）。非null なら Save() 可
    // シーク（設計書17 §6.2, F4）で最初から再生し直すために試合設定を保持する。
    private readonly Team _awayTeam;
    private readonly Team _homeTeam;
    private readonly GameContext _ctx;
    private readonly Debugging.ScenarioStart? _scenarioStart; // 注入で始めた試合は再生時も同じ局面から起こす
    // 大会の試合の持ち越し（投手回復度・前週の球数）。再生し直すとき元と同じ値を渡す（issue #718）。
    private readonly IReadOnlyDictionary<Player, double>? _awayPitchRecovery, _homePitchRecovery;
    private readonly IReadOnlyDictionary<Player, int>? _awayPriorWeekPitches, _homePriorWeekPitches;
    // 交代の下書き（issue #718）: 交代パネルを開いた時点の決定列の長さ。null＝下書きなし。
    private int? _draftMark;

    private int _confirmed;   // 確定した打席数
    private int _pitchIndexInCurrentPa; // AdvancePitch() で現在の打席内に何回Pitch窓が来たか（0始まり）

    /// <summary>
    /// 1回の <see cref="Advance"/>／<see cref="DrainToEnd"/> が回してよい <see cref="GameStep"/> 数の安全上限
    /// （issue #288）。正常な試合は延長込みでも全ステップ数が数千どまりで、この桁上の値には絶対に達しない。
    /// これを超えたら進行体が壊れている（例: 継投の適用がメイン／背景スレッドで競合し、列挙状態や
    /// <see cref="TeamState"/> のラインナップが破損して打席境界が返らなくなった）と判断し、Unity ごとの
    /// フリーズではなく例外で落とす。背景経路（<c>BackgroundGameOp</c>）ならこの例外は捕捉されログに残る。
    /// カウンタを進めるだけで乱数は一切消費しない＝結果・digest・帯は不変（不変条件#2）。
    /// </summary>
    private const int MaxStepsPerAdvance = 1_000_000;

    /// <summary>
    /// この試合の球場寸法（判定が使っている <see cref="GameContext.Field"/>）。3D球場を同じ寸法で
    /// 描くために表示側が読む（issue #771）。読むだけ＝進行・乱数には触れない。
    /// </summary>
    public Field.FieldGeometry Field => _ctx.Field;

    /// <summary>この試合の球場ID（<see cref="GameContext.StadiumId"/>。issue #905）。3D がどの球場の形を描くかの選択用。</summary>
    public string? StadiumId => _ctx.StadiumId;

    /// <summary>
    /// 場面ジャンプの開始局面（null＝1回表の頭から）。試合の画面が最初の打席より前に掲示板（回・表裏）を掲げるのに使う。
    /// 読むだけ＝乱数・結果に影響しない。
    /// </summary>
    public Debugging.ScenarioStart? ScenarioStartPoint => _scenarioStart;

    /// <param name="scenarioStart">
    /// 場面ジャンプの開始局面（設計書17 §3.4, F2）。null=通常どおり1回表の頭から。
    /// 注入した試合は <see cref="GameResult.ScenarioId"/> が立ち、digest・統計集計から外れる。
    /// </param>
    public MatchProgression(Team away, Team home, GameContext ctx, ulong seed,
        Debugging.ScenarioStart? scenarioStart = null)
    {
        _seed = seed;
        _seedable = true;
        _awayTeam = away;
        _homeTeam = home;
        _ctx = ctx;
        _scenarioStart = scenarioStart;
        _p = GameEngine.NewProgress(away, home, ctx, new Xoshiro256Random(seed), scenarioStart: scenarioStart);
        _steps = GameEngine.Steps(_p).GetEnumerator();
    }

    /// <summary>
    /// 注入乱数で駆動する（大会の隔離Fork ストリームをそのまま渡す用）。<see cref="GameEngine.Play"/> に
    /// 同じ away/home/ctx/rng を渡した結果とバイト一致で進行する（＝観戦しても大会結果は不変）。
    ///
    /// <para>設計書17 §3.2（F0・穴#2の解消）: 渡された乱数源が <see cref="Xoshiro256Random"/> なら
    /// <b>試合開始前の内部状態を控える</b>ので、シードを持たなくても <see cref="Save"/> で中断保存できる。
    /// それ以外の実装（テスト用の固定乱数など）では従来どおり <see cref="Save"/> は使えない。</para>
    /// </summary>
    /// <param name="awayPriorWeekPitches">
    /// 週間球数制限（設計書05 §1.3）の持ち越し球数（先攻チーム分）。<b>バッチ側
    /// （<see cref="GameEngine.Play"/>）と同じ値を渡さないと、観戦した試合だけ制限が効かず
    /// 「観戦しても結果が変わらない」契約が壊れる</b>。null=持ち越しなし＝従来挙動と完全一致。
    /// </param>
    /// <param name="homePriorWeekPitches">同上（後攻チーム分）。</param>
    public MatchProgression(
        Team away, Team home, GameContext ctx, IRandomSource rng,
        IReadOnlyDictionary<Player, double>? awayPitchRecovery = null,
        IReadOnlyDictionary<Player, double>? homePitchRecovery = null,
        IReadOnlyDictionary<Player, int>? awayPriorWeekPitches = null,
        IReadOnlyDictionary<Player, int>? homePriorWeekPitches = null,
        Debugging.ScenarioStart? scenarioStart = null)
    {
        _seed = 0;
        _seedable = false;
        _awayTeam = away;
        _homeTeam = home;
        _ctx = ctx;
        _awayPitchRecovery = awayPitchRecovery;
        _homePitchRecovery = homePitchRecovery;
        _awayPriorWeekPitches = awayPriorWeekPitches;
        _homePriorWeekPitches = homePriorWeekPitches;
        _scenarioStart = scenarioStart;
        // NewProgress は dayForm 抽選で rng を消費するので、控えるのは必ずその手前。
        _rngState = (rng as Xoshiro256Random)?.CaptureState();
        _p = GameEngine.NewProgress(
            away, home, ctx, rng, awayPriorWeekPitches, homePriorWeekPitches,
            scenarioStart: scenarioStart,
            awayPitchRecovery: awayPitchRecovery, homePitchRecovery: homePitchRecovery);
        _steps = GameEngine.Steps(_p).GetEnumerator();
    }

    /// <summary>
    /// 再現トークンの場面まで再生した進行体を作る（設計書17 §3.3・issue #1285）。トークンの RNG 開始状態から
    /// 始め、<paramref name="scenarioStart"/>（注入で始めた試合の開始局面）と <paramref name="decisions"/>
    /// （元の試合で積んだ采配・強制発動の決定列）を引き継ぐ＝黙って別の試合を再生しない。
    /// 指紋の照合（<see cref="Debugging.ReproToken.Verify"/>）は呼び出し側が先に済ませること。
    /// </summary>
    public static MatchProgression FromReproToken(
        Team away, Team home, GameContext ctx, Debugging.ReproToken token,
        Debugging.ScenarioStart? scenarioStart = null, IReadOnlyList<GameDecision>? decisions = null)
    {
        var prog = new MatchProgression(away, home, ctx, Xoshiro256Random.FromState(token.RngState),
            scenarioStart: scenarioStart);
        if (decisions is not null) prog._decisions.AddRange(decisions);
        prog.SeekTo(token.PlateAppearance, token.Pitch);
        return prog;
    }

    /// <summary>直近に確定した打席（未進行なら null）。</summary>
    public LivePlateAppearance? Current { get; private set; }
    public bool IsFinished { get; private set; }
    public int ConfirmedPlateAppearances => _confirmed;
    // 進行中スコアは engine の実値をそのまま映す（自前で足し込まない）。設計書17 F2/F4 で
    // 「打席に紐づかない得点」（場面ジャンプの注入・暴投での生還・重盗の生還）が入ったため、
    // PlayLogEntry.RunsScored の合計では実スコアとズレる。
    public int AwayScore => _p.Away.Runs;
    public int HomeScore => _p.Home.Runs;

    /// <summary>
    /// 設計書15 Phase D-1: 今ここで <see cref="SetPitchBattingOverride"/>/<see cref="SetPitchDefenseOverride"/>
    /// を呼んだら、現在進行中の打席の何球目（0始まり）に適用されるか。<see cref="Advance"/> だけを使う限り常に0
    /// （＝打席の最初の球、従来どおり）。<see cref="AdvancePitch"/> で <see cref="GameStepKind.Pitch"/> に
    /// 止まった直後だけ、その球の添字に更新される。
    /// </summary>
    public int PendingPitchIndex { get; private set; }

    /// <summary>
    /// HUD の球数に足す「いまの打席で既に投げた球数」（issue #2468）。<see cref="PendingPitchIndex"/> は決定列の鍵
    /// （AtStep, PitchIndex）で未決着のまま半回が終わると次の打席へ持ち越す（再生が同じ数え方）ので、表示には使わない。
    /// 窓で止まっている間は窓の球番号（<see cref="LiveAtBat.PitchNumberInPa"/> − 1）で頭打ちにし、試合が終わったら0
    /// （終了後の球数は <see cref="TeamState"/> の集計が持つ）。観測のみ。
    /// </summary>
    private int LivePendingPitches
    {
        get
        {
            var n = LivePaPitches(out var thrower, out var defendingAway);
            // 継投を指名した直後（まだ束縛し直す前）は、新投手はこの打席でまだ0球
            return thrower is not null && _p.OffenseOf(defendingAway).IsSamePerson(thrower, _p.OffenseOf(defendingAway).CurrentPitcher)
                ? n : 0;
        }
    }

    /// <summary>
    /// いまの打席で、前の継投までに確定済みの分を除いた投球数（issue #2957）。投げているのは <paramref name="thrower"/>
    /// （継投を指名しても次の窓で束縛し直すまでは前の投手のまま）。
    /// </summary>
    private int LivePaPitches(out Player? thrower, out bool defendingAway)
    {
        thrower = null;
        defendingAway = false;
        if (IsFinished || _p.LiveAtBat is not { } at) return 0;
        thrower = _p.PaPitcher;
        defendingAway = !at.IsTop;
        return Math.Max(0, Math.Min(PendingPitchIndex, at.PitchNumberInPa - 1) - _p.PaPitchesCommitted);
    }

    /// <summary>
    /// いま采配窓（<see cref="GameStepKind.Pitch"/>）で止まっているか＝<see cref="AdvancePitch"/> が
    /// <see cref="AdvancePitchResult.Pitch"/> を返した直後で、まだ次の進行（<see cref="Advance"/>／<see cref="AdvancePitch"/>／
    /// <see cref="SeekTo"/>）を呼んでいない間だけ true。窓で止まっている進行体へ <see cref="AdvancePitch"/> を呼ぶと
    /// 窓を開かずに1球投げてしまうので、呼び出し側（UI）が「投げさせずに同じ窓を開け直す」か判断する読み口。観測専用。
    /// <para>⚠ <b>true でも「さっきと同じ窓」とは限らない</b>。<see cref="AdvanceUntilInningEnd"/> は試合を進めたうえで
    /// 次の半回の最初の窓に止まることがある（issue #2517）。進んでいないかは <see cref="IsStillAtWindow"/> で確かめる。</para>
    /// </summary>
    public bool IsAtPitchWindow { get; private set; }

    /// <summary>
    /// いまの進行の位置。打席が確定するか采配窓を1つ通るたびに変わり、進まなければ変わらない
    /// （<see cref="CancelSubstitutionDraft"/> の再生し直しは同じ位置へ戻る）。観測専用。
    /// </summary>
    public ProgressPosition Position => new(_confirmed, _pitchIndexInCurrentPa);

    /// <summary>
    /// <paramref name="from"/> を控えたときの采配窓に、いまもそのまま止まっているか。窓で選んでいた「次の1球」への指示が
    /// まだ同じ球のものか（true）、進んで別の場面のものになったか（false）を呼び出し側（UI の高速試合モード）が決めるのに使う
    /// （issue #2517）。窓で止まっていなければ、進んでいなくても false＝その打席はもう終わっている。観測専用。
    /// </summary>
    public bool IsStillAtWindow(ProgressPosition from) => IsAtPitchWindow && Position == from;

    /// <summary>
    /// 中断保存の状態（シード or RNG状態＋確定打席数＋打席内の消化球数＋采配決定列）。
    /// <see cref="GameReplay.Restore"/> で復元できる。設計書17 F0 で Fork注入経路にも解禁した。
    /// </summary>
    public GameSaveState Save()
    {
        if (!_seedable && _rngState is null)
            throw new System.InvalidOperationException(
                "この MatchProgression は seed も捕捉可能なRNG状態も持たないため Save() で中断保存できません。");
        return new(_seed, _confirmed)
        {
            Decisions = _decisions.ToArray(),
            RngState = _rngState,
            ConfirmedPitchesInCurrentPa = _pitchIndexInCurrentPa,
        };
    }

    /// <summary>
    /// 保存した試合の再生（<see cref="Replay.MatchReplayer"/>）に要る入力一式（両チーム・試合設定・開始乱数状態・
    /// 持ち越し・ここまでの采配決定列）。場面ジャンプの試合や、乱数状態を捕捉できない構築は null（再生できない）。
    /// 読むだけ＝進行・乱数には触れない。
    /// </summary>
    public Replay.MatchReplayInputs? CaptureReplayInputs()
    {
        if (_scenarioStart is not null) return null;
        var state = _rngState ?? (_seedable ? new Xoshiro256Random(_seed).CaptureState() : null);
        if (state is null) return null;
        return new Replay.MatchReplayInputs(
            _awayTeam, _homeTeam, _ctx, state, _awayPitchRecovery, _homePitchRecovery,
            _awayPriorWeekPitches, _homePriorWeekPitches, _decisions.ToArray());
    }

    /// <summary>
    /// 采配窓（打席前）: 次打席の攻撃側に代打を送る。offenseIsAway=攻撃側が先攻(away)か。
    /// 適用できたら保存/委任でも再現できるよう決定列に記録する。采配なし（未呼び出し）ならバッチと一致。
    /// </summary>
    public bool PinchHitUpcoming(bool offenseIsAway, int benchIndex)
    {
        if (!SubstitutionCommands.PinchHit(_p, offenseIsAway, benchIndex)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.PinchHit, offenseIsAway, benchIndex, PitchIndex: PendingPitchIndex));
        return true;
    }

    /// <summary>
    /// 決定を決定列へ積む（issue #2275）。いま采配窓（<see cref="IsAtPitchWindow"/>）で止まっているかを
    /// <see cref="GameDecision.AtPitchWindow"/> に刻む＝再生（<see cref="GameReplay"/>）が同じ時点で当てられる。
    /// 打席の境界で積んだ決定と、その打席の1球目の窓で積んだ決定はどちらも PitchIndex=0 になるが、
    /// 間でエンジンが半回の頭の処理（1球指示の予約の破棄など）を挟むので、当てる時点を区別しないと再生がずれる。
    /// </summary>
    private void Record(GameDecision d)
    {
        DiscardPendingDecisions();
        _decisions.Add(d with { AtPitchWindow = IsAtPitchWindow });
    }

    /// <summary>
    /// シークで戻した後に新しい決定を積んだら、残っていた決定は捨てる（枝分かれした試合になる。issue #2519）。
    /// </summary>
    private void DiscardPendingDecisions()
    {
        if (_pending is null) return;
        var drop = new List<GameDecision>();
        foreach (var l in _pending.Values) foreach (var d in l) drop.Add(d);
        _pending = null;
        // 下書きの開始点（件数）は、捨てた分だけ詰める＝取り消し・件数が捨てる前と同じ意味を保つ。
        if (_draftMark is int mark)
        {
            var before = 0;
            for (var i = 0; i < _decisions.Count && i < mark; i++)
                if (drop.Exists(x => ReferenceEquals(x, _decisions[i]))) before++;
            _draftMark = mark - before;
        }
        _decisions.RemoveAll(d => drop.Exists(x => ReferenceEquals(x, d)));
    }

    /// <summary>ステップを1つ進めた直後に、残りの決定のうちその位置のものを当てる（<see cref="GameReplay.Restore"/> と同じ数え方）。</summary>
    private void ApplyPendingAfterStep(GameStep step)
    {
        if (_pending is null) return;
        if (step.Kind == GameStepKind.Pitch)
        {
            GameReplay.ApplyDecisionsBefore(_p, _pending, _pendingPa, _pendingPitch, atPitchWindow: true);
            _pendingPitch++;
        }
        else
        {
            _pendingPa++;
            _pendingPitch = 0;
            GameReplay.ApplyDecisionsBefore(_p, _pending, _pendingPa, 0, atPitchWindow: false);
        }
        if (_pending.Count == 0) _pending = null;
    }

    /// <summary>
    /// 選手交代の決定を記録し、いま止まっている采配窓の対戦（<see cref="CurrentAtBat"/>）を今の実体に合わせる。
    ///
    /// <para><b>PitchIndex</b>: 打席の頭の窓・打席境界なら 0、打席途中の窓ならその球数（1球采配と同じ数え方）。
    /// GameReplay はこの位置で同じ交代を適用する＝エンジンは打席の頭の窓の後で投手・打者を束縛し、途中の窓
    /// でも束縛し直す（<c>GameEngine.PlayHalfSteps</c> の RebindMatchup）ので、ライブと復元で
    /// 「その交代がどの球から効くか」が一致する（2026-08-15。旧来は常に 0 で、打席途中の継投は復元で
    /// 打席の頭から効いていた）。</para>
    ///
    /// <para><b>LiveAtBat</b>: 窓は「これから投げる1球」の観測で、交代の直後は打者・投手が古い。エンジンは
    /// 次の球でその選手を使うので、観測もここで差し替える＝UIは交代直後から新しい対戦を映せる。読み書きのみで
    /// 乱数は消費しない。</para>
    /// </summary>
    private void RecordSubstitution(GameDecision d)
    {
        Record(d);
        _p.ObserveSubstitutions();   // 交代ログ（issue #920）。再生（GameReplay）も同じ位置で積む
        RefreshLiveMatchupAfterSubstitution();
    }

    private void RefreshLiveMatchupAfterSubstitution()
    {
        if (_p.LiveAtBat is not { } at || _steps.Current?.Kind != GameStepKind.Pitch) return;
        var offense = _p.OffenseOf(at.IsTop);
        var defense = _p.OffenseOf(!at.IsTop);
        var batter = offense.PeekBatter();
        var pitcher = defense.CurrentPitcher;
        _p.LiveAtBat = at with
        {
            BatterOrder = offense.CurrentBatterOrder,
            BatterName = batter.Name, BatterSourceId = batter.SourceId, BatterBats = batter.Bats,
            BatterPosition = batter.Position, BatterNumber = batter.UniformNumber,
            BatterConditionValue = batter.ConditionValue,
            BatterIsPinchHitter = offense.IsFreshPinchHitter(batter),
            PitcherName = pitcher.Name, PitcherSourceId = pitcher.SourceId, PitcherThrows = pitcher.Throws, PitcherStyle = pitcher.Pitching.Style,
            BatterLegLift = Players.BatterLegLifts.For(batter),
            PitcherNumber = pitcher.UniformNumber, PitcherConditionValue = pitcher.ConditionValue,
        };
    }

    // ===== 選手交代（設計書09 §6）。采配窓で呼ぶ（打席の頭・途中とも。上の RecordSubstitution の項）。乱数を消費しないので帯は不変。 =====
    // 適用は必ず SubstitutionCommands（添字ベース）を通し、同じ関数を GameReplay も使う。
    // ＝「同シード＋同交代操作 → 同結果」と Save/Load 往復の一致が構造的に保証される（不変条件#2）。

    /// <summary>
    /// 今この打席境界で teamIsAway 側の監督が選べる交代の一覧（観測データ）。
    /// 攻撃中なら代打（次打者）／代走（塁上の走者）、守備中なら投手交代／守備交代／DH解除が候補になる。
    /// </summary>
    /// <para>shownOffenseIsTop（issue #1246）＝画面に映っている半回の攻撃側が表か。3アウト目の打球の再生中は
    /// 攻守を画面の局面で出す（代打・代走のタブで次の半回の攻守がばれない）。null＝従来どおり。</para>
    public SubstitutionOptions SubstitutionOptions(bool teamIsAway, bool? shownOffenseIsTop = null)
    {
        var team = _p.OffenseOf(teamIsAway);
        // 3アウト後は次の半イニング＝攻守が入れ替わる。試合開始前（未進行）は表＝先攻の攻撃から。
        var halfEnded = _p.CurrentOuts >= 3;
        var isOffense = SubstitutionCommands.IsOnOffense(_p, teamIsAway, shownOffenseIsTop);

        var runners = new List<RunnerChoice>(3);
        // エンジンの半回が自校の攻撃のときだけ走者を並べる（画面が前の半回のままタイブレークの塁を読まない・#2999）。
        if (isOffense && !halfEnded && !IsFinished && _p.CurrentIsTop == teamIsAway && _p.CurrentBases is { } bases)
        {
            if (bases.First is { } r1) runners.Add(new RunnerChoice(0, r1));
            if (bases.Second is { } r2) runners.Add(new RunnerChoice(1, r2));
            if (bases.Third is { } r3) runners.Add(new RunnerChoice(2, r3));
        }

        return new SubstitutionOptions
        {
            TeamIsAway = teamIsAway,
            IsOffense = isOffense,
            IsFinished = IsFinished,
            Lineup = team.CurrentLineup,
            StartingLineup = team.StartingLineup,
            UpcomingBatterSlot = team.CurrentBatterOrder - 1,
            CurrentPitcher = team.CurrentPitcher,
            NextMoundPitcher = team.EffectiveMoundPitcher(),
            PitcherSlot = team.UsesDh ? -1 : team.PitcherSlot,
            UsesDh = team.UsesDh,
            DhSlot = team.DhSlot,
            IsTwoWay = team.IsTwoWay,
            TwoWayStillPitching = team.TwoWayStillPitching,
            TwoWayStillBatting = team.TwoWayStillBatting,
            TwoWayRefusals = TwoWayRefusalsOf(team),
            BarredStarter = team.IsTwoWay ? team.CurrentLineup.Concat(team.AvailableReserves).FirstOrDefault(team.IsBarredFromMound) : null,
            Runners = runners,
            Reserves = team.AvailableReserves,
            UsedReserves = Unavailable(team.RosterReserves, team.AvailableReserves),
            ReliefCandidates = team.ReliefRankingCandidates,
        };
    }

    /// <summary>
    /// 選手1人ぶんの今日の打撃成績（打席に立っていなければ null）。試合中の能力ビューア（issue #923）の
    /// 詳細欄が引く観測データ＝状態を変えず乱数も引かない（不変条件#2）。
    /// </summary>
    public BattingLine? TodayBattingOf(bool teamIsAway, Player player)
        => _p.OffenseOf(teamIsAway).TodayBattingOf(player);

    /// <summary>
    /// 選手1人ぶんの今日の投手成績（登板していなければ null）。守備中の現投手には進行中の打席で投げた球数
    /// （<see cref="PendingPitchIndex"/>）を足す＝HUD の球数（<see cref="Snapshot"/>）と食い違わない（issue #397 と同じ扱い）。
    /// 観測データ（issue #923）。
    /// </summary>
    public PitchingLine? TodayPitchingOf(bool teamIsAway, Player player)
    {
        var team = _p.OffenseOf(teamIsAway);
        var line = team.TodayPitchingOf(player);
        var liveAtBat = _p.LiveAtBat;
        var defending = liveAtBat is not null && liveAtBat.IsTop != teamIsAway;
        Player? thrower = null;
        var shown = defending ? LivePaPitches(out thrower, out _) : 0;
        // 打席途中の継投は次の窓で束縛し直すまで前の投手が投げている扱い＝その打席ぶんは前の投手の行へ足す（issue #2957）
        if (!defending || shown <= 0 || player is null || thrower is null || !team.IsSamePerson(player, thrower)) return line;
        return line is null
            ? new PitchingLine(player.Name, 0, 0, 0, 0, 0, 0, shown, player.SourceId,
                UniformNumber: player.UniformNumber)
            : line with { Pitches = line.Pitches + shown };
    }

    /// <summary>代打: 次打者を控え sub に代える。控えに sub が居なければ false。</summary>
    public bool PinchHit(bool teamIsAway, Player sub)
    {
        var idx = IndexOf(_p.OffenseOf(teamIsAway).Reserves, sub);
        return idx >= 0 && PinchHitUpcoming(teamIsAway, idx);
    }

    /// <summary>代走: baseIndex（0=一塁,1=二塁,2=三塁）の走者を控え sub に代える。塁の参照も差し替わる。</summary>
    public bool PinchRun(bool teamIsAway, int baseIndex, Player sub)
    {
        var idx = IndexOf(_p.OffenseOf(teamIsAway).Reserves, sub);
        if (idx < 0 || !SubstitutionCommands.PinchRun(_p, teamIsAway, baseIndex, idx)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.PinchRun, teamIsAway, idx,
            TargetIndex: baseIndex, PitchIndex: PendingPitchIndex));
        return true;
    }

    /// <summary>投手交代: 控えの sub を指名して継投する（先頭固定ではない。issue #137）。</summary>
    public bool ChangePitcher(bool teamIsAway, Player sub)
    {
        var idx = IndexOf(_p.OffenseOf(teamIsAway).AvailablePitcherCandidates, sub);
        if (idx < 0 || !SubstitutionCommands.ChangePitcher(_p, teamIsAway, idx)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.ChangePitcher, teamIsAway, idx, PitchIndex: PendingPitchIndex));
        return true;
    }

    /// <summary>
    /// この選手を投手に指名できるか（週の球数上限・issue #2476）。上限に達した選手は false で、<see cref="Relieve"/>・
    /// <see cref="ChangePitcher"/>・<see cref="SwapPitcherWithFielder"/>・<see cref="ConvertPitcherAndRelieve"/>・
    /// <see cref="PromoteDhToMound"/> に渡しても false が返って投手は替わらない。交代パネルが選ぶ前に「選べない」と
    /// 見せるための読み口（状態は変えない）。
    /// </summary>
    public bool MayNominateAsPitcher(bool teamIsAway, Player player)
        => _p.OffenseOf(teamIsAway).MayNominateAsPitcher(player);

    /// <summary>
    /// この在フィールドの選手を、いまの回に投手へ上げるのを、同じ回の往復の規則が断るか・どちらの選手のせいか（issue #3010）。
    /// 状態は変えない。<see cref="MayNominateAsPitcher"/> と同じ形の、交代パネル向けの読み口。
    /// </summary>
    public MoundReturnRefusal MoundReturnRefusalFor(bool teamIsAway, Player player, bool starterToField = false, bool allowBenchBackfill = true)
        => _p.OffenseOf(teamIsAway).MoundReturnRefusalAt(_p.Inning, player, starterToField, allowBenchBackfill, _p.Ctx.ReliefBackfill);

    /// <summary>
    /// 継投（issue #256 統合守備割当）。継投候補（<see cref="SubstitutionOptions.ReliefCandidates"/>＝
    /// 控え全員＋在フィールドの守備野手）から sub を指名してマウンドへ上げる。在フィールド野手なら
    /// 投野交代で守備穴を backfill する（<see cref="TeamState.RelieveWith"/>）。プレイヤーとAIが同じ候補集合・
    /// 同じルータ・同じ backfill 係数を通る。控えの指名は <see cref="ChangePitcher"/> と同じ結果になる。
    /// </summary>
    public bool Relieve(bool teamIsAway, Player sub)
    {
        var idx = ReferenceIndexOf(_p.OffenseOf(teamIsAway).ReliefRankingCandidates, sub);
        if (idx < 0 || !SubstitutionCommands.Relieve(_p, teamIsAway, idx)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.Relieve, teamIsAway, idx, PitchIndex: PendingPitchIndex));
        return true;
    }

    /// <summary>
    /// 投野交代（issue #452）。在フィールドの野手 fielder をマウンドへ上げ、<b>現投手をその守備位置へ回す</b>
    /// ＝2人の入れ替え。控えは動かさない（誰も退場しない・元投手は後で再登板できる）。
    /// プレイヤーが打順表で投手枠と守備枠を指したときの明示操作で、<see cref="Relieve"/> と違って
    /// 「空き守備を誰が埋めるか」をエンジンの判定に委ねない＝画面の見込みと結果が一致する。
    /// DH制では投手が打順外＝入れ替えが成立しないので、元DHが空き守備に就いて投手は退場する（DH解除）。
    /// </summary>
    /// <param name="starterToField">DH制で、先発投手を空いた守備へ残す形（DH の打順へ入り元DHが退場・issue #2330 ②）。決定列の On に載る。</param>
    public bool SwapPitcherWithFielder(bool teamIsAway, Player fielder, bool starterToField = false)
    {
        var idx = ReferenceIndexOf(_p.OffenseOf(teamIsAway).ReliefRankingCandidates, fielder);
        if (idx < 0 || !SubstitutionCommands.SwapPitcherWithFielder(_p, teamIsAway, idx, starterToField)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.SwapPitcherWithFielder, teamIsAway, idx, PitchIndex: PendingPitchIndex, On: starterToField));
        return true;
    }

    /// <summary>
    /// 守備割当（issue #256 統合守備割当）。控えの sub を守備スロット slot に就かせる
    /// （守備固め／守備割当）。就いていた選手は退場する。役割（投/野）で候補を分けない（#93）。
    /// </summary>
    public bool DefenseAssign(bool teamIsAway, int slot, Player sub)
    {
        var idx = ReferenceIndexOf(_p.OffenseOf(teamIsAway).AvailablePitcherCandidates, sub);
        if (idx < 0 || !SubstitutionCommands.DefenseAssign(_p, teamIsAway, slot, idx)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.DefenseAssign, teamIsAway, idx, TargetIndex: slot, PitchIndex: PendingPitchIndex));
        return true;
    }

    /// <summary>守備交代: 出場中の outgoing を控え sub に代える（守備位置を継承）。</summary>
    public bool DefensiveSub(bool teamIsAway, Player outgoing, Player sub)
    {
        var team = _p.OffenseOf(teamIsAway);
        var slot = IndexOf(team.CurrentLineup, outgoing);
        var idx = IndexOf(team.Reserves, sub);
        if (slot < 0 || idx < 0 || !SubstitutionCommands.DefensiveSub(_p, teamIsAway, slot, idx)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.DefensiveSub, teamIsAway, idx,
            TargetIndex: slot, PitchIndex: PendingPitchIndex));
        return true;
    }

    /// <summary>
    /// 守備位置の入替＝コンバート（設計書09 §2 / issue #235）。出場中の2人の守備位置だけを交換する。
    /// <b>交代回数を消費しない</b>（選手の出入りが無い＝野球ルール上の「交代」ではない）が、
    /// リプレイ再現のために決定列へは積む（不変条件#2）。
    /// </summary>
    public bool SwapDefensivePositions(bool teamIsAway, int slotA, int slotB)
    {
        if (!SubstitutionCommands.SwapDefense(_p, teamIsAway, slotA, slotB)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.SwapDefense, teamIsAway, slotB,
            TargetIndex: slotA, PitchIndex: PendingPitchIndex));
        return true;
    }

    /// <summary>
    /// コンバート継投（issue #235）。現投手を守備位置 at へ回し、reliever（控えの誰か）を
    /// 登板させる。at を守っていた野手が退場する。元投手は残留＝打席に立ち続け、後で再登板もできる。
    /// </summary>
    public bool ConvertPitcherAndRelieve(bool teamIsAway, Field.FieldPosition at, Player reliever)
    {
        var idx = IndexOf(_p.OffenseOf(teamIsAway).AvailablePitcherCandidates, reliever);
        if (idx < 0 || !SubstitutionCommands.ConvertRelief(_p, teamIsAway, at, idx)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.ConvertRelief, teamIsAway, idx, At: at, PitchIndex: PendingPitchIndex));
        return true;
    }

    /// <summary>
    /// DH解除（不可逆・設計書09 §6）。at 指定＝DHの選手がその守備位置に就く（元の守備者が退場）、
    /// null＝DHの選手はそのまま退場。どちらも投手がDHの打順スロットへ入る。
    /// </summary>
    public bool ReleaseDh(bool teamIsAway, Field.FieldPosition? at)
    {
        if (!SubstitutionCommands.ReleaseDh(_p, teamIsAway, at)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.ReleaseDh, teamIsAway, BenchIndex: 0, At: at, PitchIndex: PendingPitchIndex));
        return true;
    }

    /// <summary>
    /// DHの選手の登板（規則5.11・issue #1725・不可逆）。DH の選手が自分の打順のままマウンドへ上がり、DH は消滅する。
    /// 今の投手は退場（再登板できない）。守備位置の補充は無い。DH制でなければ false。
    /// </summary>
    /// <param name="starterTo">先発投手を残す守備位置（そこの野手が退場・issue #2330 ③）。null＝従来どおり先発投手は退場。決定列の At に載る。</param>
    public bool PromoteDhToMound(bool teamIsAway, Field.FieldPosition? starterTo = null)
    {
        if (!SubstitutionCommands.PromoteDhToMound(_p, teamIsAway, starterTo)) return false;
        RecordSubstitution(new GameDecision(_confirmed, GameDecisionKind.PromoteDhToMound, teamIsAway, BenchIndex: 0, PitchIndex: PendingPitchIndex, At: starterTo));
        return true;
    }

    private static IReadOnlyDictionary<TwoWayOp, TwoWayRefusal> TwoWayRefusalsOf(TeamState team)
    {
        var map = new Dictionary<TwoWayOp, TwoWayRefusal>();
        if (!team.IsTwoWay) return map;
        foreach (TwoWayOp op in System.Enum.GetValues(typeof(TwoWayOp)))
            map[op] = team.TwoWayRefusalFor(op);
        return map;
    }

    /// <summary>原本から「まだ使える分」を除いた差＝使い切った控え（原本の並びを保つ）。</summary>
    private static IReadOnlyList<Player> Unavailable(IReadOnlyList<Player> roster, IReadOnlyList<Player> available)
    {
        var used = new List<Player>();
        foreach (var p in roster)
            if (IndexOf(available, p) < 0) used.Add(p);
        return used;
    }

    private static int IndexOf(IReadOnlyList<Player> list, Player p)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i] == p) return i;
        return -1;
    }

    /// <summary>
    /// 参照一致で添字を引く（issue #256）。継投候補には在フィールドの実インスタンス（<see cref="TeamState._lineup"/>）が
    /// 含まれ、<see cref="TeamState.RelieveWith"/> が参照一致で在フィールド野手を判定するため、値一致では
    /// 取り違え得る（同能力の別選手）。UIは観測で得た実インスタンスをそのまま渡す。
    /// </summary>
    private static int ReferenceIndexOf(IReadOnlyList<Player> list, Player p)
    {
        for (var i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i], p)) return i;
        return -1;
    }

    // ===== 伝令（タイム。設計書09 §3・issue #173）。采配窓（打席の頭と1球ごと）でプレイヤーが発動する。 =====
    // 攻守各3回・延長は回の頭で各1回に置き直す（TeamState.ResetExtraInningTimeouts を GameEngine が呼ぶ・積み増しではない）。乱数を消費しないので帯不変。

    /// <summary>プレイヤー発動の伝令の結果種別（<see cref="CallTimeout"/> の戻り値）。</summary>
    public enum PlayerTimeoutResult
    {
        /// <summary>残り0／試合終了で発動できなかった（伝令を消費していない）。</summary>
        Unavailable,
        /// <summary>攻撃伝令（打者へ）を1回消費した。</summary>
        Offense,
        /// <summary>守備伝令（マウンドへ）を1回消費した。</summary>
        Defense,
    }

    /// <summary>
    /// いま（この打席境界で）自校（teamIsAway）が攻撃側（打者側）か。3アウト直後は次の半イニングへ
    /// 攻守が入れ替わるので、<see cref="SubstitutionOptions"/> と同じ規則で判定する（伝令の攻守判定に使う）。
    /// </summary>
    /// <para>shownOffenseIsTop（issue #1246）＝画面に映っている半回の攻撃側が表か。3アウト目の打球の再生中は
    /// エンジンが画面より先に次の半回へ進んでいるので、渡せば画面の局面で判定する（null＝従来どおり）。</para>
    public bool IsTeamOnOffense(bool teamIsAway, bool? shownOffenseIsTop = null)
        => SubstitutionCommands.IsOnOffense(_p, teamIsAway, shownOffenseIsTop);

    /// <summary>
    /// その学校のこの試合のベンチ入りの人数（試合開始時の打順＋控え。途中で退いた選手も数える）。
    /// サヨナラの場面で喜ぶ選手の数（issue #1176）。観測のみ＝結果・乱数に触れない。
    /// </summary>
    public int BenchEntryCount(bool teamIsAway) => (teamIsAway ? _p.Away : _p.Home).BenchEntryCount;

    /// <summary>
    /// 規定のイニング数（<see cref="GameContext.RegulationInnings"/>）。この回以降の裏に後攻が勝ち越したら
    /// その場で試合が終わる（サヨナラ）。観測のみ（issue #1176）。
    /// </summary>
    public int RegulationInnings => _ctx.RegulationInnings;

    /// <summary>タイブレークの開始回。タイブレークが無い試合は null（勝率バー用・issue #2998）。</summary>
    public int? TieBreakStartInning => _ctx.TieBreakEnabled ? _ctx.TieBreakStartInning : null;

    /// <summary>
    /// タイブレークに入る最初の回か（設計書09 §7）。この回の表の攻撃が始まるときに画面が「タイブレーク」のテロップを1回だけ出す。
    /// タイブレークが無い試合（年代で切る・<see cref="GameContext.TieBreakEnabled"/>）は常に false。
    /// </summary>
    public bool IsTieBreakStartInning(int inning) => _ctx.TieBreakEnabled && inning == _ctx.TieBreakStartInning;

    /// <summary>自校（teamIsAway）の攻撃伝令の残り回数（攻3回・延長は1イニング1回, 設計書09 §3）。</summary>
    public int OffenseTimeoutsLeft(bool teamIsAway) => _p.OffenseOf(teamIsAway).OffenseTimeoutsLeft;

    /// <summary>自校（teamIsAway）の守備伝令の残り回数（守3回・延長は1イニング1回, 設計書09 §3）。</summary>
    public int DefenseTimeoutsLeft(bool teamIsAway) => _p.OffenseOf(teamIsAway).DefenseTimeoutsLeft;

    /// <summary>
    /// いまの回で使える伝令の枠（攻守共通）。規定回までは1試合3回、延長回は1イニング1回（特別規則 15）。
    /// タイムのポップアップが残りを「枠のうち何回」で描くための値＝UI が規則を持たないよう engine から渡す。
    /// </summary>
    public int TimeoutsPerPeriod =>
        _p.Inning > _p.Ctx.RegulationInnings ? TeamState.TimeoutsPerExtraInning : TeamState.TimeoutsPerGame;

    /// <summary>
    /// いまこの局面で自校（teamIsAway）が伝令をかけられるか（攻撃中なら攻撃伝令、守備中なら守備伝令の
    /// 残りが1以上）。UI の「タイム」ボタンの活性判定に使う。
    /// </summary>
    public bool CanCallTimeout(bool teamIsAway, bool? shownOffenseIsTop = null)
    {
        if (IsFinished) return false;
        return IsTeamOnOffense(teamIsAway, shownOffenseIsTop)
            ? OffenseTimeoutsLeft(teamIsAway) > 0
            : DefenseTimeoutsLeft(teamIsAway) > 0;
    }

    /// <summary>
    /// 設計書09 §3・issue #173: プレイヤーが今この打席境界で伝令をかける。自校（teamIsAway）が攻撃中なら
    /// 攻撃伝令（打者の緊張を数打席緩和）、守備中なら守備伝令（投手の動揺解除＋数打席の負補正緩和）を1回消費する。
    /// 残り0／試合終了なら <see cref="PlayerTimeoutResult.Unavailable"/> を返し、伝令を消費しない。
    ///
    /// <para>効果は既存のエンジン決定論経路（<c>TryUse*Timeout</c>＋<c>Start*Calm</c>／<c>ClearRattled</c>）を
    /// そのまま通す。これらは乱数を一切消費しないので、同シード＋同操作なら結果が再現し、統計帯・digest は不変。
    /// 効果は次に <see cref="Advance"/> で解決される打席から効く（今表示中の打席は既に確定済み）。
    /// AI/brain 駆動の伝令（<see cref="GameEngine"/>）と同じ伝令カウンタを共有する。</para>
    /// </summary>
    /// <para>messengerIndex（issue #716）＝伝令役にする控えの添字（<see cref="TimeoutMessengerCandidates"/> の並び）。
    /// null／範囲外＝伝令役なし（記録員が走る・係数1.0＝従来と同じ効き目）。</para>
    /// <para>決定列へ積む（issue #718）＝中断保存・シーク・交代の取り消し（再生し直し）で伝令が消えない。</para>
    /// <para>shownOffenseIsTop（issue #1246）＝画面に映っている半回の攻撃側が表か。渡すと攻守をその半回で決める
    /// （3アウト目の打球の再生中に押しても、エンジンの「次の半回」ではなく見えている局面の伝令になる）。
    /// 決定列にも確定した攻守を残す＝再生で同じ側に効く。</para>
    public PlayerTimeoutResult CallTimeout(bool teamIsAway, int? messengerIndex = null, bool? shownOffenseIsTop = null)
    {
        if (IsFinished) return PlayerTimeoutResult.Unavailable;
        bool? asOffense = shownOffenseIsTop is bool shown ? shown == teamIsAway : null;
        var reserves = SubstitutionCommands.MessengerCandidates(_p, teamIsAway,
            asOffense ?? SubstitutionCommands.IsOnOffense(_p, teamIsAway));
        var idx = messengerIndex is int i && i >= 0 && i < reserves.Count ? i : -1;
        var kind = SubstitutionCommands.CallTimeout(_p, teamIsAway, idx >= 0 ? idx : null, asOffense);
        if (kind == 0) return PlayerTimeoutResult.Unavailable;
        Record(new GameDecision(_confirmed, GameDecisionKind.Timeout, teamIsAway, BenchIndex: 0,
            TargetIndex: idx, PitchIndex: PendingPitchIndex, AsOffense: asOffense));
        return kind == 1 ? PlayerTimeoutResult.Offense : PlayerTimeoutResult.Defense;
    }

    /// <summary>
    /// 伝令役の候補（issue #716・#1736・#2305）＝未出場の控え＋交代で退いた選手、その後ろに攻撃伝令なら打者と走者以外の
    /// スタメン・守備伝令なら DH（<see cref="SubstitutionCommands.MessengerCandidates"/>）。<see cref="CallTimeout"/> の
    /// messengerIndex はこの並び＝<b>同じ shownOffenseIsTop を渡す</b>（攻守で並びが変わる）。
    /// 表示専用の読み口（乱数・状態を動かさない）。0人なら伝令役を選ばず記録員が走る扱い。
    /// </summary>
    public IReadOnlyList<Player> TimeoutMessengerCandidates(bool teamIsAway, bool? shownOffenseIsTop = null)
        => SubstitutionCommands.MessengerCandidates(_p, teamIsAway,
            SubstitutionCommands.IsOnOffense(_p, teamIsAway, shownOffenseIsTop));

    /// <summary>
    /// 1球采配（設計書15 Phase C-3）: 次の1球への打撃指示（強攻/待て）を予約する。
    /// offenseIsAway=打撃指示の対象（攻撃側）が先攻(away)か。null=指示解除。1球限り（消費後は自動で解除）。
    /// <see cref="ITacticsBrain"/> を経由しない手動操作＝プレイヤーの直接介入（PinchHitUpcoming と同型）。
    /// </summary>
    public void SetPitchBattingOverride(bool offenseIsAway, PitchBattingOverride? battingOverride)
    {
        _p.OffenseOf(offenseIsAway).SetPendingPitchBattingOverride(battingOverride);
        Record(new GameDecision(_confirmed, GameDecisionKind.PitchBattingOverride, offenseIsAway, BenchIndex: 0,
            Batting: battingOverride, PitchIndex: PendingPitchIndex));
    }

    /// <summary>守備の1球指示が予約のまま残っているか（offenseIsAway＝攻撃側が先攻か）。表示・検査用の読み口（issue #2998）。</summary>
    public bool HasPendingPitchDefenseOverride(bool offenseIsAway)
        => _p.OffenseOf(!offenseIsAway).HasPendingPitchDefenseOverride;

    /// <summary>
    /// 次の1球に効く打撃指示のうち、予約済みでまだ消費していないもの（issue #490）。
    /// offenseIsAway=攻撃側が先攻(away)か。**表示専用の読み口**で乱数も状態も動かさない（帯不変）。
    ///
    /// <para>敵AIのサインは解決の途中で決まるので、ここには出ない（先読みすると乱数順が動く）。
    /// 読めるのは監督が予約した1手だけ。</para>
    /// </summary>
    public PitchBattingOverride? PendingPitchBattingOverride(bool offenseIsAway)
        => _p.OffenseOf(offenseIsAway).PendingPitchBattingOverride;

    /// <summary>
    /// 1球采配（設計書15 Phase C-3・issue #492 で陣形も収容）: 次の1球への守備上書き（配球方針/ギア/内野・外野の
    /// 深さ）を予約する。offenseIsAway=攻撃側が先攻(away)か（守備側はその逆側に適用）。全項目nullで指示解除。1球限り。
    /// 「解除するまで続く」方針カード（配球/ギア/陣形）は、UI が采配窓ごとに現在の選択で再予約して寿命を維持する。
    /// </summary>
    /// <para>buntShift（issue #1473）＝バントシフト。null＝委任采配（brain）の判断のまま。陣形と同じく1球の口。</para>
    public void SetPitchDefenseOverride(bool offenseIsAway, PitchPolicy? policy, Pitching.PitcherGear? gear,
        DefenseDepth? infield = null, DefenseDepth? outfield = null, bool? buntShift = null)
    {
        _p.OffenseOf(!offenseIsAway).SetPendingPitchDefenseOverride(policy, gear, infield, outfield, buntShift);
        Record(new GameDecision(_confirmed, GameDecisionKind.PitchDefenseOverride, offenseIsAway, BenchIndex: 0,
            Policy: policy, Gear: gear, Infield: infield, Outfield: outfield, PitchIndex: PendingPitchIndex,
            BuntShift: buntShift));
    }

    /// <summary>
    /// 采配カード（2026-07-31）: 打撃姿勢を設定する。<b>解除するまで続く</b>（打席頭で毎回効く）。
    /// offenseIsAway=指示の対象（攻撃側）が先攻(away)か。<see cref="BattingApproach.Normal"/> で解除。
    /// 乱数を1発も消費しないので、同シード＋同操作なら結果が再現する。
    /// </summary>
    public void SetBattingApproach(bool offenseIsAway, BattingApproach approach)
    {
        _p.OffenseOf(offenseIsAway).SetBattingApproach(approach);
        Record(new GameDecision(_confirmed, GameDecisionKind.BattingApproach, offenseIsAway, BenchIndex: 0,
            Approach: approach, PitchIndex: PendingPitchIndex));
    }

    /// <summary>
    /// 采配カード（2026-07-31）: 守備の常時方針（配球・ギア・内野/外野の深さ・バントシフト）。<b>解除するまで続く</b>。
    /// teamIsAway=指示する側（守備側）が先攻か。null の項目は委任采配（brain）の判断のまま。
    /// </summary>
    public void SetStandingDefense(bool teamIsAway, PitchPolicy? policy, Pitching.PitcherGear? gear,
        DefenseDepth? infield, DefenseDepth? outfield, bool? buntShift = null)
    {
        _p.OffenseOf(teamIsAway).SetStandingDefense(policy, gear, infield, outfield, buntShift);
        Record(new GameDecision(_confirmed, GameDecisionKind.StandingDefense, !teamIsAway, BenchIndex: 0,
            Policy: policy, Gear: gear, Infield: infield, Outfield: outfield, PitchIndex: PendingPitchIndex,
            BuntShift: buntShift));
    }

    /// <summary>
    /// 際どい所（旧名くさい所・issue #872）: ゾーンの縁を突き、甘い球を投げない（四球も辞さない）。<b>解除するまで続く</b>
    /// （2026-11-23 オーナー判断・issue #1473）。
    /// teamIsAway=指示する側（守備側）が先攻か。on=false で取り消し。乱数を消費しない。
    /// </summary>
    public void SetPitchAround(bool teamIsAway, bool on)
    {
        _p.OffenseOf(teamIsAway).SetPitchAround(on);
        Record(new GameDecision(_confirmed, GameDecisionKind.PitchAround, !teamIsAway, BenchIndex: 0,
            On: on, PitchIndex: PendingPitchIndex));
    }

    /// <summary>
    /// ゴロゴー（issue #3521・設計書09 §1）: 内野ゴロなら三塁走者が、相手の守備位置や見込みによらずホームへ走る。その打席の間だけ続く。
    /// 三塁に走者がいて1アウト以下のときだけ効く（<see cref="ContactPlayRules"/>）。on=false で取り消し。乱数を消費しない。
    /// </summary>
    public void SetContactPlay(bool offenseIsAway, bool on)
    {
        _p.OffenseOf(offenseIsAway).SetContactPlay(on);
        Record(new GameDecision(_confirmed, GameDecisionKind.ContactPlay, offenseIsAway, BenchIndex: 0,
            On: on, PitchIndex: PendingPitchIndex));
    }

    /// <summary>
    /// 狙い球（issue #3683・設計書09 §1.1b）: 直球か変化球のどちらかだけを待つ。その打席の間だけ続き、2ストライクになると消える。
    /// 打撃姿勢と重ねて出せる。<see cref="PitchSit.None"/> で取り消し。乱数を消費しない。
    /// </summary>
    public void SetPitchSit(bool offenseIsAway, PitchSit sit)
    {
        _p.OffenseOf(offenseIsAway).SetPitchSit(sit);
        Record(new GameDecision(_confirmed, GameDecisionKind.PitchSit, offenseIsAway, BenchIndex: 0,
            PitchIndex: PendingPitchIndex, Sit: sit));
    }

    /// <summary>いまの狙い球（表示専用の読み口）。</summary>
    public PitchSit PitchSitOf(bool offenseIsAway) => _p.OffenseOf(offenseIsAway).PitchSit;

    /// <summary>ゴロゴーが入っているか（表示専用の読み口）。</summary>
    public bool ContactPlayOn(bool offenseIsAway) => _p.OffenseOf(offenseIsAway).ContactPlay;

    /// <summary>際どい所が入っているか（表示専用の読み口。乱数も状態も動かさない）。teamIsAway=守備側が先攻か。</summary>
    public bool PitchAroundOn(bool teamIsAway) => _p.OffenseOf(teamIsAway).PitchAround;

    /// <summary>
    /// 申告敬遠（issue #1473・設計書09 §2.2「ウエスト／申告敬遠は独立コマンド」）。teamIsAway=指示する側（守備側）が先攻か。
    /// 打席の頭の窓で押せばその打席を、打席の途中で押せば次の1球を投げる前に、投球なしの四球で終える。on=false で取り消し。
    /// 乱数を消費しない。決定列へ積む＝中断保存・シークで消えない。
    /// </summary>
    public void SetIntentionalWalk(bool teamIsAway, bool on = true)
    {
        _p.OffenseOf(teamIsAway).SetPendingIntentionalWalk(on);
        Record(new GameDecision(_confirmed, GameDecisionKind.IntentionalWalk, !teamIsAway, BenchIndex: 0,
            On: on, PitchIndex: PendingPitchIndex));
    }

    /// <summary>
    /// ウエスト（issue #1473）。teamIsAway=指示する側（守備側）が先攻か。次の1球を外す（ボール1つ）。3ボールでは外さない
    /// （<see cref="StealReadModel.CanPitchout"/>）。盗塁が重なれば捕手が優位、スクイズが重なれば外されて三塁走者が挟まれる。
    /// on=false で取り消し。乱数を消費しない。
    /// </summary>
    public void SetPitchout(bool teamIsAway, bool on = true)
    {
        _p.OffenseOf(teamIsAway).SetPendingPitchout(on);
        Record(new GameDecision(_confirmed, GameDecisionKind.Pitchout, !teamIsAway, BenchIndex: 0,
            On: on, PitchIndex: PendingPitchIndex));
    }

    /// <summary>
    /// 采配カード（2026-07-31）: 次に解決される打席の攻撃サイン（エンドラン等）を予約する。<b>1打席限り</b>。
    /// null=解除。委任采配（brain）の判断より優先する。
    /// </summary>
    public void SetOffensiveSign(bool offenseIsAway, OffensiveSign? sign)
    {
        _p.OffenseOf(offenseIsAway).SetPendingOffensiveSign(sign);
        Record(new GameDecision(_confirmed, GameDecisionKind.OffensiveSign, offenseIsAway, BenchIndex: 0,
            Sign: sign, PitchIndex: PendingPitchIndex));
    }

    /// <summary>
    /// 采配カード（2026-07-31）: 次の1球で盗塁を試みる。<b>1球限り</b>。start=null で解除。
    /// 走者がいなければエンジン側の在塁判定で自然に不発になる（指示自体は無害）。
    /// </summary>
    public void SetStealAttempt(bool offenseIsAway, StartType? start, StealTarget target = StealTarget.Second)
    {
        _p.OffenseOf(offenseIsAway).SetPendingSteal(start, target);
        Record(new GameDecision(_confirmed, GameDecisionKind.StealAttempt, offenseIsAway, BenchIndex: 0,
            Start: start, StealTarget: target, PitchIndex: PendingPitchIndex));
    }

    /// <summary>
    /// 週間球数制限に達した自校投手がいて、プレイヤーが交代先を選ぶまで <see cref="Advance"/>／
    /// <see cref="AdvancePitch"/> が進めない状態か（<see cref="GameContext.PlayerControlsPitcherChanges"/> が
    /// 真の試合限定）。<see cref="TeamState.CurrentPitcherAtWeeklyLimit"/> は副作用のない述語なので、
    /// プレイヤーが継投すれば（投手が入れ替わり球数が0に戻れば）次に読んだ時点で自然に false へ戻る＝
    /// 専用のリセット処理は持たない。
    /// </summary>
    public bool PendingForcedPitcherChange
    {
        get
        {
            if (!_ctx.PlayerControlsPitcherChanges || Current is null || IsFinished) return false;
            // この打席で試合が決着していれば、終わった試合の投手は替えさせない（issue #2518）。
            if (GameEngine.IsGameOverAfterPlate(_p)) return false;
            var sameHalf = _p.CurrentOuts < 3;
            var nextIsTop = sameHalf ? _p.CurrentIsTop : !_p.CurrentIsTop;
            var defense = _p.OffenseOf(!nextIsTop);
            return defense.Tactics is null && defense.CurrentPitcherAtWeeklyLimit();
        }
    }

    /// <summary>
    /// 次の打席を1つ解決して <see cref="Current"/> に載せる。試合終了・強制交代の待ち（<see cref="PendingForcedPitcherChange"/>／
    /// <see cref="PendingForcedSub"/>）なら false。
    /// </summary>
    public bool Advance()
    {
        if (AwaitingForcedChange) return false;
        if (IsFinished) return false;
        IsAtPitchWindow = false;
        // 1球ごとの采配窓（GameStepKind.Pitch, 設計書15）は読み飛ばし、打席が確定した境界だけを表に出す。
        // 従来どおりの打席単位供給（Pitch 窓で一時停止したいなら AdvancePitch を使う＝Phase D-1）。
        // 打席境界が返らず暴走したら（issue #288）フリーズではなく例外で落とす（下の安全弁）。
        GameStep step;
        var steps = 0;
        do
        {
            if (++steps > MaxStepsPerAdvance) throw ProgressionRunaway();
            if (!_steps.MoveNext())
            {
                IsFinished = true;
                Current = null;
                return false;
            }
            step = _steps.Current;
            ApplyPendingAfterStep(step);
            if (step.Kind != GameStepKind.Pitch) continue;
            // 読み飛ばした窓も数える（AdvancePitch・GameReplay.Restore と同じ数え方）。
            _pitchIndexInCurrentPa++;
            if (PendingForcedSub is null) continue;
            // 盗塁死で半回が終わったときの怪我（issue #3305）は、次の半回の最初の窓で分かる。打席へ入る前にここで止める。
            PendingPitchIndex = _pitchIndexInCurrentPa - 1;
            IsAtPitchWindow = true;
            return false;
        } while (step.Kind != GameStepKind.PlateAppearance);
        ConfirmPlateAppearance(step);
        return true;
    }

    /// <summary>
    /// 設計書15 Phase D-1: 真の1球進行。<see cref="GameStepKind.Pitch"/> 窓でも実際に止まり、
    /// 手動1球指示（<see cref="SetPitchBattingOverride"/>/<see cref="SetPitchDefenseOverride"/>）が
    /// 打席内の任意の球に届くようにする。無指示で呼び続けた場合は <see cref="Advance"/> と結果・RNG消費が完全一致する
    /// （進行粒度が細かくなるだけ＝帯不変）。
    /// </summary>
    public AdvancePitchResult AdvancePitch()
    {
        // 怪我の交代を先に出す（投手の怪我なら、継投すれば球数制限の待ちも一緒に消える）。
        if (PendingForcedSub is not null) return AdvancePitchResult.AwaitingForcedSub;
        if (PendingForcedPitcherChange) return AdvancePitchResult.AwaitingForcedPitcherChange;
        if (IsFinished) return AdvancePitchResult.Finished;
        IsAtPitchWindow = false;
        if (!_steps.MoveNext())
        {
            IsFinished = true;
            Current = null;
            return AdvancePitchResult.Finished;
        }
        var step = _steps.Current;
        ApplyPendingAfterStep(step);
        if (step.Kind == GameStepKind.Pitch)
        {
            PendingPitchIndex = _pitchIndexInCurrentPa;
            _pitchIndexInCurrentPa++;
            IsAtPitchWindow = true;
            return AdvancePitchResult.Pitch;
        }
        ConfirmPlateAppearance(step);
        return AdvancePitchResult.PlateAppearance;
    }

    /// <summary>
    /// 直前に投げ終えた1球（<see cref="GameContext.CapturePitches"/> が真のときだけ非null）。
    ///
    /// <para>采配窓は各投球の<b>手前</b>にあるので、<see cref="AdvancePitch"/> が
    /// <see cref="AdvancePitchResult.Pitch"/> を返した時点で「1つ前の球」が投げ終わっている＝ここに載る。
    /// 打席の頭（まだ1球も投げていない窓）では前の打席の球が残るので、そこは <see cref="CurrentAtBat"/> を見る
    /// （<see cref="LiveAtBat.PitchNumberInPa"/> が1なら打席の頭）。</para>
    /// </summary>
    public LivePitch? LastPitch => _p.LastPitch;

    /// <summary>
    /// いま止まっている采配窓の局面＝<b>これから投げる1球</b>（<see cref="GameContext.CapturePitches"/> が
    /// 真のときだけ非null）。打席の頭でも埋まるので、UI は1球目を投げる前に打者を出してサインを受け付けられる。
    /// <see cref="AdvancePitch"/> が <see cref="AdvancePitchResult.Pitch"/> を返した直後に読む。
    /// </summary>
    public LiveAtBat? CurrentAtBat => _p.LiveAtBat;

    private void ConfirmPlateAppearance(GameStep step)
    {
        var e = _p.Log[step.LogIndex];

        // 投球列（設計書15 §4）: AtBatSession が解いた実データを最優先（バント・スクイズを含む全経路で入る）。
        // 合成に落ちるのは、投球0の申告敬遠と打席の頭で効かせたデバッグの強制発動だけ、結果と整合する合成列にフォールバックする（打席固有シード＝メインRNG非依存）。
        PitchSequence pitchSeq;
        if (e.PitchLog is { Count: > 0 } pitchLog)
        {
            // 変換は PitchTokenFactory の1本に集約（1球ごとの供給 LivePitch と同じ経路＝描き方が食い違わない）。
            pitchSeq = new PitchSequence(
                pitchLog.Select((p, i) => PitchTokenFactory.From(
                    p, _ctx, e.BaseFirstBefore, e.BaseSecondBefore, e.BaseThirdBefore,
                    i == 0 ? default : FullCountStart.Runners(e.OutsBefore, pitchLog[i - 1].BallsAfter, pitchLog[i - 1].StrikesAfter,
                        e.BaseFirstBefore, e.BaseSecondBefore, e.BaseThirdBefore))).ToList());
        }
        else
        {
            var seed = PitchSequenceSynthesizer.SeedFrom(step.LogIndex, step.Inning, step.IsTop, e.Pitches, e.Result);
            pitchSeq = PitchSequenceSynthesizer.Synthesize(e.Result, e.Pitches, seed, e.IntentionalWalk);
        }
        Current = new LivePlateAppearance
        {
            Inning = step.Inning,
            IsTop = step.IsTop,
            AwayScore = AwayScore,
            HomeScore = HomeScore,
            BatterName = e.BatterName,
            RunsScored = e.RunsScored,
            Result = e.Result,
            IntentionalWalk = e.IntentionalWalk,
            Play = e.Timeline is null ? null : PlayTimelineAdapter.ToPlaybackPlay(e.Timeline),
            PitchSeq = pitchSeq,
            OutsBefore = e.OutsBefore,
            BaseFirstBefore = e.BaseFirstBefore,
            BaseSecondBefore = e.BaseSecondBefore,
            BaseThirdBefore = e.BaseThirdBefore,
            BaseFirstAfter = e.BaseFirstAfter,
            BaseSecondAfter = e.BaseSecondAfter,
            BaseThirdAfter = e.BaseThirdAfter,
            BatterOrder = e.BatterOrder,
            BatterSourceId = e.BatterSourceId,
            BatterBats = e.BatterBats,
            BatterPosition = e.BatterPosition,
            PitcherSourceId = e.PitcherSourceId,
            PitcherName = e.PitcherName ?? "",
            PitcherThrows = e.PitcherThrows,
            PitcherStyle = e.PitcherStyle,
            BatterLegLift = e.BatterLegLift,
            BatterNumber = e.BatterNumber,
            PitcherNumber = e.PitcherNumber,
            BatterConditionValue = e.BatterConditionValue,
            PitcherConditionValue = e.PitcherConditionValue,
        };
        _confirmed++;
        _pitchIndexInCurrentPa = 0;
        PendingPitchIndex = 0;
    }

    /// <summary>
    /// ライブ観戦のスナップショット（両チームの現ラインナップ＋現投手の今日の成績・現在の攻撃側/打者）。
    /// 3カラムのスタメン列とマッチアップHUDの今日成績を、UI再計算せずここから引く（不変条件: 数値はエンジン集計から）。
    /// <see cref="Advance"/> 後に呼ぶ（<see cref="Current"/> の攻撃側/打順を反映）。観測データ＝試合結果に影響しない。
    ///
    /// <para>球数（issue #397）: engine の球数集計（<see cref="TeamState.AddPitches"/>）は打席が確定した時に
    /// まとめて加算されるため、<see cref="AdvancePitch"/> で1球ごとに呼んでも据え置きに見える。ここでは
    /// <see cref="PendingPitchIndex"/>（進行中の打席で既に投げた球数・打席確定時に0へリセット済み＝二重計上なし）を
    /// 守備側の <see cref="LivePitcherToday"/> にだけ乗せる。攻撃側チームの現投手は今投げていないので常に0。
    /// 守備側の判定は <see cref="GameProgress.LiveAtBat"/>（<see cref="GameContext.CapturePitches"/> が真の時だけ
    /// 存在＝采配窓ごとに最新化される）から取る。存在しなければ判定不能として両チームとも0にする。</para>
    ///
    /// <para>伝令（issue #1177）: 両校の「攻撃伝令／守備伝令が効いているか」を効果窓の残り打席（&gt;0）から
    /// 読むだけで載せる。乱数・判定には触れない。</para>
    ///
    /// <para>動揺（issue #1178）: 両校の現投手の <see cref="TeamState.PitcherRattled"/> を読むだけで載せる。</para>
    /// </summary>
    public MatchLiveSnapshot Snapshot()
    {
        var liveAtBat = _p.LiveAtBat;
        var awayIsDefending = liveAtBat is not null && !liveAtBat.IsTop;
        var homeIsDefending = liveAtBat is not null && liveAtBat.IsTop;
        var away = new LiveTeamSnapshot(_p.Away.LiveLineup(),
            _p.Away.LivePitcherLine(awayIsDefending ? LivePendingPitches : 0),
            _p.Away.LiveReserves(), _p.Away.LiveReservePitchers(),
            _p.Away.OffenseCalmPa > 0, _p.Away.DefenseCalmPa > 0, _p.Away.PitcherRattled);
        var home = new LiveTeamSnapshot(_p.Home.LiveLineup(),
            _p.Home.LivePitcherLine(homeIsDefending ? LivePendingPitches : 0),
            _p.Home.LiveReserves(), _p.Home.LiveReservePitchers(),
            _p.Home.OffenseCalmPa > 0, _p.Home.DefenseCalmPa > 0, _p.Home.PitcherRattled);
        // 攻撃側・打順は投球窓（LiveAtBat）を優先する。Current は「直前に確定した打席」なので、表の3アウト直後に
        // 裏の投球窓へ入っても表のまま＝同じスナップショット内で守備側（上の LiveAtBat 由来）と食い違う。
        // LiveAtBat が無い（CapturePitches 偽）ときだけ従来どおり Current。
        var offenseIsTop = liveAtBat?.IsTop ?? Current?.IsTop ?? true;
        var batterOrder = liveAtBat?.BatterOrder ?? Current?.BatterOrder ?? 0;
        return new MatchLiveSnapshot(away, home, offenseIsTop, batterOrder,
            _p.Away.LiveLine(), _p.Home.LiveLine(), _p.Ctx.ResolvedWeather, _p.Ctx.StadiumName, _p.Ctx.ResolvedWind);
    }

    /// <summary>
    /// 対決ビューの背番号デカール・頭上フルネームラベル用（issue #393）。守備側チームの現在の守備位置→選手。
    /// <paramref name="offenseIsTop"/> は現在の攻撃側が先攻(表)なら true（守備側はその逆）。呼び出し側が
    /// 打球プレー開始のたびに呼び直す前提＝観測専用・試合結果に影響しない。
    /// </summary>
    public DuelFieldIdentity CurrentDefenseIdentity(bool offenseIsTop)
        => DuelFieldIdentity.Build(_p.OffenseOf(!offenseIsTop));

    /// <summary>
    /// 打者の体つき（0＝細身〜1＝がっしり。<see cref="BodyBuild"/>）。名簿から引くので、交代した選手でも答える。見つからなければ細身。
    /// 観測専用・試合結果に影響しない。
    /// </summary>
    public double BodyBuildOf(bool offenseIsTop, int? sourceId, string name)
        => _p.OffenseOf(offenseIsTop).FindOnRoster(sourceId, name) is { } p ? BodyBuild.Of(p.Power) : 0.0;

    /// <summary>確定済み打席のプレー記録（観測専用・読み取りのみ）。本日成績の略記列は UI がここから引く。</summary>
    public IReadOnlyList<PlayLogEntry> PlayLog => _p.Log;

    /// <summary>継投ログ（issue #209 表現。継投・投野交代・野手登板）。交代パネルの表示に使う。観測専用。</summary>
    public System.Collections.Generic.IReadOnlyList<PitchingChangeEvent> PitchingChanges => _p.PitchingChanges;

    /// <summary>
    /// 選手交代のログ（issue #920 交代テロップ）。両校の代打・代走・守備交代・継投・守備位置の変更・DH解除。
    /// 交代の下書きを取り消すと再生し直すので、件数が減ることがある。観測専用。
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<SubstitutionEvent> Substitutions => _p.Substitutions;

    /// <summary>
    /// 采配AIが送った伝令のログ（issue #1739。相手校の伝令を画面で見せる）。打席の頭で積まれる。
    /// 自校の伝令（<see cref="CallTimeout"/>）は含まない。交代の下書きの取り消しで再生し直すと件数が減ることがある。観測専用。
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<TimeoutEvent> Timeouts => _p.Timeouts;

    /// <summary>
    /// スキップ: 以降の采配を委任AI（設計書11・自分の采配能力＝TacticalSense）へ委ね、残りを一括解決して
    /// 最終結果を返す。途中までの采配（適用済みの代打など）は状態に載っているので当然引き継がれる。
    /// managerIsAway=委任する監督のチームが先攻(away)か。委任先は該当チームのみ（相手は従来どおり）。
    /// </summary>
    public GameResult SkipDelegateToAi(bool managerIsAway, int managerTacticalSense, int tierRank = 5)
    {
        var brain = new AiTacticsBrain(AiProfile.Delegated(managerTacticalSense, tierRank));
        _p.OffenseOf(managerIsAway).OverrideTactics(brain);
        // 決定列へ積む＝保存した試合の再生（GameReplay）が委任の始まりを同じ位置で再現する。
        Record(new GameDecision(_confirmed, GameDecisionKind.DelegateToAi, managerIsAway,
            BenchIndex: tierRank, PitchIndex: PendingPitchIndex, TargetIndex: managerTacticalSense));
        return DrainToEnd();
    }

    /// <summary>残りを采配追加なしで一括解決して最終結果を返す（「手動で最後まで」の残り消化）。</summary>
    public GameResult FinishRemaining() => DrainToEnd();

    // ===== シーク・早送り（設計書17 §6.2, F4）。すべて既存の再生機構の上に載る＝結果は変わらない。 =====

    /// <summary>N打席ぶん進める（早送り）。試合が終わったらそこで止まる。戻り値=実際に進めた打席数。</summary>
    public int AdvancePa(int n)
    {
        var moved = 0;
        while (moved < n && Advance()) moved++;
        return moved;
    }

    /// <summary>
    /// 今の半イニングが終わるまで進める（早送り）。戻り値=進めた打席数。止まり方は次のどれか:
    /// <list type="bullet">
    /// <item>3アウト目の打席が確定した（<see cref="GameProgress.CurrentOuts"/> が3）＝打席の境界。<see cref="IsAtPitchWindow"/> は false</item>
    /// <item>盗塁死などで打席を確定せずに半回が終わった（issue #2517）＝<b>次の半回の最初の采配窓</b>。
    /// 試合は進んでいるのに <see cref="IsAtPitchWindow"/> が true になる（1球も投げていないかは <see cref="IsStillAtWindow"/> で見る）</item>
    /// <item>同じく打席を確定せずに半回が終わり、次の半回が窓を開かずに打席を確定した（申告敬遠）＝その打席の境界</item>
    /// <item>球数制限の交代待ち（<see cref="PendingForcedPitcherChange"/>）・怪我と足つりの交代待ち（<see cref="PendingForcedSub"/>）・試合終了</item>
    /// </list>
    /// </summary>
    public int AdvanceUntilInningEnd()
    {
        var moved = 0;
        // 始めた半回。いま Pitch 窓で止まっていればその窓の半回、そうでなければ最初に読んだ歩の半回（issue #2517）。
        (int Inning, bool IsTop)? half = IsAtPitchWindow && _steps.Current is { } cur ? (cur.Inning, cur.IsTop) : null;
        while (true)
        {
            if (AwaitingForcedChange || IsFinished) return moved;
            IsAtPitchWindow = false;
            GameStep step;
            var steps = 0;
            while (true)
            {
                if (++steps > MaxStepsPerAdvance) throw ProgressionRunaway();
                if (!_steps.MoveNext())
                {
                    IsFinished = true;
                    Current = null;
                    return moved;
                }
                step = _steps.Current;
                ApplyPendingAfterStep(step);
                half ??= (step.Inning, step.IsTop);
                if (step.Kind == GameStepKind.PlateAppearance) break;
                if (step.Kind == GameStepKind.Pitch && (step.Inning, step.IsTop) != half.Value)
                {
                    // 盗塁死などで打席を確定せずに半回が終わった。次の半回の最初の窓で止める（AdvancePitch と同じ窓の状態）。
                    PendingPitchIndex = _pitchIndexInCurrentPa;
                    _pitchIndexInCurrentPa++;
                    IsAtPitchWindow = true;
                    return moved;
                }
                // 同じ半回で読み飛ばした Pitch 窓も数える（GameReplay.Restore・AdvancePitch と同じ数え方）。
                if (step.Kind == GameStepKind.Pitch) _pitchIndexInCurrentPa++;
            }
            ConfirmPlateAppearance(step);
            moved++;
            if (_p.CurrentOuts >= 3 || (step.Inning, step.IsTop) != half.Value) return moved;
        }
    }

    /// <summary>
    /// 交代の下書きを始める（issue #718）。以降の交代・伝令は従来どおりその場で試合に反映されるが、
    /// <see cref="CancelSubstitutionDraft"/> で開始時点へまとめて戻せる。<see cref="CommitSubstitutionDraft"/> で確定。
    /// 既に下書き中なら何もしない（開始点は最初の1回）。乱数・状態は動かさない。
    /// </summary>
    public void BeginSubstitutionDraft()
    {
        if (IsFinished) return;
        _draftMark ??= _decisions.Count;
    }

    /// <summary>下書き中か（<see cref="BeginSubstitutionDraft"/> 後、確定・取り消し前）。</summary>
    public bool InSubstitutionDraft => _draftMark is not null;

    /// <summary>下書きを開始してから積んだ決定の数（＝予約した交代・伝令の数）。下書き外は0。</summary>
    public int SubstitutionDraftCount => _draftMark is int m ? _decisions.Count - m : 0;

    /// <summary>下書きを確定する（試合に反映済みの交代をそのまま残す）。</summary>
    public void CommitSubstitutionDraft() => _draftMark = null;

    /// <summary>
    /// 下書きを取り消す（issue #718）。開始後に積んだ決定を捨て、同じ位置へ先頭から再生し直す
    /// （<see cref="SeekTo"/> と同じ経路＝決定論。乱数の位置も元どおり）。直近の打席（<see cref="Current"/>）と
    /// 終了フラグは保つ。何も積んでいなければ再生せずに終える。
    /// </summary>
    public void CancelSubstitutionDraft()
    {
        if (_draftMark is not int mark) return;
        _draftMark = null;
        if (_decisions.Count <= mark) return;
        _decisions.RemoveRange(mark, _decisions.Count - mark);
        var current = Current;
        var finished = IsFinished;
        var pending = PendingPitchIndex;
        var atWindow = IsAtPitchWindow;
        SeekTo(_confirmed, _pitchIndexInCurrentPa);
        Current = current;
        IsFinished = finished;
        PendingPitchIndex = pending;
        IsAtPitchWindow = atWindow;
        // 下書きより前に確定した交代が同じ窓にあれば、再生後の観測（窓の対戦）も今の実体へ合わせる。
        RefreshLiveMatchupAfterSubstitution();
    }

    /// <summary>
    /// 指定の位置（確定打席数, 打席内の消化球数）へシークする（設計書17 §6.2）。
    /// 実装は「先頭から再生し直す」だけなので、往復しても同じ場面・同じトレースになる（決定論そのもの）。
    /// 進む方向のシークでも再生し直す（現在位置からの差分進行と結果は同じだが、経路を1本に保つため）。
    ///
    /// <para><b>観測への影響</b>: 再生は実際の再シミュレーションなので、<c>CaptureTrace</c> が有効なら
    /// 再生ぶんの <see cref="Debugging.PitchTrace"/> がもう一度シンクへ流れる。HUD のリングバッファは
    /// 「今見えている試合」をそのまま映すので問題にならないが、JSONL へ書いている最中にシークすると
    /// 同じ試合が2本ぶん記録される点は意識しておくこと。</para>
    /// </summary>
    public void SeekTo(int plateAppearances, int pitchesInCurrentPa = 0)
    {
        if (plateAppearances < 0 || pitchesInCurrentPa < 0)
            throw new System.ArgumentOutOfRangeException(nameof(plateAppearances), "シーク位置は0以上である必要があります。");

        var save = Save() with
        {
            ConfirmedPlateAppearances = plateAppearances,
            ConfirmedPitchesInCurrentPa = pitchesInCurrentPa,
        };
        var resumed = GameReplay.Restore(_awayTeam, _homeTeam, _ctx, save, _scenarioStart,
            _awayPitchRecovery, _homePitchRecovery, _awayPriorWeekPitches, _homePriorWeekPitches);
        _p = resumed.Progress;
        _steps = resumed.Steps;
        _pending = resumed.Pending.Count > 0 ? resumed.Pending : null;
        _pendingPa = resumed.PaIndex;
        _pendingPitch = resumed.PitchIndex;

        // 再生後の見かけの状態を組み直す（スコアは _p 直読みなので同期不要）。
        _confirmed = _p.Log.Count;
        _pitchIndexInCurrentPa = pitchesInCurrentPa;
        PendingPitchIndex = pitchesInCurrentPa > 0 ? pitchesInCurrentPa - 1 : 0;
        IsFinished = false;
        // 采配窓で止まった状態を復元したなら、窓の印を立てる（#2999）。印は決定に刻まれ（Record・#2275）、
        // 無いと再生側が半回の先頭打者の1球指示を境界の決定として扱い、予約の掃除で消してしまう。
        // 保存球数が実際の打席の球数を超えて打席が確定した場合（_steps.Current が Pitch でない）は立てない。
        IsAtPitchWindow = pitchesInCurrentPa > 0 && _steps.Current?.Kind == GameStepKind.Pitch;
        Current = null;
    }

    /// <summary>
    /// 今の場面を指す再現トークン（設計書17 §3.3）。HUD に常時表示してコピーする用。
    /// RNG状態を捕捉できない乱数源で構築した場合は null。
    /// </summary>
    public Debugging.ReproToken? ReproToken()
    {
        var state = _rngState ?? (_seedable ? new Xoshiro256Random(_seed).CaptureState() : null);
        if (state is null) return null;
        return new Debugging.ReproToken(state, _confirmed, _pitchIndexInCurrentPa,
            Debugging.ReproToken.Fingerprint(_awayTeam, _homeTeam, _ctx, _scenarioStart));
    }

    /// <summary>次の1打席に効く強制発動を予約する（設計書17 §6.1, F4・デバッグ経路専用）。</summary>
    public void ForceNext(Debugging.ForcedOutcome outcome)
    {
        _p.ForceNext(outcome);
        // 決定列へも積む＝シーク・トークン復元（再生し直し）で予約が落ちない（issue #1285）。
        Record(new GameDecision(_confirmed, GameDecisionKind.ForcedOutcome, false, BenchIndex: 0,
            PitchIndex: PendingPitchIndex, Forced: outcome));
    }

    private GameResult DrainToEnd()
    {
        var steps = 0;
        while (_steps.MoveNext())
        {
            if (++steps > MaxStepsPerAdvance) throw ProgressionRunaway();
            ApplyPendingAfterStep(_steps.Current);
            // Pitch 窓（設計書15）は打席確定ではないのでスコア加算・確定カウントの対象外。
            if (_steps.Current.Kind != GameStepKind.PlateAppearance) continue;
            _confirmed++;
        }
        IsFinished = true;
        Current = null;
        return GameEngine.BuildResult(_p);
    }

    /// <summary>進行体の暴走（issue #288）を表す例外。<see cref="MaxStepsPerAdvance"/> を超えたときに投げる。</summary>
    private static System.InvalidOperationException ProgressionRunaway()
        => new("MatchProgression の進行が安全上限（" + MaxStepsPerAdvance +
            " ステップ）を超えました。打席境界が返らず暴走しています（進行体の破損の疑い・issue #288）。");

    /// <summary>ここまでの進行から最終結果を組む（全打席 Advance し終えた後に呼ぶ）。</summary>
    public GameResult BuildResult() => GameEngine.BuildResult(_p);
}
