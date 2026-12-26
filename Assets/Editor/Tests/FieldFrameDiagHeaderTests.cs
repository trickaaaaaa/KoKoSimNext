using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>守備カメラの実測 TSV の見出しと行の列数が揃うこと（issue #3006）。</summary>
    public class FieldFrameDiagHeaderTests
    {
        [Test]
        public void Header_HasSameColumnCountAsRow()
        {
            var rig = new DuelStageRig();
            try
            {
                Assume.That(rig.Available, "リグが組めない環境");
                var row = rig.FieldFrameDiagForCapture(0f).Split('\t');
                var header = DuelStageRig.FieldFrameDiagHeader.Split('\t');
                Assert.AreEqual(row.Length, header.Length, "見出しと行の列数が違う");
                Assert.AreEqual("stationY", header[header.Length - 1]);
            }
            finally { rig.Dispose(); }
        }
    }
}
