using System.Collections.Generic;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// 表示層→物理層の投球系変換係数（不変条件#1: 変換式の集約点）。
/// 値は KokoSim.Config が data/coefficients.yaml から生成して注入する。既定値は設計書02 §1.2 の初期値。
/// </summary>
public sealed record PitchingCoefficients
{
    /// <summary>コントロール→散布σ の切片[cm]（設計書02: 30 − C×0.22）。</summary>
    public double ControlSigmaInterceptCm { get; init; } = 30.0;

    /// <summary>コントロール→散布σ の傾き[cm/能力1]。</summary>
    public double ControlSigmaSlopeCmPerPoint { get; init; } = 0.22;

    /// <summary>散布σの下限[cm]（超高コントロールでも0にしない）。</summary>
    public double ControlSigmaMinCm { get; init; } = 2.0;

    /// <summary>
    /// 制球50未満の側だけに足す散布σの傾き[cm/能力1]（issue #1589）。σ に ＋この値×(50−C) を足す。
    /// 制球の低い投手を「四球で崩れる」投手にするための非対称項。50以上は従来の一次式のまま＝好投手の四球の床は動かない。
    /// issue #3434 で 0.27→0.12（全員の四球を増やしたので、制球の低い投手だけ増えすぎるのを戻す）。
    /// </summary>
    public double ControlSigmaExtraBelowCmPerPoint { get; init; } = 0.12;

    /// <summary>
    /// 制球50超の側だけに足す散布σの傾き[cm/能力1]（issue #1988）。σ から この値×(C−50) を引く（=50超でσが
    /// さらに縮む）。50未満の側（<see cref="ControlSigmaExtraBelowCmPerPoint"/>・issue #1589）は変えない対称の非対称項。
    /// Zone%/F-Strike% は σ の飽和曲線（頭打ち）に乗るため、一次式の傾き一本だけだと 50→80 の伸びが 20→50 より
    /// 頭打ちになる（後半÷前半 0.32〜0.40）。50超だけ追加でσを縮め、50超の伸びを強める（オーナー決定 2026-12-02）。
    /// </summary>
    ///
    /// <para>0.25＝実測（ability-sweep --metrics・2000試合・pitcher_control 20→80）: Zone% 後半÷前半 0.32→0.73・
    /// BB/9 0.25→0.34（8.80→1.29）。単独でこの値だけ上げると A/S投手 vs 格下打者（matchup grid）の四球が0へ消える
    /// （walk-rate-floor-vs-elite-pitcher の再発）ため、<see cref="KokoSim.Engine.Match.Batting.BattingCoefficients.AimSpreadControlSlopePerPoint"/>
    /// も 0.008→0.017 へ同時に上げて床を保つ（そちらのコメントに実測。0.017が上限＝0.018以上は別件の既存境界ケースに当たる）。
    /// 0.30 超だと P90vsB75 の四球率が帯上限（0.13）を割る側へ振れる。</para>
    public double ControlSigmaExtraAboveCmPerPoint { get; init; } = 0.25;

    /// <summary>
    /// 制球の形（投手の隠し能力・issue #2057・2026-12-06 オーナー承認＝案a）の四球率を揃える補正 g＝r^α の、横に散る側（r&lt;1）の α。
    /// 縦σ＝σ×√r×g・横σ＝σ÷√r×g（<see cref="ControlScatter.Sample(double, double, int, int, PitchingCoefficients, Core.IRandomSource, double)"/>）。
    /// ゾーンが縦長なので、補正なしだと横に散る投手ほど四球が増える（強さ50同士・おまかせ・2000試合: r0.67 10.0%／1.0 8.85%／1.5 8.55%）。
    /// 側ごとに測って決めた（2シード平均: r0.67 8.73%・0.8 8.52%・1.0 8.71%・1.25 8.68%・1.5 8.81%＝揺れ±0.3pt の中）。
    /// 縦に散る側（<see cref="ControlShapeTallExponent"/>）より大きいのは、横の外れの方が四球に効く（横は狭い）ため＝応答が非対称。
    /// </summary>
    public double ControlShapeWideExponent { get; init; } = 0.12;

