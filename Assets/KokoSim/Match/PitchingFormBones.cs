using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 投手から見た向き（x＝利き腕側・y＝上・z＝本塁側）と、画面の世界座標の行き来。
    /// 左投手は鏡写しなので、x の向きだけが裏返る＝同じ値が左右で同じ意味になる。
    /// </summary>
    public readonly struct PitchingFormFrame
    {
        public readonly Vector3 Side, Forward;

        public PitchingFormFrame(Vector3 forward, bool mirrored)
        {
            forward.y = 0f;
            Forward = forward.sqrMagnitude > 1e-8f ? forward.normalized : Vector3.back;
            Side = Vector3.Cross(Vector3.up, Forward) * (mirrored ? -1f : 1f);
        }

        public Vector3 ToForm(Vector3 world) => new Vector3(Vector3.Dot(world, Side), world.y, Vector3.Dot(world, Forward));
        public Vector3 ToWorld(Vector3 form) => Side * form.x + Vector3.up * form.y + Forward * form.z;
    }

    /// <summary>手・足が、置きたい所まで届かなかった距離[m]。</summary>
    public struct PitchingFormReach
    {
        public float ThrowHand, GloveHand, PivotFoot, StrideFoot;
    }

    /// <summary>
    /// <see cref="PitchingForm"/> のずれを骨へ当てる。投球の収録を評価した直後（接地・グラブ・首・投法の補正の後）に1回だけ呼ぶ。
    ///
    /// 当てる順番:
    ///   ① 腰（位置と向き）→ 腰の上 → 胸。上に付いている物は一緒に動く
    ///   ② 頭は、体を倒しても元の向きに保ってから、頭のずれを足す＝捕手を見たまま
    ///   ③ 肩 → 腕全体の振り → 手（体に付いてきた所からのずれ）→ 手首。ひじは今の張り出し方を保つ
    ///   ④ 足は**元の場所**からのずれ。腰を動かしても地面の足は滑らない（脚のIKで追う）
    /// 左投手は鏡映親を外した空間で解く（<see cref="DuelPitcherArmSlot"/> と同じ作法）。
    /// </summary>
    public static class PitchingFormBones
    {
        public static PitchingFormReach Apply(Animator anim, PitchingForm form, float clipTime, Vector3 homeWorld, Transform mirrorNode)
        {
            if (anim == null || form == null || clipTime <= PitchingForm.StartTime || clipTime >= PitchingForm.EndTime) return default;
            var savedScale = Vector3.one;
            if (mirrorNode != null) { savedScale = mirrorNode.localScale; mirrorNode.localScale = Vector3.one; }
            try
            {
                if (mirrorNode != null)
                {
                    var local = mirrorNode.InverseTransformPoint(homeWorld);
                    local.x = -local.x;
                    homeWorld = mirrorNode.TransformPoint(local);
                }
                return Solve(anim, form, clipTime, homeWorld);
            }
            finally { if (mirrorNode != null) mirrorNode.localScale = savedScale; }
        }

        private static PitchingFormReach Solve(Animator anim, PitchingForm form, float t, Vector3 home)
        {
            var reach = new PitchingFormReach();
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
            if (hips == null || spine == null) return reach;
            var frame = new PitchingFormFrame(home - hips.position, false);

            PitchingFormPose hipsPose = form.Evaluate(PitchingFormPart.Hips, t), waist = form.Evaluate(PitchingFormPart.Waist, t),
                chest = form.Evaluate(PitchingFormPart.Chest, t), headPose = form.Evaluate(PitchingFormPart.Head, t),
                pivot = form.Evaluate(PitchingFormPart.PivotLeg, t), stride = form.Evaluate(PitchingFormPart.StrideLeg, t);

            // 全員を右投げとして解く: 軸足＝右足・踏み出す足＝左足
            var pivotLeg = new Limb(anim, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
            var strideLeg = new Limb(anim, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
            var head = anim.GetBoneTransform(HumanBodyBones.Head);
            var neck = anim.GetBoneTransform(HumanBodyBones.Neck);
            Quaternion headBase = head != null ? head.rotation : Quaternion.identity, neckBase = neck != null ? neck.rotation : Quaternion.identity;

            bool trunkTurned = hipsPose.Turn != Vector3.zero || waist.Turn != Vector3.zero || chest.Turn != Vector3.zero;
            hips.position += frame.ToWorld(hipsPose.Move);
            Turn(hips, frame, hipsPose.Turn);
            Turn(spine, frame, waist.Turn);
            Turn(anim.GetBoneTransform(HumanBodyBones.Chest) ?? spine, frame, chest.Turn);
            if (head != null)
            {
                if (trunkTurned)
                {
                    if (neck != null) neck.rotation = Quaternion.Slerp(neck.rotation, neckBase, 0.5f);   // 首と頭で半分ずつ戻す＝首の付け根で折れない
                    head.rotation = headBase;
                }
                Turn(head, frame, headPose.Turn);
            }

            reach.ThrowHand = Arm(anim, frame, form, t, PitchingFormPart.ThrowShoulder, PitchingFormPart.ThrowSwing, PitchingFormPart.ThrowArm,
                HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
            reach.GloveHand = Arm(anim, frame, form, t, PitchingFormPart.GloveShoulder, PitchingFormPart.GloveSwing, PitchingFormPart.GloveArm,
                HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);

            bool hipsMoved = hipsPose.Move != Vector3.zero || hipsPose.Turn != Vector3.zero;
            if (hipsMoved || !pivot.IsZero) reach.PivotFoot = pivotLeg.Place(frame, pivot, anim.transform.forward);
            if (hipsMoved || !stride.IsZero) reach.StrideFoot = strideLeg.Place(frame, stride, anim.transform.forward);
            return reach;
        }

        private static float Arm(Animator anim, PitchingFormFrame frame, PitchingForm form, float t, PitchingFormPart shoulderPart,
            PitchingFormPart swingPart, PitchingFormPart armPart, HumanBodyBones shoulderBone, HumanBodyBones upperBone, HumanBodyBones foreBone, HumanBodyBones handBone)
        {
            var shoulder = anim.GetBoneTransform(shoulderBone);
            if (shoulder != null) Turn(shoulder, frame, form.Evaluate(shoulderPart, t).Turn);
            var upper = anim.GetBoneTransform(upperBone);
            Turn(upper, frame, form.Evaluate(swingPart, t).Turn);
            var pose = form.Evaluate(armPart, t);
            if (pose.IsZero) return 0f;
            Transform fore = anim.GetBoneTransform(foreBone), hand = anim.GetBoneTransform(handBone);
            if (upper == null || fore == null || hand == null) return 0f;
            float miss = 0f;
            if (pose.Move != Vector3.zero || pose.Swivel != 0f)
            {
                var target = hand.position + frame.ToWorld(pose.Move);
                DuelIk.TwoBoneIk(upper, fore, hand, target, pose.Swivel);
                miss = Vector3.Distance(hand.position, target);
            }
            Turn(hand, frame, pose.Turn);
            return miss;
        }

        /// <summary>骨を、その付け根を中心に回す（世界の向きで回すので、親がどう向いていても意味が変わらない）。</summary>
        private static void Turn(Transform bone, PitchingFormFrame frame, Vector3 turn)
        {
            if (bone == null || turn == Vector3.zero) return;
            var basis = Quaternion.LookRotation(frame.Forward, Vector3.up);
            bone.rotation = basis * PitchingFormPose.ToRotation(turn) * Quaternion.Inverse(basis) * bone.rotation;
        }

        /// <summary>動かす前の足の置き場所を控えておく脚。</summary>
        private readonly struct Limb
        {
            private readonly Transform _root, _mid, _tip;
            private readonly Vector3 _pos;
            private readonly Quaternion _rot;

            public Limb(Animator anim, HumanBodyBones root, HumanBodyBones mid, HumanBodyBones tip)
            {
                _root = anim.GetBoneTransform(root); _mid = anim.GetBoneTransform(mid); _tip = anim.GetBoneTransform(tip);
                _pos = _tip != null ? _tip.position : Vector3.zero;
                _rot = _tip != null ? _tip.rotation : Quaternion.identity;
            }

            public float Place(PitchingFormFrame frame, PitchingFormPose pose, Vector3 kneeForward)
            {
                if (_root == null || _mid == null || _tip == null) return 0f;
                var target = _pos + frame.ToWorld(pose.Move);
                // 伸び切って膝の向きが取れないときだけ、キャラの前へ曲げる
                DuelIk.TwoBoneIk(_root, _mid, _tip, target, pose.Swivel, null, kneeForward);
                _tip.rotation = _rot;
                Turn(_tip, frame, pose.Turn);
                return Vector3.Distance(_tip.position, target);
            }
        }
    }
}
