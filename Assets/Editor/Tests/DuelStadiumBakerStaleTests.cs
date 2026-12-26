using System.IO;
using KokoSim.Unity.Match;
using KokoSim.UnityEditorTools;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>比較用の観客の丸め方・板人形なしで焼いた球場は「古い」と判定される（issue #3006）。</summary>
    public class DuelStadiumBakerStaleTests
    {
        private const string TmpAssetDir = "Assets/DuelStadiumBakerStaleTestTmp";
        private string _objDir;

        [SetUp]
        public void SetUp()
        {
            _objDir = Path.Combine(Path.GetTempPath(), "kk-stale-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_objDir);
            File.WriteAllText(Path.Combine(_objDir, "t.obj"), "o t\n");
            if (!AssetDatabase.IsValidFolder(TmpAssetDir)) AssetDatabase.CreateFolder("Assets", "DuelStadiumBakerStaleTestTmp");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_objDir)) Directory.Delete(_objDir, true);
            if (AssetDatabase.IsValidFolder(TmpAssetDir)) AssetDatabase.DeleteAsset(TmpAssetDir);
        }

        private System.Collections.Generic.List<string> StaleWithBakedKey(string key)
        {
            var asset = ScriptableObject.CreateInstance<DuelStadiumMesh>();
            asset.SourceKey = key;
            AssetDatabase.CreateAsset(asset, TmpAssetDir + "/t.asset");
            return DuelStadiumBaker.StaleModels(_objDir, m => TmpAssetDir + "/" + m + ".asset");
        }

        [Test]
        public void DefaultBake_IsNotStale_AndKeyHasNoSuffix()
        {
            var obj = Path.Combine(_objDir, "t.obj");
            var key = DuelStadiumBaker.SourceKey(obj, DuelCrowdBaker.DefaultStyle, DuelCrowdBaker.DefaultBakeSprites);
            StringAssert.DoesNotContain("style=", key);
            StringAssert.DoesNotContain("nosprites", key);
            Assert.IsEmpty(StaleWithBakedKey(key));
        }

        [Test]
        public void NonDefaultStyle_IsStale()
        {
            var obj = Path.Combine(_objDir, "t.obj");
            var key = DuelStadiumBaker.SourceKey(obj, DuelCrowdBaker.CrowdStyle.FullRound, true);
            CollectionAssert.AreEqual(new[] { "t" }, StaleWithBakedKey(key));
        }

        [Test]
        public void NoSprites_IsStale()
        {
            var obj = Path.Combine(_objDir, "t.obj");
            var key = DuelStadiumBaker.SourceKey(obj, DuelCrowdBaker.DefaultStyle, false);
            CollectionAssert.AreEqual(new[] { "t" }, StaleWithBakedKey(key));
        }
    }
}
