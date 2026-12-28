using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>秋の県大会の道のりを打ち直す1校ぶんの仕事（issue #1850）。<see cref="Entrants"/> はその県大会の出場校数（試合日を引く母数）。</summary>
public sealed record AutumnReplayJob(int SchoolId, IReadOnlyList<ChampionMatchup> Path, int Entrants);

/// <summary>センバツ選出校の地区大会の道のりを打ち直す1校ぶんの仕事（issue #1865）。<see cref="TotalRounds"/> は試合日を引く母数。</summary>
public sealed record RegionalReplayJob(int SchoolId, IReadOnlyList<ChampionMatchup> Path, int TotalRounds);

/// <summary>
/// センバツ選出校の地区大会成績の仕込み（issue #1865）。<see cref="CopyFromAutumn"/>＝「この秋の道のり」帳簿から写すだけの校
/// （東京・北海道で県大会の道のりを既に打ち直し済み）、<see cref="Replays"/>＝1球シムで打ち直す校。
/// </summary>
public sealed record RegionalQualifierPlan(IReadOnlyList<int> CopyFromAutumn, IReadOnlyList<RegionalReplayJob> Replays);

/// <summary>
/// 甲子園代表校の「県予選成績」を後から作り直す（設計書05 §1.4b）。
///
/// <para><b>なぜ要るか</b>: 他県の地方大会は集計モデル（<see cref="SummerResolution.ChampionsOnly"/>）で
/// 優勝校だけを決めており、選手個人の成績を1つも積んでいない（全県を1球フルシムすると
/// 試合開始前ロードが背景約5分に戻る＝#208 で削った負荷）。そのままだと甲子園の大会展望で
/// 「選手一人一人の県予選成績」が48校ぶん全部「—」になる。</para>
///
/// <para><b>やること</b>: 代表校が<b>実際に勝ち上がった対戦相手の並び</b>
/// （<see cref="PrefectureResult.Path"/>）だけを1球シムで打ち直し、<b>代表校の側だけ</b>を
/// 県予選スコープへ積む。全カード（約4,000試合）ではなく代表の道のり（49校×約6試合＝約300試合）で済む。</para>
///
/// <para><b>正直さの割り切り</b>: 打ち直した試合は集計モデルが決めた勝敗と食い違うことがある
/// （代表校が負ける結果もあり得る）。他県のブラケットは1画面も表示していないので見た目の矛盾は出ないが、
/// <b>この帳簿から勝敗（勝利数・敗戦投手）を表示してはいけない</b>。展望が出すのは打者＝打率/本塁打/打点、
/// 投手＝防御率/投球回/奪三振 で、どちらも勝敗を含まない。</para>
///
/// <para><b>決定論</b>: 引く乱数は <see cref="StreamId"/> から Fork した専用ストリームだけで、
/// 渡された <c>rng</c> の状態を進めない（Fork は純導出）。よって本編の乱数列・統計帯は1ビットも動かない
/// （不変条件#2）。どの順・何本並列で走らせても結果は同じ。</para>
/// </summary>
public static class QualifierStatsSim
{
    /// <summary>専用ストリームの識別子（'KSQP'＝KoShien Qualifier Pass）。本編と衝突しない値。</summary>
    public const ulong StreamId = TournamentForkKeys.KoshienQualifier;

    /// <summary>
    /// 代表校1校ぶんの勝ち上がりを打ち直し、その校の県予選成績を <paramref name="stats"/> へ積む。
    /// 既に成績がある校（自県＝実測がある）を渡さないのは呼び出し側の責任。
    /// <see cref="ReplayPath"/> へ委譲する薄いラッパー（既存呼び出し口の互換用）。
    /// </summary>
    public static void ReplayChampionPath(
        PrefectureResult result,
        Func<int, School?> schoolById,
        IBackgroundMatchResolver resolver,
        NationTournamentStats stats,
        TournamentSchedule schedule,
        int totalRounds,
        int yearIndex,
        IRandomSource rng,
        Action? afterMatch = null)
    {
        if (!result.HasChampion || result.Path.Count == 0) return;
        ReplayPath(
            result.ChampionId, result.Path, schoolById, resolver, stats.FoldPrefQualifier,
            schedule, totalRounds, yearIndex, rng, afterMatch);
    }

