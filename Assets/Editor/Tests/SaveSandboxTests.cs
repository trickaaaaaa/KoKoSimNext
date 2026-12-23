using System;
using System.IO;
using System.Linq;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>撮影・テストの間、遊んでいる本物のセーブ枠に触らない（issue #2578）。</summary>
    public class SaveSandboxTests
    {
        private IDisposable _sandbox;

        [TearDown]
        public void Leave() => _sandbox?.Dispose();

        private static string RealDirectory() => Path.GetDirectoryName(SaveSlots.PathFor("manual1"));

        private static string Listing(string dir) => !Directory.Exists(dir) ? "" : string.Join("\n",
            new DirectoryInfo(dir).GetFiles().OrderBy(f => f.Name).Select(f => f.Name + " " + f.Length + " " + f.LastWriteTimeUtc.Ticks));

        [Test]
        public void SavingAndDeleting_InTheSandbox_LeavesTheRealSlotsAlone()
        {
            var real = RealDirectory();
            var before = Listing(real);

            _sandbox = SaveSandbox.Enter();
            foreach (var id in SaveSlots.AllSlotIds)
            {
                var path = SaveSlots.PathFor(id);
                StringAssert.DoesNotStartWith(real, path);
                Assert.AreEqual(File.Exists(Path.Combine(real, Path.GetFileName(path))), File.Exists(path), "本物がある枠だけ写しがある");
                File.WriteAllText(path, "{ これはセーブではない");
                Assert.IsTrue(SaveSlots.Delete(id));
            }
            _sandbox.Dispose();

            Assert.AreEqual(real, RealDirectory(), "置き場所が戻らない");
            Assert.AreEqual(before, Listing(real), "本物のセーブが変わった");
        }

        [Test]
        public void EnteringAgain_StartsFromAnEmptyPlace_AndOldScopesDoNotEndIt()
        {
            var first = SaveSandbox.Enter(copyRealSlots: false);
            File.WriteAllText(SaveSlots.PathFor("manual3"), "前のレシピの残り");
            Assert.Throws<InvalidOperationException>(() => SaveSandbox.Enter());
            first.Dispose();

            _sandbox = SaveSandbox.Enter(copyRealSlots: false);
            var inside = SaveSlots.PathFor("manual3");
            Assert.IsFalse(File.Exists(inside));
            first.Dispose();   // 前の分を二度戻しても、いまの撮影は離れたまま
            Assert.AreEqual(inside, SaveSlots.PathFor("manual3"));
        }
    }
}
