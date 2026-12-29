using NUnit.Framework;
using UnityEngine;
using KokoSim.Unity.Match;

namespace KokoSim.EditorTests
{
    /// <summary>対決ビューの較正の版上げ（design-18 §8.1）。</summary>
    public class DuelCalibrationUpgradeTests
    {
        [Test]
        public void V26_MovesHelmetDeeper_AndKeepsOtherTunedValues()
        {
            // v25 で保存された調整済みJSON（浅い被り＋監督が動かした別の項目）
            var saved = DuelCalibration.Default;
            saved.Version = 25;
            saved.HelmetOffset = new Vector3(-0.003f, -0.014f, -0.052f);
            saved.IdleYawDeg = 112f;

            var up = DuelCalibration.Upgrade(saved);

            Assert.That(up.HelmetOffset, Is.EqualTo(DuelCalibration.Default.HelmetOffset), "浅い被りが生き続けない");
            Assert.That(up.HelmetOffset.y, Is.EqualTo(-0.055f).Within(1e-6f));
            Assert.That(up.IdleYawDeg, Is.EqualTo(112f), "その版で動かした項目以外は調整値のまま");
        }

        [Test]
        public void V27_FillsBatterTopItems_MovesTheStance_AndKeepsOtherTunedValues()
        {
            // v26 で保存された調整済みJSON＝新項目は 0 埋め・立ち位置は旧値。監督が動かした別の項目つき
            var saved = DuelCalibration.Default;
            saved.Version = 26;
            saved.TopOpenDeg = 0f;
            saved.TopBatMinElevDeg = 0f;
            saved.StrideSquare = 0f;
            saved.HipHold = 0f;
            saved.BatterX = -0.96f;
            saved.IdleYawDeg = 112f;

            var up = DuelCalibration.Upgrade(saved);

            Assert.That(up.TopOpenDeg, Is.EqualTo(35f), "トップの開き戻しが 0 のまま");
            Assert.That(up.TopBatMinElevDeg, Is.EqualTo(60f), "バットの仰角の下限が 0 のまま");
            Assert.That(up.StrideSquare, Is.EqualTo(0.5f), "踏み出しの寄せが 0 のまま");
            Assert.That(up.HipHold, Is.EqualTo(0.5f), "腰の抑えが 0 のまま");
            Assert.That(up.BatterX, Is.EqualTo(DuelCalibration.Default.BatterX).Within(1e-6f), "踏み出しを寄せたのに立ち位置が旧のまま＝芯が球から遠い");
            Assert.That(up.IdleYawDeg, Is.EqualTo(112f), "その版で動かした項目以外は調整値のまま");

            // いまの版で保存された値は触らない（立ち位置を調整し直したJSONが巻き戻らない）
            var tuned = DuelCalibration.Default;
            tuned.BatterX = -0.93f;
            tuned.TopOpenDeg = 28f;
            var same = DuelCalibration.Upgrade(tuned);
            Assert.That(same.BatterX, Is.EqualTo(-0.93f));
            Assert.That(same.TopOpenDeg, Is.EqualTo(28f));
        }

        [Test]
        public void V28_MovesTheStance_ForTheSwingRebase_AndKeepsOtherTunedValues()
        {
            // v27 で保存された調整済みJSON＝スイング中の横ずれ補正が働く前の立ち位置（#2652）
            var saved = DuelCalibration.Default;
            saved.Version = 27;
            saved.BatterX = -0.90f;
            saved.IdleYawDeg = 112f;

            var up = DuelCalibration.Upgrade(saved);

            Assert.That(up.BatterX, Is.EqualTo(-0.75f).Within(1e-6f), "補正が働くのに立ち位置が旧のまま＝接触の芯が球から約13cm遠い");
            Assert.That(up.IdleYawDeg, Is.EqualTo(112f), "その版で動かした項目以外は調整値のまま");
        }

        [Test]
        public void V29_ThinsTheOverlayLines_ForTheColorMask_AndKeepsOtherTunedValues()
        {
            // v28 で保存された調整済みJSON＝重ね描きが描画先のアルファに書いていた頃の濃さ（#2659）
            var saved = DuelCalibration.Default;
            saved.Version = 28;
            saved.ZoneLineAlpha = 0.22f;
            saved.ZoneFillAlpha = 0.05f;
            saved.BattedTrailAlpha = 0.25f;
            saved.BatTrailFillAlpha = 0.20f;
            saved.BatTrailEdgeAlpha = 0.50f;
            saved.IdleYawDeg = 112f;

            var up = DuelCalibration.Upgrade(saved);

            Assert.That(up.ZoneLineAlpha, Is.EqualTo(0.06f).Within(1e-6f));
            Assert.That(up.ZoneFillAlpha, Is.EqualTo(0.01f).Within(1e-6f));
            Assert.That(up.BattedTrailAlpha, Is.EqualTo(0.06f).Within(1e-6f));
            Assert.That(up.BatTrailFillAlpha, Is.EqualTo(0f), "v30 で面は出さなくなった");
            Assert.That(up.BatTrailEdgeAlpha, Is.EqualTo(0.18f).Within(1e-6f));
            Assert.That(up.IdleYawDeg, Is.EqualTo(112f), "その版で動かした項目以外は調整値のまま");
        }

        [Test]
        public void V30_DropsTheBatTrailFill_ForTheFinerPose_AndKeepsOtherTunedValues()
        {
            // v29 で保存された調整済みJSON＝ポーズが12コマで、隙間を面で埋めていた頃の値
            var saved = DuelCalibration.Default;
            saved.Version = 29;
            saved.BatTrailFillAlpha = 0.05f;
            saved.BatTrailMinDegPerFrame = 25f;
            saved.BatTrailEdgeAlpha = 0.33f;

            var up = DuelCalibration.Upgrade(saved);

            Assert.That(up.BatTrailFillAlpha, Is.EqualTo(0f));
            Assert.That(up.BatTrailMinDegPerFrame, Is.EqualTo(10f).Within(1e-6f), "1コマの回転が小さくなったぶん、線を引き始める角度も小さく");
            Assert.That(up.BatTrailEdgeAlpha, Is.EqualTo(0.33f).Within(1e-6f), "その版で動かした項目以外は調整値のまま");
        }
    }
}
