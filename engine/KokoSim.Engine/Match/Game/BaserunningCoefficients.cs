namespace KokoSim.Engine.Match.Game;

/// <summary>走塁進塁の確率係数（YAML駆動, 得点分布の統計回帰で調整）。</summary>
public sealed record BaserunningCoefficients
{
    // ブラウザ版（IL2CPP→Emscripten）は、record が自動で作る GetHashCode（全プロパティを1つの式でつなぐ）の
    // 括弧の入れ子が256段を超えるとコンパイルできない（プロパティ約85個が上限）。自分で書いて自動生成を止める。
    // 等しい値は同じ型＝同じハッシュになるので Equals との約束は守れる（係数を辞書のキーには使っていない）。
    // LargeRecordHashCodeTests が見張る。
    public override int GetHashCode() => GetType().GetHashCode();

    /// <summary>
    /// 表示能力→物理層の効き（設計書21・<see cref="KokoSim.Engine.Players.AbilityEffectCoefficients"/>）。正典は YAML の <c>ability_effect:</c> 1ブロックで、
    /// ローダが batting/fielding/baserunning の3ブロックへ<b>同じ値</b>を配る（解決式が手元の係数束から引けるようにするため）。
    /// 3つが食い違わないことは <c>AbilityEffectConsistencyTests</c> が固定する。
    /// </summary>
    public KokoSim.Engine.Players.AbilityEffectCoefficients AbilityEffect { get; init; } = new();

    /// <summary>単打で1塁走者が3塁まで進む基準確率（走力50時）。</summary>
    public double FirstToThirdOnSingle { get; init; } = 0.28;
    /// <summary>単打で2塁走者が生還する基準確率。</summary>
    public double SecondToHomeOnSingle { get; init; } = 0.62;
    /// <summary>二塁打で1塁走者が生還する基準確率。</summary>
    public double FirstToHomeOnDouble { get; init; } = 0.48;
    /// <summary>走力(Speed−50)あたりの追加進塁確率。</summary>
    public double SpeedSlope { get; init; } = 0.006;

    /// <summary>凡打(&lt;2アウト)で3塁走者が生還（犠飛・進塁打）する基準確率。</summary>
    public double SacFlyScoreProb { get; init; } = 0.30;
    /// <summary>凡打(&lt;2アウト)で走者が1つ進む基準確率（進塁打）。</summary>
    public double ProductiveOutAdvanceProb { get; init; } = 0.18;
    /// <summary>1塁走者あり・&lt;2アウトの凡打で併殺になる基準確率（走力で減少）。</summary>
    public double DoublePlayProb { get; init; } = 0.13;
    /// <summary>1塁走者あり・&lt;2アウトの凡打でDP不成立時に野選（FC）となる基準確率
    /// （打者走力で上昇。design-14 P1-1）。issue #402で 0.0→0.06 に正値化＝実ゲームで野選が発火（YAML校正値と一致）。</summary>
    public double FieldersChoiceProb { get; init; } = 0.06;
    /// <summary>失策出塁（ReachedOnError）時、全走者＋打者に追加1進塁が発生する基準確率（design-14 P1-6）。
    /// issue #169で 0.0→0.20 に正値化＝実ゲームで失策連鎖が発火（YAML sim値と一致）。base のゲート下で rng は1回のまま。
    /// <para>issue #629（監督決定 2026-08-13）で 0.20→0.90。連鎖の対象を<b>悪送球だけ</b>に絞った
    /// （捕球エラー・フライ落球は球が野手の足元にあるので連鎖しない）ぶん、1本あたりの確率を上げて
    /// 試合あたりの連鎖数を据え置く＝「悪送球はほぼ必ず全走者を1つ多く進める」というモデルになる。
    /// 実測（2000試合・seed 42/7）: ゲート無し0.20で 0.450/試合・得点5.21 → 悪送球のみ0.90で 0.484/0.482・5.20/5.21。</para>
    /// <para>issue #1164（2026-11-20）で 0.90→0.20：失策の種類別按分（捕球48/悪送球34/受け手18・オーナー決定）に
    /// 合わせて <see cref="Fielding.FieldingCoefficients.ThrowErrorBaseProb"/> を約4.5倍へ上げたため、この確率が
    /// 0.90のままだと失策連鎖/試合が参考帯（0.10–0.80）を超える（実測0.848–0.881）。悪送球1回あたりの連鎖確率を
    /// 下げて帯内（実測0.197–0.213）に戻した。その後の校正で、いまの値は 0.50。</para></summary>
    public double ErrorExtraAdvanceProb { get; init; } = 0.50;
    /// <summary>失策連鎖の送球精度連動（Issue #37 / design-14 P1-6b）。連鎖確率 = ErrorExtraAdvanceProb −
    /// (送球者 ThrowAccuracy − 50)×この値。issue #169で 0.0→0.003 に正値化＝「送球が不正確な野手の失策ほど連鎖しやすい」（YAML sim値と一致）。</summary>
    public double ErrorExtraAdvanceAccuracySlope { get; init; } = 0.003;
    /// <summary>一塁空き or 2アウトの三振で振り逃げが成立する基準確率（design-14 P1-2）。
    /// issue #402で 0.0→0.001 に正値化＝実ゲームで振り逃げが発火（YAML校正値と一致）。
    /// issue #525で着弾コースゲート（<see cref="CanBatteryMiss"/>）導入に伴い 0.001→0.39 へ再校正
    /// （対象を第3ストライクが低い/大きく外れた球に絞ったぶん基準を引き上げ、振り逃げ/試合を校正前の
    /// ≈0.12-0.15 と同オーダーに保つ。Heavy実測 0.12-0.15/試合＝帯 0.02-0.40 内）。</summary>
    public double DropThirdStrikeReachProb { get; init; } = 0.39;
    /// <summary>捕手Catching(-50)あたりの振り逃げ成立確率の減少幅。</summary>
    public double DropThirdStrikeCatchingSlope { get; init; } = 0.002;

    // === 暴投・パスボール（design-14 P2-8）===
    // 走者がいる各投球（実際にキャッチャーへ到達/通過した球のみ＝ファウル・インプレーは対象外）で、
    // バッテリーミスにより全走者が1つ進塁（三塁走者は生還）する。暴投=投手責/パスボール=捕手責と
    // 意味は分けるが、記録は当面「合算1カウント」で簡略化する（design-14の割り切り）。
    // issue #402で 0.0→YAML校正値に正値化＝実ゲームで暴投・パスボールが発火。
    // 走者無しの打席・Foul/InPlayの投球では分岐自体に入らずrng消費ゼロ。
    // issue #525で着弾コースゲート（<see cref="CanBatteryMiss"/>）導入に伴い 0.0012/0.0008→0.035/0.023 へ再校正
    // （対象を低い/大きく外れた球に絞ったぶん基準を引き上げ、暴投・パスボール/試合を校正前の ≈0.56-0.59 と
    // 同オーダーに保つ。Heavy実測 0.54-0.58/試合＝帯 0.15-1.00 内）。制球/捕球スロープは副次的な微調整として
    // 据え置き（主たる制球依存は着弾コースが低い/外れる頻度＝ゲートの通過率で自然に効く）。
    /// <summary>暴投の基準確率（投手責）。</summary>
    public double WildPitchProb { get; init; } = 0.035;
    /// <summary>投手Control(-50)あたりの暴投確率の減少幅。</summary>
    public double WildPitchControlSlope { get; init; } = 0.0006;
    /// <summary>パスボールの基準確率（捕手責）。</summary>
    public double PassedBallProb { get; init; } = 0.023;
    /// <summary>捕手Catching(-50)あたりのパスボール確率の減少幅。</summary>
    public double PassedBallCatchingSlope { get; init; } = 0.0006;

    // === 暴投・捕逸・振り逃げの着弾コースゲート（issue #525）===
    // 「捕り損ねうる球か」は種別でなく実着弾コースで決める（監督判断 2026-08-07）。判定式は
    // BaserunningModel.CanBatteryMiss に1箇所集約する。ゾーン内の球（BottomM=0.50 以上・ゾーン内）は
    // 構造的に対象外＝捕れる球が後逸になることは起きない。狭めたぶん基準確率（WildPitchProb/
    // PassedBallProb/DropThirdStrikeReachProb）を上げて発生頻度を校正前と同オーダーに保つ。
    /// <summary>この高さ[m]未満の低い球（ワンバウンド相当）は捕手が捕り損ねうる。
    /// ストライクゾーン下端（<see cref="Field.StrikeZone.BottomM"/>=0.50）より下に置く＝ゾーン内の球と重ならない。</summary>
    public double BatteryMissLowY { get; init; } = 0.30;
    /// <summary>ストライクゾーン外へこの距離[m]以上外れた球（大きく外れた球）は捕手が捕り損ねうる。</summary>
    public double BatteryMissOutsideM { get; init; } = 0.25;

