using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 前へ出された振り（<c>DuelStageRig.LungeSwing.cs</c>）で膝をついたあと、立ち上がって構え直す。
    ///
    /// <para>膝をついた形から構えへまっすぐつなぐと、倒れる動きを逆に再生したように見える（オーナー指摘 2027-01-01）。空振りの収録の1本に、
    /// 片膝・片手で終わったあと、手をついて立ち、力を抜いてから踏み直して構えるところまで入っているので、膝が着いた後はそれを使う。
    /// つなぎ方（控えた形から寄せる・足は1歩ずつ踏み直す）は、バントのあとの構え直し（<c>DuelStageRig.BuntReturn.cs</c>）と同じ。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        public const string BatterRiseClipName = "AA_Baseball_Batter_Swing_Type03_Miss";
        // 収録の使う所[秒]: 手をついている所 → 立って力を抜いた所 ／ 両手を合わせる所 → 構えの手前。間の、立ったまま待つ1.3秒は飛ばす
        private const float RiseFrom = 2.55f, RiseStand = 4.00f, RiseAgain = 5.30f, RiseTo = 6.70f, RiseSpeed = 1.25f;
        // つなぐ時間[秒]: 膝をついた形から・飛ばす所・構えへ
        private const float RiseEaseIn = 0.50f, RiseEaseSkip = 0.45f, RiseEaseOut = 0.50f;
        /// <summary>膝が着いてから、立ち上がり始めるまで止まっている時間[秒]。</summary>
        private const float RiseHoldSeconds = 0.62f;

        private AnimationClip _riseClip;

        /// <summary>立ち上がって構え直している間か。</summary>
        private bool LungeRising => _riseClip != null && _batter != null && _batter.Clip == _riseClip;
        private bool RiseRegrips => _batter.Time >= RiseAgain - 1e-3f;

        /// <summary>膝をついて止まり終えた・立ち上がった・構え直した、の区切りで次へ進める。</summary>
        private bool FinishLungeOneShot()
        {
            if (LungeRising)
            {
                if (!RiseRegrips) RiseInto(RiseAgain, RiseTo, RiseEaseSkip);
                else EaseBatterTo(_batter.IdleClip, 0f, _batter.IdleEndAt, RiseEaseOut, _batter.Time);
                return true;
            }
            if (!_lgPosed || _riseClip == null || _batter.Clip != _swingHitClip || _batter.IdleClip == null || !_finPoseSet) return false;
            _batTrailSwing = false; _batterPreLoaded = false; _swingSide = SwingSide.Center; _lgPosed = false;
            RiseInto(RiseFrom, RiseStand, RiseEaseIn); return true;
        }

        /// <summary>収録の途中から始める。前の足を、いま踏んでいる所に合わせて置く。</summary>
        private void RiseInto(float from, float to, float seconds)
        {
            KeepBuntPose(); SetActorClip(_batter, _riseClip, from, to); _batter.Speed = RiseSpeed;
            _easeFrom = null; _easeTo = _riseClip; _easeLeft = _easeSeconds = seconds; GroundFix(_batter);
            if (!_finPoseSet) return;
            var gap = _finFeet[0] - _root.transform.InverseTransformPoint(_batter.Animator.GetBoneTransform(HumanBodyBones.LeftFoot).position); gap.y = 0f;
            _batter.Go.transform.position += _root.transform.TransformVector(gap);
        }

        // バットの向き（収録の秒 → 本塁側・上・投手側）。後ろへ残ったバットを、立ち上がりながら先を下にして体の横へ下ろし、
        // 両手を合わせてから、体の前を通して立てる（担ぎ上げると、振りを逆にたどって見える）
        private static readonly (float T, Vector3 Axis)[] RiseBat =
        {
            (2.55f, new(-0.80f, 0.30f, -0.45f)), (2.90f, new(-0.78f, -0.22f, -0.42f)), (3.25f, new(-0.40f, -0.80f, 0.30f)), (3.60f, new(0.12f, -0.86f, 0.55f)), (4.00f, new(0.34f, -0.84f, 0.50f)),
            (5.30f, new(0.42f, -0.80f, 0.45f)), (5.60f, new(0.62f, -0.55f, 0.50f)), (5.90f, new(0.78f, 0.15f, 0.55f)), (6.20f, new(0.66f, 0.68f, 0.32f)), (6.70f, new(0.16f, 0.95f, -0.12f)),
        };

        /// <summary>立ち上がる間のバット。前の手（ノブ側）から、決めた向きへ伸ばす。</summary>
        private void PoseBatInRise()
        {
            if (_bat == null || _standingPreview || !LungeRising || !_batter.PoseAdvanced) return;
            float t = _batter.Time; int n = RiseBat.Length, i = 0; while (i < n - 2 && t > RiseBat[i + 1].T) i++;
            var v = Vector3.Slerp(RiseBat[i].Axis.normalized, RiseBat[i + 1].Axis.normalized, Smooth(Mathf.InverseLerp(RiseBat[i].T, RiseBat[i + 1].T, t))); var root = _root.transform;
            var axis = (root.right * (-BatterBack * v.x) + Vector3.up * v.y + root.forward * v.z).normalized; var an = _batter.Animator;
            var hand = an.GetBoneTransform(HumanBodyBones.LeftHand); var knuckle = an.GetBoneTransform(HumanBodyBones.LeftMiddleProximal); float half = Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f;
            var fist = knuckle != null ? HandCenter(hand, knuckle, FistGripT) : hand.position;
            // 先が地面へ潜らない所まで起こす（手が低いうちは寝かせる）
            float reach = half * 2f - GripKnobMarginM - 0.04f, low = -Mathf.Clamp((fist.y - root.position.y - 0.05f) / reach, 0f, 0.99f);
            if (axis.y < low) { var flat = new Vector3(axis.x, 0f, axis.z).normalized; axis = flat * Mathf.Sqrt(1f - low * low) + Vector3.up * low; }
            _bat.transform.SetPositionAndRotation(fist + axis * (half - GripKnobMarginM - 0.04f), Quaternion.FromToRotation(Vector3.up, axis));
        }

        /// <summary>立ち上がる間、後ろの手がバットに掛かっている割合。両手を合わせる所から握る。</summary>
        private float RiseRearOnBat => RiseRegrips ? Ssr(RiseAgain + 0.05f, RiseAgain + 0.55f, _batter.Time) : 0f;
    }
}
