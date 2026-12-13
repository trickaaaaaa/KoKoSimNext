using System.Collections.Generic;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Analytics.Events;

/// <summary><see cref="GameResult"/> → <see cref="GameEventLog"/>。乱数を引かない純関数（試合の結果・帯に影響しない）。</summary>
public static class GameEventFactory
{
    /// <summary>
    /// 試合の記録を組み立てる。デバッグ用の試合（場面ジャンプ・強制発動）は空を返す＝成績に混ぜない
    /// （既存の成績集計は経路で除外しているだけなので、入口で弾く）。
    /// </summary>
    public static GameEventLog From(GameResult r, GameEventHeader header)
    {
        if (r.ScenarioId is not null || r.HasForcedOutcomes) return new GameEventLog(header with { Spins = new List<PitchSpinLine>(), Releases = new List<PitcherReleaseLine>() });

        var pas = new List<PlateAppearanceEvent>(r.Log.Count + r.UnresolvedPlateAppearances.Count);
        var fielding = new List<FieldingEvent>();
        var resolvedIndex = new int[r.Log.Count];                        // Log の添字 → pas の添字
        var unresolvedIndex = new Dictionary<(int, bool, int), int>();    // (回, 表, Log の添字) → pas の添字
        var next = 0;
        for (var i = 0; i <= r.Log.Count; i++)
        {
            // 未決着の打席は、その後に決着した打席より前に起きている。
            for (; next < r.UnresolvedPlateAppearances.Count && r.UnresolvedPlateAppearances[next].LogIndex <= i; next++)
            {
                var u = r.UnresolvedPlateAppearances[next];
                unresolvedIndex[(u.Inning, u.IsTop, u.LogIndex)] = pas.Count;
                pas.Add(Unresolved(u));
            }
            if (i == r.Log.Count) break;
            var e = r.Log[i];
            resolvedIndex[i] = pas.Count;
            // 失策の付き方は FinishPlateAppearance と同じ（失策出塁＋外野手のファンブル）。
            if (e.Result == PlateAppearanceResult.ReachedOnError || e.ErrorKind == FieldingErrorKind.Fumble)
                fielding.Add(new FieldingEvent(pas.Count, e.IsTop, e.FieldedBySourceId, e.FieldedBy, e.ErrorKind));
            // 走塁中の悪送球の失策（issue #2327）: 送球者へ悪送球として1つずつ。
            foreach (var t in e.ThrowErrors)
                fielding.Add(new FieldingEvent(pas.Count, e.IsTop, t.SourceId, t.Role, FieldingErrorKind.Throw));
            pas.Add(Resolved(e));
        }

        int PaIndexOf(int inning, bool isTop, int logIndex)
        {
            if (unresolvedIndex.TryGetValue((inning, isTop, logIndex), out var u)) return u;
            return logIndex < r.Log.Count && r.Log[logIndex].Inning == inning && r.Log[logIndex].IsTop == isTop
                ? resolvedIndex[logIndex] : -1;
        }

        var running = new List<BaseRunningEvent>(r.StealLog.Count);
        foreach (var s in r.StealLog)
            running.Add(new BaseRunningEvent(
                PaIndexOf(s.Inning, s.IsTop, s.LogIndex), s.PitchNumber, s.IsTop,
                s.Runner.SourceId, s.Pitcher.SourceId, s.Catcher.SourceId, s.Target, s.Success, s.Pitchout));

        var runnerOuts = new List<RunnerOutRecord>(r.RunnerOutLog.Count);
        foreach (var o in r.RunnerOutLog)
            runnerOuts.Add(new RunnerOutRecord(
                PaIndexOf(o.Inning, o.IsTop, o.LogIndex), o.PitchNumber, o.IsTop, o.Runner.SourceId, o.Pitcher.SourceId, o.Kind));

        return new GameEventLog(header with { Spins = ThrownSpins(header.Spins, pas), Releases = ThrownReleases(header.Releases, pas) })
        {
            PlateAppearances = pas, BaseRunning = running, RunnerOuts = runnerOuts, Fielding = fielding,
            Runs = RunsLines(r),
        };
    }