    // === 盗塁（設計書02 §4.2）。すべて秒の時間軸で校正（🟡係数は設計書07で調整） ===
    /// <summary>リード後の残り走塁距離[m]（二盗）。</summary>
    public double StealLeadDistanceM { get; init; } = 23.5;
    /// <summary>
    /// 一塁手がベースに付いている（<see cref="Tactics.RunnerAlignment"/>・issue #2122）ときの、二盗の残り走塁距離への
    /// 加算[m]。一塁手が見ているぶんリードを大きく取れない＝走る距離が延びる形で表す。
    /// <para>issue #2169（2026-12-08 オーナー判断）: 1.0→0.1。1.0 は盗塁の試みを1チーム0.22回/試合まで減らし、
    /// 帯（1.0〜2.0回・#1275）を割っていた（采配AIの見込みが判定と揃う前は、この縮みを読まずに成功51%で走っていた）。
    /// 2000試合 seed42 の実測で 0m=1.44回・0.3m=0.89回・1.0m=0.22回、成功率はどれも64%前後。</para>
    /// </summary>
    public double StealHeldAtFirstLeadReductionM { get; init; } = 0.1;
    /// <summary>本塁→二塁の送球距離[m]（捕手ポップ）。</summary>
    public double CatchThrowDistanceM { get; init; } = 38.8;
    /// <summary>スタート遅延[s] = Intercept − Steal×Slope（盗塁パラメータでスタートが速くなる）。
    /// スプリント速度は天井速度（加速ランプ非モデル化）なので、反応＋加速不足をこの遅延で吸収する（Step4再校正）。</summary>
    public double StealReactionIntercept { get; init; } = 0.95;
    public double StealReactionSlope { get; init; } = 0.008;
    /// <summary>盗塁のスタート遅延の下限[s]（盗塁能力が極端に高くても、これより速くは出られない）。</summary>
    public double StealStartDelayFloorSeconds { get; init; } = 0.10;
    /// <summary>
    /// ジャンプ[s]（走者が投手の始動を読んで既に動き出している分。上の遅延から差し引く）。
    ///
    /// <para>2026-08-14: 判定境界の校正項 <see cref="StealSuccessBias"/>(0.38) を物理層へ移した半分
    /// （残り半分は <see cref="CatcherPopRiseSeconds"/>）。走者は「投球を見てから走り出す」のではなく
    /// 投手の始動を読んで走るので、遅延の全部を反応として払うのは過大だった＝この分を免除する。
    /// 実測: 走力50/盗塁50の二塁到達が 3.94秒 → 3.75秒（高校生の実測 3.6〜3.8秒に寄る）。</para>
    ///
    /// <para>⚠ 床（<c>max(0.10, …)</c> / ギャンブルの <c>max(0.05, …)</c>）の**後**に引く＝全走者から
    /// ちょうど同じ秒だけ引かれる。床の前に引くと快足走者だけ床に当たって引きが浅くなり、
    /// 「校正項を移しただけ（帯不変）」でなくなる。</para>
    /// </summary>
    /// <para>issue #1139: <see cref="TagSeconds"/> を 0.10→0.22 に伸ばした増分(+0.12)をここから引いて 0.19→0.07。
    /// 盗塁の判定の差（守備−走者）は不変のまま、絵では捕球からタッチまでの間が見える。</para>
    public double StealJumpCreditSeconds { get; init; } = 0.07;
    /// <summary>投手クイック[s]（投法補正は後回し, §2.2）。</summary>
    public double PitcherQuickSeconds { get; init; } = 1.40;
    /// <summary>捕手の握り替え[s]（ポップタイム＝これ＋送球時間）。</summary>
    public double PopTransferSeconds { get; init; } = 0.70;
    /// <summary>
    /// 捕手が立ち上がって投げる形を作る分[s]（ポップタイムの**守備力で縮まない**固定部分）。
    ///
    /// <para>2026-08-14: <see cref="StealSuccessBias"/>(0.38) を物理層へ移した半分（残り半分は
    /// <see cref="StealJumpCreditSeconds"/>）。実測: 肩50のポップタイム（捕球→二塁到達）が
    /// 1.91秒 → 2.10秒（高校生の実測 2.0〜2.3秒に寄る。1.91秒はプロの好捕手の値だった）。</para>
    ///
    /// <para>⚠ <see cref="PopTransferSeconds"/> に足し込まず別項にするのは、あちらが守備力で伸縮する
    /// （<see cref="TransferFieldingSlope"/>）ため。足し込むと捕手ごとに移した秒が変わり
    /// 「校正項を移しただけ」でなくなる。立ち上がりは技術で縮められない部分＝固定が物理的にも正しい。</para>
    ///
    /// <para>issue #2169（2026-12-08 オーナー判断）: 0.19→0.32。走る線（<see cref="Tactics.TacticsCoefficients.StealMinSuccess"/>）を
    /// 0.52→0.65 へ上げたぶんの盗塁の回数を、守備−走者の差を +0.13秒して戻す（2000試合 seed42: +0.10秒＝1.03回・+0.13秒＝1.48回・
    /// +0.15秒＝1.80回/チーム・試合、成功率はどれも73%前後）。最初は走者のジャンプ（<see cref="StealJumpCreditSeconds"/>）で足したが、
    /// 一塁→二塁が 3.52秒と高校生の実測（3.6〜3.8秒）より速くなったので、帯に余裕のあるポップタイム側（2.06→2.19秒・実測 2.0〜2.3秒）へ移した。
    /// どちらも盗塁の判定にしか使わない＝差が同じなら成功率・回数は同じ。</para>
    ///
    /// <para>issue #3617（2027-01-01）: 0.32→0.14。送球の横のずれを広げ、受け手が捕ってタッチし終えるまでが平均で0.18秒延びた分を引いた
    /// ＝守備の合計の秒は同じ。ポップタイムは2.01秒（実測の帯 2.0〜2.3 の中）。</para>
    /// </summary>
    public double CatcherPopRiseSeconds { get; init; } = 0.14;
    /// <summary>
    /// トランスファー倍率の守備(Fielding)傾き（Issue #36）。走塁系の各握り替え（捕手ポップ/外野返球/中継/帰塁）
    /// に共通。倍率 = max(min, 1 − (Fielding−50)×この値)。守備50で×1.0＝恒等（帯不変）。
    /// <see cref="Fielding.FieldingCoefficients.ThrowTransferFieldingSlope"/> と値を揃える。
    /// </summary>
    public double TransferFieldingSlope { get; init; } = 0.004;
    /// <summary>トランスファー倍率の下限（最速側クランプ, Issue #36）。</summary>
    public double TransferFactorMin { get; init; } = 0.70;
    /// <summary>二塁タッチ[s]（捕球からグラブを走者の足元へ下ろすまでの遅れ）。
    /// issue #1139: 0.10→0.22。フォース（<see cref="SecondForceTagSeconds"/> 等＝塁に触れるだけ）と同じ秒だと、
    /// 送球到達＝判定になり際どいタッチが無くなる。増分(+0.12)は <see cref="StealJumpCreditSeconds"/> から
    /// 同じだけ引いて判定の差を不変に保つ（<see cref="StealSuccessBias"/> は0のまま＝絵と判定を食い違わせない）。</summary>
    public double TagSeconds { get; init; } = 0.22;
    /// <summary>margin→成功確率のlogistic幅[s]（Step4再校正: 反応係数を上げ絶対タイムを現実化した分、
    /// グリッドが飽和しないよう幅を広げ、肩差が効くようにする）。</summary>
    public double StealMarginScale { get; init; } = 0.22;
    /// <summary>
    /// 成功率バイアス[s]（リーグ平均成功率を現実値に寄せる校正項, 🟡）。
    ///
    /// <para>⚠ 2026-08-14 に <b>0.38 → 0.0</b>。中身を物理層の秒へ移した
    /// （走者側 <see cref="StealJumpCreditSeconds"/> 0.19 ＋ 守備側 <see cref="CatcherPopRiseSeconds"/> 0.19）。
    /// この項は<b>判定の秒だけを動かして絵の秒には出ない</b>ので、0以外にすると
    /// 「捕手の送球が先に届いた絵なのにセーフ」が構造的に戻る（実測: 成功50%の場面で送球が0.48秒先着）。
    /// リーグ平均成功率を動かしたいときは、移した先の2項（＝絵に出る秒）を動かすこと。</para>
    /// </summary>
    public double StealSuccessBias { get; init; } = 0.0;
    /// <summary>本塁→三塁の送球距離[m]（design-14 P1-4、三盗）。</summary>
    public double CatchThrowToThirdDistanceM { get; init; } = 27.4;
    /// <summary>
    /// 三盗の二塁走者のリード[m]（issue #949）。走る距離は塁間27.43mからこれを引いた分。
    ///
    /// <para>二塁は牽制で付かれにくく、走者は一塁（<see cref="StealLeadDistanceM"/> 23.5m＝リード約3.9m）より
    /// 大きく出られる。以前は二盗の距離を流用し、判定にだけ効く補正 −0.35秒（旧 <c>StealThirdSuccessBias</c>）で
    /// 「三盗は二盗より下」を作っていたが、補正は絵に出ないので三盗の約17%で判定と絵を寄せ直していた。
    /// 補正を外して<b>物理だけで決める</b>＝この距離と本塁→三塁の送球距離（<see cref="CatchThrowToThirdDistanceM"/>）の
    /// 勝負。値は「同じ走力・同じ捕手で二盗より少し下」に校正した（2026-11-14 監督決定）。</para>
    ///
    /// <para>issue 起票時は「実物どおり3〜4m」としていたが、3〜4mでは三盗の成功率が二盗の4〜6割にしかならない
    /// （本塁→三塁の送球が二塁より約0.36秒速い）。「二盗より少し下」に届くのが6.0mで、監督決定で6.0mに改訂した
    /// （二塁走者は牽制で付かれにくく実物でも5〜6m出る。三塁走者のリード約6m＝<see cref="StealHomeDistanceM"/> とも揃う）。
    /// 走力50/70/90・肩50の捕手で 二盗 50/71/85% に対し 三盗 42/62/78%。</para>
    ///
    /// <para>issue #3617（2027-01-01）: 6.0→6.2。送球の横のずれを広げ、タッチまでが延びた分を捕手の立ち上がりから引いた。三塁は投げる距離が短く
    /// ずれも小さいので、引いた分のほうが約0.03秒多い＝三盗だけ成功率が2ポイント下がった。その分をリードで戻した。</para>
    /// </summary>
    public double StealThirdLeadM { get; init; } = 6.2;
    /// <summary>
    /// 三塁走者が本塁を突くときの残り走塁距離[m]（issue #637）。三塁→本塁 27.43m からリード（約6m）を引いた距離。
    /// 単独の本盗は採用しない（issue #788）ので、いまは<b>一・三塁の重盗で生還する三塁走者の絵</b>の到達時刻にだけ使う。
    /// 二盗の <see cref="StealLeadDistanceM"/>（23.5m）を流用すると、三塁から一歩も出ていない走者になる。
    /// </summary>
    public double StealHomeDistanceM { get; init; } = 21.5;
    /// <summary>一・三塁で二盗を仕掛けた際、三塁走者も同時にスタートして本塁を狙う基準確率（design-14 P1-4）。
    /// 投げた塁（二塁）だけがアウト対象という原則から、成立時の三塁走者は無条件生還。
    /// issue #402で 0.0→0.4 に正値化＝実ゲームで一・三塁重盗が発火。その後 #1275 で 0.12 に校正（YAML校正値と一致）。</summary>
    public double DoubleStealThirdBreakProb { get; init; } = 0.12;

    // === 送球の逸れ（捕手の盗塁送球, issue #841）===
    // 送球精度(ThrowAccuracy)から決まる散布σ（FielderAttributes.ThrowScatterSigmaCm）を
    // ThrowScatterModel で2次元正規分布へサンプリングし、横・浮き・ショートバウンドをそれぞれ
    // 重みづけて受け手のタッチ/捕球までの秒へ加算する。受け手の捕球能力(Catching)で縮む。
    /// <summary>捕手の送球の、横のずれの標準偏差[度]（送球精度50）。二塁まで38.8mで約1.0m（issue #3617・オーナー決定 2027-01-01。本塁への送球と同じ）。
    /// 捕ってからタッチへ戻すまでの秒は <see cref="StealTagModel"/> が本塁の係数で決める。</summary>
    public double StealThrowMissAngleDeg { get; init; } = 1.5;
    /// <summary>横の逸れ1cmあたり追加される秒（寄る・足が離れる分）。絵で捕り直す秒の目安にだけ使う（盗塁の判定は <see cref="StealThrowMissAngleDeg"/>）。</summary>
    public double StealThrowScatterLateralSecPerCm { get; init; } = 0.0015;
    /// <summary>浮いた（高い）逸れ1cmあたり追加される秒（ミットを下ろす分）。</summary>
    public double StealThrowScatterHighSecPerCm { get; init; } = 0.0010;
    /// <summary>低い（ショートバウンド側）逸れ1cmあたり追加される秒（捕り直す分。高い側より重い）。</summary>
    public double StealThrowScatterShortHopSecPerCm { get; init; } = 0.0030;
    /// <summary>受け手Catching(-50)あたりの遅れ縮小の傾き（TransferFieldingSlopeと同方式）。Catching50で×1.0＝恒等。</summary>
    public double StealThrowScatterCatchingReliefSlope { get; init; } = 0.004;
    /// <summary>遅れ縮小倍率の下限（最速側クランプ）。</summary>
    public double StealThrowScatterCatchingReliefMinFactor { get; init; } = 0.60;
    /// <summary>逸れの大きさ（RadialCm）がこれ以上なら悪送球（ボールが逸れて守備側に正規のプレーがない＝走者は無条件セーフ）。</summary>
    public double StealThrowWildThresholdCm { get; init; } = 70.0;

    // === バント（設計書02 §4.3） ===
    /// <summary>基礎成功率 = BuntBase + Bunt×BuntSkillSlope − 球速補正。</summary>
    public double BuntBase { get; init; } = 0.60;
    public double BuntSkillSlope { get; init; } = 0.005;
    /// <summary>球速補正: max(0, velo−Ref)×Penalty を成功率から減算。</summary>
    public double BuntVelocityRefKmh { get; init; } = 130.0;
    public double BuntVelocityPenaltyPerKmh { get; init; } = 0.004;
    /// <summary>空振り/ファウル/小フライの発生シェア（成功判定の前に分岐）。</summary>
    public double BuntMissShare { get; init; } = 0.07;
    /// <summary>ファウル基準シェア（Bunt50時）。上手い打者ほど下がる（§4.3, Step4-③）。</summary>
    public double BuntFoulShare { get; init; } = 0.18;
    /// <summary>ファウルシェアの技術傾き（(Bunt−50)あたり減算）。下限は BuntFoulFloor。</summary>
    public double BuntFoulSkillSlope { get; init; } = 0.0012;
    public double BuntFoulFloor { get; init; } = 0.06;
    public double BuntPopShare { get; init; } = 0.05;
    /// <summary>
    /// 転がしそこね（<see cref="BuntResolver.SuccessRate"/> に外れた）のうち、ファウル（カウントが進み打席継続）に
    /// なる割合（issue #1092・2026-11-19 オーナー決定）。残りは小フライのアウト。以前は全部が小フライで、バントで
    /// 終えた打席の25〜29%を占め、犠打・封殺・内野安打が目安（70-80/5-10/5-10）に収まらなかった。
    /// 2ストライクからのファウルはスリーバント失敗（#1140）＝三振になる。
    /// </summary>
    public double BuntMisrollFoulShare { get; init; } = 0.75;

    // === バント内野安打の時間軸判定（設計書02 §4.1b/§4.3, Step4-②）===
    // 犠打・セーフティとも「打者走者→一塁」対「バント処理→一塁送球」の秒勝負に通す。
    // これにより快足×好バントが送りバントでも数%生きる（従来は safety のみ内野安打枝を持ち0%だった）。
    /// <summary>本塁→一塁の塁間[m]（守備側 BaseDistanceM と同一軸）。</summary>
    public double BuntBaseDistanceM { get; init; } = 27.4;
    // 打者走者の反応・左打者の一歩目は守備側の1本（FieldingCoefficients.RunnerReactionSeconds /
    // LeftBatterFirstStepBonusSeconds）を読む。以前はここに同じ値の複製を持っていた（issue #2198）。
    /// <summary>犠打の構え遅延[s]（早く見せて走り出しが遅れる）。</summary>
    public double SacrificeBuntSquareDelaySeconds { get; init; } = 0.15;
    /// <summary>セーフティ（プッシュ/ドラッグ）の構え遅延[s]（走りながら転がすので小さい）。</summary>
    public double SafetyBuntSquareDelaySeconds { get; init; } = 0.12;
    /// <summary>内野安打 margin→確率の logistic 幅[s]。defenseTime は <see cref="HomePlayResolver.DefenseTimeSeconds"/>
    /// を <see cref="BuntResolver.BuntFielding"/>（物理レース, issue #1092）の実処理点から引く＝封殺と同じモデル。</summary>
    public double BuntInfieldHitTimeScale { get; init; } = 0.30;

