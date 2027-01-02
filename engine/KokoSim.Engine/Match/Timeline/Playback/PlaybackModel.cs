using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Timeline.Playback;

// ─────────────────────────────────────────────────────────────────────────────
// 試合2D俯瞰ビューの「再生用」データモデル＋補間関数（純C#・UnityEngine非依存）。
//
// これは docs/design/mock-match-2d-view.html の PLAYS 配列・補間関数の忠実移植であり、
// 式・定数・データ構造を一切変えずに写経したもの（設計者Claude指示 Step 1）。
// 既存の PlayTimeline（TimelineBuilder の出力契約・From/To 端点方式）とは別系統で、
// 将来 PlayTimeline → この PlaybackPlay への変換アダプタを別タスクで作る想定。
//
// セグメント語彙は6種で固定: pitch / arc / roll / throw（ボール）・move（野手）・run（走者）。
// 座標規約はモックの [x,y] と同一（本塁原点・+X=一塁側・+Y=センター方向）。
// 時刻 t を与えると全アクターの位置を返す純関数群（PlaybackEvaluator）。
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>平面座標（モックの [x,y] と同一規約, 単位[m]）。</summary>
public readonly record struct PlaybackVec(double X, double Y);

/// <summary>ボール位置（x,y と高さ h[m]。影と本体の分離＝高さ表現に使う）。</summary>
public readonly record struct PlaybackBall(double X, double Y, double H);

/// <summary>ボール軌道1セグメントの基底（誰が・どこから・どこへ・何時に）。<br/>
/// <see cref="At"/> は「セグメント開始からのローカル時刻 tt」を受ける（mock: s.at(t - s.t0)）。</summary>
public abstract record PlaybackBallSegment(double T0, double T1)
{
    public abstract PlaybackBall At(double tt);

    /// <summary>
    /// 送球の投げ手（Issue E1。<see cref="BallSegment.FromRole"/> の写し。無ければ null）。
    /// 3D守備ビューが「誰が投げるモーションをするか」を決めるのに使う表示専用の値で、
    /// 2D俯瞰は読まない。モックの <see cref="ThrowSegment"/> は持たない＝Unity 側は
    /// null のとき従来どおり最近傍の野手へ落とす。
    /// </summary>
    public FieldPosition? FromRole { get; init; }

    /// <summary>送球の受け手（同上）。中継のカットマンもここに入る。</summary>
    public FieldPosition? ToRole { get; init; }

    /// <summary>受け先の塁名（"first"/"second"/"third"/"home"）。塁でなければ null。</summary>
    public string? ToBase { get; init; }

    /// <summary>この区間の球を捕り損ねる野手（<see cref="BallSegment.MissedBy"/> の写し。issue #812）。
    /// 非null の区間は誰も捕らない。</summary>
    public FieldPosition? MissedBy { get; init; }

    /// <summary><see cref="MissedBy"/> のそばを球が通る区間内の時刻[s]（T0 からの経過）。</summary>
    public double MissAfter { get; init; }

    /// <summary>悪送球の逸れ方（<see cref="BallSegment.WildThrow"/> の写し）。</summary>
    public WildThrowStyle? WildThrow { get; init; }
}

/// <summary>投球（マウンド→本塁）。mock: pitchSeg。</summary>
public sealed record PitchSegment(double StartT) : PlaybackBallSegment(StartT, StartT + DurationSeconds)
{
    /// <summary>投球1球の所要時間[秒]（mock: pitchSeg の 0.45 と同値）。</summary>
    public const double DurationSeconds = 0.45;

    public override PlaybackBall At(double tt)
    {
        var u = tt / DurationSeconds;
        return new PlaybackBall(0, 17.4 - 16.6 * u, 1.7 - 1.1 * u);
    }
}

/// <summary>放物線（滞空。tEnd 指定で捕球打ち切り）。mock: arcSeg。</summary>
public sealed record ArcSegment : PlaybackBallSegment
{
    private readonly double _x0, _y0, _h0, _vx, _vy, _vz;

    public ArcSegment(double t0, double x0, double y0, double h0, double vx, double vy, double vz, double? tEnd = null)
        : base(t0, t0 + Dur(h0, vz, tEnd))
    {
        _x0 = x0; _y0 = y0; _h0 = h0; _vx = vx; _vy = vy; _vz = vz;
    }

    private static double Dur(double h0, double vz, double? tEnd)
    {
        var tg = (vz + Math.Sqrt(vz * vz + 2 * 9.8 * h0)) / 9.8;
        return Math.Min(tEnd ?? tg, tg);
    }

    public override PlaybackBall At(double tt)
        => new(_x0 + _vx * tt, _y0 + _vy * tt, Math.Max(0, _h0 + _vz * tt - 4.9 * tt * tt));
}

/// <summary>ゴロ/バウンド（減速転がり＋任意のhopバウンド）。mock: rollSeg。</summary>
public sealed record RollSegment : PlaybackBallSegment
{
    private readonly double _x0, _y0, _dx, _dy, _v0, _a, _hop;

    public RollSegment(double t0, double x0, double y0, double dx, double dy, double v0, double a, double dur, double hop)
        : base(t0, t0 + dur)
    {
        _x0 = x0; _y0 = y0; _dx = dx; _dy = dy; _v0 = v0; _a = a; _hop = hop;
    }

