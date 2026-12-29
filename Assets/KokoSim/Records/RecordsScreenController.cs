using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;      // TournamentHistory / SchoolRecord / BestResult / PrefectureNames
using KokoSim.Engine.Season;      // TournamentKind
using KokoSim.Engine.Stats;       // RecordRoom / RecordCategory
using KokoSim.Unity.Components;   // 部品辞書（SegTabs / RecordCell / EmptyState）
using KokoSim.Unity.MatchResult;  // 過去の試合の結果画面
using KokoSim.Unity.Shell;        // GameSession / RosterService / WeekAdvance
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Records
{
    /// <summary>
    /// 記録画面（設計書06 §3.9・issue #600）。キャリア画面（#586・主語＝監督）と対になり、年度別の大会結果と
    /// 個人記録を出す。<b>歴代大会は監督の歴代</b>（転任をまたいで積まれる）なので、各行に当時の赴任校を併記する
    /// （issue #1261）。個人記録は今の赴任先の成績だけ（前任校の選手の成績は <c>PlayerStatStore.ClosedSchools</c> へ区切る・#1112）。
    ///
    /// <para>監督決定のC案＝画面内タブ（<see cref="UiComponents.SegTabs"/>）で［歴代大会］［個人記録］［戦績］の3つを
    /// 排他に切り替える。各ページが全幅を使えるので、個人記録は3位まで出す。</para>
    ///
    /// <para>表示専用＝ロジックを持たない（UI-BUILD-METHOD 大原則④）。順位付け・規定打席の判定は
    /// engine の <see cref="RecordRoom"/> が単一ソースで、ここで集計を書かない。</para>
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class RecordsScreenController : MonoBehaviour
    {
        /// <summary>各部門で出す順位の数（全幅タブなので3位まで置ける）。</summary>
        private const int TopCount = 3;

        private static readonly string[] PageLabels = { "歴代大会", "個人記録", "戦績" };
        public const int MatchesPage = 2;

        /// <summary>
        /// 次に開いたとき最初に出すタブ（-1＝既定）。過去の試合の結果画面から「閉じる」で戻るとき、
        /// 戦績タブへ戻すために使う（issue #1413）。一度きり。
        /// </summary>
        public static int ReturnPage = -1;
        private static readonly string[] ScopeLabels = { "通算", "シーズン" };

        private VisualElement _root;

        // タブの選択状態は画面が持つ（部品は状態を持たない）。週送りや再表示では保たれる。
        private int _page;
        private int _scope;

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;
            if (ReturnPage >= 0) { _page = ReturnPage; ReturnPage = -1; }

            // 全タブ共通の進週処理へ集約（issue #134: 大会モード中はホームへ回送して日送りへ引き継ぐ）。
            var advance = _root.Q<Button>("advance");
            if (advance != null) advance.clicked += () => WeekAdvance.FromSideScreen(Render);

            Render();
        }

        private void Render()
        {
            RenderTopBar();
            RenderIdentity();
            RenderTabs();

            RenderTournamentHistory();
            RenderSchoolSummary(GameSession.Current.ManagerRecordToShow());
            RenderPersonalRecords();
            RenderMatches();

            Show("rc-page-tournaments", _page == 0);
            Show("rc-page-records", _page == 1);
            Show("rc-page-matches", _page == MatchesPage);
        }

        /// <summary>共通トップバーの動的値（週・メーター・自校の総合ランク）を埋める。他画面と同じ単一ソース。</summary>
        private void RenderTopBar()
        {
            ScoreboardStrip.Fill(_root);
            TopBarMeters.Fill(_root);
            var rank = _root.Q<VisualElement>("team-rank");
            if (rank == null) return;
            rank.Clear();
            rank.Add(UiComponents.RankChipLegacy(TeamOverall.GradeOf(RosterService.Active)));
        }

        private void RenderIdentity()
        {
            SetText("rc-school", NationService.ManagerSchoolDisplayName);
            SetText("rc-pref", NationService.PrefectureName(NationService.PrefectureId));
        }

        private void RenderTabs()
        {
            FillRows("rc-tabs", UiComponents.SegTabs(PageLabels, _page, i => { _page = i; Render(); }));
            FillRows("rc-scope-tabs", UiComponents.SegTabs(ScopeLabels, _scope, i => { _scope = i; Render(); }));
        }

        // ── 歴代大会結果 ─────────────────────────────────────────

        /// <summary>
        /// 年度別の到達ラウンドと優勝校。新しい年が上（直近ほど話題になる）＝同じ年度でも後の大会ほど上（秋が夏より上）。
        /// 積んだ順は古い順なので、ここで反転する。
        /// </summary>
        private void RenderTournamentHistory()
        {
            var entries = GameSession.Current.History.Entries
                .Select((e, i) => (Entry: e, Index: i))
                .OrderByDescending(x => x.Index)
                .Select(x => x.Entry)
                .ToList();

            var rows = new List<VisualElement>();
            foreach (var e in entries)
            {
                var row = new VisualElement();
                row.AddToClassList("rc-th");
                if (e.ManagerIsChampion) row.AddToClassList("rc-th--own");

                row.Add(Cell(SeasonClock.TournamentCalendarYear(e.Kind, e.Year).ToString(), "rc-th__year", numeric: true));
                // この記録は監督の歴代＝その年度に率いていた学校を添える（転任後も前任校の大会が今の学校のものに見えない・issue #1261）。
                var schoolAtYear = SchoolNameFor(e.Kind, e.Year);
                row.Add(Cell(schoolAtYear, "rc-th__school", display: true));
                row.Add(Cell(CupName(e), "rc-th__cup"));

                // 優勝の年は行の面で示す（.rc-th--own）。文字色は足さない＝アクセントを増やさない（UI原則②）。
                var result = Cell(TournamentResultLabel.For(e), "rc-th__res");
                result.AddToClassList("f-body-bd");
                row.Add(result);

                var hasChampion = !string.IsNullOrEmpty(e.ChampionName);
                // 優勝校は記録した時点の名前を持っている＝改名（issue #946）は ID から今の名前へ引き直す。
                // 自校の優勝（ID -1）は今の自校名でなく、その年に率いていた学校の名前（転任後も前任校のまま・issue #2582）。
                var champName = !hasChampion ? "―"
                    : e.ManagerIsChampion ? schoolAtYear
                    : NationService.DisplayName(e.ChampionId, e.ChampionName);
                var champ = Cell(champName,
                    "rc-th__champ", display: true);
                if (!hasChampion) champ.AddToClassList("rc-th__champ--none");
                row.Add(champ);

                rows.Add(row);
            }

            FillRows("rc-th-rows", rows.ToArray());

            // 空のときは見出し行ごと伏せる（空の表を残さない）。
            var has = rows.Count > 0;
            Show("rc-th-head", has);
            SetText("rc-th-sub", has ? rows.Count + "大会" : "");
            FillRows("rc-th-empty", has
                ? new VisualElement[0]
                : new[] { UiComponents.EmptyState("まだ大会を終えていない。", "大会が終わるたびに1行ずつ増える。") });
        }

        /// <summary>
        /// 大会名（「夏 神奈川」）。県は<b>その大会当時の本拠県</b>（<see cref="TournamentHistoryEntry.PrefectureId"/>・
        /// issue #1112）から引く＝転任で県を跨いでも過去の大会名は書き換わらない。-1（不明＝issue #1112 より
        /// 前のセーブ）だけ「いまの本拠県」へフォールバックする。
        /// </summary>
        private static string CupName(TournamentHistoryEntry e)
            => TournamentKindNames.IsPrefectural(e.Kind)
                ? TournamentKindNames.Of(e.Kind) + " " +
                  PrefectureNames.ShortOf(TournamentHistoryPrefecture.Resolve(
                      e, GameSession.Current.PostingHistory.Closed.Count > 0, NationService.PrefectureId))
                : TournamentKindNames.Of(e.Kind);

        // ── 戦績（自校の公式戦1試合ごと・issue #1413） ──────────────────

        /// <summary>
        /// 年ごとの見出しの下に日付順（積んだ順＝試合順）。新しい年が上。行を押すと試合結果画面が開き、
        /// 閉じると戦績タブへ戻る。詳細の無い行（スコアだけ）は押せない。
        /// 主語は監督＝転任をまたいだ全公式戦（台帳は監督が率いた試合だけを積む）。各行にその年度に率いていた学校を
        /// 添える（［歴代大会］と同じ作法・issue #1500）。
        /// </summary>
        private void RenderMatches()
        {
            var records = GameSession.Current.MatchHistory.Records.ToList();

            var rows = new List<VisualElement>();
            foreach (var year in records
                .GroupBy(r => SeasonClock.TournamentCalendarYear(r.Kind, r.Year))
                .OrderByDescending(g => g.Key))
            {
                rows.Add(Cell(year.Key + "年", "rc-mt__year", numeric: true));
                foreach (var r in year) rows.Add(MatchRow(r));
            }

            FillRows("rc-mt-rows", rows.ToArray());

            var has = records.Count > 0;
            Show("rc-mt-head", has);
            SetText("rc-mt-sub", has ? records.Count + "試合" : "");
            FillRows("rc-mt-empty", has
                ? new VisualElement[0]
                : new[] { UiComponents.EmptyState("まだ公式戦をしていない。", "試合を終えるたびに1行ずつ増える。") });
        }

        /// <summary>その大会を戦った学校の校名。センバツだけ、開幕前に転任した年度は新しい学校（issue #2929）。</summary>
        private static string SchoolNameFor(TournamentKind kind, int year)
            => kind == TournamentKind.SenbatsuKoshien
                ? GameSession.Current.PostingHistory.SchoolNameAtSenbatsu(year, NationService.ManagerSchoolDisplayName)
                : GameSession.Current.PostingHistory.SchoolNameAt(year, NationService.ManagerSchoolDisplayName);

        private VisualElement MatchRow(MatchRecord r)
        {
            var row = new VisualElement();
            row.AddToClassList("rc-mt");

            row.Add(Cell(r.Month > 0 ? r.Month + "月" + r.Day + "日" : "―", "rc-mt__date", numeric: true));
            row.Add(Cell(SchoolNameFor(r.Kind, r.Year),
                "rc-mt__school", display: true));
            row.Add(Cell(TournamentKindNames.Of(r.Kind) + " " + r.RoundName, "rc-mt__cup"));
            // 相手校は記録した時点の名前を持っている＝改名（issue #946）は ID から今の名前へ引き直す。
            row.Add(Cell(NationService.DisplayName(r.OpponentId, r.OpponentName), "rc-mt__opp", display: true));
            var score = Cell(r.OwnRuns + "-" + r.OpponentRuns, "rc-mt__score");
            score.AddToClassList("f-num-bd");
            row.Add(score);
            var res = Cell(r.Won ? "勝" : r.Lost ? "敗" : "分", "rc-mt__res");
            res.AddToClassList(r.Won ? "f-body-bd" : "f-minor");
            if (!r.Won) res.AddToClassList("rc-mt__res--dim");
            row.Add(res);

            if (r.HasDetail)
            {
                row.AddToClassList("rc-mt--open");
                var record = r;
                row.RegisterCallback<ClickEvent>(_ => MatchResultController.ShowPast(record, () =>
                {
                    ReturnPage = MatchesPage;
                    ScreenRouter.Instance?.ShowDeferred("RecordsScreen");
                }));
            }
            return row;
        }

        // ── 監督の通算 ───────────────────────────────────────────

        /// <summary>
        /// 監督の通算戦績。<b>新しい集計を作らず</b> <see cref="SchoolRecordBook"/> をそのまま読む。
        /// 自校バケットは転任をまたいで単一（校ID固定）なので、前任校の戦績も含む＝「監督の通算」（issue #1261・
        /// 歴代大会を監督の歴代としたのと揃える）。
        /// </summary>
        private void RenderSchoolSummary(SchoolRecord r)
        {
            var games = r.OfficialWins + r.OfficialLosses;
            var pct = games > 0 ? RecordRoom.Rate3((double)r.OfficialWins / games) : "―";
            var koGames = r.KoshienWins + r.KoshienLosses;

            FillRows("rc-summary",
                SummaryRow("公式戦", r.OfficialWins + "勝 " + r.OfficialLosses + "敗", games > 0),
                SummaryRow("勝率", pct, games > 0),
                SummaryRow(KokoSim.Engine.Season.DisplayNames.Current.Koshien + "出場",
                    "夏" + r.SummerAppearances + "回・春" + r.SpringAppearances + "回",
                    r.TotalAppearances > 0),
                SummaryRow("直近の" + KokoSim.Engine.Season.DisplayNames.Current.Koshien,
                    LastKoshienValue(r), !string.IsNullOrEmpty(r.SummerAppearanceLabel) || !string.IsNullOrEmpty(r.SpringAppearanceLabel)),
                SummaryRow(KokoSim.Engine.Season.DisplayNames.Current.Koshien + "成績", r.KoshienWins + "勝 " + r.KoshienLosses + "敗", koGames > 0),
                SummaryRow("最高成績", BestResultLabel(r.BestResult), r.BestResult != BestResult.None));
        }

        /// <summary>
        /// 「直近の甲子園」の値。夏と春のうち新しい出場を、先頭に「夏」「春」を付けて出す（同じ年なら夏が後）。
        /// どちらも無ければ「―」（#3094: 春だけ出た学校で「―」になっていた）。
        /// </summary>
        public static string LastKoshienValue(SchoolRecord r)
        {
            var summer = r.SummerAppearanceLabel;
            var spring = r.SpringAppearanceLabel;
            var hasS = !string.IsNullOrEmpty(summer);
            var hasP = !string.IsNullOrEmpty(spring);
            if (!hasS && !hasP) return "―";
            if (hasS && !hasP) return "夏 " + summer;
            if (!hasS) return "春 " + spring;
            // 夏の甲子園は春（センバツ）より後の開催＝同じ年なら夏が新しい。
            var springNewer = (r.LastSpringYear ?? int.MinValue) > (r.LastSummerYear ?? int.MinValue);
            return springNewer ? "春 " + spring : "夏 " + summer;
        }

        /// <summary>通算の1行。記録が無い欄は脇役の文字にする（UI原則⑥「有るものだけが目に入る」）。</summary>
        private static VisualElement SummaryRow(string key, string value, bool has)
        {
            var row = new VisualElement();
            row.AddToClassList("rc-sum");
            var k = new Label(key);
            k.AddToClassList("rc-sum__k");
            row.Add(k);
            var v = new Label(value);
            v.AddToClassList("rc-sum__v");
            v.AddToClassList(has ? "f-num-bd" : "f-minor");
            if (!has) v.AddToClassList("rc-sum__v--none");
            row.Add(v);
            return row;
        }

        private static string BestResultLabel(BestResult b)
        {
            switch (b)
            {
                case BestResult.Champion: return "全国優勝";
                case BestResult.RunnerUp: return "準優勝";
                case BestResult.RoundOf4: return "ベスト4";
                case BestResult.RoundOf8: return "ベスト8";
                case BestResult.Appearance: return "出場";
                default: return "―";
            }
        }

        // ── 校歴代 個人記録 ───────────────────────────────────────

        /// <summary>
        /// 部門ごとの上位3件。通算は今の赴任先の学校の通算（練習試合を含む全試合。転任で入れ替わる）、シーズンは
        /// 大会別アーカイブを「選手×学年」＝1シーズンへ畳んだもの（<see cref="RecordRoom"/>）。
        /// </summary>
        private void RenderPersonalRecords()
        {
            var store = GameSession.Current.Stats;
            var career = _scope == 0;
            var candidates = career
                ? RecordRoom.CareerCandidates(store.Career)
                : RecordRoom.SeasonCandidates(store.Archive);

            var names = NameIndex();
            var rows = new List<VisualElement>();
            var any = false;

            rows.Add(SectionLabel("打撃"));
            foreach (var c in RecordRoom.BattingCategories)
                any |= AddCategoryRow(rows, candidates, c, names, career);

            rows.Add(SectionLabel("投手"));
            foreach (var c in RecordRoom.PitchingCategories)
                any |= AddCategoryRow(rows, candidates, c, names, career);

            FillRows("rc-rr-rows", any ? rows.ToArray() : new VisualElement[0]);
            SetText("rc-rr-sub", career ? "練習試合を含む通算" : "1シーズン（学年ごと）");
            FillRows("rc-rr-empty", any
                ? new VisualElement[0]
                : new[] { UiComponents.EmptyState(
                    career ? "まだ試合をしていない。" : "まだ大会を終えていない。",
                    "規定打席・規定投球回に届いた選手から載る。") });
        }

        /// <summary>1部門ぶんの行を積み、1件でも載ったかを返す。</summary>
        private bool AddCategoryRow(List<VisualElement> rows, IReadOnlyList<RecordCandidate> candidates,
            RecordCategory category, IReadOnlyDictionary<int, string> names, bool career)
        {
            var top = RecordRoom.Top(candidates, category, TopCount);

            var row = new VisualElement();
            row.AddToClassList("rc-rr");
            row.Add(Cell(RecordRoom.LabelOf(category), "rc-rr__cat"));

            for (var i = 0; i < TopCount; i++)
            {
                if (i >= top.Count) { row.Add(UiComponents.RecordCell(null)); continue; }
                var e = top[i];
                row.Add(UiComponents.RecordCell(new UiComponents.RecordCellData
                {
                    Value = e.Display,
                    Name = names.TryGetValue(e.PlayerId, out var n) ? n : "―",
                    // 通算記録は特定の年に紐づかないので年を出さない（シーズン記録だけが年を持つ）。
                    Year = career || e.Year <= 0 ? null : CalendarYear(e.Year).ToString(),
                }));
            }

            rows.Add(row);
            return top.Count > 0;
        }

        private static VisualElement SectionLabel(string text)
        {
            var label = new Label(text);
            label.AddToClassList("rc-rr__section");
            return label;
        }

        /// <summary>成績の帰属キー（DevelopingPlayer.Id）→ 表示名。卒業生も引ける（issue #535）。</summary>
        private static IReadOnlyDictionary<int, string> NameIndex()
        {
            var map = new Dictionary<int, string>();
            foreach (var p in RosterService.Roster) map[p.Id] = p.Name;
            foreach (var e in RosterService.Graduated.Entries) map[e.Id] = e.Name;
            return map;
        }

        // ── 共通 ────────────────────────────────────────────────

        /// <summary>
        /// 年度（YearIndex）→ 暦年。engine は暦の起点を持たない（不変条件#3）ので、
        /// 変換は Unity 側の <see cref="SeasonClock"/> に集約する。シーズン記録は年度の開始の暦年で出し、翌年3月のセンバツも同じ年度に含める。
        /// </summary>
        private static int CalendarYear(int yearIndex) => SeasonClock.SeasonBaseYear + (yearIndex - 1);

        private static Label Cell(string text, string cls, bool numeric = false, bool display = false)
        {
            var label = new Label(text);
            label.AddToClassList(cls);
            if (numeric) label.AddToClassList("f-num");
            if (display) label.AddToClassList("f-display");   // 校名は明朝（書体3役）
            return label;
        }

        private void FillRows(string hostName, params VisualElement[] rows)
        {
            var host = _root.Q<VisualElement>(hostName);
            if (host == null) return;
            host.Clear();
            foreach (var row in rows) host.Add(row);
        }

        private void SetText(string name, string text)
        {
            var label = _root.Q<Label>(name);
            if (label != null) label.text = text;
        }

        private void Show(string name, bool visible)
        {
            var el = _root.Q<VisualElement>(name);
            if (el != null) el.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
