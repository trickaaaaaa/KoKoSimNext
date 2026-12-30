using System.Linq;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;
using KokoSim.Unity.Components; // 部品辞書（RankChip / AbilityRow）

namespace KokoSim.Unity.Tournament
{
    /// <summary>
    /// 大会・全国の画面（設計書06 §3.5・2026-12-30 オーナー決定「大会の一年」）。UIDocument（TournamentPreview.uxml）に
    /// 5つの面を持ち、画面内で切り替える（新規シーンGameObjectを作らない）。
    ///   1. 大会の一年: 大会の無い時期。1年の大会・前の大会のベスト8・県内の強い学校・勢力図
    ///   2. トーナメント表: 大会中の既定。左に次の相手と優勝候補、右に表（地区予選のリーグ戦は順位表）
    ///   3. 大会展望: 優勝争いの構図＋注目選手＋出場校
    ///   4. 学校の詳細: 校名を押すと開く（6角形・注目の2人・登録メンバー）。大会の無い時期も開ける
    ///   5. 勢力図: 大会中に大きく見る面（大会の無い時期は 1 の中に出ている）
    /// 状態は <see cref="TournamentHubState"/>、組み立ては <see cref="TournamentHubBoard"/>。大会展望の中身は
    /// <see cref="TournamentPreviewState"/>。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class TournamentPreviewController : MonoBehaviour
    {
        private VisualElement _root;
        private VisualElement _band, _yearView, _bracketView, _previewView, _detailView, _mapView;
        private PowerMapPanel _yearMap, _powerMap;
        private TournamentHubState _state;

        /// <summary>面の切替。大会が無い時期の <see cref="Home"/> は「大会の一年」、大会中は「トーナメント表」。</summary>
        private enum ViewMode { Home, Preview, Detail, Map }
        private ViewMode _mode;
        private ViewMode _before;     // 学校の詳細を開く前の面（戻る先）
        private int? _detailSchool;   // Detail 表示中の学校ID

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;
            _band = _root.Q<VisualElement>("tn-band");
            _yearView = _root.Q<VisualElement>("tn-view-year");
            _bracketView = _root.Q<VisualElement>("tp-view-bracket");
            _previewView = _root.Q<VisualElement>("tp-view-preview");
            _detailView = _root.Q<VisualElement>("tp-view-detail");
            _mapView = _root.Q<VisualElement>("tp-view-map");
            _yearMap = new PowerMapPanel(_root.Q<VisualElement>("tn-year-map"), _root.Q<VisualElement>("tn-year-map-legend"));
            _powerMap = new PowerMapPanel(_root.Q<VisualElement>("tp-map"), _root.Q<VisualElement>("tp-map-legend"));

            // 画面を開き直すたび、初めの面から始める（大会の現況が最初に目に入る）。
            _state = new TournamentHubState();
            _mode = _before = ViewMode.Home;
            _savedBracketScroll = null;   // 開き直したら自校へ合わせ直す（描き直しでは見ていた位置を保つ）

            var export = _root.Q<Button>("tp-export-html");
            if (export != null) export.clicked += ExportPamphlet;

            // 共通トップバーの「今週を進める」で共有週を進める（全タブ共通の進週処理へ集約, issue #134）。
            var advance = _root.Q<Button>("advance");
            if (advance != null) advance.clicked += () => WeekAdvance.FromSideScreen(Render);

            // 樹形図のラウンド名帯を縦スクロールに追従させる（横は列と一緒に動く）。
            var brk = _root.Q<ScrollView>("tp-bracket-scroll");
            if (brk != null)
            {
                brk.verticalScroller.valueChanged -= SyncBracketHead;
                brk.verticalScroller.valueChanged += SyncBracketHead;
                brk.contentViewport.RegisterCallback<GeometryChangedEvent>(e =>
                {
                    if (_shownBracket == null || e.newRect.width < 1f || Mathf.Abs(e.newRect.width - _fittedWidth) < 1f) return;
                    RenderBracketTree(_shownBracket);
                });
            }

            Render();
        }

        /// <summary>ビューを明示的に切り替える（スクショ・自動検証用。通常は帯の切り替えから遷移する）。</summary>
        public void ShowPreviewView(bool preview) => Switch(preview ? ViewMode.Preview : ViewMode.Home);

        /// <summary>勢力図を明示的に開く（スクショ・自動検証用。通常は帯の「勢力図」から遷移する）。</summary>
        public void ShowPowerMapView() => Switch(ViewMode.Map);

        /// <summary>学校の詳細を開く（校名を押したとき・スクショ・自動検証用）。</summary>
        public void ShowSchoolDetail(int schoolId)
        {
            if (_mode != ViewMode.Detail) _before = _mode;
            _detailSchool = schoolId;
            Switch(ViewMode.Detail);
        }