    public override PlaybackBall At(double tt)
    {
        var d = Math.Max(0, _v0 * tt + 0.5 * _a * tt * tt);
        var h = _hop != 0 ? Math.Max(0, _hop * Math.Abs(Math.Sin(6 * tt)) * Math.Exp(-1.4 * tt)) : 0;
        return new PlaybackBall(_x0 + _dx * d, _y0 + _dy * d, h);
    }
}

/// <summary>送球（野手→野手/塁）。mock: throwSeg。</summary>
public sealed record ThrowSegment : PlaybackBallSegment
{
    private readonly double _fx, _fy, _dx, _dy, _dist;

    public ThrowSegment(double t0, PlaybackVec from, PlaybackVec to, double spd)
        : base(t0, t0 + Dist(from, to) / spd)
    {
        _fx = from.X; _fy = from.Y;
        _dx = to.X - from.X; _dy = to.Y - from.Y;
        _dist = Dist(from, to);
    }

    private static double Dist(PlaybackVec from, PlaybackVec to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public override PlaybackBall At(double tt)
    {
        var dur = T1 - T0;
        var u = tt / dur;
        return new PlaybackBall(_fx + _dx * u, _fy + _dy * u, 1.7 + (_dist / 9) * 4 * u * (1 - u));
    }
}

/// <summary>野手1人の移動（t0→t1 で現在地→to へ。進み方は <see cref="Profile"/>）。mock: move。</summary>
public sealed record PlaybackMove(double T0, double T1, PlaybackVec To, MoveProfile Profile = MoveProfile.Trapezoid);

/// <summary>走者1人の塁間レッグ（t0→t1 で from→to）。mock: run。</summary>
public sealed record PlaybackRun(double T0, double T1, PlaybackVec From, PlaybackVec To)
{
    /// <summary>このレッグの終端でアウトになったか（判定オーバーレイ, Issue #59）。</summary>
    public bool OutAtEnd { get; init; }
    /// <summary>このレッグの終端が守備との際どい判定だったか（セーフ側のみ表示に使う, Issue #59）。</summary>
    public bool CloseCall { get; init; }
    /// <summary>
    /// 表示専用（issue #489）: <see cref="OutAtEnd"/> の到達がフォース（塁を踏むだけ）かタッチプレー
    /// （野手が走者へタッチしにいく）かの区別。<see cref="RunnerLeg.Force"/> をそのまま運ぶ。
    /// </summary>
    public bool Force { get; init; }
    /// <summary>
    /// 表示専用（issue #524）: このレッグが帰塁（いま占有している塁へ戻るレッグ）か。
    /// <see cref="RunnerLeg.Returning"/> をそのまま運ぶ。
    /// </summary>
    public bool Returning { get; init; }
    /// <summary>
    /// 表示専用（issue #3608）: 送球との勝負で必ず滑り込むレッグ（盗塁）。<see cref="RunnerLeg.Slide"/> をそのまま運ぶ。
    /// </summary>
    public bool Slide { get; init; }
    /// <summary>
    /// 表示専用（issue #1765）: 一塁を回った打者走者が一塁へ歩いて戻るレッグ。<see cref="RunnerLeg.WalkBack"/> をそのまま運ぶ。
    /// </summary>
    public bool WalkBack { get; init; }
    /// <summary>
    /// 表示専用（issue #1838）: 外野単打で打者走者が一塁を回る弧のレッグ。<see cref="RunnerLeg.OverrunArc"/> をそのまま運ぶ。
    /// </summary>
    public bool OverrunArc { get; init; }
    /// <summary>
    /// 表示専用（issue #1928）: 塁を回って次へ続くレッグの弧（3次ベジェの制御点2つ）。<see cref="RunnerLeg.Curve"/> をそのまま運ぶ。
    /// null＝直線。<see cref="PlaybackEvaluator.RunnerAt"/> が一定の速さで弧を進める。
    /// </summary>
    public PlaybackCurve? Curve { get; init; }
}

/// <summary>3次ベジェの2つの制御点（始点・終点はレッグの From/To）。</summary>
public readonly record struct PlaybackCurve(PlaybackVec C1, PlaybackVec C2);

/// <summary>走者（複数レッグ＋任意の消滅時刻 hideAt＋表示ラベル）。mock: runners[i]。</summary>
public sealed record PlaybackRunner
{
    public string Label { get; init; } = "打";
    public required IReadOnlyList<PlaybackRun> Segs { get; init; }
    public double? HideAt { get; init; }
    /// <summary>この走者の本人（対決ビューの頭上フルネームラベル用, issue #393）。不明なら null。</summary>
    public DuelPlayerIdentity? Identity { get; init; }
}

/// <summary>時刻付き実況キャプション。mock: caps[i] = [t, text]。</summary>
public readonly record struct PlaybackCaption(double T, string Text);

/// <summary>
/// 判定イベント1件（再生用, Issue #260）。<see cref="KokoSim.Engine.Match.Timeline.JudgementEvent"/>
/// の再生側ミラー。走者レッグとは独立した確定時刻を持つ。
/// </summary>
public readonly record struct PlaybackJudgement(double T, JudgementKind Kind, bool CloseCall, string Label,
    double? DistanceM = null, double? DisplayT = null, bool BaseCall = false, bool Silent = false);

/// <summary>1プレーの再生データ（mock: PLAYS[i]）。</summary>
public sealed record PlaybackPlay
{
    public required string Name { get; init; }
    public required double Dur { get; init; }
    public required string Result { get; init; }
    public required double ResAt { get; init; }
    public required IReadOnlyList<PlaybackBallSegment> Ball { get; init; }
    public IReadOnlyDictionary<FieldPosition, IReadOnlyList<PlaybackMove>> Moves { get; init; }
        = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>();
    /// <summary>
    /// 野手の出発点（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.FielderStarts"/> の写し）。
    /// null＝モック（<see cref="PlaybackSamples"/>）なので <see cref="PlaybackEvaluator.DefaultPositions"/> に落ちる。
    /// </summary>
    public IReadOnlyDictionary<FieldPosition, PlaybackVec>? Starts { get; init; }
    public IReadOnlyList<PlaybackRunner> Runners { get; init; } = Array.Empty<PlaybackRunner>();
    /// <summary>
    /// 空中捕球の余裕[s]（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.CatchMarginSeconds"/> の写し）。
    /// 3Dの守備が飛び込み系の収録を選ぶ唯一の入力。null＝フライ/ライナーでない（またはモック）。
    /// </summary>
    public double? CatchMargin { get; init; }

