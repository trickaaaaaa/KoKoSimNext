using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Core;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Analytics.Splits;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;
using static KokoSim.Engine.Tests.Analytics.MetricTestData;
using R = KokoSim.Engine.Match.AtBat.PlateAppearanceResult;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>指標の定義・計算・切り口（設計書24 §2〜§8・issue #1910）。</summary>
public sealed class MetricTests
{
    private static readonly MetricCalculator Sampled = new(Store(Sample()));

    private static MetricValue Bat(MetricCalculator c, string id, params AnalyticsSplit[] splits)
        => c.Evaluate(id, new AnalyticsQuery(Batter) { Splits = splits });
    private static MetricValue Pit(MetricCalculator c, string id, params AnalyticsSplit[] splits)
        => c.Evaluate(id, new AnalyticsQuery(Pitcher) { Splits = splits });
    private static MetricCalculator Calc(params PlateAppearanceEvent[] pas) => new(Store(Game(Header(), pas)));

    // ===== 既知の値（手計算） =====

    /// <summary>指標 → 値（null＝なし）・分子・分母。分母の無い指標は分子＝値。</summary>
    private static readonly Dictionary<string, (double? Value, double? Num, double? Den)> Known = new()
    {
        ["A1"] = (1, 1, null), ["A2"] = (12, 12, null), ["A3"] = (7, 7, null), ["A4"] = (4, 4, null), ["A5"] = (1, 1, null),
        ["A6"] = (1, 1, null), ["A7"] = (1, 1, null), ["A8"] = (4, 4, null), ["A9"] = (2, 2, null), ["A10"] = (3, 3, null),
        ["A11"] = (1, 1, null), ["A12"] = (4 / 7.0, 4, 7), ["A13"] = (7 / 11.0, 7, 11), ["A14"] = (10 / 7.0, 10, 7),
        ["A15"] = (7 / 11.0 + 10 / 7.0, null, null), ["A16"] = (1 / 11.0, 1, 11), ["A17"] = (1 / 12.0, 1, 12), ["A18"] = (2, 2, 1),
        ["A19"] = (6 / 7.0, 6, 7), ["A20"] = (0.5, 3, 6), ["A21"] = (2 / 3.0, 2, 3), ["A22"] = (0.5, 2, 4), ["A23"] = (2 / 3.0, 2, 3),
        ["A24SB"] = (2, 2, null), ["A24CS"] = (1, 1, null), ["A25"] = (2 / 3.0, 2, 3), ["A26"] = (1, 1, null), ["A27"] = (1, 1, null), ["A28"] = (1, 1, null), ["A29"] = (2, 2, null), ["A30"] = (1, 1, null), ["G13B"] = (5, 60, 12),

        ["B1"] = (0.5, 3, 6), ["B2"] = (2 / 6.0, 2, 6), ["B3"] = (1 / 6.0, 1, 6), ["B4"] = (0.5, 3, 6), ["B5"] = (2 / 6.0, 2, 6),
        ["B6"] = (1 / 6.0, 1, 6), ["B7"] = (4 / 6.0, 4, 6), ["B8"] = (1 / 6.0, 1, 6), ["B9"] = (0.25, 1, 4),
        ["B10"] = (2 / 6.0, 2, 6), ["B11"] = (2 / 6.0, 2, 6), ["B12"] = (2 / 6.0, 2, 6), ["B13"] = (815 / 6.0, 815, 6),
        ["B14"] = (165, 165, null), ["B15"] = (160 / 6.0, 160, 6), ["B16"] = (2 / 6.0, 2, 6),

        ["C1"] = (11 / 18.0, 11, 18), ["C2"] = (8 / 9.0, 8, 9), ["C3"] = (3 / 9.0, 3, 9), ["C4"] = (8 / 11.0, 8, 11),
        ["C5"] = (7 / 8.0, 7, 8), ["C6"] = (1 / 3.0, 1, 3), ["C7"] = (3 / 18.0, 3, 18), ["C8"] = (0.7, 7, 10), ["C9"] = (0.5, 9, 18),
        // 初球を振った打席（issue #2046）: 分母は C8 と同じ10打席（申告敬遠・バントの球・死球を除く）、振ったのは インプレー5＋空振り2 のうち
        // バントの打席を除いた6（三塁打・本塁打の空振り・三振の空振り・内野フライ・犠飛・ファウルフライ）。
        ["C10"] = (0.6, 6, 10),

        ["D1"] = (1, 1, null), ["D2"] = (13.5, 3, 6), ["D3"] = (6, 6, null), ["D4"] = (4, 4, null), ["D5"] = (1, 1, null),
        ["D6"] = (3, 3, null), ["D7"] = (1, 1, null), ["D8"] = (4.5, 1, 6), ["D9"] = (1 / 12.0, 1, 12), ["D10"] = (4 / 7.0, 4, 7),
        ["D11"] = (4 / 7.0, 4, 7), ["D12"] = (null, 0, 0), ["D13"] = (18, 4, 6), ["D14"] = (3, 6, 6), ["D15"] = (9, 2, 6),
        ["D16"] = (4.5, 1, 6), ["D17"] = (3 / 5.6, 3, 5.6), ["D18"] = (20 / 2.0 + new AnalyticsCoefficients().FipConstant, 20, 6), ["D19"] = (1, 1, null), ["D20"] = (2, 2, null), ["D21"] = (1, 1, null), ["G13P"] = (null, 0, 0),
        ["E1"] = (2300 / 18.0, 2300, 18), ["E2"] = (39200 / 18.0, 39200, 18), ["E4"] = (280 / 18.0, 2.8, 18), ["E5"] = (100 / 18.0, 1.0, 18), ["E9"] = (460 / 18.0, 4.6, 18),
        ["E3"] = (30, 210, 7), ["E6"] = (1.70, 1.70 * 18, 18), ["E7"] = (1.80, 1.80 * 18, 18), ["E8"] = (0.10, 0.10 * 18, 18),
        // 回転1000あたりの変化[cm]＝変化の合計 4.6m ÷ 回転数の合計 39200rpm（ストレート7球×2300＋スライダー11球×2100）。
        ["E11"] = (460000 / 39200.0, 4.6, 39200),
        // ゾーン外の9球はどれも左右に外れた球（X 0.5m）＝縦外れ率 0/9（縦に外れた球は VerticalMissShare_* で見る）。
        ["E12"] = (0, 0, 9),
    };

    private static readonly Dictionary<string, (double? Value, double? Num, double? Den)> KnownFastball = new()
    {
        ["F1"] = (7, 7, null), ["F2"] = (7 / 18.0, 7, 18), ["F3"] = (140, 980, 7), ["F4"] = (140, 140, null), ["F5"] = (2300, 16100, 7), ["F6"] = (40, 2.8, 7),
        ["F7"] = (30, 2.1, 7), ["FE9"] = (50, 3.5, 7), ["F8"] = (1, 7, 7), ["F9"] = (0, 0, 7), ["F10"] = (1, 7, 7),
        ["F11"] = (4 / 6.0, 4, 6), ["F12"] = (10 / 6.0, 10, 6), ["F13"] = (4 / 7.0 + 10 / 6.0, null, null), ["F14"] = (0, 0, 8),
        ["F15"] = (350000 / 16100.0, 3.5, 16100),
        ["F16"] = (0, 0, 8),
    };

    private static readonly Dictionary<string, (double? Value, double? Num, double? Den)> KnownSlider = new()
    {
        ["F1"] = (11, 11, null), ["F2"] = (11 / 18.0, 11, 18), ["F3"] = (120, 1320, 11), ["F4"] = (120, 120, null), ["F5"] = (2100, 23100, 11), ["F6"] = (0, 0, 11),
        ["F7"] = (-10, -1.1, 11), ["FE9"] = (10, 1.1, 11), ["F8"] = (5 / 11.0, 5, 11), ["F9"] = (3 / 11.0, 3, 11), ["F10"] = (0.25, 1, 4),
        ["F11"] = (0, 0, 1), ["F12"] = (0, 0, 1), ["F13"] = (2 / 3.0, null, null), ["F14"] = (1 / 3.0, 1, 3),
        ["F15"] = (110000 / 23100.0, 1.1, 23100),
        ["F16"] = (1 / 3.0, 1, 3),
    };

    private static void AssertKnown(MetricValue v, (double? Value, double? Num, double? Den) k)
    {
        void Same(string what, double? e, double? a)
            => Assert.True(e is null == a is null && (e is null || Math.Abs(e.Value - a!.Value) < 1e-9), $"{v.MetricId} {what}: 期待 {e} / 実際 {a}");
        Same("値", k.Value, v.Value);
        Same("分子", k.Num, v.Numerator);
        Same("分母", k.Den, v.Denominator);
        Assert.Equal(k.Value is null, v.State == MetricState.None);
    }

    [Fact]
    public void EveryMetric_HasTheHandComputedValue()
    {
        foreach (var d in MetricCatalog.Default.Definitions)
            if (d.Subject == MetricSubject.PitchType)
            {
                foreach (var (type, known) in new[] { (PitchType.Fastball, KnownFastball), (PitchType.Slider, KnownSlider) })
                    AssertKnown(Sampled.Evaluate(d.Id, new AnalyticsQuery(Pitcher) { PitchType = type }), known[d.Id]);
            }
            else if (d.Subject == MetricSubject.Fielder)
                // 守備の手計算は FieldingMetricTests。そこの表に無い守備の指標（足し忘れ）は赤にする（issue #3090）。
                Assert.Contains(d.Id, FieldingMetricTests.HandComputedIds);
            else if (d.Id.StartsWith("PC") || d.Id.StartsWith("PB")) AssertKnown(Pit(Sampled, d.Id), Known[d.Id.Substring(1)]);   // 投手側は同じ球・打球を裏から見る
            else AssertKnown(d.Subject == MetricSubject.Batter ? Bat(Sampled, d.Id) : Pit(Sampled, d.Id), Known[d.Id]);
    }

