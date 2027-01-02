using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 試合の中断保存（設計書09 采配進行の中断安全＝「最後に確定した打席までの状態を保存」）。
///
/// 決定論エンジンなので、状態グラフ（TeamState/RNG/走者…）をそのままシリアライズする代わりに、
/// **シード＋確定打席数（＋将来は采配決定列）だけ**を保存し、復元は「同シードで先頭から確定打席数ぶん
/// 再生して同一状態を再構築」する。保存物は小さく完全にシリアライズ可能で、これ自体が決定論の一部。
/// 打席途中で保存しても、再生が enumerator の位置を正確に復元するため中断なし実行と一致する。
/// </summary>
public sealed record GameSaveState(ulong Seed, int ConfirmedPlateAppearances)
{
    /// <summary>適用した采配決定列（代打/代走/サイン/伝令）。再生時に同じ打席・同じ球で適用する。</summary>
    public IReadOnlyList<GameDecision> Decisions { get; init; } = System.Array.Empty<GameDecision>();

    /// <summary>
    /// 開始時点の RNG 内部状態（設計書17 §3.2, F0）。非null なら <see cref="Seed"/> より優先して復元に使う。
    /// シードを持たない乱数源（大会の隔離Fork ストリーム）で始まった試合を中断保存できるようにするための追加。
    /// 既存セーブは null＝従来どおり <see cref="Seed"/> から復元する（完全後方互換）。
    /// </summary>
    public ulong[]? RngState { get; init; }

    /// <summary>
    /// 現在の打席の中で確定済みの投球窓の数（設計書17 §3.2 / §6.2, F0）。
    /// <see cref="ConfirmedPlateAppearances"/> ぶん再生したあと、さらにこの数だけ
    /// <see cref="GameStepKind.Pitch"/> 窓を進めた位置で復元する＝pitch粒度のシーク。
    /// 既定0＝打席境界での復元（従来と完全一致）。
    /// </summary>
    public int ConfirmedPitchesInCurrentPa { get; init; }
}

/// <summary>
/// 采配決定の1件（中断保存で再生時に適用する）。代打（BenchIndex）と1球采配（設計書15 Phase C-3,
/// PitchBattingOverride/PitchPolicy/PitcherGear）の両方をこの1レコードで表現する（種別ごとに使うフィールドのみ埋める）。
/// </summary>
/// <param name="PitchIndex">
/// 設計書15 Phase D: AtStep で示す打席の中で、何球目（0始まり）に適用するか。既定0＝打席の最初の球。
/// Advance() ベースの旧セーブは常に0（打席頭適用）で、そのまま新しい適用点でも互換に読める。
/// AdvancePitch() で打席途中に一時停止して予約した場合のみ、その時点の球数が入る。
/// </param>
/// <param name="BenchIndex">
/// 交代で「入る」選手の添字。控え（Team.Reserves＝投手も含む控え全員の1本の名簿・issue #381）の添字。
/// <see cref="GameDecisionKind.PinchHit"/>/<see cref="GameDecisionKind.PinchRun"/>/<see cref="GameDecisionKind.DefensiveSub"/>/
/// <see cref="GameDecisionKind.ChangePitcher"/> とも同じ名簿を引く（投手交代の候補は TeamState.AvailablePitcherCandidates）。
/// </param>
/// <param name="TargetIndex">
/// 交代で「退く」側の指定。<see cref="GameDecisionKind.PinchRun"/> は塁の添字（0=一塁,1=二塁,2=三塁）、
/// <see cref="GameDecisionKind.DefensiveSub"/> は打順スロット（0-8）。
/// <see cref="GameDecisionKind.SwapDefense"/> は入替の片側の打順スロット（もう片側は BenchIndex）。他の種別では未使用。
/// </param>
/// <param name="At">
/// <see cref="GameDecisionKind.ReleaseDh"/> でDHの選手が就く守備位置（null＝DHはそのまま退場）。
/// <see cref="GameDecisionKind.ConvertRelief"/> では元投手が就く守備位置。
/// <see cref="GameDecisionKind.PromoteDhToMound"/> では今の投手が就く守備位置（null＝今の投手は退場）。
/// </param>
/// <param name="On">
/// スイッチ系の指示を入れる（true）／解く（false）。<see cref="GameDecisionKind.SwapPitcherWithFielder"/> では
/// 旧投手を守備に残すか（true＝残す）。ほかの種別では未使用。
/// </param>
public sealed record GameDecision(
    int AtStep, GameDecisionKind Kind, bool OffenseIsAway, int BenchIndex,
    PitchBattingOverride? Batting = null, PitchPolicy? Policy = null, Pitching.PitcherGear? Gear = null,
    int PitchIndex = 0, int TargetIndex = 0, Field.FieldPosition? At = null,
    // 采配カードの拡充（2026-07-31）。既存の決定列は末尾追加＝古い保存の読み出しに影響しない。
    BattingApproach? Approach = null, OffensiveSign? Sign = null,
    StartType? Start = null, StealTarget StealTarget = StealTarget.Second,
    DefenseDepth? Infield = null, DefenseDepth? Outfield = null,
    bool On = false,
    // Timeout 専用（issue #1246）: 伝令の攻守を呼び出し側が確定させたときだけ入る（画面に映っている半回で決める）。
    // null＝従来どおり局面から導出（古い決定列）。
    bool? AsOffense = null,
    // ForcedOutcome 専用（設計書17 §6.1・issue #1285）: 予約した強制発動。復元・シークで落ちないよう決定列へ積む。
    Debugging.ForcedOutcome? Forced = null,
    // PitchDefenseOverride・StandingDefense のバントシフト（issue #1473・#2466）。null＝指示なし（古い決定列）。
    bool? BuntShift = null,
    // 采配窓（AdvancePitch が Pitch を返した直後）で積んだか（issue #2275）。PitchIndex=0 は「打席の境界」と
    // 「その打席の1球目の窓」の両方を指し、間に半回の頭の処理（予約の破棄・守備固めなど）が挟まるので、
    // 再生はこれで当てる時点を分ける。false＝境界（古い決定列も境界として読む＝従来どおり）。
    bool AtPitchWindow = false,
    // PitchSit 専用（狙い球・issue #3683）。None＝解く（古い決定列には無い）。
    PitchSit Sit = PitchSit.None);