    /// <summary>制球の形（issue #2057）の補正 g＝r^α の、縦に散る側（r&gt;1）の α。理由と実測は <see cref="ControlShapeWideExponent"/>。
    /// issue #3434 で 0.03→0.01（四球を増やした後に揃え直した）。</summary>
    public double ControlShapeTallExponent { get; init; } = 0.01;

    /// <summary>
    /// コントロール表示値(1〜100)から本塁面での投球散布の標準偏差σ[m]を求める。
    /// 設計書02 §1.2: σ = 30 − C×0.22 [cm]（例: C50→19cm。制球50超は追加で縮み、C100は下限の2cm）。制球50未満は ＋extraBelow×(50−C)（issue #1589）、
    /// 制球50超は −extraAbove×(C−50)（issue #1988）。
    /// </summary>
    public double ControlSigmaMeters(int control) => ControlSigmaMeters(control, control);

    /// <summary>
    /// 試合中の実効制球 <paramref name="control"/>（疲れ・重圧込み）と、本来の制球 <paramref name="baseControl"/> から σ[m] を求める。
    /// 一次式は実効制球で、制球50未満の上乗せ（issue #1589）は本来の制球で決める＝ばてた好投手には上乗せが乗らない。
    /// 50超の上乗せ（issue #1988）は実効制球で決める＝一次式と同じ扱い（疲れで50を割れば消える・従来と同じ一次式に戻る）。
    /// </summary>
    public double ControlSigmaMeters(int control, int baseControl)
    {
        var cm = ControlSigmaInterceptCm - ControlSigmaSlopeCmPerPoint * control;
        if (baseControl < 50)
        {
            cm += ControlSigmaExtraBelowCmPerPoint * (50 - baseControl);
        }
        if (control > 50)
        {
            cm -= ControlSigmaExtraAboveCmPerPoint * (control - 50);
        }
        if (cm < ControlSigmaMinCm)
        {
            cm = ControlSigmaMinCm;
        }
        return cm / 100.0;
    }

    // === 死球（HBP, design-14 未決F・2026-07-20）🟡 ===
    // 散布結果（本塁面の着弾位置）が打者の体側ウィンドウへ入り、回避に失敗した球は死球。
    // 窓は打者の内角側（右打者は X 負側・左打者は X 正側。符号は HandednessExtensions.InsideSign）。物理層駆動（不変条件#1）。
    /// <summary>体側ウィンドウの内縁 |X|[m]（本塁中心から。ゾーン半幅0.216+ボックス余白）。</summary>
    public double HbpBodyEdgeM { get; init; } = 0.45;
    /// <summary>体側ウィンドウの下端[m]（足元。これ未満はワンバウンド球としてボール扱い）。</summary>
    public double HbpBodyBottomM { get; init; } = 0.20;
    /// <summary>体側ウィンドウの上端[m]（肩口。これ超は頭上を抜けるボール扱い）。</summary>
    public double HbpBodyTopM { get; init; } = 1.60;
    /// <summary>体側ウィンドウに入った球を打者が避けられる確率。issue #3434 で 0.85→0.50（死球を実際の夏の地方大会の約2.5%へ）。</summary>
    public double HbpDodgeProb { get; init; } = 0.50;

    // === 抜けた変化球（issue #2445・2026-12-21 オーナー決定）===
    // 狙いより上に外れた変化球は直球との変化量の差を縮める（<see cref="HangingBreak"/>）。物理層駆動（不変条件#1）。
    /// <summary>上へのずれ[m]がこれを超えると抜け始める。</summary>
    public double HangStartM { get; init; } = 0.10;
    /// <summary>上へのずれ[m]がこれ以上で抜けが最大。</summary>
    public double HangFullM { get; init; } = 0.25;
    /// <summary>抜けが最大のとき、直球との変化量の差を何割残すか（1＝抜けない）。</summary>
    public double HangMinKeep { get; init; } = 0.40;

    /// <summary>
    /// 着弾位置 (x, y)[m] が打者の体側ウィンドウ（内角側の |X|≥内縁・高さ帯）に入るか。
    /// 内角側の符号は <see cref="HandednessExtensions.InsideSign"/>（配球の内角攻め・縁狙いと同じ式。issue #987）。
    /// </summary>
    public bool IsInHbpWindow(Handedness bats, double x, double y) =>
        bats.InsideSign() * x >= HbpBodyEdgeM && y >= HbpBodyBottomM && y <= HbpBodyTopM;