        private void Switch(ViewMode mode)
        {
            RememberBracketScroll();
            _mode = mode;
            Render();
        }

        // トーナメント表を、いまの欄の幅に合わせて組んだもの（幅が変わったら組み直す）
        private TournamentBracketView _shownBracket;
        private float _fittedWidth = float.NaN;
        private const float BracketPadding = 24f;   // .brk-tree の左右の余白

        /// <summary>樹形図を描き直す直前に見ていたスクロール位置。null＝まだ自校へ合わせていない（初回）。</summary>
        private Vector2? _savedBracketScroll;

        private void Render()
        {
            RememberBracketScroll();
            // 表示する大会は GameSession が決める（対話中の大会 or 自校が出ていない甲子園）。
            // 画面側で2種類を分岐しない＝「観るだけの甲子園」でも展望と樹形図がそのまま出る。
            var display = GameSession.Current.Display;
            var open = display != null;
            // 大会が終わったら、大会中だけの面から「大会の一年」へ戻る
            if (!open && _mode is ViewMode.Preview or ViewMode.Map) _mode = ViewMode.Home;

            RenderTopBar();

            // 開けない学校（出場校の表から消えたなど）は、開く前の面へ戻す
            var page = _mode == ViewMode.Detail && _detailSchool is int id ? TournamentHubState.BuildSchool(id) : null;
            if (_mode == ViewMode.Detail && page == null) _mode = _before == ViewMode.Detail ? ViewMode.Home : _before;

            Show(_yearView, !open && _mode == ViewMode.Home);
            Show(_bracketView, open && _mode == ViewMode.Home);
            Show(_previewView, open && _mode == ViewMode.Preview);
            Show(_detailView, _mode == ViewMode.Detail);
            Show(_mapView, open && _mode == ViewMode.Map);

            if (open) RenderLive(display);
            else RenderYear();
            if (page != null) TournamentHubBoard.FillSchool(_detailView, page, () => Switch(_before), MemberRow, MemberHeader());
        }

        // ===== 大会の一年（大会の無い時期） =====

        private void RenderYear()
        {
            var v = _state.BuildYear();
            TournamentHubBoard.FillBand(_band, v);
            if (_mode != ViewMode.Home) return;
            TournamentHubBoard.FillYear(_yearView, v, kind => { _state.Select(kind); Render(); }, ShowSchoolDetail);
            _yearMap.Refresh();
        }

        // ===== 大会中 =====

        private void RenderLive(TournamentDisplay display)
        {
            var bracket = NationService.DisplayBracket(display.Runner.BuildBracketView());
            var v = _state.BuildLive(display, bracket);
            TournamentHubBoard.FillBand(_band, v, new (string, string, bool, System.Action)[]
            {
                ("tp-back", v.IsLeague ? "順位表" : "トーナメント表", _mode == ViewMode.Home, () => Switch(ViewMode.Home)),
                ("tp-go-preview", "大会展望", _mode == ViewMode.Preview, () => Switch(ViewMode.Preview)),
                ("tp-go-map", "勢力図", _mode == ViewMode.Map, () => Switch(ViewMode.Map)),
            });
            switch (_mode)
            {
                case ViewMode.Preview: RenderPreview(); break;
                case ViewMode.Map: _powerMap.Refresh(); break;
                case ViewMode.Home:
                    TournamentHubBoard.FillSide(_root.Q<VisualElement>("tn-side"), v, ShowSchoolDetail);
                    // 地区予選のブロックリーグ戦（issue #772）は、トーナメント表の代わりに順位表
                    var league = display.Runner as BlockLeagueRunner;
                    Show(_root.Q<VisualElement>("tp-bracket-scroll"), league == null);
                    Show(_root.Q<VisualElement>("tn-league-scroll"), league != null);
                    _shownBracket = null;
                    if (league != null) RenderLeague(league, display.Kind);
                    else RenderBracketTree(bracket);
                    break;
            }
        }

