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
    }
}
