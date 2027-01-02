using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Timeline;

public static partial class TimelineBuilder
{
    /// <summary>ファウルの再生に載せる走者（塁と、投球と同時に走っていた分）。</summary>
    private readonly record struct FoulRunners(
        bool First, bool Second, bool Third, PitchStartRunners FullCount, RunnersOnBase? Who, BaserunningCoefficients? Baserunning)
    {
        /// <summary>塁に立ったままの走者と、走り出してから戻る走者のレッグ。</summary>
        public List<RunnerLeg> Legs(FieldGeometry field, double foulKnownAt, double duration)
        {
            var legs = new List<RunnerLeg>();
            for (var b = 1; b <= 3; b++)
            {
                if (!(b switch { 1 => First, 2 => Second, _ => Third })) continue;
                var label = b switch { 1 => "走一", 2 => "走二", _ => "走三" };
                if (FullCount.From(b))
                {
                    var on = Who is { } o ? b switch { 1 => o.First, 2 => o.Second, _ => o.Third } : null;
                    AppendFoulReturnLegs(legs, on ?? new Player(), b, label, FullCount, field, Baserunning ?? new BaserunningCoefficients(), foulKnownAt, duration);
                    continue;
                }
                var pt = BasePoint(field, BaseName(b));
                legs.Add(new RunnerLeg { Label = label, T0 = 0, T1 = duration, From = pt, To = pt, OutAtEnd = false });
            }
            return legs;
        }
    }

    /// <summary>ファウルと分かってから、走者が足を止めるまで[s]。</summary>
    private const double FoulStopSeconds = 0.35;

    /// <summary>
    /// 投球と同時に走っていた走者が、ファウルで元の塁へ戻るレッグ（issue #3567・表示専用）。走り出しは打球のときと同じ時計。
    /// ファウルと分かった少し後（次の塁まで行っていればそこ）で止まり、歩いて戻る。塁の占有は動かない。
    /// </summary>
    private static void AppendFoulReturnLegs(List<RunnerLeg> legs, Player runner, int fromBase, string label, in PitchStartRunners fullCount,
        FieldGeometry field, BaserunningCoefficients c, double foulKnownAt, double duration)
    {
        var ctx = HomePlayResolver.RunnerContextOf(runner, c);
        var lead = Math.Max(0.0, ctx.LeadDistanceM);
        var v = runner.ToFielder(c.AbilityEffect).SprintSpeedMps * ctx.TopSpeedFactor;
        var t0 = Math.Max(0.0, ContactAt + ctx.StartDelaySeconds + FullCountStart.DelayFor(fullCount, fromBase, runner, field, c));
        var stopAt = Math.Min(Math.Min(foulKnownAt + FoulStopSeconds, t0 + (field.BaseDistanceM - lead) / v), duration);
        var leadPt = LeadPoint(field, fromBase, lead);   // リードは投げる前に取り終えている
        if (t0 > 0.0) legs.Add(new RunnerLeg { Label = label, T0 = 0, T1 = Math.Min(t0, duration), From = leadPt, To = leadPt, Runner = runner });
        if (stopAt <= t0) return;
        var stop = LeadPoint(field, fromBase, lead + (stopAt - t0) * v);
        legs.Add(new RunnerLeg { Label = label, T0 = t0, T1 = stopAt, From = leadPt, To = stop, Runner = runner });
        if (duration <= stopAt) return;
        var back = lead + (stopAt - t0) * v - (duration - stopAt) * RoundFirstWalkBackMps;
        legs.Add(new RunnerLeg { Label = label, T0 = stopAt, T1 = duration, From = stop, To = LeadPoint(field, fromBase, Math.Max(0.0, back)), WalkBack = true, Runner = runner });
    }
}
