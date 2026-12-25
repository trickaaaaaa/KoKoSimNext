using System.IO;
using System.Linq;
using KokoSim.Unity.Match;
using KokoSim.UnityEditorTools;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// ブラウザ体験版のビルドで容量を削る仕掛け（WebDemoBuild・#1323）の見張り。
    /// ビルドそのもの（数分）は回さず、外すもの・戻す処理・索引の素体だけを確かめる。
    /// </summary>
    public class WebDemoBuildTests
    {
        /// <summary>残す球場（標準・甲子園）は外さず、それ以外の焼いた球場は全部外す。</summary>
        [Test]
        public void StadiumsToPark_KeepsStandardAndKoshienOnly()
        {
            var parked = WebDemoBuild.StadiumsToPark().Select(Path.GetFileNameWithoutExtension).ToList();
            foreach (var m in WebDemoBuild.KeptStadiumModels)
            {
                var name = DuelStadiumMesh.ResourceNameFor(m);
                Assert.IsNotNull(Resources.Load<DuelStadiumMesh>(name), $"残す球場 {name} が焼かれていない");
                CollectionAssert.DoesNotContain(parked, name, $"残す球場 {name} を外している");
            }
            Assume.That(parked.Count, Is.GreaterThan(0), "外す球場が手元に無い（焼いていない環境）");
            Assert.That(parked.All(n => n.StartsWith(DuelStadiumMesh.ResourceName + "_")), "球場以外を外そうとしている");
        }

        /// <summary>球場ごとの背景の絵も、残す球場（標準・甲子園）のぶん以外はブラウザ版から外す。</summary>
        [Test]
        public void BackdropsToPark_KeepsStandardAndKoshienOnly()
        {
            var parked = WebDemoBuild.BackdropsToPark().Select(Path.GetFileNameWithoutExtension).ToList();
            CollectionAssert.Contains(parked, "DuelBackdrop_akita_full");
            CollectionAssert.DoesNotContain(parked, "DuelBackdrop_standard_full");
            CollectionAssert.DoesNotContain(parked, "DuelBackdrop_koshien_full");
        }

        /// <summary>
        /// ブラウザ版は場内放送の声のフォルダを隠す（2026-12-06 オーナー判断・容量のため）。隠すフォルダに
        /// MatchAnnouncer が読む声が入っていること（フォルダを動かしたのに表を直し忘れると、声がブラウザ版へ戻る）。
        /// </summary>
        [Test]
        public void HiddenResourceDirs_HoldsAnnouncerVoices()
        {
            CollectionAssert.IsSubsetOf(KokoSim.EditorTools.PlayerBuilder.DemoExcludedResourceDirs, WebDemoBuild.HiddenResourceDirs);
            var clip = Resources.Load<AudioClip>("Voice/KyushuSora/Announce/order_1");
            Assume.That(clip, Is.Not.Null, "場内放送の声が手元に無い（素材リポジトリを取っていない環境）");
            var path = AssetDatabase.GetAssetPath(clip);
            Assert.That(WebDemoBuild.HiddenResourceDirs.Any(d => path.StartsWith(d + "/")), Is.True,
                $"場内放送の声 {path} がブラウザ版で隠すフォルダに入っていない");
        }

        /// <summary>退避した球場が、後始末で元の場所へ戻る（途中で落ちても次のビルドで戻る仕組みの要）。</summary>
        [Test]
        public void RestoreLeftovers_MovesParkedStadiumsBack()
        {
            var target = WebDemoBuild.StadiumsToPark().FirstOrDefault();
            Assume.That(target, Is.Not.Null, "外す球場が手元に無い（焼いていない環境）");
            var guid = AssetDatabase.AssetPathToGUID(target);
            try
            {
                if (!AssetDatabase.IsValidFolder(WebDemoBuild.ParkDir))
                    AssetDatabase.CreateFolder("Assets", WebDemoBuild.ParkDir.Substring("Assets/".Length));
                Assert.That(AssetDatabase.MoveAsset(target, WebDemoBuild.ParkDir + "/" + Path.GetFileName(target)), Is.Empty);
                Assert.IsNull(Resources.Load<DuelStadiumMesh>(Path.GetFileNameWithoutExtension(target)), "退避しても Resources から引けてしまう");

                WebDemoBuild.RestoreLeftovers();

                Assert.That(AssetDatabase.GUIDToAssetPath(guid), Is.EqualTo(target), "元の場所へ戻っていない");
                Assert.IsFalse(AssetDatabase.IsValidFolder(WebDemoBuild.ParkDir), "退避先が残っている");
            }
            finally
            {
                WebDemoBuild.RestoreLeftovers();
            }
        }

        /// <summary>
        /// 写真系の画像は、ビルドの間だけ WebGL 向けの最大サイズが下がり、後始末で .meta まで元どおりに戻る。
        /// </summary>
        [Test]
        public void CapTextureSizes_ShrinksForWebGLAndRestoresMeta()
        {
            var (dir, filter, maxSize, _) = WebDemoBuild.TextureCaps[0];
            var path = AssetDatabase.FindAssets(filter, new[] { dir }).Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault();
            Assume.That(path, Is.Not.Null, "縮める画像が手元に無い");
            var metaBefore = File.ReadAllText(path + ".meta");
            try
            {
                WebDemoBuild.CapTextureSizes();
                var s = ((TextureImporter)AssetImporter.GetAtPath(path)).GetPlatformTextureSettings("WebGL");
                Assert.IsTrue(s.overridden, "WebGL の上書きが立っていない");
                Assert.That(s.maxTextureSize, Is.EqualTo(maxSize));
            }
            finally
            {
                WebDemoBuild.RestoreLeftovers();
            }
            Assert.That(File.ReadAllText(path + ".meta"), Is.EqualTo(metaBefore), ".meta が元どおりに戻っていない");
        }

        /// <summary>
        /// 球場の絵（取り込みは「圧縮なし」）は、ビルドの間だけ WebGL 向けに圧縮され、大きさは変わらず、
        /// 後始末で .meta まで元どおりに戻る（Web 版の容量・2026-12-06 に 143MB まで膨らんだ）。
        /// </summary>
        [Test]
        public void CapTextureSizes_CompressesStadiumPicturesForWebGLAndRestoresMeta()
        {
            const string path = "Assets/KokoSim/Resources/DuelGround_standard.png";
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            Assume.That(imp, Is.Not.Null, "球場の地面の絵が手元に無い");
            Assume.That(imp.GetDefaultPlatformTextureSettings().textureCompression,
                Is.EqualTo(TextureImporterCompression.Uncompressed), "取り込みがもう圧縮になっている");
            var sizeBefore = imp.GetDefaultPlatformTextureSettings().maxTextureSize;
            var metaBefore = File.ReadAllText(path + ".meta");
            try
            {
                WebDemoBuild.CapTextureSizes();
                var s = ((TextureImporter)AssetImporter.GetAtPath(path)).GetPlatformTextureSettings("WebGL");
                Assert.IsTrue(s.overridden, "WebGL の上書きが立っていない");
                Assert.That(s.textureCompression, Is.EqualTo(TextureImporterCompression.Compressed));
                Assert.That(s.maxTextureSize, Is.EqualTo(sizeBefore), "圧縮だけのはずが大きさまで変わった");
            }
            finally
            {
                WebDemoBuild.RestoreLeftovers();
            }
            Assert.That(File.ReadAllText(path + ".meta"), Is.EqualTo(metaBefore), ".meta が元どおりに戻っていない");
        }

        // ===== 音の取り込み設定（issue #2705）。本物の曲は長く重いので、短い無音の wav を作って確かめる =====

        private const string TmpDir = "Assets/WebDemoBuildTestTmp";

        private static string TmpClip(string name)
        {
            if (!AssetDatabase.IsValidFolder(TmpDir)) AssetDatabase.CreateFolder("Assets", TmpDir.Substring("Assets/".Length));
            var path = TmpDir + "/" + name + ".wav";
            const int samples = 4410;
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + samples * 2);
                w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(44100); w.Write(88200); w.Write((short)2); w.Write((short)16);
                w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(samples * 2);
                w.Write(new byte[samples * 2]);
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return path;
        }

        private static AudioImporterSampleSettings SampleSettings(string path)
            => ((AudioImporter)AssetImporter.GetAtPath(path)).defaultSampleSettings;

        /// <summary>2本のうち1本だけ書き換えた所で落ちても、次の後始末で .meta が元どおりに戻る。</summary>
        [Test]
        public void LowerAudioRate_InterruptedHalfway_IsRestored()
        {
            try
            {
                var lowered = TmpClip("lowered");
                var untouched = TmpClip("untouched");
                var before = File.ReadAllText(lowered + ".meta");
                var other = File.ReadAllText(untouched + ".meta");

                WebDemoBuild.LowerAudioRate(lowered, 0.6f, 22050);
                Assert.AreEqual(22050, SampleSettings(lowered).sampleRateOverride);
                Assert.IsTrue(WebDemoBuild.HasLeftovers(), "控えが残っていない＝落ちたら戻せない");
                StringAssert.DoesNotStartWith("Temp", WebDemoBuild.MetaBackupDir, "Temp/ は Unity が落ちると消える");
                // 控えがある間にもう一度下げても、下がった値で控え直さない
                WebDemoBuild.LowerAudioRate(lowered, 0.3f, 11025);

                WebDemoBuild.RestoreLeftovers();

                Assert.AreEqual(before, File.ReadAllText(lowered + ".meta"));
                Assert.AreEqual(other, File.ReadAllText(untouched + ".meta"));
                Assert.IsFalse(WebDemoBuild.HasLeftovers());
            }
            finally
            {
                WebDemoBuild.RestoreLeftovers();
                AssetDatabase.DeleteAsset(TmpDir);
            }
        }

        // ===== 製品ビルドの前の確認（issue #2706） =====

        /// <summary>焼いていない球場・元が変わった球場を見つける。焼いたものと元が同じなら何も言わない。</summary>
        [Test]
        public void StaleModels_FindsUnbakedAndChangedStadiums()
        {
            var dir = Path.Combine(Path.GetTempPath(), "kokosim-stale-" + System.Guid.NewGuid().ToString("N"));
            const string baked = TmpDir + "/baked.asset";
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "aaa.obj"), "o a\n");
                File.WriteAllText(Path.Combine(dir, "bbb.obj"), "o b\n");
                if (!AssetDatabase.IsValidFolder(TmpDir)) AssetDatabase.CreateFolder("Assets", TmpDir.Substring("Assets/".Length));
                var mesh = ScriptableObject.CreateInstance<DuelStadiumMesh>();
                mesh.SourceKey = DuelStadiumBaker.SourceKey(Path.Combine(dir, "aaa.obj"));
                AssetDatabase.CreateAsset(mesh, baked);
                string PathFor(string model) => model == "aaa" ? baked : TmpDir + "/none.asset";

                CollectionAssert.AreEqual(new[] { "bbb" }, DuelStadiumBaker.StaleModels(dir, PathFor), "焼いていない球場");
                File.WriteAllText(Path.Combine(dir, "aaa.seats.tsv"), "座席\n");
                CollectionAssert.AreEqual(new[] { "aaa", "bbb" }, DuelStadiumBaker.StaleModels(dir, PathFor), "座席だけ変わっても古い");
            }
            finally
            {
                AssetDatabase.DeleteAsset(TmpDir);
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public void MissingContent_NamesWhatIsMissing_AndStopsOnlyReleasedFlavors()
        {
            var full = KokoSim.EditorTools.PlayerBuilder.MissingContent(System.Array.Empty<string>(), System.Array.Empty<string>()).Length;
            var some = KokoSim.EditorTools.PlayerBuilder.MissingContent(new[] { "装備 A" }, new[] { "akita", "kyoto" });
            Assert.AreEqual(full + 2, some.Length);
            Assert.IsTrue(some.Any(m => m.Contains("装備 A")));
            Assert.IsTrue(some.Any(m => m.Contains("akita") && m.Contains("球場メッシュを焼く")));

            Assert.IsTrue(KokoSim.EditorTools.PlayerBuilder.StopsBuild(KokoSim.EditorTools.PlayerBuilder.Flavor.Release));
            Assert.IsTrue(KokoSim.EditorTools.PlayerBuilder.StopsBuild(KokoSim.EditorTools.PlayerBuilder.Flavor.Demo));
            Assert.IsFalse(KokoSim.EditorTools.PlayerBuilder.StopsBuild(KokoSim.EditorTools.PlayerBuilder.Flavor.Dev));
            Assert.IsFalse(KokoSim.EditorTools.PlayerBuilder.StopsBuild(KokoSim.EditorTools.PlayerBuilder.Flavor.Bench));
        }

        [Test]
        public void WebMissingContent_SkipsWhatTheWebBuildDropsOnPurpose()
        {
            var none = System.Array.Empty<string>();
            var kept = WebDemoBuild.KeptStadiumModels[1];
            // 残さない球場の焼き残しは止めない・残す球場は止める
            var baseline = WebDemoBuild.MissingContent(none, none);
            Assert.AreEqual(baseline.Length, WebDemoBuild.MissingContent(none, new[] { "akita_not_kept" }).Length);
            var stopped = WebDemoBuild.MissingContent(none, new[] { kept, "akita_not_kept" });
            Assert.AreEqual(baseline.Length + 1, stopped.Length);
            Assert.IsTrue(stopped.Any(m => m.Contains(kept) && !m.Contains("akita_not_kept")));
            // 3D 素材の欠けは止める
            Assert.IsTrue(WebDemoBuild.MissingContent(new[] { "装備 A" }, none).Any(m => m.Contains("装備 A")));
            // 外した声のフォルダが無くても止めない（端末の素材に左右されないよう、除外表の中身で固定する）
            Assert.IsTrue(WebDemoBuild.WebExcludedResourceDirs.Any(d => d.Contains("VoiceVox")), "声のフォルダが検査の除外に入っていない");
            Assert.IsFalse(WebDemoBuild.WebExcludedResourceDirs.Any(d => d.Contains("Suno")), "曲まで検査から外している");
        }

        /// <summary>
        /// 索引が指す購入素体は、どの枠にもマテリアルを持たない。持っていると、使わないテクスチャ（2048角）が
        /// マテリアル経由でビルドに入る（ブラウザ版の容量・#1323）。試合は全部の枠を自前の材質へ塗り替える
        /// （DuelStageRig.SpawnActor・#1610。先頭だけ替えていたころは2つ目の素肌がブラウザ版で消えた）。
        /// </summary>
        [Test]
        public void CatalogVendorBody_HasNoMaterials()
        {
            var cat = Resources.Load<DuelAssetCatalog>(DuelAssetCatalog.ResourceName);
            Assume.That(cat, Is.Not.Null, "ビルド同梱の索引が無い環境（購入資産なし）");
            Assume.That(cat.VendorBody, Is.Not.Null, "購入素体が無い環境");
            foreach (var r in cat.VendorBody.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                    Assert.IsNull(mats[i], $"{r.name} の {i} 番目の枠にマテリアルが残っている（KokoSim/Duel/F8 ビルド同梱の索引を焼く）");
            }
        }
    }
}
