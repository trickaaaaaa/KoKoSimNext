using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 春のセンバツ本戦（32代表校の全国大会）への遷移（設計書05 §1.5b）。<see cref="KoshienEntry"/> の
    /// センバツ版で、作り込みは夏の甲子園と同格にする（N年ぶりN回目・専用イベント・大会展望）。
    ///
    /// <para>神宮大会が終わった瞬間（<see cref="JinguEntry"/> の即座連鎖の末尾）に32校は確定済みで、
    /// <see cref="ContinueFrom"/> がそれを <see cref="GameSession.PendingSenbatsuFieldIds"/> へ控えるだけ。
    /// 選考発表週（<see cref="SeasonCalendar.SenbatsuAnnounceWeek"/>）に <see cref="Announce"/> が読み上げるが、
    /// ここでも大会モードへは入らない＝発表のあとは通常モードへ戻り、開幕日（既定3月19日）が入る暦週に
    /// <see cref="OpenIfPending"/> が実際の大会（対話／観るだけのセンバツ）を開く（issue #1864）。
    /// 発表〜開幕の間（2月〜3月中旬）は練習・練習試合・入部予定者の確定などが普通に回る。</para>
    /// </summary>
    public static class SenbatsuEntry
    {
        private static readonly NationCoefficients NationCoeff = new NationCoefficients();

        /// <summary>
        /// 地区大会・明治神宮大会が終わった時点でセンバツ32校を確定し控える。一般選考は既に決まった順位から
        /// 機械的に選ぶだけで乱数を引かないが、21世紀枠（issue #1866）は専用の Fork した乱数で重み付き抽選する
        /// （本編の乱数列は進めない＝<see cref="GameSeed.Master"/> から新しく立てる独立列）。
        /// </summary>
        public static void ContinueFrom(
            string myRegion, IReadOnlyList<int> myRegionPlacement,
            IReadOnlyList<RegionalResult> otherRegions, string jinguChampionRegion, int yearIndex)
        {
            var placements = new Dictionary<string, IReadOnlyList<School>>
            {
                [myRegion] = ResolveSchools(myRegionPlacement),
            };
            foreach (var r in otherRegions) placements[r.Region] = ResolveSchools(r.PlacementIds);

            // 関東・東京の比較枠（issue #1852）が使う「負けた試合の点差」。自地区は自校が出た大会（または同期解決）の記録、
            // 他地区は集計モデルで解いた記録。点差が無い学校は強さ→ID順に落ちる。
            var lossMargins = new Dictionary<int, int>();
            var mine = GameSession.Current.MyRegionLossMargins;
            if (mine != null) foreach (var kv in mine) lossMargins[kv.Key] = kv.Value;
            foreach (var r in otherRegions) foreach (var kv in r.LossMargins) lossMargins[kv.Key] = kv.Value;

            var berths = new SenbatsuBerths();
            var calendarYear = SeasonClock.TournamentCalendarYear(TournamentKind.SenbatsuKoshien, yearIndex);
            var centuryCandidates = BuildCenturyCandidates();
            var centuryRng = new Xoshiro256Random(GameSeed.Master ^ (ulong)(9650 + yearIndex * 10));

            // 21世紀枠で自校が選ばれたかを知るため、一般選考（＋神宮枠）だけの結果と比べる（issue #1866）。
            var generalOnly = SenbatsuSelection.Select(placements, berths, jinguChampionRegion, lossMargins);
            var field = SenbatsuSelection.Select(
                placements, berths, jinguChampionRegion, lossMargins,
                centuryCandidates, GameSession.Current.Records, calendarYear, centuryRng);
            var fieldIds = field.Select(s => s.Id).ToList();
            var managerIsCentury = field.Any(s => s.Id == NationService.ManagerSchoolId) && generalOnly.All(s => s.Id != NationService.ManagerSchoolId);
            GameSession.Current.SetPendingSenbatsuField(fieldIds, jinguChampionRegion, managerIsCentury);
            // 自校が地区大会に出ないまま21世紀枠で選ばれた年は、展望の自校の「地区大会」成績に今年の秋の成績を写す（#3002-9）。
            if (managerIsCentury) GameSession.Current.Stats.FillRegionalQualifierFromAutumnIfEmpty();
            // 21世紀枠で選ばれた校＝一般選考（＋神宮枠）に居ない出場校。大会展望の印に使う（issue #1937）。
            var generalIds = new HashSet<int>(generalOnly.Select(s => s.Id));
            GameSession.Current.SetSenbatsuCenturyIds(fieldIds.Where(id => !generalIds.Contains(id)));
            // 出場校が秋の大会で何番目だったかも控える（issue #3428）。21世紀枠は県大会、ほかは地区大会（東京・北海道は県大会が兼ねる）。
            var placingOf = new List<SchoolPlacing>();
            foreach (var s in field)
            {
                var ids = !generalIds.Contains(s.Id) ? null
                    : PrefectureNames.RegionOf(s.PrefectureId) == myRegion ? myRegionPlacement
                    : otherRegions.FirstOrDefault(r => r.Region == PrefectureNames.RegionOf(s.PrefectureId))?.PlacementIds;
                var placing = generalIds.Contains(s.Id) ? SchoolPlacing.Of(ids, s.Id) : AutumnPlacingOf(s);
                if (placing != null) placingOf.Add(placing);
            }
            GameSession.Current.SetSenbatsuPlacings(placingOf);

            // 選出校の地区大会成績を背景で打ち直す（設計書05 §1.5b）。選考発表までに終わっていれば
            // 「選手一人一人の地区大会成績」が実測で埋まる。終わっていなくても進行は止まらない（読み物なので）。
            // 自地区の他校は、自校が対話で戦った年は今大会スコープの写しで入っている。出ない年に同期で解いた大会だけ道のりを渡して打ち直す
            // （東京・北海道は県大会が地区大会を兼ねるので県大会の全カード・issue #1865）。
            var myFormat = RegionalFormatProvider.ForRegion(myRegion);
            var myViaAutumn = myFormat != null && myFormat.SinglePrefecture;
            var myMatches = myViaAutumn ? GameSession.Current.LastAutumnMatches : GameSession.Current.LastRegionalMatches;
            SenbatsuQualifierStatsSim.Start(
                fieldIds, otherRegions, myRegionPlacement, myMatches, myViaAutumn,
                GameSession.Current.LastAutumnMatches, yearIndex, GameSeed.Master);
        }

        /// <summary>
        /// 選考発表週に呼ぶ（<see cref="GameClock"/> の週送りフックから）。控えていた32校を読み上げるだけで、
        /// 大会モードへは入らない（通常モードのまま週を終える）。選出なら激励金を渡し、選外・非候補なら
        /// それぞれの一言を流す。実際の開幕（対話／観るだけのセンバツ）は <see cref="OpenIfPending"/> に委ねる
        /// ＝開幕日（既定3月19日）が入る暦週まで、控え（<see cref="GameSession.PendingSenbatsuOpeningFieldIds"/>）
        /// として持つ（issue #1864）。
        /// </summary>
        public static void Announce()
        {
            var fieldIds = GameSession.Current.PendingSenbatsuFieldIds;
            if (fieldIds == null || fieldIds.Count == 0) return;   // 神宮大会が一度も走っていない（新規ゲーム等）

            var yearIndex = GameClock.YearIndex;
            // 選考は第42週（暦の翌年2月1週目）・大会は翌年3月＝出場年は年度の暦年ではなく実開催の暦年（issue #1218）。
            var calendarYear = SeasonClock.CalendarYear(yearIndex, GameClock.Week);
            RecordAppearances(fieldIds, calendarYear);

            var selected = fieldIds.Contains(NationService.ManagerSchoolId);
            var entered = ManagerEnteredRegional();
            var selectedViaCentury = GameSession.Current.PendingSenbatsuManagerIsCentury;   // 消費前に控えを読む
            GameSession.Current.ClearRegionalPlacement();   // 次の年へ持ち越さない（出場判定が前年の値に化けるのを防ぐ）
            GameSession.Current.SetPendingSenbatsuField(new List<int>(), "");   // 発表済み＝消費する
            var title = Title(yearIndex);

            var kind = SenbatsuAnnounceScene.KindOf(selected, entered);
            if (kind != SenbatsuAnnounceKind.Selected)
            {
                // 選外の場面は「候補だった（秋季地区大会に出た）年」だけ。出ていない年はマネージャーのひとことだけの短い場面で流す（#1732）。
                if (kind == SenbatsuAnnounceKind.NotSelected)
                    EventService.PushUncapped(SenbatsuAnnounceScene.NotSelectedEventId, subjectName: null,
                        PresentedEffect.Bad(KokoSim.Engine.Season.DisplayNames.Current.Senbatsu + "出場ならず。"));
                else
                    EventService.PushUncapped(SenbatsuAnnounceScene.NotEnteredEventId, subjectName: null, effect: null);
            }
            else
            {
                // 21世紀枠で選ばれた年は専用の場面を先に出す（オーナー決定2026-12-01「自校が選ばれたとき専用の会話」）。
                // 激励金（PushBerthDonation）は一般選考と同じものを続けて出す。
                if (selectedViaCentury)
                    EventService.PushUncapped(SenbatsuAnnounceScene.CenturySelectedEventId, subjectName: null, effect: null);
                PushBerthDonation();
            }

            // 選出・選外・非候補のいずれも、観るだけ／対話モードへの実際の開幕は開幕週まで控える。
            GameSession.Current.SetPendingSenbatsuOpening(fieldIds, title, yearIndex);
        }

        /// <summary>
        /// 開幕日（既定3月19日）が入る暦週に呼ぶ（<see cref="GameClock"/> の週送りフックから）。選考発表で
        /// 控えていた32校を実際の大会へ入れる。組み合わせ抽選の場面は実物どおりここ（開幕直前）に出す
        /// （オーナー決定・2026-11-29）。
        /// </summary>
        public static void OpenIfPending()
        {
            var fieldIds = GameSession.Current.PendingSenbatsuOpeningFieldIds;
            if (fieldIds == null || fieldIds.Count == 0) return;   // 発表がまだ or 既に開幕済み

            var yearIndex = GameSession.Current.PendingSenbatsuOpeningYearIndex;
            var title = Title(yearIndex);   // 控え中のセーブに焼かれた古い題名（1年早い年・#2500）は引かず作り直す
            GameSession.Current.ClearPendingSenbatsuOpening();

            var field = new List<School>(fieldIds.Count);
            foreach (var id in fieldIds)
            {
                var s = id == NationService.ManagerSchoolId ? NationService.ManagerSchool() : NationService.SchoolById(id);
                if (s != null) field.Add(s);
            }
            var selected = fieldIds.Contains(NationService.ManagerSchoolId);
            var seed = GameSeed.Master ^ (ulong)(9700 + yearIndex * 10 + (int)TournamentKind.SenbatsuKoshien);

            if (!selected)
            {
                var spectated = BuildSpectatedRunner(field, title, seed, yearIndex);
                GameSession.Current.EnterSpectatedSenbatsu(title, spectated, field);
                return;
            }

            var runner = BuildPlayerRunner(field, title, seed, yearIndex);
            PushDraw(runner);
            GameSession.Current.EnterTournament(TournamentKind.SenbatsuKoshien, title, runner, field);
            GameSession.Current.Year = yearIndex;
        }

        /// <summary>自校が今年の秋季地区大会に出場したか（＝センバツの候補だったか）。地区大会を開く地区は
        /// 自校が対話で戦った地区大会の順位に自校が入っているか。単独県開催の地区（東京・北海道）は
        /// 県大会が地区大会を兼ねるので県大会の順位で見る（設計書05 §1.5・§4）。</summary>
        internal static bool ManagerEnteredRegional()
        {
            var fmt = RegionalFormatProvider.ForRegion(PrefectureNames.RegionOf(NationService.PrefectureId));
            var placement = fmt != null && fmt.SinglePrefecture
                ? GameSession.Current.LastAutumnPlacementIds
                : GameSession.Current.LastRegionalPlacementIds;
            return placement != null && placement.Contains(NationService.ManagerSchoolId);
        }

        /// <summary>セーブから観るだけのセンバツへ復帰する（<see cref="TournamentEntry.RestoreRunner"/> のセンバツ版）。</summary>
        public static void RestoreSpectated(TournamentSaveState t)
        {
            if (t == null) return;
            var field = new List<School>(t.FieldSchoolIds.Count);
            foreach (var id in t.FieldSchoolIds)
            {
                var s = NationService.SchoolById(id);
                if (s == null) throw new InvalidOperationException($"セーブのセンバツ出場校 Id={id} が全国に見つかりません。");
                field.Add(s);
            }
            var runner = TournamentRunner.FromSaved(
                t.Runner, field, NationService.ManagerSchool(), NationCoeff, TournamentEntry.Schedule,
                playerResolver: null, backgroundResolver: TournamentEntry.BackgroundResolverFor(TournamentKind.SenbatsuKoshien, GameClock.YearIndex),
                onBackgroundMatch: TournamentEntry.FoldBackgroundMatch);
            GameSession.Current.RestoreSpectatedSenbatsu(t, runner, field);
        }

        public static string Title(int yearIndex)
            => SeasonClock.TournamentCalendarYear(TournamentKind.SenbatsuKoshien, yearIndex) + "年 " + KokoSim.Engine.Season.DisplayNames.Current.SenbatsuOfficial;

        private static List<School> ResolveSchools(IReadOnlyList<int> ids)
        {
            var list = new List<School>(ids.Count);
            foreach (var id in ids)
            {
                var s = id == NationService.ManagerSchoolId ? NationService.ManagerSchool() : NationService.SchoolById(id);
                if (s != null) list.Add(s);
            }
            return list;
        }

        /// <summary>その学校が今年の秋の県大会で何番目だったか（自県は自校が戦った大会・他県は背景シム）。まだ無ければ null。</summary>
        internal static SchoolPlacing AutumnPlacingOf(School school)
        {
            if (school.PrefectureId == NationService.PrefectureId)
                return SchoolPlacing.Of(GameSession.Current.LastAutumnPlacementIds, school.Id);
            foreach (var r in AutumnBackgroundSim.PrefectureResults)
                if (r.PrefectureId == school.PrefectureId) return SchoolPlacing.Of(r.PlacementIds, school.Id);
            return null;
        }

        /// <summary>21世紀枠（issue #1866）の候補を全47県の秋の県大会の順位＋参加校数から組む。他46県は背景シム
        /// （<see cref="AutumnBackgroundSim.PrefectureResults"/>・この時点で確定済み＝<see cref="JinguEntry.ComputeOtherRegions"/>
        /// が直前に同じ値を読んでいる）、自県は <see cref="GameSession.LastAutumnPlacementIds"/>（全参加校の順位）。
        /// 地区大会の出場枠に絞られる前の全員が候補の対象になり、選考で県で1校→地区で1校→2校に絞る（issue #2183）。</summary>
        private static List<CenturyCandidate> BuildCenturyCandidates()
        {
            var list = new List<CenturyCandidate>();
            var myPlacement = GameSession.Current.LastAutumnPlacementIds;
            if (myPlacement != null && myPlacement.Count > 0)
            {
                // 所属地区は21世紀枠の「県で1校→地区で1校」の絞り込みに使う（issue #2183）。
                var myRegion = KokoSim.Engine.Nation.PrefectureNames.RegionOf(NationService.PrefectureId);
                // 線を決める校数は県の全校＋自校（地区予選を勝ち抜く前を含む。他県の EntrantCount と同じ数え方・issue #2546）。
                var myEntrantCount = KokoSim.Engine.Nation.Tournaments.AutumnFlowEngine.CenturyEntrantCount(
                    NationService.Nation, NationService.PrefectureId, NationService.ManagerSchoolId);
                for (var i = 0; i < myPlacement.Count; i++)
                {
                    var s = myPlacement[i] == NationService.ManagerSchoolId ? NationService.ManagerSchool() : NationService.SchoolById(myPlacement[i]);
                    if (s != null) list.Add(new CenturyCandidate(s, i + 1, myEntrantCount, myRegion));
                }
            }
            foreach (var r in AutumnBackgroundSim.PrefectureResults)
            {
                for (var i = 0; i < r.PlacementIds.Count; i++)
                {
                    var s = NationService.SchoolById(r.PlacementIds[i]);
                    if (s != null) list.Add(new CenturyCandidate(s, i + 1, r.EntrantCount, r.RegionRomaji));
                }
            }
            return list;
        }

        private static void RecordAppearances(IReadOnlyList<int> fieldIds, int calendarYear)
        {
            foreach (var id in fieldIds)
                GameSession.Current.Records.RecordKoshienAppearance(id, KoshienKind.Spring, calendarYear);
        }

        private static TournamentRunner BuildPlayerRunner(
            IReadOnlyList<School> field, string title, ulong seed, int yearIndex)
        {
            NationService.TournamentStats.StartTournament(TournamentKind.SenbatsuKoshien, yearIndex);
            return new TournamentRunner(
                field, NationService.ManagerSchool(), NationCoeff, new Xoshiro256Random(seed),
                TournamentEntry.Schedule, title, new PlayerMatchResolver(), TournamentEntry.BackgroundResolverFor(TournamentKind.SenbatsuKoshien, yearIndex),
                isNationalTournament: true, onBackgroundMatch: TournamentEntry.FoldBackgroundMatch, drawSalt: TournamentEntry.PlayerDrawSalt);
        }

        private static TournamentRunner BuildSpectatedRunner(
            IReadOnlyList<School> field, string title, ulong seed, int yearIndex)
        {
            NationService.TournamentStats.StartTournament(TournamentKind.SenbatsuKoshien, yearIndex);
            return TournamentRunner.Spectated(
                field, NationCoeff, new Xoshiro256Random(seed), TournamentEntry.Schedule, title,
                TournamentEntry.BackgroundResolverFor(TournamentKind.SenbatsuKoshien, yearIndex), isNationalTournament: true, onBackgroundMatch: TournamentEntry.FoldBackgroundMatch);
        }

        private static void PushBerthDonation()
        {
            var c = ManagerService.Coefficients;
            var m = ManagerService.Manager;
            var amount = c.KoshienBerthDonationBase + c.KoshienBerthDonationPerFame * m.Fame;

            var before = m.Funds;
            m.Funds += amount;
            var moved = m.Funds - before;

            EventService.PushUncapped("senbatsu_berth_donation", subjectName: null,
                PresentedEffect.Good("部費 ＋" + Math.Round(moved).ToString("0") + " 万！"));
        }

        private static void PushDraw(TournamentRunner runner)
        {
            var opponent = runner.NextOpponent;
            var sentence = opponent == null
                ? "初戦は不戦勝。2回戦から登場する。"
                : "初戦の相手は " + opponent.Name + "（"
                  + TournamentDate.Label(TournamentEntry.Schedule, TournamentKind.SenbatsuKoshien, runner.NextMatchDay)
                  + "）に決まった。";
            EventService.PushUncapped("senbatsu_draw", subjectName: null, PresentedEffect.Good(sentence));
        }
    }
}
