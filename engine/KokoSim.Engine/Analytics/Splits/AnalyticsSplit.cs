using System;
using System.Collections.Generic;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Analytics.Splits;

/// <summary>切り口の条件に渡す周辺情報（誰の成績か・その選手の試合の新しい順）。</summary>
public sealed class SplitContext
{
    private readonly Lazy<Dictionary<GameEventLog, int>> _recency;

    /// <param name="recency">本人が出場した試合 → 新しい順の番号（0＝最新）。範囲（通算など）の中で数える。</param>
    internal SplitContext(PlayerKey player, AnalyticsCoefficients coefficients, Dictionary<GameEventLog, int> recency, StrikeZone? zone = null)
        : this(player, coefficients, () => recency, zone) { }

    /// <summary>新しい順の番号を使うときだけ作る（「直近N試合」の切り口が無い問い合わせでは作らない・issue #2537）。</summary>
    internal SplitContext(PlayerKey player, AnalyticsCoefficients coefficients, Func<Dictionary<GameEventLog, int>> recency, StrikeZone? zone = null)
    {
        Player = player;
        Coefficients = coefficients;
        _recency = new Lazy<Dictionary<GameEventLog, int>>(recency);
        Zone = zone ?? new StrikeZone();
    }

    public PlayerKey Player { get; }
    public AnalyticsCoefficients Coefficients { get; }
    /// <summary>ゾーン（高さ・内外の切り口が使う。指標の計算と同じもの）。</summary>
    public StrikeZone Zone { get; }

    /// <summary>その試合の自校側の選手か（相手校のティアは自校から見た相手のもの）。</summary>
    public bool IsOwnSide(GameEventLog game) => game.Header.SchoolId == Player.SchoolId;

