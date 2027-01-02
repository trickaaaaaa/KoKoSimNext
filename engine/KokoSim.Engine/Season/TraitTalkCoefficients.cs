using System.Collections.Generic;

namespace KokoSim.Engine.Season;

/// <summary>成績から見える特徴の会話（issue #3672・設計書03 §5.6b）の係数。正典は data/coefficients.yaml の trait_talk。</summary>
public sealed class TraitTalkCoefficients
{
    /// <summary>次の話まで最低何週あけるか（月に1回くらいまで）。</summary>
    public int GapWeeks { get; set; } = 4;
    /// <summary>最後の試合から何週以内に話すか（試合の無い冬には話さない）。</summary>
    public int RecentGameWeeks { get; set; } = 2;
    /// <summary>同じ選手の話を、次にするまでの週。</summary>
    public int SamePlayerGapWeeks { get; set; } = 12;
    /// <summary>伸びの言葉で同じことを話した選手に、成績の話をしない週（成績は遅れて動く）。</summary>
    public int AfterGrowthWordWeeks { get; set; } = 12;
    /// <summary>はっきり度の下限（全国の散らばりの何倍離れていれば言うか）。目印が2つの話題は、両方がこの線を越えたとき。</summary>
    public double Line { get; set; } = 1.2;
    public double PairLine { get; set; } = 0.8;
    /// <summary>分野ごとの回数の比（打撃・投球・守備）。</summary>
    public double BattingWeight { get; set; } = 3.0;
    public double PitchingWeight { get; set; } = 2.0;
    public double FieldingWeight { get; set; } = 1.0;

    /// <summary>話してよい分母の下限。選手分析の「サンプル不足」の約3倍＝1人の打席は年に100前後しかなく、揺れが大きい。</summary>
    public IReadOnlyDictionary<string, int> Minimums { get; set; } = new Dictionary<string, int>
    {
        ["B4"] = 45, ["B13"] = 45, ["B15"] = 45,
        ["C3"] = 120, ["C4"] = 90,
        ["PC7"] = 300, ["PC9"] = 300, ["PB4"] = 60, ["PB6"] = 60, ["F10"] = 90,
        ["H1"] = 25, ["H2"] = 30, ["H7"] = 20,
    };

    /// <summary>
    /// 指標ごとの全国の真ん中・低い側の散らばり・高い側の散らばり（標準偏差に直した値）。強さ50のチームの1年ぶん（48試合）で測った
    /// 10・50・90%点から出す（2027-01-02）。上下で幅が違うので分ける（Contact% は上が詰まっていて、1つの幅だと良い話がほぼ出ない）。
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<double>> Norms { get; set; } = new Dictionary<string, IReadOnlyList<double>>
    {
        ["B4"] = new[] { 0.231, 0.069, 0.078 },
        ["B13"] = new[] { 131.42, 3.78, 3.32 },
        ["B15"] = new[] { 13.24, 2.40, 2.84 },
        ["C3"] = new[] { 0.279, 0.037, 0.041 },
        ["C4"] = new[] { 0.850, 0.050, 0.031 },
        ["PC7"] = new[] { 0.062, 0.015, 0.026 },
        ["PC9"] = new[] { 0.516, 0.045, 0.049 },
        ["PB4"] = new[] { 0.244, 0.055, 0.047 },
        ["PB6"] = new[] { 0.332, 0.041, 0.058 },
        ["F10"] = new[] { 0.874, 0.045, 0.030 },
        ["H1"] = new[] { 0.254, 0.114, 0.156 },
        ["H2"] = new[] { 0.494, 0.165, 0.145 },
        ["H7"] = new[] { 0.351, 0.068, 0.120 },
    };

    /// <summary>チームの中でも比べるのに要る人数（自分を含む・分母が足りている選手だけ）。足りなければ全国とだけ比べる。</summary>
    public int TeamCompareMin { get; set; } = 4;

    /// <summary>野手の指標を数える打席の下限（これより少なければ、どの分母も足りない）。</summary>
    public int MinimumAppearances { get; set; } = 30;
    /// <summary>投手の指標を数える球数の下限（同じ）。</summary>
    public int MinimumPitches { get; set; } = 150;

    public int MinimumOf(string metricId) => Minimums.TryGetValue(metricId, out var n) ? n : int.MaxValue;

    public double WeightOf(TraitTalkGroup g) => g switch
    {
        TraitTalkGroup.Batting => BattingWeight,
        TraitTalkGroup.Pitching => PitchingWeight,
        _ => FieldingWeight,
    };
}
