using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 捕手の捕り方は、投手の狙いでなく、実際に来た高さで選ぶ（issue #3614）。オーナー指摘「真ん中付近や普通の低めの球なのに、
    /// ワンバン付近かのようなキャッチングをする」を見張る。
    /// </summary>
    public class CatcherCatchFormTests
    {
        // 来た高さ・狙いの高さ・捕り方（C＝ふつう・U＝高め・D＝下からすくう）
        [TestCase(0.78f, 0.78f, "C")]
        [TestCase(0.78f, 0.30f, "C", Description = "低めを狙って真ん中へ")]
        [TestCase(0.60f, 0.25f, "C", Description = "低めを狙って低めのストライク")]
        [TestCase(0.50f, 0.50f, "C")]
        [TestCase(0.42f, 0.42f, "C", Description = "普通の低めのボール")]
        [TestCase(0.35f, 0.35f, "C")]
        [TestCase(0.30f, 0.30f, "D")]
        [TestCase(0.20f, 0.65f, "D", Description = "真ん中を狙ってワンバウンド寸前")]
        [TestCase(0.95f, 0.95f, "U")]
        [TestCase(0.95f, 0.60f, "U", Description = "真ん中を狙って高めへ")]
        public void CatchFollowsWhereTheBallArrives(float plate, float aim, string form)
        {
            using var rig = new DuelStageRig();
            if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
            const float dt = 1f / 60f;
            rig.EnsureSize(64, 48); rig.ResetForNewPlateAppearance();
            for (int i = 0; i < 48; i++) rig.Tick(dt);
            rig.OnPitchReleased(-1f, DuelPitchOutcome.CalledStrike, new DuelPitchFlight(0f, plate, 0f, aim, 0.47f, 0.3f, 0f));
            var at = rig.CatchFormForTest();
            Assert.That(at.Arrived, Is.False, "前提: まだ捕っていない");
            for (int i = 0; i < 90 && !at.Arrived; i++) { rig.Tick(dt); at = rig.CatchFormForTest(); }
            Assert.That(at.Arrived, Is.True, "前提: 捕る所まで進んだ");
            Assert.That(at.Clip, Does.EndWith("Catching_" + form), $"高さ{plate:F2}m（狙い{aim:F2}m）の捕り方");
            Assert.That(at.PocketToBallM, Is.LessThan(0.07f), $"高さ{plate:F2}m（狙い{aim:F2}m）: ミットのくぼみが球から{at.PocketToBallM * 100f:F0}cm 離れている");
        }
    }
}
