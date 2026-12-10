using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 構えている捕手の素手（右手）を腰の後ろへ回す実行時補正（issue #2244）。
    ///
    /// なぜ要るか: 捕手の構えは購入モーション <c>AA_Baseball_Catcher_Idle</c> をそのまま流しており、右手は股の前にある。
    /// 実物の捕手はファウルチップで素手を痛めないよう、構えたら右手を背中側へ回す。収録は直せない（FBX を書き戻すと
    /// .meta が腐る）ので、ポーズを評価した後で右腕を2ボーンIKで腰の後ろへ運ぶ（<see cref="DuelCatcherPose.ReachMitt"/> と同じ作法）。
    ///
    /// <para>オーナー決定（2026-12-10）: 走者の有無で分けない／置き場所は腰の後ろ（右足の踵の後ろは使わない）。</para>
    ///
    /// <para>効かせるのは構え（Idle）と捕球の収録（Catching_*）の間だけ。後逸・送球・タッチなど別の収録へ移ったら
    /// <see cref="FadeOutSeconds"/> で抜く＝右腕が瞬間移動しない。重みは球の時計でなくプレー時間で動かす
    /// （捕球の差し替えコマと12fpsの刻みで飛ばない）。</para>
    /// </summary>
    internal static class DuelCatcherBareHand
    {
        /// <summary>
        /// 腰の後ろの置き場所。腰ボーンからステージの向き（+x=一塁側＝捕手の右・+y=上・+z=マウンド＝捕手の前）で測る[m]。
        /// しゃがんだ捕手の腰の背中側（ベルトの上・背骨の右寄り）に手の甲を当てた位置。
        /// 構えは胴が前へ倒れて肩が腰より約29cm前にある（腕の長さ約46.5cm・2026-12-10 実測）。腰のさらに後ろ（z=-0.17）は
        /// 届かず腕が伸び切って羽のように突き出たので、肩から届く背中の表面すぐ後ろに置く＝肘が曲がる。
        /// </summary>
        internal static Vector3 BackOffset = new Vector3(0.09f, 0.13f, -0.01f);

        /// <summary>
        /// 肘の張り出しを回す角度[度]（2ボーンIKのポール。0＝今の肘の向きのまま）。
        /// 後ろへ回した腕の肘は横から後ろへ張る＝そちらへ少し回す。
        /// </summary>
        internal static float ElbowPoleDeg = 0f;

        /// <summary>
        /// 後ろへ回した右腕の肘を張らせる向き（ステージの向き・正規化不要）。外（一塁側）と後ろへ張る。
        /// 収録の肘は股の前へ向いており、そのままだと腕が伸び切って羽のように後ろへ突き出る（2026-12-10 撮影）。
        /// </summary>
        internal static Vector3 ElbowDir = new Vector3(1f, 0.3f, -0.5f);

        /// <summary>
        /// 背中に当てた手の指先を向ける向き（ステージの向き）。内（背骨の側）と下へ向け、手を背中に沿わせる。
        /// 収録の手は指を開いたまま前を向いており、そのままでは手のひらが後ろへ突き出して見える（2026-12-10 撮影）。
        /// </summary>
        internal static Vector3 FingerDir = new Vector3(-1f, -0.5f, 0f);

        /// <summary>構え・捕球の収録へ入ったとき、何秒かけて腰の後ろへ回すか。</summary>
        internal const float FadeInSeconds = 0.25f;

        /// <summary>別の収録（後逸・送球・タッチ）へ移ったとき、何秒かけて収録の右腕へ戻すか（腕が飛ばない最短）。</summary>
        internal const float FadeOutSeconds = 0.12f;

        /// <summary>重みを1コマ進める（<paramref name="on"/>＝構え・捕球の収録中）。</summary>
        internal static float Advance(float weight, bool on, float deltaTime)
        {
            float rate = on ? deltaTime / FadeInSeconds : -deltaTime / FadeOutSeconds;
            return Mathf.Clamp01(weight + rate);
        }

        /// <summary>腰の後ろの目標点（ワールド）。<paramref name="stage"/> はステージ根（+z=マウンド）。</summary>
        internal static Vector3 TargetWorld(Animator anim, Transform stage)
        {
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            if (hips == null) return Vector3.zero;
            return hips.position + stage.TransformVector(BackOffset);
        }

        /// <summary>
        /// 右腕を腰の後ろへ寄せる。呼ぶのは**捕手のポーズを評価した直後だけ**（重み&lt;1は今の手の位置からの補間なので、
        /// 同じポーズに二度当てると寄りすぎる）。ミット寄せ（胴を倒す）より後に呼ぶ＝倒した後の腰から測る。
        /// </summary>
        internal static void Apply(Animator anim, Transform stage, float weight)
        {
            if (anim == null || stage == null || weight <= 0f) return;
            var upper = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var lower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            var hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            if (upper == null || lower == null || hand == null) return;
            var goal = Vector3.Lerp(hand.position, TargetWorld(anim, stage), weight);
            // 肘の向きは収録の向き→指定の向きへ重みで寄せる（重み0→1で肘が飛ばない）
            var clipElbow = (lower.position - upper.position).normalized;
            var hint = Vector3.Slerp(clipElbow, stage.TransformDirection(ElbowDir).normalized, weight);
            DuelIk.TwoBoneIk(upper, lower, hand, goal, ElbowPoleDeg * weight, hint);
            // 手首を回して指先を背中に沿わせる（手の位置は変えない）
            var finger = anim.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            if (finger != null)
            {
                var cur = finger.position - hand.position;
                var want = stage.TransformDirection(FingerDir);
                if (cur.sqrMagnitude > 1e-8f)
                    hand.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(cur, want), weight)
                        * hand.rotation;
            }
        }
    }
}
