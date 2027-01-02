using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Game;

/// <summary>本塁クロスプレーの結果（バックホーム憤死, 設計書12 §3）。</summary>
public enum HomePlayResult
{
    Safe,
    OutAtHome,
}

/// <summary>
/// 本塁への送球の起点情報（外野が打球を処理した点・時刻・肩）。
/// FieldingPlay から派生させて渡す（Slice C で配線）。座標は本塁原点・平面。
/// </summary>
public readonly record struct HomePlaySituation(
    Vector3D BallFieldedPoint,
    double BallFieldedAtSeconds,
    double OutfielderThrowSpeedMps,
    // 処理野手の守備(Fielding)。返球・中継の握り替えを能力で伸縮（Issue #36）。既定50＝現行固定値と恒等。
    int OutfielderFielding = 50,
    // 処理野手の送球精度(ThrowAccuracy)。本塁への悪送球判定（IsWildThrow）専用、既定50＝リーグ平均と恒等。
    int ThrowerThrowAccuracy = 50,
    // 中継に入る野手の送球精度（issue #2360）。中継する送球の2本目（塁へ投げる本）の逸れと悪送球はこの精度で引く。既定50＝リーグ平均。
    int RelayThrowAccuracy = 50);

/// <summary>
/// 本塁クロスプレーの解決（設計書12 §3, F2）。盗塁 <see cref="StealResolver"/> と同型の「時間の勝負」。
/// 走者: 残り塁間距離 ÷ スプリント速度(走力) ＋ 判断遅延(走塁判断)。
/// 守備: 外野処理時刻 ＋ 捕球 ＋ (中継 or 直接返球) ＋ タッチ。
/// margin = 守備所要 − 走者所要 → logistic で生還確率。乱数は注入（決定論）。
/// すべて接触（打った瞬間）＝0秒基準。
/// </summary>
public static class HomePlayResolver
{
    /// <summary>
    /// 目標塁ごとのレース係数（本塁 or 三塁, Issue #89）。塁固有はこの3つ（送球先座標・タッチ・
    /// バイアス・幅）だけで、走者反応・二次リード・外野処理/中継の係数は本塁と共有する。
    /// </summary>
    /// <param name="TargetBase">到達を狙う塁（3=三塁, 4=本塁）。走者所要距離の算出に使う。</param>
    /// <param name="TargetPoint">送球先ベースの平面座標（本塁=原点, 三塁=<see cref="FieldGeometry.ThirdBase"/>）。</param>
    /// <param name="TagSeconds">その塁でのタッチ[s]。</param>
    /// <param name="SuccessBias">到達確率バイアス[s]（走者物理の保守性を吸収する校正項）。</param>
    /// <param name="MarginScale">margin→確率の logistic 幅[s]。</param>
    /// <param name="OutfieldHoldSeconds">外野で処理した球のときだけ使う外野手の捕球→送球[s]（issue #1870 案A・
    /// 犠飛のタッチアップは issue #2225 案A'）。null＝使わない（三塁・二塁など、本塁へ投げない係数束）。</param>
    /// <param name="OutfieldSuccessBias">外野で処理した球のときだけ使う校正項[s]（<paramref name="OutfieldHoldSeconds"/> と組）。</param>
    /// <param name="TagByCatchSpot">タッチの秒を、送球のずれ（捕った位置）で決めるか（issue #3550・<see cref="HomeTagModel"/>）。
    /// 真なら <paramref name="TagSeconds"/> は使わない。本塁の安打・内野ゴロ・タッチアップだけ。</param>
    public readonly record struct BasePlayParams(
        int TargetBase, Vector3D TargetPoint, double TagSeconds, double SuccessBias, double MarginScale,
        double? OutfieldHoldSeconds = null, double OutfieldSuccessBias = 0.0, bool TagByCatchSpot = false);

    /// <summary>本塁レースの係数束。外野で処理した球は持ち替えと校正項を外野用に替える（issue #1870 案A）。</summary>
    public static BasePlayParams HomeParams(BaserunningCoefficients c)
        => new(4, new Vector3D(0, 0, 0), c.HomeTagSeconds, c.HomeSuccessBias, c.HomeMarginScale,
            c.HomeThrowHoldSeconds, c.OutfieldHomeSuccessBias, TagByCatchSpot: true);

    /// <summary>
    /// スクイズの本塁の勝負（issue #2304）。<see cref="HomeParams"/> と同じ秒で、偏りだけスクイズ用
    /// （<see cref="BaserunningCoefficients.SqueezeHomeSuccessBias"/>）。<see cref="BaserunningCoefficients.HomeSuccessBias"/> は外野からの
    /// 本塁送球で校正した値で、投手の走り出しを実物（マウンドの約1.8m前）に戻すと、スクイズでは足の遅い走者でも本塁で刺されなくなった。
    /// </summary>
    public static BasePlayParams SqueezeHomeParams(BaserunningCoefficients c)
        => HomeParams(c) with { SuccessBias = c.SqueezeHomeSuccessBias, TagByCatchSpot = false };

    /// <summary>
    /// 内野ゴロで三塁走者が本塁を突くタッチの勝負の、走り出しの遅れ[s]と係数束（2026-12-31 オーナー指摘「余裕のあるアウトばかり」）。
    /// 判定は走者を <see cref="BaserunningCoefficients.HomeSuccessBias"/>（1.24秒）だけ有利にして解くが、絵の走者はその分遅れて見え、
    /// 本塁のアウトのほとんどで捕手が球を持って1秒以上待っていた。走り出しの遅れ
    /// （<see cref="BaserunningCoefficients.ThirdRunnerGrounderDelay"/>）を、有利にしている秒の分だけ早める＝<b>判定の差は変わらず</b>、
    /// 絵の走者だけが早く着く。重盗で走っていた走者は元から遅れが無いので変わらない。
    /// </summary>
    public static (double StartDelaySeconds, BasePlayParams Params) HomeGrounderRace(
        BaserunningCoefficients c, bool stealBreak, bool contactPlay, Tactics.DefenseDepth infield)
    {
        var delay = c.ThirdRunnerGrounderDelay(stealBreak, contactPlay, infield);
        var earlier = Math.Min(delay, c.HomeSuccessBias);
        return (delay - earlier, HomeParams(c) with
        {
            SuccessBias = c.HomeSuccessBias - earlier, OutfieldSuccessBias = c.OutfieldHomeSuccessBias - earlier,
        });
    }

    /// <summary>
    /// 外野で処理した球を本塁へ投げる本塁レースの持ち替え秒（issue #1870 案A）。外野（<see cref="FieldGeometry.OutfieldBoundaryM"/>
    /// より遠く）で処理した球だけ <see cref="BaserunningCoefficients.HomeThrowHoldSeconds"/>、それ以外は null（＝従来の
    /// <see cref="BaserunningCoefficients.OutfieldTransferSeconds"/>）。判定（<see cref="Margin(Player,int,HomePlaySituation,FieldGeometry,BaserunningCoefficients,in BasePlayParams,double,double?)"/>）と
    /// 絵（<c>TimelineBuilder.AppendBackHomeThrows</c>）が同じ秒を使うための単一ソース。犠飛のタッチアップの本塁送球も
    /// 同じ秒（issue #2225 案A'）。
    /// </summary>
    public static double? OutfieldHomeHoldSeconds(HomePlaySituation s, BaserunningCoefficients c)
        => IsOutfield(s) ? c.HomeThrowHoldSeconds : null;

    private static bool IsOutfield(HomePlaySituation s)
    {
        var p = s.BallFieldedPoint;
        return Math.Sqrt(p.X * p.X + p.Z * p.Z) > FieldGeometry.OutfieldBoundaryM;
    }

    /// <summary>係数束と場面から、守備の持ち替え秒と校正項を決める（issue #1870 案A）。握り替えの差し替え
    /// （<paramref name="transferSecondsOverride"/>＝内野の転送）がある場面は外野の持ち替えを使わない。</summary>
    private static (double? Transfer, double Bias) HoldAndBias(
        HomePlaySituation s, in BasePlayParams p, double? transferSecondsOverride)
        => transferSecondsOverride is null && p.OutfieldHoldSeconds is { } hold && IsOutfield(s)
            ? (hold, p.OutfieldSuccessBias)
            : (transferSecondsOverride, p.SuccessBias);

