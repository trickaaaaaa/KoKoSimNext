using System;
using System.Collections.Generic;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Analytics.Splits;

/// <summary>切り口の条件に渡す周辺情報（誰の成績か・その選手の試合の新しい順）。</summary>
public sealed class SplitContext
{
    private readonly Dictionary<GameEventLog, int> _recency;

    /// <param name="recency">本人が出場した試合 → 新しい順の番号（0＝最新）。範囲（通算など）の中で数える。</param>
    internal SplitContext(PlayerKey player, AnalyticsCoefficients coefficients, Dictionary<GameEventLog, int> recency)
    {
        Player = player;
        Coefficients = coefficients;
        _recency = recency;
    }

    public PlayerKey Player { get; }
    public AnalyticsCoefficients Coefficients { get; }

    /// <summary>その試合の自校側の選手か（相手校のティアは自校から見た相手のもの）。</summary>
    public bool IsOwnSide(GameEventLog game) => game.Header.SchoolId == Player.SchoolId;

    /// <summary>本人が出場した試合の新しい順の番号（0＝最新）。出場していなければ null。</summary>
    public int? Recency(GameEventLog game) => _recency.TryGetValue(game, out var i) ? i : (int?)null;
}

/// <summary>
/// 切り口＝どの試合・打席・球を数えるかの条件（設計書24 §8）。条件を書いた1件を足すだけで増やせる。
/// 試合の条件だけなら <see cref="Pa"/> は null。球に打席と違う条件が要るとき（投手の左右は打席途中で替わりうる）だけ <see cref="Pitch"/>。
/// </summary>
public sealed class AnalyticsSplit
{
    public AnalyticsSplit(
        string id, string name,
        Func<SplitContext, GameEventLog, bool>? game = null,
        Func<SplitContext, PlateAppearanceEvent, bool>? pa = null,
        Func<SplitContext, PitchEvent, bool>? pitch = null)
    {
        Id = id;
        Name = name;
        Game = game;
        Pa = pa;
        Pitch = pitch;
    }

    public string Id { get; }
    public string Name { get; }
    public Func<SplitContext, GameEventLog, bool>? Game { get; }
    public Func<SplitContext, PlateAppearanceEvent, bool>? Pa { get; }
    public Func<SplitContext, PitchEvent, bool>? Pitch { get; }

    public bool PassesGame(SplitContext c, GameEventLog g) => Game is null || Game(c, g);
    public bool PassesPa(SplitContext c, PlateAppearanceEvent pa) => Pa is null || Pa(c, pa);
    /// <summary>球の条件があれば球で、無ければその球の打席で判定する。</summary>
    public bool PassesPitch(SplitContext c, PlateAppearanceEvent pa, PitchEvent p) => Pitch is null ? PassesPa(c, pa) : Pitch(c, p);
}

/// <summary>年度別推移の期（設計書24 §8 G12）。</summary>
public enum SeasonPeriod { Spring, Summer, Autumn }

/// <summary>設計書24 §8 の切り口。対戦相手強度（G13）は絞り込みでなく平均値なので、指標として持つ。</summary>
public static class AnalyticsSplits
{
    /// <summary>G1 対強豪校。</summary>
    public static readonly AnalyticsSplit VsStrong = new("G1", "対強豪校",
        game: (c, g) => c.IsOwnSide(g) && g.Header.OpponentTier >= c.Coefficients.StrongMinTier);

    /// <summary>G2 対弱小校。</summary>
    public static readonly AnalyticsSplit VsWeak = new("G2", "対弱小校",
        game: (c, g) => c.IsOwnSide(g) && g.Header.OpponentTier <= c.Coefficients.WeakMaxTier);

    /// <summary>G3 対右投手。</summary>
    public static readonly AnalyticsSplit VsRightPitcher = VsPitcher("G3", "対右投手", Handedness.Right);

    /// <summary>G4 対左投手。</summary>
    public static readonly AnalyticsSplit VsLeftPitcher = VsPitcher("G4", "対左投手", Handedness.Left);

    /// <summary>対右打者（投手の切り口。実際に立った打席側＝R6。issue #1960）。</summary>
    public static readonly AnalyticsSplit VsRightBatter = VsBatter("G3B", "対右打者", Handedness.Right);

