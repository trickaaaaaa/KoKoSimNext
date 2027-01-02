using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Timeline;

/// <summary>
/// 平面座標[m]（本塁原点, +X=一塁側, +Z=センター方向。参照モックの [x,y] と同一規約）。
/// 高さは ApexHeightM 等の補助値で持ち、UI/3D が演出用に補間する。
/// </summary>
public readonly record struct TimelinePoint(double X, double Z);

/// <summary>3次ベジェの2つの制御点（始点・終点はレッグの From/To。issue #1928）。</summary>
public readonly record struct TimelineCurve(TimelinePoint C1, TimelinePoint C2);

/// <summary>ボール軌道セグメントの種別。</summary>
public enum BallSegmentKind
{
    Pitch,   // 投球（マウンド→本塁）
    Flight,  // 打球の滞空（接触→着地）
    Roll,    // ゴロ（低い減速転がり）
    Throw,   // 送球（野手→野手/塁）
    Carry,   // 野手が保持して移動（タッチに向かう等）
    Bounce,  // バウンド（高く弾む打球。Issue #63。ApexHeightM＝最大バウンド頂点）
}

/// <summary>
/// ゴロ系セグメントの高さの山1つ（issue #759・表示専用）。区間の進み [<see cref="U0"/>, <see cref="U1"/>] で
/// 高さ <see cref="StartHeightM"/> から立ち上がり頂点 <see cref="ApexM"/> を経て 0 に降りる放物線。
/// 打球の最初の滞空（打点の高さから最初の接地まで）だけ StartHeightM が正になる。
/// </summary>
public readonly record struct SegmentHop(double U0, double U1, double ApexM, double StartHeightM = 0.0);

/// <summary>
/// ボールの1セグメント（誰が・どこから・どこへ・何時に到達）。
/// UI は T0〜T1 を補間再生するだけ（物理計算はエンジン側で完結済み, CHANGELOG 32）。
/// </summary>
public sealed record BallSegment
{
    public required BallSegmentKind Kind { get; init; }
    public required double T0 { get; init; }
    public required double T1 { get; init; }
    public required TimelinePoint From { get; init; }
    public required TimelinePoint To { get; init; }
    /// <summary>滞空セグメントの頂点高さ[m]（Flight のみ意味を持つ。UIの放物線演出用）。</summary>
    public double ApexHeightM { get; init; }

    /// <summary>
    /// 滞空セグメントの打ち出し高さ[m]（Flight のみ・表示専用。issue duel-view-fly-leaves-bat-flat-then-rises）。
    /// 0（既定）＝地面から始まる従来プロファイル（送球の山なり等はこのまま）。打球の滞空は接触点の高さ
    /// （<see cref="Fielding.FieldingPlay.LaunchHeightM"/>）を載せ、h(0)=打点から立ち上がる放物線にする。
    /// 着地（u=1）は 0 のまま＝落下点・滞空時間は不変。
    /// </summary>
    public double LaunchHeightM { get; init; }

    /// <summary>
    /// 滞空の終わりの高さ[m]（<see cref="BallSegmentKind.Flight"/> のみ・表示専用・issue #3675）。網や壁に当たって止まる打球と、
    /// そこから落ちる球に使う。弧は重力どおり（<see cref="ApexHeightM"/> は見ない）。null なら従来どおり地面で終わる。
    /// </summary>
    public double? EndHeightM { get; init; }

    /// <summary>
    /// 滞空（<see cref="BallSegmentKind.Flight"/>）が必ず通る点（issue #743・本塁打だけ）。区間の水平距離に
    /// 対する割合 <see cref="PassFraction"/>（0〜1）の位置で高さ <see cref="PassHeightM"/> を通る。
    /// 本塁打の柵上の高さ（判定に使った値）を絵の弧にも通すためのもの。null なら従来の対称な放物線。
    /// </summary>
    public double? PassFraction { get; init; }
    public double PassHeightM { get; init; }

    /// <summary>
    /// ゴロ系（<see cref="BallSegmentKind.Roll"/>/<see cref="BallSegmentKind.Bounce"/>）の高さの山（issue #759・表示専用）。
    /// エンジンの実際の弾み列を区間の進み u（0〜1）へ写したもの。null なら従来の決め打ちプロファイル。
    /// </summary>
    public IReadOnlyList<SegmentHop>? Hops { get; init; }

