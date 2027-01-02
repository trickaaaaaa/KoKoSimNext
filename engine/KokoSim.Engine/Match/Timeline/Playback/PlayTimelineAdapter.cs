using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Timeline.Playback;

/// <summary>
/// エンジン実出力 <see cref="PlayTimeline"/>（TimelineBuilder の端点モデル：From→To＋ApexHeightM）を、
/// 試合2D俯瞰ビューが再生する <see cref="PlaybackPlay"/> へ変換するアダプタ。
///
/// 変換はこのアダプタ側で完結し、**ビュー（Match2DPlaybackElement/MatchDetailController）と
/// 忠実移植モデル（PlaybackModel/PlaybackSamples）には一切手を入れない**。
/// ボール軌道は端点補間の <see cref="EndpointBallSegment"/> で表す（種別ごとに高さプロファイルを付ける）。
///
/// 座標規約は両者一致（本塁原点・+X=一塁側・前方=センター）。PlayTimeline は +Z=センター、
/// PlaybackVec は +Y=センターで、同一平面のため <c>(X, Z) → (X, Y)</c> の直写し。
/// </summary>
public static class PlayTimelineAdapter
{
    /// <summary>
    /// 走りながら投げる野手（issue #3288）。判定の印（<see cref="PlayTimeline.RunningThrowBy"/>）を、最初の送球がその野手から
    /// 一塁への送球として残っているときだけ写す（後段で送球が二塁・本塁へ置き換わったプレーに絵を当てない）。
    /// 自分で塁を踏んでから投げるプレー（6-6-3 など）も外す＝当てると、塁を踏まずに捕った所から投げる絵になる。
    /// </summary>
    private static FieldPosition? RunningThrowOf(PlayTimeline t)
    {
        if (t.RunningThrowBy is not { } who) return null;
        foreach (var b in t.Ball)
        {
            if (b.Kind == BallSegmentKind.Carry && b.FromRole == who && b.ToBase is not null) return null;
            if (b.Kind != BallSegmentKind.Throw) continue;
            return b.FromRole == who && b.ToBase == "first" ? who : null;
        }
        return null;
    }

