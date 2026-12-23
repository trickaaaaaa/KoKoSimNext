using NUnit.Framework;
using KokoSim.Unity.Shell;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 練習効率の補正の週数（issue #2494）。週送りは「練習→Tick→（時計送り）→イベント発火」の順なので、
    /// 発火で足した週数Nの補正は、次の週送りからN回の練習に効き、N+1回目は 1.0 に戻る。
    /// </summary>
    public class TrainingBoostTickOrderTests
    {
        [SetUp] public void SetUp() { TrainingBoostService.Clear(); }
        [TearDown] public void TearDown() { TrainingBoostService.Clear(); }

        // 週送り1回ぶんの並び（HomeState.AdvanceWeek と同じ）。練習で読んだ倍率を返す。
        private static double AdvanceWeek(System.Action fireEvent)
        {
            var used = TrainingBoostService.MultiplierFor(1);   // RunPracticeWeek
            TrainingBoostService.Tick();                        // 練習の直後
            fireEvent?.Invoke();                                // RunEventWeek
            return used;
        }

        [TestCase(1)]
        [TestCase(4)]
        public void EventBoost_AppliesExactlyNPractices(int weeks)
        {
            AdvanceWeek(() => TrainingBoostService.Add("test", 0.85, weeks, 0));
            for (var i = 0; i < weeks; i++)
                Assert.AreEqual(0.85, AdvanceWeek(null), 1e-9, $"{i + 1}回目");
            Assert.AreEqual(1.0, AdvanceWeek(null), 1e-9, $"{weeks + 1}回目");
        }
    }
}
