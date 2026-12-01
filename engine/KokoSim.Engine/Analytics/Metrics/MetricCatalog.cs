using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Analytics.Metrics;

/// <summary>
/// 指標の定義の一覧（設計書24 §2〜§8）。並びは設計書の番号順。
/// <para>載せないもの: エンジンに無い量（B18〜B21・E2・E3・E6〜E8・F5＝判断1・14）。E10 は F2 と同じ定義なので F2 だけを持つ。</para>
/// </summary>
public sealed class MetricCatalog
{
    private readonly Dictionary<string, MetricDefinition> _byId = new(StringComparer.Ordinal);

    public MetricCatalog(IEnumerable<MetricDefinition> definitions)
    {
        Definitions = definitions.ToList();
        foreach (var d in Definitions) _byId.Add(d.Id, d);
    }

    public IReadOnlyList<MetricDefinition> Definitions { get; }
    public MetricDefinition this[string id] => _byId[id];
    public IEnumerable<MetricDefinition> For(MetricSubject subject) => Definitions.Where(d => d.Subject == subject);

    private static readonly Func<AnalyticsCoefficients, int> Pa = c => c.MinPlateAppearances;
    private static readonly Func<AnalyticsCoefficients, int> Bb = c => c.MinBattedBalls;
    private static readonly Func<AnalyticsCoefficients, int> Pit = c => c.MinPitches;
    private static readonly Func<AnalyticsCoefficients, int> Swg = c => c.MinSwings;
    private static readonly Func<AnalyticsCoefficients, int> Bf = c => c.MinBattersFaced;
    private static readonly Func<AnalyticsCoefficients, int> Typ = c => c.MinPitchTypePitches;
    private const MetricBaseline Hi = MetricBaseline.HigherIsBetter, Lo = MetricBaseline.LowerIsBetter, Flat = MetricBaseline.None;

    // 静的フィールドの初期化は書いた順＝Default は下限の定義より後に置く。
    public static readonly MetricCatalog Default = new(Build());

    private static IEnumerable<MetricDefinition> Build()
        => BatterBasic().Concat(BattedBall()).Concat(Discipline(pitcher: false))
            .Concat(PitcherBasic()).Concat(Discipline(pitcher: true)).Concat(PitchQuality()).Concat(ByPitchType());

    private static MetricDefinition B(string id, string name, MetricFormat f, MetricBaseline b,
        Func<MetricInputs, MetricRaw> compute, Func<AnalyticsCoefficients, int>? min = null)
        => new(id, name, MetricSubject.Batter, f, b, compute, min);

    private static MetricDefinition P(string id, string name, MetricFormat f, MetricBaseline b,
        Func<MetricInputs, MetricRaw> compute, Func<AnalyticsCoefficients, int>? min = null)
        => new(id, name, MetricSubject.Pitcher, f, b, compute, min);

    // ===== §2 野手：基本成績 =====

    private static MetricRaw Avg(BattingCounts c) => MetricRaw.Ratio(c.Hits, c.AtBats);
    private static MetricRaw AvgOf(IEnumerable<PlateAppearanceEvent> pas) => Avg(BattingCounts.From(pas.ToList()));
    private static MetricRaw Obp(BattingCounts c)
        => MetricRaw.Ratio(c.Hits + c.Walks + c.HitByPitches, c.AtBats + c.Walks + c.HitByPitches + c.SacrificeFlies);
    private static MetricRaw Slg(BattingCounts c) => MetricRaw.Ratio(c.TotalBases, c.AtBats);
    private static MetricRaw Ops(BattingCounts c)
        => c.AtBats > 0 ? new MetricRaw(Obp(c).Value + Slg(c).Value, null, null, c.AtBats) : MetricRaw.Missing;

