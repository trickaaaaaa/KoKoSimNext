using System;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Tactics;

/// <summary>
/// 采配まわりの係数（設計書09, YAML駆動）。判断閾値（StandardTacticsBrain）と
/// サイン・指示の効果量（試合エンジン側）の両方をここに集約する。
/// </summary>
public sealed record TacticsCoefficients
{
    // ブラウザ版（IL2CPP→Emscripten）は、record が自動で作る GetHashCode（全プロパティを1つの式でつなぐ）の
    // 括弧の入れ子が256段を超えるとコンパイルできない（プロパティ約85個が上限）。自分で書いて自動生成を止める。
    // 等しい値は同じ型＝同じハッシュになるので Equals との約束は守れる（係数を辞書のキーには使っていない）。
    // LargeRecordHashCodeTests が見張る。
    public override int GetHashCode() => GetType().GetHashCode();

    // ===== 攻撃サイン判断（StandardTacticsBrain） =====
    // 送りバントは1回から考える（issue #3435・オーナー決定 2026-12-29: 1校1試合に犠打 約1.0回。夏の県大会10県の実測で合わせた）。
    /// <summary>送りバント実行確率（無死）。タイブレークでは跳ね上がる（設計書09 §7）。</summary>
    public double SacBuntProb { get; init; } = 0.75;
    public double SacBuntTieBreakProb { get; init; } = 0.90;
    /// <summary>1死のとき、上の確率に掛ける倍率（1死からの送りバントはときどき。0＝しない）。</summary>
    public double SacBuntOneOutFactor { get; init; } = 0.12;
    /// <summary>
    /// 打線（いまの9人）の平均パワーを、表示能力でこれだけ超える打者には打たせる。その打線の中で比べる＝学校の強さによらず送る。
    /// 絶対値で決めていたときは、強豪校は全員が強打者・弱小校は全員がバント下手に当てはまり、どちらもほとんど送らなかった。
    /// </summary>
    public double SacBuntMaxAboveLineupMean { get; init; } = 8.0;
    /// <summary>ビハインド許容（−4点まで）とリード許容（+4点まで）。大差ではバントしない。</summary>
    public int SacBuntMaxBehind { get; init; } = 4;
    public int SacBuntMaxAhead { get; init; } = 4;

    /// <summary>1アウト三塁・相手の内野が前進のとき、采配AIがゴロゴーを出す確率（issue #3521・オーナー決定 2026-12-31）。</summary>
    public double ContactPlayProb { get; init; } = 0.50;

    public int SqueezeFromInning { get; init; } = 8;
    public double SqueezeProb { get; init; } = 0.28;
    /// <summary>相手の内野が前進（本塁で刺しにくる）のとき、スクイズの確率に掛ける倍率（設計書12 §5.2・issue #1491）。1.0＝読まない。</summary>
    public double SqueezeVsInfieldInFactor { get; init; } = 0.6;
    /// <summary>相手の内野が後退（ゴロでも還れる）のとき、スクイズの確率に掛ける倍率。打たせて還すほうへ寄る（設計書12 §5.2）。1.0＝読まない。</summary>
    public double SqueezeVsInfieldDeepFactor { get; init; } = 0.3;
    public int SqueezeMaxDiffAbs { get; init; } = 1;
    public int SqueezeMinBunt { get; init; } = 55;

    /// <summary>盗塁（二盗）: 無死の損益分岐の近似値。成功見込みがこの値以上のときだけ、確率的に仕掛ける。
    ///
    /// <para>issue steal-thresholds-unreachable（2026-08-27）: 旧値 0.72 は 2026-08-14 の
    /// steal_success_bias 物理層移設と design-21 の能力圧縮より前のレンジで校正されており、
    /// 実ロスター（<see cref="Nation.StrengthTeamFactory"/>、強度30〜90・全打順・全捕手の組み合わせ
    /// 11200件で実測）の到達可能上限は p99=60.7%・観測max=65.8% しかない＝0.72 は原理的に一度も通らない
    /// 死にコードだった。現行値 0.50 は概ね p70 相当（実測 p50=40.4%・p75=48.3%）＝「上位3割程度の
    /// 好機だけ仕掛ける」という元の設計意図をいまの解決式で実現する値。</para>
    ///
    /// <para>issue #838（2026-11-09）: 損益分岐（一般的なセイバーメトリクス近似≈0.70）に寄せた。比べる見込みは
    /// <see cref="Game.StealResolver.ExpectedSuccessProbability"/>（守備に読まれる確率込み）。読まれない場合だけの
    /// 見込みで比べると、盗塁のうまい走者ほど読まれて実成功が見込みを約7ポイント下回っていた。0.65 で走った盗塁の
    /// 実成功は 69〜72%（simulate-games tactics 2000試合×2シード）。得点期待値表（run expectancy）は持たず、
    /// アウト数別の固定オフセット（<see cref="StealMinSuccessOneOutOffset"/>/<see cref="StealMinSuccessTwoOutOffset"/>）で
    /// 近似する（表の自前構築はオーナー決定で対象外）。</para>
    ///
    /// <para>issue #1275（2026-11-26）: #838 の 0.65 では企図が1チーム0.25回/試合まで減り、オーナー目標（1チーム
    /// 1.0〜2.0回/試合）に届かなかった。0.65→0.52 へ再校正（tactics 2000試合×2シード: 1チーム約1.4回/試合・
    /// 成功率約64%）。0.55 で約1.05回・0.50 で約1.7回。</para>
    ///
    /// <para>issue #2169（2026-12-08 オーナー判断）: 0.52→0.65。見込みを実際の判定と揃えたら（一塁手のベース付き・送球の受け手・
    /// 読みの倍率）、0.52 では成功64%の盗塁を走り、弱肩の捕手のほうが失点が少ない逆向きが出た（捕手の肩20→80で相手の得点 −0.37）。
    /// 損益分岐寄りの 0.65 に戻し、回数は守備−走者の差 +0.13秒（<see cref="Game.BaserunningCoefficients.CatcherPopRiseSeconds"/> 0.19→0.32）で
    /// 取り戻した（2000試合 seed42: 1チーム1.48回/試合・成功率73%・捕手の肩の差 −0.06＝揺れの範囲）。ジャンプは一塁→二塁が速すぎたので、同じ秒を捕手の立ち上がり（CatcherPopRiseSeconds 0.19→0.32）へ移した。</para></summary>
    public double StealMinSuccess { get; init; } = 0.65;
    /// <summary>1アウトの損益分岐オフセット（<see cref="StealMinSuccess"/>への加算）。負＝閾値が下がり無死より
    /// 仕掛けやすい（1死は二塁へ進めれば外野フライなどでも還れて進塁の価値が無死よりやや高い、という
    /// 近似の目安 -0.03。issue #838）。</summary>
    public double StealMinSuccessOneOutOffset { get; init; } = -0.03;
    /// <summary>2アウトの損益分岐オフセット。正＝閾値が上がり仕掛けにくい（2死は進塁しても進塁打・
    /// 外野フライでは還れず進塁の価値が小さく、盗塁死はそのままイニング終了になる、という近似の目安
    /// +0.10。issue #838）。二盗は0/1アウトでしか判定しない
    /// （<see cref="StandardTacticsBrain"/>の<c>s.Outs &lt; 2</c>ガード）ため現状は到達しないが、
    /// 損益分岐カーブの形を保つため定義だけ持つ。</summary>
    public double StealMinSuccessTwoOutOffset { get; init; } = 0.10;
    /// <summary>崖の緩和（issue #838）: 旧来は閾値以上で一律 <see cref="StealProb"/>・未満で0という
    /// 二値だった。閾値未満はそのままゼロ（損をする盗塁を選ばない不変条件は維持）だが、閾値以上では
    /// 余裕（損益分岐からの差）をゼロ始点のロジスティック（<c>StandardTacticsBrain.AttemptSteal</c>の
    /// <c>2*logistic(kx)-1</c>）に通し、閾値ちょうどは0・余裕が大きいほど <see cref="StealProb"/> へ
    /// なだらかに近づける＝旧来の「閾値を跨いだ瞬間に満額」をなだらかな立ち上がりに変える。
    /// 既定40は「差0.025で約5割・差0.05で約76%・差0.10でほぼ満額」の立ち上がり。</summary>
    public double StealAttemptLogisticSteepness { get; init; } = 40.0;
    public double StealProb { get; init; } = 0.45;