    // === バント: ボール球見送り（issue bunt-no-take-on-ball-pitches）===
    // バントサイン中でも、明確なボール球は構えを解いて見送れる（打者の選球眼で変動）。スクイズは対象外
    // （一球で必ずコミットする作戦のため見送りを設けない）。
    /// <summary>ゾーン外に外れた瞬間の見送り基準確率（ゾーン境界ぎりぎりの外れ球での値）。</summary>
    public double BuntTakeBase { get; init; } = 0.20;
    /// <summary>ゾーン外距離[m]あたりの見送り確率の増分（大きく外れるほど見送りやすい）。</summary>
    public double BuntTakeDistanceSlope { get; init; } = 1.2;
    /// <summary>選球眼(Discipline−50, 効き後)あたりの見送り確率の増分。</summary>
    public double BuntTakeDisciplineSlope { get; init; } = 0.006;
    /// <summary>見送り確率の上限（バントの構えに入っている分、完全には見切れない）。</summary>
    public double BuntTakeCap { get; init; } = 0.90;

    // === バント: コース補正・技術/球速/球威連動の失敗率（design-02 §4.3の欠落項の実装,
    // issue bunt-no-take-on-ball-pitches）===
    /// <summary>成功率のコース補正: courseDifficulty[0,1]（StrikeZone.EdgeProximity）あたりの減算。</summary>
    public double BuntCourseSlope { get; init; } = 0.10;
    /// <summary>球威(Stuff)の基準値（この値以下は空振り/小フライへの加算なし。0=平均球速投手の期待値と一致）。</summary>
    public double BuntStuffRefValue { get; init; } = 0.0;
    /// <summary>空振り率の技術傾き（(Bunt−50)あたり減算。上手いほど空振りしにくい）。</summary>
    public double BuntMissSkillSlope { get; init; } = 0.0008;
    /// <summary>空振り率の球速傾き（VelocityPenalty[km/h超過分]あたり加算。SuccessRateの球速補正と共有）。</summary>
    public double BuntMissVelocitySlope { get; init; } = 0.001;
    /// <summary>空振り率の球威傾き（Stuff超過分あたり加算）。</summary>
    public double BuntMissStuffSlope { get; init; } = 0.015;
    /// <summary>空振り率の下限。</summary>
    public double BuntMissFloor { get; init; } = 0.02;
    /// <summary>小フライ率の技術傾き（(Bunt−50)あたり減算）。</summary>
    public double BuntPopSkillSlope { get; init; } = 0.0006;
    /// <summary>小フライ率の球速傾き（VelocityPenaltyあたり加算）。</summary>
    public double BuntPopVelocitySlope { get; init; } = 0.0008;
    /// <summary>小フライ率の球威傾き（Stuff超過分あたり加算）。</summary>
    public double BuntPopStuffSlope { get; init; } = 0.012;
    /// <summary>小フライ率の下限。</summary>
    public double BuntPopFloor { get; init; } = 0.02;

    // === バント: 打球の物理レース（issue #1092）===
    // 強さ（初速）と方向（方位、+X=一塁側/−X=三塁側）を打者のバント技術から引き、既存のゴロ転がりモデル
    // （FieldingResolver.BouncePath）へそのまま通す＝新しい物理式は発明しない（不変条件#1）。処理野手
    // （投手/捕手/一塁手/三塁手）はこの転がりに対する到達レースで決める（BuntResolver.RollFielding）。
    /// <summary>プレースメント品質（0=投手前へ強く・1=ラインぎわへ弱く）の技術連動。(Bunt−50)あたり+shift、
    /// 残りは一様乱数（rng.NextDouble()）が占める＝好打者ほど「良い置きバント」側へ分布が寄る。</summary>
    public double BuntLaunchQualitySkillSlope { get; init; } = 0.004;
    /// <summary>品質への球速の効き（issue #1180）。反応球速がバント基準（<see cref="BuntVelocityRefKmh"/>）を超えた
    /// 1km/hあたり品質を下げる＝速い球ほど強く投手前へ転がる。</summary>
    public double BuntLaunchQualityVelocitySlope { get; init; } = 0.008;
    /// <summary>品質への球威の効き（issue #1180）。その1球の球威が基準（<see cref="BuntStuffRefValue"/>）を超えた
    /// 1あたり品質を下げる。</summary>
    public double BuntLaunchQualityStuffSlope { get; init; } = 0.02;
    /// <summary>方位の下限[deg]（品質0=ほぼ投手正面。design-02座標で+X=一塁側/−X=三塁側）。</summary>
    public double BuntLaunchBearingMinDeg { get; init; } = 5.0;
    /// <summary>方位の上限[deg]（品質1=ファウルラインぎわ）。</summary>
    public double BuntLaunchBearingMaxDeg { get; init; } = 40.0;
    /// <summary>初速の下限[m/s]（品質1=ほぼ死んだバント）。</summary>
    public double BuntLaunchSpeedMinMps { get; init; } = 4.5;
    /// <summary>初速の上限[m/s]（品質0=強い投手前）。</summary>
    public double BuntLaunchSpeedMaxMps { get; init; } = 10.5;
    /// <summary>方位が一塁側（+X）になる基準確率（三塁側との五分）。</summary>
    public double BuntLaunchFirstBaseLineBase { get; init; } = 0.50;
    /// <summary>左打者が一塁側へ置きやすい分の加算（ドラッグバントは一塁線へ出やすい）。</summary>
    public double BuntLaunchLeftBatterFirstBaseLineBonus { get; init; } = 0.15;
    /// <summary>投手のバント処理チャージ係数（issue #1092）。投球フォロースルーの前進量で、
    /// 標準位置（マウンド）からホーム方向へ詰めた分だけ到達レースの起点を前へ出す
    /// （<see cref="Tactics.AlignmentTactics.Adjust"/> の BuntShiftCornerChargeFactor と同じ「チャージ係数」の作法。
    /// 投手は采配のバントシフトに関係なく常に効く＝投球動作自体の前進で、シフトとは独立の物理）。</summary>
    public double BuntPitcherChargeFactor { get; init; } = 0.9;
    /// <summary>
    /// 一塁手・三塁手がバントの構えを見て前へ詰める目標の位置（本塁からの距離[m]・issue #2304）。
    /// すでにそれより前にいる野手は動かない（後ろへは下がらない）。
    /// </summary>
    public double BuntCornerChargeTargetM { get; init; } = 18.1;
    /// <summary>
    /// 一塁手・三塁手が、構えを見てから当たる瞬間までに前へ出られる距離の上限[m]（issue #2388）。足の遅い野手は
    /// 走力×<see cref="Timeline.TimelineBuilder.ContactAt"/> までしか出られない（<see cref="BuntResolver.ChargedStart"/>）。
    /// バントが見込める場面は、バントシフト（<see cref="Tactics.TacticsCoefficients.BuntShiftCornerChargeFactor"/>）で
    /// 投球の前から約24mに立つので、この距離で目標に届く。
    /// </summary>
    public double BuntCornerChargeMaxRunM { get; init; } = 6.0;
    /// <summary>
    /// スクイズの本塁の勝負の偏り（issue #2304・<see cref="HomePlayResolver.SqueezeHomeParams"/>）。0.5＝投手を実物の位置に戻したあとも、
    /// これまでと同じ刺され方（バント技術70・打球ありで、三塁走者の走力1で約18%・30で約6%・50で約2%・99で0%）。
    /// </summary>
    public double SqueezeHomeSuccessBias { get; init; } = 0.5;
    /// <summary>捕手がバントへ反応するときの追加遅延[s]（しゃがみ姿勢から立つ・マスクを外す。
    /// <see cref="Fielding.FieldingCoefficients.PitcherFieldingReactionPenaltySeconds"/>の投手版と対の、捕手版）。</summary>
    public double BuntCatcherFieldingReactionPenaltySeconds { get; init; } = 0.72;
    /// <summary>バントを素手で処理する手間[s]（issue #1092）。到達（距離÷走力＋反応遅延）そのものは
    /// 通常のゴロ処理と同じ式だが、バントは転がりが弱く・グラブでなく素手で拾って握り直す分、
    /// 捕ってから送球に移れるまでが通常のゴロより長い。全処理野手・全方向に一律で加算（既存の
    /// <see cref="Fielding.FieldingCoefficients.InfieldHandleJitterMeanSeconds"/>等と同じ「捕球は一瞬では
    /// 終わらない」という既存の考え方を、バント特有の手間として明示した1項。実測して校正する。</summary>
    public double BuntBarehandPenaltySeconds { get; init; } = 0.12;
    /// <summary>前の走者を狙う判断のしきい値（オーナー決定2026-11-17）: 封殺のsafe確率がこれ未満のときだけ
    /// 前の走者を狙い、それ以外は一塁で確実に1つ取る。</summary>
    public double BuntForceOutLeadRunnerSafeThreshold { get; init; } = 0.35;

    // === バント: 小フライ・一塁走者の封殺（フォースアウト, issue bunt-no-take-on-ball-pitches）===
    // 小フライの処理（PopFieldedPoint等）は上の物理レースと無関係（常に捕手が捕る簡略化を維持）。
    /// <summary>バント処理野手の代表送球速度[m/s]（小フライからのライナー併殺でのみ使う代表値。
    /// 誰が処理したか特定しない簡略化＝小フライは常に捕手が捕る前提と同じ抽象レベル）。</summary>
    public double BuntFielderThrowSpeedMps { get; init; } = 30.0;
    /// <summary>バント処理野手の代表守備力（握り替え倍率の算出用。50=倍率×1.0。小フライ専用、上記と同じ理由）。</summary>
    public double BuntFielderFieldingLevel { get; init; } = 50.0;
    /// <summary>一塁走者がバントを読んでから二塁へ走り出す追加スタート遅延[s]（DoublePlayR1StartDelaySeconds
    /// より短い＝バントは事前に構えが見えるぶん、通常のゴロより早く動ける）。</summary>
    public double BuntForceR1StartDelaySeconds { get; init; } = 0.15;
    /// <summary>二塁走者（1・2塁時）がバントを読んでから三塁へ走り出す追加スタート遅延[s]。一塁走者と同じ
    /// 事前の構えの見えやすさを仮定し、既定値は<see cref="BuntForceR1StartDelaySeconds"/>と同値（実測前の第一推定）。
    /// 三塁封殺（<see cref="BuntResult.ForceOutAtThird"/>）は既存の<see cref="HomePlayResolver.ThirdForceParams"/>
    /// （Q31・BaserunningCoefficients.ThirdForceTagSeconds等）をそのまま使う＝新しい走者物理式は書かない。</summary>
    public double BuntForceR2StartDelaySeconds { get; init; } = 0.15;
    /// <summary>三塁走者（満塁時）がバントを読んでから本塁へ走り出す追加スタート遅延[s]。R1/R2と同じ
    /// 事前の構えの見えやすさを仮定し、既定値は同値（実測前の第一推定）。本塁封殺
    /// （<see cref="BuntResult.ForceOutAtHome"/>）は既存の<see cref="HomePlayResolver.HomeForceParams"/>
    /// （Q31）をそのまま使う＝新しい走者物理式は書かない。</summary>
    public double BuntForceR3StartDelaySeconds { get; init; } = 0.15;

    // === バント: 小フライからのライナー併殺（design-09「小フライ併殺」, issue bunt-no-take-on-ball-pitches）===
    // バント構えは一塁走者が事前に大きめの二次リードを取る（＝通常打球の StartType.Contact と同じ前提）ため、
    // 小フライを野手が捕った瞬間に一塁へ戻れるかの時間の勝負（DoubledOffResolver, 設計書12 §4 G2）に懸ける。
    // 捕球点・処理野手の送球速度・守備力は既存のバント処理点（BuntFielderThrowSpeedMps等）を再利用し、
    // 新しい走者物理式は書かない。二塁封殺等とは独立の判定＝乱数は小フライ確定後にのみ追加で1回消費する。
    /// <summary>小フライの落下点Z座標[m]（本塁からの深さ。X=0固定＝真後ろ）。TimelineBuilder の絵と共有する
    /// 単一ソース（旧: TimelineBuilder 内の private const。BuntFieldedZM 等と同じ「判定＝絵」原則）。</summary>
    public double BuntPopFieldedZM { get; init; } = 3.0;
    /// <summary>接触から小フライ捕球までの滞空時間[s]。TimelineBuilder の絵と共有する単一ソース。</summary>
    public double BuntPopHangSeconds { get; init; } = 0.55;

    // === スクイズ: 三塁走者のスタート（走力連動, issue bunt-no-take-on-ball-pitches）===
    // 送球先が本塁になる以外は上のバント処理点をそのまま流用する（HomePlayResolver.HomeParams は既存の
    // タッチ秒・バイアス・幅をそのまま使うので新規係数はスタート遅延1つだけで済む）。
    /// <summary>三塁走者がスクイズのバントを見てからスタートする遅延[s]。投球と同時に走り出すため、
    /// 通常の走塁反応（HomeRunnerReactionIntercept等）よりかなり短い。</summary>
    public double SqueezeThirdRunnerStartDelaySeconds { get; init; } = 0.05;

