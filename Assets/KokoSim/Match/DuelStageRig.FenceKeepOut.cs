using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// フェンス際の外野手の体を、フェンスの面の内側に保つ（issue #2451）。表示専用＝engine の位置・判定は動かさない。
    ///
    /// <para>engine は体の中心をフェンスの 0.6m 手前で止める。ところが送球の収録は、振りかぶりで後ろ足が体の中心から
    /// 約 0.85m 下がる＝球を拾ってすぐ投げると、足が最大 25cm・約0.6秒フェンスの中へ入っていた。
    /// 骨が面へ近づいたぶんだけ体を本塁側へずらす＝後ろ足がフェンス際に止まり、体が前へ出る絵になる。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>撮影で直す前と比べるときだけ false にする。</summary>
        public static bool FenceKeepOut = true;

        /// <summary>骨をフェンスの面からこれだけ離す[m]（つま先の骨から靴の先までの約10cm＋すき間）。</summary>
        private const float FenceBoneMarginM = 0.15f;
        /// <summary>ずらした体を engine の位置へ戻し切る距離[m]（フェンスから離れて歩く間に、この範囲で少しずつ戻す）。</summary>
        private const float FenceInsetFadeFromM = 1.0f, FenceInsetFadeToM = 3.0f;

        private static readonly FieldPosition[] OutfieldPositions =
            { FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField };

        // グラブの手は見ない＝球はフェンスの面ぎりぎりまで転がるので、手が面へ近づくのは正しい
        private static readonly HumanBodyBones[] FenceBones =
        {
            HumanBodyBones.LeftToes, HumanBodyBones.RightToes, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
            HumanBodyBones.RightMiddleDistal, HumanBodyBones.Head,
        };

        /// <summary>本塁側へずらしている量[m]。プレーの間は増えるだけ（戻すと体がフェンスへ滑って見える）。</summary>
        private readonly Dictionary<FieldPosition, float> _fenceInset = new();

        /// <summary>
        /// フェンスの面までの距離[m]。<see cref="FenceR"/> はポールの外へ延ばすと壁と無関係な値になる＝ファウル側は対象外（+∞）。
        /// 延ばした値を使うと、ファウルフライを追う左翼手が球から1m以上ずれる。
        /// </summary>
        private float FenceClearanceAt(float x, float z)
        {
            float th = Mathf.Atan2(x, z);
            return Mathf.Abs(th) > Mathf.PI / 4f ? float.PositiveInfinity : FenceR(th) - Mathf.Sqrt(x * x + z * z);
        }

        /// <summary>野手を置く直前に、控えたずらしを (x,z) へ足す（<see cref="PlaceFielder"/> からだけ呼ぶ）。</summary>
        private void ApplyFenceInset(Actor a, ref float x, ref float z)
        {
            if (_fieldPlay == null || _fenceInset.Count == 0) return;
            foreach (var kv in _fenceInset)
            {
                if (!ReferenceEquals(FielderActor(kv.Key), a)) continue;
                MoveHomeward(ref x, ref z, kv.Value * FenceInsetWeight(FenceClearanceAt(x, z)));
                return;
            }
        }

        private static float FenceInsetWeight(float clearance)
            => 1f - Mathf.InverseLerp(FenceInsetFadeFromM, FenceInsetFadeToM, clearance);

        private static void MoveHomeward(ref float x, ref float z, float m)
        {
            float r = Mathf.Sqrt(x * x + z * z);
            if (r < 1f) return;
            x -= x / r * m;
            z -= z / r * m;
        }

        /// <summary>ポーズが進んだコマで、面に近づきすぎた外野手をその場でずらす（<see cref="Tick"/> から）。</summary>
        private void KeepOutfieldersInsideFence()
        {
            if (!FenceKeepOut || _fieldPlay == null) return;
            foreach (var pos in OutfieldPositions)
            {
                var a = FielderActor(pos);
                if (a?.Go == null || a.Animator == null || !a.Go.activeInHierarchy) continue;
                var at = StagePos(a);
                if (FenceClearanceAt(at.x, at.z) > 2f) continue;   // 手足の届く距離に無い
                float worst = float.PositiveInfinity;
                foreach (var b in FenceBones)
                {
                    var tr = a.Animator.GetBoneTransform(b);
                    if (tr == null) continue;
                    var p = _root.transform.InverseTransformPoint(tr.position);
                    worst = Mathf.Min(worst, FenceClearanceAt(p.x, p.z));
                }
                float push = FenceBoneMarginM - worst;
                if (push <= 0f || float.IsInfinity(push)) continue;
                _fenceInset.TryGetValue(pos, out float inset);
                _fenceInset[pos] = inset + push;
                float x = at.x, z = at.z;
                MoveHomeward(ref x, ref z, push);
                var d = new Vector3((x - at.x) * MirrorSign(a), 0f, z - at.z);
                a.Go.transform.localPosition += d;
                a.BasePos += d;
            }
        }
    }
}
