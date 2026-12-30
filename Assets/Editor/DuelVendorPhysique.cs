using UnityEngine;

namespace KokoSim.EditorTools
{
    /// <summary>
    /// 購入素体の体つきを、焼くときに高校生らしく整える（design-18 §3.5.1c）。骨・重み・動きには触らず、胴とズボンの頂点だけを動かす。
    ///
    /// <para>元の形は、腰の後ろが 8cm までえぐれているのに尻が 14cm 出ていて、腰の幅 32cm に対して胸 37cm・肩 43cm。
    /// 体の線がそのまま出るので「逆三角形・腰ほそ・けつプリ」に見えた（オーナー指摘 2026-12-30）。腰まわりは服のたるみのぶん太くし、尻・胸板・肩は薄くする。</para>
    ///
    /// <para>動かし方は高さだけで決まる滑らかな場で、上衣・ズボン・ベルト・バックルに同じ場を当てる＝重なりの順番が変わらず、すき間も開かない。
    /// 法線は場の傾きで回す（取り直すと、展開図の切れ目が角になって面取りに見える）。</para>
    /// </summary>
    internal static class DuelVendorPhysique
    {
        // 高さ[m]（メッシュの座標・Z が上・-Y が前）と、その高さでの倍率。あいだは滑らかにつなぐ
        private static readonly float[] Z = { 0.62f, 0.76f, 0.84f, 0.90f, 0.96f, 1.01f, 1.06f, 1.12f, 1.18f, 1.24f, 1.31f, 1.38f, 1.45f, 1.50f };
        /// <summary>体つきの1案。左右の幅・前・後ろの倍率（<see cref="Z"/> の高さごと）と、肩の丸み・太ももを細くする倍率。</summary>
        internal sealed class Shape { public float[] Wide, Front, Back; public float Deltoid, Thigh; }

        /// <summary>がっしり（見本の「ほどよく」）: 腰のえぐれを埋め、尻と胸板を減らす。</summary>
        internal static readonly Shape Solid = new()
        {
            Wide = new[] { 1.00f, 0.98f, 0.96f, 0.97f, 1.00f, 1.04f, 1.06f, 1.05f, 1.02f, 0.98f, 0.95f, 0.92f, 0.91f, 1.00f },
            Front = new[] { 1.00f, 1.00f, 1.00f, 1.00f, 0.99f, 0.97f, 0.95f, 0.94f, 0.93f, 0.90f, 0.90f, 0.93f, 1.00f, 1.00f },
            Back = new[] { 1.00f, 0.96f, 0.86f, 0.78f, 0.85f, 1.08f, 1.26f, 1.16f, 1.05f, 0.95f, 0.88f, 0.90f, 0.96f, 1.00f },
            Deltoid = 0.88f, Thigh = 0.97f,
        };
        /// <summary>細身: 胴ぜんたいと太ももも細くする。</summary>
        internal static readonly Shape Slender = new()
        {
            Wide = new[] { 1.00f, 0.96f, 0.93f, 0.93f, 0.96f, 0.99f, 1.00f, 0.99f, 0.96f, 0.93f, 0.90f, 0.88f, 0.88f, 1.00f },
            Front = new[] { 1.00f, 0.99f, 0.97f, 0.96f, 0.95f, 0.92f, 0.90f, 0.89f, 0.88f, 0.86f, 0.86f, 0.90f, 0.98f, 1.00f },
            Back = new[] { 1.00f, 0.94f, 0.82f, 0.73f, 0.80f, 1.02f, 1.17f, 1.08f, 0.98f, 0.88f, 0.82f, 0.86f, 0.94f, 1.00f },
            Deltoid = 0.80f, Thigh = 0.90f,
        };
        /// <summary>前と後ろの境目（背骨の通り）と、境目をぼかす幅[m]。</summary>
        private const float SpineY = 0.0f, SoftY = 0.03f;
        internal static float At(float[] knots, float z)
        {
            if (z <= Z[0]) return knots[0]; int n = Z.Length; if (z >= Z[n - 1]) return knots[n - 1];
            int i = 0; while (z > Z[i + 1]) i++;
            float h = Z[i + 1] - Z[i], t = (z - Z[i]) / h;   // 単調な3次（行き過ぎない）
            float d(int k) { if (k <= 0 || k >= n - 1) return 0f; float a = (knots[k] - knots[k - 1]) / (Z[k] - Z[k - 1]), b = (knots[k + 1] - knots[k]) / (Z[k + 1] - Z[k]); return a * b <= 0f ? 0f : 2f * a * b / (a + b); }
            float t2 = t * t, t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * knots[i] + (t3 - 2f * t2 + t) * h * d(i) + (-2f * t3 + 3f * t2) * knots[i + 1] + (t3 - t2) * h * d(i + 1);
        }

