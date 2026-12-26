using System.Collections.Generic;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>Shell の「定数 ^ 年度」の種が、用途どうしで年度1〜200のどこでも重ならないこと（#3029・不変条件#2）。</summary>
    public class YearStreamsTests
    {
        [Test]
        public void Seeds_NeverCollide_AcrossStreamsAndYears()
        {
            var seen = new Dictionary<ulong, string>();
            foreach (var (name, stream) in YearStreams.WithYear)
            {
                for (var year = 1; year <= 200; year++)
                {
                    var seed = stream ^ (ulong)year;
                    var who = name + "@" + year;
                    Assert.IsFalse(seen.TryGetValue(seed, out var other), $"{who} が {other} と同じ種");
                    seen[seed] = who;
                }
            }
            foreach (var (name, stream) in YearStreams.WithoutYear)
            {
                Assert.IsFalse(seen.TryGetValue(stream, out var other), $"{name} が {other} と同じ種");
                seen[stream] = name;
            }
        }
    }
}
