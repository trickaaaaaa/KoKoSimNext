using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 縦書きの記事。UI Toolkit は縦書きを持たないので、1字ずつ置く場所を決めて描く。右の列から左へ、文の順に入る。
    /// 枠に入りきらないときは後ろの文から落とす（文の途中で切らない）。書体・大きさ・色は USS の指定に従う。
    /// </summary>
    public sealed class VerticalArticle : VisualElement
    {
        /// <summary>縦書きで向きの変わる字（右へ90度回す）。</summary>
        private const string Turned = "ー―（）「」『』〜…";
        private const string Punctuation = "、。";
        private const string SmallKana = "ぁぃぅぇぉっゃゅょゎァィゥェォッャュョヮ";
        /// <summary>列の頭に置けない字・列の終わりに置けない字。</summary>
        private const string NotAtTop = "、。）」』ー―" + SmallKana, NotAtBottom = "（「『";
        /// <summary>字の大きさに対する、列の間隔。</summary>
        private const float ColumnPitch = 1.5f;

        /// <summary>1字の置き場所（枠の左上から、字の升の左上まで）。</summary>
        public readonly struct Glyph
        {
            public readonly char C;
            public readonly Vector2 At;
            public Glyph(char c, Vector2 at) { C = c; At = at; }
        }

        private IReadOnlyList<string> _sentences = System.Array.Empty<string>();
        private readonly List<Glyph> _glyphs = new List<Glyph>();
        private readonly List<Label> _turned = new List<Label>();

        public VerticalArticle()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => Rebuild());
            RegisterCallback<CustomStyleResolvedEvent>(_ => Rebuild());
        }

        public void SetText(IReadOnlyList<string> sentences)
        {
            _sentences = sentences ?? System.Array.Empty<string>();
            Rebuild();
        }

        /// <summary>
        /// 枠（<paramref name="box"/>）へ、入るだけの文を置く。置いた字の列と、使った文の数を返す。
        /// </summary>
        public static List<Glyph> Arrange(IReadOnlyList<string> sentences, Vector2 box, float size, out int used)
        {
            var best = new List<Glyph>();
            used = 0;
            int rows = Mathf.FloorToInt(box.y / size), columns = Mathf.FloorToInt((box.x - size) / (size * ColumnPitch)) + 1;
            if (rows < 2 || columns < 1) return best;
            for (int n = sentences.Count; n > 0; n--)
            {
                var text = "　" + string.Concat(Take(sentences, n));
                if (TryArrange(text, rows, columns, box.x, size, out best)) { used = n; return best; }
            }
            best.Clear();
            return best;
        }

        private static IEnumerable<string> Take(IReadOnlyList<string> s, int n)
        {
            for (int i = 0; i < n; i++) yield return s[i];
        }

        private static bool TryArrange(string text, int rows, int columns, float width, float size, out List<Glyph> glyphs)
        {
            glyphs = new List<Glyph>(text.Length);
            int col = 0, row = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (row >= rows)
                {
                    // 句読点は、列の頭へ送らず下へはみ出させる
                    if (Punctuation.IndexOf(c) >= 0 && row == rows)
                    {
                        glyphs.Add(new Glyph(c, new Vector2(width - size - col * size * ColumnPitch, row * size)));
                        row++;
                        continue;
                    }
                    col++;
                    row = 0;
                    // 小さい字や閉じ括弧が列の頭に来るなら、前の1字ごと送る
                    if (NotAtTop.IndexOf(c) >= 0 && glyphs.Count > 0 && col < columns)
                    {
                        char before = glyphs[glyphs.Count - 1].C;
                        glyphs[glyphs.Count - 1] = new Glyph(before, new Vector2(width - size - col * size * ColumnPitch, 0f));
                        row = 1;
                    }
                }
                if (row == rows - 1 && NotAtBottom.IndexOf(c) >= 0) { col++; row = 0; }
                if (col >= columns) return false;
                glyphs.Add(new Glyph(c, new Vector2(width - size - col * size * ColumnPitch, row * size)));
                row++;
            }
            return true;
        }

        private void Rebuild()
        {
            foreach (var l in _turned) l.RemoveFromHierarchy();
            _turned.Clear();
            _glyphs.Clear();
            var box = contentRect.size;
            float size = resolvedStyle.fontSize;
            if (!(box.x > 0f) || !(box.y > 0f) || !(size > 0f)) return;
            foreach (var g in Arrange(_sentences, box, size, out _))
            {
                if (g.C == '　') continue;
                if (Turned.IndexOf(g.C) < 0) { _glyphs.Add(g); continue; }
                var l = new Label(g.C.ToString()) { pickingMode = PickingMode.Ignore };
                l.AddToClassList("cp-turned");
                l.style.left = g.At.x + contentRect.x;
                l.style.top = g.At.y + contentRect.y;
                l.style.width = l.style.height = size;
                l.style.rotate = new Rotate(90f);
                _turned.Add(l);
                hierarchy.Add(l);
            }
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            var font = resolvedStyle.unityFontDefinition.fontAsset;
            float size = resolvedStyle.fontSize;
            foreach (var g in _glyphs)
            {
                var at = g.At + contentRect.position;
                if (Punctuation.IndexOf(g.C) >= 0) at += new Vector2(0.62f, -0.62f) * size;      // 句読点は升の右上
                else if (SmallKana.IndexOf(g.C) >= 0) at += new Vector2(0.10f, -0.10f) * size;   // 小さい字は右へ寄せる
                NewspaperGlyphs.Draw(ctx, font, g.C, at, size, resolvedStyle.color);
            }
        }
    }

    /// <summary>
    /// 新聞の大見出し。1字ずつ、外の縁 → 内の縁 → 文字の順に重ねて描く（縁は同じ字を円の上へずらして重ねる＝書体の縁の太さの限界に縛られない）。
    /// 縦組みでは、数字とアルファベットの続き（「11K」）を1つの升に横に並べる。
    /// </summary>
    public sealed class NewspaperHeadline : VisualElement
    {
        /// <summary>縁の1層。<see cref="Radius"/>＝字の外へはみ出す太さ[px]。</summary>
        public readonly struct Edge
        {
            public readonly Color Color;
            public readonly float Radius;
            public Edge(Color color, float radius) { Color = color; Radius = radius; }
        }

        private readonly struct Cell
        {
            public readonly char C;
            public readonly Vector2 Center;
            public readonly float Size;
            public Cell(char c, Vector2 center, float size) { C = c; Center = center; Size = size; }
        }

        private static readonly Dictionary<Font, FontAsset> Assets = new Dictionary<Font, FontAsset>();
        private readonly List<Cell> _cells = new List<Cell>();
        private Edge[] _edges = System.Array.Empty<Edge>();
        private Color _fill = Color.white;

        public NewspaperHeadline()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        /// <summary>縦の見出しを組む。<paramref name="size"/>＝1字の大きさ[px]。要素の幅と高さは字に合わせて決まる。</summary>
        public void SetVertical(string text, float size, Color fill, params Edge[] edges)
        {
            _fill = fill;
            _edges = edges ?? System.Array.Empty<Edge>();
            _cells.Clear();
            _row = null;
            float y = 0f;
            text = text ?? "";
            for (int i = 0; i < text.Length;)
            {
                if (text[i] == ' ' || text[i] == '　') { y += size * SpaceRatio; i++; continue; }
                int n = 1;
                if (IsLatin(text[i])) while (i + n < text.Length && n < 3 && IsLatin(text[i + n])) n++;
                float s = n switch { 1 => size, 2 => size * 0.80f, _ => size * 0.66f }, step = s * 0.62f;
                for (int k = 0; k < n; k++)
                    _cells.Add(new Cell(text[i + k], new Vector2(size * 0.5f + (k - (n - 1) * 0.5f) * step, y + size * 0.5f), s));
                y += size;
                i += n;
            }
            style.width = size;
            style.height = y;
            MarkDirtyRepaint();
        }

        private string _row;
        private float _rowSize, _rowWidth;
        private TextAnchor _rowAlign;

        /// <summary>
        /// 横の見出しを組む。要素の幅は <paramref name="width"/>。入りきらないときは字と縁を同じ割合で小さくする
        /// （字の幅は書体を読んでから決まるので、割り付けは描くときに行う）。
        /// </summary>
        public void SetHorizontal(string text, float size, float width, TextAnchor align, Color fill, params Edge[] edges)
        {
            _fill = fill;
            _edges = edges ?? System.Array.Empty<Edge>();
            (_row, _rowSize, _rowWidth, _rowAlign) = (text ?? "", size, width, align);
            style.width = width;
            style.height = size;
            MarkDirtyRepaint();
        }

        /// <summary>横の見出しの字の大きさと、左端の位置。<paramref name="natural"/>＝<paramref name="size"/> で組んだときの長さ。</summary>
        public static (float Size, float Left) FitRow(float natural, float size, float width, TextAnchor align)
        {
            float k = natural > width ? width / natural : 1f, free = width - natural * k;
            return (size * k, align == TextAnchor.MiddleRight ? free : align == TextAnchor.MiddleCenter ? free * 0.5f : 0f);
        }

        private void DrawRow(MeshGenerationContext ctx, FontAsset font)
        {
            float em = 0f;
            foreach (char c in _row) em += NewspaperGlyphs.AdvanceOf(font, c);
            var (size, left) = FitRow(em * _rowSize, _rowSize, _rowWidth, _rowAlign);
            float k = size / _rowSize, top = (_rowSize - size) * 0.5f;
            foreach (var e in _edges)
            {
                float r = e.Radius * k;
                int n = Mathf.Clamp(Mathf.CeilToInt(r * 3.2f), 16, 64);
                for (int i = 0; i < n; i++)
                {
                    float a = i * Mathf.PI * 2f / n;
                    Row(new Vector2(left + Mathf.Cos(a) * r, top + Mathf.Sin(a) * r), e.Color);
                }
            }
            Row(new Vector2(left, top), _fill);

            void Row(Vector2 at, Color color)
            {
                foreach (char c in _row)
                {
                    if (c != ' ' && c != '　') NewspaperGlyphs.Draw(ctx, font, c, at, size, color);
                    at.x += NewspaperGlyphs.AdvanceOf(font, c) * size;
                }
            }
        }

        /// <summary>空白1つの高さ（字の大きさに対する割合）。</summary>
        private const float SpaceRatio = 0.5f;

        /// <summary>見出しの長さ（字の升の数。空白は半分・続いた英数字は1つ）。</summary>
        public static float LengthOf(string text)
        {
            float n = 0f;
            for (int i = 0; i < text.Length;)
            {
                if (text[i] == ' ' || text[i] == '　') { n += SpaceRatio; i++; continue; }
                int run = 1;
                if (IsLatin(text[i])) while (i + run < text.Length && run < 3 && IsLatin(text[i + run])) run++;
                n += 1f;
                i += run;
            }
            return n;
        }

        private static bool IsLatin(char c) => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z');

        private void Draw(MeshGenerationContext ctx)
        {
            var font = FontOf(this);
            if (font == null) return;
            if (_row != null) { DrawRow(ctx, font); return; }
            // 層ごとに全部の字を描く＝隣の字の縁が、手前の字の上に乗らない
            foreach (var e in _edges)
            {
                int n = Mathf.Clamp(Mathf.CeilToInt(e.Radius * 3.2f), 16, 64);   // 円の上の間隔＝約2px。粗いと縁がとげとげになる
                foreach (var c in _cells)
                    for (int k = 0; k < n; k++)
                    {
                        float a = k * Mathf.PI * 2f / n;
                        NewspaperGlyphs.DrawCentered(ctx, font, c.C, c.Center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * e.Radius, c.Size, e.Color);
                    }
            }
            foreach (var c in _cells) NewspaperGlyphs.DrawCentered(ctx, font, c.C, c.Center, c.Size, _fill);
        }

        /// <summary>USS で指定した書体（TTF）から、使う字だけを焼く書体を作る。見出しの字は40字ほどなので、全部の字を持つ書体は作らない。</summary>
        private static FontAsset FontOf(VisualElement e)
        {
            var def = e.resolvedStyle.unityFontDefinition;
            if (def.fontAsset != null) return def.fontAsset;
            var font = def.font != null ? def.font : e.resolvedStyle.unityFont;
            if (font == null) return null;
            if (Assets.TryGetValue(font, out var asset) && asset != null) return asset;
            asset = FontAsset.CreateFontAsset(font, 128, 10, GlyphRenderMode.SDFAA, 2048, 2048, AtlasPopulationMode.Dynamic, false);
            Assets[font] = asset;
            return asset;
        }
    }

    /// <summary>1字を、升に合わせて描く。</summary>
    internal static class NewspaperGlyphs
    {
        /// <summary>和文の升の上端から基準線まで（字の大きさに対する割合）。</summary>
        private const float EmAscent = 0.88f;

        /// <summary>
        /// DrawText に渡す色。リニア色空間では、渡した色がそのまま明るさとして扱われて暗く出る（USS の色と合わない）ので、先に戻しておく。
        /// </summary>
        private static Color Ink(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.gamma : c;

        /// <summary>
        /// DrawText に渡す字の大きさ。位置は UI の座標のままでよいのに、大きさだけは画面の拡大率を掛けた値で受け取る
        /// （掛けないと、1600×900 以外の画面で字が重なる・間が空く。撮影レシピ champion-papers-720／-1080 で見る）。
        /// </summary>
        private static float Pixels(MeshGenerationContext ctx, float size) => size * ctx.visualElement.scaledPixelsPerPoint;

        /// <summary><paramref name="at"/>＝升の左上。</summary>
        public static void Draw(MeshGenerationContext ctx, FontAsset font, char c, Vector2 at, float size, Color color)
        {
            if (font == null) return;
            float scale = size / font.faceInfo.pointSize;
            ctx.DrawText(c.ToString(), new Vector2(at.x, at.y + EmAscent * size - font.faceInfo.ascentLine * scale), Pixels(ctx, size), Ink(color), font);
        }

        /// <summary>1字の横の送り（字の大きさに対する割合）。</summary>
        public static float AdvanceOf(FontAsset font, char c)
        {
            if (c == '　') return 1f;
            if (!font.characterLookupTable.TryGetValue(c, out var ch))
            {
                font.TryAddCharacters(c.ToString());
                if (!font.characterLookupTable.TryGetValue(c, out ch)) return 0f;
            }
            return ch.glyph.metrics.horizontalAdvance / font.faceInfo.pointSize;
        }

        /// <summary>字の絵の中心を <paramref name="center"/> に合わせる。</summary>
        public static void DrawCentered(MeshGenerationContext ctx, FontAsset font, char c, Vector2 center, float size, Color color)
        {
            if (!font.characterLookupTable.TryGetValue(c, out var ch))
            {
                font.TryAddCharacters(c.ToString());
                if (!font.characterLookupTable.TryGetValue(c, out ch)) return;
            }
            var m = ch.glyph.metrics;
            float scale = size / font.faceInfo.pointSize;
            var at = new Vector2(center.x - (m.horizontalBearingX + m.width * 0.5f) * scale,
                center.y + (m.horizontalBearingY - m.height * 0.5f) * scale - font.faceInfo.ascentLine * scale);
            ctx.DrawText(c.ToString(), at, Pixels(ctx, size), Ink(color), font);
        }
    }
}