    /// <summary>三塁レースの係数束（Issue #89）。送球先は三塁ベース、タッチ/バイアス/幅は三塁固有。外野で処理した球は、持ち替えを
    /// 本塁への送球・絵（<c>ExtraBaseResolver.ReadySeconds</c>）と同じ秒にする（issue #3680）。</summary>
    public static BasePlayParams ThirdParams(FieldGeometry field, BaserunningCoefficients c)
        => new(3, field.ThirdBase, c.ThirdTagSeconds, c.ThirdSuccessBias, c.ThirdMarginScale,
            c.HomeThrowHoldSeconds, c.OutfieldThirdSuccessBias);

    /// <summary>ゴロ凡打の進塁打レース係数束（二塁→三塁, Issue #318）。送球先は三塁ベース、
    /// タッチ/バイアス/幅は進塁固有（<see cref="ThirdParams"/> と同型・係数だけ分離）。</summary>
    public static BasePlayParams AdvanceParams(FieldGeometry field, BaserunningCoefficients c)
        => new(3, field.ThirdBase, c.AdvanceTagSeconds, c.AdvanceSuccessBias, c.AdvanceMarginScale);

    /// <summary>二塁封殺レースの係数束（併殺の一段目＝一塁走者を二塁で封殺, Issue #369）。送球先は二塁ベース、
    /// タッチ/バイアス/幅は封殺固有（<see cref="ThirdParams"/> と同型・係数だけ分離）。TargetBase=2。</summary>
    public static BasePlayParams SecondForceParams(FieldGeometry field, BaserunningCoefficients c)
        => new(2, field.SecondBase, c.SecondForceTagSeconds, c.SecondForceSuccessBias, c.SecondForceMarginScale);

    /// <summary>外野ゴロの係数束（issue #1130）: ハーフウェーで待った一塁走者を、落ちた打球を拾った外野手が二塁で封殺する。
    /// 送球先は二塁ベース、タッチは二塁封殺と同軸（ベースを踏むだけ）、バイアス/幅は外野ゴロ固有。TargetBase=2。</summary>
    public static BasePlayParams OutfieldForceSecondParams(FieldGeometry field, BaserunningCoefficients c)
        => new(2, field.SecondBase, c.SecondForceTagSeconds, c.OutfieldForceSecondSuccessBias, c.OutfieldForceSecondMarginScale);

    /// <summary>三塁封殺レースの係数束（併殺の代替一段目＝二塁走者を三塁で自己フォース, Q31）。送球先は
    /// 三塁ベース、タッチ/バイアス/幅は自己フォース固有（<see cref="ThirdParams"/> とは別＝あちらは開けた
    /// 進塁レース用の校正で意味が違う）。TargetBase=3。</summary>
    public static BasePlayParams ThirdForceParams(FieldGeometry field, BaserunningCoefficients c)
        => new(3, field.ThirdBase, c.ThirdForceTagSeconds, c.ThirdForceSuccessBias, c.ThirdForceMarginScale);

    /// <summary>本塁封殺レースの係数束（併殺の代替一段目＝三塁走者を本塁で自己フォース, Q31）。送球先は
    /// 本塁、タッチ/バイアス/幅は自己フォース固有（<see cref="HomeParams"/> とは別＝あちらは開けた本塁生還
    /// レース用の校正で意味が違う）。TargetBase=4。</summary>
    public static BasePlayParams HomeForceParams(BaserunningCoefficients c)
        => new(4, new Vector3D(0, 0, 0), c.HomeForceTagSeconds, c.HomeForceSuccessBias, c.HomeForceMarginScale);

    /// <summary>一塁封殺レースの係数束（併殺の代替＝打者を一塁手が自己フォース, issue 3-6-tag-double-play）。
    /// 送球先は一塁ベース、タッチ/バイアス/幅は自己フォース固有（<see cref="ThirdForceParams"/> と同型）。
    /// TargetBase=1。</summary>
    public static BasePlayParams FirstForceParams(FieldGeometry field, BaserunningCoefficients c)
        => new(1, field.FirstBase, c.FirstForceTagSeconds, c.FirstForceSuccessBias, c.FirstForceMarginScale);

    /// <summary>二塁タッチレースの係数束（併殺の代替＝一塁手が一塁の自己フォース後に二塁へ送球してタッチ,
    /// issue 3-6-tag-double-play）。送球先は二塁ベース、<see cref="SecondForceParams"/>（フォース）とは別の
    /// タッチ固有係数（物理上はフォースより遅れうる分を独立に校正できる）。TargetBase=2。</summary>
    public static BasePlayParams SecondTagParams(FieldGeometry field, BaserunningCoefficients c)
        => new(2, field.SecondBase, c.SecondTagSeconds, c.SecondTagSuccessBias, c.SecondTagMarginScale);

    /// <summary>
    /// 塁上の走者の時計の文脈（Issue #316）。二次リードで前に出ており、走塁判断ぶんの反応遅延がある。
    /// 判定・表示ともこの文脈で <see cref="RunnerClock"/> を呼べば同じ時刻になる。
    /// </summary>
    public static RunnerContext RunnerContextOf(Player runner, BaserunningCoefficients c)
        => new(
            StartDelaySeconds:
                Math.Max(c.HomeRunnerStartDelayFloorSeconds, c.HomeRunnerReactionIntercept - c.AbilityEffect.Running(runner.Baserunning) * c.HomeRunnerReactionSlope),
            LeadDistanceM: c.HomeLeadDistanceM,
            TopSpeedFactor: c.RunnerTopSpeedFactor,
            TurnSecondsPerBase: c.RunnerBaseTurnSeconds,
            RoundsStartingBase: false);

    /// <summary>
    /// タッチアップの走者の時計の文脈（issue score-display-before-home-touch）。
    /// 捕球でベースを蹴るので<b>二次リードは取れず</b>（塁間は全距離）、<b>静止から出る</b>ので
    /// 走り出しの速度倍率も乗らない。起点（捕球時刻）は呼び出し側が足す
    /// （<see cref="RunnerMove.TagUpCatchAtSeconds"/>）。
    ///
    /// <para>これで <see cref="RunnerClock"/> が <see cref="TagUpRunnerTimeSeconds"/> と同じ秒を返す＝
    /// 判定と表示が同じ時計になる（Issue #316 の原則の穴埋め）。両者が一致することは
    /// <c>TagUpRunnerLegTests</c> が固定する（判定側の式は帯・決定論のため1文字も動かさない）。</para>
    /// </summary>
    public static RunnerContext TagUpContextOf(Player runner, BaserunningCoefficients c)
        => RunnerContextOf(runner, c) with { LeadDistanceM = 0.0, TopSpeedFactor = 1.0 };

    /// <summary>
    /// 走者が目標塁へ到達する所要時間[s]（接触基準）。fromBase: 0〜3、toBase: 3=三塁/4=本塁。
    /// extraStartDelaySeconds=打球を読んでから走り出す等の追加遅延（G1ゴロ本塁レースで正値。ヒットは0）。
    /// </summary>
    public static double RunnerTimeSeconds(
        Player runner, int fromBase, int toBase, FieldGeometry field, BaserunningCoefficients c,
        double extraStartDelaySeconds = 0.0)
        => RunnerClock.SegmentSeconds(
            runner, c.AbilityEffect, fromBase, toBase, RunnerContextOf(runner, c), field, extraStartDelaySeconds);

    /// <summary>本塁への走者所要時間[s]（後方互換: toBase=4 固定）。</summary>
    public static double RunnerTimeSeconds(
        Player runner, int fromBase, FieldGeometry field, BaserunningCoefficients c, double extraStartDelaySeconds = 0.0)
        => RunnerTimeSeconds(runner, fromBase, 4, field, c, extraStartDelaySeconds);

