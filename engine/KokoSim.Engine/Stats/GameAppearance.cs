using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;

namespace KokoSim.Engine.Stats;

/// <summary>その試合への入り方（選手一覧の［成績］と選手分析の試合の行・issue #3454）。</summary>
public enum AppearanceEntry
{
    Starter,
    /// <summary>リリーフ（救援登板）。</summary>
    Relief,
    PinchHit,
    PinchRun,
    /// <summary>守備からの途中出場。</summary>
    Defense,
}

/// <summary>
/// 公式戦1試合での、選手1人の出場のしかた（打順・入り方・就いた位置）と、その試合の記録の行（issue #3454）。
/// 記録（<see cref="MatchRecordSide"/>）を読むだけの純関数＝乱数も新しい集計も持たない。画面はここだけを見る。
/// </summary>
public sealed record GameAppearance
{
    /// <summary>打順（1〜9。途中出場は入った打順）。0＝打順に入っていない（DHのある試合の投手）。</summary>
    public int Order { get; init; }
    public AppearanceEntry Entry { get; init; }
    /// <summary>就いた守備位置（就いた順）。守備に就かなかった代打・代走は空。</summary>
    public IReadOnlyList<FieldPosition> Positions { get; init; } = System.Array.Empty<FieldPosition>();
    /// <summary>打撃成績の行。打順に入っていなければ null。</summary>
    public MatchRecordBatter? Batting { get; init; }
    /// <summary>打席の札（打った順）。</summary>
    public IReadOnlyList<MatchRecordPa> PlateAppearances { get; init; } = System.Array.Empty<MatchRecordPa>();
    /// <summary>投手成績の行（登板順。同じ試合で2度登板すれば2行）。</summary>
    public IReadOnlyList<MatchRecordPitcher> Pitching { get; init; } = System.Array.Empty<MatchRecordPitcher>();

    /// <summary>自校の選手の出場のしかた。詳細の無い記録（スコアだけ）と、出ていない試合は null。</summary>
    public static GameAppearance? Find(MatchRecord record, string name)
        => record.HasDetail ? Find((record.ManagerIsAway ? record.Away : record.Home)!, name) : null;

    /// <summary>
    /// 片チームの記録から、名前の一致する選手の出場のしかたを引く（記録は選手を名前で持つ）。
    /// <para>救援投手の打撃成績の行は <see cref="BoxEntry.Starter"/> のまま来るので、打順の枠の2人目以降かどうかと
    /// 最初に就いた位置で見分ける。先発で野手だった選手が途中から投げたときは先発のまま（就いた位置の並びで分かる）。</para>
    /// </summary>
    public static GameAppearance? Find(MatchRecordSide side, string name)
    {
        MatchRecordBatter? bat = null;
        var opensSlot = false;
        var slots = new HashSet<int>();
        foreach (var b in side.Batting)
        {
            var first = slots.Add(b.Order);
            if (bat is not null || b.Name != name) continue;
            bat = b;
            opensSlot = first;
        }

        var pitching = new List<MatchRecordPitcher>();
        var firstOuting = -1;
        for (var i = 0; i < side.Pitching.Count; i++)
        {
            if (side.Pitching[i].Name != name) continue;
            if (firstOuting < 0) firstOuting = i;
            pitching.Add(side.Pitching[i]);
        }
        if (bat is null && pitching.Count == 0) return null;

        var positions = PositionsOf(bat);
        return new GameAppearance
        {
            Order = bat?.Order ?? 0,
            Entry = EntryOf(bat, opensSlot, positions, firstOuting),
            Positions = positions,
            Batting = bat,
            PlateAppearances = CellsOf(side, bat),
            Pitching = pitching,
        };
    }

    private static AppearanceEntry EntryOf(
        MatchRecordBatter? bat, bool opensSlot, IReadOnlyList<FieldPosition> positions, int firstOuting)
    {
        // 1人目の投手は先発。DHのある試合で、DH解除のあと途中から打順に入っても（枠の2人目でも）先発のまま
        if (firstOuting == 0) return AppearanceEntry.Starter;
        if (bat is null) return AppearanceEntry.Relief;
        if (bat.Entry == BoxEntry.PinchHit) return AppearanceEntry.PinchHit;
        if (bat.Entry == BoxEntry.PinchRun) return AppearanceEntry.PinchRun;
        if (opensSlot && bat.Entry == BoxEntry.Starter) return AppearanceEntry.Starter;
        return positions.Count > 0 && positions[0] == FieldPosition.Pitcher ? AppearanceEntry.Relief : AppearanceEntry.Defense;
    }

    private static IReadOnlyList<FieldPosition> PositionsOf(MatchRecordBatter? bat)
    {
        if (bat is null) return new[] { FieldPosition.Pitcher };   // DHのある試合の投手
        if (bat.Positions.Count > 0) return bat.Positions;
        // 並びを持たない行（救援投手が打席に立った行・並びを持つ前の記録）は、行の守備位置を出す
        return bat.Entry is BoxEntry.PinchHit or BoxEntry.PinchRun
            ? System.Array.Empty<FieldPosition>() : new[] { bat.Position };
    }

    private static IReadOnlyList<MatchRecordPa> CellsOf(MatchRecordSide side, MatchRecordBatter? bat)
    {
        if (bat is not null)
            foreach (var row in side.PaRows)
                if (row.Order == bat.Order && row.BatterName == bat.Name) return row.Cells;
        return System.Array.Empty<MatchRecordPa>();
    }
}
