using KokoSim.Engine.Match.Field;
using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>外野フェンスの距離の数字: 両端は公称の両翼（球場データ）、中間は実距離（#2967）。</summary>
    public class FenceMarkValueTests
    {
        [TestCase(95.0, 95.0, 122.0)]
        [TestCase(92.0, 92.0, 118.0)]
        [TestCase(100.0, 100.0, 125.0)]
        [TestCase(97.5, 97.5, 120.0)]
        [TestCase(95.0, 100.0, 122.0)]
        public void EndMarks_AreNominalWingDistances(double left, double right, double center)
        {
            DuelStageRig.InitialField = new FieldGeometry { LeftFenceM = left, RightFenceM = right, CenterFenceM = center };
            DuelStageRig rig;
            try { rig = new DuelStageRig(); }
            finally { DuelStageRig.InitialField = null; }
            float[] deg = { -43f, -22.5f, 0f, 22.5f, 43f };
            Assert.AreEqual((int)System.Math.Round(left, System.MidpointRounding.AwayFromZero),
                rig.FenceMarkValue(0, 5, deg[0] * UnityEngine.Mathf.Deg2Rad));
            Assert.AreEqual((int)System.Math.Round(right, System.MidpointRounding.AwayFromZero),
                rig.FenceMarkValue(4, 5, deg[4] * UnityEngine.Mathf.Deg2Rad));
            Assert.AreEqual(UnityEngine.Mathf.RoundToInt((float)center), rig.FenceMarkValue(2, 5, 0f));
        }
    }
}
