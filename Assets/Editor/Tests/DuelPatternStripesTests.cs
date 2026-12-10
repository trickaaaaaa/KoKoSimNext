using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using KokoSim.EditorTools;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 縦縞を型紙の座標で解く処理（<see cref="DuelPatternStripes"/>・issue #2242）。購入素体は gitignore なので合成の形で規則だけを固定する。
    /// </summary>
    public class DuelPatternStripesTests
    {
        /// <summary>格子の三角形（rows×cols の頂点）。</summary>
        private static List<int> Grid(int rows, int cols)
        {
            var tris = new List<int>();
            for (int r = 0; r < rows - 1; r++)
                for (int c = 0; c < cols - 1; c++)
                {
                    int a = r * cols + c, b = a + 1, d = a + cols, e = d + 1;
                    tris.AddRange(new[] { a, d, b, b, d, e });
                }
            return tris;
        }

        [Test]
        public void Solve_FlatSheet_GivesTheDistanceAcrossTheStripes()
        {
            const int rows = 6, cols = 9;
            var pos = new List<Vector3>();
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                    pos.Add(new Vector3(0.05f * c, 0f, 0.07f * r));
            var tris = Grid(rows, cols);
            var across = new List<Vector3>(); var w = new List<float>();
            for (int t = 0; t < tris.Count / 3; t++) { across.Add(Vector3.right); w.Add(1f); }

            var s = DuelPatternStripes.Solve(pos, tris, across, w, out var comp);

            float meanX = 0f;
            foreach (var p in pos) meanX += p.x;
            meanX /= pos.Count;
            for (int i = 0; i < pos.Count; i++)
            {
                Assert.That(comp[i], Is.EqualTo(0));
                Assert.That(s[i], Is.EqualTo(pos[i].x - meanX).Within(1e-4f), $"頂点{i}: 値＝縞に直角な向きの距離");
            }
        }

        /// <summary>
        /// 半円筒（軸＝Z）を、展開図の横を角度の2乗で歪めて展開した形。展開図の横位置をそのまま使うと縞の間隔が
        /// 場所で変わるが、解いた値は円周に沿った長さ（等間隔）になり、軸に沿って一定（縞がまっすぐ）。
        /// </summary>
        [Test]
        public void Solve_DistortedUnwrap_GivesEvenSpacingOnTheSurface_AndStraightStripes()
        {
            const int rows = 5, cols = 25;
            const float radius = 0.15f;
            var pos = new List<Vector3>(); var uv = new List<Vector2>(); var ang = new List<float>();
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    float a = Mathf.PI * c / (cols - 1);
                    pos.Add(new Vector3(radius * Mathf.Cos(a), radius * Mathf.Sin(a), 0.1f * r));
                    uv.Add(new Vector2((a / Mathf.PI) * (a / Mathf.PI), 0.2f * r));   // 横を強く歪めた展開
                    ang.Add(a);
                }
            var tris = Grid(rows, cols);
            var across = new List<Vector3>(); var w = new List<float>();
            for (int t = 0; t < tris.Count / 3; t++)
            {
                int i0 = tris[3 * t], i1 = tris[3 * t + 1], i2 = tris[3 * t + 2];
                Assert.That(DuelPatternStripes.UvFrame(pos[i0], pos[i1], pos[i2], uv[i0], uv[i1], uv[i2], out var du, out var dv), Is.True);
                across.Add(DuelPatternStripes.Across(pos[i0], pos[i1], pos[i2], dv, du, out float wt));
                w.Add(wt);
            }

            var s = DuelPatternStripes.Solve(pos, tris, across, w, out _);

            // 間隔が立体で揃う：両端の差 ≒ 半周の長さ、途中も角度に比例（弦の長さで測るぶんの僅かな誤差は許す）
            float halfCircle = Mathf.PI * radius;
            for (int c = 0; c < cols; c++)
                Assert.That(s[c] - s[0], Is.EqualTo(radius * ang[c] * (s[cols - 1] - s[0]) / halfCircle).Within(0.004f), $"列{c}: 等間隔");
            Assert.That(s[cols - 1] - s[0], Is.EqualTo(halfCircle).Within(halfCircle * 0.01f), "全幅＝半周の長さ");
            // 縞がまっすぐ：同じ角度の頂点は軸に沿ってどこでも同じ値
            for (int r = 1; r < rows; r++)
                for (int c = 0; c < cols; c++)
                    Assert.That(s[r * cols + c], Is.EqualTo(s[c]).Within(1e-3f), $"行{r} 列{c}: 縞が軸に沿う");
        }

        [Test]
        public void Solve_SeparatePieces_AreSolvedApart_WithZeroMean()
        {
            var pos = new List<Vector3>
            {
                new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1),
                new Vector3(5, 0, 0), new Vector3(6, 0, 0), new Vector3(5, 0, 1),
                new Vector3(9, 9, 9),   // どの三角形にも属さない
            };
            var tris = new List<int> { 0, 2, 1, 3, 5, 4 };
            var across = new List<Vector3> { Vector3.right, Vector3.right };
            var w = new List<float> { 1f, 1f };

            var s = DuelPatternStripes.Solve(pos, tris, across, w, out var comp);

            Assert.That(comp[0], Is.Not.EqualTo(comp[3]), "離れた型紙は別の塊");
            Assert.That(comp[6], Is.EqualTo(-1));
            Assert.That(float.IsNaN(s[6]), Is.True, "対象外は NaN");
            Assert.That(s[0] + s[1] + s[2], Is.EqualTo(0f).Within(1e-4f));
            Assert.That(s[3] + s[4] + s[5], Is.EqualTo(0f).Within(1e-4f));
            Assert.That(s[1] - s[0], Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void AlignTo_MatchesSignAndOffset_AtSharedPositions()
        {
            var pos = new List<Vector3> { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 0), new Vector3(1, 0, 0) };
            var s = new[] { 2f, 3f, 0.5f, -0.5f };   // 塊1は向きが逆で、ずれている
            var comp = new[] { 0, 0, 1, 1 };

            Assert.That(DuelPatternStripes.AlignTo(pos, s, comp, 1, 0), Is.True);

            Assert.That(s[2], Is.EqualTo(2f).Within(1e-5f));
            Assert.That(s[3], Is.EqualTo(3f).Within(1e-5f));
        }

        [Test]
        public void SplitAtZero_CutsOnTheIsoline_AndGivesEachSideItsOwnCopies()
        {
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 1) },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one },
                boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f }, new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f }, new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                },
            };
            mesh.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            var m = DuelPatternStripes.MeshArrays.From(mesh, new int[4], new Vector2[4]);
            var h = new[] { -0.25f, 0.75f, -0.25f, 0.75f };   // x = 0.25 が境目

            var side = DuelPatternStripes.SplitAtZero(m, h, i => true, out int split);

            Assert.That(split, Is.EqualTo(2));
            Assert.That(side.Length, Is.EqualTo(m.Pos.Count));
            // 境目の上の頂点は x=0.25、同じ位置に側ごとの複製が1つずつ
            int onLine = 0;
            for (int i = 4; i < m.Pos.Count; i++)
            {
                Assert.That(m.Pos[i].x, Is.EqualTo(0.25f).Within(1e-5f), $"頂点{i}は境目の上");
                onLine++;
            }
            Assert.That(onLine, Is.EqualTo(6), "切った辺3本×両側");
            // どの三角形も片側の頂点だけでできている＝両側の値が三角形の中で混ざらない
            float area = 0f;
            var tl = m.Tris[0];
            for (int t = 0; t < tl.Count; t += 3)
            {
                Assert.That(side[tl[t + 1]], Is.EqualTo(side[tl[t]]));
                Assert.That(side[tl[t + 2]], Is.EqualTo(side[tl[t]]));
                var n = Vector3.Cross(m.Pos[tl[t + 1]] - m.Pos[tl[t]], m.Pos[tl[t + 2]] - m.Pos[tl[t]]);
                Assert.That(n.y, Is.GreaterThanOrEqualTo(-1e-6f), "巻き順（上向きの面）を保つ");
                area += n.magnitude * 0.5f;
            }
            Assert.That(area, Is.EqualTo(1f).Within(1e-5f), "面積は変わらない");
            // 境目の重みは両端の混ぜ合わせ（合計1）
            var bw = m.Bw[4];
            Assert.That(bw.weight0 + bw.weight1 + bw.weight2 + bw.weight3, Is.EqualTo(1f).Within(1e-5f));
            Object.DestroyImmediate(mesh);
        }

        [Test]
        public void BakeVersion_MissingOrOlderOrGarbage_IsStale_CurrentIsNot()
        {
            int v = DuelVendorRegionBaker.BakeVersion;
            Assert.That(DuelVendorRegionBaker.IsBakeStale(null, v), Is.True, "一度も版を書いていない焼き");
            Assert.That(DuelVendorRegionBaker.IsBakeStale((v - 1).ToString(), v), Is.True);
            Assert.That(DuelVendorRegionBaker.IsBakeStale("abc", v), Is.True);
            Assert.That(DuelVendorRegionBaker.IsBakeStale(v + "\n", v), Is.False);
            Assert.That(DuelVendorRegionBaker.IsBakeStale((v + 1).ToString(), v), Is.False, "新しい焼きで古い版の checkout を開いても黙る");
        }
    }
}