    public static PlaybackPlay ToPlaybackPlay(PlayTimeline t)
    {
        if (t is null) throw new ArgumentNullException(nameof(t));
        t = RunningCatchThrows.Apply(ContestedSlides.Apply(WithHomeTagSafeCalls(t)));

        var ball = t.Ball.Select(EndpointBallSegment.From).Cast<PlaybackBallSegment>().ToArray();

        // 野手の移動を Role でまとめる（同一野手の複数移動は T0 順）。
        var moves = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>();
        foreach (var grp in t.Moves.GroupBy(m => m.Role))
        {
            moves[grp.Key] = grp
                .OrderBy(m => m.T0)
                .Select(m => new PlaybackMove(m.T0, m.T1, Vec(m.To), m.Profile))
                .ToArray();
        }

        // 走者をラベル（"打"/"走1"/…＝エンジンが一意付与）でまとめる。アウトのレッグ終端で hideAt。
        var runners = new List<PlaybackRunner>();
        foreach (var grp in t.Runners.GroupBy(r => r.Label))
        {
            var legs = grp.OrderBy(r => r.T0).ToList();
            double? hideAt = null;
            foreach (var leg in legs)
                if (leg.OutAtEnd) hideAt = leg.T1;   // 憤死/封殺の瞬間に消える（mock hideAt と同意味）
            // 頭上フルネームラベル用の本人（issue #393）。同じ Label のレッグ群は同一人物のはず＝先頭のを使う。
            var runnerIdentity = DuelPlayerIdentity.Of(legs.Find(l => l.Runner is not null)?.Runner);
            runners.Add(new PlaybackRunner
            {
                Label = grp.Key,
                Segs = legs.Select(l => new PlaybackRun(l.T0, l.T1, Vec(l.From), Vec(l.To))
                    { OutAtEnd = l.OutAtEnd, CloseCall = l.CloseCall, Force = l.Force, Returning = l.Returning, Slide = l.Slide, WalkBack = l.WalkBack, OverrunArc = l.OverrunArc,
                      Curve = l.Curve is { } c ? new PlaybackCurve(Vec(c.C1), Vec(c.C2)) : null }).ToArray(),
                HideAt = hideAt,
                Identity = runnerIdentity,
            });
        }

        var caps = t.Captions.Select(c => new PlaybackCaption(c.T, c.Text)).ToArray();
        var judgements = t.Judgements
            .Select(j => new PlaybackJudgement(j.T, j.Kind, j.CloseCall, j.Label, j.DistanceM, j.DisplayT, j.BaseCall, j.Silent)).ToArray();

        var play = new PlaybackPlay
        {
            Name = t.Result,
            Dur = t.Duration,
            Result = t.Result,
            ResAt = t.ResolvedAt,
            Ball = ball,
            Moves = moves,
            // 出発点（判定が距離を測った守備配置）。座標と違って推定できないので素通しする
            Starts = t.FielderStarts?.ToDictionary(kv => kv.Key, kv => Vec(kv.Value)),
            Runners = runners,
            // 守備の芝居の入力（表示専用）。座標と同じく既に決まった値の素通し
            CatchMargin = t.CatchMarginSeconds,
            WallLeapBy = t.WallLeapBy,
            ExitSpeedKmh = t.ExitSpeedKmh,
            Fumbled = t.FumbledCatch,
            OutfieldFumbleAt = t.OutfieldFumbleAt,
            HomeThrowCutAt = t.HomeThrowCutAt,
            HomeEasySafe = t.HomeEasySafe,
            InfieldFumbleAt = t.InfieldFumbleAt,
            BobbleError = t.BobbleError,
            RunningThrowBy = RunningThrowOf(t),
            BareHandPickup = t.BareHandPickup && RunningThrowOf(t) is not null,
            ReachLeftM = t.ReachLeftM,
            Dive = t.Dive,
            SoftReadSeconds = t.SoftReadSeconds,
            NearMissBy = t.NearMissBy,
            MixupBy = t.MixupBy,
            MixupWith = t.MixupWith,
            MixupLandAt = t.MixupLandAt,
            FenceHitAt = t.FenceHitAt,
            SpillWallAt = t.SpillWallAt,
            FenceHitPoint = t.FenceHitPoint is { } fenceHit ? new PlaybackVec(fenceHit.X, fenceHit.Z) : null,
            HomeRun = t.HomeRunStyle,
            FoulView = t.FoulView,
            BackstopHit = t.BackstopHit is { } net ? (net.T, new PlaybackVec(net.At.X, net.At.Z), net.HeightM) : null,
            Caps = caps,
            Judgements = judgements,
        };

        // 結果キャプション（TimelineBuilder が「決着時刻・結果テキスト」で積む実況の最終行）を
        // 表示解決時刻へ動かす（issue #438）: 打者がセーフで生きる結果は到達の絵より先に
        // 「レフト前ヒット」等を出さない。時刻の計算は PlaybackDisplaySync が単一ソース。
        // 対象は「T=決着 かつ 本文=結果テキスト」の行だけ＝中間実況（○○が捕った 等）は動かさない。
        var showAt = PlaybackDisplaySync.ResultShowTime(play);
        if (showAt > t.ResolvedAt)
        {
            play = play with
            {
                // ⚠ 時刻順の安定ソートを掛け直す。CaptionAt は**リスト順**で上書きするので、
                // 結果行だけ後ろの時刻へ動かすと、リスト上それより後ろの追記実況
                // （本塁クロスの「還った！」等）が最終表示に勝ち続けてしまう。
                Caps = caps.Select(c =>
                        Math.Abs(c.T - t.ResolvedAt) < 1e-9 && c.Text == t.Result
                            ? new PlaybackCaption(showAt, c.Text)
                            : c)
                    .OrderBy(c => c.T)
                    .ToArray(),
            };
        }
        return play;
    }

    /// <summary>
    /// 本塁に届いた送球とみなす、送球の終点と本塁の距離[m]（捕手の構える位置のずれを含む）。
    /// 本塁の悪送球のショートバウンドは本塁の2.0m手前で終わる（<c>TimelineBuilder.AppendWildThrowAtBase</c>）＝その送球は届いていない。
    /// 2.0と同じ値だと誤差で届いたかどうかが決まるので、それより手前に置く。
    /// </summary>
    private const double HomeThrowReachM = 1.5;

    private static readonly double DefaultHomeTagSeconds = new Game.BaserunningCoefficients().HomeTagSeconds;