public enum GameDecisionKind
{
    PinchHit,
    /// <summary>1球采配の手動指示（設計書15 Phase C-3）。OffenseIsAway=打撃指示の対象側（攻撃側）か。</summary>
    PitchBattingOverride,
    /// <summary>1球采配の守備側手動指示（設計書15 Phase C-3）。OffenseIsAway=攻撃側の判定に使う（守備側はその逆）。</summary>
    PitchDefenseOverride,
    /// <summary>代走（設計書09 §6）。OffenseIsAway=攻撃側が先攻か。TargetIndex=塁の添字。</summary>
    PinchRun,
    /// <summary>投手交代（指名継投, 設計書09 §6）。OffenseIsAway=**守備側**が先攻か。BenchIndex=投手交代候補添字（issue #137）。</summary>
    ChangePitcher,
    /// <summary>守備交代（設計書09 §6）。OffenseIsAway=**守備側**が先攻か。TargetIndex=打順スロット。</summary>
    DefensiveSub,
    /// <summary>DH解除（設計書09 §6・不可逆）。OffenseIsAway=**守備側**が先攻か。At=DHが就く守備位置。</summary>
    ReleaseDh,
    /// <summary>
    /// 守備位置の入替＝コンバート（設計書09 §2 / issue #235）。OffenseIsAway=**守備側**が先攻か。
    /// TargetIndex=打順スロットA／BenchIndex=打順スロットB。選手の出入りが無いので交代回数を消費しない。
    /// </summary>
    SwapDefense,
    /// <summary>
    /// コンバート継投（issue #235）。OffenseIsAway=**守備側**が先攻か。At=元投手が就く守備位置、
    /// BenchIndex=投手交代候補（TeamState.AvailablePitcherCandidates）の添字。
    /// </summary>
    ConvertRelief,
    /// <summary>
    /// 継投（issue #256 統合守備割当）。OffenseIsAway=**守備側**が先攻か。BenchIndex=継投候補
    /// （TeamState.ReliefRankingCandidates＝控え全員＋在フィールド野手）の添字。在フィールド野手なら投野交代で
    /// 守備穴を backfill する。AIの継投（GameEngine）と同一の候補集合・同一ルータ（RelieveWith）を通る。
    /// </summary>
    Relieve,
    /// <summary>
    /// 投野交代（issue #452）。OffenseIsAway=**守備側**が先攻か。BenchIndex=継投候補
    /// （TeamState.ReliefRankingCandidates）の添字。在フィールド野手なら現投手と守備位置を<b>そのまま入れ替える</b>
    /// （控えからの自動補充をしない）。プレイヤーが2枠を指す明示操作専用で、AIの継投は <see cref="Relieve"/> を通る。
    /// </summary>
    SwapPitcherWithFielder,
    /// <summary>
    /// 守備割当（issue #256 統合守備割当）。OffenseIsAway=**守備側**が先攻か。TargetIndex=就かせる守備スロット（打順0-8）、
    /// BenchIndex=控え候補（TeamState.AvailablePitcherCandidates＝控え全員）の添字。就いていた選手は退場する
    /// （守備固め／守備割当）。役割（投/野）で候補を分けない（#93）。
    /// </summary>
    DefenseAssign,
    /// <summary>打撃姿勢（2026-07-31）。OffenseIsAway=**攻撃側**が先攻か。Approach=姿勢。解除するまで続く。</summary>
    BattingApproach,
    /// <summary>守備の常時方針（2026-07-31）。OffenseIsAway=**攻撃側**が先攻か（指示は守備側＝その逆に載る）。</summary>
    StandingDefense,
    /// <summary>攻撃サイン（2026-07-31・エンドラン等）。OffenseIsAway=**攻撃側**が先攻か。1打席限り。</summary>
    OffensiveSign,
    /// <summary>盗塁（2026-07-31）。OffenseIsAway=**攻撃側**が先攻か。Start=始動種別／StealTarget=狙う塁。1球限り。</summary>
    StealAttempt,
    /// <summary>
    /// プレイヤーの伝令（issue #718。取り消しの再生で伝令が消えないよう決定列へ積む）。OffenseIsAway=**伝令をかけた側**が先攻か。
    /// TargetIndex=伝令役の控えの添字（TeamState.AvailableReserves。−1＝伝令役なし）。攻守はその時点の局面で決まる。
    /// </summary>
    Timeout,
    /// <summary>際どい所（旧名くさい所・issue #872）。OffenseIsAway=**攻撃側**が先攻か（指示は守備側＝その逆に載る）。On=入れる／解く。解除するまで続く。</summary>
    PitchAround,
    /// <summary>強制発動の予約（設計書17 §6.1・issue #1285。デバッグ経路専用）。Forced=発動の種類。次の1打席に一度だけ効く。</summary>
    ForcedOutcome,
    /// <summary>申告敬遠（issue #1473）。OffenseIsAway=**攻撃側**が先攻か（指示は守備側＝その逆に載る）。On=入れる／解く。その打席だけ。</summary>
    IntentionalWalk,
    /// <summary>ウエスト（issue #1473）。OffenseIsAway=**攻撃側**が先攻か（指示は守備側＝その逆に載る）。On=入れる／解く。1球限り。</summary>
    Pitchout,
    /// <summary>DHの選手の登板（規則5.11・issue #1725）。OffenseIsAway=**守備側**が先攻か。DH は消滅する。旧投手は退場するか、At（守備位置）を渡されたらその守備位置に残る。</summary>
    PromoteDhToMound,
    /// <summary>
    /// スキップ（以降の采配を委任AIへ委ねる・<see cref="Timeline.Playback.MatchProgression.SkipDelegateToAi"/>）。
    /// OffenseIsAway=委任する監督のチームが先攻か。TargetIndex=監督の采配能力／BenchIndex=ティア。
    /// 決定列へ積む＝保存した試合の再生で、委任後の采配が同じ打席・同じ球から再現される。
    /// </summary>
    DelegateToAi,
    /// <summary>
    /// 怪我・足つりの強制交代（issue #3305）。OffenseIsAway=**交代する側**が先攻か。BenchIndex=控え（TeamState.Reserves）の添字。
    /// 誰を代えるかは、その時点で待っている選手（TeamState.NextToLeave）から決まる。
    /// </summary>
    ForcedSub,
    /// <summary>ゴロゴー（issue #3521）。OffenseIsAway=**攻撃側**が先攻か。On=入れる／解く。その打席の間だけ続く。</summary>
    ContactPlay,
    /// <summary>狙い球（issue #3683）。OffenseIsAway=**攻撃側**が先攻か。Sit=狙う球（None＝解く）。その打席の間だけ続く。</summary>
    PitchSit,
}

