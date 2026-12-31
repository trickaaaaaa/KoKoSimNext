using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;

namespace KokoSim.Engine.Match.Timeline;

public static partial class TimelineBuilder
{
    /// <summary>二塁・三塁・本塁の悪送球の逸れ方の境目（issue #2327・表示専用）。縦の逸れ[cm]がこれより低いと手前で弾む。</summary>
    internal const double WildAtBaseShortHopBelowCm = -30.0;
    /// <summary>縦の逸れ[cm]がこれより高いと受け手の頭上を越える。間は横へ逸れる。</summary>
    internal const double WildAtBaseSailAboveCm = 45.0;

    /// <summary>カバーの投手が受け手の後ろに立つ距離[m]・反応の秒・走る速さ[m/s]（issue #2327・表示専用）。</summary>
    private const double BackupBehindM = 9.0, BackupReactionSeconds = 0.5, BackupRunMps = 6.5;
    /// <summary>陣形のバックアップをこの距離[m]以内に入れていれば、その位置をカバーに使う。</summary>
    private const double BackupNearBaseM = 15.0;
    /// <summary>送球した野手が投げ終わるまでの秒（この後に次の動きを始める）。</summary>
    private const double ThrowerFollowSeconds = 0.6;
    /// <summary>投手の初期位置（陣形の初期位置が無いとき）。マウンドの少し前。</summary>
    private static readonly TimelinePoint PitcherStart = new(0.0, 17.4);

    /// <summary>判定が引いた逸れ（cm）から、塁への悪送球の逸れ方を決める（issue #2327・表示専用・決定論）。</summary>
    public static WildThrowStyle ClassifyWildAtBase(ThrowScatterModel.Scatter? scatter)
        => scatter is not { } s ? WildThrowStyle.Wide
            : s.VerticalCm < WildAtBaseShortHopBelowCm ? WildThrowStyle.ShortHop
            : s.VerticalCm > WildAtBaseSailAboveCm ? WildThrowStyle.Sail
            : WildThrowStyle.Wide;

    /// <summary>
    /// 送りバントの封殺の送球が抜けた絵（issue #2327 A4）。<see cref="BuildBunt"/> が封殺と同じ送球を描いてあるので、その塁へ届く送球を
    /// <see cref="AppendWildThrowAtBase"/> で「受け手が捕り損ねて後ろへ抜ける」区間と「エラー」に描き替える。受け手は送球の宛先の野手。表示専用・乱数不使用。
    /// </summary>
    public static PlayTimeline AppendWildBuntForce(
        PlayTimeline timeline, FieldGeometry field, BuntResult result, ThrowScatterModel.Scatter? scatter)
    {
        var forceBase = result.ForceBase();
        if (!result.IsWildForce() || forceBase == 0) return timeline;
        var baseName = BaseName(forceBase);
        var label = forceBase switch { 2 => "走1", 3 => "走2", _ => "走3" };
        // 受け手は送球の宛先の野手（AppendWildThrowAtBase が送球の区間から引く）。宛先が無いときだけ塁の担当。
        var fallbackReceiver = forceBase switch { 2 => FieldPosition.Shortstop, 3 => FieldPosition.ThirdBase, _ => FieldPosition.Catcher };
        return AppendWildThrowAtBase(timeline, field, baseName, fallbackReceiver, scatter, label);
    }

    /// <summary>
    /// この送球が、外野からの返球か（外野手が投げた・外野手から受けた中継の内野手が投げた）。安打や飛球で走者が余分に進むだけの悪送球で、
    /// 打者はエラーで出塁していない＝「エラー」の文字は出さず、投げた瞬間の「！」だけにする（オーナー決定 2026-12-31・設計書14 P1-6）。
    /// </summary>
    private static bool IsReturnFromTheOutfield(IReadOnlyList<BallSegment> ball, int index)
    {
        for (var i = index; i >= 0; i--)
            if (ball[i] is { Kind: BallSegmentKind.Throw, FromRole: FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField }) return true;
        return false;
    }

