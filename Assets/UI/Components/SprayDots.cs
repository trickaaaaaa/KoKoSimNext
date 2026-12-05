using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>打球の点1つの種類（塗り分け）。</summary>
    public enum SprayDotStyle { Out, Single, ExtraBase, HomeRun }

    /// <summary>
    /// 打球方向の点の図（部品辞書・設計書24 §14・issue #1969。2026-12-02 のリデザインで球場を自前で描く形に）。
    /// 170×170 の座標で、本塁 (85,160) を要に半径150の扇形（左右45°）＝外野の芝、内野の土と芝、ファウルライン、塁を描き、
    /// その上に打球の着地点を丸で打つ。本塁打は臙脂・長打は青・単打は墨・アウトは紙色に墨の縁。色は USS の <c>.spdots</c> のカスタムプロパティ。
    /// 内野の芝と塁は本塁と塁間（27.43m）から導く＝ベース上に落ちた打球の点が塁の絵に重なる。
    /// 座標は球場座標[m]（X=+一塁側・Y=センター方向＝エンジンの LandingX／LandingZ）。1m＝<see cref="PxPerM"/>（塁間27.4m＝内野のひし形の辺）。
    /// 扇形の外へ出る打球（本塁打など）は、方向を保ったまま扇形の内側の縁に寄せる。
    /// </summary>
    public sealed class SprayDotsView : VisualElement
    {
        private const float Size = 170f;
        private static readonly Vector2 Home = new Vector2(85f, 160f);
        private const float FanRadius = 150f;
        private const float PxPerM = 1.24f;
        private const float BaseLineM = 27.43f;
        private static readonly float BaseSidePx = BaseLineM * 0.70710678f * PxPerM;
        private static readonly Vector2 FirstBase = new Vector2(Home.x + BaseSidePx, Home.y - BaseSidePx);
        private static readonly Vector2 SecondBase = new Vector2(Home.x, Home.y - BaseSidePx * 2f);
        private static readonly Vector2 ThirdBase = new Vector2(Home.x - BaseSidePx, Home.y - BaseSidePx);
        private const float DotRadius = 3.6f;

        private static readonly CustomStyleProperty<Color> HrProp = new("--dot-hr");
        private static readonly CustomStyleProperty<Color> XbhProp = new("--dot-xbh");
        private static readonly CustomStyleProperty<Color> SingleProp = new("--dot-single");
        private static readonly CustomStyleProperty<Color> OutFillProp = new("--dot-out-fill");
        private static readonly CustomStyleProperty<Color> OutLineProp = new("--dot-out-line");
        private static readonly CustomStyleProperty<Color> GrassProp = new("--field-grass");
        private static readonly CustomStyleProperty<Color> DirtProp = new("--field-dirt");
        private static readonly CustomStyleProperty<Color> LineProp = new("--field-line");
        private static readonly CustomStyleProperty<Color> BaseProp = new("--field-base");

        private readonly List<(Vector2 Pos, SprayDotStyle Style)> _dots = new List<(Vector2, SprayDotStyle)>();
        private Color _hr = new Color32(0xc0, 0x45, 0x3a, 0xff), _xbh = new Color32(0x3a, 0x5e, 0x9e, 0xff), _single = new Color32(0x1d, 0x1b, 0x18, 0xff);
        private Color _outFill = new Color32(0xfb, 0xfa, 0xf6, 0xff), _outLine = new Color32(0x1d, 0x1b, 0x18, 0xff);
        private Color _grass = new Color32(0x4b, 0x7a, 0x44, 0xff), _dirt = new Color32(0xb4, 0x8a, 0x60, 0xff);
        private Color _line = new Color32(0xf3, 0xef, 0xe6, 0xcc), _base = new Color32(0xf6, 0xf3, 0xec, 0xff);

        public SprayDotsView()
        {
            AddToClassList("spdots");
            generateVisualContent += OnPaint;
            RegisterCallback<CustomStyleResolvedEvent>(OnStyles);
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
        }

        /// <summary>点を置き直す（球場座標[m]）。</summary>
        public void SetDots(IEnumerable<(float X, float Y, SprayDotStyle Style)> dots)
        {
            _dots.Clear();
            foreach (var (x, y, s) in dots) _dots.Add((new Vector2(x, y), s));
            // 塗りの点をアウトより上に描く（多いアウトに埋もれないように）。
            _dots.Sort((a, b) => Order(a.Style).CompareTo(Order(b.Style)));
            MarkDirtyRepaint();
        }

        private static int Order(SprayDotStyle s) => s == SprayDotStyle.Out ? 0 : s == SprayDotStyle.Single ? 1 : s == SprayDotStyle.ExtraBase ? 2 : 3;

        private void OnStyles(CustomStyleResolvedEvent e)
        {
            var cs = e.customStyle;
            if (cs.TryGetValue(HrProp, out var hr)) _hr = hr;
            if (cs.TryGetValue(XbhProp, out var x)) _xbh = x;
            if (cs.TryGetValue(SingleProp, out var s)) _single = s;
            if (cs.TryGetValue(OutFillProp, out var of)) _outFill = of;
            if (cs.TryGetValue(OutLineProp, out var ol)) _outLine = ol;
            if (cs.TryGetValue(GrassProp, out var g)) _grass = g;
            if (cs.TryGetValue(DirtProp, out var d)) _dirt = d;
            if (cs.TryGetValue(LineProp, out var l)) _line = l;
            if (cs.TryGetValue(BaseProp, out var b)) _base = b;
            MarkDirtyRepaint();
        }

        private void OnPaint(MeshGenerationContext ctx)
        {
            var rect = contentRect;
            if (rect.width < 4f || rect.height < 4f) return;
            var k = Mathf.Min(rect.width, rect.height) / Size;
            var off = new Vector2((rect.width - Size * k) * 0.5f, (rect.height - Size * k) * 0.5f);
            Vector2 V(float x, float y) => off + new Vector2(x, y) * k;
            var p = ctx.painter2D;

            // 外野の芝（本塁を要にした扇形・左右45°）
            p.fillColor = _grass;
            p.BeginPath();
            p.MoveTo(V(Home.x, Home.y));
            p.Arc(V(Home.x, Home.y), FanRadius * k, 225f, 315f);
            p.ClosePath();
            p.Fill();

            // 内野の土
            p.fillColor = _dirt;
            p.BeginPath();
            p.MoveTo(V(85, 160)); p.LineTo(V(45, 120)); p.QuadraticCurveTo(V(85, 78), V(125, 120)); p.ClosePath();
            p.Fill();

            // 内野の芝
            p.fillColor = _grass;
            p.BeginPath();
            p.MoveTo(V(Home.x, Home.y)); p.LineTo(V(ThirdBase.x, ThirdBase.y)); p.LineTo(V(SecondBase.x, SecondBase.y)); p.LineTo(V(FirstBase.x, FirstBase.y)); p.ClosePath();
            p.Fill();

            // ファウルライン
            var edge = FanRadius * 0.7071f;
            p.strokeColor = _line;
            p.lineWidth = 1.4f * k;
            p.BeginPath(); p.MoveTo(V(Home.x, Home.y)); p.LineTo(V(Home.x - edge, Home.y - edge)); p.Stroke();
            p.BeginPath(); p.MoveTo(V(Home.x, Home.y)); p.LineTo(V(Home.x + edge, Home.y - edge)); p.Stroke();

            // 塁（小さなひし形）と本塁（五角形）
            p.fillColor = _base;
            foreach (var b in new[] { FirstBase, SecondBase, ThirdBase })
            {
                p.BeginPath();
                p.MoveTo(V(b.x, b.y - 3)); p.LineTo(V(b.x + 3, b.y)); p.LineTo(V(b.x, b.y + 3)); p.LineTo(V(b.x - 3, b.y)); p.ClosePath();
                p.Fill();
            }
            p.BeginPath();
            p.MoveTo(V(82, 157)); p.LineTo(V(88, 157)); p.LineTo(V(88, 160)); p.LineTo(V(85, 163)); p.LineTo(V(82, 160)); p.ClosePath();
            p.Fill();

            // 打球の点
            foreach (var (pos, style) in _dots)
            {
                var px = new Vector2(pos.x, -pos.y) * PxPerM;
                var max = FanRadius - DotRadius - 2f;
                if (px.magnitude > max) px = px.normalized * max;
                var c = V(Home.x + px.x, Home.y + px.y);
                p.BeginPath();
                p.Arc(c, DotRadius * k, 0f, 360f);
                p.ClosePath();
                if (style == SprayDotStyle.Out)
                {
                    p.fillColor = _outFill;
                    p.Fill();
                    p.strokeColor = _outLine;
                    p.lineWidth = 1.2f * k;
                    p.Stroke();
                }
                else
                {
                    p.fillColor = style == SprayDotStyle.HomeRun ? _hr : style == SprayDotStyle.ExtraBase ? _xbh : _single;
                    p.Fill();
                    p.strokeColor = _outFill;
                    p.lineWidth = 1.2f * k;
                    p.Stroke();
                }
            }
        }
    }
}
