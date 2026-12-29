using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 並べ替えられる列の見出しに付ける上下の矢印。いま向いている側だけ墨、もう一方は淡い色
    /// （フォントに字形が無くても出るよう自分で描く）。選手分析の［一覧］と選手一覧の名簿が使う。
    /// </summary>
    public sealed class SortArrow : VisualElement
    {
        private static readonly Color Active = new Color32(0x1d, 0x1b, 0x18, 255);
        private static readonly Color Idle = new Color32(0xcf, 0xc8, 0xbb, 255);
        private bool _active;
        private bool _descending;

        public SortArrow()
        {
            AddToClassList("sort-arrow");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += OnGenerate;
        }

        public void Set(bool active, bool descending)
        {
            if (_active == active && _descending == descending) return;
            _active = active;
            _descending = descending;
            MarkDirtyRepaint();
        }

        private void OnGenerate(MeshGenerationContext mgc)
        {
            var r = contentRect;
            if (r.width <= 0f || r.height <= 0f) return;
            var p = mgc.painter2D;
            var half = r.width * 0.5f;
            var th = (r.height - 2f) * 0.5f;
            var cx = r.x + half;
            Triangle(p, cx, r.y, half, th, true, _active && !_descending ? Active : Idle);
            Triangle(p, cx, r.y + th + 2f, half, th, false, _active && _descending ? Active : Idle);
        }

        private static void Triangle(Painter2D p, float cx, float top, float half, float h, bool up, Color color)
        {
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(new Vector2(up ? cx : cx - half, top));
            p.LineTo(new Vector2(cx + half, up ? top + h : top));
            p.LineTo(new Vector2(up ? cx - half : cx, top + h));
            p.ClosePath();
            p.Fill();
        }
    }
}
