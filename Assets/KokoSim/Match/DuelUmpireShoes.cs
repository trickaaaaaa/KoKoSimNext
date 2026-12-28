using System;
using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 審判（球審・塁審）の黒い革靴と、靴にかぶるスラックスの裾を着衣メッシュへ足す（issue #3325・設計書18 §3.5.2）。
    ///
    /// 素体の足は指が5本ある素足で、4mmふくらませて黒く塗っても靴下に見える。そこで着衣メッシュを焼くとき
    /// （<see cref="DuelUniformMeshBuilder.Build"/> が <see cref="DuelUniformMeshBuilder.Params.UmpireShoes"/> のときだけ）、
    /// 裾の高さ <see cref="CutZ"/> より下の面をすべて切り落とし、靴と裾の筒を作って足す。
    /// 購入素体・購入素材の靴は使わない（このメッシュは公開リポジトリに入る）。全部手続き生成。
    ///
    /// メッシュ座標: x=左右 / y=前後（つま先が -y）/ z=上。骨の重みは 靴＝足とつま先、裾＝すねと足。
    /// 領域の番号は増やさず、審判の体で使っていない番号を借りる（色は DuelStageRig.UniformPalette.Umpire 側で決める）:
    /// 甲=Shoes／線・ベロ=Socks／ひも=Undershirt／つや=Cap／靴底のふち=CapVisor／接地面=Belt／裾=Pants。
    /// </summary>
    public static class DuelUmpireShoes
    {
        /// <summary>裾の高さ（メッシュ座標 z）。これより下の元の面は残さない。</summary>
        public const float CutZ = 0.150f;
        /// <summary>靴底のいちばん低い所（メッシュ座標 z）。接地補正はこの高さを地面に合わせる。</summary>
        public const float SoleZ = -0.0134f;
        private const float HeelY = 0.153f, ToeY = -0.158f;

        // u: 0=かかと 1=つま先
        private static readonly float[] KU = { 0f, 0.12f, 0.30f, 0.45f, 0.60f, 0.72f, 0.85f, 1f };
        private static readonly float[] KW = { 0.036f, 0.038f, 0.036f, 0.037f, 0.045f, 0.051f, 0.049f, 0.043f };   // 半幅
        private static readonly float[] KC = { 0.121f, 0.121f, 0.123f, 0.127f, 0.131f, 0.132f, 0.129f, 0.126f };   // 中心x
        private static readonly float[] KH = { 0.080f, 0.105f, 0.108f, 0.088f, 0.063f, 0.050f, 0.045f, 0.042f };   // 甲の高さ（靴底の上から）

        private static float K(float[] v, float u)
        {
            for (int i = 1; i < KU.Length; i++) if (u <= KU[i])
            {
                float t = (u - KU[i - 1]) / (KU[i] - KU[i - 1]);
                float a = v[Mathf.Max(0, i - 2)], b = v[i - 1], c = v[i], d = v[Mathf.Min(v.Length - 1, i + 1)];
                return 0.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
            }
            return v[v.Length - 1];
        }

        private static float Cap(float u, float len0, float len1)
        {
            float c = 1f;
            if (u < len0) { float q = 1f - u / len0; c = Mathf.Sqrt(Mathf.Max(0f, 1f - q * q)); }
            if (u > 1f - len1) { float q = (u - (1f - len1)) / len1; c *= Mathf.Sqrt(Mathf.Max(0f, 1f - q * q)); }
            return c;
        }

        private sealed class B
        {
            public readonly List<Vector3> P = new(), N = new();
            public readonly List<Vector2> U1 = new();
            public readonly List<BoneWeight> W = new();
            public readonly List<int> I = new();
            public float Sign;
            public readonly Dictionary<Vector3, Vector3> RimN = new();
        }

        private static Vector2 Reg(DuelUniformMeshBuilder.Region r, float x)
            => new(DuelUniformMeshBuilder.RegionUv((int)r), x);

        /// <summary>
        /// 着衣メッシュ（Build の素の出力）から裾より下を切り落として靴と裾を足した新しいメッシュを返す。
        /// <paramref name="keptVertexCount"/> は元の面から残した頂点の数（先頭から並ぶ。それ以降は全部新しく作った面）。
        /// 骨が見つからなければ元のメッシュをそのまま返す（keptVertexCount = 頂点数）。
        /// </summary>
        public static Mesh Apply(Mesh src, string[] boneNames, out int keptVertexCount)
        {
            var p = src.vertices; var n = src.normals; var u1 = src.uv2; var w = src.boneWeights; var tri = src.triangles;
            var bind = src.bindposes;
            keptVertexCount = p.Length;
            var b = new B();
            float vote = 0f;
            var map = new Dictionary<int, int>();
            int Add(int i) { b.P.Add(p[i]); b.N.Add(n[i]); b.U1.Add(u1[i]); b.W.Add(w[i]); return b.P.Count - 1; }
            int Keep(int i) { if (!map.TryGetValue(i, out var k)) { k = Add(i); map[i] = k; } return k; }
            var rim = new[] { new List<Vector3>(), new List<Vector3>() };
            for (int t = 0; t < tri.Length; t += 3)
            {
                int[] v = { tri[t], tri[t + 1], tri[t + 2] };
                vote += Mathf.Sign(Vector3.Dot(Vector3.Cross(p[v[1]] - p[v[0]], p[v[2]] - p[v[0]]), n[v[0]] + n[v[1]] + n[v[2]]));
                int up = 0; foreach (var i in v) if (p[i].z >= CutZ) up++;
                if (up == 3) { foreach (var i in v) b.I.Add(Keep(i)); continue; }
                if (up == 0) continue;
                var poly = new List<int>();
                for (int k = 0; k < 3; k++)
                {
                    int i = v[k], j = v[(k + 1) % 3]; bool a = p[i].z >= CutZ, c = p[j].z >= CutZ;
                    if (a) poly.Add(Keep(i));
                    if (a != c)
                    {
                        float s = (CutZ - p[i].z) / (p[j].z - p[i].z); int q = Add(a ? i : j);
                        b.P[q] = Vector3.Lerp(p[i], p[j], s);
                        b.N[q] = SafeNormalize(Vector3.Lerp(n[i], n[j], s));
                        b.U1[q] = Reg(DuelUniformMeshBuilder.Region.Pants, b.P[q].x);
                        poly.Add(q);
                        rim[b.P[q].x > 0f ? 0 : 1].Add(b.P[q]); b.RimN[b.P[q]] = b.N[q];
                    }
                }
                for (int k = 2; k < poly.Count; k++) { b.I.Add(poly[0]); b.I.Add(poly[k - 1]); b.I.Add(poly[k]); }
            }
            b.Sign = vote < 0f ? -1f : 1f;
            int kept = b.P.Count;
            for (int side = 0; side < 2; side++)
            {
                float m = side == 0 ? 1f : -1f; int calf = -1, foot = -1, ball = -1;
                for (int i = 0; i < boneNames.Length; i++)
                {
                    var nm = boneNames[i].ToLowerInvariant(); float x = bind[i].inverse.GetColumn(3).x; if (x * m <= 0f) continue;
                    if (nm.StartsWith("calf_") && !nm.Contains("twist")) calf = i;
                    else if (nm.StartsWith("foot_")) foot = i;
                    else if (nm.StartsWith("ball_") && !nm.Contains("leaf")) ball = i;
                }
                if (calf < 0 || foot < 0 || rim[side].Count < 3) return src;
                if (ball < 0) ball = foot;
                float ballY = bind[ball].inverse.GetColumn(3).y;
                Shoe(b, m, foot, ball, ballY);
                Hem(b, rim[side], calf, foot);
            }
            var r = new Mesh { name = src.name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            r.SetVertices(b.P); r.SetNormals(b.N); r.SetUVs(1, b.U1);
            r.boneWeights = b.W.ToArray(); r.bindposes = bind; r.SetTriangles(b.I, 0); r.RecalculateBounds();
            keptVertexCount = kept;
            return r;
        }

        /// <summary>長さが 1e-5 未満でも潰さずに正規化する（Vector3.normalized は 1e-5 未満をゼロにする）。</summary>
        private static Vector3 SafeNormalize(Vector3 v)
        {
            float l = Mathf.Sqrt(v.sqrMagnitude);
            return l > 0f ? v / l : Vector3.forward;
        }

        // 格子状の面を足す。外向きは centre から離れる向き。法線は面をならして作る
        private static void Grid(B b, Vector3[,] g, bool wrap, DuelUniformMeshBuilder.Region reg,
            Func<Vector3, BoneWeight> weight, Func<Vector3, Vector3> centre)
        {
            int a = g.GetLength(0), c = g.GetLength(1), o = b.P.Count;
            var nor = new Vector3[a, c];
            var tris = new List<(int, int, int, int, int, int)>();
            int cc = wrap ? c : c - 1;
            for (int i = 0; i < a - 1; i++) for (int j = 0; j < cc; j++)
            {
                int j1 = (j + 1) % c; tris.Add((i, j, i + 1, j, i + 1, j1)); tris.Add((i, j, i + 1, j1, i, j1));
            }
            foreach (var t in tris)
            {
                Vector3 A = g[t.Item1, t.Item2], B1 = g[t.Item3, t.Item4], C = g[t.Item5, t.Item6];
                var x = Vector3.Cross(B1 - A, C - A); if (x.sqrMagnitude < 1e-16f) continue;
                var mid = (A + B1 + C) / 3f; bool flip = Vector3.Dot(x, mid - centre(mid)) < 0f; if (flip) x = -x;
                nor[t.Item1, t.Item2] += x; nor[t.Item3, t.Item4] += x; nor[t.Item5, t.Item6] += x;
                bool swap = flip ^ (b.Sign < 0f);
                int i0 = o + t.Item1 * c + t.Item2, i1 = o + t.Item3 * c + t.Item4, i2 = o + t.Item5 * c + t.Item6;
                b.I.Add(i0); b.I.Add(swap ? i2 : i1); b.I.Add(swap ? i1 : i2);
            }
            for (int i = 0; i < a; i++) for (int j = 0; j < c; j++)
            {
                b.P.Add(g[i, j]);
                // 細かい面の法線は自分で長さを割る（Normalize() は 1e-5 未満をゼロにして、ひもが甲から浮かなかった）
                b.N.Add(nor[i, j].sqrMagnitude > 0f ? SafeNormalize(nor[i, j]) : Vector3.forward);
                b.U1.Add(Reg(reg, g[i, j].x));
                b.W.Add(weight(g[i, j]));
            }
        }

        private static void Shoe(B b, float m, int foot, int ball, float ballY)
        {
            BoneWeight Wt(Vector3 v)
            {
                float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ballY + 0.025f, ballY - 0.025f, v.y));
                return k >= 0.5f
                    ? new BoneWeight { boneIndex0 = ball, weight0 = k, boneIndex1 = foot, weight1 = 1f - k }
                    : new BoneWeight { boneIndex0 = foot, weight0 = 1f - k, boneIndex1 = ball, weight1 = k };
            }
            float Y(float u) => Mathf.Lerp(HeelY, ToeY, u);
            Vector3 C(Vector3 q) { float u = Mathf.Clamp(Mathf.InverseLerp(HeelY, ToeY, q.y), 0.14f, 0.82f); return new Vector3(m * K(KC, u), Y(u), 0.012f); }
            const int S = 34, R = 17;
            float U(int i) => 0.5f - 0.5f * Mathf.Cos(Mathf.PI * i / (S - 1f));
            // 靴底の上面: かかとは厚く、土踏まずで薄く。つま先は少し反る
            float Spring(float u) => 0.008f * Mathf.Pow(Mathf.InverseLerp(0.72f, 1f, u), 2f);
            float Under(float u) => SoleZ + 0.017f * Mathf.InverseLerp(0.275f, 0.285f, u) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.36f, 0.58f, u))) + Spring(u);
            float Welt(float u) => SoleZ + Mathf.Lerp(0.031f, 0.015f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.26f, 0.56f, u))) + Spring(u);
            Vector3 Up(float u, float ph)
            {
                float c = Mathf.Cos(ph), s = Mathf.Max(0f, Mathf.Sin(ph));
                float hw = K(KW, u) * Cap(u, 0.13f, 0.20f), h = K(KH, u) * Mathf.Pow(Cap(u, 0.05f, 0.11f), 0.8f);
                return new Vector3(m * (K(KC, u) + hw * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 0.72f)), Y(u), Welt(u) - 0.001f + h * Mathf.Pow(s, 0.66f));
            }
            Vector3 Out(float u, float ph, float e)
            {
                var o = Up(u, ph);
                var x = Vector3.Cross(Up(Mathf.Min(1f, u + 0.004f), ph) - Up(u - 0.004f, ph), Up(u, ph + 0.02f) - Up(u, ph - 0.02f));
                if (x.sqrMagnitude < 1e-14f) return o;
                x /= Mathf.Sqrt(x.sqrMagnitude);
                return o + (Vector3.Dot(x, o - C(o)) < 0f ? -x : x) * e;
            }
            // 甲の上に重ねる革・ひも。ふちは甲へ落として厚みに見せる
            void Patch(float u0, float u1, float d0, float d1, float e, DuelUniformMeshBuilder.Region reg, float skew = 0f, int nu = 10, int nv = 12)
            {
                var q = new Vector3[nu + 2, nv + 2];
                for (int i = 0; i < nu + 2; i++) for (int j = 0; j < nv + 2; j++)
                {
                    float a = Mathf.Clamp01((i - 0.5f) / nu), v = Mathf.Clamp01((j - 0.5f) / nv);
                    if (i == 1) a = 0.4f / nu; if (i == nu) a = 1f - 0.4f / nu;
                    bool rimE = i == 0 || j == 0 || i == nu + 1 || j == nv + 1;
                    q[i, j] = Out(Mathf.Lerp(u0, u1, a) + skew * (v - 0.5f), Mathf.Deg2Rad * Mathf.Lerp(d0, d1, v), rimE ? 0f : e);
                }
                Grid(b, q, false, reg, Wt, C);
            }
            // 甲
            var g = new Vector3[S, R];
            for (int i = 0; i < S; i++) for (int j = 0; j < R; j++) g[i, j] = Up(U(i), Mathf.PI * j / (R - 1f));
            Grid(b, g, false, DuelUniformMeshBuilder.Region.Shoes, Wt, C);
            var seam = DuelUniformMeshBuilder.Region.Socks; var lace = DuelUniformMeshBuilder.Region.Undershirt; var shine = DuelUniformMeshBuilder.Region.Cap;
            Patch(0.40f, 0.715f, 66f, 114f, 0.0012f, seam);                                                  // ベロ
            Patch(0.40f, 0.725f, 36f, 74f, 0.0030f, DuelUniformMeshBuilder.Region.Shoes);
            Patch(0.40f, 0.725f, 106f, 144f, 0.0030f, DuelUniformMeshBuilder.Region.Shoes);
            for (int k = 0; k < 5; k++)                                                                      // ひも5本
                Patch(0.505f + 0.043f * k, 0.505f + 0.043f * k + 0.019f, 60f, 120f, 0.0062f, lace, (k % 2 == 0 ? 1f : -1f) * 0.012f, 4, 10);
            Patch(0.798f, 0.812f, 4f, 176f, 0.0022f, seam, 0f, 3, 28);                                      // つま先の切り替え
            Patch(0.870f, 0.925f, 64f, 100f, 0.0008f, shine, 0f, 5, 8);                                      // つま先のつや
            // 靴底（張り出しは6mm）: 上面のふち→側面→底
            const float O = 0.006f;
            Vector3 Edge(float u, float sg, float z, float inset)
                => new(m * (K(KC, u) + sg * Mathf.Max(0f, (K(KW, u) + O - inset) * Cap(u, 0.13f, 0.20f))), Mathf.Lerp(HeelY + O - inset, ToeY - O + inset, u), z);
            foreach (float sg in new[] { -1f, 1f })
            {
                for (int band = 0; band < 2; band++)
                {
                    var e = new Vector3[S * 2, 2];
                    for (int i = 0; i < S * 2; i++)
                    {
                        float u = 0.5f - 0.5f * Mathf.Cos(Mathf.PI * i / (S * 2 - 1f)), hi = Welt(u), lo = Under(u), md = Mathf.Lerp(hi, lo, 0.62f);
                        e[i, 0] = Edge(u, sg, band == 0 ? hi : md, 0f);
                        e[i, 1] = Edge(u, sg, band == 0 ? md : lo, band == 0 ? 0f : 0.001f);
                    }
                    Grid(b, e, false, band == 0 ? DuelUniformMeshBuilder.Region.CapVisor : DuelUniformMeshBuilder.Region.Belt, Wt, C);
                }
            }
            foreach (bool top in new[] { true, false })
            {
                var e = new Vector3[S, 2];
                for (int i = 0; i < S; i++) { float u = U(i); e[i, 0] = Edge(u, -1f, top ? Welt(u) : Under(u), 0f); e[i, 1] = Edge(u, 1f, top ? Welt(u) : Under(u), 0f); }
                Grid(b, e, false, DuelUniformMeshBuilder.Region.CapVisor, Wt, q => q + new Vector3(0f, 0f, top ? -1f : 1f));
            }
        }

        // 裾: 切り口の輪から、甲に軽くかぶる高さまで筒を下ろす
        private static void Hem(B b, List<Vector3> rim, int calf, int foot)
        {
            const int A = 40; const int L = 7;
            var c = Vector3.zero; foreach (var q in rim) c += q; c /= rim.Count; c = new Vector3(c.x, c.y, CutZ);
            rim.Sort((p, q) => Mathf.Atan2(p.y - c.y, p.x - c.x).CompareTo(Mathf.Atan2(q.y - c.y, q.x - c.x)));
            float Rad(float th)
            {
                int k = rim.FindIndex(q => Mathf.Atan2(q.y - c.y, q.x - c.x) >= th);
                var hi = rim[k < 0 ? 0 : k]; var lo = rim[k <= 0 ? rim.Count - 1 : k - 1];
                float a = Mathf.Atan2(lo.y - c.y, lo.x - c.x), d = Mathf.Atan2(hi.y - c.y, hi.x - c.x);
                if (d < a) { if (th < a) a -= 2f * Mathf.PI; else d += 2f * Mathf.PI; }
                return Mathf.Lerp(new Vector2(lo.x - c.x, lo.y - c.y).magnitude, new Vector2(hi.x - c.x, hi.y - c.y).magnitude,
                    d - a < 1e-6f ? 0f : (th - a) / (d - a));
            }
            var g = new Vector3[L, A]; var inn = new Vector3[2, A];
            for (int j = 0; j < A; j++)
            {
                float th = -Mathf.PI + 2f * Mathf.PI * j / A, r = Rad(th), fr = Mathf.Clamp01(-Mathf.Sin(th)), bk = Mathf.Clamp01(Mathf.Sin(th));
                float zb = 0.064f + 0.028f * fr - 0.018f * bk;   // 裾の下端: 前は甲に軽くかぶり、後ろは短め
                for (int i = 0; i < L; i++)
                {
                    float k = i / (L - 1f), rr = r * (1f + 0.02f * k) + 0.017f * fr * k * k + 0.004f * Mathf.Sin(Mathf.PI * k * 1.5f) * fr;
                    g[i, j] = new Vector3(c.x + rr * Mathf.Cos(th), c.y + rr * Mathf.Sin(th), Mathf.Lerp(CutZ, zb, k));
                    if (i == 0) g[i, j] = new Vector3(c.x + r * 0.975f * Mathf.Cos(th), c.y + r * 0.975f * Mathf.Sin(th), CutZ + 0.008f);
                    if (i == 1) g[i, j].z = CutZ - 0.001f;
                }
                inn[0, j] = g[L - 1, j];
                inn[1, j] = new Vector3(c.x + (g[2, j].x - c.x) * 0.97f, c.y + (g[2, j].y - c.y) * 0.97f, CutZ - 0.01f);
            }
            BoneWeight Wt(Vector3 v)
            {
                float k = 0.45f * Mathf.InverseLerp(CutZ, 0.05f, v.z);
                return new BoneWeight { boneIndex0 = calf, weight0 = 1f - k, boneIndex1 = foot, weight1 = k };
            }
            int o0 = b.P.Count;
            Grid(b, g, true, DuelUniformMeshBuilder.Region.Pants, Wt, q => new Vector3(c.x, c.y, q.z));
            // 切り口に近い4段は、元のズボンの法線へなじませる（継ぎ目に陰の線を出さない）
            for (int i = 0; i < 4; i++) for (int j = 0; j < A; j++)
            {
                var pt = new Vector3(g[1, j].x, g[1, j].y, CutZ); Vector3 sum = Vector3.zero;
                foreach (var q in rim) sum += b.RimN[q] * Mathf.Exp(-(q - pt).sqrMagnitude / (0.008f * 0.008f));
                if (sum.sqrMagnitude > 0f) b.N[o0 + i * A + j] = Vector3.Slerp(SafeNormalize(sum), b.N[o0 + i * A + j], i / 4f);
            }
            // 裾の内側
            Grid(b, inn, true, DuelUniformMeshBuilder.Region.Pants, Wt, q => 2f * q - new Vector3(c.x, c.y, q.z));
        }
    }
}
