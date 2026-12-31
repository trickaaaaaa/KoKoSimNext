using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 捕手のプロテクターを背中で留めるベルト（issue #3558）。オーナー指摘「両肩から背中に回して留めているのに、今そうなってない」。
    /// 以前は固定の位置の棒で、体に埋もれて黒い筋が2本浮いて見えた。
    /// </summary>
    public class CatcherHarnessViewTests
    {
        private DuelStageRig _rig;

        [OneTimeSetUp]
        public void SetUp()
        {
            _rig = new DuelStageRig(); if (!_rig.Available) { _rig.Dispose(); _rig = null; Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            _rig.EnsureSize(64, 48);
        }

        [OneTimeTearDown]
        public void TearDown() => _rig?.Dispose();

        /// <summary>しゃがむ・走る・投げる・倒れ込んで触る動きでも、体つきが違っても、背中に埋もれず、離れない。</summary>
        [Test]
        public void Belt_StaysOnTheBack(
            [Values("idle@0.5", "run@0.3", "AA_Baseball_Catcher_Throwing@0.9", "AA_Baseball_Catcher_Throwing@1.35", "AA_Baseball_Catcher_Tag_Out@0.6")] string pose,
            [Values(0f, 1f)] float build)
        {
            var p = pose.Split('@');
            Assert.That(_rig.PoseCatcherForTest(p[0], float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture), build), Is.True, "収録が無い");
            if (build > 0f && _rig.BuildForTest("catcher") < 0f) Assert.Ignore("体つきの差が入っていない焼き（KokoSim/Duel/選手の顔と領域を作り直す）");
            var m = _rig.MeasureCatcherHarness();
            TestContext.WriteLine($"面からの離れ {m.Min * 1000f:F1}〜{m.Max * 1000f:F1}mm・{m.Count}点");
            Assert.That(m.Count, Is.GreaterThan(100), "ベルトが無い");
            Assert.That(m.Min, Is.GreaterThan(0f), $"ベルトが上衣に {-m.Min * 1000f:F0}mm 埋もれている");
            Assert.That(m.Max, Is.LessThan(0.035f), $"ベルトが背中から {m.Max * 1000f:F0}mm 浮いている");
        }

        /// <summary>球審はプロテクターを服の下に着るので、背中にベルトを出さない。</summary>
        [Test]
        public void OnlyTheCatcherWearsIt()
        {
            Assert.That(_rig.BackStrapsForTest("catcher"), Is.EqualTo("chest-harness"));
            Assert.That(_rig.BackStrapsForTest("umpire"), Is.Empty);
        }
    }
}
