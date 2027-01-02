using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.AtBat;

/// <summary>1球分の解決結果（設計書15 §2.1）。Phase A では打席が終わったか否かだけを露出する
/// （PitchRecord/Trajectory の露出は Phase B。ここで無理に前借りしない）。</summary>
/// <param name="EndsPlateAppearance">この投球で打席が確定したか。</param>
/// <param name="SqueezeRunnerCaughtAtThird">
/// スクイズのウエストを読まれた、または打者がバントを空振りして、飛び出した三塁走者が挟殺された
/// （設計書15 Phase D-2c・issue #1061）。打席は原則確定しない（<see cref="PitchResolution.EndsPlateAppearance"/> は
/// false のまま）。呼び出し側（GameEngine）が三塁走者を除去しアウトを1つ加算した上で、打者の打席続行
/// （強攻フォールバック）へ進める。2ストライクからの空振りは三振で打席が確定する（このとき true と両立）。
/// バントファウルはボールデッドで走者は三塁へ戻る＝この値は false。
/// </param>
public readonly record struct PitchResolution(bool EndsPlateAppearance, bool SqueezeRunnerCaughtAtThird = false);

/// <summary>
/// 打席解決パイプライン①〜⑥（設計書01 §2）を「再開可能な投球ステッパ」に作り替えたもの（設計書15 §2.1）。
/// 従来 <see cref="AtBatResolver.ResolveDetailed"/> の密ループが持っていたローカル変数（balls/strikes/球数/
/// スキル補正済み打撃係数）を state へ昇格させ、ループ制御を呼び出し側（GameEngine の1球境界）へ外出しする。
///
/// <para><b>不変条件（設計書15 Phase A）</b>: <see cref="ThrowNextPitch"/> を打席確定まで回した帰結は、
/// 従来の密ループと <b>打席結果・消費RNG・球数まで完全一致</b>する。1球内のRNG消費順（配球→散布→打者判断
/// →コンタクト→守備）は現行と1ビットも変えない。yield（球間の采配窓）は乱数を消費しない。</para>
///
/// <para>通常打席に加え、バント・スクイズ・敬遠もこの投球ループを通る（設計書15 Phase D で統一済み）。
/// 盗塁の解決だけは GameEngine 側に残る。</para>
/// </summary>
public sealed class AtBatSession
{
    // 打席途中の交代（RebindMatchup）で差し替わる＝readonly にしない。それ以外は打席内で不変。
    private BatterAttributes _batter;
    private Player? _batterPlayer;
    private readonly Player? _thirdBaseRunner;
    private readonly Player? _firstBaseRunner;
    private readonly Player? _secondBaseRunner;
    private (Player? First, Player? Second, Player? Third) _runnersNow;
    private readonly double _squeezeWasteProbability;
    private PitcherAttributes _pitcher;
    private AtBatContext _ctx;
    private BattingCoefficients _batting;

    private int _balls;
    private int _strikes;
    private int _pitchCount;
    private AtBatResult? _result;
    private readonly List<PitchRecord> _pitchLog = new();
    /// <summary>デバッグ観測（設計書17 §4.1）。<c>CaptureTrace</c> のときだけ実体を持つ。</summary>
    private readonly List<Debugging.PitchTrace>? _pitchTraces;
    private PitchTrajectoryFeatures? _lastPitchFeatures;
    // 抜けた変化球（issue #2445）: この球の直球との差を何割残したか（1＝抜けていない）と、それで縮めた変化量[m]（縦・横）。
    // 観測用の弾道（ComputeTrajectory）にも同じだけ効かせる＝対決ビューの曲がりと判定が揃う。
    private double _hangKeepThisPitch = 1.0;
    private double _hangShiftVerticalM, _hangShiftHorizontalM;
    // 緩急（issue #2047）: この打席で打者が前に見た球の反応球速。打席の頭は null＝前の球を打席の頭で忘れる。
    private double? _previousReactionKmh;
    // この球が采配で見送り／スイングを強いられたか（観測専用・issue #1908）。毎球の頭で false に戻す。
    private bool _forcedTakeThisPitch;
    private bool _forcedSwingThisPitch;
    // 際どい球の判定（フレーミング・issue #2072）で使った確率（帯の中の見送りだけ・それ以外は null）。毎球の頭で null に戻す。観測の写し。
    private double? _edgeStrikeProbabilityThisPitch;
    // 投球開始時のカウント（観測用。RecordPitch はカウント加算「後」に呼ばれるため控えておく）。
    private int _ballsAtPitchStart;
    private int _strikesAtPitchStart;
    // 観測の袋（設計書25 §2.5）の元になる、この球の実効の打者能力（球種のスキル補正後）と球種の見慣れ度。
    // 参照を控えるだけ＝トレースが無効でもコストは無い。袋の中身は RecordPitch が CaptureTrace のときだけ組む。
    private BatterAttributes _batterThisPitch = null!;
    private double? _pitchFamiliarityThisPitch;
    // 強制発動で固定された打席結果（設計書17 §6.1, F4）。デバッグ経路からのみ設定される。
    private PlateAppearanceResult? _forcedResult;

    private AtBatSession(
        BatterAttributes batter, Player? batterPlayer, Player? thirdBaseRunner, Player? firstBaseRunner,
        Player? secondBaseRunner, double squeezeWasteProbability,
        PitcherAttributes pitcher, AtBatContext ctx, BattingCoefficients batting)
    {
        _batter = batter;
        _batterPlayer = batterPlayer;
        _thirdBaseRunner = thirdBaseRunner;
        _firstBaseRunner = firstBaseRunner;
        _secondBaseRunner = secondBaseRunner;
        _runnersNow = (firstBaseRunner, secondBaseRunner, thirdBaseRunner);
        _squeezeWasteProbability = squeezeWasteProbability;
        _pitcher = pitcher;
        _ctx = ctx;
        _batting = batting;
        _pitchTraces = ctx.CaptureTrace ? new List<Debugging.PitchTrace>() : null;
    }

    /// <summary>現在のボールカウント（未消化の投球前の値）。</summary>
    public int Balls => _balls;

    /// <summary>現在のストライクカウント。</summary>
    public int Strikes => _strikes;

    /// <summary>ここまでに投じた球数。</summary>
    public int PitchCount => _pitchCount;

    /// <summary>ここまでに実際に解決した1球ごとの記録（設計書15 §4）。1球采配の状況入力・UI観測の両方から参照する。</summary>
    public IReadOnlyList<PitchRecord> PitchLog => _pitchLog;

    /// <summary>
    /// ここまでのデバッグ観測レコード（設計書17 §4.1）。<c>AtBatContext.CaptureTrace</c> が偽なら常に空。
    /// 打席解決層が埋められる範囲（意図・実着弾・打者判断・打球）だけが入っており、局面・状態・采配・RNG は
    /// 試合層（<see cref="Game.GameEngine"/>）が <c>with</c> で足してからシンクへ流す。
    /// </summary>
    public IReadOnlyList<Debugging.PitchTrace> PitchTraces
        => (IReadOnlyList<Debugging.PitchTrace>?)_pitchTraces ?? System.Array.Empty<Debugging.PitchTrace>();

    /// <summary>直前に投じた球の結果（設計書15 §2.3, 1球采配の状況入力）。まだ1球も投げていなければnull。</summary>
    public PitchKind? LastPitchKind => _pitchLog.Count > 0 ? _pitchLog[^1].Kind : null;

    /// <summary>
    /// 直前に投じた球の判定用弾道特徴量（設計書15 Phase E-1/E-2）。<see cref="TrajectoryFeatureTable"/> による
    /// 決定論的な補間参照で、毎球RNG非消費・観測用フル弾道（<see cref="PitchRecord.Trajectory"/>）とは無関係に
    /// 常時計算する。Phase E-2 から <see cref="Batting.ContactModel"/> の空振り判定へ接続済み。
    /// </summary>
    public PitchTrajectoryFeatures? LastPitchFeatures => _lastPitchFeatures;

    /// <summary>打席が確定したか（確定後は <see cref="ThrowNextPitch"/> を呼べない）。</summary>
    public bool IsComplete => _result is not null;

    /// <summary>確定した打席結果（<see cref="IsComplete"/> が真のときのみ）。</summary>
    public AtBatResult Result =>
        _result ?? throw new System.InvalidOperationException("打席はまだ確定していません。");

    /// <summary>
    /// 打席を開始する。スキルの打球挙動補正（設計書10）による打撃係数の1打席コピーはここで1回だけ作る
    /// （従来 <see cref="AtBatResolver.ResolveDetailed"/> のループ手前と同一・RNG非消費）。
    /// </summary>
    /// <param name="batterPlayer">
    /// 生の <see cref="Player"/>（設計書15 Phase D-2b）。バント解決（<see cref="BuntResolver"/>）が
    /// フォーム/スキル補正済みの <see cref="BatterAttributes"/> にはない生スキル値（Bunt/性格補正/走力）を
    /// 直接必要とするため、通常打席パイプラインとは別に保持する。null=バント系の1球指示を一切使わない
    /// 呼び出し（既存テスト等）向けの省略時既定＝実際にバントを試みると例外になる。
    /// </param>
    /// <param name="thirdBaseRunner">
    /// スクイズ（設計書15 Phase D-2c）で <see cref="SqueezeResolver"/> が必要とする三塁走者の生
    /// <see cref="Player"/>（走塁判断・走力）。null=スクイズ指示を一切使わない呼び出し向けの省略時既定＝
    /// 実際にスクイズを試みると例外になる。
    /// </param>
    /// <param name="firstBaseRunner">
    /// バント/スクイズ（issue bunt-no-take-on-ball-pitches）で <see cref="BuntResolver"/> が一塁走者の
    /// 二塁封殺（<see cref="BuntResult.ForceOutAtSecond"/>）を判定するのに使う一塁走者の生 <see cref="Player"/>。
    /// 打席頭のスナップショット。<see cref="ThrowNextPitch"/> の basesNow が渡されればそちら（その球の時点の塁上）を使う
    /// （打席中の盗塁で走者は普通に動く。issue #740 の統計回帰で発覚）。null=一塁に走者がいない、または一塁封殺を
    /// 判定しない呼び出し（既存テスト等）向けの省略時既定＝その場合は従来どおり一塁送球のみで判定する。
    /// </param>
    /// <param name="secondBaseRunner">
    /// バント/スクイズで <see cref="BuntResolver"/> が二塁走者の三塁封殺（<see cref="BuntResult.ForceOutAtThird"/>、
    /// 1・2塁の真のフォースのみ）を判定するのに使う二塁走者の生 <see cref="Player"/>。<paramref name="firstBaseRunner"/>
    /// と同じく打席頭のスナップショットで固定・毎球オーバーライドなし。null=二塁に走者がいない、または
    /// 一塁走者がいない（フォース不成立）場合の既定＝三塁封殺は判定しない。
    /// </param>
    /// <param name="squeezeWasteProbability">
    /// スクイズのウエスト（外し）を守備側が読み切る確率（設計書02 §4.4 / 09 §1）。打席頭の状況（捕手リード・
    /// アウト数・点差）で決まり打席中は不変なので、GameEngine が1回だけ計算して渡す。既定0＝外さない。
    /// </param>
    /// <param name="initialBalls">
    /// 開始ボールカウント（設計書17 §3.4, F2 場面ジャンプ）。既定0＝通常どおり 0-0 から。
    /// 途中カウントから始めても投球ループ・RNG消費順は一切変わらない（カウントは状態でしかない）。
    /// </param>
    /// <param name="initialStrikes">開始ストライクカウント。既定0。</param>
    /// <param name="forcedResult">
    /// 強制発動（設計書17 §6.1, F4）で固定する打席結果。非nullなら投球ループ自体をスキップし、
    /// 投球数0・RNG非消費でこの結果を確定させる（敬遠と同じ経路）。<b>打球の物理層は偽装しない</b>ので、
    /// 用途は下流（進塁・記録・タイムライン・UI）の検証に限る。
    /// </param>
    public static AtBatSession Begin(
        BatterAttributes batter, PitcherAttributes pitcher, AtBatContext ctx, Player? batterPlayer = null,
        Player? thirdBaseRunner = null, Player? firstBaseRunner = null, Player? secondBaseRunner = null,
        double squeezeWasteProbability = 0.0,
        int initialBalls = 0, int initialStrikes = 0,
        PlateAppearanceResult? forcedResult = null)
    {
        var session = new AtBatSession(
            batter, batterPlayer, thirdBaseRunner, firstBaseRunner, secondBaseRunner, squeezeWasteProbability,
            pitcher, ctx, BattingFor(ctx));
        session._balls = initialBalls;
        session._strikes = initialStrikes;
        session._forcedResult = forcedResult;
        return session;
    }

