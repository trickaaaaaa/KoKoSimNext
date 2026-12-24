using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 秋季地区予選（神奈川7地区・兵庫5地区・愛知5地区・北海道10支部等、地理固定割の県だけ）から
    /// 秋季県大会（<see cref="TournamentKind.Autumn"/>）への遷移。<see cref="KoshienEntry"/>／
    /// <see cref="RegionalEntry"/> と同型のシェル層クラス（issue autumn-district-tournament-not-wired）。
    ///
    /// <para><b>暦の週では始まらない。</b> 秋季地区予選の後始末（<c>HomeState.DismissResult</c>）から
    /// 直接つなぐ（夏の甲子園と同じ理由＝暦の開幕週を作らない）。</para>
    ///
    /// <para>自校の地区は <see cref="TournamentEntry"/> が対話プレイで消化する（1つの
    /// <see cref="TournamentRunner"/>）。同じ県の他地区は、自校の地区予選を遊んでいる間に
    /// <see cref="OtherDistrictBackgroundSim"/> が<b>1球フルシム</b>で解いておく（issue #1106）＝勝ち上がってきた
    /// 相手校の選手成績が全国の成績帳に積まれる。解いた結果はここ（地区予選の後始末）で受け取り、成績を1回だけ積む。</para>
    /// </summary>
    public static class DistrictEntry
    {
        private static readonly NationCoefficients NationCoeff = new NationCoefficients();
        private const int ManagerSchoolId = -1;

        /// <summary>秋季・春季地区予選が終わった直後に呼ぶ。<b>地区予選以外・自校非対話モードなら何もしない</b>。</summary>
        /// <param name="districtLastDay">終わった地区予選そのものの最終日（大会内経過日・<see cref="TournamentWrapUp.LastDay"/>）。
        /// 県大会の開幕日はその翌日にずらす（開幕日へ戻って見えない・issue #2362）。</param>
        /// <returns>自校が県大会に出場した（＝対話モードで入った）か。</returns>
        public static bool EnterAfterDistrictTournament(TournamentKind endedKind, int districtLastDay = 0)
        {
            if (endedKind != TournamentKind.AutumnDistrict && endedKind != TournamentKind.SpringDistrict) return false;
            if (GameSession.Current.Mode != GameMode.Normal) return false;
            // 春季地区予選（issue #1819）は春季県大会へ、秋季地区予選は秋季県大会へ。
            var spring = endedKind == TournamentKind.SpringDistrict;
            var prefKind = spring ? TournamentKind.Spring : TournamentKind.Autumn;

            // 自地区の残りブラケット（自校非関与の裏カード）が未消化なら待つ（KoshienEntry と同じ理由）。
            BracketFinishSim.EnsureCompleted();
            GameSession.Current.FlushPendingBracketFold();

            var myChampionId = GameSession.Current.LastDistrictChampionId;
            if (myChampionId == null) return false;   // 異常系。地区予選を飛ばす。

            var prefectureId = NationService.PrefectureId;
            var districtCount = spring
                ? DistrictPlanProvider.SpringDistrictsOf(prefectureId) : DistrictPlanProvider.AutumnDistrictsOf(prefectureId);
            var yearIndex = GameClock.YearIndex;
            // 自地区の進出校。旧セーブ（v21以前）は一覧が無く優勝校1校だけが残っているのでそれを使う。
            var myQualifierIds = GameSession.Current.LastDistrictQualifierIds is { Count: > 0 } ids
                ? ids : new[] { myChampionId.Value };
            var otherDistricts = ResolveOtherDistricts(prefectureId, districtCount, yearIndex, spring);
            var field = CollectDistrictQualifiers(districtCount, myQualifierIds, otherDistricts);
            if (spring) AddSpringExempt(field);
            else AddSummerChampionSeed(field, prefectureId);
            if (field.Count < 2)
            {
                UnityEngine.Debug.LogWarning(
                    $"[{(spring ? "春季" : "秋季")}地区予選] {PrefectureNames.JapaneseOf(prefectureId)}の県大会出場校が "
                    + $"{field.Count} 校＝開催できない（地区代表が揃っていない）。");
                return false;
            }

            var manager = ManagerSchool();
            var title = TournamentEntry.TournamentTitle(prefKind);
            var seed = TournamentEntry.TournamentSeed(prefKind, yearIndex);

            // 自校が地区予選で県大会進出圏外だった年は出場しない（issue #688）。TournamentRunner は自校が
            // 出場校に居ないと投げるので、観るだけで県大会を同期解決し、その順位を地区大会の判定へ渡す。
            if (field.All(s => s.Id != manager.Id))
            {
                var spectated = TournamentRunner.Spectated(
                    field, NationCoeff, new Xoshiro256Random(seed), TournamentEntry.Schedule, title,
                    thirdPlaceMatch: ThirdPlaceRule.AppliesTo(prefKind));
                spectated.DrainBracketResolution();
                var byId = field.ToDictionary(s => s.Id);
                var spectatedMatches = spectated.BuildBracketView().Matches;
                var placementIds = KnockoutPlacement.FromMatches(spectatedMatches, id => byId[id])
                    .Select(s => s.Id).ToList();
                if (spring)
                {
                    // 春季県大会の順位を控えて、春季地区大会の判定へ（自校は出ていない＝出場枠に入らない）。
                    GameSession.Current.SetSpectatedSpringPlacement(placementIds);
                    SpringRegionalEntry.EnterAfterPrefectureTournament(TournamentKind.Spring);
                    return false;
                }
                GameSession.Current.SetSpectatedAutumnPlacement(
                    placementIds, KnockoutPlacement.LossMargins(spectatedMatches), spectatedMatches);
                // 通常の県大会の直後に走る地区大会以降の連鎖を、ここから直接起動する。
                RegionalEntry.EnterAfterPrefectureTournament(TournamentKind.Autumn);
                return false;
            }

            // 今大会スコープをリセットしてから積む（地区予選の成績を県大会の「今大会」に残さない）。
            NationService.TournamentStats.StartTournament(prefKind, yearIndex);
            var runner = new TournamentRunner(field, manager, NationCoeff, new Xoshiro256Random(seed),
                TournamentEntry.Schedule, title, new PlayerMatchResolver(),
                TournamentEntry.BackgroundResolverFor(prefKind, yearIndex),
                onBackgroundMatch: TournamentEntry.FoldBackgroundMatch,
                thirdPlaceMatch: ThirdPlaceRule.AppliesTo(prefKind),
                drawSalt: TournamentEntry.PlayerDrawSalt);
            GameSession.Current.EnterTournament(prefKind, title, runner, field, startOffsetDays: districtLastDay + 1);
            GameSession.Current.Year = yearIndex;
            return true;
        }

        /// <summary>自校の地区の進出校＋他地区の進出校を、地区番号 0..districtCount-1 の並びで集める。</summary>
        private static List<School> CollectDistrictQualifiers(
            int districtCount, IReadOnlyList<int> myQualifierIds,
            IReadOnlyDictionary<int, OtherDistrictResult> otherDistricts)
        {
            var manager = ManagerSchool();
            var field = new List<School>();
            for (var d = 0; d < districtCount; d++)
            {
                if (d == (manager.DistrictId ?? 0))
                {
                    foreach (var id in myQualifierIds)
                    {
                        var mine = id == ManagerSchoolId ? manager : NationService.SchoolById(id);
                        if (mine != null) field.Add(mine);
                    }
                    continue;
                }

                if (otherDistricts.TryGetValue(d, out var other)) field.AddRange(other.Qualifiers);
            }
            return field;
        }

        /// <summary>
        /// 夏の代表校を県大会へ推薦する（<c>seed_exemption</c>・設計書05 §1.5・issue #2382）。自校の区画の代表
        /// （<see cref="GameSession.LastPrefChampionId"/>）に加え、夏に東西へ割れる東京ではもう片方の区画の代表も入る
        /// （夏の全国裏試合の結果から引く。ロード復帰でも同じシードで戻る）。地区予選の進出校に既に居れば足さない。
        /// 夏を優勝していない年（未確定）の自校の区画は何もしない。
        /// </summary>
        private static void AddSummerChampionSeed(List<School> field, int prefectureId)
        {
            var exemption = DistrictPlanProvider.SeedExemptionOf(prefectureId);
            if (!exemption) return;
            var results = (IReadOnlyList<PrefectureResult>)Array.Empty<PrefectureResult>();
            if (DistrictPlanProvider.SummerSeedCountOf(prefectureId) > 1)
            {
                TournamentEntry.EnsureSummerBackgroundResults(GameClock.YearIndex);
                results = NationBackgroundSim.PrefectureResults;
            }
            var ids = SummerSeedRecommendation.Ids(exemption, prefectureId, GameSession.Current.LastPrefChampionId, results);
            foreach (var id in ids)
            {
                if (field.Any(s => s.Id == id)) continue;
                var school = id == ManagerSchoolId ? ManagerSchool() : NationService.SchoolById(id);
                if (school != null) field.Add(school);
            }
        }

        /// <summary>
        /// 前年秋の上位校（春季地区予選の免除・issue #1819）を春季県大会の出場校に足す。地区予選の進出校に既に居れば足さない。
        /// </summary>
        private static void AddSpringExempt(List<School> field)
        {
            foreach (var id in GameSession.Current.SpringExemptIdsThisYear)
            {
                if (field.Any(s => s.Id == id)) continue;
                var school = id == ManagerSchoolId ? ManagerSchool() : NationService.SchoolById(id);
                if (school != null && school.PrefectureId == NationService.PrefectureId) field.Add(school);
            }
        }

        /// <summary>
        /// 自校が前年秋の上位で春季地区予選を免除された年（issue #1819）の、春季県大会の出場校。自校は地区予選を戦わないので、
        /// 全地区の予選を集計モデルで一度に解き（フルシムだと大きい県で1分近く止まる）、進出校＋免除校（自校を含む）を返す。
        /// 決定論（地区ごとに独立したシード）。
        /// </summary>
        public static List<School> SpringFieldWhenManagerExempt(int yearIndex)
        {
            var prefectureId = NationService.PrefectureId;
            var districtCount = DistrictPlanProvider.SpringDistrictsOf(prefectureId);
            var exempt = GameSession.Current.SpringExemptIdsThisYear.ToHashSet();
            var field = new List<School>();
            for (var d = 0; d < districtCount; d++)
            {
                var districtId = d;
                var entrants = NationService.PrefectureSchools
                    .Where(s => s.DistrictId == districtId && !exempt.Contains(s.Id)).ToList();
                if (entrants.Count == 0) continue;
                var advance = DistrictPlanProvider.SpringAdvanceForDistrict(prefectureId, districtId, exempt);
                var rng = new Xoshiro256Random(DistrictSeed(prefectureId, districtId, yearIndex, spring: true));
                field.AddRange(Knockout.Run(entrants, NationCoeff, rng).Top(advance));
            }
            AddSpringExempt(field);
            return field;
        }

        /// <summary>
        /// 地区の出場校をブロックへ分ける（ブロックリーグ戦の県・issue #772）。夏の県大会の順位でシード分散し、
        /// 抽選は大会シードから Fork した専用ストリーム（進行体の乱数列とは別）。自校の地区（対話）と
        /// 他地区（<see cref="ResolveOtherDistrict"/>）が同じ規則で組む唯一の入口。
        /// </summary>
        /// <param name="drawSalt">抽選の塩（issue #2251）。自校の地区だけ <see cref="TournamentEntry.PlayerDrawSalt"/> を渡す。
        /// 他地区（観るだけ）は 0＝塩を入れる前と同じ分け方。</param>
        public static IReadOnlyList<IReadOnlyList<School>> DrawBlocks(
            IReadOnlyList<School> entrants, int prefectureId, ulong seed, ulong drawSalt = 0UL)
            => BlockDraw.Split(entrants, DistrictPlanProvider.TeamsPerBlockOf(prefectureId), SummerSeedRank(),
                TournamentDraw.Salted(new Xoshiro256Random(seed).Fork(BlockDraw.DrawStreamId), drawSalt));

        /// <summary>夏の県大会の順位（0＝優勝）。控えが無い年（初年度・旧セーブ）は null＝全校抽選。</summary>
        private static Func<School, int?> SummerSeedRank()
        {
            var ids = GameSession.Current.LastSummerPlacementIds;
            if (ids == null || ids.Count == 0) return null;
            var rank = new Dictionary<int, int>();
            for (var i = 0; i < ids.Count; i++) if (!rank.ContainsKey(ids[i])) rank[ids[i]] = i;
            return s => rank.TryGetValue(s.Id, out var r) ? r : (int?)null;
        }

        /// <summary>他地区の消化を背景で始める（自校の地区予選に入るとき・その途中でロード復帰したとき）。
        /// <para><b>大会モードかどうかを見ない</b>。呼ばれるのはどれも自校が地区予選の大会モードに入った後
        /// （<see cref="TournamentEntry.Enter"/> は EnterTournament の後、ロード復帰は RestoreTournament の後）で、
        /// <see cref="EnterAfterDistrictTournament"/> と同じ「Normal でなければ戻る」を置くと一度も起動せず、
        /// 県大会へ入る瞬間に全地区を同期で解く（神奈川で237試合・エディタ実測で約37秒止まる）ことになっていた（PR #1117 のレビュー）。</para></summary>
        public static void StartOtherDistrictSim(bool spring = false)
        {
            var prefectureId = NationService.PrefectureId;
            var districtCount = spring
                ? DistrictPlanProvider.SpringDistrictsOf(prefectureId) : DistrictPlanProvider.AutumnDistrictsOf(prefectureId);
            if (districtCount <= 0) return;
            var yearIndex = GameClock.YearIndex;
            OtherDistrictBackgroundSim.Start(OtherDistrictKey(yearIndex, spring),
                BuildOtherDistrictJobs(prefectureId, districtCount, yearIndex, spring));
        }

        private static TournamentKind DistrictKind(bool spring)
            => spring ? TournamentKind.SpringDistrict : TournamentKind.AutumnDistrict;

        /// <summary>他地区の結果（背景で解いた分）を揃える。背景が走っていなければここで始め、同期で解く（異常系の保険）。</summary>
        private static IReadOnlyDictionary<int, OtherDistrictResult> ResolveOtherDistricts(
            int prefectureId, int districtCount, int yearIndex, bool spring)
        {
            if (!OtherDistrictBackgroundSim.IsFor(OtherDistrictKey(yearIndex, spring))) StartOtherDistrictSim(spring);
            var results = OtherDistrictBackgroundSim.WaitForResults(OtherDistrictKey(yearIndex, spring));

            // 解けなかった地区（背景の失敗）は同期で解き直す。決定論なので同じ結果になる。
            var jobs = BuildOtherDistrictJobs(prefectureId, districtCount, yearIndex, spring);
            if (jobs.Any(j => !results.ContainsKey(j.Key)))
            {
                var filled = new Dictionary<int, OtherDistrictResult>(results);
                foreach (var j in jobs) if (!filled.ContainsKey(j.Key)) filled[j.Key] = j.Value();
                results = filled;
            }

            OtherDistrictBackgroundSim.FoldInto(NationService.TournamentStats, results);
            return results;
        }

        /// <summary>今年の他地区の背景フルシムがもう始まっているか（開発用の通し確認 DistrictFlowCheck が見る）。</summary>
        public static bool OtherDistrictSimStartedThisYear
            => OtherDistrictBackgroundSim.IsFor(OtherDistrictKey(GameClock.YearIndex, false));

        // 春（issue #1819）は秋と別の鍵・別のシード（同じ年度の秋と春で同じ地区の予選が同じ結果にならないように）。
        internal static ulong OtherDistrictKey(int yearIndex, bool spring)
            => GameSeed.Master ^ (9500UL + (ulong)yearIndex + (spring ? 0x5F00_0000UL : 0UL));

        private static ulong DistrictSeed(int prefectureId, int districtId, int yearIndex, bool spring)
            => GameSeed.Master ^ (9600UL + (ulong)yearIndex * 10 + (ulong)districtId * 1000 + (ulong)prefectureId
                + (spring ? 0x5F00_0000UL : 0UL));

        /// <summary>
        /// 自校が居ない各地区を解く処理を組む（地区番号→処理）。出場校・ブロック分けはここ（メインスレッド）で決める
        /// ＝夏の順位など <see cref="GameSession"/> の状態を背景スレッドから読まない。シードは地区ごとに独立。
        /// 全国のロスターもここで控える＝走っている間にロードで差し替わっても、別のセーブのロスターを読まない・触らない（issue #2497）。
        /// </summary>
        internal static IReadOnlyList<KeyValuePair<int, Func<OtherDistrictResult>>> BuildOtherDistrictJobs(
            int prefectureId, int districtCount, int yearIndex, bool spring)
        {
            var jobs = new List<KeyValuePair<int, Func<OtherDistrictResult>>>();
            var myDistrict = ManagerSchool().DistrictId ?? 0;
            var rosters = NationService.Rosters;
            // 春は前年秋の上位校（予選免除）を地区予選に出さない（issue #1819）。
            var exempt = spring ? GameSession.Current.SpringExemptIdsThisYear.ToHashSet() : new HashSet<int>();
            var blockLeague = DistrictPlanProvider.IsBlockLeagueOf(prefectureId);
            for (var d = 0; d < districtCount; d++)
            {
                if (d == myDistrict) continue;
                var districtId = d;
                var entrants = NationService.PrefectureSchools
                    .Where(s => s.DistrictId == districtId && !exempt.Contains(s.Id)).ToList();
                var seed = DistrictSeed(prefectureId, districtId, yearIndex, spring);
                var title = spring ? "春季地区予選代表決定" : "秋季地区予選代表決定";

                // ブロックリーグ戦の県（神奈川・issue #772）: 自校の地区と同じ規則（夏の順位でシード分散・
                // 各ブロック上位 N 校）で解く。
                if (blockLeague)
                {
                    if (entrants.Count < 2)
                    {
                        jobs.Add(Job(districtId, () => new OtherDistrictResult(entrants, Array.Empty<OtherDistrictGame>())));
                        continue;
                    }
                    var blocks = DrawBlocks(entrants, prefectureId, seed);
                    var advancePerBlock = DistrictPlanProvider.AdvancePerBlockOf(prefectureId);
                    jobs.Add(Job(districtId, () => OtherDistrictSim.RunBlockLeague(blocks, advancePerBlock, NationCoeff,
                        new Xoshiro256Random(seed), TournamentEntry.Schedule, title, NewResolver(rosters, yearIndex, spring))));
                    continue;
                }

                // 地区ごとの進出校数（合計で書いた県は学校数で按分・issue #1819）。
                var advance = spring
                    ? DistrictPlanProvider.SpringAdvanceForDistrict(prefectureId, districtId, exempt)
                    : DistrictPlanProvider.AdvanceForDistrict(prefectureId, districtId);
                if (entrants.Count == 0)
                {
                    jobs.Add(Job(districtId, () => new OtherDistrictResult(entrants, Array.Empty<OtherDistrictGame>())));
                    continue;
                }
                jobs.Add(Job(districtId, () => OtherDistrictSim.RunKnockout(entrants, advance, NationCoeff,
                    new Xoshiro256Random(seed), TournamentEntry.Schedule, title, NewResolver(rosters, yearIndex, spring),
                    DistrictKind(spring))));
            }
            return jobs;
        }

        private static KeyValuePair<int, Func<OtherDistrictResult>> Job(int districtId, Func<OtherDistrictResult> run)
            => new KeyValuePair<int, Func<OtherDistrictResult>>(districtId, run);

        /// <summary>
        /// 他地区の裏試合の解決器。自校の地区予選（<see cref="TournamentEntry.Enter"/>）と同じ作り
        /// （県の汎用ティア球場・決勝球場なし）。成績は自前で畳まない＝<see cref="OtherDistrictSim"/> が試合結果を返し、
        /// <see cref="OtherDistrictBackgroundSim.FoldInto"/> が1回だけ積む。
        /// <para>ブラウザ版は null＝集計モデルで決める（<see cref="BackgroundWork.RunsFullBackgroundGames"/>。1球ずつ解くと
        /// 1地区2〜19秒・合計50秒以上固まる・issue #2426）。その地区予選の成績は積まれない。</para>
        /// </summary>
        internal static IBackgroundMatchResolver? NewResolver(NationRosters rosters, int yearIndex, bool spring)
            => !BackgroundWork.RunsFullBackgroundGames ? null : new BackgroundMatchResolver(rosters,
                new GameContext { Weather = WeatherModel.ForTournament(TournamentEntry.Schedule, DistrictKind(spring)) },
                yearIndex, stats: null, modernRules: null,
                calendarYear: SeasonClock.SeasonBaseYear + (yearIndex - 1), brains: new EnemyAiBrainFactory(),
                afterMatch: OtherDistrictBackgroundSim.PauseGate,
                useRegionalStadiumTier: true, summerStadiums: false, prefectureFinalStadiums: false);

        private static School ManagerSchool() => RegionalEntry.ManagerSchool();
    }
}