    /// <summary>
    /// 本塁のタッチの間に合わなかった生還を「際どい」として見せる（issue #2303・2026-12-12 オーナー決定 案A）。表示専用。
    ///
    /// <para>本塁はタッチプレー＝判定は「球の到着＋タッチ <see cref="Game.BaserunningCoefficients.HomeTagSeconds"/>」と走者の
    /// 到着を比べる（#1870 案C）。セーフでも絵では球が走者より先に着き、捕手がタッチに行く場面になるのに、「際どい」の旗は判定の
    /// 差が 0.15 秒未満のときしか立たず、ほとんど「セーフ」が出なかった（球が先に着いた生還のうち 4%）。そこで、本塁に着いた
    /// 生還レッグのうち、本塁への送球が走者の到着の手前（タッチにかかる時間の内）に届いていたものを際どいとし、セーフの判定を積む。</para>
    ///
    /// <para>判定・試合結果・乱数には触れない（タイムラインの写しの上で、表示の旗と判定イベントを足すだけ）。</para>
    /// </summary>
    internal static PlayTimeline WithHomeTagSafeCalls(PlayTimeline t, double? homeTagSeconds = null)
    {
        var tag = homeTagSeconds ?? DefaultHomeTagSeconds;
        List<RunnerLeg>? legs = null;
        List<JudgementEvent>? judgements = null;
        for (var i = 0; i < t.Runners.Count; i++)
        {
            var leg = t.Runners[i];
            if (leg.OutAtEnd || leg.CloseCall || !IsHome(leg.To)) continue;
            var ballFirst = false;
            foreach (var s in t.Ball)
            {
                if (s.Kind != BallSegmentKind.Throw || s.ToBase is "second" or "third") continue;   // 塁への盗塁の送球は、本塁のタッチではない
                // 判定のタッチの秒を持つ送球（issue #3550）は、捕った位置が本塁から離れていても本塁のタッチの送球
                if (s.TagSeconds is null && Math.Sqrt(s.To.X * s.To.X + s.To.Z * s.To.Z) > HomeThrowReachM) continue;
                if (s.T1 <= leg.T1 && s.T1 >= leg.T1 - (s.TagSeconds ?? tag)) { ballFirst = true; break; }
            }
            if (!ballFirst) continue;
            legs ??= new List<RunnerLeg>(t.Runners);
            legs[i] = leg with { CloseCall = true };
            judgements ??= new List<JudgementEvent>(t.Judgements);
            var already = false;
            foreach (var j in judgements)
                if (j.Label == leg.Label && j.Kind == JudgementKind.Safe && Math.Abs(j.T - leg.T1) < 1e-6) { already = true; break; }
            if (!already)
                judgements.Add(new JudgementEvent { Label = leg.Label, T = leg.T1, Kind = JudgementKind.Safe, CloseCall = true });
        }
        if (legs is null) return t;
        return t with
        {
            Runners = legs,
            Judgements = (judgements ?? new List<JudgementEvent>(t.Judgements)).OrderBy(j => j.T).ToList(),
        };
    }

    private static bool IsHome(TimelinePoint p) => Math.Abs(p.X) < 0.01 && Math.Abs(p.Z) < 0.01;

    /// <summary>TimelinePoint(X, Z=センター) → PlaybackVec(X, Y=センター)。同一平面の直写し。</summary>
    private static PlaybackVec Vec(TimelinePoint p) => new(p.X, p.Z);
}

/// <summary>
/// エンジンの端点ボールセグメント（From→To＋種別）を線形補間で再生する PlaybackBallSegment。
/// XY は From→To を等速補間、高さ h は種別ごとのプロファイル（投球=落下／滞空=放物線 頂点ApexHeightM／
/// ゴロ=地這い／送球=山なり／保持=低め）。エンジンが持たない中間の物理は演出として最小限に補う。
/// </summary>
public sealed record EndpointBallSegment : PlaybackBallSegment
{
    /// <summary>エンジン側の種別（投球/滞空/転がり/送球/保持/バウンド）。カメラ演出等の判定に使う（Issue #258）。</summary>
    public BallSegmentKind Kind => _kind;

    private readonly BallSegmentKind _kind;
    private double _fx, _fy, _tx, _ty;
    private readonly double _apex, _launch;

    private EndpointBallSegment(
        BallSegmentKind kind, double t0, double t1, TimelinePoint from, TimelinePoint to, double apex, double launch)
        : base(t0, t1)
    {
        _kind = kind;
        _fx = from.X; _fy = from.Z;
        _tx = to.X; _ty = to.Z;
        _apex = apex;
        _launch = Math.Max(0.0, launch);
    }

    /// <summary>始点だけを差し替えた写し（時刻・終点・弾み列はそのまま）。お手玉で球が止まった点から送球を始めるのに使う。</summary>
    public EndpointBallSegment WithStart(TimelinePoint from) => this with { _fx = from.X, _fy = from.Z };

