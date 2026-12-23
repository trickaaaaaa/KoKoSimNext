using System.Collections.Generic;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Unity.Member;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 打球方向図（Pull・Center・Oppo の割合・部品辞書・設計書24 §14・issue #1958）。
    /// 土台は <see cref="BaseballFieldElement"/>（球場座標→画面の変換を共有）。その上に、本塁からフェンスまでの
    /// 3つの扇を重ねる。割合が多い扇ほど濃く、扇の真ん中に名前と値を置く。
    /// 分母0は扇を塗らず値を「-」、サンプル不足は扇と値を薄くする。
    ///
    /// <para>Pull の向き: 右打者は左翼側、左打者は右翼側（<c>pullOnLeft</c>）。中央帯の幅は
    /// <c>AnalyticsCoefficients.CenterHalfWidthDeg</c>（指標の定義と同じ値を呼び出し側が渡す）。</para>
    /// </summary>
    public sealed class SprayChartView : VisualElement
    {
        private const float WingDeg = 45f;
        private const float MinAlpha = 0.16f;
        private const float MaxAlpha = 0.62f;
        private const float AspectHeightPerWidth = 0.8f;

        private readonly BaseballFieldElement _field = new BaseballFieldElement();
        private readonly VisualElement _overlay;
        private readonly Label[] _names = new Label[3];
        private readonly Label[] _values = new Label[3];
        private readonly VisualElement[] _tags = new VisualElement[3];
        private readonly MetricShare[] _shares = new MetricShare[3];
        private float _centerHalfDeg = 15f;
        private bool _pullOnLeft = true;

        public SprayChartView()
        {
            AddToClassList("spray");
            Add(_field);

            _overlay = new VisualElement { pickingMode = PickingMode.Ignore };
            _overlay.AddToClassList("spray__overlay");
            _overlay.generateVisualContent += OnPaint;
            Add(_overlay);

            for (var i = 0; i < 3; i++)
            {
                var tag = new VisualElement { pickingMode = PickingMode.Position };
                tag.AddToClassList("spray__tag");
                var n = new Label();
                n.AddToClassList("spray__name");
                n.AddToClassList("f-body-bd");
                var v = new Label();
                v.AddToClassList("spray__val");
                v.AddToClassList("f-num-bd");
                tag.Add(n); tag.Add(v);
                Add(tag);
                _tags[i] = tag; _names[i] = n; _values[i] = v;
            }

            RegisterCallback<GeometryChangedEvent>(_ => OnGeometry());
        }

        /// <param name="pull">Pull%</param>
        /// <param name="center">Center%</param>
        /// <param name="oppo">Oppo%</param>
        /// <param name="pullOnLeft">引っ張る側が画面の左（右打者＝左翼側）か。</param>
        /// <param name="centerHalfWidthDeg">中央帯の片側の幅（度）。</param>
        public void SetData(MetricShare pull, MetricShare center, MetricShare oppo, bool pullOnLeft, float centerHalfWidthDeg = 15f)
        {
            _shares[0] = pull; _shares[1] = center; _shares[2] = oppo;
            _pullOnLeft = pullOnLeft;
            _centerHalfDeg = centerHalfWidthDeg;

            var insufficient = false;
            var allNone = true;
            for (var i = 0; i < 3; i++)
            {
                _names[i].text = _shares[i].Name;
                _values[i].text = _shares[i].Text;
                HoverTip.Set(_tags[i], _shares[i].Description);
                if (_shares[i].State == MetricState.Insufficient) insufficient = true;
                if (_shares[i].State != MetricState.None) allNone = false;
            }
            EnableInClassList("spray--dim", insufficient);
            EnableInClassList("spray--none", allNone);
            OnGeometry();
            _overlay.MarkDirtyRepaint();
        }

        // 扇の並び（画面の左→右）。0=Pull 1=Center 2=Oppo のどれが左端かは打席の向きで決まる。
        private int[] LeftToRight => _pullOnLeft ? new[] { 0, 1, 2 } : new[] { 2, 1, 0 };

        private void OnGeometry()
        {
            var w = contentRect.width;
            if (float.IsNaN(w) || w < 4f) return;
            var h = Mathf.Round(w * AspectHeightPerWidth);
            if (!Mathf.Approximately(style.height.value.value, h)) style.height = h;

            var order = LeftToRight;
            for (var slot = 0; slot < 3; slot++)
            {
                var (a, b) = Bounds(slot);
                var mid = (a + b) * 0.5f * Mathf.Deg2Rad;
                var r = _field.FenceRadius(mid) * 0.62f;
                var pt = _field.FieldToLocal(new Vector2(r * Mathf.Sin(mid), r * Mathf.Cos(mid)));
                var tag = _tags[order[slot]];
                tag.style.left = pt.x;
                tag.style.top = pt.y;
            }
            _overlay.MarkDirtyRepaint();
        }

        // 左から slot 番目の扇の角度範囲[度]（中堅=0・左翼側が負）。
        private (float, float) Bounds(int slot)
        {
            var c = _centerHalfDeg;
            return slot == 0 ? (-WingDeg, -c) : slot == 1 ? (-c, c) : (c, WingDeg);
        }

        private void OnPaint(MeshGenerationContext ctx)
        {
            var rect = _overlay.contentRect;
            if (rect.width < 4f || rect.height < 4f) return;
            var p = ctx.painter2D;
            var ink = _overlay.resolvedStyle.color;
            var order = LeftToRight;

            var max = 0f;
            for (var i = 0; i < 3; i++) max = Mathf.Max(max, _shares[i].Amount);
            if (max <= 0f) return;

            var home = _field.FieldToLocal(Vector2.zero);
            for (var slot = 0; slot < 3; slot++)
            {
                var share = _shares[order[slot]];
                if (share.State == MetricState.None) continue;
                var (a, b) = Bounds(slot);
                var alpha = Mathf.Lerp(MinAlpha, MaxAlpha, share.Amount / max);

                p.fillColor = new Color(ink.r, ink.g, ink.b, alpha);
                p.BeginPath();
                p.MoveTo(home);
                const int steps = 24;
                for (var k = 0; k <= steps; k++)
                {
                    var th = Mathf.Lerp(a, b, k / (float)steps) * Mathf.Deg2Rad;
                    var r = _field.FenceRadius(th);
                    p.LineTo(_field.FieldToLocal(new Vector2(r * Mathf.Sin(th), r * Mathf.Cos(th))));
                }
                p.ClosePath();
                p.Fill();
            }
        }
    }
}
