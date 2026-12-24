using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using R = KokoSim.Engine.Match.AtBat.PlateAppearanceResult;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>手で組んだ記録。自校（先攻）の打者5番 対 相手校（77）の投手50番。</summary>
internal static class MetricTestData
{
    public static readonly PlayerKey Batter = new(MatchRecordBook.ManagerKey, 5);
    public static readonly PlayerKey Pitcher = new(77, 50);

    public static GameEventHeader Header(int seq = 1, int week = 14, TournamentKind? kind = TournamentKind.Summer, Tier tier = Tier.B, int year = 1)
        => new()
        {
            Year = year, Week = week, Sequence = seq, Kind = kind, IsOfficial = kind is not null, OpponentId = 77, OpponentTier = tier,
            ManagerIsAway = true, OwnGrades = Enumerable.Range(1, 200).ToDictionary(i => i, _ => 2),   // 部員の全員（学年表は自校の在籍者を全部持つ）
        };

    /// <summary>1球。z＝ゾーン内。打球になった球はストレート（腕側へ30cm・縦40cm）、それ以外はスライダー（逆へ10cm）。</summary>
    public static PitchEvent P(PitchKind kind, bool z, PitchBattingOverride? sign = null, bool pitchout = false,
        bool forcedTake = false, bool forcedSwing = false, PitchType? type = null)
    {
        var t = type ?? (kind == PitchKind.InPlay ? PitchType.Fastball : PitchType.Slider);
        var fb = t == PitchType.Fastball;
        return new PitchEvent(5, 50, Handedness.Right, Handedness.Right, kind, 0, 0, t,
            z ? 0.0 : 0.5, 0.8, 0, 0.8, fb ? 140 : 120, fb ? 0.4 : 0.0, fb ? -0.3 : 0.1, sign, pitchout, forcedTake, forcedSwing);
    }

    public static PlateAppearanceEvent Pa(R? result, params PitchEvent[] pitches) => new()
    {
        Inning = 1, IsTop = true, BatterOrder = 1, BatterId = 5, PitcherId = 50,
        BatterSide = Handedness.Right, PitcherThrows = Handedness.Right, Result = result, Pitches = pitches,
        Outs = result is R.InPlayOut or R.Strikeout ? 1 : 0,
    };

    public static BattedBallEvent Ball(double ev, double la, double bearing, BattedBallClass cls, FieldPosition? by, double? max = 160,
        bool foulFly = false)
        => new(ev, la, bearing, cls, max, 0.8, 0, 0.8, by, 9, 0, 50, 50, 3, foulFly, R.InPlayOut);

    /// <summary>左投手の打席にする（横変化の向きも左投手のものに）。</summary>
    public static PlateAppearanceEvent Left(this PlateAppearanceEvent pa) => pa with
    {
        PitcherThrows = Handedness.Left,
        Pitches = pa.Pitches.Select(p => p with { PitcherThrows = Handedness.Left, HorizontalBreakM = -p.HorizontalBreakM }).ToArray(),
    };

    public static GameEventLog Game(GameEventHeader header, params PlateAppearanceEvent[] pas) => new(header) { PlateAppearances = pas };

    public static AnalyticsEventStore Store(params GameEventLog[] games)
    {
        var s = new AnalyticsEventStore();
        foreach (var g in games) s.Add(g);
        return s;
    }

    /// <summary>相手校（後攻）の投手50番の回転数。ストレート2300・スライダー2100。</summary>
    public static readonly PitchSpinLine[] SampleSpins =
    {
        new(false, 50, PitchType.Fastball, 2300), new(false, 50, PitchType.Slider, 2100),
        new(true, 50, PitchType.Fastball, 1900),   // 先攻側の同じ背番号（別人）は混ざらない
    };

    /// <summary>相手校（後攻）の投手50番の投げ方。ストレートは 1:00（30°）・エクステンション 1.70m・高さ 1.80m・横 0.10m。</summary>
    public static readonly PitcherReleaseLine[] SampleReleases =
    {
        new(false, 50, 30, 1.70, 1.80, 0.10),
        new(true, 50, -60, 2.00, 1.10, 0.65),   // 先攻側の同じ背番号（別人）は混ざらない
    };

    /// <summary>12打席・球19（うちバント1）・打球6（バントとファウルフライを除く）。</summary>
    public static GameEventLog Sample()
    {
        const PitchKind ip = PitchKind.InPlay, ss = PitchKind.SwingingStrike, b = PitchKind.Ball;
        var pas = new[]
        {
            Pa(R.Single, P(PitchKind.CalledStrike, true), P(ip, true)) with
                { BattedBall = Ball(150, 10, -30, BattedBallClass.Liner, FieldPosition.LeftField), BaseSecondBefore = true, Rbi = 1 },
            (Pa(R.Double, P(b, false), P(ip, true)) with { BattedBall = Ball(160, 20, 0, BattedBallClass.Fly, FieldPosition.CenterField) }).Left(),
            Pa(R.Triple, P(ip, false)) with { BattedBall = Ball(120, 5, 30, BattedBallClass.Grounder, FieldPosition.RightField) },
            (Pa(R.HomeRun, P(ss, false), P(ip, true)) with
                { BattedBall = Ball(165, 30, -20, BattedBallClass.Fly, null, 170), BaseThirdBefore = true, Rbi = 2 }).Left(),
            Pa(R.Walk, P(b, false), P(b, false), P(b, false), P(b, false)),
            Pa(R.Walk) with { IntentionalWalk = true },
            Pa(R.HitByPitch, P(PitchKind.HitByPitch, false)),
            Pa(R.Strikeout, P(ss, true), P(PitchKind.Foul, true), P(ss, false)),
            (Pa(R.InPlayOut, P(ip, true)) with
                { BattedBall = Ball(90, 60, 10, BattedBallClass.Fly, FieldPosition.SecondBase), BaseSecondBefore = true }).Left(),
            Pa(R.InPlayOut, P(ip, true)) with
                { BattedBall = Ball(130, 35, 40, BattedBallClass.Fly, FieldPosition.RightField), SacFly = true, BaseThirdBefore = true, Rbi = 1 },
            Pa(R.InPlayOut, P(ip, true, PitchBattingOverride.Bunt)) with { SacBunt = true },
            Pa(R.InPlayOut, P(ip, true)) with { BattedBall = Ball(100, 60, 60, BattedBallClass.Fly, FieldPosition.Catcher, foulFly: true) },
        };
        return Game(Header() with { Spins = SampleSpins, Releases = SampleReleases }, pas) with
        {
            BaseRunning = new[]
            {
                new BaseRunningEvent(0, 1, true, 5, 50, 60, StealTarget.Second, true, false),
                new BaseRunningEvent(1, 1, true, 5, 50, 60, StealTarget.Second, true, false),
                new BaseRunningEvent(2, 1, true, 5, 50, 60, StealTarget.Third, false, false),
            },
            Runs = new[] { new RunsLine(true, 5, 2, 0, 0), new RunsLine(false, 50, 0, 4, 3) },
            Fielding = new[] { new FieldingEvent(0, false, 5, FieldPosition.Shortstop, FieldingErrorKind.Throw) },
        };
    }
}