    /// <summary>終点だけを差し替えた写し（時刻・始点はそのまま）。二塁の横に立つ野手の胸へ、送球を届かせるのに使う。</summary>
    public EndpointBallSegment WithEnd(TimelinePoint to) => this with { _tx = to.X, _ty = to.Z };

    // 滞空が必ず通る点（issue #743・本塁打の柵上）。null なら対称な放物線。
    private double? _passU;
    private double? _endH;   // 終わりの高さ（網・壁に当たる打球。issue #3675）
    private double _passH;
    // ゴロ系の実際の弾み列（issue #759）。null なら種別ごとの決め打ちプロファイル。
    private IReadOnlyList<SegmentHop>? _hops;
    // 減速つきの水平の進み（issue #2278）。null なら従来の等速。
    private double? _startSpeed, _endSpeed;

    /// <summary>
    /// 水平の進み（0〜1）を時刻の割合 u から出す（issue #2278）。外野へ落ちた飛球は空気抵抗で、着地後の転がりは
    /// 地面の抵抗で減速する。等速で描くと着地の直前が速すぎ、着地で急に遅くなって見えた。
    /// 一定の減速の2次式 p(u) = k·u + (1−k)·u²（p(0)=0・p(1)=1）で描く。
    /// k は始まりの速さ÷平均の速さで、[1, 2] に収める（1＝等速、2＝終わりで止まる）。
    /// 転がりは始まりの速さから k を、飛行は終わりの速さから k = 2 − 終わり÷平均 を取る。転がりの経路は
    /// 判定の一定減速（RollPath.PositionAt）と同じ形なので、回収点まで減速しきらない限り判定の位置と一致する。
    /// 柵上の通過点のある区間・速さを持たない区間は従来の等速（内野を抜けて転がる球は、小さく弾みながら遅くなる＝
    /// 弾み列と始まりの速さの両方を持つ。issue #3613）。端点と時刻は変えない。
    /// </summary>
    internal double HorizontalProgress(double u)
    {
        if (_passU != null || (_hops != null && _startSpeed is null)) return u;
        var dur = T1 - T0;
        var dx = _tx - _fx; var dy = _ty - _fy;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        if (dur <= 1e-9 || dist <= 1e-6) return u;
        var mean = dist / dur;
        double k;
        if (_startSpeed is { } v0) k = v0 / mean;
        else if (_endSpeed is { } v1) k = 2.0 - v1 / mean;
        else return u;
        k = Math.Clamp(k, 1.0, 2.0);
        return k * u + (1.0 - k) * u * u;
    }

    /// <summary>水平の進みが <paramref name="progress"/>（0〜1）になる時刻（<see cref="HorizontalProgress"/> の逆。進みは減らないので二分で探す）。</summary>
    internal double TimeAtProgress(double progress)
    {
        double lo = 0.0, hi = 1.0;
        for (var i = 0; i < 40; i++)
        {
            var mid = (lo + hi) / 2.0;
            if (HorizontalProgress(mid) < progress) lo = mid; else hi = mid;
        }
        return T0 + (T1 - T0) * hi;
    }

    public static EndpointBallSegment From(BallSegment s)
        => new(s.Kind, s.T0, s.T1, s.From, s.To, s.ApexHeightM, s.LaunchHeightM)
        {
            _passU = s.PassFraction is { } pu && pu > 1e-6 && pu < 1 - 1e-6 ? pu : null,
            _passH = Math.Max(0.0, s.PassHeightM),
            _endH = s.Kind == BallSegmentKind.Flight ? s.EndHeightM : null,
            // 送球にも弾み列を許す（issue #812: 手前で弾む悪送球＝離しの高さから地面へ落ちる）
            _hops = s.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce or BallSegmentKind.Throw
                    && s.Hops is { Count: > 0 } hs ? hs : null,
            // 外野の飛行・転がりの減速（issue #2278）。飛行は終わりの速さ、転がりは始まりの速さ
            _startSpeed = s.Kind == BallSegmentKind.Roll ? s.StartSpeedMps : null,
            _endSpeed = s.Kind == BallSegmentKind.Flight ? s.EndSpeedMps : null,
            // 送球の投げ手／受け手（Issue E1）。座標と違って**推定できない**値なので素通しする
            FromRole = s.FromRole, ToRole = s.ToRole, ToBase = s.ToBase, TagSeconds = s.TagSeconds,
            // 捕り損ね（issue #812）
            MissedBy = s.MissedBy, MissAfter = (s.T1 - s.T0) * Math.Clamp(s.MissFraction, 0.0, 1.0), WildThrow = s.WildThrow,
            // 送球の逸れ（issue #859）。悪送球（MissedBy）は外れ方を別に持つので載せない
            ScatterLateralM = s.Kind == BallSegmentKind.Throw && s.MissedBy is null ? (s.ThrowScatter?.LateralCm ?? 0.0) / 100.0 : 0.0,
            ScatterVerticalM = s.Kind == BallSegmentKind.Throw && s.MissedBy is null ? (s.ThrowScatter?.VerticalCm ?? 0.0) / 100.0 : 0.0,
        };