    /// <summary>
    /// スキルの打球挙動補正（設計書10）を反映した打撃係数の1打席コピー。行動特性・球質だけをここで反映
    /// （数値補正は実効能力側で適用済み）。流し打ち（旧 広角打法＝引っ張りバイアスの縮小, issue #262/#907）・粘り打ち（ファウル率）。
    /// スキルなしなら共有係数のまま。RNG非消費（従来 <see cref="Begin"/> のインラインと同一）。
    /// </summary>
    private static BattingCoefficients BattingFor(AtBatContext ctx)
    {
        var batting = ctx.Batting;
        if (ctx.Skills.BearingPullFactor != 1.0 || ctx.Skills.FoulShareFactor != 1.0)
        {
            var pull = ctx.Skills.BearingPullFactor;
            batting = batting with
            {
                // 残差σは据え置き。引っ張り側の項だけを縮める＝「早くても差し込まれても方向が大こけしない」。
                BearingPullPerTiming = batting.BearingPullPerTiming * pull,
                BearingPullGroundDeg = batting.BearingPullGroundDeg * pull,
                BearingPullFlyDeg = batting.BearingPullFlyDeg * pull,
                FoulShare = MathUtil.Clamp(batting.FoulShare * ctx.Skills.FoulShareFactor, 0.0, 0.9),
            };
        }
        return batting;
    }

    /// <summary>
    /// 采配窓で投手・打者が代わったとき（継投・代打。2026-08-15）、この打席の対戦を差し替える。
    /// カウント・球数・投球記録・トレースはそのまま引き継ぐ＝打席途中の継投は新投手が同じカウントから
    /// 同じ打者に投げ続ける。実効能力と打席文脈（守備配置・配球方針・捕手リード）は呼び出し側
    /// （GameEngine の打席頭と同じ式）で組み直して渡す。乱数は一切消費しない。
    /// </summary>
    public void RebindMatchup(BatterAttributes batter, PitcherAttributes pitcher, AtBatContext ctx, Player? batterPlayer,
        bool batterChanged = false)
    {
        if (IsComplete) throw new System.InvalidOperationException("確定した打席の対戦は差し替えられません。");
        // 別の打者に替わった（代打）なら、前の打者が見た球との球速差は引き継がない（issue #2628）。継投だけなら残す。
        if (batterChanged) _previousReactionKmh = null;
        _batter = batter;
        _batterPlayer = batterPlayer;
        _pitcher = pitcher;
        _ctx = ctx;
        _batting = BattingFor(ctx);
    }

