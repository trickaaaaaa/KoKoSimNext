using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;

namespace KokoSim.Engine.Match.Timeline;

/// <summary>
/// 二塁・三塁のタッチプレーで、送球と競った走者に「必ず滑り込む」印（<see cref="RunnerLeg.Slide"/>）を付ける（issue #3612）。表示専用。
///
/// <para>以前は、滑り込むのがアウトと、判定の差が0.15秒未満のセーフだけだった。球がすぐ後に届くセーフでも立って入り、滑るかどうかで
/// 判定の前に結果が分かっていた。盗塁（#3608）と同じく、競ったプレーはセーフでもアウトでも滑り込む。</para>
///
/// <para>封殺の場面は対象にしない（野手はベースを踏むだけで、タッチの芝居を出さない決まり・#417）。判定・得点・乱数には触れない
/// ＝タイムラインの写しの上で、印と受け手の立つ所を変え、セーフの判定を見せるだけ。</para>
/// </summary>
public static class ContestedSlides
{
    /// <summary>球が走者より何秒遅れて届くまでを「競った」とみなすか[s]。これより遅ければ、走者は余裕を持って立って入る。</summary>
    public const double ThrowBehindSeconds = 0.6;
    /// <summary>球が走者より何秒早く届くまでを、その走者との勝負の送球とみなすか[s]（ずっと前の別の送球を拾わない）。</summary>
    private const double ThrowAheadSeconds = 2.0;
    /// <summary>送球の終点・野手の行き先を、そのベースとみなす距離[m]。</summary>
    private const double AtBagM = 0.05;

    public static PlayTimeline Apply(PlayTimeline t)
    {
        List<RunnerLeg>? legs = null;
        List<BallSegment>? ball = null;
        List<FielderMove>? moves = null;
        List<JudgementEvent>? calls = null;
        foreach (var label in t.Runners.Select(r => r.Label).Distinct().ToList())
        {
            var i = LastLegIndex(t, label);
            if (i < 0) continue;
            var leg = t.Runners[i];
            if (leg.Slide || leg.Returning || BagNameOf(leg.To) is not { } bag) continue;
            if (leg.Force || (!leg.OutAtEnd && IsForced(t, label, bag))) continue;
            var k = ThrowIndex(ball ?? t.Ball, leg, bag);
            if (k < 0) continue;
            (legs ??= new List<RunnerLeg>(t.Runners))[i] = leg with { Slide = true };
            StandPastTheBag(t, leg, k, ref ball, ref moves);
            // セーフも、盗塁と同じく文字と塁審の動作で見せる（オーナー決定 2027-01-01。アウトだけだと、滑り込んだあと何も起きない）
            if (!leg.OutAtEnd && !t.Judgements.Any(j => j.Label == label && Math.Abs(j.T - leg.T1) < 1e-6))
                (calls ??= new List<JudgementEvent>(t.Judgements)).Add(new JudgementEvent { Label = label, T = leg.T1, Kind = JudgementKind.Safe, BaseCall = true });
        }
        return legs is null ? t : t with { Runners = legs, Ball = ball ?? t.Ball, Moves = moves ?? t.Moves,
            Judgements = calls?.OrderBy(j => j.T).ToList() ?? t.Judgements };
    }

    /// <summary>受け手と球の終点を、ベースの真ん中から走者の来る側と反対へ外す（真ん中だと、滑り込んだ走者と体が重なる）。</summary>
    private static void StandPastTheBag(PlayTimeline t, RunnerLeg leg, int k, ref List<BallSegment>? ball, ref List<FielderMove>? moves)
    {
        var src = ball ?? t.Ball;
        var role = src[k].ToRole;
        var at = (moves ?? t.Moves).Select((m, i) => (m, i)).Where(x => x.m.Role == role && Distance(x.m.To, leg.To) < AtBagM).Select(x => x.i).ToList();
        if (at.Count == 0 || Distance(src[k].To, leg.To) > AtBagM) return;   // ベースに入っていない受け手は動かさない
        moves ??= new List<FielderMove>(t.Moves);
        var last = moves[at[^1]].T0;
        if (moves.Any(m => m.Role == role && m.T0 > last)) return;   // このあと球を追い直す受け手は、外すと次の走りが長くなる
        var (stand, arrive) = Reachable(t, moves, at[0], leg, src[k].T1);
        for (var n = 0; n < at.Count; n++) moves[at[n]] = moves[at[n]] with { To = stand, T1 = n == 0 ? arrive : moves[at[n]].T1 };
        ball ??= new List<BallSegment>(t.Ball);
        ball[k] = ball[k] with { To = stand };
        // 捕ったあとの続き（持ったまま・次の送球）は、捕った所から始める
        for (var i = k + 1; i < ball.Count; i++)
        {
            if (ball[i].FromRole != role || Distance(ball[i].From, leg.To) > AtBagM) break;
            var stays = Distance(ball[i].To, leg.To) < AtBagM;
            ball[i] = ball[i] with { From = stand, To = stays ? stand : ball[i].To };
            if (!stays) break;
        }
    }