    /// <summary>
    /// 送球の逸れ[m]（issue #859）。横は進行方向の左が正、縦は＋が浮き・−が低い（<see cref="ShortHopMinDropM"/>
    /// 以下はショートバウンド）。0＝逸れなし（従来の絵）。球の終点は塁でなく、塁の受け手の捕球点からこの分ずれた点。
    /// 受け手の芝居（寄る・伸び上がる・掬う）は表示側がこの値から選ぶ。
    /// </summary>
    public double ScatterLateralM { get; init; }
    /// <inheritdoc cref="ScatterLateralM"/>
    public double ScatterVerticalM { get; init; }

    /// <summary>本塁のタッチの送球で、球が届いてからタッチし終えるまでの秒（<see cref="BallSegment.TagSeconds"/> の写し・issue #3550）。</summary>
    public double? TagSeconds { get; init; }

    /// <summary>逸れがあるか（受け手が合わせる必要があるか）。</summary>
    public bool HasScatter => ScatterLateralM != 0.0 || ScatterVerticalM != 0.0;

    /// <summary>
    /// 逸れた送球を受け手が捕り直してからタッチ／踏塁へ移るまでに加わる遅れ[s]（issue #979）。判定が「逸れたぶん
    /// 遅れる」と言っている秒と同じ式（<see cref="Fielding.ThrowScatterModel.RecoverySeconds"/>・盗塁送球の係数・
    /// 受け手 Catching=50）。絵はこの秒だけタッチの瞬間を後ろへずらして、捕る形を見せてからタッチへつなぐ。
    /// 表示専用＝判定には使わない。逸れなしは 0。
    /// </summary>
    public double ScatterRecoverySeconds => HasScatter
        ? Fielding.ThrowScatterModel.RecoverySeconds(
            new Fielding.ThrowScatterModel.Scatter(ScatterLateralM * 100.0, ScatterVerticalM * 100.0), receiverCatching: 50,
            RecoveryCoefficients.StealThrowScatterLateralSecPerCm, RecoveryCoefficients.StealThrowScatterHighSecPerCm,
            RecoveryCoefficients.StealThrowScatterShortHopSecPerCm,
            RecoveryCoefficients.StealThrowScatterCatchingReliefSlope, RecoveryCoefficients.StealThrowScatterCatchingReliefMinFactor)
        : 0.0;

    // 表示専用。C# 既定は YAML と一致をテストで固定している（Balance CLI の係数差し替えは絵に反映しない）。
    private static readonly Game.BaserunningCoefficients RecoveryCoefficients = new();

    /// <summary>逸れた送球の終点の高さ[m]の基準（受け手の胸の高さ＝3D守備ビューの送球の捕球高さと同じ値）。</summary>
    public const double ScatterCatchHeightM = 1.15;

    /// <summary>この値[m]以上低い送球はショートバウンド（受け手の手前で一度弾む）。</summary>
    public const double ShortHopMinDropM = 0.30;

    /// <summary>ショートバウンドの弾む位置（区間の進み u）と、弾んだ後の山の高さ[m]。</summary>
    private const double ShortHopBounceU = 0.82, ShortHopReboundM = 0.45;

    /// <summary>ショートバウンドか。</summary>
    public bool ScatterIsShortHop => ScatterVerticalM <= -ShortHopMinDropM;