    /// <summary>
    /// 塁（一塁・二塁・三塁・本塁）へ投げた送球を悪送球の絵に描き替える（issue #2327）。最後にその塁へ届く送球の区間を探し、
    /// 受け手が捕り損ねて球が後ろへ抜ける区間へ置き換える。受け手は置き換える送球の宛先の野手（その塁に実際に入った野手。
    /// 中堅・右翼のフライの二塁への戻し送球なら遊撃手）で、宛先が無いときだけ <paramref name="receiver"/>（塁の担当）を使う
    /// （issue #2359）。球が塁（の脇）を通る時刻は元の送球の到着時刻のまま＝判定の秒は変えない。判定イベント「エラー」を
    /// その時刻に立てる（テロップ「エラー」と失策した野手の印）。その塁へ届く送球が無ければ（送球を描いていない場面）
    /// 何もしない。表示専用・乱数不使用。
    /// </summary>
    public static PlayTimeline AppendWildThrowAtBase(
        PlayTimeline timeline, FieldGeometry field, string baseName, FieldPosition receiver,
        ThrowScatterModel.Scatter? scatter, string runnerLabel)
    {
        var basePoint = BasePoint(field, baseName);
        var index = -1;
        for (var i = timeline.Ball.Count - 1; i >= 0; i--)
        {
            var s = timeline.Ball[i];
            if (s.Kind == BallSegmentKind.Throw && Distance(s.To, basePoint) < 1.0 && s.MissedBy is null) { index = i; break; }
        }
        if (index < 0) return timeline;

        var throwSeg = timeline.Ball[index];
        // 受け手はその送球の宛先の野手（塁名からの決め打ちだと、遊撃手がカバーした二塁で二塁手が捕り損ねる。issue #2359）
        receiver = throwSeg.ToRole ?? receiver;
        var len = Math.Max(1e-6, Distance(throwSeg.From, basePoint));
        var dur = Math.Max(1e-3, throwSeg.T1 - throwSeg.T0);
        var speed = len / dur;
        var d = new TimelinePoint((basePoint.X - throwSeg.From.X) / len, (basePoint.Z - throwSeg.From.Z) / len);
        // 進行方向の左（逸れの横が正）
        var left = new TimelinePoint(-d.Z, d.X);
        var side = scatter is { LateralCm: < 0 } ? new TimelinePoint(-left.X, -left.Z) : left;
        TimelinePoint Along(TimelinePoint p, TimelinePoint dir, double m) => new(p.X + dir.X * m, p.Z + dir.Z * m);

        var style = ClassifyWildAtBase(scatter);
        var tBase = throwSeg.T1;
        var segs = new List<BallSegment>();
        double deadAt;
        switch (style)
        {
            case WildThrowStyle.ShortHop:
            {
                // 塁の手前で弾み、受け手のグラブに当たって横へ転がる
                var bounce = Along(basePoint, d, -2.0);
                var glove = Along(basePoint, d, -0.3);
                var tBounce = tBase - 1.7 / speed;
                var deflect = new TimelinePoint(d.X * 0.5 + side.X * 0.85, d.Z * 0.5 + side.Z * 0.85);
                var rest = Along(glove, deflect, 6.0);
                deadAt = tBase + 6.0 / WildRollSpeedMps;
                segs.Add(throwSeg with
                {
                    T1 = tBounce, To = bounce, ToBase = null, ToRole = null,
                    Hops = new[] { new SegmentHop(0, 1, PlayTimelineAdapterReleaseHeight + PlayTimelineAdapterRise(tBounce - throwSeg.T0) * 0.5, PlayTimelineAdapterReleaseHeight) },
                });
                segs.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Bounce, T0 = tBounce, T1 = tBase, From = bounce, To = glove,
                    ApexHeightM = WildShortHopApexM, Hops = new[] { new SegmentHop(0, 1.25, WildShortHopApexM) },
                    MissedBy = receiver, MissFraction = 1.0, WildThrow = style,
                });
                segs.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = tBase, T1 = deadAt, From = glove, To = rest });
                break;
            }
            case WildThrowStyle.Sail:
            {
                // 受け手の頭上を越え、先に落ちて転がる
                var land = Along(basePoint, d, WildLandBeyondM);
                var tLand = tBase + WildLandBeyondM / speed;
                var rest = Along(basePoint, d, WildLandBeyondM + 6.0);
                deadAt = tLand + 6.0 / WildRollSpeedMps;
                var throwDist = Distance(throwSeg.From, land);
                segs.Add(throwSeg with
                {
                    T1 = tLand, To = land, ToBase = null, ToRole = null,
                    LaunchHeightM = PlayTimelineAdapterReleaseHeight, ApexHeightM = WildSailPassHeightM + 0.3,
                    PassFraction = len / throwDist, PassHeightM = WildSailPassHeightM,
                    MissedBy = receiver, MissFraction = len / throwDist, WildThrow = style,
                });
                segs.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = tLand, T1 = deadAt, From = land, To = rest });
                break;
            }
            default:
            {
                // 塁の脇を抜けて後ろへ。受け手は手を伸ばすが届かない
                var passBy = Along(basePoint, side, WildWideOffsetM);
                var land = Along(passBy, d, WildLandBeyondM);
                var tLand = tBase + WildLandBeyondM / speed;
                var rest = Along(passBy, d, WildLandBeyondM + 6.0);
                deadAt = tLand + 6.0 / WildRollSpeedMps;
                var throwDist = Distance(throwSeg.From, land);
                var passU = Distance(throwSeg.From, passBy) / throwDist;
                segs.Add(throwSeg with
                {
                    T1 = tLand, To = land, ToBase = null, ToRole = null,
                    LaunchHeightM = PlayTimelineAdapterReleaseHeight,
                    ApexHeightM = PlayTimelineAdapterReleaseHeight + PlayTimelineAdapterRise(tBase - throwSeg.T0),
                    PassFraction = passU, PassHeightM = WildWidePassHeightM,
                    MissedBy = receiver, MissFraction = passU, WildThrow = style,
                });
                segs.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = tLand, T1 = deadAt, From = land, To = rest });
                break;
            }
        }

        // 置き換える送球の後に積まれた、その塁から先の球（捕った後の持ち運び・転送）は描かない＝球は抜けている
        var ball = new List<BallSegment>(timeline.Ball.Count + 2);
        for (var i = 0; i < timeline.Ball.Count; i++)
        {
            if (i == index) { ball.AddRange(segs); continue; }
            var s = timeline.Ball[i];
            if (i > index && Distance(s.From, basePoint) < 1.0) continue;
            ball.Add(s);
        }

        var judgements = new List<JudgementEvent>(timeline.Judgements)
        {
            new() { Label = runnerLabel, T = tBase, Kind = JudgementKind.Error, Silent = IsReturnFromTheOutfield(timeline.Ball, index) },
        };

        var moves = new List<FielderMove>(timeline.Moves);

        // 送球した野手は、投げ終わってから次の動き（定位置へ戻る等）に入る。エラーの場面は決着後の動きも絵に残る
        // （拾う動きを見せるため）＝投げる直前に始まる戻りがあると、投げながら横へ滑って見える。
        if (throwSeg.FromRole is { } thrower)
        {
            var freeAt = throwSeg.T0 + ThrowerFollowSeconds;
            for (var i = 0; i < moves.Count; i++)
            {
                var m = moves[i];
                if (m.Role != thrower || m.T1 <= throwSeg.T0 - 0.3 || m.T0 >= freeAt) continue;
                // 送球より前に始まり、投げ始めまでに終わるレッグ（捕りに行く動き）はずらさない。戻し送球の投げ始めは捕球の
                // 0.30秒後で、上の境目が捕球の時刻とちょうど重なり丸めで外れると、捕りに走る動きが送球の後ろへずれる（#2999）。
                if (m.T0 < throwSeg.T0 && m.T1 <= throwSeg.T0) continue;
                var shift = freeAt - m.T0;
                moves[i] = m with { T0 = m.T0 + shift, T1 = m.T1 + shift };
            }
        }

        // カバー（バックアップ）: 外野からの塁への送球には投手が受け手の後ろへ入る（陣形がすでに入れていればその位置）。
        // 抜けた球はその投手が拾う＝送球の後の「マウンドへ戻る」動きは使わない。脚は野手の速さの範囲。
        TimelinePoint? pickupPoint = null;
        double? pickupAt = null;
        // 一塁への送球の後ろは捕手、ほかは投手がカバーに入る。送球したのが投手自身（バントの封殺の送球）なら、
        // 判定の回収役（ThrowRecovery.BackupRole: 二塁＝中堅手・三塁＝左翼手）が入る（issue #2359。投げた本人が
        // 自分の悪送球のカバーへ走って拾う絵にしない）。本塁は回収役も投手＝カバー無し（捕手が追う）。
        var backupRole = baseName == "first" ? FieldPosition.Catcher : FieldPosition.Pitcher;
        if (throwSeg.FromRole == backupRole)
            backupRole = ThrowRecovery.BackupRole(baseName switch { "first" => 1, "second" => 2, "third" => 3, _ => 4 });
        if (backupRole != receiver && backupRole != throwSeg.FromRole)
        {
            var restPoint = segs[^1].To;
            FielderMove? existing = null;
            foreach (var m in moves)
                if (m.Role == backupRole && m.Task == FielderTask.Backup && m.T0 < tBase && Distance(m.To, basePoint) < BackupNearBaseM)
                    existing = m;
            TimelinePoint spot;
            double arriveAt;
            if (existing is not null)
            {
                spot = existing.To;
                arriveAt = existing.T1;
                moves.RemoveAll(m => m.Role == backupRole && m.T0 >= existing.T1 - 1e-9 && !ReferenceEquals(m, existing));
            }
            else
            {
                var from = timeline.FielderStarts is { } starts && starts.TryGetValue(backupRole, out var st) ? st : PitcherStart;
                var free = ContactAt;
                foreach (var m in moves)
                {
                    if (m.Role != backupRole || m.T0 >= tBase || m.T1 <= free) continue;
                    free = m.T1; from = m.To;
                }
                moves.RemoveAll(m => m.Role == backupRole && m.T0 >= tBase);
                spot = Along(basePoint, d, BackupBehindM);
                var t0 = Math.Max(free, ContactAt + BackupReactionSeconds);
                arriveAt = t0 + Distance(from, spot) / BackupRunMps;
                moves.Add(new FielderMove { Role = backupRole, T0 = t0, T1 = arriveAt, To = spot, Task = FielderTask.Backup });
            }
            // 抜けた球はカバーの野手の前へ転がって止まる（カバーの横を抜けて先へ転がる絵にしない）。転がりの終わりだけ差し替える。
            var rollIndex = ball.FindLastIndex(x => ReferenceEquals(x, segs[^1]));
            if (rollIndex >= 0 && segs[^1].Kind == BallSegmentKind.Roll)
            {
                var roll = segs[^1];
                var toward = Distance(roll.From, spot);
                if (toward > 1.0)
                {
                    var stopAt = new TimelinePoint(
                        spot.X + (roll.From.X - spot.X) / toward * 0.6, spot.Z + (roll.From.Z - spot.Z) / toward * 0.6);
                    var newRoll = roll with { To = stopAt, T1 = roll.T0 + Distance(roll.From, stopAt) / WildRollSpeedMps };
                    ball[rollIndex] = newRoll;
                    restPoint = stopAt;
                    deadAt = newRoll.T1;
                }
            }
            var c0 = Math.Max(arriveAt, tBase);
            var c1 = Math.Max(c0 + Distance(spot, restPoint) / BackupRunMps, deadAt);
            moves.Add(new FielderMove { Role = backupRole, T0 = c0, T1 = c1, To = restPoint, Task = FielderTask.Chase });
            pickupPoint = restPoint;
            pickupAt = c1;
            deadAt = Math.Max(deadAt, c1);
        }

        return timeline with
        {
            Ball = ball,
            Moves = moves,
            Judgements = judgements,
            ErrorPickupAt = pickupAt ?? timeline.ErrorPickupAt,
            ErrorPickupPoint = pickupPoint ?? timeline.ErrorPickupPoint,
            ErrorPickupRole = pickupAt is not null ? backupRole : timeline.ErrorPickupRole,
            Duration = Math.Max(timeline.Duration, deadAt + 0.5),
        };
    }
}
