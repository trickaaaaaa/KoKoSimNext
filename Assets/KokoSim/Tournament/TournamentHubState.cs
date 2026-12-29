using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Practice;
using KokoSim.Engine.Season;
using KokoSim.Unity.Practice;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Tournament
{
    /// <summary>県大会での成績1つ（「ベスト8」）。<see cref="Cup"/> は 1＝金・2＝銀・3＝銅・0＝無し。</summary>
    public readonly struct HubPlacing
    {
        public readonly string Label;
        public readonly int Cup;
        public HubPlacing(string label, int cup) { Label = label; Cup = cup; }
    }

    public enum YearCardState { Past, Next, Future }

    /// <summary>「大会の一年」の1枚。</summary>
    public sealed class YearCard
    {
        public TournamentKind Kind;
        public YearCardState State;
        public string Date = "";
        public string Name = "";
        /// <summary>絵の名前（<c>tn-ic--○○</c>）。</summary>
        public string Picture = "";
        /// <summary>終わった大会は成績、これからの大会は目指すところ。</summary>
        public string Text = "";
        public int Cup;
        public string Sub = "";
        /// <summary>出ていない大会（絵を影にする）。</summary>
        public bool Absent;
        /// <summary>押すと前回の結果を出せる。</summary>
        public bool HasResult;
        public bool Selected;
    }

    /// <summary>前の大会のベスト8の1校。</summary>
    public sealed class PastSchool
    {
        public int SchoolId;
        public string Name = "";
        public string Tier = "";
        public HubPlacing Placing;
    }

    /// <summary>県内の強い学校の1行。順位の数字は出さない（2026-12-30 オーナー決定）。</summary>
    public sealed class StrongSchool
    {
        public int SchoolId;
        public string Name = "";
        public string Tier = "";
        /// <summary><see cref="YearView.Seasons"/> と同じ並び。</summary>
        public IReadOnlyList<HubPlacing> Placings = Array.Empty<HubPlacing>();
        public int KoshienCount;
    }

    /// <summary>大会の無い時期の画面。</summary>
    public sealed class YearView
    {
        public string NextPicture = "";
        public string NextName = "";
        public string NextDate = "";
        public int WeeksLeft;
        public string NextGoal = "";
        public IReadOnlyList<YearCard> Cards = Array.Empty<YearCard>();
        public string PastTitle = "";
        public IReadOnlyList<PastSchool> Past = Array.Empty<PastSchool>();
        public IReadOnlyList<string> Seasons = Array.Empty<string>();
        public IReadOnlyList<StrongSchool> Strong = Array.Empty<StrongSchool>();
    }

    /// <summary>次の相手。</summary>
    public sealed class NextMatchView
    {
        public string When = "";
        public int SchoolId;
        public string Name = "";
        public string PrefectureName = "";
        public string Tier = "";
        public TeamStrength Strength;
        public IReadOnlyList<PracticeKeyPlayer> KeyPlayers = Array.Empty<PracticeKeyPlayer>();
    }

    public sealed class FavoriteRow
    {
        public int SchoolId;
        public string MarkClass = "";
        public string Name = "";
        public string PrefectureName = "";
        public string Tier = "";
        /// <summary>もう負けた学校は「3回戦敗退」「ベスト8」、優勝したら「優勝」。</summary>
        public string Result = "";
    }

    /// <summary>大会中の画面（帯と左の欄）。右のトーナメント表は <see cref="NewspaperBracketElement"/> が描く。</summary>
    public sealed class LiveView
    {
        public string Picture = "";
        public string Title = "";
        public int FieldCount;
        /// <summary>自校が勝ち抜いた・敗れた後だけ出す言葉。進行中は空。</summary>
        public string Status = "";
        public string Champion = "";
        public bool IsLeague;
        /// <summary>勢いの段階（-1＝出さない。自校が出ていない大会）。</summary>
        public int Momentum = -1;
        /// <summary>次の相手。無ければ <see cref="Recent"/> を出す。</summary>
        public NextMatchView Next;
        public IReadOnlyList<BracketMatch> Recent = Array.Empty<BracketMatch>();
        public string FavoritesTitle = "";
        public IReadOnlyList<FavoriteRow> Favorites = Array.Empty<FavoriteRow>();
    }

    /// <summary>1校の詳細。</summary>
    public sealed class SchoolPage
    {
        public int SchoolId;
        public bool IsOwn;
        public string Tier = "";
        public bool IsCentury;
        /// <summary>「第1シード」など。大会の無い時期は空。</summary>
        public string Tag = "";
        public string Name = "";
        public string Blurb = "";
        public TeamStrength Strength;
        public IReadOnlyList<PracticeKeyPlayer> KeyPlayers = Array.Empty<PracticeKeyPlayer>();
        public IReadOnlyList<(string Season, HubPlacing Placing)> Placings = Array.Empty<(string, HubPlacing)>();
        public string Koshien = "";
        public string Meetings = "";
        public string StatsCaption = "";
        public IReadOnlyList<TournamentPreviewState.MemberRow> Members = Array.Empty<TournamentPreviewState.MemberRow>();
    }

    /// <summary>
    /// 大会・全国の画面の状態（設計書06 §3.5・2026-12-30 オーナー決定「大会の一年」）。
    /// 選んでいる大会だけを持ち、中身は既にある台帳から毎回引く。表示専用＝乱数を引かず、全国の状態にも触れない。
    /// </summary>
    public sealed class TournamentHubState
    {
        public const string None = "―";
        /// <summary>並べる強い学校の数。</summary>
        public const int StrongCount = 9;
        /// <summary>前の大会で並べる学校の数（ベスト8まで）。</summary>
        public const int PastCount = 8;
        private const int RecentCount = 9;

        private TournamentKind? _selected;

        /// <summary>前回の結果を見る大会を選ぶ（春・夏・秋の県大会）。</summary>
        public void Select(TournamentKind kind) => _selected = kind;

        // ── 大会の無い時期 ────────────────────────────────────

        public YearView BuildYear()
        {
            var (next, weeksLeft) = GameClock.NextTournament;
            var pref = NationService.PrefectureId;
            var spring = RegionalFormatProvider.SpringFormatFor(pref);
            var autumn = RegionalFormatProvider.ForRegion(PrefectureNames.RegionOf(pref));
            var (steps, at) = TournamentYear.Around(GameClock.YearIndex, GameClock.Week, GameClock.Calendar, next,
                HasRegional(spring), HasRegional(autumn));

            var results = PastResults();
            var shown = _selected is { } s && results.ContainsKey(s) ? s : DefaultResult(steps, at, results);
            var cards = steps.Select((step, i) => Card(step, i.CompareTo(at), weeksLeft, results, shown)).ToList();
            var v = new YearView
            {
                NextPicture = cards[at].Picture, NextName = cards[at].Name, NextDate = cards[at].Date,
                WeeksLeft = weeksLeft, NextGoal = cards[at].Text, Cards = cards,
            };
            if (steps[at].Kind == TournamentKind.SenbatsuKoshien && !GameClock.SenbatsuOpeningPending)
                // 選考の前に数えているのは開幕でなく発表（当落を表示から読ませない・issue #2502）
                (v.NextName, v.NextDate, v.NextGoal) = (DisplayNames.Current.Senbatsu + "選考発表", "", "");

            if (shown is { } kind)
            {
                var (ids, year) = results[kind];
                v.PastTitle = CalendarYear(kind, year) + "年 " + NameOf(kind, null);
                v.Past = ids.Take(PastCount).Select((id, i) => Past(id, i)).Where(p => p != null).ToList();
            }
            var seasons = new[] { TournamentKind.Summer, TournamentKind.Autumn, TournamentKind.Spring }.Where(results.ContainsKey).ToList();
            v.Seasons = seasons.Select(TournamentKindNames.Of).ToList();
            v.Strong = StrongSchools(seasons.Select(k => results[k].Ids).ToList());
            return v;
        }

        private static bool HasRegional(RegionalFormat f) => f != null && !f.SinglePrefecture;

        private static int CalendarYear(TournamentKind kind, int yearIndex) => SeasonClock.TournamentCalendarYear(kind, yearIndex);

        /// <summary>
        /// 前回の結果を持っている県大会（順位の並びと年度）。直近1年ぶんだけ＝何年も前の結果を「前の大会」として出さない。
        /// </summary>
        private static Dictionary<TournamentKind, (IReadOnlyList<int> Ids, int Year)> PastResults()
        {
            var g = GameSession.Current;
            var now = GameClock.YearIndex;
            var found = new Dictionary<TournamentKind, (IReadOnlyList<int>, int)>();
            void Add(TournamentKind kind, IReadOnlyList<int> ids, int year)
            {
                if (ids != null && ids.Count > 0 && year >= 1 && year >= now - 1) found[kind] = (ids, year);
            }
            // 春は順位に年度が付いている（自校が辞退した年は、その年の夏の抽選で使った順位）
            Add(TournamentKind.Spring, g.SpringSeedRanks?.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToList(), g.SpringSeedRanksYear);
            // 夏は毎年必ず出場する＝歴代大会の台帳に今年度の行があれば、順位も今年度のもの
            Add(TournamentKind.Summer, g.LastSummerPlacementIds, Played(TournamentKind.Summer, now) ? now : now - 1);
            // 秋は地区予選で敗れると台帳に行が残らない。そのときも、県大会は予選の直後に解かれて順位が入る
            Add(TournamentKind.Autumn, g.LastAutumnPlacementIds,
                Played(TournamentKind.Autumn, now) || LostInDistrict(TournamentKind.Autumn, now) ? now : now - 1);
            return found;
        }

        private static TournamentHistoryEntry Entry(TournamentKind kind, int year)
            => GameSession.Current.History.Entries.LastOrDefault(e => e.Kind == kind && e.Year == year);

        private static bool Played(TournamentKind kind, int year) => Entry(kind, year) != null;

        /// <summary>その年度は地区予選で敗れて、県大会へ進めなかったか。</summary>
        private static bool LostInDistrict(TournamentKind kind, int year)
        {
            var district = kind == TournamentKind.Spring ? TournamentKind.SpringDistrict : TournamentKind.AutumnDistrict;
            var matches = GameSession.Current.MatchHistory.Records.Where(r => r.Year == year).ToList();
            return !Played(kind, year) && matches.Any(r => r.Kind == district) && matches.All(r => r.Kind != kind);
        }

        /// <summary>初めに出す結果: 次の大会の前回。無ければ、いちばん最近終わった大会。</summary>
        private static TournamentKind? DefaultResult(
            IReadOnlyList<TournamentYearStep> steps, int at, Dictionary<TournamentKind, (IReadOnlyList<int> Ids, int Year)> results)
        {
            if (results.Count == 0) return null;
            if (results.ContainsKey(steps[at].Kind)) return steps[at].Kind;
            int Order(TournamentKind k) => results[k].Year * 10 + (k == TournamentKind.Spring ? 0 : k == TournamentKind.Summer ? 1 : 2);
            return results.Keys.OrderByDescending(Order).First();
        }

        private static YearCard Card(TournamentYearStep step, int side, int weeksLeft,
            Dictionary<TournamentKind, (IReadOnlyList<int> Ids, int Year)> results, TournamentKind? shown)
        {
            var (month, day) = TournamentDate.OpeningOf(TournamentEntry.Schedule, step.Kind);
            var card = new YearCard
            {
                Kind = step.Kind, State = side < 0 ? YearCardState.Past : side == 0 ? YearCardState.Next : YearCardState.Future,
                Date = month + "月" + day + "日", Name = NameOf(step.Kind, RegionOf(step.Kind)), Picture = PictureOf(step.Kind),
                HasResult = results.ContainsKey(step.Kind), Selected = shown == step.Kind,
            };
            if (card.State == YearCardState.Past) FillPast(card, step, results);
            else
            {
                card.Text = GoalOf(step.Kind, step.YearIndex);
                card.Sub = card.State == YearCardState.Next ? (weeksLeft > 0 ? "あと" + weeksLeft + "週" : "今週") : LastYear(step);
            }
            return card;
        }

        private static void FillPast(YearCard card, TournamentYearStep step, Dictionary<TournamentKind, (IReadOnlyList<int> Ids, int Year)> results)
        {
            if (Entry(step.Kind, step.YearIndex) is { } e)
            {
                card.Text = TournamentDepth.LabelFor(e);
                card.Cup = CupOf(TournamentDepth.Of(e));
                if (!e.ManagerIsChampion && !string.IsNullOrEmpty(e.ChampionName)) card.Sub = "優勝 " + Short(NationService.DisplayName(e.ChampionId, e.ChampionName));
                return;
            }
            card.Absent = true;
            card.Text = step.Kind is TournamentKind.Spring or TournamentKind.Autumn && LostInDistrict(step.Kind, step.YearIndex) ? "地区予選敗退"
                : step.Kind == TournamentKind.Spring && step.YearIndex > 1 && GameSession.Current.SpringDeclinedThisYear ? "辞退"   // 新設校の1年目は、選んだのでなく出られない
                : "出場なし";
            if (results.TryGetValue(step.Kind, out var r) && r.Year == step.YearIndex) card.Sub = Winner(r.Ids[0]);
            else if (step.Kind == TournamentKind.SummerKoshien && step.YearIndex == GameClock.YearIndex) card.Sub = Winner(NationService.YearLedger.ChampionId);
        }

        private static string Winner(int schoolId)
            => schoolId >= 0 && NationService.SchoolById(schoolId) is { } s ? "優勝 " + Short(s.Name) : "";

        private static string Short(string schoolName) => SchoolNames.Stem(schoolName);

        /// <summary>これからの大会に添える、前回の自分の成績。出ていなければ空。</summary>
        private static string LastYear(TournamentYearStep step)
        {
            if (Entry(step.Kind, step.YearIndex - 1) is { } e) return "前回 " + TournamentDepth.LabelFor(e);
            return step.Kind is TournamentKind.Spring or TournamentKind.Autumn && LostInDistrict(step.Kind, step.YearIndex - 1) ? "前回 地区予選" : "";
        }

        /// <summary>その大会で目指すところ。進出の枠は、大会展望の文と同じ所から引く。</summary>
        private static string GoalOf(TournamentKind kind, int yearIndex)
        {
            var pref = NationService.PrefectureId;
            var year = SeasonClock.SeasonBaseYear + yearIndex - 1;
            switch (kind)
            {
                case TournamentKind.Summer: return "優勝で" + DisplayNames.Current.Koshien + "へ";
                case TournamentKind.Spring:
                    var fmt = RegionalFormatProvider.SpringFormatFor(pref);
                    return HasRegional(fmt) ? Berths(fmt, pref, year) : "";
                case TournamentKind.Autumn:
                    var autumn = RegionalFormatProvider.ForRegion(PrefectureNames.RegionOf(pref));
                    return HasRegional(autumn) ? Berths(autumn, pref, year) : "優勝で" + DisplayNames.Current.JinguShort + "へ";
                case TournamentKind.SpringRegional: return "県の上位校";
                case TournamentKind.Regional: return "優勝で" + DisplayNames.Current.JinguShort + "へ";
                case TournamentKind.SummerKoshien: return "全国49代表";
                case TournamentKind.Jingu: return "各地区の優勝校";
                case TournamentKind.SenbatsuKoshien: return "選考で32校";
                default: return "";
            }
        }

        private static string Berths(RegionalFormat fmt, int prefectureId, int calendarYear)
            => "上位" + Math.Max(1, fmt.BerthsFor(PrefectureNames.JisOrder[prefectureId], calendarYear)) + "校が" + PrefectureNames.RegionDisplayName(fmt.Region) + "へ";

        private static string RegionOf(TournamentKind kind)
        {
            var pref = NationService.PrefectureId;
            var fmt = kind == TournamentKind.SpringRegional ? RegionalFormatProvider.SpringFormatFor(pref) : null;
            return PrefectureNames.RegionDisplayName(fmt != null ? fmt.Region : PrefectureNames.RegionOf(pref));
        }

        private static string NameOf(TournamentKind kind, string region) => TournamentYear.MainOf(kind) switch
        {
            TournamentKind.Spring => "春の大会",
            TournamentKind.Summer => "夏の大会",
            TournamentKind.Autumn => "秋の大会",
            TournamentKind.SpringRegional => "春季" + region + "大会",
            TournamentKind.Regional => "秋季" + region + "大会",
            TournamentKind.Jingu => DisplayNames.Current.JinguShort,
            _ => TournamentKindNames.Of(kind),
        };

        /// <summary>大会の絵: 春＝桜・夏＝太陽・秋＝もみじ、全国大会は旗、神宮はカップ。</summary>
        public static string PictureOf(TournamentKind kind) => TournamentYear.MainOf(kind) switch
        {
            TournamentKind.Spring or TournamentKind.SpringRegional => "spring",
            TournamentKind.Summer => "summer",
            TournamentKind.Autumn or TournamentKind.Regional => "autumn",
            TournamentKind.Jingu => "cup-1",
            _ => "koshien",
        };

        private static int CupOf(int depth) => depth >= TournamentDepth.RoundOf4 ? TournamentDepth.Champion + 1 - depth : 0;

        /// <summary>順位の並びの何番目か（0＝優勝）を、成績の言い方とカップにする。</summary>
        public static HubPlacing PlacingAt(int index)
            => new HubPlacing(KnockoutPlacement.LabelOf(index), index < 0 || index >= 4 ? 0 : index < 2 ? index + 1 : 3);

        private static HubPlacing PlacingOf(IReadOnlyList<int> ids, int schoolId)
        {
            for (var i = 0; i < ids.Count; i++)
                if (ids[i] == schoolId) return PlacingAt(i);
            return new HubPlacing("", 0);
        }

        private static School Find(int schoolId)
            => schoolId == NationService.ManagerSchoolId ? NationService.ManagerSchool() : NationService.SchoolById(schoolId);

        private static PastSchool Past(int schoolId, int index)
        {
            var s = Find(schoolId);
            if (s == null) return null;
            return new PastSchool { SchoolId = schoolId, Name = NameOf(s), Tier = TierOf(s), Placing = PlacingAt(index) };
        }

        private static string NameOf(School s) => s.Id == NationService.ManagerSchoolId ? NationService.ManagerSchoolDisplayName : s.Name;

        private static string TierOf(School s)
            => (s.Id == NationService.ManagerSchoolId ? Tiers.FromDisplayed(TeamOverall.Of(RosterService.Active)) : OpponentRank.Of(s)).ToString();

        /// <summary>
        /// 県内の強い学校。実際に出るチームの総合の高い順に並べる。学校に付いた強さで多めに拾ってから総合で並べ直す
        /// ＝全校の選手を組まない。自校は入れない（何番目かが読めてしまうため・オーナー決定）。
        /// </summary>
        private static IReadOnlyList<StrongSchool> StrongSchools(IReadOnlyList<IReadOnlyList<int>> placings)
            => NationService.PrefectureSchools   // 自校は含まない
                .OrderByDescending(s => s.Strength).ThenBy(s => s.Id).Take(StrongCount * 2)
                .Select(s => (School: s, OpponentRank.ProfileOf(s).Overall))
                .OrderByDescending(x => x.Overall).ThenBy(x => x.School.Id).Take(StrongCount)
                .Select(x => new StrongSchool
                {
                    SchoolId = x.School.Id, Name = x.School.Name, Tier = OpponentRank.Of(x.School).ToString(),
                    Placings = placings.Select(ids => PlacingOf(ids, x.School.Id)).ToList(),
                    KoshienCount = GameSession.Current.Records.For(x.School.Id).TotalAppearances,
                }).ToList();

        // ── 大会中 ────────────────────────────────────────

        // 優勝候補は大会の途中で変わらない。組むのに出場校すべてを比べるので、大会ごとに1回だけ組む
        private (object Runner, string Title, IReadOnlyList<TournamentPreviewState.ContenderRow> Rows) _favorites;

        public LiveView BuildLive(TournamentDisplay display, TournamentBracketView bracket)
        {
            var session = GameSession.Current;
            var league = display.Runner as BlockLeagueRunner;
            var v = new LiveView
            {
                Picture = PictureOf(display.Kind), Title = bracket.Title, FieldCount = display.Field.Count,
                IsLeague = league != null, Status = StatusOf(session, display, bracket, league),
                Champion = bracket.ChampionName ?? "", Momentum = display.IsLive ? session.MomentumLevel : -1,
            };
            if (display.IsLive && !display.Runner.Finished && display.Runner.NextOpponent is { } opponent) v.Next = Next(session, display, opponent);
            else v.Recent = bracket.Matches.Reverse().Take(RecentCount).ToList();

            if (!ReferenceEquals(_favorites.Runner, display.Runner))
            {
                var preview = new TournamentPreviewState().Build();
                _favorites = (display.Runner, preview?.ContendersHeading ?? "",
                    preview?.Contenders ?? new List<TournamentPreviewState.ContenderRow>());
            }
            v.FavoritesTitle = _favorites.Title;
            v.Favorites = _favorites.Rows.Select(c => new FavoriteRow
            {
                SchoolId = c.SchoolId, MarkClass = c.MarkClass, Name = c.Name, PrefectureName = c.PrefectureName, Tier = c.TierLetter,
                Result = league != null ? "" : ResultOf(bracket, c.SchoolId),
            }).ToList();
            return v;
        }

        /// <summary>この大会でもう決まった結果。まだ勝ち残っていれば空。</summary>
        private static string ResultOf(TournamentBracketView bracket, int schoolId)
        {
            if (bracket.ChampionId == schoolId) return "優勝";
            var lost = bracket.Matches.FirstOrDefault(m => m.LoserId == schoolId && !m.IsThirdPlace);
            if (lost == null) return "";
            return TournamentDepth.Of(lost.RoundName, false) >= TournamentDepth.RoundOf8
                ? TournamentDepth.LabelFor(lost.RoundName, false) : lost.RoundName + "敗退";
        }

        private static string StatusOf(GameSession session, TournamentDisplay display, TournamentBracketView view, BlockLeagueRunner league)
        {
            if (!display.IsLive) return "";
            if (league != null) return !league.Finished ? "" : league.ManagerQualified ? "県大会進出" : "敗退";
            // 出場校決定戦（2校の一発勝負）は勝っても「優勝」ではない（issue #3000）
            if (view.ManagerIsChampion) return RegionalEntry.IsPlayoff(display.Kind, display.Field) ? "勝利" : "優勝！";
            if (!view.ManagerEliminated) return "";
            // 勝ち抜き戦の地区予選は、優勝でなくても上位の進出校に入れば県大会へ進む（issue #2362）
            return session.DistrictKnockoutQualified(display.Kind, display.Runner.BracketResolutionPending, view.Matches) == true ? "県大会進出" : "敗退";
        }

        private static NextMatchView Next(GameSession session, TournamentDisplay display, School opponent)
        {
            var strength = OpponentRank.ProfileOf(opponent);
            return new NextMatchView
            {
                When = display.Runner.RoundName + "　" + (session.ReachedMatchDay ? "本日" : session.NextMatchDateLabel + "　あと" + session.DaysUntilNextMatch + "日"),
                SchoolId = opponent.Id, Name = opponent.Name, PrefectureName = OpponentPrefecture.NameFor(display.Kind, opponent),
                Tier = Tiers.FromDisplayed(strength.Overall).ToString(), Strength = strength, KeyPlayers = PracticeMatchState.KeyPlayersOf(opponent),
            };
        }

        /// <summary>自校の6つの力（相手の6角形に重ねる）。</summary>
        public static TeamStrength OwnStrength() => TeamStrengthProfile.Compute(RosterService.Active, TeamStrengthCoeff.Default);

        // ── 学校の詳細 ──────────────────────────────────────

        /// <summary>1校の詳細。大会中は展望と同じ寸評・その大会の成績、大会の無い時期は通算の成績。見つからなければ null。</summary>
        public static SchoolPage BuildSchool(int schoolId)
        {
            var school = Find(schoolId);
            var live = GameSession.Current.Display != null;
            var block = live ? TournamentPreviewState.BuildSchoolDetail(schoolId) : school == null ? null : TournamentPreviewState.BuildSchoolProfile(school);
            if (block == null || school == null) return null;

            var own = schoolId == NationService.ManagerSchoolId;
            var page = new SchoolPage
            {
                SchoolId = schoolId, IsOwn = own, Name = block.SchoolName, Tier = block.TierLetter, IsCentury = block.IsCentury,
                Tag = block.SeedLabel, Blurb = block.Sub ?? "", Strength = block.Strength, StatsCaption = block.StatsCaption, Members = block.Members,
                KeyPlayers = own ? Array.Empty<PracticeKeyPlayer>() : PracticeMatchState.KeyPlayersOf(school),
            };
            if (own || school.PrefectureId == NationService.PrefectureId)
            {
                var results = PastResults();
                page.Placings = new[] { TournamentKind.Spring, TournamentKind.Summer, TournamentKind.Autumn }.Where(results.ContainsKey)
                    .OrderBy(k => results[k].Year * 10 + (k == TournamentKind.Spring ? 0 : k == TournamentKind.Summer ? 1 : 2))
                    .Select(k => (TournamentKindNames.Of(k), PlacingOf(results[k].Ids, schoolId))).ToList();
            }
            var record = own ? GameSession.Current.ManagerRecordToShow() : GameSession.Current.Records.For(schoolId);
            page.Koshien = record.TotalAppearances == 0 ? None : "夏" + record.SummerAppearances + "回・春" + record.SpringAppearances + "回";
            if (!own)
            {
                var met = OpponentMeetings.Of(GameSession.Current.Analytics).Where(m => m.OpponentId == schoolId).ToList();
                page.Meetings = met.Count == 0 ? None : met.Count(m => m.Won) + "勝 " + met.Count(m => m.Lost) + "敗";
            }
            return page;
        }
    }
}
