using System.Collections.Generic;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Season;

/// <summary>守備練習のグループ（issue #1636）。投手の守備は内野に入れる（2026-11-28 オーナー決定・#1792 の後）。</summary>
public enum DefenseGroup
{
    Infield,  // 投・一・二・三・遊
    Outfield, // 左・中・右
    Catcher,  // 捕
}

/// <summary>
/// 守備練習のグループと「重く伸ばす位置」の単一ソース（issue #1636・設計書03 §3.1）。乱数不使用。
/// <list type="bullet">
/// <item>重く伸ばす位置＝スタメンで就いている位置がそのグループにあればその位置</item>
/// <item>無ければ（控え・DH・スタメン未確定・別グループの位置に就いている）グループ内で一番得意な位置（同値は列挙順の先）</item>
/// </list>
/// 同じグループの他の位置は <see cref="TrainingCoefficients.GroupDefenseOtherAptitudeWeight"/> の重みで伸びる。
/// </summary>
public static class DefenseGroups
{
    private static readonly FieldPosition[] Infield =
    {
        FieldPosition.Pitcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
        FieldPosition.ThirdBase, FieldPosition.Shortstop,
    };
    private static readonly FieldPosition[] Outfield =
        { FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField };
    private static readonly FieldPosition[] CatcherOnly = { FieldPosition.Catcher };

    /// <summary>グループの位置（列挙順）。</summary>
    public static IReadOnlyList<FieldPosition> Positions(DefenseGroup g) => g switch
    {
        DefenseGroup.Infield => Infield,
        DefenseGroup.Outfield => Outfield,
        _ => CatcherOnly,
    };

    /// <summary>位置が属するグループ（指名打者は null）。</summary>
    public static DefenseGroup? GroupOf(FieldPosition pos) => pos switch
    {
        FieldPosition.Catcher => DefenseGroup.Catcher,
        FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField => DefenseGroup.Outfield,
        FieldPosition.DesignatedHitter => null,
        _ => DefenseGroup.Infield,
    };

    /// <summary>グループの守備練習メニュー。</summary>
    public static TrainingMenu MenuOf(DefenseGroup g) => g switch
    {
        DefenseGroup.Infield => TrainingMenu.InfieldDefense,
        DefenseGroup.Outfield => TrainingMenu.OutfieldDefense,
        _ => TrainingMenu.CatcherDefense,
    };

    /// <summary>そのグループで重く伸ばす位置（就いている位置がグループ内ならそれ、無ければグループ内で一番得意な位置）。</summary>
    public static FieldPosition FocusPosition(DevelopingPlayer p, DefenseGroup g, FieldPosition? assigned)
    {
        if (assigned is { } a && GroupOf(a) == g) return a;
        var ps = Positions(g);
        var best = ps[0];
        for (var i = 1; i < ps.Count; i++)
            if (p.Aptitude(ps[i]) > p.Aptitude(best)) best = ps[i];
        return best;
    }

    /// <summary>
    /// その選手の「ふだんの」守備グループ（お任せ練習の守備練習・古いセーブの「守備」の置き換え先）。
    /// 就いている位置があればそのグループ、無ければ9位置で一番得意な位置のグループ（同値は列挙順の先＝投手が先）。
    /// </summary>
    public static DefenseGroup HomeGroup(DevelopingPlayer p, FieldPosition? assigned)
    {
        if (assigned is { } a && GroupOf(a) is { } g) return g;
        var best = FieldPosition.Pitcher;
        foreach (var pos in AllFielding)
            if (p.Aptitude(pos) > p.Aptitude(best)) best = pos;
        return GroupOf(best) ?? DefenseGroup.Infield;
    }

    /// <summary>その選手のふだんの守備練習メニュー（<see cref="HomeGroup"/> のメニュー）。</summary>
    public static TrainingMenu HomeMenu(DevelopingPlayer p, FieldPosition? assigned) => MenuOf(HomeGroup(p, assigned));

    private static readonly FieldPosition[] AllFielding =
    {
        FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
        FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField,
        FieldPosition.RightField,
    };
}

/// <summary>
/// 廃止した守備メニューの名前（古いセーブ）を新しいメニューへ置き換える（issue #1636）。
/// 「守備」は選手のふだんのグループ、位置別・汎用守備はその位置のグループへ。それ以外の名前は null（呼び手が通常の読みへ）。
/// </summary>
public static class TrainingMenuMigration
{
    public static TrainingMenu? FromLegacyName(string? name, DevelopingPlayer? player) => name switch
    {
        "Defense" => player is null ? TrainingMenu.InfieldDefense : DefenseGroups.HomeMenu(player, null),
        "DefenseP" or "Defense1B" or "Defense2B" or "Defense3B" or "DefenseSS" or "DefenseInfield"
            => TrainingMenu.InfieldDefense,
        "DefenseC" => TrainingMenu.CatcherDefense,
        "DefenseLF" or "DefenseCF" or "DefenseRF" or "DefenseOutfield" => TrainingMenu.OutfieldDefense,
        _ => null,
    };
}
