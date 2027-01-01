using System;
using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 背番号の布を貼るための、背中の展開（design-18 §3.6）。真後ろから投影すると、背中の丸みで布の端が横へ伸びる。
    /// 背中の面に沿って測った長さを座標にして、布を寸法どおりの四角のまま背中へ乗せる。
    /// <para>
    /// 座標は購入素体のメッシュ空間（x=左右・y=前後〔背中が正〕・z=高さ [m]）。背中の奥行きを細かい格子に写し、
    /// 横は背骨（x=0）から、縦は布の上端の高さから、面に沿った長さを積み上げる。純関数・乱数なし。
    /// </para>
    /// </summary>
    internal static class DuelBackUnwrap
    {
        /// <summary>背中でない頂点の座標。布の範囲から遠いので、間の画素にも布は出ない（左右の符号は残す）。</summary>
        internal const float Outside = 9f;

        private const float Step = 0.004f, HalfWidth = 0.26f, Bottom = 1.02f, Top = 1.52f;

        /// <summary>測るときの腕の開き（下ろした腕が、下へ1進む間に外へ開く量）。約25度。</summary>
        private const float ArmsOut = 0.47f;

        /// <summary>各頂点の (背骨から右へ測った長さ, 布の上端から上へ測った長さ) [m]。</summary>
        /// <param name="topHeight">縦の長さを 0 にする高さ（布の上端）。</param>
        internal static Vector2[] Unwrap(Vector3[] verts, int[] triangles, float topHeight)
        {
            int cols = Mathf.RoundToInt(HalfWidth * 2f / Step) + 1, rows = Mathf.RoundToInt((Top - Bottom) / Step) + 1;
            var depth = DepthMap(verts, triangles, cols, rows);
            for (int pass = 0; pass < 2; pass++) depth = Smooth(depth, cols, rows);   // 服のしわの細かい凹凸は布に写さない

            var across = new float[rows, cols];
            var up = new float[rows, cols];
            int mid = (cols - 1) / 2, topRow = Mathf.Clamp(Mathf.RoundToInt((topHeight - Bottom) / Step), 1, rows - 2);
            for (int r = 0; r < rows; r++)
            {
                for (int c = mid + 1; c < cols; c++) across[r, c] = across[r, c - 1] + Length(depth[r, c] - depth[r, c - 1]);
                for (int c = mid - 1; c >= 0; c--) across[r, c] = across[r, c + 1] - Length(depth[r, c] - depth[r, c + 1]);
            }
            float offset = topHeight - (Bottom + topRow * Step);   // 布の上端が格子の段と段の間にある分
            for (int c = 0; c < cols; c++)
            {
                up[topRow, c] = -offset;
                for (int r = topRow + 1; r < rows; r++) up[r, c] = up[r - 1, c] + Length(depth[r, c] - depth[r - 1, c]);
                for (int r = topRow - 1; r >= 0; r--) up[r, c] = up[r + 1, c] - Length(depth[r, c] - depth[r + 1, c]);
            }

            var result = new Vector2[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                var v = verts[i];
                if (v.y <= 0f) { result[i] = new Vector2(v.x < 0f ? -Outside : Outside, Outside); continue; }
                float fc = Mathf.Clamp((v.x + HalfWidth) / Step, 0f, cols - 1.001f), fr = Mathf.Clamp((v.z - Bottom) / Step, 0f, rows - 1.001f);
                // 格子の外へ出た頂点（袖・すそ）は、はみ出した長さをそのまま足す
                float ox = v.x - Mathf.Clamp(v.x, -HalfWidth, HalfWidth), oz = v.z - Mathf.Clamp(v.z, Bottom, Top);
                result[i] = new Vector2(Sample(across, fr, fc) + ox, Sample(up, fr, fc) + oz);
            }
            return result;
        }

        private static float Length(float rise) => Mathf.Sqrt(Step * Step + rise * rise);

        private static float Sample(float[,] m, float r, float c)
        {
            int r0 = (int)r, c0 = (int)c;
            float fr = r - r0, fc = c - c0;
            return Mathf.Lerp(Mathf.Lerp(m[r0, c0], m[r0, c0 + 1], fc), Mathf.Lerp(m[r0 + 1, c0], m[r0 + 1, c0 + 1], fc), fr);
        }

        /// <summary>背中の面の奥行きを格子に写す（重なったら外側＝いちばん後ろ）。面の無い升は、いちばん近い升で埋める。</summary>
        private static float[,] DepthMap(Vector3[] v, int[] tri, int cols, int rows)
        {
            var map = new float[rows, cols];
            for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) map[r, c] = float.NaN;
            for (int t = 0; t + 2 < tri.Length; t += 3)
            {
                Vector3 a = v[tri[t]], b = v[tri[t + 1]], d = v[tri[t + 2]];
                if (a.y <= 0f || b.y <= 0f || d.y <= 0f) continue;
                float area = (b.x - a.x) * (d.z - a.z) - (d.x - a.x) * (b.z - a.z);
                if (Mathf.Abs(area) < 1e-10f) continue;
                int c0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.x, Mathf.Min(b.x, d.x)) + HalfWidth) / Step));
                int c1 = Mathf.Min(cols - 1, Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x, d.x)) + HalfWidth) / Step));
                int r0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.z, Mathf.Min(b.z, d.z)) - Bottom) / Step));
                int r1 = Mathf.Min(rows - 1, Mathf.FloorToInt((Mathf.Max(a.z, Mathf.Max(b.z, d.z)) - Bottom) / Step));
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        float x = c * Step - HalfWidth - a.x, z = r * Step + Bottom - a.z;
                        float wb = (x * (d.z - a.z) - (d.x - a.x) * z) / area, wd = ((b.x - a.x) * z - x * (b.z - a.z)) / area;
                        if (wb < -1e-4f || wd < -1e-4f || wb + wd > 1f + 1e-4f) continue;
                        float y = a.y + wb * (b.y - a.y) + wd * (d.y - a.y);
                        if (float.IsNaN(map[r, c]) || y > map[r, c]) map[r, c] = y;
                    }
            }
            var filled = new float[rows, cols];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    filled[r, c] = map[r, c];
                    for (int k = 1; float.IsNaN(filled[r, c]) && k < cols; k++)
                    {
                        if (c - k >= 0 && !float.IsNaN(map[r, c - k])) filled[r, c] = map[r, c - k];
                        else if (c + k < cols && !float.IsNaN(map[r, c + k])) filled[r, c] = map[r, c + k];
                    }
                }
            // 面の無い段（すその下・襟の上）は、いちばん近い段と同じにする。0 で埋めると、境目の段差がならしでにじんで入る
            for (int r = 0; r < rows; r++)
            {
                if (!float.IsNaN(filled[r, 0])) continue;
                int near = -1;
                for (int k = 1; near < 0 && k < rows; k++)
                {
                    if (r - k >= 0 && !float.IsNaN(map[r - k, (cols - 1) / 2])) near = r - k;
                    else if (r + k < rows && !float.IsNaN(map[r + k, (cols - 1) / 2])) near = r + k;
                }
                for (int c = 0; c < cols; c++) filled[r, c] = near >= 0 ? filled[near, c] : 0f;
            }
            return filled;
        }

        private static float[,] Smooth(float[,] m, int cols, int rows)
        {
            var o = new float[rows, cols];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    float sum = 0f; int n = 0;
                    for (int i = Math.Max(0, r - 2); i <= Math.Min(rows - 1, r + 2); i++)
                        for (int j = Math.Max(0, c - 2); j <= Math.Min(cols - 1, c + 2); j++) { sum += m[i, j]; n++; }
                    o[r, c] = sum / n;
                }
            return o;
        }

        /// <summary>
        /// 上衣の各頂点の座標（xy=細身, zw=がっしり。uv へそのまま入れる）。両腕を真横に広げたバインドポーズのまま測ると、
        /// 腕を下ろしたときに肩甲骨の間の布が縮んで、背番号が縦長につぶれる。腕を下ろした姿勢（ふだん背中が見える姿勢）にして測る。
        /// </summary>
        /// <param name="suit">バインドポーズのまま立っている役者の上衣。測る間だけ腕と体つきを動かし、元へ戻す。</param>
        internal static List<Vector4> Coords(SkinnedMeshRenderer suit, Animator animator, string buildShape, float topHeight)
        {
            var mesh = suit.sharedMesh;
            var tri = mesh.triangles;
            // バインドポーズでは、どの骨でも「骨の行列×バインド行列」が同じ＝メッシュ空間からワールドへの行列になる
            var toMesh = (suit.bones[0].localToWorldMatrix * mesh.bindposes[0]).inverse * suit.transform.localToWorldMatrix;
            int shape = mesh.blendShapeCount > 0 ? mesh.GetBlendShapeIndex(buildShape) : -1;
            float before = shape >= 0 ? suit.GetBlendShapeWeight(shape) : 0f;

            var turned = new List<(Transform Bone, Quaternion Was)>();
            foreach (var (upper, lower) in new[] { (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm), (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm) })
            {
                Transform u = animator != null ? animator.GetBoneTransform(upper) : null, l = animator != null ? animator.GetBoneTransform(lower) : null;
                if (u == null || l == null) continue;
                turned.Add((u, u.localRotation));
                var along = (l.position - u.position).normalized;
                var side = Vector3.ProjectOnPlane(along, Vector3.up).normalized;
                u.rotation = Quaternion.FromToRotation(along, (Vector3.down + side * ArmsOut).normalized) * u.rotation;
            }

            var scratch = new Mesh();
            Vector2[] Measure(float build)
            {
                if (shape >= 0) suit.SetBlendShapeWeight(shape, build);
                suit.BakeMesh(scratch, true);
                var v = scratch.vertices;
                for (int i = 0; i < v.Length; i++) v[i] = toMesh.MultiplyPoint3x4(v[i]);
                return Unwrap(v, tri, topHeight);
            }
            var slim = Measure(0f);
            var big = shape >= 0 ? Measure(100f) : slim;
            UnityEngine.Object.DestroyImmediate(scratch);
            if (shape >= 0) suit.SetBlendShapeWeight(shape, before);
            foreach (var (bone, was) in turned) bone.localRotation = was;

            var list = new List<Vector4>(slim.Length);
            for (int i = 0; i < slim.Length; i++) list.Add(new Vector4(slim[i].x, slim[i].y, big[i].x, big[i].y));
            return list;
        }
    }
}