    /// <summary>設計書24 の一覧を漏れなく持ち、出さないと決めたものを持たない。</summary>
    [Fact]
    public void Catalog_HasExactlyTheApprovedMetrics()
    {
        var a = Enumerable.Range(1, 30).Where(i => i != 24).Select(i => $"A{i}").Concat(new[] { "A24SB", "A24CS", "G13B", "G13P" });
        var b = Enumerable.Range(1, 16).Select(i => $"B{i}")
            // 投手の被打球（2026-12-05 承認・#2043）。方向（B10〜12）と Max EV（B14）は投手側に作らない。
            .Concat(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 13, 15, 16 }.Select(i => $"PB{i}"));
        // C10 1st-Swing%（2026-12-07 承認・#2046）。
        var c = Enumerable.Range(1, 10).SelectMany(i => new[] { $"C{i}", $"PC{i}" });
        var d = Enumerable.Range(1, 21).Select(i => $"D{i}");
        var e = new[] { "E1", "E2", "E3", "E4", "E5", "E6", "E7", "E8", "E9", "E11", "E12" };
        var f = Enumerable.Range(1, 16).Select(i => $"F{i}").Append("FE9");
        // 守備（2026-12-08 承認・#2071・設計書24 §3.3）。H8 EdgeStrikeRate は捕手のフレーミング（2026-12-10 オーナー決定・#2072）。
        var h = Enumerable.Range(1, 8).Select(i => $"H{i}");
        Assert.Equal(a.Concat(b).Concat(c).Concat(d).Concat(e).Concat(f).Concat(h).OrderBy(x => x, StringComparer.Ordinal),
            MetricCatalog.Default.Definitions.Select(x => x.Id).OrderBy(x => x, StringComparer.Ordinal));
    }

    /// <summary>表示名は設計書24 の名称のまま。日本語の説明は別に持つ。</summary>
    [Theory]
    [InlineData("A1", "試合数", "打席に立った試合の数")]
    [InlineData("A2", "打席", "完了した打席の数")]
    [InlineData("A3", "打数", "打席から四死球・犠打・犠飛を除いた数")]
    [InlineData("A4", "安打", "単打・二塁打・三塁打・本塁打の合計")]
    [InlineData("A5", "二塁打", "二塁打の数")]
    [InlineData("A6", "三塁打", "三塁打の数")]
    [InlineData("A7", "本塁打", "本塁打の数")]
    [InlineData("A8", "打点", "自分の打席で入れた得点の数")]
    [InlineData("A9", "得点", "本人が生還した数")]
    [InlineData("A10", "四死球", "四球と死球の合計")]
    [InlineData("A11", "三振", "三振の数")]
    [InlineData("A12", "打率 AVG", "打数のうち安打になった割合")]
    [InlineData("A13", "出塁率 OBP", "安打・四死球で出塁した割合")]
    [InlineData("A14", "長打率 SLG", "1打数あたりの塁打数")]
    [InlineData("A15", "OPS", "出塁率と長打率の合計")]
    [InlineData("A16", "BB%", "打席のうち四球だった割合（申告敬遠を除く）")]
    [InlineData("A17", "K%", "打席のうち三振だった割合")]
    [InlineData("A18", "BB/K", "三振1つあたりの四球の数")]
    [InlineData("A19", "ISO", "長打だけの力（長打率から打率を引いた値）")]
    [InlineData("A20", "BABIP", "本塁打を除くインプレー打球が安打になった割合")]
    [InlineData("A21", "得点圏打率", "走者が二塁か三塁にいる打席の打率")]
    [InlineData("A22", "対右投手打率", "右投手との打席の打率")]
    [InlineData("A23", "対左投手打率", "左投手との打席の打率")]
    [InlineData("A24SB", "盗塁", "盗塁に成功した数")]
    [InlineData("A24CS", "盗塁死", "盗塁に失敗した数")]
    [InlineData("A25", "盗塁成功率 SB%", "盗塁を試みたうち成功した割合")]
    [InlineData("A26", "失策数", "失策の数")]
    [InlineData("A27", "犠打", "犠牲バントの数")]
    [InlineData("A28", "犠飛", "犠牲フライの数")]
    [InlineData("A29", "四球", "選んだ四球の数（申告敬遠を含む）")]
    [InlineData("A30", "死球", "受けた死球の数")]
    [InlineData("G13B", "対戦相手強度", "打席ごとに見た相手校の強さの平均")]
    [InlineData("B1", "Hard%", "自分の力を出し切れた強い打球の割合")]
    [InlineData("B2", "Med%", "中くらいに捉えた打球の割合")]
    [InlineData("B3", "Soft%", "捉え損ねた弱い打球の割合")]
    [InlineData("B4", "Hard-Hit%", "長打になり得る速さに届いた打球の割合")]
    [InlineData("B5", "Barrel%", "初速と角度の両方がそろった最良の打球の割合")]
    [InlineData("B6", "GB%", "打球のうちゴロの割合")]
    [InlineData("B7", "FB%", "打球のうちフライの割合（内野フライを含む）")]
    [InlineData("B8", "LD%", "打球のうちライナーの割合")]
    [InlineData("B9", "IFFB%", "フライのうち内野フライの割合")]
    [InlineData("B10", "Pull%", "引っ張った打球の割合")]
    [InlineData("B11", "Center%", "センター方向へ打った打球の割合")]
    [InlineData("B12", "Oppo%", "流した打球の割合")]
    [InlineData("B13", "Exit Velocity", "打球の初速の平均（km/h）")]
    [InlineData("B14", "Max EV", "打球の初速の最高（km/h）")]
    [InlineData("B15", "Launch Angle", "打球の角度の平均（度）")]
    [InlineData("B16", "Sweet Spot%", "安打になりやすい角度に上がった打球の割合")]
    [InlineData("D1", "登板数", "登板した試合の数")]
    [InlineData("D2", "防御率", "9回あたりの自責点")]
    [InlineData("D3", "投球回", "投げた回の数")]
    [InlineData("D4", "被安打", "打たれた安打の数")]
    [InlineData("D5", "被本塁打", "打たれた本塁打の数")]
    [InlineData("D6", "四死球", "与えた四球と死球の合計")]
    [InlineData("D7", "奪三振", "奪った三振の数")]
    [InlineData("D8", "K/9", "9回あたりの奪三振")]
    [InlineData("D9", "K%", "対戦した打者のうち三振を奪った割合")]
    [InlineData("D10", "被打率", "打者に打たれた打率")]
    [InlineData("D11", "右打者被打率", "右打席の打者に打たれた打率")]
    [InlineData("D12", "左打者被打率", "左打席の打者に打たれた打率")]
    [InlineData("D13", "被安打率 H/9", "9回あたりに打たれた安打")]
    [InlineData("D14", "WHIP", "1回あたりに安打と四球で出した走者")]
    [InlineData("D15", "BB/9", "9回あたりに与えた四球（死球は含まない）")]
    [InlineData("D16", "HR/9", "9回あたりに打たれた本塁打")]
    [InlineData("D17", "LOB%", "出した走者を還さなかった割合")]
    [InlineData("D18", "FIP", "三振・四死球・本塁打だけで見た、守備に左右されない失点の目安")]
    [InlineData("D19", "先発数", "先発として投げた試合の数")]
    [InlineData("D20", "与四球", "与えた四球の数（申告敬遠を含む）")]
    [InlineData("D21", "与死球", "与えた死球の数")]
    [InlineData("G13P", "対戦相手強度", "対戦打者ごとに見た相手校の強さの平均")]
    [InlineData("E1", "Velocity", "投げた球の平均球速（km/h）")]
    [InlineData("E3", "Spin Direction", "ストレートの回転の向き（投手の後ろから見た時計・12:00＝真のバックスピン）")]
    [InlineData("E6", "Extension", "投球板からリリースまでの距離（m）")]
    [InlineData("E7", "Release Height", "リリースの高さ（m）")]
    [InlineData("E8", "Release Side", "リリースの横位置（m・投げ手側が＋）")]
    [InlineData("E4", "Vertical Break", "縦の変化量の平均（cm・無回転の球との差）")]
    [InlineData("E5", "Horizontal Break", "横の変化量の平均（cm・投げ手側が＋）")]
    [InlineData("E9", "Pitch Movement", "縦横を合わせた変化の大きさの平均（cm）")]
    [InlineData("F1", "投球数", "この球種を投げた数")]
    [InlineData("F2", "使用率", "全投球のうちこの球種の割合")]
    [InlineData("F3", "平均球速", "この球種の平均球速（km/h）")]
    [InlineData("F4", "最高球速", "この球種の最高球速（km/h）")]
    [InlineData("F6", "平均縦変化", "この球種の縦の変化量の平均（cm・無回転の球との差）")]
    [InlineData("F7", "平均横変化", "この球種の横の変化量の平均（cm・投げ手側が＋）")]
    [InlineData("FE9", "Pitch Movement", "この球種の縦横を合わせた変化の大きさの平均（cm）")]
    [InlineData("F8", "ストライク率", "この球種がストライクになった割合")]
    [InlineData("F9", "空振り率", "この球種で空振りを取った割合")]
    [InlineData("F10", "コンタクト率", "この球種を振られたとき、バットに当てられた割合")]
    [InlineData("F11", "被打率", "この球種で終わった打席の被打率（三振を含む）")]
    [InlineData("F12", "被長打率", "この球種で終わった打席の被長打率")]
    [InlineData("F13", "被OPS", "この球種で終わった打席で打者に許した、出塁率と長打率の合計")]
    [InlineData("F14", "奪三振率", "この球種で終わった打席のうち三振の割合")]
    [InlineData("F16", "四球率", "この球種で終わった打席のうち四球の割合")]
    [InlineData("C1", "Swing%", "投球に対して振った割合")]
    [InlineData("PC1", "Swing%", "投げた球を振られた割合")]
    [InlineData("C2", "Z-Swing%", "ゾーン内の球を振った割合")]
    [InlineData("PC2", "Z-Swing%", "ゾーン内の球を振られた割合")]
    [InlineData("C3", "O-Swing%", "ゾーン外の球を振った割合")]
    [InlineData("PC3", "O-Swing%", "ゾーン外の球を振られた割合")]
    [InlineData("C4", "Contact%", "振った球に当てた割合")]
    [InlineData("PC4", "Contact%", "振られた球に当てられた割合")]
    [InlineData("C5", "Z-Contact%", "ゾーン内で振った球に当てた割合")]
    [InlineData("PC5", "Z-Contact%", "ゾーン内で振られた球に当てられた割合")]
    [InlineData("C6", "O-Contact%", "ゾーン外で振った球に当てた割合")]
    [InlineData("PC6", "O-Contact%", "ゾーン外で振られた球に当てられた割合")]
    [InlineData("C7", "SwStr%", "全投球のうち空振りした割合")]
    [InlineData("PC7", "SwStr%", "全投球のうち空振りを取った割合")]
    [InlineData("C8", "F-Strike%", "初球がストライクだった打席の割合")]
    [InlineData("PC8", "F-Strike%", "初球がストライクだった対戦打者の割合")]
    [InlineData("C9", "Zone%", "投球のうちゾーン内に来た割合")]
    [InlineData("PC9", "Zone%", "投球のうちゾーン内に投げた割合")]
    [InlineData("C10", "1st-Swing%", "打席の初球を振った割合")]
    [InlineData("PC10", "1st-Swing%", "打席の初球を振られた割合")]
    public void NameAndDescription(string id, string name, string description)
    {
        Assert.Equal(name, MetricCatalog.Default[id].Name);
        Assert.Equal(description, MetricCatalog.Default[id].Description);
    }

    [Fact]
    public void EveryMetric_HasANameAndADescription()
        => Assert.All(MetricCatalog.Default.Definitions, x => Assert.False(string.IsNullOrEmpty(x.Name) || string.IsNullOrEmpty(x.Description), x.Id));

    [Fact]
    public void AllPitchesDescription_FallsBackToDescription_AndPitchTypeOpsDropsThePitchTypeWording()
    {
        Assert.Equal(MetricCatalog.Default["D10"].Description, MetricCatalog.Default["D10"].AllPitchesDescription);
        Assert.Equal("打者に許した、出塁率と長打率の合計", MetricCatalog.Default["F13"].AllPitchesDescription);
    }

    [Fact]
    public void EvaluateMany_MatchesEvaluateOneByOne()
    {
        var q = new AnalyticsQuery(Pitcher) { PitchType = PitchType.Fastball };
        var ids = new[] { "F1", "F2", "F3", "F11", "F13" };
        var many = Sampled.EvaluateMany(ids, q);
        Assert.Equal(ids.Length, many.Count);
        foreach (var id in ids) Assert.Equal(Sampled.Evaluate(id, q), many[id]);
    }

    // ===== 分母0・サンプル不足・境目 =====

    [Fact]
    public void NoData_EveryRatioIsMissing_AndCountsAreZero()
    {
        var empty = new MetricCalculator(new AnalyticsEventStore());
        foreach (var subject in new[] { MetricSubject.Batter, MetricSubject.Pitcher, MetricSubject.PitchType, MetricSubject.Fielder })
            foreach (var v in empty.EvaluateAll(subject, new AnalyticsQuery(Batter) { PitchType = PitchType.Fastball }))
            {
                var def = MetricCatalog.Default[v.MetricId];
                var counted = def.Format is MetricFormat.Count or MetricFormat.Innings;
                Assert.True((counted ? MetricState.Normal : MetricState.None) == v.State, v.MetricId);
                Assert.Equal(counted ? "0" : "-", def.Text(v));
            }
    }

    /// <summary>下限の境目（下限−1 はサンプル不足・下限ちょうどは正常）。数えるだけの指標に下限は無い。</summary>
    [Theory]
    [InlineData("A12", 20)]
    [InlineData("A13", 20)]
    [InlineData("A17", 20)]
    [InlineData("B13", 15)]
    [InlineData("B9", 10)]
    [InlineData("C1", 50)]
    [InlineData("C4", 30)]
    [InlineData("C8", 20)]
    [InlineData("D9", 20)]
    [InlineData("D10", 20)]
    [InlineData("E1", 50)]
    [InlineData("F3", 20)]
    [InlineData("F11", 20)]
    [InlineData("PC8", 20)]
    [InlineData("C10", 20)]
    public void Minimum_IsInclusive(string id, int min)
    {
        MetricState StateAt(int n)
        {
            var pa = Pa(R.InPlayOut, P(PitchKind.InPlay, true)) with { BattedBall = Ball(130, 40, 0, BattedBallClass.Fly, FieldPosition.Shortstop) };
            var calc = Calc(Enumerable.Repeat(pa, n).ToArray());
            var batter = MetricCatalog.Default[id].Subject == MetricSubject.Batter;
            return calc.Evaluate(id, new AnalyticsQuery(batter ? Batter : Pitcher) { PitchType = PitchType.Fastball }).State;
        }
        Assert.Equal(MetricState.None, StateAt(0));
        Assert.Equal(MetricState.Insufficient, StateAt(min - 1));
        Assert.Equal(MetricState.Normal, StateAt(min));
    }

    [Fact]
    public void RatiosWithoutAMinimum_AreNormalEvenWithOneSample()
    {
        Assert.Equal(MetricState.Normal, Bat(Sampled, "A25").State);
        foreach (var id in new[] { "D8", "D13", "D14", "D15", "D16" }) Assert.Equal(MetricState.Normal, Pit(Sampled, id).State);
        Assert.Equal(MetricState.Insufficient, Bat(Sampled, "A12").State);
        Assert.NotNull(Bat(Sampled, "A12").Value);   // サンプル不足でも値は出す
    }

    /// <summary>
    /// 縦外れ率（E12・issue #2057）: 分母はゾーン外の投球（ゾーン内・ピッチアウトは入らない）、分子は左右がゾーンの幅の中で
    /// 上か下に外れた球。四隅の外は分母にだけ入る。ゾーンの縁ちょうど（|X|＝半幅）は幅の中。
    /// </summary>
    [Fact]
    public void VerticalMissShare_CountsBallsAboveOrBelowTheZone_OverAllBalls()
    {
        var zone = new StrikeZone();
        PitchEvent At(double x, double y, bool pitchout = false) => P(PitchKind.Ball, false, pitchout: pitchout) with { LocationX = x, LocationY = y };
        var v = Pit(Calc(Pa(null,
            At(0.0, zone.TopM + 0.1),              // 高めに外れ＝縦
            At(-zone.HalfWidthM, zone.BottomM - 0.1),   // 低めに外れ・縁ちょうど＝縦
            At(0.5, 0.8),                          // 外角に外れ＝横
            At(0.5, zone.TopM + 0.1),              // 四隅の外＝分母だけ
            At(0.0, 1.5, pitchout: true),          // ピッチアウトは数えない
            P(PitchKind.CalledStrike, true))),     // ゾーン内は数えない
            "E12");
        Assert.Equal(2, v.Numerator);
        Assert.Equal(4, v.Denominator);
        Assert.Equal(0.5, v.Value);
    }

    /// <summary>縦外れ率の下限（R2）はゾーン外の投球100球（2026-12-06 オーナー承認）。</summary>
    [Fact]
    public void VerticalMissShare_Minimum_Is100Balls()
    {
        Assert.Equal(100, new AnalyticsCoefficients().MinOutOfZonePitches);
        MetricState StateAt(int n) => Pit(Calc(Enumerable.Repeat(Pa(null, P(PitchKind.Ball, false)), n).ToArray()), "E12").State;
        Assert.Equal(MetricState.None, StateAt(0));
        Assert.Equal(MetricState.Insufficient, StateAt(99));
        Assert.Equal(MetricState.Normal, StateAt(100));
    }

    /// <summary>四球／三振は三振0なら「なし」、下限は打席で判定する。OPS は打数0なら「なし」。</summary>
    [Fact]
    public void SpecialDenominators()
    {
        Assert.Equal(MetricState.None, Bat(Calc(Enumerable.Repeat(Pa(R.Walk), 30).ToArray()), "A18").State);
        Assert.Equal(MetricState.Normal, Bat(Calc(Enumerable.Repeat(Pa(R.Walk), 19).Append(Pa(R.Strikeout)).ToArray()), "A18").State);
        Assert.Equal(MetricState.None, Bat(Calc(Pa(R.Walk)), "A15").State);
        Assert.Equal(MetricState.Normal, Bat(Calc(Pa(R.Walk)), "A13") is { Value: 1.0 } ? MetricState.Normal : MetricState.None);
    }

    [Theory]
    [InlineData("B4", 145.0, 0, 144.99, 0)]
    [InlineData("B16", 130, 8.0, 130, 7.99)]
    [InlineData("B16", 130, 24.0, 130, 24.01)]
    [InlineData("B5", 145.0, 24.0, 144.99, 24.0)]   // 初速の下限
    [InlineData("B5", 145.0, 24.0, 145.0, 23.99)]   // 角度の下限
    [InlineData("B5", 145.0, 40.0, 145.0, 40.01)]   // 角度の上限
    [InlineData("B5", 155.0, 17.0, 155.0, 16.99)]   // 初速で下限が下がる
    [InlineData("B5", 155.0, 45.0, 155.0, 45.01)]   // 初速で上限が上がる
    [InlineData("B5", 200.0, 8.0, 200.0, 7.99)]     // 8°で止まる
    [InlineData("B5", 200.0, 50.0, 200.0, 50.01)]   // 50°で止まる
    [InlineData("B1", 136.0, 0, 135.99, 0)]         // 満初速160の0.85
    [InlineData("B3", 118.39, 0, 118.4, 0)]         // 満初速160の0.74
    public void BattedBallLines_Boundaries(string id, double inEv, double inLa, double outEv, double outLa)
    {
        double At(double ev, double la) => Bat(Calc(Pa(R.InPlayOut, P(PitchKind.InPlay, true)) with
            { BattedBall = Ball(ev, la, 0, BattedBallClass.Fly, FieldPosition.CenterField) }), id).Value!.Value;
        Assert.Equal(1.0, At(inEv, inLa));
        Assert.Equal(0.0, At(outEv, outLa));
    }

    [Theory]
    [InlineData(Handedness.Right, -15.01, "B10")]
    [InlineData(Handedness.Right, -15.0, "B11")]
    [InlineData(Handedness.Right, 15.0, "B11")]
    [InlineData(Handedness.Right, 15.01, "B12")]
    [InlineData(Handedness.Left, 15.01, "B10")]
    [InlineData(Handedness.Left, -15.01, "B12")]
    public void Direction_FollowsTheBattersSide(Handedness side, double bearing, string expected)
    {
        var calc = Calc(Pa(R.InPlayOut, P(PitchKind.InPlay, true)) with
            { BatterSide = side, BattedBall = Ball(130, 10, bearing, BattedBallClass.Liner, FieldPosition.CenterField) });
        foreach (var id in new[] { "B10", "B11", "B12" }) Assert.Equal(id == expected ? 1.0 : 0.0, Bat(calc, id).Value);
    }

    [Fact]
    public void HardMedSoft_AddUpToOne_AndIgnoreBallsWithoutAMaximum()
    {
        Assert.Equal(1.0, new[] { "B1", "B2", "B3" }.Sum(id => Bat(Sampled, id).Value!.Value), 12);
        var calc = Calc(
            Pa(R.InPlayOut, P(PitchKind.InPlay, true)) with { BattedBall = Ball(150, 10, 0, BattedBallClass.Liner, null, max: null) },
            Pa(R.InPlayOut, P(PitchKind.InPlay, true)) with { BattedBall = Ball(150, 10, 0, BattedBallClass.Liner, null) });
        Assert.Equal((1.0, 1.0), (Bat(calc, "B1").Numerator, Bat(calc, "B1").Denominator));
        Assert.Equal(2.0, Bat(calc, "B4").Denominator);
    }

    [Theory]
    [InlineData(BattedBallClass.Grounder, "B6")]
    [InlineData(BattedBallClass.Bouncer, "B6")]
    [InlineData(BattedBallClass.Fly, "B7")]
    [InlineData(BattedBallClass.Liner, "B8")]
    public void Classes_MapToOneShare(BattedBallClass cls, string expected)
    {
        var calc = Calc(Pa(R.InPlayOut, P(PitchKind.InPlay, true)) with { BattedBall = Ball(130, 10, 0, cls, null) });
        foreach (var id in new[] { "B6", "B7", "B8" }) Assert.Equal(id == expected ? 1.0 : 0.0, Bat(calc, id).Value);
    }

    // ===== 除外するもの・除外しないもの =====

    [Fact]
    public void IntentionalWalks_AreExcludedOnlyFromTheWalkRate()
    {
        var calc = Calc(Pa(R.Walk), Pa(R.Walk) with { IntentionalWalk = true }, Pa(R.Strikeout), Pa(R.InPlayOut));
        Assert.Equal((1.0, 3.0), (Bat(calc, "A16").Numerator, Bat(calc, "A16").Denominator));
        Assert.Equal(2.0, Bat(calc, "A13").Numerator);
        Assert.Equal(4.0, Bat(calc, "A17").Denominator);
        Assert.Equal(2.0, Bat(calc, "A10").Value);
    }

    /// <summary>打席の途中で申告した敬遠は、それまでの球だけを数える。初球ストライクと球種別の「終わった打席」には入らない。</summary>
    [Fact]
    public void IntentionalWalkInTheMiddle_CountsOnlyThePitchesThrown()
    {
        var calc = Calc(Pa(R.Walk, P(PitchKind.CalledStrike, true)) with { IntentionalWalk = true });
        Assert.Equal(1.0, Bat(calc, "C1").Denominator);
        Assert.Equal(MetricState.None, Bat(calc, "C8").State);
        Assert.Equal(0.0, calc.Evaluate("F14", new AnalyticsQuery(Pitcher) { PitchType = PitchType.Slider }).Denominator);
    }

    /// <summary>打席の途中で投手・打者が替わったら、初球は投げた／受けた本人の分だけ数える（issue #2536）。</summary>
    [Fact]
    public void MidAtBatChange_FirstPitchBelongsToTheOneWhoThrewOrFacedIt()
    {
        // 初球は投手51（替わる前）が投げ、打席は投手50が終えた。
        var relieved = Calc(Pa(R.Strikeout, P(PitchKind.CalledStrike, true) with { PitcherId = 51 }, P(PitchKind.SwingingStrike, true)));
        foreach (var id in new[] { "PC8", "PC10" })
            Assert.Equal(0.0, Pit(relieved, id).Denominator);
        // 初球は代打前の打者6が受けた。
        var pinch = Calc(Pa(R.Strikeout, P(PitchKind.CalledStrike, true) with { BatterId = 6 }, P(PitchKind.SwingingStrike, true)));
        foreach (var id in new[] { "C8", "C10" })
            Assert.Equal(0.0, Bat(pinch, id).Denominator);
        // 替わらなければ従来どおり。
        var plain = Calc(Pa(R.Strikeout, P(PitchKind.CalledStrike, true), P(PitchKind.SwingingStrike, true)));
        Assert.Equal(1.0, Bat(plain, "C8").Denominator);
        Assert.Equal(1.0, Pit(plain, "PC8").Denominator);
    }

    /// <summary>先頭打者の途中で継投しても、先発は最初の球を投げた投手に付く（issue #2536）。</summary>
    [Fact]
    public void MidAtBatRelief_StartIsCreditedToTheFirstPitcher()
    {
        var calc = Calc(Pa(R.Strikeout, P(PitchKind.CalledStrike, true) with { PitcherId = 51 }, P(PitchKind.SwingingStrike, true)));
        Assert.Equal(0.0, Pit(calc, "D19").Value);
        var starterOnly = Calc(Pa(R.Strikeout, P(PitchKind.CalledStrike, true), P(PitchKind.SwingingStrike, true)));
        Assert.Equal(1.0, Pit(starterOnly, "D19").Value);
    }

    [Theory]
    [InlineData(PitchBattingOverride.Bunt, false, 0)]
    [InlineData(PitchBattingOverride.SafetyBunt, false, 0)]
    [InlineData(PitchBattingOverride.Squeeze, false, 0)]
    [InlineData(null, true, 0)]
    [InlineData(null, false, 1)]
    [InlineData(PitchBattingOverride.ForceTake, false, 1)]
    [InlineData(PitchBattingOverride.ForceSwing, false, 1)]
    public void BuntsAndPitchouts_AreExcluded_ButForcedPitchesAreNot(PitchBattingOverride? sign, bool pitchout, int counted)
    {
        var p = P(PitchKind.SwingingStrike, true, sign, pitchout,
            sign == PitchBattingOverride.ForceTake, sign == PitchBattingOverride.ForceSwing);
        var calc = Calc(Pa(R.Strikeout, p, P(PitchKind.SwingingStrike, true)));
        foreach (var id in new[] { "C1", "C2", "C4", "C5", "C7", "C9" })
        {
            Assert.Equal(1.0 + counted, Bat(calc, id).Denominator);
            Assert.Equal(1.0 + counted, Pit(calc, "P" + id).Denominator);
        }
        // 初球ストライク率は初球が除かれる球なら打席ごと数えない。球質・球種別も同じ球を数える。
        Assert.Equal((double)counted, Bat(calc, "C8").Denominator);
        Assert.Equal(1.0 + counted, Pit(calc, "E1").Denominator);
        Assert.Equal(1.0 + counted, calc.Evaluate("F1", new AnalyticsQuery(Pitcher) { PitchType = PitchType.Slider }).Value);
        // 打席の結果は除かない。
        Assert.Equal(1.0, Bat(calc, "A11").Value);
    }

    [Fact]
    public void Contact_AndStrike_Definitions()
    {
        var kinds = new[] { PitchKind.Ball, PitchKind.CalledStrike, PitchKind.SwingingStrike, PitchKind.Foul, PitchKind.InPlay, PitchKind.HitByPitch };
        Assert.Equal(new[] { false, false, true, true, true, false }, kinds.Select(k => MetricInputs.IsSwing(P(k, true))));
        Assert.Equal(new[] { false, false, false, true, true, false }, kinds.Select(k => MetricInputs.IsContact(P(k, true))));
        Assert.Equal(new[] { false, true, true, true, true, false }, kinds.Select(k => MetricInputs.IsStrike(P(k, true))));
    }

    /// <summary>未決着の打席は球だけを数える。</summary>
    [Fact]
    public void UnresolvedPlateAppearance_CountsOnlyItsPitches()
    {
        var calc = Calc(Pa(null, P(PitchKind.SwingingStrike, true)), Pa(R.Strikeout, P(PitchKind.SwingingStrike, true)));
        Assert.Equal(2.0, Bat(calc, "C1").Denominator);
        Assert.Equal(1.0, Bat(calc, "A2").Value);
        Assert.Equal(2.0, Pit(calc, "PC1").Denominator);
        Assert.Equal(1.0, Pit(calc, "D9").Denominator);
        Assert.Equal(1.0, Bat(calc, "C8").Denominator);
    }

    /// <summary>スイッチヒッターは実際に立った側で数える（打席途中に投手の左右が替われば球ごとに変わる）。</summary>
    [Fact]
    public void SwitchHitter_IsCountedBySideActuallyUsed()
    {
        var left = P(PitchKind.Ball, false) with { PitcherId = 51, PitcherThrows = Handedness.Left, BatterSide = Handedness.Right };
        var right = P(PitchKind.SwingingStrike, true) with { BatterSide = Handedness.Left };
        var calc = Calc(
            Pa(R.Strikeout, left, right) with { BatterSide = Handedness.Left },
            Pa(R.Single, P(PitchKind.InPlay, true)) with { BatterSide = Handedness.Right });
        Assert.Equal((0.0, 1.0), (Pit(calc, "D12").Numerator, Pit(calc, "D12").Denominator));
        Assert.Equal((1.0, 1.0), (Pit(calc, "D11").Numerator, Pit(calc, "D11").Denominator));
        Assert.Equal(2.0, Pit(calc, "PC1").Denominator);                                       // 交代前の球は前の投手のもの
        Assert.Equal(1.0, calc.Evaluate("PC1", new AnalyticsQuery(new PlayerKey(77, 51))).Denominator);
        Assert.Equal(1.0, Bat(calc, "C1", AnalyticsSplits.VsLeftPitcher).Denominator);          // 球ごとの投手の左右
        Assert.Equal(2.0, Bat(calc, "C1", AnalyticsSplits.VsRightPitcher).Denominator);
        Assert.Equal(0.0, Bat(calc, "A2", AnalyticsSplits.VsLeftPitcher).Value);                // 打席は終えたときの投手
    }

    [Fact]
    public void HorizontalBreak_IsPositiveTowardTheArmSide()
    {
        var right = Calc(Pa(R.Single, P(PitchKind.InPlay, true)));
        var left = Calc(Pa(R.Single, P(PitchKind.InPlay, true)).Left());
        Assert.Equal(30.0, Pit(right, "E5").Value!.Value, 9);
        Assert.Equal(30.0, Pit(left, "E5").Value!.Value, 9);
    }

    // ===== 切り口 =====

    /// <summary>1打席ずつの試合を並べ、切り口を通る打席の数を見る。</summary>
    private static double Count(AnalyticsSplit split, params GameEventLog[] games)
        => new MetricCalculator(Store(games)).Evaluate("A2", new AnalyticsQuery(Batter) { Splits = new[] { split } }).Value!.Value;

    [Fact]
    public void Split_ByOpponentTier()
    {
        var games = Enum.GetValues(typeof(Tier)).Cast<Tier>().Select(t => Game(Header(tier: t), Pa(R.Single))).ToArray();
        Assert.Equal(3, Count(AnalyticsSplits.VsStrong, games));   // B・A・S
        Assert.Equal(3, Count(AnalyticsSplits.VsWeak, games));     // G・F・E
        // 相手校のティアは自校から見たもの＝相手校の選手には使わない。
        var calc = new MetricCalculator(Store(games));
        Assert.Equal(0.0, Pit(calc, "D9", AnalyticsSplits.VsStrong).Denominator);
    }

    [Fact]
    public void Split_ByPitcherHand()
    {
        var g = Game(Header(), Pa(R.Single), Pa(R.Single), Pa(R.Single).Left());
        Assert.Equal(2, Count(AnalyticsSplits.VsRightPitcher, g));
        Assert.Equal(1, Count(AnalyticsSplits.VsLeftPitcher, g));
    }

    [Fact]
    public void Split_ByTournament()
    {
        var kinds = Enum.GetValues(typeof(TournamentKind)).Cast<TournamentKind>().ToArray();
        var games = kinds.Select(k => Game(Header(kind: k), Pa(R.Single))).Append(Game(Header(kind: null), Pa(R.Single))).ToArray();
        Assert.Equal(7, Count(AnalyticsSplits.LocalTournament, games));   // 春季地区予選（issue #1819）を含む
        Assert.Equal(3, Count(AnalyticsSplits.NationalTournament, games));
        Assert.Equal(kinds.Length, 7 + 3);   // 大会種別が増えたら、どちらかに入れる
        Assert.Equal(1, Count(AnalyticsSplits.Tournament(1, TournamentKind.Jingu), games));
        Assert.Equal(0, Count(AnalyticsSplits.Tournament(2, TournamentKind.Jingu), games));
    }

    [Fact]
    public void Split_ScoringPosition_Close_Late()
    {
        PlateAppearanceEvent At(bool f, bool s, bool t) => Pa(R.Single) with { BaseFirstBefore = f, BaseSecondBefore = s, BaseThirdBefore = t };
        Assert.Equal(3, Count(AnalyticsSplits.ScoringPosition, Game(Header(),
            At(false, false, false), At(true, false, false), At(false, true, false), At(false, false, true), At(true, true, true))));
        PlateAppearanceEvent Diff(int off, int def) => Pa(R.Single) with { OffenseRunsBefore = off, DefenseRunsBefore = def };
        Assert.Equal(3, Count(AnalyticsSplits.Close, Game(Header(), Diff(0, 0), Diff(2, 0), Diff(0, 2), Diff(3, 0), Diff(0, 3))));
        Assert.Equal(3, Count(AnalyticsSplits.Late, Game(Header(),
            new[] { 1, 6, 7, 9, 12 }.Select(i => Pa(R.Single) with { Inning = i }).ToArray())));
    }

    [Fact]
    public void Split_Recent10_CountsOnlyGamesThePlayerAppearedIn_NewestFirst()
    {
        // 通し番号 1〜12 に本人が出場。13・14 は出場していない。積む順はばらばら。番号 n の試合だけ n 打席。
        var games = Enumerable.Range(1, 12).Reverse().Select(n => Game(Header(seq: n), Enumerable.Repeat(Pa(R.Single), n).ToArray()))
            .Concat(new[] { 13, 14 }.Select(n => Game(Header(seq: n), Pa(R.Single) with { BatterId = 6 }))).ToArray();
        Assert.Equal(Enumerable.Range(3, 10).Sum(), Count(AnalyticsSplits.Recent, games));
        // 10試合に満たなければある分だけ。年度が新しい試合は、通し番号が小さくても新しい。
        Assert.Equal(3, Count(AnalyticsSplits.Recent, games.Take(1).Select(_ => Game(Header(), Pa(R.Single), Pa(R.Single), Pa(R.Single))).ToArray()));
        var newer = games.Append(Game(Header(seq: 1, year: 2), Enumerable.Repeat(Pa(R.Single), 100).ToArray())).ToArray();
        Assert.Equal(100 + Enumerable.Range(4, 9).Sum(), Count(AnalyticsSplits.Recent, newer));
        // 公式戦の範囲では、練習試合を数えずに10試合。
        var mixed = games.Append(Game(Header(seq: 20, kind: null), Pa(R.Single))).ToArray();
        Assert.Equal(Enumerable.Range(3, 10).Sum(), new MetricCalculator(Store(mixed)).Evaluate("A2",
            new AnalyticsQuery(Batter) { Scope = AnalyticsScope.Official, Splits = new[] { AnalyticsSplits.Recent } }).Value);
    }

    [Theory]
    [InlineData(0, SeasonPeriod.Spring)]
    [InlineData(12, SeasonPeriod.Spring)]
    [InlineData(13, SeasonPeriod.Summer)]
    [InlineData(17, SeasonPeriod.Summer)]
    [InlineData(18, SeasonPeriod.Autumn)]
    [InlineData(49, SeasonPeriod.Autumn)]
    [InlineData(50, null)]
    [InlineData(-1, null)]
    public void Period_Boundaries(int week, SeasonPeriod? expected)
        => Assert.Equal(expected, AnalyticsSplits.PeriodOf(week, new AnalyticsCoefficients()));

    [Fact]
    public void Trend_IsByGradeAndPeriod_AndBreaksWhereThereAreNoGames()
    {
        GameEventLog G(int grade, int week, R result) => Game(
            Header(week: week, kind: null) with { OwnGrades = new Dictionary<int, int> { [5] = grade } }, Pa(result));
        var calc = new MetricCalculator(Store(G(1, 14, R.Single), G(2, 5, R.Strikeout), G(2, 30, R.Single), G(2, 40, R.InPlayOut)));
        var trend = calc.Trend("A12", new AnalyticsQuery(Batter));
        Assert.Equal(new double?[] { null, 1.0, null, 0.0, null, 0.5, null, null, null }, trend.Select(t => t.Value.Value));
        // 数えるだけの指標も、試合の無い期は 0 でなく「なし」。
        Assert.Equal(new double?[] { null, 1, null, 1, null, 2, null, null, null },
            calc.Trend("A2", new AnalyticsQuery(Batter)).Select(t => t.Value.Value));
        Assert.Equal((1, SeasonPeriod.Spring), (trend[0].Grade, trend[0].Period));
    }

    [Fact]
    public void Splits_Combine_AndNewOnesNeedOnlyACondition()
    {
        var g = Game(Header(), Pa(R.Single) with { Inning = 8, BaseSecondBefore = true }, Pa(R.Single) with { Inning = 8 },
            Pa(R.Single) with { BaseSecondBefore = true });
        var calc = new MetricCalculator(Store(g));
        Assert.Equal(1.0, Bat(calc, "A2", AnalyticsSplits.Late, AnalyticsSplits.ScoringPosition).Value);
        var mine = new AnalyticsSplit("X", "初回", pa: (_, p) => p.Inning == 1);
        Assert.Equal(1.0, Bat(calc, "A2", mine).Value);
        Assert.Equal(10, AnalyticsSplits.All.Count);
    }

    [Fact]
    public void OpponentStrength_IsWeightedByPlateAppearances()
    {
        var calc = new MetricCalculator(Store(Game(Header(tier: Tier.S), Pa(R.Single)), Game(Header(tier: Tier.G), Pa(R.Single), Pa(R.Single), Pa(R.Single))));
        var v = Bat(calc, "G13B");
        Assert.Equal(7 / 4.0, v.Value);
        Assert.Equal("E", MetricCatalog.Default["G13B"].Text(v));   // 1.75 → 2＝E
    }

    /// <summary>打席に紐づかない走塁アウトは、打席の条件がある切り口では数えない。</summary>
    [Fact]
    public void RunnerOutWithoutAPitch_CountsOnlyWhenTheSplitIsAboutGames()
    {
        var g = Game(Header(), Pa(R.Strikeout)) with { RunnerOuts = new[] { new RunnerOutRecord(-1, 1, true, 5, 50, RunnerOutKind.HitAndRun) } };
        var calc = new MetricCalculator(Store(g));
        Assert.Equal(2.0, Pit(calc, "D3").Value);
        Assert.Equal(2.0, Pit(calc, "D3", AnalyticsSplits.LocalTournament).Value);
        Assert.Equal(1.0, Pit(calc, "D3", AnalyticsSplits.VsRightPitcher).Value);
    }

    // ===== 範囲・カウンタ =====

    private static (PlayerStatStore Stats, AnalyticsEventStore Events, GameResult[] Results) Played(int games = 12)
    {
        var results = Enumerable.Range(1, games).Select(s => AnalyticsObservationTests.Play((ulong)s)).ToArray();
        var stats = new PlayerStatStore();
        var events = new AnalyticsEventStore();
        for (var i = 0; i < games; i++)
        {
            var official = i % 2 == 0;
            stats.FoldGame(results[i], managerIsAway: true, isOfficial: official);
            events.Add(GameEventFactory.From(results[i], Header(seq: i, kind: official ? TournamentKind.Summer : null)));
        }
        return (stats, events, results);
    }

    /// <summary>基本成績はカウンタから＝既存の式と同じ値。記録だけから数えても同じ値になる。</summary>
    [Fact]
    public void BasicMetrics_MatchTheExistingFormulas_FromCountersAndFromEvents()
    {
        var (stats, events, _) = Played();
        var counters = new MetricCalculator(events, stats);
        var recorded = new MetricCalculator(events);
        foreach (var (scope, book) in new[] { (AnalyticsScope.Career, stats.Career), (AnalyticsScope.Official, stats.Official) })
            foreach (var (id, s) in book.Players)
            {
                var q = new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, id)) { Scope = scope };
                void Same(string metric, double expected, bool hasDenominator)
                {
                    foreach (var calc in new[] { counters, recorded })
                    {
                        var v = calc.Evaluate(metric, q);
                        if (!hasDenominator) Assert.Equal(MetricState.None, v.State);
                        else Assert.Equal(expected, v.Value!.Value, 10);
                    }
                }
                var b = s.Batting;
                var ab = b.AtBats > 0;
                Same("A12", b.Average, ab);
                Same("A13", b.Obp, b.AtBats + b.Walks + b.HitByPitches + b.SacrificeFlies > 0);
                Same("A14", b.Slg, ab);
                Same("A15", b.Ops, ab);
                Same("A25", b.StolenBaseRate, b.StolenBases + b.CaughtStealing > 0);
                foreach (var (m, n) in new[] { ("A1", b.Games), ("A2", b.PlateAppearances), ("A3", b.AtBats), ("A4", b.Hits), ("A5", b.Doubles),
                             ("A6", b.Triples), ("A7", b.HomeRuns), ("A8", b.Rbi), ("A10", b.Walks + b.HitByPitches), ("A11", b.StrikeOuts),
                             ("A24SB", b.StolenBases), ("A24CS", b.CaughtStealing), ("A26", s.Fielding.Errors),
                             ("A27", b.SacrificeHits), ("A28", b.SacrificeFlies), ("A29", b.Walks), ("A30", b.HitByPitches) })
                    Same(m, n, true);
                Same("A9", b.Runs, true);
                var p = s.Pitching;
                var outs = p.Outs > 0;
                Same("D2", p.Era, outs);
                Same("D14", p.Whip, outs);
                Same("D8", p.KPer9, outs);
                foreach (var (m, n) in new[] { ("D1", p.Games), ("D3", p.Outs), ("D4", p.Hits), ("D5", p.HomeRunsAllowed), ("D6", p.Walks + p.HitBatters), ("D7", p.StrikeOuts),
                             ("D19", p.GamesStarted), ("D20", p.Walks), ("D21", p.HitBatters) })
                    Same(m, n, true);
                Assert.Equal(p.EraText, MetricCatalog.Default["D2"].Text(counters.Evaluate("D2", q)));
                Assert.Equal(p.InningsText, MetricCatalog.Default["D3"].Text(counters.Evaluate("D3", q)));
            }
    }

    /// <summary>記録を入れる前の試合がカウンタにだけある: 基本成績は全期間、記録の指標は記録の試合だけ。</summary>
    [Fact]
    public void BeforeRecordingStarted_BasicsCoverEverything_OthersOnlyTheRecordedGames()
    {
        var (stats, _, results) = Played();
        var events = new AnalyticsEventStore();
        events.Add(GameEventFactory.From(results[11], Header()));
        var calc = new MetricCalculator(events, stats);
        var id = results[11].AwayBatting.First(b => b.PlateAppearances > 0).SourceId!.Value;
        var q = new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, id));
        var b = stats.Career.Get(id)!.Batting;
        Assert.Equal(b.PlateAppearances, calc.Evaluate("A2", q).Value);
        Assert.Equal(results[11].Log.Count(e => e.IsTop && e.BatterSourceId == id),
            calc.Evaluate("A2", q with { Splits = new[] { AnalyticsSplits.LocalTournament } }).Value);
        Assert.True(calc.Evaluate("A21", q).Denominator <= results[11].Log.Count(e => e.IsTop && e.BatterSourceId == id));
    }

    /// <summary>LOB%: 全部を記録の試合から数える（カウンタが全期間でも、記録の試合のぶんだけの値になる）。</summary>
    [Fact]
    public void Lob_IsCountedFromTheRecordedGames()
    {
        var (stats, events, results) = Played();
        var c = new AnalyticsCoefficients();
        var partial = new AnalyticsEventStore();
        foreach (var g in events.Games.Take(5)) partial.Add(g);
        var seen = 0;
        foreach (var (store, games) in new[] { (events, 12), (partial, 5) })
            foreach (var id in stats.Career.Players.Select(x => x.Key))
            {
                var key = new PlayerKey(MatchRecordBook.ManagerKey, id);
                var lines = results.Take(games).SelectMany(r => r.AwayPitching).Where(p => p.SourceId == id).ToArray();
                var on = lines.Sum(p => p.Hits + p.Walks + p.HitBatters) + store.BattersFacedBy(key).Count(x => x.Pa.Result == R.ReachedOnError);
                var den = on - c.LobHomeRunFactor * lines.Sum(p => p.HomeRunsAllowed);
                foreach (var calc in new[] { new MetricCalculator(store, stats), new MetricCalculator(store) })
                {
                    var v = calc.Evaluate("D17", new AnalyticsQuery(key));
                    if (den <= 0) { Assert.Equal(MetricState.None, v.State); continue; }
                    seen++;
                    Assert.Equal(Math.Clamp((on - lines.Sum(p => p.Runs)) / den, 0.0, 1.0), v.Value!.Value, 10);
                }
            }
        Assert.True(seen > 0);
    }

    /// <summary>LOB% は 0〜100% に収める（係数の置き方しだいで式の値は1を超え、失点が走者より多ければ負になる）。</summary>
    [Fact]
    public void Lob_IsClamped()
    {
        double? Lob(double factor, int allowed) => new MetricCalculator(
            Store(Sample() with { Runs = new[] { new RunsLine(false, 50, 0, allowed, 0) } }), null,
            new AnalyticsCoefficients { LobHomeRunFactor = factor }).Evaluate("D17", new AnalyticsQuery(Pitcher)).Value;
        Assert.Equal(1.0, Lob(6.5, 1));   // 分母 7−6.5＝0.5・分子 6
        Assert.Equal(0.0, Lob(0, 8));     // 走者7・失点8
    }

    /// <summary>得点・失点・自責点は、試合で分ける切り口では出し、場面で分ける切り口では「なし」。ボックススコアと一致する。</summary>
    [Fact]
    public void Runs_FollowSplitsByGame_AndAreMissingForSplitsByScene()
    {
        var (_, _, results) = Played();
        var store = new AnalyticsEventStore();
        for (var i = 0; i < results.Length; i++)
            store.Add(GameEventFactory.From(results[i], Header(seq: i, tier: i % 3 == 0 ? Tier.S : Tier.G, year: 1 + i / 6,
                kind: i % 2 == 0 ? TournamentKind.Autumn : TournamentKind.Jingu, week: 20) with
                { OwnGrades = results[i].AwayBatting.Where(b => b.SourceId is not null).Select(b => b.SourceId!.Value)
                    .Concat(results[i].AwayPitching.Where(p => p.SourceId is not null).Select(p => p.SourceId!.Value)).Distinct().ToDictionary(x => x, _ => 2) }));
        var calc = new MetricCalculator(store);
        var ids = results.SelectMany(r => r.AwayBatting).Where(b => b.SourceId is not null).Select(b => b.SourceId!.Value).Distinct().ToArray();
        long scored = 0, earned = 0;
        void Check(AnalyticsQuery q, Func<int, bool> game)
        {
            var mine = results.Where((_, i) => game(i)).ToArray();
            var id = q.Player.PlayerId;
            var runs = mine.SelectMany(r => r.AwayBatting).Where(b => b.SourceId == id).Sum(b => b.Runs);
            var lines = mine.SelectMany(r => r.AwayPitching).Where(p => p.SourceId == id).ToArray();
            Assert.Equal((double)runs, calc.Evaluate("A9", q).Value);
            var era = calc.Evaluate("D2", q);
            if (lines.Sum(p => p.Outs) == 0) Assert.Equal(MetricState.None, era.State);
            else Assert.Equal(lines.Sum(p => p.EarnedRuns) * 27.0 / lines.Sum(p => p.Outs), era.Value!.Value, 10);
            scored += runs; earned += lines.Sum(p => p.EarnedRuns);
        }
        foreach (var id in ids)
        {
            var q = new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, id));
            AnalyticsQuery By(AnalyticsSplit s) => q with { Splits = new[] { s } };
            Check(By(AnalyticsSplits.VsStrong), i => i % 3 == 0);
            Check(By(AnalyticsSplits.VsWeak), i => i % 3 != 0);
            Check(By(AnalyticsSplits.LocalTournament), i => i % 2 == 0);
            Check(By(AnalyticsSplits.NationalTournament), i => i % 2 == 1);
            Check(By(AnalyticsSplits.Tournament(2, TournamentKind.Autumn)), i => i >= 6 && i % 2 == 0);
            Check(By(AnalyticsSplits.GradePeriod(2, SeasonPeriod.Autumn)), _ => true);
            Check(By(AnalyticsSplits.GradePeriod(1, SeasonPeriod.Autumn)), _ => false);
            Check(q with { Scope = AnalyticsScope.Tournament(1, TournamentKind.Autumn) }, i => i < 6 && i % 2 == 0);
            foreach (var s in new[] { AnalyticsSplits.ScoringPosition, AnalyticsSplits.Close, AnalyticsSplits.Late, AnalyticsSplits.VsLeftPitcher, AnalyticsSplits.VsRightPitcher })
                foreach (var m in new[] { "A9", "D2", "D17" }) Assert.Equal(MetricState.None, calc.Evaluate(m, By(s)).State);
            foreach (var m in new[] { "D2", "D17" })
                Assert.Equal(MetricState.None, calc.Evaluate(m, q with { PitchType = PitchType.Fastball }).State);
        }
        Assert.True(scored > 0 && earned > 0);
    }

    /// <summary>直近10試合の得点・自責点は、出場を打者と投手で別々に数えた10試合のぶん。</summary>
    [Fact]
    public void Runs_InRecentGames_FollowBattingAndPitchingAppearancesSeparately()
    {
        // 番号 1〜10 は登板も打席もある試合、11〜20 は打席だけの試合。どの試合も本人の得点1・自責点2。
        var games = Enumerable.Range(1, 20).Select(n => Game(Header(seq: n), n <= 10
            ? new[] { Pa(R.Single), Pa(R.Strikeout) with { IsTop = false, BatterId = 60, PitcherId = 5 } }
            : new[] { Pa(R.Single) }) with { Runs = new[] { new RunsLine(true, 5, n <= 10 ? 1 : 3, n <= 10 ? 2 : 0, n <= 10 ? 2 : 0), new RunsLine(false, 5, 100, 100, 100), new RunsLine(true, 6, 100, 100, 100) } }).ToArray();
        var calc = new MetricCalculator(Store(games));
        Assert.Equal(30.0, Bat(calc, "A9", AnalyticsSplits.Recent).Value);
        Assert.Equal(54.0, calc.Evaluate("D2", new AnalyticsQuery(Batter) { Splits = new[] { AnalyticsSplits.Recent } }).Value);
    }

    /// <summary>学年は自校の選手のもの。相手校に同じ選手IDがいても、その学年を借りない。</summary>
    [Fact]
    public void Trend_DoesNotBorrowTheGradeOfAnOwnPlayerWithTheSameId()
    {
        var g = Game(Header() with { OwnGrades = new Dictionary<int, int> { [50] = 2 } }, Pa(R.Strikeout));
        Assert.Equal(1.0, Pit(new MetricCalculator(Store(g)), "D1").Value);
        Assert.All(new MetricCalculator(Store(g)).Trend("D1", new AnalyticsQuery(Pitcher)), t => Assert.Equal(MetricState.None, t.Value.State));
    }

    /// <summary>1球も記録が無くても、盗塁死を取った投手は登板に数える。</summary>
    [Fact]
    public void CaughtStealingOnly_IsAnAppearance()
    {
        var g = Game(Header(), Pa(R.Strikeout) with { PitcherId = 51 }) with
        {
            BaseRunning = new[] { new BaseRunningEvent(0, 1, true, 5, 50, 60, StealTarget.Second, false, false) },
        };
        var calc = new MetricCalculator(Store(g));
        Assert.Equal(1.0, Pit(calc, "D1").Value);
        Assert.Equal(1.0, Pit(calc, "D3").Value);
    }

    [Fact]
    public void TournamentScope_UsesTheArchive_ExceptTheMergedAutumn()
    {
        var r = AnalyticsObservationTests.Play(1);
        var id = r.AwayBatting.First(b => b.Hits > 0).SourceId!.Value;
        var line = r.AwayBatting.First(b => b.SourceId == id);
        var stats = new PlayerStatStore();
        stats.FoldGame(r, managerIsAway: true);
        var info = new Dictionary<int, (int, int)> { [id] = (2, 6) };
        stats.ArchiveCurrentTournament(TournamentSlot.SummerPref, info, year: 1);
        stats.ArchiveCurrentTournament(TournamentSlot.Autumn, info, year: 1);
        var calc = new MetricCalculator(new AnalyticsEventStore(), stats);
        double Pas(int year, TournamentKind kind) => calc.Evaluate("A2",
            new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, id)) { Scope = AnalyticsScope.Tournament(year, kind) }).Value!.Value;
        Assert.Equal(line.PlateAppearances, Pas(1, TournamentKind.Summer));
        Assert.Equal(0, Pas(2, TournamentKind.Summer));            // 別の年度
        Assert.Equal(0, Pas(1, TournamentKind.SummerKoshien));     // 別の大会
        Assert.Equal(0, Pas(1, TournamentKind.Autumn));            // 秋は県・地区・神宮が合算＝大会1つに分けられない
    }

    /// <summary>自校のカウンタは自校の選手にだけ使う（相手校の同じIDの選手に混ざらない）。</summary>
    [Fact]
    public void Counters_AreOnlyForTheManagersSchool()
    {
        var (stats, events, results) = Played();
        var calc = new MetricCalculator(events, stats);
        var id = results[0].AwayBatting[0].SourceId!.Value;
        Assert.NotEqual(0, calc.Evaluate("A2", new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, id))).Value);
        Assert.Equal(0, calc.Evaluate("A2", new AnalyticsQuery(new PlayerKey(77, id))).Value);
        Assert.Equal(0, calc.Evaluate("A2", new AnalyticsQuery(new PlayerKey(900, id))).Value);
    }

    // ===== 球種・順位・書式・拡張 =====

    [Fact]
    public void PitchTypesOf_ListsThrownTypesMostFirst()
        => Assert.Equal(new[] { PitchType.Slider, PitchType.Fastball }, Sampled.PitchTypesOf(new AnalyticsQuery(Pitcher)));

    [Fact]
    public void Rank_ComparesNormalValuesOnly_TiesShareTheRank()
    {
        PlateAppearanceEvent By(int id, R r) => Pa(r) with { BatterId = id };
        IEnumerable<PlateAppearanceEvent> Many(int id, int hits, int strikeouts)
            => Enumerable.Repeat(By(id, R.Single), hits).Concat(Enumerable.Repeat(By(id, R.Strikeout), strikeouts));
        // 5: .250 / 6: .500 / 7: .250 / 8: 1.000 だが打数不足 / 9: .100
        var calc = Calc(Many(5, 5, 15).Concat(Many(6, 10, 10)).Concat(Many(7, 5, 15)).Concat(Many(8, 3, 0)).Concat(Many(9, 2, 18)).ToArray());
        var team = new[] { 5, 6, 7, 8, 9, 10 }.Select(i => new PlayerKey(MatchRecordBook.ManagerKey, i)).ToArray();
        int? Rank(string metric, int id) => calc.Evaluate(metric, new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, id)), team).Rank;
        Assert.Equal(new int?[] { 2, 1, 2, null, 4, null }, new[] { 5, 6, 7, 8, 9, 10 }.Select(i => Rank("A12", i)));
        Assert.Equal(new int?[] { 2, 1, 2, null, 4, null }, new[] { 5, 6, 7, 8, 9, 10 }.Select(i => Rank("A17", i)));   // 三振率は低いほど良い
        Assert.Null(calc.Evaluate("A12", new AnalyticsQuery(Batter)).Rank);   // チームを渡さない
        Assert.Null(Rank("C1", 5));
        Assert.Equal(2, calc.EvaluateAll(MetricSubject.Batter, new AnalyticsQuery(Batter), team).First(v => v.MetricId == "A12").Rank);
    }

    /// <summary>能力で決まる分が0.10未満の指標と LOB% は順位を出さない。基準の分位も持たない（LOB% は持つ）。issue #1911・#2538。</summary>
    [Theory]
    [InlineData("A16")]
    [InlineData("A18")]
    [InlineData("A21")]
    [InlineData("A23")]
    [InlineData("B1")]
    [InlineData("B2")]
    [InlineData("B3")]
    [InlineData("B9")]
    [InlineData("B10")]
    [InlineData("B11")]
    [InlineData("B12")]
    [InlineData("C1")]
    [InlineData("C2")]
    [InlineData("C8")]
    [InlineData("C9")]
    [InlineData("D16")]
    [InlineData("PB2")]
    [InlineData("PB16")]
    [InlineData("A20")]   // ここから下の4つは、#2538 の測り直しで0.10を割った（2027-01-02 オーナー決定）
    [InlineData("A25")]
    [InlineData("B8")]
    [InlineData("B16")]
    public void MetricsThatDoNotReflectAbility_HaveNoRankAndNoQuantiles(string id)
    {
        Assert.Equal(MetricBaseline.None, MetricCatalog.Default[id].Baseline);
        Assert.False(new AnalyticsCoefficients().Quantiles.ContainsKey(id));
    }

    [Fact]
    public void Quantiles_BelongToExistingMetrics_AndAreSorted()
    {
        Assert.Equal(MetricBaseline.None, MetricCatalog.Default["D17"].Baseline);
        var q = new AnalyticsCoefficients().Quantiles;
        Assert.Equal(53, q.Count);
        Assert.All(q, x =>
        {
            Assert.Equal(x.Key, MetricCatalog.Default[x.Key].Id);
            Assert.Equal(5, x.Value.Count);
            Assert.Equal(x.Value.OrderBy(v => v), x.Value);
        });
    }

    /// <summary>測り直しで能力の差が出るようになった投手の5つは、順位と分位を持つ（#2538・2027-01-02 オーナー決定）。</summary>
    [Theory]
    [InlineData("D11", MetricBaseline.LowerIsBetter)]
    [InlineData("D12", MetricBaseline.LowerIsBetter)]
    [InlineData("PC3", MetricBaseline.HigherIsBetter)]
    [InlineData("PB8", MetricBaseline.LowerIsBetter)]
    [InlineData("PB9", MetricBaseline.HigherIsBetter)]
    public void PitcherMetricsThatNowReflectAbility_HaveRankAndQuantiles(string id, MetricBaseline expected)
    {
        Assert.Equal(expected, MetricCatalog.Default[id].Baseline);
        Assert.True(new AnalyticsCoefficients().Quantiles.ContainsKey(id));
    }

    /// <summary>選手側に良い向きは、投手側では逆になる。</summary>
    [Fact]
    public void Baseline_IsMirroredForPitchers()
    {
        foreach (var d in MetricCatalog.Default.Definitions.Where(d => d.Id.StartsWith("PC")))
        {
            var b = MetricCatalog.Default[d.Id.Substring(1)].Baseline;
            Assert.Equal(b == MetricBaseline.None ? MetricBaseline.None
                : b == MetricBaseline.HigherIsBetter ? MetricBaseline.LowerIsBetter : MetricBaseline.HigherIsBetter, d.Baseline);
        }
    }

    /// <summary>
    /// 投手の被打球の順位の向き（2026-12-05 オーナー承認）。打者に良い打球は投手に悪い。
    /// 被LD%・被IFFB% は、測り直しで能力の差が出るようになったので向きを付けた（0.13・0.13）。被Sweet Spot% は境目（0.10）なので優劣なし（設計書24 §3.2・#2538）。
    /// </summary>
    [Theory]
    [InlineData("PB1", MetricBaseline.None)]
    [InlineData("PB2", MetricBaseline.None)]
    [InlineData("PB3", MetricBaseline.None)]
    [InlineData("PB4", MetricBaseline.LowerIsBetter)]
    [InlineData("PB5", MetricBaseline.LowerIsBetter)]
    [InlineData("PB6", MetricBaseline.None)]
    [InlineData("PB7", MetricBaseline.None)]
    [InlineData("PB8", MetricBaseline.LowerIsBetter)]
    [InlineData("PB9", MetricBaseline.HigherIsBetter)]
    [InlineData("PB13", MetricBaseline.LowerIsBetter)]
    [InlineData("PB15", MetricBaseline.None)]
    [InlineData("PB16", MetricBaseline.None)]
    public void PitcherBattedBall_Baselines(string id, MetricBaseline expected)
    {
        var d = MetricCatalog.Default[id];
        Assert.Equal((MetricSubject.Pitcher, expected), (d.Subject, d.Baseline));
        Assert.Equal("被" + MetricCatalog.Default[id.Substring(1)].Name, d.Name);
        Assert.Equal(MetricCatalog.Default[id.Substring(1)].Minimum!(new AnalyticsCoefficients()), d.Minimum!(new AnalyticsCoefficients()));
    }

    /// <summary>被打球は「その投手が投げて決着した打席」の打球だけ（同じ試合のほかの投手の打席は数えない）。</summary>
    [Fact]
    public void PitcherBattedBall_CountsOnlyThePitchersOwnPlateAppearances()
    {
        var mine = Pa(R.InPlayOut, P(PitchKind.InPlay, true)) with { BattedBall = Ball(150, 10, 0, BattedBallClass.Grounder, FieldPosition.Shortstop) };
        var other = mine with
        {
            PitcherId = 51, BattedBall = Ball(100, 40, 0, BattedBallClass.Fly, FieldPosition.CenterField),
            Pitches = mine.Pitches.Select(p => p with { PitcherId = 51 }).ToArray(),
        };
        var calc = Calc(mine, other, mine with { BattedBall = Ball(100, 60, 70, BattedBallClass.Fly, FieldPosition.Catcher, foulFly: true) });
        Assert.Equal((1.0, 1.0), (Pit(calc, "PB6").Value!.Value, Pit(calc, "PB6").Denominator!.Value));
        Assert.Equal(150.0, Pit(calc, "PB13").Value);
        Assert.Equal(2.0, Bat(calc, "B6").Denominator);   // 打者は両方の投手から打っている（ファウルフライは除く）
    }

    [Theory]
    [InlineData("A12", 0.3333, ".333")]
    [InlineData("A12", 1.0, "1.000")]
    [InlineData("A12", 0.0, ".000")]
    [InlineData("A16", 0.1234, "12.3%")]
    [InlineData("A7", 3.0, "3")]
    [InlineData("A18", 0.5, "0.50")]
    [InlineData("B13", 130.04, "130.0")]
    [InlineData("D3", 28.0, "9 1/3")]
    [InlineData("G13B", 7.0, "S")]
    public void Text_FormatsTheValue(string id, double value, string text)
        => Assert.Equal(text, MetricCatalog.Default[id].Text(new MetricValue(id, value, null, null, MetricState.Normal)));

    [Fact]
    public void AddingOneDefinition_AddsAMetric()
    {
        var catalog = new MetricCatalog(MetricCatalog.Default.Definitions.Append(new MetricDefinition(
            "X1", "単打率", "説明", MetricSubject.Batter, MetricFormat.Rate, MetricBaseline.HigherIsBetter,
            x => MetricRaw.Ratio(x.Pas.Count(p => p.Result == R.Single), x.Pas.Count), c => c.MinPlateAppearances)));
        var calc = new MetricCalculator(Store(Sample()), catalog: catalog);
        var v = calc.EvaluateAll(MetricSubject.Batter, new AnalyticsQuery(Batter)).Single(x => x.MetricId == "X1");
        Assert.Equal((1 / 12.0, MetricState.Insufficient), (v.Value, v.State));
        Assert.Throws<ArgumentException>(() => new MetricCatalog(catalog.Definitions.Append(catalog["X1"])));   // 番号の重複
    }

    /// <summary>閾値は係数から読む（定義に焼き込まれていない）。</summary>
    [Fact]
    public void Thresholds_ComeFromTheCoefficients()
    {
        var c = new AnalyticsCoefficients
        {
            HardHitMinKmh = 200, BarrelMinKmh = 200, SweetSpotMinDeg = 80, SweetSpotMaxDeg = 90, CenterHalfWidthDeg = 90, HardMinRatio = 2,
            SoftMaxRatio = 2, FipConstant = 0, MinPlateAppearances = 1, MinBattedBalls = 1, MinPitches = 1, MinSwings = 1,
            MinFlyBalls = 1, MinBattersFaced = 1, MinPitchTypePitches = 1, StrongMinTier = Tier.S, WeakMaxTier = Tier.G,
        };
        var calc = new MetricCalculator(Store(Sample()), coefficients: c);
        foreach (var id in new[] { "B1", "B4", "B5", "B16" }) Assert.Equal(0.0, Bat(calc, id).Value);
        Assert.Equal(1.0, Bat(calc, "B3").Value);
        Assert.Equal(1.0, Bat(calc, "B11").Value);
        Assert.Equal(10.0, Pit(calc, "D18").Value!.Value, 9);
        Assert.All(calc.EvaluateAll(MetricSubject.Batter, new AnalyticsQuery(Batter)), v => Assert.NotEqual(MetricState.Insufficient, v.State));
        Assert.All(calc.EvaluateAll(MetricSubject.PitchType, new AnalyticsQuery(Pitcher) { PitchType = PitchType.Fastball }),
            v => Assert.NotEqual(MetricState.Insufficient, v.State));
        Assert.Equal(0.0, Bat(calc, "A2", AnalyticsSplits.VsStrong).Value);
    }
    // ===== 回転数（E2・F5。2026-12-03 オーナー決定・issue #1976） =====

    private static PlateAppearanceEvent FastballPa(int pitches)
        => Pa(R.Walk, Enumerable.Range(0, pitches).Select(_ => P(PitchKind.Ball, false, type: PitchType.Fastball)).ToArray());

    /// <summary>回転数は投げた球ごとに、その試合の見出しの行から引いて平均する（試合ごとに値が違ってもよい）。行の無い試合の球は分母に入れない。</summary>
    [Fact]
    public void SpinRate_AveragesTheRecordedValuePerThrownPitch()
    {
        var spin = (double rpm) => new[] { new PitchSpinLine(false, 50, PitchType.Fastball, rpm) };
        var calc = new MetricCalculator(Store(
            Game(Header(1) with { Spins = spin(2300) }, FastballPa(3)),
            Game(Header(2) with { Spins = spin(2200) }, FastballPa(1)),
            Game(Header(3), FastballPa(5))));   // 行の無い試合

        foreach (var (id, q) in new[]
        {
            ("E2", new AnalyticsQuery(Pitcher)),
            ("F5", new AnalyticsQuery(Pitcher) { PitchType = PitchType.Fastball }),
        })
        {
            var v = calc.Evaluate(id, q);
            Assert.Equal((2275.0, 9100.0, 4.0), (v.Value!.Value, v.Numerator!.Value, v.Denominator!.Value));
        }
        Assert.Equal(9, calc.Evaluate("F1", new AnalyticsQuery(Pitcher) { PitchType = PitchType.Fastball }).Value);
        Assert.Equal("2275", MetricCatalog.Default["E2"].Text(calc.Evaluate("E2", new AnalyticsQuery(Pitcher))));
    }

    [Fact]
    public void SpinRate_IsMissingWithoutARecordedLine_AndHasAMinimum()
    {
        var none = new MetricCalculator(Store(Game(Header(), FastballPa(60))));
        Assert.Equal(MetricState.None, none.Evaluate("E2", new AnalyticsQuery(Pitcher)).State);

        MetricState StateAt(string id, int n)
        {
            var calc = new MetricCalculator(Store(Game(
                Header() with { Spins = new[] { new PitchSpinLine(false, 50, PitchType.Fastball, 2200) } }, FastballPa(n))));
            return calc.Evaluate(id, new AnalyticsQuery(Pitcher) { PitchType = PitchType.Fastball }).State;
        }
        Assert.Equal(MetricState.Insufficient, StateAt("E2", 49));
        Assert.Equal(MetricState.Normal, StateAt("E2", 50));
        Assert.Equal(MetricState.Insufficient, StateAt("F5", 19));
        Assert.Equal(MetricState.Normal, StateAt("F5", 20));
    }

    /// <summary>画面に出す回転数は記録の値で、記録の値は物理層の回転数と同じ（球威 1・50・100 の境目を含む）。</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    [InlineData(100)]
    public void SpinRate_IsTheEnginesRpm_AtTheStuffBoundaries(int level)
    {
        var ctx = new GameContext();
        var attributes = new PitcherAttributes { Repertoire = new[] { PitchSlot.FastballOf(level) } };
        var slot = ctx.Batting.AbilityEffect.Pitcher(attributes).EffectiveRepertoire.Single();
        var axis = ctx.Pitching.AxisFor(PitchType.Fastball);
        // 回転数は代表の球速（既定の最速132−平均の落ち4＝128km/h）に比例する（issue #2250）。
        var spinKmh = PitchSpinModel.SpinVelocityKmh(ctx.Pitching, attributes);
        Assert.Equal(128.0, spinKmh, 9);
        var expected = spinKmh * ctx.Pitching.SpinRpmPerKmh * (1.0 + (slot.Power - 50) * ctx.Pitching.SpinPowerRatioPerLevel) * axis.RpmScale;
        Assert.Equal(expected, PitchSpinModel.ToRpmAndTilt(PitchSpinModel.FastballSpin(ctx.Pitching, spinKmh, slot.Power)).Rpm, 6);

        var team = StrengthTeamFactory.Create(55, "A", new Xoshiro256Random(4));
        var pitcher = team.BattingOrder[0] with { SourceId = 50, Pitching = attributes };
        var line = PitchSpinLines.Of(team with { BattingOrder = team.BattingOrder.Select((p, i) => i == 0 ? pitcher : p).ToArray() },
            false, ctx.Pitching, ctx.Batting.AbilityEffect).Single(l => l.PlayerId == 50 && l.Type == PitchType.Fastball);
        Assert.Equal(expected, line.Rpm, 6);

        var shown = new MetricCalculator(Store(Game(Header() with { Spins = new[] { line } }, FastballPa(50))))
            .Evaluate("E2", new AnalyticsQuery(Pitcher));
        Assert.Equal(expected, shown.Value!.Value, 6);
    }
}
