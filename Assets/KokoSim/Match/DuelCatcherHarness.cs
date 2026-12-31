using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 捕手のプロテクターを背中で留めるベルト（issue #3558）。両肩から背中の真ん中へ寄せて1本にし、腰のベルトにつないで脇から前へ回す
    /// （Y字。オーナーが X字・X字と背中の当て・Y字の見本から選んだ・2026-12-31）。
    /// 固定の位置に棒を置くと体に埋もれるので、上衣の面へ外から線を下ろして貼り付く帯のメッシュを作り、当たった所の骨の重みと
    /// 体つきの差（<see cref="DuelStageRig.BuildShape"/>）をそのまま写す＝しゃがんでも投げても、体つきが違っても背中から離れない。
    /// </summary>
    public static class DuelCatcherHarness
    {
        /// <summary>帯の幅・厚み・面から浮かせる量[m]。</summary>
        private const float Width = 0.040f, Thick = 0.007f, Lift = 0.003f;
        /// <summary>作る部品の名前。</summary>
        public const string PartName = "chest-harness";
        private const int Samples = 48;

        // 道の通り所。前の端はプロテクターの肩当てと胴の下へ隠す。x=肩幅の半分を1・y=腰0〜首の付け根1・z=前が正[m]。右の帯（左は裏返す）
        private static readonly Vector3[] ShoulderToCenter =
        {
            new(0.88f, 0.74f, 0.14f), new(0.84f, 0.86f, 0.12f), new(0.74f, 0.97f, 0.06f), new(0.62f, 1.02f, -0.02f), new(0.49f, 0.93f, -0.14f), new(0.22f, 0.76f, -0.16f), new(0f, 0.66f, -0.16f),
        };
        private static readonly Vector3[] CenterDown = { new(0f, 0.70f, -0.16f), new(0f, 0.55f, -0.16f), new(0f, 0.36f, -0.16f) };
        private static readonly Vector3[] Waist =
        {
            new(0.45f, 0.34f, 0.16f), new(0.78f, 0.34f, 0.10f), new(0.90f, 0.35f, 0f), new(0.72f, 0.36f, -0.09f), new(0.36f, 0.36f, -0.15f), new(0f, 0.36f, -0.16f),
            new(-0.36f, 0.36f, -0.15f), new(-0.72f, 0.36f, -0.09f), new(-0.90f, 0.35f, 0f), new(-0.78f, 0.34f, 0.10f), new(-0.45f, 0.34f, 0.16f),
        };

        /// <summary>上衣の描画部品 <paramref name="body"/> に貼り付くベルトを作って返す。骨や面が読めないときは null。</summary>
        public static GameObject Attach(SkinnedMeshRenderer body, Animator an, Material mat)
        {
            var mesh = Build(body, an); if (mesh == null) return null;
            var go = new GameObject(PartName) { layer = body.gameObject.layer }; go.transform.SetParent(body.transform.parent, false);
            go.transform.localPosition = body.transform.localPosition; go.transform.localRotation = body.transform.localRotation; go.transform.localScale = body.transform.localScale;
            var smr = go.AddComponent<SkinnedMeshRenderer>(); smr.sharedMesh = mesh; smr.bones = body.bones; smr.rootBone = body.rootBone; smr.sharedMaterial = mat;
            smr.updateWhenOffscreen = body.updateWhenOffscreen; smr.localBounds = body.localBounds; smr.shadowCastingMode = body.shadowCastingMode; smr.receiveShadows = body.receiveShadows;
            for (int i = 0; i < mesh.blendShapeCount; i++) { int j = body.sharedMesh.GetBlendShapeIndex(mesh.GetBlendShapeName(i)); if (j >= 0) smr.SetBlendShapeWeight(i, body.GetBlendShapeWeight(j)); }
            return go;
        }

        /// <summary>いちばん多くの胴の面を持つ描画部品（上衣）を選ぶ。</summary>
        public static SkinnedMeshRenderer FindTorso(GameObject go, Animator an)
        {
            SkinnedMeshRenderer best = null; int most = 0;
            foreach (var s in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (s.name == PartName || s.sharedMesh == null || !s.enabled || !s.gameObject.activeInHierarchy || !s.sharedMesh.isReadable) continue;
                var torso = TorsoBones(s, an, upperOnly: true); int n = 0; foreach (var w in s.sharedMesh.boneWeights) if (w.boneIndex0 < torso.Length && torso[w.boneIndex0]) n++;
                if (n > most) { most = n; best = s; }
            }
            return best;
        }

        private static bool[] TorsoBones(SkinnedMeshRenderer s, Animator an, bool upperOnly)
        {
            var human = new Dictionary<Transform, HumanBodyBones>();
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++) { var t = an.GetBoneTransform((HumanBodyBones)i); if (t != null) human[t] = (HumanBodyBones)i; }
            var ok = new bool[s.bones.Length];
            for (int i = 0; i < ok.Length; i++)
            {
                var t = s.bones[i]; HumanBodyBones h = default; while (t != null && !human.TryGetValue(t, out h)) t = t.parent; if (t == null) continue;
                ok[i] = h is HumanBodyBones.Spine or HumanBodyBones.Chest or HumanBodyBones.UpperChest or HumanBodyBones.LeftShoulder or HumanBodyBones.RightShoulder or HumanBodyBones.Neck || !upperOnly && h == HumanBodyBones.Hips;
            }
            return ok;
        }

        private struct Hit { public Vector3 P; public int A, B, C; public float U, V; public bool Ok; }

        private sealed class Ctx
        {
            public Vector3[] V, Dv; public BoneWeight[] W; public List<int> Tri = new(); public Vector3 Hips, Up, Right, Front; public float H, Half, M;   // M = メッシュの長さ/m
            public readonly List<Vector3> P = new(), D = new(); public readonly List<Vector2> Uv = new();   // Uv.x: 1=外の面 0=体の側
             public readonly List<BoneWeight> Bw = new(); public readonly List<int> I = new();
            public Vector3 At(Vector3 q) => Hips + Right * (q.x * Half) + Up * (q.y * H) + Front * (q.z * M);
            /// <summary>その点を向く線の内側の端（背骨の上の点）。肩より上は胸の高さから外へ向ける。</summary>
            public Vector3 Inner(Vector3 p) => Hips + Up * Mathf.Min(Vector3.Dot(p - Hips, Up), 0.80f * H);
        }

        private static Mesh Build(SkinnedMeshRenderer body, Animator an)
        {
            var src = body != null ? body.sharedMesh : null; if (src == null || !src.isReadable) return null;
            var bind = src.bindposes; Vector3 Joint(HumanBodyBones b) { int i = System.Array.IndexOf(body.bones, an.GetBoneTransform(b)); return i < 0 ? Vector3.positiveInfinity : (Vector3)bind[i].inverse.GetColumn(3); }
            var hips = Joint(HumanBodyBones.Hips); var neck = Joint(HumanBodyBones.Neck); var la = Joint(HumanBodyBones.LeftUpperArm); var ra = Joint(HumanBodyBones.RightUpperArm);
            if (float.IsInfinity(hips.x + neck.x + la.x + ra.x)) return null;
            var c = new Ctx { V = src.vertices, W = src.boneWeights, Hips = hips, H = (neck - hips).magnitude, Up = (neck - hips).normalized };
            var r = ra - la; c.Half = r.magnitude * 0.5f; r -= Vector3.Dot(r, c.Up) * c.Up; c.Right = r.normalized; c.Front = Vector3.Cross(c.Right, c.Up).normalized;
            int hb = System.Array.IndexOf(body.bones, an.GetBoneTransform(HumanBodyBones.Hips)); c.M = 1f / Mathf.Max(1e-5f, (body.bones[hb].localToWorldMatrix * bind[hb]).lossyScale.x);
            if (Vector3.Dot(Vector3.Cross(c.Right, c.Up), ToeDir(body, an, bind)) < 0f) c.Front = -c.Front;   // 前はつま先の側
            var torso = TorsoBones(body, an, upperOnly: false); var tri = src.triangles;
            float On(int i) { var w = c.W[i]; return (torso[w.boneIndex0] ? w.weight0 : 0f) + (torso[w.boneIndex1] ? w.weight1 : 0f) + (torso[w.boneIndex2] ? w.weight2 : 0f) + (torso[w.boneIndex3] ? w.weight3 : 0f); }
            for (int t = 0; t < tri.Length; t += 3) if (On(tri[t]) > 0.35f && On(tri[t + 1]) > 0.35f && On(tri[t + 2]) > 0.35f) { c.Tri.Add(tri[t]); c.Tri.Add(tri[t + 1]); c.Tri.Add(tri[t + 2]); }
            int shape = src.GetBlendShapeIndex(DuelStageRig.BuildShape); if (shape >= 0) { c.Dv = new Vector3[c.V.Length]; src.GetBlendShapeFrameVertices(shape, src.GetBlendShapeFrameCount(shape) - 1, c.Dv, null, null); }

            // 重なる所は少しずつ浮かせる（同じ面に置くとちらつく）
            Strap(c, ShoulderToCenter, 1f, 0f); Strap(c, ShoulderToCenter, -1f, 0.001f); Strap(c, CenterDown, 1f, 0.002f); Strap(c, Waist, 1f, 0f);
            if (c.P.Count == 0) return null;
            var m = new Mesh { name = "catcher-harness" }; m.SetVertices(c.P); m.SetUVs(0, c.Uv); m.boneWeights = c.Bw.ToArray(); m.bindposes = bind; m.SetTriangles(c.I, 0); m.RecalculateNormals(); m.RecalculateBounds();
            if (c.Dv != null) m.AddBlendShapeFrame(DuelStageRig.BuildShape, 100f, c.D.ToArray(), null, null);
            return m;
        }

        private static Vector3 ToeDir(SkinnedMeshRenderer body, Animator an, Matrix4x4[] bind)
        {
            foreach (var (a, b) in new[] { (HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes), (HumanBodyBones.RightFoot, HumanBodyBones.RightToes) })
            {
                int i = System.Array.IndexOf(body.bones, an.GetBoneTransform(a)), j = System.Array.IndexOf(body.bones, an.GetBoneTransform(b));
                if (i >= 0 && j >= 0) return (Vector3)(bind[j].inverse.GetColumn(3) - bind[i].inverse.GetColumn(3));
            }
            return Vector3.zero;
        }

        /// <summary>点 p を通る線を外から内へ下ろし、いちばん外の面に当てる。</summary>
        private static Hit Project(Ctx c, Vector3 p)
        {
            var o = c.Inner(p); var d = (p - o).normalized; var h = new Hit(); float best = 0f;
            for (int t = 0; t < c.Tri.Count; t += 3)
            {
                Vector3 a = c.V[c.Tri[t]], e1 = c.V[c.Tri[t + 1]] - a, e2 = c.V[c.Tri[t + 2]] - a, q = Vector3.Cross(d, e2); float det = Vector3.Dot(e1, q); if (det > -1e-12f && det < 1e-12f) continue;
                var s = o - a; float u = Vector3.Dot(s, q) / det; if (u < 0f || u > 1f) continue; var k = Vector3.Cross(s, e1); float v = Vector3.Dot(d, k) / det; if (v < 0f || u + v > 1f) continue;
                float dist = Vector3.Dot(e2, k) / det; if (dist <= best) continue;
                best = dist; h = new Hit { P = o + d * dist, A = c.Tri[t], B = c.Tri[t + 1], C = c.Tri[t + 2], U = u, V = v, Ok = true };
            }
            return h;
        }

        private static BoneWeight Blend(Ctx c, Hit h)
        {
            var sum = new Dictionary<int, float>(); void Add(BoneWeight w, float k) { void One(int b, float x) { if (x > 0f) sum[b] = (sum.TryGetValue(b, out var y) ? y : 0f) + x * k; } One(w.boneIndex0, w.weight0); One(w.boneIndex1, w.weight1); One(w.boneIndex2, w.weight2); One(w.boneIndex3, w.weight3); }
            Add(c.W[h.A], 1f - h.U - h.V); Add(c.W[h.B], h.U); Add(c.W[h.C], h.V);
            var l = new List<KeyValuePair<int, float>>(sum); l.Sort((x, y) => y.Value.CompareTo(x.Value)); float tot = 0f; for (int i = 0; i < l.Count && i < 4; i++) tot += l[i].Value;
            var r = new BoneWeight(); if (l.Count > 0) { r.boneIndex0 = l[0].Key; r.weight0 = l[0].Value / tot; } if (l.Count > 1) { r.boneIndex1 = l[1].Key; r.weight1 = l[1].Value / tot; } if (l.Count > 2) { r.boneIndex2 = l[2].Key; r.weight2 = l[2].Value / tot; } if (l.Count > 3) { r.boneIndex3 = l[3].Key; r.weight3 = l[3].Value / tot; }
            return r;
        }

        private static int Put(Ctx c, Hit h, Vector3 at, float outer) { c.P.Add(at); c.Uv.Add(new Vector2(outer, 0f)); c.Bw.Add(Blend(c, h)); c.D.Add(c.Dv == null ? Vector3.zero : c.Dv[h.A] * (1f - h.U - h.V) + c.Dv[h.B] * h.U + c.Dv[h.C] * h.V); return c.P.Count - 1; }

        private static void Strap(Ctx c, Vector3[] path, float side, float over)
        {
            var mid = new List<Vector3>();
            for (int i = 0; i < Samples; i++)
            {
                float s = (path.Length - 1) * (float)i / (Samples - 1); int k = Mathf.Min((int)s, path.Length - 2); float f = s - k; Vector3 G(int j) { var q = path[Mathf.Clamp(j, 0, path.Length - 1)]; q.x *= side; return c.At(q); }
                Vector3 a = G(k - 1), b = G(k), d = G(k + 1), e = G(k + 2); var p = 0.5f * (2f * b + (d - a) * f + (2f * a - 5f * b + 4f * d - e) * f * f + (3f * b - a - 3f * d + e) * f * f * f);
                var h = Project(c, p); if (h.Ok) mid.Add(h.P);
            }
            Ribbon(c, mid, Width * c.M, over * c.M);
        }

        private static void Ribbon(Ctx c, List<Vector3> mid, float width, float over)
        {
            int n = mid.Count; if (n < 3) return; var rows = new Hit[n, 3]; var dist = new float[n, 3]; var dir = new Vector3[n, 3]; var org = new Vector3[n, 3];
            for (int i = 0; i < n; i++)
            {
                var tan = (mid[Mathf.Min(i + 1, n - 1)] - mid[Mathf.Max(i - 1, 0)]).normalized; var outN = (mid[i] - c.Inner(mid[i])).normalized; var bi = Vector3.Cross(outN, tan).normalized;
                for (int j = 0; j < 3; j++)
                {
                    var p = mid[i] + bi * (width * 0.5f * (j - 1)); var h = Project(c, p); if (!h.Ok) h = Project(c, mid[i]); rows[i, j] = h; org[i, j] = c.Inner(p); dir[i, j] = (p - org[i, j]).normalized; dist[i, j] = (h.P - org[i, j]).magnitude;
                }
            }
            // 帯は張っているので、背骨の溝のようなへこみには沈まない（両隣の平均より内へ入らない）
            for (int pass = 0; pass < 12; pass++) for (int j = 0; j < 3; j++) for (int i = 1; i < n - 1; i++) dist[i, j] = Mathf.Max(dist[i, j], (dist[i - 1, j] + dist[i + 1, j]) * 0.5f);
            for (int i = 0; i < n; i++) dist[i, 1] = Mathf.Max(dist[i, 1], (dist[i, 0] + dist[i, 2]) * 0.5f);
            var top = new int[n, 3]; var low = new int[n, 3]; float lift = Lift * c.M + over, th = Thick * c.M;
            for (int i = 0; i < n; i++) for (int j = 0; j < 3; j++) { top[i, j] = Put(c, rows[i, j], org[i, j] + dir[i, j] * (dist[i, j] + lift + th), 1f); low[i, j] = Put(c, rows[i, j], org[i, j] + dir[i, j] * (dist[i, j] - 0.004f * c.M), 0f); }
            for (int i = 0; i + 1 < n; i++)
            {
                for (int j = 0; j < 2; j++) Quad(c, top[i, j], top[i, j + 1], top[i + 1, j + 1], top[i + 1, j], dir[i, 1]);
                Side(c, top[i, 0], top[i + 1, 0], low[i + 1, 0], low[i, 0], top[i, 0], top[i, 2]); Side(c, top[i, 2], top[i + 1, 2], low[i + 1, 2], low[i, 2], top[i, 2], top[i, 0]);
            }
        }

        private static int Copy(Ctx c, int i) { c.P.Add(c.P[i]); c.Uv.Add(c.Uv[i]); c.Bw.Add(c.Bw[i]); c.D.Add(c.D[i]); return c.P.Count - 1; }
        private static void Side(Ctx c, int a, int b, int d, int e, int near, int far) => Quad(c, Copy(c, a), Copy(c, b), Copy(c, d), Copy(c, e), c.P[near] - c.P[far]);

        private static void Quad(Ctx c, int a, int b, int d, int e, Vector3 outward)
        {
            bool flip = Vector3.Dot(Vector3.Cross(c.P[b] - c.P[a], c.P[d] - c.P[a]), outward) < 0f;
            if (flip) { c.I.Add(a); c.I.Add(d); c.I.Add(b); c.I.Add(a); c.I.Add(e); c.I.Add(d); } else { c.I.Add(a); c.I.Add(b); c.I.Add(d); c.I.Add(a); c.I.Add(d); c.I.Add(e); }
        }
    }
}
