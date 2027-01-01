using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 打者の手のひねりを、前腕の補助の骨へ分ける（design-18 §3.3・オーナー承認 2027-01-01）。
    ///
    /// <para>手首だけで大きくひねると、袖口が絞った布のように細くなり、肌がのぞく。素体には前腕の真ん中にひねり用の骨が入っているが、収録は
    /// 動かさないので、手のひねりの半分をこの骨に持たせる。手・ひじ・バットの位置は変わらず、変わるのは袖と肌の見た目だけ。</para>
    ///
    /// <para>二の腕や前腕の付け根のねじれまではほどかない（汗をぬぐう投手の <see cref="WpUntwistArm"/> とちがう所）。打者でほどくと、
    /// ひじが本来の向きに曲がらず、かえって細くなる（構えの後ろのひじで50→44%）。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>手のひねりのうち、前腕の補助の骨が受け持つ割合と、回してよい上限[度]。</summary>
        private const float ArmRollShare = 0.5f, ArmRollMaxDeg = 60f;

        /// <summary>補助の骨を使わない（比較・テスト用）。</summary>
        internal static bool BatterArmRollOff;

        private WpArm _batArmR, _batArmL;
        private WpArm BatterArm(bool left) => left ? _batArmL ??= WpFindArm(_batter, true) : _batArmR ??= WpFindArm(_batter, false);

        /// <summary>骨を書き直したコマの最後に呼ぶ（補助の骨は収録が戻さないので、毎回、元の向きから決め直す）。</summary>
        private void TurnBatterArmRoll(bool fresh = false)
        {
            if (_batter?.Animator == null || !_batter.Go.activeSelf || (!fresh && !_batter.PoseAdvanced)) return;
            for (int s = 0; s < 2; s++)
            {
                var a = BatterArm(s == 0); if (!a.Ready || a.Roll == null) continue;
                float turn = BatterArmRollOff ? 0f : Mathf.Clamp(WpHandTwist(a, a.Hand.localRotation) * ArmRollShare, -ArmRollMaxDeg, ArmRollMaxDeg);
                a.Roll.localRotation = Quaternion.AngleAxis(turn, a.ForearmAxis) * a.RollHome;
            }
        }

        /// <summary>検査用: 手のひねり[度]と、補助の骨が回っている角度[度]。補助の骨の無い素体では null。</summary>
        internal (float Hand, float Roll)? BatterArmRollForTest(bool left)
        {
            var a = BatterArm(left); if (!a.Ready || a.Roll == null) return null;
            return (WpHandTwist(a, a.Hand.localRotation), Quaternion.Angle(a.Roll.localRotation, a.RollHome));
        }
    }
}
