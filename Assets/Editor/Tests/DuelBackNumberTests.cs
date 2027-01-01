using System.Collections.Generic;
using System.IO;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>選手の背番号（design-18 §3.6）: 布の貼り方・数字の絵・番号が本人の背中へ届くこと。</summary>
    public class DuelBackNumberTests
    {
        // ===== 背中の展開 =====

        /// <summary>奥行きが x だけで決まる面を、細かい格子の三角形で作る。</summary>
        private static (Vector3[] V, int[] T) Sheet(System.Func<float, float> depth)
        {
            const int n = 61, m = 51;
            var v = new List<Vector3>(); var t = new List<int>();
            for (int r = 0; r < m; r++)
                for (int c = 0; c < n; c++) { float x = -0.15f + c * 0.005f; v.Add(new Vector3(x, depth(x), 1.1f + r * 0.008f)); }
            for (int r = 0; r + 1 < m; r++)
                for (int c = 0; c + 1 < n; c++) { int i = r * n + c; t.AddRange(new[] { i, i + 1, i + n, i + 1, i + n + 1, i + n }); }
            return (v.ToArray(), t.ToArray());
        }

        [Test]
        public void Unwrap_OnAFlatBack_IsTheSizeAsIs()
        {
            var (v, t) = Sheet(_ => 0.1f);
            var uv = DuelBackUnwrap.Unwrap(v, t, 1.42f);
            for (int i = 0; i < v.Length; i++)
            {
                Assert.That(uv[i].x, Is.EqualTo(v[i].x).Within(1e-3f));
                Assert.That(uv[i].y, Is.EqualTo(v[i].z - 1.42f).Within(1e-3f));
            }
        }

        /// <summary>丸い背中では、真後ろから見た幅でなく、面に沿った長さになる（既知の値＝円弧の長さ）。</summary>
        [Test]
        public void Unwrap_OnARoundBack_FollowsTheSurface()
        {
            const float radius = 0.2f;
            var (v, t) = Sheet(x => Mathf.Sqrt(radius * radius - x * x));
            var uv = DuelBackUnwrap.Unwrap(v, t, 1.42f);
            for (int i = 0; i < v.Length; i++)
            {
                if (Mathf.Abs(v[i].x) > 0.12f) continue;
                Assert.That(uv[i].x, Is.EqualTo(radius * Mathf.Asin(v[i].x / radius)).Within(0.002f), "x=" + v[i].x);
            }
        }

        /// <summary>体の前側の頂点は布の範囲からずっと遠い＝胸に番号が出ない。</summary>
        [Test]
        public void Unwrap_KeepsTheChestOut()
        {
            var (v, t) = Sheet(_ => 0.1f);
            v[0].y = -0.1f;
            var uv = DuelBackUnwrap.Unwrap(v, t, 1.42f);
            Assert.That(Mathf.Abs(uv[0].x), Is.EqualTo(DuelBackUnwrap.Outside));
            Assert.That(uv[0].y, Is.EqualTo(DuelBackUnwrap.Outside));
        }

        // ===== 数字の絵 =====

        /// <summary>取り込みの設定: 大きさを丸めない（1280 のまま）・縮小段を持たない（隣の番号がにじむ）・距離をアルファのまま持つ。</summary>
        [Test]
        public void Digits_AreImportedAsDistances()
        {
            var tex = Resources.Load<Texture2D>("DuelBackNumberDigits");
            Assert.That(tex, Is.Not.Null, "Resources/DuelBackNumberDigits.png が無い（.gitignore の例外に載っているか）");
            Assert.That((tex.width, tex.height), Is.EqualTo((1280, 1280)));
            Assert.That(tex.mipmapCount, Is.EqualTo(1));
            Assert.That(tex.format, Is.EqualTo(TextureFormat.Alpha8));
        }

        /// <summary>1〜99 のどのマスにも字があり、マスの縁には掛からず、字は左右の真ん中にある。</summary>
        [Test]
        public void Digits_EveryNumberIsDrawnInTheMiddleOfItsCell()
        {
            var tex = new Texture2D(2, 2);
            try
            {
                Assert.That(tex.LoadImage(File.ReadAllBytes("Assets/KokoSim/Resources/DuelBackNumberDigits.png")), Is.True);
                var px = tex.GetPixels32();
                const int cell = 128;
                for (int n = 1; n <= 99; n++)
                {
                    int x0 = n % 10 * cell, y0 = (9 - n / 10) * cell, left = cell, right = -1, ink = 0;
                    for (int y = 0; y < cell; y++)
                        for (int x = 0; x < cell; x++)
                        {
                            if (px[(y0 + y) * tex.width + x0 + x].a <= 127) continue;
                            ink++; left = Mathf.Min(left, x); right = Mathf.Max(right, x);
                        }
                    Assert.That(ink / (float)(cell * cell), Is.InRange(0.10f, 0.50f), n + "番の字の面積");
                    Assert.That(left, Is.GreaterThanOrEqualTo(6), n + "番が左の縁に近い");
                    Assert.That(left - (cell - 1 - right), Is.InRange(-3, 3), n + "番が真ん中に無い");
                }
            }
            finally { Object.DestroyImmediate(tex); }
        }

        // ===== 番号が本人の背中へ届く =====

        private static DuelFieldIdentity Defense(int first, double build = 0)
        {
            var map = new Dictionary<FieldPosition, DuelPlayerIdentity>();
            int n = first;
            foreach (var p in new[] { FieldPosition.Pitcher, FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
                         FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField })
                map[p] = new DuelPlayerIdentity("選手" + n, n++) { Build = build };
            return new DuelFieldIdentity(map);
        }

        private static DuelStageRig Rig()
        {
            var rig = new DuelStageRig();
            if (rig.Available && rig.BackNumberForTest("pitcher").Number >= 0) return rig;
            rig.Dispose();
            Assert.Ignore("購入素体が無い環境では背番号を出さない（無地のまま）");
            return null;
        }

        [Test]
        public void Numbers_ReachThePitcherCatcherAndBatter_AndFollowSubstitutions()
        {
            using var rig = Rig();
            rig.SetDefenseBuilds(Defense(1));
            rig.BatterNumber = 9;
            Assert.That(rig.BackNumberForTest("pitcher").Number, Is.EqualTo(1));
            Assert.That(rig.BackNumberForTest("catcher").Number, Is.EqualTo(2));
            Assert.That(rig.BackNumberForTest("batter").Number, Is.EqualTo(9));
            rig.SetDefenseBuilds(Defense(11, build: 1));   // 投手交代
            rig.BatterNumber = 15;                         // 代打
            Assert.That(rig.BackNumberForTest("pitcher").Number, Is.EqualTo(11));
            Assert.That(rig.BackNumberForTest("pitcher").Build, Is.EqualTo(1f), "体が太くても布は同じ大きさ（体つきをシェーダへ渡す）");
            Assert.That(rig.BackNumberForTest("batter").Number, Is.EqualTo(15));
            Assert.That(rig.BackNumberForTest("umpire").Number, Is.EqualTo(-1), "審判に背番号は無い");
        }

        /// <summary>番号の無い選手（0）と、絵に無い番号は、何も出さない（よその番号を出さない）。</summary>
        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(100)]
        public void NoNumber_LeavesTheBackPlain(int number)
        {
            using var rig = Rig();
            rig.BatterNumber = 7;
            rig.BatterNumber = number;
            Assert.That(rig.BackNumberForTest("batter").Number, Is.EqualTo(0));
        }

        /// <summary>左投手・左打者は体を左右反転して出す。番号の読み向きも一緒に切り替わらないと、鏡文字になる。</summary>
        [Test]
        public void MirroredActors_FlipTheReadingDirection()
        {
            using var rig = Rig();
            rig.SetDefenseBuilds(Defense(1));
            rig.BatterNumber = 4;
            foreach (var (batterLeft, pitcherLeft) in new[] { (false, false), (true, true), (false, true), (true, false), (false, false) })
            {
                rig.SetHandedness(batterLeft, pitcherLeft);
                Assert.That(rig.BackNumberForTest("pitcher").Mirrored, Is.EqualTo(pitcherLeft), $"投手 左={pitcherLeft}");
                Assert.That(rig.BackNumberForTest("batter").Mirrored, Is.EqualTo(batterLeft), $"打者 左={batterLeft}");
            }
        }
    }
}