    /// <summary>フェンスの前で跳んで届かず、跳ね返りを拾う外野手（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.WallLeapBy"/> の写し・issue #3651）。</summary>
    public FieldPosition? WallLeapBy { get; init; }
    /// <summary>打球の本当の初速[km/h]（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.ExitSpeedKmh"/> の写し・表示専用・issue #3637）。</summary>
    public double? ExitSpeedKmh { get; init; }
    /// <summary>球を弾いたか（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.FumbledCatch"/> の写し）。</summary>
    public bool Fumbled { get; init; }
    /// <summary>外野手が弾く時刻（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.OutfieldFumbleAt"/> の写し）。</summary>
    public double? OutfieldFumbleAt { get; init; }
    /// <summary>中継の内野手が本塁への返球を止めた時刻（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.HomeThrowCutAt"/> の写し）。</summary>
    public double? HomeThrowCutAt { get; init; }
    /// <summary>本塁へ余裕で還ったか（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.HomeEasySafe"/> の写し）。</summary>
    public bool HomeEasySafe { get; init; }
    /// <summary>内野手が弾く時刻（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.InfieldFumbleAt"/> の写し）。</summary>
    public double? InfieldFumbleAt { get; init; }
    /// <summary>お手玉の失策か（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.BobbleError"/> の写し）。</summary>
    public bool BobbleError { get; init; }
    /// <summary>走りながら一塁へ投げる野手（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.RunningThrowBy"/> の写し・issue #3288）。
    /// 3D の守備ビューはこの野手だけ、走る勢いのまま捕って走りながら投げる絵にする。null＝対象外。</summary>
    public FieldPosition? RunningThrowBy { get; init; }
    /// <summary>その野手が素手でつかむか（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.BareHandPickup"/> の写し・issue #3291）。
    /// <see cref="RunningThrowBy"/> が null なら常に false。</summary>
    public bool BareHandPickup { get; init; }
    /// <summary>ゴロが守備範囲の端まで余っていた距離[m]（0＝あと少しで抜けていた・負＝最も惜しかった内野手 <see cref="NearMissBy"/> に足りなかった分）（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.ReachLeftM"/> の写し）。</summary>
    public double? ReachLeftM { get; init; }

    /// <summary>内野手が横っ飛びで捕ったか・どう投げるか（<c>FieldingPlay.Dive</c> の写し）。</summary>
    public Fielding.InfieldDive Dive { get; init; }
    /// <summary>弱いゴロで内野手の一歩目が遅れた秒（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.SoftReadSeconds"/> の写し）。守備ビューは、この間を細かく動き出す絵にする。</summary>
    public double SoftReadSeconds { get; init; }
    /// <summary>内野を抜けた打球に、最も惜しく迫った内野手（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.NearMissBy"/> の写し）。</summary>
    public FieldPosition? NearMissBy { get; init; }
    /// <summary>お見合いした2人（捕るはずだった野手と、もう1人）と、球が落ちた時刻[s]。null＝お見合いではない。</summary>
    public FieldPosition? MixupBy { get; init; }
    public FieldPosition? MixupWith { get; init; }
    public double? MixupLandAt { get; init; }
    /// <summary>打球がフェンスに当たった時刻と点（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.FenceHitAt"/> の写し・issue #2395）。</summary>
    public double? FenceHitAt { get; init; }
    /// <summary>捕り損ねた球がフェンスに当たった時刻（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.SpillWallAt"/> の写し・issue #3664）。</summary>
    public double? SpillWallAt { get; init; }
    public PlaybackVec? FenceHitPoint { get; init; }
    /// <summary>本塁打の当たりの種類（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.HomeRunStyle"/> の写し。
    /// 3D の守備ビューがカメラの見せ方を選ぶ唯一の入力・issue #704）。本塁打以外は null。</summary>
    public KokoSim.Engine.Match.Timeline.HomeRunStyle? HomeRun { get; init; }
    /// <summary>ファウルの見せ方（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.FoulView"/> の写し。issue #1074）。
    /// None 以外なら対決ビューのままにせず守備ビューで見せる。</summary>
    public KokoSim.Engine.Match.Fielding.FoulViewKind FoulView { get; init; }
    /// <summary>ファウルがバックネットに当たった時刻・点・高さ[m]（<see cref="KokoSim.Engine.Match.Timeline.PlayTimeline.BackstopHit"/> の写し）。</summary>
    public (double T, PlaybackVec At, double HeightM)? BackstopHit { get; init; }
    public IReadOnlyList<PlaybackCaption> Caps { get; init; } = Array.Empty<PlaybackCaption>();
    /// <summary>判定イベント列（Issue #260）。<see cref="PlaybackEvaluator.JudgementAt"/> の単一ソース。</summary>
    public IReadOnlyList<PlaybackJudgement> Judgements { get; init; } = Array.Empty<PlaybackJudgement>();
}

/// <summary>
/// 再生評価器（純関数群）。mock: ballAt / fielderAt / runnerAt / easeIO の忠実移植。
/// 時刻 t を与えると各アクターの位置を返す（描画はこの出力を写すだけ）。
/// </summary>
public static class PlaybackEvaluator
{
    /// <summary>
    /// 野手9人の初期守備位置[m]（mock DEF の写経）。
    /// ⚠ **実試合の再生でこれを使わない**。engine の守備解決は <see cref="FieldGeometry"/> の守備位置から
    /// 距離と時間を出しており、この表とは最大10m（中堅 92 対 82）ずれている＝出発点にすると
    /// レッグの長さが嘘になる。実出力は <see cref="PlaybackPlay.Starts"/> を持つのでそちらが使われる。
    /// ここが効くのは <see cref="PlaybackSamples"/>（モック）だけ。
    /// </summary>
    public static readonly IReadOnlyDictionary<FieldPosition, PlaybackVec> DefaultPositions = BuildDefaults();