    /// <summary>
    /// 次の1球を解決してカウント/球数を進める。従来密ループの1イテレーションと同じ分岐・同じRNG順を辿る。
    /// 打席が確定したら <see cref="Result"/> を確定させ <c>EndsPlateAppearance=true</c> を返す。
    /// </summary>
    /// <param name="rng">主RNG。</param>
    /// <param name="battingOverride">
    /// この球だけの打撃指示（設計書15 §2.3, Q12-3: 方針を単純上書き）。null=方針まかせ＝従来と完全一致。
    /// </param>
    /// <param name="pitchOverride">この球だけの配球ウェイト上書き。null=打席頭の方針（<see cref="AtBatContext.Directive"/>）。</param>
    /// <param name="gearOverride">この球だけの投手ギア上書き。null=打席頭の方針（<see cref="AtBatContext.Gear"/>）。</param>
    /// <param name="batterOverride">
    /// この球だけの実効打者能力（issue #492: 打撃姿勢・エンドランを毎球評価する）。null=打席頭に <see cref="Begin"/>
    /// へ渡した能力＝従来と完全一致。値が変わっても乱数消費順は不変（DecideSwing/ContactModel は確率値に
    /// よらず必ず引く）＝無指示なら1ビットも変わらない。
    /// </param>
    /// <param name="fieldersOverride">
    /// この球だけの守備配置（issue #492: 陣形＝前進守備/長打警戒を毎球評価）。null=打席頭の <see cref="AtBatContext.Fielders"/>。
    /// 打球解決（<see cref="FieldingResolver.ResolveDetailed"/>）とタイムライン生成が読む野手配列を差し替える。
    /// </param>
    /// <param name="thirdRunnerOverride">
    /// スクイズ（issue #492 C）でこの球の三塁走者を毎球取り直す。null=打席頭スナップショット（<see cref="Begin"/> の
    /// thirdBaseRunner）。打席途中に三塁へ来た走者でスクイズしても例外を投げない。
    /// </param>
    /// <param name="squeezeWasteOverride">
    /// スクイズのウエストを読まれる確率をこの球の局面で取り直す（issue #492 C）。null=打席頭スナップショット。
    /// </param>
    /// <param name="outsNow">この球を投げる時点のアウト数。スクイズの守備の送球先だけが見る（issue #3538）。</param>
    public PitchResolution ThrowNextPitch(
        IRandomSource rng,
        Tactics.PitchBattingOverride? battingOverride = null,
        Tactics.PitchDirective? pitchOverride = null,
        PitcherGear? gearOverride = null,
        BatterAttributes? batterOverride = null,
        IReadOnlyList<Fielder>? fieldersOverride = null,
        Player? thirdRunnerOverride = null,
        double? squeezeWasteOverride = null,
        Game.BaseState? basesNow = null,
        bool pitchout = false,
        int outsNow = 0,
        Tactics.PitchSit sit = Tactics.PitchSit.None,
        Tactics.SwingLean? swingLean = null)
    {
        // この球を投げる時点の塁上（issue #740 の統計回帰で発覚）。打席頭のスナップショットのままだと、打席中に
        // 盗塁した走者を元の塁の走者として扱う（例: 二塁へ盗んだ走者をバントの小フライで「一塁走者の飛び出し」にして
        // アウトだけ数え、塁から消さない＝走者保存則違反）。渡されなければ従来どおり打席頭の値。
        _runnersNow = basesNow is null
            ? (_firstBaseRunner, _secondBaseRunner, _thirdBaseRunner)
            : (basesNow.First, basesNow.Second, basesNow.Third);
        // 打席の頭で決めたスクイズの間に三塁走者が居なくなった（同じ打席の重盗の本盗など）: 還す走者が居ないので
        // 送りバントとして転がす（以前は打席頭の走者＝もう塁に居ない走者でスクイズを解いていた）。
        if (battingOverride == Tactics.PitchBattingOverride.Squeeze && thirdRunnerOverride is null
            && basesNow is not null && basesNow.Third is null)
            battingOverride = Tactics.PitchBattingOverride.Bunt;
        if (_result is not null)
            throw new System.InvalidOperationException("打席は既に確定しています。ThrowNextPitch は呼べません。");

        // 敬遠（design-14 P1-3・設計書15 Phase D-2a）: 統一ステッパでも申告制のまま＝投球数0・RNG非消費で
        // 即確定する。この打席は1球も投げないまま終わる（以降 ThrowNextPitch は呼ばれない）。
        if (_ctx.IntentionalWalk)
        {
            _result = new AtBatResult(PlateAppearanceResult.Walk, _pitchCount) { PitchLog = _pitchLog };
            return new PitchResolution(EndsPlateAppearance: true);
        }

        // 強制発動（設計書17 §6.1, F4）: 抽選をスキップして打席結果だけを固定する。敬遠と同じく
        // 投球数0・RNG非消費で即確定する（＝物理層を1回も回さない＝偽装しない）。
        if (_forcedResult is { } forced)
        {
            _forcedResult = null;
            _result = new AtBatResult(forced, _pitchCount) { PitchLog = _pitchLog };
            return new PitchResolution(EndsPlateAppearance: true);
        }

        var ctx = _ctx;
        var batter = batterOverride ?? _batter;
        // スイッチヒッターは投手の逆の打席に立つ（issue #1019）。以降の引っ張り・死球の窓・一塁までの近さはこの打席側で見る。
        // 継投（RebindMatchup）で ctx.PitcherThrows が替われば次の1球から立ち替える。
        if (batter.Bats == Handedness.Switch) batter = batter with { Bats = batter.Bats.EffectiveBats(ctx.PitcherThrows) };
        var batterPlayer = _batterPlayer is { Bats: Handedness.Switch } sp
            ? sp with { Bats = sp.Bats.EffectiveBats(ctx.PitcherThrows) }
            : _batterPlayer;
        var swingFactor = ctx.SwingProbabilityFactor;
        var fielders = fieldersOverride ?? ctx.Fielders;
        var pitcher = _pitcher;
        var batting = _batting;

        var pitchIndex = _pitchCount; // 0始まりの投球番号（従来ループの pitch 変数）
        _pitchCount = pitchIndex + 1; // 従来の pitch + 1（=消費球数）
        _ballsAtPitchStart = _balls;   // 観測用（設計書17 §4.1）。以降のカウント加算より前の値。
        ResetHang();                   // 抜けた変化球（issue #2445）は球ごとに決め直す
        _batterThisPitch = batter;
        _pitchFamiliarityThisPitch = null;
        _strikesAtPitchStart = _strikes;
        _forcedTakeThisPitch = _forcedSwingThisPitch = false;
        _edgeStrikeProbabilityThisPitch = null;

        // ① 配球（球種選択＋毎球球速サンプリング §1.1d） → ② 投球生成（狙い＋コントロールσ散布）
        var gear = gearOverride ?? ctx.Gear;
        var directive = pitchOverride ?? ctx.Directive;
        var plan = PitchSelection.Select(pitcher, ctx.StrikeZone, batting, ctx.Pitching, rng, gear, directive, ctx.CatcherLead, ctx.PitcherSense,
            count: (_balls, _strikes));
        // 荒れ球ほか（設計書10）: 球速に依らない球威の上乗せ（空振り誘発の質的個性）。
        if (ctx.Skills.StuffBonus != 0.0) plan = plan with { Stuff = plan.Stuff + ctx.Skills.StuffBonus };

        // ピッチアウト（issue #986・2026-11-15 監督決定）: 盗塁を読んで外した球はボール1つとして数える（3ボールなら四球）。
        // 球種と球速は通常どおり決める（配球の乱数は消費済み）が、着弾は打者の届かない高め外へ固定する＝散布・打者判断・
        // 死球の抽選は引かない（打者は見送る・当たらない）。球種の慣れは進めない（打者が見ていない球）。
        if (pitchout)
        {
            _lastPitchFeatures = ComputeFeatures(plan);
            ResetHang();
            var wide = PitchoutLocation(ctx.StrikeZone, batter.Bats);
            _balls++;
            RecordPitch(PitchKind.Ball, plan, wide, inZone: false, pitchout: true);
            if (_balls >= 4) return Finish(PlateAppearanceResult.Walk);
            return Continue();
        }

        // 球種の慣れ（設計書02 §2.3b 案A・issue #836）: この球を履歴へ畳み込む前の見慣れ度を読み（＝この球の
        // 判定にはまだ含めない）、読んだ直後に Advance で畳み込む（毎球必ず1回＝球種が決まった実球すべてに効く。
        // 敬遠・強制発動はこの行より前で return 済みなので対象外＝ RNG 非消費のまま）。

        // 緩急（issue #2047）: 前の球との反応球速の差をこの球に持たせ、この球を「前の球」として控える（ピッチアウトは打者が見ていない＝数えない）。
        // 打席の頭の1球は0。乱数は使わない。
        plan = plan with { SpeedChangeKmh = _previousReactionKmh is { } prev ? plan.ReactionKmh - prev : 0.0 };
        _previousReactionKmh = plan.ReactionKmh;
        // 狙い球（issue #3683）: 指示があれば、比べる相手を「前の球」から「狙った球」に替え、当たり外れの効きを載せる。指示なしはそのまま。
        plan = SitOnPitch.Apply(plan, sit, pitcher, batting, ctx.Pitching);

        var pitchFamiliarityLevel = ctx.PitchFamiliarity?.Level(plan.Type);
        _pitchFamiliarityThisPitch = pitchFamiliarityLevel;
        ctx.PitchFamiliarity?.Advance(plan.Type, batting.PitchFamiliarityDecay);

        // 球種ごとの制球（issue #2058）: この球種の差分を σ を出す前の制球に足す（ストレート・平均の差分0は今までと1ビットも同じ）。
        // 制球の形（issue #2057）: 縦÷横の散らばりの比はその後に掛ける。平均（1.0）は今までと1ビットも同じ。
        var pitchCtl = PitchControlOffset(plan.Type);
        var loc = ControlScatter.Sample(plan.AimX, plan.AimY,
            ControlScatter.PitchControl(pitcher.Control, pitchCtl), ControlScatter.PitchControl(pitcher.BaseControl, pitchCtl),
            ctx.Pitching, rng, ControlShapeRatio());
        // 置きにいく球（issue #3687）: 狙いからの散らばりを縮める。指示が無ければ掛けない。
        if (directive?.ScatterFactor is { } tighten)
            loc = new ControlScatter.Location(plan.AimX + (loc.X - plan.AimX) * tighten, plan.AimY + (loc.Y - plan.AimY) * tighten);
        var inZone = ctx.StrikeZone.Contains(loc.X, loc.Y);
        // 実着弾の縁への近さ（際の球は芯を外しやすい・issue #872）。判定に使われた実位置から引く＝狙いでなく結果で効く。
        plan = plan with { EdgeProximity = ctx.StrikeZone.EdgeProximity(loc.X, loc.Y) };

        // 判定用弾道特徴量（設計書15 Phase E-1）: テーブル補間・RNG非消費。Phase E-2 から④の空振り判定へ接続。
        _lastPitchFeatures = ComputeFeatures(plan);
        // 抜けた変化球（issue #2445）: 狙いより上に外れた量で直球との差を縮める。乱数は使わない。
        ApplyHang(plan, loc);

        // 死球（HBP, design-14 未決F・2026-07-20）: 散布結果が打者の体側ウィンドウ（打者の内角側・高さ帯。右打者は−x・左打者は+x）へ入り、
        // 回避に失敗した球。ボールデッド＝打席即終了（進塁はフォースのみ＝BaserunningModel が Walk 同様に解く）。
        // バント/スクイズ構え中でも体に当たれば死球（各Resolverより先に判定）。回避ロールはウィンドウ内のみ
        // rng を消費する（FieldersChoiceProb ガードと同じ流儀）。
        if (ctx.Pitching.IsInHbpWindow(batter.Bats, loc.X, loc.Y)
            && !MathUtil.Chance(ctx.Pitching.HbpDodgeProb, rng))
        {
            RecordPitch(PitchKind.HitByPitch, plan, loc, inZone, sign: battingOverride);
            return Finish(PlateAppearanceResult.HitByPitch);
        }

        // バント/セーフティバント（design-14・設計書02 §4.3・設計書15 Phase D-2b）: 通常の打者判断/コンタクト
        // パイプラインとは別の専用解決（BuntResolver）へ分岐する。球種/コースは実データとして記録するが
        // （PitchSelection/ControlScatterは通常どおり消費済み）、結果自体は BuntResolver が決める。
        if (battingOverride is Tactics.PitchBattingOverride.Bunt or Tactics.PitchBattingOverride.SafetyBunt)
        {
            if (batterPlayer is null)
                throw new System.InvalidOperationException(
                    "バント指示を受けましたが AtBatSession.Begin に batterPlayer が渡されていません。");

            // ボール球見送り（issue bunt-no-take-on-ball-pitches）: ゾーン外だけ判定する。選球眼が高いほど
            // 大きく外れた球を見送りやすい。スクイズは対象外（一球でコミットする作戦のため見送りを設けない）。
            if (!inZone)
            {
                var takeDistanceM = ctx.StrikeZone.DistanceOutsideM(loc.X, loc.Y);
                if (MathUtil.Chance(BuntResolver.TakeProbability(takeDistanceM, batterPlayer, ctx.Baserunning), rng))
                {
                    _balls++;
                    RecordPitch(PitchKind.Ball, plan, loc, inZone, sign: battingOverride);
                    if (_balls >= 4) return Finish(PlateAppearanceResult.Walk);
                    return Continue();
                }
            }

            var safety = battingOverride == Tactics.PitchBattingOverride.SafetyBunt;
            _buntSafety = safety;
            var courseDifficulty = ctx.StrikeZone.EdgeProximity(loc.X, loc.Y);
            // 走者は _runnersNow（この球を投げる時点の塁上。basesNow が渡されなければ打席頭のスナップショット
            // ＝GameEngine が bases.Third を無条件に渡す）を使うので、通常バント（非スクイズ）でもそのまま
            // 満塁の本塁封殺判定に使える。
            var bunt = BuntResolver.Resolve(
                batterPlayer, pitcher, plan.Stuff, courseDifficulty, safety,
                _runnersNow.First, _runnersNow.Second, _runnersNow.Third, ctx.Field, fielders, ctx.Fielding,
                ctx.Baserunning, rng, out _buntThrowScatter, out _buntFielding, batterSide: batter.Bats, wildForceThrows: true);
            switch (bunt)
            {
                case BuntResult.MissedBunt:
                    _strikes++;
                    RecordPitch(PitchKind.SwingingStrike, plan, loc, inZone, swung: true, sign: battingOverride);
                    if (_strikes >= 3) return Finish(PlateAppearanceResult.Strikeout);
                    return Continue();

                case BuntResult.Foul:
                    _strikes++;
                    RecordPitch(PitchKind.Foul, plan, loc, inZone, swung: true, sign: battingOverride);
                    if (_strikes >= 3) return Finish(PlateAppearanceResult.Strikeout);
                    return Continue();

                case BuntResult.PopOut:
                case BuntResult.PopOutDoubledOff:
                    RecordPitch(PitchKind.InPlay, plan, loc, inZone, swung: true, sign: battingOverride);
                    return FinishBunt(PlateAppearanceResult.InPlayOut, bunt);

                case BuntResult.SacrificeSuccess:
                    RecordPitch(PitchKind.InPlay, plan, loc, inZone, swung: true, sign: battingOverride);
                    return FinishBunt(PlateAppearanceResult.InPlayOut, bunt);

                case BuntResult.ForceOutAtSecond:
                    // 一塁走者が二塁で封殺され、打者は一塁生存（野選相当）。犠打とは扱わない（GameEngine側）。
                    RecordPitch(PitchKind.InPlay, plan, loc, inZone, swung: true, sign: battingOverride);
                    return FinishBunt(PlateAppearanceResult.InPlayOut, bunt);

                case BuntResult.ForceOutAtThird:
                    // 二塁走者が三塁で封殺され、打者・一塁走者は生存（野選相当）。犠打とは扱わない（GameEngine側）。
                    RecordPitch(PitchKind.InPlay, plan, loc, inZone, swung: true, sign: battingOverride);
                    return FinishBunt(PlateAppearanceResult.InPlayOut, bunt);

                case BuntResult.ForceOutAtHome:
                    // 三塁走者が本塁で封殺され（満塁のみ）、打者・一塁・二塁走者は生存（野選相当・無得点）。
                    RecordPitch(PitchKind.InPlay, plan, loc, inZone, swung: true, sign: battingOverride);
                    return FinishBunt(PlateAppearanceResult.InPlayOut, bunt);

                case BuntResult.InfieldHit:
                    RecordPitch(PitchKind.InPlay, plan, loc, inZone, swung: true, sign: battingOverride);
                    // 前の走者を刺しにいって全員セーフ（issue #2614）: 安打ではなく野選＋犠打（GameEngine側で犠打に数える）。
                    // 結果の値（BuntResult.InfieldHit）は変えない＝bunt_infield_hit_rate の数え方・乱数は従来どおり。
                    return FinishBunt(_buntFielding is { ForceAttemptBase: > 0 }
                        ? PlateAppearanceResult.InPlayOut : PlateAppearanceResult.Single, bunt);

                case BuntResult.FieldersChoice:
                    // 先の走者を狙って生かし、打者は一塁で刺せた形（野選・安打にしない。issue #1258）。
                    RecordPitch(PitchKind.InPlay, plan, loc, inZone, swung: true, sign: battingOverride);
                    return FinishBunt(PlateAppearanceResult.InPlayOut, bunt);

                case BuntResult.WildForceAtSecond:
                case BuntResult.WildForceAtThird:
                case BuntResult.WildForceAtHome:
                    // 封殺の送球が抜けた（issue #2327 A4）: 打者は失策で生きる。記録は犠打＋送球した野手の失策（GameEngine側）。
                    RecordPitch(PitchKind.InPlay, plan, loc, inZone, swung: true, sign: battingOverride);
                    return FinishBunt(PlateAppearanceResult.ReachedOnError, bunt);
            }
        }

        // スクイズ（design-14・設計書02 §4.4・設計書15 Phase D-2c）: バントと同様に実球を生成してから
        // SqueezeResolver へ委ねる。結果判定はSqueezeResolverのまま変えない。1球で必ず決着する
        // （2ストライク未満は継続するバントと異なり、呼び出し側は最初の1球にしかこの上書きを渡さない）。
        if (battingOverride == Tactics.PitchBattingOverride.Squeeze)
        {
            if (batterPlayer is null)
                throw new System.InvalidOperationException(
                    "スクイズ指示を受けましたが AtBatSession.Begin に batterPlayer が渡されていません。");
            // issue #492 C: 三塁走者は毎球取り直す（thirdRunnerOverride）。打席途中に三塁へ来た走者でも例外を
            // 投げない。上書きが無ければ _runnersNow.Third（basesNow が無ければ打席頭スナップショット）を使う＝brain スクイズは従来不変。
            var thirdRunner = thirdRunnerOverride ?? _runnersNow.Third;
            if (thirdRunner is null)
                throw new System.InvalidOperationException(
                    "スクイズ指示を受けましたが三塁走者が渡されていません（AtBatSession.Begin の thirdBaseRunner も thirdRunnerOverride も null）。");
            var wasteProb = squeezeWasteOverride ?? _squeezeWasteProbability;
            var squeezeCourseDifficulty = ctx.StrikeZone.EdgeProximity(loc.X, loc.Y);
            var sq = SqueezeResolver.Resolve(
                batterPlayer, thirdRunner, pitcher, plan.Stuff, squeezeCourseDifficulty,
                _runnersNow.First, _runnersNow.Second, ctx.Field, fielders, ctx.Fielding,
                wasteProb, ctx.Baserunning, rng, outsNow);

            // バントが不成立（sq.Bunt が MissedBunt / Foul）。issue #1061 で3つに分けた:
            //  ① ウエスト（外された球）: ボール。打者はバットを出せず、飛び出した三塁走者は挟殺される。
            //  ② 打者の空振り: ストライク（2ストライクからなら三振）。三塁走者は挟殺される。
            //  ③ ファウル: ストライク（2ストライクからのバントファウルは三振）。ボールデッド＝走者は三塁へ戻り、アウトにならない。
            // 打席は確定しない（①②の三振・四球を除く）。以降は強攻へフォールバックする。issue
            // bunt-no-take-on-ball-pitches で三塁走者が本塁で刺されるケース（ボールは実際にプレーされた）が
            // 新設され、BatterOut/Runs/RunnerOut の組み合わせだけでは区別できなくなったため、判定条件は
            // 「バントが不成立か」（sq.Bunt）にしている。
            if (sq.Bunt == BuntResult.Foul)
            {
                _strikes++;
                RecordPitch(PitchKind.Foul, plan, loc, inZone, swung: true, sign: battingOverride);
                if (_strikes >= 3) return Finish(PlateAppearanceResult.Strikeout);
                return Continue();
            }
            if (sq.Bunt == BuntResult.MissedBunt)
            {
                if (sq.Wasted)
                {
                    _balls++;
                    // 外された球はピッチアウトと同じ着弾（外角の高め）・印で記録する（issue #2951）。サインは残す。
                    ResetHang();
                    RecordPitch(PitchKind.Ball, plan, PitchoutLocation(ctx.StrikeZone, batter.Bats), inZone: false,
                        sign: battingOverride, pitchout: true);
                    // 4球目のウエスト＝四球。打者は出塁し、走者は挟殺ではなく四球の進塁（強制のみ）で扱う。
                    if (_balls >= 4) return Finish(PlateAppearanceResult.Walk);
                }
                else
                {
                    _strikes++;
                    RecordPitch(PitchKind.SwingingStrike, plan, loc, inZone, swung: true, sign: battingOverride);
                    if (_strikes >= 3)
                        return Finish(PlateAppearanceResult.Strikeout) with { SqueezeRunnerCaughtAtThird = true };
                }
                return new PitchResolution(EndsPlateAppearance: false, SqueezeRunnerCaughtAtThird: true);
            }

            // ここに来るのは PopOut / SacrificeSuccess / InfieldHit / ForceOutAtSecond / ForceOutAtThird / ForceOutAtHome / FieldersChoice のみ＝
            // すべてボールが実際にプレーされたケース。
            RecordPitch(PitchKind.InPlay, plan, loc, inZone, swung: true, sign: battingOverride);
            var sqResult = sq.Bunt == BuntResult.InfieldHit ? PlateAppearanceResult.Single : PlateAppearanceResult.InPlayOut;
            return FinishSqueeze(sqResult, sq);
        }

        // ③ 打者判断（「待て」サインの初球は必ず見送り, 設計書09 §1）。1球指示（battingOverride）は
        // 方針より常に優先し、RNGを追加消費しない（単純上書き）。
        var forcedTake = battingOverride == Tactics.PitchBattingOverride.ForceTake
            || (battingOverride is null && ctx.TakeFirstPitch && pitchIndex == 0);
        // 初球の強制発動（issue #1074 の撮影用）は初球を必ず振る。
        // 特殊能力「初球から振る」は外した（issue #2046・隠し能力の積極性が初球の様子見を連続した値で担う）。
        var forcedFirstPitchNow = pitchIndex == 0 && ctx.ForcedFirstPitch != Debugging.ForcedOutcome.None;
        var forcedSwing = forcedFirstPitchNow
            || battingOverride == Tactics.PitchBattingOverride.ForceSwing;
        // 積極性（隠し能力・issue #2046）: 平均からの実効Lvのずれ。平均の打者は0＝スイング判断は今と同じ。
        var lean = swingLean ?? Tactics.SwingLean.None;   // 「積極的に」（issue #3683）。指示なしは恒等
        var aggressivenessLv = Aggressiveness.EffectLv(batter, batting.AbilityEffect) + lean.AggressivenessLv;
        // 変化球対応（隠し能力・issue #2048）: 平均からの実効Lvのずれ。変化球だけ0でない（腕の振りと対）。
        var curveballAdjustmentLv = BatterCurveballAdjustment.EffectLv(batter, plan.Type, batting.AbilityEffect);
        _forcedTakeThisPitch = forcedTake;   // 観測用の写し（issue #1908）
        _forcedSwingThisPitch = battingOverride == Tactics.PitchBattingOverride.ForceSwing;
        var distanceOutsideM = ctx.StrikeZone.DistanceOutsideM(loc.X, loc.Y);
        if (!inZone) swingFactor *= lean.ChaseFactor;
        if (plan.SitEye != 0.0) swingFactor *= SitOnPitch.SwingFactor(plan.SitEye, inZone);   // 狙い球の見極め（issue #3683）
        // ゾーン内の縁への近さ（issue #403）。隅のいい球ほど見逃されやすい。ゾーン外は0＝チェイス側は距離減衰が担う。
        var zoneEdgeProximity = inZone ? ctx.StrikeZone.EdgeProximity(loc.X, loc.Y) : 0.0;
        // ストレートからの外れ（issue #1967）。ストレート自身は常に0＝2ストライク・ゾーン内の「真ん中の変化球だけ
        // 見送りが残る」を表すための専用入力（既存のBreakMはストレートのホップも含むため使わない）。
        var relativeBreakM = PitchDeception.RelativeMagnitudeM(_lastPitchFeatures!.Value);
        // 観測用のスイング確率（設計書17 §4.1）。DecideSwing が内部で使うのと同じ純関数で、乱数を消費しない。
        // CaptureTrace が偽なら1回も呼ばない＝既定パスはゼロコスト。
        var deceptionBreakM = PitchDeception.BreakM(_lastPitchFeatures!.Value, batting);
        // 対戦回数の慣れの割引に使う変化量（スローカーブは0・issue #3256）。ほかの球種は deceptionBreakM と同じ値＝今と1ビットも同じ。
        var familiarityBreakM = ContactModel.FamiliarityBreakM(plan.Type, deceptionBreakM, batting);
        var swingProb = ctx.CaptureTrace
            ? BatterDecision.SwingProbability(
                inZone, distanceOutsideM, deceptionBreakM, batter, batting,
                swingFactor, zoneEdgeProximity, ctx.FamiliarityPa, _strikes, _balls, ctx.LeftExperienceDeficit, ctx.SidearmUnfamiliarity, relativeBreakM,
                plan.ArmDeceptionLv, aggressivenessLv, curveballAdjustmentLv, familiarityBreakM)
            : 0.0;
        if (!forcedSwing && (forcedTake
            || !BatterDecision.DecideSwing(inZone, distanceOutsideM, deceptionBreakM, batter, batting, rng,
                swingFactor, zoneEdgeProximity, ctx.FamiliarityPa, _strikes, _balls, ctx.LeftExperienceDeficit, ctx.SidearmUnfamiliarity, relativeBreakM,
                plan.ArmDeceptionLv, aggressivenessLv, curveballAdjustmentLv, familiarityBreakM)))
        {
            // 球審の判定（issue #2072）: 縁から ±帯の球だけ確率で判定する（捕手のフレーミングが効く）。専用の Fork で引く＝本流の乱数は進めない。
            // 帯の外は inZone のまま。_strikes はまだこの球の前のストライク数（2ストライクとそれ以外で補正を分ける）。
            if (UmpireCall.IsStrike(ctx.StrikeZone, loc.X, loc.Y, inZone, _strikes, ctx.CatcherFraming, batting, rng,
                    out _edgeStrikeProbabilityThisPitch))
            {
                _strikes++;
                RecordPitch(PitchKind.CalledStrike, plan, loc, inZone, swingProb);
            }
            else
            {
                _balls++;
                RecordPitch(PitchKind.Ball, plan, loc, inZone, swingProb);
            }

            if (_strikes >= 3) return Finish(PlateAppearanceResult.Strikeout);
            if (_balls >= 4) return Finish(PlateAppearanceResult.Walk);
            return Continue();
        }

        // 初球の強制発動（issue #1074 の撮影用）: 接触判定の代わりに、条件に合う打球を当てる
        if (forcedFirstPitchNow && Debugging.ForcedFoulBall.For(ctx.ForcedFirstPitch, ctx.Field, ctx.Aerodynamics, fielders, ctx.Fielding) is { } forcedFoul)
        {
            if (_strikes < 2) _strikes++;
            RecordPitch(PitchKind.Foul, plan, loc, inZone, swingProb, swung: true, ball: forcedFoul,
                foulChase: FoulChaseOf(forcedFoul, ctx, fielders));
            return Continue();
        }

        // 初球を「内野を抜けるゴロの安打」／「二塁手のもたつくゴロ」にする強制（issue #1591・送球へのステップの撮影用）: 条件に合う打球をそのまま守備解決へ回す
        if (forcedFirstPitchNow && (Debugging.ForcedThroughInfieldBall.For(ctx.ForcedFirstPitch, ctx.Field, ctx.Aerodynamics, fielders, ctx.Fielding)
                ?? Debugging.ForcedSlowHandleGrounder.For(ctx.ForcedFirstPitch, ctx.Field, ctx.Aerodynamics, fielders, ctx.Fielding)
                ?? Debugging.ForcedInfieldLineOutBall.For(ctx.ForcedFirstPitch, ctx.Field, ctx.Aerodynamics, fielders, ctx.Fielding)
                ?? Debugging.ForcedInfieldFlyBall.For(ctx.ForcedFirstPitch, ctx.Field, ctx.Aerodynamics, fielders, ctx.Fielding)
                ?? Debugging.ForcedRunningThrowGrounder.For(ctx.ForcedFirstPitch, ctx.Field, ctx.Aerodynamics, fielders, ctx.Fielding)) is { } forcedThrough)
        {
            var forcedPlay = FieldingResolver.ResolveDetailed(
                forcedThrough, ctx.Field, ctx.Aerodynamics, batter, fielders, ctx.Fielding, rng);
            return FinishBattedBall(forcedPlay, forcedThrough, plan, loc, inZone, swingProb, ctx, fielders);
        }

        // ④ コンタクト判定 → ⑤ 打球生成（流し打ちの方向/粘り打ちは batting コピーへ、打球の質は ctx.Skills.BattedBall）
        var (outcome, ball) = ContactModel.Resolve(
            batter, plan, _lastPitchFeatures!.Value, inZone, batting, rng, ctx.FamiliarityPa, _strikes, pitchFamiliarityLevel,
            ctx.Skills.BattedBall, ctx.LeftExperienceDeficit, ctx.SidearmUnfamiliarity,
            _pitcher.Hidden.Get(HiddenTraitCatalog.HeavyBall),
            _pitcher.Hidden.Get(HiddenTraitCatalog.PitcherGroundball),
            ContactModel.PitchHeightLaunchShiftDeg(loc.Y, ctx.StrikeZone, batting),
            ReleaseHeightWhiffLogit(loc.Y, batting),
            ReleaseHeight.HeightInZone(loc.Y, ctx.StrikeZone),
            ZonePreference.QualityShift(batter, loc.X, loc.Y, ctx.StrikeZone),
            SameSidePitcher.QualityShift(batter, ctx.PitcherThrows),
            // 左右の得意・苦手（投手・issue #2073）: 同じ側の打者だけ、投手の実効Lvのずれ（反対側・平均の投手は0）。
            PitcherPlatoon.EffectLv(_pitcher, batter.Bats, ctx.PitcherThrows, batting.AbilityEffect));
        switch (outcome)
        {
            case ContactOutcome.Whiff:
                _strikes++;
                RecordPitch(PitchKind.SwingingStrike, plan, loc, inZone, swingProb, swung: true);
                if (_strikes >= 3) return Finish(PlateAppearanceResult.Strikeout);
                return Continue();

            case ContactOutcome.Foul:
                // ファウルフライ（issue #830）: 打ち上がったファウルは弾道を与え、ファウルグラウンドで捕れればアウト。
                // 弾道は打席の本流から Fork した専用ストリームで引く（Fork は親の状態を進めない＝本流の乱数順は不変）。
                var foulBall = ctx.Fielding.FoulFlyShare > 0.0
                    ? FieldingResolver.FoulFlyBall(ctx.Fielding, rng.Fork(FoulFlyStreamId))
                    : null;
                if (foulBall is not null
                    && FieldingResolver.ResolveFoulFly(foulBall, ctx.Field, ctx.Aerodynamics, fielders, ctx.Fielding,
                        FieldingResolver.BatterToFirstSeconds(ctx.Field, batter, ctx.Fielding)) is { } foulOut)
                {
                    return FinishBattedBall(foulOut, foulBall, plan, loc, inZone, swingProb, ctx, fielders);
                }
                if (_strikes < 2) _strikes++;
                // 捕れなかったファウルフライも打球（専用 Fork で引き済み）を記録に渡す＝守備ビューで見せられる（issue #1074）。
                // 観測データの写しだけで、判定・本流の乱数順は変わらない（digest は打球を見ない）。
                var foulRecorded = foulBall ?? ball;
                RecordPitch(PitchKind.Foul, plan, loc, inZone, swingProb, swung: true, ball: foulRecorded,
                    foulChase: FoulChaseOf(foulRecorded, ctx, fielders));
                return Continue();

            case ContactOutcome.InPlay:
                // ⑥ 守備解決（詳細版: 判定・乱数順は従来と同一。幾何・時刻を保持しタイムラインへ）
                var play = FieldingResolver.ResolveDetailed(
                    ball!, ctx.Field, ctx.Aerodynamics, batter, fielders, ctx.Fielding, rng);
                if (play.Result == BattedBallResult.Foul)
                {
                    if (_strikes < 2) _strikes++;
                    RecordPitch(PitchKind.Foul, plan, loc, inZone, swingProb, swung: true, ball: ball,
                        foulChase: FoulChaseOf(ball, ctx, fielders));
                    return Continue();
                }
                return FinishBattedBall(play, ball!, plan, loc, inZone, swingProb, ctx, fielders);
        }

        // ContactOutcome の網羅漏れは想定しない（従来 switch も同様に continue へ落ちる）。
        return Continue();
    }

