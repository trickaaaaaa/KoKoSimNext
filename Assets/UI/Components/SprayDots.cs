using System.Collections.Generic;
using KokoSim.Unity.Member;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>打球の点1つの種類（塗り分け）。</summary>
    public enum SprayDotStyle { Out, Single, ExtraBase, HomeRun }

    /// <summary>
    /// 打球方向の点の図（部品辞書・設計書24 §14・issue #1969）。土台は <see cref="BaseballFieldElement"/>
    /// （球場座標→画面の変換を共有）。その上に打球の着地点を小さな丸で打つ。
    /// 本塁打は臙脂・長打は青・単打は墨・アウトは白抜き。色は USS の <c>.spdots</c> のカスタムプロパティ。
    /// 座標は球場座標[m]（X=+一塁側・Y=センター方向＝エンジンの LandingX／LandingZ）。
    /// 本塁打の着地点はフェンスの外なので、フェンスのすぐ外に寄せて図の中に収める。
    /// </summary>
    public sealed class SprayDotsView : VisualElement
    {
        private const float Radius = 3.5f;
        private const float OutsideFenceM = 6f;

        private static readonly CustomStyleProperty<Color> HrProp = new("--dot-hr");
        private static readonly CustomStyleProperty<Color> XbhProp = new("--dot-xbh");
        private static readonly CustomStyleProperty<Color> SingleProp = new("--dot-single");
        private static readonly CustomStyleProperty<Color> OutFillProp = new("--dot-out-fill");
        private static readonly CustomStyleProperty<Color> OutLineProp = new("--dot-out-line");

        private readonly BaseballFieldElement _field = new BaseballFieldElement();
        private readonly VisualElement _overlay;
        private readonly List<(Vector2 Pos, SprayDotStyle Style)> _dots = new List<(Vector2, SprayDotStyle)>();
        private Color _hr = new Color(0.54f, 0.12f, 0.10f), _xbh = new Color(0.23f, 0.37f, 0.62f), _single = new Color(0.18f, 0.17f, 0.15f);
        private Color _outFill = Color.white, _outLine = new Color(0.55f, 0.53f, 0.48f);

        public SprayDotsView()
        {
            AddToClassList("spdots");
            Add(_field);
            _overlay = new VisualElement { pickingMode = PickingMode.Ignore };
            _overlay.style.position = Position.Absolute;
            _overlay.style.left = 0; _overlay.style.top = 0; _overlay.style.right = 0; _overlay.style.bottom = 0;
            _overlay.generateVisualContent += OnPaint;
            Add(_overlay);
            RegisterCallback<CustomStyleResolvedEvent>(OnStyles);
            RegisterCallback<GeometryChangedEvent>(_ => _overlay.MarkDirtyRepaint());
        }

        /// <summary>点を置き直す（球場座標[m]）。</summary>
        public void SetDots(IEnumerable<(float X, float Y, SprayDotStyle Style)> dots)
        {
            _dots.Clear();
            foreach (var (x, y, s) in dots) _dots.Add((new Vector2(x, y), s));
            // 塗りの点をアウトの白抜きより上に描く（多いアウトに埋もれないように）。
            _dots.Sort((a, b) => Order(a.Style).CompareTo(Order(b.Style)));
            _overlay.MarkDirtyRepaint();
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
            _overlay.MarkDirtyRepaint();
        }

        private void OnPaint(MeshGenerationContext ctx)
        {
            var rect = _overlay.contentRect;
            if (rect.width < 4f || rect.height < 4f) return;
            var p = ctx.painter2D;
            foreach (var (pos, style) in _dots)
            {
                var m = pos;
                if (style == SprayDotStyle.HomeRun)
                {
                    // フェンスの外へ飛んだ球は、方向を保ったままフェンスのすぐ外に寄せる。
                    var th = Mathf.Atan2(m.x, Mathf.Max(0.01f, m.y));
                    var r = _field.FenceRadius(th) + OutsideFenceM;
                    m = new Vector2(r * Mathf.Sin(th), r * Mathf.Cos(th));
                }
                var c = _field.FieldToLocal(m);
                p.BeginPath();
                p.Arc(c, Radius, 0f, 360f);
                p.ClosePath();
                if (style == SprayDotStyle.Out)
                {
                    p.fillColor = _outFill;
                    p.Fill();
                    p.strokeColor = _outLine;
                    p.lineWidth = 1.5f;
                    p.Stroke();
                }
                else
                {
                    p.fillColor = style == SprayDotStyle.HomeRun ? _hr : style == SprayDotStyle.ExtraBase ? _xbh : _single;
                    p.Fill();
                }
            }
        }
    }
}