    private static IEnumerable<MetricDefinition> BatterBasic()
    {
        MetricDefinition N(string id, string name, MetricBaseline b, Func<BattingCounts, double?> n)
            => B(id, name, MetricFormat.Count, b, x => MetricRaw.Count(n(x.Batting)));
        return new[]
        {
            N("A1", "試合", Hi, c => c.Games),
            N("A2", "打席", Hi, c => c.PlateAppearances),
            N("A3", "打数", Hi, c => c.AtBats),
            N("A4", "安打", Hi, c => c.Hits),
            N("A5", "二塁打", Hi, c => c.Doubles),
            N("A6", "三塁打", Hi, c => c.Triples),
            N("A7", "本塁打", Hi, c => c.HomeRuns),
            N("A8", "打点", Hi, c => c.Rbi),
            N("A9", "得点", Hi, c => c.Runs),
            N("A10", "四死球", Hi, c => c.Walks + c.HitByPitches),
            N("A11", "三振", Lo, c => c.StrikeOuts),
            B("A12", "打率", MetricFormat.Rate, Hi, x => Avg(x.Batting), Pa),
            B("A13", "出塁率", MetricFormat.Rate, Hi, x => Obp(x.Batting), Pa),
            B("A14", "長打率", MetricFormat.Rate, Hi, x => Slg(x.Batting), Pa),
            B("A15", "OPS", MetricFormat.Rate, Hi, x => Ops(x.Batting), Pa),
            // 記録が始まる前の申告敬遠は数えられない＝0として扱う。
            B("A16", "四球率", MetricFormat.Percent, Hi, x =>
            {
                var ibb = x.Pas.Count(p => p.IntentionalWalk);
                return MetricRaw.Ratio(x.Batting.Walks - ibb, x.Batting.PlateAppearances - ibb);
            }, Pa),
            B("A17", "三振率", MetricFormat.Percent, Lo, x => MetricRaw.Ratio(x.Batting.StrikeOuts, x.Batting.PlateAppearances), Pa),
            B("A18", "四球／三振", MetricFormat.Decimal2, Hi,
                x => MetricRaw.Ratio(x.Batting.Walks, x.Batting.StrikeOuts, sample: x.Batting.PlateAppearances), Pa),
            B("A19", "長打力（ISO）", MetricFormat.Rate, Hi,
                x => MetricRaw.Ratio(x.Batting.TotalBases - x.Batting.Hits, x.Batting.AtBats), Pa),
            B("A20", "インプレー打率（BABIP）", MetricFormat.Rate, Hi, x => MetricRaw.Ratio(x.Batting.Hits - x.Batting.HomeRuns,
                x.Batting.AtBats - x.Batting.StrikeOuts - x.Batting.HomeRuns + x.Batting.SacrificeFlies), Pa),
            B("A21", "得点圏打率", MetricFormat.Rate, Hi, x => AvgOf(x.Pas.Where(p => p.BaseSecondBefore || p.BaseThirdBefore)), Pa),
            B("A22", "対右投手打率", MetricFormat.Rate, Hi, x => AvgOf(x.Pas.Where(p => p.PitcherThrows == Handedness.Right)), Pa),
            B("A23", "対左投手打率", MetricFormat.Rate, Hi, x => AvgOf(x.Pas.Where(p => p.PitcherThrows == Handedness.Left)), Pa),
            N("A24SB", "盗塁", Hi, c => c.StolenBases),
            N("A24CS", "盗塁死", Lo, c => c.CaughtStealing),
            B("A25", "盗塁成功率", MetricFormat.Percent, Hi,
                x => MetricRaw.Ratio(x.Batting.StolenBases, x.Batting.StolenBases + x.Batting.CaughtStealing)),
            B("A26", "失策", MetricFormat.Count, Lo, x => MetricRaw.Count(x.Errors)),
            B("G13B", "対戦相手の強さ", MetricFormat.Tier, Flat, x => MetricRaw.Ratio(x.BattingOpponentTiers.Sum(), x.BattingOpponentTiers.Count)),
        };
    }

    // ===== §3 野手：打球品質 =====

