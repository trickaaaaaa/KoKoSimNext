using KokoSim.Engine.Analytics.Metrics;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 割合の1項目（ドーナツ・打球方向図が受け取る形）。値・状態・分母は <see cref="MetricValue"/> のまま運ぶ
    /// ＝画面に計算や丸めを書かない（設計書24 §14）。
    /// </summary>
    public readonly struct MetricShare
    {
        public readonly string Name;
        public readonly string Text;
        public readonly double? Fraction;
        public readonly double? Denominator;
        public readonly MetricState State;
        public readonly string Description;

        public MetricShare(string name, string text, double? fraction, double? denominator, MetricState state, string description)
        {
            Name = name; Text = text; Fraction = fraction; Denominator = denominator; State = state; Description = description;
        }

        public static MetricShare From(MetricDefinition definition, MetricValue value)
            => new MetricShare(definition.Name, definition.Text(value), value.Value, value.Denominator, value.State, definition.Description);

        /// <summary>描く割合（なしは0）。</summary>
        public float Amount => Fraction is { } f && State != MetricState.None ? (float)System.Math.Max(0.0, System.Math.Min(1.0, f)) : 0f;
    }
}
