using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 変化量の散布図（部品辞書・設計書24 §6 E9・issue #1960。2026-12-02 のリデザインで同心円の形に）。
    /// 横＝横変化（投げ手側が＋）・縦＝縦変化（cm）。中心から <see cref="OuterPx"/> の位置が ±<see cref="HalfRangeCm"/>。
    /// 半分と外の2つの円、縦横の軸、軸の端に目盛り。点の色は呼び出し側が球種ごとに渡す（球種チャートと同じ色）。
    /// 外へ出た点は外の円に寄せる。
    /// </summary>
    public sealed class MovementScatterView : VisualElement
    {
        public const float HalfRangeCm = 65f;
        private const float OuterPx = 66f;
        private const float Radius = 4f;

        private static readonly CustomStyleProperty<Color> AxisProp = new("--scatter-axis");
        private static readonly CustomStyleProperty<Color> RingProp = new("--scatter-ring");

        private readonly List<(float X, float Y, Color Color)> _dots = new List<(float, float, Color)>();
        private Color _axis = new Color32(0xb5, 0xaf, 0xa4, 0xff);
        private Color _ring = new Color32(0xde, 0xd8, 0xcb, 0xff);

        public MovementScatterView()
        {
            AddToClassList("mscatter");
            generateVisualContent += OnPaint;
            RegisterCallback<CustomStyleResolvedEvent>(OnStyles);
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
            AddTick("+" + HalfRangeCm, "mscatter__tick--top");
            AddTick("−" + HalfRangeCm, "mscatter__tick--bottom");
            AddTick("−" + HalfRangeCm, "mscatter__tick--left");
            AddTick("+" + HalfRangeCm, "mscatter__tick--right");
        }

        /// <param name="dots">横変化[cm]（投げ手側＋）・縦変化[cm]・点の色。</param>
        public void SetDots(IEnumerable<(float ArmSideCm, float VerticalCm, Color Color)> dots)
        {
            _dots.Clear();
            foreach (var d in dots) _dots.Add(d);
            MarkDirtyRepaint();
        }

        private void AddTick(string text, string cls)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("mscatter__tick");
            l.AddToClassList(cls);
            l.AddToClassList("f-num");
            Add(l);
        }

        private void OnStyles(CustomStyleResolvedEvent e)
        {
            var cs = e.customStyle;
            if (cs.TryGetValue(AxisProp, out var a)) _axis = a;
            if (cs.TryGetValue(RingProp, out var r)) _ring = r;
            MarkDirtyRepaint();
        }

        private void OnPaint(MeshGenerationContext ctx)
        {
            var r = contentRect;
            if (r.width < 4f || r.height < 4f) return;
            var p = ctx.painter2D;
            var c = new Vector2(r.width * 0.5f, r.height * 0.5f);
            var outer = Mathf.Min(OuterPx, Mathf.Min(c.x, c.y) - 2f);

            p.strokeColor = _ring;
            p.lineWidth = 1f;
            foreach (var rad in new[] { outer * 0.5f, outer })
            {
                p.BeginPath(); p.Arc(c, rad, 0f, 360f); p.ClosePath(); p.Stroke();
            }
            p.strokeColor = _axis;
            p.BeginPath(); p.MoveTo(new Vector2(c.x, c.y - outer)); p.LineTo(new Vector2(c.x, c.y + outer)); p.Stroke();
            p.BeginPath(); p.MoveTo(new Vector2(c.x - outer, c.y)); p.LineTo(new Vector2(c.x + outer, c.y)); p.Stroke();

            foreach (var (x, y, color) in _dots)
            {
                var v = new Vector2(x, -y) / HalfRangeCm * outer;
                if (v.magnitude > outer) v = v.normalized * outer;
                p.fillColor = color;
                p.BeginPath();
                p.Arc(c + v, Radius, 0f, 360f);
                p.ClosePath();
                p.Fill();
            }
        }
    }
}
