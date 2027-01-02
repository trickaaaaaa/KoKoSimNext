using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Timeline;

public static partial class TimelineBuilder
{
    /// <summary>送球を受けた・投げた後、定位置へ戻り始めるまでの間（秒）。</summary>
    private const double ReturnLegAfterThrowSeconds = 0.3;

    /// <summary>送球の端点が定位置からこれ以上離れていたら「定位置の外で受ける・投げる」と数える（m）。</summary>
    private const double AwayFromHomeMeters = 3.0;

    /// <summary>
    /// 決着後の「定位置へ戻る」レッグを、その野手が受ける・投げる最後の送球の後まで遅らせる（issue #2572・表示専用）。
    /// 戻りレッグは決着時刻＋0.3秒で積むため、そのあとに積まれる返球（失策・外野安打の外野手→二塁など）を見ていない。
    /// 送球を全部積み終えた後に1回通し、受け手が球の届く前に定位置へ歩き去る絵を避ける。
    /// 戻りレッグ＝決着後に始まり、行き先が自分の初期位置の Backup/Cutoff/Chase。送球が無い野手・
    /// 既に送球より後に戻るプレーは何も変わらない。判定・乱数は触らない。
    /// </summary>
    public static PlayTimeline DelayReturnLegsPastThrows(PlayTimeline timeline)
    {
        if (timeline.FielderStarts is not { } starts) return timeline;
        // 3D 側が決着後のレッグを剥がさないのはエラーのプレーだけ（Playback.ReturnWalks）。
        // 失策の付かないプレーの絵は変えない
        var hasError = false;
        foreach (var j in timeline.Judgements)
            if (j.Kind == JudgementKind.Error) { hasError = true; break; }
        if (!hasError) return timeline;

        List<FielderMove>? moves = null;
        var tail = timeline.Duration;
        for (var i = 0; i < timeline.Moves.Count; i++)
        {
            var m = timeline.Moves[i];
            if (m.T0 < timeline.ResolvedAt) continue;
            if (m.Task is not (FielderTask.Backup or FielderTask.Cutoff or FielderTask.Chase)) continue;
            if (!starts.TryGetValue(m.Role, out var home) || Distance(m.To, home) >= 0.5) continue;

            // この野手が定位置から離れた所で受ける・投げる送球だけを数える。
            // 定位置そのもの（投手のマウンドへの返球など）なら、戻っていても球は届く＝遅らせない
            var lastThrow = double.MinValue;
            foreach (var b in timeline.Ball)
            {
                if (b.Kind != BallSegmentKind.Throw) continue;
                var receives = b.ToRole == m.Role && Distance(b.To, home) >= AwayFromHomeMeters;
                var throws = b.FromRole == m.Role && Distance(b.From, home) >= AwayFromHomeMeters;
                if (!receives && !throws) continue;
                if (b.T1 > lastThrow) lastThrow = b.T1;
            }
            if (lastThrow == double.MinValue) continue;
            var shift = lastThrow + ReturnLegAfterThrowSeconds - m.T0;
            if (shift <= 0) continue;

            // 戻りレッグだけをずらす。後ろに同じ野手の別の動き（塁へ入る等）があって重なるなら、
            // それを送ると球に間に合わなくなるので、遅らせない
            var newT1 = m.T1 + shift;
            var blocked = false;
            foreach (var o in timeline.Moves)
                if (!ReferenceEquals(o, m) && o.Role == m.Role && o.T0 >= m.T0 && o.T0 < newT1) { blocked = true; break; }
            if (blocked) continue;

            moves ??= new List<FielderMove>(timeline.Moves);
            moves[i] = m with { T0 = m.T0 + shift, T1 = newT1 };
            if (newT1 + 0.5 > tail) tail = newT1 + 0.5;
        }
        return moves is null ? timeline : timeline with { Moves = moves, Duration = tail };
    }