        /// <summary>胴の1点の行き先。</summary>
        internal static Vector3 Torso(Vector3 p, Shape shape)
        {
            float K(float[] k) => At(k, p.z);
            float back = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-SoftY, SoftY, p.y - SpineY));
            return new Vector3(p.x * K(shape.Wide), SpineY + (p.y - SpineY) * Mathf.Lerp(K(shape.Front), K(shape.Back), back), p.z);
        }

        /// <summary>メッシュを細身に直し、「がっしり」との差をブレンドシェイプで持たせる。</summary>
        internal static string Apply(Mesh mesh, SkinnedMeshRenderer smr, Animator anim)
        {
            if (smr == null || anim == null || !anim.isHuman || mesh.boneWeights.Length != mesh.vertexCount) return "体つき=SKIP（スキン情報なし）";
            var (slimV, slimN, far) = Deform(mesh, smr, anim, Slender); var (solidV, solidN, _) = Deform(mesh, smr, anim, Solid);
            var dv = new Vector3[slimV.Length]; var dn = new Vector3[slimV.Length]; for (int i = 0; i < dv.Length; i++) { dv[i] = solidV[i] - slimV[i]; dn[i] = solidN[i] - slimN[i]; }
            mesh.vertices = slimV; mesh.normals = slimN; mesh.AddBlendShapeFrame(KokoSim.Unity.Match.DuelStageRig.BuildShape, 100f, dv, dn, null); mesh.RecalculateBounds();
            return $"体つき=細身（最大 {far * 100f:F1}cm）＋がっしりとの差";
        }

        /// <summary>胴（と肩・太もも）の頂点を動かした後の場所と法線。mesh は書き換えない。</summary>
        internal static (Vector3[] V, Vector3[] N, float Far) Deform(Mesh mesh, SkinnedMeshRenderer smr, Animator anim, Shape shape)
        {
            var bw = mesh.boneWeights; var bind = mesh.bindposes; var v = mesh.vertices; var nrm = mesh.normals;
            var arm = new bool[bind.Length]; var upper = new int[] { -1, -1 }; var a0 = new Vector3[2]; var a1 = new Vector3[2];
            for (int s = 0; s < 2; s++)
            {
                var ua = anim.GetBoneTransform(s == 0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm); var la = anim.GetBoneTransform(s == 0 ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                for (int b = 0; b < smr.bones.Length && b < arm.Length; b++)
                {
                    if (smr.bones[b] == null) continue; if (smr.bones[b] == ua || smr.bones[b].IsChildOf(ua)) arm[b] = true;
                    if (smr.bones[b] == ua) { upper[s] = b; a0[s] = bind[b].inverse.MultiplyPoint3x4(Vector3.zero); }
                    if (smr.bones[b] == la) a1[s] = bind[b].inverse.MultiplyPoint3x4(Vector3.zero);
                }
            }
            var h0 = new Vector3[2]; var h1 = new Vector3[2]; bool legs = true;   // 太ももの軸（骨の付け根→ひざ）
            for (int s = 0; s < 2; s++)
            {
                int up = System.Array.IndexOf(smr.bones, anim.GetBoneTransform(s == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg)), lo = System.Array.IndexOf(smr.bones, anim.GetBoneTransform(s == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg));
                if (up < 0 || lo < 0) { legs = false; break; }
                h0[s] = bind[up].inverse.MultiplyPoint3x4(Vector3.zero); h1[s] = bind[lo].inverse.MultiplyPoint3x4(Vector3.zero);
            }
            float far = 0f;
            for (int i = 0; i < v.Length; i++)
            {
                var w = bw[i]; float inArm = (arm[w.boneIndex0] ? w.weight0 : 0f) + (arm[w.boneIndex1] ? w.weight1 : 0f) + (arm[w.boneIndex2] ? w.weight2 : 0f) + (arm[w.boneIndex3] ? w.weight3 : 0f);
                int s = v[i].x < 0f ? 0 : 1; if (upper[s] >= 0 && Mathf.Sign(a0[s].x) != Mathf.Sign(v[i].x)) s = 1 - s;
                Vector3 Move(Vector3 p)
                {
                    var q = Torso(p, shape);
                    if (legs)
                    {
                        // 太ももは脚の軸のまわりで細くする（左右の幅で縮めると、骨は動かないので脚が内へずれる）
                        int g = Mathf.Sign(h0[0].x) == Mathf.Sign(p.x) ? 0 : 1; var u = (h1[g] - h0[g]).normalized; var foot = h0[g] + u * Vector3.Dot(q - h0[g], u);
                        float on = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.86f, 0.74f, p.z)) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.44f, 0.56f, p.z)) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.03f, Mathf.Abs(p.x)));
                        q = Vector3.Lerp(q, foot + (q - foot) * shape.Thigh, on);
                    }
                    if (inArm > 0f)
                    {
                        // 肩の付け根は胴と一緒に内へ寄らない（骨は動かないので、腕の筒は軸のまわりで細くするだけ）
                        var r = p; if (upper[s] >= 0 && (a1[s] - a0[s]).sqrMagnitude > 1e-6f)
                        {
                            var u = (a1[s] - a0[s]).normalized; float along = Vector3.Dot(p - a0[s], u), t = along / (a1[s] - a0[s]).magnitude; var foot = a0[s] + u * along;
                            r = foot + (p - foot) * Mathf.Lerp(shape.Deltoid, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 0.55f, t)));
                        }
                        q = Vector3.Lerp(q, r, inArm);
                    }
                    return q;
                }
                var p0 = v[i]; var to = Move(p0); const float e = 0.002f;
                Vector3 dx = (Move(p0 + Vector3.right * e) - to) / e, dy = (Move(p0 + Vector3.up * e) - to) / e, dz = (Move(p0 + Vector3.forward * e) - to) / e;
                var n = nrm[i]; var m = Vector3.Cross(dy, dz) * n.x + Vector3.Cross(dz, dx) * n.y + Vector3.Cross(dx, dy) * n.z;   // 逆転置
                if (m.sqrMagnitude > 1e-8f) nrm[i] = m.normalized;
                far = Mathf.Max(far, Vector3.Distance(to, p0)); v[i] = to;
            }
            return (v, nrm, far);
        }
    }
}
