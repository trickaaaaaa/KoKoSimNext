using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 変化量の散布図（部品辞書・設計書24 §6 E9・issue #1960）。横＝横変化（投げ手側が＋）・縦＝縦変化（cm）。
    /// 点の色は球種の順番（0〜5）で USS の <c>--scatter-t0〜t5</c> から引く。真ん中の十字が変化0。
    /// 軸の幅は ±<see cref="HalfRangeCm"/>（外へ出た点は枠に寄せる）。
    /// </summary>
    public sealed class MovementScatterView : VisualElement
    {
        public const float HalfRangeCm = 65f;
        private const float Radius = 3.2f;

        private static readonly CustomStyleProperty<Color> AxisProp = new("--scatter-axis");
        private static readonly CustomStyleProperty<Color>[] TypeProps =
        {
            new("--scatter-t0"), new("--scatter-t1"), new("--scatter-t2"),
            new("--scatter-t3"), new("--scatter-t4"), new("--scatter-t5"),
        };

        private readonly List<(float X, float Y, int Slot)> _dots = new List<(float, float, int)>();
        private readonly Color[] _colors = new Color[6];
        private Color _axis = new Color(0.85f, 0.83f, 0.78f);

        public MovementScatterView()
        {
            AddToClassList("mscatter");
            for (var i = 0; i < _colors.Length; i++) _colors[i] = Color.gray;
            generateVisualContent += OnPaint;
            RegisterCallback<CustomStyleResolvedEvent>(OnStyles);
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
            AddTick("+" + HalfRangeCm, "right", 0.5f, true);
            AddTick("−" + HalfRangeCm, "left", 0.5f, true);
            AddTick("+" + HalfRangeCm, "top", 0.5f, false);
            AddTick("−" + HalfRangeCm, "bottom", 0.5f, false);
        }

        /// <param name="dots">横変化[cm]（投げ手側＋）・縦変化[cm]・球種の順番（0〜5）。</param>
        public void SetDots(IEnumerable<(float ArmSideCm, float VerticalCm, int Slot)> dots)
        {
            _dots.Clear();
            foreach (var d in dots) _dots.Add(d);
            MarkDirtyRepaint();
        }

        private void AddTick(string text, string edge, float at, bool horizontal)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("mscatter__tick");
            l.AddToClassList("f-num");
            if (edge == "right") { l.style.right = 3; l.style.top = Length.Percent(at * 100f); }
            else if (edge == "left") { l.style.left = 3; l.style.top = Length.Percent(at * 100f); }
            else if (edge == "top") { l.style.top = 1; l.style.left = Length.Percent(at * 100f); }
            else { l.style.bottom = 1; l.style.left = Length.Percent(at * 100f); }
            l.style.marginLeft = horizontal ? 0 : 3;
            Add(l);
        }

        private void OnStyles(CustomStyleResolvedEvent e)
        {
            var cs = e.customStyle;
            if (cs.TryGetValue(AxisProp, out var a)) _axis = a;
            for (var i = 0; i < TypeProps.Length; i++)
                if (cs.TryGetValue(TypeProps[i], out var c)) _colors[i] = c;
            MarkDirtyRepaint();
        }

        private void OnPaint(MeshGenerationContext ctx)
        {
            var r = contentRect;
            if (r.width < 4f || r.height < 4f) return;
            var p = ctx.painter2D;
            var cx = r.width * 0.5f;
            var cy = r.height * 0.5f;

            p.strokeColor = _axis;
            p.lineWidth = 1f;
            p.BeginPath(); p.MoveTo(new Vector2(cx, 0)); p.LineTo(new Vector2(cx, r.height)); p.Stroke();
            p.BeginPath(); p.MoveTo(new Vector2(0, cy)); p.LineTo(new Vector2(r.width, cy)); p.Stroke();

            foreach (var (x, y, slot) in _dots)
            {
                var px = cx + Mathf.Clamp(x / HalfRangeCm, -1f, 1f) * (cx - Radius);
                var py = cy - Mathf.Clamp(y / HalfRangeCm, -1f, 1f) * (cy - Radius);
                p.fillColor = _colors[Mathf.Clamp(slot, 0, _colors.Length - 1)];
                p.BeginPath();
                p.Arc(new Vector2(px, py), Radius, 0f, 360f);
                p.ClosePath();
                p.Fill();
            }
        }
    }
}
