using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Records
{
    /// <summary>自慢の記録のカード1枚。</summary>
    public sealed class RecordsCard
    {
        public string Id = "";
        /// <summary>絵の名前（<c>rc-ic--○○</c>）。</summary>
        public string Icon = "";
        public string Title = "";
        /// <summary>主役の数字。まだ無いときは「―」。</summary>
        public string Value = RecordsState.None;
        public string Unit = "";
        /// <summary>学校か選手の名前。</summary>
        public string Who = "";
        public string When = "";
        /// <summary>押すと選ばれる年（0＝押せない）。</summary>
        public int Year;
        public bool Empty => Value == RecordsState.None;
    }

    /// <summary>歩みの表の上に載る、学校ひとつぶんの帯。</summary>
    public sealed class RecordsSchool
    {
        public string Name = "";
        /// <summary>帯が覆う列の数。</summary>
        public int Columns;
        /// <summary>配色を引く校ID（<see cref="RecordsState.OwnSchool"/>＝いまの自校、<see cref="RecordsState.UnknownSchool"/>＝分からない）。</summary>
        public int SchoolId = RecordsState.UnknownSchool;
        public string Tip = "";
    }

    /// <summary>歩みの表の1マス。<see cref="Depth"/> が0なら、その年は出ていない。</summary>
    public sealed class RecordsCell
    {
        /// <summary>県大会より上まで進んだときの大会名（「地区大会」「神宮大会」）。ふだんは空。</summary>
        public string Stage = "";
        public string Label = "";
        /// <summary>色の濃さ（1〜8。<see cref="TournamentDepth"/>。県より上の大会は6から）。</summary>
        public int Depth;
        /// <summary>カップの色（1＝金・2＝銀・3＝銅・0＝無し）。</summary>
        public int Cup;
        /// <summary>全国大会の旗を出す（カップの無い甲子園・センバツ）。</summary>
        public bool Flag;
        public string Tip = "";
    }

    public sealed class RecordsRow
    {
        public string Name = "";
        public IReadOnlyList<RecordsCell> Cells = Array.Empty<RecordsCell>();
    }

    public sealed class RecordsMatch
    {
        public string Date = "";
        public string Cup = "";
        public string Opponent = "";
        public string Score = "";
        public MatchRecord Record;
    }

    /// <summary>個人記録の1部門（1位から3位まで）。</summary>
    public sealed class RecordsCategory
    {
        public string Label = "";
        public IReadOnlyList<(string Value, string Name, string Year)> Top = Array.Empty<(string, string, string)>();
    }

    public sealed class RecordsAlumnus
    {
        public string Year = "";
        public string Name = "";
        public string Number = "";
        public string Round = "";
    }

    public sealed class RecordsView
    {
        // 上の帯
        public int CareerYears;
        public string StatusTip = "";
        public int Wins, Losses, Summer, Spring;
        public string WinRate = RecordsState.None;
        public string KoshienName = "";
        public string KoshienTip = "";
        public IReadOnlyList<(string Name, double Value)> Skills = Array.Empty<(string, double)>();

        public IReadOnlyList<RecordsCard> Cards = Array.Empty<RecordsCard>();

        // 歩みの表
        public IReadOnlyList<int> Years = Array.Empty<int>();
        /// <summary>この年より後の列は、これから来る年（空のまま出す）。</summary>
        public int LastYear;
        public bool CanGoOlder, CanGoNewer;
        public IReadOnlyList<RecordsSchool> Schools = Array.Empty<RecordsSchool>();
        public IReadOnlyList<RecordsRow> Rows = Array.Empty<RecordsRow>();

        // その年の試合
        public int Year;
        /// <summary>見出し（「2029年のチーム」）。</summary>
        public string YearTitle = "";
        /// <summary>区切りの範囲（「2028年秋〜2029年夏」）。最初の年は秋が無いので空＝存在しない前年の秋を書かない。</summary>
        public string YearSpan = "";
        public string YearSchool = "";
        public string YearResult = "";
        public IReadOnlyList<RecordsMatch> Matches = Array.Empty<RecordsMatch>();

        // 個人記録
        public int Page;
        public IReadOnlyList<RecordsCategory> Categories = Array.Empty<RecordsCategory>();
        public IReadOnlyList<RecordsAlumnus> Alumni = Array.Empty<RecordsAlumnus>();
    }

    /// <summary>
    /// 記録の画面の状態（設計書06 §3.8・2026-12-30 オーナー決定。旧キャリア画面をここへ統合した）。
    /// 選んでいる年・表の左端の年・個人記録の切り替えだけを持ち、表示の中身は既にある台帳から毎回引く
    /// （新しい集計は engine の <see cref="MatchHighlights"/>・<see cref="TournamentDepth"/>・<see cref="RecordRoom"/>）。
    ///
    /// <para>上の帯・カードの前半4枚・歩みの表・その年の試合は<b>監督の歴代</b>（転任をまたぐ・#1261 #1500）、
    /// 個人記録とカードの後半4枚は<b>いまの学校</b>の選手（#1112）。</para>
    ///
    /// <para>年は「秋〜夏」のチームの年（issue #3631）。秋の大会→センバツ→春→夏→甲子園を1つの区切りとし、
    /// 最後の夏の年で呼ぶ（<see cref="SeasonClock.TeamYear"/>）。カードに出す日付だけは実際に試合をした暦年のまま。</para>
    /// </summary>
    public sealed class RecordsState
    {
        public const string None = "―";
        public const int OwnSchool = -1;
        public const int UnknownSchool = -2;

        /// <summary>歩みの表に一度に並べる年の数。</summary>
        public const int Columns = 17;
        /// <summary>始めたばかりでも並べる年の数（列が太くなりすぎないように、これからの年も空で出す）。</summary>
        public const int MinColumns = 10;
        public const int TopCount = 3;

        public static readonly string[] PageLabels = { "通算", "シーズン", "教え子" };
        public const int AlumniPage = 2;

        /// <summary>歩みの表の行。行の中は、先へ進むほど後ろ（予選→県→地区→神宮）。</summary>
        private static readonly TournamentKind[][] RowKinds =
        {
            new[] { TournamentKind.AutumnDistrict, TournamentKind.Autumn, TournamentKind.Regional, TournamentKind.Jingu },
            new[] { TournamentKind.SenbatsuKoshien },
            new[] { TournamentKind.SpringDistrict, TournamentKind.Spring, TournamentKind.SpringRegional },
            new[] { TournamentKind.Summer },
            new[] { TournamentKind.SummerKoshien },
        };

        private int _year;    // 0＝既定（試合のあるいちばん新しい年）
        private int _first;   // 0＝既定（いちばん新しい年が右端）
        public int Page { get; private set; }

        public void SelectPage(int page) => Page = Math.Max(0, Math.Min(PageLabels.Length - 1, page));

        /// <summary>年を選ぶ。表の外の年なら、その年が見えるところまで表を動かす。</summary>
        public void SelectYear(int year)
        {
            if (year < FirstYear || year > ThisYear) return;
            var left = Left();
            _year = year;
            if (year < left) _first = year;
            else if (year >= left + Columns) _first = year - Columns + 1;
        }

        /// <summary>表を1画面ぶん動かす（-1＝昔へ、+1＝新しいほうへ）。</summary>
        public void Turn(int direction) => _first = ClampLeft(Left() + direction * Columns);

        /// <summary>新しいほうの端へ戻す（年の選択も既定に戻す）。</summary>
        public void Reset() => (_year, _first) = (0, 0);

        private static int FirstYear => SeasonClock.SeasonBaseYear;
        private static int ThisYear => SeasonClock.CurrentTeamYear(GameClock.YearIndex, GameClock.Week);
        private static int ClampLeft(int year) => Math.Max(FirstYear, Math.Min(year, ThisYear - Columns + 1));
        private int Left() => ClampLeft(_first == 0 ? int.MaxValue / 2 : _first);

        /// <summary>列の年（チームの年）。</summary>
        private static int YearOf(MatchRecord r) => SeasonClock.TeamYear(r.Kind, r.Year);
        private static int YearOf(TournamentHistoryEntry e) => SeasonClock.TeamYear(e.Kind, e.Year);
        /// <summary>実際に試合をした暦年（カードの日付）。</summary>
        private static int PlayedYear(MatchRecord r) => SeasonClock.TournamentCalendarYear(r.Kind, r.Year);
        private static int PlayedYear(TournamentHistoryEntry e) => SeasonClock.TournamentCalendarYear(e.Kind, e.Year);

        public RecordsView BuildView()
        {
            var session = GameSession.Current;
            var record = session.ManagerRecordToShow();
            var matches = session.MatchHistory.Records;
            var v = new RecordsView
            {
                CareerYears = GameClock.YearIndex, LastYear = ThisYear, Page = Page,
                Cards = BuildCards(matches),
            };
            BuildBand(v, record);

            var left = Left();
            var right = Math.Max(ThisYear, left + MinColumns - 1);
            if (right - left + 1 > Columns) right = left + Columns - 1;
            v.Years = Enumerable.Range(left, right - left + 1).ToList();
            v.CanGoOlder = left > FirstYear;
            v.CanGoNewer = right < ThisYear;
            v.Schools = BuildSchools(v.Years.Where(y => y <= ThisYear), record, matches);   // これからの年の学校は決まっていない
            v.Rows = RowKinds.Select(kinds => BuildRow(kinds, v.Years, matches)).ToList();

            v.Year = _year != 0 ? _year : matches.Count > 0 ? YearOf(matches[matches.Count - 1]) : ThisYear;
            BuildYear(v, matches);
            if (Page == AlumniPage) v.Alumni = BuildAlumni();
            else v.Categories = BuildCategories(Page == 0);
            return v;
        }

        // ── 上の帯 ─────────────────────────────────────────

        private static void BuildBand(RecordsView v, SchoolRecord r)
        {
            var m = ManagerService.Manager;
            var history = GameSession.Current.PostingHistory;
            v.StatusTip = (m.Status == ManagerStatus.Teacher ? "教員監督" : "フリー監督") + "\n"
                + NationService.ManagerSchoolDisplayName + " "
                + ManagerPostingYears.CurrentTenureYears(GameClock.YearIndex, history.CurrentStartYearIndex) + "年目";
            (v.Wins, v.Losses, v.Summer, v.Spring) = (r.OfficialWins, r.OfficialLosses, r.SummerAppearances, r.SpringAppearances);
            if (v.Wins + v.Losses > 0) v.WinRate = RecordRoom.Rate3((double)v.Wins / (v.Wins + v.Losses));
            v.KoshienName = DisplayNames.Current.Koshien;
            v.KoshienTip = KoshienTip(r);
            v.Skills = new[]
            {
                ("打撃指導", m.CoachingBatting), ("投手指導", m.CoachingPitching), ("守備指導", m.CoachingDefense),
                ("采配", m.TacticalSense), ("育成眼", m.TalentEye), ("名声", m.Fame),
            };
        }

        /// <summary>甲子園の欄に乗せたときの内訳（勝敗と、夏・春の直近の出場）。出ていなければ空。</summary>
        public static string KoshienTip(SchoolRecord r)
        {
            var lines = new List<string>();
            if (r.KoshienWins + r.KoshienLosses > 0) lines.Add(r.KoshienWins + "勝 " + r.KoshienLosses + "敗");
            if (!string.IsNullOrEmpty(r.SummerAppearanceLabel)) lines.Add("夏 " + r.LastSummerYear + "年 " + r.SummerAppearanceLabel);
            if (!string.IsNullOrEmpty(r.SpringAppearanceLabel)) lines.Add("春 " + r.LastSpringYear + "年 " + r.SpringAppearanceLabel);
            return string.Join("\n", lines);
        }

        /// <summary>甲子園の最高成績の言い方（体験版の終了画面が使う）。</summary>
        public static string BestResultLabel(BestResult b)
        {
            switch (b)
            {
                case BestResult.Champion: return "全国優勝";
                case BestResult.RunnerUp: return "準優勝";
                case BestResult.RoundOf4: return "ベスト4";
                case BestResult.RoundOf8: return "ベスト8";
                case BestResult.Appearance: return "出場";
                default: return None;
            }
        }

        // ── 自慢の記録 ───────────────────────────────────────

        private static IReadOnlyList<RecordsCard> BuildCards(IReadOnlyList<MatchRecord> matches)
        {
            var best = new RecordsCard { Id = "best", Icon = "koshien", Title = "最高の成績" };
            if (TournamentDepth.Best(GameSession.Current.History.Entries) is { } e)
            {
                var cup = CupOf(TournamentDepth.Of(e));
                if (cup > 0) best.Icon = "cup-" + cup;
                best.Value = TournamentDepth.LabelFor(e);
                (best.Who, best.Year) = (SchoolNameFor(e.Kind, e.Year), YearOf(e));
                best.When = PlayedYear(e) + "年 " + TournamentKindNames.Of(e.Kind);
            }

            var runs = new RecordsCard { Id = "runs", Icon = "gear_batting", Title = "いちばん打った試合" };
            if (MatchHighlights.HighestScoringWin(matches) is { } most)
            {
                runs.Value = most.OwnRuns + "-" + most.OpponentRuns;
                (runs.Who, runs.Year) = (NationService.DisplayName(most.OpponentId, most.OpponentName), YearOf(most));
                runs.When = PlayedYear(most) + "年 " + TournamentKindNames.Of(most.Kind);
            }

            var streak = new RecordsCard { Id = "streak", Icon = "ball-on", Title = "いちばん長い連勝" };
            var (length, last) = MatchHighlights.LongestWinStreak(matches);
            if (last != null)
            {
                (streak.Value, streak.Unit) = (length.ToString(), "連勝");
                (streak.Who, streak.Year) = (SchoolNameFor(last.Kind, last.Year), YearOf(last));
                streak.When = PlayedYear(last) + "年";
            }

            var wins = new RecordsCard { Id = "wins", Icon = "cup-1", Title = "いちばん勝った年" };
            var (year, count) = MatchHighlights.BestYear(matches, YearOf);
            if (count > 0)
            {
                (wins.Value, wins.Unit, wins.Year) = (count.ToString(), "勝", year);
                // 区切りに2校が混ざる年（3月に転任）でも、カードの欄は狭いので夏を戦った学校だけを出す（表の学校の帯と同じ）
                (wins.Who, wins.When) = (SchoolNameFor(TournamentKind.Summer, year - FirstYear + 1), year + "年");
            }

            var career = RecordRoom.CareerCandidates(GameSession.Current.Stats.Career);
            var names = NameIndex();
            RecordsCard Player(string id, string icon, string title, RecordCategory category, string unit)
            {
                var card = new RecordsCard { Id = id, Icon = icon, Title = title };
                var top = RecordRoom.Top(career, category, 1);
                if (top.Count == 0) return card;
                (card.Value, card.Unit, card.Who) = (top[0].Display, unit, NameOf(names, top[0].PlayerId));
                return card;
            }
            return new[]
            {
                best, runs, streak, wins,
                Player("average", "gear_batting", "歴代の好打者", RecordCategory.Average, ""),
                Player("homers", "coach_batting", "歴代の本塁打", RecordCategory.HomeRuns, "本"),
                Player("strikeouts", "gear_pitching", "歴代の奪三振", RecordCategory.StrikeOuts, "個"),
                Player("era", "coach_pitching", "歴代の防御率", RecordCategory.Era, ""),
            };
        }

        private static int CupOf(int depth) => depth >= TournamentDepth.RoundOf4 ? TournamentDepth.Champion + 1 - depth : 0;

        // ── 歩みの表 ───────────────────────────────────────

        /// <summary>その年の4月に率いていた赴任（退任済みの台帳の番号。いまの赴任なら件数と同じ値）。</summary>
        private static int PostingAt(int year)
        {
            var closed = GameSession.Current.PostingHistory.Closed;
            var index = year - FirstYear + 1;
            for (var i = 0; i < closed.Count; i++)
                if (index >= closed[i].StartYearIndex && index <= closed[i].EndYearIndex) return i;
            return closed.Count;
        }

        private static IReadOnlyList<RecordsSchool> BuildSchools(IEnumerable<int> years, SchoolRecord record, IReadOnlyList<MatchRecord> matches)
        {
            var history = GameSession.Current.PostingHistory;
            var list = new List<RecordsSchool>();
            var previous = -1;
            foreach (var year in years)
            {
                var posting = PostingAt(year);
                if (list.Count > 0 && posting == previous) { list[list.Count - 1].Columns++; continue; }
                previous = posting;
                list.Add(posting < history.Closed.Count
                    ? ClosedSchool(history.Closed[posting], matches)
                    : CurrentSchool(history, record));
            }
            return list;
        }

        private static RecordsSchool ClosedSchool(ManagerPosting p, IReadOnlyList<MatchRecord> matches)
        {
            // 赴任の台帳は校名だけを持つ。校IDは、その間に戦った試合の記録から引く（配色のため）。センバツは年度をまたぐので見ない
            var match = matches.FirstOrDefault(r => r.Kind != TournamentKind.SenbatsuKoshien
                                                    && r.Year >= p.StartYearIndex && r.Year <= p.EndYearIndex);
            return new RecordsSchool
            {
                Name = p.SchoolName, Columns = 1,
                SchoolId = match == null ? UnknownSchool : match.SchoolId,
                Tip = SchoolTip(p.SchoolName, Fiscal(p.StartYearIndex) + "年〜" + Fiscal(p.EndYearIndex) + "年", p.Wins, p.Losses, p.SummerAppearances, p.SpringAppearances),
            };
        }

        private static RecordsSchool CurrentSchool(ManagerPostingHistory history, SchoolRecord record)
        {
            var (wins, losses, summer, spring) = history.CurrentDelta(record);
            return new RecordsSchool
            {
                Name = NationService.ManagerSchoolDisplayName, Columns = 1, SchoolId = OwnSchool,
                Tip = SchoolTip(NationService.ManagerSchoolDisplayName, Fiscal(history.CurrentStartYearIndex) + "年から "
                    + ManagerPostingYears.CurrentTenureYears(GameClock.YearIndex, history.CurrentStartYearIndex) + "年目", wins, losses, summer, spring),
            };
        }

        private static string SchoolTip(string school, string term, int wins, int losses, int summer, int spring)
            => school + "\n" + term + "\n" + wins + "勝 " + losses + "敗"
               + (summer + spring > 0 ? "\n" + DisplayNames.Current.Koshien + " 夏" + summer + "回・春" + spring + "回" : "");

        private static int Fiscal(int yearIndex) => ManagerPostingYears.FiscalYearLabel(FirstYear, yearIndex);

        private static RecordsRow BuildRow(TournamentKind[] kinds, IReadOnlyList<int> years, IReadOnlyList<MatchRecord> matches)
        {
            var name = TournamentKindNames.Of(kinds.Length == 1 ? kinds[0] : kinds[1]);   // 春・秋は県大会の呼び名が行の名前
            var entries = GameSession.Current.History.Entries
                .Where(e => Array.IndexOf(kinds, e.Kind) >= 0 && TournamentDepth.Of(e) > TournamentDepth.None).ToLookup(YearOf);
            var played = matches.Where(r => Array.IndexOf(kinds, r.Kind) >= 0).ToLookup(YearOf);
            return new RecordsRow { Name = name, Cells = years.Select(y => BuildCell(kinds, entries[y], played[y])).ToList() };
        }

        private static RecordsCell BuildCell(TournamentKind[] kinds, IEnumerable<TournamentHistoryEntry> entries, IEnumerable<MatchRecord> played)
        {
            var results = entries.OrderBy(e => Array.IndexOf(kinds, e.Kind)).ToList();
            if (results.Count == 0 || IsDistrict(results[results.Count - 1].Kind))
            {
                // 地区予選で敗れた年は、大会の台帳に行が残らない。試合の台帳から「地区予選」と出す。
                // 県大会の試合が始まっていれば、まだ終わっていない大会なので何も出さない
                var games = played.ToList();
                if (games.Any(r => !IsDistrict(r.Kind)) || games.Count + results.Count == 0) return new RecordsCell();
                var kind = games.Count > 0 ? games[0].Kind : results[0].Kind;
                return new RecordsCell
                {
                    Label = "地区予選", Depth = 1,
                    Tip = TournamentKindNames.Of(kind) + (games.Count == 0 ? "" : " " + games.Count(r => r.Won) + "勝 " + games.Count(r => r.Lost) + "敗"),
                };
            }

            var top = results[results.Count - 1];
            var depth = TournamentDepth.Of(top);
            var above = !TournamentKindNames.IsPrefectural(top.Kind);
            var cell = new RecordsCell
            {
                Label = TournamentDepth.LabelFor(top),
                Depth = above ? Math.Max(depth, TournamentDepth.RoundOf4) : depth,
                Cup = CupOf(depth),
                Tip = string.Join("\n", results.Select(ResultLine)),
            };
            if (kinds.Length > 1 && above) cell.Stage = top.Kind == TournamentKind.Jingu ? DisplayNames.Current.JinguShort : "地区大会";
            cell.Flag = kinds.Length == 1 && above && cell.Cup == 0;
            return cell;
        }

        private static bool IsDistrict(TournamentKind kind) => kind is TournamentKind.AutumnDistrict or TournamentKind.SpringDistrict;

        /// <summary>乗せたときの1大会ぶん（「夏 神奈川 3回戦敗退」と、次の行に「（優勝 横浜商工高校）」）。</summary>
        private static string ResultLine(TournamentHistoryEntry e)
        {
            var line = CupName(e) + " " + TournamentResultLabel.For(e);
            // 優勝校は記録した時点の名前を持っている＝改名（issue #946）は ID から今の名前へ引き直す
            return e.ManagerIsChampion || string.IsNullOrEmpty(e.ChampionName) ? line
                : line + "\n（優勝 " + NationService.DisplayName(e.ChampionId, e.ChampionName) + "）";
        }

        /// <summary>
        /// 大会名（「夏 神奈川」）。県は<b>その大会当時の本拠県</b>（<see cref="TournamentHistoryEntry.PrefectureId"/>・
        /// issue #1112）から引く＝転任で県を跨いでも過去の大会名は書き換わらない。
        /// </summary>
        private static string CupName(TournamentHistoryEntry e)
            => TournamentKindNames.IsPrefectural(e.Kind)
                ? TournamentKindNames.Of(e.Kind) + " " + PrefectureNames.ShortOf(TournamentHistoryPrefecture.Resolve(
                    e, GameSession.Current.PostingHistory.Closed.Count > 0, NationService.PrefectureId))
                : TournamentKindNames.Of(e.Kind);

        // ── その年の試合 ─────────────────────────────────────

        private static void BuildYear(RecordsView v, IReadOnlyList<MatchRecord> matches)
        {
            var games = matches.Where(r => YearOf(r) == v.Year)
                .OrderBy(PlayedYear).ThenBy(r => r.Month).ThenBy(r => r.Day).ToList();   // 秋の試合が先頭（安定ソート＝同日は記録順）
            v.YearTitle = v.Year + "年のチーム";
            v.YearSpan = v.Year <= FirstYear ? "" : (v.Year - 1) + "年秋〜" + v.Year + "年夏";
            v.YearSchool = games.Count > 0 ? SchoolsIn(v.Year, matches) : SchoolNameFor(TournamentKind.Summer, v.Year - FirstYear + 1);
            if (games.Count > 0)
            {
                var draws = games.Count(r => !r.Won && !r.Lost);
                v.YearResult = games.Count(r => r.Won) + "勝 " + games.Count(r => r.Lost) + "敗" + (draws > 0 ? " " + draws + "分" : "");
            }
            v.Matches = games.Select(r => new RecordsMatch
            {
                Date = r.Month > 0 ? r.Month + "/" + r.Day : None,
                Cup = TournamentKindNames.Of(r.Kind) + " " + r.RoundName,
                Opponent = NationService.DisplayName(r.OpponentId, r.OpponentName),
                Score = r.OwnRuns + "-" + r.OpponentRuns,
                Record = r,
            }).ToList();
        }

        /// <summary>その年に率いた学校。3月のセンバツの後に転任した年は2校になる。</summary>
        private static string SchoolsIn(int year, IReadOnlyList<MatchRecord> matches)
            => string.Join("・", matches.Where(r => YearOf(r) == year).Select(r => SchoolNameFor(r.Kind, r.Year)).Distinct());

        /// <summary>その大会を戦った学校の校名。センバツだけ、開幕前に転任した年度は新しい学校（issue #2929）。</summary>
        private static string SchoolNameFor(TournamentKind kind, int yearIndex)
            => kind == TournamentKind.SenbatsuKoshien
                ? GameSession.Current.PostingHistory.SchoolNameAtSenbatsu(yearIndex, NationService.ManagerSchoolDisplayName)
                : GameSession.Current.PostingHistory.SchoolNameAt(yearIndex, NationService.ManagerSchoolDisplayName);

        // ── 個人記録 ───────────────────────────────────────

        /// <summary>
        /// 部門ごとの上位3人。通算は今の学校の通算（練習試合を含む全試合。転任で入れ替わる）、シーズンは
        /// 大会別アーカイブを「選手×学年」＝1シーズンへ畳んだもの（<see cref="RecordRoom"/>）。1人も載らなければ空。
        /// </summary>
        private static IReadOnlyList<RecordsCategory> BuildCategories(bool career)
        {
            var store = GameSession.Current.Stats;
            var candidates = career ? RecordRoom.CareerCandidates(store.Career) : RecordRoom.SeasonCandidates(store.Archive);
            var names = NameIndex();
            var rows = RecordRoom.BattingCategories.Concat(RecordRoom.PitchingCategories).Select(c => new RecordsCategory
            {
                Label = RecordRoom.LabelOf(c),
                Top = RecordRoom.Top(candidates, c, TopCount)
                    // 通算記録は特定の年に紐づかないので年を出さない（シーズン記録だけが年を持つ）。年度の開始の暦年で出す
                    .Select(e => (e.Display, NameOf(names, e.PlayerId), career || e.Year <= 0 ? "" : Fiscal(e.Year).ToString())).ToList(),
            }).ToList();
            return rows.Any(r => r.Top.Count > 0) ? rows : new List<RecordsCategory>();
        }

        /// <summary>成績の帰属キー（DevelopingPlayer.Id）→ 表示名。卒業生も引ける（issue #535）。</summary>
        private static Dictionary<int, string> NameIndex()
        {
            var map = new Dictionary<int, string>();
            foreach (var p in RosterService.Roster) map[p.Id] = p.Name;
            foreach (var e in RosterService.Graduated.Entries) map[e.Id] = e.Name;
            return map;
        }

        private static string NameOf(IReadOnlyDictionary<int, string> names, int id) => names.TryGetValue(id, out var n) ? n : None;

        /// <summary>プロへ進んだ教え子。新しい年が上、同じ年は指名順位の上から（勲章は直近ほど話題になる）。</summary>
        private static IReadOnlyList<RecordsAlumnus> BuildAlumni()
            => DraftService.History.Records.OrderByDescending(d => d.Year).ThenBy(d => d.Round).Select(d => new RecordsAlumnus
            {
                Year = d.Year + "年", Name = d.Name, Round = d.Round + "位指名",
                Number = d.UniformNumber > 0 ? "背番号 " + d.UniformNumber : "",
            }).ToList();
    }
}