    /// <summary>ピッチアウトの着弾位置＝ゾーンの外縁（打者の外角側）からの横の距離[m]。判定に使わない表示用の位置。</summary>
    private const double PitchoutOffsetM = 0.45;

    /// <summary>ピッチアウトの着弾の高さ＝ゾーン上端からの上乗せ[m]。実物は胸〜肩の高さで外へ大きく外す。</summary>
    private const double PitchoutHeightOffsetM = 0.15;

    /// <summary>
    /// ピッチアウトの着弾位置。打者の外角側（右打者は +x＝一塁側・左打者は −x＝三塁側）の高めへ大きく外す。
    /// <paramref name="bats"/> は <see cref="HandednessExtensions.EffectiveBats"/> で解決済みの打席側（スイッチは投手の逆）。
    /// </summary>
    internal static ControlScatter.Location PitchoutLocation(StrikeZone zone, Handedness bats) =>
        new(-bats.InsideSign() * (zone.HalfWidthM + PitchoutOffsetM), zone.TopM + PitchoutHeightOffsetM);

    /// <summary>
    /// 捕れなかったファウルを一番早く追える野手（issue #1074・表示専用）。観戦する試合（<c>CaptureTimeline</c>）
    /// だけ弾道を積分する＝統計シム・裏試合はゼロコスト。乱数は使わない。
    /// </summary>
    private FoulChase? FoulChaseOf(
        Batting.BattedBall? ball, AtBatContext ctx, IReadOnlyList<Fielder> fielders)
        => ball is { } b && _ctx.CaptureTimeline
            ? FoulView.Chase(b, ctx.Field, ctx.Aerodynamics, fielders, ctx.Fielding) ?? FoulView.LineChase(b, ctx.Field, ctx.Aerodynamics, fielders, ctx.Fielding)
            : null;

