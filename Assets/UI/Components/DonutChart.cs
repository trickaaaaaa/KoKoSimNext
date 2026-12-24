using System.Collections.Generic;
using KokoSim.Engine.Analytics.Metrics;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// ドーナツ（割合の内訳・部品辞書・設計書24 §14・issue #1958）。左に輪、右に凡例（色見本＋名前＋値）。
    /// 輪の真ん中には分母を出す。分母0は輪を地の色だけにして値を「-」、サンプル不足は輪と値を薄くする。
    ///
    /// <para>色は C# に持たない。凡例の色見本（<c>.dn__sw--*</c>＝scorebook.uss の <c>--sbk-cat-*</c>）の
    /// 解決済み背景色をそのまま輪に使う（GrowthChartView と同じ流儀）。</para>
    /// </summary>
    public sealed class DonutChartView : VisualElement
    {
        private const float Thickness = 24f;
        private const float GapDeg = 2f;

        private readonly VisualElement _ring;
        private readonly Label _center;
        private readonly VisualElement _legend;
        private readonly List<MetricShare> _shares = new List<MetricShare>();
        private readonly List<VisualElement> _swatches = new List<VisualElement>();

        public DonutChartView()
        {
            AddToClassList("dn");

            _ring = new VisualElement();
            _ring.AddToClassList("dn__ring");
            _ring.generateVisualContent += OnPaint;
            _ring.RegisterCallback<GeometryChangedEvent>(_ => _ring.MarkDirtyRepaint());
            Add(_ring);

            _center = new Label();
            _center.AddToClassList("dn__center");
            _center.AddToClassList("f-num-bd");
            _center.pickingMode = PickingMode.Ignore;
            _ring.Add(_center);

            _legend = new VisualElement();
            _legend.AddToClassList("dn__legend");
            Add(_legend);
        }

        /// <param name="shares">内訳（描く順）。</param>
        /// <param name="colorKeys">色（<c>dn__sw--</c> の修飾子。cat-1〜cat-4）。項目と同じ数。</param>
        /// <param name="centerText">輪の真ん中の文字。null なら先頭項目の分母（なしは「-」）。</param>
        public void SetData(IReadOnlyList<MetricShare> shares, IReadOnlyList<string> colorKeys, string centerText = null)
        {
            _shares.Clear();
            _swatches.Clear();
            _legend.Clear();
            if (shares != null) _shares.AddRange(shares);

            var allNone = true;
            var insufficient = false;
            foreach (var s in _shares)
            {
                if (s.State != MetricState.None) allNone = false;
                if (s.State == MetricState.Insufficient) insufficient = true;
            }
            EnableInClassList("dn--dim", insufficient);
            EnableInClassList("dn--none", allNone);

            for (var i = 0; i < _shares.Count; i++)
            {
                var s = _shares[i];
                var row = new VisualElement();
                row.AddToClassList("dn__lg");
                HoverTip.Set(row, s.Description);
                var sw = new VisualElement();
                sw.AddToClassList("dn__sw");
                if (colorKeys != null && i < colorKeys.Count && !string.IsNullOrEmpty(colorKeys[i]))
                    sw.AddToClassList("dn__sw--" + colorKeys[i]);
                sw.RegisterCallback<GeometryChangedEvent>(_ => _ring.MarkDirtyRepaint());
                row.Add(sw);
                _swatches.Add(sw);

                var name = new Label(s.Name);
                name.AddToClassList("dn__lg-name");
                name.AddToClassList("f-body");
                row.Add(name);

                var val = new Label(s.Text);
                val.AddToClassList("dn__lg-val");
                val.AddToClassList("f-num");
                row.Add(val);

                _legend.Add(row);
            }

            _center.text = centerText ?? CenterOf(_shares);
            _ring.MarkDirtyRepaint();
        }

        private static string CenterOf(List<MetricShare> shares)
        {
            if (shares.Count == 0 || shares[0].Denominator is not { } n || n <= 0) return "-";
            return ((long)System.Math.Round(n)).ToString();
        }

        private void OnPaint(MeshGenerationContext ctx)
        {
            var rect = _ring.contentRect;
            var size = Mathf.Min(rect.width, rect.height);
            if (size < Thickness * 2f) return;
            var p = ctx.painter2D;
            var center = new Vector2(rect.width * 0.5f, rect.height * 0.5f);
            var radius = size * 0.5f - Thickness * 0.5f;

            p.lineWidth = Thickness;
            p.lineCap = LineCap.Butt;
            p.strokeColor = _ring.resolvedStyle.color;
            p.BeginPath();
            p.Arc(center, radius, 0f, 360f);
            p.Stroke();

            var start = -90f;
            for (var i = 0; i < _shares.Count && i < _swatches.Count; i++)
            {
                var sweep = _shares[i].Amount * 360f;
                if (sweep <= 0.01f) continue;
                var gap = sweep >= 359f ? 0f : Mathf.Min(GapDeg, sweep * 0.5f);
                p.strokeColor = _swatches[i].resolvedStyle.backgroundColor;
                p.BeginPath();
                p.Arc(center, radius, start + gap * 0.5f, start + sweep - gap * 0.5f);
                p.Stroke();
                start += sweep;
            }
        }
    }
}
