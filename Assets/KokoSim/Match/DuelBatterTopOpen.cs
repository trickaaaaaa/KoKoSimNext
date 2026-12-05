using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 足上げ〜トップで体が閉じすぎる（背中が投手を向き、手とバットが頭の後ろへ入る）のを戻す＝**試作**。
    ///
    /// 原因は2つの足し算（2026-12-05 実測）:
    ///   ・打撃クリップ（Mixamo「Baseball Strike」）自身が足上げで肩を39°・腰を30°閉じる
    ///   ・接触の形のために打撃クリップ全体へ掛けている立ち向きの閉じ（BatterYawDeg）が、足上げにも掛かる
    /// 接触の形は触りたくないので、**トップの間だけ**体ごと開き戻し、接触までに0へ戻す。
    ///
    /// 回すのは腰（Hips）で、軸は**軸足（後ろ足）の足首を通る鉛直線**＝軸足は動かない。前足はこの区間
    /// 宙にあり、着地の前に体ごとの回しは抜き切る（BodyOutFrom/BodyOutTo。抜いた分は背骨へ移す）ので滑らない。背骨だけを回す <see cref="DuelBatterPose"/> の胴の補正と違い、脚ごと回る
    /// （腰と肩の捻転差は収録のまま）。軸足の向きは元へ戻す＝踏んでいる足が地面の上で回らない。
    ///
    /// 補正はクリップ評価の直後に1回だけ当てる（相対回転なので二度当てると積み上がる）。
    /// 収録は右打者。左打者は鏡映親で見せているので、回す向きだけ裏返す（膝の補正と同じ作法）。
    /// </summary>
    public static class DuelBatterTopOpen
    {
        /// <summary>試作のトグル（false＝従来のまま）。</summary>
        public static bool Enabled;

        /// <summary>トップで体を開き戻す角度[度]。</summary>
        public static float OpenDeg = 30f;

        /// <summary>補正の窓（打撃クリップ内の時刻[秒]）: 入り始め／入り切り／抜け始め／抜け切り。</summary>
        public static float InFrom = 0.15f, InFull = 0.45f, OutFrom = 0.925f, OutTo = 1.10f;

        /// <summary>窓の重み（smoothstep の台形）。</summary>
        public static float Weight(float t)
        {
            float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(InFrom, InFull, t));
            float b = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(OutFrom, OutTo, t));
            return Mathf.Clamp01(Mathf.Min(a, b));
        }

        /// <summary>
        /// 体ごと（脚ごと）回す分を抜き始める／抜き切る時刻（打撃クリップ内[秒]）。前足が着く前に抜き切る
        /// ＝着地からあとの下半身は収録のまま（足が滑らない・脚を IK で引っ張らない）。
        /// 抜いた分は背骨のひねりへ移すので、肩の開きは <see cref="OutFrom"/> まで残る。
        /// </summary>
        public static float BodyOutFrom = 0.60f, BodyOutTo = 0.86f;

        /// <summary>
        /// 立ち位置を本塁へ寄せる量[m]。踏み出しをまっすぐへ戻すと、接触の瞬間の体がそのぶん本塁から離れるので、
        /// 立つ位置で取り返す（構えから本塁寄りに立つ）。
        /// </summary>
        public static float StandCloserM;

        /// <summary>試作オンのときだけ効く立ち位置の寄せ。</summary>
        public static float StandShift => Enabled ? StandCloserM : 0f;

        /// <summary>【撮影用】打者を必ず左打席に立たせる（左打者の絵を確かめる用。試作のオン・オフとは独立）。</summary>
        public static bool ForceLeftForCapture;

        /// <summary>構えのバットの仰角の下限[度]（0＝触らない）。寝ているバットを立てる試作。</summary>
        public static float BatElevDeg;

        /// <summary>
        /// 足上げが球より先へ進みすぎたときに許す再生倍率の下限（LoadSpeed 比）。従来は 0.5 で、
        /// 割ると打撃クリップを頭から振り直していた＝足上げを2回やり、トップで体が飛ぶ。
        /// </summary>
        public static float SlowLoadFloor = 0.15f;

        /// <summary>開きのうち、体ごと回す割合（残りは背骨）。</summary>
        public static float BodyShare(float t)
            => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BodyOutFrom, BodyOutTo, t));

        /// <summary>バットの軸を、水平の向きはそのままに仰角 <see cref="BatElevDeg"/> まで立てる。</summary>
        public static Vector3 RaiseBat(Vector3 axis)
        {
            if (BatElevDeg <= 0.01f) return axis;
            var h = new Vector3(axis.x, 0f, axis.z);
            if (h.sqrMagnitude < 1e-6f || axis.y <= 0f) return axis;
            float elev = Mathf.Atan2(axis.y, h.magnitude) * Mathf.Rad2Deg;
            if (elev >= BatElevDeg) return axis;
            float el = BatElevDeg * Mathf.Deg2Rad;
            return (h.normalized * Mathf.Cos(el) + Vector3.up * Mathf.Sin(el)).normalized;
        }

        /// <summary>
        /// スイング中に腰が本塁側へ流れる量のうち、消す割合（0＝触らない・1＝腰を横へ動かさない）。
        /// 収録（Mixamo）の体重移動は投手方向だが、接触の形のために体を閉じて置いているので、移動の約7割が
        /// 本塁方向へ出る（実測で腰が約28cm）＝投手側のカメラでは体が横へぶれて見える。
        /// </summary>
        public static float HipHold;

        /// <summary>腰の横位置の基準を取る時刻（打撃クリップ内[秒]）。ここより後の流れだけを抑える。</summary>
        public static float HipFrom = 0.85f;

        /// <summary>
        /// 前足の踏み出しがクローズ（本塁側へ出る）なのを戻す割合（0＝触らない・1＝軸足と同じ横位置へ着く）。
        /// 実測で前足は投手方向へ14cm・本塁方向へ29cm出ていて、両足の線が約30°クローズ。
        /// </summary>
        public static float StrideSquare;

        /// <summary>踏み出しの横位置を直し始める／直し切る時刻（打撃クリップ内[秒]）。前足が宙にある間に済ませる。</summary>
        public static float StrideFrom = 0.60f, StrideFull = 0.86f;

        public static float StrideWeight(float t)
            => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StrideFrom, StrideFull, t));

        /// <summary>
        /// 腰（＝上体ごと）を worldShift だけずらし、前足（収録は左足）の置き場所を leadShift だけずらす。両足は元の位置・向きへ脚の IK で留める。
        /// 脚が伸び切るときは腰を少し下げて届かせる（足を浮かせない）。
        /// </summary>
        public static void ShiftHips(Animator anim, Vector3 worldShift, Vector3 leadShift, Vector3 rearShift)
        {
            if (anim == null || (worldShift.sqrMagnitude < 1e-8f && leadShift.sqrMagnitude < 1e-8f && rearShift.sqrMagnitude < 1e-8f)) return;
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            Transform lu = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg), ll = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                lf = anim.GetBoneTransform(HumanBodyBones.LeftFoot), ru = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg),
                rl = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg), rf = anim.GetBoneTransform(HumanBodyBones.RightFoot);
            if (hips == null || lu == null || ll == null || lf == null || ru == null || rl == null || rf == null) return;
            Vector3 lp = lf.position + leadShift, rp = rf.position + rearShift;
            Quaternion lr = lf.rotation, rr = rf.rotation;
            float lLen = (Vector3.Distance(lu.position, ll.position) + Vector3.Distance(ll.position, lf.position)) * 0.995f;
            float rLen = (Vector3.Distance(ru.position, rl.position) + Vector3.Distance(rl.position, rf.position)) * 0.995f;
            hips.position += worldShift;
            for (int i = 0; i < 12; i++)
            {
                if (Vector3.Distance(lu.position, lp) <= lLen && Vector3.Distance(ru.position, rp) <= rLen) break;
                hips.position += Vector3.down * 0.01f;
            }
            DuelIk.TwoBoneIk(lu, ll, lf, lp, 0f);
            DuelIk.TwoBoneIk(ru, rl, rf, rp, 0f);
            lf.rotation = lr;
            rf.rotation = rr;
        }

        private static readonly (HumanBodyBones bone, float share)[] SpineChain =
        {
            (HumanBodyBones.Spine, 0.40f), (HumanBodyBones.Chest, 0.35f), (HumanBodyBones.UpperChest, 0.25f),
        };

        /// <summary>
        /// 重み w（0〜1）ぶんだけ体を開く。w は呼び出し側がクリップ内時刻とクロスフェードから出す。
        /// bodyShare（0〜1）は開きのうち体ごと回す割合。残りは背骨のひねりで肩だけ開く。
        /// </summary>
        public static void Apply(Animator anim, float w, float bodyShare, bool mirrored)
        {
            if (anim == null || w <= 0.001f || Mathf.Abs(OpenDeg) < 0.01f) return;
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            var rear = anim.GetBoneTransform(HumanBodyBones.RightFoot);
            if (hips == null || rear == null) return;
            // 立ち向きは鉛直軸まわりの正回転で閉じる（BatterYawDeg と同じ向き）＝開くのは負
            float total = -OpenDeg * w * (mirrored ? -1f : 1f);
            float bodyDeg = total * Mathf.Clamp01(bodyShare);
            float spineDeg = total - bodyDeg;
            if (Mathf.Abs(bodyDeg) > 0.01f)
            {
                var footRot = rear.rotation;
                DuelIk.RotateAround(hips, rear.position, Quaternion.AngleAxis(bodyDeg, Vector3.up));
                rear.rotation = footRot;
            }
            if (Mathf.Abs(spineDeg) > 0.01f)
            {
                float present = 0f;
                foreach (var (bone, share) in SpineChain)
                    if (anim.GetBoneTransform(bone) != null) present += share;
                if (present <= 0.001f) return;
                // ひねる軸は鉛直でなく**背骨の線**（背骨の付け根→首）。打者は前傾しているので、鉛直軸で回すと
                // 頭と肩が弧を描いて横へ動き、開きを抜く振り出しの1コマで体が横へぶれて見える（実測で頭が約13cm）
                var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
                var neck = anim.GetBoneTransform(HumanBodyBones.Neck) ?? anim.GetBoneTransform(HumanBodyBones.Head);
                Vector3 twistAxis = Vector3.up;
                if (spine != null && neck != null && (neck.position - spine.position).sqrMagnitude > 1e-4f)
                    twistAxis = (neck.position - spine.position).normalized;
                foreach (var (bone, share) in SpineChain)
                {
                    var tr = anim.GetBoneTransform(bone);
                    if (tr == null) continue;
                    DuelIk.RotateAround(tr, tr.position, Quaternion.AngleAxis(spineDeg * (share / present), twistAxis));
                }
            }
        }
    }
}