    /// <summary>
    /// 区間の始まりの水平の速さ[m/s]（<see cref="BallSegmentKind.Roll"/> のみ・issue #2278・表示専用）。外野の転がりを
    /// 等速でなく減速つきで描く（始めが速く、終わりが遅い）。null＝従来の等速。
    /// </summary>
    public double? StartSpeedMps { get; init; }

    /// <summary>
    /// 区間の終わりの水平の速さ[m/s]（<see cref="BallSegmentKind.Flight"/> のみ・issue #2278・表示専用）。空気抵抗で
    /// 減速する飛行を、着地の瞬間に判定の着地速度へ合うよう描く。null＝従来の等速。
    /// </summary>
    public double? EndSpeedMps { get; init; }

    /// <summary>
    /// この送球を投げた野手（<see cref="BallSegmentKind.Throw"/> のみ。表示専用・Issue E1）。
    ///
    /// 3Dの守備ビューは「誰が投げるモーションをするか」を決める必要があるが、座標だけでは
    /// **併殺の二塁→一塁のように同時刻に複数人が近い場面で取り違える**（最近傍マッチの限界）。
    /// 取り違えは「投げていない野手が投げる」という形で絵に出るのに、**原因は絵からは切り分けられない**。
    /// 生成側は既に知っている値なので、新規計算ゼロで書き足すだけ。
    /// </summary>
    public FieldPosition? FromRole { get; init; }

    /// <summary>
    /// 送球（<see cref="BallSegmentKind.Throw"/>）の逸れ[cm]（issue #859・表示専用）。横は進行方向の左が正、
    /// 縦は＋が浮き・−が低い（ショートバウンド側）。判定が引いた送球は判定に使った値そのもの、判定の無い送球
    /// （返球・中継の受け渡し等）は絵のための別ストリームの値。null＝逸れなし（球はベースへ正確に届く）。
    /// 悪送球（<see cref="MissedBy"/>）の外れ方とは別物＝悪送球の区間には載せない。
    /// </summary>
    public Fielding.ThrowScatterModel.Scatter? ThrowScatter { get; init; }

    /// <summary>この送球を受ける野手（同上）。中継のカットマンもここに入る。</summary>
    public FieldPosition? ToRole { get; init; }

    /// <summary>受け先の塁名（"first"/"second"/"third"/"home"）。中継地点など塁でなければ null。</summary>
    public string? ToBase { get; init; }

    /// <summary>
    /// 本塁のタッチの送球と、盗塁を刺す捕手の送球（issue #3617。<see cref="ToBase"/> が二塁・三塁）で、球が届いてからタッチし終えるまでの秒
    /// （判定が使った、その1本の値・issue #3550）。
    /// null＝判定の値が無い送球（従来どおり <see cref="Game.BaserunningCoefficients.HomeTagSeconds"/> とみなす）。
    /// </summary>
    public double? TagSeconds { get; init; }

    /// <summary>
    /// この区間の球を捕り損ねる野手（issue #812・表示専用）。悪送球が一塁手のそばを抜けていく区間に付く。
    /// 非null の区間は<b>誰も捕らない</b>（3D は終点で捕球の芝居を組まない）。代わりにこの野手が
    /// <see cref="MissFraction"/> の瞬間に「届かない／弾く」芝居をする。
    /// </summary>
    public FieldPosition? MissedBy { get; init; }

    /// <summary><see cref="MissedBy"/> のそばを球が通る瞬間（区間の進み u・0〜1）。</summary>
    public double MissFraction { get; init; } = 1.0;

    /// <summary><see cref="MissedBy"/> が付いた悪送球の逸れ方（芝居の選択用。issue #812）。</summary>
    public WildThrowStyle? WildThrow { get; init; }
}

/// <summary>野手1人の移動（守備陣形ルール表から自動付与, CHANGELOG 33）。</summary>
public sealed record FielderMove
{
    public required FieldPosition Role { get; init; }
    public required double T0 { get; init; }
    public required double T1 { get; init; }
    public required TimelinePoint To { get; init; }
    /// <summary>この移動の意図（打球処理/ベースカバー/中継/バックアップ）。UI表示・検証用。</summary>
    public required FielderTask Task { get; init; }
    /// <summary>速さの付け方（表示専用。既定＝両端で加減速する台形。issue #1079）。</summary>
    public MoveProfile Profile { get; init; } = MoveProfile.Trapezoid;
}

