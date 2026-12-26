using System.Collections.Generic;
using KokoSim.Engine.Season;
using KokoSim.Unity.Analytics;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 選手分析の大会別の選択は、選手ごとに違う選択肢の添字ではなく（年×大会種別）で持つ（#1995）。
    /// 添字だと比較の2人目・選手切替後に別の大会の値が黙って出る。
    /// </summary>
    public class PlayerAnalyticsTournamentSelectionTests
    {
        private static PlayerAnalyticsTournamentOption Opt(int year, TournamentKind kind)
            => new PlayerAnalyticsTournamentOption { Year = year, Kind = kind, Label = year + ":" + kind };

        // 3年生A（新しい順）: 3年秋・3年夏・2年秋・2年夏・1年秋。
        private static readonly List<PlayerAnalyticsTournamentOption> A = new List<PlayerAnalyticsTournamentOption>
        {
            Opt(3, TournamentKind.Autumn), Opt(3, TournamentKind.Summer), Opt(2, TournamentKind.Autumn),
            Opt(2, TournamentKind.Summer), Opt(1, TournamentKind.Autumn),
        };

        // 1年生B: 1年夏だけ。
        private static readonly List<PlayerAnalyticsTournamentOption> B = new List<PlayerAnalyticsTournamentOption>
        {
            Opt(1, TournamentKind.Summer),
        };

        // 2年生C: 2年夏・2年秋（Aと添字がずれる）。
        private static readonly List<PlayerAnalyticsTournamentOption> C = new List<PlayerAnalyticsTournamentOption>
        {
            Opt(2, TournamentKind.Autumn), Opt(2, TournamentKind.Summer),
        };

        [Test]
        public void SameTournamentIsFoundByYearAndKind_NotByIndex()
        {
            var chosen = (2, TournamentKind.Summer);   // A の添字3
            Assert.AreEqual(3, PlayerAnalyticsState.ResolveTournamentIndex(A, chosen, strict: false));
            Assert.AreEqual(1, PlayerAnalyticsState.ResolveTournamentIndex(C, chosen, strict: false));
            Assert.AreEqual(1, PlayerAnalyticsState.ResolveTournamentIndex(C, chosen, strict: true));
        }

        [Test]
        public void MissingTournament_FallsBackToFirst_ButCompareShowsNone()
        {
            var chosen = (2, TournamentKind.Summer);
            Assert.AreEqual(0, PlayerAnalyticsState.ResolveTournamentIndex(B, chosen, strict: false));
            Assert.AreEqual(-1, PlayerAnalyticsState.ResolveTournamentIndex(B, chosen, strict: true));
        }

        [Test]
        public void NoChoiceYet_IsFirst_AndNoOptionsIsNone()
        {
            Assert.AreEqual(0, PlayerAnalyticsState.ResolveTournamentIndex(A, null, strict: true));
            Assert.AreEqual(-1, PlayerAnalyticsState.ResolveTournamentIndex(new List<PlayerAnalyticsTournamentOption>(), (1, TournamentKind.Summer), strict: false));
        }

        /// <summary>画面の描き直し1回ぶん（表示する大会を決めて控える）。</summary>
        private static PlayerAnalyticsTournamentOption Redraw(PlayerAnalyticsTournamentChoice choice, List<PlayerAnalyticsTournamentOption> options)
        {
            var shown = options[PlayerAnalyticsState.ResolveTournamentIndex(options, choice.Chosen, strict: false)];
            choice.Show(shown);
            return shown;
        }

        // #3016: 選んだ大会は、出ていない選手を挟んでも書き換わらない（先頭への寄りは表示だけ）。
        [Test]
        public void ChosenTournament_SurvivesViewingAPlayerWhoDidNotPlayIt()
        {
            var choice = new PlayerAnalyticsTournamentChoice();
            choice.Choose(A[3]);   // 2年夏
            Assert.AreSame(A[3], Redraw(choice, A));
            Assert.AreSame(B[0], Redraw(choice, B), "Bには無いので表示は先頭へ寄る");
            Assert.AreSame(A[3], Redraw(choice, A), "Aへ戻れば選んだ2年夏のまま");
        }

        [Test]
        public void Compare_UsesTheTournamentShownForTheFirstPlayer()
        {
            var choice = new PlayerAnalyticsTournamentChoice();
            Assert.IsNull(choice.ForCompare);
            Redraw(choice, A);   // まだ選んでいない＝先頭を表示
            Assert.AreEqual((3, TournamentKind.Autumn), choice.ForCompare);
            choice.Choose(A[3]);
            Redraw(choice, B);
            Assert.AreEqual((1, TournamentKind.Summer), choice.ForCompare, "1人目に出している1年夏を2人目にも使う");
        }
    }
}