    // ===== 三盗（issue #67, design-14 未決A）: 二塁のみ在塁でのみ判定。 =====
    // 一・三塁の重盗（DoubleStealThirdBreakProb）とは塁状況が排他（重盗は一塁+三塁）のため優先順位の
    // 競合はない。単独の本盗は採用しない（issue #788・2026-11-08 監督決定）。
    /// <summary>三盗: 読まれる確率込みの成功見込みがこの値以上で仕掛ける。
    ///
    /// <para>issue #949（2026-11-14）: 三盗を物理だけで決める形（二塁走者のリード
    /// <see cref="KokoSim.Engine.Match.Game.BaserunningCoefficients.StealThirdLeadM"/> 6.0m・判定だけに効く補正 −0.35 を撤去）にし、
    /// 成功見込みが「二盗の少し下」まで上がったので 0.045→0.45 に引き直した。旧値のままだと三盗の企図が
    /// mainの約10倍（10000試合 --tactics seed42: 379→3707・成功率47.8%）に膨らんだ。監督決定「mainの2〜3倍まで」
    /// に合わせ、0.45＝870回（2.3倍・成功率58.5%）を採った。閾値に敏感（0.40=1574回／0.50=437回／0.60=34回／0.70=0回）。
    /// 二盗（<see cref="StealMinSuccess"/> 0.65）より低いのは、読まれる確率込みの見込みが三盗では
    /// 0.6を超える場面が稀（快足×弱肩に限られる）なため＝0.65 にすると三盗が実質消える。</para>
    ///
    /// <para>旧経緯（issue steal-thresholds-unreachable 2026-08-27）: 補正 −0.35 があった頃は到達可能上限が
    /// p99=6.4% しか無く、0.30→0.045 に下げていた。</para></summary>
    public double StealThirdMinSuccess { get; init; } = 0.45;
    public double StealThirdProb { get; init; } = 0.25;
    /// <summary>三盗を考えるアウトカウント上限（0=無死のみ）と、大差では狙わない点差上限。</summary>
    public int StealThirdMaxOuts { get; init; } = 0;
    public int StealThirdMaxDiffAbs { get; init; } = 3;

    // ===== 一・二塁の重盗（issue #2430）: 二塁走者の三盗に一塁走者が続く。捕手は三塁へ投げる＝見込みは三盗と同じ式。 =====
    /// <summary>一・二塁の重盗: 先頭の走者（二塁走者）の三盗の見込みがこの値以上で仕掛ける。
    ///
    /// <para>校正（issue #2430・2026-12-20）: 三盗と同じ 0.45／確率 0.25 では両軍計1.09回/試合・成功率62%まで増え、得点も増えなかった
    /// （10000試合 --tactics seed42: 4.97→4.93）。損得が釣り合う成功率は、一般的な得点期待値で無死 約0.60・1アウト 約0.54＝0.60 に上げ、
    /// 確率で頻度の目安（両軍計 0.05回/試合以下）に収めた（2000試合 seed42 の試行: 0.55／0.25=815回・0.60／0.25=368回・0.60／0.05=85回）。</para></summary>
    public double DoubleStealMinSuccess { get; init; } = 0.60;
    public double DoubleStealProb { get; init; } = 0.04;
    /// <summary>重盗を考えるアウトカウント上限（1＝1アウトまで。併殺を避ける狙いがあるため三盗より広い）と、大差では狙わない点差上限。</summary>
    public int DoubleStealMaxOuts { get; init; } = 1;
    public int DoubleStealMaxDiffAbs { get; init; } = 3;

    // 単独の本盗は採用しない（issue #788・2026-11-08 監督決定）＝本盗の判断係数は持たない。

    public double HitAndRunProb { get; init; } = 0.07;
    public int HitAndRunMinContact { get; init; } = 55;
    public int HitAndRunMaxPower { get; init; } = 65;

    /// <summary>ギャンブル始動（設計書12 §5, G3b）: 盗塁の成功見込みがこの値未満（＝際どく通常始動では
    /// 心もとない）のとき、好ジャンプ・意表に賭ける。見込みが十分高い盗塁は通常始動で堅実に決める
    /// （＝ギャンブルの無防備リスクを負わない）。</summary>
    public double GambleStartMaxSuccess { get; init; } = 0.82;
    /// <summary>際どい盗塁でギャンブル始動に賭ける確率。</summary>
    public double GambleStartProb { get; init; } = 0.40;

