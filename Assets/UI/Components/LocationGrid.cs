using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Metrics;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 投球位置の濃淡図（5×5・部品辞書・設計書24 §14.1・issue #1960）。捕手から見た向き。
    /// 真ん中の3×3 にゾーンの枠線（墨の2px）。マスの間隔1px・濃さは不透明度6%〜92%（2026-12-02 のリデザイン）。いちばん多いマスをいちばん濃くする（色は USS の <c>--locgrid-fill</c>）。
    /// 値は <see cref="ZoneGridMetrics.PitchLocation"/> の25マス（上の段の左から）をそのまま受け取る。
    /// 投球0は枠だけ、サンプル不足は全体を薄く。マスにカーソルを合わせると割合と球数。
    /// </summary>
    public sealed class LocationGridView : VisualElement
    {
        private const float MinAlpha = 0.06f;
        private const float MaxAlpha = 0.92f;
        private static readonly CustomStyleProperty<Color> FillProp = new("--locgrid-fill");

        private readonly List<VisualElement> _cells = new List<VisualElement>();
        private IReadOnlyList<MetricValue> _values = new List<MetricValue>();
        private Color _fill = new Color32(0xc0, 0x45, 0x3a, 0xff);

        public LocationGridView()
        {
            AddToClassList("locgrid");
            for (var i = 0; i < 25; i++)
            {
                var cell = new VisualElement();
                cell.AddToClassList("locgrid__cell");
                // マスの間隔1px（右端の列・下端の段には付けない）。
                if (i % 5 != 4) cell.style.marginRight = 1;
                if (i / 5 != 4) cell.style.marginBottom = 1;
                Add(cell);
                _cells.Add(cell);
            }
            var zone = new VisualElement { pickingMode = PickingMode.Ignore };
            zone.AddToClassList("locgrid__zone");
            Add(zone);
            RegisterCallback<CustomStyleResolvedEvent>(e =>
            {
                if (e.customStyle.TryGetValue(FillProp, out var c)) _fill = c;
                Paint();
            });
        }

        public void SetValues(IReadOnlyList<MetricValue> values)
        {
            _values = values ?? new List<MetricValue>();
            EnableInClassList("locgrid--dim", _values.Any(v => v.State == MetricState.Insufficient));
            Paint();
        }

        private void Paint()
        {
            var max = _values.Where(v => v.Value is not null).Select(v => v.Value.Value).DefaultIfEmpty(0).Max();
            for (var i = 0; i < _cells.Count; i++)
            {
                var v = i < _values.Count ? _values[i] : null;
                var share = v?.Value ?? 0;
                var a = max > 0 ? Mathf.Lerp(MinAlpha, MaxAlpha, (float)(share / max)) : 0f;
                _cells[i].style.backgroundColor = new Color(_fill.r, _fill.g, _fill.b, v?.Value is null ? 0f : a);
                HoverTip.Set(_cells[i], v?.Value is { } s && v.Numerator is { } n ? (s * 100).ToString("0.0") + "%（" + (long)n + "球）" : "");
            }
        }
    }
}
