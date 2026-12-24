using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// スカウト候補の才能中心値（issue #2481）。契約の質加算（Lv3＝+6）は1回だけ乗る。受動枠用の
    /// <see cref="RosterService.TalentCenter"/>（契約込み）を渡すと候補にだけ2回乗る。engine のテストは質加算の
    /// 入っていない中心値を直接渡しているので、渡し間違いはここでしか分からない。
    /// </summary>
    public class ScoutCandidateQualityTests
    {
        private const int JoinYear = 2;
        private const double FixedAdd = 10.0;     // 候補だけに常に乗る上振れ（ScoutCoefficients.CandidateTalentCenterAdd）
        private const double Level3Add = 6.0;     // スカウト網Lv3の質加算

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            ManagerService.Contracts.SetLevel("scouting", 3);
        }

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        /// <summary>候補の能力（全能力・全員ぶん）。中心値が違えば必ず違う並びになる。</summary>
        private static List<int> Levels(ScoutingState state)
            => state.Candidates.SelectMany(c => AbilityKinds.All.Select(k => c.Player.Level(k))).ToList();

        /// <summary>同じ乱数から、中心値をちょうど <paramref name="center"/> にして作った候補（固定の上振れ・質加算は0にして渡す）。</summary>
        private static List<int> LevelsAt(double center)
        {
            var stream = (ulong)typeof(ScoutService).GetField("ListStream", BindingFlags.NonPublic | BindingFlags.Static)
                .GetRawConstantValue();
            var state = ScoutModel.BuildCandidates(JoinYear, ScoutField.Omakase, ScoutService.Level, ScoutService.Slots,
                NationService.PrefectureId, Tiers.FromStrength(TeamOverall.Of(RosterService.Active)),
                talentCenter: center, contractQualityAdd: 0.0,
                new RosterCoefficients(), new ScoutCoefficients { CandidateTalentCenterAdd = 0.0 }, new TeamStrengthCoefficients(),
                new Xoshiro256Random(GameSeed.Master ^ (stream ^ (ulong)JoinYear)));
            return Levels(state);
        }

        [TestCase(0.0)]
        [TestCase(50.0)]
        public void Level3Contract_AddsTheQualityBonusOnce(double fame)
        {
            ManagerService.Manager.Fame = fame;
            var fameCenter = new RosterCoefficients().TalentCenterFromFame(fame);
            Assert.AreEqual(3, ScoutService.Level);
            Assert.AreEqual(Level3Add, ManagerService.ContractEffects.ScoutTalentAdd, "前提: Lv3の質加算は+6");

            Assert.IsTrue(ScoutService.BuildList(JoinYear), "候補リストが出ない");
            var actual = Levels(ScoutService.Current);

            Assert.IsNotEmpty(actual);
            CollectionAssert.AreEqual(LevelsAt(fameCenter + FixedAdd + Level3Add), actual, "中心値が「名声由来＋10＋6」になっていない");
            CollectionAssert.AreNotEqual(LevelsAt(fameCenter + FixedAdd + Level3Add + Level3Add), actual, "質加算が2回乗っている");
        }

        /// <summary>自動で入る新入生（受動枠）の中心値は今までどおり契約込み（名声由来＋6）。</summary>
        [Test]
        public void PassiveIntake_StillIncludesTheContractBonus()
        {
            ManagerService.Manager.Fame = 0.0;
            var fameCenter = new RosterCoefficients().TalentCenterFromFame(0.0);

            Assert.AreEqual(fameCenter + Level3Add, RosterService.TalentCenter(), 1e-9);
            Assert.AreEqual(fameCenter, RosterService.TalentCenterFromFameOnly(), 1e-9);
        }
    }
}
