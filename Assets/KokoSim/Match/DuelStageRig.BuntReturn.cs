using UnityEngine;

namespace KokoSim.Unity.Match
{
    // バントのあと、次の球の構えへ戻す（issue #3534）。
    // 戻りは、最後に描いた形（骨・腰・バット）を控えておき、そこから少しずつ次の構えへ寄せる（振ったあとの戻りと同じ仕組み・DuelStageRig.SwingFinish）。
    // 収録を差し替えるだけだと、当てる動きで前へ出たぶん（約1m）が1コマで戻る。
    public sealed partial class DuelStageRig
    {
        /// <summary>構えを急にやめるとき（札の取り消しなど）に、ふつうの構えへ直に戻る時間[秒]。</summary>
        internal const float BuntReturnSeconds = 0.55f;
        // 構え直し: 空振りの収録（Bunt_Miss・4.13秒）の後半に入っている、体を起こす→手を下げて力を抜く→踏み直す→手を上げる、を使う。
        // 当てた形から構えへまっすぐつなぐと、当てる動きを逆に再生したように見える（2026-12-31 オーナー指摘）。
        private const float RecoverFrom = 1.40f, RecoverTo = 3.45f, RecoverSpeed = 1.4f;
        private const float RecoverFadeIn = 0.55f, RecoverFadeOut = 0.45f;
        /// <summary>構えへの移行（Idle_To_Bunt）に入るつなぎ[秒]。踏み替えがあるので、構えへ直に入るとき（<see cref="CrossfadeSeconds"/>）より長く取る。</summary>
        private const float SquareFadeSeconds = 0.45f;
        /// <summary>次の球までこれだけ[秒]あれば、構え直しを最後まで見せる。</summary>
        internal const float RecoverNeedsSeconds = 2.0f;
        private AnimationClip _easeFrom, _easeTo;   // 控えた形からつないでいる所
        private float _easeLeft, _easeSeconds = 1f;      // 構え直しへの入り（収録の歩みを止めたくないので、混ぜる仕組み＝クロスフェードは使わず、控えた形からだけつなぐ）

        private bool BuntRecovering => _batter.Clip == _buntMissClip && _batter.Time >= RecoverFrom;

        private bool IsBuntClip(AnimationClip c)
            => c != null && (c == _buntLoopClip || c == _buntHitClip || c == _buntMissClip || c == _buntIdleToStanceClip);

        /// <summary>控えた形（<see cref="KeepBuntPose"/>）から次の動きへつないでいる途中か。</summary>
        private bool BuntReturning => BuntEaseLeft > 0f;
        /// <summary>つなぎの残り（1→0・まっすぐ）。</summary>
        private float BuntEaseLeft => _easeTo == null || _batter.Clip != _easeTo ? 0f
            : _easeFrom == null ? Mathf.Clamp01(_easeLeft / _easeSeconds)
            : _batter.FadeFromClip == _easeFrom && _batter.FadeRemaining > 0f && _batter.FadeDuration > 1e-4f ? Mathf.Clamp01(_batter.FadeRemaining / _batter.FadeDuration) : 0f;

        /// <summary>戻り始める前に、いま画面に出ている形を控える。収録を差し替えると骨が書き直されるので、その前に呼ぶ。</summary>
        private void KeepBuntPose()
        {
            if (_bat != null && _batter.Animator != null && _batter.Go.activeSelf && !_standingPreview) KeepFinishPose(); else _finPoseSet = false;
        }

        /// <summary>いまの形を控えて、<paramref name="clip"/> の <paramref name="from"/> 秒へつなぐ。</summary>
        private void EaseBatterTo(AnimationClip clip, float from, float endAt, float seconds, float stoppedAt = -1f)
        {
            KeepBuntPose();
            _batter.Speed = 1f; _batter.SpeedSwitchAt = -1f;
            CrossfadeActorToClip(_batter, clip, from, endAt, seconds, 0f, null, stoppedAt, sameClip: true);
            _easeFrom = _batter.FadeFromClip; _easeTo = clip;
            RebaseActorXZ(_batter);
        }

        /// <summary>バントの構えをやめて、ふつうの構えへ戻り始める。待機の収録（IdleClip）は差し替え済みで呼ぶ。</summary>
        private void BeginBuntReturn(float leadSeconds)
        {
            if (leadSeconds >= RecoverNeedsSeconds && _buntMissClip != null) { BeginBuntRecovery(); FixBatterPose(); PlaceBatterInRecovery(true); AlignBat(); ReturnSwingFinish(true); ApplyBatGrip(true); return; }
            else EaseBatterTo(_batter.IdleClip, 0f, _batter.IdleEndAt, BuntReturnSeconds);
            GroundFix(_batter);
            RefixPoseAtFadeStart(_batter);
        }

