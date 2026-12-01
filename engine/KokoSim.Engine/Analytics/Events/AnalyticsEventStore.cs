using System.Collections.Generic;

namespace KokoSim.Engine.Analytics.Events;

/// <summary>
/// 自校の試合の記録の台帳（設計書24 §10.3）。積んだ順＝古い順。選手は（校ID, 選手ID）で引く。
/// 保存・転任での付け替えは P4（issue #1912）。
/// </summary>
public sealed class AnalyticsEventStore
{
    private readonly List<GameEventLog> _games = new();

    public IReadOnlyList<GameEventLog> Games => _games;

    /// <summary>1試合を積む。空の記録（デバッグの試合）は積まない。</summary>
    public void Add(GameEventLog game)
    {
        if (!game.IsEmpty) _games.Add(game);
    }

    /// <summary>その選手が打者として終えた打席（未決着は入らない）。</summary>
    public IEnumerable<(GameEventLog Game, PlateAppearanceEvent Pa)> PlateAppearancesOf(PlayerKey player)
    {
        foreach (var g in _games)
            foreach (var pa in g.PlateAppearances)
                if (pa.IsResolved && g.BatterKey(pa) == player) yield return (g, pa);
    }

    /// <summary>その選手が投手として終えた打席（対戦打者。未決着は入らない）。</summary>
    public IEnumerable<(GameEventLog Game, PlateAppearanceEvent Pa)> BattersFacedBy(PlayerKey player)
    {
        foreach (var g in _games)
            foreach (var pa in g.PlateAppearances)
                if (pa.IsResolved && g.PitcherKey(pa) == player) yield return (g, pa);
    }

    /// <summary>その選手が打席で受けた球（未決着の打席・打席途中で退いた打席の球も入る）。</summary>
    public IEnumerable<(GameEventLog Game, PlateAppearanceEvent Pa, PitchEvent Pitch)> PitchesSeenBy(PlayerKey player)
    {
        foreach (var g in _games)
            foreach (var pa in g.PlateAppearances)
                foreach (var p in pa.Pitches)
                    if (g.BatterKey(pa, p) == player) yield return (g, pa, p);
    }

    /// <summary>その選手が投げた球（未決着の打席・打席途中で降りた打席の球も入る）。</summary>
    public IEnumerable<(GameEventLog Game, PlateAppearanceEvent Pa, PitchEvent Pitch)> PitchesThrownBy(PlayerKey player)
    {
        foreach (var g in _games)
            foreach (var pa in g.PlateAppearances)
                foreach (var p in pa.Pitches)
                    if (g.PitcherKey(pa, p) == player) yield return (g, pa, p);
    }

    /// <summary>その選手が走者の盗塁の企図。</summary>
    public IEnumerable<(GameEventLog Game, BaseRunningEvent Steal)> StealAttemptsBy(PlayerKey player)
    {
        foreach (var g in _games)
            foreach (var s in g.BaseRunning)
                if (g.Header.KeyOf(s.IsTop, s.RunnerId) == player) yield return (g, s);
    }

    /// <summary>その選手の失策。</summary>
    public IEnumerable<(GameEventLog Game, FieldingEvent Error)> ErrorsBy(PlayerKey player)
    {
        foreach (var g in _games)
            foreach (var e in g.Fielding)
                if (g.Header.KeyOf(!e.IsTop, e.FielderId) == player) yield return (g, e);
    }
}