    /// <summary>スクイズで守備が本塁へ投げる判断のしきい値（issue #1258）。三塁走者の「セーフになる確率」が
    /// これ未満のときだけ本塁へ投げる＝その1本でアウトを取りに行く（打者は一塁で生きる）。以上なら走者は
    /// 間に合うので一塁側の処理だけを行い、走者は無条件で生還する。守備は送球先を1つだけ選ぶ（二重送球をしない）。
    /// 2アウトではさらに、一塁側よりアウトにしやすいときだけ本塁へ投げる（<see cref="SqueezeResolver.ThrowsHome"/>・issue #3538）。</summary>
    public double SqueezeHomeThrowSafeThreshold { get; init; } = 0.90;

    // === 本塁クロスプレー（バックホーム憤死, 設計書12 §3, F2）===
    // 走塁 §4.1 と同じ時間の勝負を本塁で解く。走者(走力＋走塁判断) vs 外野処理＋中継＋タッチ。
    /// <summary>本塁生還を狙う走者の判断遅延[s] = Intercept − 走塁判断×Slope。</summary>
    public double HomeRunnerReactionIntercept { get; init; } = 0.55;
    public double HomeRunnerReactionSlope { get; init; } = 0.004;
    /// <summary>本塁を狙う走者・タッチアップ走者のスタート遅延の下限[s]。</summary>
    public double HomeRunnerStartDelayFloorSeconds { get; init; } = 0.10;
    /// <summary>塁上の二次リード分の距離短縮[m]（残り塁間距離から差し引く）。</summary>
    public double HomeLeadDistanceM { get; init; } = 3.5;
    /// <summary>
    /// 塁上の走者のトップスピード係数（Issue #316）。リードを取って動き出している走者は
    /// 静止スタートより速い。打者走者側の <c>FieldingCoefficients.RunningTopSpeedFactor</c> と同値。
    /// </summary>
    public double RunnerTopSpeedFactor { get; init; } = 1.15;
    /// <summary>
    /// 塁上の走者がベースを1つ回るたびの損失[s]（Issue #316）。払うのは**目標塁の手前で回る塁**の数
    /// （三塁→本塁は0回、二塁→本塁は三塁を回るので1回）。
    /// 打者走者側の <c>FieldingCoefficients.BaseTurnSeconds</c> と同値。
    /// </summary>
    public double RunnerBaseTurnSeconds { get; init; } = 0.30;
    /// <summary>外野手の捕球→送球（グラブ離し）[s]。</summary>
    public double OutfieldTransferSeconds { get; init; } = 0.60;
    /// <summary>
    /// 外野で処理した球を本塁へ投げるときの、外野手の捕球→送球[s]（issue #1870 案A・2026-12-09 オーナー決定）。
    /// 本塁レース（<see cref="HomePlayResolver.HomeParams"/>）でだけ <see cref="OutfieldTransferSeconds"/> の代わりに使う。
    /// 塁打数の判定が同じ外野手に使う秒（拾い上げ 0.30＋握り替え 0.70＝<c>ExtraBaseResolver.ReadySeconds</c>）に揃えた。
    /// 三塁・内野の本塁送球は使わない（タッチアップは #2225 から使う）。延ばした 0.40 秒は <see cref="OutfieldHomeSuccessBias"/> で
    /// 校正項から引く＝判定の margin は変わらない（守備50のとき）。
    /// </summary>
    public double HomeThrowHoldSeconds { get; init; } = 1.00;
    /// <summary>
    /// ゴロの単打で、0・1アウトの二塁走者（フォースでない）が打球を見極めてから走り出すまでの遅れ[s]（issue #2333・
    /// 2026-12-13 オーナー決定 案A）。左翼・中堅へ抜けるゴロは走者の前を通る＝内野を抜けるのを見てから走る。
    /// 2アウトは打った瞬間に走る（0）。フライ・ライナーは <see cref="FlyRunnerRead"/>（#1130）が別に読む。
    /// </summary>
    public double GroundSingleSecondRunnerReadSeconds { get; init; } = 0.50;
    /// <summary>右翼へ抜けるゴロの同じ遅れ[s]（走者の後ろを通る＝見極めが短い）。issue #2333。</summary>
    public double GroundSingleSecondRunnerReadRightSeconds { get; init; } = 0.15;
    /// <summary>中継（カットマン）の握り替え[s]。</summary>
    public double RelayTransferSeconds { get; init; } = 0.55;
    /// <summary>中継野手の送球速度[m/s]（リーグ平均内野肩）。</summary>
    public double RelayThrowSpeedMps { get; init; } = 32.0;
    /// <summary>カットマンの立ち位置（本塁からの距離割合。0.5=中間）。</summary>
    public double CutoffFractionFromHome { get; init; } = 0.5;
    /// <summary>
    /// 直接返球の距離減衰[s/m²]（issue #1862案B）。長い送球は失速してバウンドする＝単純な距離÷肩より
    /// 遅くなる分を、**内野の外（<see cref="Field.FieldGeometry.OutfieldBoundaryM"/>＝46m）を超えた分の距離**
    /// の2乗に比例する遅れとしてモデル化する（到達 = 距離÷肩×(1＋max(0,距離−46)×この値)）。
    /// 46m以下（内野・バント処理点・併殺の転送など）は従来どおり距離÷肩と完全一致＝この減衰は
    /// 外野からの長い返球にだけ効く。<see cref="Fielding.FieldingCoefficients.ThrowDistanceDragPerM"/>＝
    /// 内野ゴロ→一塁送球の距離減衰とは別物（あちらは全距離に掛かる・短い距離向けの別値）。
    ///
    /// <para>旧実装は <c>CutoffThrowSeconds</c>（外野手が中継を挟まず投げ切れる時間、肩の速さ×この秒数が
    /// 中継に入る距離というしきい値の決め打ち）で中継/直接を分けていた。等速直線・距離減衰なしの送球モデルに
    ///「遠い球はバウンドする」という物理が無かったため、しきい値をまたいだ瞬間の損失が**強肩ほど大きい**
    /// （実測: Arm20 で +0.41s に対し Arm99 は +0.71s）という実際の野球と逆の副作用があった。
    /// この減衰を導入することで <see cref="HomePlayResolver.NeedsRelay"/> はしきい値の決め打ちをやめ、
    /// 「直接（減衰込み）と中継のうち速い方」を**比較して**選べるようになる＝中継も消滅しない
    /// （減衰項は距離の2乗で伸びるため、どの肩でも十分遠ければ中継が直接を上回る）。</para>
    ///
    /// <para>この減衰は「同じ肩が投げる本物の送球」（直接返球・中継の1本目）にだけ掛ける。中継の2本目
    /// （カットマン→送球先）は半分の距離に割った時点で「バウンドしない長さ」に収まるとみなし減衰を掛けない
    /// （<see cref="HomePlayResolver.ResolveThrowPath"/>）。</para>
    ///
    /// <para>0.010 は直接と中継の境目が Arm20≈64m／Arm50≈71m／Arm80≈78m／Arm99≈83m になる値
    /// （オーナー決定 2026-12-01）。弱肩は単打の典型（60〜70m）で中継、強肩は直接＝Issue #526 の考え方を保つ。
    /// 実物のデータでの裏付けは無い。</para>
    /// </summary>
    public double HomeThrowDistanceDragPerM { get; init; } = 0.010;

    // 本塁への悪送球（外野/中継→本塁、内野ゴロの本塁送球の送球エラー, 2026-08-30）。守備が本塁で間に合う（憤死になる）
    // 場面でのみ引く＝「アウトのはずが悪送球でセーフ」の分岐。三塁・併殺の転送・戻し送球・バントの封殺の送球は、
    // それぞれ下の基準確率を持つ（issue #2327・判断事項②B）。
    /// <summary>本塁への悪送球の基準確率（塁へ投げた野手の送球精度=50時。中継なら中継の野手・issue #2360）。
    /// issue #2327（2026-12-13）で 0.0343→0.12（本塁の悪送球を失策として記録するのに合わせ、1試合約0.04個）。</summary>
    public double RelayThrowErrorBaseProb { get; init; } = 0.12;
    /// <summary>送球精度(ThrowAccuracy−50)あたりの悪送球確率の減少幅。本塁・三塁・併殺の転送・戻し送球・バントの封殺の送球が共有する
    /// （issue #2360 で RelayThrowErrorAccuracySlope から改名＝本塁の中継だけの係数ではない）。</summary>
    public double WildThrowAccuracySlope { get; init; } = 0.004;
    /// <summary>
    /// 外野から三塁への送球（単打の一塁→三塁の勝負）の悪送球の基準確率（送球精度50。issue #2327・判断事項②B）。
    /// 勝負に使った逸れと閾値を比べる（乱数を足さない）。逸れたら走者は三塁に生き、残る走者と打者が1つずつ進む。
    /// 精度の傾きは <see cref="WildThrowAccuracySlope"/> を共有する。
    /// </summary>
    public double ThirdThrowErrorBaseProb { get; init; } = 0.03;
    /// <summary>
    /// 走者が勝った本塁の勝負でも送球が逸れる確率（精度50。issue #2327）。逸れたら残る走者と打者が1つずつ進み、送球者に失策。
    /// 既定 0＝使わない（試合の本塁の悪送球は「刺せるはずだった送球」だけ＝<see cref="RelayThrowErrorBaseProb"/>）。
    /// 撮影用の強制発動（<c>ForcedOutcome.WildThrowHome</c>）が 1.0 にして、場面のシードによらず悪送球の絵を出す。
    /// <para>バランス係数ではない＝data/coefficients.yaml には載せず、YAML からも読まない（issue #2360。正値にすると
    /// 「走者が勝っても逸れる」別の仕様が入る）。0 以外にするのは強制発動とテストだけ。</para>
    /// </summary>
    public double WildThrowOnSafeHomeRaceProb { get; init; } = 0.0;
    /// <summary>
    /// 併殺の転送（二塁→一塁）の悪送球の基準確率（ピボットの送球精度は #2360 で配線済み＝転送したピボットの ThrowAccuracy を渡す。issue #2327 A2・判断事項②B）。
    /// 転送に使った逸れで決める（乱数を足さない）。逸れたら打者は一塁に生き、二塁が空いていれば二塁へ。失策はピボットへ。
    /// </summary>
    public double DoublePlayPivotThrowErrorBaseProb { get; init; } = 0.025;
    /// <summary>
    /// フライで飛び出した走者への戻し送球の悪送球の基準確率（精度50。issue #2327 A2）。逸れたら走者は塁に生き、次の塁が空いていれば進む。
    /// </summary>
    public double DoubledOffThrowErrorBaseProb { get; init; } = 0.02;
    /// <summary>
    /// 送りバントで前の走者を刺しにいった封殺の送球（二塁・三塁・本塁）の悪送球の基準確率（精度は処理した野手。issue #2327 A4・判断事項②B）。
    /// 封殺の勝負に使った逸れで決める（乱数を足さない）。逸れたら走者も打者も全員生き、さらに1つずつ進む（打者は二塁まで）。
    /// スクイズの送球には使わない。
    /// </summary>
    public double BuntForceThrowErrorBaseProb { get; init; } = 0.03;

    // === 送球の逸れ（本塁/中継・併殺/バント封殺の各送球へ一般化, issue #858）===
    // HomePlayResolver.ResolveThrowPath/DefenseTimeSeconds が併殺（BaserunningModel.ResolveDoublePlay）・
    // 犠飛タッチアップ・一塁→三塁/二塁→三塁の進塁打・バントの封殺を含む全ての送球が通る単一経路
    // （HomePlaySituation.ThrowerThrowAccuracyから決まるσ）。既存の悪送球ロール（上の
    // RelayThrowErrorBaseProb/WildThrowAccuracySlope）は確率係数としてそのまま残し、
    // 判定の形だけ ThrowScatterModel.WildThresholdCmForProbability で閾値へ統合する（HomePlayResolver.IsWildThrow）。
    /// <summary>横の逸れ1cmあたり追加される秒（寄る・足が離れる分）。盗塁送球の半分
    /// （<see cref="StealThrowScatterLateralSecPerCm"/> の半分・#858 の帯の校正。経緯は YAML の throw_scatter_lateral_sec_per_cm）。</summary>
    public double ThrowScatterLateralSecPerCm { get; init; } = 0.00075;
    /// <summary>浮いた（高い）逸れ1cmあたり追加される秒（ミットを下ろす分）。</summary>
    public double ThrowScatterHighSecPerCm { get; init; } = 0.0005;
    /// <summary>低い（ショートバウンド側）逸れ1cmあたり追加される秒（捕り直す分。高い側より重い）。</summary>
    public double ThrowScatterShortHopSecPerCm { get; init; } = 0.0015;
    /// <summary>受け手Catching(-50)あたりの遅れ縮小の傾き。既定の受け手は league average
    /// （Catching50＝恒等）＝本塁・各塁をカバーする個別の受け手は特定しない（帯への影響をゼロに保つための
    /// 意図的な簡略化, issue #858）。</summary>
    public double ThrowScatterCatchingReliefSlope { get; init; } = 0.004;
    /// <summary>遅れ縮小倍率の下限（最速側クランプ）。</summary>
    public double ThrowScatterCatchingReliefMinFactor { get; init; } = 0.60;

