using System.Linq;
using KokoSim.Unity.Match;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 対決ビューの一枚絵の背景（DuelStageRig.Backdrop）が、専用モデルを持つ球場ぜんぶに3段の入りぶん揃っていること。
    /// 無くても3Dの球場が映るだけで動くので、描き忘れは絵を見るまで気づけない。描くのは tools/duel-backdrop-all.py。
    /// </summary>
    public class StadiumBackdropTests
    {
        [Test]
        public void EveryStadiumModel_HasBackdropForEachTurnout()
        {
            var models = StadiumCatalogProvider.All.Select(s => s.Model).Where(m => !string.IsNullOrEmpty(m)).Distinct().ToList();
            Assert.That(models.Count, Is.GreaterThan(40), "球場の一覧が読めていない");
            var missing = (from m in models
                           from t in new[] { "sparse", "half", "full" }
                           let name = $"DuelBackdrop_{m}_{t}"
                           where Resources.Load<Texture2D>(name) == null
                           select name).ToList();
            Assert.That(missing, Is.Empty, "背景の絵が無い（python3 tools/duel-backdrop-all.py <モデル名> で描く）");
        }

        /// <summary>試合の画面（DuelStageRig）を開いて閉じても Material が残らない（#3153）。</summary>
        [Test]
        public void StageRig_OpenAndDispose_LeavesNoMaterials()
        {
            int N(string n) => Resources.FindObjectsOfTypeAll<GameObject>().Count(g => g.name == n);
            int Count() => Resources.FindObjectsOfTypeAll<Material>().Length;
            // 初回はシェーダ等の共有物が増えるので、1回開閉してから数える
            int bd0 = N("duel-backdrop"), gd0 = N("duel-ground-decal");
            var w = new DuelStageRig();
            if (!w.Available) Assert.Ignore("rig unavailable");
            try
            {
                w.EnsureSize(320, 180); w.RenderNow();
                // この rig が背景板と地面の模様を実際に作ったこと（ほかの rig の残り物では通らないよう、増えたかで見る）
                Assert.That(N("duel-backdrop"), Is.EqualTo(bd0 + 1), "背景板が作られていない");
                Assert.That(N("duel-ground-decal"), Is.EqualTo(gd0 + 1), "地面の模様が作られていない");
            }
            finally { w.Dispose(); }
            int before = Count();
            for (int i = 0; i < 3; i++)
            {
                var rig = new DuelStageRig();
                rig.EnsureSize(320, 180);
                rig.RenderNow();
                rig.Dispose();
            }
            Assert.That(Count(), Is.EqualTo(before), "開閉のたびに Material が残っている");
        }
    }
}
