using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 明治神宮大会（高校の部）への遷移（設計書05 §1.5b）。地区大会10校ぶんの王者によるトーナメント。
    /// 地区大会の後始末が <see cref="ContinueFrom"/> を呼んだ時点で出場校・シードは確定するが、開幕日
    /// （既定11月15日）までの間隔が1週以上空くときは<see cref="RegionalEntry"/> と同じく通常モードへ戻し、
    /// 開幕日が入る暦週（<see cref="OpenIfPending"/>）まで控える（issue #1847）。
    /// </summary>
    public static class JinguEntry
    {
        private static readonly NationCoefficients NationCoeff = new NationCoefficients();
        private static readonly SeasonCalendar Cal = new SeasonCalendar();

        /// <summary>神宮大会の乱数の種（開幕直後の経路と開幕週まで控える経路が同じ式を通る）。</summary>
        internal static ulong JinguSeed(int yearIndex)
            => GameSeed.Master ^ (ulong)(9600 + yearIndex * 10 + (int)TournamentKind.Jingu);

        /// <summary>
        /// 自地区の順位付き出場校ID（<paramref name="myRegionPlacement"/>、先頭が地区王者）から神宮大会へ
        /// つなぐ。<see cref="RegionalEntry"/> の対話/同期どちらの経路からも呼ばれる共通の入口。
        /// 出場校は確定するが、開幕が間隔待ちのときは解決を <see cref="OpenIfPending"/> へ控える。
        /// </summary>
        /// <returns>自校が神宮大会に出場した（＝対話モードで神宮大会に入った）か。</returns>
        public static bool ContinueFrom(string myRegion, IReadOnlyList<int> myRegionPlacement, int yearIndex)
        {
            if (myRegionPlacement == null || myRegionPlacement.Count == 0) return false;
            var myRegionChampionId = myRegionPlacement[0];

            IReadOnlyList<RegionalResult> otherRegions;
            using (WrapUpTimings.Measure("3b 他地区の地区大会 ComputeOtherRegions（神宮の組み合わせ）"))
                otherRegions = ComputeOtherRegions(myRegion, yearIndex);

            var field = new List<School>();
            var myChampion = myRegionChampionId == NationService.ManagerSchoolId
                ? NationService.ManagerSchool() : NationService.SchoolById(myRegionChampionId);
            if (myChampion == null) return false;
            field.Add(myChampion);
            foreach (var r in otherRegions)
            {
                if (!r.ChampionToJingu || !r.HasChampion) continue;
                var s = NationService.SchoolById(r.ChampionId);
                if (s != null) field.Add(s);
            }
            if (field.Count < 2)
            {
                // 他9地区の王者が1校も居ない＝地区大会が組めていない（＝47県の秋季県大会が空）。
                // ここで黙って返すと明治神宮大会もセンバツ選考も丸ごと飛ぶ
                // （issue autumn-regional-field-collapses-after-load）。
                UnityEngine.Debug.LogWarning(
                    $"[明治神宮] 出場校が {field.Count} 校＝開催できない。神宮大会とセンバツ選考を飛ばす"
                    + $"（他地区の王者={otherRegions.Count(r => r.ChampionToJingu && r.HasChampion)} 校）。");
                return false;
            }

            var seed = JinguSeed(yearIndex);
            var title = Title(yearIndex);
            var championIsManager = myRegionChampionId == NationService.ManagerSchoolId;

            if (championIsManager)
            {
                // 地区王者として神宮大会へ進むことをマネージャーが会話で知らせる（issue #1846）。これは
                // 間隔が空くときも控える前に出す（決定とUI提示の分離・RegionalEntry.Start と同じ）。
                var regionName = PrefectureNames.RegionDisplayName(myRegion);
                EventService.PushUncapped(RegionalQualifyScene.JinguEventId, null,
                    PresentedEffect.Good(RegionalQualifyScene.JinguResultLine(regionName, DisplayNames.Current.Jingu)),
                    yearIndex, new Dictionary<string, string> { ["region"] = regionName });
            }

            // 開幕日（既定11月15日）までの間隔が1週以上空くときは、即座に連鎖せず通常モードへ戻し、
            // 開幕日が入る暦週まで控える（出場校・シードは確定済み＝開幕時に乱数を引き直さない。issue #1847）。
            if (TournamentDate.GapWeeksBeforeOpening(TournamentEntry.Schedule, Cal, TournamentKind.Jingu, GameClock.Week) >= 1)
            {
                GameSession.Current.SetPendingJinguOpening(field.Select(s => s.Id).ToList(), title, yearIndex, myRegionPlacement);
                return false;
            }

            return ResolveField(field, seed, title, championIsManager, myRegion, myRegionChampionId, otherRegions, myRegionPlacement, yearIndex);
        }

        /// <summary>
        /// 開幕日が入る暦週に呼ぶ（<see cref="GameClock"/> の週送りフックから）。地区大会の後始末で控えた
        /// 出場校・シードを、実際の神宮大会（対話／観ずに同期解決）へ入れる（issue #1847）。
        /// </summary>
        /// <returns>自校が神宮大会に対話で入ったか。</returns>
        public static bool OpenIfPending()
        {
            var fieldIds = GameSession.Current.PendingJinguOpeningFieldIds;
            if (fieldIds == null || fieldIds.Count == 0) return false;   // 控えなし（未確定 or 既に開幕済み）

            var title = GameSession.Current.PendingJinguOpeningTitle;
            var yearIndex = GameSession.Current.PendingJinguOpeningYearIndex;
            IReadOnlyList<int> myRegionPlacement = (IReadOnlyList<int>)GameSession.Current.PendingJinguOpeningMyRegionPlacementIds
                ?? Array.Empty<int>();
            GameSession.Current.ClearPendingJinguOpening();
            if (yearIndex != GameClock.YearIndex) return false;   // 開けないまま年度を跨いだ控えは捨てる（古い年の大会を開かない）

            // 控えの間に終了→ロードすると全国裏試合の結果（セーブに載らない）が空になり、神宮大会とセンバツ選考が
            // 丸ごと飛ぶ。同じシードで積み直す（手元にあれば何もしない・issue #1847）。
            TournamentEntry.EnsureAutumnBackgroundResults(yearIndex);

            var field = new List<School>(fieldIds.Count);
            foreach (var id in fieldIds)
            {
                var s = id == NationService.ManagerSchoolId ? NationService.ManagerSchool() : NationService.SchoolById(id);
                if (s != null) field.Add(s);
            }
            var championIsManager = fieldIds.Count > 0 && fieldIds[0] == NationService.ManagerSchoolId;
            var seed = JinguSeed(yearIndex);
            var myRegion = PrefectureNames.RegionOf(NationService.PrefectureId);

            // センバツ選考（ContinueFrom の非王者経路）が使う自地区の順位は、確定時点で控えておいた値を使う
            // （控えのあいだに GameSession.MyRegionPlacementIds 側が別の理由で動いても引かれない・issue #1847）。
            // 他地区の結果は、他県の秋季県大会・地区大会の結果が控えの間に増減しない（開幕を待っているのは
            // 自地区の神宮進出だけ）ので再計算して安全（乱数は専用Forkで本編へ波及しない）。
            IReadOnlyList<RegionalResult> otherRegions;
            using (WrapUpTimings.Measure("3b 他地区の地区大会 ComputeOtherRegions（神宮開幕時の再計算）"))
                otherRegions = ComputeOtherRegions(myRegion, yearIndex);
            var myRegionChampionId = myRegionPlacement.Count > 0 ? myRegionPlacement[0] : NationService.ManagerSchoolId;

            return ResolveField(field, seed, title, championIsManager, myRegion, myRegionChampionId, otherRegions, myRegionPlacement, yearIndex);
        }

        /// <summary>
        /// 確定済みの出場校を実際に解決する（対話プレイ or 観ずに同期解決してセンバツ選考へ）。即座連鎖・
        /// 開幕週待ちのどちらの経路からも呼ぶ共通の末尾（issue #1847）。
        /// </summary>
        /// <returns>自校が神宮大会に対話で入ったか。</returns>
        private static bool ResolveField(
            List<School> field, ulong seed, string title, bool championIsManager,
            string myRegion, int myRegionChampionId, IReadOnlyList<RegionalResult> otherRegions,
            IReadOnlyList<int> myRegionPlacement, int yearIndex)
        {
            if (championIsManager)
            {
                var manager = NationService.ManagerSchool();
                // 他地区の王者は県大会の個人成績が無い＝試合中の相手の成績が「—」になる。県大会の道のりを打ち直して通算へ積む
                // （地区大会で積んだ校は積み済みの目印で飛ばす。issue #1850）。
                RegionalEntry.StartOpponentQualifierReplay(field, yearIndex);
                // 今大会スコープをリセットしてから積む（前の秋季県大会・地区大会の成績を「今大会」に残さない）。
                NationService.TournamentStats.StartTournament(TournamentKind.Jingu, yearIndex);
                var runner = new TournamentRunner(
                    field, manager, NationCoeff, new Xoshiro256Random(seed), TournamentEntry.Schedule,
                    title, new PlayerMatchResolver(), TournamentEntry.BackgroundResolverFor(TournamentKind.Jingu, yearIndex),
                    onBackgroundMatch: TournamentEntry.FoldBackgroundMatch, drawSalt: TournamentEntry.PlayerDrawSalt);
                GameSession.Current.EnterTournament(TournamentKind.Jingu, title, runner, field);
                GameSession.Current.Year = yearIndex;
                return true;
            }

            int jinguChampionId;
            using (WrapUpTimings.Measure("3c 神宮大会を同期で解く"))
            {
                var spectated = TournamentRunner.Spectated(field, NationCoeff, new Xoshiro256Random(seed),
                    TournamentEntry.Schedule, title);
                spectated.DrainBracketResolution();
                var byId = field.ToDictionary(s => s.Id);
                jinguChampionId = KnockoutPlacement.FromMatches(spectated.BuildBracketView().Matches, id => byId[id])
                    .Select(s => s.Id).FirstOrDefault();
            }
            var jinguChampionRegion = RegionOfChampion(jinguChampionId, myRegion, myRegionChampionId, otherRegions);
            using (WrapUpTimings.Measure("3d センバツ32校の選考 SenbatsuEntry.ContinueFrom"))
                SenbatsuEntry.ContinueFrom(myRegion, myRegionPlacement, otherRegions, jinguChampionRegion, yearIndex);
            return false;
        }

        /// <summary>
        /// 自校が神宮大会を対話プレイし終えた直後に呼ぶ（<see cref="HomeState.DismissResult"/> から）。
        /// <b>神宮大会以外・自校非対話モードなら何もしない</b>。
        /// </summary>
        public static bool EnterSenbatsuAfterJinguTournament(TournamentKind endedKind)
        {
            if (endedKind != TournamentKind.Jingu) return false;
            if (GameSession.Current.Mode != GameMode.Normal) return false;

            // 自校が神宮大会で優勝せず敗退したときは LastJinguChampionId がまだ背景畳み込み待ち
            // （RegionalEntry.EnterJinguAfterRegionalTournament と同じ理由・2026-08-22 実機検証で発見）。
            // 先に完了させないと ?? PrefectureResult.NoChampion に落ちて「神宮に王者が居ない」扱いになる。
            using (WrapUpTimings.Measure("4a 神宮の敗退後の残り試合 BracketFinishSim"))
                BracketFinishSim.EnsureCompleted();
            GameSession.Current.FlushPendingBracketFold();

            var myPlacement = GameSession.Current.MyRegionPlacementIds;
            if (myPlacement == null || myPlacement.Count == 0) return false;
            var myRegion = PrefectureNames.RegionOf(NationService.PrefectureId);

            IReadOnlyList<RegionalResult> otherRegions;
            using (WrapUpTimings.Measure("4b 他地区の地区大会 ComputeOtherRegions（神宮のあとのセンバツ選考）"))
                otherRegions = ComputeOtherRegions(myRegion, GameClock.YearIndex);
            var jinguChampionId = GameSession.Current.LastJinguChampionId ?? PrefectureResult.NoChampion;
            var jinguChampionRegion = RegionOfChampion(jinguChampionId, myRegion, myPlacement[0], otherRegions);
            using (WrapUpTimings.Measure("4c センバツ32校の選考 SenbatsuEntry.ContinueFrom"))
                SenbatsuEntry.ContinueFrom(myRegion, myPlacement, otherRegions, jinguChampionRegion, GameClock.YearIndex);
            return false;
        }

        private static string RegionOfChampion(
            int championId, string myRegion, int myRegionChampionId, IReadOnlyList<RegionalResult> otherRegions)
        {
            if (championId == myRegionChampionId) return myRegion;
            foreach (var r in otherRegions) if (r.ChampionId == championId) return r.Region;
            return myRegion;   // 想定外（データ欠如）は自地区へ倒す＝神宮枠の付与を諦めない
        }

        /// <summary>自地区以外の9地区の地区大会を解決する（<see cref="RegionalNationEngine.RunOtherRegions"/>）。
        /// 自県は対話プレイ済み（<c>GameSession.LastAutumnPlacementIds</c>）、他県は背景シムの結果を使う。</summary>
        internal static IReadOnlyList<RegionalResult> ComputeOtherRegions(string myRegion, int yearIndex)
        {
            var calendarYear = SeasonClock.SeasonBaseYear + (yearIndex - 1);
            var placements = new Dictionary<int, IReadOnlyList<int>>();
            var myPrefId = NationService.PrefectureId;
            var myPlacement = GameSession.Current.LastAutumnPlacementIds;
            if (myPlacement != null) placements[myPrefId] = myPlacement;
            // 県大会が地区大会を兼ねる地区（東京・北海道）のセンバツ選考が使う「負けた試合の点差」（issue #1852）。
            var prefMargins = new Dictionary<int, int>();
            if (GameSession.Current.LastAutumnLossMargins != null)
                foreach (var kv in GameSession.Current.LastAutumnLossMargins) prefMargins[kv.Key] = kv.Value;
            foreach (var r in AutumnBackgroundSim.PrefectureResults)
            {
                placements[r.PrefectureId] = r.PlacementIds;
                foreach (var kv in r.LossMargins) prefMargins[kv.Key] = kv.Value;
            }

            var seed = GameSeed.Master ^ (ulong)(9550 + yearIndex * 10);
            return RegionalNationEngine.RunOtherRegions(
                RegionalFormatProvider.Set, placements, PrefectureNames.RegionOf,
                id => id == NationService.ManagerSchoolId ? NationService.ManagerSchool() : NationService.SchoolById(id),
                NationCoeff, new Xoshiro256Random(seed), calendarYear, excludeRegion: myRegion,
                prefectureLossMargins: prefMargins);
        }

        private static string Title(int yearIndex)
            => (SeasonClock.SeasonBaseYear + (yearIndex - 1)) + "年 " + KokoSim.Engine.Season.DisplayNames.Current.JinguOfficial;
    }
}