    /// <summary>ファウルフライ（issue #830）の打球の Fork 用ストリーム番号（本流の乱数順を変えないための分岐）。</summary>
    private const ulong FoulFlyStreamId = 0x830F0F1UL;

    /// <summary>インプレーで打席が終わる（前に飛んだ打球・ファウルフライのアウト）。決め球の記録・結果の写像・タイムライン。</summary>
    private PitchResolution FinishBattedBall(
        FieldingPlay play, Batting.BattedBall ball, PitchPlan plan, ControlScatter.Location loc, bool inZone, double swingProb,
        AtBatContext ctx, IReadOnlyList<Fielder> fielders)
    {
        RecordPitch(PitchKind.InPlay, plan, loc, inZone, swingProb, swung: true, ball: ball);

        var pa = play.Result switch
        {
            BattedBallResult.Single => PlateAppearanceResult.Single,
            BattedBallResult.Double => PlateAppearanceResult.Double,
            BattedBallResult.Triple => PlateAppearanceResult.Triple,
            BattedBallResult.HomeRun => PlateAppearanceResult.HomeRun,
            BattedBallResult.Error => PlateAppearanceResult.ReachedOnError,
            _ => PlateAppearanceResult.InPlayOut,
        };

        // タイムライン出力（CHANGELOG 32: 既定オフ。UI再生時のみ構築＝乱数不使用）。
        Timeline.PlayTimeline? timeline = null;
        Timeline.PlayTimeline? timelineWithoutRecoveredThrow = null;
        if (ctx.CaptureTimeline)
        {
            timeline = BuildBattedBallTimeline(play, ctx, fielders, drawRecoveredThrow: true);
            // 走者ありの「悪送球を拾い直してアウト」は、併殺・封殺などが最初の送球を差し替える場合の土台も控える（issue #1735）
            if (ctx.RunnersOn && play.RecoveredThrowScatterM is not null)
                timelineWithoutRecoveredThrow = BuildBattedBallTimeline(play, ctx, fielders, drawRecoveredThrow: false);
        }
        _result = new AtBatResult(pa, _pitchCount)
        {
            Timeline = timeline,
            TimelineWithoutRecoveredThrow = timelineWithoutRecoveredThrow,
            RedrawTimeline = ctx.CaptureTimeline ? p => BuildBattedBallTimeline(p, ctx, fielders, drawRecoveredThrow: true) : null,
            // F2: 本塁クロスプレー（バックホーム憤死）が結果に効くため、幾何を常時保持する
            // （F1では捕捉時のみ＝統計シムゼロコストだったが、F2で判定入力になったので常時計算）。
            Play = play,
            PitchLog = _pitchLog,
        };
        return new PitchResolution(EndsPlateAppearance: true);
    }

    private Timeline.PlayTimeline BuildBattedBallTimeline(
        FieldingPlay play, AtBatContext ctx, IReadOnlyList<Fielder> fielders, bool drawRecoveredThrow)
        => Timeline.TimelineBuilder.BuildBattedBall(
            play, fielders, ctx.Field, ctx.Formations, ctx.RunnersOn,
            Timeline.TimelineBuilder.DescribeResult(play), ctx.Baserunning.CloseCallMarginSeconds,
            ctx.Fielding.CatchCloseCallMarginSeconds, ctx.Fielding.InfielderFieldingRadiusM,
            _batterPlayer, ctx.Fielding, drawRecoveredThrow: drawRecoveredThrow);