    private static IReadOnlyList<RunsLine> RunsLines(GameResult r)
    {
        var lines = new List<RunsLine>();
        void Side(bool isAway, IReadOnlyList<BattingLine> batting, IReadOnlyList<PitchingLine> pitching)
        {
            foreach (var b in batting)
                if (b.SourceId is { } id && b.Runs != 0) lines.Add(new RunsLine(isAway, id, b.Runs, 0, 0));
            foreach (var p in pitching)
            {
                if (p.SourceId is not { } id || (p.Runs == 0 && p.EarnedRuns == 0)) continue;
                var i = lines.FindIndex(x => x.IsAway == isAway && x.PlayerId == id);
                if (i < 0) lines.Add(new RunsLine(isAway, id, 0, p.Runs, p.EarnedRuns));
                else lines[i] = lines[i] with { Allowed = lines[i].Allowed + p.Runs, EarnedAllowed = lines[i].EarnedAllowed + p.EarnedRuns };
            }
        }
        Side(true, r.AwayBatting, r.AwayPitching);
        Side(false, r.HomeBatting, r.HomePitching);
        return lines;
    }

    private static PlateAppearanceEvent Resolved(PlayLogEntry e) => new()
    {
        Inning = e.Inning, IsTop = e.IsTop, BatterOrder = e.BatterOrder,
        BatterId = e.BatterSourceId, PitcherId = e.PitcherSourceId,
        BatterSide = e.BatterBats.EffectiveBats(e.PitcherThrows), PitcherThrows = e.PitcherThrows,
        OutsBefore = e.OutsBefore,
        BaseFirstBefore = e.BaseFirstBefore, BaseSecondBefore = e.BaseSecondBefore, BaseThirdBefore = e.BaseThirdBefore,
        BaseFirstAfter = e.BaseFirstAfter, BaseSecondAfter = e.BaseSecondAfter, BaseThirdAfter = e.BaseThirdAfter,
        OffenseRunsBefore = e.OffenseRunsBefore, DefenseRunsBefore = e.DefenseRunsBefore,
        Result = e.Result, RunsScored = e.RunsScored, Rbi = e.Rbi, Outs = e.OutsThisPa,
        SacBunt = e.IsSacBunt, SacFly = e.IsSacFly, IntentionalWalk = e.IntentionalWalk,
        Changes = Changes(e.Changes),
        Pitches = Pitches(e.PitchLog, e.Changes, e.BatterSourceId, e.BatterBats, e.PitcherSourceId, e.PitcherThrows),
        BattedBall = BattedBall(e),
    };

    private static PlateAppearanceEvent Unresolved(UnresolvedPlateAppearance u) => new()
    {
        Inning = u.Inning, IsTop = u.IsTop, BatterOrder = u.BatterOrder,
        BatterId = u.BatterSourceId, PitcherId = u.PitcherSourceId,
        BatterSide = u.BatterBats.EffectiveBats(u.PitcherThrows), PitcherThrows = u.PitcherThrows,
        OutsBefore = u.OutsBefore,
        BaseFirstBefore = u.BaseFirstBefore, BaseSecondBefore = u.BaseSecondBefore, BaseThirdBefore = u.BaseThirdBefore,
        OffenseRunsBefore = u.OffenseRunsBefore, DefenseRunsBefore = u.DefenseRunsBefore,
        Changes = Changes(u.Changes),
        Pitches = Pitches(u.PitchLog, u.Changes, u.BatterSourceId, u.BatterBats, u.PitcherSourceId, u.PitcherThrows),
    };

    private static IReadOnlyList<AtBatChangeEvent> Changes(IReadOnlyList<MidPlateAppearanceChange> changes)
    {
        var list = new List<AtBatChangeEvent>(changes.Count);
        foreach (var c in changes) list.Add(new AtBatChangeEvent(c.PitchNumber, c.IsPitcher, c.Out.SourceId, c.In.SourceId));
        return list;
    }

