using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 号外の写真と地の色の面。UI Toolkit の背景では作れない形だけを受け持つ: 左右の辺を斜めに切った写真・端へ薄れる写真・色の移り変わる地。
    /// 格子の点ごとに色を決めて塗る。写真は形を切っても歪まない（絵の位置は面の左上からの距離で決まる）。
    /// </summary>
    public sealed class PaperShape : VisualElement
    {
        private Texture _texture;
        private int _columns = 1, _rows = 1;
        private Func<float, float, Color> _tint;
        private Vector2 _leftCut, _rightCut;

        public PaperShape()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("cpp-shape");
            generateVisualContent += Draw;
        }

        /// <summary>左右の辺を斜めに切った写真。<paramref name="leftCut"/>／<paramref name="rightCut"/>＝その辺から内側へ切る幅[px]（x＝上端・y＝下端）。</summary>
        public void SetPhoto(Texture photo, Vector2 leftCut, Vector2 rightCut)
        {
            (_texture, _leftCut, _rightCut, _columns, _rows, _tint) = (photo, leftCut, rightCut, 1, 1, null);
            MarkDirtyRepaint();
        }

        /// <summary>1色の面。左右の辺を斜めに切れる（切り方は <see cref="SetPhoto"/> と同じ）。</summary>
        public void SetColor(Color color, Vector2 leftCut, Vector2 rightCut)
        {
            SetPhoto(null, leftCut, rightCut);
            _tint = (x, y) => color;
        }

        /// <summary>場所ごとに色を変える面。<paramref name="tint"/> は左上を原点とする割合（横, 縦）から色を返す。写真を渡すと、その色を掛ける。</summary>
        public void SetShade(Texture photo, int columns, int rows, Func<float, float, Color> tint)
        {
            (_texture, _leftCut, _rightCut, _columns, _rows, _tint) = (photo, Vector2.zero, Vector2.zero, columns, rows, tint);
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float w = contentRect.width, h = contentRect.height;
            if (!(w > 0f) || !(h > 0f) || (_texture == null && _tint == null)) return;
            var mesh = ctx.Allocate((_columns + 1) * (_rows + 1), _columns * _rows * 6, _texture);
            var region = mesh.uvRegion;
            for (int r = 0; r <= _rows; r++)
            {
                float v = r / (float)_rows, left = Mathf.Lerp(_leftCut.x, _leftCut.y, v), right = w - Mathf.Lerp(_rightCut.x, _rightCut.y, v);
                for (int c = 0; c <= _columns; c++)
                {
                    float x = Mathf.Lerp(left, right, c / (float)_columns);
                    mesh.SetNextVertex(new Vertex
                    {
                        position = new Vector3(x, v * h, Vertex.nearZ),
                        tint = _tint != null ? _tint(x / w, v) : Color.white,
                        uv = new Vector2(region.x + x / w * region.width, region.y + (1f - v) * region.height),
                    });
                }
            }
            for (int r = 0; r < _rows; r++)
                for (int c = 0; c < _columns; c++)
                {
                    int a = r * (_columns + 1) + c, b = a + _columns + 1;
                    foreach (int i in new[] { a, a + 1, b + 1, a, b + 1, b }) mesh.SetNextIndex((ushort)i);
                }
        }
    }

    /// <summary>
    /// 大逆転の紙面のグラフ。回が終わるごとの得点を2本の段で描き、点差を塗る（負けている間は青、勝ち越してからは赤）。
    /// </summary>
    public sealed class ComebackChart : VisualElement
    {
        private const float Left = 40f, Right = 50f, Bottom = 46f, Top = 92f, MaxStep = 52f;
        private static readonly Color Own = new Color32(208, 16, 27, 255), Opponent = new Color32(91, 107, 128, 255),
            Behind = new Color32(157, 183, 219, 255), Ahead = new Color32(244, 166, 160, 255);

        private IReadOnlyList<int> _own = Array.Empty<int>(), _opponent = Array.Empty<int>();
        private float _width = 930f, _height = 470f, _step;

        public ComebackChart()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Set(IReadOnlyList<int> own, IReadOnlyList<int> opponent, int worstInning, int goAheadInning, string ownName, string opponentName)
        {
            (_own, _opponent) = (own, opponent);
            int max = 1;
            for (int i = 0; i < own.Count; i++) max = Mathf.Max(max, own[i], opponent[i]);
            _step = Mathf.Min(MaxStep, (_height - Bottom - Top) / max);
            style.width = _width;
            style.height = _height;
            Clear();
            Legend(ownName, 26f, "cpp-chart__own");
            Legend(opponentName, 26f + 40f + ownName.Length * 26f, "cpp-chart__opp");
            for (int i = 0; i < own.Count; i++) Text((i + 1) + "回", "cpp-chart__inning", X(i + 0.5f) - 40f, _height - 36f, 80f);
            int w = worstInning - 1, g = goAheadInning - 1;
            Text(own[w] + "対" + opponent[w], "cpp-chart__worst", X(w + 0.5f) + 12f, Y(opponent[w]) - 42f, 120f);
            Text("逆転", "cpp-chart__turn", X(g + 0.5f) - 14f - 90f, Mathf.Min(Y(own[g]) - 14f, Y(opponent[g]) - 92f), 90f);
            MarkDirtyRepaint();
        }

        private float X(float inning) => Left + inning * (_width - Left - Right) / Mathf.Max(1, _own.Count);
        private float Y(int runs) => _height - Bottom - runs * _step;

        private void Legend(string name, float x, string kind)
        {
            var mark = new VisualElement();
            mark.AddToClassList("cpp-chart__mark");
            mark.AddToClassList(kind);
            mark.style.left = x;
            Add(mark);
            Text(name, "cpp-chart__name", x + 32f, 8f, name.Length * 26f + 8f);
        }

        private void Text(string text, string kind, float x, float y, float width)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("cpp-chart__t");
            l.AddToClassList("f-body-bd");
            l.AddToClassList(kind);
            l.style.left = x;
            l.style.top = y;
            l.style.width = width;
            Add(l);
        }

        private void Draw(MeshGenerationContext ctx)
        {
            int n = _own.Count;
            if (n == 0) return;
            var p = ctx.painter2D;
            for (int i = 0; i < n; i++)
            {
                if (_own[i] == _opponent[i]) continue;
                float x0 = X(i + 0.5f), x1 = i + 1 < n ? X(i + 1.5f) + 0.75f : X(n), y0 = Y(Mathf.Max(_own[i], _opponent[i])), y1 = Y(Mathf.Min(_own[i], _opponent[i]));
                p.fillColor = _own[i] < _opponent[i] ? Behind : Ahead;
                p.BeginPath();
                p.MoveTo(new Vector2(x0, y0)); p.LineTo(new Vector2(x1, y0)); p.LineTo(new Vector2(x1, y1)); p.LineTo(new Vector2(x0, y1));
                p.ClosePath();
                p.Fill();
            }
            Line(p, _opponent, Opponent, 8f);
            Line(p, _own, Own, 13f);
        }

        private void Line(Painter2D p, IReadOnlyList<int> runs, Color color, float width)
        {
            p.strokeColor = color;
            p.lineWidth = width;
            p.lineJoin = LineJoin.Miter;
            p.BeginPath();
            p.MoveTo(new Vector2(X(0f), Y(0)));
            int now = 0;
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i] == now) continue;
                p.LineTo(new Vector2(X(i + 0.5f), Y(now)));
                p.LineTo(new Vector2(X(i + 0.5f), Y(runs[i])));
                now = runs[i];
            }
            p.LineTo(new Vector2(X(runs.Count), Y(now)));
            p.Stroke();
        }
    }
}