    /// <summary>
    /// 受け手の立つ所と、そこへ着く時刻。外したぶん走る距離が伸びるので、速さを変えずに着く時刻を延ばす（延ばさないと人の脚より速く走る）。
    /// 球が届くまで・次に動き出すまでに着けないときは、着ける所までベースへ寄せる。
    /// </summary>
    private static (TimelinePoint Stand, double Arrive) Reachable(PlayTimeline t, IReadOnlyList<FielderMove> moves, int i, RunnerLeg leg, double ballAt)
    {
        var move = moves[i];
        var before = moves.Where(m => m.Role == move.Role && m.T0 < move.T0).OrderBy(m => m.T0).LastOrDefault();
        var from = before?.To ?? (t.FielderStarts is { } starts && starts.TryGetValue(move.Role, out var p) ? p
            : new TimelinePoint(PlaybackEvaluator.DefaultPositions[move.Role].X, PlaybackEvaluator.DefaultPositions[move.Role].Y));
        var limit = moves.Where(m => m.Role == move.Role && m.T0 > move.T0).Select(m => m.T0).Append(ballAt).Min();   // 同じベースで待ち直す動きの前まで
        var run = Distance(from, move.To);
        var full = TimelineBuilder.PastBag(leg.From, leg.To, TimelineBuilder.StealReceiverPastBagM);
        if (run < AtBagM || move.T1 - move.T0 < 1e-6) return (full, move.T1);
        for (var share = 1.0; share > 0.0; share -= 0.1)
        {
            var stand = TimelineBuilder.PastBag(leg.From, leg.To, TimelineBuilder.StealReceiverPastBagM * share);
            var arrive = move.T0 + (move.T1 - move.T0) * Math.Max(1.0, Distance(from, stand) / run);
            if (arrive <= Math.Max(limit, move.T1) + 1e-9) return (stand, arrive);
        }
        return (leg.To, move.T1);
    }

    private static int LastLegIndex(PlayTimeline t, string label)
    {
        var last = -1;
        for (var i = 0; i < t.Runners.Count; i++)
        {
            var r = t.Runners[i];
            if (r.Label != label || r.WalkBack || Distance(r.From, r.To) < 0.01) continue;
            if (last < 0 || r.T1 > t.Runners[last].T1) last = i;
        }
        return last;
    }

    /// <summary>その走者との勝負になった、そのベースへの送球（悪送球は除く）。無ければ −1。</summary>
    private static int ThrowIndex(IReadOnlyList<BallSegment> ball, RunnerLeg leg, string bag)
    {
        for (var i = ball.Count - 1; i >= 0; i--)
        {
            var b = ball[i];
            if (b.Kind != BallSegmentKind.Throw || b.ToBase != bag || b.ToRole is null || b.MissedBy is not null || b.WildThrow is not null) continue;
            if (b.T1 <= leg.T1 + ThrowBehindSeconds && b.T1 >= leg.T1 - ThrowAheadSeconds) return i;
        }
        return -1;
    }

    /// <summary>後ろから押し出されて進む走者か（＝野手はベースを踏めばアウトにできる）。1つ先の塁へ進み、打者と後ろの塁の走者がみな走っている。</summary>
    private static bool IsForced(PlayTimeline t, string label, string bag)
    {
        if (label == "打" || t.CatchMarginSeconds is > 0) return false;   // 空中で捕られた打球に封殺は無い
        if (!t.Runners.Any(r => r.Label == "打")) return false;
        // 1つ手前の塁から来たか（リードを取った所から走り出すので、塁の近くから始まっていればよい）
        var start = t.Runners.Where(r => r.Label == label).OrderBy(r => r.T0).First().From;
        if (bag == "second") return start.X > 10.0;
        return Math.Abs(start.X) < 10.0 && start.Z > 25.0
            && t.Runners.Any(r => r.Label != label && r.Label != "打" && r.From.X > 10.0);   // 三塁は、一塁にも走者がいたときだけ
    }

    /// <summary>二塁・三塁なら、その名前（<see cref="BallSegment.ToBase"/> と同じ）。ほかは null。</summary>
    private static string? BagNameOf(TimelinePoint p) =>
        Math.Abs(p.X) < 1.0 && p.Z > 30.0 ? "second" : p.X < -15.0 && Math.Abs(p.X + p.Z) < 1.0 ? "third" : null;

    private static double Distance(TimelinePoint a, TimelinePoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
}