    // === 毎球の球速ばらつき（設計書02 §1.1d。最速=天井、常時は−3〜5km/h） 🟡 ===
    /// <summary>最速からの平均落差[km/h]。</summary>
    public double VelocityDropMeanKmh { get; init; } = 4.0;
    /// <summary>落差のσ[km/h]（小さいと安定、負側は天井でクランプ→たまに最速付近）。</summary>
    public double VelocityDropSigmaKmh { get; init; } = 1.8;
    /// <summary>落差の最大[km/h]（大暴落防止）。</summary>
    public double VelocityDropMaxKmh { get; init; } = 10.0;
    /// <summary>上乗せ（調子・当日の出来・全力投球）で縮めた落ち幅の平均の下限[km/h]（issue #2371・案A2）。上乗せが重なっても「ちょうど最速」の塊を作らない。</summary>
    public double VelocityDropMeanFloorKmh { get; init; } = 1.0;
    /// <summary>落差のσを平均の縮みに合わせて縮める指数（σ'＝σ×(平均/既定の平均)^この値・issue #2371・案A2）。0＝縮めない・0.5＝√に比例。</summary>
    public double VelocityDropSigmaExponent { get; init; } = 0.5;

    // === 緩急の幅（投手の隠し能力・issue #2063・2026-12-07 オーナー決定）。Match.Pitching.SpeedSpread ===
    /// <summary>カーブ・チェンジアップの球速比を実効Lv1あたり下げる量（d＝効きの入口（投球）を通した平均からのずれ）。0＝効かない。</summary>
    public double SpeedSpreadRatioPerLv { get; init; } = 0.003;
    /// <summary>動かした球速比の下限（直球比が暴れないように）。</summary>
    public double SpeedSpreadMinRatio { get; init; } = 0.70;
    /// <summary>動かした球速比の上限（緩急の幅が狭い投手でも遅い球はストレートより遅い）。</summary>
    public double SpeedSpreadMaxRatio { get; init; } = 0.92;

    // === 配球（Phase 簡略。設計書09で采配に接続） ===
    /// <summary>ストレートを選ぶ基礎シェア（残りを変化球で等分）。</summary>
    public double StraightShare { get; init; } = 0.55;

    // === カウントの癖（issue #3683・2027-01-02 オーナー決定）。PitchSelection.CountStraightShift ===
    /// <summary>
    /// カウントごとの、ストレートの割合のずれ。並びは 0-0,1-0,2-0,3-0,0-1,1-1,2-1,3-1,0-2,1-2,2-2,3-2（ボール-ストライク）。
    /// 打者有利で増え（2-0・3-0・3-1）、ストライクが先行すると減る。初球（0-0）は型の寄せも含めて使わない＝常に0。
    /// </summary>
    public IReadOnlyList<double> CountStraightShift { get; init; } = new[]
    {
        0.00, 0.06, 0.25, 0.35,
        -0.06, -0.02, 0.12, 0.27,
        -0.05, -0.08, -0.05, 0.08,
    };

    /// <summary>投手の型（ストレートの質−変化球の質の平均）が振り切れる差。</summary>
    public double CountLeanFullRankGap { get; init; } = 30.0;

    /// <summary>型で、ストレートが増える側の幅を何割動かすか（ストレートが得意＝広がる・変化球が得意＝縮む）。</summary>
    public double CountLeanScale { get; init; } = 0.6;

    /// <summary>型で、どのカウントでもストレートの割合をどれだけ寄せるか。</summary>
    public double CountLeanShift { get; init; } = 0.06;

