using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 守備ビューで捕った球を、グラブ・ミットのくぼみに置く（issue #3441）。
    ///
    /// 旧は手の中心（<see cref="DuelCatcherPose.MittCenter"/>＝手首と中指付け根の中点）に置いていた。グラブのメッシュは
    /// そこから指先の側へ約4cm、くぼみはさらに先にあるので、球が手首寄りの革の上に乗って見えた。
    /// 球の位置は**描かれているグラブのメッシュに貼り付いた点**から出す＝手首がどう返っても、左投げの鏡映でも、くぼみから外れない。
    /// 捕球点・グラブを球へ運ぶ動き・判定は変えない（球の見せ方だけ）。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>
        /// 購入グラブのくぼみに収まる球の中心（メッシュ座標＝原点が中心・指+Y・開口+Z・親指+X。2026-12-30 実測）。
        /// くぼみの底は中心より親指側の少し上（x=+20〜+40mm・y=+20〜+40mm で z≈−60mm）。球（半径37mm）を開口から
        /// 下ろすと z=−13mm で革に触れるので、革が沈むぶん 10mm 埋める。x=+30mm ではウェブのへりに乗り上げる（z=+57mm）。
        /// </summary>
        private static readonly Vector3 VendorGlovePocketBallLocal = new(0.020f, 0.030f, -0.023f);

        /// <summary>
        /// 購入品が無い環境のグラブ（Tripo 生成）のくぼみ。閉じかけの形で、開口側からは革しか見えず、口は指先の側にある。
        /// 中に手の芯も入っているので、口から球の頭がのぞく所に置く。
        /// </summary>
        private static readonly Vector3 TripoGlovePocketBallLocal = new(0.030f, 0.080f, 0.025f);

        /// <summary>直前に <see cref="DuelGearMeshes.Glove"/> で読んだグラブに合うくぼみの位置。</summary>
        private static Vector3 GlovePocketForLoaded => DuelGearMeshes.GloveIsVendor ? VendorGlovePocketBallLocal : TripoGlovePocketBallLocal;

        /// <summary>捕った球が、捕球点（手の中心）からくぼみへ収まるまで[s]。球が飛んできた勢いのうちに入る。</summary>
        private const float PocketSettleSeconds = 0.06f;

        /// <summary>持ってから投げる送球で、球をくぼみから投げる手へ移す秒。</summary>
        private const float GloveToHandSeconds = 0.10f;

        /// <summary>いま描かれているグラブのくぼみの、球の中心（stage-local）。グラブのメッシュが無ければ手の中心。</summary>
        private Vector3 GlovePocketNow(Actor a) => _root.transform.InverseTransformPoint(
            a.GloveProp != null ? a.GloveProp.TransformPoint(a.GlovePocketLocal) : DuelCatcherPose.MittCenter(a.Animator));

        /// <summary>
        /// 持ってから投げる送球の、投げ始めの球: くぼみから投げる手へ短く移す。旧は投げる収録に入ったコマで、球がグラブから手へ跳んだ。
        /// 捕球と同時に投げ始める送球は <see cref="TryExchangeFromCatch"/> が捕球点から運ぶ。
        /// </summary>
        private Vector3 GloveToThrowingHand(FieldThrowEvent e, float t, Vector3 hand)
        {
            float span = Mathf.Min(GloveToHandSeconds, 0.5f * (e.TRelease - e.TFire));
            if (span <= 1e-3f || t >= e.TFire + span) return hand;
            for (int i = _catchEvents.Count - 1; i >= 0; i--)
            {
                var c = _catchEvents[i];
                if (c.Pos != e.From || !HoldsBall(c.Kind) || c.TCatch > e.TFire) continue;
                if (c.BareHand) return hand;   // 素手でつかんだ球は、はじめから投げる手の中
                return Vector3.Lerp(CatchGloveNow(c, t), hand, Mathf.SmoothStep(0f, 1f, (t - e.TFire) / span));
            }
            return hand;
        }

        private float _ballGrowW = 1f;

        /// <summary>
        /// 球を見やすく拡大する効き（1=いつもどおり、0=実寸）。グラブ・手に入ったら、くぼみへ収まるのと同じ短い間で実寸へ戻し、
        /// 離れたら同じ速さで元へ。時計を大きく動かしたとき（頭出し）は、その場の値へすぐ合わせる。
        /// </summary>
        private float BallGrowth(float dt)
        {
            _ballGrowW = Mathf.MoveTowards(_ballGrowW, _ballHeldNow ? 0f : 1f, Mathf.Abs(dt) / PocketSettleSeconds);
            return _ballGrowW;
        }

        /// <summary>【テスト用】描かれている球の直径[m]。</summary>
        internal float BallDrawnDiameterForTest => _ball == null ? 0f : _ball.transform.lossyScale.y;

        /// <summary>【テスト用】その野手のグラブのメッシュ。付けていなければ null。</summary>
        internal Transform GlovePropForTest(KokoSim.Engine.Match.Field.FieldPosition pos) => FielderActor(pos)?.GloveProp;
    }
}