    /// <summary>
    /// 送球経路の内訳（判定と表示の**単一ソース**, Issue #301③/#298-2）。
    /// <see cref="DefenseTimeSeconds"/> はここから導出するので、タイムライン側がこの構造体を使って
    /// 絵を描けば「送球の到達時刻が判定と矛盾する」ことが構造的に起きない。時刻は接触＝0秒基準。
    /// </summary>
    /// <param name="HasRelay">中継（カットマン経由）か。false なら直接返球。</param>
    /// <param name="CutoffPoint">カットマンの理論位置（送球先ベースから <c>CutoffFractionFromHome</c> の位置）。直接返球では送球先と同値。</param>
    /// <param name="ReleaseAtSeconds">処理野手が投げ始める時刻（＝回収＋外野の持ち替え）。</param>
    /// <param name="ArriveAtSeconds">送球先ベースにボールが到達する時刻（タッチは含まない）。</param>
    public readonly record struct ThrowPath(
        bool HasRelay, Vector3D CutoffPoint, double ReleaseAtSeconds, double ArriveAtSeconds);

    /// <summary>
    /// 直接返球の飛行時間[s]（距離減衰込み, issue #1862案B）。<see cref="BaserunningCoefficients.HomeThrowDistanceDragPerM"/>
    /// で長い送球ほど失速・バウンドする分を加える（<see cref="FieldGeometry.OutfieldBoundaryM"/>＝46mを超えた
    /// 分の距離の2乗に比例する遅れ。46m以下は距離÷肩と完全一致＝バント処理点・併殺の転送など内野の短い送球は
    /// 挙動不変）。<see cref="NeedsRelay"/>・<see cref="ResolveThrowPath"/> の両方がこの1箇所を通る。
    /// 乱数は引かない純関数。
    /// </summary>
    public static double DirectThrowSeconds(double distanceM, double throwSpeedMps, BaserunningCoefficients c)
    {
        var excessM = Math.Max(0.0, distanceM - FieldGeometry.OutfieldBoundaryM);
        return distanceM / throwSpeedMps * (1.0 + excessM * c.HomeThrowDistanceDragPerM);
    }

    /// <summary>
    /// 中継（カットマン経由）の飛行時間[s]（握り替え込み）。<see cref="NeedsRelay"/> の比較専用——
    /// 握り替えの守備補正（<c>TransferFactor</c>）は処理野手のFieldingに依存するためここでは掛けない
    /// （既定Fielding=50＝恒等相当で近似。<see cref="ResolveThrowPath"/> 側は実際のFieldingで補正した
    /// 値を使うので、境界付近では両者がわずかに食い違いうるが、肩と距離だけの純関数に保つ
    /// ＝issue #526 以来の作法を踏襲）。
    ///
    /// <para>1本目（外野手→カットマン）は<see cref="DirectThrowSeconds"/>で距離減衰込み（同じ肩が投げる
    /// 本物の送球だから）。2本目（カットマン→送球先）は減衰なし＝中継を挟む理由そのもの（半分の距離に
    /// 割ることで個々の送球を「バウンドしない長さ」に収める。リーグ平均肩<see cref="BaserunningCoefficients.RelayThrowSpeedMps"/>
    /// で届く距離なら減衰を考えなくてよい近似）。</para>
    /// </summary>
    private static double RelayThrowSeconds(double distanceM, double throwSpeedMps, BaserunningCoefficients c)
    {
        var legToCutoff = DirectThrowSeconds(distanceM * (1.0 - c.CutoffFractionFromHome), throwSpeedMps, c);
        var legToTarget = distanceM * c.CutoffFractionFromHome / c.RelayThrowSpeedMps;
        return legToCutoff + c.RelayTransferSeconds + legToTarget;
    }

    /// <summary>
    /// この送球で中継（カットマン）を挟むか（issue #526／距離減衰の導入で issue #1862案B）。
    /// **判定式はこの1箇所にしか置かない**——本塁・三塁・併殺の転送（<see cref="ResolveThrowPath"/> 経由）と、
    /// 外野返球の再生データ（<c>TimelineBuilder.AppendOutfieldReturnThrow</c>）が同じ関数を通ることで、
    /// 判定と絵で中継の出方が食い違わない。
    ///
    /// <para>旧実装は「肩の速さ×しきい値秒数」を中継に入る距離として決め打ちしていた。現在は
    /// <see cref="DirectThrowSeconds"/>（距離減衰込み）と <see cref="RelayThrowSeconds"/> を実際に比べ、
    /// **速い方を選ぶ**（しきい値の決め打ちをやめる）。距離減衰が距離の2乗で伸びるため、どれだけ肩が強くても
    /// 十分遠ければ中継が直接を上回る＝中継は消滅しない。距離だけでなく<b>投げる野手の肩</b>で決まる＝
    /// 強肩は遠くから直接返球する（Issue #526 の考え方は保たれる）。乱数は引かない純関数。</para>
    /// </summary>
    /// <param name="distanceM">処理点から送球先までの水平距離[m]。</param>
    /// <param name="throwSpeedMps">投げる野手の送球速度[m/s]（<c>FielderAttributes.ThrowSpeedMps</c>）。</param>
    public static bool NeedsRelay(double distanceM, double throwSpeedMps, BaserunningCoefficients c)
        => RelayThrowSeconds(distanceM, throwSpeedMps, c) < DirectThrowSeconds(distanceM, throwSpeedMps, c);

    /// <summary>
    /// 塁へ投げた送球の精度（issue #2360）。中継する経路なら中継に入った野手（<see cref="HomePlaySituation.RelayThrowAccuracy"/>）、
    /// 直接返球なら処理した野手。逸れ・悪送球・時間のぶれはこの精度で引く（失策を付ける野手と同じ）。純計算。
    /// </summary>
    public static int FinalThrowAccuracy(HomePlaySituation s, Vector3D targetPoint, BaserunningCoefficients c)
    {
        var dx = s.BallFieldedPoint.X - targetPoint.X;
        var dz = s.BallFieldedPoint.Z - targetPoint.Z;
        return NeedsRelay(Math.Sqrt(dx * dx + dz * dz), s.OutfielderThrowSpeedMps, c) ? s.RelayThrowAccuracy : s.ThrowerThrowAccuracy;
    }

    /// <summary>
    /// 処理点→送球先ベースの送球経路と時刻を解く（中継しきい値・カットマン位置・肩・握り替えを一括）。
    /// <see cref="DefenseTimeSeconds"/> の算式そのもの（切り出しただけで数値は不変）。
    /// <paramref name="transferSecondsOverride"/>＝処理野手の捕球→送球（握り替え）秒の差し替え（Issue #318）。
    /// **null なら現行 <see cref="BaserunningCoefficients.OutfieldTransferSeconds"/> と完全恒等**（既存呼び出しは
    /// 引数を足さずビット一致を保つ）。一塁を取ってから三塁へ転送する経路だけ AdvanceRelayTransferSeconds を渡す。
    /// </summary>
    public static ThrowPath ResolveThrowPath(HomePlaySituation s, Vector3D targetPoint, BaserunningCoefficients c,
        double? transferSecondsOverride = null)
    {
        // 処理点から送球先ベースまでの水平距離。
        var dx = s.BallFieldedPoint.X - targetPoint.X;
        var dz = s.BallFieldedPoint.Z - targetPoint.Z;
        var dist = Math.Sqrt(dx * dx + dz * dz);

        // 握り替え倍率（Issue #36）: 処理野手の守備で外野返球・中継の持ち替えを伸縮。守備50で×1.0＝恒等。
        var transferFactor = new Players.FielderAttributes { Fielding = s.OutfielderFielding }
            .TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);