    /// <summary>
    /// 指定校1校ぶんの勝ち上がり（<paramref name="path"/>）を打ち直し、<paramref name="foldInto"/> へ積む。
    /// <see cref="ReplayChampionPath"/> の一般化＝優勝校（<see cref="PrefectureResult"/>）に限らず、
    /// 敗退した校の道のり（<see cref="KnockoutPlacement.PathOf"/>）も同じ手順で打ち直せる
    /// （センバツの「選手一人一人の地区大会成績」再シムが使う）。
    /// </summary>
    /// <param name="schoolId">打ち直す校のID。</param>
    /// <param name="path">その校が実際に戦った相手の並び（初戦から最後の試合へ）。</param>
    /// <param name="schoolById">校ID→School。見つからない相手はその1試合だけ飛ばす。</param>
    /// <param name="resolver">1球シムの解決器（<b>成績を自前で畳まない</b>設定で渡すこと）。</param>
    /// <param name="foldInto">1試合ぶんの積み先（<c>NationTournamentStats.FoldPrefQualifier</c> 等）。
    /// (schoolId, 試合結果, schoolIsAway) を渡す。</param>
    /// <param name="schedule">試合日の算出（エース温存・球数台帳の入力）。</param>
    /// <param name="totalRounds">その区画の総ラウンド数（試合日を引く母数）。</param>
    /// <param name="yearIndex">年度（先攻/後攻の決定論シードに入る）。</param>
    /// <param name="rng">基準乱数。<b>状態は進まない</b>（Fork のみ）。</param>
    /// <param name="afterMatch">1試合解決するたびに呼ぶ任意フック（スロットル用。結果・乱数に触れない）。</param>
    public static void ReplayPath(
        int schoolId,
        IReadOnlyList<ChampionMatchup> path,
        Func<int, School?> schoolById,
        IBackgroundMatchResolver resolver,
        Action<int, GameResult, bool> foldInto,
        TournamentSchedule schedule,
        int totalRounds,
        int yearIndex,
        IRandomSource rng,
        Action? afterMatch = null)
    {
        if (path.Count == 0) return;
        var self = schoolById(schoolId);
        if (self is null) return;

        // 球数台帳は打ち直しぶんだけを新しく持つ（本大会の台帳とは別＝実戦の投手起用に影響させない）。
        // 解決器は台帳を読むだけで書かないので、1試合ごとにここで積む（積まないと代表校のエースが毎試合ゼロ消耗になる）。
        var ledger = new TournamentPitchLedger();
        var aceRestSalt = TournamentMatchContext.AceRestSaltOf(rng);

        foreach (var step in path)
        {
            var opponent = schoolById(step.OpponentId);
            if (opponent is null) continue;

            // 先攻/後攻は本大会（PlayerMatchResolver.ManagerIsAway）と同じ HomeAwayAssignment の規則（校ID対・年度・週）で
            // 決める（同じ組み合わせなら常に同じ側）。ただし週の引数には残りラウンドを渡す（本大会は GameClock.Week）
            // ＝本大会と同じ側になるとは限らない。打ち直しは試合の再現ではなく成績の材料。
            var selfIsAway = HomeAwayAssignment.ManagerIsAway(
                self.Id, opponent.Id, yearIndex, step.RoundsRemaining);
            var away = selfIsAway ? self : opponent;
            var home = selfIsAway ? opponent : self;

            var roundIndex = Math.Max(0, totalRounds - step.RoundsRemaining);
            var cards = Math.Max(1, 1 << Math.Max(0, totalRounds - roundIndex - 1));
            var matchDay = schedule.MatchDay(totalRounds, roundIndex, 0, cards);

            // 試合ごとに独立した Fork（校ID＋ラウンド）＝走らせる順に依存しない。
            var matchRng = rng.Fork(StreamId
                ^ (ulong)(long)self.Id
                ^ ((ulong)(long)opponent.Id << 20)
                ^ ((ulong)(long)step.RoundsRemaining << 44));

            var game = resolver.Resolve(away, home, matchRng,
                // 打ち直すのは県大会・地区大会の道のりだけ＝コールドの有無は本大会と同じ判定（決勝だけ無し・issue #3433）
                new TournamentMatchContext(step.RoundsRemaining, matchDay, ledger, AceRestSalt: aceRestSalt,
                    MercyRule: TournamentMercyRule.AppliesTo(step.RoundsRemaining)));
            ledger.RecordGame(game, away.Id, home.Id, matchDay);

            // 本人の側だけを積む（相手校は「その1試合だけ出てくる」ので成績としては半端になる）。
            foldInto(self.Id, game, selfIsAway);
            afterMatch?.Invoke();
        }
    }