    /// <summary>待て: 制球難投手（Control≦閾値）相手に確率で。</summary>
    public int TakeMaxControl { get; init; } = 40;
    public double TakeProb { get; init; } = 0.30;

    // ===== 本塁への送り判定（設計書12 §3/§4, F2）=====
    // 盗塁の StealMinSuccess と同型: 生還推定確率がこの閾値以上なら三塁コーチが還す。
    /// <summary>中立采配の送り閾値（生還見込みがこの値以上で還す）。Slice C校正: 0.50 で憤死を目標帯へ。</summary>
    public double SendHomeMinSuccess { get; init; } = 0.50;
    /// <summary>2アウトは大きく緩和（還すか自重かで失うものが少ない＝積極的に還す）。</summary>
    public double SendHomeTwoOutRelax { get; init; } = 0.30;
    /// <summary>
    /// 外野への安打（単打・長打）で走者を本塁へ還すかの、0アウト・中立采配の閾値（issue #2333・2026-12-13 オーナー決定）。
    /// 0アウトは後ろの打者が還せるので確実なときだけ送る。1アウトは <see cref="SendHomeOnHitOneOutMinSuccess"/>、
    /// 2アウトは <see cref="SendHomeOnHitTwoOutMinSuccess"/>（アウト数ごとに閾値そのものを置く＝引き算で合わせない・issue #2368）。内野ゴロの三塁走者・タッチアップは
    /// <see cref="SendHomeMinSuccess"/> のまま（この閾値を使わない）。
    /// 2026-12-31 オーナー決定「本塁のアウトを増やす」: 0.92／0.82／0.20 → 0.84／0.67／0.10。外野からの返球の校正項を 0.2秒引くと同じ場面の見込みが
    /// 下がるので、送る数が変わらないよう、見込みの式（幅 0.25秒）の上で同じ 0.2秒だけ緩めた値。
    /// </summary>
    public double SendHomeOnHitMinSuccess { get; init; } = 0.84;
    /// <summary>安打の本塁送りの1アウトの閾値（中立采配）。issue #2333（0アウトより少し積極的に）。
    /// issue #3677: 0.67→0.62（落ちるか分からない打球で走者が待つようになり、1アウトの生還が6割の目標を下回るため）。</summary>
    public double SendHomeOnHitOneOutMinSuccess { get; init; } = 0.62;
    /// <summary>安打の本塁送りの2アウトの閾値（中立采配）。issue #2333（従来の 2アウトの閾値 0.50−0.30 と同じ 0.20）。2026-12-31 に 0.10。</summary>
    public double SendHomeOnHitTwoOutMinSuccess { get; init; } = 0.10;
    /// <summary>aggression(0=超慎重, 0.5=中立, 1=超積極)で閾値を動かす幅。機動力校・攻めの監督で下がる。</summary>
    public double SendHomeAggressionSpan { get; init; } = 0.50;

    // ===== 三塁への送り判定（単打の一塁→三塁, Issue #89, 設計書12 §3.5）=====
    // 本塁と同型だが、三塁は失うものが小さく積極的に回す＝閾値は本塁より低め。
    /// <summary>中立采配で三塁へ回す閾値（到達見込みがこの値以上で回す）。</summary>
    public double SendThirdMinSuccess { get; init; } = 0.60;
    /// <summary>2アウトは緩和（三塁で止めても得点に直結しない＝積極的に回す）。</summary>
    public double SendThirdTwoOutRelax { get; init; } = 0.25;
    /// <summary>
    /// 単打で一塁走者が三塁を狙う線（中立采配・到達の見込み。issue #3680）。無理なら二塁で止まる。捕球ミスの間に三塁を狙う線
    /// （<see cref="SendThirdMinSuccess"/>）とは別。2アウトでもゆるめない＝二塁からでも単打で還れるので、三塁で刺される危険に見合わない。
    /// </summary>
    public double SendFirstToThirdMinSuccess { get; init; } = 0.75;
    /// <summary>aggression で閾値を動かす幅。</summary>
    public double SendThirdAggressionSpan { get; init; } = 0.45;

    // ===== ゴロ凡打の進塁打の送り判定（二塁→三塁, Issue #318, 設計書12 §3.5）=====
    // **アウト数を取らない**（2アウト緩和なし）。ゴロ凡打は currentOuts>=2 で ApplyInPlayOut が即 return する＝死にコード。
    /// <summary>中立采配で進塁（二塁→三塁）を狙う閾値（到達見込みがこの値以上で進塁を試みる）。
    /// issue #1418 で、走者の前（遊撃・三塁方向）のゴロは必ず自重・一塁手/二塁手のゴロは必ず進む（閾値を見ない）に
    /// なった。この閾値が効くのは残り（投手ゴロ・三盗始動の走者など）だけ。</summary>
    public double SendAdvanceMinSuccess { get; init; } = 0.35;
    /// <summary>aggression(0=超慎重, 0.5=中立, 1=超積極) で閾値を動かす幅。</summary>
    public double SendAdvanceAggressionSpan { get; init; } = 0.40;

    // ===== 犠飛以外のタッチアップの送り判定（一塁→二塁 / 二塁→三塁, design-14 P3-11）=====
    // 進塁打（ゴロ）と同じく**アウト数を取らない**（ApplyInPlayOut が 2アウトで即 return する）。
    // 閾値が他より高いのは、タッチアップの走者が**静止から出る**ぶん博打の分が悪く、実物の三塁コーチも
    // 「ほぼ確実な時だけ行かせる」ため。進塁打の 0.35 を流用すると送った試行の3〜4割が走塁死になり、
    // 走者を進めるどころか攻撃を削る（実測: 0.35 で走塁死28〜40%・得点が帯の下限割れ）。
    /// <summary>中立采配でタッチアップを行かせる閾値（到達見込みがこの値以上で走る）。</summary>
    public double SendTagUpMinSuccess { get; init; } = 0.85;
    /// <summary>aggression(0=超慎重, 0.5=中立, 1=超積極) で閾値を動かす幅。</summary>
    public double SendTagUpAggressionSpan { get; init; } = 0.20;

