using KokoSim.Unity.Match;
using KokoSim.UnityEditorTools;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>球場メッシュ検証のフェンス高の定義（issue #2920）：上端ラインは印で外し、地面に届かない上段は本体に数える。</summary>
    public class DuelStadiumFenceHeightTests
    {
        private static Mesh TwoSubMeshes(float bodyTop, float lineTop)
        {
            var m = new Mesh { subMeshCount = 2 };
            m.vertices = new[]
            {
                new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, bodyTop, 0),
                new Vector3(0, bodyTop, 0), new Vector3(1, bodyTop, 0), new Vector3(0, lineTop, 0),
            };
            m.SetTriangles(new[] { 0, 1, 2 }, 0);
            m.SetTriangles(new[] { 3, 4, 5 }, 1);
            return m;
        }

        private static DuelStadiumMesh Asset(Mesh mesh, bool[] topLine)
        {
            var a = ScriptableObject.CreateInstance<DuelStadiumMesh>();
            a.Parts = new[] { new DuelStadiumMesh.Part { Name = "fence_outfield", Mesh = mesh, TopLine = topLine } };
            return a;
        }

        [Test]
        public void FenceBodyHeight_ExcludesMarkedTopLine()
        {
            var a = Asset(TwoSubMeshes(3.0f, 3.07f), new[] { false, true });
            Assert.AreEqual(3.0f, DuelStadiumBaker.FenceBodyHeight(a), 1e-4f);
        }

        [Test]
        public void FenceBodyHeight_CountsUpperTierThatDoesNotReachGround()
        {
            // 2段目（地面に届かない）を本体として数える＝京都4.4mのような球場
            var a = Asset(TwoSubMeshes(2.2f, 4.4f), new[] { false, false });
            Assert.AreEqual(4.4f, DuelStadiumBaker.FenceBodyHeight(a), 1e-4f);
        }

        [Test]
        public void FenceBodyHeight_HeaderOffByTenCentimetersIsDetected()
        {
            var a = Asset(TwoSubMeshes(3.0f, 3.07f), new[] { false, true });
            Assert.Greater(Mathf.Abs(DuelStadiumBaker.FenceBodyHeight(a) - 3.1f), 0.01f);
        }

        [Test]
        public void IsFenceTopMaterial_RecognizesPrefix()
        {
            Assert.IsTrue(DuelStadiumBaker.IsFenceTopMaterial("fencetop__line_orange"));
            Assert.IsFalse(DuelStadiumBaker.IsFenceTopMaterial("fence_green"));
        }
    }
}
