using System.Collections.Generic;
using System.Globalization;
using System.IO;
using KokoSim.Unity.Match;
using UnityEngine;

namespace KokoSim.UnityEditorTools
{
    /// <summary>
    /// 観客を座席に撒いて <see cref="DuelStadiumMesh"/> の部位（<c>crowd_0..2</c>）として焼く（issue #705）。
    ///
    /// <para>座れる場所は <c>tools/stadium-gen.py</c> が書く <c>data/stadiums/&lt;name&gt;.seats.tsv</c>
    /// （座席の列の一覧）から取る＝スタンドの寸法をここで持ち直さない。ここが決めるのは
    /// 人の形・服の色・どの席が埋まるかだけ。</para>
    ///
    /// <para>決定論: 席ごとの抽選は (列の番号, 席の番号) の整数ハッシュ（splitmix64）だけで決める。
    /// <c>System.Random</c> や <c>string.GetHashCode</c> は使わない＝焼くたびに同じ客の入り。</para>
    ///
    /// <para>形は「胴＋頭」の人形（2026-10-30 監督決定。箱1つの色ドット案は寄りの絵で積み木に見えて不採用）。
    /// 正面は肌一色ののっぺらぼう（設計書08）、頭の天面だけ髪か帽子。</para>
    ///
    /// <para>密度は3層に分けて焼く。<c>crowd_0</c> だけ＝まばら、0+1＝半分、0+1+2＝満員。
    /// 実行時は層の表示を切り替えるだけ（作り直さない）。</para>
    /// </summary>
    public static class DuelCrowdBaker
    {
        /// <summary>
        /// 観客の丸め方（issue #1844）。重さと見た目を撮って比べるための切り替え。既定は <see cref="ShadeRound"/>（案A・オーナー決定 2026-12-01）。
        /// </summary>
        public enum CrowdStyle
        {
            /// <summary>箱2つ（従来）。</summary>
            Box,
            /// <summary>案A: 形は箱のまま、正面の法線を円筒のように左右へ傾けて陰影だけ丸くする（三角形は増えない）。</summary>
            ShadeRound,
            /// <summary>案B: 胴・頭の正面を3面（八角柱の前半分）にして輪郭も少し丸くする。</summary>
            Chamfer,
            /// <summary>案C: 近い客（<see cref="SidesWithinM"/> 以内）だけ頭を球・胴を円筒に、遠い客は案A。</summary>
            NearRound,
            /// <summary>案D: 全員、頭を球・胴を円筒にする（重さの上限を測る比較用）。</summary>
            FullRound,
        }

        /// <summary>焼くときの丸め方。メニュー／<c>DuelStadiumBaker.BakeCrowdStyle</c> が切り替える。</summary>
        public static CrowdStyle Style = DefaultStyle;
        /// <summary>既定の丸め方。<c>DuelStadiumBaker.SourceKey</c> が「既定と違う焼き方」を見分けるのに使う。</summary>
        public const CrowdStyle DefaultStyle = CrowdStyle.ShadeRound;

        /// <summary>案Aの法線の傾き[度]。円筒の正面の左右の端が向く角度。</summary>
        private const float ShadeTiltDeg = 42f;
        /// <summary>案Bの面取りの大きさ（箱の短い辺に対する割合）。</summary>
        private const float ChamferRatio = 0.30f;
        /// <summary>案C・Dの円周の分割の幅[度]。45度＝八角柱相当の粗さ＋滑らかな法線。</summary>
        private const float RoundStepDeg = 45f;

        public const int Layers = 3;
        public const string PartPrefix = "crowd_";

