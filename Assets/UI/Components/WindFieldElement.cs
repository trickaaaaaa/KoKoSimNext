using KokoSim.Engine.Match.Game;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 風の矢印を球場の小さな俯瞰図に重ねる部品（issue #1810・試合前画面の条件帯。2026-11-28 オーナー決定「案B」）。
    /// 図の向きは上＝本塁→中堅・右＝右翼側（試合の俯瞰図と同じ）。矢印は風が吹いていく向きで、
    /// 長さが段（無風＝短・弱い＝中・強い＝長）を表す。段の言葉は画面に出さない。
    /// 向き・段は engine の <see cref="WindDisplay"/> が単一ソース（呼び出し側が <c>MatchWindView</c> から渡す）。
    /// </summary>
    public sealed class WindFieldElement : VisualElement
    {
        private const float HomeMargin = 3f;       // 本塁と下端の間
        private const float ArrowStroke = 2.2f;
        private const float OutlineExtra = 2.4f;   // 矢印の縁取り（芝の上でも沈まない）

        private static readonly CustomStyleProperty<Color> GrassProp = new("--field-grass-day");
        private static readonly CustomStyleProperty<Color> ClayProp = new("--field-clay-day");
        private static readonly CustomStyleProperty<Color> ChalkProp = new("--field-chalk");
        private static readonly CustomStyleProperty<Color> FenceProp = new("--field-fence-day");
        private static readonly CustomStyleProperty<Color> InkProp = new("--ink");

        private Color _grass = Hex(0x4F7C3B);
        private Color _clay = Hex(0xA26E44);
        private Color _chalk = Hex(0xEFF4EA);
        private Color _fence = Hex(0x1F3A26);
        private Color _ink = Hex(0x131512);

        private float _degrees;
        private WindStrength _strength;

        public WindFieldElement()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("wfield");
            generateVisualContent += OnGenerate;
            RegisterCallback<CustomStyleResolvedEvent>(OnStyles);
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
        }

        public void SetWind(float arrowDegrees, WindStrength strength)
        {
            _degrees = arrowDegrees;
            _strength = strength;
            MarkDirtyRepaint();
        }

        /// <summary>段 → 矢印の長さ[px]（短・中・長）。</summary>
        public static float ArrowLength(WindStrength s) => s switch
        {
            WindStrength.Calm => 12f,
            WindStrength.Light => 22f,
            _ => 32f,
        };

        private void OnStyles(CustomStyleResolvedEvent e)
        {
            var cs = e.customStyle;
            if (cs.TryGetValue(GrassProp, out var g)) _grass = g;
            if (cs.TryGetValue(ClayProp, out var c)) _clay = c;
            if (cs.TryGetValue(ChalkProp, out var k)) _chalk = k;
            if (cs.TryGetValue(FenceProp, out var f)) _fence = f;
            if (cs.TryGetValue(InkProp, out var i)) _ink = i;
            MarkDirtyRepaint();
        }

        private void OnGenerate(MeshGenerationContext mgc)
        {
            var r = contentRect;
            if (r.width < 16f || r.height < 16f) return;
            var p = mgc.painter2D;

            // 扇（本塁中心・±45°）が箱に収まる半径。
            var radius = Mathf.Min(r.height - HomeMargin - 2f, r.width * 0.5f / Mathf.Sin(Mathf.PI / 4f) - 1f);
            var home = new Vector2(r.x + r.width * 0.5f, r.yMax - HomeMargin);
            var s45 = Mathf.Sin(Mathf.PI / 4f);
            var left = home + new Vector2(-s45, -s45) * radius;
            var right = home + new Vector2(s45, -s45) * radius;

            // 芝（フェア）
            p.fillColor = _grass;
            p.BeginPath();
            p.MoveTo(home);
            p.LineTo(left);
            p.Arc(home, radius, 225f, 315f);
            p.ClosePath();
            p.Fill();

            // 内野の土
            var d = radius * 0.27f;
            p.fillColor = _clay;
            p.BeginPath();
            p.MoveTo(home);
            p.LineTo(home + new Vector2(d, -d));
            p.LineTo(home + new Vector2(0f, -2f * d));
            p.LineTo(home + new Vector2(-d, -d));
            p.ClosePath();
            p.Fill();

            // ファウルラインとフェンス
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            p.strokeColor = _chalk;
            p.lineWidth = 1f;
            p.BeginPath();
            p.MoveTo(left); p.LineTo(home); p.LineTo(right);
            p.Stroke();
            p.strokeColor = _fence;
            p.lineWidth = 1.5f;
            p.BeginPath();
            p.Arc(home, radius, 225f, 315f);
            p.Stroke();

            // 風の矢印（扇の重心あたりを中心に、吹いていく向きへ）
            var a = _degrees * Mathf.Deg2Rad;
            var dir = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
            var center = home + new Vector2(0f, -radius * 0.55f);
            var len = ArrowLength(_strength);
            var tail = center - dir * (len * 0.5f);
            var tip = center + dir * (len * 0.5f);
            var head = 4.5f + len * 0.08f;
            var back = -dir;
            var h1 = tip + Rotate(back, 28f * Mathf.Deg2Rad) * head;
            var h2 = tip + Rotate(back, -28f * Mathf.Deg2Rad) * head;

            StrokeArrow(p, tail, tip, h1, h2, _ink, ArrowStroke + OutlineExtra);
            StrokeArrow(p, tail, tip, h1, h2, _chalk, ArrowStroke);
        }

        private static void StrokeArrow(Painter2D p, Vector2 tail, Vector2 tip, Vector2 h1, Vector2 h2, Color color, float width)
        {
            p.strokeColor = color;
            p.lineWidth = width;
            p.BeginPath();
            p.MoveTo(tail); p.LineTo(tip);
            p.Stroke();
            p.BeginPath();
            p.MoveTo(h1); p.LineTo(tip); p.LineTo(h2);
            p.Stroke();
        }

        private static Vector2 Rotate(Vector2 v, float rad)
        {
            var c = Mathf.Cos(rad);
            var s = Mathf.Sin(rad);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        private static Color Hex(int rgb) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
    }
}