    private static IReadOnlyDictionary<FieldPosition, PlaybackVec> BuildDefaults()
    {
        var d = new Dictionary<FieldPosition, PlaybackVec>();
        foreach (var pos in new[]
                 {
                     FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase,
                     FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop,
                     FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
                 })
        {
            var (x, y) = FieldDiagramGeometry.MatchFielderPosition(pos);
            d[pos] = new PlaybackVec(x, y);
        }
        return d;
    }

    /// <summary>mock: easeIO。smoothstep（区間外はクランプ）。</summary>
    public static double EaseIO(double u) => u < 0 ? 0 : u > 1 ? 1 : u * u * (3 - 2 * u);

    /// <summary>
    /// 野手移動の加減速ランプが区間長に占める割合（台形速度プロファイルの肩）。
    /// ピーク速度は平均の 1/(1−a) 倍＝<c>a=0.15</c> で 1.176 倍。
    /// </summary>
    public const double MoveRampFraction = 0.15;

    /// <summary>フェンス際で壁を探して減速する移動（<see cref="MoveProfile.WallSeek"/>）の減速の肩が区間長に占める割合
    /// （台形の <see cref="MoveRampFraction"/> の2倍＝終点の手前で早めに緩める）。</summary>
    public const double WallSeekDecelFraction = 0.30;

    /// <summary>
    /// 野手移動の進み方（台形速度プロファイル。両端 <see cref="MoveRampFraction"/> で加速/減速し、
    /// 中間は等速）。<see cref="EaseIO"/>（smoothstep）は**ピーク速度が平均の1.5倍**になり、
    /// レッグの平均が既にスプリント速度（engine が距離÷脚力で尺を決めている）なので、
    /// 完璧なレッグでもピークが 10.88 m/s＝39km/h になっていた。端点の時刻・位置は不変
    /// ＝判定とは無関係で、中間の進み方だけを実速へ寄せる。
    /// </summary>
    public static double MoveEase(double u)
    {
        if (u <= 0) return 0;
        if (u >= 1) return 1;
        const double a = MoveRampFraction;
        var v = 1.0 / (1.0 - a);                       // 巡航速度（正規化）
        if (u < a) return v * u * u / (2 * a);         // 加速
        if (u <= 1 - a) return v * (a / 2 + (u - a));  // 等速
        var w = 1 - u;
        return 1 - v * w * w / (2 * a);                // 減速
    }

    /// <summary>
    /// 速さの付け方ごとの進み方（issue #1079）。<see cref="MoveProfile.Trapezoid"/> は <see cref="MoveEase(double)"/> と同一。
    /// <see cref="MoveProfile.RunIn"/>＝加速の肩だけで終点を巡航速度のまま通過、<see cref="MoveProfile.RunOut"/>＝
    /// 始点の速さから等減速して終点で止まる。どれも端点の進み 0→1 は同じ（判定・端点の時刻と位置は不変）。
    /// </summary>
    public static double MoveEase(double u, MoveProfile profile)
    {
        if (u <= 0) return 0;
        if (u >= 1) return 1;
        switch (profile)
        {
            case MoveProfile.RunIn:
            {
                const double a = MoveRampFraction;
                var v = 1.0 / (1.0 - a / 2);
                return u < a ? v * u * u / (2 * a) : v * (u - a / 2);
            }
            case MoveProfile.Linear:
                return u;
            case MoveProfile.RunOut:
                return u * (2 - u);
            case MoveProfile.CruiseOut:
                return 1 - MoveEase(1 - u, MoveProfile.RunIn);
            case MoveProfile.WallSeek:
            {
                const double a = MoveRampFraction, d = WallSeekDecelFraction;
                var v = PeakSpeedFactor(MoveProfile.WallSeek);
                if (u < a) return v * u * u / (2 * a);
                if (u <= 1 - d) return v * (a / 2 + (u - a));
                var w = 1 - u;
                return 1 - v * w * w / (2 * d);
            }
            default:
                return MoveEase(u);
        }
    }

