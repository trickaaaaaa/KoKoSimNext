using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 捕手の防具（胸プロテクター・レガース）が体に沿っているかの実測（issue #1791）。
    /// 立った姿勢・歩く姿勢・しゃがんだ姿勢（対決ビュー）で同じ式を当てて並べる＝姿勢で崩れるかを数字で見る。
    /// 表示専用。決定論・engine には触れない。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>胸プロテクターの裏面が上衣の胸の面より前へ離れている量[m]。測れなければ null。</summary>
        internal readonly struct ChestGearGap
        {
            public readonly float GapM;          // 防具の裏面（最後方）−上衣の前面（最前方）。正＝浮いている
            public readonly float LeanDeg;       // 背骨の前傾角
            public ChestGearGap(float gap, float lean) { GapM = gap; LeanDeg = lean; }
        }

        /// <summary>レガースの1本ぶんの実測。</summary>
        internal readonly struct LegGuardMeasure
        {
            public readonly bool Present;          // メッシュがあり、描かれる状態か
            public readonly float FrontGapM;       // 防具の前面−ズボンの前面（脛の前向きに沿って）。正＝ズボンより前へ出て見える
            public readonly float BackGapM;        // 防具の背面−ズボンの前面。負が深い＝ズボンの中に埋まっている
            public readonly float OffsetDeg;       // 防具の置かれた向きと体の前との開き（脛の軸まわり・度）
            public readonly float TMin, TMax;      // 防具が脛の軸（膝=0・足首=1）のどこにあるか
            public LegGuardMeasure(bool present, float front, float back, float offsetDeg, float tMin, float tMax)
            { Present = present; FrontGapM = front; BackGapM = back; OffsetDeg = offsetDeg; TMin = tMin; TMax = tMax; }
        }

        private static readonly List<Vector3> DiagVerts = new();

        private static bool BakeWorld(SkinnedMeshRenderer smr, Mesh scratch, List<Vector3> world)
        {
            world.Clear();
            if (smr == null || !smr.enabled || smr.sharedMesh == null || !smr.gameObject.activeInHierarchy) return false;
            smr.BakeMesh(scratch, true);
            var t = smr.transform;
            var m = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
            scratch.GetVertices(DiagVerts);
            foreach (var v in DiagVerts) world.Add(m.MultiplyPoint3x4(v));
            return true;
        }

        /// <summary>体の枠（上・右・前）を肩と背骨から作る。立っても倒れていても同じ式で前が決まる。</summary>
        private static bool BodyFrame(Animator an, out Vector3 up, out Vector3 right, out Vector3 front)
        {
            up = right = front = Vector3.zero;
            var hips = an.GetBoneTransform(HumanBodyBones.Hips);
            var neck = an.GetBoneTransform(HumanBodyBones.Neck) ?? an.GetBoneTransform(HumanBodyBones.Head);
            var ls = an.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var rs = an.GetBoneTransform(HumanBodyBones.RightUpperArm);
            if (hips == null || neck == null || ls == null || rs == null) return false;
            up = (neck.position - hips.position).normalized;
            right = rs.position - ls.position;
            right = (right - Vector3.Dot(right, up) * up).normalized;
            front = Vector3.Cross(right, up).normalized;
            return up.sqrMagnitude > 0.5f && right.sqrMagnitude > 0.5f;
        }

        /// <summary>胸プロテクターと上衣の胸の面との前後の距離。</summary>
        internal ChestGearGap? MeasureChestGear()
        {
            if (_catcher == null || _catcher.Go == null || _cChestMount == null) return null;
            var mf = _cChestMount.GetComponentInChildren<MeshFilter>();
            var mr = mf != null ? mf.GetComponent<MeshRenderer>() : null;
            if (mf == null || mr == null || !mr.enabled || !mr.gameObject.activeInHierarchy) return null;
            if (!BodyFrame(_catcher.Animator, out var up, out var right, out var front)) return null;

            var center = mr.bounds.center;
            bool InWindow(Vector3 w, float halfX, float halfY)
            {
                var p = w - center;
                return Mathf.Abs(Vector3.Dot(p, right)) < halfX && Mathf.Abs(Vector3.Dot(p, up)) < halfY;
            }

            float torsoFront = float.NegativeInfinity;
            var scratch = new Mesh();
            var world = new List<Vector3>();
            foreach (var smr in _catcher.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!BakeWorld(smr, scratch, world)) continue;
                foreach (var w in world)
                    if (InWindow(w, 0.10f, 0.10f)) torsoFront = Mathf.Max(torsoFront, Vector3.Dot(w, front));
            }
            Object.Destroy(scratch);
            if (float.IsNegativeInfinity(torsoFront)) return null;

            float gearBack = float.PositiveInfinity;
            var gm = mf.sharedMesh;
            var l2w = mf.transform.localToWorldMatrix;
            foreach (var v in gm.vertices)
            {
                var w = l2w.MultiplyPoint3x4(v);
                if (InWindow(w, 0.10f, 0.10f)) gearBack = Mathf.Min(gearBack, Vector3.Dot(w, front));
            }
            if (float.IsPositiveInfinity(gearBack)) return null;

            var spine = up;
            var hspine = new Vector3(spine.x, 0f, spine.z);
            float lean = Mathf.Atan2(hspine.magnitude, spine.y) * Mathf.Rad2Deg;
            return new ChestGearGap(gearBack - torsoFront, lean);
        }

        /// <summary>検査用: 捕手に収録を流して、その秒の形で止める。idle=しゃがんだ構え・run=走り。</summary>
        internal bool PoseCatcherForTest(string clipName, float seconds, float build)
        {
            var clip = clipName == "idle" ? _catcher.IdleClip : LoadClip(clipName == "run" ? LocoLadder[1].Name : clipName); if (clip == null) return false;
            SetBuild(_catcher, build); SetRootMotion(_catcher, false); SetActorClip(_catcher, clip, 0f, 0f);
            for (float t = 0f; t < seconds; t += 1f / 60f) StepActor(_catcher, 1f / 60f);
            return true;
        }

        /// <summary>背中のベルトの外の面が、上衣の面からどれだけ外に出ているか[m]（最小・最大。負＝体に埋もれている）と、測った点の数。
        /// 肩の前と脇は、プロテクターや腕の下に隠れるので測らない。</summary>
        internal (float Min, float Max, int Count) MeasureCatcherHarness()
        {
            if (_cHarness == null) return (0f, 0f, 0);
            var body = DuelCatcherHarness.FindTorso(_catcher.Go, _catcher.Animator); var scratch = new Mesh(); var belt = new List<Vector3>(); var suit = new List<Vector3>();
            bool ok = BakeWorld(_cHarness, scratch, belt); ok &= BakeWorld(body, scratch, suit); Object.DestroyImmediate(scratch); if (!ok) return (0f, 0f, 0);
            var uv = _cHarness.sharedMesh.uv; var tri = body.sharedMesh.triangles; float min = float.PositiveInfinity, max = float.NegativeInfinity; int n = 0;
            var spine = _catcher.Animator.GetBoneTransform(HumanBodyBones.Spine).position; var neck = _catcher.Animator.GetBoneTransform(HumanBodyBones.Neck).position; var axis = (neck - spine).normalized; if (!BodyFrame(_catcher.Animator, out _, out _, out var front)) return (0f, 0f, 0);
            for (int i = 0; i < belt.Count; i += 3)
            {
                if (uv[i].x < 0.5f) continue;
                var p = belt[i]; if (Vector3.Dot(p - spine, front) > -0.02f) continue; var o = spine + axis * Mathf.Clamp(Vector3.Dot(p - spine, axis), 0f, 0.8f * (neck - spine).magnitude); var d = (p - o).normalized; float reach = (p - o).magnitude, hit = -1f;
                for (int t = 0; t < tri.Length; t += 3)
                {
                    Vector3 a = suit[tri[t]], e1 = suit[tri[t + 1]] - a, e2 = suit[tri[t + 2]] - a, q = Vector3.Cross(d, e2); float det = Vector3.Dot(e1, q); if (Mathf.Abs(det) < 1e-12f) continue;
                    var s = o - a; float u = Vector3.Dot(s, q) / det; if (u < 0f || u > 1f) continue; var k = Vector3.Cross(s, e1); float v = Vector3.Dot(d, k) / det; if (v < 0f || u + v > 1f) continue;
                    float x = Vector3.Dot(e2, k) / det; if (x > 0f && (hit < 0f || Mathf.Abs(x - reach) < Mathf.Abs(hit - reach))) hit = x;
                }
                if (hit < 0f) continue; n++; min = Mathf.Min(min, reach - hit); max = Mathf.Max(max, reach - hit);
            }
            return (min, max, n);
        }

        /// <summary>検査用: 役者に付いている背中のベルトの部品の名前。</summary>
        internal string BackStrapsForTest(string who)
        {
            var a = who == "umpire" ? _umpire : _catcher; var l = new List<string>();
            foreach (var r in a.Go.GetComponentsInChildren<Renderer>(true)) if (r.name.StartsWith("strap-back") || r.name == "chest-harness") l.Add(r.name);
            return string.Join(",", l);
        }

        /// <summary>レガース（左=0・右=1）のズボンとの位置関係。</summary>
        internal LegGuardMeasure MeasureLegGuard(int side)
        {
            var none = new LegGuardMeasure(false, 0f, 0f, 0f, 0f, 0f);
            if (_catcher == null || _catcher.Go == null) return none;
            var an = _catcher.Animator;
            var calf = an.GetBoneTransform(side == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
            var foot = an.GetBoneTransform(side == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
            if (calf == null || foot == null || !BodyFrame(an, out var up, out var right, out var front)) return none;
            var holder = calf.Find("gear-leg");
            var lm = holder != null ? holder.GetComponentInChildren<MeshFilter>() : null;
            var lr = lm != null ? lm.GetComponent<MeshRenderer>() : null;
            if (lm == null || lr == null || !lr.enabled || !lr.gameObject.activeInHierarchy) return none;

            var knee = calf.position;
            var shin = foot.position - knee;
            float len = shin.magnitude;
            if (len < 0.05f) return none;
            var a = shin / len;

            // 脛の軸に直交する面での「体の前」。ここを基準にズボンの前面と防具の前面を比べる
            var u = front - Vector3.Dot(front, a) * a;
            if (u.sqrMagnitude < 1e-6f) return none;
            u.Normalize();

            float pantsFront = float.NegativeInfinity;
            var scratch = new Mesh();
            var world = new List<Vector3>();
            foreach (var smr in _catcher.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!BakeWorld(smr, scratch, world)) continue;
                foreach (var w in world)
                {
                    var p = w - knee;
                    float t = Vector3.Dot(p, a) / len;
                    if (t < 0.2f || t > 0.85f) continue;
                    var radial = p - Vector3.Dot(p, a) * a;
                    if (radial.magnitude > 0.16f) continue;
                    pantsFront = Mathf.Max(pantsFront, Vector3.Dot(radial, u));
                }
            }
            Object.Destroy(scratch);
            if (float.IsNegativeInfinity(pantsFront)) return none;

            float gFront = float.NegativeInfinity, gBack = float.PositiveInfinity, tMin = float.PositiveInfinity, tMax = float.NegativeInfinity;
            var l2w = lm.transform.localToWorldMatrix;
            var sum = Vector3.zero;
            int n = 0;
            foreach (var v in lm.sharedMesh.vertices)
            {
                var w = l2w.MultiplyPoint3x4(v);
                var p = w - knee;
                float t = Vector3.Dot(p, a) / len;
                var radial = p - Vector3.Dot(p, a) * a;
                float d = Vector3.Dot(radial, u);
                gFront = Mathf.Max(gFront, d);
                gBack = Mathf.Min(gBack, d);
                tMin = Mathf.Min(tMin, t);
                tMax = Mathf.Max(tMax, t);
                sum += radial;
                n++;
            }
            if (n == 0) return none;
            var mean = sum / n;
            float off = mean.magnitude < 1e-4f ? 0f : Vector3.SignedAngle(u, mean.normalized, a);
            return new LegGuardMeasure(true, gFront - pantsFront, gBack - pantsFront, off, tMin, tMax);
        }

        /// <summary>撮影の実測（recipe の probes: CatcherGearDiag）。立つ・歩く・しゃがむの同じ式の数字。</summary>
        internal string CatcherGearDiagForCapture()
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            var chest = MeasureChestGear();
            sb.Append("chest=");
            if (chest.HasValue) sb.Append(chest.Value.GapM.ToString("F3", ci)).Append("(lean ").Append(chest.Value.LeanDeg.ToString("F0", ci)).Append(')');
            else sb.Append("none");
            if (_cChestMount != null && BodyFrame(_catcher.Animator, out var bu, out var br, out var bf))
            {
                var cm = _cChestMount.GetComponentInChildren<MeshFilter>();
                if (cm != null)
                {
                    var t = cm.transform;
                    var centerRel = t.TransformPoint(cm.sharedMesh.bounds.center) - _catcher.Animator.GetBoneTransform(HumanBodyBones.Neck).position;
                    var tilt = _cChestTilt;
                    var bfh = new Vector3(bf.x, 0f, bf.z);
                    if (tilt != null)
                        sb.Append(" tilt[lean=").Append(tilt.LastLeanDeg.ToString("F0", ci))
                          .Append(" containerYaw=").Append(tilt.LastFwdYawDeg.ToString("F0", ci))
                          .Append(" bodyFrontYaw=").Append((Mathf.Atan2(bfh.x, bfh.z) * Mathf.Rad2Deg).ToString("F0", ci))
                          .Append(" actorYaw=").Append(_catcher.Go.transform.eulerAngles.y.ToString("F0", ci)).Append(']');
                    sb.Append(" chestMesh[upErr=").Append(Vector3.Angle(t.up, bu).ToString("F0", ci))
                      .Append(" faceErr=").Append(Vector3.Angle(t.forward, bf).ToString("F0", ci))
                      .Append(" centerBelowNeck=").Append(Vector3.Dot(centerRel, -bu).ToString("F2", ci))
                      .Append(" centerFront=").Append(Vector3.Dot(centerRel, bf).ToString("F2", ci)).Append(']');
                }
            }
            for (int side = 0; side < 2; side++)
            {
                var l = MeasureLegGuard(side);
                sb.Append(side == 0 ? " legL=" : " legR=");
                if (!l.Present) { sb.Append("none"); continue; }
                sb.Append("front").Append(l.FrontGapM.ToString("F3", ci))
                  .Append("/back").Append(l.BackGapM.ToString("F3", ci))
                  .Append("/off").Append(l.OffsetDeg.ToString("F0", ci))
                  .Append("/t").Append(l.TMin.ToString("F2", ci)).Append('-').Append(l.TMax.ToString("F2", ci));
            }
            var lmr = _catcher.Animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg)?.Find("gear-leg")?.GetComponentInChildren<MeshRenderer>(true);
            if (lmr != null)
            {
                var mat = lmr.sharedMaterial;
                sb.Append(" legMeshL[size=").Append(lmr.bounds.size.ToString("F2", ci))
                  .Append(" scale=").Append(lmr.transform.lossyScale.ToString("F2", ci))
                  .Append(" layer=").Append(lmr.gameObject.layer)
                  .Append(" shader=").Append(mat != null && mat.shader != null ? mat.shader.name : "-")
                  .Append(" color=").Append(mat != null && mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor").ToString() : "-")
                  .Append(" visible=").Append(lmr.isVisible).Append(']');
            }
            return sb.ToString();
        }
    }
}