        private static void Show(VisualElement e, bool visible)
        {
            if (e != null) e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>
        /// 共通トップバー（Components/TopBar.uxml）の動的値を埋める。週は全画面共有の GameClock、
        /// 総合ランクは共有ロスター由来の TeamOverall を単一ソースとして引く（選手/メンバー/練習画面と同じ）。
        /// 部費・名声は TopBarMeters.Fill が実際の値を入れる。信頼度は画面から外れている（#1603）。
        /// </summary>
        private void RenderTopBar()
        {
            KokoSim.Unity.Components.ScoreboardStrip.Fill(_root);
            TopBarMeters.Fill(_root);   // 部費残高・名声（ManagerService 単一ソース）

            var rank = _root.Q<VisualElement>("team-rank");
            if (rank == null) return;
            rank.Clear();
            var grade = TeamOverall.GradeOf(RosterService.Active);
            rank.Add(UiComponents.RankChipLegacy(grade));
        }

        // ===== ブロック順位表（地区予選のリーグ戦・issue #772・A案） =====

        /// <summary>
        /// 左に自校のブロック（順位表＋自校の日程）、右に同じ地区の他ブロックの小さな順位表を縦に並べる。
        /// 中身は engine の <see cref="BlockLeagueRunner.BuildBlockViews"/> をそのまま表に写すだけ（順位は engine が決める）。
        /// </summary>
        private void RenderLeague(BlockLeagueRunner league, TournamentKind kind)
        {
            var host = _root.Q<VisualElement>("tp-league");
            if (host == null) return;
            host.Clear();

            var main = new VisualElement();
            main.AddToClassList("lg-main");
            var side = new VisualElement();
            side.AddToClassList("lg-side");
            host.Add(main);
            host.Add(side);

            var views = league.BuildBlockViews();
            var district = DistrictPlanProvider.DistrictTitleName(NationService.PrefectureId, NationService.DistrictId ?? 0);
            foreach (var v in views)
            {
                if (v.IsManagerBlock)
                {
                    main.Add(LeagueCard(BlockTitle(v.Block), district, StandingsTable(v, compact: false), tight: false));
                    var sched = LeagueCard("自校の日程", null, ScheduleTable(v, kind, league), tight: false);
                    sched.AddToClassList("lg-sec");
                    main.Add(sched);
                }
                else
                {
                    side.Add(LeagueCard(BlockTitle(v.Block), null, StandingsTable(v, compact: true), tight: true));
                }
            }
        }

        private static string DateLabel(TournamentKind kind, int day)
        {
            var (month, d) = GameSession.Current.DateOf(kind, day);
            return month + "月" + d + "日";
        }

        private static string BlockTitle(int block) => "第" + (block + 1) + "ブロック";

        /// <summary>部品辞書の <c>.card</c>（塗り見出し帯＋本文）で包む。</summary>
        private static VisualElement LeagueCard(string title, string sub, VisualElement body, bool tight)
        {
            var card = new VisualElement();
            card.AddToClassList("card");
            var hd = new VisualElement();
            hd.AddToClassList("card__hd");
            if (tight) hd.AddToClassList("card__hd--tight");
            var t = new Label(title);
            t.AddToClassList("card__hd-title");
            t.AddToClassList("f-display");
            hd.Add(t);
            if (!string.IsNullOrEmpty(sub))
            {
                var s = new Label(sub);
                s.AddToClassList("card__hd-sub");
                hd.Add(s);
            }
            card.Add(hd);
            var b = new VisualElement();
            b.AddToClassList("card__body");
            b.Add(body);
            card.Add(b);
            return card;
        }

        /// <summary>順位表。compact＝他ブロック用（順・学校・勝・敗だけ）。進出圏は試合が始まってから示す。</summary>
        private static VisualElement StandingsTable(LeagueBlockView v, bool compact)
        {
            var table = new VisualElement();
            var started = System.Linq.Enumerable.Any(v.Games, g => g.Played);
            table.Add(compact
                ? UiComponents.BoxRow(new[] { ("順", "mark"), ("学校", "name"), ("勝", "num"), ("敗", "num") }, header: true)
                : UiComponents.BoxRow(new[] { ("順", "mark"), ("学校", "name"), ("勝", "num"), ("敗", "num"), ("得失", "num"), ("", "pos") }, header: true));
            foreach (var s in v.Standings)
            {
                var margin = s.RunMargin > 0 ? "+" + s.RunMargin : s.RunMargin.ToString();
                var row = compact
                    ? UiComponents.BoxRow(new[] { (s.Rank.ToString(), "mark"), (s.SchoolName, "name"), (s.Wins.ToString(), "num"), (s.Losses.ToString(), "num") })
                    : UiComponents.BoxRow(new[]
                    {
                        (s.Rank.ToString(), "mark"), (s.SchoolName, "name"), (s.Wins.ToString(), "num"), (s.Losses.ToString(), "num"),
                        (margin, "num"), (started && s.InQualifyingPlace ? "進出圏" : "", "pos"),
                    });
                if (s.IsManager) row.AddToClassList("bs-row--mine");
                MinchoNameCell(row);
                table.Add(row);
            }
            UiComponents.BoxTable(table);
            return table;
        }

        /// <summary>自校の日程（月日・相手・スコア・勝敗）。未消化の最初の試合に「次戦」。</summary>
        private static VisualElement ScheduleTable(LeagueBlockView v, TournamentKind kind, BlockLeagueRunner league)
        {
            var table = new VisualElement();
            table.Add(UiComponents.BoxRow(new[] { ("月日", "date"), ("相手", "name"), ("スコア", "avg"), ("", "pos") }, header: true));
            var nextMarked = false;
            foreach (var g in v.Games)
            {
                if (!g.InvolvesManager) continue;
                var mgrIsA = v.Standings.Any(s => s.IsManager && s.SchoolId == g.AId);
                var opp = mgrIsA ? g.BName : g.AName;
                var my = mgrIsA ? g.AScore : g.BScore;
                var their = mgrIsA ? g.BScore : g.AScore;
                string mark;
                if (g.Played) mark = my > their ? "○" : "●";
                else if (!nextMarked && !league.Finished) { mark = "次戦"; nextMarked = true; }
                else mark = "";
                var row = UiComponents.BoxRow(new[]
                {
                    (DateLabel(kind, g.MatchDay), "date"),
                    (opp, "name"),
                    (g.Played ? my + "-" + their : "", "avg"),
                    (mark, "pos"),
                });
                MinchoNameCell(row);
                table.Add(row);
            }
            UiComponents.BoxTable(table);
            return table;
        }

        /// <summary>校名セルは太明朝（書体3役ルール）。BoxRow は列種別しか付けないので、名前列にだけ足す。</summary>
        private static void MinchoNameCell(VisualElement row)
            => row.Query<Label>(className: "bs-cell--name").ForEach(l => { if (!string.IsNullOrEmpty(l.text) && l.text != "学校" && l.text != "相手") l.AddToClassList("f-display"); });

        // ===== 樹形図（新聞型トーナメント表・issue #645） =====

        /// <summary>
        /// 新聞型トーナメント表を描く。校名は1回戦の端にだけ置き、勝ち上がりは線の太さで表す。
        /// 甲子園ブラケット風に左右2ブロックへ割り、決勝を中央で向き合わせる（#188 の配置を維持）。
        /// 座標は engine の <see cref="NewspaperBracketLayout"/>、描画は <see cref="NewspaperBracketElement"/>。
        /// 初期表示は自校の最新の試合の位置を中央に置く。
        /// </summary>
        private void RenderBracketTree(TournamentBracketView view)
        {
            var host = _root.Q<VisualElement>("tp-bracket");
            var head = _root.Q<VisualElement>("tp-bracket-head");
            if (host == null || head == null) return;
            host.Clear();
            head.Clear();

            // 開いた直後は幅がまだ決まっていない（NaN）。決まったら GeometryChangedEvent で描き直す
            _shownBracket = view;
            _fittedWidth = _root.Q<ScrollView>("tp-bracket-scroll")?.contentViewport.layout.width ?? float.NaN;
            var metrics = NewspaperBracketElement.MetricsFor(view, _fittedWidth - BracketPadding);
            var bracket = NewspaperBracketLayout.Build(view, metrics);
            if (bracket.Leaves.Count == 0)
            {
                host.Add(Note("トーナメント表はまだ組まれていません。"));
                return;
            }

            var paper = new NewspaperBracketElement(bracket, ShowSchoolDetail, TournamentPreviewState.BracketTierLookup());
            host.Add(paper);
            head.Add(NewspaperBracketElement.BuildHead(bracket, metrics));

            var scroll = _root.Q<ScrollView>("tp-bracket-scroll");
            if (scroll == null || paper.FocusMarker == null) return;
            // 初回だけ自校を中央へ。校別詳細から戻る・週送りの描き直しは見ていた位置へ戻す。
            PlaceScroll(scroll, paper.FocusMarker, _savedBracketScroll);
        }

        /// <summary>樹形図が見えているあいだに、いまのスクロール位置を控える（校別詳細へ移る・週送りで描き直す前）。</summary>
        private void RememberBracketScroll()
        {
            var scroll = _root.Q<ScrollView>("tp-bracket-scroll");
            if (scroll == null || _bracketView == null) return;
            if (_bracketView.resolvedStyle.display == DisplayStyle.None) return;
            // レイアウト前の幅は NaN（NaN < 1f は false）＝ !(x >= 1f) で弾く。弾かないと (0,0) を控えて自校中央に置く式を通らない（#2936）
            if (!(scroll.contentViewport.layout.width >= 1f) || !(scroll.contentContainer.layout.width >= 1f)) return;
            _savedBracketScroll = scroll.scrollOffset;
        }

        /// <summary>ラウンド名帯を縦スクロール量ぶん下げて、ビューポート上端に貼り付ける。</summary>
        private void SyncBracketHead(float offsetY)
        {
            var head = _root.Q<VisualElement>("tp-bracket-head");
            if (head != null) head.style.top = offsetY;
        }

        /// <summary>
        /// 樹形図のスクロール位置を決める（レイアウト確定後に1回だけ）。<paramref name="restore"/> があればそこへ、
        /// 無ければ（初期表示）自校のカードをビューポート中央に置く。
        /// </summary>
        private void PlaceScroll(ScrollView scroll, VisualElement target, Vector2? restore)
        {
            EventCallback<GeometryChangedEvent> cb = null;
            cb = _ =>
            {
                target.UnregisterCallback(cb);
                var view = scroll.contentViewport.layout.size;
                var content = scroll.contentContainer.layout.size;
                var pos = target.ChangeCoordinatesTo(scroll.contentContainer, Vector2.zero);
                var wanted = restore ?? new Vector2(
                    pos.x + target.layout.width * 0.5f - view.x * 0.5f,
                    pos.y + target.layout.height * 0.5f - view.y * 0.5f);
                scroll.scrollOffset = new Vector2(
                    Mathf.Clamp(wanted.x, 0f, Mathf.Max(0f, content.x - view.x)),
                    Mathf.Clamp(wanted.y, 0f, Mathf.Max(0f, content.y - view.y)));
                SyncBracketHead(scroll.scrollOffset.y);
                // ScrollView がスクロール量を次のレイアウトで丸め直すことがある（値変更イベントは来ない）。
                // 1フレーム後にもう一度合わせ、段名帯の上に中身の端が覗かないようにする。
                scroll.schedule.Execute(() => SyncBracketHead(scroll.scrollOffset.y));
            };
            target.RegisterCallback(cb);
        }

        private static Label Note(string text)
        {
            var l = new Label(text);
            l.AddToClassList("tp-note");
            l.AddToClassList("f-minor");
            return l;
        }

        // ===== ビュー2: 大会展望 =====

        private void RenderPreview()
        {
            // パンフレット書き出しはリーグ戦（地区予選・issue #772）でも出す（星取表版・issue #783）。体験版では出さない（issue #2299）。
            // 展望が組めないときも UXML 既定の表示のまま残さないよう、null 判定より前に決める（issue #2364）。
            Show(_root.Q<Button>("tp-export-html"), ShowsPamphletExport(KokoSim.Unity.Shell.DemoGate.Enabled));
            var v = new TournamentPreviewState().Build();
            if (v == null) return;

            SetText("tp-contenders-h", v.ContendersHeading);
            SetText("tp-lead", Kinsoku.Apply(v.Lead));

            Fill("tp-contenders", v.Contenders, BuildCard);
            Fill("tp-notables", v.Notables, BuildNotable);
            RenderEntrants(v.Entrants);
        }

        /// <summary>
        /// 大会展望の「HTMLで開く」を出すか（issue #2299）。書き出したパンフレットを file:// で開く作りで、ブラウザ版では
        /// 何も起きないため、体験版（ブラウザ版・Steam の体験版とも）では出さない。製品版は出す。
        /// </summary>
        internal static bool ShowsPamphletExport(bool demo) => !demo;

        /// <summary>
        /// 大会パンフレット（展望・トーナメント表・出場全校の登録メンバー）を HTML に書き出して既定ブラウザで開く
        /// （issue #645）。中身は純関数 <see cref="TournamentPamphletHtml.Render"/>、ここは書き出しと起動だけ。
        /// 同じ大会は上書き（persistentDataPath/previews/&lt;年&gt;-&lt;大会種別&gt;.html）。
        /// </summary>
        private void ExportPamphlet()
        {
            var v = new TournamentPreviewState().Build();
            var display = GameSession.Current.Display;
            if (v == null || display == null) return;   // 開催中でなければ何もしない（展望ビュー自体も出ない）

            string html;
            if (display.Runner is BlockLeagueRunner league)
            {
                // リーグ戦は樹形図の代わりに全ブロックの星取表。メンバー表は自校ブロックの学校だけ（issue #783）
                var blocks = league.BuildBlockViews();
                var tables = new System.Collections.Generic.List<LeagueCrossTableView>(blocks.Count);
                foreach (var b in blocks) tables.Add(LeagueCrossTable.Build(b));
                html = TournamentPamphletHtml.RenderLeague(v, tables, TournamentPreviewState.BuildLeaguePamphletSchools(blocks));
            }
            else
            {
                var bracket = NewspaperBracketLayout.Build(NationService.DisplayBracket(display.Runner.BuildBracketView()), TournamentPamphletHtml.Metrics);
                var schools = TournamentPreviewState.BuildPamphletSchools(v, bracket);
                html = TournamentPamphletHtml.Render(v, bracket, schools);
            }

            var dir = System.IO.Path.Combine(Application.persistentDataPath, "previews");
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, GameSession.Current.Year + "-" + display.Kind + ".html");
            System.IO.File.WriteAllText(path, html, new System.Text.UTF8Encoding(false));
            Application.OpenURL(TournamentPamphletHtml.FileUrl(path));
        }