    /// <summary>専用ストリームの識別子（'AUQP'＝AUtumn Qualifier Pass）。秋の県大会の道のりの打ち直し（issue #1850）。</summary>
    public const ulong AutumnStreamId = TournamentForkKeys.AutumnQualifier;

    /// <summary>
    /// 秋の地区大会・神宮大会に出る他県校のうち、県大会の道のりをまだ打ち直していない校の仕事を作る（issue #1850）。
    /// 除くのは: 自校・自県の校（自県の県大会は1球シムで解いていて通算がある）・打ち直し済みの校
    /// （<see cref="NationTournamentStats.AutumnQualifierForSchool"/> が空でない）・道のりが空の校
    /// （県大会の結果が無い・不戦で優勝など）。並びは校ID順＝背景の並列消化が順不同でも同じ列になる。
    /// </summary>
    public static IReadOnlyList<AutumnReplayJob> PendingAutumnJobs(
        IEnumerable<int> fieldIds, IEnumerable<AutumnPrefectureResult> results, Func<int, School?> schoolById,
        NationTournamentStats stats, int managerPrefectureId, int managerSchoolId = -1)
    {
        var byPref = new Dictionary<int, AutumnPrefectureResult>();
        foreach (var r in results) byPref[r.PrefectureId] = r;

        var seen = new HashSet<int>();
        var jobs = new List<AutumnReplayJob>();
        foreach (var id in fieldIds)
        {
            if (id == managerSchoolId || !seen.Add(id)) continue;
            var school = schoolById(id);
            if (school is null || school.PrefectureId == managerPrefectureId) continue;
            var done = stats.AutumnQualifierForSchool(id);
            if (done is not null && done.Players.Count > 0) continue;
            if (!byPref.TryGetValue(school.PrefectureId, out var result)) continue;
            var path = KnockoutPlacement.PathOf(result.Matches, id);
            if (path.Count == 0) continue;
            jobs.Add(new AutumnReplayJob(id, path, result.EntrantCount));
        }
        jobs.Sort((a, b) => a.SchoolId.CompareTo(b.SchoolId));
        return jobs;
    }

