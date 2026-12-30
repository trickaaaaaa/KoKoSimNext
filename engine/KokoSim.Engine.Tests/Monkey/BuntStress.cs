using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Tests.Monkey;

/// <summary>
/// バントばかりさせる采配。塁・アウト・カウントを選ばず毎球サインを出す（走者を溜めるために、たまに打たせる）。
/// 監督が出せるサインはすべて出す＝2アウトや2ストライクからのバントも含む。
/// </summary>
internal sealed class BuntMadBrain : ITacticsBrain, IPitchTacticsBrain
{
    public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => OffensiveSign.Swing;
    public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng) => new()
    {
        Infield = (DefenseDepth)rng.NextInt(0, Enum.GetValues<DefenseDepth>().Length), BuntShift = rng.NextDouble() < 0.4,
    };
    public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
    public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
    public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
    public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
    public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
    public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng) => null;

    public PitchTacticsDirective? CallPitchAction(in PitchTacticsSituation s, IRandomSource rng)
    {
        var b = s.Base; double r = rng.NextDouble(); PitchBattingOverride act;
        int on = (b.OnFirst is null ? 0 : 1) + (b.OnSecond is null ? 0 : 1) + (b.OnThird is null ? 0 : 1);
        if (r < (on >= 2 ? 0.12 : 0.40)) act = PitchBattingOverride.ForceSwing;
        else if (b.OnThird is not null && s.PitchNumber == 0 && r < 0.45) act = PitchBattingOverride.Squeeze;
        else act = r < 0.75 ? PitchBattingOverride.Bunt : PitchBattingOverride.SafetyBunt;
        StartType? steal = null; var target = StealTarget.Second;
        if (rng.NextDouble() < 0.06)
        {
            if (b.OnFirst is not null && b.OnSecond is null) steal = StartType.Normal;
            else if (b.OnSecond is not null && b.OnThird is null) { steal = StartType.Normal; target = StealTarget.Third; }
        }
        return new PitchTacticsDirective(Batting: act, StealAttempt: steal, StealTarget: target);
    }
}

/// <summary>バントの打席1つを、ルール・記録・守備の動きの3つの面から調べる。破れたら「名前: 中身」を返す。</summary>
internal static class BuntChecks
{
    private const double Side = 27.432 * 0.70710678;
    private static readonly (double X, double Y)[] Bases = { (0, 0), (Side, Side), (0, 2 * Side), (-Side, Side), (0, 0) };

