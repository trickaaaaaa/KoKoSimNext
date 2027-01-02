using System;

namespace KokoSim.Engine.Match.Fielding;

/// <summary>守備解決の係数（YAML駆動, 統計回帰で調整）。</summary>
public sealed record FieldingCoefficients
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

    /// <summary>守備位置適性の基準値（この適性で補正なし＝×1.0）。設計書01 §1.1。</summary>
    public double AptitudeNeutral { get; init; } = 50.0;
    /// <summary>適性1ポイントあたりの実効守備力補正の傾き（基準より上の側＝本職のボーナス）。</summary>
    public double AptitudeSlopePerPoint { get; init; } = 0.006;
    /// <summary>
    /// 基準より下の側の傾き（慣れない位置のペナルティ・issue #1636・2026-11-29 オーナー決定）。上側より急にして、
    /// 守備力が高くても本職でない位置ではっきり下手になるようにする（上側はそのまま＝本職が守備力以上に上振れしない）。
    /// </summary>
    public double AptitudeSlopeBelowNeutral { get; init; } = 0.012;
    /// <summary>適性補正の下限倍率（慣れないポジションのペナルティ上限）。</summary>
    public double AptitudeFactorMin { get; init; } = 0.60;
    /// <summary>適性補正の上限倍率（本職ポジションのボーナス上限）。</summary>
    public double AptitudeFactorMax { get; init; } = 1.30;

    /// <summary>
    /// 守備位置適性→実効守備力の倍率（設計書01 §1.1）。本職＝高適性でフル、慣れないポジション＝ペナルティ。
    /// 基準50で×1.0。表示層(Fielding)に乗算してから物理層へ通す（二層構造を保つ）。
    /// 基準より上は <see cref="AptitudeSlopePerPoint"/>、下は <see cref="AptitudeSlopeBelowNeutral"/>（非対称・issue #1636）。
    /// </summary>
    public double AptitudeFactor(int aptitude)
    {
        var d = aptitude - AptitudeNeutral;
        return Math.Clamp(1.0 + d * (d < 0 ? AptitudeSlopeBelowNeutral : AptitudeSlopePerPoint),
            AptitudeFactorMin, AptitudeFactorMax);
    }

    /// <summary>フライと判定する最高到達点の閾値[m]。これ以上は空中捕球の対象。</summary>
    public double FlyApexThresholdM { get; init; } = 2.5;

    /// <summary>空中捕球に許容する到達時間の倍率（滞空時間×この値まで間に合えば捕球）。
    /// issue #740 で 1.00→0.93（4秒上限の撤去で増えたアウトを打率帯へ戻す校正）。着地の直前（滞空の7%以内）に届く打球は
    /// 捕れず、捕球余裕が小さい負になる＝3Dでは「背走ジャンピングで届かない」芝居で描かれる（棒立ちで落ちる絵にならない）。
    /// issue #976 で一度 0.845 にしたが、外野フライ全般が落ちて打率が .253→.272 に上がったため 0.895 へ戻した
    /// （本塁打を削った分の得点は <see cref="WallCatchZoneM"/> のフェンス際の捕りにくさで戻す）。
    /// issue #1802 以降、外野手は <see cref="OutfieldCatchReachFactor"/> を使う（ここは内野手・投手・捕手）。</summary>
    public double CatchReachFactor { get; init; } = 0.895;

    /// <summary>
    /// 外野手の空中捕球の予算倍率（issue #1802）。<see cref="CatchReachFactor"/> の外野手版。外野手の空中捕球に
    /// 加速（<see cref="OutfielderAccelMps2"/>）を入れて短いライナーを捕りにくくしたぶん、滞空の長い飛球の側で戻す
    /// （1.0 を超えるのはグラブ・飛びつきで届く分の猶予）。内野手と分けたのは、共通の係数を上げると加速の無い内野手の
    /// ポップフライまで捕りやすくなり、内野フライのアウトが帯（1試合2〜4本）を超えたため（CI 実測 4.15本）。
    /// </summary>
    public double OutfieldCatchReachFactor { get; init; } = 1.06;

    /// <summary>その守備位置の空中捕球の予算倍率（外野手は <see cref="OutfieldCatchReachFactor"/>、ほかは <see cref="CatchReachFactor"/>）。</summary>
    public double CatchReachFactorFor(KokoSim.Engine.Match.Field.FieldPosition position)
        => position is KokoSim.Engine.Match.Field.FieldPosition.LeftField
            or KokoSim.Engine.Match.Field.FieldPosition.CenterField
            or KokoSim.Engine.Match.Field.FieldPosition.RightField
            ? OutfieldCatchReachFactor
            : CatchReachFactor;

    /// <summary>
    /// フェンス際の捕りにくさ（issue #976・2026-11-15 監督決定 案c）: 落下点がフェンスからこの距離[m]より内側だと、
    /// 外野手は壁を探して減速する（フェンス手前で全力では走り込めない）ぶん、空中捕球に使える時間が減る。
    /// 減る秒＝<see cref="WallCatchPenaltySeconds"/>×(1 − フェンスまでの距離/この値)（フェンス上で最大・ゾーンの縁で0）。
    /// 本塁打を削った打球（柵を越えなかった大飛球・フェンス直撃）を<b>外野フライのアウトではなくフェンス際の長打</b>へ
    /// 振り替えるための物理量。浅い外野フライ・外野の間の打球は変わらない。0以下＝無効。
    /// <para>校正値 10m・1.0s（issue #3651・2027-01-02 オーナー決定）: フェンス上で1秒・5m手前で0.5秒減る。
    /// はじめの 3.0s（#976）は、余裕で先に着ける打球まで捕れなくしていた（フェンスから0.5〜5mのフライを3%しか捕らない＝
    /// 落下点で待っている外野手の目の前に落ちる）。減った得点は <see cref="OutfieldCatchReachFactor"/> 1.08→1.06 で戻した。全外野フライに効く
    /// <see cref="CatchReachFactor"/> を下げる案（0.845）より、同じ得点の戻しで打率の上がりが小さい。</para>
    /// </summary>
    public double WallCatchZoneM { get; init; } = 10.0;

    /// <summary>フェンス上（フェンスまでの距離0）での空中捕球の時間の減り[s]。<see cref="WallCatchZoneM"/> 参照。</summary>
    public double WallCatchPenaltySeconds { get; init; } = 1.0;

    /// <summary>フェンスまでの距離 <paramref name="distanceToFenceM"/>[m] の落下点で空中捕球の時間から引く秒（0以上）。</summary>
    public double WallCatchPenalty(double distanceToFenceM)
        => WallCatchZoneM > 0.0 && WallCatchPenaltySeconds > 0.0
            ? WallCatchPenaltySeconds * Math.Clamp(1.0 - Math.Max(0.0, distanceToFenceM) / WallCatchZoneM, 0.0, 1.0)
            : 0.0;

    /// <summary>
    /// 空中捕球の到達可否に効く守備力の傾き（打球判断＝走路取りの巧拙）。
    /// 実効倍率 = CatchReachFactor ×(1 + (Fielding−50)×この値)。守備50で 1.0＝恒等（帯不変）。
    /// </summary>
    public double CatchReachFieldingSlope { get; init; } = 0.004;

    /// <summary>
    /// 空中捕球で走れる時間の上限[s]（滞空時間比例のままだと深い飛球ほど守備範囲が無制限に広がるため）。
    /// 走れる距離 ≈ (この値 − 反応遅延)×スプリント速度。
    /// issue #740 で実質撤去（99）: 4秒で頭打ちにすると、絵では落下点に先着した野手の飛球が安打になっていた
    /// （安打フライの 8.7%）。判定を絵の物理（反応＋距離÷脚力 ≤ 滞空時間）にそろえる。
    /// </summary>
    public double CatchReachCapSeconds { get; init; } = 99.0;

    /// <summary>送球の持ち替え・リリース所要[s]。</summary>
    public double ThrowTransferSeconds { get; init; } = 0.70;

    /// <summary>
    /// トランスファー倍率の守備(Fielding)傾き（Issue #36）。倍率 = max(min, 1 − (Fielding−50)×この値)。
    /// 守備50で×1.0＝恒等（帯不変）。走塁系（捕手ポップ/外野返球/中継/帰塁）の同名係数と値を揃える。
    /// </summary>
    public double ThrowTransferFieldingSlope { get; init; } = 0.004;

    /// <summary>トランスファー倍率の下限（最速側のクランプ, Issue #36）。守備が高いほどここへ張り付く。</summary>
    public double ThrowTransferFactorMin { get; init; } = 0.70;

    /// <summary>
    /// 内野ゴロ処理のオーバーヘッド[s]（設計書02 §4.1b の時間軸校正）。捕球姿勢づくり・ステップ。
    /// <see cref="ThrowTransferSeconds"/> と足したものが「捕ってから離すまで」＝守備50で 0.80s
    /// （表示の守備90で約0.56s／守備20で約0.96s。0.80s は表示43。内野の握り替え倍率 <see cref="InfieldTransferFieldingSlope"/> を効き後の守備で通した
    /// 0.10＋0.70×倍率）。実際の内野手の 0.6〜0.9秒に合わせてある。
    /// issue #358 で 0.88→0.10 へ引き戻した。0.88 は #261 の得点環境の戻しを「内野手の処理時間」という
    /// 物理量に載せた値で、握り替え0.70と合わせて<b>捕球点で1.58秒ボールを持つ</b>＝実際の約2倍だった
    /// （判定だけでなく2D俯瞰の絵にもそのまま出ていた）。得点環境の戻しは
    /// <see cref="ForceOutMarginSeconds"/>（判定側の余裕）へ移し、物理層は現実の秒に戻す。
    /// data/coefficients.yaml と同値。
    /// </summary>
    public double InfieldPlayOverheadSeconds { get; init; } = 0.10;

    /// <summary>
    /// 打者走者の実戦オフセット[s]（設計書02 §4.1b）。反応＋スイング後の走り出し＋静止からの加速不足を含む。
    /// 「距離÷天井速度」だけでは実戦タイムより速すぎるため、この offset で本塁→一塁を現実値へ合わせる
    /// （走力50・右打者で約4.2s に校正）。
    /// </summary>
    public double RunnerReactionSeconds { get; init; } = 0.45;

    /// <summary>左打者の一塁到達短縮[s]（設計書02 §4.1b/§1.1c: 打席が一塁側に近く到達が速い）。</summary>
    public double LeftBatterFirstStepBonusSeconds { get; init; } = 0.13;

    /// <summary>内野が処理できる打球の最大到達距離[m]（これを越えて転がると内野を抜ける）。</summary>
    public double InfieldDepthM { get; init; } = 46.0;

    /// <summary>
    /// 一塁でのアウト判定の安全マージン[s]（守備側がこの秒数だけ余裕を持てばアウト）。
    ///
    /// <para><b>0.0（2026-08-14）</b>。issue #358 で 0.0→0.60 とした校正項を
    /// <see cref="InfieldHandleJitterMeanSeconds"/>（物理層のもたつき）へ移した
    /// ＝判定は素のタイミング比較（<c>defenseTime &lt;= runnerTime</c>）に戻った。</para>
    ///
    /// <para>なぜ移したか: この項は<b>判定の秒を動かすのに絵の秒には出ない</b>ため、
    /// 「送球が先に届いた絵なのにセーフ」が構造的に出ていた（実測: 内野安打 1,374件のうち
    /// 1,147件＝83.5% が絵の上では送球が先着・平均 0.37秒）。項の実体は
    /// 「シムに無い内野安打の源（もたつき・弾き）＝守備所要の分散が0」だったので、
    /// <b>分散を持つ実際の秒</b>として物理層で払わせるのが筋（不変条件#1）。</para>
    ///
    /// <para>0 以外の値を入れると再び絵と判定が食い違う。残してあるのは
    /// 「境界に定数を戻す」を意図的に選べるようにするためだけで、既定は 0。
    /// data/coefficients.yaml と同値。</para>
    /// </summary>
    public double ForceOutMarginSeconds { get; init; } = 0.0;

    /// <summary>
    /// 内野の打球処理の**もたつき**[s]（捕ってから離すまでに余分にかかる時間の平均・指数分布）。
    ///
    /// <para>実物の内野ゴロは、握り替えを一度で決められる／グラブの土手に当たる／体勢を作り直す、
    /// と処理時間が<b>右に裾を引く</b>。従来のモデルは所要が決定論値だけ（分散0）で、
    /// その足りない分を判定境界の定数（<see cref="ForceOutMarginSeconds"/>=0.60）で埋めていた。
    /// ここへ移すと<b>引いた値がそのままタイムラインの秒</b>になり、絵と判定が構造的に一致する。</para>
    ///
    /// <para>分布は指数（下限0・右に裾）。一様や正規では「速すぎる守備」が出てしまい、
    /// 内野安打が“ときどき大きくもたつく”という実物の形にならない。
    /// 平均は <see cref="Players.FielderAttributes.TransferFactor"/> で伸縮する
    /// ＝<b>守備の巧拙がもたつきの量に出る</b>（握り替えと同じ係数を使う＝手さばきの単一ソース）。</para>
    ///
    /// <para>値は内野安打率から逆算する（帯 <c>InfieldHitShare</c> 0.05〜0.15）。従来の定数 0.60 と
    /// <b>同じ内野ゴロの帰結</b>（アウト 82.8% / 内野安打 9.6% / 失策 7.6%）になる平均が 0.43 で、
    /// 分布の裾が定数ぶんの仕事をする（実測 2026-08-14・200,000打席・seed 7）。
    /// 0 にすると内野ゴロの1.5%まで潰れる（issue #358 の実測と同じ）。</para>
    ///
    /// <para><b>0.43 → 0.48（2026-08-14・ローカル統合時）</b>: issue #630 の前進捕球（チャージ）が
    /// 守備所要を縮めるため、同じ 0.43 では内野安打が 7.5% へ落ちた。#630 は同じ理由で
    /// <see cref="ForceOutMarginSeconds"/> を 0.60→0.72 へ厚くしていた＝その校正をこちら（物理層）で
    /// やり直したもの。実測（60,000打席×seed 7/42/2024）: 内野安打 9.5% / 9.1% / 9.8%
    /// ＝#630 の目標水準（9.6〜9.7%）に一致。</para>
    ///
    /// <para><b>代償</b>: 「捕ってから離すまで」が中央値 1.10秒・平均 1.23秒になる（実物は 0.6〜0.9秒）。
    /// 系統的な遅れを走路側（実捕球を遅らせて捕球点を本塁から遠ざける）へ逃がす案を実測したが、
    /// <b>処理野手の選択そのものが変わって</b>内野安打が 3.4% へ落ちた（最初に触れる野手を選ぶ式なので、
    /// 全員を遅らせると別の野手が選ばれ、間に合わない場合はゾーン最寄りへ落ちて逆に速くなる）。
    /// 走路側でやるなら選択と落とし先を作り直す必要があり、この issue の範囲を越える。
    /// data/coefficients.yaml と同値。</para>
    ///
    /// <para><b>0.48 → 0.49（2026-08-18・issue middle-infielder-charge-cap ＋ fielder-body-far-from-ball-at-catch）</b>:
    /// ミドルの前進上限 4→10m（捕球が早くなる方向）と、半径捕球の処理点を体が届く時刻へ採り直す（遅くなる方向）を
    /// 同時に入れた差し引きが −0.4pt（実測 60,000打席×seed 7/42/2024: 9.0/8.8/9.5%）。0.49 で 9.4/9.3/10.0%
    /// ＝従来水準（9.5/9.1/9.8%）に戻る。</para>
    ///
    /// <para><b>0.49 → 0.12（issue #1685「捕ってから長く球を持つのをやめる」）</b>: 0.49 は内野安打率を合わせる
    /// 校正項として肥大し、守備50で「捕ってから離すまで」が平均約1.3秒・頭打ち2.3秒（守備の低い野手は約2.9秒）に
    /// 達していた（実物の高校生は0.6〜0.9秒。監督報告「二塁手が捕ってからぼーっとしてセーフ」）。0.12 で守備50の
    /// 保持は 0.80〜1.16秒（頭打ち0.36秒）。いまは #1789 でさらに 0.08・頭打ち0.24秒（結論の値は <see cref="InfieldHandleJitterMeanSeconds"/> と YAML を見る）。減った内野安打は実際の起き方へ物理層で振り替えた:
    /// ボテボテ（前へ突っ込みながらの送球は弱い <see cref="ChargeThrowSpeedPenalty"/>）・深い位置
    /// （一塁と逆へ流れながらの送球は弱い <see cref="AwayMomentumThrowSpeedPenalty"/>＋長い送球の失速
    /// <see cref="ThrowDistanceDragPerM"/>を一塁送球にも適用）・高いバウンド（<see cref="ChopperWaitFactor"/> 当初 0.55→0.85・いまは 0.55＝#1789）。
    /// 実測（60,000打席×seed 42/7）: 内野安打 7.7/7.3% → 8.2/7.6%。</para>
    /// </summary>
    public double InfieldHandleJitterMeanSeconds { get; init; } = 0.08;


    /// <summary>
    /// もたつきの上限（平均の何倍で頭打ちにするか）。指数分布は裾が無限に伸びるので、
    /// 「捕ってから4秒動かない内野手」が極稀に出る。<b>絵に出る量なので実在しない値は切る</b>。
    /// 3.0 なら上位 5.0% が頭打ち（頭打ちの秒＝平均×この値。いまの平均は <see cref="InfieldHandleJitterMeanSeconds"/>）。
    /// data/coefficients.yaml と同値。
    /// </summary>
    public double InfieldHandleJitterMaxFactor { get; init; } = 3.0;

    /// <summary>
    /// 内野ゴロ→一塁の握り替え倍率の守備傾き（issue #765「内野守備がもっさり」）。
    /// 倍率 = max(<see cref="InfieldTransferFactorMin"/>, 1 − (守備−50)×この値)。守備は効き後の値（design-21）。
    /// 外野返球・中継と共有の <see cref="ThrowTransferFieldingSlope"/>（0.004）のままだと守備90と20で
    /// 「捕ってから離すまで」が約0.15秒しか違わず、上手い内野手が機敏に見えなかった。
    /// 守備50で×1.0＝リーグ平均の野手（統計帯の母集団）は変わらない。data/coefficients.yaml と同値。
    /// issue #1685 で 0.014→0.025：もたつき（平均0.49→0.12秒）の守備伸縮が作っていた守備の差を握り替えへ寄せた
    /// （守備20→80 の相手得点差を main の −2.97 と同水準に保つ・オーナー判断 2026-11-27）。表示の守備20で約0.91秒、
    /// 上手い側は下限 <see cref="InfieldTransferFactorMin"/> で頭打ち。
    /// </summary>
    public double InfieldTransferFieldingSlope { get; init; } = 0.025;

    /// <summary>内野の握り替え倍率の下限（最速側のクランプ, issue #765）。issue #1685 で傾きを 0.025 にしてから、
    /// 効き後の守備が約64以上＝表示76以上で効く（握り替え0.455秒＝捕ってから離すまで約0.56秒が最速）。</summary>
    public double InfieldTransferFactorMin { get; init; } = 0.65;

    /// <summary>
    /// 走りながら投げる一塁送球（issue #3288）の前進量のしきい値[m]。三塁手・遊撃手が内野ゴロへこれ以上突っ込んで捕り
    /// （前進量＝最短の守備範囲からの上乗せ）一塁へ投げるときだけ、握り替え倍率に専用の傾き・下限
    /// （<see cref="RunningThrowTransferFieldingSlope"/>・<see cref="RunningThrowTransferFactorMin"/>）を使う。
    /// 対象かどうかは <c>FieldingPlay.RunningThrow</c> に写して再生データまで渡す（守備ビューが走りながら投げる絵にする）。
    /// 0以下＝無効（従来どおり）。data/coefficients.yaml と同値。
    /// issue の「4m」は試作の再生データの移動距離（定位置→捕球点）で、前進量で4mにすると1試合約0.2回と少なすぎた。
    /// 1.0m で1試合約1.0回（三塁手23%・遊撃手77%・infield-timing 60,000打席 seed 42）＝試作の「60試合で58回」に合わせた。
    /// </summary>
    public double RunningThrowMinAdvanceM { get; init; } = 1.0;

    /// <summary>
    /// 走りながら投げる一塁送球（issue #3288）の握り替え倍率の守備傾き。握り替え（効き後）が50を超える選手だけに使う
    /// （50以下は <see cref="InfieldTransferFieldingSlope"/> のまま＝下手な選手の秒は変えない）。
    /// 倍率 = max(<see cref="RunningThrowTransferFactorMin"/>, 1 − (握り替え−50)×この値)。
    /// 守備力（表示）70/80/90/99 で捕ってから投げるまで約0.60/0.50/0.43/0.38秒（オーナー承認 2026-12-26）。
    /// 送球の飛ぶ時間（FirstBaseThrowFlightSeconds の handFactor）には使わない＝送球の速さは変えない。data/coefficients.yaml と同値。
    /// </summary>
    public double RunningThrowTransferFieldingSlope { get; init; } = 0.031;

    /// <summary>走りながら投げる一塁送球（issue #3288）の握り替え倍率の下限。ふつうの内野ゴロの下限
    /// <see cref="InfieldTransferFactorMin"/>（0.65）では表示80以上が頭打ちになるため、この場面だけ下げる。data/coefficients.yaml と同値。</summary>
    public double RunningThrowTransferFactorMin { get; init; } = 0.35;

    /// <summary>
    /// 素手でつかむ球の速さの上限[m/s]（issue #3291）。走りながら投げる場面（<see cref="RunningThrowMinAdvanceM"/>）のうち、
    /// 捕る瞬間の球の水平の速さがこれ<b>未満</b>のときだけ、グラブを使わず投げる手で直接つかんで一塁へ投げる
    /// （オーナー承認 2026-12-26）。0以下＝無効。data/coefficients.yaml と同値。
    /// 8m/s で約11試合に1回（実試合1000試合）。はじめの14m/sでは約3試合に1回と多すぎた（オーナー決定 2026-12-28）。
    /// </summary>
    public double BareHandMaxBallSpeedMps { get; init; } = 8.0;

    /// <summary>素手でつかんだとき、捕ってから投げるまでが同じ選手のグラブ版より短くなる秒（issue #3291）。
    /// グラブから投げる手へ持ち替えない分。守備力には依らない。data/coefficients.yaml と同値。</summary>
    public double BareHandTransferSavingSeconds { get; init; } = 0.04;

    /// <summary>
    /// もたつき（<see cref="InfieldHandleJitterMeanSeconds"/>）の平均を守備で伸縮する傾き（issue #765）。
    /// 倍率 = max(<see cref="InfieldHandleJitterFactorMin"/>, 1 − (守備−50)×この値)。
    /// 上手い内野手は「一発で握り替える」＝もたつきがほぼ出ず、下手な内野手ほど握り損ね・お手玉が増える。
    /// 守備50で×1.0（帯不変）。表示の守備90で約×0.32／守備20で約×1.32（効き後の守備で計算・×1.0 は表示43）。data/coefficients.yaml と同値。
    /// </summary>
    public double InfieldHandleJitterFieldingSlope { get; init; } = 0.036;

    /// <summary>もたつき倍率の下限（issue #765）。どんな名手でも、たまには握り直す。効き後の守備で計算して表示93以上で下限に当たる。。</summary>
    public double InfieldHandleJitterFactorMin { get; init; } = 0.25;
    /// <summary>
    /// お手玉の失策（2026-11-03）: もたつき[s]がこれ以上で、もたつきが無ければアウトだったセーフは
    /// 内野安打でなく失策（<see cref="FieldingErrorKind.Bobble"/>）。0以下＝無効（従来どおり内野安打）。
    /// issue #1164（2026-11-20）で 1.3→1.45：失策の種類別按分（捕球48/悪送球34/受け手18・オーナー決定）
    /// に合わせ、按分を食っていたお手玉を閾値を上げて減らした（しきい値を超える確率はその分下がる）。
    /// 1.47（= InfieldHandleJitterMeanSeconds×InfieldHandleJitterMaxFactor、守備50の頭打ち値）を
    /// 超えると平均的な守備力の内野手では構造的に発生しなくなる（BobbleErrorTests が5000シード探索で検出）
    /// ため、その手前に留める。頭打ちは守備倍率を掛けた後に行う（issue #1259）ので、守備51以上でも
    /// 倍率<1ぶんだけ確率が下がるだけで、0にはならない（単調に減る）。
    ///
    /// <para><b>1.45 → 0（無効, issue #1685）</b>: もたつきを平均0.12秒（頭打ち0.36秒）へ縮めたので、
    /// 「もたつきでセーフ」はもう失策と呼べる長さにならない。お手玉の失策は捕球ミス（<see cref="ErrorBaseProb"/>）が
    /// 弾いた球を拾い直す回収レース（<see cref="CatchFumblePickupSeconds"/>）で起きる形へ作り直した。
    /// 分岐とこの係数はデバッグの強制発動・テスト用に残す（正値で従来どおり働く）。</para>
    /// </summary>
    public double BobbleErrorMinJitterSeconds { get; init; } = 0.0;

    /// <summary>
    /// 飛球の捕球余裕[s]の際どさしきい値（判定オーバーレイ「フェア」, Issue #328②）。
    /// |CatchMarginSeconds| がこれ未満の落球だけ、着地の瞬間に「フェア」を表示する。
    /// <see cref="Game.BaserunningCoefficients.CloseCallMarginSeconds"/> と同型の表示専用しきい値。
    /// 0.5（issue #1085・オーナー決定2026-11-20）: 追いつけなかった外野フライの安打にも「フェア」を出す。
    /// 「届かない」芝居の幅（余裕−0.5sまで）と揃え、完全に抜けた当たりだけ黙る。
    /// </summary>
    public double CatchCloseCallMarginSeconds { get; init; } = 0.5;

    // 失策モデル（issue #123, 2026-07-23）。既定値は data/coefficients.yaml と同値＝実ゲーム（Unity は
    // new GameContext() の既定を使う）とsim/テストで同じ守備力連動になるよう揃える。変更時は
    // determinism-baseline.txt の再生成が必要（DeterminismBaselineDump）。
    /// <summary>捕球エラーの基準確率（Catching50時）。送球ロール(ThrowErrorBaseProb)有効化に伴い再配分（issue #169, 2026-07-23）：
    /// 旧0.064（捕球のみで両軍計≈2.4/試合校正）から、内野ゴロ失策の約40%を送球由来へ移す分だけ捕球側を下げた値。
    /// issue #532（2026-08-08）で×1.29（0.0384→0.0495）：外野フライ落球を難度連動（<see cref="FlyErrorBaseProb"/>）で減らした分、
    /// errors_per_game を現行水準（≈2.4）に保つため内野ゴロ側を引き上げた（捕球60/送球40の按分は維持）。
    /// issue #810（2026-11-09）で 0.0495→0.0400：受け手の捕球ミス(<see cref="ReceiveErrorBaseProb"/>)を三段目として
    /// 新設した分だけ、捕球・送球の両方から再配分し errors_per_game を帯内（1.8–3.6）に保った。
    /// issue #1164（2026-11-20）で 0.0400→0.0220：悪送球(<see cref="ThrowErrorBaseProb"/>)・受け手
    /// (<see cref="ReceiveErrorBaseProb"/>)へ再配分（失策の種類別按分 捕球48/悪送球34/受け手18・オーナー決定）。
    /// issue #1685 で 0.0220→0.085：もたつき由来のお手玉の失策（約0.7/試合）を無くし、お手玉は「弾いて拾い直しが
    /// 間に合わない」捕球ミスで起きる形へ作り直した。拾い直しに拾い上げの間（<see cref="CatchFumblePickupSeconds"/>）を
    /// 足したうえで、按分（捕球側48%）を保つ水準まで上げた。トンネルは内訳なので <see cref="TunnelShareProb"/> を下げて
    /// 件数を保った。実測（2000試合×seed 42）: 失策 2.97→2.49/試合・捕球側48.4%/悪送球33.2%/受け手18.4%。</summary>
    public double ErrorBaseProb { get; init; } = 0.082;
    /// <summary>捕球(Catching−50)あたりのエラー変化（守備が平均より低い側＝弱小の傾き）。急にして弱小同士を大量失策に。</summary>
    public double ErrorCatchingSlope { get; init; } = 0.0065;
    /// <summary>守備が平均(50)より高い側の傾き（弱小側 ErrorCatchingSlope と非対称）。緩くして精鋭側に
    /// 「守備を上げるほど失策が減る」勾配を残す（下限へ潰さない＝能力向上の意味を保つ, issue #123 2026-07-23）。</summary>
    public double ErrorCatchingSlopeStrong { get; init; } = 0.001;
    /// <summary>捕球エラー確率の下限クランプ（守備力が高いほどここへ張り付く）。</summary>
    public double ErrorMinProb { get; init; } = 0.001;
    /// <summary>捕球エラー確率の上限クランプ（守備力が低いほどここへ張り付く）。守備が低い同士の試合を
    /// 大量失策（両校計10個規模）にするための天井。</summary>
    public double ErrorMaxProb { get; init; } = 0.30;

    // 空中捕球（フライ落球）の失策モデル（issue #532, 2026-08-08）。内野ゴロの ErrorBaseProb（＝捕球60%/送球40%の
    // 按分で校正した内野向けの基準）を共有していたため、平凡なフライも際どい飛球も同じ確率で落球し、外野が全失策の
    // 約39%を占めていた。フライ専用の基準確率＋捕球余裕（catchMargin＝物理層の滞空予算−到達所要）連動の難度で
    // 伸縮させる（不変条件#1: catchMargin は滞空時間と到達時間から出た物理量）。乱数消費は従来どおり1ロールのまま
    // （確率だけが変わる＝決定論 baseline の再生成を伴う。不変条件#2 の同シード同結果は保たれる）。
    /// <summary>
    /// フライ落球の基準確率（捕球余裕≈0＝ぎりぎりの飛球・Catching50時）。<see cref="ErrorBaseProb"/>（内野ゴロ）とは
    /// 独立に校正する。実効確率は <see cref="FlyErrorRoutineMarginSeconds"/> による難度で 0（平凡）〜この値（際どい）へ伸縮する。
    /// issue #1164（2026-11-20）で 0.20→0.07：失策の種類別按分（捕球48/悪送球34/受け手18・オーナー決定）に
    /// 合わせ、按分を食っていたフライ落球を下げた。
    /// </summary>
    public double FlyErrorBaseProb { get; init; } = 0.07;
    /// <summary>
    /// フライを「平凡（難度0＝落球確率が下限 <see cref="ErrorMinProb"/> 近くへ落ちる）」とみなす捕球余裕[s]。
    /// 難度 = clamp(1 − catchMargin/この値, 0, 1)。余裕がこの秒数以上ある飛球は難度0（＝ほぼ確実に捕る）、
    /// 余裕0で難度1（＝基準確率フル）。大きいほど「難しい飛球」の範囲が広がり外野失策が増える＝帯校正ノブ。
    /// </summary>
    public double FlyErrorRoutineMarginSeconds { get; init; } = 0.35;

    // 送球エラー（内野ゴロ→一塁の2段階目, Issue #37 / design-14 P1-6b）。捕球ロール(Catching)の後に
    // 送球ロール(ThrowAccuracy)を引く。base が正（<see cref="ThrowErrorBaseProb"/>）なら送球ロールを引く。base=0.0 にすると
    // 「送球ロールを一切引かない」＝捕球のみ判定と乱数消費順・結果とも完全一致（ErrorExtraAdvanceProb と同じ gating 方式）。
    /// <summary>送球エラーの基準確率（ThrowAccuracy50時）。issue #169で 0.0→0.0266 に正値化＝実ゲームで悪送球が発火。
    /// Ac50 で内野ゴロ失策の約40%が送球由来になる按分（残り≈60%が捕球由来 ErrorBaseProb）。
    /// issue #532 で×1.29（0.0266→0.0343・捕球60/送球40の按分維持）。
    /// issue #810（2026-11-09）で 0.0343→0.0280：受け手の捕球ミス(<see cref="ReceiveErrorBaseProb"/>)を三段目として
    /// 新設した分だけ再配分（捕球・送球・受け手の按分は概ね48/34/18）。決定論baselineは再生成済み。
    /// issue #1164（2026-11-20）で 0.0280→0.1250：按分が実測で捕球81.4%/悪送球7.9%/受け手10.8%に偏っていた
    /// （お手玉・フライ落球が按分を食っていた）のを、オーナー決定の捕球48/悪送球34/受け手18へ校正
    /// （実測2000試合×seed7/42/99/2024で捕球46.5–49.0%/悪送球32.7–34.2%/受け手16.5–18.9%）。
    /// 回収レース（<see cref="WildThrowScatterSigmaM"/>）で約半分がアウトに戻る分を見込んで大きく上げた。
    /// その後 #2327 で 0.113、さらに 0.105 へ（いまの値は既定値と YAML を見る）。</summary>
    public double ThrowErrorBaseProb { get; init; } = 0.105;
    /// <summary>送球精度(ThrowAccuracy−50)あたりの送球エラー確率の減少幅。精度が高いほど悪送球が減る。
    /// クランプは捕球エラーと同じ ErrorMinProb/ErrorMaxProb を流用。</summary>
    public double ThrowErrorAccuracySlope { get; init; } = 0.004;

    // 送球の逸れ（内野ゴロ→一塁, issue #858）。盗塁送球（StealResolver, issue #841）と同じ
    // ThrowScatterModel を通す。<see cref="ThrowErrorBaseProb"/>/<see cref="ThrowErrorAccuracySlope"/> は
    // そのまま残し「確率係数」として使うが、判定の形を二値ロールから「2次元の逸れをサンプルして
    // 閾値と比べる」へ差し替える（<see cref="ThrowScatterModel.WildThresholdCmForProbability"/>で
    // 確率→閾値へ逆算＝同じ確率カーブを保ったまま rng の消費が1→2系統に増えるだけ、不変条件#5）。
    /// <summary>横の逸れ1cmあたり追加される秒（寄る・足が離れる分）。盗塁送球と同値を既定にする
    /// （<see cref="KokoSim.Engine.Match.Game.BaserunningCoefficients.StealThrowScatterLateralSecPerCm"/>）。</summary>
    public double ThrowScatterLateralSecPerCm { get; init; } = 0.0015;
    /// <summary>浮いた（高い）逸れ1cmあたり追加される秒（ミットを下ろす分）。</summary>
    public double ThrowScatterHighSecPerCm { get; init; } = 0.0010;
    /// <summary>低い（ショートバウンド側）逸れ1cmあたり追加される秒（捕り直す分。高い側より重い）。</summary>
    public double ThrowScatterShortHopSecPerCm { get; init; } = 0.0030;
    /// <summary>受け手Catching(-50)あたりの遅れ縮小の傾き。既定の受け手は league average（Catching50＝恒等）
    /// ＝個別の一塁手Catchingは読まない（この送球だけでは受け手が特定できない呼び出し site もあるため、
    /// 全文脈で同じ既定にして帯への影響をゼロに保つ）。</summary>
    public double ThrowScatterCatchingReliefSlope { get; init; } = 0.004;
    /// <summary>遅れ縮小倍率の下限（最速側クランプ）。</summary>
    public double ThrowScatterCatchingReliefMinFactor { get; init; } = 0.60;

    // 受け手の捕球ミス（内野ゴロ→一塁の3段階目, issue #810 / design-14 P1-6b 追記）。捕球ロール(Catching)→
    // 送球ロール(ThrowAccuracy)を通過した（＝送球自体は正確）後に、受け手の一塁手が正確な送球を落とす／
    // ショートバウンドを捕れない失策を引く。base が正（<see cref="ReceiveErrorBaseProb"/>）ならロールを引く。base=0.0 にすると
    // 「ロールを一切引かない」＝2段判定と乱数消費順・結果とも完全一致（ThrowErrorBaseProb と同じ gating 方式）。
    /// <summary>受け手の捕球ミスの基準確率（一塁手 Catching50時）。issue #810で正値化＝捕球・送球の両方から
    /// 再配分し errors_per_game を帯内（1.8–3.6）に保った（捕球・送球・受け手の按分は概ね48/34/18）。
    /// 一塁手自身が処理した打球（受け手が別にいない）には適用しない。
    /// issue #1164（2026-11-20）で 0.0150→0.0370：悪送球の確率を上げた分、三段目（受け手）に到達する
    /// 母数が減るので、按分18%を保つため基準確率も上げた。
    /// issue #1685 で 0.0370→0.028：お手玉の失策を作り直して総数が変わった分、按分18%に戻した。</summary>
    public double ReceiveErrorBaseProb { get; init; } = 0.028;

    // 送球逸れの回収レース（design-12 §3.8, 2026-08-30）。悪送球が確定した後、逸れ幅→回収ロスを
    // 守備所要時間へ加算してもう一度同じ判定基準（defenseTime+ForceOutMarginSeconds vs runnerTime）で
    // 再評価する（拾い直しが間に合えばアウトのまま）。回収役（一塁手／右翼手）の走力・肩は実際の
    // Fielder情報（fielders）から取るため、速度の係数はここには持たない（<c>BaserunningCoefficients</c>と違い
    // 呼び出し元に実際の野手一覧が揃っているため）。
    /// <summary>悪送球1本あたりの逸れ幅の標準偏差[m]（半正規分布からサンプル）。内野送球は距離が短いため
    /// <c>BaserunningCoefficients.WildThrowScatterSigmaM</c>（バックホーム用）とは独立の値。</summary>
    public double WildThrowScatterSigmaM { get; init; } = 3.0;
    /// <summary>回収に動き出すまでの反応遅延[s]（受け手・バックアップ共通）。</summary>
    public double RecoveryReactionSeconds { get; init; } = 0.30;

    // 捕球ミス（お手玉）の回収レース（design-14 P1-6 追記, issue #817）。送球逸れの回収レースと同じ形で、
    // 捕球エラー(FieldingErrorKind.Catch)が確定した後も「弾いたら即失策」にしない。こぼれ幅→拾い直しの
    // ロスを守備所要時間へ加算し、同じ判定基準でもう一度評価する（間に合えばアウトに戻る）。球は捕球点の
    // すぐそばにあるのでバックアップ野手の概念は無く、回収役は常に処理野手自身（RecoveryReactionSeconds を共有）。
    /// <summary>捕球ミス1回あたりのこぼれ幅の標準偏差[m]（半正規分布からサンプル）。送球の逸れ幅
    /// (<see cref="WildThrowScatterSigmaM"/>)より小さい＝グラブ際で弾く距離は送球が逸れる距離より近い。</summary>
    public double CatchFumbleScatterSigmaM { get; init; } = 2.5;
    /// <summary>弾いて転がった球を地面から拾い上げる間[s]（issue #1685）。拾い直しのロス＝反応遅延
    /// （<see cref="RecoveryReactionSeconds"/>）＋こぼれ幅÷脚力＋これ。外野の拾い上げ（OutfieldPickupSeconds）と同じ
    /// 0.30秒だが、別の動作なので係数は分ける。お手玉の失策はここで起きる（もたつきの長さでは起こさない）。</summary>
    public double CatchFumblePickupSeconds { get; init; } = 0.30;

    /// <summary>内野ゴロの捕球ミス（お手玉・トンネル）の確率に掛ける守備（手さばき）の倍率の傾き（issue #1685）。
    /// 倍率 = max(<see cref="CatchErrorFieldingFactorMin"/>, 1 − (効き後の守備−50)×この値)。守備50で×1.0＝帯不変。
    /// 下手な内野手ほど握り損ね・お手玉が増える。以前はもたつきの守備伸縮（<see cref="InfieldHandleJitterFieldingSlope"/> 0.036）と
    /// お手玉のしきい値がこの差を作っていた。0.05 は守備20→80 の相手得点差を main と同水準に保つ値（ability-sweep 実測）。
    /// 0で捕球（Catching）だけで決まる。</summary>
    public double CatchErrorFieldingSlope { get; init; } = 0.05;
    /// <summary>捕球ミスの守備倍率の下限（issue #1685）。</summary>
    public double CatchErrorFieldingFactorMin { get; init; } = 0.25;

    // ファウルフライ（issue #830）。打撃の接触判定で「ファウル」になった球（弾道を持たない）のうち、
    // この割合を打ち上がったファウルとして弾道を与え、ファウルグラウンドに落ちる前に野手が届けばアウト。
    // 弾道は打席の本流と別の乱数ストリーム（Fork）で引く＝ファウル以外の打席の乱数順は変わらない。
    /// <summary>接触判定のファウルのうち、打ち上がる（捕れる可能性がある）割合。0で無効＝従来と完全一致。</summary>
    public double FoulFlyShare { get; init; } = 0.24;
    /// <summary>打ち上がったファウルの打球角度の平均・標準偏差[度]。</summary>
    public double FoulFlyLaunchMeanDeg { get; init; } = 55.0;
    public double FoulFlyLaunchSigmaDeg { get; init; } = 12.0;
    /// <summary>打ち上がったファウルの初速の平均・標準偏差[km/h]（擦った打球＝遅い）。</summary>
    public double FoulFlyExitMeanKmh { get; init; } = 100.0;
    public double FoulFlyExitSigmaKmh { get; init; } = 18.0;
    /// <summary>打ち上がったファウルの方位角の範囲[度]（絶対値。45°＝ファウルライン、180°＝真後ろ）。一様に引く。</summary>
    public double FoulFlyBearingMinDeg { get; init; } = 46.0;
    public double FoulFlyBearingMaxDeg { get; init; } = 160.0;

    // 守備ビューで見せるファウル（issue #1074・表示専用。判定・乱数には効かない）。
    /// <summary>
    /// 「野手が追ったが届かなかった」ファウルフライとして守備ビューで見せる、到達の遅れの上限[s]
    /// （一番早い野手が落下点に着く時刻 − 球の落下時刻 ≤ この値。オーナー決定 2026-11-17）。
    /// </summary>
    public double FoulViewChaseSeconds { get; init; } = 0.5;
    /// <summary>
    /// 「ポール際の大ファウル」として守備ビューで見せる、ファウルラインからの角度の幅[度]
    /// （|方位角| ≤ 45 + この値 で、両翼フェンスの距離より遠くまで飛ぶ打球）。
    /// </summary>
    public double FoulViewPoleMarginDeg { get; init; } = 8.0;

    /// <summary>三塁線・一塁線からこの角度[度]以内を抜ける低いファウルを、守備ビューで見せる（issue #3675・2027-01-02 オーナー決定・表示専用）。0＝出さない。</summary>
    public double FoulViewLineDeg { get; init; } = 5.0;

    /// <summary>
    /// トンネル（股・脇を抜けて球が外野へ行く失策, issue #632）の割合。
    /// <b>捕球エラーの内訳</b>＝失策の総数は変えず、お手玉が減ってトンネルが増える
    /// （失策率は #123/#532 で実測域へ校正済みなので動かさない）。
    ///
    /// <para>0 のときは内訳ロール自体を引かない＝乱数消費順・結果とも完全に従来どおり
    /// （<see cref="ThrowErrorBaseProb"/> と同じ恒等の作法）。正値にすると
    /// 「球が外野へ行ったから走者が還った」という因果が物理層で成立する（不変条件#1）。</para>
    /// data/coefficients.yaml と同値。
    ///
    /// <para>issue #1685 で 0.30→0.11：捕球ミスの基準確率（<see cref="ErrorBaseProb"/>）を上げた分、
    /// トンネルの件数（≈0.15〜0.18/試合）を保つよう割合を下げた。</para>
    ///
    /// <para>issue #2285 で 0.11→0.135：トンネルは正面寄りの打球だけにした。この値は<b>正面（横ずれ0）</b>の割合で、
    /// 横ずれが <see cref="TunnelShareZeroLateralM"/> で 0 になるよう直線で下げる（<see cref="FieldingResolver.TunnelShareAt"/>）。</para>
    /// </summary>
    public double TunnelShareProb { get; init; } = 0.135;

    /// <summary>
    /// トンネルの割合が 0 になる横ずれ[m]（issue #2285）。横ずれ＝本塁→捕球点の線（打球の線）から野手の初期位置までの
    /// 直角の距離。横へ大きく動いて触れるか触れないかで抜けた打球はトンネルにせず、お手玉（捕球エラー）にする。
    /// 0 以下で横ずれを見ない（一律 <see cref="TunnelShareProb"/>）。data/coefficients.yaml と同値。
    /// </summary>
    public double TunnelShareZeroLateralM { get; init; } = 3.0;

    // --- 塁打数の決定（Issue #24: 距離しきい値を廃し、転がり＋幾何＋走力の連続量で決める） ---

    /// <summary>着地後の転がりの減速度[m/s²]（芝・土の摩擦＋バウンドの損失を集約）。</summary>
    public double RollDecelMps2 { get; init; } = 2.60;

    /// <summary>
    /// 内野を抜けた球・外野に落ちた球の転がりに掛かる空気抵抗[1/m]（減速＝これ×速さ²・issue #3680）。内野の中のゴロ（<see cref="BouncePath"/>）には
    /// 掛けない＝内野手の一歩目・届く範囲は、掛けない速さで校正してある。飛んでいる打球と同じ球・同じ空気なので、
    /// ½·空気密度·抗力係数(0.35×打球の倍率1.2)·断面積÷質量＝0.00743（<c>GroundRollTests</c> が弾道の係数と一致するかを見張る）。0＝掛けない（従来）。
    /// </summary>
    public double OutfieldRollAirDragPerM { get; init; } = 0.00743;

    /// <summary>水平に近い打球（ライナー）が最初のバウンドで保持する前進速度の割合。滑って伸びる。</summary>
    public double RollRetentionFlat { get; init; } = 0.72;

    /// <summary>真上から落ちる打球（大飛球）が最初のバウンドで保持する前進速度の割合。失速して死ぬ。</summary>
    public double RollRetentionSteep { get; init; } = 0.25;

    /// <summary>フェンスに達した打球の跳ね返り処理に要する追加時間[s]（カロムの方向は当面無視）。
    /// 壁際での回収は「フェンスに当たってからこの秒数後」より早くならない（<see cref="ExtraBaseResolver.Retrieve"/>）。
    /// issue #976 追補まで、野手が先に壁際へ着いていると当たった瞬間に拾えてしまい、この秒は判定に乗っていなかった。</summary>
    public double FenceCaromSeconds { get; init; } = 1.00;

    /// <summary>
    /// 跳ね返りの遅れの立ち上がり[s]（issue #1930）。壁に当たった後に着いた野手ほど、跳ね返りを待つ秒が
    /// 0→<see cref="FenceCaromSeconds"/> へ線形に増える（当たった瞬間に着けば待たない・この秒以上遅れて着けば従来どおり）。
    /// 0以下＝無効（従来の段差＝わずかに遅れて着くだけで回収が1秒遅れる）。
    /// </summary>
    public double FenceCaromRampSeconds { get; init; } = 0.5;

    /// <summary>
    /// フェンスの反発係数（issue fence-carom-and-over-the-head-cues）。跳ね返り初速＝
    /// フェンス到達時の残速 × これ。**表示専用**（判定＝回収時刻・塁打数は
    /// <see cref="FenceCaromSeconds"/> のままで一切変わらない）。
    ///
    /// <para>高校の球場の金網＋パッドを想定して 0.30〜0.40 が出発点（監督決定 2026-08-13）。
    /// 現行の <see cref="RollDecelMps2"/>=2.60 だと、左中間へ低いライナー（フェンス到達時 17.3 m/s）で
    /// e=0.35 なら約 7m 戻る。将来は球場ごとの材質差へ拡張できる（design-13 の延長）。</para>
    /// </summary>
    public double FenceRestitution { get; init; } = 0.35;

    /// <summary>外野手が転がる打球を拾い上げるのに要する時間[s]（内野ゴロの InfieldPlayOverheadSeconds 相当）。</summary>
    public double OutfieldPickupSeconds { get; init; } = 0.30;

    // 外野手のファンブル（回収時に弾く・後逸, issue #811 / design-14 P1-6 追記）。内野の3段階（捕球/送球/受け手）
    // とは別の失策経路で、「安打の回収」そのものを外野手が仕損じる。安打の記録（Single/Double/Triple）は変えず、
    // 失策だけ外野手に付ける（安打＋失策）。難度は物理量（回収点でのボール速度。速いほど難しい・止まった球では
    // ほぼ発生しない）で決まる。発生時は球が逸れた分だけ回収が遅れ、その遅れた回収時刻で ResolveBases を
    // 解き直す＝一律の追加進塁ではなく時間勝負で塁打数が伸びる（不変条件#1）。
    /// <summary>
    /// 外野手のファンブルの基準確率（回収点でのボール速度が <see cref="OutfieldFumbleSpeedRefMps"/> 以上・
    /// Catching50時）。難度は回収点での打球速度で0〜1に連続的に伸縮する（速度0＝完全に止まった球では発生しない）。
    /// 捕球の効きは専用の <see cref="OutfieldFumbleCatchingSlope"/>/<see cref="OutfieldFumbleCatchingSlopeStrong"/> で掛ける
    /// （内野の <see cref="ErrorBaseProb"/> とは連動しない）。既定0なら「ロールを一切引かない」＝
    /// 乱数消費順・結果とも完全に従来どおり（<see cref="ThrowErrorBaseProb"/> と同じ恒等の作法）。
    /// data/coefficients.yaml と同値（issue #811で正値化・errors_per_game/outfield_error_shareの帯内で校正）。
    /// </summary>
    public double OutfieldFumbleBaseProb { get; init; } = 0.008;

    /// <summary>
    /// 外野ファンブルの捕球の効き（Catching が平均(50)未満の側）。基準確率に掛ける倍率を Catching 1段あたり
    /// この値だけ増やす（倍率＝1＋(50−Catching)×これ）。0.1625 は issue #811 で
    /// <c>ErrorCatchingSlope 0.0065 ÷ ErrorBaseProb 0.040</c> だった時点の効き。#1164 で ErrorBaseProb を
    /// 下げても外野ファンブルが連動して変わらないよう専用の値として持つ。
    /// </summary>
    public double OutfieldFumbleCatchingSlope { get; init; } = 0.1625;

    /// <summary>外野ファンブルの捕球の効き（Catching が平均超の側）。倍率＝max(0, 1−(Catching−50)×これ)。
    /// 0.025 は #811 時点の <c>ErrorCatchingSlopeStrong 0.001 ÷ 0.040</c>。</summary>
    public double OutfieldFumbleCatchingSlopeStrong { get; init; } = 0.025;

    /// <summary>
    /// 回収点でのボール速度[m/s]がこの値以上で難度1（基準確率フル）とみなす。難度は 0（停止球）〜1（この速度以上）
    /// へ線形に伸縮する。
    /// </summary>
    public double OutfieldFumbleSpeedRefMps { get; init; } = 10.0;

    /// <summary>
    /// ファンブルで球が余分に逸れる時間[s]の平均（指数分布・下限0・右に裾＝たいていは小さく弾くだけ、
    /// たまに大きく後逸する）。内野のもたつき（<see cref="InfieldHandleJitterMeanSeconds"/>）と同じ形。
    /// この時間を回収時刻へ加算してから塁打数（<see cref="ExtraBaseResolver.ResolveBases"/>）を解き直す。
    /// </summary>
    public double OutfieldFumbleDelayMeanSeconds { get; init; } = 1.2;

    /// <summary>ファンブルの遅れの上限（平均の何倍で頭打ちにするか）。<see cref="InfieldHandleJitterMaxFactor"/> と同じ趣旨。</summary>
    public double OutfieldFumbleDelayMaxFactor { get; init; } = 3.0;

    /// <summary>
    /// 送球距離1mあたりの失速係数[1/m]。到達時間 = 距離÷送球速度×(1 + 距離×この値)。
    /// 長い送球ほど山なり／中継が要るぶん遅くなることを、しきい値なしの連続量で表す。
    /// 外野の返球に加え、issue #1685 から内野ゴロ→一塁送球（<see cref="FieldingResolver.FirstBaseThrowFlightSeconds"/>）にも掛ける。
    /// </summary>
    public double ThrowDistanceDragPerM { get; init; } = 0.0045;

    /// <summary>一塁到達後の巡航速度倍率（静止からの加速を含む「本塁→一塁」平均速度に対する比）。</summary>
    public double RunningTopSpeedFactor { get; init; } = 1.15;

    /// <summary>塁を回るロス[s]（ベースを踏んでの方向転換）。</summary>
    public double BaseTurnSeconds { get; init; } = 0.30;

    /// <summary>
    /// 進塁を試みる判断マージン[s]（走者所要＋この値 ≤ 送球到達 なら次の塁を陥れる）。
    /// 送球の逸れ・捕球・タッチのロスがあるため「送球より僅かに遅い」程度なら実戦では次の塁を陥れる。
    /// </summary>
    public double ExtraBaseMarginSeconds { get; init; } = 0.05;

    /// <summary>
    /// 打者走者が<b>二塁</b>を狙う判断マージン[s]（二塁への所要＋この値 ≤ 二塁への送球到達 なら二塁を陥れる。issue #3651・
    /// 2027-01-02 オーナー指摘「二塁までいけるんちゃうかという打球でも一塁ストップがある」）。
    /// 以前は三塁と同じ <see cref="ExtraBaseMarginSeconds"/>（0.40）で、送球より0.4秒以上早く着けるときしか狙わなかった。
    /// 送球を捕ってタッチする間があるので、送球より0.1秒遅れて着く打球まで狙う（それより際どい打球は止まる）。
    /// 三塁は据え置き（下げると二塁打が三塁打へ移る）。
    /// </summary>
    public double SecondBaseMarginSeconds { get; init; } = -0.10;

    // --- 打球のバウンド（Issue #63 / OPEN-QUESTIONS Q14）: 着地後も物理層で軌道を継続する ---

    /// <summary>接地の反発係数 e（硬式球×内野土/芝の平均）。バウンド頂点は e² で減衰する。</summary>
    public double BounceRestitution { get; init; } = 0.45;

    /// <summary>接地時の動摩擦係数 μ。水平の減速量 = μ(1+e)|v⊥|。</summary>
    public double BounceFrictionMu { get; init; } = 0.50;

    /// <summary>
    /// 1回の接地で保持する水平速度の下限比（滑り→転がり遷移。一様球の理論値 5/7 ≒ 0.714）。
    /// 摩擦の力積がこれを越えて効くことはない＝水平に近い打球は滑って伸びる。
    /// </summary>
    public double BounceRollingRetention { get; init; } = 0.7143;

    /// <summary>これを下回る鉛直初速[m/s]の弾みは転がり扱いにする（弾み列の打ち切り）。</summary>
    public double BounceMinLaunchMps { get; init; } = 0.60;

    /// <summary>「バウンド」に分類する最大バウンド頂点[m]（これ未満は「ゴロ」）。</summary>
    public double BouncerApexThresholdM { get; init; } = 1.20;

    /// <summary>
    /// 「ライナー」に分類する頂点÷水平到達距離の上限（これ以下は低い弾道＝ライナー）。issue #451 で 0.10→0.15。
    /// 旧0.10では「60m飛んで頂点7〜10mの平たい球」が「フライ」を名乗り、絵（高く上がるフライ弧）と形（弾丸ライナー）が
    /// 食い違っていた（外野フライ頂点 p50=16m＝実物20〜35mの下端未満）。この分類は表示・実況（TimelineBuilder の
    /// 「痛烈なライナー！」/「高々と上がった！」）専用で、捕球可否・送球判定は <see cref="FlyApexThresholdM"/>（apex≥2.5m）で
    /// 別に決まる＝**帯不変**（BABIP・本塁打率・得点は動かない）。0.15 で外野フライ（range≥70m）の頂点 p50 が
    /// 実物オーダー（20m台・seed42/7/2024 で 20.6〜20.9m）に入り、平たい弾道はライナーとして表示される。
    /// </summary>
    public double LinerApexRangeRatio { get; init; } = 0.15;

    /// <summary>内野手がグラブを出して捕れる高さの上限[m]（跳んで届く範囲を含む）。これを越える弾みは頭上を抜ける。</summary>
    public double InfielderReachHeightM { get; init; } = 2.20;

    /// <summary>
    /// 内野手の横の守備範囲[m]（グラブ＋ダイビングで届く半径）の基準値＝守備50のときの値。打球がこの半径内を通れば
    /// 内野手は処理できる（＝内野を抜けない）。どの内野手もこの範囲で捕えられず外野まで達する強い打球だけが
    /// 「内野を抜ける」（Issue #63 やること2＝ホール／頭上の二次展開）。大きいほど内野を抜けにくい＝帯校正ノブ。
    /// 実際に使う値は守備力で変える（<see cref="KokoSim.Engine.Players.FielderAttributes.InfielderFieldingRadiusM"/>、
    /// issue #1661）: 守備50でこの値と恒等（不変条件#5）、守備が高いほど広がり低いほど狭まる。
    /// </summary>
    public double InfielderFieldingRadiusM { get; init; } = 4.20;

    /// <summary>
    /// 守備力1点あたりの守備範囲の増減[m]（issue #1661）。半径 = <see cref="InfielderFieldingRadiusM"/> +
    /// (実効守備−50)×この値。守備50で恒等（不変条件#1・design-21: 実効守備は <c>ToFielder(effect)</c> 経由）。
    /// 叩き台 0.027＝守備20/80 でおおよそ ±0.8m（下限・上限で頭打ち）。
    /// </summary>
    public double InfielderFieldingRadiusSlopeMPerPoint { get; init; } = 0.027;

    /// <summary>内野手の守備範囲[m]の下限（issue #1661）。守備が低くても崩れすぎないよう頭打ちにする。</summary>
    public double InfielderFieldingRadiusFloorM { get; init; } = 3.4;

    /// <summary>内野手の守備範囲[m]の上限（issue #1661）。守備が高くても広がりすぎないよう頭打ちにする。</summary>
    public double InfielderFieldingRadiusCapM { get; init; } = 5.0;

    /// <summary>
    /// 三塁手の守備範囲を、線の側（自分よりファウルライン寄りを通る打球）だけ縮める量[m]（issue #3665・2027-01-02 オーナー決定）。
    /// 三塁手から線までは横に3.95m＝守備範囲 4.20m の内側なので、縮めないと線の上を通る強い打球もほとんど捕れて、
    /// 三塁線を抜けるゴロが約17試合に1本しか出ない（大リーグの公開データでは約3〜4試合に1本）。線の側は逆シングル＝届きにくい。
    /// 三遊間の側・守備位置・飛びつきの実効リーチ（<see cref="InfielderDiveReachM"/>）は変えない。0＝左右で同じ。
    /// </summary>
    public double ThirdBaseLineSideReachCutM { get; init; } = 1.6;

    /// <summary>一塁手の守備範囲を、線の側だけ縮める量[m]（issue #3665）。線の側がグラブの手になるぶん、三塁手より小さい。</summary>
    public double FirstBaseLineSideReachCutM { get; init; } = 1.2;

    /// <summary>
    /// 横っ飛びで捕った後、起き上がって投げるまでに余分に掛かる時間[s]（2027-01-02 オーナー決定）。これが無いと、
    /// 腹ばいで捕った三塁手・遊撃手が、ふつうに捕ったときと同じ早さで30m先の一塁へ投げることになる。0＝横っ飛びの判定ごと無効。
    /// </summary>
    public double DiveGetUpSeconds { get; init; } = 0.5;

    /// <summary>ひざ立ちのまま投げて届く送球の距離[m]（二塁手の一塁送球は13〜19m・遊撃手と三塁手は27〜39m）。</summary>
    public double DiveKneelThrowMaxM { get; init; } = 22.0;

    /// <summary>これ以上の球速で投げられる選手[m/s]は、遠い一塁へもひざ立ちのままノーバウンドで投げる（見える肩の強さ90＝全国でもまれ）。</summary>
    public double DiveStrongArmMps { get; init; } = 38.4;

    /// <summary>横っ飛びとみなす打球: 守備範囲の端までの余り[m]の上限・グラブの側へ走る速さ[m/s]の下限・捕る球の高さ[m]の上限。</summary>
    public double DiveMaxReachLeftM { get; init; } = 0.5;
    public double DiveMinRunMps { get; init; } = 3.0;
    public double DiveMaxBallHeightM { get; init; } = 0.45;

    /// <summary>
    /// 飛びつきの実効リーチ[m]（体の中心から捕球点まで。伸ばした腕＋倒れ込む体）。
    /// <see cref="InfielderFieldingRadiusM"/> が「内野を抜けるか」の判定半径なのに対し、こちらは
    /// **処理点・処理時刻**を決める（issue fielder-body-far-from-ball-at-catch）: 半径で触れると判定した打球も、
    /// 処理は体がこの距離まで球に寄れた時刻・点で行う＝絵で野手の体が球から 3〜4m 離れたまま捕球・送球しない。
    /// 常に <see cref="InfielderFieldingRadiusM"/> 以下として扱う。
    /// </summary>
    public double InfielderDiveReachM { get; init; } = 2.0;

    /// <summary>
    /// 高く弾むバウンド（チョッパー）で内野手が待たされる時間の係数（Issue #63 やること1）。
    /// 待ち時間 = この係数 × √(2×最大バウンド頂点/g)＝頂点からの自由落下時間。
    /// 大きいほど高バウンドが内野安打になりやすい。0で従来（待ちなし）。
    /// issue #1685 で 0.55→0.85 に上げたが、#1789 で 0.55 に戻した（いまの値は既定値と YAML を見る）。
    /// 内野安打の校正をもたつきから実際の起き方へ移した一つ（高く弾んだ打球は落ちてくるのを待つ）。
    /// 1.0（頂点から地面まで）は待ちすぎ＝落ちてくる途中のグラブの高さで捕る分を残す。
    /// </summary>
    public double ChopperWaitFactor { get; init; } = 0.55;

    /// <summary>内野境界の通過時刻を求める走査の時間刻み[s]（頭上抜けの判定精度）。</summary>
    public double InfieldInterceptStepSeconds { get; init; } = 0.02;

    /// <summary>
    /// 投手がゴロを処理するときの追加反応遅延[s]（Issue #261）。投手は投球フォロースルー直後で守備体勢が
    /// 崩れているため、中央付近を通る打球でもマウンド前の一点しか実質的に捕れない。この遅延を投手の到達時間に
    /// 上乗せすることで、中堅寄りへ転がる打球は二遊間へ渡り、投ゴロが真のセンター返し・弱い前ゴロに収束する。
    /// 0で従来（投手も他内野手と同じ反応）。処理野手の割り当てにのみ効き、頭上抜け判定（帯校正）には影響しない。
    /// </summary>
    public double PitcherFieldingReactionPenaltySeconds { get; init; } = 0.35;

    // --- 内野の到達の式（加速・横移動・強打球, issue #1789 やること4②）---
    // FielderReachSeconds（走って詰める距離÷脚力＋反応遅延、だけ）は「止まった状態から一歩目で全力」
    // 「横・前・後ろが同じ速さ」「打球の強さで一歩目の遅れが変わらない」の3点が甘く、二遊間がどの方向の
    // 強いゴロにも定位置から広く追いつけてしまっていた（センター前の安打がほぼ出ない・issue #1640と同根）。
    // 3つの係数は中立（旧式と同一）に近づけることができる: Accel→∞・LateralSpeedFactor=1・
    // FastGrounderReactionThresholdMps=∞ がそれぞれの無効値。
    //
    // 採用（2026-11-29・オーナー承認 案R。Accel は後に 6.0 へ・InfielderAccelMps2 の remarks）: Accel=14（当時）と FastGrounderReaction* を有効、LateralSpeedFactor は中立
    // （0.9 でも抜ける割合が 2.0→2.6% しか動かず得点だけ +0.1 したため）。加速で間を抜けるゴロが増える一方、
    // 処理点が遅れて内野安打も増えるので、内野安打の側（InfieldHandleJitterMeanSeconds 0.12→0.08・ChopperWaitFactor
    // 0.85→0.55・ChargeThrowPenaltySeconds/ChargeThrowSpeedPenalty/AwayMomentumThrowSpeedPenalty を0。ただし AwayMomentumThrowSpeedPenalty はその後 #2453 で 0.15）を締めて
    // 得点帯を保った。80,000打席 seed42: ゴロが内野を抜ける割合 2.0%→6.7%（間の方向で11〜12%・正面は1%のまま）、
    // 内野安打 ゴロの8.9%→3.4%。夏場帯の上限 6.35→6.45・併殺帯の下限 1.00→0.90 を張り直した（data/balance-targets.yaml）。

    /// <summary>
    /// 野手の加速度[m/s²]（止まった状態からトップスピード=<see cref="KokoSim.Engine.Players.FielderAttributes.SprintSpeedMps"/>
    /// に乗るまでの立ち上がり）。旧式は距離をすべてトップスピードで割っていた（一歩目から全力）。
    /// 距離 d の走行時間 = d≤トップスピード²/(2×この値) なら √(2d/この値)、それ以外は
    /// トップスピード/この値 + (d−トップスピード²/(2×この値))/トップスピード。
    /// 大きいほど旧式に近い（∞＝無効値）。いまの値は既定値と YAML を見る（経緯は冒頭のメモと下の remarks）。
    /// </summary>
    /// <remarks>issue #2131（2026-12-06・オーナー承認）: 14→7.5。ゴロの安打率 8.5→19.5%（打球の抗力 1.2 倍で消えた長打の代わり）。
    /// issue #2142（2026-12-07・オーナー承認）: 7.5→6.0。ゴロが内野を抜けやすくして、非力なチームの得点を戻す。
    /// issue #3434（2026-12-28・オーナー承認）: 6.0→7.5。四死球を増やした分の得点を戻す（10ヤード 1.87→1.75秒。9 だと人の足より速い）。</remarks>
    public double InfielderAccelMps2 { get; init; } = 7.5;

    /// <summary>
    /// 横（<see cref="KokoSim.Engine.Core.Vector3D.X"/>方向＝一塁/三塁側）へ動くときのトップスピード倍率
    /// （issue #1789 やること4②）。クロスオーバーステップを要る横の動きは前後より遅い。
    /// 実効トップスピード = SprintSpeedMps×(1−横移動の割合×(1−この値))。横移動の割合は守備位置→捕球点の
    /// 変位をX（横）とZ（奥行き）成分へ分け、|ΔX|/(|ΔX|+|ΔZ|) で見る（0=完全に前後、1=完全に横）。
    /// 1.0＝割引なし（現状の既定。効きが小さく得点だけ動いたため。冒頭のメモ）。
    /// </summary>
    public double InfielderLateralSpeedFactor { get; init; } = 1.0;

    /// <summary>
    /// 外野手の加速度[m/s²]（issue #1802）。空中捕球（着地点・通り道のライナー）の到達時間に効く（外野の打球回収には効かせない）。
    /// 式は <see cref="InfielderAccelMps2"/> と同じ（立ち上がり距離までは等加速度、その先はトップスピード）。
    /// 0以下＝無効値（旧式＝一歩目から全力）。
    /// <para>採用値 6.0（issue #1802）: 旧式は滞空の短いライナーに甘かった（打ってから 2.28s で 10.4m 先の打球を 97% 捕る。
    /// Statcast では投球から 2.7s＝打ってから約 2.28s・34ft で 6%）。加速 6 と <see cref="OutfieldCatchReachFactor"/> 1.08 の組で
    /// 66% まで下がり、外野の捕球率（53.0%）・得点・打率は main とほぼ同じ。捕球率50%の距離は打ってから 2.88/4.33/5.48s で
    /// 15.5/26/35.5m（MLB 約13/26/35m。main 16/25/32m）＝長い飛球はメジャーの形に合い、短いライナーはまだ甘め。外野の打球回収には効かせない
    /// （<see cref="FieldingResolver.ReachTime"/> の注記）。</para>
    /// </summary>
    public double OutfielderAccelMps2 { get; init; } = 6.0;

    /// <summary>
    /// 外野手が転がる球を拾いに行くときの加速度[m/s²]（issue #1930）。0以下＝無効（一歩目から全力の旧式）。
    /// 空中捕球（<see cref="OutfielderAccelMps2"/>）とは別の係数＝長打・進塁への効きを独立に校正する。
    /// issue #3680（2027-01-02 オーナー決定）: 20→6＝人の脚（フライを追うときと同じ）。20 は得点を帯に入れるための値で、正面のゴロを早く拾いすぎていた。
    /// </summary>
    public double OutfielderRetrieveAccelMps2 { get; init; } = 6.0;

    /// <summary>
    /// 外野手が転がる球を追うときの最高速の倍率（issue #3680）。同じ人の脚なので、走者（<see cref="RunningTopSpeedFactor"/>）と同じ値。
    /// </summary>
    public double OutfielderRetrieveTopSpeedFactor { get; init; } = 1.15;

    /// <summary>
    /// 外野手が後ろ（本塁から遠ざかる向き）へ走るときのトップスピード倍率（issue #1802）。背走は前や横より遅い
    /// （Statcast の Catch Probability も向きと壁の近さを入れている）。実効トップスピード =
    /// SprintSpeedMps×(1−後ろへの割合×(1−この値))。後ろへの割合は定位置→目標の変位の、本塁から定位置へ向かう
    /// 向きの成分の割合（前・横は0）。1.0＝割引なし。
    /// </summary>
    public double OutfielderBackSpeedFactor { get; init; } = 1.0;

    /// <summary>
    /// 強い打球で一歩目の反応が遅れ始める、打球の水平速度のしきい[m/s]（issue #1789 やること4②）。
    /// 判定時点の打球速度（<see cref="BouncePath.HorizontalSpeedAt"/>）がこれを上回るぶんだけ、
    /// 読みに手間取る追加反応遅延（<see cref="FastGrounderReactionExtraSecPerMps"/>・上限
    /// <see cref="FastGrounderReactionExtraMaxSeconds"/>）が反応遅延へ乗る。30.0≈108km/h（これ以下は変化なし）。
    /// ∞＝無効値（常に変化なし）。効きは小さい（外すと抜ける割合 −0.6pt）が、強い打球ほど読みに手間取る形として有効。
    /// </summary>
    public double FastGrounderReactionThresholdMps { get; init; } = 30.0;

    /// <summary>しきいを超える打球速度1m/sあたりの追加反応遅延[s]（issue #1789 やること4②）。</summary>
    public double FastGrounderReactionExtraSecPerMps { get; init; } = 0.02;

    /// <summary>強打球の追加反応遅延の上限[s]（issue #1789 やること4②）。</summary>
    public double FastGrounderReactionExtraMaxSeconds { get; init; } = 0.16;

    /// <summary>
    /// 弱いゴロで内野手の一歩目が遅れ始める、ゴロになった時点の打球の水平速度のしきい[m/s]（issue #2453・案C）。
    /// 当たり損ねは打球の行方（どちらへ転がるか・どこで止まるか）を読むのに手間取る＝一歩目が遅れ、
    /// 野手の間の良いコースなら外野へ抜けることがある。速さは打球ごとに1つ（ゴロになった時点）で決め、
    /// その打球のどの点を見るときも同じ遅れを足す。これ以上の打球は変化なし。
    /// </summary>
    public double SoftGrounderReadThresholdMps { get; init; } = 27.0;

    /// <summary>弱いゴロの一歩目の遅れが上限に達する、ゴロになった時点の水平速度[m/s]（issue #2453）。しきいとの間は比例。</summary>
    public double SoftGrounderReadFullMps { get; init; } = 21.0;

    /// <summary>
    /// これより遅いゴロでは一歩目の遅れを0へ戻し始める水平速度[m/s]（issue #2453）。本塁の前で止まりかける
    /// ぼてぼては投手・捕手・三塁手が前へ突っ込んで捕る打球で、行方を読む手間が無い。0＝戻さない。
    /// <see cref="SoftGrounderReadFullMps"/> から <see cref="SoftGrounderReadFadeOutMps"/> へ向けて比例で0へ戻す。
    /// </summary>
    public double SoftGrounderReadFadeFromMps { get; init; } = 17.0;

    /// <summary>一歩目の遅れが0に戻る水平速度[m/s]（issue #2453）。<see cref="SoftGrounderReadFadeFromMps"/> 参照。</summary>
    public double SoftGrounderReadFadeOutMps { get; init; } = 13.0;

    /// <summary>弱いゴロの一歩目の遅れの上限[s]（issue #2453・2026-12-21 オーナー決定「中くらい」）。0＝無効。
    /// 試算の「中くらい」（30m/s未満・最大0.5秒）は止まりかけのぼてぼてを内野安打にしすぎた（80km/h未満の安打率 17→48%）ため、
    /// 遅れを中くらいの弱いゴロに寄せて上限を0.4秒にした（100〜120km/h の外野へ抜ける率 5→14%は試算どおり）。
    /// 2026-12-23 オーナー決定: 統計の検査（投打差の格子 P35×B75 の被打率・投手のゴロ×相手の弾道の向き）に収まるよう 0.4→0.2秒
    /// （帯は広げない。0.25秒で組み合わせの検査が赤）。100〜120km/h の外野へ抜ける率 5→8.6%。
    /// 2027-01-02 オーナー決定: 0.4秒へ戻した（#3434 で内野手の加速が 6.0→7.5 になり、弱いゴロにまた追いつくようになっていた。
    /// 2つの検査は0.4秒でも帯の中）。投手には掛けない（<see cref="FieldingResolver.ReadSecondsFor"/>）。</summary>
    public double SoftGrounderReadMaxSeconds { get; init; } = 0.4;

    // --- 前進捕球（チャージ, issue #630）---
    // 従来は処理野手が「守備位置に最も近い経路上の点」で打球を待った＝ボテボテのゴロほど長く突っ立って
    // 待つ絵になり、内野安打が転がっていた。緩い打球だけ前へ出て早い時刻・本塁寄りの点で捕る。
    // 乱数は引かない（幾何と時間だけ＝不変条件#1/#2）。

    /// <summary>
    /// 前進捕球を始める打球の「緩さ」しきい[m/s]（待って捕るときの打球速度）。この速度で前進量0、
    /// 静止球で前進量が上限いっぱいへ直線的に増える（＝しきいの前後で絵と判定が不連続に飛ばない）。
    /// 強い打球は前進量0＝<b>従来と完全に同じ捕球点・処理時刻</b>になる。
    ///
    /// <para>30.0＝オーナー選択（2026-08-13）。「強い当たりでも3〜4m詰める・緩い当たりは思い切り突っ込む」水準で、
    /// 実測では遊撃定位置への 86km/h のゴロが 2.18s/39m地点 → 1.88s/35m地点、115km/h のゴロが
    /// 1.51s/39m → 1.39s/36m。母集団では平均捕球が 1.237→1.191s。減った内野安打は
    /// <see cref="ForceOutMarginSeconds"/> を 0.60→0.72 へ厚くして水準ごと戻していた（帯は書き換えていない）。
    /// この余裕は後に物理層のもたつき（<see cref="InfieldHandleJitterMeanSeconds"/>）へ移し、現在の
    /// <see cref="ForceOutMarginSeconds"/> は 0.0。</para>
    /// </summary>
    public double ChargeSlowBallSpeedMps { get; init; } = 30.0;

    /// <summary>コーナー（投手・一塁手・三塁手）が前へ出られる距離[m]（最短の守備範囲からの上乗せ）。
    /// 一塁が近く送球が短いぶん、実戦でも思い切って突っ込める役割。</summary>
    public double ChargeMaxAdvanceCornerM { get; init; } = 6.0;

    /// <summary>ミドル（二塁手・遊撃手）が前へ出られる距離[m]。一塁までの送球が長く、
    /// 体勢を崩すと間に合わないぶんコーナーより浅い。
    ///
    /// <para><b>4.0 → 10.0（issue middle-infielder-charge-cap）</b>: 4m は 30 m/s 分母の線形係数が掛かって実効 1〜2.4m
    /// ＝遊撃・二塁が正面のボテボテに 2〜3m しか出ず立って待っていた（実測: 79 km/h 遊撃正面で 3.3m/2.25s→内野安打。
    /// 上限なしで会える最速点は 9.6m/1.76s）。コーナーの 6m は上限なしと同値だったので触らない。突っ込んだ代償は
    /// 前進量に比例する握り替え・送球精度のペナルティが払う。</para>
    /// </summary>
    public double ChargeMaxAdvanceMiddleM { get; init; } = 10.0;

    /// <summary>前進捕球いっぱいのときの握り替え追加時間[s]（走りながら捕る＝体勢が悪い）。
    /// 前進量に比例して掛ける。前進で縮んだ捕球時刻をそのぶん食い戻す＝一方的な守備強化にしない項。</summary>
    public double ChargeThrowPenaltySeconds { get; init; } = 0.0;

    /// <summary>前進捕球いっぱいのときの送球精度の低下[点]（走りながらの送球は逸れる）。
    /// 前進量に比例して野手の ThrowAccuracy から引き、悪送球ロール（design-14 P1-6b）へ効かせる。</summary>
    public double ChargeThrowAccuracyPenalty { get; init; } = 6.0;

    /// <summary>前進捕球いっぱいのときの一塁送球の球速の低下（肩に対する割合, issue #1685）。前進量に比例。
    /// 前へ突っ込みながら捕って投げる送球（ボテボテ）は足を踏ん張れず球が弱い＝送球の飛行が延びる
    /// （<see cref="FieldingResolver.FirstBaseThrowFlightSeconds"/>）。保持（捕ってから投げるまで）には足さない。</summary>
    public double ChargeThrowSpeedPenalty { get; init; } = 0.0;

    /// <summary>一塁と真逆へ全力で流れながら捕ったときの一塁送球の球速の低下（肩に対する割合, issue #1685）。
    /// 流れ率（<see cref="FieldingResolver.AwayMomentumFraction"/>）に比例。三遊間・二遊間の深い所で捕って
    /// 体が一塁と逆へ流れている送球は弱い＝送球の飛行が延びる。</summary>
    public double AwayMomentumThrowSpeedPenalty { get; init; } = 0.15;

    /// <summary>体勢による一塁送球の球速の倍率の下限（issue #1685）。前進と流れが重なっても肩の半分は出る。</summary>
    public double InfieldThrowSpeedFactorMin { get; init; } = 0.50;

    /// <summary>体勢による一塁送球の弱まりが満額になる送球距離[m]（issue #1685）。これより短い送球は距離に比例して
    /// 弱まりを薄める＝一塁手→ベースカバーの投手のような短いトスは、下半身を使わないので体勢の影響を受けにくい。
    /// 0以下で常に満額。</summary>
    public double InfieldThrowPostureFullDistanceM { get; init; } = 20.0;

    /// <summary>イレギュラーバウンドの発生確率（一律。球場の土質との接続は将来の別Issue）。</summary>
    public double IrregularBounceProb { get; init; } = 0.030;

    /// <summary>イレギュラー時の横ぶれの最大角[deg]（±この範囲で一様）。</summary>
    public double IrregularBounceLateralDeg { get; init; } = 12.0;

    /// <summary>イレギュラー時の反発係数の揺らぎ幅（e が ×[1−この値, 1+この値] の範囲で振れる）。</summary>
    public double IrregularBounceRestitutionSwing { get; init; } = 0.60;

    /// <summary>イレギュラーバウンドで処理する打球のエラー確率への加算。</summary>
    public double ErrorIrregularBonus { get; init; } = 0.10;

    // --- 内野ゴロの捕球エラーの難しさ（issue #2286・2026-12-12 オーナー決定 案1＝横ずれだけ） ---
    /// <summary>
    /// 横ずれ（野手の初期位置→打球の線）1mあたりの捕球エラーの倍率の増え方（基準 <see cref="CatchErrorLateralRefM"/> からの差に掛ける）。
    /// 0.15＝正面（0〜1m）で約0.6倍・6m以上で約1.6倍（実測: エラー率 5.9%〜14.6%）。以前は横ずれによらず9〜10%で一定だった。
    /// 総数は <see cref="ErrorBaseProb"/> を割り戻して保つ（0.085→0.082）。
    /// </summary>
    public double CatchErrorLateralSlope { get; init; } = 0.15;
    /// <summary>倍率が1になる横ずれ[m]（内野ゴロのアウトの中央値付近）。</summary>
    public double CatchErrorLateralRefM { get; init; } = 2.9;
    /// <summary>
    /// 打球の速さ1m/sあたりの捕球エラーの倍率の増え方（基準 <see cref="CatchErrorSpeedRefMps"/> からの差に掛ける）。0＝使わない（案2は不採用：
    /// 大きく横へ動いて捕る打球は捕るころには遅く、狙いと逆の向きが混ざった）。測り直し用に口だけ残す（Balance <c>catch-error-range</c>）。
    /// </summary>
    public double CatchErrorSpeedSlope { get; init; } = 0.0;
    /// <summary>倍率が1になる捕球時の打球の速さ[m/s]。</summary>
    public double CatchErrorSpeedRefMps { get; init; } = 15.0;
    /// <summary>難しさの倍率の下限・上限。</summary>
    public double CatchErrorRangeFactorMin { get; init; } = 0.3;
    public double CatchErrorRangeFactorMax { get; init; } = 3.0;

    // --- 通り道のライナー捕球（issue #1135） ---
    // 従来は空中捕球（isFly）を着地点だけで判定していた。遊撃手の胸の高さを通って外野へ落ちる
    // ライナーは、着地点（外野）基準の NearestReach には遊撃手が候補として出てこず安打になっていた。
    // 低いライナー（頂点<FlyApexThresholdM）はゴロ経路で、着地（最初のバウンド）前の空中は一切判定して
    // いなかった。ここで打球の飛行経路を時間で走査し、野手がその時刻までにその点へ届き、球がグラブの
    // 届く高さにあれば、着地点を待たずにノーバウンド捕球（アウト）とする（design-12 §4.7 の前提）。

    /// <summary>
    /// 飛行経路のノーバウンド捕球で野手の届く高さの上限[m]（<see cref="InfielderReachHeightM"/> と同じ
    /// 「グラブ＋跳んで届く」基準を、内野・外野を問わず全野手に適用する）。0以下＝この判定を無効化し
    /// 従来どおり着地点基準の判定だけに戻す（恒等）。
    /// </summary>
    public double LineDriveReachHeightM { get; init; } = 2.20;

    /// <summary>飛行経路を走査する時間刻み[s]（<see cref="InfieldInterceptStepSeconds"/> と同趣旨・独立の値）。</summary>
    public double LineDriveScanStepSeconds { get; init; } = 0.02;

    /// <summary>
    /// 内野手が飛球の<b>降下区間</b>で捕れる高さの上限[m]（issue #1904）。通り道のライナー捕球は飛球の上昇区間しか
    /// 見ないため、内野手の頭を越えて内野の後ろ（内野の深さ〜外野の定位置の間）へすぐ落ちる低い飛球は、着地点まで
    /// 背走しないと捕れない扱いになり、ほぼ全部安打だった。内野手（一・二・三・遊）だけ、落ちてくる途中のこの高さ
    /// 以下の点でも迎えて捕れるとする（到達・予算の式は上昇区間と同じ＝人の脚力と反応の範囲を超えない）。
    /// 背走しながら肩越しに捕る想定だが、いまの既定は <see cref="LineDriveReachHeightM"/> と同じ2.2m（どちらも2.20）。0以下＝無効。
    /// </summary>
    public double InfieldDescendingCatchHeightM { get; init; } = 2.2;

    /// <summary>
    /// 外野手優先の境目[m]（オーナー承認 2026-12-30）。内野手が定位置からこの距離以上、後ろへ下がって捕る飛球は、外野手も捕球予算の内側に
    /// 届くなら、前へ出てくる外野手が捕る。捕り手は到達の早い順で選ぶため、反応と出足の速い内野手が25m背走して、すぐ後ろの外野手より
    /// 先に捕っていた（どちらも届く飛球の全部）。これより浅い飛球と、外野手が届かない飛球は従来どおり。0以下＝無効。
    /// </summary>
    public double OutfielderPriorityBackM { get; init; } = 15.0;

    /// <summary>
    /// お見合い（2人の間にフライが落ちる・オーナー承認 2026-12-30）。滞空 <see cref="FlyMixupMinHangSeconds"/> 以上の高いフライで、捕る野手と
    /// <see cref="FlyMixupReachGapSeconds"/> 以内の差で着ける野手がもう1人いるとき、この確率で安打になる（2人の捕球の平均が50のとき）。0以下＝無効。
    /// 対象は1試合に約1.3本＝内野どうしの割り引き（<see cref="FlyMixupInfieldMult"/>）込みで10試合に1回ほど起きる。
    /// </summary>
    public double FlyMixupBaseProb { get; init; } = 0.090;
    /// <summary>2人の捕球の平均が1上がるごとに下がる確率。</summary>
    public double FlyMixupCatchingSlope { get; init; } = 0.0029;
    /// <summary>お見合いの確率の下限・上限。</summary>
    public double FlyMixupMinProb { get; init; } = 0.012;
    public double FlyMixupMaxProb { get; init; } = 0.190;
    /// <summary>
    /// 2人とも内野手（投手・捕手を含む）のときに、起きる割合へ掛ける倍率（オーナー決定 2026-12-30「内野と外野で確率分けて。一塁と二塁のお見合いは少なく」）。
    /// 内野どうしは近くて声が届く。外野手が1人でも絡めば 1。
    /// </summary>
    public double FlyMixupInfieldMult { get; init; } = 0.30;
    /// <summary>2人が着く時刻の差の上限[s]・対象にする滞空の下限[s]。</summary>
    public double FlyMixupReachGapSeconds { get; init; } = 0.6;
    public double FlyMixupMinHangSeconds { get; init; } = 2.5;
    /// <summary>落ちた球を拾いに行くまでのためらい[s]。</summary>
    public double FlyMixupHesitateSeconds { get; init; } = 0.9;

    /// <summary>
    /// インフィールドフライ（issue #3531）で「内野手が普通の守備で捕れる」とみなす条件: 滞空の下限[s]・落下点へ着いてからの余裕の下限[s]・
    /// 内野手が落下点まで走る距離の上限[m]。宣告は約8試合に1回。滞空の下限を大きくすれば宣告しなくなる。
    /// </summary>
    public double InfieldFlyMinHangSeconds { get; init; } = 2.5;
    public double InfieldFlyMinMarginSeconds { get; init; } = 0.8;
    public double InfieldFlyMaxRunM { get; init; } = 15.0;
    /// <summary>打球が上がり切ってから審判が手を上げるまで[s]。</summary>
    public double InfieldFlyCallDelaySeconds { get; init; } = 0.25;
}