    /// <summary>
    /// スローカーブを投げる割合（全投球に占める目安・ほかの変化球も持つ投手・issue #3256）。スローカーブは変化球の等分に入れず、
    /// 変化球を選んだ球のうち これ÷(1−ストレートの割合) の確率でスローカーブにする。抽選は変化球の1回のまま（乱数の回数を変えない）。
    /// スローカーブを持たない投手は今のまま。0以下＝ほかの変化球と同じ等分。
    /// 実測（最速132・能力50・1000試合×2 seed）: 0.15 で失点は等分と同じ（直球＋スライダー＋スローカーブ 4.33/4.48 vs 等分 4.33/4.44）。
    /// </summary>
    public double SlowCurveShare { get; init; } = 0.15;

    /// <summary>
    /// 変化球がスローカーブだけの投手の割合（全投球の目安・issue #3256）。残りはストレート。0以下＝変化球を選んだ球はすべてスローカーブ（等分と同じ）。
    /// 実測（直球＋スローカーブ・1000試合）: 割合20% 4.97・25% 4.76・30% 4.82・35% 4.49・40% 4.51・45% 4.62 失点＝35%前後がいちばん少ない
    /// （<see cref="SlowCurveShare"/> の15%だとストレートばかりになり約5.2点）。
    /// </summary>
    public double SlowCurveOnlyShare { get; init; } = 0.35;

    /// <summary>
    /// 捕手リード→球威の傾き（設計書01 §2①）。球威 += (Lead−50)×これ。
    /// 参考: 名捕手級リード100(+50)で ≈0.20、平均50で 0。
    /// </summary>
    public double CatcherLeadStuffPerPoint { get; init; } = 0.004;

    /// <summary>
    /// 捕手リード→配球選択（設計書01 §2①「投手センス＋捕手リード＋カウント＋打者の弱点から球種・コースを選択」の一部実装）。
    /// Lead が50から離れたぶんだけ、投手の中で有効な軸（ストレート=球威／変化球=キレ平均）が強い側
    /// （50未満なら弱い側）へストレート比率を最大この幅だけ動かす。<see cref="CatcherLeadStuffPerPoint"/> と同じ
    /// 対称設計（(Lead−50)に符号あり）。Lead50、または軸が互角（差0）なら恒等（帯不変）。
    /// </summary>
    public double LeadStraightShareMaxShift { get; init; } = 0.10;

    /// <summary>
    /// 捕手リード→変化球の選び分け。複数の変化球を持つ投手で、Lead が50から離れたぶんだけ
    /// weight=Rank^exponent（exponent=leadFactor×これ、符号あり）でキレ(Rank)の高い（50未満なら低い）
    /// 球種を優先して選ぶ。ちょうどLead50、または変化球1本以下は従来どおり一様抽選のまま（RNG消費列も変えない）。
    /// </summary>
    public double LeadPitchWeightMaxExponent { get; init; } = 1.0;

    /// <summary>
    /// 投手センス→配球の質（設計書01 §1.3・issue #1472）。球種の選び分けに使う「バッテリーの配球力」を
    /// 捕手リード＋(投手センス−50)×これ とする（投手センスは効き Pitching 通し）。球威の上乗せ（<see cref="CatcherLeadStuffPerPoint"/>）には
    /// 足さない＝効くのは選び方だけ。0で従来どおり（捕手リードだけ）。
    /// issue #2030（#1989・オーナー決定 2026-12-04 案A）: 0.5→4.0＝天井まで上げる。選び方のずれは
    /// <see cref="LeadStraightShareMaxShift"/> が上限で、4.0 で ±1 に飽和する（10.0 でも結果は同じ）。目安は「±10 で約14年＝小さな味付け」。
    /// </summary>
    public double PitcherSenseLeadWeight { get; init; } = 4.0;