    /// <summary>
    /// この1球の解決済みの値をそのまま写す（設計書15 §4）。新たな抽選はしない。
    /// <c>CaptureTrace</c> のときはデバッグ観測（設計書17 §4.1）も同じ値から1件組む。
    /// </summary>
    /// <param name="inZone">実着弾がストライクゾーン内か（呼び出し前に算出済み）。</param>
    /// <param name="swingProbability">この球のスイング確率（純関数・観測専用。判定に使った値そのもの）。</param>
    /// <param name="swung">打者が振ったか（バント/スクイズの試行もスイング扱い）。</param>
    /// <param name="ball">コンタクトした打球（InPlay/Foul でなければ null）。</param>
    /// <param name="sign">この球に出ていた打者への1球指示（issue #490）。<see cref="ThrowNextPitch"/> の
    /// battingOverride の写しをそのまま渡す＝表示専用の観測データ（<see cref="PitchRecord.Sign"/>）。</param>
    private void RecordPitch(
        PitchKind kind, PitchPlan plan, ControlScatter.Location loc,
        bool inZone, double swingProbability = 0.0, bool swung = false, Batting.BattedBall? ball = null,
        Tactics.PitchBattingOverride? sign = null, bool pitchout = false, FoulChase? foulChase = null)
    {
        // 弾道積分は毎球RK4×2本(スピンあり/なし)とコストが高いため、Timeline同様CaptureTimeline時のみ
        // （観戦する試合だけ）計算する。既定（統計シム・裏試合）はゼロコスト（設計書15 §4「Phase Bの作業」）。
        var trajectory = _ctx.CaptureTimeline ? ComputeTrajectory(plan) : null;
        if (trajectory is not null && _hangKeepThisPitch < 1.0)
            trajectory = trajectory with
            {
                InducedVerticalBreakM = trajectory.InducedVerticalBreakM - _hangShiftVerticalM,
                InducedHorizontalBreakM = trajectory.InducedHorizontalBreakM - _hangShiftHorizontalM,
            };
        // 直球との差（表示専用・issue #2449）: 判定と同じ表の値（抜けを縮めた後）をそのまま写す。乱数は引かない。
        if (trajectory is not null && _lastPitchFeatures is { Fastball: { } fbRef } pf)
            trajectory = trajectory with
            {
                VsFastballVerticalM = pf.InducedVerticalBreakM - fbRef.InducedVerticalBreakM,
                VsFastballHorizontalM = pf.InducedHorizontalBreakM - fbRef.InducedHorizontalBreakM,
            };
        _pitchLog.Add(new PitchRecord(
            kind, _balls, _strikes, plan.Type, loc.X, loc.Y, plan.VelocityKmh, plan.AimX, plan.AimY, trajectory, ball,
            sign, pitchout, foulChase)
        {
            VerticalBreakM = _lastPitchFeatures?.InducedVerticalBreakM ?? 0.0,
            HorizontalBreakM = _lastPitchFeatures?.InducedHorizontalBreakM ?? 0.0,
            ForcedTake = _forcedTakeThisPitch,
            ForcedSwing = _forcedSwingThisPitch,
            StrikesBefore = _strikesAtPitchStart,
            EdgeStrikeProbability = _edgeStrikeProbabilityThisPitch,
            CatcherSourceId = _ctx.CatcherSourceId,
        });

        if (_pitchTraces is null) return;
        var f = _lastPitchFeatures ?? default;
        _pitchTraces.Add(new Debugging.PitchTrace
        {
            // PitchRecord の Balls/Strikes は「この球の解決後」の値だが、トレースは「投じる前の状況」を持つ
            // （JSONL の "cnt" が実況のカウント表示と一致するため）。投球開始時に控えた値を使う。
            BallsBefore = _ballsAtPitchStart,
            StrikesBefore = _strikesAtPitchStart,
            PitchNoInPa = _pitchCount,
            PlanType = plan.Type,
            PlanAimX = plan.AimX,
            PlanAimY = plan.AimY,
            PlanVelocityKmh = plan.VelocityKmh,
            PlanStuff = plan.Stuff,
            ActualX = loc.X,
            ActualY = loc.Y,
            ActualKmh = plan.VelocityKmh,
            FlightTimeSeconds = f.FlightTimeSeconds,
            InducedVerticalBreakM = f.InducedVerticalBreakM,
            InducedHorizontalBreakM = f.InducedHorizontalBreakM,
            InZone = inZone,
            SwingProbability = swingProbability,
            Swung = swung,
            Kind = kind,
            ExitVelocityKmh = ball?.ExitVelocityKmh,
            LaunchAngleDeg = ball?.LaunchAngleDeg,
            SprayAngleDeg = ball?.BearingDeg,
            Inputs = TraceInputs(plan),
            Mids = TraceMids(plan, loc.X, loc.Y, inZone, pitchout, ball),
        });
    }

    /// <summary>
    /// 入力の袋（設計書25 §2.5）: この球の実効の能力。名前は <see cref="Players.AbilityCatalog"/> の Id。
    /// 球威・キレは投げた球種の有効軸だけ（ストレート＝球威・変化球＝キレ。設計書25 §4.5）。
    /// </summary>
    private Debugging.TraceBag TraceInputs(PitchPlan plan)
    {
        var b = _batterThisPitch;
        var bag = new Debugging.TraceBag()
            .Add("contact", b.Contact)
            .Add("power", b.Power)
            .Add("launch", b.LaunchTendency)
            .Add("discipline", b.Discipline);
        foreach (var slot in _pitcher.EffectiveRepertoire)
        {
            if (slot.Type != plan.Type) continue;
            if (slot.Type == PitchType.Fastball) bag.Add("pitcher_stuff", slot.Power);
            else bag.Add("pitcher_sharpness", slot.Sharpness);
            break;
        }
        bag
            .Add("pitcher_control", _pitcher.Control)
            .Add("pitcher_velocity", _pitcher.MaxVelocityKmh)
            .Add("pitcher_extension", _pitcher.ExtensionOffsetM / AbilityCatalog.ExtensionSigmaM)   // 台帳の物差し（生成のσ）
            .Add("pitcher_release_height", _pitcher.ReleaseHeightOffsetM / AbilityCatalog.ReleaseHeightSigmaM)   // 同上（#2078）
            .Add(HiddenTraitCatalog.PullTendency.Id,
                ContactModel.PullTendencyDeg(b) / HiddenTraitCatalog.PullTendency.Sigma(Season.RosterCoefficients.Default))    // 同上
            .Add(HiddenTraitCatalog.HeavyBall.Id, _pitcher.Hidden.Get(HiddenTraitCatalog.HeavyBall)
                                                  / HiddenTraitCatalog.HeavyBall.Sigma(Season.RosterCoefficients.Default))   // 同上
            .Add(HiddenTraitCatalog.PitcherGroundball.Id, HiddenInSigma(HiddenTraitCatalog.PitcherGroundball))   // 同上
            .Add(HiddenTraitCatalog.PitcherAttack.Id, _batting.AbilityEffect.Phys(_pitcher.Hidden.Get(HiddenTraitCatalog.PitcherAttack)))   // 台帳の物差し（表示＋Δ）
            .Add(HiddenTraitCatalog.PitcherArmDeception.Id,
                _batting.AbilityEffect.Phys(_pitcher.Hidden.Get(HiddenTraitCatalog.PitcherArmDeception)))   // 腕の振り（#2062）: 同上
            .Add(HiddenTraitCatalog.PitcherPlatoon.Id,
                _batting.AbilityEffect.Phys(_pitcher.Hidden.Get(HiddenTraitCatalog.PitcherPlatoon)))   // 左右の得意・苦手（#2073）: 同上
            .Add(HiddenTraitCatalog.SpinEfficiency.Id, HiddenInSigma(HiddenTraitCatalog.SpinEfficiency))   // 回転効率（#2054）: 台帳の物差し（生成のσ）
            .Add(HiddenTraitCatalog.ControlShape.Id, HiddenInSigma(HiddenTraitCatalog.ControlShape));   // 制球の形（#2057）: 台帳の物差し（生成のσ＝ln1.25）
        // 球種ごとの制球（#2058）: 台帳の物差し（生成のσ＝8Lv）。8球種ぶん。
        foreach (var d in HiddenTraitCatalog.PitchControls) bag.Add(d.Id, HiddenInSigma(d));
        // スイングスピード（#2044）: 台帳の物差し（表示＋Δ）。
        bag.Add(HiddenTraitCatalog.SwingSpeed.Id, _batting.AbilityEffect.Phys(b.Hidden.Get(HiddenTraitCatalog.SwingSpeed)));
        // 積極性（#2046）: 台帳の物差し（表示＋Δ）。
        bag.Add(HiddenTraitCatalog.Aggressiveness.Id, _batting.AbilityEffect.Phys(b.Hidden.Get(HiddenTraitCatalog.Aggressiveness)));
        // 緩急への強さ（#2047）・緩急の幅（#2063）: 台帳の物差し（表示＋Δ）。
        bag.Add(HiddenTraitCatalog.SpeedChangeResilience.Id, _batting.AbilityEffect.Phys(b.Hidden.Get(HiddenTraitCatalog.SpeedChangeResilience)));
        bag.Add(HiddenTraitCatalog.SpeedSpread.Id, _batting.AbilityEffect.Phys(_pitcher.Hidden.Get(HiddenTraitCatalog.SpeedSpread)));
        // 変化球対応（#2048）: 台帳の物差し（表示＋Δ）。
        bag.Add(HiddenTraitCatalog.BatterCurveballAdjustment.Id, _batting.AbilityEffect.Phys(b.Hidden.Get(HiddenTraitCatalog.BatterCurveballAdjustment)));
        // コースの得意（#2049）: 台帳の物差し（生成のσ）。
        // 縦横の得手（#2051）も同じ（生成のσ）。
        // 左右対応（#2050）も同じ（生成のσ）。
        foreach (var d in new[] { HiddenTraitCatalog.BatterZoneSide, HiddenTraitCatalog.BatterZoneHeight, HiddenTraitCatalog.BatterVerticalBreaking,
                     HiddenTraitCatalog.BatterSameSidePitcher })
            bag.Add(d.Id, b.Hidden.Get(d) / d.Sigma(Season.RosterCoefficients.Default));
        // 連投耐性（#2060）: 台帳の物差し（生成のσ）。効きは試合前（登板間の回復）で、途中の値は1球ごとの疲れ（PitchingFatigue）に出る。
        bag.Add(HiddenTraitCatalog.PitcherRecovery.Id, HiddenInSigma(HiddenTraitCatalog.PitcherRecovery));
        // フレーミング（#2072）: 守備側の捕手の値を台帳の物差し（生成のσ）で。効くのは帯の中の見送りだけ（途中の値は edge_strike_p）。
        bag.Add(HiddenTraitCatalog.CatcherFraming.Id,
            _ctx.CatcherFraming / HiddenTraitCatalog.CatcherFraming.Sigma(Season.RosterCoefficients.Default));
        return bag;
    }

    /// <summary>
    /// リリースの高さ（投げ方の癖・issue #2078）の空振りの項（<see cref="ReleaseHeight.WhiffLogit"/>）。距離は球場の既定
    /// （エクステンションのずれは読まない）。ずれ0の投手は0。乱数を使わない。
    /// </summary>
    private double ReleaseHeightWhiffLogit(double locationY, BattingCoefficients batting)
        => ReleaseHeight.WhiffLogit(_pitcher.ReleaseHeightOffsetM, locationY, _ctx.StrikeZone, _ctx.Mound.ReleaseToPlateDistanceM, batting);

    /// <summary>投手の隠し能力（物理量）を台帳の物差し（生成のσ）で読む（トレースの入力の袋）。</summary>
    private double HiddenInSigma(HiddenTraitDefinition d)
        => _pitcher.Hidden.Get(d) / d.Sigma(Season.RosterCoefficients.Default);

