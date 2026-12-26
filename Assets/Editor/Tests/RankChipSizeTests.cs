using System;
using KokoSim.Unity.Components;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>ランクチップの大きさ（issue #3014 項目2）。Normal 以外の全部の値で大きさのクラスが付く。</summary>
    public class RankChipSizeTests
    {
        [Test]
        public void RankChipLegacy_EverySizeExceptNormal_GetsASizeClass()
        {
            foreach (RankChipSize size in Enum.GetValues(typeof(RankChipSize)))
            {
                var chip = UiComponents.RankChipLegacy("A", size);
                var hasSize = chip.ClassListContains("grade--sm") || chip.ClassListContains("grade--lg") || chip.ClassListContains("grade--xl");
                Assert.AreEqual(size != RankChipSize.Normal, hasSize, "RankChipLegacy " + size);
            }
        }

        [Test]
        public void RankChip_EverySizeExceptNormal_GetsASizeClass()
        {
            foreach (RankChipSize size in Enum.GetValues(typeof(RankChipSize)))
            {
                var chip = UiComponents.RankChip("A", size);
                var hasSize = chip.ClassListContains("rank-chip--sm") || chip.ClassListContains("rank-chip--lg") || chip.ClassListContains("rank-chip--xl");
                Assert.AreEqual(size != RankChipSize.Normal, hasSize, "RankChip " + size);
            }
        }
    }
}
