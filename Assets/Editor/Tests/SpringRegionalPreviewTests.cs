using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Tournament;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 春季地区大会の大会展望（issue #2302）。他県の学校と当たる大会なので、優勝争いの構図と注目選手の校名にも県名が付く。
    /// 文言は春季地区大会のもの（「秋」「上位1校がへ」「への切符」が出ない）。県内の大会（春季県大会）は県名を付けない。
    /// </summary>
    public class SpringRegionalPreviewTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static void EnterSpringRegional()
        {
            GameClock.Restore(new SaveState { Week = 4, YearIndex = 1 });
            var placement = new List<int> { NationService.ManagerSchoolId };
            placement.AddRange(NationService.Nation.Schools
                .Where(x => x.PrefectureId == NationService.PrefectureId && x.Id != NationService.ManagerSchoolId)
                .Take(7).Select(x => x.Id));
            GameSession.Current.SetLastSpringPlacementIdsForTest(placement);
            SpringRegionalEntry.EnterAfterPrefectureTournament(TournamentKind.Spring);
            // 開幕週まで控える作り（#2300）でも、ここでは開幕まで進めて大会に入れる。OpenIfPending は #2300 で足す口なので、
            // どちらが先に main へ入っても通るよう反射で呼ぶ（控えが無い＝その場で入った作りなら呼ばない）。
            GameClock.Restore(new SaveState
            {
                Week = TournamentDate.OpeningWeek(TournamentEntry.Schedule, new SeasonCalendar(), TournamentKind.SpringRegional),
                YearIndex = 1,
            });
            if (GameSession.Current.Mode != GameMode.Tournament)
            {
                var open = typeof(SpringRegionalEntry).GetMethod("OpenIfPending");
                open?.Invoke(null, null);
            }
            Assume.That(GameSession.Current.Mode, Is.EqualTo(GameMode.Tournament), "前提: 春季地区大会に入れた");
            Assume.That(GameSession.Current.Kind, Is.EqualTo(TournamentKind.SpringRegional));
        }

        [Test]
        public void SpringRegionalPreview_ShowsPrefectureNames_OnContendersAndNotables()
        {
            EnterSpringRegional();

            var v = new TournamentPreviewState().Build();

            Assert.IsNotNull(v);
            Assert.IsNotEmpty(v.Contenders);
            foreach (var c in v.Contenders)
                Assert.IsNotEmpty(c.PrefectureName, c.Name + " に県名が付いていない");
            foreach (var n in v.Notables)
            {
                Assert.IsNotEmpty(n.PrefectureName, n.Name + "（" + n.School + "）に県名が付いていない");
                StringAssert.Contains("（" + n.PrefectureName + "）", n.Sub);
            }
        }

        [Test]
        public void SpringRegionalPreview_HasNoAutumnOrBrokenTicketWording()
        {
            EnterSpringRegional();

            var v = new TournamentPreviewState().Build();

            StringAssert.DoesNotContain("秋", v.Lead);
            StringAssert.DoesNotContain("への切符", v.Lead);
            StringAssert.DoesNotContain("がへ", v.Meta);
        }

        /// <summary>トーナメント表の校名の横のランク（issue #2302）。出場校には文字が入り、知らない校名は空＝チップを出さない。</summary>
        [Test]
        public void BracketTierLookup_GivesEveryEntrantALetter()
        {
            EnterSpringRegional();

            var tierOf = TournamentPreviewState.BracketTierLookup();

            foreach (var s in GameSession.Current.Display.Field)
                StringAssert.IsMatch("^[SABCDEFG]$", tierOf(s.Id), s.Name + " のランクが引けない");
            Assert.AreEqual("", tierOf(int.MaxValue));
            Assert.AreEqual("", tierOf(null));
        }

        [Test]
        public void SchoolWithPrefecture_LeavesInPrefectureSchoolsAlone()
        {
            Assert.AreEqual("桜丘", TournamentPreviewState.SchoolWithPrefecture("桜丘", ""));
            Assert.AreEqual("明石翔商高校（兵庫県）", TournamentPreviewState.SchoolWithPrefecture("明石翔商高校", "兵庫県"));
        }
    }
}
