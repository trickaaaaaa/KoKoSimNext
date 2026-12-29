using KokoSim.Engine.Nation;
using KokoSim.Unity.Scout;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>スカウト画面の競合校の格上／同格は、トップバーと同じ四捨五入後のランクで比べる（issue #2971）。</summary>
    public class ScoutHomeTierDisplayTests
    {
        [Test]
        public void HomeTier_At49Point6_IsD_LikeTopBar()
        {
            Assert.AreEqual(Tier.D, ScoutState.HomeTierOf(49.6));
        }

        [Test]
        public void RivalWord_D_At49Point6_IsSameRank()
        {
            Assert.AreEqual("同格", ScoutState.RivalWord(Tier.D, ScoutState.HomeTierOf(49.6)));
        }
    }
}