        // ===== 出場校（甲子園。左＝49代表の名簿／右＝選んだ1校） =====

        private int? _entrantSchool;   // 右ペインに出している学校ID（null＝先頭を出す）
        private TournamentPreviewState.StatScope _entrantScope = TournamentPreviewState.StatScope.PrefQualifier;
        // 最後に成績の切替を決めた大会（種類と年）。替わったら既定へ戻す（issue #3013）。
        private (KokoSim.Engine.Season.TournamentKind Kind, int Year)? _entrantScopeTournament;

        /// <summary>
        /// 出場校の名簿を描く。県大会（Entrants が空）ではセクションごと出さない
        /// ＝「中身の無い見出しだけが残る」形にしない。
        /// </summary>
        private void RenderEntrants(System.Collections.Generic.List<TournamentPreviewState.EntrantRow> rows)
        {
            var section = _root.Q<VisualElement>("tp-entrants-section");
            Show(section, rows.Count > 0);
            if (rows.Count == 0) return;

            // 甲子園は「県の代表」だが、センバツは複数校が同じ地区から選ばれることもある選出枠＝「校」。
            var koshien = KokoSim.Unity.Shell.GameSession.Current.Display?.Kind
                == KokoSim.Engine.Season.TournamentKind.SummerKoshien;
            SetText("tp-entrants-h", "出場 " + rows.Count + (koshien ? "代表" : "校"));

            var head = _root.Q<VisualElement>("tp-ent-head");
            if (head != null)
            {
                head.Clear();
                head.Add(Cell("代表", "tp-ec--pref"));
                head.Add(Cell("校名", "tp-ec--name"));
                head.Add(Cell("総合", "tp-ec--rank"));
                if (rows[0].AppearanceLabel.Length > 0) head.Add(Cell("出場", "tp-ec--app"));
            }

            // 未選択・前回の選択が今年の出場校に居ない年は先頭（北の代表）を出す。
            if (_entrantSchool == null || !rows.Any(r => r.SchoolId == _entrantSchool))
                _entrantSchool = rows[0].SchoolId;

            var host = _root.Q<VisualElement>("tp-entrants");
            if (host != null)
            {
                host.Clear();
                foreach (var r in rows) host.Add(EntrantRow(r));
            }
            RenderEntrantDetail();
        }

