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
    /// 出場校を確定する。開幕日（既定5月17日）まで1週以上空くときは通常モードへ戻して控え、開幕日が入る暦週に
    /// <see cref="OpenIfPending"/>（<see cref="GameClock"/> の週送りフック）で大会へ入る（秋の地区大会 #1847 と同じ形・issue #2300）。
    /// 空かないとき（日程を詰めた設定）は従来どおりその場で入る。全国大会・神宮は無い＝地区大会が春の最後。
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
        private static readonly SeasonCalendar Cal = new SeasonCalendar();

        /// <summary>春の他県の集計（春季県大会）の乱数の種。辞退した年の自県順位（SpringSeeding）も同じ式。</summary>
        internal static ulong SpringSummarySeed(int yearIndex)
            => GameSeed.Master ^ (ulong)(9600 + yearIndex * 10 + (int)TournamentKind.Spring);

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
            var fmt = RegionalFormatProvider.SpringFormatFor(myPrefId);   // 春の東京は関東大会（issue #1819）
            if (fmt == null || fmt.SinglePrefecture) return false;   // 地区の定義が無い／県大会が地区大会を兼ねる
            var myRegion = fmt.Region;

            var yearIndex = GameClock.YearIndex;
            var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            var myPrefRomaji = PrefectureNames.JisOrder[myPrefId];
            var myRank = SpringRegionalEngine.RankOf(myPlacement, NationService.ManagerSchoolId);
            var berths = Math.Max(1, fmt.BerthsFor(myPrefRomaji, calendarYear));
            if (myRank < 0 || myRank >= berths) return false;   // 出場枠外＝春はここで終わり

            var field = BuildField(myRegion, fmt, calendarYear, myPlacement, yearIndex);
            if (field.Count < 2)
            {
                UnityEngine.Debug.LogWarning(
                    $"[春季地区大会] {PrefectureNames.RegionDisplayName(myRegion)}大会の出場校が {field.Count} 校＝開催できない。");
                return false;
            }

            var title = Title(myRegion, yearIndex);

            // 開幕日までの間隔が1週以上空くときは、即座に連鎖せず通常モードへ戻し、開幕日が入る暦週まで控える
            // （出場校は確定済み＝開幕時に乱数を引き直さない。秋の地区大会と同じ・issue #2300）。
            if (TournamentDate.GapWeeksBeforeOpening(
                    TournamentEntry.Schedule, Cal, TournamentKind.SpringRegional, GameClock.Week) >= 1)
            {
                GameSession.Current.SetPendingSpringRegionalOpening(field.Select(s => s.Id).ToList(), title, yearIndex);
                return false;
            }

            return Start(field, title, yearIndex);
        }

        /// <summary>
        /// 開幕日が入る暦週に呼ぶ（<see cref="GameClock"/> の週送りフックから）。春季県大会の後始末で控えた
        /// 出場校を、実際の春季地区大会へ入れる（issue #2300）。控えが無ければ何もしない。
        /// </summary>
        /// <returns>自校が春季地区大会に対話で入ったか。</returns>
        public static bool OpenIfPending()
        {
            var fieldIds = GameSession.Current.PendingSpringRegionalOpeningFieldIds;
            if (fieldIds == null || fieldIds.Count == 0) return false;   // 控えなし（枠外 or 既に開幕済み）

            var title = GameSession.Current.PendingSpringRegionalOpeningTitle;
            var yearIndex = GameSession.Current.PendingSpringRegionalOpeningYearIndex;
            GameSession.Current.ClearPendingSpringRegionalOpening();
            if (yearIndex != GameClock.YearIndex) return false;   // 開けないまま年度を跨いだ控えは捨てる
            if (GameSession.Current.Mode != GameMode.Normal) return false;

            var field = new List<School>(fieldIds.Count);
            foreach (var id in fieldIds)
            {
                var school = id == NationService.ManagerSchoolId ? NationService.ManagerSchool() : NationService.SchoolById(id);
                if (school != null) field.Add(school);
            }
            if (field.Count < 2) return false;
            return Start(field, title, yearIndex);
        }

        /// <summary>確定済みの出場校で春季地区大会へ入る。即座連鎖・開幕週待ちの両方の経路の共通の末尾。</summary>
        private static bool Start(List<School> field, string title, int yearIndex)
        {
            var manager = NationService.ManagerSchool();
            var seed = TournamentEntry.TournamentSeed(TournamentKind.SpringRegional, yearIndex);
            // 組み合わせは秋と同じ地区の決まりで抽選する（issue #2332・春の yaml の draw:）。出場校は県ごとに順位の順で並んでいる。
            var drawFmt = RegionalFormatProvider.SpringFormatFor(NationService.PrefectureId);
            var draw = drawFmt == null ? null
                : RegionalDrawPlan.FromFieldOrder(drawFmt.Draw, field, drawFmt.HostFor(SeasonClock.SeasonBaseYear + (yearIndex - 1)));
            // 今大会スコープをリセットしてから積む（春季県大会の成績を「今大会」に残さない）。
            NationService.TournamentStats.StartTournament(TournamentKind.SpringRegional, yearIndex);
            var runner = new TournamentRunner(
                field, manager, NationCoeff, new Xoshiro256Random(seed), TournamentEntry.Schedule,
                title, new PlayerMatchResolver(),
                TournamentEntry.BackgroundResolverFor(TournamentKind.SpringRegional, yearIndex),
                onBackgroundMatch: TournamentEntry.FoldBackgroundMatch,
                thirdPlaceMatch: ThirdPlaceRule.AppliesTo(TournamentKind.SpringRegional),
                drawSalt: TournamentEntry.PlayerDrawSalt,
                regionalDraw: draw);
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
            var prefIds = RegionalFormatProvider.SpringPrefectureIds(fmt).ToList();   // 枠の表に載っている県（春の関東は東京を含む）
            var rng = new Xoshiro256Random(SpringSummarySeed(yearIndex));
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
                    var school = id == NationService.ManagerSchoolId ? NationService.ManagerSchool() : NationService.SchoolById(id);
                    if (school != null) schools.Add(school);
                }
                placements.Add((prefRomaji, schools));
            }
            return SpringRegionalEngine.Field(fmt, calendarYear, placements);
        }

        internal static string Title(string region, int yearIndex)
        {
            var year = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            return year + "年 春季" + PrefectureNames.RegionDisplayName(region) + "大会";
        }
    }
}
