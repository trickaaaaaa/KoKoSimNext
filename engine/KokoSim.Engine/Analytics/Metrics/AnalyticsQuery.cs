using System;
using System.Collections.Generic;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Splits;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Analytics.Metrics;

public enum AnalyticsScopeKind { Career, Official, Tournament }

/// <summary>範囲（通算＝練習試合を含む／公式戦通算／大会別）。</summary>
public sealed record AnalyticsScope
{
    private AnalyticsScope() { }

    public AnalyticsScopeKind ScopeKind { get; private init; }
    public int Year { get; private init; }
    public TournamentKind Kind { get; private init; }

    public static readonly AnalyticsScope Career = new() { ScopeKind = AnalyticsScopeKind.Career };
    public static readonly AnalyticsScope Official = new() { ScopeKind = AnalyticsScopeKind.Official };
    public static AnalyticsScope Tournament(int year, TournamentKind kind)
        => new() { ScopeKind = AnalyticsScopeKind.Tournament, Year = year, Kind = kind };

    public bool Includes(GameEventLog game) => ScopeKind switch
    {
        AnalyticsScopeKind.Career => true,
        AnalyticsScopeKind.Official => game.Header.IsOfficial,
        _ => game.Header.Year == Year && game.Header.Kind == Kind,
    };
}

/// <summary>問い合わせ（誰の・どの範囲の・どの切り口の）。<see cref="PitchType"/> は球種別の指標だけが使う。切り口は全部を満たすもの。</summary>
public sealed record AnalyticsQuery(PlayerKey Player)
{
    public AnalyticsScope Scope { get; init; } = AnalyticsScope.Career;
    public IReadOnlyList<AnalyticsSplit> Splits { get; init; } = Array.Empty<AnalyticsSplit>();
    public PitchType? PitchType { get; init; }
}