        private VisualElement EntrantRow(TournamentPreviewState.EntrantRow r)
        {
            var row = new VisualElement();
            row.AddToClassList("tp-erow");
            if (r.IsManager) row.AddToClassList("tp-erow--own");
            if (r.SchoolId == _entrantSchool) row.AddToClassList("tp-erow--selected");

            row.Add(Cell(r.RegionName, "tp-ec--pref"));
            // 校名は明朝（書体3役ルール: 校名・人名は .f-display）。
            var name = Cell(r.SchoolName, "tp-ec--name");
            name.AddToClassList("f-display");
            if (r.IsCentury)
            {
                // 21世紀枠の印は校名の右（issue #1937）。校名の欄を器にして、校名＋印を横に組む。
                var box = new VisualElement();
                box.AddToClassList("tp-ec--namebox");
                box.Add(name);
                box.Add(UiComponents.CenturyMark());
                row.Add(box);
            }
            else row.Add(name);

            var rank = new VisualElement();
            rank.AddToClassList("tp-ec--rank");
            rank.Add(UiComponents.RankChipLegacy(r.TierLetter, RankChipSize.Small));
            row.Add(rank);

            if (r.AppearanceLabel.Length > 0) row.Add(Cell(r.AppearanceLabel, "tp-ec--app"));

            var school = r.SchoolId;
            row.RegisterCallback<PointerDownEvent>(_ =>
            {
                _entrantSchool = school;
                Render();
            });
            return row;
        }