/// <summary>
/// 野手の移動の速さの付け方（表示専用・判定には効かない。issue #1079）。端点の時刻・位置はどれも同じ。
/// </summary>
public enum MoveProfile
{
    /// <summary>加速→等速→減速して終点で止まる（既定）。</summary>
    Trapezoid,
    /// <summary>加速→等速のまま終点を通過する（走者ありで外野手がゴロを走りながら掬う）。</summary>
    RunIn,
    /// <summary>始点の速さ（巡航の2倍＝等減速）から終点で止まる（RunIn の後、勢いのまま運んで止まる）。</summary>
    RunOut,
    /// <summary>巡航の速さのまま始まり、終わりの肩だけ減速して終点で止まる（RunIn の鏡。issue #1084:
    /// 届かなかった飛球を全力で追った野手が、そのまま転がる球を拾いに行く）。</summary>
    CruiseOut,
    /// <summary>加速→等速→長めの減速で終点（フェンス際）に止まる（issue #1084: フェンス際で届かない処理野手が
    /// 壁を探して減速する。台形より減速の肩が長い）。</summary>
    WallSeek,
    /// <summary>等速（区間の中で速さを変えない）。守備ビューが細かく刻んだ通り道（走りながら投げる・issue #3288）を
    /// 区間ごとの加減速なしでつなぐ。engine の判定は使わない＝表示専用。</summary>
    Linear,
}

/// <summary>守備陣形ルール表の役割（設計書01 §2⑥）。</summary>
public enum FielderTask
{
    FieldBall,  // 打球処理
    CoverBase,  // ベースカバー
    Cutoff,     // 中継（カットマン）
    Backup,     // バックアップ
    Hold,       // 自位置で待機（明示）
    Chase,      // 抜けた打球へ寄る/飛びつく（Issue #336②。処理はしない＝表示専用）
    Charge,     // バントの構えを見て接触までに前へ詰める（issue #2368。投手のフォロースルーの前進も同じ）
}

/// <summary>走者1人の塁間レッグ（t0→t1 で from→to）。</summary>
public sealed record RunnerLeg
{
    /// <summary>走者の識別（"打"=打者走者, "走1"等）。UI表示用。</summary>
    public required string Label { get; init; }
    public required double T0 { get; init; }
    public required double T1 { get; init; }
    public required TimelinePoint From { get; init; }
    public required TimelinePoint To { get; init; }
    /// <summary>このレッグの終端でアウトになったか（タッチ/フォース）。</summary>
    public bool OutAtEnd { get; init; }
    /// <summary>
    /// 判定オーバーレイ（Issue #59）: このレッグの終端が守備との際どい判定だったか。
    /// アウトは常に表示するため使わない。セーフのみ、この値が true のときだけ表示する。
    /// </summary>
    public bool CloseCall { get; init; }
    /// <summary>
    /// 表示専用（issue #489）: このレッグの終端がフォース（塁を踏むだけ。タッチの芝居を出さない）か、
    /// タッチプレー（野手が走者へタッチしにいく）かの区別。<see cref="OutAtEnd"/> が false（セーフ）の
    /// レッグでは意味を持たない。判定・帯には無関係＝<see cref="KokoSim.Engine.Match.Game.RunnerMove.Force"/>
    /// をそのまま運ぶ。
    /// </summary>
    public bool Force { get; init; }
    /// <summary>
    /// 表示専用（issue #524）: このレッグが帰塁（いま占有している塁へ戻るレッグ）か。タッチアップ待ち・
    /// エンドランの戻りなど、元の塁へ戻る走者レッグで true になる。盗塁・進塁のレッグは常に false。
    /// 判定・帯には無関係＝到達演技の選択（頭から突っ込む）にのみ使う。
    /// </summary>
    public bool Returning { get; init; }
    /// <summary>
    /// 表示専用（issue #3608）: 送球との勝負になり、このレッグの終端で必ず滑り込む（捕手が送球した盗塁と、二塁・三塁で送球と競った走者＝<see cref="ContestedSlides"/>）。セーフでもアウトでも
    /// 立てる＝滑り込むかどうかで、判定の前に結果が分からないようにする。判定・帯には無関係。
    /// </summary>
    public bool Slide { get; init; }
    /// <summary>
    /// 表示専用（issue #1765）: 外野への単打で一塁を回った打者走者が、返球が内野へ戻ったあと一塁へ歩いて戻るレッグ。
    /// 帰塁（<see cref="Returning"/>＝頭から戻る）とは別物＝到達演技（滑り込み）を出さず、守備ビューの
    /// 「まだ見るもの」の終わりにも数えない。判定・帯には無関係。
    /// </summary>
    public bool WalkBack { get; init; }
    /// <summary>
    /// 表示専用（issue #1838）: 外野への単打で打者走者が一塁を回る弧のレッグ（#1765）。
    /// <see cref="WalkBack"/> と同じく、守備ビューの「まだ見るもの」の終わりには数えない。判定・帯には無関係。
    /// </summary>
    public bool OverrunArc { get; init; }
    /// <summary>
    /// 表示専用（issue #1928）: 塁を回って次の塁へ続く走者のレッグを、手前でふくらむ弧にする3次ベジェの制御点。
    /// null＝直線。端点（From/To）・時刻（T0/T1）は変えない＝塁への到達時刻は判定の時計のまま、
    /// 経路だけが弧になる（一定の速さで弧を進む）。判定・帯には無関係。
    /// </summary>
    public TimelineCurve? Curve { get; init; }
    /// <summary>
    /// この走者の本人（対決ビューの頭上フルネームラベル用, issue #393）。表示専用＝判定・乱数順には使わない。
    /// 同じ Label を持つレッグ群は同一人物なので同じ参照を持つ想定（<see cref="Playback.PlayTimelineAdapter"/> が
    /// Label でグルーピングする際、先頭レッグのこの値をそのまま使う）。既定 null（構築元が選手を渡さない経路）。
    /// </summary>
    public Player? Runner { get; init; }
}