    // ===== 守備指示判断 =====
    /// <summary>送りバントが見込める場面でバントシフトを敷く確率。1.0＝必ず敷く（issue #2388・2026-12-19 オーナー決定）。</summary>
    public double BuntShiftProb { get; init; } = 1.0;
    public int InfieldInFromInning { get; init; } = 8;
    /// <summary>この点差以内で守っている（0=同点/負け含む）とき前進守備を考える。</summary>
    public int InfieldInMaxLead { get; init; } = 1;
    public int OutfieldDeepMinPower { get; init; } = 72;
    /// <summary>
    /// 外野後退の相対基準（issue #976 追補・オーナー決定 2026-11-15 ①）: 打者のパワーが <see cref="OutfieldDeepMinPower"/> 以上
    /// <b>かつ</b> その打線の平均（<see cref="TacticsSituation.OffenseLineupMeanPower"/>）＋これ 以上のときだけ外野を下げる。
    /// 強打者ぞろいの打線（各県の最強校＝打者の81%がパワー72以上）に全打席で後退していたのを、その打線の中で抜けた
    /// 強打者だけに絞る。平均的な打線（平均≈50）では 72 の絶対基準がそのまま効く。0以下＝相対基準なし（従来）。
    /// </summary>
    public double OutfieldDeepAboveLineupMean { get; init; } = 10.0;
    /// <summary>
    /// 外野前進の対象となる、非力な打者の上限（issue #1925）。<see cref="StandardTacticsBrain"/> の P()（表示Lv＋7）で比べる＝
    /// 13 は表示パワー6以下。打者のパワーがこれ以下なら外野を浅く守る（前に落ちる安打を減らす代わりに頭上を抜かれる長打のリスクを負う）。
    ///
    /// <para>実測（issue #1925・<c>AtBatResolver.ResolveDetailed</c> を直接呼び、同じ乱数の対で Normal/In を比較・各4万打席）:
    /// 打席の計算に入るパワー（効きを通した値）が 29〜31（表示1〜6）では前進で100打席あたり 0.6〜1.3 点の得。
    /// 33 以上（表示9以上）は損（三塁打が増える）。32 は境目。本値は得になる側の上端に置き、損になる側へ踏み込まない。
    /// 既存の後退の相対基準（<see cref="OutfieldDeepAboveLineupMean"/>）に対応する「打線平均との差」は、本閾値が
    /// 平均よりかなり下のため、打線全体がこれを満たすことは実質ない＝相対基準は設けない。
    /// </para>
    /// </summary>
    public int OutfieldInMaxPower { get; init; } = 13;
    public int ControlFirstMaxControl { get; init; } = 38;
    public int KeepLowMinPower { get; init; } = 75;
    /// <summary>ギア「飛ばせ」: 残りイニング数がこの値以下＋接戦＋得点圏。</summary>
    public int GearPushInningsLeft { get; init; } = 1;
    public int GearPushMaxDiffAbs { get; init; } = 1;
    /// <summary>ギア「流せ」: この点差以上リードで温存。</summary>
    public int GearCoastMinLead { get; init; } = 5;

    // ===== 敬遠（design-14 P1-3） =====
    /// <summary>一塁空き・得点圏でこの打者パワー以上なら敬遠を考え始める。</summary>
    public int IntentionalWalkMinPower { get; init; } = 70;
    /// <summary>敬遠を考え始めるイニング（終盤限定）。</summary>
    public int IntentionalWalkFromInning { get; init; } = 6;
    /// <summary>この点差以内（僅差）でのみ敬遠を考える。</summary>
    public int IntentionalWalkMaxDiffAbs { get; init; } = 3;
    /// <summary>好条件成立時に実際に敬遠へ踏み切る確率。issue #402で 0.0→0.6 に正値化＝実ゲームで敬遠が発火
    /// （YAML校正値と一致。0の間は rng.NextDouble() 自体を呼ばないガード付きで乱数消費順は不変だった）。</summary>
    public double IntentionalWalkProb { get; init; } = 0.6;

    // ===== 伝令判断（設計書09 §3） =====
    public int DefenseTimeoutMinPressure { get; init; } = 3;
    public int OffenseTimeoutMinPressure { get; init; } = 5;
    public int OffenseTimeoutMaxMental { get; init; } = 42;

    // ===== 選手交代判断（設計書09 §6, C-2。StandardTacticsBrain, 決定論） =====
    /// <summary>代打を考え始めるイニング／代打候補にする打者ミート上限／控えがこれだけミート上なら送る。</summary>
    public int PinchHitFromInning { get; init; } = 7;
    public int PinchHitContactCeiling { get; init; } = 46;
    public int PinchHitImprovement { get; init; } = 12;
    /// <summary>代打を出す得失点差レンジ（僅差〜小ビハインドで打線を厚くする。大差では出さない）。</summary>
    public int PinchHitMinDiff { get; init; } = -3;
    public int PinchHitMaxDiff { get; init; } = 2;
    // 代打の判断入力を「ミートだけ」から設計書11 §4（打力の総合・左右の相性・場面）へ広げる係数（issue #1046）。
    // いずれも既定0＝従来どおり（調子込みミートのみ）で、StandardTacticsBrain 素の挙動・games_10k(_tactics) 帯は不変。
    // 相手校（AiTacticsBrain）だけ enemy_ai: の ai_pinch_hit_* で正へ引き上げる。
    /// <summary>代打評価にパワー（調子込み実効値、基準50からの差）を混ぜる重み（0=ミートのみ）。</summary>
    public double PinchHitPowerWeight { get; init; } = 0.0;
    /// <summary>左右の相性ボーナス: 対戦投手と逆の打席（スイッチ含む）なら評価に+、同じ側なら−（0=相性を見ない）。</summary>
    public double PinchHitPlatoonBonus { get; init; } = 0.0;
    /// <summary>得点圏（場面）のときミート上限をこの分だけ緩める＝好機では一枚上の打者へ替えやすくする（0=場面を見ない）。</summary>
    public int PinchHitRispCeilingBonus { get; init; } = 0;

    /// <summary>代走を考え始めるイニング／代走候補にする走者の走力上限／控えがこれだけ走力上なら送る。</summary>
    public int PinchRunFromInning { get; init; } = 8;
    public int PinchRunSpeedCeiling { get; init; } = 44;
    public int PinchRunImprovement { get; init; } = 22;
    /// <summary>代走を出す得失点差の下限（このビハインド以内。1点を取りにいく場面）。上限は+1（僅差リードまで）。</summary>
    public int PinchRunMinDiff { get; init; } = -2;
    /// <summary>代走を出す点差の上限（リード側）。<see cref="PinchRunMinDiff"/>〜この値＝「1点を取りにいく場面」。</summary>
    public int PinchRunMaxDiff { get; init; } = 1;