    /// <summary>送球が着くとき、受ける野手がこれより塁から離れていたら間に合っていないとみなす（m）。</summary>
    private const double ReceiverLateMeters = 3.0;

    /// <summary>
    /// 失策のプレーで、送球が塁へ着くのに受ける野手がまだ塁から離れている（打球の後ろへ回り込んでいた）なら、回り込みを途中で
    /// やめて塁へ戻らせる（issue #3677 の検査で見つかった・表示専用）。引き返すのは、球が着く少し前に塁へ入れる最後の時点。
    /// <see cref="DelayReturnLegsPastThrows"/> の後に1回通す。間に合っている送球は変えない。失策の付かないプレーは、外野手からの送球だけを見る
    /// （打球を追って深くまで走った二遊間が、二塁に入るのに間に合わない・issue #3707）。守備ビューは定位置へ戻る動きを剥がすので、それを除いて測る。
    /// </summary>
    public static PlayTimeline BringReceiversBackInTime(PlayTimeline timeline)
    {
        if (timeline.FielderStarts is not { } starts) return timeline;
        var hasError = false;
        foreach (var j in timeline.Judgements)
            if (j.Kind == JudgementKind.Error) { hasError = true; break; }
        foreach (var b in timeline.Ball)
        {
            if (b.Kind != BallSegmentKind.Throw || b.ToBase is null || b.ToRole is not { } role || role == b.FromRole) continue;
            if (hasError) { timeline = WithReceiverBackInTime(timeline, role, b.To, b.T1); continue; }
            if (b.FromRole is not { } from || !IsOutfield(from) || !starts.TryGetValue(role, out var home)) continue;
            if (role == timeline.MixupBy || role == timeline.MixupWith) continue;   // お見合いをした本人は、落ちるまで球のそばに居る
            var staying = new List<FielderMove>();
            foreach (var m in timeline.Moves)
                if (m.Role != role || m.T0 < timeline.ResolvedAt || Distance(m.To, home) >= 0.5) staying.Add(m);
            var shown = timeline with { Moves = staying };
            var fixedUp = WithReceiverBackInTime(shown, role, b.To, b.T1);
            if (!ReferenceEquals(fixedUp, shown)) timeline = fixedUp;
        }
        return timeline;
    }

    private static PlayTimeline WithReceiverBackInTime(PlayTimeline timeline, FieldPosition role, TimelinePoint bag, double ballArrive)
    {
        if (Distance(FielderPositionAt(timeline, role, ballArrive), bag) <= ReceiverLateMeters) return timeline;
        var speed = 0.8 * Math.Max(4.0, new Players.FielderAttributes().SprintSpeedMps);   // 向きを変えて走り直すぶん、全力より遅く見る
        var inAt = ballArrive - 0.1;
        for (var turn = inAt; turn > ContactAt + 0.5; turn -= 0.05)
        {
            var at = FielderPositionAt(timeline, role, turn);
            if (Distance(at, bag) > speed * (inAt - turn)) continue;
            // 引き返す時点で走っている動きだけを途中で切る（その前に始まって、もう次の動きに替わっているものは触らない）。
            FielderMove? running = null;
            foreach (var m in timeline.Moves)
                if (m.Role == role && m.T0 < turn && (running is null || m.T0 > running.T0)) running = m;
            var moves = new List<FielderMove>();
            foreach (var m in timeline.Moves)
            {
                if (m.Role == role && m.T0 >= turn && m.T0 < ballArrive) continue;
                moves.Add(ReferenceEquals(m, running) && m.T1 > turn ? m with { T1 = turn, To = at } : m);
            }
            moves.Add(new FielderMove { Role = role, T0 = turn, T1 = inAt, To = bag, Task = FielderTask.CoverBase });
            return timeline with { Moves = moves };
        }
        return timeline;
    }