    // === 回転のマッピング（設計書02 §2.1・設計書15 Phase E。式は PitchSpinModel に集約） ===
    // Issue #274: 球種分岐で有効軸を切り替える。issue #2250: 回転数は球速に比例させる（2026-12-10 オーナー決定 案A）。
    //   ストレート: 代表の球速v（本来の最速−毎球の平均の落ち）× SpinRpmPerKmh × (1 + (Power−50) × SpinPowerRatioPerLevel)
    //               issue #2263: v と回転数の両方を上の端でなめらかに頭打ちにする（SpinVelocityCap*・FastballRpmCap*）
    //   変化球:     球種の基準回転＝v × SpinRpmPerKmh × rpm_scale。キレ(Sharpness) → ストレートからの回転の外れ（ベクトル）を
    //               g = 1 + (Sharpness−50)×SharpnessDeviationPerLevel 倍（issue #911・2026-11-14 監督決定「キレ＝ストレートからの回転の外れの大きさ」）
    /// <summary>
    /// ストレートの回転数の球速比[rpm per km/h]（球威50・issue #2250）。145km/h で約2200rpm＝24.4 rpm/mph
    /// （MLB の平均 24.0〜24.6 rpm/mph・Rapsodo／Pitcher List／Statcast）。比が球速によらず一定なので、ホップ量は球速によらずほぼ一定になる。
    /// </summary>
    public double SpinRpmPerKmh { get; init; } = 15.17;
    /// <summary>
    /// ストレート: 球威(Power−50)1あたりの回転数の割合（issue #2250・案A）。球威25／75で ±6.8%
    /// （MLB の同じ球速の中の散らばり σ1.5/24.3≈±6% とほぼ同じ）。145km/h では今までの 6rpm/能力1 と同じ。
    /// </summary>
    public double SpinPowerRatioPerLevel { get; init; } = 0.00273;
    /// <summary>
    /// ストレートの回転数の頭打ち①：回転数を決める代表の球速の膝[km/h]（issue #2263・2026-12-11 オーナー決定 案H）。
    /// 代表の球速 v がこれを超えた分は <see cref="SpinVelocityCapWidthKmh"/> でなめらかに寝かせる
    /// （<c>knee + w·(1−exp(−(v−knee)/w))</c>・膝で傾き1・上限 knee+w）。140＋5＝代表の球速145（最速およそ149km/h）で回転が増えなくなり、
    /// それより速い投手は回転数÷球速が下がる＝ホップが少し小さくなる。0以下＝無効。変化球の基準回転には掛けない（効かなかった・#2263 の表）。
    /// </summary>
    public double SpinVelocityCapKneeKmh { get; init; } = 140.0;
    /// <summary>頭打ち①の幅[km/h]（膝の上に最大でこれだけ伸びる・issue #2263）。</summary>
    public double SpinVelocityCapWidthKmh { get; init; } = 5.0;
    /// <summary>
    /// ストレートの回転数の頭打ち②：回転数（球威込み・rpm_scale の前）の膝[rpm]（issue #2263・案H）。超えた分は
    /// <see cref="FastballRpmCapWidthRpm"/> でなめらかに寝かせる（上限 2200＋200＝2400rpm）。球速と球威が両方高い投手だけに効く。0以下＝無効。
    /// </summary>
    public double FastballRpmCapKneeRpm { get; init; } = 2200.0;
    /// <summary>頭打ち②の幅[rpm]（issue #2263）。</summary>
    public double FastballRpmCapWidthRpm { get; init; } = 200.0;
    /// <summary>
    /// 変化球: キレ(Sharpness−50)1あたりの「ストレートからの回転の外れ」の伸び縮み（issue #911・<see cref="PitchSpinModel"/>）。
    /// 回転ベクトル＝ストレート＋g×(球種の基準回転−ストレート)、g＝1＋(キレ−50)×これ（下限0）。
    /// </summary>
    public double SharpnessDeviationPerLevel { get; init; } = 0.02;

    // === 球種ごとの回転軸（設計書02 §2.1・issue #835） ===
    // 「全球種バックスピン固定」だった穴（issue #835）を塞ぐ。各球種に回転軸（tilt）と実効回転数倍率
    // （rpm_scale）を持たせ、変化量の「質」（ホップ寄り/横滑り寄り/縦落ち寄り）を球種ごとに分ける。
    // rpm_scale はグリップが生む生回転数の差とジャイロ（力を生まない）成分の両方を1つの実効倍率に
    // まとめたもの（2つの係数は式の上で完全に同じ効き方をするため、不変条件#1「変換式は一箇所」に
    // 従って1つへ集約）。値は実測で妥当性を確認した出発点（§2.1「変化の性質」の記述と整合）。
    /// <summary>球種ごとの回転軸・実効回転数倍率。<see cref="AxisFor"/> で参照する。</summary>
    public IReadOnlyList<PitchAxisCoefficients> PitchAxis { get; init; } = DefaultPitchAxis;

