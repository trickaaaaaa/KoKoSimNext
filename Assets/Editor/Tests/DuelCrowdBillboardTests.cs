using System.IO;
using System.Linq;
using KokoSim.Unity.Match;
using KokoSim.UnityEditorTools;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 観客の板ポリ（issue #1978・案E）。同じ席の抽選のまま、1人＝板1枚（三角形2つ）になること、
    /// 既定の丸め方（案A）の焼き結果が変わらないこと、型抜きの絵が人型であることを見張る。
    /// </summary>
    public class DuelCrowdBillboardTests
    {
        private static string SeatsPath() =>
            Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? "", "data/stadiums/standard.seats.tsv");

        private static (int people, int tris, int parts, bool billboard) Bake(DuelCrowdBaker.CrowdStyle style)
        {
            var prev = DuelCrowdBaker.Style;
            try
            {
                DuelCrowdBaker.Style = style;
                var parts = DuelCrowdBaker.Build(SeatsPath(), out var people, out var tris);
                var all = parts.All(p => p.Billboard);
                foreach (var p in parts) Object.DestroyImmediate(p.Mesh);
                return (people, tris, parts.Count, all);
            }
            finally { DuelCrowdBaker.Style = prev; }
        }

        [Test]
        public void Billboard_IsTwoTrianglesPerPerson_WithSamePeopleAsBox()
        {
            Assume.That(File.Exists(SeatsPath()), "座席TSVが無い");
            var box = Bake(DuelCrowdBaker.CrowdStyle.Box);
            var bb = Bake(DuelCrowdBaker.CrowdStyle.Billboard);
            Assert.AreEqual(box.people, bb.people, "席の抽選は案によらず同じ");
            Assert.AreEqual(bb.people * 2, bb.tris, "1人＝三角形2つ");
            Assert.IsTrue(bb.billboard, "板ポリの部位は Billboard が立つ");
            Assert.AreEqual(DuelCrowdBaker.Layers, bb.parts, "客の入りの3層は変わらない");
        }

        [Test]
        public void Default_IsShadeRound_AndNotBillboard()
        {
            Assert.AreEqual(DuelCrowdBaker.CrowdStyle.ShadeRound, DuelCrowdBaker.Style);
            Assume.That(File.Exists(SeatsPath()), "座席TSVが無い");
            Assert.IsFalse(Bake(DuelCrowdBaker.CrowdStyle.ShadeRound).billboard);
        }

        [Test]
        public void Silhouette_IsAHumanShape_HeadOnTopOfBody()
        {
            var tex = DuelCrowdBillboardTexture.Create();
            try
            {
                Color32 At(float u, float v) =>
                    tex.GetPixel(Mathf.FloorToInt(u * tex.width), Mathf.FloorToInt(v * tex.height));
                var head = (Color32)At(0.5f, 0.835f);          // 頭の中心（肌）
                var hair = (Color32)At(0.5f, 0.835f + 0.10f);  // 頭の上側（髪／帽子）
                var body = (Color32)At(0.5f, 0.30f);           // 胴
                var cornerOut = (Color32)At(0.02f, 0.69f);     // 肩の外（丸く削れている）
                var besideHead = (Color32)At(0.05f, 0.85f);    // 頭の横（透明）
                Assert.Greater(head.a, 200, "頭は不透明");
                Assert.Greater(head.r, 200, "頭の中心は肌");
                Assert.Greater(hair.g, 200, "頭の天は髪／帽子");
                Assert.Greater(body.a, 200, "胴は不透明");
                Assert.Less(body.r, 20, "胴は肌でも髪でもない（頂点カラーの服の色）");
                Assert.Less(cornerOut.a, 60, "肩の角は丸く抜ける");
                Assert.Less(besideHead.a, 60, "頭の横は抜ける");
            }
            finally { Object.DestroyImmediate(tex); }
        }
    }
}
