using System.Collections.Generic;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Analytics.Events;

/// <summary>
/// 自校の試合の記録の台帳（設計書24 §10.3）。積んだ順＝古い順。選手は（校ID, 選手ID）で引く。
/// 試合が終わるたびに <see cref="Record"/> で積み、セーブ（AnalyticsSaves）に全部残す（issue #1912）。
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

    /// <summary>次に積む試合の通し番号（1始まり）。</summary>
    public int NextSequence => _games.Count == 0 ? 1 : _games[_games.Count - 1].Header.Sequence + 1;

    /// <summary>
    /// 終わった1試合を記録にして積む。通し番号・回転数・投げ方・球場はここで埋める（<paramref name="inputs"/> は試合を解いた入力。
    /// 無ければ回転数・投げ方・球場は空）。保存する桁へ丸めてから積む。乱数を引かない。デバッグの試合は積まない。
    /// </summary>
    public void Record(GameResult result, GameEventHeader header, MatchReplayInputs? inputs)
    {
        var h = header with { Sequence = NextSequence };
        if (inputs is not null)
        {
            var spins = new List<PitchSpinLine>();
            spins.AddRange(PitchSpinLines.Of(inputs.Away, true, inputs.Ctx.Pitching, inputs.Ctx.Batting.AbilityEffect));
            spins.AddRange(PitchSpinLines.Of(inputs.Home, false, inputs.Ctx.Pitching, inputs.Ctx.Batting.AbilityEffect));
            var releases = new List<PitcherReleaseLine>();
            releases.AddRange(PitcherReleaseLines.Of(inputs.Away, true, inputs.Ctx.Pitching, inputs.Ctx.Mound));
            releases.AddRange(PitcherReleaseLines.Of(inputs.Home, false, inputs.Ctx.Pitching, inputs.Ctx.Mound));
            h = h with { StadiumId = inputs.Ctx.StadiumId, Spins = spins, Releases = releases };
        }
        Add(GameEventRounding.Round(GameEventFactory.From(result, h)));
    }

    /// <summary>
    /// 転任で「戦った自校」のキーを付け替える（<see cref="MatchRecordBook.HandOverSchool"/> と同じ）。
    /// 転任先の部員はIDが振り直されるので、相手校として当たった試合の相手側はつながない（issue #1912）。
    /// </summary>
    public void HandOverSchool(int departingSchoolId, int arrivingSchoolId)
    {
        for (var i = 0; i < _games.Count; i++)
        {
            var h = _games[i].Header;
            var sid = h.SchoolId == MatchRecordBook.ManagerKey ? departingSchoolId
                : h.SchoolId == arrivingSchoolId ? MatchRecordBook.ManagerKey : h.SchoolId;
            var linked = h.OpponentLinked && h.OpponentId != arrivingSchoolId;
            if (sid != h.SchoolId || linked != h.OpponentLinked)
                _games[i] = _games[i] with { Header = h with { SchoolId = sid, OpponentLinked = linked } };
        }
    }

    /// <summary>セーブ復元専用。</summary>
    public void Clear() => _games.Clear();

    // 以下6本の引き口は、テストが指標の計算結果との突き合わせに使う。本番（指標・試合ごとの行）は使わない。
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
