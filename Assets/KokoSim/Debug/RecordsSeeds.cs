#if UNITY_EDITOR
using System.Linq;
using KokoSim.Engine.Career.Draft;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Debugging
{
    /// <summary>
    /// 撮影レシピ（screens.yaml の call:）と画面テストから作る「長く続けた監督」の記録。試合は計算せず、台帳へ直に積む
    /// ＝乱数を使わないので、いつ作っても同じ記録になる。個人記録は触らない（要るときは試合をさせる）。
    /// </summary>
    public static class RecordsSeeds
    {
        /// <summary>何年ごとに転任するか。</summary>
        public const int TransferEvery = 5;

        /// <summary>転任先の学校の過去の戦績は無いことにする（どの学校とも重ならない番号）。</summary>
        private const int NoSchool = -99;

        private static readonly string[] Rounds = { "1回戦", "2回戦", "3回戦", "準々決勝", "準決勝", "決勝" };

        /// <summary><paramref name="years"/> 年目の5月まで続けた監督。県を勝ち抜き、甲子園・センバツ・神宮大会にも出ている。</summary>
        public static string Career(int years)
        {
            for (var y = 1; y < years; y++)
            {
                Season(y);
                if (y % TransferEvery == 0) Transfer(y);
            }
            GameClock.Restore(new SaveState { Week = 5, YearIndex = years });
            Lose(years, TournamentKind.Spring, 4, 18, 2);
            return NationService.ManagerSchoolDisplayName + " " + GameClock.CurrentLabel();
        }

        /// <summary>プロへ進んだ教え子を <paramref name="count"/> 人。</summary>
        public static void Alumni(int count)
        {
            for (var i = 0; i < count; i++)
                DraftService.History.Add(new DraftRecord(SeasonClock.SeasonBaseYear + i / 2, 1 + i / 2, 900000 + i,
                    i % 3 == 0 ? "長谷川　龍之介" : "森　悠", i % 4 == 0 ? 0 : 1 + i, 1 + i % 6, default, 50));
        }

        private static void Season(int y)
        {
            if (y % 2 == 1) League(y, TournamentKind.SpringDistrict, 4, 10);
            else Lose(y, TournamentKind.Spring, 4, 18, y % 4 == 0 ? 6 : 3);

            if (y % 4 == 0)
            {
                Win(y, TournamentKind.Summer, 7, 10);
                if (y % 8 == 0) Win(y, TournamentKind.SummerKoshien, 8, 7);
                else Lose(y, TournamentKind.SummerKoshien, 8, 7, 2);
            }
            else Lose(y, TournamentKind.Summer, 7, 10, 1 + y % 6);

            if (y % 3 != 0) { League(y, TournamentKind.AutumnDistrict, 9, 12); return; }
            Lose(y, TournamentKind.Autumn, 9, 18, 6);
            if (y % 6 != 0) { Lose(y, TournamentKind.Regional, 10, 20, 4); return; }
            Win(y, TournamentKind.Regional, 10, 20);
            Lose(y, TournamentKind.Jingu, 11, 14, 5);
            Lose(y, TournamentKind.SenbatsuKoshien, 3, 20, 4);
        }

        /// <summary>県内の学校から、散らして相手を選ぶ。</summary>
        private static School Opponent(int n)
        {
            var schools = NationService.PrefectureSchools.Where(s => s.Id != NationService.ManagerSchoolId).OrderBy(s => s.Id).ToList();
            return schools[n * 31 % schools.Count];
        }

        private static void Win(int y, TournamentKind kind, int month, int day) => Tournament(y, kind, month, day, Rounds.Length, true);

        /// <summary><paramref name="rounds"/> 試合目で敗れる（4＝準々決勝・6＝決勝）。</summary>
        private static void Lose(int y, TournamentKind kind, int month, int day, int rounds) => Tournament(y, kind, month, day, rounds, false);

        private static void Tournament(int y, TournamentKind kind, int month, int day, int rounds, bool champion)
        {
            var session = GameSession.Current;
            var national = kind is TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien;
            if (national)
                session.Records.RecordKoshienAppearance(NationService.ManagerSchoolId,
                    kind == TournamentKind.SummerKoshien ? KoshienKind.Summer : KoshienKind.Spring, SeasonClock.TournamentCalendarYear(kind, y));
            for (var i = 0; i < rounds; i++) Match(y, kind, month, day + i * 2, Rounds[i], champion || i < rounds - 1, national);
            var winner = Opponent(y + 3);
            session.History.Add(new TournamentHistoryEntry(y, kind, Rounds[rounds - 1], champion,
                champion ? NationService.ManagerSchoolId : winner.Id, champion ? NationService.ManagerSchoolName : winner.Name, NationService.PrefectureId));
        }

        /// <summary>地区予選のリーグ戦（1勝2敗で敗退。大会の台帳には残らない）。</summary>
        private static void League(int y, TournamentKind kind, int month, int day)
        {
            for (var i = 0; i < 3; i++) Match(y, kind, month, day + i * 2, "リーグ第" + (i + 1) + "戦", i == 1, false);
        }

        private static void Match(int y, TournamentKind kind, int month, int day, string round, bool won, bool national)
        {
            var session = GameSession.Current;
            var n = session.MatchHistory.Count;
            var opponent = Opponent(n + y);
            var (more, less) = (3 + n * 7 % 11, n % 3);
            session.MatchHistory.Add(new MatchRecord
            {
                Year = y, Kind = kind, Month = month, Day = day, RoundName = round,
                OwnName = NationService.ManagerSchoolDisplayName, OpponentId = opponent.Id, OpponentName = opponent.Name,
                OwnRuns = won ? more : less, OpponentRuns = won ? less : more,
            });
            var (winner, loser) = won ? (NationService.ManagerSchoolId, opponent.Id) : (opponent.Id, NationService.ManagerSchoolId);
            session.Records.RecordOfficialMatch(winner, loser);
            if (national) session.Records.RecordKoshienMatch(winner, loser);
        }

        /// <summary>転任の記録だけを付ける（学校そのものは入れ替えない）。旧校の試合は、県内の別の学校の戦績として残る。</summary>
        private static void Transfer(int y)
        {
            var session = GameSession.Current;
            var old = Opponent(y * 5);
            session.PostingHistory.Close(old.Name, y, session.Records.For(NationService.ManagerSchoolId));
            session.MatchHistory.HandOverSchool(old.Id, NoSchool);
        }
    }
}
#endif