    /// <summary>守備固めを考え始めるイニング／守るリードの下限／守備交代候補の守備上限／控えがこれだけ守備上なら固める。</summary>
    public int DefensiveSubFromInning { get; init; } = 8;
    public int DefensiveSubMinLead { get; init; } = 1;
    public int DefensiveSubFieldingCeiling { get; init; } = 44;
    public int DefensiveSubImprovement { get; init; } = 12;

    // ===== サイン効果（試合エンジン側の補正係数） =====
    /// <summary>エンドラン: 当てにいく（ミート↑・パワー↓・ゴロ性向↑, 設計書09 §1）。</summary>
    public double HitAndRunContactBoost { get; init; } = 0.10;
    public double HitAndRunPowerPenalty { get; init; } = 0.15;
    public double HitAndRunLaunchPenalty { get; init; } = 0.20;
    /// <summary>エンドラン空振り時: 走者憤死判定に載せる成功率ペナルティ（打者と同時スタートの分の減額）。</summary>
    public double HitAndRunCaughtPenalty { get; init; } = 0.15;
    /// <summary>エンドランの空振りで走者が憤死するか（盗塁相当の成功確率−ペナルティ）の判定に使う成功確率の下限。</summary>
    public double HitAndRunCaughtSafeMin { get; init; } = 0.02;
    /// <summary>同・成功確率の上限。</summary>
    public double HitAndRunCaughtSafeMax { get; init; } = 0.98;

    // ===== 打撃姿勢（2026-07-31・采配カードの拡充。BattingApproach）=====
    // プレイヤーが選んだ打席にだけ載る（既定 Normal は恒等）＝AI駆動のシム・統計帯は不変。
    // エンドラン（上）と同じく実効能力への倍率で表し、確率へ直接触らない（不変条件#1）。
    /// <summary>転がせ: ゴロ狙い（弾道↓・ミート↑・パワー↓）。</summary>
    public double GroundBallLaunchPenalty { get; init; } = 0.30;
    public double GroundBallContactBoost { get; init; } = 0.05;
    public double GroundBallPowerPenalty { get; init; } = 0.10;
    /// <summary>長打狙い: 上げて飛ばす（パワー↑・弾道↑・ミート↓）。</summary>
    public double SlugPowerBoost { get; init; } = 0.12;
    public double SlugLaunchBoost { get; init; } = 0.20;
    public double SlugContactPenalty { get; init; } = 0.12;
    /// <summary>
    /// 待球策を出している打線への投げ方（issue #3687・2027-01-02 オーナー決定「中」）: 相手バッテリーは振ってこないと気づき、2ストライクに
    /// 追い込むまで、狙いを真ん中寄りにし（広さの倍率）・力を抜いて置きにいき（散らばりの倍率）・ストレートを少し増やす。
    /// </summary>
    public double WorkCountPitcherAimFactor { get; init; } = 0.90;
    public double WorkCountPitcherScatterFactor { get; init; } = 0.90;
    public double WorkCountPitcherStraightShareDelta { get; init; } = 0.05;
    /// <summary>
    /// 1球ずつの「待て」を続けると気づかれる（issue #3687・2027-01-02 オーナー決定）: 2ストライク前の直近 <see cref="TakeNoticeWindow"/> 球のうち、
    /// 見送りの指示（待て・待球策）が <see cref="TakeNoticeCount"/> 球以上なら、「待て」の球にも待球策と同じ投げ方をしてくる。
    /// </summary>
    public int TakeNoticeWindow { get; init; } = 10;
    public int TakeNoticeCount { get; init; } = 6;
    /// <summary>
    /// ボール先行での「待て」も気づかれる（issue #3694・2027-01-02 オーナー決定「案B」）: 1つ先行（1-0・2-1）と2つ以上の先行（2-0・3-0・3-1）の
    /// それぞれで、直近 <see cref="AheadTakeNoticeWindow"/> 球のうち見送りの指示が <see cref="AheadTakeNoticeCount"/> 球以上なら、そのカウントでは
    /// 狙いを真ん中寄りにし・散らばりを小さくし・ストレートを増やしてくる（指示の有無によらず）。
    /// </summary>
    public int AheadTakeNoticeWindow { get; init; } = 5;
    public int AheadTakeNoticeCount { get; init; } = 3;
    public double AheadTakePitcherAimFactor { get; init; } = 0.70;
    public double AheadTakePitcherScatterFactor { get; init; } = 0.85;
    public double AheadTakePitcherStraightShareDelta { get; init; } = 0.15;
    /// <summary>積極的に: 積極性（隠し能力）の実効Lvのずれに足す量＝初球から甘い球を振る（2ストライク前だけ）。</summary>
    public double AggressiveSwingLv { get; init; } = 40.0;
    /// <summary>積極的に: ボール球を振る率の倍率＝手も出やすくなる（2ストライク前だけ）。</summary>
    public double AggressiveChaseFactor { get; init; } = 1.6;

    /// <summary>スクイズのウエスト（バッテリー察知, 設計書09 §1）: 基礎＋捕手リード・投手センス勾配＋状況の露骨さ。</summary>
    public double SqueezeReadBase { get; init; } = 0.08;
    /// <summary>捕手リード（投手系の効き後・50 中立）1あたりの読まれる確率の加算（issue #2615 で守備からリードへ）。</summary>
    public double SqueezeReadPerLead { get; init; } = 0.002;
    /// <summary>投手センス（隠し・投手系の効き後・50 中立）1あたりの読まれる確率の加算。盗塁の読み（StealReadPitcherSenseSlope）と同じ向き。</summary>
    public double SqueezeReadPitcherSenseSlope { get; init; } = 0.0005;
    public double SqueezeReadObviousBonus { get; init; } = 0.05;
    /// <summary>スクイズを読まれてウエストされる確率の上限（読みの基礎・捕手守備・明白さの加算を足した後に頭打ち）。</summary>
    public double SqueezeReadMax { get; init; } = 0.60;