    /// <summary>1球ずつ写す。打席途中の交代より前の球は、替わる前の投手・打者（と打席側）のものにする。</summary>
    private static IReadOnlyList<PitchEvent> Pitches(
        IReadOnlyList<PitchRecord>? log, IReadOnlyList<MidPlateAppearanceChange> changes,
        int? batterId, Handedness batterBats, int? pitcherId, Handedness pitcherThrows)
    {
        if (log is null) return System.Array.Empty<PitchEvent>();
        var list = new List<PitchEvent>(log.Count);
        for (var i = 0; i < log.Count; i++)
        {
            var (bId, bats, pId, throws) = (batterId, batterBats, pitcherId, pitcherThrows);
            // この球より後の交代のうち、いちばん早いものの「退いた選手」がこの球の本人（後ろから前へ上書き）。
            for (var c = changes.Count - 1; c >= 0; c--)
            {
                if (changes[c].PitchNumber <= i + 1) continue;
                if (changes[c].IsPitcher) (pId, throws) = (changes[c].Out.SourceId, changes[c].OutHand);
                else (bId, bats) = (changes[c].Out.SourceId, changes[c].OutHand);
            }
            var p = log[i];
            list.Add(new PitchEvent(
                bId, pId, bats.EffectiveBats(throws), throws,
                p.Kind, p.BallsAfter, p.StrikesAfter, p.PitchType,
                p.LocationX, p.LocationY, p.AimX, p.AimY, p.VelocityKmh,
                p.VerticalBreakM, p.HorizontalBreakM, p.Sign, p.Pitchout, p.ForcedTake, p.ForcedSwing,
                p.CatcherSourceId, p.EdgeStrikeProbability));
        }
        return list;
    }

    private static BattedBallEvent? BattedBall(PlayLogEntry e)
    {
        if (e.PitchLog is not { Count: > 0 } log) return null;
        var last = log[log.Count - 1];
        if (last.Kind != PitchKind.InPlay || last.BattedBall is not { } ball) return null;
        return new BattedBallEvent(
            ball.ExitVelocityKmh, ball.LaunchAngleDeg, ball.BearingDeg, e.BattedClass,
            ball.MaxExitVelocityKmh, ball.ContactQuality, last.LocationX, last.LocationY,
            e.FieldedBy, e.FieldedBySourceId,
            e.LandingX, e.LandingZ, e.RangeM, e.HangTimeSeconds, e.FoulFly, e.Result,
            e.AverageMarginSeconds, e.AverageResponsible, e.AverageResponsibleSourceId);
    }

    /// <summary>実際に投げた投手の行だけを残す。</summary>
    private static IReadOnlyList<PitcherReleaseLine> ThrownReleases(
        IReadOnlyList<PitcherReleaseLine> releases, IReadOnlyList<PlateAppearanceEvent> pas)
    {
        var thrown = new HashSet<(bool, int)>();
        foreach (var pa in pas)
            foreach (var p in pa.Pitches)
                if (p.PitcherId is { } id) thrown.Add((!pa.IsTop, id));
        var list = new List<PitcherReleaseLine>();
        foreach (var l in releases)
            if (thrown.Contains((l.IsAway, l.PlayerId))) list.Add(l);
        return list;
    }

    /// <summary>実際に投げた（投手, 球種）の行だけを残す。</summary>
    private static IReadOnlyList<PitchSpinLine> ThrownSpins(
        IReadOnlyList<PitchSpinLine> spins, IReadOnlyList<PlateAppearanceEvent> pas)
    {
        var thrown = new HashSet<(bool, int, PitchType)>();
        foreach (var pa in pas)
            foreach (var p in pa.Pitches)
                if (p.PitcherId is { } id) thrown.Add((!pa.IsTop, id, p.Type));
        var list = new List<PitchSpinLine>();
        foreach (var s in spins)
            if (thrown.Contains((s.IsAway, s.PlayerId, s.Type))) list.Add(s);
        return list;
    }
}

/// <summary>投手×球種の回転数（<see cref="PitchSpinModel"/> の計算値）。当日の調子・疲れは含まない地の値。
/// 球速は試合と同じ代表の球速（<see cref="PitchSpinModel.SpinVelocityKmh"/>・issue #2250）。</summary>
public static class PitchSpinLines
{
    /// <summary>そのチームのベンチ入り全員ぶん（野手も登板しうる）。IDの無い選手は入らない。</summary>
    public static IReadOnlyList<PitchSpinLine> Of(
        Team team, bool isAway, PitchingCoefficients pitching, AbilityEffectCoefficients effect)
    {
        var list = new List<PitchSpinLine>();
        var seen = new HashSet<int>();
        foreach (var p in team.BenchEntry)
        {
            if (p.SourceId is not { } id || !seen.Add(id)) continue;
            AddLines(list, p, isAway, id, pitching, effect);
        }
        return list;
    }