        /// <summary>右ペイン（選んだ1校）。寸評・6角形・成績スコープの切替・ベンチ入り20人の表。</summary>
        private void RenderEntrantDetail()
        {
            // 成績スコープの切替（甲子園＝県予選／甲子園・センバツ＝地区大会／センバツ）。既定は
            // 直前の大会の実測＝開幕前でも中身のある表が出る（大会が変われば選択も追従する）。
            var senbatsu = KokoSim.Unity.Shell.GameSession.Current.Display?.Kind
                == KokoSim.Engine.Season.TournamentKind.SenbatsuKoshien;
            var koshien = KokoSim.Unity.Shell.GameSession.Current.Display?.Kind
                == KokoSim.Engine.Season.TournamentKind.SummerKoshien;
            var qualifierScope = senbatsu
                ? TournamentPreviewState.StatScope.RegionalQualifier
                : TournamentPreviewState.StatScope.PrefQualifier;
            // 地区大会・神宮大会は「この秋」の通算だけで、切替の枠は出さない（issue #1848・#1849）。
            var hasQualifierTab = senbatsu || koshien;
            var display = KokoSim.Unity.Shell.GameSession.Current.Display;
            var tournament = (display.Kind, KokoSim.Unity.Shell.GameSession.Current.Year);
            _entrantScope = TournamentPreviewState.ScopeForTournament(_entrantScope, _entrantScopeTournament, tournament);
            _entrantScopeTournament = tournament;
            if (!hasQualifierTab)
                _entrantScope = TournamentPreviewState.DefaultScopeOf(KokoSim.Unity.Shell.GameSession.Current.Display.Kind);
            else if (_entrantScope != qualifierScope && _entrantScope != TournamentPreviewState.StatScope.CurrentTournament)
                _entrantScope = qualifierScope;

            if (!(_entrantSchool is int schoolId)) return;
            var r = TournamentPreviewState.BuildSchoolDetail(schoolId, _entrantScope);
            if (r == null) return;

            SetText("tp-ed-name", r.SchoolName);
            var head = _root.Q<VisualElement>("tp-ed-head");
            if (head != null)
            {
                // 見出しの校名の右に21世紀枠の印（issue #1937）。選び直すたびに付け直す。
                foreach (var m in head.Query<Label>(className: "century-mark").ToList()) m.RemoveFromHierarchy();
                if (r.IsCentury) head.Add(UiComponents.CenturyMark());
            }
            SetText("tp-ed-tag", r.TagLine);
            SetText("tp-ed-blurb", Kinsoku.Apply(r.Sub));

            var radar = _root.Q<VisualElement>("tp-ed-radar");
            if (radar != null)
            {
                radar.Clear();
                radar.Add(TournamentHubBoard.Radar(r.Radar, r.TierLetter, null, 72f));
            }

            var tabs = _root.Q<VisualElement>("tp-ed-tabs");
            if (tabs != null && !hasQualifierTab) tabs.Clear();
            else if (tabs != null)
            {
                tabs.Clear();
                var selected = _entrantScope == qualifierScope ? 0 : 1;
                tabs.Add(UiComponents.SegTabs(new[] { senbatsu ? "地区大会" : "県予選", senbatsu ? KokoSim.Engine.Season.DisplayNames.Current.Senbatsu : KokoSim.Engine.Season.DisplayNames.Current.Koshien },
                    selected, i =>
                {
                    _entrantScope = i == 0 ? qualifierScope : TournamentPreviewState.StatScope.CurrentTournament;
                    Render();
                }));
            }

            var host = _root.Q<VisualElement>("tp-ed-roster");
            if (host == null) return;
            host.Clear();
            host.Add(MemberHeader());
            foreach (var m in r.Members) host.Add(MemberRow(m));
        }

