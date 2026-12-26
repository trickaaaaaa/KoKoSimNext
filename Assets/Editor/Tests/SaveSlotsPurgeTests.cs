using System;
using System.IO;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>旧オートセーブを消せなくてもタイトルの活性判定は例外を出さない（issue #3012）。</summary>
    public class SaveSlotsPurgeTests
    {
        private IDisposable _sandbox;

        [TearDown]
        public void Leave() => _sandbox?.Dispose();

        [Test]
        public void AnySaveExists_DoesNotThrow_WhenLegacyAutoSaveIsLocked()
        {
            _sandbox = SaveSandbox.Enter(copyRealSlots: false);
            var path = SaveSlots.PathFor("auto");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "旧オートセーブ");
            // 掴まれていて消せない状態（Windows で削除が IOException になる。macOS では消えるだけ）
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.DoesNotThrow(() => SaveSlots.AnySaveExists());
            }
        }

        [Test]
        public void AnySaveExists_StillRemovesLegacyAutoSave_WhenDeletable()
        {
            _sandbox = SaveSandbox.Enter(copyRealSlots: false);
            var path = SaveSlots.PathFor("auto");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "旧オートセーブ");
            Assert.That(SaveSlots.AnySaveExists(), Is.False);
            Assert.That(File.Exists(path), Is.False);
        }
    }
}