    /// <summary>投手1人ぶん（ID を指定）。チーム全員に同じ ID を振る掃引（<c>AbilitySweep</c>）が投手の行だけを載せるのに使う。</summary>
    public static IReadOnlyList<PitchSpinLine> Of(
        Player p, bool isAway, int id, PitchingCoefficients pitching, AbilityEffectCoefficients effect)
    {
        var list = new List<PitchSpinLine>();
        AddLines(list, p, isAway, id, pitching, effect);
        return list;
    }

    private static void AddLines(
        List<PitchSpinLine> list, Player p, bool isAway, int id, PitchingCoefficients pitching, AbilityEffectCoefficients effect)
    {
        var repertoire = effect.Pitcher(p.Pitching).EffectiveRepertoire;
        var fastballPower = 50;   // ストレートを持たない投手の扱いは AtBatSession と同じ
        // 投法も AtBatSession と同じく渡す（横手のスライダーの回転×sidearm_slider_rpm_scale が記録に出ていなかった・issue #1975）
        foreach (var slot in repertoire)
            if (slot.Type == PitchType.Fastball) { fastballPower = slot.Power; break; }
        var spinKmh = PitchSpinModel.SpinVelocityKmh(pitching, p.Pitching);
        foreach (var slot in repertoire)
            list.Add(new PitchSpinLine(isAway, id, slot.Type, PitchSpinModel.ToRpmAndTilt(
                PitchSpinModel.SpinFor(pitching, spinKmh, slot.Type, slot.Sharpness, fastballPower, PitchDelivery.Of(p.Pitching))).Rpm));
    }
}

/// <summary>
/// 投手ごとの投げ方（E3・E6〜E8・issue #1975）。試合で使う物理層の値をそのまま写す（乱数を引かない）。
/// 回転の向きはストレートの回転ベクトル（<see cref="PitchSpinModel.SpinFor"/>＋<see cref="PitchSpinModel.ForThrower"/>）、
/// リリースは <see cref="PitchSpinModel.ReleasePositionFor(PitchingCoefficients, PitcherAttributes, Handedness)"/>、
/// エクステンションは投球板〜本塁（18.44m）−この投手のリリース〜本塁（<see cref="PitchReaction.ReleaseToPlateM"/>）。
/// </summary>
public static class PitcherReleaseLines
{
    /// <summary>そのチームのベンチ入り全員ぶん（野手も登板しうる）。IDの無い選手は入らない。</summary>
    public static IReadOnlyList<PitcherReleaseLine> Of(Team team, bool isAway, PitchingCoefficients pitching, MoundGeometry mound)
    {
        var list = new List<PitcherReleaseLine>();
        var seen = new HashSet<int>();
        foreach (var p in team.BenchEntry)
        {
            if (p.SourceId is not { } id || !seen.Add(id)) continue;
            list.Add(Of(p, isAway, id, pitching, mound));
        }
        return list;
    }

    /// <summary>投手1人の行。ストレートの向きは球威・球速に依らない（回転軸は球種・投法・癖だけで決まる）ので球威は既定で引く。</summary>
    public static PitcherReleaseLine Of(Player p, bool isAway, int id, PitchingCoefficients pitching, MoundGeometry mound)
    {
        var a = p.Pitching;
        var spin = PitchSpinModel.ForThrower(PitchSpinModel.FastballSpin(pitching, PitchSpinModel.SpinVelocityKmh(pitching, a), 50, PitchDelivery.Of(a)), p.Throws);
        var release = PitchSpinModel.ReleasePositionFor(pitching, a, p.Throws);
        var armSide = p.Throws == Handedness.Left ? release.X : -release.X;
        var extension = FieldGeometry.MoundM - PitchReaction.ReleaseToPlateM(a, mound.ReleaseToPlateDistanceM);
        return new PitcherReleaseLine(isAway, id, Metrics.SpinClock.FromSpin(spin), extension, release.Y, armSide);
    }
}