        private void Fill<T>(string hostName, System.Collections.Generic.List<T> items,
            System.Func<T, VisualElement> build)
        {
            var host = _root.Q<VisualElement>(hostName);
            if (host == null) return;
            host.Clear();
            foreach (var it in items) host.Add(build(it));
        }

        /// <summary>優勝争いの1校（横に4枚並ぶ・issue #3428 案B）。印と総合 → 校名 → 県名・シード・21世紀枠 → 6角形 → 寸評。</summary>
        private VisualElement BuildCard(TournamentPreviewState.ContenderRow c)
        {
            var team = new VisualElement();
            team.AddToClassList("tp-team");
            team.AddToClassList("tn-open");
            team.RegisterCallback<ClickEvent>(_ => ShowSchoolDetail(c.SchoolId));

            var top = new VisualElement();
            top.AddToClassList("tp-col__top");
            top.Add(UiComponents.ContenderMark(c.MarkClass));
            var mlabel = new Label(c.MarkLabel);
            mlabel.AddToClassList("tp-col__mark");
            mlabel.AddToClassList("f-body-bd");
            top.Add(mlabel);
            var sub = new VisualElement();
            sub.AddToClassList("tp-col__sub");
            if (!string.IsNullOrEmpty(c.PrefectureName)) sub.Add(SeedLabel(c.PrefectureName));
            if (!string.IsNullOrEmpty(c.SeedLabel)) sub.Add(SeedLabel(c.SeedLabel));
            if (c.IsCentury) sub.Add(UiComponents.CenturyMark());
            top.Add(sub);
            var chip = UiComponents.RankChipLegacy(c.TierLetter);
            chip.text = "総合 " + c.TierLetter;
            top.Add(chip);
            team.Add(top);

            var school = UiComponents.SchoolName(c.Name);
            school.AddToClassList("tp-col__name");
            team.Add(school);

            team.Add(TournamentHubBoard.Radar(c.Radar, c.TierLetter, null, 62f));

            var blurb = new Label(Kinsoku.Apply(c.Blurb));
            blurb.AddToClassList("tp-blurb");
            team.Add(blurb);
            return team;
        }