    // 送球逸れの回収レース（design-12 §3.8, 2026-08-30）。悪送球が確定した後、逸れ幅→回収ロスを
    // 守備所要時間へ加算してもう一度同じ時間勝負を評価する（拾い直しが間に合えばアウトのまま）。
    /// <summary>悪送球1本あたりの逸れ幅の標準偏差[m]（半正規分布からサンプル）。バックホーム/中継は
    /// 距離が長いぶん内野送球より逸れが大きくなりうるため独立の値を持つ（<c>FieldingCoefficients</c>の同名値とは別）。</summary>
    public double WildThrowScatterSigmaM { get; init; } = 3.0;
    /// <summary>回収に動き出すまでの反応遅延[s]（受け手・バックアップ共通）。</summary>
    public double RecoveryReactionSeconds { get; init; } = 0.30;
    /// <summary>回収に動く野手のスプリント速度[m/s]（個別Player情報が届いていないため平均的な値の定数。
    /// 受け手・バックアップ共通）。返球速度は<see cref="RelayThrowSpeedMps"/>（リーグ平均内野肩）を流用する。</summary>
    public double RecoverySprintSpeedMps { get; init; } = 6.5;

    /// <summary>本塁でのタッチ[s]（捕手がグラブを走者へ下ろすまでの遅れ。本塁は捕手のブロック体勢が絡むぶん
    /// 他塁よりやや長め）。issue #1139: 0.10→0.28（フォース・従来の0.10〜0.12と区別）。
    /// <see cref="HomeSuccessBias"/> と <see cref="TagUpSuccessBias"/>（本塁を共有）を増分(0.16)ぶん差し引いて
    /// margin（＝帯）を不変に保つ（#316と同じ作法）。
    /// issue #1870 案C（2026-12-09 オーナー決定）: 0.28→0.45（ブロック・スイープタッチの現実の長さ 0.4〜0.5 の中央）。
    /// 増分(0.17)を <see cref="HomeSuccessBias"/>・<see cref="OutfieldHomeSuccessBias"/>・<see cref="TagUpSuccessBias"/>
    /// から同じだけ引いて margin は不変。絵の矛盾ガードも球の到着でなくタッチ完了（到着＋この秒）で見る。</summary>
    public double HomeTagSeconds { get; init; } = 0.45;
    // 本塁への送球の横のずれと、捕ってタッチし終えるまでの秒（issue #3550・2026-12-31 オーナー決定・HomeTagModel）。安打・内野ゴロ・
    // タッチアップの本塁のタッチだけが使う。平均はおよそ HomeTagSeconds（0.45秒）になる。スクイズ・フォースは HomeTagSeconds のまま。
    /// <summary>送球精度50の、横のずれの標準偏差[度]。外野の平均61mから約1.6m。</summary>
    public double HomeThrowMissAngleDeg { get; init; } = 1.5;
    /// <summary>タッチの位置にぴったり届いた球の、捕ってからタッチし終えるまで[s]。</summary>
    public double HomeTagOnTargetSeconds { get; init; } = 0.20;
    /// <summary>体を動かさずにグラブが届く横の幅[m]。</summary>
    public double HomeTagGloveReachM { get; init; } = 0.6;
    /// <summary>届く幅いっぱいで捕ったとき、タッチへ戻すまでに余分にかかる秒[s]（内側は幅に比例）。</summary>
    public double HomeTagReachSeconds { get; init; } = 0.20;
    /// <summary>届く幅より外で捕ったとき、捕手がタッチへ戻る速さ[m/s]。</summary>
    public double HomeTagReturnMps { get; init; } = 8.0;
    /// <summary>三塁線の側へずれた球の、横のずれでかかる秒に掛ける倍率（走者が来る側＝戻らずに触れる）。</summary>
    public double HomeTagThirdSideFactor { get; init; } = 0.5;
    /// <summary>高い球で余分にかかる秒[s/cm]（ミットを下ろす）。</summary>
    public double HomeTagHighSecPerCm { get; init; } = 0.002;
    /// <summary>低い球（ショートバウンド）で余分にかかる秒[s/cm]（捕り直す）。</summary>
    public double HomeTagLowSecPerCm { get; init; } = 0.006;
    /// <summary>margin→生還確率の logistic 幅[s]。</summary>
    public double HomeMarginScale { get; init; } = 0.25;
    /// <summary>生還確率バイアス[s]（憤死頻度・得点帯を現実値へ寄せる校正項）。
    /// 走者物理の保守性をこの秒オフセットで吸収する。
    /// Issue #316 で走者の加速ランプ（トップスピード係数）をモデル化し、三塁→本塁が 0.43s 速くなったため、
    /// 吸収していたぶんを差し引いて 2.00 → 1.57（実測に合わせたのではなく、直した秒数をそのまま引いた値）。
    /// Issue #1139 で <see cref="HomeTagSeconds"/> を 0.12→0.28（+0.16）にした分をさらに差し引いて 1.57 → 1.41
    /// （同じ作法＝直した秒数をそのまま引く。margin は不変＝帯は動かない）。
    /// Heavy 実測: 本塁憤死 0.324–0.338/試合・得点 6.64–6.66/チーム（いずれも帯内）。
    /// issue #1870 案C で <see cref="HomeTagSeconds"/> を 0.28→0.45（+0.17）にした分を引いて 1.41 → 1.24（同じ作法）。</summary>
    public double HomeSuccessBias { get; init; } = 1.24;
    /// <summary>
    /// 外野で処理した球の本塁レースの校正項[s]（issue #1870 案A）。<see cref="HomeSuccessBias"/> から、
    /// 外野手の持ち替えを <see cref="HomeThrowHoldSeconds"/> へ延ばした分（1.00−0.60＝0.40）を引いた値。
    /// 内野ゴロの本塁・スクイズは <see cref="HomeSuccessBias"/> のまま（2026-12-09 オーナー決定＝外野専用に分ける）。
    /// 案C のタッチ秒の増分(0.17)も同じく引いて 1.01 → 0.84。
    /// 2026-12-31 オーナー決定「本塁のアウトを増やす」: 0.84 → 0.64。<b>ここまでと違い、判定を変える 0.2秒</b>。外野からの返球だけ（内野ゴロの本塁・
    /// スクイズは変えない）。送る走者の数は変えないよう、安打の送りの閾値（<see cref="Tactics.TacticsCoefficients.SendHomeOnHitMinSuccess"/> ほか）を同じ秒だけ緩めた。
    /// issue #3680: 0.64 → 0.45。外野手の脚と転がりを実際に近づけて拾うのが約0.2秒遅くなった分だけ、走者へのおまけを減らした
    /// （単打で二塁から還る割合の目標 5/6/8割と、本塁のアウト 約0.44/試合を保つ）。
    /// </summary>
    public double OutfieldHomeSuccessBias { get; init; } = 0.45;
    /// <summary>ゴロ凡打で三塁走者が本塁を狙う際の追加スタート遅延[s]（G1, 設計書12 §4）。
    /// ヒットの走者(既に進行中)と違い、打球を読んでから走り出すぶん遅い＝内野前進で刺せる余地を作る。
    /// 1.55 で「内野前進は生還率を抑える(通常より下)＝AIの前進判断が正しく報われる」。</summary>
    public double HomeGrounderStartDelaySeconds { get; init; } = 1.55;
    /// <summary>内野が普通の守備位置のとき、ゴロで三塁走者が本塁へ走り出すまでの遅れ[s]（issue #3520）。前進守備の
    /// <see cref="HomeGrounderStartDelaySeconds"/> と分ける＝内野が前に来ていなければ、走者は早く走り出せる。</summary>
    public double HomeGrounderNormalDepthStartDelaySeconds { get; init; } = 0.90;

    /// <summary>ゴロで三塁走者が本塁へ走り出すまでの遅れ[s]を、内野の守備位置から決める。判定と絵が必ずこの1つを読む（issue #3520）。</summary>
    public double HomeGrounderDelayFor(Tactics.DefenseDepth infield)
        => infield == Tactics.DefenseDepth.In ? HomeGrounderStartDelaySeconds : HomeGrounderNormalDepthStartDelaySeconds;
    /// <summary>通常守備（G1）で三塁走者の生還見込み（P_r3_safe）がこれを超えたら、守備は本塁を狙わず
    /// 一塁で確実に打者を取る（1点は渡すが追加アウトのリスクを負わない。issue #1788・design-12 §4.6）。
    /// 前進（<see cref="HomeGrounderStartDelaySeconds"/> と同じ送り判定だが本塁投げが常時＝このノブ自体を
    /// 持たない）と違い、通常守備の送球は前進より長く、見込みが薄い本塁勝負は「併殺を狙わず一塁のみ」
    /// （<see cref="DoublePlayAttemptMinRelaySuccess"/>）と同じ考え方。これ以下なら本塁へ投げて勝負する。
    /// Heavy の得点帯・本塁憤死帯で校正するノブ（他の係数は動かさない）。</summary>
    public double NormalDepthHomeThrowMaxRunnerSuccess { get; init; } = 0.70;

    // === 本塁でのダブルタッチアウト（issue #984, OPEN-QUESTIONS Q27選択肢2, 監督決定2026-11-15）===
    // 本塁で1人目を刺した直後、同じボールを持った捕手がそのまま2人目にもタッチできるかを物理層で解く。
    // 新しい送球は引かない（同じ球）＝守備所要は「1人目のタッチ完了時刻＋タッチの切り替え秒」だけ
    // （<see cref="HomePlayResolver.ResolveDoubleTagAtHome"/>）。1プレー1送球(outThrowUsed)の例外で、
    // 本塁の2人目だけこの経路を通る（他塁で送球を使った後続は従来どおり無条件生還）。
    /// <summary>1人目のタッチ完了から2人目へタッチを切り替えるまでの秒[s]（同じボール・新しい送球なし）。</summary>
    public double HomeDoubleTagSeconds { get; init; } = 0.25;
    /// <summary>2人目タッチの到達確率バイアス[s]（校正項。margin→確率の幅は本塁レースの <see cref="HomeMarginScale"/> を共有）。
    /// 既定0.0＝物理のみ。本塁レースの <see cref="HomeSuccessBias"/> は流用しない: あちらは絵の側で送球の到達を
    /// ずらして吸収できる（<c>GuardAgainstVerdict</c>）が、2人目には新しい送球が無く、捕手は1人目のタッチの時刻に
    /// 本塁で球を持って立っている＝バイアスを足すと「捕手が待っているのに1秒以上遅れて還った」絵になる。</summary>
    public double HomeDoubleTagSuccessBias { get; init; } = 0.0;

    // === 三塁への進塁レース（単打の一塁→三塁, Issue #89, 設計書12 §3.5/§4.6）===
    // 本塁と同じ「走者(走力＋走塁判断) vs 外野処理＋中継＋三塁送球」を三塁ベースで解く。
    // 走者反応・二次リード・外野処理/中継の各係数は本塁と共有し、塁固有はタッチ・バイアス・幅の3つだけ分離する。
    /// <summary>三塁でのタッチ[s]（ベースタッチでなく、実際に走者へグラブを下ろす遅れ。フォース
    /// <see cref="ThirdForceTagSeconds"/> と区別）。issue #1139: 0.10→0.22（+0.12）。
    /// <see cref="ThirdSuccessBias"/> と <see cref="TagUpThirdSuccessBias"/>（三塁を共有）を増分ぶん差し引いて
    /// margin（＝帯）を不変に保つ（#316と同じ作法）。</summary>
    public double ThirdTagSeconds { get; init; } = 0.22;
    /// <summary>三塁到達 margin→確率の logistic 幅[s]。本塁より広め＝打球の深さ・外野の肩が
    /// 送り/自重の境界を跨ぐよう感度を持たせる（Issue #89 の主眼）。</summary>
    public double ThirdMarginScale { get; init; } = 0.30;
    /// <summary>三塁到達確率バイアス[s]（一塁→三塁の到達率・三塁憤死頻度を現実値へ寄せる校正項）。
    /// 走者物理の保守性を吸収する。
    /// Issue #316 で加速ランプとベースを回る損失をモデル化し、一塁→三塁が 0.62s 速くなったため、
    /// 吸収していたぶんを差し引いて 1.50 → 0.88（直した秒数をそのまま引いた値）。
    /// Issue #1139 で <see cref="ThirdTagSeconds"/> を 0.10→0.22（+0.12）にした分をさらに差し引いて 0.88 → 0.76
    /// （同じ作法。margin は不変＝帯は動かない）。
    /// Heavy 実測: 三塁憤死 0.219–0.239/試合＝#316 前（0.222–0.234）とほぼ同値に戻る。</summary>
    public double ThirdSuccessBias { get; init; } = 0.76;
    /// <summary>
    /// 外野で処理した球の三塁到達バイアス[s]（issue #3680）。外野手の持ち替えを 0.60秒（<see cref="OutfieldTransferSeconds"/>）から、
    /// 絵と同じ 1.00秒（<see cref="HomeThrowHoldSeconds"/>）へ揃えた分 0.40秒を <see cref="ThirdSuccessBias"/> から引いた値。
    /// </summary>
    public double OutfieldThirdSuccessBias { get; init; } = 0.36;
    /// <summary>
    /// 単打で三塁を狙う一塁走者の出足[s]（issue #3680）。打つ瞬間には第二リードで動き始めているので、止まった所から反応する
    /// 計算（<see cref="HomeRunnerReactionIntercept"/>）よりこの秒だけ早く走り出す。落ちるか見て待つ走者・早くスタートした走者には足さない。
    /// </summary>
    public double FirstToThirdJumpSeconds { get; init; } = 0.30;

