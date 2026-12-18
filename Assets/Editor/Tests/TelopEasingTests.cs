using KokoSim.Unity.Match.Telops;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>「出て・止まって・消える」の共通の式（ホームラン・サヨナラ・判定テロップ）。</summary>
    public class TelopEasingTests
    {
        private static void Pop(double t, out double scale, out double opacity)
            => TelopEasing.Pop(t, TelopEasing.PopInSeconds, TelopEasing.PopHoldUntil, TelopEasing.PopTotalSeconds,
                TelopEasing.PopInScale, TelopEasing.PopOutScale, out scale, out opacity);

        [Test]
        public void Pop_StartsSmallAndInvisible()
        {
            Pop(0.0, out var scale, out var opacity);
            Assert.AreEqual(TelopEasing.PopInScale, scale, 1e-6);
            Assert.AreEqual(0.0, opacity, 1e-6);
        }

        [Test]
        public void Pop_HoldsAtFullSize()
        {
            Pop(1.5, out var scale, out var opacity);
            Assert.AreEqual(1.0, scale, 1e-9);
            Assert.AreEqual(1.0, opacity, 1e-9);
        }

        [Test]
        public void Pop_EndsSlightlyLargerAndInvisible()
        {
            Pop(TelopEasing.PopTotalSeconds, out var scale, out var opacity);
            Assert.AreEqual(TelopEasing.PopOutScale, scale, 1e-6);
            Assert.AreEqual(0.0, opacity, 1e-6);
        }
    }
}