/// <summary>復元された進行（状態＋続きを回すための enumerator）。drain して <see cref="GameEngine.BuildResult"/> へ。</summary>
public sealed class ResumedGame
{
    public GameProgress Progress { get; }
    public IEnumerator<GameStep> Steps { get; }

    /// <summary>復元した位置より後に残っている決定（まだ当てていない分。issue #2519）。進行を続けるとき元の位置で当てる。</summary>
    internal Dictionary<(int AtStep, int PitchIndex), List<GameDecision>> Pending { get; }
    /// <summary>復元後の打席数（確定済み）。残りの決定の位置を数え続ける起点。</summary>
    internal int PaIndex { get; }
    /// <summary>復元後の打席内の消化球数。</summary>
    internal int PitchIndex { get; }

    internal ResumedGame(GameProgress progress, IEnumerator<GameStep> steps,
        Dictionary<(int AtStep, int PitchIndex), List<GameDecision>> pending, int paIndex, int pitchIndex)
    {
        Progress = progress;
        Steps = steps;
        Pending = pending;
        PaIndex = paIndex;
        PitchIndex = pitchIndex;
    }
}

public static class GameReplay
{
    /// <summary>
    /// 保存状態から進行を復元する。同シードで先頭から <see cref="GameSaveState.ConfirmedPlateAppearances"/> ぶん
    /// 再生し（enumerator を進め）、その位置から続行できる <see cref="ResumedGame"/> を返す。
    /// awayTeam/homeTeam/ctx は試合設定（保存ファイル側で別途シリアライズする前提）。
    /// </summary>
    /// <param name="scenarioStart">
    /// 場面ジャンプで始めた試合を復元するときの開始局面（設計書17 §3.4）。
    /// null=通常の試合（1回表の頭から再生）。注入で始めた試合をこれ無しで復元すると別の試合になる。
    /// </param>
    /// <param name="awayPitchRecovery">
    /// 大会の試合の投手回復度・前週の球数（issue #718）。元の進行と同じ値を渡さないと、再生した試合が
    /// 元の試合と食い違う（調子・週間球数制限が変わる）。null＝持ち越しなし＝従来どおり。
    /// </param>
    public static ResumedGame Restore(Team awayTeam, Team homeTeam, GameContext ctx, GameSaveState save,
        Debugging.ScenarioStart? scenarioStart = null,
        IReadOnlyDictionary<Player, double>? awayPitchRecovery = null,
        IReadOnlyDictionary<Player, double>? homePitchRecovery = null,
        IReadOnlyDictionary<Player, int>? awayPriorWeekPitches = null,
        IReadOnlyDictionary<Player, int>? homePriorWeekPitches = null)
    {
        // 開始乱数源: RngState があればそこから（大会Fork経路の中断保存, 設計書17 §3.2）、
        // 無ければ従来どおりシードから。既存セーブは RngState=null なので挙動不変。
        var rng = save.RngState is { } st
            ? Xoshiro256Random.FromState(st)
            : new Xoshiro256Random(save.Seed);
        var p = GameEngine.NewProgress(awayTeam, homeTeam, ctx, rng, awayPriorWeekPitches, homePriorWeekPitches,
            scenarioStart: scenarioStart, awayPitchRecovery: awayPitchRecovery, homePitchRecovery: homePitchRecovery);
        var e = GameEngine.Steps(p).GetEnumerator();

        // 采配決定を「その球の直前」に適用しながら、確定打席数ぶん再生する（設計書15 Phase D-1）。
        // PitchIndex 既定0＝打席頭適用のため、Pitch 窓を経由しない旧セーブと完全互換。
        //
        // タイミングの根拠: GameEngine.PlayHalfSteps の投球ループは `yield return Pitch()` の直後で
        // pending override を読む（ConsumePendingPitchBattingOverride）。つまり「N回目に Pitch 窓で
        // 止まった直後」に予約した指示は、次の MoveNext（＝その窓が指す1球の解決）で消費される。
        // これは PendingPitchIndex を「インクリメント前」の値として公開する MatchProgression.AdvancePitch と
        // 同じ数え方（1回目の停止でPendingPitchIndex=0）なので、ここでも増分前の値で適用する。
        var decisionsByStep = IndexDecisions(save.Decisions);
        var paIndex = 0;
        var pitchIndex = 0;
        ApplyDecisionsBefore(p, decisionsByStep, paIndex, pitchIndex, atPitchWindow: false); // 打席頭（call#1より前）
        var exhausted = false;
        while (paIndex < save.ConfirmedPlateAppearances)
        {
            if (!e.MoveNext()) { exhausted = true; break; } // 試合が先に終わっていた（保存ステップ数が過大）→ そこで打ち切り
            if (e.Current.Kind == GameStepKind.Pitch)
            {
                ApplyDecisionsBefore(p, decisionsByStep, paIndex, pitchIndex, atPitchWindow: true); // 増分前＝この窓が指す球への予約
                pitchIndex++;
            }
            else
            {
                paIndex++;
                pitchIndex = 0;
                ApplyDecisionsBefore(p, decisionsByStep, paIndex, pitchIndex, atPitchWindow: false);
            }
        }

        // pitch粒度の復元（設計書17 §3.2 / §6.2, F0）: 打席境界まで戻したあと、保存時に消化済みだった
        // 投球窓のぶんだけさらに進める。MatchProgression.AdvancePitch と同じ数え方（増分前の値で予約適用）。
        // 既存セーブは ConfirmedPitchesInCurrentPa=0 なのでこのループを1回も回らない＝挙動不変。
        while (!exhausted && pitchIndex < save.ConfirmedPitchesInCurrentPa)
        {
            if (!e.MoveNext()) break;
            if (e.Current.Kind != GameStepKind.Pitch)
            {
                // 保存球数が実際の打席の球数を超えていた（壊れたセーブ）→ 打席確定として受け止めて打ち切る。
                paIndex++;
                pitchIndex = 0;
                ApplyDecisionsBefore(p, decisionsByStep, paIndex, pitchIndex, atPitchWindow: false);
                break;
            }
            ApplyDecisionsBefore(p, decisionsByStep, paIndex, pitchIndex, atPitchWindow: true);
            pitchIndex++;
        }
        return new ResumedGame(p, e, decisionsByStep, paIndex, pitchIndex);
    }

