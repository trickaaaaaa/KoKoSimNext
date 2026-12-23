using System.Collections.Generic;
using System.Reflection;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>怪我の通知を取り出しても、特殊能力の通知が消えない（issue #2498）。</summary>
    public class SkillNoticeSurvivesInjuryDrainTests
    {
        [Test]
        public void DrainInjuryNotices_DoesNotClearSkillNotices()
        {
            var gs = GameSession.Current;
            var f = typeof(GameSession).GetField("_skillNotices", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(f);
            var list = (List<SkillChangeNotice>)f.GetValue(gs);
            gs.DrainSkillNotices();
            list.Add(new SkillChangeNotice(null, default, default, default));
            try
            {
                gs.DrainInjuryNotices();
                Assert.AreEqual(1, gs.DrainSkillNotices().Count);
            }
            finally { list.Clear(); }
        }
    }
}