/// <summary>時刻付きキャプション（実況テキストのフック。文言はUI層が整形してもよい）。</summary>
public sealed record TimelineCaption(double T, string Text);

/// <summary>
/// 判定オーバーレイの種別（Issue #59でOut/Safeの2値、Issue #328②で「フェア」、Issue #354で「ホームラン」、
/// Issue #439で「エラー」を追加）。
/// Fair=野手が追いついていた際どい飛球が着地して生きた球になった瞬間（捕球アウトでもタッチプレーでもない）。
/// HomeRun=柵越えの着地の瞬間（飛距離を <see cref="JudgementEvent.DistanceM"/> に併記する）。
/// Error=失策で出塁が確定した瞬間（捕球エラー＝弾いた時刻／悪送球＝送球が届くはずだった時刻）。
/// 「アウトの絵に見えるのに黙って出塁する」を防ぐため、エラーは常時表示（セーフと違い際どさ条件なし）。
/// Foul=守備ビューで見せるファウル（issue #1074）がファウルと確定した瞬間（ファウルゾーンへ落ちた／スタンドへ入った時刻）。
/// 対決ビューのまま流れるふつうのファウルには積まない（球審コールが出るので二重になる, issue #1134）。
/// InfieldFly=インフィールドフライの宣告（issue #3531）。打球が上がり切ったころに1回だけ。捕っても落ちても打者のアウトは別に積む。
/// </summary>
public enum JudgementKind { Out, Safe, Fair, HomeRun, Error, Foul, InfieldFly }