    // === ゴロ凡打の進塁打レース（二塁→三塁, Issue #318, 設計書12 §3.5）===
    // ゴロ凡打×二塁走者あり×一塁走者なし×三塁空きの1場面（＝典型的な進塁打）を 18%固定テーブル
    // （ProductiveOutAdvanceProb）から「捕球点→三塁の物理レース」へ置換する。守備は幾何（P_direct）で
    // 「一塁を取る/一塁を捨てて三塁へ直接投げる/走者は自重」を選ぶ。走者の式は本塁・三塁と共有し新設しない。
    /// <summary>ゴロを読んでから走り出す追加スタート遅延[s]（G1のゴロ本塁レース HomeGrounderStartDelaySeconds=1.55
    /// より短い＝進塁は生還ほど慎重に見極めない）。</summary>
    public double GrounderAdvanceStartDelaySeconds { get; init; } = 0.90;
    /// <summary>進塁先（三塁）でのタッチ[s]（<see cref="ThirdTagSeconds"/> と同軸）。issue #1139: 0.10→0.22
    /// （+0.12）。<see cref="AdvanceSuccessBias"/> を増分ぶん差し引いて margin（＝帯）を不変に保つ。</summary>
    public double AdvanceTagSeconds { get; init; } = 0.22;
    /// <summary>進塁到達 margin→確率の logistic 幅[s]（三塁レースと同軸）。</summary>
    public double AdvanceMarginScale { get; init; } = 0.45;
    /// <summary>進塁到達確率バイアス[s]（校正項）。帯校正はこの1本だけで行う（Issue #318）。
    /// Issue #1139 で <see cref="AdvanceTagSeconds"/> を +0.12 にした分を差し引いて 0.00 → −0.12（margin不変）。</summary>
    public double AdvanceSuccessBias { get; init; } = -0.12;
    /// <summary>一塁手の転送握り替え[s]（一塁を取ってから三塁へ転送する経路 P_relay 用。
    /// <see cref="RelayTransferSeconds"/> と同軸）。</summary>
    public double AdvanceRelayTransferSeconds { get; init; } = 0.55;

    // === 併殺の物理レース（内野ゴロ×一塁走者, Issue #369, 設計書12 §2）===
    // 13%固定テーブル（DoublePlayProb）を二段の秒勝負へ置換する: ①捕球点→二塁の封殺が間に合うか（P_force2）
    // ②二塁→一塁の転送（ピボット）が間に合うか。守備は幾何で3分岐を純関数で選ぶ:
    // A) 二塁封殺が間に合わない（一塁走者が二塁へ到達しそう）→ 一塁を取る（打者アウト＝従来のフォールバック）／
    // B) 二塁は取れるが転送が間に合わない → 野選（二塁封殺＋打者一塁生存）／ C) 二塁も一塁も取れる → 併殺。
    // 走者所要は本塁・三塁レースと同じ HomePlayResolver 経由（新しい走者の式は書かない, 不変条件#1）。
    // 方向性・深さは係数でなく幾何から創発する（二遊間の浅いゴロは二塁が近い＝封殺容易＋転送短＝併殺／
    // 三遊間の深いゴロや一塁側のゴロは二塁が遠い＝封殺困難＝一塁のみ／快足打者は転送を上回る＝野選）。
    /// <summary>一塁走者がゴロを読んでから二塁へ走り出す追加スタート遅延[s]（RunnerContext の反応に上乗せ。
    /// フォース走者は打球を見てから走るぶん、盗塁のような好スタートは切れない）。</summary>
    public double DoublePlayR1StartDelaySeconds { get; init; } = 0.30;
    /// <summary>二塁封殺のタッチ/捕球[s]。フォース（塁に触れるだけ）なので、走者へ実際にタッチする
    /// <see cref="ThirdTagSeconds"/> 等（issue #1139 で 0.22〜0.28 へ分離）より短いまま 0.10 を保つ。</summary>
    public double SecondForceTagSeconds { get; init; } = 0.10;
    /// <summary>二塁封殺 margin→到達確率の logistic 幅[s]（三塁・進塁レースと同軸＝打球の深さ・肩を効かせる）。</summary>
    public double SecondForceMarginScale { get; init; } = 0.45;
    /// <summary>二塁封殺 到達確率バイアス[s]（校正項。一塁走者物理の保守性を吸収する）。</summary>
    public double SecondForceSuccessBias { get; init; } = 0.00;
    /// <summary>一塁走者の二塁到達見込み（P_r1_safe）がこれを超えたら守備は封殺自体が不可＝一塁を取る（分岐A）。
    /// 内野ゴロの二塁封殺は短い送球で走者(≈3.5s)に先着するのが通常＝この分岐Aは俊足走者/深い右方向ゴロ等の稀ケース。</summary>
    public double DoublePlayForceMaxRunnerSuccess { get; init; } = 0.60;
    /// <summary>二塁封殺は間に合うが、二塁→一塁の転送で打者を刺せる見込み（P_relay_out）がこれ未満なら
    /// 守備は併殺を狙わず「確実な一塁アウト」を取る（分岐A＝打者一塁アウト＋一塁走者は二塁へ）。
    /// ＝ルーティンなゴロ凡打（進塁打）と併殺狙いを分ける境界。高いほど併殺を狙わず一塁のみが増える。
    /// 野選（二塁封殺＋打者生存）は「併殺を狙った末に転送が僅かに間に合わなかった残差」として出る。
    /// 0.80→0.55（issue double-play-attempt-threshold, 2026-08-18）: 0.80 では見込み6〜8割の併殺まで一塁へ逃げ、
    /// 一塁走者あり内野ゴロの半分で走者を二塁へ進めていた（実測: 一塁のみ 60%／併殺 17%）。実物の内野は封殺が
    /// 取れる限りまず二塁へ投げ、転送負けは FC として残る。0.55 で 一塁のみ 33%／併殺 33%（ゴロアウト比 41%）・
    /// 併殺 1.88/試合・FC 0.50/試合（旧帯内だが上限寄り）。
    /// 0.55→0.65（issue double-play-per-game-band-review, 2026-08-30）: 併殺/試合の参考帯が MLB 基準のみ
    /// （≈1.5/試合）で高校野球固有の実測に基づいていなかった。高校野球の失策率実測（issue #123: 甲子園≈2.1〜2.7/試合
    /// 両軍計、NPB目安の約2倍）を根拠に「機会は多いが転送成立率はプロより低いはず」の方向で帯を 1.00〜1.70/試合へ
    /// 再校正（暫定値。併殺/試合そのものの高校野球実測は未発見＝docs/design/OPEN-QUESTIONS.md 参照）。
    /// 0.65 で 一塁のみ 44%／併殺 37%（ゴロアウト比）・併殺 1.39〜1.41/試合・FC 0.36/試合（新帯内）。</summary>
    public double DoublePlayAttemptMinRelaySuccess { get; init; } = 0.65;
    /// <summary>
    /// 併殺の見込みが薄い（分岐A-2）ときでも、先の走者の封殺がこの見込み以下で間に合う（走者の到達見込み
    /// ≦ この値）なら、一塁でなく<b>先の走者を封殺して打者を一塁に残す</b>（issue #797）。実物の内野は
    /// 「封殺が取れる限りまず二塁」（上の項）。この値を超える＝封殺が危ういときだけ確実な一塁アウトを取る。
    /// 0 にすると従来どおり（A-2 は常に一塁のみ）。二塁封殺・三塁/本塁の自己フォースの両方に効く。乱数不使用。
    /// </summary>
    public double DoublePlayForceOnlyMaxRunnerSuccess { get; init; } = 0.20;
    /// <summary>
    /// 先の走者を封殺したあと、一塁への転送が打者の到達からこの秒数まで遅れる見込みなら投げて勝負する（issue #2431）。
    /// 併殺を狙うほどの見込みは無い（分岐A-2）が、明らかに間に合わないわけでもない場面。超えるなら封殺だけで終える。
    /// </summary>
    public double DoublePlayRelayMaxLateSeconds { get; init; } = 0.30;
    /// <summary>二塁ベース経由の転送（ピボット）握り替え[s]。一塁手の中継 <see cref="RelayTransferSeconds"/> とは別値
    /// （捕って踏み替えて投げ返す連携動作＝中継より長い。#318 が外野値と分けたのと同じ扱い）。</summary>
    public double DoublePlayPivotTransferSeconds { get; init; } = 0.90;
    /// <summary>
    /// 転送の握り替えを、二塁に入った野手のうまさ（守備の内訳「握り替え」・効き後）で伸縮させる傾きと、倍率の下限。50で×1.0。
    /// 内野ゴロ→一塁（<see cref="Fielding.FieldingCoefficients.InfieldTransferFieldingSlope"/>）と同じ傾き＝うまい内野手は、捕ってから投げるまでが
    /// どちらの場面でも速い。以前は外野の返球と同じ <see cref="TransferFieldingSlope"/>（0.004）で、うまさがほとんど出なかった（オーナー指摘 2027-01-02）。
    /// 下限 0.67＝約0.60秒は、日本のプロの試合の併殺（受けてから離すまで約0.6秒）に合わせた。
    /// </summary>
    public double DoublePlayPivotTransferFieldingSlope { get; init; } = 0.025;
    public double DoublePlayPivotTransferFactorMin { get; init; } = 0.67;

    /// <summary>
    /// 二塁に入った野手（握り替え <paramref name="transfer"/>・効き後）が、送球を受けてから一塁へ投げるまでの秒。送球の経路の式
    /// （<see cref="HomePlayResolver.ResolveThrowPath"/>）が掛ける倍率を先に割っておく＝差し替えの秒として渡す。判定と絵がこれを共有する。
    /// </summary>
    public double PivotTransferOverrideSeconds(int transfer)
    {
        var a = new Players.FielderAttributes { Fielding = transfer };
        return DoublePlayPivotTransferSeconds * a.TransferFactor(DoublePlayPivotTransferFieldingSlope, DoublePlayPivotTransferFactorMin)
            / a.TransferFactor(TransferFieldingSlope, TransferFactorMin);
    }
    /// <summary>二塁→一塁の転送送球 margin→打者生存（野選）確率の logistic 幅[s]（一塁の際どい封殺＝狭め）。</summary>
    public double DoublePlayRelayMarginScale { get; init; } = 0.20;
    /// <summary>二塁→一塁の転送送球の校正項[s]（打者生存＝野選頻度を現実値へ寄せる。正で打者生存＝野選寄り）。
    /// 併殺打/試合と得点環境を Heavy 実測で校正するノブ（#318 の AdvanceSuccessBias と同役）。</summary>
    public double DoublePlayRelayBias { get; init; } = 0.00;

    // === 併殺の代替ルート（三塁/本塁の自己フォース, Q31・issue double-play-throw-pace-and-second-out-call ⑩）===
    // 一・二塁（三塁手が自打球）／満塁（捕手・投手が自打球）では、守備が二塁封殺でなく「自分でベースを踏んで
    // フォース→一塁へ転送」を選ぶことがある（送球1本で完結＝中継〈ピボット〉が無い点が二塁封殺と違う）。
    // 実際にその塁を処理した野手だけがこのルートを検討でき（BaserunningModel.ResolveDoublePlay のゲート）、
    // 対象走者の到達見込みが二塁封殺より低い（＝守備に有利）ときだけ選ばれる。

