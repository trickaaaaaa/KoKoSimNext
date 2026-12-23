using System;
using System.Collections;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using KokoSim.Engine.Saves;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 読み込みに途中で失敗したとき、半分だけ入れ替わった状態を残さない（issue #2509）。
    /// 遊ぶ人の枠に触らないよう、セーブの置き場所を離して（<see cref="SaveSandbox"/>）書く。
    /// </summary>
    public class LoadFailureTests
    {
        private const string Slot = "test-load-failure";
        private static readonly int[] Field = { NationService.ManagerSchoolId, 5 };
        private IDisposable _sandbox;

        [SetUp]
        public void NewGame()
        {
            _sandbox = SaveSandbox.Enter(copyRealSlots: false);
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
        }

        [TearDown]
        public void Cleanup()
        {
            SaveGameIO.ResetForNewGame();
            _sandbox.Dispose();
        }

        /// <summary>センバツに出ている途中のセーブを専用の枠へ書く。</summary>
        private static void WriteTournamentSave(Action<SaveState> edit = null)
        {
            GameSession.Current.SetPendingSenbatsuField(Field, "");
            SenbatsuEntry.Announce();
            SenbatsuEntry.OpenIfPending();
            Assert.IsTrue(GameSession.Current.InTournament);
            BackgroundSims.EnsureAllCompleted();
            var state = SaveGameIO.Capture();
            edit?.Invoke(state);
            Assert.IsTrue(SaveGameIO.WriteState(SaveSlots.PathFor(Slot), state));
        }

        private static (SaveLoadOutcome Outcome, string Error) Load()
        {
            (SaveLoadOutcome, string)? result = null;
            Drive(SaveSlots.LoadRoutine(Slot, (o, e) => result = (o, e)));
            Assert.IsNotNull(result, "結果が返らない");
            return result.Value;
        }

        /// <summary>手順を最後まで進める（本番は LoadingJob がコマごとに進める）。</summary>
        private static void Drive(IEnumerator steps)
        {
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (steps.MoveNext())
            {
                Func<bool> ready = steps.Current switch { Func<bool> f => f, Task t => () => t.IsCompleted, _ => () => true };
                while (!ready())
                {
                    MainThreadDispatcher.Drain();
                    Thread.Sleep(1);
                    Assert.Less(DateTime.UtcNow, deadline, "手順が終わらない");
                }
            }
        }

        [Test]
        public void SaveWithAnUnknownSchool_FallsBackToTheInitialState()
        {
            WriteTournamentSave(s => s.Tournament.FieldSchoolIds[1] = 99999999);
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("遊んでいた学校", NationService.DefaultPrefectureId, null);

            LogAssert.Expect(LogType.Exception, new Regex("99999999"));
            var (outcome, error) = Load();

            Assert.AreEqual(SaveLoadOutcome.Discarded, outcome);
            Assert.IsNotEmpty(error);
            Assert.IsNull(SaveGameIO.ActivePath, "失敗した枠が「プレイ中」になった");
            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode);
            Assert.AreEqual(NationService.DefaultSchoolName, NationService.ManagerSchoolName, "読み込みかけの学校が残った");
            Assert.AreEqual(1, GameClock.YearIndex);
        }

        [Test]
        public void GoodSave_LoadsAsBefore()
        {
            WriteTournamentSave();
            SaveGameIO.ResetForNewGame();

            var (outcome, _) = Load();

            Assert.AreEqual(SaveLoadOutcome.Loaded, outcome);
            Assert.AreEqual(SaveSlots.PathFor(Slot), SaveGameIO.ActivePath);
            Assert.IsTrue(GameSession.Current.InTournament);
            Assert.AreEqual("検証", NationService.ManagerSchoolName);
        }

        [Test]
        public void UnreadableFile_KeepsTheCurrentGame()
        {
            var path = SaveSlots.PathFor(Slot);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "壊れたファイル");
            NationService.SetSchoolIdentity("遊んでいた学校", NationService.DefaultPrefectureId, null);

            var (outcome, _) = Load();

            Assert.AreEqual(SaveLoadOutcome.Unreadable, outcome);
            Assert.AreEqual("遊んでいた学校", NationService.ManagerSchoolName);
        }

        [Test]
        public void Delete_RemovesTheFile_AndForgetsTheActiveMark()
        {
            WriteTournamentSave();
            SaveGameIO.CompleteSave(SaveSlots.PathFor(Slot), SaveGameIO.Capture());
            Assert.IsTrue(SaveSlots.IsActive(Slot));

            Assert.IsTrue(SaveSlots.Delete(Slot));

            Assert.IsFalse(File.Exists(SaveSlots.PathFor(Slot)));
            Assert.IsFalse(SaveSlots.IsActive(Slot));
            Assert.IsTrue(SaveSlots.Delete(Slot), "無い枠の削除は成功扱い");
        }

        /// <summary>ファイルを消せないとき（書き込み禁止のフォルダ）は false を返し、「プレイ中」の印も残す。</summary>
        [Test]
        public void Delete_ThatFails_KeepsTheSlotAndTheActiveMark()
        {
            const string lockedSlot = Slot + "-locked/slot";   // 専用のフォルダの中＝本物の枠のフォルダの権限には触らない
            var path = SaveSlots.PathFor(lockedSlot);
            var dir = Path.GetDirectoryName(path);
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, "x");
            SaveGameIO.CompleteSave(path, SaveGameIO.Capture());
            try
            {
                File.SetAttributes(dir, FileAttributes.Directory | FileAttributes.ReadOnly);
                LogAssert.Expect(LogType.Exception, new Regex("Exception"));

                Assert.IsFalse(SaveSlots.Delete(lockedSlot));

                Assert.IsTrue(File.Exists(path));
                Assert.IsTrue(SaveSlots.IsActive(lockedSlot), "消せていないのに「プレイ中」の印だけ消えた");
            }
            finally
            {
                File.SetAttributes(dir, FileAttributes.Directory);
                File.Delete(path);
                Directory.Delete(dir);
            }
        }
    }
}