    /// <summary>
    /// 区間の平均速度に対する最高速度の倍率（issue #1079）。巡航速度[m/s]＝距離÷尺×これ。
    /// 台形は 1/(1−肩)、RunIn は 1/(1−肩/2)（終点の速さ）、RunOut は 2（始点の速さ）。
    /// </summary>
    public static double PeakSpeedFactor(MoveProfile profile) => profile switch
    {
        MoveProfile.RunIn or MoveProfile.CruiseOut => 1.0 / (1.0 - MoveRampFraction / 2),
        MoveProfile.RunOut => 2.0,
        MoveProfile.Linear => 1.0,
        MoveProfile.WallSeek => 1.0 / (1.0 - MoveRampFraction / 2 - WallSeekDecelFraction / 2),
        _ => 1.0 / (1.0 - MoveRampFraction),
    };

    /// <summary>時刻 t のボール位置。未投球なら直前の保持位置、セグメント間は最後の位置で保持。mock: ballAt。</summary>
    public static PlaybackBall? BallAt(PlaybackPlay play, double t)
    {
        PlaybackBall? held = null;
        foreach (var s in play.Ball)
        {
            if (t < s.T0) return held;               // まだ投げていない → 直前の保持位置
            if (t <= s.T1) return s.At(t - s.T0);
            held = s.At(s.T1 - s.T0);                // セグメント間は最後の位置で保持
        }
        return held;
    }

    /// <summary>時刻 t の野手位置と、移動中フラグ（黄枠ハイライト用）。mock: fielderAt。</summary>
    public static (PlaybackVec Pos, bool Moving) FielderAt(PlaybackPlay play, FieldPosition key, double t)
    {
        // 出発点はこのプレーの守備配置（＝判定が距離と時間を出した座標）。持っていないのはモックだけ。
        var pos = play.Starts is { } starts && starts.TryGetValue(key, out var s) ? s : DefaultPositions[key];
        var moving = false;
        if (play.Moves != null && play.Moves.TryGetValue(key, out var segs))
        {
            foreach (var m in segs)
            {
                if (t <= m.T0) break;
                var u = MoveEase((t - m.T0) / (m.T1 - m.T0), m.Profile);
                pos = new PlaybackVec(pos.X + (m.To.X - pos.X) * u, pos.Y + (m.To.Y - pos.Y) * u);
                if (t < m.T1) moving = true;
            }
        }
        return (pos, moving);
    }

    /// <summary>時刻 t の走者位置（hideAt 経過後は null＝非表示）。mock: runnerAt。</summary>
    /// <param name="respectHideAt">
    /// <see cref="PlaybackRunner.HideAt"/> を効かせるか（既定 true＝従来どおり）。
    ///
    /// <c>HideAt</c> は**2D俯瞰の都合**で、アウトになった走者の丸トークンを盤面から消すためにある。
    /// 3Dの守備ビューでそのまま使うと**選手が空中で消える**（Issue F7）ので、3D側は false を渡して
    /// 位置だけを引き、アウトの表現は演技（スライディング失敗・タッチアウト）で見せる。
    /// 補間そのものはここが単一ソースのまま＝2Dと3Dで走者の居場所がずれない。
    /// </param>
    public static PlaybackVec? RunnerAt(PlaybackRunner r, double t, bool respectHideAt = true)
    {
        if (respectHideAt && r.HideAt.HasValue && t > r.HideAt.Value) return null;
        PlaybackVec? pos = null;
        foreach (var s in r.Segs)
        {
            if (t < s.T0) return pos;
            // 長さ0のレッグ（T1==T0）は t==T0 で 0/0＝NaN になる＝瞬間移動として終点へ置く
            var span = s.T1 - s.T0;
            var u = span > 0 ? Math.Min(1, (t - s.T0) / span) : 1;
            pos = s.Curve is { } curve
                ? CurvePoint(s.From, curve, s.To, u)
                : new PlaybackVec(s.From.X + (s.To.X - s.From.X) * u, s.From.Y + (s.To.Y - s.From.Y) * u);
        }
        return pos;
    }

    private const int CurveSamples = 24;

    /// <summary>3次ベジェ上の、弧長で測って u の位置（一定の速さで進む）。表示専用の純関数（issue #1928）。</summary>
    public static PlaybackVec CurvePoint(PlaybackVec p0, PlaybackCurve curve, PlaybackVec p3, double u)
    {
        if (u <= 0) return p0;
        if (u >= 1) return p3;
        Span<double> cum = stackalloc double[CurveSamples + 1];
        var prev = p0;
        for (var i = 1; i <= CurveSamples; i++)
        {
            var q = Bezier(p0, curve.C1, curve.C2, p3, i / (double)CurveSamples);
            cum[i] = cum[i - 1] + Math.Sqrt((q.X - prev.X) * (q.X - prev.X) + (q.Y - prev.Y) * (q.Y - prev.Y));
            prev = q;
        }
        var target = u * cum[CurveSamples];
        var k = 1;
        while (k < CurveSamples && cum[k] < target) k++;
        var seg = cum[k] - cum[k - 1];
        var frac = seg > 1e-12 ? (target - cum[k - 1]) / seg : 0.0;
        return Bezier(p0, curve.C1, curve.C2, p3, (k - 1 + frac) / CurveSamples);
    }