    /// <summary>
    /// 途中の袋（設計書25 §2.5）: 解決式の中間の値。乱数を使わない純関数の値と、解決済みの打球の値の写しだけ。
    /// スイングしなかった球・ファウル以外の球にも「振ったらどうなるか」の値を載せる（球ごとの条件を揃えて平均を比べられる）。
    /// ピッチアウトは打者が相手にしない球なので反応球速だけ。
    /// </summary>
    private Debugging.TraceBag TraceMids(PitchPlan plan, double locationX, double locationY, bool inZone, bool pitchout, Batting.BattedBall? ball)
    {
        var bag = new Debugging.TraceBag()
            .Add("reaction_kmh", plan.ReactionKmh)
            // 際どい球の判定（issue #2072）: 縁への符号付き距離[m]（内側が負）。帯の中の見送りだけ、判定に使った確率も載せる。
            .Add("edge_distance_m", _ctx.StrikeZone.SignedEdgeDistanceM(locationX, locationY))
            .Add("arm_deception_lv", plan.ArmDeceptionLv)   // 腕の振り（issue #2062）: 実効Lvの平均からのずれ（変化球だけ0でない）
            // 左右の得意・苦手（issue #2073）: 実効Lvの平均からのずれ（同じ側の打者だけ0でない）。
            .Add("pitcher_platoon_lv", PitcherPlatoon.EffectLv(_pitcher, _batterThisPitch.Bats, _ctx.PitcherThrows, _batting.AbilityEffect))
            .Add("release_to_plate_m", PitchReaction.ReleaseToPlateM(_pitcher, _ctx.Mound.ReleaseToPlateDistanceM))
            .Add("spin_tilt_deg", PitchSpinModel.ToRpmAndTilt(SpinForPlan(plan.Type)).TiltDeg)
            // 抜けた変化球（issue #2445）: 直球との差を何割残したか（1＝抜けていない・ストレートは常に1）
            .Add("hang_keep", _hangKeepThisPitch)
            .Add("aim_attack_shift_sigma", plan.AimAttackShiftSigma)   // 攻め・かわしの狙いのずれ（σ・正＝四隅へ）
            // 回転効率（issue #2054）: 記録する回転数と、変化に使う回転数（＝記録×(1＋効率/100)）。
            .Add("spin_rpm", PitchSpinModel.ToRpmAndTilt(RecordedSpinForPlan(plan.Type)).Rpm)
            .Add("movement_rpm", PitchSpinModel.ToRpmAndTilt(SpinForPlan(plan.Type)).Rpm)
            // 制球の形（issue #2057）: 縦÷横の散らばりの比 r（散布の縦σ＝σ×√r×g・横σ＝σ÷√r×g）。
            .Add("control_shape_ratio", ControlShapeRatio())
            // 球種ごとの制球（issue #2058）: この球種の差分[表示Lv]（σ を出す前の制球に足す・ストレートは0）。
            .Add("pitch_control_offset_lv", PitchControlOffset(plan.Type))
            // スイングスピード（issue #2044）: 満初速のパワーの項の倍率（A）と、この球の質の上乗せ（B・速い球だけ）。
            .Add("swing_speed_exit_mult", SwingSpeed.ExitMultiplier(SwingSpeed.EffectLv(_batterThisPitch, _batting.AbilityEffect), _batting))
            .Add("swing_speed_quality_shift",
                SwingSpeed.FastBallQualityShift(SwingSpeed.EffectLv(_batterThisPitch, _batting.AbilityEffect), plan.ReactionKmh, _batting))
            // 積極性（issue #2046）: 平均からの実効Lvのずれ（ゾーン内・2ストライク前のスイングと初球の様子見に効く）。
            .Add("aggressiveness_lv", Aggressiveness.EffectLv(_batterThisPitch, _batting.AbilityEffect))
            // 変化球対応（issue #2048）: 平均からの実効Lvのずれ（変化球だけ0でない。腕の振りと対）。
            .Add("curveball_adjustment_lv", BatterCurveballAdjustment.EffectLv(_batterThisPitch, plan.Type, _batting.AbilityEffect))
            // 縦横の得手（issue #2051）: この球の Lv に足した量（縦の球＋・横の球−・ストレート0。curveball_adjustment_lv にはこれも入っている）。
            .Add("vertical_breaking_shift_lv", BatterCurveballAdjustment.VerticalBreakingShiftLv(_batterThisPitch, plan.Type))
            // 緩急（issue #2047・#2063）: 前の球との反応球速の差・打者の崩れやすさ（平均1）・この球の球速比（既定の比なら球種の比）。
            .Add("speed_change_kmh", plan.SpeedChangeKmh)
            .Add("speed_change_susceptibility", SpeedChange.Susceptibility(SpeedChange.EffectLv(_batterThisPitch, _batting.AbilityEffect), _batting))
            .Add("speed_ratio", plan.SpeedRatioOverride ?? _ctx.Pitching.AxisFor(plan.Type).SpeedRatio);
        // 際どい球の判定（issue #2072）: 帯の中の見送りだけ、ストライクと判定される確率（捕手のフレーミング込み）。
        if (_edgeStrikeProbabilityThisPitch is { } edgeP) bag.Add("edge_strike_p", edgeP);
        if (pitchout || _lastPitchFeatures is not { } features) return bag;

        bag.Add("whiff_p", ContactModel.WhiffProbability(
                _batterThisPitch, plan, features, inZone, _batting, _ctx.FamiliarityPa, _pitchFamiliarityThisPitch,
                _ctx.LeftExperienceDeficit, _ctx.SidearmUnfamiliarity, ReleaseHeightWhiffLogit(locationY, _batting),
                ReleaseHeight.HeightInZone(locationY, _ctx.StrikeZone),
                PitcherPlatoon.EffectLv(_pitcher, _batterThisPitch.Bats, _ctx.PitcherThrows, _batting.AbilityEffect)))
           // 高めの直球の伸び（issue #2178）: 空振りの対数オッズに足した項（変化球・高さ0は0）。
           .Add("ride_height_whiff_logit", ContactModel.RideHeightWhiffTerm(features, plan.VelocityKmh, ReleaseHeight.HeightInZone(locationY, _ctx.StrikeZone), _batting))
           // リリースの高さ（issue #2078）: 空振りの対数オッズに足した項（ずれ0の投手は0）。
           .Add("release_height_whiff_logit", ReleaseHeightWhiffLogit(locationY, _batting))
           .Add("timing_offset_mean", ContactModel.TimingOffsetMean(_batterThisPitch, plan, features, _batting))
           .Add("mean_launch_angle", _batting.MeanLaunchAngle(_batterThisPitch.LaunchTendency))
           .Add("pull_shift_deg", ContactModel.PullTendencyDeg(_batterThisPitch))   // 引っ張りの中心のずれ（#2045）
           // ゴロ・フライを打たせる（issue #2056）: 角度の中心から引いた量[deg]（mean_launch_angle には入れない）。
           .Add("pitcher_groundball_deg", _pitcher.Hidden.Get(HiddenTraitCatalog.PitcherGroundball))
           // 投球の高さ（issue #2091）: 角度の中心に足した量[deg]（高め＝＋）。mean_launch_angle には入れない。
           .Add("pitch_height_launch_deg", ContactModel.PitchHeightLaunchShiftDeg(locationY, _ctx.StrikeZone, _batting))
           // コースの得意（issue #2049）: このコースで品質に足した量（平均の打者・真ん中は0）。
           .Add("zone_quality_shift", ZonePreference.QualityShift(_batterThisPitch, locationX, locationY, _ctx.StrikeZone))
           // 左右対応（issue #2050）: 同じ側の投手で品質に足した量（反対側の投手・平均の打者は0）。
           .Add("same_side_quality_shift", SameSidePitcher.QualityShift(_batterThisPitch, _ctx.PitcherThrows));
        if (ball?.ContactQuality is { } quality) bag.Add("contact_quality", quality);
        if (ball?.MaxExitVelocityKmh is { } maxExit) bag.Add("max_exit_kmh", maxExit);
        // 球の重さ（issue #2055）: 打球初速に掛ける倍率（純関数・全部の球に載せる）。
        bag.Add("heavy_ball_exit_factor", ContactModel.HeavyBallExitFactor(_pitcher.Hidden.Get(HiddenTraitCatalog.HeavyBall)));
        // ゴロを打たせる投手（issue #2151）: ゴロ（角度が上限未満）の打球だけに掛ける初速の倍率（純関数・全部の球に載せる）。
        bag.Add("pitcher_groundball_exit_factor",
            ContactModel.PitcherGroundballExitFactor(_pitcher.Hidden.Get(HiddenTraitCatalog.PitcherGroundball), _batting));
        return bag;
    }

    private void ResetHang()
    {
        _hangKeepThisPitch = 1.0;
        _hangShiftVerticalM = _hangShiftHorizontalM = 0.0;
    }

    /// <summary>抜けた変化球（issue #2445・<see cref="HangingBreak"/>）を判定用の特徴量へ効かせ、縮めた量を控える。</summary>
    private void ApplyHang(PitchPlan plan, ControlScatter.Location loc)
    {
        ResetHang();
        if (_lastPitchFeatures is not { } f || f.Fastball is null) return;
        var keep = HangingBreak.Keep(plan.AimY, loc.Y, _ctx.Pitching);
        if (keep >= 1.0) return;
        var hung = HangingBreak.Apply(f, keep);
        _hangKeepThisPitch = keep;
        _hangShiftVerticalM = f.InducedVerticalBreakM - hung.InducedVerticalBreakM;
        _hangShiftHorizontalM = f.InducedHorizontalBreakM - hung.InducedHorizontalBreakM;
        _lastPitchFeatures = hung;
    }

    /// <summary>
    /// 弾道は観測専用（設計書15 §0.1 Q12-5）。<see cref="PitchSimulator"/> はRNGを使わない決定論積分で、
    /// 判定には使わない（判定は <see cref="ComputeFeatures"/> の表引き）。回転は判定と同じ <see cref="SpinForPlan"/>
    /// （<see cref="PitchSpinModel"/>）＝対決ビューの曲がりと判定が同じ回転から出る。
    /// </summary>
    private PitchTrajectory ComputeTrajectory(PitchPlan plan)
    {
        // リリース位置は観測専用（横手は低く・投げ腕側へ。設計書02 §2.2・issue #1974。投手ごとの高さ・横のずれ issue #1975）。
        // 判定（ComputeFeatures）は回転軸だけで決まるので、ここを変えても打席の結果は1ビットも変わらない。
        var spec = new PitchSpec
        {
            SpeedKmh = plan.VelocityKmh,
            SpinRadPerSec = SpinForPlan(plan.Type),
            ReleasePosition = PitchSpinModel.ReleasePositionFor(_ctx.Pitching, _pitcher, _ctx.PitcherThrows),
        };
        // エクステンション（issue #1975）: 観測の弾道だけリリース〜本塁を縮める。判定の特徴量の表（ComputeFeatures）には
        // 投手ごとの距離を渡さない（表の鍵が変わって作り直しになる）＝判定への効きは反応球速（PitchReaction）だけ。
        var mound = _pitcher.ExtensionOffsetM == 0.0
            ? _ctx.Mound
            : _ctx.Mound with { ReleaseToPlateDistanceM = PitchReaction.ReleaseToPlateM(_pitcher, _ctx.Mound.ReleaseToPlateDistanceM) };
        return PitchSimulator.Simulate(spec, _ctx.Aerodynamics, mound);
    }