        /// <summary>
        /// 板人形の層（<c>crowdsprite_0..2</c>）も一緒に焼くか。1人＝本塁を向いた板1枚（三角形2つ）に
        /// 人形の絵（<c>Resources/DuelCrowdAtlas</c>・<c>tools/duel-crowd-atlas-render.py</c>）を貼る。
        /// 箱の層と同じ席・同じ層分けで並べ、実行時にどちらを見せるかを切り替える（<c>DuelStageRig.CrowdSprites</c>）。
        /// </summary>
        public static bool BakeSprites = DefaultBakeSprites;
        public const bool DefaultBakeSprites = true;
        public const string SpritePartPrefix = "crowdsprite_";
        // 絵のマス（tools/duel-crowd-atlas-render.py と同じ値）
        private const int SpriteCols = 8, SpriteRows = 8;
        private const float SpriteW = 0.8f, SpriteH = 1.6f, SpriteFoot = 0.05f;
        /// <summary>板を立てる位置（背もたれの前面から本塁側へ）[m]。人形の体の厚みの真ん中あたり。</summary>
        private const float SpriteInset = 0.20f;
        /// <summary>板の下端（踏面からの高さ[m]）。脛から下は描かない＝座席なら前の段に隠れる所で、
        /// 最前列だけ足元まで見えると立っている人に見えるため。</summary>
        private const float SpriteCutM = 0.32f;

        /// <summary>席の間隔[m]（列に沿って）。</summary>
        private const float SeatPitch = 0.52f;
        /// <summary>芝生席（<c>*_lawn</c>・<c>tools/stadium-lawn-seats.py</c>）の間隔[m]と、満員でも空けておく割合。
        /// 地面に思い思いに座るので、座席よりまばらにする。</summary>
        private const float LawnPitch = 0.95f, LawnEmpty = 0.35f;
        /// <summary>満員でも空けておく割合（通路際・ばらけ）。</summary>
        private const float AlwaysEmpty = 0.08f;
        /// <summary>
        /// これより本塁から遠い客は左右の面を省く[m]。客は全員本塁を向いて座るので、遠い客の側面は
        /// 試合のどの構図でもほぼ写らない（寄りの絵が入るネット裏・内野の前列だけ箱のまま残す）。
        /// </summary>
        private const float SidesWithinM = 40f;

        // 服の色（sRGB）。重みは「白・紺・灰が多く、原色は少し」。地方球場の夏の客席の見た目で選ぶ
        private static readonly (Color c, float w)[] Shirts =
        {
            (Hex(0xE2E2DC), 0.26f), (Hex(0x2C3A5C), 0.15f), (Hex(0x8A8A86), 0.12f),
            (Hex(0x2A2A2C), 0.08f), (Hex(0x7FA6CC), 0.10f), (Hex(0xB8483A), 0.08f),
            (Hex(0xD9B23A), 0.07f), (Hex(0x5E8C5A), 0.06f), (Hex(0xC98AA0), 0.04f),
            (Hex(0xE08A3A), 0.04f),
        };
        private static readonly Color Skin = Hex(0xC9956E);
        private static readonly Color Hair = Hex(0x2A2522);
        private static readonly (Color c, float w)[] Caps =
        {
            (Hex(0xE2E2DC), 0.5f), (Hex(0x2C3A5C), 0.3f), (Hex(0xB8483A), 0.2f),
        };
        private const float CapShare = 0.28f;

        private struct Row
        {
            public string Group;
            public float T0, T1, R0, R1, Y, Tread, BackIn;
            public int RowIndex;
        }

