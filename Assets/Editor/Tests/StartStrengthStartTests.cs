using System.Linq;
using KokoSim.Engine.Season;
using KokoSim.Unity.NewGame;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 始めるときの強さ（体験版だけ選べる・issue #2288）。開始の1経路（<see cref="SaveGameIO.StartNewSchool(string,int,int?,ulong,StartStrength)"/>）に
    /// 強さを渡すと、1年生10人の才能中心と開始名声だけが変わる。弱小・製品版は今までどおり。
    /// 才能中心の校正（D／C に入る割合）は engine の StartStrengthTests が見る。
    /// </summary>
    public class StartStrengthStartTests
    {
        private const ulong Seed = 42UL;

        [TearDown]
        public void TearDown()
        {
            DemoGate.ForceInEditor = false;
            NewGameSelection.SetStartStrength(StartStrength.Weak);
            SaveGameIO.ResetForNewGame();
        }

        private static (string[] Names, double Overall, double Fame, double Funds, double Trust) Start(StartStrength level,
            int? prefectureId = null)
        {
            SaveGameIO.StartNewSchool("舞鶴", prefectureId ?? NationService.DefaultPrefectureId, null, Seed, level);
            var roster = RosterService.Active;
            Assert.AreEqual(RosterService.NewSchoolIntake, roster.Count, "どの段も新設校＝1年生10人");
            Assert.IsTrue(roster.All(p => p.Grade == 1));
            var m = ManagerService.Manager;
            return (roster.Select(p => p.Name).ToArray(), TeamOverall.Of(roster), m.Fame, m.Funds, m.Trust);
        }

        [Test]
        public void Weak_IsTheSameAsTheDefaultStart()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, Seed);
            var defaultNames = RosterService.Active.Select(p => p.Name).ToArray();
            var defaultOverall = TeamOverall.Of(RosterService.Active);

            var weak = Start(StartStrength.Weak);
            CollectionAssert.AreEqual(defaultNames, weak.Names);
            Assert.AreEqual(defaultOverall, weak.Overall, 1e-9);
            Assert.AreEqual(0.0, weak.Fame, "弱小は新任水準の名声0");
        }

        [Test]
        public void StrongerLevels_RaiseTheRosterAndFame_Only()
        {
            var weak = Start(StartStrength.Weak);
            var mid = Start(StartStrength.Middle);
            var strong = Start(StartStrength.Strong);
            var c = new StartStrengthCoefficients();

            // 乱数の流れは変えない＝同じ母種なら同じ10人（名前）で、能力だけが上がる。
            CollectionAssert.AreEqual(weak.Names, mid.Names);
            CollectionAssert.AreEqual(weak.Names, strong.Names);
            Assert.Less(weak.Overall, mid.Overall);
            Assert.Less(mid.Overall, strong.Overall);

            Assert.AreEqual(c.MiddleFame, mid.Fame);
            Assert.AreEqual(c.StrongFame, strong.Fame);

            // 部費・信頼度は新任水準のまま（2026-12-12 オーナー決定）。
            Assert.AreEqual(weak.Funds, mid.Funds);
            Assert.AreEqual(weak.Funds, strong.Funds);
            Assert.AreEqual(weak.Trust, mid.Trust);
            Assert.AreEqual(weak.Trust, strong.Trust);
        }

        [Test]
        public void OnlyTheDemo_UsesTheChosenStrength()
        {
            NewGameSelection.SetStartStrength(StartStrength.Strong);

            DemoGate.ForceInEditor = false;
            Assert.AreEqual(StartStrength.Weak, NewGameSelection.EffectiveStartStrength, "製品版はいつも弱小");

            DemoGate.ForceInEditor = true;
            Assert.AreEqual(StartStrength.Strong, NewGameSelection.EffectiveStartStrength);
        }

        /// <summary>
        /// 中堅・強豪の才能中心は県の大きさ（県大会の出場校数）で決まる（issue #2298）。同じ強豪でも、学校の多い県
        /// （神奈川・200校前後）は少ない県（滋賀・57校）より強く始まる。弱小は県によらず同じ（上書きしない）。
        /// </summary>
        [Test]
        public void Strong_StartsStrongerInABigPrefecture()
        {
            const int Shiga = 24, Kanagawa = 13;
            var small = Start(StartStrength.Strong, Shiga);
            var big = Start(StartStrength.Strong, Kanagawa);
            Assert.Less(small.Overall, big.Overall, "大きい県の強豪が、小さい県の強豪より強くない");

            var weakSmall = Start(StartStrength.Weak, Shiga);
            var weakBig = Start(StartStrength.Weak, Kanagawa);
            Assert.AreEqual(weakSmall.Overall, weakBig.Overall, 1e-9, "弱小が県で変わった");
        }

        /// <summary>北海道は南北とも「中」に固定（北78・南131校でも南が大にならない・issue #2601）。</summary>
        [Test]
        public void Hokkaido_IsMediumInBothRegions()
        {
            const int Hokkaido = 0;
            var c = new StartStrengthCoefficients();
            var overall = new double[2];
            for (var split = 0; split < 2; split++)
            {
                var district = KokoSim.Engine.Nation.SummerRegions.NewGameDistrictId(Hokkaido, split);
                SaveGameIO.StartNewSchool("舞鶴", Hokkaido, district, Seed, StartStrength.Strong);
                overall[split] = TeamOverall.Of(RosterService.Active);
                Assert.AreEqual(PrefectureSize.Medium, StartStrengths.SizeFor(NationService.Nation, Hokkaido, district, c), $"区画{split}");
            }
            Assert.AreEqual(78, StartStrengths.SummerFieldSize(NationService.Nation, Hokkaido, KokoSim.Engine.Nation.SummerRegions.NewGameDistrictId(Hokkaido, 0)));
            Assert.AreEqual(131, StartStrengths.SummerFieldSize(NationService.Nation, Hokkaido, KokoSim.Engine.Nation.SummerRegions.NewGameDistrictId(Hokkaido, 1)));
            Assert.AreEqual(overall[0], overall[1], 1e-9, "南北で部員の強さが違う");

            SaveGameIO.StartNewSchool("舞鶴", 13, null, Seed, StartStrength.Strong);
            Assert.Less(overall[0], TeamOverall.Of(RosterService.Active), "北海道（中）が神奈川（大）より強い");
        }

        [Test]
        public void PrefectureBack_GoesToStrengthSelect_OnlyInTheDemo()
        {
            Assert.AreEqual("◀ タイトルへ", PrefectureSelectController.BackLabel(false));
            Assert.AreEqual("◀ 強さを選び直す", PrefectureSelectController.BackLabel(true));
        }
    }
}
