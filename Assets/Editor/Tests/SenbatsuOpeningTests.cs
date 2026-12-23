using System.Linq;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// センバツの選考発表と開幕を分離した流れ（issue #1864）。選考発表週（第42週）は控えていた32校を
    /// 読み上げるだけで通常モードへ戻り、開幕日（既定3月19日）が入る暦週になって初めて大会モード／
    /// 観るだけのセンバツへ入ることを確かめる。<see cref="KokoSim.Unity.Tournament.SenbatsuFlowCheck"/>
    /// （Play モードの通し確認）と相補的＝ここは週送りを挟まず <see cref="SenbatsuEntry"/> の各関数を直接確かめる。
    /// </summary>
    public class SenbatsuOpeningTests
    {
        private const int TokyoPrefectureId = 12;   // 県大会が地区大会を兼ねる地区（県大会の順位で候補を見る）
        private const int OtherSchoolId = 5;
        private static readonly int[] FieldWithManager = { NationService.ManagerSchoolId, OtherSchoolId };
        private static readonly int[] FieldWithoutManager = { OtherSchoolId, OtherSchoolId + 1 };

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", TokyoPrefectureId, null);
        }

        [TearDown]
        public void Cleanup()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
        }

        /// <summary>地区大会（東京は県大会が兼ねる）で自校が決勝まで進んだ体（＝センバツの候補）を作る。</summary>
        private static void ReachAutumnPrefecturalFinal(bool managerPlayed)
            => GameSession.Current.SetSpectatedAutumnPlacement(managerPlayed
                ? new[] { OtherSchoolId, NationService.ManagerSchoolId }
                : new[] { OtherSchoolId, OtherSchoolId + 1 });

        [Test]
        public void Announce_Selected_StaysInNormalMode_AndDefersToOpening()
        {
            ReachAutumnPrefecturalFinal(managerPlayed: true);
            GameSession.Current.SetPendingSenbatsuField(FieldWithManager, "");
            var fundsBefore = ManagerService.Manager.Funds;

            SenbatsuEntry.Announce();

            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode, "発表週は大会モードへ入らない");
            Assert.IsEmpty(GameSession.Current.PendingSenbatsuFieldIds);   // 発表済みで消費
            Assert.AreEqual(FieldWithManager, GameSession.Current.PendingSenbatsuOpeningFieldIds.ToArray());
            Assert.IsTrue(GameSession.Current.PendingSenbatsuOpeningHasManager);
            Assert.Greater(ManagerService.Manager.Funds, fundsBefore);   // 激励金は発表週のまま
            Assert.IsTrue(HasQueued("senbatsu_berth_donation"));
            Assert.IsFalse(HasQueued("senbatsu_draw"));   // 組み合わせ抽選は開幕直前へ移した（オーナー決定・2026-11-29）
        }

        [Test]
        public void Announce_NotSelected_AlsoDefersToOpening_WithoutEnteringSpectatedYet()
        {
            ReachAutumnPrefecturalFinal(managerPlayed: true);   // 候補だった（秋季地区大会に出た）が選外
            GameSession.Current.SetPendingSenbatsuField(FieldWithoutManager, "");

            SenbatsuEntry.Announce();

            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode);
            Assert.IsFalse(GameSession.Current.PendingSenbatsuOpeningHasManager);
            Assert.IsFalse(GameSession.Current.HasSpectatedSenbatsu, "観戦もまだ開幕週まで始めない");
            Assert.IsTrue(HasQueued("senbatsu_not_selected"));
        }

        [Test]
        public void OpenIfPending_Selected_EntersTournamentMode_AndQueuesTheDraw()
        {
            ReachAutumnPrefecturalFinal(managerPlayed: true);
            GameSession.Current.SetPendingSenbatsuField(FieldWithManager, "");
            SenbatsuEntry.Announce();
            EventService.Clear();

            SenbatsuEntry.OpenIfPending();

            Assert.IsTrue(GameSession.Current.InTournament);
            Assert.AreEqual(TournamentKind.SenbatsuKoshien, GameSession.Current.Kind);
            Assert.AreEqual(FieldWithManager.Length, GameSession.Current.Field.Count);
            Assert.IsEmpty(GameSession.Current.PendingSenbatsuOpeningFieldIds, "開幕で控えを消費");
            Assert.IsTrue(HasQueued("senbatsu_draw"));   // 組み合わせ抽選は開幕直前（実物どおり3月上旬）
        }

        [Test]
        public void OpenIfPending_NotSelected_EntersSpectatedMode_WithoutLeavingNormalMode()
        {
            ReachAutumnPrefecturalFinal(managerPlayed: true);
            GameSession.Current.SetPendingSenbatsuField(FieldWithoutManager, "");
            SenbatsuEntry.Announce();
            EventService.Clear();

            SenbatsuEntry.OpenIfPending();

            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode, "観るだけのセンバツは対話モードへ入らない");
            Assert.IsTrue(GameSession.Current.HasSpectatedSenbatsu);
            Assert.AreEqual(FieldWithoutManager.Length, GameSession.Current.SenbatsuField.Count);
        }

        [Test]
        public void Title_Senbatsu_UsesCalendarYearOfMarch_SummerAndAutumnStayOnSeasonYear()
        {
            var y = SeasonClock.SeasonBaseYear;
            StringAssert.StartsWith((y + 1) + "年", SenbatsuEntry.Title(1));
            Assert.AreEqual(y + 1, SeasonClock.TournamentCalendarYear(TournamentKind.SenbatsuKoshien, 1));
            Assert.AreEqual(y, SeasonClock.TournamentCalendarYear(TournamentKind.SummerKoshien, 1));
            Assert.AreEqual(y, SeasonClock.TournamentCalendarYear(TournamentKind.Autumn, 1));
        }

        [Test]
        public void OpenIfPending_RebuildsStaleTitle_AndBannerTopMatches()
        {
            ReachAutumnPrefecturalFinal(managerPlayed: true);
            GameSession.Current.SetPendingSenbatsuField(FieldWithManager, "");
            SenbatsuEntry.Announce();
            GameSession.Current.SetPendingSenbatsuOpening(FieldWithManager, (SeasonClock.SeasonBaseYear) + "年 古い題名", GameSession.Current.PendingSenbatsuOpeningYearIndex);

            SenbatsuEntry.OpenIfPending();

            Assert.AreEqual(SenbatsuEntry.Title(GameClock.YearIndex), GameSession.Current.Title);
            StringAssert.StartsWith((SeasonClock.SeasonBaseYear + 1) + "年", KokoSim.Unity.Home.HomeState.Current.BannerTop);
        }

        /// <summary>直す前のセーブ（大会中・観るだけの両方）には1年早い題名が焼かれている。読み込んだら作り直す。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void Restore_RebuildsTheStaleTitle(bool selected)
        {
            ReachAutumnPrefecturalFinal(managerPlayed: true);
            GameSession.Current.SetPendingSenbatsuField(selected ? FieldWithManager : FieldWithoutManager, "");
            SenbatsuEntry.Announce();
            SenbatsuEntry.OpenIfPending();
            var save = SaveGameIO.Capture();
            var t = selected ? save.Tournament : save.Senbatsu;
            Assert.IsNotNull(t, "前提: 開いたセンバツがセーブに載る");
            t.Title = SeasonClock.SeasonBaseYear + "年 古い題名";

            SaveGameIO.Restore(save);

            Assert.AreEqual(SenbatsuEntry.Title(GameClock.YearIndex),
                selected ? GameSession.Current.Title : GameSession.Current.SenbatsuTitle);
        }

        /// <summary>開幕バナーの年は、夏と秋では年度の年のまま（センバツだけ翌年の3月）。</summary>
        [TestCase(TournamentKind.Summer)]
        [TestCase(TournamentKind.Autumn)]
        public void BannerTop_SummerAndAutumn_StayOnSeasonYear(TournamentKind kind)
        {
            TournamentEntry.Enter(kind);
            Assume.That(GameSession.Current.InTournament, "前提: 大会に入っている");
            StringAssert.StartsWith(SeasonClock.SeasonBaseYear + "年", KokoSim.Unity.Home.HomeState.Current.BannerTop);
        }

        [Test]
        public void OpenIfPending_WithNothingPending_DoesNothing()
        {
            SenbatsuEntry.OpenIfPending();   // 未発表・新規ゲーム等＝何も控えていない

            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode);
            Assert.IsFalse(GameSession.Current.InTournament);
            Assert.IsFalse(GameSession.Current.HasSpectatedSenbatsu);
        }

        [Test]
        public void PendingOpening_RoundTripsThroughSaveAndLoad()
        {
            ReachAutumnPrefecturalFinal(managerPlayed: true);
            GameSession.Current.SetPendingSenbatsuField(FieldWithManager, "");
            SenbatsuEntry.Announce();

            var state = new SaveState();
            GameSession.Current.Capture(state);

            SaveGameIO.ResetForNewGame();   // 別セッションのつもりで一旦リセットしてから読み直す
            GameSession.Current.Restore(state);

            Assert.AreEqual(FieldWithManager, GameSession.Current.PendingSenbatsuOpeningFieldIds.ToArray());
            Assert.IsTrue(GameSession.Current.PendingSenbatsuOpeningHasManager);
        }

        [Test]
        public void OldSaveWithoutOpeningFields_RestoresAsNoPending()
        {
            var state = new SaveState();   // 旧セーブ相当（issue #1864 の新フィールドが無い）

            GameSession.Current.Restore(state);

            Assert.IsEmpty(GameSession.Current.PendingSenbatsuOpeningFieldIds);
            SenbatsuEntry.OpenIfPending();   // 例外にならず何も起きない
            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode);
        }

        private static bool HasQueued(string eventId)
        {
            foreach (var e in EventService.Pending) if (e.Id == eventId) return true;
            return false;
        }
    }
}