    /// <summary>対左打者（投手の切り口）。</summary>
    public static readonly AnalyticsSplit VsLeftBatter = VsBatter("G4B", "対左打者", Handedness.Left);

    /// <summary>G6 地方大会（県・地区の大会）。</summary>
    public static readonly AnalyticsSplit LocalTournament = new("G6", "地方大会",
        game: (_, g) => g.Header.Kind is TournamentKind.Summer or TournamentKind.AutumnDistrict or TournamentKind.Autumn
            or TournamentKind.Regional or TournamentKind.Spring or TournamentKind.SpringRegional);

    /// <summary>G7 全国大会。</summary>
    public static readonly AnalyticsSplit NationalTournament = new("G7", "全国大会",
        game: (_, g) => g.Header.Kind is TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien or TournamentKind.Jingu);

    /// <summary>G8 得点圏（決着した球の直前に二塁か三塁に走者）。</summary>
    public static readonly AnalyticsSplit ScoringPosition = new("G8", "得点圏",
        pa: (_, p) => p.BaseSecondBefore || p.BaseThirdBefore);

    /// <summary>G9 接戦時。</summary>
    public static readonly AnalyticsSplit Close = new("G9", "接戦時",
        pa: (c, p) => Math.Abs(p.OffenseRunsBefore - p.DefenseRunsBefore) <= c.Coefficients.CloseRunDiff);

    /// <summary>G10 終盤（延長を含む）。</summary>
    public static readonly AnalyticsSplit Late = new("G10", "終盤",
        pa: (c, p) => p.Inning >= c.Coefficients.LateInningFrom);

    /// <summary>G11 直近10試合（本人が出場した試合）。</summary>
    public static readonly AnalyticsSplit Recent = new("G11", "直近10試合",
        game: (c, g) => c.Recency(g) is { } i && i < c.Coefficients.RecentGames);

    /// <summary>G5 大会1つぶん（年度×大会種別）。</summary>
    public static AnalyticsSplit Tournament(int year, TournamentKind kind) => new("G5", "大会別",
        game: (_, g) => g.Header.Year == year && g.Header.Kind == kind);

    /// <summary>G12 年度別推移の1点（学年×期）。学年は自校の選手の当時の学年。</summary>
    public static AnalyticsSplit GradePeriod(int grade, SeasonPeriod period) => new("G12", "年度別推移",
        game: (c, g) => c.IsOwnSide(g)
            && g.Header.OwnGrades.TryGetValue(c.Player.PlayerId, out var at) && at == grade
            && PeriodOf(g.Header, c.Coefficients) == period);

    /// <summary>引数の要らない切り口の一覧（G5・G12 は値ごとに作る）。</summary>
    public static readonly IReadOnlyList<AnalyticsSplit> All = new[]
    {
        VsStrong, VsWeak, VsRightPitcher, VsLeftPitcher, LocalTournament, NationalTournament, ScoringPosition, Close, Late, Recent,
    };

    /// <summary>
    /// 試合の期。夏の県大会と甲子園は週によらず夏（大きい県は県大会の決勝が8月にかかり、甲子園の試合が第18週に記録される・Q69）。
    /// </summary>
    public static SeasonPeriod? PeriodOf(GameEventHeader h, AnalyticsCoefficients c)
        => h.Kind is TournamentKind.Summer or TournamentKind.SummerKoshien ? SeasonPeriod.Summer : PeriodOf(h.Week, c);

    /// <summary>週 → 期。年間カレンダーの外の週は null。</summary>
    public static SeasonPeriod? PeriodOf(int week, AnalyticsCoefficients c)
        => week < 0 || week > c.AutumnLastWeek ? (SeasonPeriod?)null
            : week <= c.SpringLastWeek ? SeasonPeriod.Spring
            : week <= c.SummerLastWeek ? SeasonPeriod.Summer
            : SeasonPeriod.Autumn;

    private static AnalyticsSplit VsBatter(string id, string name, Handedness side) => new(id, name,
        pa: (_, p) => p.BatterSide == side, pitch: (_, p) => p.BatterSide == side);

    private static AnalyticsSplit VsPitcher(string id, string name, Handedness throws) => new(id, name,
        pa: (_, p) => p.PitcherThrows == throws, pitch: (_, p) => p.PitcherThrows == throws);
}
