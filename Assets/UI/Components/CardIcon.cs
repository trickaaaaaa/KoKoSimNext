using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// カードの見出しの帯に置く丸いアイコン（部品辞書・選手分析のリデザイン 2026-12-02）。
    /// 地の丸は USS（<c>.card-icon</c> の背景色）、中の白い線画をここで描く。線画は 24×24 の座標で持ち、
    /// 部品の大きさに合わせて縮める（モックの SVG をそのまま写した形）。
    /// </summary>
    public sealed class CardIconView : VisualElement
    {
        public enum Kind
        {
            Bat, Field, Bolt, Bars, Grid, Eye, Swap, Trophy, Diamond, Calendar, List,
            Ball, Pitch, Move, Target, Wave,
        }

        private const float GlyphPx = 14f;
        private const float StrokeVb = 2.2f;
        private readonly Kind _kind;

        public CardIconView(Kind kind)
        {
            _kind = kind;
            AddToClassList("card-icon");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += OnPaint;
        }

        private void OnPaint(MeshGenerationContext ctx)
        {
            var r = contentRect;
            if (r.width < 4f) return;
            var s = GlyphPx / 24f;
            var o = new Vector2((r.width - GlyphPx) * 0.5f, (r.height - GlyphPx) * 0.5f);
            var g = new Glyph(ctx.painter2D, o, s);
            g.P.strokeColor = Color.white;
            g.P.lineWidth = StrokeVb * s;
            g.P.lineCap = LineCap.Round;
            g.P.lineJoin = LineJoin.Round;
            switch (_kind)
            {
                case Kind.Bat:
                    g.Line(5, 19, 15, 9);
                    g.P.lineWidth = 4f * s; g.Line(14, 10, 19, 5); g.P.lineWidth = StrokeVb * s;
                    g.Circle(18.5f, 17.5f, 2.2f);
                    break;
                case Kind.Field:
                    g.P.BeginPath(); g.P.MoveTo(g.V(12, 20)); g.P.LineTo(g.V(3, 11));
                    g.P.Arc(g.V(12, 20), 12.73f * s, 225f, 315f); g.P.ClosePath(); g.P.Stroke();
                    g.Poly(true, 12, 20, 8, 16, 12, 12, 16, 16);
                    break;
                case Kind.Bolt:
                    g.Poly(true, 13, 3, 5, 13, 11, 13, 10, 21, 19, 10, 13, 10);
                    break;
                case Kind.Bars:
                    g.Line(5, 20, 5, 12); g.Line(12, 20, 12, 5); g.Line(19, 20, 19, 9);
                    break;
                case Kind.Grid:
                    g.Poly(true, 4, 4, 20, 4, 20, 20, 4, 20);
                    g.Line(9.3f, 4, 9.3f, 20); g.Line(14.7f, 4, 14.7f, 20); g.Line(4, 9.3f, 20, 9.3f); g.Line(4, 14.7f, 20, 14.7f);
                    break;
                case Kind.Eye:
                    g.P.BeginPath(); g.P.MoveTo(g.V(2.5f, 12)); g.P.QuadraticCurveTo(g.V(12, 4), g.V(21.5f, 12));
                    g.P.QuadraticCurveTo(g.V(12, 20), g.V(2.5f, 12)); g.P.ClosePath(); g.P.Stroke();
                    g.Circle(12, 12, 2.8f);
                    break;
                case Kind.Swap:
                    g.Line(4, 8, 17, 8); g.Poly(false, 13.5f, 4.5f, 17, 8, 13.5f, 11.5f);
                    g.Line(20, 16, 7, 16); g.Poly(false, 10.5f, 12.5f, 7, 16, 10.5f, 19.5f);
                    break;
                case Kind.Trophy:
                    g.P.BeginPath(); g.P.MoveTo(g.V(7, 9)); g.P.LineTo(g.V(7, 4)); g.P.LineTo(g.V(17, 4)); g.P.LineTo(g.V(17, 9));
                    g.P.Arc(g.V(12, 9), 5f * s, 0f, 180f); g.P.Stroke();
                    g.P.BeginPath(); g.P.MoveTo(g.V(7, 6)); g.P.LineTo(g.V(4, 6)); g.P.QuadraticCurveTo(g.V(4, 10), g.V(7, 10)); g.P.Stroke();
                    g.P.BeginPath(); g.P.MoveTo(g.V(17, 6)); g.P.LineTo(g.V(20, 6)); g.P.QuadraticCurveTo(g.V(20, 10), g.V(17, 10)); g.P.Stroke();
                    g.Line(12, 14, 12, 18); g.Line(8, 20, 16, 20);
                    break;
                case Kind.Diamond:
                    g.Poly(true, 12, 3.5f, 20.5f, 12, 12, 20.5f, 3.5f, 12);
                    g.Circle(12, 12, 1.6f);
                    break;
                case Kind.Calendar:
                    g.Poly(true, 4, 5.5f, 20, 5.5f, 20, 20, 4, 20);
                    g.Line(4, 10, 20, 10); g.Line(8.5f, 3.5f, 8.5f, 7); g.Line(15.5f, 3.5f, 15.5f, 7);
                    break;
                case Kind.List:
                    g.Line(9, 7, 20, 7); g.Line(9, 12, 20, 12); g.Line(9, 17, 20, 17);
                    g.P.lineWidth = 2.6f * s; g.Line(4.5f, 7, 5, 7); g.Line(4.5f, 12, 5, 12); g.Line(4.5f, 17, 5, 17);
                    break;
                case Kind.Ball:
                    g.Circle(12, 12, 8.5f);
                    g.P.BeginPath(); g.P.MoveTo(g.V(6.5f, 5.5f)); g.P.QuadraticCurveTo(g.V(10.5f, 12), g.V(6.5f, 18.5f)); g.P.Stroke();
                    g.P.BeginPath(); g.P.MoveTo(g.V(17.5f, 5.5f)); g.P.QuadraticCurveTo(g.V(13.5f, 12), g.V(17.5f, 18.5f)); g.P.Stroke();
                    break;
                case Kind.Pitch:
                    g.Circle(8, 15.5f, 4.5f);
                    g.P.BeginPath(); g.P.MoveTo(g.V(12, 9)); g.P.QuadraticCurveTo(g.V(15, 5), g.V(20.5f, 5)); g.P.Stroke();
                    g.Poly(false, 17, 3, 20.5f, 5, 18.5f, 8.5f);
                    break;
                case Kind.Move:
                    g.Line(12, 3.5f, 12, 20.5f); g.Line(3.5f, 12, 20.5f, 12);
                    g.Poly(false, 9.5f, 6, 12, 3.5f, 14.5f, 6); g.Poly(false, 9.5f, 18, 12, 20.5f, 14.5f, 18);
                    g.Poly(false, 6, 9.5f, 3.5f, 12, 6, 14.5f); g.Poly(false, 18, 9.5f, 20.5f, 12, 18, 14.5f);
                    break;
                case Kind.Target:
                    g.Circle(12, 12, 8.5f); g.Circle(12, 12, 4.5f); g.Circle(12, 12, 0.8f);
                    break;
                case Kind.Wave:
                    g.Poly(false, 3, 12, 7.5f, 12, 10, 6, 14, 18, 16.5f, 12, 21, 12);
                    break;
            }
        }

        /// <summary>24×24 の座標を部品の座標へ写して線を引く小道具。</summary>
        private readonly struct Glyph
        {
            public readonly Painter2D P;
            private readonly Vector2 _o;
            private readonly float _s;

            public Glyph(Painter2D p, Vector2 o, float s) { P = p; _o = o; _s = s; }

            public Vector2 V(float x, float y) => _o + new Vector2(x, y) * _s;

            public void Line(float x1, float y1, float x2, float y2)
            {
                P.BeginPath(); P.MoveTo(V(x1, y1)); P.LineTo(V(x2, y2)); P.Stroke();
            }

            public void Circle(float cx, float cy, float r)
            {
                P.BeginPath(); P.Arc(V(cx, cy), r * _s, 0f, 360f); P.ClosePath(); P.Stroke();
            }

            public void Poly(bool closed, params float[] xy)
            {
                P.BeginPath();
                P.MoveTo(V(xy[0], xy[1]));
                for (var i = 2; i + 1 < xy.Length; i += 2) P.LineTo(V(xy[i], xy[i + 1]));
                if (closed) P.ClosePath();
                P.Stroke();
            }
        }
    }
}