        var hasRelay = NeedsRelay(dist, s.OutfielderThrowSpeedMps, c);
        double throwTime;
        if (hasRelay)
        {
            // 中継: カットマンは送球先ベースから CutoffFractionFromHome の位置。1本目（外野手→カットマン）は
            // 距離減衰込み・2本目（カットマン→送球先）は減衰なし（RelayThrowSeconds と同じ切り分け, issue #1862案B）。
            var legToCutoff = DirectThrowSeconds(dist * (1.0 - c.CutoffFractionFromHome), s.OutfielderThrowSpeedMps, c);
            var legToTarget = dist * c.CutoffFractionFromHome / c.RelayThrowSpeedMps;
            throwTime = legToCutoff + c.RelayTransferSeconds * transferFactor + legToTarget;
        }
        else
        {
            throwTime = DirectThrowSeconds(dist, s.OutfielderThrowSpeedMps, c); // 直接返球（距離減衰込み, issue #1862案B）
        }
        // 送球の逸れ（issue #858）: 送球者(s.ThrowerThrowAccuracy)のリーグ平均（50）からの差分だけの
        // 期待遅れを ThrowScatterModel で加える。この経路は本塁・三塁クロスプレー、犠飛/進塁のタッチアップ、
        // 併殺（BaserunningModel.ResolveDoublePlay の二塁/三塁/本塁フォース）、バントの封殺が共有する単一経路
        // ＝ここ一箇所の変更で全部に広がる。受け手は league average 固定（Catching=50＝恒等。この経路には
        // 塁をカバーする個別の受け手が無い場面も混在するため、全文脈で同じ既定にして帯への影響をゼロに保つ）。
        // 精度50では厳密に0.0（既存呼び出し＝既定 ThrowerThrowAccuracy=50 は浮動小数まで完全不変）。
        throwTime += ThrowScatterModel.CenteredExpectedRecoverySeconds(
            ThrowScatterModel.SigmaCmForAccuracy(hasRelay ? s.RelayThrowAccuracy : s.ThrowerThrowAccuracy), receiverCatching: 50,
            c.ThrowScatterLateralSecPerCm, c.ThrowScatterHighSecPerCm, c.ThrowScatterShortHopSecPerCm,
            c.ThrowScatterCatchingReliefSlope, c.ThrowScatterCatchingReliefMinFactor);