    private static PlaybackVec Bezier(PlaybackVec p0, PlaybackVec c1, PlaybackVec c2, PlaybackVec p3, double t)
    {
        var m = 1 - t;
        var a = m * m * m;
        var b = 3 * m * m * t;
        var c = 3 * m * t * t;
        var d = t * t * t;
        return new PlaybackVec(
            a * p0.X + b * c1.X + c * c2.X + d * p3.X,
            a * p0.Y + b * c1.Y + c * c2.Y + d * p3.Y);
    }

    /// <summary>
    /// 時刻 t でこの走者が<b>既にアウトになっているか</b>（issue #595・小ダイヤモンドの消灯判定）。
    ///
    /// <para><see cref="PlaybackRunner.HideAt"/> は「塁で決着したアウト」（封殺・タッチ・憤死・
    /// 盗塁死）しか持たない——<b>飛球の捕球アウトは打者走者のレッグに載らない</b>
    /// （<c>TimelineBuilder</c> の <c>batterOut = Out &amp;&amp; !IsFly</c>）。捕球アウトの確定時刻は
    /// 判定イベント側（<c>Label="打"</c> の <see cref="JudgementKind.Out"/>）にだけ有るので、
    /// HideAt を持たない走者はそちらで補う＝<b>どの種類のアウトでも走者を残さない</b>。</para>
    ///
    /// <para>HideAt を持つ走者は HideAt だけで判定する（同じアウトに対して判定イベントの方が
    /// 数十msだけ早い＝内野ゴロの一塁フォースは送球到達で確定し、走者はその後も塁まで走り切る絵になる。
    /// Issue #328①）。ここを混ぜると<b>塁に着く手前で走者が消える</b>ので、既存の
    /// 2D俯瞰と同じ「塁に着いた瞬間に消える」を保つ。</para>
    ///
    /// <para>表示専用の純関数＝判定・帯・タイムラインには一切関与しない。</para>
    /// </summary>
    public static bool IsRunnerOut(PlaybackPlay play, PlaybackRunner r, double t)
    {
        if (r is null) return false;
        if (r.HideAt.HasValue) return t > r.HideAt.Value;
        if (play?.Judgements is null) return false;
        foreach (var j in play.Judgements)
            if (j.Kind == JudgementKind.Out && j.Label == r.Label && t > j.T) return true;
        return false;
    }

    /// <summary>塁に居るとみなす半径[m]（送球の行き先の塁判定 <c>ThrowScatterAssigner.BaseOf</c> と同じ幅）。</summary>
    private const double OnBaseRadiusM = 4.0;

    /// <summary>
    /// 時刻 t でこの走者が占めている塁（1〜3）。<b>最後に踏んだ塁</b>を返す＝塁間を走っている途中は出た塁のまま、
    /// 次の塁へ着いた瞬間（レッグの終端 T1）に進む。アウトになった走者（<see cref="IsRunnerOut"/>）・
    /// 本塁へ還った走者・まだ一塁に着いていない打者走者は null（issue #1534 項目8: タイムのパネルの塁を
    /// 小ダイヤモンドと同じ再生時刻・同じ走者から引くため）。駆け抜け・オーバーランの終端は塁から外れるので数えない。
    /// 表示専用の純関数＝判定・帯・タイムラインには一切関与しない。
    /// </summary>
    public static int? RunnerBaseAt(PlaybackPlay play, PlaybackRunner r, double t,
        double baseDistanceM = FieldDiagramGeometry.BaseDistanceM)
    {
        if (r?.Segs is null || r.Segs.Count == 0 || IsRunnerOut(play, r, t)) return null;
        var start = BaseNear(r.Segs[0].From, baseDistanceM);
        int? b = start == 4 ? null : start;
        foreach (var s in r.Segs)
        {
            if (t < s.T1) break;
            var reached = BaseNear(s.To, baseDistanceM);
            if (reached.HasValue) b = reached.Value == 4 ? null : reached;
        }
        return b;
    }

