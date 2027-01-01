using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 外角の球で、打者が前の足をホームベースのほうへ踏み込む（issue #3479）。
    ///
    /// <para>量は**球のコースだけ**で決める。当たる・空振り・ファウル・見逃しで同じ動き＝足を見て結果が読めない（オーナー決定 2026-12-29・見逃しは 2026-12-30）。
    /// 真ん中・内角は今までどおり。外へ行くほど少しずつ増えるので、境目で足が跳ばない。</para>
    ///
    /// <para>腰も途中まで付いていく。上体は腰と一緒に平行に動くので、当たる瞬間の握りの実測値（<see cref="SwingContactGrip"/>）には
    /// 腰の動いたぶんをそのまま足す。表示だけ。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>いちばん外の球で踏み込む量[m]（オーナー決定 2026-12-30・10/20/30cm の見比べから）。</summary>
        internal const float StepInMaxM = 0.20f;
        /// <summary>踏み込み始めるコースと、いちばん深く踏み込むコース（ゾーンの中心から外へ[m]。ゾーンの端は約0.22m）。</summary>
        internal const float StepInFromM = 0.05f, StepInFullM = 0.25f;
        /// <summary>前足の動きに対する腰の付いていき方。</summary>
        private const float StepInHipShare = 0.45f;
        /// <summary>前足を寄せる区間と、腰が付いていき終わる時刻[クリップ秒]。</summary>
        private const float StepInAt = 0.45f, StepInLand = 0.86f, StepInHipsTo = 1.05f, StepInMinSec = 0.15f;

        private float _stepInM;      // この球で踏み込む量[m]
        private float _stepInAt;     // 寄せ始める時刻[クリップ秒]

        /// <summary>この球で踏み込む量を決める（リリースで1回）。バントの構えでは踏み込まない。</summary>
        private void ChooseStepIn(DuelPitchFlight? pitch, bool bunt)
        {
            _stepInM = 0f;
            if (pitch == null || _batter == null || bunt) return;
            _stepInM = StepInFor(pitch.Value.PlateX, _batter.Mirrored);
            _stepInAt = Mathf.Max(StepInAt, _batter.Clip == _swingMissClip ? _batter.Time : 0f);   // もう足を上げていれば、そこから寄せる
        }

        /// <summary>コースごとの踏み込みの量[m]。plateX は一塁側が正＝右打者の外角。</summary>
        internal static float StepInFor(float plateX, bool leftBatter)
            => StepInMaxM * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StepInFromM, StepInFullM, leftBatter ? -plateX : plateX));

        /// <summary>構えへ戻る前足を上げる高さ: 動く距離に対する割合と、上限[m]。</summary>
        private const float FootReturnLiftShare = 0.30f, FootReturnLiftMaxM = 0.07f;

        /// <summary>
        /// 見逃し・空振りから構えへ戻る間、前足を浮かせる高さ[m]。着けたままだと、踏み出したぶん（真ん中の球で約23cm・外角で約40cm）地面を滑る
        /// （オーナー指示 2026-12-30）。<paramref name="k"/> は戻りの残り（1→0）。戻り始めと戻り終わりでは地面に着いている。
        /// 早めに上がって遅めに下りる（山なりだと、ゆっくり戻る空振りのあとに、端の低い所で11cm滑った）。
        /// </summary>
        private float FootReturnLift(float k) => Mathf.Min(FootReturnLiftMaxM, FootReturnLiftShare * _footReturnM) * 2f * Mathf.Sqrt(k * (1f - k));

        /// <summary>
        /// 空振り・ファウルの振り終わりから戻る間の、前足の浮かせ（<see cref="ReturnSwingFinish"/> が姿勢を書き直した後に当てる）。
        /// 見逃しと同じ高さで、足の向きは変えない。
        /// </summary>
        private void LiftReturningFoot(Animator an, float k)
        {
            var foot = an.GetBoneTransform(HumanBodyBones.LeftFoot); if (foot == null || !_liftSet) return;
            float up = FootReturnLift(k) - (_root.transform.InverseTransformPoint(foot.position).y - _liftStance.y); if (up <= 0f) return;
            var rot = foot.rotation;
            DuelIk.TwoBoneIk(an.GetBoneTransform(HumanBodyBones.LeftUpperLeg), an.GetBoneTransform(HumanBodyBones.LeftLowerLeg), foot, foot.position + _root.transform.up * up, 0f);
            foot.rotation = rot;
        }

        private float _footReturnM;  // 前足が構えまで戻る距離[m]

        /// <summary>いまの前足と腰の、ホームベース側へのずれ[m]（ステージの x）。</summary>
        private (float Foot, float Hips) StepInNow(float t)
        {
            if (Mathf.Abs(_stepInM) < 1e-4f) return (0f, 0f);   // 負＝前へ出された振りの内角（外へ開いて踏み出す）
            float side = _batter.Mirrored ? -1f : 1f;
            return (side * _stepInM * Ssr(_stepInAt, Mathf.Max(StepInLand, _stepInAt + StepInMinSec), t), side * _stepInM * StepInHipShare * Ssr(_stepInAt + 0.05f, StepInHipsTo, t));
        }
    }
}