        // 握り替え秒: null なら OutfieldTransferSeconds（既存経路とビット一致）。
        var transferSeconds = transferSecondsOverride ?? c.OutfieldTransferSeconds;
        // 加算の順序は元の式のまま（左結合）＝浮動小数の結果までビット一致で保つ（帯不変）。
        var release = s.BallFieldedAtSeconds + transferSeconds * transferFactor;
        var cutoff = hasRelay
            ? new Vector3D(
                targetPoint.X + (s.BallFieldedPoint.X - targetPoint.X) * c.CutoffFractionFromHome,
                0,
                targetPoint.Z + (s.BallFieldedPoint.Z - targetPoint.Z) * c.CutoffFractionFromHome)
            : targetPoint;
        return new ThrowPath(hasRelay, cutoff, release, release + throwTime);
    }

    /// <summary>目標塁へ送球が到達する所要時間[s]（外野処理＋中継/直接＋タッチ, 接触基準）。
    /// <paramref name="transferSecondsOverride"/> は握り替え秒の差し替え（Issue #318, null で恒等）。</summary>
    public static double DefenseTimeSeconds(HomePlaySituation s, Vector3D targetPoint, double tagSeconds, BaserunningCoefficients c,
        double? transferSecondsOverride = null)
        => ResolveThrowPath(s, targetPoint, c, transferSecondsOverride).ArriveAtSeconds + tagSeconds;

    /// <summary>本塁への送球所要時間[s]（後方互換: 送球先=原点・タッチ=HomeTagSeconds）。</summary>
    public static double DefenseTimeSeconds(HomePlaySituation s, BaserunningCoefficients c)
        => DefenseTimeSeconds(s, new Vector3D(0, 0, 0), c.HomeTagSeconds, c);

    /// <summary>
    /// 到達判定のmargin[s]（守備所要−走者所要＋バイアス。判定オーバーレイ, Issue #59）。
    /// 0=判定境界、正=セーフ（到達）寄り、負=アウト（憤死）寄り。塁は <paramref name="p"/> で指定。
    /// <paramref name="transferSecondsOverride"/> は守備の握り替え秒の差し替え（Issue #318, null で恒等）。
    /// </summary>
    public static double Margin(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        in BasePlayParams p, double extraStartDelaySeconds = 0.0, double? transferSecondsOverride = null)
    {
        var (transfer, bias) = HoldAndBias(s, p, transferSecondsOverride);
        return DefenseTimeSeconds(s, p.TargetPoint, ExpectedTagSeconds(s, p, c), c, transfer)
               - RunnerTimeSeconds(runner, fromBase, p.TargetBase, field, c, extraStartDelaySeconds) + bias;
    }

    /// <summary>本塁 margin[s]（後方互換: HomeParams 固定）。</summary>
    public static double Margin(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        double extraStartDelaySeconds = 0.0)
        => Margin(runner, fromBase, s, field, c, HomeParams(c), extraStartDelaySeconds);

    /// <summary>到達成功確率（走塁と同式の logistic）。塁は <paramref name="p"/> で指定。
    /// <paramref name="transferSecondsOverride"/> は守備の握り替え秒の差し替え（Issue #318, null で恒等）。</summary>
    public static double SuccessProbability(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        in BasePlayParams p, double extraStartDelaySeconds = 0.0, double? transferSecondsOverride = null)
    {
        var margin = Margin(runner, fromBase, s, field, c, p, extraStartDelaySeconds, transferSecondsOverride);
        return MathUtil.Clamp(MathUtil.Logistic(margin / p.MarginScale), 0.01, 0.99);
    }

    /// <summary>本塁生還成功確率（後方互換: HomeParams 固定）。</summary>
    public static double SuccessProbability(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        double extraStartDelaySeconds = 0.0)
        => SuccessProbability(runner, fromBase, s, field, c, HomeParams(c), extraStartDelaySeconds);

    /// <summary>
    /// 勝負1回の判定と、その判定に合う走者の秒（issue #801）。
    /// </summary>
    /// <param name="Safe">走者が勝ったか（到達）。</param>
    /// <param name="RunnerDelaySeconds">
    /// アウトのとき、走者が引き受けた出遅れ[s]（スタートの遅れ・三塁を回るときのもたつき）。
    /// 走者の時計どおりだと送球より先に着いてしまう場面でだけ正になる。運はまず守備の持ち替え（中継・握り替え）を
    /// 素早く済ませた秒（<see cref="QuickHandlingSeconds"/>）で引き受け、それを超える分だけを走者の出遅れにする
    /// （盗塁の <c>StealResolver</c> と同じ振り分け）。絵は <see cref="RunnerMove.ExtraStartDelaySeconds"/> に足して描く
    /// ＝「送球が届く前にアウト」が構造的に起きない。セーフ・送球が先に着く場面では0。
    /// </param>
    /// <param name="Scatter">この勝負の送球が実際に逸れた量（issue #859）。判定の遅れ・悪送球の判定に使った値そのもので、
    /// 絵は受け手をこの値へ寄せて描く。勝負を抽選しない経路では null。</param>
    /// <param name="WildTestScatter">悪送球かどうかを見る逸れ。本塁のタッチは横のずれが距離で伸びる（issue #3550）ので、伸ばす前の値を別に持つ
    /// ＝悪送球の割合は変わらない。null なら <paramref name="Scatter"/> と同じ。</param>
    public readonly record struct RaceVerdict(
        bool Safe, double RunnerDelaySeconds, ThrowScatterModel.Scatter? Scatter = null, ThrowScatterModel.Scatter? WildTestScatter = null)
    {
        /// <summary>悪送球かどうかを見る逸れ。</summary>
        public ThrowScatterModel.Scatter? ForWildTest => WildTestScatter ?? Scatter;
    }

    /// <summary>本塁へ最後に投げた距離[m]（中継なら中継の野手から）。</summary>
    private static double FinalThrowDistanceM(HomePlaySituation s, in BasePlayParams p, BaserunningCoefficients c)
    {
        var dx = s.BallFieldedPoint.X - p.TargetPoint.X;
        var dz = s.BallFieldedPoint.Z - p.TargetPoint.Z;
        var dist = Math.Sqrt(dx * dx + dz * dz);
        return NeedsRelay(dist, s.OutfielderThrowSpeedMps, c) ? dist * c.CutoffFractionFromHome : dist;
    }

    /// <summary>本塁のタッチの勝負で読む、タッチの秒の期待値（送球のずれは距離・送球精度で変わる・issue #3550）。</summary>
    public static double ExpectedHomeTagSeconds(HomePlaySituation s, BaserunningCoefficients c)
        => ExpectedTagSeconds(s, HomeParams(c), c);

    /// <summary>この勝負のタッチの秒の期待値。</summary>
    private static double ExpectedTagSeconds(HomePlaySituation s, in BasePlayParams p, BaserunningCoefficients c)
        => p.TagByCatchSpot
            ? HomeTagModel.ExpectedTagSeconds(s.BallFieldedPoint, FinalThrowDistanceM(s, p, c), FinalThrowAccuracy(s, p.TargetPoint, c), c)
            : p.TagSeconds;

    /// <summary>
    /// 本塁のタッチの送球1本（issue #3550）: 横のずれを距離に応じて引き、捕った位置からタッチし終えるまでの秒を返す。
    /// 乱数は <see cref="SampleThrowScatter"/> と同じ2つ。
    /// </summary>
    private static (ThrowScatterModel.Scatter Scatter, double TagSeconds, ThrowScatterModel.Scatter WildTest) SampleHomeThrow(
        HomePlaySituation s, in BasePlayParams p, BaserunningCoefficients c, IRandomSource rng)
    {
        var accuracy = FinalThrowAccuracy(s, p.TargetPoint, c);
        var sigmaCm = ThrowScatterModel.SigmaCmForAccuracy(accuracy);
        var raw = ThrowScatterModel.Sample(sigmaCm, rng);
        var lateralM = raw.LateralCm / sigmaCm * HomeTagModel.LateralSigmaM(accuracy, FinalThrowDistanceM(s, p, c), c);
        return (new ThrowScatterModel.Scatter(lateralM * 100.0, raw.VerticalCm),
            HomeTagModel.TagSeconds(s.BallFieldedPoint, lateralM, raw.VerticalCm, c), raw);
    }

    /// <summary>
    /// 送球1本の逸れを引き、判定へ足す秒（ゼロ平均のゆらぎ）を返す（issue #859）。送球精度ごとの期待遅れは
    /// <see cref="ResolveThrowPath"/> が既に足しているので、ここではその本の実際の遅れと期待値との差だけを返す
    /// ＝送り判断（期待値で読む）と勝負の平均が一致する（盗塁送球 <c>StealResolver.ResolveVerdict</c> と同じ作法）。
    /// 受け手は <see cref="ResolveThrowPath"/> と同じく Catching=50 固定。乱数は正規2つ（横・縦）。
    /// </summary>
    public static (ThrowScatterModel.Scatter Scatter, double NoiseSeconds) SampleThrowScatter(
        int throwAccuracy, BaserunningCoefficients c, IRandomSource rng)
    {
        var sigmaCm = ThrowScatterModel.SigmaCmForAccuracy(throwAccuracy);
        var scatter = ThrowScatterModel.Sample(sigmaCm, rng);
        var noise = ThrowScatterModel.RecoverySeconds(scatter, receiverCatching: 50,
                        c.ThrowScatterLateralSecPerCm, c.ThrowScatterHighSecPerCm, c.ThrowScatterShortHopSecPerCm,
                        c.ThrowScatterCatchingReliefSlope, c.ThrowScatterCatchingReliefMinFactor)
                    - ThrowScatterModel.ExpectedRecoverySeconds(sigmaCm, receiverCatching: 50,
                        c.ThrowScatterLateralSecPerCm, c.ThrowScatterHighSecPerCm, c.ThrowScatterShortHopSecPerCm,
                        c.ThrowScatterCatchingReliefSlope, c.ThrowScatterCatchingReliefMinFactor);
        return (scatter, noise);
    }

    /// <summary>
    /// 勝負の抽選（乱数1つ）。確率は margin の logistic そのもの＝<b>1%/99% でクランプしない</b>（issue #801）。
    ///
    /// <para><see cref="SuccessProbability"/> のクランプは送り判断・采配AIの<b>読み</b>のためのもので、
    /// 勝負の抽選にまで掛けると「走者が数秒早く着く場面でも1%でアウト」になり、そのアウトを表す秒がどこにも
    /// 無かった（安打での本塁憤死の約6%が「送球が届く4秒前にアウト」の絵になっていた）。外せば、アウトが出るのは
    /// 運の秒で説明できる場面だけになる: アウト ⇔ margin＋ゆらぎ＜0 で、margin＝守備−走者＋バイアス。
    /// 走者が守備より先に着く（守備−走者＞0）のにアウトなら、ゆらぎはその差＋バイアス以上に走者へ不利に出ている
    /// ＝<paramref name="defenseMinusRunner"/> ぶんを守備の素早さ（<paramref name="quickSeconds"/>）と走者の出遅れで
    /// 引き受ければ、絵はアウトの秒を説明できる。バイアスが正の勝負（本塁・三塁・タッチアップ）では、その出遅れは
    /// 引いたゆらぎの内側に収まる。<b>バイアスが負の勝負</b>（ゴロの進塁打・捕球ミス後の二塁→三塁＝#903 の
    /// <see cref="BaserunningCoefficients.AdvanceSuccessBias"/> −0.12、二塁タッチの
    /// <see cref="BaserunningCoefficients.SecondTagSuccessBias"/> −0.12。いずれも #1139）では、<paramref name="quickSeconds"/> が
    /// 0（中継も握り替えの差し替えも無い直接送球）のとき出遅れが運として引いた幅を最大 0.12 秒超えうる
    /// （走者が送球より先に着いてアウトの絵にしない不変条件は、出遅れが差をそのまま引き受けるので守られる）。
    /// 乱数の消費は従来の <see cref="MathUtil.Chance"/> と同じ1回（<see cref="ResolveRace"/> 全体では、
    /// 抽選の前に送球の逸れの正規乱数2つ＝<see cref="SampleThrowScatter"/> を引く）。</para>
    /// </summary>
    private static RaceVerdict DrawRace(
        double margin, double marginScale, double defenseMinusRunner, double quickSeconds, IRandomSource rng,
        ThrowScatterModel.Scatter? scatter = null)
    {
        var safe = MathUtil.Chance(MathUtil.Logistic(margin / marginScale), rng);
        return new RaceVerdict(safe, safe ? 0.0 : Math.Max(0.0, defenseMinusRunner - quickSeconds), scatter);
    }

    /// <summary>
    /// 守備が運の良い側に振れたとき縮められる持ち替えの秒[s]（issue #801）。中継の持ち替え（中継ありのとき）と、
    /// 握り替えの差し替え（<paramref name="transferSecondsOverride"/>＝一塁からの転送）の合計。絵の側も同じ秒を
    /// 「間ゼロで投げ切った最速」まで詰められる（<c>TimelineBuilder.GuardAgainstVerdict</c>）ので、
    /// 走者の出遅れはこれを超えた分だけでよい。乱数不使用の純計算。
    /// </summary>
    public static double QuickHandlingSeconds(
        HomePlaySituation s, Vector3D targetPoint, BaserunningCoefficients c, double? transferSecondsOverride = null)
    {
        var path = ResolveThrowPath(s, targetPoint, c, transferSecondsOverride);
        var transferFactor = new Players.FielderAttributes { Fielding = s.OutfielderFielding }
            .TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);
        var relayHold = path.HasRelay ? c.RelayTransferSeconds * transferFactor : 0.0;
        var transfer = transferSecondsOverride is { } t ? t * transferFactor : 0.0;
        return relayHold + transfer;
    }

    /// <summary>到達レースを1回解く（判定＋アウト時の走者の出遅れ秒, issue #801）。塁は <paramref name="p"/> で指定。
    /// <paramref name="transferSecondsOverride"/> は守備の握り替え秒の差し替え（Issue #318, null で恒等）。</summary>
    public static RaceVerdict ResolveRace(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        in BasePlayParams p, IRandomSource rng, double extraStartDelaySeconds = 0.0, double? transferSecondsOverride = null)
    {
        if (p.TagByCatchSpot)
        {
            // 本塁のタッチ（issue #3550）: 捕った位置からタッチし終えるまでの、その本の秒で勝負する。絵も同じ秒＝出遅れもこの秒で測る。
            var (homeScatter, tagSeconds, wildTest) = SampleHomeThrow(s, p, c, rng);
            var (hold, homeBias) = HoldAndBias(s, p, transferSecondsOverride);
            var gap = DefenseTimeSeconds(s, p.TargetPoint, tagSeconds, c, hold)
                - RunnerTimeSeconds(runner, fromBase, p.TargetBase, field, c, extraStartDelaySeconds);
            return DrawRace(gap + homeBias, p.MarginScale, gap, QuickHandlingSeconds(s, p.TargetPoint, c, transferSecondsOverride), rng, homeScatter)
                with { WildTestScatter = wildTest };
        }
        // 送球1本の逸れ（issue #859）: その本の実際の遅れと期待値の差を守備側へ足す（ゼロ平均）。塁へ投げた野手の精度で引く
        // （中継なら中継に入った野手・issue #2360）。
        var (scatter, noise) = SampleThrowScatter(FinalThrowAccuracy(s, p.TargetPoint, c), c, rng);
        // Margin と同じ式・同じ加算順（守備−走者＋バイアス）に、逸れのゆらぎを足す。
        var (transfer, bias) = HoldAndBias(s, p, transferSecondsOverride);
        var defenseMinusRunner = DefenseTimeSeconds(s, p.TargetPoint, p.TagSeconds, c, transfer)
            - RunnerTimeSeconds(runner, fromBase, p.TargetBase, field, c, extraStartDelaySeconds);
        // 走者の出遅れ（絵）は、絵の送球の秒（期待値）より速く刺したことにならないよう、ゆらぎの遅い側だけで測る。
        // 縮められる持ち替え（QuickHandlingSeconds）は従来どおり差し替えの秒だけ＝外野の持ち替えは数えない（#1870）。
        return DrawRace(defenseMinusRunner + noise + bias, p.MarginScale, defenseMinusRunner + Math.Max(0.0, noise),
            QuickHandlingSeconds(s, p.TargetPoint, c, transferSecondsOverride), rng, scatter);
    }

    /// <summary>到達レースを解決（Safe=到達 or false=憤死）。塁は <paramref name="p"/> で指定。</summary>
    public static bool ResolveSafe(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        in BasePlayParams p, IRandomSource rng, double extraStartDelaySeconds = 0.0)
        => ResolveRace(runner, fromBase, s, field, c, p, rng, extraStartDelaySeconds).Safe;

    /// <summary>本塁クロスプレーを解決（生還 or 憤死）。extraStartDelaySeconds=走者の追加スタート遅延（G1）。</summary>
    public static HomePlayResult Resolve(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        IRandomSource rng, double extraStartDelaySeconds = 0.0)
        => ResolveSafe(runner, fromBase, s, field, c, HomeParams(c), rng, extraStartDelaySeconds)
            ? HomePlayResult.Safe
            : HomePlayResult.OutAtHome;

    // === 本塁への悪送球（2026-08-30, design-14 P1-6b型の二値ロールをバックホームへ拡張）===
    // 「外野からのバックホームが毎回ドンピシャで届く」違和感の是正。内野ゴロ→一塁の送球エラー
    // （FieldingResolver.MaybeInfieldError, ThrowErrorBaseProb）と同じ形＝守備が間に合う（憤死になる）
    // 場面でだけ追加の1ロールを引き、送球者の ThrowAccuracy が低いほど悪送球になりやすい。

    /// <summary>本塁クロスプレーの結果（悪送球を区別する拡張）。<see cref="SafeOnWildThrow"/> は
    /// 「守備が間に合ったはずが悪送球で生還した」＝呼び出し側で悪送球の連鎖（全走者+1進塁）を
    /// トリガーする合図。<see cref="Safe"/>（走者が普通に勝った）とは区別する。</summary>
    public enum HomeThrowOutcome { Safe, OutAtHome, SafeOnWildThrow }

    /// <summary>本塁への送球が逸れるか（送球者の ThrowAccuracy から確率を出し、2次元の逸れをサンプルして
    /// 閾値と比べる＝issue #858で逸れの閾値へ統合。確率係数は不変（下の式）なので、確率カーブ自体は従来の
    /// 二値ロールと完全に同じ＝rng消費が1→2系統に増える以外は帯への影響なし。決定論baseline再生成が必要）。
    /// Ac=50 で <see cref="BaserunningCoefficients.RelayThrowErrorBaseProb"/> と恒等。
    /// <see cref="BaserunningCoefficients.RelayThrowErrorBaseProb"/>≤0 なら常にfalse（rng非消費＝旧経路と完全一致）。</summary>
    public static bool IsWildThrow(int throwAccuracy, BaserunningCoefficients c, IRandomSource rng)
        => c.RelayThrowErrorBaseProb > 0.0
           && IsWildThrow(throwAccuracy, c, ThrowScatterModel.Sample(ThrowScatterModel.SigmaCmForAccuracy(throwAccuracy), rng));

    /// <summary>引き済みの逸れ（勝負に使った同じ1本, issue #859）が悪送球か。乱数を消費しない。</summary>
    public static bool IsWildThrow(int throwAccuracy, BaserunningCoefficients c, ThrowScatterModel.Scatter scatter)
        => IsWildThrow(throwAccuracy, c.RelayThrowErrorBaseProb, c.WildThrowAccuracySlope, scatter);

    /// <summary>
    /// 送球の種類ごとの基準確率で、引き済みの逸れが悪送球かを決める（issue #2327・判断事項②B）。
    /// 基準確率は送球精度50のときの値、精度1あたり <paramref name="accuracySlope"/> だけ下がる。≤0 なら常に false。
    /// </summary>
    public static bool IsWildThrow(int throwAccuracy, double baseProb, double accuracySlope, ThrowScatterModel.Scatter scatter)
    {
        if (baseProb <= 0.0) return false;
        var prob = MathUtil.Clamp(baseProb - (throwAccuracy - 50) * accuracySlope, 0.0, 1.0);
        var sigmaCm = ThrowScatterModel.SigmaCmForAccuracy(throwAccuracy);
        var thresholdCm = ThrowScatterModel.WildThresholdCmForProbability(sigmaCm, prob);
        return ThrowScatterModel.IsWild(scatter, thresholdCm);
    }

    /// <summary>送球逸れの回収レース（design-12 §3.8）: 逸れ幅をサンプルし、拾い直しロス[s]を返す。
    /// 回収役は「受け手自身」（起点=塁、逸れ幅ぶんだけ動く。返球不要）と「バックアップ」
    /// （<see cref="ThrowRecovery.BackupRole"/>の定位置から着弾点まで走り、塁へ返球する）の近い方。
    /// バックアップの走力・肩は個別Player情報が届いていないため<see cref="BaserunningCoefficients.RecoverySprintSpeedMps"/>
    /// と<see cref="BaserunningCoefficients.RelayThrowSpeedMps"/>（リーグ平均内野肩）の定数で近似する。</summary>
    private static double SampleRecoveryPenaltySeconds(
        HomePlaySituation s, Vector3D targetPoint, int targetBase, BaserunningCoefficients c, IRandomSource rng)
    {
        var scatterM = Math.Abs(rng.NextGaussian(0.0, c.WildThrowScatterSigmaM));
        var landing = ThrowRecovery.LandingPoint(s.BallFieldedPoint, targetPoint, scatterM);
        var (backupX, backupZ) = FieldGeometry.StandardPosition(ThrowRecovery.BackupRole(targetBase));
        return ThrowRecovery.RecoveryPenaltySeconds(
            scatterM, landing, new Vector3D(backupX, 0, backupZ),
            c.RecoverySprintSpeedMps, c.RecoverySprintSpeedMps, c.RelayThrowSpeedMps, c.RecoveryReactionSeconds);
    }

    /// <summary>本塁クロスプレーを解決し、悪送球による生還を区別する。塁は <paramref name="p"/> で指定。
    /// 走者が勝てば <see cref="ResolveSafe"/> と同じ1ロールで確定（悪送球ロールは引かない＝乱数消費順不変）。
    /// 守備が勝つ場面だけ追加で <see cref="IsWildThrow"/> を引く。悪送球が確定すると、逸れ幅→回収ロス
    /// （design-12 §3.8）を守備所要時間へ加算してもう一度同じMargin/logisticを評価する＝拾い直しが
    /// 間に合えば従来どおりアウトのまま（「毎回逸れたら即セーフ」にはしない）。</summary>
    public static HomeThrowOutcome ResolveWithWildThrow(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        in BasePlayParams p, IRandomSource rng, double extraStartDelaySeconds = 0.0)
        => ResolveWithWildThrowVerdict(runner, fromBase, s, field, c, p, rng, extraStartDelaySeconds).Outcome;

    /// <summary><see cref="ResolveWithWildThrow(Player,int,HomePlaySituation,FieldGeometry,BaserunningCoefficients,in BasePlayParams,IRandomSource,double)"/>
    /// に、アウトのときの走者の出遅れ秒（<see cref="RaceVerdict.RunnerDelaySeconds"/>, issue #801）を添えて返す。</summary>
    public static (HomeThrowOutcome Outcome, double RunnerDelaySeconds, ThrowScatterModel.Scatter? Scatter) ResolveWithWildThrowVerdict(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        in BasePlayParams p, IRandomSource rng, double extraStartDelaySeconds = 0.0)
    {
        var race = ResolveRace(runner, fromBase, s, field, c, p, rng, extraStartDelaySeconds);
        if (race.Safe)
        {
            // 走者が勝った勝負でも逸れる（issue #2327・既定0＝撮影用）。勝負に使った同じ逸れで決める（乱数を足さない）。
            if (c.WildThrowOnSafeHomeRaceProb > 0.0 && race.ForWildTest is { } safeScatter
                && IsWildThrow(FinalThrowAccuracy(s, p.TargetPoint, c), c.WildThrowOnSafeHomeRaceProb, c.WildThrowAccuracySlope, safeScatter))
                return (HomeThrowOutcome.SafeOnWildThrow, 0.0, race.ForWildTest);
            return (HomeThrowOutcome.Safe, 0.0, race.Scatter);
        }
        return ResolveWildThrowAfter(race, s, p, c, rng, Margin(runner, fromBase, s, field, c, p, extraStartDelaySeconds));
    }

    /// <summary>
    /// 1回目の勝負で守備が勝った後（<paramref name="race"/>.Safe=false）の悪送球ロール（本塁・タッチアップ共通）。
    /// <paramref name="margin"/> は1回目と同じ margin（乱数を引かない純計算）。悪送球なら回収ロスを守備へ足して
    /// もう一度同じ margin/logistic を評価する。2回目の抽選もクランプしない（<see cref="DrawRace"/> と同じ理由）。
    /// 悪送球でもアウトのままなら、絵は普通の送球アウト＝走者の出遅れは1回目の秒をそのまま使う。
    /// </summary>
    private static (HomeThrowOutcome Outcome, double RunnerDelaySeconds, ThrowScatterModel.Scatter? Scatter) ResolveWildThrowAfter(
        RaceVerdict race, HomePlaySituation s, in BasePlayParams p, BaserunningCoefficients c, IRandomSource rng,
        double margin)
    {
        // 悪送球かどうかは、勝負に使った同じ1本の逸れで決める（issue #859: 送球は1本＝逸れも1つ）。
        var accuracy = FinalThrowAccuracy(s, p.TargetPoint, c);
        var wild = race.ForWildTest is { } sc ? IsWildThrow(accuracy, c, sc) : IsWildThrow(accuracy, c, rng);
        if (!wild) return (HomeThrowOutcome.OutAtHome, race.RunnerDelaySeconds, race.Scatter);

        var recovery = SampleRecoveryPenaltySeconds(s, p.TargetPoint, p.TargetBase, c, rng);
        var penalizedMargin = margin + recovery;
        var stillSafe = MathUtil.Chance(MathUtil.Logistic(penalizedMargin / p.MarginScale), rng);
        return stillSafe
            ? (HomeThrowOutcome.SafeOnWildThrow, 0.0, race.ForWildTest)
            : (HomeThrowOutcome.OutAtHome, race.RunnerDelaySeconds, race.Scatter);
    }

    /// <summary>本塁クロスプレーを解決（後方互換: HomeParams 固定）。悪送球を区別する<see cref="ResolveWithWildThrow(Player,int,HomePlaySituation,FieldGeometry,BaserunningCoefficients,in BasePlayParams,IRandomSource,double)"/>の便宜オーバーロード。</summary>
    public static HomeThrowOutcome ResolveWithWildThrow(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        IRandomSource rng, double extraStartDelaySeconds = 0.0)
        => ResolveWithWildThrow(runner, fromBase, s, field, c, HomeParams(c), rng, extraStartDelaySeconds);

    // === 本塁でのダブルタッチアウト（issue #984, OPEN-QUESTIONS Q27選択肢2）===
    // 1人目を本塁で刺した直後、同じボールを持った捕手がそのまま2人目にもタッチできるかを物理層（到達時刻）
    // で解く。新しい送球は引かない（同じ球）＝守備所要は「1人目のタッチ完了時刻＋タッチの切り替え秒
    // (HomeDoubleTagSeconds)」だけ。走者所要は通常の本塁到達レースと同じ（二次リード・反応遅延込み）。
    // 1プレー1送球(outThrowUsed)の例外は本塁の2人目だけ＝他塁(三塁等)で送球を使った後続は従来どおり
    // 無条件生還のまま（<see cref="BaserunningModel"/> 側で分岐）。

    /// <summary>
    /// 本塁2人目タッチのmargin[s]（守備所要−走者所要＋バイアス）。<paramref name="firstTagCompleteAtSeconds"/>は
    /// 1人目のタッチが完了した時刻（接触基準・<see cref="DefenseTimeSeconds(HomePlaySituation,BaserunningCoefficients)"/>と同じ秒軸）。
    /// </summary>
    public static double DoubleTagMargin(
        Player runner, int fromBase, double firstTagCompleteAtSeconds, FieldGeometry field, BaserunningCoefficients c,
        double extraStartDelaySeconds = 0.0)
        => firstTagCompleteAtSeconds + c.HomeDoubleTagSeconds
           - RunnerTimeSeconds(runner, fromBase, 4, field, c, extraStartDelaySeconds) + c.HomeDoubleTagSuccessBias;

    /// <summary>
    /// 本塁2人目タッチの勝負を1回解く（判定＋アウト時の走者の出遅れ秒, issue #801と同じ流儀）。
    /// 送球を新たに引かない（同じ球）ため <see cref="RaceVerdict.Scatter"/> は常に null。
    /// </summary>
    public static RaceVerdict ResolveDoubleTagAtHome(
        Player runner, int fromBase, double firstTagCompleteAtSeconds, FieldGeometry field, BaserunningCoefficients c,
        IRandomSource rng, double extraStartDelaySeconds = 0.0)
    {
        var defenseMinusRunner = firstTagCompleteAtSeconds + c.HomeDoubleTagSeconds
            - RunnerTimeSeconds(runner, fromBase, 4, field, c, extraStartDelaySeconds);
        return DrawRace(defenseMinusRunner + c.HomeDoubleTagSuccessBias, c.HomeMarginScale, defenseMinusRunner, 0.0, rng);
    }

    // === 犠飛のタッチアップ（Issue #90, 設計書12 §3.5）===
    // タッグアップは本塁クロスプレー（安打・ゴロの本塁レース）と1点だけ違う: 走者の時計の起点が
    // 「打球の到達」ではなく「捕球の瞬間」＝離塁は捕球後。守備も同じ捕球時刻から送球する（DefenseTimeSeconds
    // は BallFieldedAtSeconds を含む）ため、共通起点は捕球時刻になり互いに相殺する。残る勝負は
    // 「塁間を全部走る時間（二次リードなし）」対「捕球地点→塁の送球時間」だけ＝打球の深さ・方向と外野の肩が効く。

    /// <summary>犠飛のタッチアップ用レース係数束（本塁へ還す想定）。送球先=本塁・タッチ=HomeTagSeconds、
    /// バイアス/幅はタッチアップ固有（<see cref="BaserunningCoefficients.TagUpSuccessBias"/> /
    /// <see cref="BaserunningCoefficients.TagUpMarginScale"/>）。外野で捕ったフライは本塁レースと同じ持ち替え
    /// （<see cref="BaserunningCoefficients.HomeThrowHoldSeconds"/>）と外野用の校正項
    /// （<see cref="BaserunningCoefficients.TagUpOutfieldSuccessBias"/>）を使う（issue #2225 案A'）。</summary>
    public static BasePlayParams TagUpHomeParams(BaserunningCoefficients c)
        => new(4, new Vector3D(0, 0, 0), c.HomeTagSeconds, c.TagUpSuccessBias, c.TagUpMarginScale,
            c.HomeThrowHoldSeconds, c.TagUpOutfieldSuccessBias, TagByCatchSpot: true);

    /// <summary>タッチアップ（二塁→三塁）のレース係数束（design-14 P3-11）。送球先=三塁・タッチは三塁レースと
    /// 同軸（<see cref="BaserunningCoefficients.ThirdTagSeconds"/>）、幅はタッチアップ共通、バイアスだけ塁固有。</summary>
    public static BasePlayParams TagUpThirdParams(FieldGeometry field, BaserunningCoefficients c)
        => new(3, field.ThirdBase, c.ThirdTagSeconds, c.TagUpThirdSuccessBias, c.TagUpMarginScale);

    /// <summary>タッチアップ（一塁→二塁）のレース係数束（design-14 P3-11）。送球先=二塁・タッチは二塁と
    /// 同軸（<see cref="BaserunningCoefficients.SecondForceTagSeconds"/>＝ベースでのタッチ/捕球0.10）。</summary>
    public static BasePlayParams TagUpSecondParams(FieldGeometry field, BaserunningCoefficients c)
        => new(2, field.SecondBase, c.SecondForceTagSeconds, c.TagUpSecondSuccessBias, c.TagUpMarginScale);

    /// <summary>
    /// タッチアップ走者が目標塁へ到達する所要時間[s]（接触基準）。離塁は捕球後なので起点は捕球時刻
    /// （<paramref name="s"/>.BallFieldedAtSeconds）。二次リードは取れない（捕球時にベースへ触れている）ため
    /// 塁間は全距離を走る。
    /// </summary>
    public static double TagUpRunnerTimeSeconds(
        Player runner, int fromBase, int toBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c)
        // 走る秒は走者の時計（RunnerClock）の1本だけ（issue #2198）。文脈はタッチアップ（二次リードなし・静止から）。
        => s.BallFieldedAtSeconds
           + RunnerClock.SegmentSeconds(runner, c.AbilityEffect, fromBase, toBase, TagUpContextOf(runner, c), field);

    /// <summary>タッチアップ到達の margin[s]（守備所要−走者所要＋バイアス）。塁は <paramref name="p"/> で指定。
    /// 外野の持ち替えと校正項は本塁レースと同じ決め方（<see cref="HoldAndBias"/>・issue #2225 案A'）。</summary>
    public static double TagUpMargin(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c, in BasePlayParams p)
    {
        var (transfer, bias) = HoldAndBias(s, p, null);
        return DefenseTimeSeconds(s, p.TargetPoint, ExpectedTagSeconds(s, p, c), c, transfer)
               - TagUpRunnerTimeSeconds(runner, fromBase, p.TargetBase, s, field, c) + bias;
    }

    /// <summary>タッチアップ生還成功確率（走塁と同式の logistic）。塁は <paramref name="p"/> で指定。</summary>
    public static double TagUpSuccessProbability(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c, in BasePlayParams p)
        => MathUtil.Clamp(MathUtil.Logistic(TagUpMargin(runner, fromBase, s, field, c, p) / p.MarginScale), 0.01, 0.99);

    /// <summary>タッチアップの到達レースを1回解く（判定＋アウト時の走者の出遅れ秒, issue #801）。
    /// 抽選はクランプしない（<see cref="DrawRace"/>）。塁は <paramref name="p"/> で指定。</summary>
    public static RaceVerdict TagUpResolveRace(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        in BasePlayParams p, IRandomSource rng)
    {
        if (p.TagByCatchSpot)
        {
            // 本塁のタッチ（issue #3550。ResolveRace と同じ）。
            var (homeScatter, tagSeconds, wildTest) = SampleHomeThrow(s, p, c, rng);
            var (hold, homeBias) = HoldAndBias(s, p, null);
            var gap = DefenseTimeSeconds(s, p.TargetPoint, tagSeconds, c, hold) - TagUpRunnerTimeSeconds(runner, fromBase, p.TargetBase, s, field, c);
            return DrawRace(gap + homeBias, p.MarginScale, gap, QuickHandlingSeconds(s, p.TargetPoint, c), rng, homeScatter)
                with { WildTestScatter = wildTest };
        }
        // 送球1本の逸れ（issue #859。ResolveRace と同じ）。
        var (scatter, noise) = SampleThrowScatter(FinalThrowAccuracy(s, p.TargetPoint, c), c, rng);
        // TagUpMargin と同じ式・同じ加算順に、逸れのゆらぎを足す（出遅れの扱いは ResolveRace と同じ）。
        var (transfer, bias) = HoldAndBias(s, p, null);
        var defenseMinusRunner = DefenseTimeSeconds(s, p.TargetPoint, p.TagSeconds, c, transfer)
            - TagUpRunnerTimeSeconds(runner, fromBase, p.TargetBase, s, field, c);
        return DrawRace(defenseMinusRunner + noise + bias, p.MarginScale, defenseMinusRunner + Math.Max(0.0, noise),
            QuickHandlingSeconds(s, p.TargetPoint, c), rng, scatter);
    }

    /// <summary>タッチアップの到達レースを解決（true=生還 / false=本塁憤死）。塁は <paramref name="p"/> で指定。</summary>
    public static bool TagUpResolveSafe(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        in BasePlayParams p, IRandomSource rng)
        => TagUpResolveRace(runner, fromBase, s, field, c, p, rng).Safe;

    /// <summary>タッチアップの到達レースを解決し、悪送球による生還を区別する（<see cref="ResolveWithWildThrow(Player,int,HomePlaySituation,FieldGeometry,BaserunningCoefficients,in BasePlayParams,IRandomSource,double)"/>のタッチアップ版）。</summary>
    public static HomeThrowOutcome TagUpResolveWithWildThrow(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        in BasePlayParams p, IRandomSource rng)
        => TagUpResolveWithWildThrowVerdict(runner, fromBase, s, field, c, p, rng).Outcome;

    /// <summary><see cref="TagUpResolveWithWildThrow"/> に、アウトのときの走者の出遅れ秒（issue #801）を添えて返す。</summary>
    public static (HomeThrowOutcome Outcome, double RunnerDelaySeconds, ThrowScatterModel.Scatter? Scatter) TagUpResolveWithWildThrowVerdict(
        Player runner, int fromBase, HomePlaySituation s, FieldGeometry field, BaserunningCoefficients c,
        in BasePlayParams p, IRandomSource rng)
    {
        var race = TagUpResolveRace(runner, fromBase, s, field, c, p, rng);
        if (race.Safe) return (HomeThrowOutcome.Safe, 0.0, race.Scatter);
        return ResolveWildThrowAfter(race, s, p, c, rng, TagUpMargin(runner, fromBase, s, field, c, p));
    }
}