    /// <summary>味方がもうベースに居るとき、カバーの野手が止まる所（ベースからの距離・m）。</summary>
    private const double CoverStandOffMeters = 2.0;

    /// <summary>ベースからこれ以内に味方が居たら「もう居る」とみなす（m）。</summary>
    private const double BagTakenMeters = 1.2;

    /// <summary>
    /// 味方がもうベースに居て、その塁へ球が来ないなら、カバーの野手を少し手前で止める（issue #3706・表示専用）。以前は必ずベースの真上まで来るので、
    /// ベースのすぐ上で打球を処理した野手と体が重なって立っていた。送球を全部積み終えた後に1回通す。乱数不使用。
    /// </summary>
    public static PlayTimeline KeepCoverOffTakenBag(PlayTimeline timeline, FieldGeometry field)
    {
        List<FielderMove>? moves = null;
        for (var i = 0; i < timeline.Moves.Count; i++)
        {
            var m = timeline.Moves[i];
            if (m.Task != FielderTask.CoverBase) continue;
            TimelinePoint? bag = null;
            foreach (var name in BagNames)
                if (Distance(BasePoint(field, name), m.To) < 1.0) { bag = BasePoint(field, name); break; }
            if (bag is not { } b) continue;
            var (comes, receiver) = BallTo(timeline, b);
            if (comes && (receiver is null || receiver == m.Role)) continue;   // 球を受ける野手はベースに居る
            if (!TakenByMate(timeline, m, b, receiver)) continue;
            var from = FielderPositionAt(timeline, m.Role, m.T0); var d = Distance(from, b);
            var near = d > CoverStandOffMeters + 0.5 ? CoverStandOffMeters / d : 1.0;   // もともと近くに居たなら、その場に居る
            var to = new TimelinePoint(b.X + (from.X - b.X) * near, b.Z + (from.Z - b.Z) * near);
            (moves ??= new List<FielderMove>(timeline.Moves))[i] = m with { To = to, T1 = m.T0 + Math.Max(0.1, (m.T1 - m.T0) * Math.Min(1.0, Distance(from, to) / Math.Max(0.1, Distance(from, m.To)))) };   // 速さは変えない
        }
        return moves is null ? timeline : timeline with { Moves = moves };
    }

    private static readonly string[] BagNames = { "first", "second", "third" };

    /// <summary>その塁へ送球が来る・球を持った野手が運ぶか。来るなら、受ける（運ぶ）野手。</summary>
    private static (bool Comes, FieldPosition? Receiver) BallTo(PlayTimeline timeline, TimelinePoint bag)
    {
        var comes = false; FieldPosition? receiver = null;
        foreach (var b in timeline.Ball)
            if (b.Kind is BallSegmentKind.Throw or BallSegmentKind.Carry && Distance(b.To, bag) < 2.0) { comes = true; receiver ??= b.ToRole; }
        return (comes, receiver);
    }

    /// <summary>
    /// カバーが着く時刻からしばらくの間に、ほかの野手がその塁に居るか。同じ塁のカバーに2人とも入るときは、球を受けるほう（球が来ないなら
    /// 先に着くほう）だけを「居る」と数える＝2人とも手前で止まることはない。
    /// </summary>
    private static bool TakenByMate(PlayTimeline timeline, FielderMove cover, TimelinePoint bag, FieldPosition? receiver)
    {
        foreach (var mate in timeline.Moves)
        {
            if (mate.Role == cover.Role) continue;
            if (mate.Task == FielderTask.CoverBase && Distance(mate.To, bag) < 1.0 && mate.Role != receiver
                && (receiver is not null || mate.T1 > cover.T1 || mate.T1 == cover.T1 && mate.Role > cover.Role)) continue;
            for (var t = cover.T1; t <= cover.T1 + 1.5; t += 0.25)
                if (Distance(FielderPositionAt(timeline, mate.Role, t), bag) < BagTakenMeters) return true;
        }
        return false;
    }
}
