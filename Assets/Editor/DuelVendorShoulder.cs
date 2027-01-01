using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.EditorTools
{
    /// <summary>
    /// 肩の付け根の布（design-18 §3.5.1d・オーナー指摘 2027-01-01「肩の先に腕が生えて、この中で動いてるように見える」）。
    ///
    /// <para>① 素材の上衣には袖ぐりに溝が彫ってあり、腕を動かすと輪のような段になって、腕が別の部品に見える → 溝をならす。
    /// ② 付け根の布が二の腕の骨に直に付いているので、腕が軸のまわりに回ると雑巾のように絞られる → 付け根に近い布ほど、
    /// 二の腕の付け根にあるひねり用の骨（<c>ArmRoll</c>）へ付け替える。この骨は実行時に腕のねじれだけを戻す
    /// （<c>DuelStageRig.Sleeves.cs</c>）＝付け根の布は腕の向きには付いていくが、絞られない。</para>
    ///
    /// <para>骨を回さなければ <c>ArmRoll</c> は二の腕と一体で動く＝②は、回す処理の無い所では見た目を変えない。</para>
    /// </summary>
    internal static class DuelVendorShoulder
    {
        /// <summary>ひねり用の骨が受け持つ割合は、二の腕の長さのこの割合から先で減り始め、ここで0になる（ひじの布は今までどおり二の腕に付く）。</summary>
        internal const float RollFull = 0.25f, RollNone = 0.95f;

        /// <summary>付け根からの距離（二の腕の長さを1とする）→ 腕に付いている分のうち、ひねり用の骨が受け持つ割合。</summary>
        internal static float RollShare(float along) => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RollFull, RollNone, along));

        internal static string Apply(Mesh mesh, SkinnedMeshRenderer smr, Animator anim)
        {
            if (smr == null || anim == null || !anim.isHuman || mesh.boneWeights.Length != mesh.vertexCount) return "肩の付け根=SKIP（スキン情報なし）";
            var v = mesh.vertices; var bw = mesh.boneWeights; var bind = mesh.bindposes; var bones = smr.bones;
            var (of, pos) = Weld(v);
            var w = new float[pos.Length][];
            for (int i = 0; i < v.Length; i++) w[of[i]] ??= Spread(bw[i], bones.Length);

            int arms = 0;
            foreach (bool left in new[] { true, false })
            {
                var upper = anim.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                int iu = System.Array.IndexOf(bones, upper), il = System.Array.IndexOf(bones, anim.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm));
                int roll = System.Array.FindIndex(bones, b => b != null && b.parent == upper && b.name.EndsWith("Roll"));
                if (iu < 0 || il < 0 || roll < 0) continue;
                Vector3 root = bind[iu].inverse.MultiplyPoint3x4(Vector3.zero), elbow = bind[il].inverse.MultiplyPoint3x4(Vector3.zero);
                float length = Vector3.Distance(root, elbow); var axis = (elbow - root) / length;
                for (int i = 0; i < pos.Length; i++)
                {
                    float held = w[i][iu] + w[i][roll]; if (held <= 0f) continue;
                    float share = RollShare(Vector3.Dot(pos[i] - root, axis) / length);
                    w[i][roll] = held * share; w[i][iu] = held * (1f - share);
                }
                arms++;
            }
            for (int i = 0; i < v.Length; i++) bw[i] = Gather(w[of[i]]);
            mesh.boneWeights = bw;
            return "肩の付け根=" + arms + "本";
        }

        /// <summary>同じ場所の頂点（UVの継ぎ目で分かれている）を1点とみなす＝付き方が食い違って継ぎ目が裂けるのを防ぐ。</summary>
        internal static (int[] Of, Vector3[] Pos) Weld(Vector3[] v)
        {
            var id = new Dictionary<Vector3Int, int>(); var of = new int[v.Length]; var pos = new List<Vector3>();
            for (int i = 0; i < v.Length; i++)
            {
                var key = Vector3Int.RoundToInt(v[i] * 1e4f);
                if (!id.TryGetValue(key, out int k)) { id[key] = k = pos.Count; pos.Add(v[i]); }
                of[i] = k;
            }
            return (of, pos.ToArray());
        }

        private static HashSet<int>[] Neighbours(Mesh mesh, int[] of, int count)
        {
            var near = new HashSet<int>[count]; for (int i = 0; i < count; i++) near[i] = new HashSet<int>();
            var t = mesh.triangles;
            for (int i = 0; i < t.Length; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = of[t[i + e]], b = of[t[i + (e + 1) % 3]];
                    if (a != b) { near[a].Add(b); near[b].Add(a); }
                }
            return near;
        }

        /// <summary>袖ぐりの溝をならす範囲（肩の関節から）[m]と、形・光の向きをならす回数。</summary>
        private const float SeamReachM = 0.11f, SeamFadeM = 0.04f;
        private const int ShapeRounds = 24, NormalRounds = 16;

        /// <summary>
        /// 素材の上衣は、袖ぐりに溝が彫ってある。腕を動かすと溝が深い影になり、袖が別の筒に見えるので、そこだけならす。
        /// 形は、ならした分を1回おきに戻す（戻さないと肩が細る）。点は面に直角にだけ動かす＝布が面に沿ってずれると、縞の太さが乱れる。
        /// 縞は、ならした後の形の上で引く（<see cref="DuelVendorRegionBaker"/> の順番）。
        /// </summary>
        internal static string SmoothSeam(Mesh mesh, SkinnedMeshRenderer smr, Animator anim)
        {
            if (smr == null || anim == null || !anim.isHuman) return "袖ぐり=SKIP（Humanoidでない）";
            var roots = new List<Vector3>();
            foreach (var bone in new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm })
            {
                int b = System.Array.IndexOf(smr.bones, anim.GetBoneTransform(bone));
                if (b >= 0) roots.Add(mesh.bindposes[b].inverse.MultiplyPoint3x4(Vector3.zero));
            }
            var (of, pos) = Weld(mesh.vertices); var near = Neighbours(mesh, of, pos.Length);
            float far = SmoothSurface(mesh, of, pos, near, roots);
            return $"袖ぐりをならした（最大 {far * 100f:F1}cm）";
        }

        private static float SmoothSurface(Mesh mesh, int[] of, Vector3[] pos, HashSet<int>[] near, List<Vector3> roots)
        {
            var v = mesh.vertices; var n = mesh.normals;
            var amount = new float[pos.Length]; var normal = new Vector3[pos.Length];
            for (int i = 0; i < v.Length; i++) normal[of[i]] += n[i];
            for (int i = 0; i < pos.Length; i++)
            {
                normal[i].Normalize();
                foreach (var root in roots) amount[i] = Mathf.Max(amount[i], near[i].Count == 0 ? 0f : Mathf.Clamp01((SeamReachM + SeamFadeM - Vector3.Distance(pos[i], root)) / SeamFadeM));
            }
            var moved = (Vector3[])pos.Clone(); var first = (Vector3[])normal.Clone(); float far = 0f;
            for (int round = 0; round < ShapeRounds * 2; round++) moved = Relax(moved, near, amount, round % 2 == 0 ? 0.5f : -0.52f);
            for (int round = 0; round < NormalRounds; round++) normal = Relax(normal, near, amount, 0.6f);
            for (int i = 0; i < v.Length; i++)
            {
                if (amount[of[i]] <= 0f) continue;
                var shift = Vector3.Project(moved[of[i]] - pos[of[i]], first[of[i]]); far = Mathf.Max(far, shift.magnitude);
                v[i] += shift; n[i] = Vector3.Slerp(n[i], normal[of[i]].normalized, amount[of[i]]);
            }
            mesh.vertices = v; mesh.normals = n; mesh.RecalculateBounds();
            return far;
        }

        private static Vector3[] Relax(Vector3[] p, HashSet<int>[] near, float[] amount, float step)
        {
            var next = new Vector3[p.Length];
            for (int i = 0; i < p.Length; i++)
            {
                next[i] = p[i]; if (amount[i] <= 0f) continue;
                var mean = Vector3.zero; foreach (int j in near[i]) mean += p[j];
                next[i] = Vector3.LerpUnclamped(p[i], mean / near[i].Count, step * amount[i]);
            }
            return next;
        }

        private static float[] Spread(BoneWeight b, int bones)
        {
            var w = new float[bones];
            w[b.boneIndex0] += b.weight0; w[b.boneIndex1] += b.weight1; w[b.boneIndex2] += b.weight2; w[b.boneIndex3] += b.weight3;
            return w;
        }

        /// <summary>重い順に4本へ絞り、合計を1にそろえる。</summary>
        private static BoneWeight Gather(float[] w)
        {
            var top = new int[4]; var used = new bool[w.Length]; float sum = 0f;
            for (int k = 0; k < 4; k++)
            {
                int best = 0; float most = -1f;
                for (int b = 0; b < w.Length; b++) if (!used[b] && w[b] > most) { most = w[b]; best = b; }
                used[best] = true; top[k] = best; sum += w[best];
            }
            return new BoneWeight
            {
                boneIndex0 = top[0], weight0 = w[top[0]] / sum, boneIndex1 = top[1], weight1 = w[top[1]] / sum,
                boneIndex2 = top[2], weight2 = w[top[2]] / sum, boneIndex3 = top[3], weight3 = w[top[3]] / sum,
            };
        }
    }
}