        /// <summary>構え直しを始める。</summary>
        private void BeginBuntRecovery() => EaseBuntInto(_buntMissClip, RecoverFrom, RecoverTo, 0f, RecoverFadeIn);

        /// <summary>収録の途中 <paramref name="from"/> 秒から始める。前の足を踏んでいる所に合わせて置き、そこからは収録の歩みのまま動かす。</summary>
        private void EaseBuntInto(AnimationClip clip, float from, float endAt, float hold, float seconds)
        {
            KeepBuntPose(); var foot = _finFeet[0];
            SetActorClip(_batter, clip, from, endAt); _batter.Speed = 1f; _batter.SpeedSwitchAt = -1f; _batter.HoldSeconds = hold;
            _easeFrom = null; _easeTo = clip; _easeLeft = _easeSeconds = seconds;
            SyncBatterYaw(); GroundFix(_batter);
            var now = _root.transform.InverseTransformPoint(_batter.Animator.GetBoneTransform(HumanBodyBones.LeftFoot).position);
            if (_finPoseSet) _batter.Go.transform.localPosition += new Vector3(foot.x - now.x, 0f, foot.z - now.z);
        }

        /// <summary>バントの一発物が終わったとき: 当てた後→構え直し→次の構え。続けてバントするなら、構え直した所からもう一度構えに入る。</summary>
        private bool FinishBuntOneShot()
        {
            var was = _batter.Clip; if (_batter.IdleClip == null) return false;
            if (was == _buntIdleToStanceClip && was != null && _batter.IdleClip == _buntLoopClip) { EaseBatterTo(_buntLoopClip, 0f, _batter.IdleEndAt, 0.2f, _batter.Time); return true; }
            if (was == null || was != _buntMissClip) return false;
            _batTrailSwing = false; _batterPreLoaded = false; float at = _batter.Time;
            bool again = _batter.IdleClip == _buntLoopClip;
            if (again && _buntIdleToStanceClip != null) EaseBatterTo(_buntIdleToStanceClip, 0f, 0f, SquareFadeSeconds, at);
            else EaseBatterTo(_batter.IdleClip, 0f, _batter.IdleEndAt, RecoverFadeOut, at);
            return true;
        }

        /// <summary>構え直しと、そこからのつなぎの間は、足を地面に合わせる（収録は体の高さが変わる）。骨を書き直したコマで、つなぎ（<see cref="ReturnSwingFinish"/>）より先に当てる。</summary>
        private void PlaceBatterInRecovery(bool fresh = false)
        {
            if (_batter?.Animator == null || !_batter.Go.activeSelf || _standingPreview || (!fresh && !_batter.PoseAdvanced)) return;
            if (BuntRecovering || BuntReturning || LungeRising || _batter.Clip == _buntHitClip) GroundFix(_batter);
            TurnInRise();
        }

        /// <summary>構え直しの進み（決まった速さ）と、入りのつなぎの時計。</summary>
        private float BuntRecoverStep(float step, float adv)
        {
            if (_easeFrom == null && _easeTo != null && _batter.Clip == _easeTo) _easeLeft = Mathf.Max(0f, _easeLeft - step);
            if (_batter.Clip == _buntHitClip) { _buntRunT += step; return step * BuntRunSpeed; }
            if (!BuntRecovering) return adv;
            return _batter.EndAt < RecoverTo ? step * Mathf.Clamp01((_batter.EndAt - _batter.Time) / 0.25f + 0.04f) : step * RecoverSpeed;   // 打球を見る所では、止まる手前で緩める
        }

        // 構え直しの間のバットの向き（収録の秒 → 本塁側・上・投手側）。胸の前で寝かせた所から、先を下げて持ち、体の前を通して立てる
        private static readonly (float T, Vector3 Axis)[] RecoverBat =
        {
            (1.40f, new(0.98f, -0.05f, 0.15f)), (1.95f, new(0.80f, -0.45f, 0.35f)), (2.45f, new(0.62f, -0.66f, 0.42f)),
            (2.85f, new(0.72f, 0.20f, 0.62f)), (3.15f, new(0.35f, 0.88f, 0.25f)), (3.45f, new(0.05f, 0.97f, -0.10f)),
        };

        /// <summary>構え直しの間、両手をグリップへ寄せていく割合（0=バントの持ち方 1=ふつうの握り）。</summary>
        private float RecoverGrip()
        {
            if (_batter == null) return 0f;
            return BuntRecovering ? Ssr(1.75f, 2.45f, _batter.Time) : BuntReturning && _easeFrom == _buntMissClip ? 1f : 0f;
        }