    private static readonly PitchAxisCoefficients[] DefaultPitchAxis =
    {
        // tiltDeg: 0=純バックスピン(ホップ) / 180=純トップスピン(落下方向を強める) / ±90=純サイドスピン
        //          (+ ＝ 投げ腕の側。左投手の+x＝一塁側、右投手は PitchSpinModel.ForThrower で反転して−x＝三塁側。issue #962)。
        new() { Type = PitchType.Fastball, TiltDeg = 0.0,   RpmScale = 1.00, SpeedRatio = 1.00 }, // バックスピンによるホップ成分
        new() { Type = PitchType.TwoSeam,  TiltDeg = 45.0,  RpmScale = 0.62, SpeedRatio = 0.98 }, // 微シュート＋微沈（縦+20/横+20cm。issue #1016）
        new() { Type = PitchType.Cutter,   TiltDeg = -27.0, RpmScale = 0.48, SpeedRatio = 0.96 }, // 小さく横滑り（縦+20/横−10cm。issue #1016）
        new() { Type = PitchType.Slider,   TiltDeg = -80.0, RpmScale = 0.62, SpeedRatio = 0.90 }, // 横の大きな変化（縦+5/横−30cm。生回転はストレート以上でもジャイロが多く実効は小さい。issue #1016）
        new() { Type = PitchType.Curve,    TiltDeg = -146.0, RpmScale = 0.64, SpeedRatio = 0.80 }, // 縦の大変化＋スライダーと同じ側（縦−30/横−20cm。issue #1016）
        new() { Type = PitchType.Fork,     TiltDeg = 0.0,   RpmScale = 0.38, SpeedRatio = 0.92 }, // 低回転の縦落ち（issue #911: 弱いバックスピン＝「ホップしない速球」。トップスピンで下に曲げる球ではない。issue #3255: 0.45→0.38＝誘発縦変化 +23→+18cm。キレ80でもトップスピンにならない（1−1.6×(1−0.38)≥0＝カーブのように山なりに描かれない）ところまで。キレが高いほどストレートから離れる＝回転が減る）
        new() { Type = PitchType.Changeup, TiltDeg = 59.0,  RpmScale = 0.56, SpeedRatio = 0.85 }, // 弱いバックスピン＋腕側＋緩急（縦+15/横+25cm。浮かない分だけ沈む。issue #1016）
        new() { Type = PitchType.Shuuto,   TiltDeg = 66.0,  RpmScale = 0.94, SpeedRatio = 0.95 }, // 打者の内側へ食い込む（縦+18/横+40cm。issue #1016）
        new() { Type = PitchType.Sinker,   TiltDeg = 56.0,  RpmScale = 0.73, SpeedRatio = 0.90 }, // 弱いバックスピン＋腕側（縦+20/横+30cm。浮かない分だけ沈む。issue #1016）
        new() { Type = PitchType.SlowCurve, TiltDeg = -150.0, RpmScale = 0.64, SpeedRatio = 0.70 }, // カーブより遅く大きく落ちる（最速132で89km/h・縦−31/横−19cm。issue #3256）
        new() { Type = PitchType.Sweeper,  TiltDeg = -88.0, RpmScale = 0.95, SpeedRatio = 0.88 }, // スライダーより大きく横へ（最速132で112km/h・縦+4/横−44cm。issue #3256）
    };

    /// <summary>球種→回転軸。見つからなければストレート相当（フォールバック、通常は発生しない）。</summary>
    public PitchAxisCoefficients AxisFor(PitchType type)
    {
        foreach (var axis in PitchAxis)
        {
            if (axis.Type == type) return axis;
        }
        return new PitchAxisCoefficients { Type = type, TiltDeg = 0.0, RpmScale = 1.0, SpeedRatio = 1.0 };
    }

