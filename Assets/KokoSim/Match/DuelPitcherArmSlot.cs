using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 投法（腕の角度）の実行時補正＝**試作**（上手投げの収録クリップからサイドスローを作る）。
    ///
    /// 収録は上手投げ1本（AA Pitching_type01）。足の運び・タイミングはそのまま使い、
    /// 腕を振る区間だけ骨へ角度を足して腕の通り道を下げる:
    ///   ⓪ 腰を下げ、足は脚のIKで元の位置に残す＝重心を低くする
    ///   ① 体幹（Spine/Chest）を利き腕側へ起こす＝上手投げのグラブ側への傾きを打ち消す
    ///   ② 腕と体幹の角度（外転）を真横までに抑える＝**体幹に対して**下げる（テイクバックも自然なまま）
    ///   ③ 腕が利き腕側へ出てくる区間だけ、投げる方向まわりに腕を倒す＝リリースで腕が真横に寝る
    ///   ④ 頭は①のぶんを戻す＝視線を水平に保つ
    /// ③をテイクバックにかけると腕が持ち上がり、肩・肘がねじれる（試作中の実害）。窓は分けて持つ。
    /// 左投手は鏡映親を外した空間で解く（EvaluateGraph と同じ作法）。
    /// 試合では投手をリリースの瞬間に頭出しし直すので、頭出しのたびに当て直す（DuelStageRig 側）。
    ///
    /// 補正はクリップ評価の直後に1回だけ当てる（相対回転なので二度当てると積み上がる）。
    /// </summary>
    public static class DuelPitcherArmSlot
    {
        /// <summary>
        /// 撮影・調整用の強制トグル（true＝全投手を横手で描く）。試合では投手ごとの投法
        /// （engine の <c>PitcherAttributes.Style</c>）を <c>DuelStageRig.SetPitcherSidearm</c> で渡す（issue #1974）。
        /// </summary>
        public static bool Enabled;

        /// <summary>体幹を利き腕側へ倒す角度[度]（Spine と Chest に半分ずつ）。</summary>
        public static float TrunkDeg = 15f;

        /// <summary>上腕を下げる角度の上限[度]（体幹に対して。外転を <see cref="TargetAbductionDeg"/> まで戻す）。</summary>
        public static float ArmDeg = 45f;

        /// <summary>腕と体幹の角度（外転）の目標[度]。90＝体幹に対して真横。これより下がっているコマは触らない。</summary>
        public static float TargetAbductionDeg = 95f;

        /// <summary>前腕の追加（肘から先を横へ寝かせる）[度]。</summary>
        public static float ForearmDeg = 0f;

        /// <summary>頭を体幹の倒れから戻す割合（1＝体幹ぶん丸ごと戻す）。</summary>
        public static float HeadKeep = 0.8f;

        /// <summary>補正の窓（クリップ内時刻[秒]）: 入り始め／入り切り／抜け始め／抜け切り。</summary>
        public static float InFrom = 2.35f, InFull = 2.75f, OutFrom = 3.20f, OutTo = 3.70f;

        /// <summary>窓の重み（smoothstep の台形）。</summary>
        public static float Weight(float t)
        {
            if (t <= InFrom || t >= OutTo) return 0f;
            if (t < InFull) return Smooth((t - InFrom) / Mathf.Max(1e-4f, InFull - InFrom));
            if (t <= OutFrom) return 1f;
            return 1f - Smooth((t - OutFrom) / Mathf.Max(1e-4f, OutTo - OutFrom));
        }

        /// <summary>腕が利き腕側へ出てくる区間で、投げる方向まわりに腕を倒す角度[度]。</summary>
        public static float ArmLeanDeg = 40f;

        /// <summary>腕を倒す窓の入り（抜けは主の窓と同じ）。テイクバック（〜2.85秒）を避ける。</summary>
        public static float ArmLeanFrom = 2.86f, ArmLeanFull = 2.93f;

        /// <summary>腕を倒す窓の重み。</summary>
        public static float ArmLeanWeight(float t)
        {
            if (t <= ArmLeanFrom || t >= OutTo) return 0f;
            if (t < ArmLeanFull) return Smooth((t - ArmLeanFrom) / Mathf.Max(1e-4f, ArmLeanFull - ArmLeanFrom));
            if (t <= OutFrom) return 1f;
            return 1f - Smooth((t - OutFrom) / Mathf.Max(1e-4f, OutTo - OutFrom));
        }

        /// <summary>トップで前腕を後ろへ寝かせる角度[度]（上腕の軸まわりのひねり）。</summary>
        public static float LaybackDeg = 0f;   // 試作3回目で肩・肘のねじれの一因だったため既定は切る

        /// <summary>前腕を寝かせる窓（クリップ内時刻[秒]）。リリースでは腕が伸びるので抜いておく。</summary>
        public static float LaybackFrom = 2.72f, LaybackFull = 2.82f, LaybackOutFrom = 2.92f, LaybackOutTo = 2.97f;

        /// <summary>前腕を寝かせる窓の重み。</summary>
        public static float LaybackWeight(float t)
        {
            if (t <= LaybackFrom || t >= LaybackOutTo) return 0f;
            if (t < LaybackFull) return Smooth((t - LaybackFrom) / Mathf.Max(1e-4f, LaybackFull - LaybackFrom));
            if (t <= LaybackOutFrom) return 1f;
            return 1f - Smooth((t - LaybackOutFrom) / Mathf.Max(1e-4f, LaybackOutTo - LaybackOutFrom));
        }

        /// <summary>腰を下げる量[m]（重心の低さ。足は脚のIKで元の位置に残す）。</summary>
        public static float HipDropM = 0.14f;

        /// <summary>腰を下げる窓（クリップ内時刻[秒]）。踏み出しから下げ始め、フォロースルーで戻す。</summary>
        public static float CrouchFrom = 2.30f, CrouchFull = 2.80f, CrouchOutFrom = 3.30f, CrouchOutTo = 3.90f;

        /// <summary>腰を下げる窓の重み。</summary>
        public static float CrouchWeight(float t)
        {
            if (t <= CrouchFrom || t >= CrouchOutTo) return 0f;
            if (t < CrouchFull) return Smooth((t - CrouchFrom) / Mathf.Max(1e-4f, CrouchFull - CrouchFrom));
            if (t <= CrouchOutFrom) return 1f;
            return 1f - Smooth((t - CrouchOutFrom) / Mathf.Max(1e-4f, CrouchOutTo - CrouchOutFrom));
        }

        /// <summary>
        /// 2ボーンIK（股関節→膝→足首）。膝の向きは**今の膝のはみ出し方向**を保つ
        /// （角度で組むと符号1つで膝が裏返る＝打撃補正で踏んだ罠）。足首の向きは元へ戻す。
        /// </summary>
        private static void SolveLeg(Transform up, Transform lo, Transform ft, Vector3 target, Quaternion footRot)
        {
            Vector3 hip = up.position;
            float a = Vector3.Distance(hip, lo.position);
            float b = Vector3.Distance(lo.position, ft.position);
            Vector3 toT = target - hip;
            float dist = toT.magnitude;
            if (dist < 1e-4f || a < 1e-4f || b < 1e-4f) return;
            Vector3 dir = toT / dist;
            float d = Mathf.Clamp(dist, Mathf.Abs(a - b) + 1e-3f, a + b - 1e-3f);
            Vector3 knee = lo.position - hip;
            Vector3 pole = knee - Vector3.Dot(knee, dir) * dir;
            if (pole.sqrMagnitude < 1e-8f) pole = Vector3.Cross(dir, Vector3.right);
            pole.Normalize();
            float cosA = Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f);
            float sinA = Mathf.Sqrt(1f - cosA * cosA);
            Vector3 kneeTarget = hip + dir * (a * cosA) + pole * (a * sinA);
            up.rotation = Quaternion.FromToRotation(lo.position - hip, kneeTarget - hip) * up.rotation;
            lo.rotation = Quaternion.FromToRotation(ft.position - lo.position, target - lo.position) * lo.rotation;
            ft.rotation = footRot;
        }

        private static float Smooth(float u)
        {
            u = Mathf.Clamp01(u);
            return u * u * (3f - 2f * u);
        }

        /// <summary>
        /// 補正を当てる。<paramref name="homeWorld"/> は本塁（投げる方向の目標）の世界座標。
        /// <paramref name="mirrorNode"/> は左投手の鏡映親（右投手は null）。
        /// </summary>
        public static void Apply(Animator anim, float clipTime, Vector3 homeWorld, Transform mirrorNode)
        {
            if (anim == null) return;
            float w = Weight(clipTime);
            if (w <= 0f && CrouchWeight(clipTime) <= 0f) return;

            Vector3 savedScale = Vector3.one;
            if (mirrorNode != null) { savedScale = mirrorNode.localScale; mirrorNode.localScale = Vector3.one; }
            try { ApplyCore(anim, w, clipTime, homeWorld, mirrorNode); }
            finally { if (mirrorNode != null) mirrorNode.localScale = savedScale; }
        }

        private static void ApplyCore(Animator anim, float w, float clipTime, Vector3 homeWorld, Transform mirrorNode)
        {
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
            var chest = anim.GetBoneTransform(HumanBodyBones.Chest);
            var head = anim.GetBoneTransform(HumanBodyBones.Head);
            var rArm = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var rFore = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            var lArm = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            if (hips == null || spine == null || rArm == null || lArm == null) return;

            // 本塁の位置は鏡映を外した空間へ写す（鏡映面は x=0＝鏡映親のローカルで x を裏返すだけ）
            Vector3 home = homeWorld;
            if (mirrorNode != null)
            {
                Vector3 local = mirrorNode.InverseTransformPoint(homeWorld);
                local.x = -local.x;
                home = mirrorNode.TransformPoint(local);
            }

            Vector3 fwd = home - hips.position;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f) return;
            fwd.Normalize();
            // 利き腕側＝投げる方向に直交する水平方向の右（鏡映を外した空間では全員が右投げ）。
            // 両肩の並びからは決めない＝腕を振り始める前は体が横を向いていて肩の線が投げる方向と
            // ほぼ平行になり、符号が裏返って体幹が一塁側（グラブ側）へ倒れる（試作1回目の実害）
            Vector3 side = Vector3.Cross(Vector3.up, fwd).normalized;

            // 「上を利き腕側へ倒す」回転＝投げる方向まわりの回転。角度ごとに作る
            Quaternion Lean(float deg)
            {
                float r = deg * Mathf.Deg2Rad;
                return Quaternion.FromToRotation(Vector3.up, Vector3.up * Mathf.Cos(r) + side * Mathf.Sin(r));
            }

            // 重心を下げる: 腰を下げ、足は元の位置へ脚のIKで残す（体幹・腕の補正より先＝子が一緒に下がる）
            float wc = CrouchWeight(clipTime);
            if (wc > 0f && HipDropM > 0f)
            {
                var lUp = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                var lLo = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                var lFt = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                var rUp = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                var rLo = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                var rFt = anim.GetBoneTransform(HumanBodyBones.RightFoot);
                if (lUp != null && lLo != null && lFt != null && rUp != null && rLo != null && rFt != null)
                {
                    Vector3 lPos = lFt.position, rPos = rFt.position;
                    Quaternion lRot = lFt.rotation, rRot = rFt.rotation;
                    hips.position += Vector3.down * (HipDropM * wc);
                    SolveLeg(lUp, lLo, lFt, lPos, lRot);
                    SolveLeg(rUp, rLo, rFt, rPos, rRot);
                }
            }

            if (w <= 0f) return;
            float trunk = TrunkDeg * w;
            Quaternion headWorld = head != null ? head.rotation : Quaternion.identity;
            if (chest != null)
            {
                spine.rotation = Lean(trunk * 0.5f) * spine.rotation;
                chest.rotation = Lean(trunk * 0.5f) * chest.rotation;
            }
            else
            {
                spine.rotation = Lean(trunk) * spine.rotation;
            }
            // 腕は**体幹に対して**下げる（外転を減らす＝上腕を体幹の真下方向へ寄せる）。
            // 世界の「投げる方向」まわりに回すと、テイクバックで腕が体の後ろ反対側にある間は逆に腕が
            // 持ち上がり、前腕と食い違って肩・肘がねじれた（試作3回目の実害）。体幹基準なら腕がどこに
            // あっても「下げる」の意味が変わらない。肘から先は上腕に付いてくるのでねじれは生じない
            var neck = anim.GetBoneTransform(HumanBodyBones.Neck);
            Transform trunkTop = neck != null ? neck : head;
            Transform trunkBase = chest != null ? chest : spine;
            if (trunkTop != null && rFore != null)
            {
                Vector3 down = (trunkBase.position - trunkTop.position).normalized;
                Vector3 upper = (rFore.position - rArm.position).normalized;
                float abd = Vector3.Angle(upper, down);
                float lower = Mathf.Clamp(abd - TargetAbductionDeg, 0f, ArmDeg) * w;
                if (lower > 0f)
                {
                    Vector3 to = Vector3.RotateTowards(upper, down, lower * Mathf.Deg2Rad, 0f);
                    rArm.rotation = Quaternion.FromToRotation(upper, to) * rArm.rotation;
                }
            }
            if (rFore != null && Mathf.Abs(ForearmDeg) > 1e-3f) rFore.rotation = Lean(ForearmDeg * w) * rFore.rotation;

            // 腕が利き腕側へ出てくる区間だけ、投げる方向まわりに腕を倒して横へ寝かせる（上腕・前腕ごと）。
            // テイクバックの間（腕が体の後ろ反対側）にかけると腕が持ち上がってねじれるので、窓をここに絞る
            float wa = ArmLeanWeight(clipTime);
            if (wa > 0f && ArmLeanDeg > 0f) rArm.rotation = Lean(ArmLeanDeg * wa) * rArm.rotation;

            // トップ（腕を振り出す直前）で前腕を後ろへ寝かせる＝上腕をその軸まわりにひねる（肩の外旋）。
            // 投げる方向まわりの倒しでは、上を向いた前腕は下がらない（試作2回目の動画で手が頭の横に立っていた）。
            // ひねる向きは「手が下がる側」を毎コマ選ぶ。「本塁から遠ざかる側」で選ぶと、トップの前後では
            // それが手の上がる側と一致せず、かえって手が立った（実測 2.80秒で肩上0.07→0.24m）
            float wl = LaybackWeight(clipTime);
            if (wl > 0f && rFore != null && LaybackDeg > 0f)
            {
                var rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
                Vector3 axis = rFore.position - rArm.position;
                if (rHand != null && axis.sqrMagnitude > 1e-8f)
                {
                    axis.Normalize();
                    Quaternion q = Quaternion.AngleAxis(LaybackDeg * wl, axis);
                    Vector3 hand = rHand.position - rArm.position;
                    if ((q * hand - hand).y > 0f) q = Quaternion.Inverse(q);
                    rArm.rotation = q * rArm.rotation;
                }
            }
            if (head != null && HeadKeep > 0f)
                head.rotation = Quaternion.Slerp(head.rotation, headWorld, Mathf.Clamp01(HeadKeep));
        }
    }
}