    /// <summary>本人が出場した試合の新しい順の番号（0＝最新）。出場していなければ null。</summary>
    public int? Recency(GameEventLog game) => _recency.Value.TryGetValue(game, out var i) ? i : (int?)null;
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

/// <summary>球速帯（設計書24 §8 G17）。線は <see cref="AnalyticsCoefficients.VelocityBandMiddleMinKmh"/>・<see cref="AnalyticsCoefficients.VelocityBandFastMinKmh"/>。</summary>
public enum VelocityBand { Slow, Middle, Fast }

/// <summary>投球の高さ（設計書24 §8 G18）。ゾーンを縦に3等分し、外れた球は近い段に入れる。</summary>
public enum ZoneHeight { High, Middle, Low }

/// <summary>投球の内外（設計書24 §8 G19）。ゾーンを横に3等分し、打者が立った側を内角にする（R6）。</summary>
public enum ZoneSide { Inside, Middle, Outside }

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
            or TournamentKind.Regional or TournamentKind.Spring or TournamentKind.SpringRegional
            or TournamentKind.SpringDistrict);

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

    // ── 球で切る切り口（G14〜G20・2026-12-05 オーナー承認・親 issue #2043） ──
    // 1球を数える指標はその球で、打席・打球を数える指標は決着した球（打席の最後の球）で判定する（F11 の「その球種で終わった打席」と同じ）。
    // 申告敬遠は1球も投げないので、どの切り口にも入らない。値ごとの切り口は Id に値を付ける（例 G17.Fast）＝Find で引き直せる。

    /// <summary>G14 球種別（打者は受けた球・投手は投げた球）。</summary>
    public static AnalyticsSplit OfPitchType(PitchType type)
        => ByPitch($"G14.{type}", "対" + PitchTypeName(type), (_, p) => p.Type == type);

    /// <summary>G15 対ストレート。</summary>
    public static readonly AnalyticsSplit Fastball = ByPitch("G15", "対ストレート", (_, p) => p.Type == PitchType.Fastball);

    /// <summary>G16 対変化球＝ストレート以外の8球種（エンジンの区分＝キレで曲がる球。ツーシームを含む）。</summary>
    public static readonly AnalyticsSplit Breaking = ByPitch("G16", "対変化球", (_, p) => PitchSlot.IsBreaking(p.Type));

    /// <summary>G17 球速帯（1球ごとの球速）。</summary>
    public static AnalyticsSplit OfVelocity(VelocityBand band)
        => ByPitch($"G17.{band}", band switch { VelocityBand.Slow => "球速帯・遅い", VelocityBand.Middle => "球速帯・中", _ => "球速帯・速い" },
            (c, p) => VelocityBandOf(p.VelocityKmh, c.Coefficients) == band);

    /// <summary>G18 高さ（高め・真ん中・低め）。</summary>
    public static AnalyticsSplit OfHeight(ZoneHeight height)
        => ByPitch($"G18.{height}", height switch { ZoneHeight.High => "高め", ZoneHeight.Middle => "真ん中の高さ", _ => "低め" },
            (c, p) => HeightOf(c.Zone, p.LocationX, p.LocationY) == height);

    /// <summary>G19 内外（内角・真ん中・外角）。</summary>
    public static AnalyticsSplit OfSide(ZoneSide side)
        => ByPitch($"G19.{side}", side switch { ZoneSide.Inside => "内角", ZoneSide.Middle => "真ん中のコース", _ => "外角" },
            (c, p) => SideOf(c.Zone, p.LocationX, p.LocationY, p.BatterSide) == side);

    /// <summary>
    /// G20 変化球の縦／横（縦＝カーブ・フォーク・チェンジアップ・シンカー・スローカーブ／横＝ツーシーム・カット・スライダー・シュート・スイーパー・issue #2051・#3256）。
    /// ストレートはどちらにも入らない。区分は <see cref="PitchSlot.GroupOf"/>＝縦横の得手（隠し能力）の効きと同じ。
    /// </summary>
    public static AnalyticsSplit OfPitchGroup(PitchGroup group)
        => ByPitch($"G20.{group}", group == PitchGroup.Vertical ? "対縦の変化球" : "対横の変化球", (_, p) => PitchSlot.GroupOf(p.Type) == group);

    private static string PitchTypeName(PitchType t) => t switch
    {
        PitchType.Fastball => "ストレート", PitchType.TwoSeam => "ツーシーム", PitchType.Cutter => "カットボール",
        PitchType.Slider => "スライダー", PitchType.Curve => "カーブ", PitchType.Fork => "フォーク",
        PitchType.Changeup => "チェンジアップ", PitchType.Shuuto => "シュート", PitchType.Sinker => "シンカー",
        PitchType.SlowCurve => "スローカーブ", PitchType.Sweeper => "スイーパー",
        _ => t.ToString(),
    };

    public static VelocityBand VelocityBandOf(double kmh, AnalyticsCoefficients c)
        => kmh >= c.VelocityBandFastMinKmh ? VelocityBand.Fast : kmh >= c.VelocityBandMiddleMinKmh ? VelocityBand.Middle : VelocityBand.Slow;

    /// <summary>高さ。5×5 のマス割り（<see cref="ZoneGrid.Cell5"/>・ゾーン別の図と同じ線）の上2行＝高め・下2行＝低め。</summary>
    public static ZoneHeight HeightOf(StrikeZone zone, double x, double y)
        => (ZoneGrid.Cell5(zone, x, y) / ZoneGrid.OuterSize) switch { < 2 => ZoneHeight.High, 2 => ZoneHeight.Middle, _ => ZoneHeight.Low };

    /// <summary>内外。5×5 の左2列・右2列のうち、打者の内角側（<see cref="HandednessExtensions.InsideSign"/>）が内角。</summary>
    public static ZoneSide SideOf(StrikeZone zone, double x, double y, Handedness batterSide)
    {
        var col = ZoneGrid.Cell5(zone, x, y) % ZoneGrid.OuterSize;
        if (col == 2) return ZoneSide.Middle;
        var towardPlus = col > 2;
        return towardPlus == batterSide.InsideSign() > 0 ? ZoneSide.Inside : ZoneSide.Outside;
    }

    /// <summary>
    /// 切り口を Id から引く（引数の要らないものと、値を付けた G14・G17〜G20）。G5・G12 は引けない（値が多すぎる・画面の範囲で決まる）。
    /// 能力の掃引の主指標（<c>PC7@G16</c> の右側）がここを通る。知らない Id は null。
    /// </summary>
    public static AnalyticsSplit? Find(string id)
    {
        foreach (var s in All) if (s.Id == id) return s;
        foreach (var s in new[] { VsRightBatter, VsLeftBatter, Fastball, Breaking }) if (s.Id == id) return s;
        var dot = id.IndexOf('.');
        if (dot < 0) return null;
        var (head, value) = (id.Substring(0, dot), id.Substring(dot + 1));
        return head switch
        {
            "G14" when Enum.TryParse<PitchType>(value, out var t) && t.ToString() == value => OfPitchType(t),
            "G17" when Enum.TryParse<VelocityBand>(value, out var b) && b.ToString() == value => OfVelocity(b),
            "G18" when Enum.TryParse<ZoneHeight>(value, out var h) && h.ToString() == value => OfHeight(h),
            "G19" when Enum.TryParse<ZoneSide>(value, out var s) && s.ToString() == value => OfSide(s),
            "G20" when Enum.TryParse<PitchGroup>(value, out var g) && g != PitchGroup.None && g.ToString() == value => OfPitchGroup(g),
            _ => null,
        };
    }

    /// <summary>球の条件の切り口。打席は決着した球で判定する（球の無い打席＝申告敬遠は入らない）。</summary>
    private static AnalyticsSplit ByPitch(string id, string name, Func<SplitContext, PitchEvent, bool> pitch) => new(id, name,
        pa: (c, p) => !p.IntentionalWalk && p.Pitches.Count > 0 && pitch(c, p.Pitches[p.Pitches.Count - 1]),
        pitch: pitch);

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
