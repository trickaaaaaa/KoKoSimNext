using System.Collections.Generic;
using KokoSim.Engine.Players;
using KokoSim.Unity.Components;
using KokoSim.Unity.Players;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 球種チャートのストレートの丸の数（issue #2267）。最速 km/h の6km/h 刻みで1〜8（150km/h で丸8つ）。球威では変わらない。
    /// </summary>
    public class FastballDotCountTests
    {
        [TestCase(100, 1)]
        [TestCase(113, 1)]
        [TestCase(114, 2)]
        [TestCase(119, 2)]
        [TestCase(120, 3)]
        [TestCase(126, 4)]
        [TestCase(132, 5)]
        [TestCase(137, 5)]
        [TestCase(138, 6)]
        [TestCase(144, 7)]
        [TestCase(145, 7)]
        [TestCase(149, 7)]
        [TestCase(150, 8)]
        [TestCase(158, 8)]
        public void FastballDotCount_FollowsTopVelocityIn6KmhSteps(int kmh, int dots)
        {
            Assert.That(PitchChartView.FastballDotCount(kmh), Is.EqualTo(dots));
        }

        [Test]
        public void FastballDotCount_UnknownVelocity_KeepsTheOldFixedLength()
        {
            Assert.That(PitchChartView.FastballDotCount(0), Is.EqualTo(5));
        }

        [Test]
        public void ToPitchChartData_PassesTopVelocityOnlyToTheFastball()
        {
            var pitches = new List<PitchData>
            {
                new PitchData { Type = PitchType.Fastball, IsFastball = true, Kire = "S" },
                new PitchData { Type = PitchType.Slider, IsFastball = false, Kire = "B" },
            };
            var data = PitchData.ToPitchChartData(pitches, 141);
            Assert.That(data[0].TopKmh, Is.EqualTo(141));
            Assert.That(data[0].VeloText, Is.EqualTo("141"));
            Assert.That(data[1].TopKmh, Is.EqualTo(0));
        }
    }
}