/// <summary>
/// 判定イベント1件（判定オーバーレイ, Issue #260）。走者レッグの副産物（終端T1・OutAtEnd/CloseCall流用）
/// にせず、確定時刻を持つ独立イベントとしてタイムラインへ積む。フライ・ライナーの捕球アウトは
/// 走者レッグの終端（一塁到達）より前の捕球の瞬間に確定するため、レッグと切り離す必要がある。
/// </summary>
public sealed record JudgementEvent
{
    /// <summary>対象走者の識別（"打"=打者走者, "走1"等）。UI表示・デバッグ用。</summary>
    public required string Label { get; init; }
    /// <summary>判定が確定した時刻[s]（フライ/ライナーは捕球の瞬間、フォースは送球到達、塁上の勝負は決着レッグの終端）。</summary>
    public required double T { get; init; }
    /// <summary>アウト/セーフ/フェアの種別。</summary>
    public required JudgementKind Kind { get; init; }
    /// <summary>
    /// セーフ側は際どい判定のときだけ積む（アウトは常時表示するため使わない, Issue #59 の表示条件を維持）。
    /// 盗塁のセーフだけは毎回積み（issue #1790）、際どさはこのフラグだけに載せる。
    /// </summary>
    public bool CloseCall { get; init; }
    /// <summary>
    /// 際どさによらず塁審が判定の動作をする判定（盗塁のセーフ・issue #1790）。表示専用。
    /// </summary>
    public bool BaseCall { get; init; }
    /// <summary>
    /// 表示専用の飛距離[m]（Issue #354・本塁打のみ）。判定に使った着地までの水平距離
    /// （<c>FieldingPlay.RangeM</c>）をそのまま観測データとして運ぶ＝乱数を引かない（帯不変）。
    /// </summary>
    public double? DistanceM { get; init; }
    /// <summary>
    /// テロップを出し始める時刻[s]（表示専用・null＝<see cref="T"/> と同じ）。物理の確定時刻 <see cref="T"/> と
    /// 記録として見せたい瞬間がずれる判定だけが持つ。いまはエラーだけ（issue #806）: <see cref="T"/> は
    /// 取り損ないの瞬間（「！」マーク・寄りカメラの起点）、テロップは打者が一塁でセーフになった瞬間。
    /// </summary>
    public double? DisplayT { get; init; }
    /// <summary>
    /// 文字を画面に出さない判定（表示専用）。いまは外野からの返球の悪送球だけ＝打者はエラーで出塁したわけではないので「エラー」の文字は出さず、
    /// 投げた人の頭の上の「！」だけにする（オーナー決定 2026-12-31）。
    /// </summary>
    public bool Silent { get; init; }

    /// <summary>
    /// エラーの「！」マーク・寄りカメラを取り損ないの物理時刻からどれだけ遅らせるか[s]
    /// （2026-08-05 監督指示「触れたタイミングですぐ出るのをワンテンポ遅らせたい」）。
    /// テロップはこれより前には出さない（「！」→「エラー」の順を保つ。issue #806）。
    /// </summary>
    public const double ErrorMarkDelaySeconds = 0.5;
}

/// <summary>
/// 1プレーのタイムライン（エンジン出力契約, CHANGELOG 32）。
/// 「誰が・どこから・どこへ・何時に到達・何時に捕球/送球」を座標＋時刻で持ち、
/// UI は時刻 t を進めて再生するだけ。倍速・スロー・リプレイ・3D差し替えが全てこの上で成立する。
/// </summary>
public sealed record PlayTimeline
{
    /// <summary>プレー全体の長さ[s]。</summary>
    public required double Duration { get; init; }
    /// <summary>結果表示（"H レフト前" 等）。</summary>
    public required string Result { get; init; }
    /// <summary>結果が確定する時刻（スコア反映・演出の切れ目）。</summary>
    public required double ResolvedAt { get; init; }

    /// <summary>
    /// このプレー開始時の守備位置（表示専用・Issue「野手の脚力」）。
    ///
    /// 再生層は既定でこれを野手の出発点にする。渡さない（null）と <c>PlaybackEvaluator.DefaultPositions</c>
    /// ＝モック由来の表に落ちるが、**判定はここ（<see cref="Fielder.Location"/>＝<see cref="FieldGeometry"/>）
    /// から距離と時間を出している**ので、2つの表がずれているぶんだけレッグの長さが嘘になる
    /// （実測: 中堅10m・内野5.4m ずれ → ピーク速度が最大 156 m/s、レッグの58.5%が人の脚力超え）。
    /// 誰が・どこから・いつ着くかは既に決まっている値の写しで、新規計算も乱数消費もゼロ。
    /// </summary>
    public IReadOnlyDictionary<FieldPosition, TimelinePoint>? FielderStarts { get; init; }

    /// <summary>
    /// 空中捕球の余裕[s]（<see cref="Fielding.FieldingPlay.CatchMarginSeconds"/> の写し。表示専用）。
    /// 正＝余裕を持って捕った／負＝間に合わず落ちた。フライ・ライナーのみ非null。
    ///
    /// <para>判定側は既にこの値で捕る/捕らないを決めており、ここは**決まった値の写し**＝新規計算も
    /// 乱数消費もゼロ（<see cref="FielderStarts"/> と同じ構図）。3Dの守備は「ぎりぎり届く」＝
    /// 背走ジャンピングと届かない芝居を出すのにこの値だけを見る（横っ飛び・スライディングは #674 で廃止）（絵からは
    /// 「届かなかったのか、余裕で前に落ちたのか」が区別できないのが元の症状）。</para>
    /// </summary>
    public double? CatchMarginSeconds { get; init; }