    internal static Dictionary<(int AtStep, int PitchIndex), List<GameDecision>> IndexDecisions(
        IReadOnlyList<GameDecision> decisions)
    {
        var map = new Dictionary<(int, int), List<GameDecision>>();
        foreach (var d in decisions)
        {
            var key = (d.AtStep, d.PitchIndex);
            if (!map.TryGetValue(key, out var list)) map[key] = list = new List<GameDecision>();
            list.Add(d);
        }
        return map;
    }

    /// <param name="atPitchWindow">
    /// 采配窓（Pitch のステップ）で当てるか。false＝打席の境界（前の打席が確定した直後・試合の頭）。
    /// 境界では窓で積んだ決定（<see cref="GameDecision.AtPitchWindow"/>）を当てずに残し、同じ鍵の窓で当てる
    /// （issue #2275）。境界から1球目の窓までの間にエンジンは半回の頭の処理（1球指示の予約の破棄
    /// ＝<c>GameEngine</c> の半回頭・守備固めなど）を挟むので、窓で押した予約を境界で当てると半回の頭で消える。
    /// </param>
    internal static void ApplyDecisionsBefore(
        GameProgress p, Dictionary<(int AtStep, int PitchIndex), List<GameDecision>> byStep, int step, int pitchIndex,
        bool atPitchWindow)
    {
        var key = (step, pitchIndex);
        if (!byStep.TryGetValue(key, out var list)) return;
        // 適用後は取り除く: PitchIndex=0 は「打席頭」と「1球目のPitch窓」の両方から辿り着き得るため
        // （PinchHit は二重適用が禁物）、一度適用した決定への再訪問を安全な no-op にする。
        // 境界では窓の決定だけ残す（積んだ順は「境界の決定→窓の決定」なので、分けても並び順は崩れない）。
        if (!atPitchWindow && list.Exists(d => d.AtPitchWindow))
        {
            byStep[key] = list.FindAll(d => d.AtPitchWindow);
            list = list.FindAll(d => !d.AtPitchWindow);
        }
        else
        {
            byStep.Remove(key);
        }
        foreach (var d in list)
        {
            switch (d.Kind)
            {
                case GameDecisionKind.PinchHit:
                    SubstitutionCommands.PinchHit(p, d.OffenseIsAway, d.BenchIndex);
                    break;
                case GameDecisionKind.PitchBattingOverride:
                    p.OffenseOf(d.OffenseIsAway).SetPendingPitchBattingOverride(d.Batting);
                    break;
                case GameDecisionKind.PitchDefenseOverride:
                    p.OffenseOf(!d.OffenseIsAway).SetPendingPitchDefenseOverride(d.Policy, d.Gear, d.Infield, d.Outfield, d.BuntShift);
                    break;
                case GameDecisionKind.BattingApproach:
                    p.OffenseOf(d.OffenseIsAway).SetBattingApproach(d.Approach ?? Tactics.BattingApproach.Normal);
                    break;
                case GameDecisionKind.StandingDefense:
                    p.OffenseOf(!d.OffenseIsAway).SetStandingDefense(d.Policy, d.Gear, d.Infield, d.Outfield, d.BuntShift);
                    break;
                case GameDecisionKind.PitchAround:
                    p.OffenseOf(!d.OffenseIsAway).SetPitchAround(d.On);
                    break;
                case GameDecisionKind.IntentionalWalk:
                    p.OffenseOf(!d.OffenseIsAway).SetPendingIntentionalWalk(d.On);
                    break;
                case GameDecisionKind.Pitchout:
                    p.OffenseOf(!d.OffenseIsAway).SetPendingPitchout(d.On);
                    break;
                case GameDecisionKind.ContactPlay:
                    p.OffenseOf(d.OffenseIsAway).SetContactPlay(d.On);
                    break;
                case GameDecisionKind.PitchSit:
                    p.OffenseOf(d.OffenseIsAway).SetPitchSit(d.Sit);
                    break;
                case GameDecisionKind.OffensiveSign:
                    p.OffenseOf(d.OffenseIsAway).SetPendingOffensiveSign(d.Sign);
                    break;
                case GameDecisionKind.StealAttempt:
                    p.OffenseOf(d.OffenseIsAway).SetPendingSteal(d.Start, d.StealTarget);
                    break;
                case GameDecisionKind.PinchRun:
                    SubstitutionCommands.PinchRun(p, d.OffenseIsAway, d.TargetIndex, d.BenchIndex);
                    break;
                case GameDecisionKind.ChangePitcher:
                    SubstitutionCommands.ChangePitcher(p, d.OffenseIsAway, d.BenchIndex);
                    break;
                case GameDecisionKind.DefensiveSub:
                    SubstitutionCommands.DefensiveSub(p, d.OffenseIsAway, d.TargetIndex, d.BenchIndex);
                    break;
                case GameDecisionKind.ReleaseDh:
                    SubstitutionCommands.ReleaseDh(p, d.OffenseIsAway, d.At);
                    break;
                case GameDecisionKind.PromoteDhToMound:
                    SubstitutionCommands.PromoteDhToMound(p, d.OffenseIsAway, d.At);
                    break;
                case GameDecisionKind.SwapDefense:
                    SubstitutionCommands.SwapDefense(p, d.OffenseIsAway, d.TargetIndex, d.BenchIndex);
                    break;
                case GameDecisionKind.ConvertRelief:
                    SubstitutionCommands.ConvertRelief(p, d.OffenseIsAway, d.At, d.BenchIndex);
                    break;
                case GameDecisionKind.Relieve:
                    SubstitutionCommands.Relieve(p, d.OffenseIsAway, d.BenchIndex);
                    break;
                case GameDecisionKind.SwapPitcherWithFielder:
                    SubstitutionCommands.SwapPitcherWithFielder(p, d.OffenseIsAway, d.BenchIndex, d.On);
                    break;
                case GameDecisionKind.DefenseAssign:
                    SubstitutionCommands.DefenseAssign(p, d.OffenseIsAway, d.TargetIndex, d.BenchIndex);
                    break;
                case GameDecisionKind.ForcedSub:
                    SubstitutionCommands.ReplaceForced(p, d.OffenseIsAway, d.BenchIndex);
                    break;
                case GameDecisionKind.ForcedOutcome:
                    if (d.Forced is { } forced) p.ForceNext(forced);
                    break;
                case GameDecisionKind.DelegateToAi:
                    p.OffenseOf(d.OffenseIsAway).OverrideTactics(
                        new Tactics.AiTacticsBrain(Tactics.AiProfile.Delegated(d.TargetIndex, d.BenchIndex)));
                    break;
                case GameDecisionKind.Timeout:
                    SubstitutionCommands.CallTimeout(p, d.OffenseIsAway, d.TargetIndex >= 0 ? d.TargetIndex : null, d.AsOffense);
                    break;
            }
            // 交代ログ（issue #920）。ライブ操作（MatchProgression.RecordSubstitution）と同じ位置で積む。
            p.ObserveSubstitutions();
        }
    }
}
