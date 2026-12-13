using KokoSim.Engine.Match.Field;
using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 内野の短い送球の収録の選び方（issue #2344）。下手のトスは塁のすぐ近くで捕ったときだけ。遊撃手・二塁手の定位置から二塁
    /// （12〜14m）は横手の速い送球（type01）。
    /// </summary>
    public sealed class FieldThrowTossThresholdTests
    {
        private const string Toss = "AA_Baseball_Defender_Pass_the_ball_type02";
        private const string Snap = "AA_Baseball_Defender_Pass_the_ball_type01";

        [TestCase(FieldPosition.Shortstop, 12f)]
        [TestCase(FieldPosition.SecondBase, 13.5f)]
        [TestCase(FieldPosition.ThirdBase, 9f)]
        public void DoublePlayFeedFromTheUsualSpot_IsNotAToss(FieldPosition pos, float dist)
            => Assert.AreEqual(Snap, DuelStageRig.FieldThrowClipNameForTest(pos, dist));

        [TestCase(FieldPosition.Shortstop, 4f)]
        [TestCase(FieldPosition.FirstBase, 5f)] // 一塁手→ベースカバーの投手
        [TestCase(FieldPosition.SecondBase, 2.5f)]
        public void CloseToTheBase_IsStillAToss(FieldPosition pos, float dist)
            => Assert.AreEqual(Toss, DuelStageRig.FieldThrowClipNameForTest(pos, dist));

        [Test]
        public void TossThreshold_IsAFewSteps()
            => Assert.That(DuelStageRig.FieldThrowTossMaxDistM, Is.InRange(4f, 7f));
    }
}