    /// <summary>三塁での自己フォースのタッチ/捕球[s]（<see cref="SecondForceTagSeconds"/> と同軸）。</summary>
    public double ThirdForceTagSeconds { get; init; } = 0.10;
    /// <summary>三塁での自己フォース margin→到達確率の logistic 幅[s]（<see cref="SecondForceMarginScale"/> と同軸）。</summary>
    public double ThirdForceMarginScale { get; init; } = 0.45;
    /// <summary>三塁での自己フォース 到達確率バイアス[s]（校正項。<see cref="ThirdParams"/> とは別＝
    /// あちらは開けた進塁レース用の校正で意味が違う）。</summary>
    public double ThirdForceSuccessBias { get; init; } = 0.00;
    /// <summary>本塁での自己フォースのタッチ/捕球[s]（<see cref="SecondForceTagSeconds"/> と同軸）。</summary>
    public double HomeForceTagSeconds { get; init; } = 0.10;
    /// <summary>本塁での自己フォース margin→到達確率の logistic 幅[s]（<see cref="SecondForceMarginScale"/> と同軸）。</summary>
    public double HomeForceMarginScale { get; init; } = 0.45;
    /// <summary>本塁での自己フォース 到達確率バイアス[s]（校正項。<see cref="HomeSuccessBias"/> とは別＝
    /// あちらは開けた本塁生還レース用の校正で意味が違う）。</summary>
    public double HomeForceSuccessBias { get; init; } = 0.00;
    /// <summary>自己フォース側の一塁への転送送球の握り替え[s]。既に塁上でボールを握っている野手がそのまま
    /// 投げる動作＝中継を受けてから投げ返す <see cref="DoublePlayPivotTransferSeconds"/>（0.90）とは別物
    /// （受け取り動作が無いぶん短い）。</summary>
    public double DoublePlaySelfForceRelayTransferSeconds { get; init; } = 0.70;
    /// <summary>遊撃手が自分で二塁を踏んで一塁へ投げるとき（6-6-3）の、踏んでから球を放すまで[s]。ベースを踏んだ足を
    /// 軸にそのまま投げるので、一度止まってから投げる <see cref="DoublePlaySelfForceRelayTransferSeconds"/> より短い。</summary>
    public double StepThrowReleaseSeconds { get; init; } = 0.40;
    /// <summary>二塁手の同じ場面（4-4-3）。一塁と逆の向きへ走ってくるので、踏んだ足で勢いを受け止めてから踏み出すぶん長い[s]。</summary>
    public double StepThrowTurnBackReleaseSeconds { get; init; } = 0.50;
    /// <summary>同じ場面で、捕ってから球を放すまでの下限[s]。ベースのすぐ脇で捕ったときは、踏む前に握り替えが終わらない。</summary>
    public double StepThrowMinHoldSeconds { get; init; } = 0.75;
    /// <summary>自己フォース一段目（処理野手自身が対象塁へ走り込む, issue #1273）の脚力[m/s]の既定値
    /// （<see cref="HomePlayContext.SelfForceSprintSpeedMps"/> が null＝単体テスト等で未配線のときのフォールバック）。
    /// 送球（肩＝<see cref="HomePlaySituation.OutfielderThrowSpeedMps"/>）でなく自分の脚で運ぶ動きなので、
    /// <see cref="Players.FielderAttributes.SprintSpeedMps"/>（6.0 + Speed×0.025）の Speed=50（league average）相当。
    /// 旧実装は処理点→対象塁の距離を送球速度（≈30 m/s）で割っており、野手が塁へ走る時間がほぼゼロになって
    /// 併殺が過大・走力/肩の効きが消えていた（三塁手処理の一・二塁で併殺率96%・能力を振っても97〜99%で不変）。</summary>
    public double SelfForceFielderSprintSpeedMps { get; init; } = 7.25;
    /// <summary>自己フォース一段目の走り出しの加速度[m/s²]（issue #1549）。捕った直後は止まっているので、
    /// 最高速（<see cref="SelfForceFielderSprintSpeedMps"/> ほか本人の脚）まで等加速で乗ってから走る。
    /// 長い距離なら「最高速÷(2×加速度)」だけ遅れ、距離0なら遅れも0。0以下なら加速を見ない（旧式＝最初から最高速）。
    /// 旧式は 5.6m を 0.77秒（平均7.3m/s）で走り込み、3D の野手の足が滑って見えた。</summary>
    public double SelfForceFielderAccelMps2 { get; init; } = 10.0;
    /// <summary>自己フォース一段目で、捕った瞬間に塁へ向かっていた走りの速さのうち、そのまま持ち込める割合（0〜1）。
    /// 走りながらゴロを捕ると、しゃがんでグラブを出すぶん遅くなる。0 なら必ず止まった所から走り出す＝旧式
    /// （二塁へ走ってきた二塁手が、3m先のベースを踏まずに遊撃手へ投げていた）。塁から離れる向きの勢いは見ない（0として扱う）。</summary>
    public double SelfForceRunUpRetention { get; init; } = 0.7;

    // === 併殺の代替ルート（一塁手の自己フォース→二塁タッチ, issue 3-6-tag-double-play）===
    // 一塁ベース付近で捕った一塁ゴロは、一塁手が二塁へ投げて封殺する（3-6-3型）代わりに、自分で一塁を
    // 踏んで打者をフォースアウトにしてから二塁へ送球する選択肢を持つ（一塁を先に踏むと二塁のフォースが
    // 外れるため、二塁はタッチプレーになる）。実際に一塁を処理した一塁手だけがこのルートを検討でき
    // （BaserunningModel.ResolveDoublePlay のゲート）、一塁走者の到達見込みが二塁封殺ルートより低い
    // （＝守備に有利）ときだけ選ばれる。Q31（三塁/本塁の自己フォース）と同じ流儀。

    /// <summary>一塁での自己フォースのタッチ/捕球[s]（<see cref="SecondForceTagSeconds"/> と同軸）。</summary>
    public double FirstForceTagSeconds { get; init; } = 0.10;
    /// <summary>一塁での自己フォース margin→到達確率の logistic 幅[s]（<see cref="SecondForceMarginScale"/> と同軸）。</summary>
    public double FirstForceMarginScale { get; init; } = 0.45;
    /// <summary>一塁での自己フォース 到達確率バイアス[s]（校正項。物理のみ＝<see cref="ThirdForceSuccessBias"/>と
    /// 同じ既定）。</summary>
    public double FirstForceSuccessBias { get; init; } = 0.00;
    /// <summary>二塁タッチ（一塁の自己フォース後に一塁手が自ら送球）のタッチ[s]（<see cref="SecondForceTagSeconds"/>
    /// と同軸だが、フォースでなく実際に走者へタッチする分の遅れを別係数として分離できるよう独立させる）。
    /// issue #1139: 0.10→0.22（+0.12。フォースの <see cref="SecondForceTagSeconds"/> とは別に、
    /// タッチ固有の遅れを持たせる）。<see cref="SecondTagSuccessBias"/> を増分ぶん差し引いて margin を不変に保つ。</summary>
    public double SecondTagSeconds { get; init; } = 0.22;
    /// <summary>二塁タッチ margin→到達確率の logistic 幅[s]（<see cref="SecondForceMarginScale"/> と同軸）。</summary>
    public double SecondTagMarginScale { get; init; } = 0.45;
    /// <summary>二塁タッチ 到達確率バイアス[s]（校正項。<see cref="SecondForceSuccessBias"/> とは別＝
    /// フォースでなくタッチプレーの校正を独立して動かせるようにする）。
    /// Issue #1139 で <see cref="SecondTagSeconds"/> を +0.12 にした分を差し引いて 0.00 → −0.12（margin不変）。</summary>
    public double SecondTagSuccessBias { get; init; } = -0.12;

    // === 犠飛のタッチアップ（Issue #90, 設計書12 §3.5）===
    // タッグアップは走者の時計の起点が「捕球の瞬間」である点だけが本塁クロスプレーと異なる。走者は捕球時刻に
    // スタート（二次リードなし＝全塁間 27.4m を走る）、守備も同じ捕球時刻から送球する＝共通起点が捕球時刻。
    // 勝負は「三塁→本塁を走る時間」対「捕球地点→本塁の送球時間」。深い外野フライは送球が長く生還、浅いフライは
    // 送球が短く自重/憤死。走者反応・外野処理/中継の各係数は本塁と共有し、タッチは HomeTagSeconds を流用、
    // 塁固有はバイアス・幅の2つだけ分離する。
    /// <summary>タッチアップ到達 margin→生還確率の logistic 幅[s]。本塁クロスプレーより広め＝打球の深さ・
    /// 外野の肩が送り/自重の境界を跨ぐよう感度を持たせる（Issue #90 の主眼）。</summary>
    public double TagUpMarginScale { get; init; } = 0.40;
    /// <summary>タッチアップ生還確率バイアス[s]（生還率・本塁憤死頻度を現実値へ寄せる校正項）。
    /// 走者物理の保守性（二次リードなし・加速ランプ非モデル化・スプリント下限）をこの秒オフセットで吸収する。
    /// Heavy 実測で校正（Issue #90）: 1.50 で 得点≈5.1/チーム・本塁憤死≈0.365/試合（帯内）かつ球質タイプの
    /// 実戦バランス中立（Archetypes_AreBalanceNeutral_InActualGames）を維持。
    /// Issue #1139 で本塁タッチ秒を共有する <see cref="HomeTagSeconds"/> を 0.12→0.28（+0.16）にした分を
    /// さらに差し引いて 1.50 → 1.34（同じ作法。margin は不変＝帯は動かない）。
    /// issue #1870 案C で <see cref="HomeTagSeconds"/> を 0.28→0.45（+0.17）にした分も引いて 1.34 → 1.17
    /// （タッチアップの下駄そのものは #2225 で扱う）。
    /// issue #2225 案A' 以降、外野で捕ったフライ（＝犠飛のほぼすべて）は <see cref="TagUpOutfieldSuccessBias"/> を使い、
    /// この値は内野で捕った球のタッチアップだけが読む。</summary>
    public double TagUpSuccessBias { get; init; } = 1.17;
    /// <summary>外野で捕ったフライのタッチアップ（本塁）の校正項[s]（issue #2225 案A'・2026-12-09 オーナー決定）。
    /// 本塁レース（#1870 案A）と同じく、外野手の捕球→送球を <see cref="HomeThrowHoldSeconds"/>（1.00秒）で数え、
    /// 延ばした秒（1.00−<see cref="OutfieldTransferSeconds"/> 0.60＝0.40）を <see cref="TagUpSuccessBias"/> から引いた値
    /// （1.17−0.40＝0.77）。守備50なら判定の margin は移す前と同じ＝帯は動かない。
    /// 本塁のアウトを増やす 0.2秒（2026-12-31・<see cref="OutfieldHomeSuccessBias"/> と同じ決定）を引いて 0.77 → 0.57。</summary>
    public double TagUpOutfieldSuccessBias { get; init; } = 0.57;

    // === 犠飛以外のタッチアップ（一塁→二塁 / 二塁→三塁, design-14 P3-11）===
    // 犠飛（三塁→本塁）と同じ機構を目標塁だけ替えて使う（走者の式・幅は共有し、塁固有はバイアスだけ分離）。
    // 置換前は両方とも ProductiveOutAdvanceProb の18%固定で、打球の深さ・外野の肩・走力を一切見ていなかった
    // （浅いライトフライでも一塁走者が18%で二塁へ走る＝非現実的）。物理レースにすると、浅いフライは送球が
    // 短く到達見込みが低い＝自重、深いフライだけ試みる、が幾何から創発する。
    /// <summary>タッチアップ（二塁→三塁）の到達確率バイアス[s]（校正項）。本塁と別に持つのは、送球距離が
    /// 塁ごとに大きく違い <see cref="TagUpSuccessBias"/>（本塁用）を流用すると浅いフライでも
    /// 成立してしまうため。帯校正はこの1本で行う（#318 の AdvanceSuccessBias と同役）。
    /// 実測（走者50・肩50・中堅方向・2000試行）: 100m まで0%・105m 86%・115m 93%・120m 95%（走塁死は5〜14%）。
    /// <para>1.30 まで上げると 95m から動き出すが、<b>球場の広さと結び付いて帯を割る</b>——広い球場ほど
    /// 外野が深い位置で捕る＝タッチアップが増えるため、広い球場の得点が上がって
    /// <c>StadiumRegressionTests</c> の「標準 &gt; 広」順序が崩れ、<c>PitcherArchetypeTests</c> の守備依存差も
    /// 詰まる（どちらも差 0.03〜0.04 の僅差比較）。0.85 では両方とも緑。</para>
    /// <para>Issue #1139 で三塁タッチ秒を共有する <see cref="ThirdTagSeconds"/> を 0.10→0.22（+0.12）にした分を
    /// さらに差し引いて 0.85 → 0.73（同じ作法でmarginを不変に保つ＝上の僅差比較を動かさない）。</para></summary>
    public double TagUpThirdSuccessBias { get; init; } = 0.73;
    /// <summary>タッチアップ（一塁→二塁）の到達確率バイアス[s]（校正項）。二塁への送球は最短＝実物でも
    /// 一塁走者のタッチアップはごく稀。<see cref="TagUpThirdSuccessBias"/> と同役で塁だけ違う。
    /// 実測（走者50・肩50・中堅方向）: 105m まで0%・115m から動く＝<b>最深部のフライでだけ走る</b>。
    /// 三塁側（<see cref="TagUpThirdSuccessBias"/>）より高くできるのは、一塁走者のタッチアップは元々頻度が低く、球場の広さと結び付いて
    /// 帯を動かす主因（数の多い二塁→三塁）から分離できるため（この値で Stadium/Archetype とも緑）。</summary>
    public double TagUpSecondSuccessBias { get; init; } = 1.20;

    /// <summary>
    /// 判定オーバーレイ（Issue #59）: margin[s]の絶対値がこの値未満なら「際どい」＝セーフ表示の対象。
    /// アウトは常に表示するため使わない。表示専用（判定・帯には無関係, 決定論を変えない）。
    /// </summary>
    public double CloseCallMarginSeconds { get; init; } = 0.15;