    private static bool Infield(FieldPosition? p)
        => p is FieldPosition.Pitcher or FieldPosition.Catcher or FieldPosition.FirstBase or FieldPosition.SecondBase
            or FieldPosition.ThirdBase or FieldPosition.Shortstop;

    /// <summary>引っ張り側へ何度か（＋＝引っ張り・−＝流し）。右打席の引っ張りは左翼側（方位角が負）。</summary>
    private static double PullDeg((BattedBallEvent Ball, Handedness Side) x)
        => x.Side.IsLeftSide() ? x.Ball.BearingDeg : -x.Ball.BearingDeg;

    private static IEnumerable<MetricDefinition> BattedBall()
    {
        MetricDefinition Share(string id, string name, MetricBaseline b,
            Func<AnalyticsCoefficients, (BattedBallEvent Ball, Handedness Side), bool> hit)
            => B(id, name, MetricFormat.Percent, b, x => MetricRaw.Ratio(x.Balls.Count(y => hit(x.Coefficients, y)), x.Balls.Count), Bb);
        // 満初速の分からない打球（通常のコンタクト以外）は、分子にも分母にも入れない。
        MetricDefinition OfMax(string id, string name, MetricBaseline b, Func<AnalyticsCoefficients, double, bool> hit)
            => B(id, name, MetricFormat.Percent, b, x =>
            {
                var ratios = x.Balls.Where(y => y.Ball.MaxExitVelocityKmh is > 0)
                    .Select(y => y.Ball.ExitVelocityKmh / y.Ball.MaxExitVelocityKmh!.Value).ToList();
                return MetricRaw.Ratio(ratios.Count(r => hit(x.Coefficients, r)), ratios.Count);
            }, Bb);
        return new[]
        {
            OfMax("B1", "強い打球率（Hard%）", Hi, (c, r) => r >= c.HardMinRatio),
            OfMax("B2", "中くらいの打球率（Med%）", Flat, (c, r) => r >= c.SoftMaxRatio && r < c.HardMinRatio),
            OfMax("B3", "弱い打球率（Soft%）", Lo, (c, r) => r < c.SoftMaxRatio),
            Share("B4", "速い打球率（Hard-Hit%）", Hi, (c, y) => y.Ball.ExitVelocityKmh >= c.HardHitMinKmh),
            Share("B5", "バレル率", Hi, (c, y) => c.IsBarrel(y.Ball.ExitVelocityKmh, y.Ball.LaunchAngleDeg)),
            Share("B6", "ゴロ率", Flat, (_, y) => y.Ball.Class is BattedBallClass.Grounder or BattedBallClass.Bouncer),
            Share("B7", "フライ率", Flat, (_, y) => y.Ball.Class == BattedBallClass.Fly),
            Share("B8", "ライナー率", Hi, (_, y) => y.Ball.Class == BattedBallClass.Liner),
            B("B9", "内野フライ率", MetricFormat.Percent, Lo, x => MetricRaw.Ratio(
                x.Balls.Count(y => y.Ball.Class == BattedBallClass.Fly && Infield(y.Ball.FieldedBy)),
                x.Balls.Count(y => y.Ball.Class == BattedBallClass.Fly)), c => c.MinFlyBalls),
            Share("B10", "引っ張り率", Flat, (c, y) => PullDeg(y) > c.CenterHalfWidthDeg),
            Share("B11", "センター返し率", Flat, (c, y) => Math.Abs(y.Ball.BearingDeg) <= c.CenterHalfWidthDeg),
            Share("B12", "流し打ち率", Flat, (c, y) => PullDeg(y) < -c.CenterHalfWidthDeg),
            B("B13", "平均打球初速", MetricFormat.Decimal1, Hi, x => MetricRaw.Ratio(x.Balls.Sum(y => y.Ball.ExitVelocityKmh), x.Balls.Count), Bb),
            B("B14", "最高打球初速", MetricFormat.Decimal1, Hi,
                x => x.Balls.Count > 0 ? MetricRaw.Count(x.Balls.Max(y => y.Ball.ExitVelocityKmh)) : MetricRaw.Missing),
            B("B15", "平均打球角度", MetricFormat.Decimal1, Flat, x => MetricRaw.Ratio(x.Balls.Sum(y => y.Ball.LaunchAngleDeg), x.Balls.Count), Bb),
            Share("B16", "好角度率（Sweet Spot%）", Hi,
                (c, y) => y.Ball.LaunchAngleDeg >= c.SweetSpotMinDeg && y.Ball.LaunchAngleDeg <= c.SweetSpotMaxDeg),
            OfMax("B17", "芯で捉えた率（Squared-Up%）", Hi, (c, r) => r >= c.SquaredUpRatio),
        };
    }