    /// <summary>逸れによる終点のずれ（XY＝進行方向の左を正とする横ずれの成分）[m]。</summary>
    public (double Dx, double Dy) ScatterEndOffset()
    {
        var dx = _tx - _fx; var dy = _ty - _fy;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6) return (0, 0);
        return (-dy / len * ScatterLateralM, dx / len * ScatterLateralM);
    }

    /// <summary>逸れた送球が受け手に届く高さ[m]（ショートバウンドは弾んだ後の終点＝低い位置）。</summary>
    public double ScatterArrivalHeightM => ScatterIsShortHop
        ? 0.0
        : Math.Max(0.05, ScatterCatchHeightM + ScatterVerticalM);

    public override PlaybackBall At(double tt)
    {
        var dur = T1 - T0;
        var u = dur > 0 ? tt / dur : 0.0;
        if (OneHopThrow is { } hop)
        {
            // 山なりが高すぎる長い送球はワンバウンドで描く（issue #2329）。届く時刻は判定のまま
            var (bp, bh) = hop.At(u, dur);
            var (hx, hy) = HasScatter ? ScatterEndOffset() : (0.0, 0.0);
            return new PlaybackBall(_fx + (_tx - _fx) * bp + hx * u, _fy + (_ty - _fy) * bp + hy * u, bh);
        }
        var p = HorizontalProgress(u);
        var x = _fx + (_tx - _fx) * p;
        var y = _fy + (_ty - _fy) * p;
        var h = Height(u);
        if (HasScatter && _kind == BallSegmentKind.Throw && _hops == null && _passU == null)
        {
            // 逸れた送球（issue #859）: 終点を横へずらし、高さは受け手の胸の高さ＋縦の逸れへ寄せる。
            // 低すぎる送球は手前で一度弾む（ショートバウンド）。
            var (ox, oy) = ScatterEndOffset();
            x += ox * u; y += oy * u;
            if (ScatterIsShortHop)
            {
                h = u < ShortHopBounceU
                    ? h * (1 - Math.Pow(u / ShortHopBounceU, 3))
                    : ShortHopReboundM * 4 * ((u - ShortHopBounceU) / (1 - ShortHopBounceU)) * (1 - (u - ShortHopBounceU) / (1 - ShortHopBounceU));
            }
            else
                h = Math.Max(0.0, h + (ScatterCatchHeightM + ScatterVerticalM - ThrowReleaseHeightM) * u * u);
        }
        return new PlaybackBall(x, y, h);
    }

    /// <summary>
    /// 通過点つきの滞空（issue #743）。[0,pu] は打点→頂点→通過点、[pu,1] は通過点→着地0 の2本の放物線をつなぐ。
    /// 前半は従来式を「終点の高さ」まで一般化したもの（終点0なら従来式と同じ）＝頂点はほぼ ApexHeightM。
    /// 後半は前半の終わりの傾きを引き継ぐ（折れ目を作らない）。上に凸（放物線項≥0）に限り、引き継げないときは
    /// 直線で降ろす。通過点 pu で高さはちょうど PassHeightM になる。
    /// </summary>
    private double PassHeight(double u, double pu)
    {
        var p = _passH;
        var ka = Math.Max(0, _apex - (_launch + p) * 0.5);
        if (u <= pu)
        {
            var v = u / pu;
            return _launch * (1 - v) + p * v + ka * 4 * v * (1 - v);
        }
        // 前半の終わりの傾き（u あたり）: d/du = (−launch + p − 4ka) / pu
        var slope = (-_launch + p - 4 * ka) / pu;
        var rest = 1 - pu;
        // 後半 h(w) = p(1−w) + kb·4w(1−w)、w=(u−pu)/rest。始点の傾き (−p + 4kb)/rest を slope にそろえる。
        var kb = Math.Max(0, (slope * rest + p) / 4);
        var w = (u - pu) / rest;
        return Math.Max(0, p * (1 - w) + kb * 4 * w * (1 - w));
    }

    /// <summary>
    /// 弾み列どおりの高さ（issue #759）。u が属する山の放物線を返し、山の外（転がり）は 0。
    /// 山は始点 StartHeightM・終点 0・頂点 ApexM を通る放物線 h(v) = s + b·v − (s+b)·v²
    /// （b = 2(A−s) + 2√((A−s)·A)）。s=0 なら 4A·v(1−v)。頂点が始点以下（叩きつけ）は直線で降ろす。
    /// </summary>
    internal static double HopHeight(IReadOnlyList<SegmentHop> hops, double u)
    {
        foreach (var h in hops)
        {
            if (u < h.U0) return 0.0;
            if (u >= h.U1) continue;
            var span = h.U1 - h.U0;
            if (span <= 1e-9) return 0.0;
            var v = (u - h.U0) / span;
            var st = Math.Max(0.0, h.StartHeightM);
            var a = Math.Max(0.0, h.ApexM);
            if (a <= st + 1e-6) return st * (1 - v);
            var b = 2 * (a - st) + 2 * Math.Sqrt((a - st) * a);
            return Math.Max(0.0, st + b * v - (st + b) * v * v);
        }
        return 0.0;
    }

    /// <summary>
    /// ワンバウンドで描く送球の形（issue #2329・表示専用）。null＝従来の放物線1本。
    /// 外野からの長い送球は、判定では 46m を超えた分の失速・バウンドの遅れを足して届く（#1862）のに、絵は
    /// 「離しの高さで離して同じ高さで捕る放物線1本」で頂点が g·T²/8 だけ上がるため、遅い送球ほど高い山なりで
    /// ノーバウンドのまま届き、全員が強肩に見えた。ノーバウンドで描くと頂点が <see cref="OneHopApexThresholdM"/>
    /// を超える送球（＝肩が弱く・遠いほど）だけ、受け手の手前で一度弾ませる（オーナー判断・案B）。
    /// 悪送球（弾み列・通過点つき）とショートバウンドの逸れは従来どおり。
    /// </summary>
    public OneHopProfile? OneHopThrow
    {
        get
        {
            if (_kind != BallSegmentKind.Throw || _hops != null || _passU != null || MissedBy != null) return null;
            if (HasScatter && ScatterIsShortHop) return null;
            var dur = T1 - T0;
            var dx = _tx - _fx; var dy = _ty - _fy;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (dur <= 1e-6 || len < OneHopMinThrowM) return null;
            if (IsInfieldThrowToFirst) return null;
            if (ThrowReleaseHeightM + ThrowRiseM(dur) <= OneHopApexThresholdM) return null;
            var catchH = HasScatter ? ScatterArrivalHeightM : ScatterCatchHeightM;
            return OneHopProfile.For(len, catchH);
        }
    }

    /// <summary>
    /// 内野手（外野手以外）から一塁への送球か（issue #2368 指摘4・オーナー決定＝案B）。三遊間の深い位置→一塁（41〜42m）は
    /// 肩の弱い内野手でも弾ませない。外野手本人の送球と、外野から受けた中継の送球（二塁手・遊撃手→捕手・三塁手ほか）は従来どおり。
    /// </summary>
    private bool IsInfieldThrowToFirst
        => (ToBase == "first" || ToRole == FieldPosition.FirstBase)
           && FromRole is not (FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField);

    /// <summary>ノーバウンドで描くと頂点がこの高さ[m]を超える送球をワンバウンドにする（issue #2329）。</summary>
    public const double OneHopApexThresholdM = 4.0;

    /// <summary>ワンバウンドにする送球の最短距離[m]（これ未満の送球は弾ませない）。</summary>
    public const double OneHopMinThrowM = 40.0;

    /// <summary>
    /// ワンバウンドの送球の形。弾む位置は受け手の手前 <see cref="BounceBeforeM"/>（送球の長さの35%まで）。
    /// 弾んだ後は水平の速さが <see cref="ReboundSpeedRatio"/> に落ちるので、弾むまでに使う時間の割合は距離の割合より大きい。
    /// 高さは2本とも重力どおりの放物線: 1本目は離しの高さから弾む点の地面まで、2本目は地面から受け手の捕る高さまで。
    /// </summary>
    public readonly record struct OneHopProfile(double BounceDistFraction, double BounceTimeFraction, double CatchHeightM)
    {
        public const double BounceBeforeM = 12.0;
        public const double ReboundSpeedRatio = 0.6;
        private const double G = 9.80665;

        public static OneHopProfile For(double throwLenM, double catchHeightM)
        {
            var before = Math.Min(BounceBeforeM, throwLenM * 0.35);
            var db = 1.0 - before / throwLenM;
            var tb = ReboundSpeedRatio * db / (1.0 - db + ReboundSpeedRatio * db);
            return new OneHopProfile(db, tb, catchHeightM);
        }

        /// <summary>区間の進み u での（水平の進み[0,1], 高さ[m]）。dur は送球の秒。</summary>
        public (double Progress, double HeightM) At(double u, double dur)
        {
            u = Math.Clamp(u, 0.0, 1.0);
            var db = BounceDistFraction; var tb = BounceTimeFraction;
            if (u < tb)
            {
                // 離しの高さ s から弾む点の地面へ、頂点 A の放物線（弾み列の山と同じ式）
                var sH = ThrowReleaseHeightM;
                var a = FirstApexM(dur);
                var v = u / tb;
                if (a <= sH + 1e-6) return (db * v, Math.Max(0.0, sH * (1 - v)));
                var b = 2 * (a - sH) + 2 * Math.Sqrt((a - sH) * a);
                return (db * v, Math.Max(0.0, sH + b * v - (sH + b) * v * v));
            }
            var t2 = dur * (1 - tb);
            var v2 = (CatchHeightM + G * t2 * t2 / 2) / t2;
            var s = dur * (u - tb);
            return (db + (1 - db) * (u - tb) / (1 - tb), Math.Max(0.0, v2 * s - G * s * s / 2));
        }

        /// <summary>
        /// 1本目の頂点[m]。弾むまでの秒だけ重力に従う高さ（離しの高さで離して地面に着く）を、
        /// <see cref="FirstApexCapM"/> で頭打ちにする（とても遅い送球でも高く上げない）。
        /// </summary>
        public double FirstApexM(double dur)
        {
            var t1 = dur * BounceTimeFraction;
            if (t1 <= 1e-9) return ThrowReleaseHeightM;
            var v1 = (G * t1 * t1 / 2 - ThrowReleaseHeightM) / t1;
            var ballistic = v1 > 0 ? ThrowReleaseHeightM + v1 * v1 / (2 * G) : ThrowReleaseHeightM;
            return Math.Min(ballistic, FirstApexCapM);
        }

        /// <summary>1本目の頂点の上限[m]。</summary>
        public const double FirstApexCapM = 3.5;
    }

    /// <summary>送球の離し・捕球の高さ[m]（表示演出）。</summary>
    internal const double ThrowReleaseHeightM = 1.7;

    /// <summary>
    /// 送球の弧の上がり[m]＝飛翔時間 T[s] だけ重力に従う放物線の頂点（同じ高さで離して捕る＝g·T²/8。issue #764）。
    /// 旧式（距離/9）は速さを見ず、140km/h の強肩でも 100km/h の弱肩でも遊撃→一塁で4.2m上がる山なりだった。
    /// これで強肩は低く速い（38m・0.98秒で1.2m）、弱肩はふわっと上がる（1.37秒で2.3m）。
    /// </summary>
    internal static double ThrowRiseM(double flightSeconds)
        => flightSeconds > 0 ? 9.80665 * flightSeconds * flightSeconds / 8.0 : 0.0;

    // 種別ごとの高さプロファイル[m]（表示演出。判定・帯には無関係）。
    private double Height(double u)
    {
        if (_hops is { } hops) return HopHeight(hops, u);
        switch (_kind)
        {
            case BallSegmentKind.Pitch:
                return 1.7 - 1.1 * u;                          // リリース→やや低め（mock pitch）
            case BallSegmentKind.Flight:
                if (_passU is { } pu) return PassHeight(u, pu);
                if (_endH is { } end) return Math.Max(0.0, _launch * (1 - u) + end * u + 4.9 * (T1 - T0) * (T1 - T0) * u * (1 - u));
                // 打点→頂点ApexHeightM→着地0 の放物線（issue duel-view-fly-leaves-bat-flat-then-rises）。
                // 線形項 launch·(1−u) で打点から始め、放物線項の振幅を launch/2 だけ削ると頂点はほぼ ApexHeightM
                // のまま（誤差 launch²/(16·(Apex−launch/2))＝1mの打点・20mの弧で 0.3cm）。launch=0 なら従来式。
                return _launch * (1 - u) + Math.Max(0, _apex - _launch * 0.5) * 4 * u * (1 - u);
            case BallSegmentKind.Throw:
                // 通過点つきの送球（issue #812: 悪送球が一塁の上・脇を決まった高さで抜けて先へ落ちる）
                if (_passU is { } tpu) return PassHeight(u, tpu);
                return ThrowReleaseHeightM + ThrowRiseM(T1 - T0) * 4 * u * (1 - u);
            case BallSegmentKind.Carry:
                return 0.6;                                    // 野手が保持して移動（低め）
            case BallSegmentKind.Bounce:
                // バウンド（Issue #63）: 減衰しながら数回弾む。頂点は ApexHeightM、区間を通じて 3 山＋減衰。
                return Math.Max(0.0, _apex) * Math.Abs(Math.Sin(Math.PI * 3 * u)) * (1.0 - 0.6 * u);
            case BallSegmentKind.Roll:
            default:
                return 0.0;                                    // 地を這うゴロ
        }
    }
}