        /// <summary>構え直しの間のバット。下の手（ノブ側）から、決めた向きへ伸ばす。</summary>
        private void PoseBatInRecovery()
        {
            if (_batter == null || _bat == null || _standingPreview || !_batter.PoseAdvanced || !BuntRecovering) return;
            float t = _batter.Time; int n = RecoverBat.Length, i = 0; while (i < n - 2 && t > RecoverBat[i + 1].T) i++;
            float u = Smooth(Mathf.InverseLerp(RecoverBat[i].T, RecoverBat[i + 1].T, t)); var v = Vector3.Slerp(RecoverBat[i].Axis.normalized, RecoverBat[i + 1].Axis.normalized, u);
            var root = _root.transform; var axis = (root.right * (-BatterBack * v.x) + Vector3.up * v.y + root.forward * v.z).normalized;
            float k = Ssr(RecoverFrom, RecoverFrom + 0.35f, t); axis = Vector3.Slerp(_bat.transform.up, axis, k).normalized;
            var an = _batter.Animator; var hand = an.GetBoneTransform(HumanBodyBones.LeftHand); var knuckle = an.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
            var fist = knuckle != null ? HandCenter(hand, knuckle, FistGripT) : hand.position; float half = Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f;
            var center = fist + axis * (half - GripKnobMarginM - 0.04f);
            _bat.transform.SetPositionAndRotation(Vector3.Lerp(_bat.transform.position, center, k), Quaternion.FromToRotation(Vector3.up, axis));
        }

        private readonly Vector3[] _finFeet = new Vector3[2], _newFeet = new Vector3[2];   // 左, 右（ステージの座標）。控えた形と、つなぐ先

        private readonly Vector3[] _finHandOnBat = new Vector3[2], _newHandOnBat = new Vector3[2];   // 左, 右の手の場所（バットから見た）

        private Vector3 HandOnBat(int s) => Quaternion.Inverse(_bat.transform.rotation) * (_batter.Animator.GetBoneTransform(s == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand).position - _bat.transform.position);
        /// <summary>つなぐ先の形の、手（バットから見た所）と足の場所を控える。骨を混ぜる前に呼ぶ。</summary>
        private void NoteEaseTarget()
        {
            for (int s = 0; s < 2; s++) { _newHandOnBat[s] = HandOnBat(s); _newFeet[s] = _root.transform.InverseTransformPoint(_batter.Animator.GetBoneTransform(s == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot).position); }
        }

        /// <summary>つなぐ間も、両手をバットの上に置く（骨だけ混ぜると、腕の曲がりが違う形どうしの途中で手がバットから離れる）。</summary>
        private void KeepHandsOnBat(float k)
        {
            int hands = LungeRising ? 1 : 2;   // 膝をついて立ち上がる間、後ろの手はバットを離している
            for (int s = 0; s < hands; s++) PlaceBuntHand(s, _bat.transform.position + _bat.transform.rotation * Vector3.Lerp(_newHandOnBat[s], _finHandOnBat[s], k));
        }

        /// <summary>戻る間の足。前へ出たぶんを、捕手側の足・投手側の足の順に踏み直して戻す（両足いっぺんに寄せると、地面を滑って見える）。</summary>
        private void StepFeetBack(Animator an, float k)
        {
            float r = 1f - BuntEaseLeft; var root = _root.transform;
            for (int s = 0; s < 2; s++)
            {
                bool lead = s == 0; var foot = an.GetBoneTransform(lead ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot); var from = _finFeet[s];
                var to = _newFeet[s];
                float step = lead ? Ssr(0.42f, 0.98f, r) : Ssr(0f, 0.72f, r), far = new Vector2(to.x - from.x, to.z - from.z).magnitude;
                // 膝をついている間の後ろの足は、浮かせずに擦る
                var at = Vector3.Lerp(from, to, step) + Vector3.up * (Mathf.Sin(step * Mathf.PI) * Mathf.Min(!lead && LungeRising && !RiseRegrips ? 0.015f : 0.11f, far * 0.45f)); var turned = foot.rotation;
                DuelIk.TwoBoneIk(an.GetBoneTransform(lead ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg), an.GetBoneTransform(lead ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg), foot, root.TransformPoint(at), 0f);
                foot.rotation = turned;
            }
        }

        // ふつうの構えへ戻るときのバットの道。胸の前の低い所から、体の本塁側を通して後ろの肩へ上げる。首から見た3次の曲線の途中の2点[m]（本塁側・上・投手側）
        private static readonly Vector3 BuntReturnBendA = new(0.30f, -0.40f, 0.42f), BuntReturnBendB = new(0.40f, -0.16f, 0.20f);
    }
}
