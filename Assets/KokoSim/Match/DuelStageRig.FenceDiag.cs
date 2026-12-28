#if UNITY_EDITOR
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 外野手の体がフェンスの面へ入っていないかの実測（issue #2451）。撮影・テスト専用で、エディタでしか組み込まれない。
    /// フェンスまでの距離は2通りで測る: 判定の <see cref="FenceR"/> と、実際に描いている球場メッシュの面。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>描いた面を調べる方位の範囲と刻み[度]・高さ[m]。</summary>
        private const int FenceScanDeg = 47;
        /// <summary>1度を何本に分けて調べるか。1本だと、ちょうど45°のポール（塀より0.2m手前）が44〜45°の塀の面ごと手前に見える。</summary>
        private const int FenceScanPerDeg = 4;
        public static readonly float[] FenceScanHeights = { 0.4f, 1.0f, 1.6f };

        /// <summary>描いた面 − <see cref="FenceR"/> [m]（[(方位+47)×4, 高さ]。面に当たらなければ NaN）。最初に使うときに組む。</summary>
        private float[,] _drawnFenceGap;

        /// <summary>いまのコマで、フェンスの面に一番近い外野手の骨。</summary>
        public struct FenceClearance
        {
            /// <summary>判定のフェンスまで／描いたフェンスの面までの余白[m]（負＝面の外）。</summary>
            public float Judged, Drawn;
            public FieldPosition Pos;
            public string Bone;
            /// <summary>測った外野手の人数。0＝外野手が出ていない＝測れていない。</summary>
            public int Fielders;
        }

        public FenceClearance OutfielderFenceClearance()
        {
            var worst = new FenceClearance { Judged = float.PositiveInfinity, Drawn = float.PositiveInfinity, Bone = "-" };
            if (_root == null) return worst;
            foreach (var pos in AllFieldPositions)
            {
                if (!IsOutfield(pos)) continue;
                var a = FielderActor(pos);
                if (a?.Go == null || !a.Go.activeInHierarchy || a.Animator == null || !a.Animator.isHuman) continue;
                worst.Fielders++;
                for (int b = 0; b < (int)HumanBodyBones.LastBone; b++)
                {
                    var tr = a.Animator.GetBoneTransform((HumanBodyBones)b);
                    if (tr == null) continue;
                    var sp = _root.transform.InverseTransformPoint(tr.position);
                    float th = Mathf.Atan2(sp.x, sp.z);
                    float judged = FenceClearanceAt(sp.x, sp.z);   // ファウル側は +∞＝見ない
                    float drawn = judged + DrawnFenceGapAround(th);
                    if (drawn < worst.Drawn) { worst.Drawn = drawn; worst.Pos = pos; worst.Bone = ((HumanBodyBones)b).ToString(); }
                    if (judged < worst.Judged) worst.Judged = judged;
                }
            }
            return worst;
        }

        /// <summary>
        /// 外野手1人のいまのコマの内訳（フェンスまでの距離[m]で）: engine の位置・捕球の寄せ込みの位置・一番近い骨・グラブ・球・収録。
        /// </summary>
        public string FenceTraceForCapture(FieldPosition pos)
        {
            var a = FielderActor(pos);
            if (a?.Go == null || a.Animator == null || _fieldPlay == null) return "-";
            float Clear(Vector3 p) => FenceClearanceAt(p.x, p.z);
            var e = KokoSim.Engine.Match.Timeline.Playback.PlaybackEvaluator.FielderAt(_fieldPlay, pos, _fieldT).Pos;
            float worst = float.PositiveInfinity; string bone = "-";
            for (int b = 0; b < (int)HumanBodyBones.LastBone; b++)
            {
                var tr = a.Animator.GetBoneTransform((HumanBodyBones)b);
                if (tr == null) continue;
                float c = Clear(_root.transform.InverseTransformPoint(tr.position));
                if (c < worst) { worst = c; bone = ((HumanBodyBones)b).ToString(); }
            }
            var hand = a.Animator.GetBoneTransform(HumanBodyBones.LeftHand);
            float glove = hand == null ? float.NaN : Clear(_root.transform.InverseTransformPoint(hand.position));
            var ball = BallLocalForCapture;
            string clip = "-";
            foreach (var line in FielderIdleDiagForCapture().Split('\n')) if (line.StartsWith(pos.ToString())) clip = line.Replace("\t", " ");
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0:F2}\tengine {1:F2}\troot {2:F2}\tbone {3:F2} {4}\tgloveHand {5:F2}\tball {6}\t{7}",
                _fieldT, Clear(new Vector3((float)e.X, 0f, (float)e.Y)), Clear(StagePos(a)), worst, bone, glove,
                ball.HasValue ? Clear(ball.Value).ToString("F2") + " h" + ball.Value.y.ToString("F2") : "-", clip);
        }

        /// <summary>方位[度]・高さ（<see cref="FenceScanHeights"/> の添字）での 描いた面 − 判定のフェンス[m]。当たらなければ NaN。</summary>
        public float DrawnFenceGapForCapture(int deg, int height) => DrawnFenceGap()[(deg + FenceScanDeg) * FenceScanPerDeg, height];

        /// <summary>両どなりの方位と全部の高さのうち、一番手前に出ている面のずれ[m]。面が無い所は 0（判定のフェンスで測る）。</summary>
        private float DrawnFenceGapAround(float th)
        {
            var gap = DrawnFenceGap();
            float at = Mathf.Clamp(th * Mathf.Rad2Deg + FenceScanDeg, 0f, 2f * FenceScanDeg) * FenceScanPerDeg;
            float min = float.PositiveInfinity;
            for (int d = Mathf.FloorToInt(at); d <= Mathf.CeilToInt(at); d++)
                for (int h = 0; h < FenceScanHeights.Length; h++)
                    if (gap[d, h] < min) min = gap[d, h];   // NaN との比較は偽
            return float.IsPositiveInfinity(min) ? 0f : min;
        }

        /// <summary>
        /// 本塁の真上から水平に撃った線が、描いている球場メッシュに最初に当たる距離を、方位×高さで採る
        /// （<see cref="FenceR"/> の前後 8m だけを探す）。
        /// </summary>
        private float[,] DrawnFenceGap()
        {
            if (_drawnFenceGap != null) return _drawnFenceGap;
            const float window = 8f;
            int n = 2 * FenceScanDeg * FenceScanPerDeg + 1, hn = FenceScanHeights.Length;
            var gap = new float[n, hn];
            var fence = new float[n];
            var dir = new Vector3[n];
            for (int d = 0; d < n; d++)
            {
                float th = ((float)d / FenceScanPerDeg - FenceScanDeg) * Mathf.Deg2Rad;
                fence[d] = FenceR(th);
                dir[d] = new Vector3(Mathf.Sin(th), 0f, Mathf.Cos(th));
                for (int h = 0; h < hn; h++) gap[d, h] = float.NaN;
            }
            var tri = new List<int>();
            foreach (var mf in _root.GetComponentsInChildren<MeshFilter>(false))
            {
                var mesh = mf.sharedMesh;
                if (mesh == null || mf.GetComponentInParent<Animator>() != null) continue;   // 野手・用具は除く
                var m = _root.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                var vs = mesh.vertices;
                for (int i = 0; i < vs.Length; i++) vs[i] = m.MultiplyPoint3x4(vs[i]);
                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                {
                    mesh.GetTriangles(tri, sm);
                    for (int i = 0; i + 2 < tri.Count; i += 3)
                    {
                        Vector3 a = vs[tri[i]], b = vs[tri[i + 1]], c = vs[tri[i + 2]];
                        float yMin = Mathf.Min(a.y, Mathf.Min(b.y, c.y)), yMax = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                        if (yMax < FenceScanHeights[0] || yMin > FenceScanHeights[hn - 1]) continue;
                        int d0 = 0, d1 = n - 1;
                        if (a.z > 0f && b.z > 0f && c.z > 0f)
                        {
                            float ta = Mathf.Atan2(a.x, a.z), tb = Mathf.Atan2(b.x, b.z), tc = Mathf.Atan2(c.x, c.z);
                            d0 = Mathf.Max(d0, Mathf.CeilToInt((Mathf.Min(ta, Mathf.Min(tb, tc)) * Mathf.Rad2Deg + FenceScanDeg - 0.01f) * FenceScanPerDeg));
                            d1 = Mathf.Min(d1, Mathf.FloorToInt((Mathf.Max(ta, Mathf.Max(tb, tc)) * Mathf.Rad2Deg + FenceScanDeg + 0.01f) * FenceScanPerDeg));
                        }
                        for (int d = d0; d <= d1; d++)
                            for (int h = 0; h < hn; h++)
                            {
                                float y = FenceScanHeights[h];
                                if (y < yMin || y > yMax) continue;
                                if (!FenceRayTri(new Vector3(0f, y, 0f), dir[d], a, b, c, out float hit)) continue;
                                float g = hit - fence[d];
                                if (Mathf.Abs(g) <= window && !(gap[d, h] <= g)) gap[d, h] = g;
                            }
                    }
                }
            }
            return _drawnFenceGap = gap;
        }

        private static bool FenceRayTri(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0f;
            var e1 = b - a; var e2 = c - a;
            var p = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-9f) return false;
            float inv = 1f / det;
            var s = o - a;
            float u = Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f) return false;
            var q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(d, q) * inv;
            if (v < 0f || u + v > 1f) return false;
            t = Vector3.Dot(e2, q) * inv;
            return t > 0f;
        }
    }
}
#endif
