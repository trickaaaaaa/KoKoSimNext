using System.Reflection;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>練習試合の球場は直前の大会に左右されない（issue #2933）。</summary>
    public class PracticeStadiumTests
    {
        private TournamentKind _saved;

        private static void SetKind(TournamentKind k)
            => typeof(GameSession).GetProperty("Kind")!.GetSetMethod(true)!.Invoke(GameSession.Current, new object[] { k });

        [SetUp] public void SetUp() => _saved = GameSession.Current.Kind;
        [TearDown] public void TearDown() => SetKind(_saved);

        [TestCase(TournamentKind.SummerKoshien, 1UL)]
        [TestCase(TournamentKind.SenbatsuKoshien, 42UL)]
        [TestCase(TournamentKind.Jingu, 777UL)]
        public void Practice_IsMunicipalTier_WhenKindLingers(TournamentKind kind, ulong seed)
        {
            SetKind(kind);
            var s = PlayerMatchResolver.StadiumFor(null, new Xoshiro256Random(seed), 12, tournament: false);
            Assert.IsNotNull(s);
            Assert.AreEqual(StadiumTier.Municipal, s.Tier);
        }

        [TestCase(TournamentKind.SummerKoshien)]
        [TestCase(TournamentKind.SenbatsuKoshien)]
        public void Tournament_Koshien_Unchanged(TournamentKind kind)
        {
            SetKind(kind);
            var s = PlayerMatchResolver.StadiumFor(1, new Xoshiro256Random(1), 12, tournament: true);
            Assert.AreEqual(Stadium.Koshien.Id, s.Id);
        }

        [Test]
        public void Tournament_Jingu_Unchanged()
        {
            SetKind(TournamentKind.Jingu);
            var s = PlayerMatchResolver.StadiumFor(1, new Xoshiro256Random(1), 12, tournament: true);
            Assert.AreEqual(Stadium.Jingu.Id, s.Id);
        }

        [Test]
        public void Tournament_Summer_FinalIsPrefectural_EarlyIsMunicipal()
        {
            SetKind(TournamentKind.Summer);
            var final = PlayerMatchResolver.StadiumFor(1, new Xoshiro256Random(5), 20, tournament: true);
            var early = PlayerMatchResolver.StadiumFor(6, new Xoshiro256Random(5), 20, tournament: true);
            Assert.AreEqual(StadiumTier.Prefectural, final.Tier);
            Assert.AreEqual(StadiumTier.Municipal, early.Tier);
            // 東京の決勝は神宮
            Assert.AreEqual(Stadium.Jingu.Id, PlayerMatchResolver.StadiumFor(1, new Xoshiro256Random(5), 12, tournament: true).Id);
        }

        [Test]
        public void Practice_NameIsBlank_ButIdKept_ForSoil()
        {
            SetKind(TournamentKind.SummerKoshien);
            var m = typeof(PlayerMatchResolver).GetMethod("Stadium", BindingFlags.NonPublic | BindingFlags.Static)!;
            var t = m.Invoke(null, new object[] { null, new Xoshiro256Random(3), 12 });
            var type = t.GetType();
            var name = type.GetField("Item2").GetValue(t);
            var id = (string)type.GetField("Item3").GetValue(t);
            Assert.IsNull(name, "練習試合は電光掲示板の球場名を空欄にする");
            Assert.IsTrue(id == Stadium.MunicipalSmall01.Id || id == Stadium.MunicipalSmall02.Id, "市営級のIDを残す（土の色が従来どおり）: " + id);
        }
    }
}
