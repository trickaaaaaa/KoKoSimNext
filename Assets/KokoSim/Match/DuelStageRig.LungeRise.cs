using KokoSim.Engine.Match.Timeline.Playback;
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
        private const float RiseEaseIn = 0.50f, RiseEaseSkip = 0.45f, RiseEaseOut = 0.65f;
        /// <summary>膝が着いてから、立ち上がり始めるまで止まっている時間[秒]。</summary>
        private const float RiseHoldSeconds = 0.62f;

        // 収録は、立ったあと構えの向きを通り越して捕手側へ50度あまり回り込む。そのままだと、横を向いて立ち、最後に向き直して見える
        // （オーナー指摘 2027-01-01）。立ち上がる間に、前の足を軸に少しずつ投手側へ戻す[度]と、その区間[収録の秒]
        private const float RiseTurnDeg = 52f, RiseTurnFrom = 2.75f, RiseTurnTo = 4.00f;

        /// <summary>
        /// 膝が着いてから、立ち上がって構えに戻るまでの秒（試合の時計）。<c>MatchLiveController</c> が、この間は投手を動かさないために使う。
        /// 長さは上の定数（止まる・収録の2区間を <see cref="RiseSpeed"/> で・つなぎ3か所）の合計＝別の数字は持たない（issue #3636）。
        /// </summary>
        internal static float LungeRecoverSeconds
            => RiseHoldSeconds + (RiseStand - RiseFrom) / RiseSpeed + RiseEaseSkip + (RiseTo - RiseAgain) / RiseSpeed + RiseEaseOut;

        /// <summary>
        /// この球で、打者が前へ出されて膝をつくか（球を離す前に、<see cref="PreviousPitchKmh"/> と <see cref="BattedExitKmh"/> を入れてから呼ぶ）。<see cref="ChooseSwingFinish"/> と同じ関数で決める＝待つ球と膝をつく球がずれない。
        /// </summary>
        internal bool WillLunge(DuelPitchOutcome outcome, DuelPitchFlight? pitch, PlaybackBallSegment batted, bool bunt)
            => !bunt && _batter != null && pitch is { } p
               && LungesAt(outcome, p.VelocityKmh, PreviousPitchKmh, p.PlateX, p.PlateY, _batter.Mirrored, GateKmh(BattedExitKmh, batted));

        /// <summary>
        /// 膝をつく球を離してから、打者が立ち上がって構えに戻るまでの秒（<see cref="OnPitchReleased"/> の後に読む）。
        /// バットが通る時刻（<see cref="LungeLeft"/> と同じ式）＋振り切るまで（<c>LgSec</c>）＋<see cref="LungeRecoverSeconds"/>。
        /// 判定の時刻でなく、実際の振りの時刻から数える（issue #3636 レビュー）。
        /// </summary>
        internal float LungeBackSeconds => (_batAimsBall ? _ballArrival : _ballFlight - LgEarlySec) + LgSec + LungeRecoverSeconds;

        private AnimationClip _riseClip;
        private float _riseTurned;   // いままでに戻した角度[度]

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
            _easeFrom = null; _easeTo = _riseClip; _easeLeft = _easeSeconds = seconds; GroundFix(_batter); _riseTurned = 0f; TurnInRise();
            if (!_finPoseSet) return;
            var gap = _finFeet[0] - _root.transform.InverseTransformPoint(_batter.Animator.GetBoneTransform(HumanBodyBones.LeftFoot).position); gap.y = 0f;
            _batter.Go.transform.position += _root.transform.TransformVector(gap);
        }

        /// <summary>収録の回り込みを打ち消す。前の足の場所を軸に回す（左打者は鏡映の親の中なので、同じ符号でよい）。</summary>
        private void TurnInRise()
        {
            if (!LungeRising) return; float to = RiseTurnDeg * Ssr(RiseTurnFrom, RiseTurnTo, _batter.Time), by = to - _riseTurned; if (Mathf.Abs(by) < 1e-3f) return;
            var body = _batter.Go.transform; var foot = _batter.Animator.GetBoneTransform(HumanBodyBones.LeftFoot).position; var pivot = body.parent != null ? body.parent.InverseTransformPoint(foot) : foot;
            var q = Quaternion.AngleAxis(-by, Vector3.up); body.localPosition = pivot + q * (body.localPosition - pivot); body.localRotation = q * body.localRotation; _riseTurned = to;
        }

        private const float RiseLookFrom = 5.55f, RiseLookTo = 6.25f, RiseLookMaxDeg = 78f;   // 投手を見る区間[収録の秒]と、胸から首を回せる角度

        /// <summary>バットを立てながら、先に顔を投手へ向ける（構えに入る瞬間に顔だけ急に回ると、向き直して見える）。</summary>
        private void LookAtPitcherInRise()
        {
            float w = Ssr(RiseLookFrom, RiseLookTo, _batter.Time); if (w <= 0f) return; var an = _batter.Animator; var root = _root.transform; var head = an.GetBoneTransform(HumanBodyBones.Head); if (head == null) return;
            var mound = _pitcher?.Animator != null ? _pitcher.Animator.GetBoneTransform(HumanBodyBones.Head).position : root.position + new Vector3(0f, 1.6f, MoundDistance);
            var face = head.TransformDirection(_batter.HeadFwdLocal).normalized; var chest = FaceForward(an, _batter); chest.y = 0f;
            var to = Vector3.RotateTowards(chest.normalized, (mound - head.position).normalized, RiseLookMaxDeg * Mathf.Deg2Rad, 0f);
            head.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(face, to), w) * head.rotation;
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
            LookAtPitcherInRise();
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