    public static bool IsBunt(PlayLogEntry e) => e.PitchLog is { Count: > 0 } l && l[^1].Sign is PitchBattingOverride.Bunt or PitchBattingOverride.SafetyBunt or PitchBattingOverride.Squeeze;
    private static double Dist(PlaybackVec a, PlaybackVec b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static int BaseOf(PlaybackVec p, double tol) { for (var i = 1; i <= 4; i++) if (Math.Sqrt((p.X - Bases[i].X) * (p.X - Bases[i].X) + (p.Y - Bases[i].Y) * (p.Y - Bases[i].Y)) < tol) return i; return 0; }
    private static string F(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

    public static string Where(PlayLogEntry e) => $"{e.OutsBefore}死 走者{(e.BaseFirstBefore ? "1" : "-")}{(e.BaseSecondBefore ? "2" : "-")}{(e.BaseThirdBefore ? "3" : "-")} {e.PitchLog![^1].Sign} {e.PitchLog[^1].StrikesBefore}ストライク → {e.Result} [{e.Timeline?.Result ?? "-"}] 走者{(e.BaseFirstAfter ? "1" : "-")}{(e.BaseSecondAfter ? "2" : "-")}{(e.BaseThirdAfter ? "3" : "-")} 得点{e.RunsScored} アウト+{e.OutsThisPa}{(e.IsSacBunt ? " 犠打" : "")}";

    public static IEnumerable<string> Rules(PlayLogEntry e, bool last)
    {
        int B(bool x) => x ? 1 : 0; var pre = B(e.BaseFirstBefore) + B(e.BaseSecondBefore) + B(e.BaseThirdBefore); var post = B(e.BaseFirstAfter) + B(e.BaseSecondAfter) + B(e.BaseThirdAfter);
        if (!last && pre + 1 != post + e.RunsScored + e.OutsThisPa) yield return "R1 走者の数が合わない";
        if (e.OutsBefore + e.OutsThisPa > 3) yield return "R2 4アウト";
        if (e.IsSacBunt && e.OutsBefore == 2) yield return "R3 2アウトから犠打";
        if (e.IsSacBunt && !(e.BaseFirstBefore || e.BaseSecondBefore || e.BaseThirdBefore)) yield return "R4 走者なしで犠打";
        if (e.IsSacBunt && e.Result.IsHit()) yield return "R5 犠打なのに安打";
        var p = e.PitchLog![^1];
        if (p.Kind == PitchKind.Foul && e.Result != PlateAppearanceResult.Strikeout) yield return "R6 ファウルで打席が終わったのに三振でない";
        if (e.OutsBefore + e.OutsThisPa >= 3 && e.RunsScored > 0 && p.Sign != PitchBattingOverride.Squeeze) yield return "R7 3アウト目の打席で得点";
        if (e.Rbi > e.RunsScored) yield return "R8 打点が得点より多い";
        if (p.Kind == PitchKind.InPlay && e.Timeline is null) yield return "R9 前に飛んだのに動きのデータが無い";
        if (e.PitchLog.Take(e.PitchLog.Count - 1).Any(x => x.Kind == PitchKind.InPlay)) yield return "R10 前に飛んだ球の後も打席が続いた";
        if (e.PitchLog.Any(x => x.StrikesBefore == 2 && x.Kind == PitchKind.Foul && x.Sign is PitchBattingOverride.Bunt or PitchBattingOverride.SafetyBunt && x != e.PitchLog[^1])) yield return "R11 スリーバント失敗のあとも打席が続いた";
    }

    public static IEnumerable<string> Moves(PlayLogEntry e)
    {
        if (e.Timeline is not { } tl || e.PitchLog![^1].Kind != PitchKind.InPlay) yield break;
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        // 球
        PlaybackBallSegment? prev = null; var k = 0;
        foreach (var s in tl.Ball)
        {
            if (double.IsNaN(s.From.X + s.From.Z + s.To.X + s.To.Z + s.T0 + s.T1)) yield return "B1 球の動きに数でない値";
            if (s.T1 < s.T0 - 1e-6) yield return "B2 球の時間が逆";
            double d = Math.Sqrt(Math.Pow(s.From.X - s.To.X, 2) + Math.Pow(s.From.Z - s.To.Z, 2)), dt = s.T1 - s.T0;
            if (s.Kind == BallSegmentKind.Throw)
            {
                if (dt > 1e-3 && d / dt > 46) yield return $"B3 送球が速すぎる {F(d / dt)}m/s";
                if (dt > 1e-3 && d > 6 && d / dt < 12) yield return $"B4 送球が遅すぎる {F(d)}mを{F(dt)}秒";
                if (s.FromRole is { } a && s.ToRole == a) yield return $"B5 自分へ送球 {a}";
                if (d < 0.8) yield return $"B6 送球の距離がほぼ0 {F(d)}m {s.FromRole}→{s.ToRole}";
                if (s.FromRole is { } from) { var at = PlaybackEvaluator.FielderAt(play, from, s.T0).Pos; var g = Math.Sqrt(Math.Pow(at.X - s.From.X, 2) + Math.Pow(at.Y - s.From.Z, 2)); if (g > 1.3) yield return $"B7 投げる野手が球から離れている {from} {F(g)}m"; }
                if (s.ToRole is { } to && s.WildThrow is null) { var at = PlaybackEvaluator.FielderAt(play, to, s.T1).Pos; var g = Math.Sqrt(Math.Pow(at.X - s.To.X, 2) + Math.Pow(at.Y - s.To.Z, 2)); if (g > 1.3) yield return $"B8 受ける野手が球の着く所にいない {to}({s.ToBase}) {F(g)}m"; }
            }
            if (k > 0)
            {
                var q = tl.Ball[k - 1]; var gap = Math.Sqrt(Math.Pow(q.To.X - s.From.X, 2) + Math.Pow(q.To.Z - s.From.Z, 2));
                if (s.T0 < q.T1 - 1e-3) yield return $"B9 球の区間が重なる {F(q.T1 - s.T0)}秒"; else if (gap > 1.0) { double hold = s.T0 - q.T1; if (hold < 1e-3 || gap / hold > 9.5) yield return $"B10 球が跳ぶ {F(gap)}m（{F(hold)}秒の間に）"; }
            }
            prev = null; k++;
        }
        // 野手
        const double cap = 9.8;
        foreach (var role in PlaybackEvaluator.DefaultPositions.Keys)
        {
            if (!play.Moves.TryGetValue(role, out var segs)) continue; double worst = 0, at = 0;
            foreach (var m in segs) for (var t = m.T0; t < m.T1; t += 1.0 / 60) { var v = Dist(PlaybackEvaluator.FielderAt(play, role, t).Pos, PlaybackEvaluator.FielderAt(play, role, t + 1.0 / 60).Pos) * 60; if (v > worst) { worst = v; at = t; } }
            if (worst > cap) yield return $"F1 野手が速すぎる {role} {F(worst)}m/s（{F(at)}秒）";
        }
        // 走者
        var ends = new List<int>(); var outs = 0;
        foreach (var g in tl.Runners.GroupBy(r => r.Label))
        {
            var legs = g.OrderBy(r => r.T0).ToList(); var from = legs[0].From; var start = g.Key == "打" ? 0 : BaseOf(new PlaybackVec(from.X, from.Z), 7.5);
            for (var i = 0; i < legs.Count; i++)
            {
                var l = legs[i]; double d = Math.Sqrt(Math.Pow(l.From.X - l.To.X, 2) + Math.Pow(l.From.Z - l.To.Z, 2)), dt = l.T1 - l.T0;
                if (dt < -1e-6) yield return $"N1 走者の時間が逆 {g.Key}"; if (d > 1 && !l.WalkBack && d / Math.Max(dt, 1e-3) > 10.2) yield return $"N2 走者が速すぎる {g.Key} {F(d / Math.Max(dt, 1e-3))}m/s";
                if (i > 0) { var q = legs[i - 1]; if (l.T0 < q.T1 - 1e-3) yield return $"N3 走者の区間が重なる {g.Key} {F(q.T1 - l.T0)}秒"; if (Math.Sqrt(Math.Pow(q.To.X - l.From.X, 2) + Math.Pow(q.To.Z - l.From.Z, 2)) > 0.6) yield return $"N4 走者が跳ぶ {g.Key}"; if (q.OutAtEnd && !l.WalkBack) yield return $"N5 アウトの後も走る {g.Key}"; }
            }
            if (legs.Any(l => l.OutAtEnd)) outs++; else { var z = legs[^1].To; if (g.Key == "打" && Math.Abs(z.X) + Math.Abs(z.Z) < 9) continue; ends.Add(BaseOf(new PlaybackVec(z.X, z.Z), 6.0)); }   // 小フライの打者は本塁のそばで止まる
            _ = start;
        }
        var want = new List<int>(); if (e.BaseFirstAfter) want.Add(1); if (e.BaseSecondAfter) want.Add(2); if (e.BaseThirdAfter) want.Add(3);
        var over = e.OutsBefore + e.OutsThisPa >= 3;
        foreach (var b in want) if (!ends.Contains(b)) yield return $"N6 残った走者が塁にいない {b}塁（いるのは {string.Join(",", ends)}）";
        if (!over && ends.Count(b => b is >= 1 and <= 3) != want.Count) yield return $"N7 塁にいる走者の数が違う 絵{string.Join(",", ends)} 記録{string.Join(",", want)}";
        if (!over && ends.Count(b => b == 4) != e.RunsScored) yield return $"N8 本塁へ還った走者の数が違う 絵{ends.Count(b => b == 4)} 得点{e.RunsScored}";
        // 判定
        var called = tl.Judgements.Count(j => j.Kind == JudgementKind.Out);
        if (called != e.OutsThisPa) yield return $"J1 アウトの宣告の数が違う 宣告{called} 記録{e.OutsThisPa}（走者のアウト{outs}）";
        foreach (var j in tl.Judgements) if (j.T > tl.Duration + 1e-3) yield return $"J2 終わった後に判定 {j.Kind} {F(j.T)}>{F(tl.Duration)}";
        // 封殺・一塁の勝負の前後関係
        foreach (var l in tl.Runners.Where(r => r.T1 > r.T0))
        {
            var b = BaseOf(new PlaybackVec(l.To.X, l.To.Z), 1.6); if (b == 0) continue; var name = b switch { 1 => "first", 2 => "second", 3 => "third", _ => "home" };
            var ball = tl.Ball.Where(s => s.Kind == BallSegmentKind.Throw && s.ToBase == name && s.WildThrow is null).ToList(); if (ball.Count == 0) continue; var arrive = ball.Min(s => s.T1);
            if (l.OutAtEnd && arrive > l.T1 + 0.05 && l.Force) yield return $"S1 アウトなのに球が後 {l.Label} {name} 球{F(arrive)} 走者{F(l.T1)}";
        }
        if (tl.ResolvedAt > tl.Duration + 1e-3) yield return $"D1 決着が終わりより後 {F(tl.ResolvedAt)}>{F(tl.Duration)}";
        var lastEvent = Math.Max(tl.ResolvedAt, Math.Max(tl.Ball.Count > 0 ? tl.Ball.Max(b => b.T1) : 0, tl.Runners.Count > 0 ? tl.Runners.Max(r => r.T1) : 0)); if (tl.Duration - lastEvent > 4.0) yield return $"D2 何も起きない時間が長い {F(tl.Duration - lastEvent)}秒";
        foreach (var v in Generic(play)) yield return v;
        // 文字
        if (e.Result.IsHit() && !tl.Result.Contains("安打") && !tl.Result.Contains("セーフ")) yield return $"T1 安打なのに文字が「{tl.Result}」";
        if (e.PitchLog[^1].Sign == PitchBattingOverride.Squeeze && e.RunsScored > 0 && !tl.Result.Contains("スクイズ")) yield return $"T5 スクイズで得点したのに文字が「{tl.Result}」";
        if (e.IsSacBunt && !(tl.Result.Contains("犠打") || tl.Result.Contains("スクイズ") || tl.Result.Contains("野選") || tl.Result.Contains("セーフ"))) yield return $"T2 犠打なのに文字が「{tl.Result}」";
        if (!e.IsSacBunt && tl.Result.Contains("犠打")) yield return $"T3 犠打でないのに文字が「{tl.Result}」";
        if (e.Result == PlateAppearanceResult.ReachedOnError != tl.Result.Contains("失策")) yield return $"T4 失策の文字が合わない {e.Result}「{tl.Result}」";
    }

    /// <summary>どのプレーにも使える見方: 1/60 秒ごとに球・野手・走者の位置を読み、人や球として無理な動きを拾う。</summary>
    public static IEnumerable<string> Generic(PlaybackPlay play)
    {
        const double dt = 1.0 / 60; PlaybackVec? ball = null; double ballWorst = 0, ballAt = 0;
        for (var t = 0.0; t <= play.Dur; t += dt)
        {
            var b = PlaybackEvaluator.BallAt(play, t); if (b is not { } q) { ball = null; continue; } var pos = new PlaybackVec(q.X, q.Y); if (double.IsNaN(q.X + q.Y)) { yield return "G0 球の位置が数でない"; break; }
            if (ball is { } o) { var v = Dist(o, pos) / dt; if (v > ballWorst) { ballWorst = v; ballAt = t; } } ball = pos;
        }
        if (ballWorst > 60) yield return $"G1 球が跳ぶ {F(ballWorst * dt)}m（{F(ballAt)}秒）";
        foreach (var role in PlaybackEvaluator.DefaultPositions.Keys)
        {
            double worst = 0, at = 0; var last = PlaybackEvaluator.FielderAt(play, role, 0).Pos; for (var t = dt; t <= play.Dur; t += dt) { var now = PlaybackEvaluator.FielderAt(play, role, t).Pos; var v = Dist(last, now) / dt; if (v > worst) { worst = v; at = t; } last = now; }
            if (worst > 11) yield return $"G2 野手が跳ぶ {role} {F(worst)}m/s（{F(at)}秒）";
        }
        foreach (var r in play.Runners)
        {
            double worst = 0, at = 0; var last = PlaybackEvaluator.RunnerAt(r, 0, false); for (var t = dt; t <= play.Dur; t += dt) { var now = PlaybackEvaluator.RunnerAt(r, t, false); if (last is { } a && now is { } b) { var v = Dist(a, b) / dt; if (v > worst) { worst = v; at = t; } } last = now; }
            if (worst > 13) yield return $"G3 走者が跳ぶ {r.Label} {F(worst)}m/s（{F(at)}秒）";
        }
        // 同じ場所に2人の野手が重なって止まる
        var end = play.Dur - 0.05; var spots = PlaybackEvaluator.DefaultPositions.Keys.Select(k => (k, P: PlaybackEvaluator.FielderAt(play, k, end).Pos)).ToList();
        for (var i = 0; i < spots.Count; i++) for (var j = i + 1; j < spots.Count; j++) if (Dist(spots[i].P, spots[j].P) < 0.45) yield return $"G4 野手が重なる {spots[i].k}と{spots[j].k} {F(Dist(spots[i].P, spots[j].P))}m";
        foreach (var j in play.Judgements) if (j.T > play.Dur + 1e-3) yield return $"G5 終わった後に判定 {j.Kind}";
    }
}