    /// <summary>
    /// センバツ選出校のうち、地区大会成績がまだ無い校の仕込みを作る（issue #1865）。道のりの出どころは校の地区ごとに3通り:
    /// <list type="bullet">
    /// <item>他地区（複数県開催）＝<see cref="RegionalResult.BracketMatches"/>。</item>
    /// <item>他地区（東京・北海道＝県大会が地区大会を兼ねる）＝その県の秋季県大会の全カード
    /// （<see cref="AutumnPrefectureResult.Matches"/>）。「この秋の道のり」帳簿が既にあれば打ち直さず写す。</item>
    /// <item>自地区＝<paramref name="myRegionMatches"/>（自校が出ず同期で解いた大会の全カード）。null なら
    /// 自校が対話で戦った大会＝成績は今大会スコープの写しで既に入っている（打ち直さない）。</item>
    /// <item>どの地区大会の出場校でもない校（21世紀枠・issue #1937）＝その校の県の秋季県大会の全カード。
    /// 自県の校を打ち直すには <paramref name="prefectureResults"/> に自県の結果（自校が出ず同期で解いた全カード）も足して渡す。</item>
    /// </list>
    /// 除くのは: 自校・地区大会帳簿が空でない校（写し済み・打ち直し済み）・道のりが空の校。並びは校ID順＝並列消化が順不同でも同じ列。
    /// </summary>
    /// <param name="myRegionPlacement">自地区の順位付き出場校ID（自地区の校を見分ける）。</param>
    /// <param name="myRegionViaAutumn">自地区が東京・北海道（県大会が地区大会）か。true なら自地区の校も「秋の道のり」帳簿を経由して写す。</param>
    public static RegionalQualifierPlan PlanRegionalQualifier(
        IEnumerable<int> fieldIds, IEnumerable<RegionalResult> otherRegions,
        IReadOnlyCollection<int> myRegionPlacement, IReadOnlyList<BracketMatch>? myRegionMatches, bool myRegionViaAutumn,
        IEnumerable<AutumnPrefectureResult> prefectureResults, Func<int, School?> schoolById,
        NationTournamentStats stats, int managerSchoolId = -1)
    {
        var byPref = new Dictionary<int, AutumnPrefectureResult>();
        foreach (var r in prefectureResults) byPref[r.PrefectureId] = r;

        // 校ID→その校の道のりの出どころ。
        var recordsOf = new Dictionary<int, IReadOnlyList<TournamentMatchRecord>>();
        var bracketOf = new Dictionary<int, IReadOnlyList<BracketMatch>>();
        var viaAutumn = new HashSet<int>();
        foreach (var r in otherRegions)
        {
            foreach (var id in r.PlacementIds)
            {
                if (r.BracketMatches.Count > 0) { recordsOf.TryAdd(id, r.BracketMatches); continue; }
                var school = schoolById(id);
                if (school is null || !byPref.TryGetValue(school.PrefectureId, out var pref) || pref.Matches.Count == 0) continue;
                if (bracketOf.TryAdd(id, pref.Matches)) viaAutumn.Add(id);
            }
        }
        if (myRegionMatches is { Count: > 0 })
            foreach (var id in myRegionPlacement)
                if (bracketOf.TryAdd(id, myRegionMatches) && myRegionViaAutumn) viaAutumn.Add(id);

        var seen = new HashSet<int>();
        var copies = new List<int>();
        var jobs = new List<RegionalReplayJob>();
        foreach (var id in fieldIds)
        {
            if (id == managerSchoolId || !seen.Add(id)) continue;
            var existing = stats.RegionalQualifierForSchool(id);
            if (existing is not null && existing.Players.Count > 0) continue;

            if (viaAutumn.Contains(id) || (!recordsOf.ContainsKey(id) && !bracketOf.ContainsKey(id)))
            {
                var done = stats.AutumnQualifierForSchool(id);
                if (done is not null && done.Players.Count > 0) { copies.Add(id); continue; }
            }

            IReadOnlyList<ChampionMatchup> path;
            int rounds;
            if (recordsOf.TryGetValue(id, out var records))
            {
                path = KnockoutPlacement.PathOf(records, id);
                rounds = records.Max(m => m.RoundsRemaining);
            }
            else if (bracketOf.TryGetValue(id, out var bracket))
            {
                path = KnockoutPlacement.PathOf(bracket, id);
                rounds = bracket.Where(m => !m.IsThirdPlace).Max(m => m.RoundsRemaining);
            }
            else if (byPref.TryGetValue(schoolById(id)?.PrefectureId ?? -1, out var ownPref) && ownPref.Matches.Count > 0)
            {
                // 地区大会に出ていない校（21世紀枠・issue #1937）＝秋の県大会の道のりを打ち直して地区大会の帳簿に積む。
                path = KnockoutPlacement.PathOf(ownPref.Matches, id);
                rounds = ownPref.Matches.Where(m => !m.IsThirdPlace).Max(m => m.RoundsRemaining);
            }
            else continue;
            if (path.Count == 0) continue;
            jobs.Add(new RegionalReplayJob(id, path, Math.Max(1, rounds)));
        }
        copies.Sort();
        jobs.Sort((a, b) => a.SchoolId.CompareTo(b.SchoolId));
        return new RegionalQualifierPlan(copies, jobs);
    }

    /// <summary>
    /// 区画の出場校数から総ラウンド数（ブラケットの段数）を数える。試合日を引く母数。
    /// </summary>
    public static int RoundsFor(int entrants)
    {
        var rounds = 0;
        var size = 1;
        while (size < Math.Max(1, entrants)) { size <<= 1; rounds++; }
        return Math.Max(1, rounds);
    }

    /// <summary>
    /// 打ち直す代表校の一覧を作る（既に県予選成績を持つ校＝自県ぶんは除く）。
    /// 並びは区画Id順に整える＝背景の並列消化が順不同でも同じ列になる。
    /// </summary>
    public static IReadOnlyList<PrefectureResult> PendingRepresentatives(
        IEnumerable<PrefectureResult> results, NationTournamentStats stats)
    {
        var pending = new List<PrefectureResult>();
        foreach (var r in results)
        {
            if (!r.HasChampion || r.Path.Count == 0) continue;
            var book = stats.PrefQualifierForSchool(r.ChampionId);
            if (book is not null && book.Players.Count > 0) continue;   // 既に実測がある（自県）
            pending.Add(r);
        }
        pending.Sort((a, b) =>
        {
            var c = a.PrefectureId.CompareTo(b.PrefectureId);
            return c != 0 ? c : string.CompareOrdinal(a.PrefectureName, b.PrefectureName);
        });
        return pending;
    }
}