    // ===== 陣形の初期守備位置（設計書09 §2.1: 効果は物理から出る） =====
    public double InfieldInFactor { get; init; } = 0.82;
    public double InfieldDeepFactor { get; init; } = 1.12;
    public double OutfieldInFactor { get; init; } = 0.88;
    /// <summary>外野後退の深さ（標準位置からの距離の倍率）。issue #976 追補（オーナー決定 ②）で 1.10→1.05。</summary>
    public double OutfieldDeepFactor { get; init; } = 1.05;
    /// <summary>バントシフト: 一・三塁手が投球の前から立つ深さ（標準位置からの距離の倍率）。0.78＝本塁から約24m（issue #2388）。
    /// 構えを見てからの前詰め（<see cref="Game.BaserunningCoefficients.BuntCornerChargeMaxRunM"/>）で約18mまで届く深さ。</summary>
    public double BuntShiftCornerChargeFactor { get; init; } = 0.78;

    // ===== 走者状況の初期守備位置（issue #2122・設計書09 §2.1 追補）。
    // 守備指示（上記3つ）より後に重ねる＝指示が入れば併殺態勢・二塁けん制は退くが、一塁手のベース付きは
    // バントシフトのチャージにだけ負ける（オーナー決定2026-12-06）。判定式は RunnerAlignment に集約する。 =====
    /// <summary>一塁手がベースに付く条件（走者一塁・二塁が空き）での立ち位置: 一塁ベースからのオフセット[m]
    /// （ファウル線側=+X・本塁寄り=−Z）。実際の一塁手は走者を見ながらベースのすぐファウル側に立つ。</summary>
    public double FirstBaseHoldFoulOffsetM { get; init; } = 1.0;
    public double FirstBaseHoldHomeOffsetM { get; init; } = 0.3;
    /// <summary>併殺態勢（走者一塁・2アウト未満）: 二塁手が二塁方向（横）へ寄る量[m]。標準の位置 (11.6, 39.2) → (8.3, 38.6)（2026-12-29 オーナー決定）。</summary>
    public double DoublePlayLateralShiftM { get; init; } = 3.3;
    /// <summary>併殺態勢: 二塁手が本塁方向（前）へ寄る量[m]。</summary>
    public double DoublePlayForwardShiftM { get; init; } = 0.6;
    /// <summary>併殺態勢: 遊撃手が二塁方向（横）へ寄る量[m]。標準の位置 (−11.7, 38.7) → (−8.2, 39.1)（2026-12-29 オーナー決定）。</summary>
    public double DoublePlayShortstopLateralShiftM { get; init; } = 3.5;
    /// <summary>併殺態勢: 遊撃手が本塁方向（前）へ寄る量[m]（負＝わずかに下がる）。</summary>
    public double DoublePlayShortstopForwardShiftM { get; init; } = -0.4;
    /// <summary>二塁走者へのけん制位置（走者二塁）: 遊撃手だけが二塁方向（横）へ寄る量[m]。</summary>
    public double SecondBasePickoffLateralShiftM { get; init; } = 1.0;
    /// <summary>併殺態勢とけん制の寄りが重なる場面（例: 一二塁）で、遊撃手が二塁ベースへ寄りすぎないための
    /// 横方向の寄りの合計上限[m]（二塁手の併殺の寄りとは独立）。</summary>
    public double ShortstopMaxLateralShiftTowardSecondM { get; init; } = 4.5;

    /// <summary>
    /// 一塁走者がスタートした球で、二塁カバーの野手（<see cref="SecondBaseCover"/>）が、打つ瞬間の何秒前に二塁へ動き出すか（issue #3628）。
    /// 走者のスタートを見て、球が投手の手を離れたころに出る。0＝動かない。長いほど、逆を突いたゴロが抜けやすい。
    /// </summary>
    public double SecondBaseCoverLeadSeconds { get; init; } = 0.6;

    // ===== 打者の左右の初期守備位置（設計書09 §2.1b・2026-12-29 オーナー決定）。標準の位置＝右打者。左打者のときの寄せ[m]
    // （X＝一塁側が正・Z＝センター方向が正）。判定式は BatterSideAlignment に集約する。 =====
    /// <summary>左打者: 二塁手 (11.6, 39.2) → (14.8, 35.9)。</summary>
    public double LeftBatterSecondBaseShiftXM { get; init; } = 3.2;
    public double LeftBatterSecondBaseShiftZM { get; init; } = -3.3;
    /// <summary>左打者: 遊撃手 (−11.7, 38.7) → (−9.5, 39.8)。</summary>
    public double LeftBatterShortstopShiftXM { get; init; } = 2.2;
    public double LeftBatterShortstopShiftZM { get; init; } = 1.1;
    /// <summary>左打者: 三塁手 (−19.1, 24.7) → (−17.4, 28.8)。走者一塁・2アウト未満とバントシフトでは動かさない。</summary>
    public double LeftBatterThirdBaseShiftXM { get; init; } = 1.7;
    public double LeftBatterThirdBaseShiftZM { get; init; } = 4.1;