        /// <summary>座席TSVを読んで、層ごとの部位を返す。TSV が無ければ空。</summary>
        public static List<DuelStadiumMesh.Part> Build(string seatsTsvPath, out int people, out int triangles)
        {
            people = 0;
            triangles = 0;
            var parts = new List<DuelStadiumMesh.Part>();
            if (!File.Exists(seatsTsvPath)) return parts;

            var rows = Read(seatsTsvPath);
            var builders = new MeshBuilder[Layers];
            for (var i = 0; i < Layers; i++) builders[i] = new MeshBuilder();
            var sprites = new SpriteBuilder[Layers];
            for (var i = 0; i < Layers; i++) sprites[i] = new SpriteBuilder();

            for (var ri = 0; ri < rows.Count; ri++)
            {
                var r = rows[ri];
                var dT = Mathf.DeltaAngle(r.T0 * Mathf.Rad2Deg, r.T1 * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                var rFront = 0.5f * (r.R0 + r.R1);
                var len = Mathf.Abs(dT) * (rFront + r.Tread * 0.5f);
                var lawn = r.Group.EndsWith("_lawn");
                var empty = lawn ? LawnEmpty : AlwaysEmpty;
                var n = Mathf.FloorToInt(len / (lawn ? LawnPitch : SeatPitch));
                if (n <= 0) continue;
                var outfield = r.Group.StartsWith("stand_outfield");
                var backstop = r.Group == "stand_backstop";
                for (var s = 0; s < n; s++)
                {
                    var h = Hash((ulong)ri, (ulong)s);
                    var u = U01(h, 0);
                    if (u < empty) continue;
                    // 埋まる順: ネット裏 → 内野 → 外野。層の境目はこのスコアの三等分
                    var bias = backstop ? -0.18f : outfield ? 0.22f : 0f;
                    var score = Mathf.Clamp01((u - empty) / (1f - empty) + bias);
                    var layer = Mathf.Min(Layers - 1, (int)(score * Layers));

                    var f = (s + (lawn ? U01(h, 8) : 0.5f)) / n;   // 芝生は区画の中の好きな所に座る
                    var th = r.T0 + dT * f;
                    var rBack = Mathf.Lerp(r.R0, r.R1, f) + r.Tread - r.BackIn;   // 背もたれの前面
                    Place(builders[layer], th, rBack, r.Y, h, rBack <= SidesWithinM);
                    if (BakeSprites) PlaceSprite(sprites[layer], th, rBack, r.Y, h);
                    people++;
                }
            }

            for (var i = 0; i < Layers; i++)
            {
                var part = builders[i].ToPart(PartPrefix + i);
                if (part == null) continue;
                triangles += part.Mesh.triangles.Length / 3;
                parts.Add(part);
            }
            // 板人形の層は箱の層の代わりに見せるもの＝三角形の数（同時に描く量）には足さない
            if (BakeSprites)
                for (var i = 0; i < Layers; i++)
                {
                    var part = sprites[i].ToPart(SpritePartPrefix + i);
                    if (part != null) parts.Add(part);
                }
            return parts;
        }

        /// <summary>1人ぶんの板人形。本塁を向いた板1枚に、絵のマスを1つ（左右反転もあり）割り当てる。</summary>
        private static void PlaceSprite(SpriteBuilder b, float th, float rBack, float y, ulong h)
        {
            var radial = new Vector3(Mathf.Sin(th), 0f, Mathf.Cos(th));
            var tangent = new Vector3(Mathf.Cos(th), 0f, -Mathf.Sin(th));
            var jx = (U01(h, 1) - 0.5f) * 0.10f;   // 箱の客と同じ左右のずれ
            var size = 0.92f + U01(h, 2) * 0.16f;
            var foot = radial * (rBack - SpriteInset) + tangent * jx + Vector3.up * y;
            var hw = tangent * (SpriteW * 0.5f * size);
            var y0 = Vector3.up * (SpriteCutM * size);
            var y1 = Vector3.up * ((SpriteH - SpriteFoot) * size);
            var cell = (int)(U01(h, 6) * SpriteCols * SpriteRows) % (SpriteCols * SpriteRows);
            var flip = U01(h, 7) < 0.5f;
            // マスの中での板の下端（0..1）。足元はマスの下端から SpriteFoot 上
            var cut = (SpriteFoot + SpriteCutM) / SpriteH;
            b.Quad(foot - hw + y0, foot + hw + y0, foot + hw + y1, foot - hw + y1, -radial, cell, flip, cut);
        }

        /// <summary>板人形の層。UV は絵のマス（行は上から）。色は絵が持つので白1色のサブメッシュ1つ。</summary>
        private sealed class SpriteBuilder
        {
            private readonly List<Vector3> _v = new();
            private readonly List<Vector3> _n = new();
            private readonly List<Vector2> _uv = new();
            private readonly List<int> _t = new();

            /// <summary>a=左下・b=右下・c=右上・d=左上（本塁側から見て）。</summary>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, int cell, bool flip, float cut)
            {
                var col = cell % SpriteCols;
                var row = cell / SpriteCols;
                float u0 = (float)col / SpriteCols, u1 = (float)(col + 1) / SpriteCols;
                float v1 = 1f - (float)row / SpriteRows, v0 = 1f - (float)(row + 1 - cut) / SpriteRows;
                if (flip) (u0, u1) = (u1, u0);
                var i = _v.Count;
                _v.Add(a); _v.Add(b); _v.Add(c); _v.Add(d);
                for (var k = 0; k < 4; k++) _n.Add(normal);
                _uv.Add(new Vector2(u0, v0)); _uv.Add(new Vector2(u1, v0));
                _uv.Add(new Vector2(u1, v1)); _uv.Add(new Vector2(u0, v1));
                // 巻き順はほかの面と同じ約束（(b−a)×(c−a) が法線を向く）。頂点と UV は動かさず三角形の向きだけ揃える
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) >= 0f)
                {
                    _t.Add(i); _t.Add(i + 1); _t.Add(i + 2);
                    _t.Add(i); _t.Add(i + 2); _t.Add(i + 3);
                }
                else
                {
                    _t.Add(i); _t.Add(i + 2); _t.Add(i + 1);
                    _t.Add(i); _t.Add(i + 3); _t.Add(i + 2);
                }
            }