    // ===== §4 打撃・選球眼（投手側は自分が投げた球について同じ式） =====

    private static IEnumerable<MetricDefinition> Discipline(bool pitcher)
    {
        IReadOnlyList<PitchEvent> All(MetricInputs x) => pitcher ? x.Thrown : x.Seen;
        // 打者に良い向きを渡す。投手側は逆になる。
        MetricDefinition D(string id, string name, MetricBaseline batter, Func<AnalyticsCoefficients, int> min, Func<MetricInputs, MetricRaw> f)
        {
            var b = !pitcher || batter == Flat ? batter : batter == Hi ? Lo : Hi;
            return pitcher ? P("P" + id, name, MetricFormat.Percent, b, f, min) : B(id, name, MetricFormat.Percent, b, f, min);
        }
        MetricRaw Of(IEnumerable<PitchEvent> den, Func<PitchEvent, bool> num)
        {
            var list = den.ToList();
            return MetricRaw.Ratio(list.Count(num), list.Count);
        }
        return new[]
        {
            D("C1", "スイング率", Flat, Pit, x => Of(All(x), MetricInputs.IsSwing)),
            D("C2", "ストライクゾーンのスイング率", Flat, Pit, x => Of(All(x).Where(x.InZone), MetricInputs.IsSwing)),
            D("C3", "ボール球のスイング率", Lo, Pit, x => Of(All(x).Where(p => !x.InZone(p)), MetricInputs.IsSwing)),
            D("C4", "コンタクト率", Hi, Swg, x => Of(All(x).Where(MetricInputs.IsSwing), MetricInputs.IsContact)),
            D("C5", "ストライクゾーンのコンタクト率", Hi, Swg, x => Of(All(x).Where(p => x.InZone(p) && MetricInputs.IsSwing(p)), MetricInputs.IsContact)),
            D("C6", "ボール球のコンタクト率", Hi, Swg, x => Of(All(x).Where(p => !x.InZone(p) && MetricInputs.IsSwing(p)), MetricInputs.IsContact)),
            D("C7", "空振り率", Lo, Pit, x => Of(All(x), p => p.Kind == PitchKind.SwingingStrike)),
            D("C8", "初球ストライク率", Flat, pitcher ? Bf : Pa, x => Of((pitcher ? x.Faced : x.Pas)
                .Where(pa => !pa.IntentionalWalk && pa.Pitches.Count > 0 && MetricInputs.IsCounted(pa.Pitches[0]))
                .Select(pa => pa.Pitches[0]), MetricInputs.IsStrike)),
            D("C9", "ゾーン率", Flat, Pit, x => Of(All(x), x.InZone)),
        };
    }

    // ===== §5 投手：基本成績 =====