    /// <summary>
    /// 判定用弾道特徴量を <see cref="TrajectoryFeatureTable"/> の補間で求める（設計書15 Phase E-1）。
    /// 毎球呼ぶが O(1) の配列参照のみ・RNG非消費。<see cref="ComputeTrajectory"/>（観測専用・毎回RK4）とは別経路。
    /// 回転軸は連続値（キレで回転の向きも動く, issue #911）＝回転軸の節点の表を補間する。
    /// </summary>
    private PitchTrajectoryFeatures ComputeFeatures(PitchPlan plan)
    {
        // 天候で密度が変わった試合は節点の表の補間（表の作り直しをしない）。
        var features = TrajectoryFeatureTable.LookupFeatures(
            _ctx.Aerodynamics, _ctx.Mound, SpinForPlan(plan.Type), plan.VelocityKmh);
        var spread = _batting.WhiffStuffSpreadSlope != 0.0 || _batting.WhiffSharpnessSpreadSlope != 0.0;
        if (plan.Type == PitchType.Fastball)
        {
            // 基準は高めの直球の伸び（whiff_ride_height_slope）も使う＝2つの傾きが0でも伸びの係数が非0なら作る。
            if (!spread && _batting.WhiffRideHeightSlope == 0.0) return features;
            // 球威の差の基準＝同じ球速で球威50のストレート（issue #2029）。表引きだけ（RNG非消費）。
            var nominal = TrajectoryFeatureTable.LookupFeatures(
                _ctx.Aerodynamics, _ctx.Mound, NominalSpin(PitchType.Fastball), plan.VelocityKmh);
            return features with { SpreadReference = new WhiffSpreadReference(nominal.BreakMagnitudeM, 0.0) };
        }

        // 変化球は同じ投手のストレートからの外れで判定する（issue #911・Batting.PitchDeception）。比べるストレートは
        // この1球と同じ球速サンプル（球種の球速比を掛ける前）・その投手の球威で投げた1球＝球速差は飛翔時間の差で入る。
        // 表引きだけ（RNG非消費）。
        // 比べるストレートも回転効率（issue #2054）を掛けた後＝打者が見ているこの投手のストレートの曲がり。
        var fastballKmh = plan.VelocityKmh / (plan.SpeedRatioOverride ?? _ctx.Pitching.AxisFor(plan.Type).SpeedRatio);
        var fbSpin = PitchSpinModel.ForThrower(PitchSpinModel.FastballSpin(_ctx.Pitching, SpinKmh(), FastballPower(), PitchDelivery.Of(_pitcher)), _ctx.PitcherThrows);
        var fb = TrajectoryFeatureTable.LookupFeatures(
            _ctx.Aerodynamics, _ctx.Mound, PitchSpinModel.MovementSpin(fbSpin, SpinEfficiencyPct()), fastballKmh);
        var fbRef = new FastballReference(fb.InducedVerticalBreakM, fb.InducedHorizontalBreakM, fb.FlightTimeSeconds);
        if (!spread) return features with { Fastball = fbRef };

        // 球威・キレの差の基準（issue #2029）: 球威50のストレート（比べるストレートと同じ球速）と、
        // キレ50の同じ球種（この1球と同じ球速・同じストレートから測った外れ）。表引きだけ（RNG非消費）。
        // 基準は回転効率0（平均の投手）＝効率の差も変化量の差として空振りに出る。効率0なら比べるストレートそのもの。
        var nominalFb = TrajectoryFeatureTable.LookupFeatures(
            _ctx.Aerodynamics, _ctx.Mound, NominalSpin(PitchType.Fastball), fastballKmh);
        var nominalFbRef = fbRef;
        if (SpinEfficiencyPct() != 0.0)
        {
            var plainFb = TrajectoryFeatureTable.LookupFeatures(_ctx.Aerodynamics, _ctx.Mound, fbSpin, fastballKmh);
            nominalFbRef = new FastballReference(plainFb.InducedVerticalBreakM, plainFb.InducedHorizontalBreakM, plainFb.FlightTimeSeconds);
        }
        var nominalPitch = TrajectoryFeatureTable.LookupFeatures(
            _ctx.Aerodynamics, _ctx.Mound, NominalSpin(plan.Type), plan.VelocityKmh) with { Fastball = nominalFbRef };
        return features with
        {
            Fastball = fbRef,
            SpreadReference = new WhiffSpreadReference(nominalFb.BreakMagnitudeM, Batting.PitchDeception.RelativeMagnitudeM(nominalPitch)),
        };
    }

    /// <summary>
    /// 空振りの差の基準に使う回転（issue #2029）: ストレートは球威50、変化球はキレ50（比べるストレートはこの投手の球威のまま）。
    /// 投げ手・投法はこの投手と同じ。回転効率（issue #2054）は掛けない＝平均の投手の球。
    /// </summary>
    private Core.Vector3D NominalSpin(PitchType type)
        => type == PitchType.Fastball
            ? PitchSpinModel.ForThrower(PitchSpinModel.FastballSpin(_ctx.Pitching, SpinKmh(), 50, PitchDelivery.Of(_pitcher)), _ctx.PitcherThrows)
            : PitchSpinModel.ForThrower(PitchSpinModel.SpinFor(_ctx.Pitching, SpinKmh(), type, 50, FastballPower(), PitchDelivery.Of(_pitcher)), _ctx.PitcherThrows);

    /// <summary>回転数を決める代表の球速[km/h]（issue #2250・<see cref="PitchSpinModel.SpinVelocityKmh"/>）。1球ごとの実球速ではない。</summary>
    private double SpinKmh() => PitchSpinModel.SpinVelocityKmh(_ctx.Pitching, _pitcher);

    /// <summary>この投手のストレートの球威（持っていなければ50）。</summary>
    private int FastballPower()
    {
        foreach (var slot in _pitcher.EffectiveRepertoire)
            if (slot.Type == PitchType.Fastball) return slot.Power;
        return 50;
    }

    /// <summary>
    /// 球種の変化に使う回転ベクトル（観測用 <see cref="ComputeTrajectory"/> と判定用 <see cref="ComputeFeatures"/> で共有）。
    /// 式は <see cref="PitchSpinModel.SpinFor"/>: ストレートは球威(Power)、変化球はキレ(Sharpness)＝ストレートからの
    /// 回転の外れの大きさ（issue #274/#911）。能力は <see cref="PitcherAttributes.EffectiveRepertoire"/>（寝かせ済み）から読む。
    /// 最後に回転効率（issue #2054・<see cref="PitchSpinModel.MovementSpin"/>）を掛ける＝記録する回転数（<see cref="RecordedSpinForPlan"/>）とは別。
    /// </summary>
    private Core.Vector3D SpinForPlan(PitchType type)
        => PitchSpinModel.MovementSpin(RecordedSpinForPlan(type), SpinEfficiencyPct());

    /// <summary>この投手のこの球種の制球の差分[表示Lv]（issue #2058・平均0・ストレートは0）。</summary>
    private double PitchControlOffset(PitchType type)
        => HiddenTraitCatalog.PitchControlOf(type) is { } d ? _pitcher.Hidden.Get(d) : 0.0;

    /// <summary>この投手の制球の形＝縦÷横の散らばりの比（issue #2057・平均 1.0）。</summary>
    private double ControlShapeRatio() => ControlScatter.ShapeRatio(_pitcher.Hidden.Get(HiddenTraitCatalog.ControlShape));

    /// <summary>この投手の回転効率[%]（issue #2054・平均0）。</summary>
    private double SpinEfficiencyPct() => _pitcher.Hidden.Get(HiddenTraitCatalog.SpinEfficiency);

    /// <summary>記録する回転（E2・F5 と同じ <see cref="PitchSpinModel.SpinFor"/> の値・回転効率を掛ける前）。</summary>
    private Core.Vector3D RecordedSpinForPlan(PitchType type)
    {
        var sharpness = 50;
        foreach (var slot in _pitcher.EffectiveRepertoire)
        {
            if (slot.Type == type)
            {
                sharpness = slot.Sharpness;
                break;
            }
        }
        return PitchSpinModel.ForThrower(
            PitchSpinModel.SpinFor(_ctx.Pitching, SpinKmh(), type, sharpness, FastballPower(), PitchDelivery.Of(_pitcher)), _ctx.PitcherThrows);
    }

    /// <summary>enum 結果で打席を確定させる（三振/四球）。従来ループの early return と同一。</summary>
    private PitchResolution Finish(PlateAppearanceResult result)
    {
        _result = new AtBatResult(result, _pitchCount) { PitchLog = _pitchLog };
        return new PitchResolution(EndsPlateAppearance: true);
    }

    /// <summary>直近のバント処理の送球の逸れ（issue #859。<see cref="AtBatResult.BuntThrowScatter"/> へ写す）。</summary>
    private Fielding.ThrowScatterModel.Scatter? _buntThrowScatter;
    /// <summary>直近のバント処理の物理レース結果（issue #1092。<see cref="AtBatResult.BuntFielding"/> へ写す）。</summary>
    private BuntResolver.BuntFielding? _buntFielding;
    /// <summary>直近のバントがセーフティバントだったか（<see cref="AtBatResult.BuntSafety"/> へ写す）。</summary>
    private bool _buntSafety;

    /// <summary>
    /// バント試行で打席を確定させる（設計書15 Phase D-2b）。<see cref="AtBatResult.BuntOutcome"/> に詳細結果を
    /// 残し、GameEngine 側が PopOut/SacrificeSuccess/InfieldHit を区別して進塁（ApplyBunt）を分岐できるようにする。
    /// </summary>
    private PitchResolution FinishBunt(PlateAppearanceResult result, BuntResult bunt)
    {
        _result = new AtBatResult(result, _pitchCount)
        {
            PitchLog = _pitchLog, BuntOutcome = bunt,
            BuntThrowScatter = _buntThrowScatter, BuntFielding = _buntFielding, BuntSafety = _buntSafety,
        };
        return new PitchResolution(EndsPlateAppearance: true);
    }

    /// <summary>
    /// スクイズ試行で打席を確定させる（設計書15 Phase D-2c）。<see cref="AtBatResult.Squeeze"/> に詳細結果を
    /// 残し、GameEngine 側が得点・進塁・アウト計上を分岐できるようにする。
    /// </summary>
    private PitchResolution FinishSqueeze(PlateAppearanceResult result, SqueezeOutcome squeeze)
    {
        _result = new AtBatResult(result, _pitchCount) { PitchLog = _pitchLog, Squeeze = squeeze };
        return new PitchResolution(EndsPlateAppearance: true);
    }

    /// <summary>打席継続。規定球数上限（設計書: MaxPitches）に達したら安全側で凡打確定＝従来の loop 脱出後の挙動。</summary>
    private PitchResolution Continue()
    {
        if (_pitchCount >= AtBatResolver.MaxPitches)
        {
            // 規定球数上限（ファウル粘り等）。安全側で凡打扱い（従来 for ループを抜けた後の return と同一）。
            _result = new AtBatResult(PlateAppearanceResult.InPlayOut, AtBatResolver.MaxPitches) { PitchLog = _pitchLog, CutOffAtPitchLimit = true };
            return new PitchResolution(EndsPlateAppearance: true);
        }
        return new PitchResolution(EndsPlateAppearance: false);
    }
}