    /// <summary>フェンスの前で跳んで届かず、跳ね返りを拾う外野手（issue #3651・表示専用）。null＝その場面でない。</summary>
    public FieldPosition? WallLeapBy { get; init; }
    /// <summary>打球の本当の初速[km/h]（<see cref="Fielding.FieldingPlay.ExitSpeedKmh"/> の写し・表示専用・issue #3637）。打球でないプレーは null。</summary>
    public double? ExitSpeedKmh { get; init; }

    /// <summary>
    /// 打球処理で球を弾いたか（<c>FieldingPlay.ErrorKind</c> が Catch か、外野手の Fumble の写し。表示専用）。
    /// 3Dの守備が「お手玉」の収録を流す条件そのもの。悪送球（Throw）は false。
    /// 拾い直してアウトに戻った捕球ミス（#817）でも true＝失策の有無ではなく「球を弾いたか」。失策は <c>Judgements</c> の Error で見る。
    /// </summary>
    public bool FumbledCatch { get; init; }

    /// <summary>
    /// 外野手が球を弾く時刻（絵の時刻・表示専用・issue #2404）。トンネルの後に外野手も弾いた打球では、失策の判定
    /// （<see cref="Judgements"/>）はトンネルの瞬間なので、弾く瞬間はこちらで渡す。null＝外野手のファンブルではない。
    /// </summary>
    public double? OutfieldFumbleAt { get; init; }

    /// <summary>
    /// 余裕のセーフで、中継の内野手が本塁への返球を捕って止めた時刻（絵の時刻・表示専用）。球はそこで終わり、カメラは還ってくる走者へ移る。
    /// null＝止めていない。
    /// </summary>
    public double? HomeThrowCutAt { get; init; }

    /// <summary>
    /// 本塁へ還った走者が余裕のセーフか（表示専用）。走者は本塁を踏んで駆け抜け、捕手は通り道を空けて本塁の前に立つ。
    /// </summary>
    public bool HomeEasySafe { get; init; }

    /// <summary>
    /// 内野手が球を弾く時刻（絵の時刻・表示専用・issue #2594）。捕球ミスを拾い直してアウト（#817）＝捕球点の区間の終わり、
    /// 一塁手の捕球ミス（Receive・#810）＝送球の区間の終わり。判定（<see cref="Judgements"/>）には弾いた時刻が無い打席があるので別に渡す。
    /// null＝内野手の弾きではない。
    /// </summary>
    public double? InfieldFumbleAt { get; init; }

    /// <summary>
    /// お手玉の失策か（<c>FieldingPlay.ErrorKind == Bobble</c> の写し。表示専用・2026-11-03）。
    /// 捕ってから握り損ね、拾い直して投げたが一塁に間に合わなかった失策。3Dはこのときだけお手玉の芝居を出す。
    /// </summary>
    public bool BobbleError { get; init; }

    /// <summary>
    /// 走りながら一塁へ投げる野手（<c>FieldingPlay.RunningThrow</c> の写し・表示専用・issue #3288）。三塁手・遊撃手が
    /// ボテボテのゴロへ突っ込んで捕り、その野手から一塁への送球を積んだときだけ非null。3D の守備ビューはこの野手だけ、
    /// 走る勢いのまま捕って走りながら投げる絵にする（捕る・投げる・着く時刻は変えない）。
    /// </summary>
    public FieldPosition? RunningThrowBy { get; init; }

    /// <summary><see cref="RunningThrowBy"/> の野手が、グラブを使わず投げる手で直接つかむか（<c>FieldingPlay.BareHand</c> の写し・
    /// 表示専用・issue #3291）。<see cref="RunningThrowBy"/> が null なら常に false。</summary>
    public bool BareHandPickup { get; init; }

    /// <summary>ゴロが守備範囲の端まで余っていた距離[m]（0＝あと少しで抜けていた・負＝最も惜しかった内野手 <see cref="NearMissBy"/> に足りなかった分）（<c>FieldingPlay.ReachLeftM</c> の写し。表示専用）。</summary>
    public double? ReachLeftM { get; init; }

    /// <summary>内野手が横っ飛びで捕ったか・どう投げるか（<c>FieldingPlay.Dive</c> の写し）。</summary>
    public Fielding.InfieldDive Dive { get; init; }