            public DuelStadiumMesh.Part ToPart(string name)
            {
                if (_v.Count == 0) return null;
                var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.SetVertices(_v);
                mesh.SetNormals(_n);
                mesh.SetUVs(0, _uv);
                mesh.SetTriangles(_t, 0);
                mesh.RecalculateBounds();
                return new DuelStadiumMesh.Part { Name = name, Mesh = mesh, Colors = new[] { Color.white } };
            }
        }

        /// <summary>1人ぶん。th=方位、rBack=背もたれ前面の半径、y=踏面の高さ。顔は本塁側を向く。</summary>
        private static void Place(MeshBuilder b, float th, float rBack, float y, ulong h, bool sides)
        {
            var radial = new Vector3(Mathf.Sin(th), 0f, Mathf.Cos(th));      // 外向き
            var tangent = new Vector3(Mathf.Cos(th), 0f, -Mathf.Sin(th));
            // ばらけ（体格・前のめり・左右のずれ）。揃いすぎると壁紙に見える
            var jx = (U01(h, 1) - 0.5f) * 0.10f;
            var size = 0.92f + U01(h, 2) * 0.16f;
            var shirt = Pick(Shirts, U01(h, 3));
            var basePos = radial * rBack + tangent * jx;

            // 胴（座った上半身）: 踏面+0.40（座面）〜+0.98
            var torsoH = 0.58f * size;
            var torso = basePos - radial * 0.17f + Vector3.up * (y + 0.40f + torsoH * 0.5f);
            // 側面を省いた客は、斜めから見たときに側面が稼いでいた幅のぶん正面を広げる（隙間が空いて満員に見えなくなるため）
            var torsoW = (sides ? 0.42f : 0.50f) * size;
            // 頭（のっぺらぼう: 正面は肌一色。天面だけ髪か帽子）
            var head = (sides ? 0.21f : 0.24f) * size;
            var hc = basePos - radial * 0.19f + Vector3.up * (y + 0.40f + torsoH + 0.03f + head * 0.5f);
            var top = U01(h, 4) < CapShare ? Pick(Caps, U01(h, 5)) : Hair;

            switch (Style)
            {
                case CrowdStyle.ShadeRound:
                    b.Box(torso, radial, tangent, torsoW, torsoH, 0.26f, shirt, shirt, sides, true);
                    b.Box(hc, radial, tangent, head, head, head, Skin, top, sides, true);
                    break;
                case CrowdStyle.Chamfer:
                    b.Chamfer(torso, radial, tangent, torsoW, torsoH, 0.26f, shirt, shirt, sides);
                    b.Chamfer(hc, radial, tangent, head, head, head, Skin, top, sides);
                    break;
                case CrowdStyle.NearRound when !sides:
                    b.Box(torso, radial, tangent, torsoW, torsoH, 0.26f, shirt, shirt, sides, true);
                    b.Box(hc, radial, tangent, head, head, head, Skin, top, sides, true);
                    break;
                case CrowdStyle.NearRound:
                case CrowdStyle.FullRound:
                    b.Cylinder(torso, radial, tangent, torsoW, torsoH, 0.26f, shirt, sides);
                    b.Sphere(hc, radial, tangent, head, Skin, top, sides);
                    break;
                default:
                    b.Box(torso, radial, tangent, torsoW, torsoH, 0.26f, shirt, shirt, sides);
                    b.Box(hc, radial, tangent, head, head, head, Skin, top, sides);
                    break;
            }
        }

