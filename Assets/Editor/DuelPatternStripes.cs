using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.EditorTools
{
    /// <summary>
    /// 縦縞の刻み座標を「型紙の座標」から作る（issue #2242）。
    ///
    /// 実物の縞は平らな布に印刷され、型紙（前身頃・後ろ身頃・袖・ズボンの脚）に裁って縫う＝1枚の型紙の中では縞は必ず
    /// まっすぐ平行で等間隔、食い違うのは縫い目だけ。購入素体の上衣・ズボンには型紙とほぼ同じ形の展開図（UV0）が
    /// 最初から付いている（2026-12-11 実測：どの島も体の縦が展開図の上下にそろう）ので、縞の向きはそこから取る。
    ///
    /// 展開図の横位置（u）をそのまま刻み座標にすると、展開で縮めて描かれた所（肩のあたり）で縞の間隔が広がり
    /// 「ハ」の字に開く。そこで向きだけを展開図（袖は腕の軸）から取り、値は**立体の上で縞に直角な向きへ
    /// 1m 進むと 1 増える**ように最小二乗で解く（型紙ごと・重み付きの勾配の当てはめ）。間隔は立体の上で揃い、
    /// 三角形が大きくても縞は折れない（値が三角形の中で線形）。
    /// </summary>
    internal static class DuelPatternStripes
    {
        /// <summary>
        /// 三角形の中の「展開図の u・v が 1 増えるとき立体でどれだけ進むか」（dP/du・dP/dv）。展開図で潰れていれば false。
        /// </summary>
        internal static bool UvFrame(Vector3 p0, Vector3 p1, Vector3 p2, Vector2 t0, Vector2 t1, Vector2 t2,
            out Vector3 dPdu, out Vector3 dPdv)
        {
            var e1 = p1 - p0; var e2 = p2 - p0;
            var q1 = t1 - t0; var q2 = t2 - t0;
            float det = q1.x * q2.y - q2.x * q1.y;
            if (Mathf.Abs(det) < 1e-12f) { dPdu = dPdv = Vector3.zero; return false; }
            float inv = 1f / det;
            dPdu = (e1 * q2.y - e2 * q1.y) * inv;
            dPdv = (e2 * q1.x - e1 * q2.x) * inv;
            return true;
        }

        /// <summary>
        /// 縞の向き <paramref name="along"/> から「縞に直角で面に沿った単位ベクトル」（刻み座標の勾配の目標）を作る。
        /// 向きを面へ落とした長さを重みに返す（面に立った向き＝袖山の天辺などは当てにしない）。
        /// 符号は <paramref name="sign"/> と同じ側（型紙の中で値の増える向きを揃える）。
        /// </summary>
        internal static Vector3 Across(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 along, Vector3 sign, out float weight)
        {
            weight = 0f;
            var n = Vector3.Cross(p1 - p0, p2 - p0);
            if (n.sqrMagnitude < 1e-16f) return Vector3.zero;
            n.Normalize();
            var d = along - n * Vector3.Dot(along, n);
            float len = d.magnitude;
            if (len < 1e-6f) return Vector3.zero;
            d /= len;
            var a = Vector3.Cross(n, d);
            if (Vector3.Dot(a, sign) < 0f) a = -a;
            weight = len;
            return a;
        }

        /// <summary>
        /// 選んだ三角形の上で刻み座標を解く。<paramref name="across"/>（三角形ごとの目標の勾配）と勾配の差の二乗を
        /// 面積×<paramref name="weight"/> で重み付けして最小にする。三角形が頂点を共有してつながった塊（型紙）ごとに
        /// 平均0で返す。対象外の頂点は NaN。<paramref name="componentOfVertex"/> に塊の番号（対象外は -1）。
        /// </summary>
        internal static float[] Solve(IList<Vector3> pos, IList<int> tris, IList<Vector3> across, IList<float> weight,
            out int[] componentOfVertex)
        {
            int nv = pos.Count, nt = tris.Count / 3;
            var parent = new int[nv];
            for (int i = 0; i < nv; i++) parent[i] = i;
            int Find(int a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
            var used = new bool[nv];
            for (int t = 0; t < nt; t++)
            {
                int a = tris[3 * t], b = tris[3 * t + 1], c = tris[3 * t + 2];
                used[a] = used[b] = used[c] = true;
                parent[Find(a)] = Find(b);
                parent[Find(b)] = Find(c);
            }

            // 疎行列（行ごとの辞書）。K s = b、K = Σ wA ∇φi·∇φj、b = Σ wA a·∇φi
            var rows = new Dictionary<int, float>[nv];
            var rhs = new float[nv];
            for (int t = 0; t < nt; t++)
            {
                float w = weight[t];
                if (!(w > 0f)) continue;
                int i0 = tris[3 * t], i1 = tris[3 * t + 1], i2 = tris[3 * t + 2];
                var p0 = pos[i0]; var p1 = pos[i1]; var p2 = pos[i2];
                var nrm = Vector3.Cross(p1 - p0, p2 - p0);
                float area2 = nrm.magnitude;
                if (area2 < 1e-12f) continue;
                nrm /= area2;
                // 1次の形状関数の勾配：∇φi = n × (対辺) / 2A（対辺は i の次→次の次の向き）
                var g = new[]
                {
                    Vector3.Cross(nrm, p2 - p1) / area2,
                    Vector3.Cross(nrm, p0 - p2) / area2,
                    Vector3.Cross(nrm, p1 - p0) / area2,
                };
                var idx = new[] { i0, i1, i2 };
                float wa = w * area2 * 0.5f;
                for (int r = 0; r < 3; r++)
                {
                    rhs[idx[r]] += wa * Vector3.Dot(across[t], g[r]);
                    var row = rows[idx[r]] ?? (rows[idx[r]] = new Dictionary<int, float>());
                    for (int c = 0; c < 3; c++)
                    {
                        row.TryGetValue(idx[c], out float v);
                        row[idx[c]] = v + wa * Vector3.Dot(g[r], g[c]);
                    }
                }
            }

            componentOfVertex = new int[nv];
            var compId = new Dictionary<int, int>();
            for (int i = 0; i < nv; i++)
            {
                if (!used[i]) { componentOfVertex[i] = -1; continue; }
                int root = Find(i);
                if (!compId.TryGetValue(root, out int id)) { id = compId.Count; compId[root] = id; }
                componentOfVertex[i] = id;
            }

            // 共役勾配法（対角の前処理つき）。行列は定数の分だけ退化しているが、右辺は定数と直交する（Σ∇φi = 0）ので解ける
            var x = new float[nv];
            var diag = new float[nv];
            for (int i = 0; i < nv; i++)
                diag[i] = rows[i] != null && rows[i].TryGetValue(i, out float d) && d > 1e-12f ? d : 1f;
            var res = new float[nv]; var z = new float[nv]; var p = new float[nv]; var ap = new float[nv];
            for (int i = 0; i < nv; i++) { res[i] = rows[i] != null ? rhs[i] : 0f; z[i] = res[i] / diag[i]; p[i] = z[i]; }
            double rz = Dot(res, z);
            double r0 = System.Math.Sqrt(Dot(res, res));
            for (int it = 0; it < 4 * nv + 100 && r0 > 0; it++)
            {
                for (int i = 0; i < nv; i++)
                {
                    float acc = 0f;
                    if (rows[i] != null) foreach (var kv in rows[i]) acc += kv.Value * p[kv.Key];
                    ap[i] = acc;
                }
                double pap = Dot(p, ap);
                if (pap <= 1e-30) break;
                float alpha = (float)(rz / pap);
                for (int i = 0; i < nv; i++) { x[i] += alpha * p[i]; res[i] -= alpha * ap[i]; }
                if (System.Math.Sqrt(Dot(res, res)) < 1e-7 * r0) break;
                for (int i = 0; i < nv; i++) z[i] = res[i] / diag[i];
                double rzNew = Dot(res, z);
                float beta = (float)(rzNew / rz);
                rz = rzNew;
                for (int i = 0; i < nv; i++) p[i] = z[i] + beta * p[i];
            }

            // 塊ごとに平均0へ
            var sum = new double[compId.Count]; var cnt = new int[compId.Count];
            for (int i = 0; i < nv; i++) if (componentOfVertex[i] >= 0) { sum[componentOfVertex[i]] += x[i]; cnt[componentOfVertex[i]]++; }
            var s = new float[nv];
            for (int i = 0; i < nv; i++)
                s[i] = componentOfVertex[i] < 0 ? float.NaN : x[i] - (float)(sum[componentOfVertex[i]] / cnt[componentOfVertex[i]]);
            return s;
        }

        private static double Dot(float[] a, float[] b)
        {
            double acc = 0;
            for (int i = 0; i < a.Length; i++) acc += (double)a[i] * b[i];
            return acc;
        }

        /// <summary>
        /// 同じ位置にある頂点（展開図の切れ目で分かれた複製）を使って、塊 <paramref name="comp"/> の値を塊 <paramref name="reference"/>
        /// に合わせる（符号 ±1 と足し込み）。同じ向きの縞が切れ目でつながる（袖山の身頃側と袖）。共有する頂点が無ければ false。
        /// </summary>
        internal static bool AlignTo(IList<Vector3> pos, float[] s, int[] componentOfVertex, int comp, int reference)
        {
            var refAt = new Dictionary<Vector3Int, float>();
            for (int i = 0; i < pos.Count; i++)
                if (componentOfVertex[i] == reference) refAt[Key(pos[i])] = s[i];
            var pairs = new List<(float Own, float Ref)>();
            for (int i = 0; i < pos.Count; i++)
                if (componentOfVertex[i] == comp && refAt.TryGetValue(Key(pos[i]), out float r)) pairs.Add((s[i], r));
            if (pairs.Count == 0) return false;
            float bestSign = 1f, bestOff = 0f; double bestErr = double.MaxValue;
            foreach (float sign in new[] { 1f, -1f })
            {
                double off = 0;
                foreach (var pr in pairs) off += pr.Ref - sign * pr.Own;
                off /= pairs.Count;
                double err = 0;
                foreach (var pr in pairs) { double e = pr.Ref - (sign * pr.Own + off); err += e * e; }
                if (err < bestErr) { bestErr = err; bestSign = sign; bestOff = (float)off; }
            }
            for (int i = 0; i < pos.Count; i++)
                if (componentOfVertex[i] == comp) s[i] = bestSign * s[i] + bestOff;
            return true;
        }

        private static Vector3Int Key(Vector3 p) =>
            new Vector3Int(Mathf.RoundToInt(p.x * 1e5f), Mathf.RoundToInt(p.y * 1e5f), Mathf.RoundToInt(p.z * 1e5f));

        /// <summary>
        /// 頂点ごとの値 <paramref name="h"/> の 0 の等高線で三角形を割る（孤立1頂点＋対岸2頂点 → 1＋2枚・巻き順は保つ）。
        /// 等高線上の頂点は**側ごとに別の複製**にする＝両側の刻み座標が三角形の中で混ざらない（縫い目で縞がはっきり切れる）。
        /// 辺の上の点は隣の三角形と共有する（同じ側どうしはつながったまま＝型紙が途切れない）。
        /// 割るのは <paramref name="eligible"/> が真の頂点だけでできた三角形。属性は辺の上で線形に補間、ボーンの重みは上位4つを採り直す。
        /// 返り値は追加した頂点の「側」（h &gt; 0 なら true）を含む、全頂点ぶんの側の配列。
        /// </summary>
        internal static bool[] SplitAtZero(MeshArrays m, float[] h, System.Func<int, bool> eligible, out int splitCount)
        {
            splitCount = 0;
            var side = new List<bool>();
            for (int i = 0; i < m.Pos.Count; i++) side.Add(h[i] > 0f);
            var cache = new Dictionary<(int, int, bool), int>();

            int Cut(int a, int b, bool onPositive)
            {
                int lo = Mathf.Min(a, b), hi = Mathf.Max(a, b);
                if (cache.TryGetValue((lo, hi, onPositive), out int j)) return j;
                float f = h[lo] / (h[lo] - h[hi]);
                j = m.AddLerp(lo, hi, f);
                side.Add(onPositive);
                cache[(lo, hi, onPositive)] = j;
                return j;
            }

            for (int sm = 0; sm < m.Tris.Count; sm++)
            {
                var src = m.Tris[sm];
                var dst = new List<int>(src.Count);
                for (int t = 0; t < src.Count; t += 3)
                {
                    int a = src[t], b = src[t + 1], c = src[t + 2];
                    bool sa = h[a] > 0f, sb = h[b] > 0f, sc = h[c] > 0f;
                    if ((sa == sb && sb == sc) || !eligible(a) || !eligible(b) || !eligible(c))
                    {
                        dst.Add(a); dst.Add(b); dst.Add(c);
                        continue;
                    }
                    // 孤立した頂点を先頭へ回す（巻き順を保つ回転）
                    int v0, v1, v2;
                    if (sa != sb && sa != sc) { v0 = a; v1 = b; v2 = c; }
                    else if (sb != sa && sb != sc) { v0 = b; v1 = c; v2 = a; }
                    else { v0 = c; v1 = a; v2 = b; }
                    bool s0 = h[v0] > 0f;
                    int m01a = Cut(v0, v1, s0), m02a = Cut(v0, v2, s0);
                    int m01b = Cut(v0, v1, !s0), m02b = Cut(v0, v2, !s0);
                    dst.Add(v0); dst.Add(m01a); dst.Add(m02a);
                    dst.Add(m01b); dst.Add(v1); dst.Add(v2);
                    dst.Add(m01b); dst.Add(v2); dst.Add(m02b);
                    splitCount++;
                }
                m.Tris[sm] = dst;
            }
            return side.ToArray();
        }

        /// <summary>メッシュの頂点属性を可変長で持つ入れ物（<see cref="SplitAtZero"/> 用）。</summary>
        internal sealed class MeshArrays
        {
            public List<Vector3> Pos = new List<Vector3>();
            public List<Vector3> Nrm = new List<Vector3>();
            public List<Vector4> Tan = new List<Vector4>();
            public List<Vector2> Uv0 = new List<Vector2>();
            public List<Vector2> Uv1 = new List<Vector2>();
            public List<Color> Col = new List<Color>();
            public List<BoneWeight> Bw = new List<BoneWeight>();
            public List<int> Region = new List<int>();
            public List<List<int>> Tris = new List<List<int>>();

            public static MeshArrays From(Mesh mesh, int[] region, Vector2[] uv1)
            {
                var m = new MeshArrays();
                mesh.GetVertices(m.Pos); mesh.GetNormals(m.Nrm); mesh.GetTangents(m.Tan);
                mesh.GetUVs(0, m.Uv0); mesh.GetColors(m.Col);
                m.Bw.AddRange(mesh.boneWeights);
                m.Region.AddRange(region);
                m.Uv1.AddRange(uv1);
                for (int sm = 0; sm < mesh.subMeshCount; sm++) m.Tris.Add(new List<int>(mesh.GetTriangles(sm)));
                return m;
            }

            public void WriteTo(Mesh mesh, out int[] region, out Vector2[] uv1)
            {
                mesh.SetVertices(Pos);
                if (Nrm.Count > 0) mesh.SetNormals(Nrm);
                if (Tan.Count > 0) mesh.SetTangents(Tan);
                if (Uv0.Count > 0) mesh.SetUVs(0, Uv0);
                if (Col.Count > 0) mesh.SetColors(Col);
                if (Bw.Count > 0) mesh.boneWeights = Bw.ToArray();
                for (int sm = 0; sm < Tris.Count; sm++) mesh.SetTriangles(Tris[sm], sm);
                region = Region.ToArray();
                uv1 = Uv1.ToArray();
            }

            /// <summary>頂点 a→b の f の所に頂点を足して番号を返す。</summary>
            public int AddLerp(int a, int b, float f)
            {
                int j = Pos.Count;
                Pos.Add(Vector3.Lerp(Pos[a], Pos[b], f));
                if (Nrm.Count > 0) Nrm.Add(Vector3.Lerp(Nrm[a], Nrm[b], f).normalized);
                if (Tan.Count > 0) Tan.Add(Vector4.Lerp(Tan[a], Tan[b], f));
                if (Uv0.Count > 0) Uv0.Add(Vector2.Lerp(Uv0[a], Uv0[b], f));
                if (Col.Count > 0) Col.Add(Color.Lerp(Col[a], Col[b], f));
                if (Bw.Count > 0) Bw.Add(LerpWeights(Bw[a], Bw[b], f));
                Region.Add(Region[a]);
                Uv1.Add(Vector2.Lerp(Uv1[a], Uv1[b], f));
                return j;
            }
        }

        /// <summary>ボーンの重みを線形に混ぜ、上位4本を採って合計1へ直す。</summary>
        internal static BoneWeight LerpWeights(BoneWeight a, BoneWeight b, float f)
        {
            var w = new Dictionary<int, float>();
            void Add(int bone, float v) { if (v <= 0f) return; w.TryGetValue(bone, out float o); w[bone] = o + v; }
            Add(a.boneIndex0, a.weight0 * (1f - f)); Add(a.boneIndex1, a.weight1 * (1f - f));
            Add(a.boneIndex2, a.weight2 * (1f - f)); Add(a.boneIndex3, a.weight3 * (1f - f));
            Add(b.boneIndex0, b.weight0 * f); Add(b.boneIndex1, b.weight1 * f);
            Add(b.boneIndex2, b.weight2 * f); Add(b.boneIndex3, b.weight3 * f);
            var top = new List<KeyValuePair<int, float>>(w);
            top.Sort((x, y) => y.Value.CompareTo(x.Value));
            float sum = 0f;
            for (int i = 0; i < top.Count && i < 4; i++) sum += top[i].Value;
            var r = new BoneWeight();
            if (sum <= 0f) return a;
            if (top.Count > 0) { r.boneIndex0 = top[0].Key; r.weight0 = top[0].Value / sum; }
            if (top.Count > 1) { r.boneIndex1 = top[1].Key; r.weight1 = top[1].Value / sum; }
            if (top.Count > 2) { r.boneIndex2 = top[2].Key; r.weight2 = top[2].Value / sum; }
            if (top.Count > 3) { r.boneIndex3 = top[3].Key; r.weight3 = top[3].Value / sum; }
            return r;
        }
    }
}