    // ===== 1球采配（設計書15 §2.3, Phase C。C-1のno-opゲートで従来と完全一致を確認済み、C-2で実装） =====
    /// <summary>
    /// 追い込まれ矯正: 2ストライクで、見逃さない判断力（Contact）がある打者ほど一定確率でForceSwingへ。
    /// 見逃し三振率の調査（issue looking-strikeout-rate）で0.35運用時の実効果が薄いことが判明し、
    /// <see cref="Batting.BattingCoefficients.TwoStrikeSwingBoost"/>（設計書01 §2③「カウントで判定」）を
    /// 打者判断そのものに新設した。Brain搭載試合だけこのForceSwingと二重に効いて三振率帯を割り込むため既定0.0＝無効化
    /// （Brainなし経路・低ティアAIにも均一に効く本則側へ寄せる）。エンドラン等ForceSwing自体の他用途は不変。
    /// </summary>
    public double PitchTacticsTwoStrikeForceSwingProb { get; init; } = 0.0;
    public int PitchTacticsTwoStrikeMinContact { get; init; } = 50;
    /// <summary>
    /// 3ボール0ストライク（3-0）: 高確率でForceTake（classic 3-0待て）。
    /// 見逃し三振率の調査 第2便（issue looking-strikeout-rate）で3-0のスイング率が45%（実野球はおよそ5〜7%）と
    /// 判明し、<see cref="Batting.BattingCoefficients.ThreeZeroSwingFactor"/>（設計書01 §2③「カウントで判定」）を
    /// 打者判断そのものに新設した。Brain搭載試合だけこのForceTakeと二重に効いて過剰抑制になるため既定0.0＝無効化
    /// （Brainなし経路・低ティアAIにも均一に効く本則側へ寄せる）。<c>PitchTacticsThreeZeroSwingAway*</c> の
    /// 例外条件も無効化に伴い実質不使用（swingAwayを判定してもForceTake自体が発火しないため）。
    /// </summary>
    public double PitchTacticsThreeZeroTakeProb { get; init; } = 0.0;
    /// <summary>3-0でも打たせる例外: 強打者×終盤×僅差（一発を狙う価値がTakeを上回る）。</summary>
    public int PitchTacticsThreeZeroSwingAwayMinPower { get; init; } = 80;
    public int PitchTacticsThreeZeroSwingAwayFromInning { get; init; } = 7;
    public int PitchTacticsThreeZeroSwingAwayMaxDiffAbs { get; init; } = 1;
    /// <summary>守備側: 2ストライク後、決め球（変化球中心）へ切り替える確率。</summary>
    public double PitchTacticsPutAwayProb { get; init; } = 0.50;
    /// <summary>
    /// 守備側: 有利カウント（ストライク&gt;ボール）で内角攻め（InsideAttack・釣り球）に切り替える確率。
    /// 強打者（<see cref="KeepLowMinPower"/> 以上）・満塁（押し出しの死球が怖い）は対象外。
    /// 既定0＝素の采配（StandardTacticsBrain）は使わず、乱数も引かない。上級AIだけが
    /// <c>EnemyAiCoefficients.AiInsideAttackProb</c> で有効にする（設計書11 §2・§4）。
    /// </summary>
    public double PitchTacticsInsideAttackProb { get; init; } = 0.0;
    /// <summary>守備側: 3ボール以上でゾーンに集める（ControlFirst）ボール数の下限。</summary>
    public int PitchTacticsControlFirstMinBalls { get; init; } = 3;

    // ===== 配球方針の重み（設計書09 §2.2） =====
    public double FastballHeavyShareDelta { get; init; } = 0.25;
    public double BreakingHeavyShareDelta { get; init; } = -0.25;
    /// <summary>コントロール重視: 狙いの散らしを絞る（ゾーン内比率↑・四球回避が物理で出る）。</summary>
    public double ControlFirstAimSigmaFactor { get; init; } = 0.72;
    public double KeepLowAimYOffsetM { get; init; } = -0.18;
    public double InsideAimXOffsetM { get; init; } = 0.15;

    // ===== くさい所（issue #872）: 縁を狙う =====
    /// <summary>縁から外へはみ出して狙う量[m]（ボール半径0.037mの約半分）。</summary>
    public double PitchAroundOvershootM { get; init; } = 0.02;
    /// <summary>縁を選ぶ重み: 低め。打者は低めを掬いにくく、長打になりにくい。</summary>
    public double PitchAroundWeightLow { get; init; } = 0.40;
    /// <summary>縁を選ぶ重み: 外角。</summary>
    public double PitchAroundWeightOutside { get; init; } = 0.35;
    /// <summary>縁を選ぶ重み: 高め。</summary>
    public double PitchAroundWeightHigh { get; init; } = 0.10;
    /// <summary>縁を選ぶ重み: 内角。</summary>
    public double PitchAroundWeightInside { get; init; } = 0.15;

    /// <summary>くさい所の縁狙い。右打者の外角は一塁側(+X)、左打者は三塁側(−X)（<see cref="DirectiveFor"/> の内角と対）。</summary>
    public PitchEdgeAim EdgeAimFor(Handedness batterBats) => new(
        PitchAroundOvershootM, PitchAroundWeightLow, PitchAroundWeightOutside, PitchAroundWeightHigh, PitchAroundWeightInside,
        -batterBats.InsideSign());

    // ===== 伝令効果・動揺・主将（設計書09 §3/§8） =====
    /// <summary>伝令1回の負補正緩和量（0〜1）とその継続打席数。</summary>
    public double TimeoutMitigation { get; init; } = 0.60;
    public int TimeoutDurationPa { get; init; } = 3;

    /// <summary>
    /// 伝令の「落ち着き」（issue #714）。効果窓（<see cref="TimeoutDurationPa"/>）のあいだ、守備伝令なら投手の制球、
    /// 攻撃伝令なら打者のミートに掛ける上乗せ倍率 = 1 + (Base + PerPressure × プレッシャー指数) × 采配係数 × 素直さ。
    /// 負補正の緩和（<see cref="TimeoutMitigation"/>）と違い精神力に関係なく効く＝精神力の高い選手にも手応えがある。
    /// 既定: プレッシャー5で +6%（大一番ほど効く・2026-10-31 監督決定「動揺を重くし、伝令に落ち着きを足す」）。
    /// </summary>
    public double TimeoutCalmBase { get; init; } = 0.01;
    /// <summary>落ち着きのプレッシャー指数1あたりの上乗せ。</summary>
    public double TimeoutCalmPerPressure { get; init; } = 0.01;
    /// <summary>
    /// 監督の采配能力による伝令の効き目（設計書09 §3「効果量は監督の采配能力で変動」・issue #714）。
    /// 采配係数 = 1 + (采配 − <see cref="TimeoutSenseNeutral"/>) × この値（采配20で×0.79、90で×1.28）。
    /// </summary>
    public double TimeoutSenseSlope { get; init; } = 0.007;
    /// <summary>采配係数が1.0になる采配能力。采配の値を持たないチーム（無指示の統計シム）もこの値として扱う。</summary>
    public int TimeoutSenseNeutral { get; init; } = 50;