        private static Label SeedLabel(string text)
        {
            var l = new Label(text);
            l.AddToClassList("tp-seed");
            return l;
        }

        /// <summary>注目選手カード（背番号バッジ＋氏名＋所属サブ＋成績＋寸評）。</summary>
        private static VisualElement BuildNotable(TournamentPreviewState.NotableRow n)
        {
            var card = new VisualElement();
            card.AddToClassList("tp-pcard");

            var top = new VisualElement();
            top.AddToClassList("tp-pcard__top");
            var no = new Label(n.Number);
            no.AddToClassList("tp-pcard__no");
            no.AddToClassList("f-num-bd");
            top.Add(no);
            var nm = new Label(n.Name);
            nm.AddToClassList("tp-pcard__nm");
            top.Add(nm);
            var sub = new VisualElement();
            sub.AddToClassList("tp-pcard__sub-row");
            var school = new Label(TournamentPreviewState.SchoolWithPrefecture(n.School, n.PrefectureName) + "・");
            school.AddToClassList("tp-pcard__sub");
            sub.Add(school);
            sub.Add(UiComponents.GradeChip(n.Grade, UiComponents.GradeChipSize.Sm));
            var hand = new Label("・" + n.Hand);
            hand.AddToClassList("tp-pcard__sub");
            hand.style.marginLeft = 0;
            sub.Add(hand);
            card.Add(top);
            card.Add(sub);

            if (!string.IsNullOrEmpty(n.StatLine))
            {
                var stat = new Label(n.StatLine);
                stat.AddToClassList("tp-pcard__stat");
                stat.AddToClassList("f-num-bd");
                card.Add(stat);
            }

            var blurb = new Label(Kinsoku.Apply(n.Blurb));
            blurb.AddToClassList("tp-pcard__blurb");
            card.Add(blurb);
            return card;
        }

        /// <summary>登録メンバー表の見出し行（背番号・選手・学年・投打・打撃3列・投手3列）。校別詳細ページの表で使う。</summary>
        // 成績は打撃3列（打率・本・点）と投手3列（防・回・奪）を別々に出す（issue #1849）。登板した選手の打撃成績も見える。
        internal static VisualElement MemberHeader()
        {
            var th = new VisualElement();
            th.AddToClassList("tp-mth");
            th.Add(Cell("背番号", "tp-mc--no"));
            th.Add(Cell("選手", "tp-mc--name"));
            th.Add(Cell("学年", "tp-mc--grade"));
            th.Add(Cell("投打", "tp-mc--hand"));
            th.Add(Cell("打率", "tp-mc--st"));
            th.Add(Cell("本", "tp-mc--st"));
            th.Add(Cell("点", "tp-mc--st"));
            th.Add(Cell("防", "tp-mc--st"));
            th.Add(Cell("回", "tp-mc--st"));
            th.Add(Cell("奪", "tp-mc--st"));
            return th;
        }

        internal static VisualElement MemberRow(TournamentPreviewState.MemberRow m)
        {
            var row = new VisualElement();
            row.AddToClassList("tp-mrow");
            var no = Cell(m.Number, "tp-mc--no");
            no.AddToClassList("f-num-bd");
            row.Add(no);
            row.Add(Cell(m.Name, "tp-mc--name"));
            var gradeCell = new VisualElement();
            gradeCell.AddToClassList("tp-mc--grade");
            gradeCell.Add(UiComponents.GradeChip(m.Grade, UiComponents.GradeChipSize.Sm));
            row.Add(gradeCell);
            row.Add(Cell(m.Hand, "tp-mc--hand"));
            row.Add(StatCell(m.Avg));
            row.Add(StatCell(m.HomeRuns));
            row.Add(StatCell(m.Rbi));
            row.Add(StatCell(m.Era));
            row.Add(StatCell(m.Innings));
            row.Add(StatCell(m.StrikeOuts));
            return row;
        }

        /// <summary>成績の1セル（6列共通）。</summary>
        private static Label StatCell(string text)
        {
            var l = UiComponents.SetInnings(Cell("", "tp-mc--st"), text);
            l.AddToClassList(UiComponents.ValueClass(text));
            return l;
        }

        private static Label Cell(string text, string cls)
        {
            var l = new Label(text);
            l.AddToClassList(cls);
            return l;
        }

        private void SetText(string name, string text)
        {
            var label = _root.Q<Label>(name);
            if (label != null) label.text = text;
        }
    }
}