    /// <summary>弱いゴロで内野手の一歩目が遅れた秒（<c>FieldingPlay.SoftGrounderReadSeconds</c> の写し・表示専用）。遅れが無い打球は 0。</summary>
    public double SoftReadSeconds { get; init; }

    /// <summary>内野を抜けた打球に、最も惜しく迫った内野手（<c>FieldingPlay.ClosestInfielderRole</c> の写し。表示専用）。弱いゴロに前を通られ、後ろの遊撃手が捕ったときの三塁手も入る。ほかは null。</summary>
    public FieldPosition? NearMissBy { get; init; }
    /// <summary>お見合いした2人（捕るはずだった野手と、もう1人）と、球が落ちた時刻[s]。null＝お見合いではない。</summary>
    public FieldPosition? MixupBy { get; init; }
    public FieldPosition? MixupWith { get; init; }
    public double? MixupLandAt { get; init; }

    /// <summary>
    /// 打球がフェンスに当たった時刻と点（<c>FieldingPlay.Carom</c> の写し・表示専用・issue #2395）。当たっていなければ null。
    /// 3D の守備が「フェンス側を向いて跳ね返りを待つ」外野手を見分ける材料。
    /// </summary>
    public double? FenceHitAt { get; init; }

    /// <summary>
    /// 外野手が捕り損ねた球が、転がってフェンスに当たった時刻（表示専用・issue #3664）。当たらなければ null。
    /// 表示側が、当たった瞬間を「拾った」と取り違えないための印。<see cref="FenceHitAt"/>（フェンス直撃の打球）と分けるのは、
    /// あちらが「球に背を向けてフェンスの前で跳ね返りを待つ」動きも呼ぶため。
    /// </summary>
    public double? SpillWallAt { get; init; }
    public TimelinePoint? FenceHitPoint { get; init; }

    /// <summary>本塁打の当たりの種類（<see cref="Fielding.FieldingPlay.HomeRunStyle"/> の写し。表示専用・issue #704）。</summary>
    public HomeRunStyle? HomeRunStyle { get; init; }

    /// <summary>
    /// ファウルの見せ方（issue #1074・表示専用）。<see cref="Fielding.FoulViewKind.None"/> 以外のファウルは
    /// 対決ビューのままにせず守備ビューで見せる。ファウル以外は常に None。
    /// </summary>
    public Fielding.FoulViewKind FoulView { get; init; }

    /// <summary>ファウルがバックネットに当たった時刻と点と高さ[m]（表示専用・issue #3675）。当たらなければ null。</summary>
    public (double T, TimelinePoint At, double HeightM)? BackstopHit { get; init; }

    public IReadOnlyList<BallSegment> Ball { get; init; } = System.Array.Empty<BallSegment>();
    public IReadOnlyList<FielderMove> Moves { get; init; } = System.Array.Empty<FielderMove>();
    public IReadOnlyList<RunnerLeg> Runners { get; init; } = System.Array.Empty<RunnerLeg>();
    public IReadOnlyList<TimelineCaption> Captions { get; init; } = System.Array.Empty<TimelineCaption>();
    /// <summary>判定イベント列（判定オーバーレイ, Issue #260）。時刻付きの独立イベントで、
    /// 走者レッグの終端に依存せず「いつ判定が出るか」を表す。</summary>
    public IReadOnlyList<JudgementEvent> Judgements { get; init; } = System.Array.Empty<JudgementEvent>();

    /// <summary>
    /// 失策でこぼれた球を野手が拾い上げる瞬間（issue #629）。失策プレーで追いかけレッグを積んだときだけ非null。
    ///
    /// <para><see cref="TimelineBuilder.AppendErrorReturnThrow"/> が「いつ・どこから投げ返すか」を決めるのに使う。
    /// 拾い上げた時刻は追いかけレッグの終端そのものだが、レッグ列から後で当て推量で拾うと
    /// 同じ <c>Chase</c> を使う別の動き（決着後に定位置へ戻る等）と区別できないので、組んだ側が明示的に置く。</para>
    /// </summary>
    public double? ErrorPickupAt { get; init; }

    /// <summary>失策球を拾い上げる地点（<see cref="ErrorPickupAt"/> と対）。</summary>
    public TimelinePoint? ErrorPickupPoint { get; init; }

    /// <summary>失策球を拾い上げる野手（<see cref="ErrorPickupAt"/> と対）。</summary>
    public FieldPosition? ErrorPickupRole { get; init; }
}