    private static IEnumerable<MetricDefinition> PitcherBasic()
    {
        MetricDefinition N(string id, string name, MetricBaseline b, Func<PitchingCounts, double?> n, MetricFormat f = MetricFormat.Count)
            => P(id, name, f, b, x => MetricRaw.Count(n(x.Pitching)));
        // 9回換算＝×27÷アウト数（既存と同じ）。下限なし。
        MetricDefinition Per9(string id, string name, MetricBaseline b, Func<PitchingCounts, double?> n)
            => P(id, name, MetricFormat.Decimal2, b, x => n(x.Pitching) is { } v ? MetricRaw.Ratio(v, x.Pitching.Outs, 27.0) : MetricRaw.Missing);
        MetricDefinition Against(string id, string name, Func<PlateAppearanceEvent, bool> f)
            => P(id, name, MetricFormat.Rate, Lo, x => AvgOf(x.Faced.Where(f)), Bf);
        return new[]
        {
            N("D1", "登板", Hi, c => c.Games),
            Per9("D2", "防御率", Lo, c => c.EarnedRuns),
            N("D3", "投球回", Hi, c => c.Outs, MetricFormat.Innings),
            N("D4", "被安打", Lo, c => c.Hits),
            N("D5", "被本塁打", Lo, c => c.HomeRuns),
            N("D6", "与四死球", Lo, c => c.Walks + c.HitBatters),
            N("D7", "奪三振", Hi, c => c.StrikeOuts),
            Per9("D8", "奪三振率（9回）", Hi, c => c.StrikeOuts),
            P("D9", "奪三振割合", MetricFormat.Percent, Hi, x => MetricRaw.Ratio(x.Pitching.StrikeOuts, x.Pitching.BattersFaced), Bf),
            Against("D10", "被打率", _ => true),
            Against("D11", "右打者被打率", p => p.BatterSide == Handedness.Right),
            Against("D12", "左打者被打率", p => p.BatterSide == Handedness.Left),
            Per9("D13", "被安打率（9回）", Lo, c => c.Hits),
            P("D14", "WHIP", MetricFormat.Decimal2, Lo, x => MetricRaw.Ratio(x.Pitching.Hits + x.Pitching.Walks, x.Pitching.Outs, 3.0)),
            Per9("D15", "与四球率（9回）", Lo, c => c.Walks),
            Per9("D16", "被本塁打率（9回）", Lo, c => c.HomeRuns),
            // 失策出塁は記録にしか無く、失点はカウンタにしか無い＝両方が同じ試合を指すときだけ出す（混ぜると値が狂う）。
            P("D17", "残塁率（LOB%）", MetricFormat.Percent, Hi, x =>
            {
                var c = x.Pitching;
                if (c.Runs is not { } runs || !x.PitchingFullyRecorded) return MetricRaw.Missing;
                var on = c.Hits + c.Walks + c.HitBatters + x.Faced.Count(p => p.Result == PlateAppearanceResult.ReachedOnError);
                var den = on - x.Coefficients.LobHomeRunFactor * c.HomeRuns;
                var raw = MetricRaw.Ratio(on - runs, den, sample: c.BattersFaced);
                return raw with { Value = raw.Value is { } v ? Math.Min(1.0, Math.Max(0.0, v)) : (double?)null };
            }, Bf),
            P("D18", "守備に左右されない防御率（FIP）", MetricFormat.Decimal2, Lo, x =>
            {
                var (c, k) = (x.Pitching, x.Coefficients);
                var raw = MetricRaw.Ratio(
                    k.FipHomeRun * c.HomeRuns + k.FipWalk * (c.Walks + c.HitBatters) - k.FipStrikeOut * c.StrikeOuts,
                    c.Outs, 3.0, c.BattersFaced);
                return raw with { Value = raw.Value + k.FipConstant };
            }, Bf),
            P("G13P", "対戦相手の強さ", MetricFormat.Tier, Flat, x => MetricRaw.Ratio(x.PitchingOpponentTiers.Sum(), x.PitchingOpponentTiers.Count)),
        };
    }

    // ===== §6 投手：球質 =====

    private const double CmPerM = 100.0;

    /// <summary>横の変化[m]を投げ手側を＋にそろえる（物理層の＋は一塁側＝左投手の腕側）。</summary>
    private static double ArmSide(PitchEvent p) => p.PitcherThrows == Handedness.Left ? p.HorizontalBreakM : -p.HorizontalBreakM;

