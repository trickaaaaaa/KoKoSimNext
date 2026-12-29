using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// お披露目の演出の色（FreshmanShowcase.uss の --fx-* が正・ここは読めないときの既定）。
    /// </summary>
    internal sealed class ShowcaseColors
    {
        private static readonly CustomStyleProperty<Color> NightProp = new CustomStyleProperty<Color>("--fx-night");
        private static readonly CustomStyleProperty<Color> NightHiProp = new CustomStyleProperty<Color>("--fx-night-hi");
        private static readonly CustomStyleProperty<Color> GoldProp = new CustomStyleProperty<Color>("--fx-gold");
        private static readonly CustomStyleProperty<Color> GoldHiProp = new CustomStyleProperty<Color>("--fx-gold-hi");
        private static readonly CustomStyleProperty<Color>[] HueProps =
        {
            new CustomStyleProperty<Color>("--fx-hue-1"), new CustomStyleProperty<Color>("--fx-hue-2"),
            new CustomStyleProperty<Color>("--fx-hue-3"), new CustomStyleProperty<Color>("--fx-hue-4"),
            new CustomStyleProperty<Color>("--fx-hue-5"), new CustomStyleProperty<Color>("--fx-hue-6"),
        };

        public Color Night = new Color32(0x14, 0x13, 0x1C, 0xFF);
        public Color NightHi = new Color32(0x4A, 0x47, 0x66, 0xFF);
        public Color Gold = new Color32(0xF3, 0xBE, 0x3A, 0xFF);
        public Color GoldHi = new Color32(0xFF, 0xF6, 0xCF, 0xFF);
        public readonly Color[] Hue =
        {
            new Color32(0xFF, 0x5B, 0x7F, 0xFF), new Color32(0xFF, 0xB6, 0x3D, 0xFF), new Color32(0xF8, 0xF0, 0x5A, 0xFF),
            new Color32(0x5B, 0xE0, 0x8A, 0xFF), new Color32(0x4D, 0xB8, 0xFF, 0xFF), new Color32(0xB5, 0x7B, 0xFF, 0xFF),
        };

        public void Read(ICustomStyle s)
        {
            if (s.TryGetValue(NightProp, out var n)) Night = n;
            if (s.TryGetValue(NightHiProp, out var nh)) NightHi = nh;
            if (s.TryGetValue(GoldProp, out var g)) Gold = g;
            if (s.TryGetValue(GoldHiProp, out var gh)) GoldHi = gh;
            for (var i = 0; i < HueProps.Length; i++) if (s.TryGetValue(HueProps[i], out var h)) Hue[i] = h;
        }

        /// <summary>色相の輪（0〜1で一周）。</summary>
        public Color Wheel(float t01)
        {
            var x = Mathf.Repeat(t01, 1f) * Hue.Length;
            var i = Mathf.FloorToInt(x) % Hue.Length;
            return Color.Lerp(Hue[i], Hue[(i + 1) % Hue.Length], x - Mathf.Floor(x));
        }
    }

    /// <summary>
    /// 放射状の光（お披露目の背景）。夜の地に白い光の筋、<see cref="Rainbow"/> のときは虹の地。
    /// 絵は1度だけ組み、回すのは style.rotate（毎コマ描き直さない）。大きさは置く側の USS が決める。
    /// </summary>
    public sealed class RaysElement : VisualElement
    {
        private const int Segments = 48;
        private const int Beams = 24;
        private readonly ShowcaseColors _c = new ShowcaseColors();
        private bool _rainbow;
        private float _deg;

        public RaysElement()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("fx-rays");
            generateVisualContent += Paint;
            RegisterCallback<CustomStyleResolvedEvent>(e => { _c.Read(e.customStyle); MarkDirtyRepaint(); });
        }

        public bool Rainbow
        {
            get => _rainbow;
            set { if (_rainbow == value) return; _rainbow = value; MarkDirtyRepaint(); }
        }

        /// <summary>時間ぶん回す（虹のときは速い）。</summary>
        public void Spin(float dt)
        {
            _deg = Mathf.Repeat(_deg + dt * (_rainbow ? 51f : 12f), 360f);
            style.rotate = new Rotate(new Angle(_deg, AngleUnit.Degree));
        }

        private void Paint(MeshGenerationContext mgc)
        {
            var r = Mathf.Min(contentRect.width, contentRect.height) * 0.5f;
            if (float.IsNaN(r) || r <= 0f) return;
            var center = contentRect.center;
            var mesh = mgc.Allocate((Segments + Beams) * 3, (Segments + Beams) * 3);
            ushort n = 0;
            for (var i = 0; i < Segments; i++)
            {
                float a = i / (float)Segments, b = (i + 1) / (float)Segments;
                if (_rainbow)
                    Wedge(mesh, ref n, center, r, a, b, Shade(_c.Wheel((a + b) * 0.5f), 0.30f), Shade(_c.Wheel(a), 0.62f), Shade(_c.Wheel(b), 0.62f));
                else Wedge(mesh, ref n, center, r, a, b, _c.NightHi, _c.Night, _c.Night);
            }
            var hi = new Color(1f, 1f, 1f, _rainbow ? 0.42f : 0.16f);
            var lo = new Color(1f, 1f, 1f, 0f);
            var width = _rainbow ? 0.25f : 0.33f;   // 筋の幅（1本ぶんの角度に対する割合）
            for (var i = 0; i < Beams; i++)
                Wedge(mesh, ref n, center, r, i / (float)Beams, (i + width) / Beams, hi, lo, lo);
        }

        /// <summary>夜の色を混ぜて沈める（上に載る白い字が読めるように）。</summary>
        private Color Shade(Color c, float night01) => Color.Lerp(c, _c.Night, night01);

        private static void Wedge(MeshWriteData mesh, ref ushort n, Vector2 o, float r, float a, float b,
            Color center, Color ca, Color cb)
        {
            Add(mesh, o, center);
            Add(mesh, o + Dir(a) * r, ca);
            Add(mesh, o + Dir(b) * r, cb);
            mesh.SetNextIndex(n++);
            mesh.SetNextIndex(n++);
            mesh.SetNextIndex(n++);
        }

        private static Vector2 Dir(float turn01)
        {
            var rad = turn01 * Mathf.PI * 2f;
            return new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
        }

        private static void Add(MeshWriteData mesh, Vector2 p, Color c)
            => mesh.SetNextVertex(new Vertex { position = new Vector3(p.x, p.y, Vertex.nearZ), tint = c });
    }

    /// <summary>
    /// 名札の地の光（金、<see cref="Rainbow"/> のときは虹）。器の2倍の幅に同じ模様を2回描き、横へ流す
    /// （流すのは style.translate＝毎コマ描き直さない）。器は overflow: hidden にしておく。
    /// </summary>
    public sealed class ShineBand : VisualElement
    {
        private readonly ShowcaseColors _c = new ShowcaseColors();
        private bool _rainbow;

        public ShineBand()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("fx-shine");
            generateVisualContent += Paint;
            RegisterCallback<CustomStyleResolvedEvent>(e => { _c.Read(e.customStyle); MarkDirtyRepaint(); });
        }

        public bool Rainbow
        {
            get => _rainbow;
            set { if (_rainbow == value) return; _rainbow = value; MarkDirtyRepaint(); }
        }

        /// <summary>模様の位置（0〜1で一周）。</summary>
        public void Flow(float phase01)
            => style.translate = new Translate(Length.Percent(-50f * (1f - Mathf.Repeat(phase01, 1f))), 0f);

        private void Paint(MeshGenerationContext mgc)
        {
            float w = contentRect.width, h = contentRect.height;
            if (float.IsNaN(w) || w <= 0f || h <= 0f) return;
            const int steps = 24;   // 模様1つぶんの分割
            var mesh = mgc.Allocate((steps * 2 + 1) * 2, steps * 2 * 6);
            for (var i = 0; i <= steps * 2; i++)
            {
                var x = w * i / (steps * 2f);
                var c = At((i % steps) / (float)steps);
                mesh.SetNextVertex(new Vertex { position = new Vector3(x, 0f, Vertex.nearZ), tint = c });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x, h, Vertex.nearZ), tint = c });
            }
            for (var i = 0; i < steps * 2; i++)
            {
                var k = i * 2;
                mesh.SetNextIndex((ushort)k); mesh.SetNextIndex((ushort)(k + 2)); mesh.SetNextIndex((ushort)(k + 3));
                mesh.SetNextIndex((ushort)k); mesh.SetNextIndex((ushort)(k + 3)); mesh.SetNextIndex((ushort)(k + 1));
            }
        }

        private Color At(float t)
        {
            // 虹は白を混ぜて淡くする（上の黒い字が読めるように）。金は細い照り返しが1本走る。
            if (_rainbow) return Color.Lerp(_c.Wheel(t), Color.white, 0.42f);
            return Color.Lerp(_c.GoldHi, _c.Gold, Mathf.Clamp01(Mathf.Abs(t - 0.5f) / 0.14f));
        }
    }

    /// <summary>四つ角の星（お披露目で飛び散る光）。色は tint で渡す。</summary>
    public sealed class SparkElement : VisualElement
    {
        private Color _color = Color.white;

        public SparkElement()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("fx-spark");
            generateVisualContent += Paint;
        }

        public Color Tint { set { _color = value; MarkDirtyRepaint(); } }

        private void Paint(MeshGenerationContext mgc)
        {
            float w = contentRect.width, h = contentRect.height;
            if (float.IsNaN(w) || w <= 0f) return;
            var p = mgc.painter2D;
            p.fillColor = _color;
            p.BeginPath();
            for (var i = 0; i < 8; i++)
            {
                var a = i * Mathf.PI / 4f;
                var r = i % 2 == 0 ? 0.5f : 0.14f;
                var q = new Vector2(w * (0.5f + Mathf.Cos(a) * r), h * (0.5f + Mathf.Sin(a) * r));
                if (i == 0) p.MoveTo(q); else p.LineTo(q);
            }
            p.ClosePath();
            p.Fill();
        }
    }
}