    private static int? BaseNear(PlaybackVec p, double baseDistanceM)
    {
        var h = baseDistanceM * Math.Sin(Math.PI / 4);
        int? best = null;
        var bestD = OnBaseRadiusM;
        void Try(int b, double x, double y)
        {
            var d = Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y));
            if (d <= bestD) { bestD = d; best = b; }
        }
        Try(1, h, h);
        Try(2, 0, baseDistanceM * Math.Sqrt(2));
        Try(3, -h, h);
        Try(4, 0, 0);
        return best;
    }

    /// <summary>
    /// エラーの「！」マーク・寄りカメラの遅れ[s]（<see cref="JudgementEvent.ErrorMarkDelaySeconds"/> の写し口）。
    /// 3D側（DuelStageRig.PlanErrorMark）がここを参照する。テロップの表示時刻は <see cref="DisplayTime"/>。
    /// </summary>
    public const double ErrorMarkDelaySeconds = JudgementEvent.ErrorMarkDelaySeconds;

    /// <summary>悪送球とみなす送球の投げ始めが、エラー確定時刻より後ろへずれてよい幅[s]。</summary>
    public const double WildThrowStartToleranceSeconds = 0.25;

    /// <summary>
    /// エラーした野手を球の区間から特定する（3D の「！」の付け先）。弾きロール（T0＝エラー時刻）の FromRole＝こぼした本人、
    /// 受け手なしの悪送球（Throw で ToBase なし・<b>投げ始めがエラー時刻以前</b>）の FromRole＝投げた本人。
    /// ⚠ 送球の「受け先が塁でない」だけで悪送球とみなさない: 中継のカットマンへの1本目も ToBase を持たず、
    /// お手玉→拾った外野手が中継へ返す送球が後勝ちで「！」を奪っていた。悪送球は一塁へ届くはずだった時刻へ向けて
    /// 投げ始める＝エラー確定より前、中継の送球は拾い直した後＝確定より後。特定できなければ null。
    /// </summary>
    public static FieldPosition? ErrorFielderFromBall(PlaybackPlay play, double errorT)
    {
        FieldPosition? role = null;
        if (play?.Ball == null) return null;
        foreach (var s in play.Ball)
        {
            if (s is not EndpointBallSegment eb || !eb.FromRole.HasValue) continue;
            bool fumble = eb.Kind == BallSegmentKind.Roll && Math.Abs(eb.T0 - errorT) < 0.05;
            bool wildThrow = eb.Kind == BallSegmentKind.Throw && eb.ToBase == null
                && eb.T0 <= errorT + WildThrowStartToleranceSeconds;
            if (fumble || wildThrow) role = eb.FromRole;
        }
        return role;
    }

    /// <summary>
    /// 悪送球のエラーなら、その球を<b>離した時刻</b>[s]（内野手・外野手とも）。お手玉・トンネル・捕り損ないは null
    /// （issue #3582・オーナー決定 2026-12-31「悪送球なら、投げた瞬間にビックリマーク、あとはカメラはボールを追う」）。
    /// 見分け方は <see cref="ErrorFielderFromBall"/> と同じ（塁に届かない送球＝悪送球）。
    /// </summary>
    public static double? WildThrowReleaseTime(PlaybackPlay play, double errorT)
    {
        double? at = null;
        if (play?.Ball == null) return null;
        foreach (var s in play.Ball)
        {
            if (s is not EndpointBallSegment eb || !eb.FromRole.HasValue) continue;
            if (eb.Kind == BallSegmentKind.Roll && Math.Abs(eb.T0 - errorT) < 0.05) at = null;   // 弾いた球
            if (eb.Kind == BallSegmentKind.Throw && eb.ToBase == null && eb.T0 <= errorT + WildThrowStartToleranceSeconds)
                at = eb.T0;
        }
        return at;
    }

    /// <summary>
    /// 判定テロップの表示起点[s]。<see cref="PlaybackJudgement.DisplayT"/> があればそれ、無ければ確定時刻 T。
    /// エラーは打者が一塁でセーフになった瞬間（issue #806。値は TimelineBuilder が組む＝engine が単一ソース）。
    /// 判定・帯・タイムラインの意味（T）は動かさない＝表示窓の起点だけがずれる。
    /// </summary>
    public static double DisplayTime(in PlaybackJudgement j) => j.DisplayT ?? j.T;

    private static double DisplayTimeOf(in PlaybackJudgement j) => DisplayTime(j);

    /// <summary>
    /// 打者走者が本塁を踏む時刻[s]（本塁打の一周。無ければ null）。
    /// 「ホームラン」の表示窓の終端に使う（issue homerun-call-until-home-touch）。
    /// </summary>
    public static double? BatterHomeTouchTime(PlaybackPlay play)
    {
        if (play is null) return null;
        double? touch = null;
        foreach (var r in play.Runners)
        {
            if (r.Label != "打") continue;
            foreach (var s in r.Segs)
            {
                if (PlaybackDisplaySync.IsStationaryLeg(s)) continue;   // 待機・定点レッグ
                if (s.To.X * s.To.X + s.To.Y * s.To.Y > 4.0) continue;  // 本塁で終わるレッグだけ
                if (touch is null || s.T1 > touch) touch = s.T1;
            }
        }
        return touch;
    }

    /// <summary>
    /// この判定を出しておく終端時刻[s]（表示窓は <c>[表示起点, ここ)</c>）。
    ///
    /// <para>種別ごとに違う（issue homerun-call-until-home-touch）。<b>ホームランだけ</b>
    /// 「打者走者が本塁を踏むまで＋余韻」で、それ以外は従来どおり固定窓
    /// （<paramref name="holdSeconds"/>）。柵越えの判定は<b>着地の瞬間</b>に立つのに対し、
    /// 打者が一周して還るのは約10秒後（実測400試合: p10 9.3 / p50 10.2 / p90 11.1 秒）なので、
    /// 固定 0.6 秒だと<b>9.6秒間なにも出ていない</b>時間ができていた。</para>
    ///
    /// <para>この規則を engine に置くのは、表示打ち切り時刻（<see cref="LastJudgementEndTime"/> を
    /// 読む再生側）と同じ規則を共有するため（issue #236 症状A の方針）。Unity 側に種別分岐を書かない。</para>
    /// </summary>
    public static double JudgementEndTime(PlaybackPlay play, in PlaybackJudgement j, double holdSeconds)
    {
        var start = DisplayTimeOf(j);
        if (j.Kind == JudgementKind.HomeRun && BatterHomeTouchTime(play) is { } touch && touch > start)
            return touch + holdSeconds;
        return start + (j.Kind == JudgementKind.InfieldFly ? InfieldFlyHoldSeconds : holdSeconds);
    }

    /// <summary>「インフィールドフライ」を出しておく秒数（issue #3531）。10文字あるので、ほかの判定より長い。</summary>
    public const double InfieldFlyHoldSeconds = 1.3;

    /// <summary>
    /// 時刻 t で表示すべき判定（Issue #59 の判定オーバーレイ、Issue #328②で「フェア」を追加）。<paramref name="holdSeconds"/> は表示保持[s]。
    /// 確定時刻 T が <c>[t - holdSeconds, t]</c> に入る判定のうち直近（最大 T）を返す。判定が無ければ null。
    /// 判定イベント列（<see cref="PlaybackPlay.Judgements"/>）が単一ソース（Issue #260。
    /// 走者レッグの終端に紐づけない＝フライの捕球アウトは捕球の瞬間に出せる）。
    /// アウトは常時、セーフは <see cref="PlaybackJudgement.CloseCall"/>（際どい判定）だけを対象にする
    /// ＝出し分けは既にデータ側でゲート済み。描画専用の純関数で、判定/帯には一切関与しない。
    /// <c>IsAdditionalOut</c>＝このアウトより<b>前に</b>別走者(別Label)のアウト判定がこのプレー内に
    /// あるか（issue double-play-throw-pace-and-second-out-call ③案F・2026-08-27監督判断）。
    /// 併殺の2つ目のアウト（常に打者）だけを見分けるための表示専用フラグ＝判定・帯には無関係。
    /// </summary>
    public static (JudgementKind Kind, double T1, double? DistanceM, bool IsAdditionalOut)? JudgementAt(
        PlaybackPlay play, double t, double holdSeconds)
    {
        if (play is null) return null;
        (JudgementKind Kind, double T1, double? DistanceM, string Label)? best = null;
        foreach (var j in play.Judgements)
        {
            if (j.Silent) continue;   // 文字を出さない判定（外野からの返球の悪送球）
            var dt = DisplayTimeOf(j);
            if (dt > t || t >= JudgementEndTime(play, j, holdSeconds)) continue;   // 表示窓の外
            if (best.HasValue && dt < best.Value.T1) continue; // 併殺等は直近の判定だけ出す
            best = (j.Kind, dt, j.DistanceM, j.Label);
        }
        if (!best.HasValue) return null;

        var isAdditionalOut = false;
        if (best.Value.Kind == JudgementKind.Out)
        {
            foreach (var j in play.Judgements)
            {
                if (j.Kind != JudgementKind.Out || j.Label == best.Value.Label) continue;
                if (DisplayTimeOf(j) < best.Value.T1) { isAdditionalOut = true; break; }
            }
        }
        return (best.Value.Kind, best.Value.T1, best.Value.DistanceM, isAdditionalOut);
    }

    /// <summary>
    /// プレー内の判定が<b>すべて消え終わる</b>時刻（判定が無ければ null）。再生の早切りはここまで
    /// 必ず含める＝下回ると判定が一度も見えない／途中で消える（issue #236 症状A）。
    ///
    /// <para>種別ごとの窓（<see cref="JudgementEndTime"/>）を使うので、本塁打は打者が本塁を踏むまで
    /// 含まれる（issue homerun-call-until-home-touch）。呼び出し側が
    /// <c>LastJudgementTime + hold</c> と自前で組むと、この種別差が落ちる。</para>
    /// </summary>
    public static double? LastJudgementEndTime(PlaybackPlay play, double holdSeconds)
    {
        if (play is null) return null;
        double? last = null;
        foreach (var j in play.Judgements)
        {
            var end = JudgementEndTime(play, j, holdSeconds);
            if (!last.HasValue || end > last.Value) last = end;
        }
        return last;
    }

    /// <summary>
    /// プレー内で最後に出る判定の<b>表示起点</b>（判定が無ければ null）。
    /// 早切りに使うなら <see cref="LastJudgementEndTime"/>（種別ごとの窓を含む）を使うこと。
    /// </summary>
    public static double? LastJudgementTime(PlaybackPlay play)
    {
        if (play is null) return null;
        double? last = null;
        foreach (var j in play.Judgements)
        {
            // エラーは表示起点が遅れる（打者の一塁到達。issue #806）ぶん窓の終端も遅い＝
            // 表示上の時刻で比べないと、遅延したテロップが早切りに刈られる（issue #236 症状Aと同型）
            var dt = DisplayTimeOf(j);
            if (!last.HasValue || dt > last.Value) last = dt;
        }
        return last;
    }

    /// <summary>時刻 t で表示すべき実況（最後に閾値を跨いだ caption）。mock: draw() の caption ループ。</summary>
    public static string CaptionAt(PlaybackPlay play, double t)
    {
        var text = "";
        foreach (var c in play.Caps)
            if (t >= c.T) text = c.Text;
        return text;
    }
}
