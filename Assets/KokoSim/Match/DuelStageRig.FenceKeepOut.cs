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
            HumanBodyBones.RightHand, HumanBodyBones.RightMiddleDistal,
            // 頭の骨は首の付け根にある＝それだけだと、塀を向いてかがんだとき帽子のつばと顔が塀へ入る
            HumanBodyBones.Head, HumanBodyBones.LeftEye, HumanBodyBones.RightEye,
        };

        /// <summary>グラブの指先は、面に触れないだけの距離[m]を残す（上の一覧から外した手も、面の向こうへは出さない）。</summary>
        private const float FenceGloveTipMarginM = 0.07f;
        private static readonly HumanBodyBones[] FenceGloveTips = { HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleDistal, HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleDistal };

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

        /// <summary>ファウルポール（±45°に立つ幅約0.4mの板）が塀の面より手前に出ている量[m]。</summary>
        private const float FoulPoleFrontM = 0.2f;
        /// <summary>ポールのぶん手前で止める横の範囲[m]（ポールの芯から）。外側へ向けて徐々に塀の面へ戻す。</summary>
        private const float FoulPoleSideM = 0.45f, FoulPoleSideFadeM = 1.0f;

        /// <summary>
        /// 体が越えてはいけない面までの距離[m]＝塀と、その手前のポール。ポールの所だけはファウル側も見る
        /// （外へ離れるにつれ、ずらしが消える距離 <see cref="FenceInsetFadeToM"/> まで延ばす＝境目で体が跳ばない）。
        /// </summary>
        private float BodyClearanceAt(float x, float z)
        {
            float clear = FenceClearanceAt(x, z);
            float side = (Mathf.Abs(x) - z) * 0.70710678f;   // ポールの芯からの横のずれ（+＝ファウル側）
            if (z <= 0f || Mathf.Abs(side) >= FoulPoleSideFadeM) return clear;
            float away = Mathf.InverseLerp(FoulPoleSideM, FoulPoleSideFadeM, Mathf.Abs(side));
            if (side <= 0f) return clear - FoulPoleFrontM * (1f - away);
            float pole = FenceR(Mathf.Sign(x) * Mathf.PI / 4f) - Mathf.Sqrt(x * x + z * z) - FoulPoleFrontM;
            return pole + FenceInsetFadeToM * away;
        }

        /// <summary>野手を置く直前に、控えたずらしを (x,z) へ足す（<see cref="PlaceFielder"/> からだけ呼ぶ）。</summary>
        private void ApplyFenceInset(Actor a, ref float x, ref float z)
        {
            if (_fieldPlay == null || _fenceInset.Count == 0) return;
            foreach (var kv in _fenceInset)
            {
                if (!ReferenceEquals(FielderActor(kv.Key), a)) continue;
                MoveHomeward(ref x, ref z, kv.Value * FenceInsetWeight(BodyClearanceAt(x, z)));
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

        /// <summary>面に近づきすぎた外野手をその場でずらす（ポーズが進む <see cref="Tick"/> と、体の動きが全部済む <see cref="SetFieldTime"/> の終わりから）。</summary>
        private void KeepOutfieldersInsideFence()
        {
            if (!FenceKeepOut || _fieldPlay == null) return;
            foreach (var pos in OutfieldPositions)
            {
                var a = FielderActor(pos);
                if (a?.Go == null || a.Animator == null || !a.Go.activeInHierarchy) continue;
                var at = StagePos(a);
                if (BodyClearanceAt(at.x, at.z) > 2f) continue;   // 手足の届く距離に無い
                float Nearest(HumanBodyBones[] bones)
                {
                    float near = float.PositiveInfinity;
                    foreach (var b in bones)
                    {
                        var tr = a.Animator.GetBoneTransform(b);
                        if (tr == null) continue;
                        var p = _root.transform.InverseTransformPoint(tr.position);
                        near = Mathf.Min(near, BodyClearanceAt(p.x, p.z));
                    }
                    return near;
                }
                float push = Mathf.Max(FenceBoneMarginM - Nearest(FenceBones), FenceGloveTipMarginM - Nearest(FenceGloveTips));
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