    // === ライナー併殺（コンタクト始動の走者が打球を空中で捕られ塁へ戻れない, 設計書12 §4, G2）===
    // 本塁の時間勝負と同型: 走者が捕球までに稼いだリード(走行) vs 守備の塁への戻し送球。
    /// <summary>コンタクト始動〜走り出しの反応[s]（接触と同時に飛び出す＝ほぼ即時）。</summary>
    public double LinerBreakReactionSeconds { get; init; } = 0.05;
    /// <summary>「盲目的に走る」時間の上限[s]。高いフライは滞空が長くても、走者は途中で
    /// 軌道を見て早めに戻り支度を始める（滞空時間なりにリードが伸び続けない＝現実的な頭打ち）。</summary>
    public double LinerCommitCapSeconds { get; init; } = 1.00;
    /// <summary>ゴロゴー（issue #3521）の三塁走者が、ゴロと見分けがつかず飛び出してしまう低い当たり（ライナー）の滞空の上限[s]。
    /// これより長く上がった打球は、見てから塁へ戻れる。</summary>
    public double ContactPlayLinerMaxSeconds { get; init; } = 1.00;

    /// <summary>ゴロゴーの三塁走者が、ゴロで本塁へ走り出すまでの遅れ[s]。前進守備（<see cref="HomeGrounderStartDelaySeconds"/>）より早いが、
    /// 投球と同時に走る重盗・スクイズ（0秒）よりは遅い＝前進守備なら刺されることもある。</summary>
    public double ContactPlayStartDelaySeconds { get; init; } = 1.10;

    /// <summary>ゴロで三塁走者が本塁へ走り出すまでの遅れ[s]。重盗で走っていた／ゴロゴー／内野の守備位置（<see cref="HomeGrounderDelayFor"/>）の順に決める。</summary>
    public double ThirdRunnerGrounderDelay(bool stealBreak, bool contactPlay, Tactics.DefenseDepth infield)
        => stealBreak ? StealBreakGrounderStartDelaySeconds
            : contactPlay ? Math.Min(ContactPlayStartDelaySeconds, HomeGrounderDelayFor(infield))
            : HomeGrounderDelayFor(infield);
    /// <summary>リード距離の算出に使う基準走力[m/s]（走者個人の走力ではない）。二次リードは
    /// コーチング上の目安距離で決まり個人差は小さい＝戻りの所要時間でこそ個人の走力差が効く。</summary>
    public double LinerReferenceSprintSpeedMps { get; init; } = 7.25;
    /// <summary>捕球を見て反転するまでの判断遅延[s]（打球音・視認で戻り出しが遅れる）。</summary>
    public double DoubledOffReverseSeconds { get; init; } = 0.35;
    /// <summary>捕球した野手の捕球→送球（グラブ離し）[s]（内野寄りの打球なので外野より短い）。</summary>
    public double DoubledOffTransferSeconds { get; init; } = 0.30;
    /// <summary>塁でのタッチ[s]。issue #1139: 0.10→0.20（+0.10。帰塁した走者へグラブを下ろす遅れ）。
    /// <see cref="DoubledOffSuccessBias"/> を増分ぶん差し引いて margin を不変に保つ。</summary>
    public double DoubledOffTagSeconds { get; init; } = 0.20;
    /// <summary>margin→塁へ戻れる(Safe)確率の logistic 幅[s]。</summary>
    public double DoubledOffMarginScale { get; init; } = 0.20;
    /// <summary>戻れる確率バイアス[s]（Heavy実測で校正, 🟡）。
    /// Issue #1139 で <see cref="DoubledOffTagSeconds"/> を +0.10 にした分を差し引いて 0.0 → −0.10（margin不変）。</summary>
    public double DoubledOffSuccessBias { get; init; } = -0.10;
    /// <summary>盗塁で投球と同時に走っていた一塁走者（issue #626 の巻き戻し）が、接触の時点で既に稼いでいた
    /// リード[m]。飛び出しの勝負（<see cref="DoubledOffResolver"/>）で戻りの距離にそのまま乗る
    /// （issue fly-out-runner-dp-table-and-doubled-off-depiction）。投手の始動〜接触≈1.1s × 基準走力から。</summary>
    public double StealBreakExtraLeadM { get; init; } = 6.0;
    /// <summary>盗塁（二塁走者の三盗・重盗で本塁へ向かった三塁走者）で投球と同時に走っていた走者が、その球をゴロに打たれたときの
    /// 追加スタート遅延[s]（issue #1138）。通常は打球を読んでから走る遅れ（<see cref="GrounderAdvanceStartDelaySeconds"/>・
    /// <see cref="HomeGrounderStartDelaySeconds"/>）が乗るが、既に走っている走者には読む遅れが無い＝接触と同時の走り出し（0）。
    /// 2アウトの全走者が接触と同時に走る扱い（<c>BaserunningModel.CatchErrorStartDelaySeconds</c>）と同じ立て付け。</summary>
    public double StealBreakGrounderStartDelaySeconds { get; init; } = 0.0;
    /// <summary>飛び出した走者が「盲目的に走る」上限（<see cref="LinerCommitCapSeconds"/>）を過ぎてから捕球までの間に、
    /// 打球を見ながら塁の方へ戻る速さ[m/s]（歩き〜小走り）。長い滞空ほど捕球時点のリードが縮む＝深いフライで
    /// 盗塁・エンドランの走者が刺されない現実（issue fly-out-runner-dp-table-and-doubled-off-depiction）。</summary>
    public double DoubledOffRetreatSpeedMps { get; init; } = 3.0;

    // === フライの読み（issue #1130・設計書12 §4.10）===
    // 塁上の走者は、打球が「落ちるか捕られるか」を打った瞬間には知らない。2アウト未満のフライでは、際どさ
    // （捕球の余裕 FieldingPlay.CatchMarginSeconds＝物理層）を見て「打った瞬間に走る／待つ」を決め、待つなら
    // ハーフウェー（一塁・二塁走者）か塁に付く（三塁走者・深いフライ）。読みの外れは走塁能力で小さく補正する。
    /// <summary>「打った瞬間に走る」確率の logistic 幅[s]（捕球の余裕に対して）。小さいほど読みが鋭い。</summary>
    public double FlyReadScaleSeconds { get; init; } = 0.20;
    /// <summary>走るか待つかの境目となる捕球の余裕[s]。負＝外野手が大きく足りない打球（頭を越す・間を抜ける）でだけ打った瞬間に走り、
    /// ぎりぎりで落ちる打球では待つ（issue #3677・オーナー決定 2027-01-02。以前の 0.25 は、落ちると知っているのと同じ動きになっていた＝
    /// ぎりぎりで落ちた打球の9割で打った瞬間に走った）。</summary>
    public double FlyReadGoBiasSeconds { get; init; } = -0.6;
    /// <summary>走塁能力（ability_effect の Running）による読みの鋭さの補正。幅・境目・分かる早さに掛ける倍率＝1−slope×(Running−50)/50
    /// （issue #3677・オーナー決定: 走塁20と80で、二塁から単打で還る割合が 51%と64%）。</summary>
    public double FlyReadAbilitySlope { get; init; } = 0.60;
    /// <summary>読みの幅の倍率の下限（能力が高くても読みは完璧にならない）。</summary>
    public double FlyReadScaleMinFactor { get; init; } = 0.40;
    /// <summary>走る確率がこの値未満／(1−この値)超なら乱数を引かずに決める（明らかに捕れる／落ちる打球）。</summary>
    public double FlyReadCertainProbability { get; init; } = 0.02;
    /// <summary>待った走者が、打球が落ちたのを見てから走り出すまでの反応[s]。</summary>
    public double FlyReadResumeSeconds { get; init; } = 0.30;
    /// <summary>
    /// 待った走者が「落ちる」と分かる早さ（issue #3677）。外野手の足りない秒が、球の残り時間のこの割合を超えた時点で分かる
    /// ＝大きく足りない打球ほど早く、ぎりぎりの打球は落ちる直前まで分からない。走塁能力が高いほど小さい割合で見分ける。
    /// 0＝落ちるのを見るまで分からない（従来）。
    /// </summary>
    public double FlyReadSureShare { get; init; } = 0.18;
    /// <summary>捕られると分かってから、ハーフウェーの走者が元の塁へ戻り始める速さ[m/s]（打球を見ながらの小走り・issue #3677）。
    /// 分かる早さは <see cref="FlyReadSureShare"/> と同じ＝余裕で捕られる打球ほど早く戻る。0＝捕るまで動かない（従来）。</summary>
    public double FlyHalfwayRetreatSpeedMps { get; init; } = 4.0;
    /// <summary>ハーフウェーの位置の上限（元の塁から次塁へ向かった距離[m]）。実際の位置は打球ごとに「捕られても戻れる距離」
    /// （戻し送球の秒−反転−<see cref="FlyHalfwaySafetySeconds"/>）×脚力で決まり、これを超えない。</summary>
    public double FlyHalfwayLeadM { get; init; } = 11.0;
    /// <summary>ハーフウェーの位置を決めるときの戻りの余裕[s]（捕られても確実に戻れるだけ手前で待つ）。</summary>
    public double FlyHalfwaySafetySeconds { get; init; } = 0.70;
    /// <summary>これより浅い打球（落下点が本塁からこの距離[m]未満＝内野のポップ・ライナー）では、走者は塁に付いて動かない
    /// （「ライナーは止まれ」）＝読みの乱数を引かない。浅い外野のポテンはこれより外＝読む。</summary>
    public double FlyHalfwayMinRangeM { get; init; } = 40.0;
    /// <summary>外野ゴロ（ハーフウェーで待った一塁走者を、落ちた打球を拾った外野手が二塁で封殺）の logistic 幅[s]。</summary>
    public double OutfieldForceSecondMarginScale { get; init; } = 0.30;
    /// <summary>外野ゴロの到達確率バイアス[s]（校正項）。一歩届かなかった外野手が、落ちた球を拾い直して投げる手間のぶん走者が有利（issue #3677）。</summary>
    public double OutfieldForceSecondSuccessBias { get; init; } = 0.5;
    /// <summary>外野手が二塁へ投げるのは、走者が間に合う見込みがこの値未満のときだけ（刺せると見たとき）。</summary>
    public double OutfieldForceSecondMaxRunnerSuccess { get; init; } = 0.40;

    // === 守備の読み/ピッチアウト（設計書09 §1, 設計書12 §5, G3）===
    // 「捕手リード＋投手センス vs 状況の意外性」を確率化。読まれた盗塁はピッチアウトで捕手が優位に立ち
    // 送球が速くなる＝刺されやすい。意表（低い企図度・ギャンブル始動）は読まれにくい。
    /// <summary>盗塁企図の基準「予想されやすさ」E∈[0,1]。快足盗塁屋のセオリー通りほど高い（読まれやすい）。</summary>
    public double StealExpectednessIntercept { get; init; } = 0.42;
    /// <summary>走者のSteal能力→予想度（快足盗塁屋は動きが読まれやすい）。効き（<c>ability_effect.running_scale</c>＝0.5）を通した Lv に掛ける＝生Lv時代の 0.006 の2倍で同じ効き（issue #1210）。</summary>
    public double StealExpectednessStealSlope { get; init; } = 0.012;
    /// <summary>ギャンブル始動は意表＝予想度を下げる（読まれにくくなる）。</summary>
    public double GambleUnexpectednessReduction { get; init; } = 0.28;
    /// <summary>守備の読み力の基準（捕手リード＋投手センスが50/50で得られる読み力）。</summary>
    public double StealReadIntercept { get; init; } = 0.15;
    /// <summary>捕手リード(Lead−50)あたりの読み力加算。効き（<c>ability_effect.pitching_scale</c>＝0.5）を通した Lv に掛ける＝生Lv時代の 0.006 の2倍で同じ効き（issue #1210）。</summary>
    public double StealReadCatcherLeadSlope { get; init; } = 0.012;
    /// <summary>投手センス（効き <c>ability_effect.pitching_scale</c> 通し・issue #1472。旧実装は Mental で代用）(−50)あたりの読み力加算（バッテリーで読む）。</summary>
    public double StealReadPitcherSenseSlope { get; init; } = 0.003;
    /// <summary>ピッチアウト（読み切り）確率の上限。読み力×予想度でも越えない。</summary>
    public double MaxPitchoutProb { get; init; } = 0.55;
    /// <summary>ピッチアウト成功時の守備時間短縮[s]（捕手が立って構え、外し球で楽に捕って送る＝優位）。</summary>
    public double PitchoutDefenseBonusSeconds { get; init; } = 0.35;
    /// <summary>ギャンブル走者はピッチアウトに無防備＝さらに刺されやすい追加短縮[s]。</summary>
    public double GamblePitchoutExtraBonusSeconds { get; init; } = 0.20;
    /// <summary>ギャンブル始動の好スタート[s]（走者の実効スタートを前倒し＝時間短縮）。</summary>
    public double GambleJumpBonusSeconds { get; init; } = 0.15;
    /// <summary>ギャンブル始動の盗塁スタート遅延の下限[s]（好スタートの短縮を引いた後の床）。</summary>
    public double StealGambleStartDelayFloorSeconds { get; init; } = 0.05;
}
