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
/// <para>載せないもの: エンジンに無い量（B17〜B21＝判断1）。E10 は F2 と同じ定義なので F2 だけを持つ。
/// E3・E6〜E8 は投手ごとの投げ方の定数（issue #1975）を記録の見出しの行から投げた球ごとに引いて平均する（E2 と同じ形）。
/// 回転数（E2・F5）は記録の値（見出しの投手×球種の行）を投げた球ごとに引いて平均する（2026-12-03 オーナー決定・issue #1976）。</para>
/// <para>隠し能力の主指標のための追加（2026-12-05 オーナー承認・親 issue #2043）: 投手の被打球（PB1〜PB9・PB13・PB15・PB16＝打者側 B と同じ式で
/// 打たれた打球を数える）と、回転あたりの変化量（E11・F15）。切り口で絞った指標は <see cref="MetricKeys"/> のキーで引く。</para>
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
    private static readonly Func<AnalyticsCoefficients, int> Ooz = c => c.MinOutOfZonePitches;
    private const MetricBaseline Hi = MetricBaseline.HigherIsBetter, Lo = MetricBaseline.LowerIsBetter, Flat = MetricBaseline.None;

    // 静的フィールドの初期化は書いた順＝Default は下限の定義より後に置く。
    public static readonly MetricCatalog Default = new(Build());

    private static IEnumerable<MetricDefinition> Build()
        => BatterBasic().Concat(BattedBall(pitcher: false)).Concat(Discipline(pitcher: false))
            .Concat(PitcherBasic()).Concat(Discipline(pitcher: true)).Concat(BattedBall(pitcher: true)).Concat(PitchQuality()).Concat(ByPitchType())
            .Concat(Fielding());

    private static MetricDefinition B(string id, string name, string text, MetricFormat f, MetricBaseline b,
        Func<MetricInputs, MetricRaw> compute, Func<AnalyticsCoefficients, int>? min = null)
        => new(id, name, text, MetricSubject.Batter, f, b, compute, min);

    private static MetricDefinition P(string id, string name, string text, MetricFormat f, MetricBaseline b,
        Func<MetricInputs, MetricRaw> compute, Func<AnalyticsCoefficients, int>? min = null)
        => new(id, name, text, MetricSubject.Pitcher, f, b, compute, min);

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
        MetricDefinition N(string id, string name, string text, MetricBaseline b, Func<BattingCounts, double?> n)
            => B(id, name, text, MetricFormat.Count, b, x => MetricRaw.Count(n(x.Batting)));
        return new[]
        {
            N("A1", "試合数", "打席に立った試合の数", Hi, c => c.Games),
            N("A2", "打席", "完了した打席の数", Hi, c => c.PlateAppearances),
            N("A3", "打数", "打席から四死球・犠打・犠飛を除いた数", Hi, c => c.AtBats),
            N("A4", "安打", "単打・二塁打・三塁打・本塁打の合計", Hi, c => c.Hits),
            N("A5", "二塁打", "二塁打の数", Hi, c => c.Doubles),
            N("A6", "三塁打", "三塁打の数", Hi, c => c.Triples),
            N("A7", "本塁打", "本塁打の数", Hi, c => c.HomeRuns),
            N("A8", "打点", "自分の打席で入れた得点の数", Hi, c => c.Rbi),
            N("A9", "得点", "本人が生還した数", Hi, c => c.Runs),
            N("A10", "四死球", "四球と死球の合計", Hi, c => c.Walks + c.HitByPitches),
            N("A11", "三振", "三振の数", Lo, c => c.StrikeOuts),
            B("A12", "打率 AVG", "打数のうち安打になった割合", MetricFormat.Rate, Hi, x => Avg(x.Batting), Pa),
            B("A13", "出塁率 OBP", "安打・四死球で出塁した割合", MetricFormat.Rate, Hi, x => Obp(x.Batting), Pa),
            B("A14", "長打率 SLG", "1打数あたりの塁打数", MetricFormat.Rate, Hi, x => Slg(x.Batting), Pa),
            B("A15", "OPS", "出塁率と長打率の合計", MetricFormat.Rate, Hi, x => Ops(x.Batting), Pa),
            // 記録が始まる前の申告敬遠は数えられない＝0として扱う。
            B("A16", "BB%", "打席のうち四球だった割合（申告敬遠を除く）", MetricFormat.Percent, Flat, x =>
            {
                var ibb = x.Pas.Count(p => p.IntentionalWalk);
                return MetricRaw.Ratio(x.Batting.Walks - ibb, x.Batting.PlateAppearances - ibb);
            }, Pa),
            B("A17", "K%", "打席のうち三振だった割合", MetricFormat.Percent, Lo, x => MetricRaw.Ratio(x.Batting.StrikeOuts, x.Batting.PlateAppearances), Pa),
            B("A18", "BB/K", "三振1つあたりの四球の数", MetricFormat.Decimal2, Flat,
                x => MetricRaw.Ratio(x.Batting.Walks, x.Batting.StrikeOuts, sample: x.Batting.PlateAppearances), Pa),
            B("A19", "ISO", "長打だけの力（長打率から打率を引いた値）", MetricFormat.Rate, Hi,
                x => MetricRaw.Ratio(x.Batting.TotalBases - x.Batting.Hits, x.Batting.AtBats), Pa),
            B("A20", "BABIP", "本塁打を除くインプレー打球が安打になった割合", MetricFormat.Rate, Hi, x => MetricRaw.Ratio(x.Batting.Hits - x.Batting.HomeRuns,
                x.Batting.AtBats - x.Batting.StrikeOuts - x.Batting.HomeRuns + x.Batting.SacrificeFlies), Pa),
            B("A21", "得点圏打率", "走者が二塁か三塁にいる打席の打率", MetricFormat.Rate, Flat, x => AvgOf(x.Pas.Where(p => p.BaseSecondBefore || p.BaseThirdBefore)), Pa),
            B("A22", "対右投手打率", "右投手との打席の打率", MetricFormat.Rate, Hi, x => AvgOf(x.Pas.Where(p => p.PitcherThrows == Handedness.Right)), Pa),
            B("A23", "対左投手打率", "左投手との打席の打率", MetricFormat.Rate, Flat, x => AvgOf(x.Pas.Where(p => p.PitcherThrows == Handedness.Left)), Pa),
            N("A27", "犠打", "犠牲バントの数", Hi, c => c.SacrificeHits),
            N("A28", "犠飛", "犠牲フライの数", Hi, c => c.SacrificeFlies),
            N("A29", "四球", "選んだ四球の数（申告敬遠を含む）", Hi, c => c.Walks),
            N("A30", "死球", "受けた死球の数", Hi, c => c.HitByPitches),
            N("A24SB", "盗塁", "盗塁に成功した数", Hi, c => c.StolenBases),
            N("A24CS", "盗塁死", "盗塁に失敗した数", Lo, c => c.CaughtStealing),
            B("A25", "盗塁成功率 SB%", "盗塁を試みたうち成功した割合", MetricFormat.Percent, Hi,
                x => MetricRaw.Ratio(x.Batting.StolenBases, x.Batting.StolenBases + x.Batting.CaughtStealing)),
            B("A26", "失策数", "失策の数", MetricFormat.Count, Lo, x => MetricRaw.Count(x.Errors)),
            B("G13B", "対戦相手強度", "打席ごとに見た相手校の強さの平均", MetricFormat.Tier, Flat, x => MetricRaw.Ratio(x.BattingOpponentTiers.Sum(), x.BattingOpponentTiers.Count)),
        };
    }

    // ===== §3 野手：打球品質 =====

    private static bool Infield(FieldPosition? p)
        => p is FieldPosition.Pitcher or FieldPosition.Catcher or FieldPosition.FirstBase or FieldPosition.SecondBase
            or FieldPosition.ThirdBase or FieldPosition.Shortstop;

    /// <summary>引っ張り側へ何度か（＋＝引っ張り・−＝流し）。右打席の引っ張りは左翼側（方位角が負）。</summary>
    private static double PullDeg((BattedBallEvent Ball, Handedness Side) x)
        => x.Side.IsLeftSide() ? x.Ball.BearingDeg : -x.Ball.BearingDeg;

    /// <summary>
    /// 打球の指標。投手側（<paramref name="pitcher"/>）は打たれた打球について同じ式で出す＝番号の頭に P・名称の頭に「被」
    /// （2026-12-05 オーナー承認・親 issue #2043。投手の能力の主指標＝被 GB%・被 EV など）。
    /// 投手側に作らないもの: 方向（B10〜B12＝向きは打者が決める・投手の能力の主指標にしない）と Max EV（B14＝1球の外れ値）。
    /// 投手側の順位の向きは、能力で決まる分（平均的なチームの20試合）が0.10以上のものだけ付ける＝被LD%・被IFFB%・被Sweet Spot% は優劣なし（設計書24 §3.2）。
    /// </summary>
    private static IEnumerable<MetricDefinition> BattedBall(bool pitcher)
    {
        IReadOnlyList<(BattedBallEvent Ball, Handedness Side)> Of(MetricInputs x) => pitcher ? x.FacedBalls : x.Balls;
        // 打者に良い向き（batter）と投手に良い向き（pitcherSide）を別に書く（被 IFFB% は打者で優劣なし・投手で高いほど良い）。
        MetricDefinition Def(string id, string name, string batterText, string pitcherText, MetricFormat f, MetricBaseline batter, MetricBaseline pitcherSide,
            Func<MetricInputs, MetricRaw> compute, Func<AnalyticsCoefficients, int>? min = null)
            => pitcher ? P("P" + id, "被" + name, pitcherText, f, pitcherSide, compute, min) : B(id, name, batterText, f, batter, compute, min);
        MetricDefinition Share(string id, string name, string batterText, string pitcherText, MetricBaseline b, MetricBaseline pb,
            Func<AnalyticsCoefficients, (BattedBallEvent Ball, Handedness Side), bool> hit)
            => Def(id, name, batterText, pitcherText, MetricFormat.Percent, b, pb, x => MetricRaw.Ratio(Of(x).Count(y => hit(x.Coefficients, y)), Of(x).Count), Bb);
        // 満初速の分からない打球（通常のコンタクト以外）は、分子にも分母にも入れない。投手側も打った打者の満初速と比べる。
        MetricDefinition OfMax(string id, string name, string batterText, string pitcherText, Func<AnalyticsCoefficients, double, bool> hit)
            => Def(id, name, batterText, pitcherText, MetricFormat.Percent, Flat, Flat, x =>
            {
                var ratios = Of(x).Where(y => y.Ball.MaxExitVelocityKmh is > 0)
                    .Select(y => y.Ball.ExitVelocityKmh / y.Ball.MaxExitVelocityKmh!.Value).ToList();
                return MetricRaw.Ratio(ratios.Count(r => hit(x.Coefficients, r)), ratios.Count);
            }, Bb);
        var shared = new[]
        {
            OfMax("B1", "Hard%", "自分の力を出し切れた強い打球の割合", "打者に力を出し切られた強い打球の割合", (c, r) => r >= c.HardMinRatio),
            OfMax("B2", "Med%", "中くらいに捉えた打球の割合", "中くらいに捉えられた打球の割合", (c, r) => r >= c.SoftMaxRatio && r < c.HardMinRatio),
            OfMax("B3", "Soft%", "捉え損ねた弱い打球の割合", "打者に捉え損ねさせた弱い打球の割合", (c, r) => r < c.SoftMaxRatio),
            Share("B4", "Hard-Hit%", "長打になり得る速さに届いた打球の割合", "打たれた打球のうち、長打になり得る速さに届いた割合", Hi, Lo,
                (c, y) => y.Ball.ExitVelocityKmh >= c.HardHitMinKmh),
            Share("B5", "Barrel%", "初速と角度の両方がそろった最良の打球の割合", "打たれた打球のうち、初速と角度の両方がそろった最良の打球の割合", Hi, Lo,
                (c, y) => c.IsBarrel(y.Ball.ExitVelocityKmh, y.Ball.LaunchAngleDeg)),
            Share("B6", "GB%", "打球のうちゴロの割合", "打たれた打球のうちゴロの割合", Flat, Flat,
                (_, y) => y.Ball.Class is BattedBallClass.Grounder or BattedBallClass.Bouncer),
            Share("B7", "FB%", "打球のうちフライの割合（内野フライを含む）", "打たれた打球のうちフライの割合（内野フライを含む）", Flat, Flat,
                (_, y) => y.Ball.Class == BattedBallClass.Fly),
            Share("B8", "LD%", "打球のうちライナーの割合", "打たれた打球のうちライナーの割合", Hi, Flat, (_, y) => y.Ball.Class == BattedBallClass.Liner),
            Def("B9", "IFFB%", "フライのうち内野フライの割合", "打たれたフライのうち内野フライの割合", MetricFormat.Percent, Flat, Flat, x => MetricRaw.Ratio(
                Of(x).Count(y => y.Ball.Class == BattedBallClass.Fly && Infield(y.Ball.FieldedBy)),
                Of(x).Count(y => y.Ball.Class == BattedBallClass.Fly)), c => c.MinFlyBalls),
        };
        var batterOnly = pitcher ? Array.Empty<MetricDefinition>() : new[]
        {
            Share("B10", "Pull%", "引っ張った打球の割合", "", Flat, Flat, (c, y) => PullDeg(y) > c.CenterHalfWidthDeg),
            Share("B11", "Center%", "センター方向へ打った打球の割合", "", Flat, Flat, (c, y) => Math.Abs(y.Ball.BearingDeg) <= c.CenterHalfWidthDeg),
            Share("B12", "Oppo%", "流した打球の割合", "", Flat, Flat, (c, y) => PullDeg(y) < -c.CenterHalfWidthDeg),
        };
        var tail = new List<MetricDefinition>
        {
            Def("B13", "Exit Velocity", "打球の初速の平均（km/h）", "打たれた打球の初速の平均（km/h）", MetricFormat.Decimal1, Hi, Lo,
                x => MetricRaw.Ratio(Of(x).Sum(y => y.Ball.ExitVelocityKmh), Of(x).Count), Bb),
        };
        if (!pitcher)
            tail.Add(B("B14", "Max EV", "打球の初速の最高（km/h）", MetricFormat.Decimal1, Hi,
                x => x.Balls.Count > 0 ? MetricRaw.Count(x.Balls.Max(y => y.Ball.ExitVelocityKmh)) : MetricRaw.Missing));
        tail.Add(Def("B15", "Launch Angle", "打球の角度の平均（度）", "打たれた打球の角度の平均（度）", MetricFormat.Decimal1, Flat, Flat,
            x => MetricRaw.Ratio(Of(x).Sum(y => y.Ball.LaunchAngleDeg), Of(x).Count), Bb));
        tail.Add(Share("B16", "Sweet Spot%", "安打になりやすい角度に上がった打球の割合", "打たれた打球のうち、安打になりやすい角度に上がった割合", Hi, Flat,
            (c, y) => y.Ball.LaunchAngleDeg >= c.SweetSpotMinDeg && y.Ball.LaunchAngleDeg <= c.SweetSpotMaxDeg));
        return shared.Concat(batterOnly).Concat(tail);
    }

    // ===== §4 打撃・選球眼（投手側は自分が投げた球について同じ式） =====

    private static IEnumerable<MetricDefinition> Discipline(bool pitcher)
    {
        IReadOnlyList<PitchEvent> All(MetricInputs x) => pitcher ? x.Thrown : x.Seen;
        // 打者に良い向きを渡す。投手側は逆になる。
        MetricDefinition D(string id, string name, string batterText, string pitcherText, MetricBaseline batter, Func<AnalyticsCoefficients, int> min, Func<MetricInputs, MetricRaw> f)
        {
            // 投手のボール球のスイング率は能力で決まる分が小さい（issue #1911）＝順位を出さない。
            var b = pitcher && id == "C3" ? Flat : !pitcher || batter == Flat ? batter : batter == Hi ? Lo : Hi;
            return pitcher ? P("P" + id, name, pitcherText, MetricFormat.Percent, b, f, min) : B(id, name, batterText, MetricFormat.Percent, b, f, min);
        }
        MetricRaw Of(IEnumerable<PitchEvent> den, Func<PitchEvent, bool> num)
        {
            var list = den.ToList();
            return MetricRaw.Ratio(list.Count(num), list.Count);
        }
        return new[]
        {
            D("C1", "Swing%", "投球に対して振った割合", "投げた球を振られた割合", Flat, Pit, x => Of(All(x), MetricInputs.IsSwing)),
            D("C2", "Z-Swing%", "ゾーン内の球を振った割合", "ゾーン内の球を振られた割合", Flat, Pit, x => Of(All(x).Where(x.InZone), MetricInputs.IsSwing)),
            D("C3", "O-Swing%", "ゾーン外の球を振った割合", "ゾーン外の球を振られた割合", Lo, Pit, x => Of(All(x).Where(p => !x.InZone(p)), MetricInputs.IsSwing)),
            D("C4", "Contact%", "振った球に当てた割合", "振られた球に当てられた割合", Hi, Swg, x => Of(All(x).Where(MetricInputs.IsSwing), MetricInputs.IsContact)),
            D("C5", "Z-Contact%", "ゾーン内で振った球に当てた割合", "ゾーン内で振られた球に当てられた割合", Hi, Swg, x => Of(All(x).Where(p => x.InZone(p) && MetricInputs.IsSwing(p)), MetricInputs.IsContact)),
            D("C6", "O-Contact%", "ゾーン外で振った球に当てた割合", "ゾーン外で振られた球に当てられた割合", Hi, Swg, x => Of(All(x).Where(p => !x.InZone(p) && MetricInputs.IsSwing(p)), MetricInputs.IsContact)),
            D("C7", "SwStr%", "全投球のうち空振りした割合", "全投球のうち空振りを取った割合", Lo, Pit, x => Of(All(x), p => p.Kind == PitchKind.SwingingStrike)),
            D("C8", "F-Strike%", "初球がストライクだった打席の割合", "初球がストライクだった対戦打者の割合", Flat, pitcher ? Bf : Pa, x => Of((pitcher ? x.Faced : x.Pas)
                .Where(pa => !pa.IntentionalWalk && pa.Pitches.Count > 0 && MetricInputs.IsCounted(pa.Pitches[0]) && MetricInputs.FirstPitchIsOf(pa, x.PlayerId, pitcher))
                .Select(pa => pa.Pitches[0]), MetricInputs.IsStrike)),
            D("C9", "Zone%", "投球のうちゾーン内に来た割合", "投球のうちゾーン内に投げた割合", Flat, Pit, x => Of(All(x), x.InZone)),
            // 初球スイング率（issue #2046・2026-12-07 オーナー承認）: 積極性（隠し能力）の主指標。分母は C8 と同じ（申告敬遠を除く・初球が投げられた打席）。
            D("C10", "1st-Swing%", "打席の初球を振った割合", "打席の初球を振られた割合", Flat, pitcher ? Bf : Pa, x => Of((pitcher ? x.Faced : x.Pas)
                .Where(pa => !pa.IntentionalWalk && pa.Pitches.Count > 0 && MetricInputs.IsCounted(pa.Pitches[0]) && MetricInputs.FirstPitchIsOf(pa, x.PlayerId, pitcher))
                .Select(pa => pa.Pitches[0]), MetricInputs.IsSwing)),
        };
    }

    // ===== §5 投手：基本成績 =====

    private static IEnumerable<MetricDefinition> PitcherBasic()
    {
        MetricDefinition N(string id, string name, string text, MetricBaseline b, Func<PitchingCounts, double?> n, MetricFormat f = MetricFormat.Count)
            => P(id, name, text, f, b, x => MetricRaw.Count(n(x.Pitching)));
        // 9回換算＝×27÷アウト数（既存と同じ）。下限なし。
        MetricDefinition Per9(string id, string name, string text, MetricBaseline b, Func<PitchingCounts, double?> n)
            => P(id, name, text, MetricFormat.Decimal2, b, x => n(x.Pitching) is { } v ? MetricRaw.Ratio(v, x.Pitching.Outs, 27.0) : MetricRaw.Missing);
        MetricDefinition Against(string id, string name, string text, MetricBaseline b, Func<PlateAppearanceEvent, bool> f)
            => P(id, name, text, MetricFormat.Rate, b, x => AvgOf(x.Faced.Where(f)), Bf);
        return new[]
        {
            N("D1", "登板数", "登板した試合の数", Hi, c => c.Games),
            Per9("D2", "防御率", "9回あたりの自責点", Lo, c => c.EarnedRuns),
            N("D3", "投球回", "投げた回の数", Hi, c => c.Outs, MetricFormat.Innings),
            N("D4", "被安打", "打たれた安打の数", Lo, c => c.Hits),
            N("D5", "被本塁打", "打たれた本塁打の数", Lo, c => c.HomeRuns),
            N("D6", "四死球", "与えた四球と死球の合計", Lo, c => c.Walks + c.HitBatters),
            N("D7", "奪三振", "奪った三振の数", Hi, c => c.StrikeOuts),
            Per9("D8", "K/9", "9回あたりの奪三振", Hi, c => c.StrikeOuts),
            P("D9", "K%", "対戦した打者のうち三振を奪った割合", MetricFormat.Percent, Hi, x => MetricRaw.Ratio(x.Pitching.StrikeOuts, x.Pitching.BattersFaced), Bf),
            Against("D10", "被打率", "打者に打たれた打率", Lo, _ => true),
            Against("D11", "右打者被打率", "右打席の打者に打たれた打率", Flat, p => p.BatterSide == Handedness.Right),
            Against("D12", "左打者被打率", "左打席の打者に打たれた打率", Flat, p => p.BatterSide == Handedness.Left),
            Per9("D13", "被安打率 H/9", "9回あたりに打たれた安打", Lo, c => c.Hits),
            P("D14", "WHIP", "1回あたりに安打と四球で出した走者", MetricFormat.Decimal2, Lo, x => MetricRaw.Ratio(x.Pitching.Hits + x.Pitching.Walks, x.Pitching.Outs, 3.0)),
            Per9("D15", "BB/9", "9回あたりに与えた四球（死球は含まない）", Lo, c => c.Walks),
            Per9("D16", "HR/9", "9回あたりに打たれた本塁打", Flat, c => c.HomeRuns),
            // 失策出塁は記録にしか無い＝全部を記録の試合から数える（全期間のカウンタと混ぜると値が狂う）。
            P("D17", "LOB%", "出した走者を還さなかった割合", MetricFormat.Percent, Flat, x =>
            {
                var c = x.RecordedPitching;
                if (c.Runs is not { } runs) return MetricRaw.Missing;
                var on = c.Hits + c.Walks + c.HitBatters + x.Faced.Count(p => p.Result == PlateAppearanceResult.ReachedOnError);
                var den = on - x.Coefficients.LobHomeRunFactor * c.HomeRuns;
                var raw = MetricRaw.Ratio(on - runs, den, sample: c.BattersFaced);
                return raw with { Value = raw.Value is { } v ? Math.Min(1.0, Math.Max(0.0, v)) : (double?)null };
            }, Bf),
            P("D18", "FIP", "三振・四死球・本塁打だけで見た、守備に左右されない失点の目安", MetricFormat.Decimal2, Lo, x =>
            {
                var (c, k) = (x.Pitching, x.Coefficients);
                var raw = MetricRaw.Ratio(
                    k.FipHomeRun * c.HomeRuns + k.FipWalk * (c.Walks + c.HitBatters) - k.FipStrikeOut * c.StrikeOuts,
                    c.Outs, 3.0, c.BattersFaced);
                return raw with { Value = raw.Value + k.FipConstant };
            }, Bf),
            N("D19", "先発数", "先発として投げた試合の数", Hi, c => c.GamesStarted),
            N("D20", "与四球", "与えた四球の数（申告敬遠を含む）", Lo, c => c.Walks),
            N("D21", "与死球", "与えた死球の数", Lo, c => c.HitBatters),
            P("G13P", "対戦相手強度", "対戦打者ごとに見た相手校の強さの平均", MetricFormat.Tier, Flat, x => MetricRaw.Ratio(x.PitchingOpponentTiers.Sum(), x.PitchingOpponentTiers.Count)),
        };
    }

    // ===== §6 投手：球質 =====

    private const double CmPerM = 100.0;

    /// <summary>横の変化[m]を投げ手側を＋にそろえる（物理層の＋は一塁側＝左投手の腕側）。</summary>
    private static double ArmSide(PitchEvent p) => MetricInputs.ArmSideBreakM(p);

    private static MetricRaw Mean(MetricInputs x, Func<PitchEvent, double> f, double scale = 1.0)
        => MetricRaw.Ratio(x.Thrown.Sum(f), x.Thrown.Count, scale);

    private static MetricRaw Movement(MetricInputs x)
        => Mean(x, p => Math.Sqrt(p.VerticalBreakM * p.VerticalBreakM + p.HorizontalBreakM * p.HorizontalBreakM), CmPerM);

    /// <summary>回転数の平均。回転数は試合の見出しにあり、行の無い球は分母に入れない（投げていない投手は「なし」）。</summary>
    private static MetricRaw MeanSpin(MetricInputs x)
        => MetricRaw.Ratio(x.ThrownSpinRpm.Sum(), x.ThrownSpinRpm.Count);

    /// <summary>
    /// 回転数1000あたりの変化の大きさ[cm]（E11・F15）＝変化の大きさの合計÷回転数の合計×1000。回転数の行がある球だけ（分子も分母も同じ球）。
    /// 下限は球の数で判定する。フォークは回転が少なく大きく出る＝球種をまたいで比べない（F15 で同じ球種どうし）。
    /// </summary>
    private static MetricRaw MovementPerSpin(MetricInputs x)
    {
        var moveM = x.ThrownSpins.Sum(s => Math.Sqrt(s.Pitch.VerticalBreakM * s.Pitch.VerticalBreakM + s.Pitch.HorizontalBreakM * s.Pitch.HorizontalBreakM));
        return MetricRaw.Ratio(moveM, x.ThrownSpins.Sum(s => s.Rpm), CmPerM * 1000.0, sample: x.ThrownSpins.Count);
    }

    /// <summary>投げ方の行がある投げた球で平均する（<paramref name="fastballOnly"/> はストレートだけ＝E3）。行の無い球は分母に入れない。</summary>
    private static MetricRaw MeanRelease(MetricInputs x, Func<PitcherReleaseLine, double> f, bool fastballOnly = false)
    {
        var rows = x.ThrownReleases.Where(r => !fastballOnly || r.Pitch.Type == PitchType.Fastball).ToList();
        return MetricRaw.Ratio(rows.Sum(r => f(r.Release)), rows.Count);
    }

    /// <summary>
    /// 縦外れ率（E12・制球の形 #2057 の主指標・2026-12-06 オーナー承認）＝ゾーン外の投球のうち、左右はゾーンの幅の中で
    /// 上か下に外れた球の割合。四隅の外（左右も上下も外れた球）は分母にだけ入る。ピッチアウトは投げた球（R4）に入らない。
    /// </summary>
    private static MetricRaw VerticalMissShare(MetricInputs x)
    {
        int balls = 0, vertical = 0;
        foreach (var p in x.Thrown)
        {
            if (x.InZone(p)) continue;
            balls++;
            if (Math.Abs(p.LocationX) <= x.Zone.HalfWidthM) vertical++;
        }
        return MetricRaw.Ratio(vertical, balls);
    }

    private static IEnumerable<MetricDefinition> PitchQuality() => new[]
    {
        P("E1", "Velocity", "投げた球の平均球速（km/h）", MetricFormat.Decimal1, Hi, x => Mean(x, p => p.VelocityKmh), Pit),
        P("E2", "Spin Rate", "投げた球の平均回転数（rpm）", MetricFormat.Integer, Flat, MeanSpin, Pit),
        P("E3", "Spin Direction", "ストレートの回転の向き（投手の後ろから見た時計・12:00＝真のバックスピン）", MetricFormat.Clock, Flat,
            x => MeanRelease(x, r => r.FastballClockDeg, fastballOnly: true), Pit),
        P("E4", "Vertical Break", "縦の変化量の平均（cm・無回転の球との差）", MetricFormat.Decimal1, Flat, x => Mean(x, p => p.VerticalBreakM, CmPerM), Pit),
        P("E5", "Horizontal Break", "横の変化量の平均（cm・投げ手側が＋）", MetricFormat.Decimal1, Flat, x => Mean(x, ArmSide, CmPerM), Pit),
        P("E6", "Extension", "投球板からリリースまでの距離（m）", MetricFormat.Decimal2, Flat, x => MeanRelease(x, r => r.ExtensionM), Pit),
        P("E7", "Release Height", "リリースの高さ（m）", MetricFormat.Decimal2, Flat, x => MeanRelease(x, r => r.HeightM), Pit),
        P("E8", "Release Side", "リリースの横位置（m・投げ手側が＋）", MetricFormat.Decimal2, Flat, x => MeanRelease(x, r => r.SideM), Pit),
        P("E9", "Pitch Movement", "縦横を合わせた変化の大きさの平均（cm）", MetricFormat.Decimal1, Flat, Movement, Pit),
        P("E11", "Movement / Spin", "回転数1000あたりの変化の大きさ（cm）", MetricFormat.Decimal1, Flat, MovementPerSpin, Pit),
        P("E12", "縦外れ率", "ボールのうち、ゾーンの上か下に外れた割合", MetricFormat.Percent, Flat, VerticalMissShare, Ooz),
    };

    // ===== §3.3 守備（守備の内訳の主指標・issue #2071・2026-12-08 オーナー承認。画面に出すかは別に決める） =====

    // 下限はメソッドで持つ（静的フィールドだと Default より後に初期化され null になる）。
    private static int Fld(AnalyticsCoefficients c) => c.MinFieldingPlays;
    private static int Dpc(AnalyticsCoefficients c) => c.MinDoublePlayChances;
    private static int Sba(AnalyticsCoefficients c) => c.MinStealAttempts;
    private static int Edg(AnalyticsCoefficients c) => c.MinEdgeTakes;

    private static MetricDefinition D(string id, string name, string text, MetricFormat f, MetricBaseline b,
        Func<MetricInputs, MetricRaw> compute, Func<AnalyticsCoefficients, int>? min = null)
        => new(id, name, text, MetricSubject.Fielder, f, b, compute, min);

    private static bool IsInfieldPosition(FieldPosition? p)
        => p is FieldPosition.Pitcher or FieldPosition.FirstBase or FieldPosition.SecondBase or FieldPosition.ThirdBase or FieldPosition.Shortstop;
    private static bool IsOutfieldPosition(FieldPosition? p)
        => p is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField;
    private static bool IsGround(BattedBallEvent b) => b.Class is BattedBallClass.Grounder or BattedBallClass.Bouncer;

    /// <summary>難しい打球（H1・H2）: 担当の打球のうち、平均的な野手での余裕が ±閾値以内。内野＝ゴロ、外野＝フライ・ライナー。</summary>
    private static IEnumerable<(PlateAppearanceEvent Pa, BattedBallEvent Ball)> HardPlays(MetricInputs x, bool infield)
        => x.Responsible.Where(r => Math.Abs(r.Ball.AverageMarginSeconds!.Value) <= x.Coefficients.HardPlayMarginSeconds
            && (infield ? IsInfieldPosition(r.Ball.ResponsibleBy) && IsGround(r.Ball)
                        : IsOutfieldPosition(r.Ball.ResponsibleBy) && !IsGround(r.Ball)));

    /// <summary>本人がアウトにしたか（処理した野手が本人で、打席がアウトで終わった）。</summary>
    private static MetricRaw OutRate(MetricInputs x, IEnumerable<(PlateAppearanceEvent Pa, BattedBallEvent Ball)> plays)
    {
        int n = 0, outs = 0;
        foreach (var (_, b) in plays)
        {
            n++;
            if (b.Result == PlateAppearanceResult.InPlayOut && b.FielderId == x.PlayerId) outs++;
        }
        return MetricRaw.Ratio(outs, n);
    }

    private static IEnumerable<(PlateAppearanceEvent Pa, BattedBallEvent Ball)> InfieldGroundersHandled(MetricInputs x)
        => x.Handled.Where(h => IsInfieldPosition(h.Ball.FieldedBy) && IsGround(h.Ball));

    private static IEnumerable<MetricDefinition> Fielding() => new[]
    {
        D("H1", "難しい打球のアウト率（内野）", "平均的な野手で際どいゴロ（余裕 ±0.3秒）を自分でアウトにした割合", MetricFormat.Percent, Hi,
            x => OutRate(x, HardPlays(x, infield: true)), Fld),
        D("H2", "難しい打球のアウト率（外野）", "平均的な野手で際どいフライ・ライナー（余裕 ±0.3秒）を自分で捕った割合", MetricFormat.Percent, Hi,
            x => OutRate(x, HardPlays(x, infield: false)), Fld),
        D("H3", "強い打球の処理率", "難しい打球のうち、初速150km/h以上の打球をアウトにした割合", MetricFormat.Percent, Hi,
            x => OutRate(x, HardPlays(x, infield: true).Concat(HardPlays(x, infield: false))
                .Where(r => r.Ball.ExitVelocityKmh >= x.Coefficients.StrongBallMinKmh)), Fld),
        D("H4", "高いフライの処理率", "外野の難しい打球のうち、滞空4秒以上のフライを捕った割合", MetricFormat.Percent, Hi,
            x => OutRate(x, HardPlays(x, infield: false).Where(r => r.Ball.HangTimeSeconds >= x.Coefficients.HighFlyMinHangSeconds)), Fld),
        D("H5", "併殺完成率", "一塁に走者がいて2アウト未満で自分が処理したゴロのうち、併殺にした割合", MetricFormat.Percent, Hi,
            x =>
            {
                var chances = InfieldGroundersHandled(x).Where(h => h.Pa.BaseFirstBefore && h.Pa.OutsBefore < 2).ToList();
                return MetricRaw.Ratio(chances.Count(h => h.Pa.DoublePlay), chances.Count);
            }, Dpc),
        D("H6", "内野安打を許した率", "自分が処理した内野ゴロのうち、内野安打になった割合", MetricFormat.Percent, Lo,
            x =>
            {
                var grounders = InfieldGroundersHandled(x).ToList();
                return MetricRaw.Ratio(grounders.Count(h => h.Ball.Result == PlateAppearanceResult.Single), grounders.Count);
            }, Fld),
        D("H7", "盗塁阻止率", "捕手のときに受けた盗塁の企図のうち、刺した割合", MetricFormat.Percent, Hi,
            x => MetricRaw.Ratio(x.CaughtStealingByCatcher, x.StealAttemptsAgainst), Sba),
        // フレーミング（捕手の隠し能力・issue #2072・2026-12-10 オーナー決定）の主指標。分母は捕手のときに受けた、縁から ±帯の見送り
        // （球審が確率で判定した球＝記録の確率が null でない球）。帯の幅はエンジンの1か所（batting: umpire_edge_band_m）で、記録はその印を写す。
        D("H8", "EdgeStrikeRate", "捕手のときに受けた、ゾーンの縁の近く（±5cm）の見逃しのうち、ストライクと判定された割合", MetricFormat.Percent, Hi,
            x =>
            {
                var edge = x.Received.Where(p => p.EdgeStrikeProbability is not null).ToList();
                return MetricRaw.Ratio(edge.Count(p => p.Kind == PitchKind.CalledStrike), edge.Count);
            }, Edg),
    };

    // ===== §7 球種別 =====

    private static IEnumerable<MetricDefinition> ByPitchType()
    {
        MetricDefinition T(string id, string name, string text, MetricFormat f, MetricBaseline b, Func<MetricInputs, MetricRaw> compute,
            Func<AnalyticsCoefficients, int>? min = null, string? allPitchesText = null)
            => new(id, name, text, MetricSubject.PitchType, f, b, compute, min, allPitchesText);
        return new[]
        {
            T("F1", "投球数", "この球種を投げた数", MetricFormat.Count, Flat, x => MetricRaw.Count(x.Thrown.Count)),
            T("F2", "使用率", "全投球のうちこの球種の割合", MetricFormat.Percent, Flat, x => MetricRaw.Ratio(x.Thrown.Count, x.AllThrown)),
            T("F3", "平均球速", "この球種の平均球速（km/h）", MetricFormat.Decimal1, Hi, x => Mean(x, p => p.VelocityKmh), Typ),
            T("F4", "最高球速", "この球種の最高球速（km/h）", MetricFormat.Decimal1, Hi,
                x => x.Thrown.Count > 0 ? MetricRaw.Count(x.Thrown.Max(p => p.VelocityKmh)) : MetricRaw.Missing),
            T("F5", "平均回転数", "この球種の平均回転数（rpm）", MetricFormat.Integer, Flat, MeanSpin, Typ),
            T("F6", "平均縦変化", "この球種の縦の変化量の平均（cm・無回転の球との差）", MetricFormat.Decimal1, Flat, x => Mean(x, p => p.VerticalBreakM, CmPerM), Typ),
            T("F7", "平均横変化", "この球種の横の変化量の平均（cm・投げ手側が＋）", MetricFormat.Decimal1, Flat, x => Mean(x, ArmSide, CmPerM), Typ),
            T("FE9", "Pitch Movement", "この球種の縦横を合わせた変化の大きさの平均（cm）", MetricFormat.Decimal1, Flat, Movement, Typ),
            T("F15", "Movement / Spin", "この球種の回転数1000あたりの変化の大きさ（cm）", MetricFormat.Decimal1, Flat, MovementPerSpin, Typ),
            T("F8", "ストライク率", "この球種がストライクになった割合", MetricFormat.Percent, Hi, x => MetricRaw.Ratio(x.Thrown.Count(MetricInputs.IsStrike), x.Thrown.Count), Typ),
            T("F9", "空振り率", "この球種で空振りを取った割合", MetricFormat.Percent, Hi,
                x => MetricRaw.Ratio(x.Thrown.Count(p => p.Kind == PitchKind.SwingingStrike), x.Thrown.Count), Typ),
            T("F10", "コンタクト率", "この球種を振られたとき、バットに当てられた割合", MetricFormat.Percent, Lo,
                x => MetricRaw.Ratio(x.Thrown.Count(MetricInputs.IsContact), x.Thrown.Count(MetricInputs.IsSwing)), Typ),
            T("F11", "被打率", "この球種で終わった打席の被打率（三振を含む）", MetricFormat.Rate, Lo, x => AvgOf(x.Faced), Typ),
            T("F12", "被長打率", "この球種で終わった打席の被長打率", MetricFormat.Rate, Lo, x => Slg(BattingCounts.From(x.Faced)), Typ),
            T("F13", "被OPS", "この球種で終わった打席で打者に許した、出塁率と長打率の合計", MetricFormat.Rate, Lo, x => Ops(BattingCounts.From(x.Faced)), Typ,
                allPitchesText: "打者に許した、出塁率と長打率の合計"),
            T("F14", "奪三振率", "この球種で終わった打席のうち三振の割合", MetricFormat.Percent, Hi,
                x => MetricRaw.Ratio(x.Faced.Count(p => p.Result == PlateAppearanceResult.Strikeout), x.Faced.Count), Typ),
            // 球種ごとの制球（issue #2058・2026-12-07 オーナー決定）の主指標。申告敬遠は分子・分母とも数えない（A16 と同じ）。
            T("F16", "四球率", "この球種で終わった打席のうち四球の割合", MetricFormat.Percent, Lo,
                x => MetricRaw.Ratio(x.Faced.Count(p => p.Result == PlateAppearanceResult.Walk && !p.IntentionalWalk),
                    x.Faced.Count(p => !p.IntentionalWalk)), Typ),
        };
    }
}