    private static MetricRaw Mean(MetricInputs x, Func<PitchEvent, double> f, double scale = 1.0)
        => MetricRaw.Ratio(x.Thrown.Sum(f), x.Thrown.Count, scale);

    private static MetricRaw Movement(MetricInputs x)
        => Mean(x, p => Math.Sqrt(p.VerticalBreakM * p.VerticalBreakM + p.HorizontalBreakM * p.HorizontalBreakM), CmPerM);

    private static IEnumerable<MetricDefinition> PitchQuality() => new[]
    {
        P("E1", "平均球速", MetricFormat.Decimal1, Hi, x => Mean(x, p => p.VelocityKmh), Pit),
        P("E4", "平均縦変化", MetricFormat.Decimal1, Flat, x => Mean(x, p => p.VerticalBreakM, CmPerM), Pit),
        P("E5", "平均横変化", MetricFormat.Decimal1, Flat, x => Mean(x, ArmSide, CmPerM), Pit),
        P("E9", "変化の大きさ", MetricFormat.Decimal1, Flat, Movement, Pit),
    };

    // ===== §7 球種別 =====

    private static IEnumerable<MetricDefinition> ByPitchType()
    {
        MetricDefinition T(string id, string name, MetricFormat f, MetricBaseline b, Func<MetricInputs, MetricRaw> compute,
            Func<AnalyticsCoefficients, int>? min = null) => new(id, name, MetricSubject.PitchType, f, b, compute, min);
        return new[]
        {
            T("F1", "投球数", MetricFormat.Count, Flat, x => MetricRaw.Count(x.Thrown.Count)),
            T("F2", "使用率", MetricFormat.Percent, Flat, x => MetricRaw.Ratio(x.Thrown.Count, x.AllThrown)),
            T("F3", "平均球速", MetricFormat.Decimal1, Hi, x => Mean(x, p => p.VelocityKmh), Typ),
            T("F4", "最高球速", MetricFormat.Decimal1, Hi,
                x => x.Thrown.Count > 0 ? MetricRaw.Count(x.Thrown.Max(p => p.VelocityKmh)) : MetricRaw.Missing),
            T("F6", "平均縦変化", MetricFormat.Decimal1, Flat, x => Mean(x, p => p.VerticalBreakM, CmPerM), Typ),
            T("F7", "平均横変化", MetricFormat.Decimal1, Flat, x => Mean(x, ArmSide, CmPerM), Typ),
            T("FE9", "変化の大きさ", MetricFormat.Decimal1, Flat, Movement, Typ),
            T("F8", "ストライク率", MetricFormat.Percent, Hi, x => MetricRaw.Ratio(x.Thrown.Count(MetricInputs.IsStrike), x.Thrown.Count), Typ),
            T("F9", "空振り率", MetricFormat.Percent, Hi,
                x => MetricRaw.Ratio(x.Thrown.Count(p => p.Kind == PitchKind.SwingingStrike), x.Thrown.Count), Typ),
            T("F10", "コンタクト率", MetricFormat.Percent, Lo,
                x => MetricRaw.Ratio(x.Thrown.Count(MetricInputs.IsContact), x.Thrown.Count(MetricInputs.IsSwing)), Typ),
            T("F11", "被打率", MetricFormat.Rate, Lo, x => AvgOf(x.Faced), Typ),
            T("F12", "被長打率", MetricFormat.Rate, Lo, x => Slg(BattingCounts.From(x.Faced)), Typ),
            T("F13", "被OPS", MetricFormat.Rate, Lo, x => Ops(BattingCounts.From(x.Faced)), Typ),
            T("F14", "奪三振率", MetricFormat.Percent, Hi,
                x => MetricRaw.Ratio(x.Faced.Count(p => p.Result == PlateAppearanceResult.Strikeout), x.Faced.Count), Typ),
        };
    }
}
