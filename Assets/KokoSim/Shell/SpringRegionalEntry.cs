using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 春季地区大会（issue #1814・計画書 design-05-spring-tournament-plan §2.2）への遷移。<see cref="RegionalEntry"/> の春版で、
    /// 春季県大会の後始末（<c>HomeState.DismissResult</c>）が <see cref="EnterAfterPrefectureTournament"/> を呼んだ時点で
    /// 暦の週を待たずに連鎖する（春の地区大会は暦の週を持たない）。全国大会・神宮は無い＝地区大会が春の最後。
    ///
    /// <para>自校が県大会で出場枠（<c>data/spring-regional-tournaments.yaml</c> の県ごとの枠）に入ったときだけ対話で入る。
    /// 枠外なら地区大会は開かない（秋と違い後に続く大会・選考が無く、解いても使い道が無いので同期解決もしない）。
    /// 県大会が地区大会を兼ねる東京・北海道も開かない。</para>
    ///
    /// <para>同じ地区の他県は集計モデルで順位だけ解く（<see cref="SpringRegionalEngine.RunPrefectures"/>・数県ぶん）。
    /// 他地区の県は一切解かない（計画書 §3.1・春季大会④で背景シムの絞り込みを仕上げる）。</para>
    /// </summary>
    public static class SpringRegionalEntry
    {
        private static readonly NationCoefficients NationCoeff = new NationCoefficients();
        private const int ManagerSchoolId = -1;

        /// <summary>春季県大会が終わった直後に呼ぶ。<b>春季県大会以外・自校非対話モードなら何もしない</b>。</summary>
        /// <returns>自校が春季地区大会に出場した（＝対話モードで入った）か。</returns>
        public static bool EnterAfterPrefectureTournament(TournamentKind endedKind)
        {
            if (endedKind != TournamentKind.Spring) return false;
            if (GameSession.Current.Mode != GameMode.Normal) return false;

            // 自校が県大会で敗れたときは、消化しきれなかった残りのカードを背景で解いてから順位が確定する
            // （RegionalEntry.EnterJinguAfterRegionalTournament と同じ理由）。
            BracketFinishSim.EnsureCompleted();
            GameSession.Current.FlushPendingBracketFold();

            var myPlacement = GameSession.Current.LastSpringPlacementIds;
            if (myPlacement == null || myPlacement.Count == 0) return false;

            var myPrefId = NationService.PrefectureId;
            var myRegion = PrefectureNames.RegionOf(myPrefId);
            var fmt = RegionalFormatProvider.SpringForRegion(myRegion);
            if (fmt == null || fmt.SinglePrefecture) return false;   // 地区の定義が無い／県大会が地区大会を兼ねる

            var yearIndex = GameClock.YearIndex;
            var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            var myPrefRomaji = PrefectureNames.JisOrder[myPrefId];
            var myRank = SpringRegionalEngine.RankOf(myPlacement, ManagerSchoolId);
            var berths = Math.Max(1, fmt.BerthsFor(myPrefRomaji, calendarYear));
            if (myRank < 0 || myRank >= berths) return false;   // 出場枠外＝春はここで終わり

            var field = BuildField(myRegion, fmt, calendarYear, myPlacement, yearIndex);
            if (field.Count < 2)
            {
                UnityEngine.Debug.LogWarning(
                    $"[春季地区大会] {RegionalEntry.RegionDisplayName(myRegion)}大会の出場校が {field.Count} 校＝開催できない。");
                return false;
            }

            var manager = RegionalEntry.ManagerSchool();
            var title = Title(myRegion, yearIndex);
            var seed = TournamentEntry.TournamentSeed(TournamentKind.SpringRegional, yearIndex);
            // 今大会スコープをリセットしてから積む（春季県大会の成績を「今大会」に残さない）。
            NationService.TournamentStats.StartTournament(TournamentKind.SpringRegional, yearIndex);
            var runner = new TournamentRunner(
                field, manager, NationCoeff, new Xoshiro256Random(seed), TournamentEntry.Schedule,
                title, new PlayerMatchResolver(),
                TournamentEntry.BackgroundResolverFor(TournamentKind.SpringRegional, yearIndex),
                onBackgroundMatch: TournamentEntry.FoldBackgroundMatch,
                thirdPlaceMatch: ThirdPlaceRule.AppliesTo(TournamentKind.SpringRegional),
                drawSalt: TournamentEntry.PlayerDrawSalt);
            GameSession.Current.EnterTournament(TournamentKind.SpringRegional, title, runner, field);
            GameSession.Current.Year = yearIndex;
            return true;
        }

        /// <summary>
        /// 自地区の出場校（県ごとの出場枠ぶん）。自県は対話で戦った順位、同じ地区の他県は集計モデルで解いた順位を使う。
        /// 並びは県ID順（出場枠が同じなら乱数を使わない決定論の並び）。
        /// </summary>
        internal static List<School> BuildField(
            string region, RegionalFormat fmt, int calendarYear, IReadOnlyList<int> myPlacement, int yearIndex)
        {
            var myPrefId = NationService.PrefectureId;
            var prefIds = RegionalEntry.PrefecturesInRegion(region).ToList();
            var rng = new Xoshiro256Random(GameSeed.Master ^ (ulong)(9600 + yearIndex * 10 + (int)TournamentKind.Spring));
            var others = SpringRegionalEngine.RunPrefectures(
                NationService.Nation, prefIds.Where(id => id != myPrefId), NationCoeff, rng)
                .ToDictionary(r => r.PrefectureId, r => r.PlacementIds);

            var placements = new List<(string, IReadOnlyList<School>)>();
            foreach (var prefId in prefIds)
            {
                var placementIds = prefId == myPrefId ? myPlacement : others[prefId];
                var prefRomaji = PrefectureNames.JisOrder[prefId];
                var take = Math.Max(1, fmt.BerthsFor(prefRomaji, calendarYear));
                var schools = new List<School>();
                foreach (var id in placementIds.Take(take))
                {
                    var school = id == ManagerSchoolId ? RegionalEntry.ManagerSchool() : NationService.SchoolById(id);
                    if (school != null) schools.Add(school);
                }
                placements.Add((prefRomaji, schools));
            }
            return SpringRegionalEngine.Field(fmt, calendarYear, placements);
        }

        internal static string Title(string region, int yearIndex)
        {
            var year = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            return year + "年 春季" + RegionalEntry.RegionDisplayName(region) + "大会";
        }
    }
}