    // === 投法（サイドスロー, 設計書02 §2.2・issue #1974） ===
    // 横手は全球種の回転軸(tilt_deg)を最寄りの純サイドスピン(±90°)側へ寄せる（0=バックスピン/180=トップスピンの
    // 球（ストレート・フォーク）は腕側＝+90°を優先）。tiltが0の球（ストレート・フォーク）でも必ず正方向へ寄る＝
    // ホップ・落差が減り、横変化が生まれる（<see cref="PitchSpinModel"/> 参照）。寄せ幅は±90を跨がないようクランプする
    // （スライダー等、既に±90に近い球は伸びが小さい＝自然に頭打ち）。上手投げ(Overhand)・下手投げ(Underhand・別issue)は
    // 常に0＝恒等（不変条件#1・#4。C#既定は data/coefficients.yaml pitching.sidearm_* と一致）。
    /// <summary>横手の回転軸シフト量[deg]（0で上手投げと恒等）。</summary>
    public double SidearmTiltShiftDeg { get; init; } = 25.0;
    /// <summary>横手のスライダーの曲がる回転（rpm）の倍率（1.0で上手と同じ）。スライダーの軸は既に-80°で
    /// <see cref="SidearmTiltShiftDeg"/> の寄せが10°で止まり横幅が増えないため、回転の量で横へ滑らせる（issue #1974）。</summary>
    public double SidearmSliderRpmScale { get; init; } = 1.25;
    /// <summary>横手のリリース高さ[m]（既定1.8mより低い。観測用の弾道（3D・タイムライン）にのみ効く＝判定は回転軸だけで決まる）。</summary>
    public double SidearmReleaseHeightM { get; init; } = 1.1;
    /// <summary>横手のリリース横オフセット[m]（投げ腕側。観測専用）。</summary>
    public double SidearmReleaseLateralM { get; init; } = 0.65;
    /// <summary>上手（スリークォーターを含む）のリリース横位置の中心[m]（投げ腕側・投球板の中心から。観測専用＝判定は回転軸だけで
    /// 決まる）。Statcast の横のリリース位置はほとんどの投手が絶対値 1.4〜2.4ft（0.43〜0.73m）に入る（issue #2127）。
    /// 下手投げ（Underhand・データの箱のみ）も上手と同じ中心で読む。</summary>
    public double OverhandReleaseLateralM { get; init; } = 0.5;

    // === 投手ギア「飛ばす/流す」（設計書02 §1.1f）。エンジンフック（既定Normal） ===
    /// <summary>飛ばす: 球速天井ボーナス[km/h]。</summary>
    public double GearPushVelocityBonusKmh { get; init; } = 2.0;
    /// <summary>飛ばす: スタミナ消耗倍率。</summary>
    public double GearPushStaminaFactor { get; init; } = 1.6;
    /// <summary>流す: 球速天井ペナルティ[km/h]。</summary>
    public double GearCoastVelocityPenaltyKmh { get; init; } = 2.5;
    /// <summary>流す: スタミナ消耗倍率（温存）。</summary>
    public double GearCoastStaminaFactor { get; init; } = 0.7;
}

/// <summary>投手ギア（設計書02 §1.1f）。監督が能動的に選ぶ球威⇔スタミナのトレードオフ。</summary>
public enum PitcherGear
{
    Normal,
    Push,   // 飛ばしていけ
    Coast,  // 流していけ
}

/// <summary>
/// 球種1つの回転軸定義（設計書02 §2.1・issue #835）。<see cref="PitchSpec.SpinFromRpmAndTilt"/> に渡す
/// tiltDeg と、基準回転数に対する実効回転数倍率。<see cref="PitchingCoefficients.AxisFor"/> 経由で参照する。
/// </summary>
public sealed record PitchAxisCoefficients
{
    public required PitchType Type { get; init; }

    /// <summary>回転軸角度[deg]（0=純バックスピン／180=純トップスピン／±90=純サイドスピン）。</summary>
    public double TiltDeg { get; init; }

    /// <summary>基準回転数（代表の球速×<see cref="PitchingCoefficients.SpinRpmPerKmh"/>・issue #2250）に対する実効回転数の倍率。</summary>
    public double RpmScale { get; init; } = 1.0;

    /// <summary>球速比（設計書02 §2.1）。実投球速度＝サンプリング球速×これ（反応球速・球威・変化量の割引にも直接効く）。</summary>
    public double SpeedRatio { get; init; } = 1.0;
}