        private static List<Row> Read(string path)
        {
            var list = new List<Row>();
            foreach (var line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var t = line.Split('\t');
                if (t.Length < 9) continue;
                list.Add(new Row
                {
                    Group = t[0], T0 = F(t[1]), T1 = F(t[2]), R0 = F(t[3]), R1 = F(t[4]),
                    Y = F(t[5]), Tread = F(t[6]), RowIndex = int.Parse(t[7], CultureInfo.InvariantCulture),
                    BackIn = F(t[8]),
                });
            }
            return list;
        }

        private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        private static Color Hex(int rgb) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f);

        private static Color Pick((Color c, float w)[] table, float u)
        {
            var sum = 0f;
            foreach (var e in table) sum += e.w;
            var x = u * sum;
            foreach (var e in table)
            {
                if (x < e.w) return e.c;
                x -= e.w;
            }
            return table[table.Length - 1].c;
        }

        private static ulong Hash(ulong a, ulong b) => Mix(Mix(a * 0x9E3779B97F4A7C15UL + 705UL) ^ (b + 0x632BE59BD9B4E019UL));

        private static ulong Mix(ulong z)
        {
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>同じ席から用途ごとに別の一様乱数を取る（k=用途の番号）。</summary>
        private static float U01(ulong h, int k) => (Mix(h + (ulong)k * 0xD1B54A32D192ED03UL) >> 40) / (float)(1UL << 24);

        /// <summary>色ごとのサブメッシュに三角形を積む。面ごとに法線を割る（平面ランバート）。</summary>
        private sealed class MeshBuilder
        {
            private readonly List<Vector3> _v = new();
            private readonly List<Vector3> _n = new();
            private readonly List<Color> _colors = new();
            private readonly List<List<int>> _subs = new();

            /// <summary>
            /// 本塁側を向いた箱。正面・左右・天面だけ（背面と底は写らないので省く）。
            /// radial=外向き・tangent=横。<paramref name="topColor"/> は天面の色。
            /// <paramref name="sides"/>=false なら左右も省く（遠い客＝<see cref="SidesWithinM"/>）。
            /// </summary>
            public void Box(Vector3 c, Vector3 radial, Vector3 tangent, float w, float hgt, float d, Color body, Color topColor, bool sides, bool shadeRound = false)
            {
                var hx = tangent * (w * 0.5f);
                var hy = Vector3.up * (hgt * 0.5f);
                var hz = radial * (d * 0.5f);
                var front = c - hz;          // 本塁側の面の中心
                if (shadeRound)
                {
                    // 案A: 正面の左右の端の法線を円筒のように外へ傾ける（中心は -radial のまま）。形・三角形は箱と同じ
                    var tilt = ShadeTiltDeg * Mathf.Deg2Rad;
                    var nl = (-radial * Mathf.Cos(tilt) - tangent * Mathf.Sin(tilt)).normalized;
                    var nr = (-radial * Mathf.Cos(tilt) + tangent * Mathf.Sin(tilt)).normalized;
                    Quad(front - hx - hy, front + hx - hy, front + hx + hy, front - hx + hy, nl, nr, nr, nl, body);
                }
                else
                    Quad(front - hx - hy, front + hx - hy, front + hx + hy, front - hx + hy, -radial, body);
                if (sides)
                {
                    Quad(c - hx - hz - hy, c - hx + hz - hy, c - hx + hz + hy, c - hx - hz + hy, -tangent, body);
                    Quad(c + hx - hz - hy, c + hx + hz - hy, c + hx + hz + hy, c + hx - hz + hy, tangent, body);
                }
                Quad(c - hx - hz + hy, c + hx - hz + hy, c + hx + hz + hy, c - hx + hz + hy, Vector3.up, topColor);
            }


            /// <summary>
            /// 案B: 正面を3面（中央＋左右の斜め）にした箱。水平断面は八角柱の前半分＋後ろは平ら。
            /// <paramref name="sides"/>=true なら左右の面（斜面の後ろ）も付ける。
            /// </summary>
            public void Chamfer(Vector3 c, Vector3 radial, Vector3 tangent, float w, float hgt, float d, Color body, Color topColor, bool sides)
            {
                var ch = Mathf.Min(w, d) * ChamferRatio;
                var hw = w * 0.5f;
                var hd = d * 0.5f;
                // 断面の点（x=tangent, z=radial。前＝z が負）: 正面の左右の端→右の斜めの端→右後→左後→左の斜めの端
                var p = new[]
                {
                    new Vector2(-(hw - ch), -hd), new Vector2(hw - ch, -hd), new Vector2(hw, -hd + ch),
                    new Vector2(hw, hd), new Vector2(-hw, hd), new Vector2(-hw, -hd + ch),
                };
                var lo = -hgt * 0.5f;
                var hi = hgt * 0.5f;
                Vector3 At(Vector2 q, float yy) => c + tangent * q.x + radial * q.y + Vector3.up * yy;
                // 前の3面（左の斜め・正面・右の斜め）
                var edges = new[] { (5, 0), (0, 1), (1, 2) };
                foreach (var (ia, ib) in edges)
                {
                    var qa = p[ia];
                    var qb = p[ib];
                    var e = qb - qa;
                    var n2 = new Vector2(e.y, -e.x).normalized;   // 断面の外向き（x,z）。中心から遠ざかる側を採る
                    if (Vector2.Dot(n2, (qa + qb) * 0.5f) < 0f) n2 = -n2;
                    Quad(At(qa, lo), At(qb, lo), At(qb, hi), At(qa, hi), (tangent * n2.x + radial * n2.y).normalized, body);
                }
                if (sides)
                {
                    Quad(At(p[5], lo), At(p[4], lo), At(p[4], hi), At(p[5], hi), -tangent, body);
                    Quad(At(p[2], lo), At(p[3], lo), At(p[3], hi), At(p[2], hi), tangent, body);
                }
                // 天面（六角形を扇に割る）
                var tsub = Sub(topColor);
                var vi = _v.Count;
                for (var i = 0; i < 6; i++) { _v.Add(At(p[i], hi)); _n.Add(Vector3.up); }
                for (var i = 1; i < 5; i++) Tri(tsub, vi, vi + i, vi + i + 1, Vector3.up);
            }

            /// <summary>前半分（近い客は後ろ斜めまで）の円周の角度[ラジアン]。0＝正面（-radial）、+側＝tangent 側。</summary>
            private static float[] Arc(bool sides)
            {
                var half = sides ? 135f : 90f;
                var n = Mathf.RoundToInt(half * 2f / RoundStepDeg);
                var a = new float[n + 1];
                for (var i = 0; i <= n; i++) a[i] = (-half + RoundStepDeg * i) * Mathf.Deg2Rad;
                return a;
            }

            /// <summary>案C・D: 胴を円筒（楕円断面）にする。法線は円周方向になめらか。後ろ側は省く。天面は扇。</summary>
            public void Cylinder(Vector3 c, Vector3 radial, Vector3 tangent, float w, float hgt, float d, Color body, bool sides)
            {
                var arc = Arc(sides);
                var rx = w * 0.5f;
                var rz = d * 0.5f;
                var lo = c - Vector3.up * (hgt * 0.5f);
                var hi = c + Vector3.up * (hgt * 0.5f);
                var m = arc.Length;
                var pos = new Vector3[2, m];
                var nrm = new Vector3[2, m];
                for (var i = 0; i < m; i++)
                {
                    var off = tangent * (rx * Mathf.Sin(arc[i])) - radial * (rz * Mathf.Cos(arc[i]));
                    var n = (tangent * (Mathf.Sin(arc[i]) / rx) - radial * (Mathf.Cos(arc[i]) / rz)).normalized;
                    pos[0, i] = lo + off; pos[1, i] = hi + off;
                    nrm[0, i] = n; nrm[1, i] = n;
                }
                Grid(pos, nrm, body);
                // 天面（肩）。中心から扇
                var sub = Sub(body);
                var vi = _v.Count;
                _v.Add(hi); _n.Add(Vector3.up);
                for (var i = 0; i < m; i++) { _v.Add(pos[1, i]); _n.Add(Vector3.up); }
                for (var i = 0; i < m - 1; i++) Tri(sub, vi, vi + 1 + i, vi + 2 + i, Vector3.up);
            }

            /// <summary>
            /// 案C・D: 頭を球（楕円体）にする。上のキャップだけ髪／帽子の色、残りは肌。法線は球面でなめらか。
            /// 下のキャップと後ろ側は省く（胴に隠れる・写らない）。
            /// </summary>
            public void Sphere(Vector3 c, Vector3 radial, Vector3 tangent, float size, Color skin, Color topColor, bool sides)
            {
                var arc = Arc(sides);
                var r = size * 0.5f;
                // 緯度の輪（度）: 上の極 → 髪の生え際 → 目の高さ → あご
                var lat = new[] { 90f, 40f, -10f, -50f };
                var m = arc.Length;
                var pos = new Vector3[lat.Length, m];
                var nrm = new Vector3[lat.Length, m];
                for (var k = 0; k < lat.Length; k++)
                {
                    var la = lat[k] * Mathf.Deg2Rad;
                    for (var i = 0; i < m; i++)
                    {
                        var dir = tangent * (Mathf.Sin(arc[i]) * Mathf.Cos(la)) + Vector3.up * Mathf.Sin(la) - radial * (Mathf.Cos(arc[i]) * Mathf.Cos(la));
                        pos[k, i] = c + dir * r;
                        nrm[k, i] = dir;
                    }
                }
                Grid(Slice(pos, 0, 2), Slice(nrm, 0, 2), topColor);
                Grid(Slice(pos, 1, 4), Slice(nrm, 1, 4), skin);
            }

            private static Vector3[,] Slice(Vector3[,] a, int from, int to)
            {
                var m = a.GetLength(1);
                var o = new Vector3[to - from, m];
                for (var k = from; k < to; k++)
                    for (var i = 0; i < m; i++) o[k - from, i] = a[k, i];
                return o;
            }

            /// <summary>格子状の頂点（行×列）を三角形に割る。極のように行の全点が重なる辺は三角形1つにする。</summary>
            private void Grid(Vector3[,] pos, Vector3[,] nrm, Color color)
            {
                var rows = pos.GetLength(0);
                var cols = pos.GetLength(1);
                var sub = Sub(color);
                var vi = _v.Count;
                for (var r = 0; r < rows; r++)
                    for (var i = 0; i < cols; i++) { _v.Add(pos[r, i]); _n.Add(nrm[r, i].normalized); }
                int Ix(int r, int i) => vi + r * cols + i;
                for (var r = 0; r < rows - 1; r++)
                    for (var i = 0; i < cols - 1; i++)
                    {
                        var topPole = (pos[r, i] - pos[r, i + 1]).sqrMagnitude < 1e-10f;
                        var botPole = (pos[r + 1, i] - pos[r + 1, i + 1]).sqrMagnitude < 1e-10f;
                        var navg = nrm[r, i] + nrm[r, i + 1] + nrm[r + 1, i] + nrm[r + 1, i + 1];
                        if (topPole) Tri(sub, Ix(r, i), Ix(r + 1, i + 1), Ix(r + 1, i), navg);
                        else if (botPole) Tri(sub, Ix(r, i), Ix(r, i + 1), Ix(r + 1, i), navg);
                        else
                        {
                            Tri(sub, Ix(r, i), Ix(r, i + 1), Ix(r + 1, i + 1), navg);
                            Tri(sub, Ix(r, i), Ix(r + 1, i + 1), Ix(r + 1, i), navg);
                        }
                    }
            }

            /// <summary>頂点番号 a,b,c の三角形を、面の向きが <paramref name="facing"/> に合う巻き順で積む。</summary>
            private void Tri(List<int> sub, int a, int b, int c, Vector3 facing)
            {
                if (Vector3.Dot(Vector3.Cross(_v[b] - _v[a], _v[c] - _v[a]), facing) < 0f) (b, c) = (c, b);
                sub.Add(a); sub.Add(b); sub.Add(c);
            }

            /// <summary>
            /// 平らな四角形1枚＝頂点4つ・三角形2つ（頂点は面の中で共有する。法線は面で同じなので見た目は変わらない）。
            /// 生成スクリプトの tri() と同じ約束: (b−a)×(c−a) が normal を向くよう巻き順をそろえる。
            /// </summary>
            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Color color)
                => Quad(a, b, c, d, normal, normal, normal, normal, color);

            /// <summary>頂点ごとに法線を持つ四角形（案A）。面の向きは4つの法線の和で決める。</summary>
            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Color color)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), na + nb + nc + nd) < 0f) { (b, d) = (d, b); (nb, nd) = (nd, nb); }
                var sub = Sub(color);
                var i = _v.Count;
                _v.Add(a); _v.Add(b); _v.Add(c); _v.Add(d);
                _n.Add(na); _n.Add(nb); _n.Add(nc); _n.Add(nd);
                sub.Add(i); sub.Add(i + 1); sub.Add(i + 2);
                sub.Add(i); sub.Add(i + 2); sub.Add(i + 3);
            }

            private List<int> Sub(Color color)
            {
                var k = _colors.IndexOf(color);
                if (k >= 0) return _subs[k];
                _colors.Add(color);
                var l = new List<int>();
                _subs.Add(l);
                return l;
            }

            public DuelStadiumMesh.Part ToPart(string name)
            {
                if (_v.Count == 0) return null;
                var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.SetVertices(_v);
                mesh.SetNormals(_n);
                mesh.subMeshCount = _subs.Count;
                for (var i = 0; i < _subs.Count; i++) mesh.SetTriangles(_subs[i], i);
                mesh.RecalculateBounds();
                return new DuelStadiumMesh.Part { Name = name, Mesh = mesh, Colors = _colors.ToArray() };
            }
        }
    }
}
