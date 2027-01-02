using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Metrics;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 指標の名前の説明を付けるかの判定（1か所）。英字を含む名前の指標にだけ付け、日本語だけの名前（打数・本塁打・打点・防御率など）には付けない
    /// （2026-12-02 オーナー指示）。タイルも選手分析の各枠もここを通る。
    /// </summary>
    public static class MetricTips
    {
        public static bool NameHasLatin(MetricDefinition def)
        {
            foreach (var c in def.Name)
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) return true;
            return false;
        }

        /// <summary>付ける説明の文字（何の数字か。読み方のある指標は、その下に読み方を1文ずつ）。付けない指標は空。</summary>
        public static string DescriptionFor(MetricDefinition def, bool allPitches = false)
        {
            if (!NameHasLatin(def)) return "";
            var text = (allPitches ? def.AllPitchesDescription : def.Description) ?? "";
            return string.IsNullOrEmpty(def.Reading) ? text : text + "\n" + def.Reading.Replace("。", "。\n").TrimEnd();
        }
    }

    /// <summary>
    /// 指標タイル（部品辞書・設計書24 §14・issue #1958）。指標名／値＋分母／チーム内の順位＋全国の分位。
    /// 文字は <see cref="MetricDefinition.Text"/>・<see cref="MetricStanding.TopPercent"/> が決めたものを並べるだけで、
    /// 画面側に式を書かない。名前の説明（<see cref="MetricDefinition.Description"/>）はカーソルを合わせたときだけ出す。
    ///
    /// <para>分母0（なし）は値を「-」にして順位・分位を出さない。サンプル不足は値を薄くし、順位・分位は出さない
    /// （<see cref="MetricValue.Rank"/> と <see cref="MetricStanding"/> が null を返す）。優劣の無い指標は順位・分位の行ごと出さない。</para>
    /// </summary>
    public sealed class MetricTileView : VisualElement
    {
        private readonly Label _name = new Label();
        private readonly Label _value = new Label();
        private readonly Label _denominator = new Label();
        private readonly VisualElement _standing = new VisualElement();
        private readonly Label _rank = new Label();
        private readonly Label _percent = new Label();

        public MetricTileView()
        {
            AddToClassList("mtile");

            _name.AddToClassList("mtile__name");
            _name.AddToClassList("f-body");
            Add(_name);

            var main = new VisualElement();
            main.AddToClassList("mtile__main");
            _value.AddToClassList("mtile__value");
            _value.AddToClassList("f-num-bd");
            _denominator.AddToClassList("mtile__den");
            _denominator.AddToClassList("f-num");
            main.Add(_value);
            main.Add(_denominator);
            Add(main);

            _standing.AddToClassList("mtile__standing");
            _rank.AddToClassList("mtile__rank");
            _rank.AddToClassList("f-body");
            _percent.AddToClassList("mtile__pct");
            _percent.AddToClassList("f-body");
            _standing.Add(_rank);
            _standing.Add(_percent);
            Add(_standing);
        }

        /// <summary>値の横に分母を出すか（見出しの主要指標のタイルでは出さない＝issue #1969）。</summary>
        public bool ShowDenominator { get; set; } = true;

        public void SetMetric(MetricDefinition definition, MetricValue value, AnalyticsCoefficients coefficients)
        {
            _name.text = definition.Name;
            HoverTip.Set(this, MetricTips.DescriptionFor(definition));
            _value.text = definition.Text(value);
            _denominator.text = value.Denominator is { } d ? "(" + ((long)System.Math.Round(d)).ToString() + ")" : "";
            _denominator.style.display = value.Denominator is null || !ShowDenominator ? DisplayStyle.None : DisplayStyle.Flex;

            EnableInClassList("mtile--dim", value.State == MetricState.Insufficient);
            EnableInClassList("mtile--none", value.State == MetricState.None);

            var top = MetricStanding.TopPercent(definition, value, coefficients);
            var hasRank = value.Rank is not null;
            _rank.text = hasRank ? "チーム" + value.Rank + "位" : "";
            _rank.style.display = hasRank ? DisplayStyle.Flex : DisplayStyle.None;
            _percent.text = top is { } t ? "上位" + t + "%" : "";
            _percent.style.display = top is null ? DisplayStyle.None : DisplayStyle.Flex;
            _standing.style.display = hasRank || top is not null ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
