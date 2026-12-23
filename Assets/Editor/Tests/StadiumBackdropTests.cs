using System.Linq;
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
    }
}