    // --- 伝令役の人選（issue #716）: 落ち着き倍率の上乗せ分に掛ける「伝令役の係数」 ---
    // 係数 = clamp(Min, Max, 1 + (統率傾向−Neutral)×Slope + 学年 + 同学年 + 性格の得意場面)。伝令役なし＝1.0。
    /// <summary>伝令役の統率傾向1あたりの係数の傾き（統率20で−0.18／85で+0.21）。</summary>
    public double MessengerLeadershipSlope { get; init; } = 0.006;
    /// <summary>伝令役の統率傾向の中立値（係数の加算0）。</summary>
    public int MessengerLeadershipNeutral { get; init; } = 50;
    /// <summary>伝令役が3年生なら加算（先輩の一言は重い）。</summary>
    public double MessengerSeniorBonus { get; init; } = 0.08;
    /// <summary>伝令役が1年生なら減算。</summary>
    public double MessengerFreshmanPenalty { get; init; } = 0.08;
    /// <summary>伝令役と受け手（投手／打者）が同学年なら加算。</summary>
    public double MessengerSameGradeBonus { get; init; } = 0.06;
    /// <summary>伝令役の係数の下限。</summary>
    public double MessengerFactorMin { get; init; } = 0.7;
    /// <summary>伝令役の係数の上限。</summary>
    public double MessengerFactorMax { get; init; } = 1.4;
    /// <summary>AI監督がこの采配能力以上なら最適な伝令役を選ぶ。未満ならベンチの先頭（手近な控え）を走らせる。</summary>
    public int AiMessengerPickMinSense { get; init; } = 60;
    /// <summary>
    /// 主将を伝令役に走らせたときの上乗せ（issue #860 B）。統率力（<see cref="CaptainPresencePerPower"/>と同じ
    /// Leadership×Mental/100）1あたり係数へ加算し、<see cref="MessengerFactorMax"/>（通常1.4）を超えられる
    /// （上限は<see cref="CaptainMessengerFactorMax"/>）。主将以外の伝令役には効かない。
    /// </summary>
    public double CaptainMessengerBonusPerPower { get; init; } = 0.015;
    /// <summary>主将が伝令役のときだけ使う係数の上限（通常の<see cref="MessengerFactorMax"/>より広い）。</summary>
    public double CaptainMessengerFactorMax { get; init; } = 2.4;
    /// <summary>動揺: 連続出塁がこの数に達すると投手が動揺し、負補正が増幅される。</summary>
    public int RattledConsecutiveBaserunners { get; init; } = 3;
    public double RattledNegativeAmplify { get; init; } = 1.4;
    /// <summary>
    /// 動揺中の投手の制球の落ち込み（issue #714）。精神力に関係なく 制球 × (1 − この値)。
    /// 従来の動揺は負補正の増幅（<see cref="RattledNegativeAmplify"/>）だけで、精神力50以上の投手には何も起きず
    /// 守備伝令で解く意味が無かった。0で従来どおり。
    /// </summary>
    public double RattledControlPenalty { get; init; } = 0.10;
    /// <summary>動揺の発生耐性（精神力50で従来と同値, 100で+offset・0で-offset）。</summary>
    public int RattledThresholdMentalOffset { get; init; } = 1;
    /// <summary>動揺後、無失点でこの数だけアウトを重ねると自然回復（伝令・継投を使わず解除）。</summary>
    public int RattledRecoveryOuts { get; init; } = 2;
    /// <summary>
    /// 主将（issue #860 A）: 在場中チーム全員へ常時かける底上げ倍率 = 1 + 統率力 × この値 ×（在場1.0／ベンチ<see cref="CaptainBenchFactor"/>）。
    /// 統率力 = 統率傾向×精神力/100（0〜100）。旧「プレッシャー負補正の緩和」（<c>CaptainMitigation</c>）を置き換えた
    /// （2026-11-10 監督決定。緩和は負側にしか効かず精神力50以上の選手には無風だったため、全員に乗る正の倍率へ一本化）。
    /// </summary>
    public double CaptainPresencePerPower { get; init; } = 0.0003;
    /// <summary>
    /// 主将がベンチにいるときの底上げ倍率の減衰率。旧「負補正緩和のベンチ減衰」と同じ値を残し、
    /// ベンチの主将でも底上げの3割は効く（2026-11-10 監督決定。Bの伝令ボーナスと両取りできる）。
    /// </summary>
    public double CaptainBenchFactor { get; init; } = 0.30;

    /// <summary>配球方針→自動配球への重み（おまかせは恒等）。内角は打者の利きで符号が変わる。</summary>
    public PitchDirective DirectiveFor(PitchPolicy policy, Handedness batterBats) => policy switch
    {
        PitchPolicy.FastballHeavy => PitchDirective.Identity with { StraightShareDelta = FastballHeavyShareDelta },
        PitchPolicy.BreakingHeavy => PitchDirective.Identity with { StraightShareDelta = BreakingHeavyShareDelta },
        PitchPolicy.ControlFirst => PitchDirective.Identity with { AimSigmaFactor = ControlFirstAimSigmaFactor },
        PitchPolicy.KeepLow => PitchDirective.Identity with { AimYOffsetM = KeepLowAimYOffsetM },
        // 右打席の内角は三塁側(−X)、左打席は一塁側(+X)。スイッチは投手の逆の打席（EffectiveBats で解決済みの値が来る）。
        PitchPolicy.InsideAttack => PitchDirective.Identity with
        {
            AimXOffsetM = batterBats.InsideSign() * InsideAimXOffsetM,
        },
        _ => PitchDirective.Identity,
    };

    /// <summary>
    /// 動揺の発生閾値（連続出塁数）。精神力50なら <see cref="RattledConsecutiveBaserunners"/> のまま（従来と同値）、
    /// 高いほど閾値が上がって動揺しにくく、低いほど下がって動揺しやすい（PressureModel と同じ(mental-50)/50の式）。
    /// </summary>
    public int RattledThresholdFor(int mental)
    {
        // offsetがちょうど±0.5になる精神力がある（例: mental=75→+0.5）。既定のMath.Roundは偶数丸めで
        // offset=0のまま精神力50と同値になり「高い/低いほど動揺しにくい/しやすい」が効かない区間ができる（issue #1211）。
        var offset = (int)Math.Round((mental - 50) / 50.0 * RattledThresholdMentalOffset, MidpointRounding.AwayFromZero);
        return Math.Max(1, RattledConsecutiveBaserunners + offset);
    }

    /// <summary>二盗の損益分岐（アウト数別、issue #838）。<see cref="StealMinSuccess"/>（0アウト）に
    /// アウト数別オフセットを載せる。2アウトは二盗の判定自体が <c>s.Outs &lt; 2</c> で素通しのため
    /// 現状は呼ばれないが、式の形は保つ。</summary>
    public double StealMinSuccessFor(int outs) => StealMinSuccess + (outs switch
    {
        <= 0 => 0.0,
        1 => StealMinSuccessOneOutOffset,
        _ => StealMinSuccessTwoOutOffset,
    });
}
