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
    /// 大会画面のコントローラ（設計書06 §3.5b）。UIDocument（TournamentPreview.uxml）に
    /// 4つのサブビューを持ち、画面内で切り替える（新規シーンGameObjectを作らない）。
    ///   1. トーナメント: 自校の勝ち上がり＋各回戦の結果（既定）
    ///   2. 大会展望: 優勝争いの構図＋注目選手
    ///   3. 校別詳細: トーナメント表の高校名クリックで開く（ベンチ入りメンバー表＋チーム寸評, issue #189）
    ///   4. 勢力図: 県ごとの最強校の総合力をランク色で塗った日本地図（issue #1494）。大会が開かれていなくても開ける
    /// 本機能は大会モード中のみ有効。開催中でなければ空状態を出す。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class TournamentPreviewController : MonoBehaviour
    {
        private VisualElement _root;
        private VisualElement _empty, _bracketView, _previewView, _detailView, _mapView, _subrowTop;
        private PowerMapPanel _powerMap;

        /// <summary>ビュー切替（Bracket=トーナメント / Preview=大会展望 / Detail=校別詳細 / Map=勢力図）。</summary>
        private enum ViewMode { Bracket, Preview, Detail, Map }
        private ViewMode _mode;
        private int? _detailSchool;   // Detail 表示中の学校ID（クリック元＝樹形図の高校名, issue #189）

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;
            _empty = _root.Q<VisualElement>("tp-empty");
            _bracketView = _root.Q<VisualElement>("tp-view-bracket");
            _previewView = _root.Q<VisualElement>("tp-view-preview");
            _detailView = _root.Q<VisualElement>("tp-view-detail");
            _mapView = _root.Q<VisualElement>("tp-view-map");
            _subrowTop = _root.Q<VisualElement>("tp-subrow-top");
            _powerMap = new PowerMapPanel(_root.Q<VisualElement>("tp-map"), _root.Q<VisualElement>("tp-map-legend"));

            // 画面を開き直すたびトーナメントから始める（大会の現況が最初に目に入る）。
            _mode = ViewMode.Bracket;
            _savedBracketScroll = null;   // 開き直したら自校へ合わせ直す（描き直しでは見ていた位置を保つ）

            var go = _root.Q<Button>("tp-go-preview");
            if (go != null) go.clicked += () => { _mode = ViewMode.Preview; Render(); };
            var back = _root.Q<Button>("tp-back");
            if (back != null) back.clicked += () => { _mode = ViewMode.Bracket; Render(); };
            var export = _root.Q<Button>("tp-export-html");
            if (export != null) export.clicked += ExportPamphlet;
            var goMap = _root.Q<Button>("tp-go-map");
            if (goMap != null) goMap.clicked += () => { _mode = ViewMode.Map; Render(); };
            var mapBack = _root.Q<Button>("tp-map-back");
            if (mapBack != null) mapBack.clicked += () => { _mode = ViewMode.Bracket; Render(); };
            var detailBack = _root.Q<Button>("tp-detail-back");
            if (detailBack != null) detailBack.clicked += () => { _mode = ViewMode.Bracket; Render(); };

            // 共通トップバーの「今週を進める」で共有週を進める（全タブ共通の進週処理へ集約, issue #134）。
            var advance = _root.Q<Button>("advance");
            if (advance != null) advance.clicked += () => WeekAdvance.FromSideScreen(Render);

            // 樹形図のラウンド名帯を縦スクロールに追従させる（横は列と一緒に動く）。
            var brk = _root.Q<ScrollView>("tp-bracket-scroll");
            if (brk != null)
            {
                brk.verticalScroller.valueChanged -= SyncBracketHead;
                brk.verticalScroller.valueChanged += SyncBracketHead;
            }

            Render();
        }

        /// <summary>ビューを明示的に切り替える（スクショ・自動検証用。通常はCTA/戻るボタンから遷移する）。</summary>
        public void ShowPreviewView(bool preview)
        {
            _mode = preview ? ViewMode.Preview : ViewMode.Bracket;
            Render();
        }

        /// <summary>勢力図を明示的に開く（スクショ・自動検証用。通常は「勢力図」ボタンから遷移する）。</summary>
        public void ShowPowerMapView()
        {
            _mode = ViewMode.Map;
            Render();
        }

        /// <summary>校別詳細を明示的に開く（スクショ・自動検証用。通常は樹形図の高校名クリックから遷移する）。</summary>
        public void ShowSchoolDetail(int schoolId)
        {
            _detailSchool = schoolId;
            _mode = ViewMode.Detail;
            Render();
        }

        /// <summary>樹形図を描き直す直前に見ていたスクロール位置。null＝まだ自校へ合わせていない（初回）。</summary>
        private Vector2? _savedBracketScroll;

        private void Render()
        {
            RememberBracketScroll();
            // 表示する大会は GameSession が決める（対話中の大会 or 自校が出ていない甲子園）。
            // 画面側で2種類を分岐しない＝「観るだけの甲子園」でも展望と樹形図がそのまま出る。
            var display = GameSession.Current.Display;
            var open = display != null;

            RenderTopBar();

            var mapMode = _mode == ViewMode.Map;
            Show(_subrowTop, !mapMode);
            Show(_mapView, mapMode);
            Show(_empty, !open && !mapMode);
            Show(_bracketView, open && _mode == ViewMode.Bracket);
            Show(_previewView, open && _mode == ViewMode.Preview);
            Show(_detailView, open && _mode == ViewMode.Detail);

            if (mapMode) { _powerMap.Refresh(); return; }
            if (!open) return;

            switch (_mode)
            {
                case ViewMode.Preview: RenderPreview(); break;
                case ViewMode.Detail: RenderDetail(); break;
                default: RenderBracket(NationService.DisplayBracket(display.Runner.BuildBracketView())); break;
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

        // ===== ビュー1: トーナメント（今大会の経過） =====

        private void RenderBracket(TournamentBracketView view)
        {
            var session = GameSession.Current;
            var display = session.Display;
            var live = display.IsLive;          // false＝自校が出ていない大会（観るだけの甲子園）
            var runner = display.Runner;
            // 地区予選のブロックリーグ戦（issue #772）は優勝が無い＝「県大会進出／敗退」で語り、表は順位表
            var league = runner as BlockLeagueRunner;
            // 勝ち抜き戦の地区予選は、優勝でなくても上位の進出校に入れば県大会へ進む（issue #2362）。残りのブラケットが未決着なら null。
            var knockoutQualified = league == null && live && view.ManagerEliminated
                ? session.DistrictKnockoutQualified(display.Kind, runner.BracketResolutionPending, view.Matches)
                : null;

            // 出場校決定戦（2校の一発勝負）は勝っても「優勝」ではない（issue #3000）
            var isPlayoff = KokoSim.Unity.Shell.RegionalEntry.IsPlayoff(display.Kind, display.Field);
            var status = !live ? "自校は出場していません"
                : league != null ? (league.Finished ? (league.ManagerQualified ? "自校 県大会進出" : "自校 敗退") : "自校 進行中")
                : view.ManagerIsChampion ? (isPlayoff ? "自校 勝利" : "自校 優勝！")
                : view.ManagerEliminated ? (knockoutQualified == true ? "自校 県大会進出" : "自校 敗退")
                : "自校 進行中";
            SetText("tb-title", view.Title);
            // 優勝校は決まるまで区切りごと出さない（「未定」と書かない＝issue #645）。
            SetText("tb-meta", "出場 " + display.Field.Count + "校 ／ " + status
                + (view.ChampionName != null ? " ／ 優勝校: " + view.ChampionName : ""));

            // 次戦（終了していれば結果の総括）。観るだけの大会は「次戦」が無いので進み具合だけ出す。
            string next;
            if (!live)
                next = runner.BracketResolutionPending
                    ? "開催中　残り " + runner.RemainingBracketRounds + " ラウンド"
                    : "全日程終了　優勝 " + (view.ChampionName ?? "―");
            else if (runner.Finished && league != null)
                next = league.ManagerQualified ? "全試合終了 ─ 県大会進出" : "全試合終了 ─ 敗退";
            else if (runner.Finished)
                next = view.ManagerIsChampion ? (isPlayoff ? "全試合終了 ─ 勝利" : "全試合終了 ─ 優勝")
                    : knockoutQualified == true ? "全試合終了 ─ 県大会進出" : "自校は敗退しました";
            else if (session.ReachedMatchDay)
                next = "本日 試合　" + runner.RoundName + "　vs " + (runner.NextOpponent?.Name ?? "―");
            else
                next = "次戦　" + runner.RoundName + "　vs " + (runner.NextOpponent?.Name ?? "―")
                       + "　（" + session.NextMatchDateLabel + "・あと " + session.DaysUntilNextMatch + " 日）";
            SetText("tb-next", next);
            RenderMomentum(live);

            SetText("tb-h-tree", league != null ? "ブロック順位" : "トーナメント表");
            Show(_root.Q<VisualElement>("tp-bracket-scroll"), league == null);
            Show(_root.Q<VisualElement>("tp-league"), league != null);
            if (league != null) RenderLeague(league, display.Kind);
            else RenderBracketTree(view);

            // 自校の勝ち上がりを先頭にまとめ、その下に他校の結果を置く（200校規模で自校が埋もれないように）。
            var mine = new System.Collections.Generic.List<BracketMatch>();
            var others = new System.Collections.Generic.List<BracketMatch>();
            foreach (var m in view.Matches) (m.ManagerInvolved ? mine : others).Add(m);

            // 自校が出ていない大会（観るだけの甲子園）は「自校の戦績」の欄ごと出さない
            // ＝毎回「まだ自校の試合は行われていません」だけが並ぶ空欄を作らない。
            Show(_root.Q<Label>("tb-h-mine"), live);
            var myHost = _root.Q<VisualElement>("tp-my-matches");
            if (myHost != null)
            {
                Show(myHost, live);
                myHost.Clear();
                if (!live) { }
                else if (mine.Count == 0) myHost.Add(Note("まだ自校の試合は行われていません。"));
                else foreach (var m in mine) myHost.Add(BuildMatchRow(m));
            }

            var host = _root.Q<VisualElement>("tp-matches");
            if (host == null) return;
            host.Clear();
            if (others.Count == 0)
            {
                host.Add(Note("まだ試合は行われていません。"));
                return;
            }
            // 直近の回戦から表示し、打ち切った件数は明示する（黙って切り捨てない）。
            var shown = System.Math.Min(OtherMatchLimit, others.Count);
            for (var i = others.Count - shown; i < others.Count; i++) host.Add(BuildMatchRow(others[i]));
            if (others.Count > shown)
                host.Add(Note("ほか " + (others.Count - shown) + " 試合（直近 " + shown + " 試合を表示）"));
        }

        private static readonly MomentumCoefficients MomentumCoeff = new();

        /// <summary>
        /// チームの勢い（issue #863）: 自校だけ常時表示。相手校は常に勢い0＝観るだけの大会（live=false）
        /// では自校という当事者がいないので行ごと隠す。段階は数字を出さず部品辞書の升目（LevelPips）で示す。
        /// </summary>
        private void RenderMomentum(bool live)
        {
            var row = _root.Q<VisualElement>("tb-momentum");
            Show(row, live);
            if (!live) return;
            SetText("tb-momentum-name", NationService.ManagerSchool().Name);
            var pips = _root.Q<VisualElement>("tb-momentum-pips");
            if (pips == null) return;
            pips.Clear();
            pips.Add(UiComponents.LevelPips(GameSession.Current.MomentumLevel, MomentumCoeff.MaxLevel));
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

        /// <summary>他校結果の表示上限（全部出すと200校規模でスクロールが破綻するため）。</summary>
        private const int OtherMatchLimit = 40;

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

            var bracket = NewspaperBracketLayout.Build(view, NewspaperBracketElement.Metrics);
            if (bracket.Leaves.Count == 0)
            {
                host.Add(Note("トーナメント表はまだ組まれていません。"));
                return;
            }

            var paper = new NewspaperBracketElement(bracket, OpenSchoolDetail, TournamentPreviewState.BracketTierLookup());
            host.Add(paper);
            head.Add(NewspaperBracketElement.BuildHead(bracket));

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
            return l;
        }

        private static VisualElement BuildMatchRow(BracketMatch m)
        {
            var row = new VisualElement();
            row.AddToClassList("tp-team");
            if (m.ManagerInvolved) row.AddToClassList("tp-team--fav");   // 自校の試合を強調

            var body = new VisualElement();
            body.AddToClassList("tp-body");

            var sub = new VisualElement();
            sub.AddToClassList("tp-team-sub");
            var round = new Label(m.RoundName);
            round.AddToClassList("tp-seed");
            sub.Add(round);
            // 校名は太明朝・スコアはコンデンス数字なので、1つの Label に混ぜず分割する
            // （当時の Oswald は和文グリフを持たなかった＝設計書16 §2 の罠2）。
            var win = UiComponents.SchoolName(m.WinnerName);
            win.style.marginLeft = 8;
            sub.Add(win);
            var score = new Label(m.WinnerScore + " － " + m.LoserScore);
            score.AddToClassList("tp-mscore");
            score.AddToClassList("f-num");
            sub.Add(score);
            if (m.MercyEnded)
            {
                var mercy = new Label("コールド");
                mercy.AddToClassList("tp-seed");
                sub.Add(mercy);
            }
            sub.Add(UiComponents.SchoolName(m.LoserName));
            body.Add(sub);

            row.Add(body);
            return row;
        }

        // ===== ビュー2: 大会展望 =====

        private void RenderPreview()
        {
            // パンフレット書き出しはリーグ戦（地区予選・issue #772）でも出す（星取表版・issue #783）。体験版では出さない（issue #2299）。
            // 展望が組めないときも UXML 既定の表示のまま残さないよう、null 判定より前に決める（issue #2364）。
            Show(_root.Q<Button>("tp-export-html"), ShowsPamphletExport(KokoSim.Unity.Shell.DemoGate.Enabled));
            var v = new TournamentPreviewState().Build();
            if (v == null) return;

            SetText("tp-title", v.Title);
            SetText("tp-contenders-h", v.ContendersHeading);
            SetText("tp-meta", v.Meta);
            SetText("tp-lead", Kinsoku.Apply(v.Lead));

            _root.Q<VisualElement>("tp-contenders")?.EnableInClassList("tp-cards4", LayoutForCapture == 1);
            Fill("tp-contenders", v.Contenders, LayoutForCapture == 1 ? BuildColumnCard : BuildCard);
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

        /// <summary>右ペイン（選んだ1校）。寸評・3軸・成績スコープの切替・ベンチ入り20人の表。</summary>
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
            SetText("tp-ed-tag", r.Tag + " ／ " + r.StatsCaption);
            SetText("tp-ed-blurb", Kinsoku.Apply(r.Sub));

            var radar = _root.Q<VisualElement>("tp-ed-radar");
            if (radar != null)
            {
                radar.Clear();
                radar.Add(Radar(r.Radar, r.TierLetter, "tp-radar--card"));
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

        // ===== ビュー3: 校別詳細（トーナメント表の高校名クリック, issue #189） =====

        /// <summary>樹形図の高校名クリックの入口。校名は1回戦の端にだけあり、どれも確定した校名（issue #645）。</summary>
        private void OpenSchoolDetail(int schoolId) => ShowSchoolDetail(schoolId);

        private void RenderDetail()
        {
            if (!(_detailSchool is int schoolId)) return;
            var r = TournamentPreviewState.BuildSchoolDetail(schoolId);
            if (r == null) return;

            SetText("td-title", r.SchoolName);
            // 消化試合数は格付けと同じ1行に載せる（新しい欄を作らず、表の数字の分母を先に示す, issue #634）。
            SetText("td-tag", r.Tag + " ／ " + r.StatsCaption);
            SetText("td-blurb", Kinsoku.Apply(r.Sub));

            var host = _root.Q<VisualElement>("td-roster");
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

        private static VisualElement BuildCard(TournamentPreviewState.ContenderRow c)
        {
            var team = new VisualElement();
            team.AddToClassList("tp-team");
            if (c.IsFavorite) team.AddToClassList("tp-team--fav");

            // 格付けマーク（◎○▲ ＋ ラベル）
            var mark = new VisualElement();
            mark.AddToClassList("tp-mark");
            var sym = new Label(c.MarkSym);
            sym.AddToClassList("tp-mark__sym");
            sym.AddToClassList("tp-mark__sym--" + c.MarkClass);
            mark.Add(sym);
            var mlabel = new Label(c.MarkLabel);
            mlabel.AddToClassList("tp-mark__label");
            mark.Add(mlabel);
            team.Add(mark);

            var body = new VisualElement();
            body.AddToClassList("tp-body");

            var sub = new VisualElement();
            sub.AddToClassList("tp-team-sub");
            // 校名は常に太明朝＝SchoolName 部品（設計書16 §1 のシグネチャ規則）。
            sub.Add(UiComponents.SchoolName(c.Name));
            if (c.IsCentury) sub.Add(UiComponents.CenturyMark());   // 21世紀枠の印は校名の右（issue #1937）
            if (!string.IsNullOrEmpty(c.PrefectureName))
            {
                // 他県と当たる大会は校名の右に県名（issue #2302）。シードと同じ控えめな字＝出場校の名簿の「代表」と同じ情報。
                var pref = new Label(c.PrefectureName);
                pref.AddToClassList("tp-seed");
                pref.AddToClassList("tp-team-sub__pref");
                sub.Add(pref);
            }
            var chip = UiComponents.RankChipLegacy(c.TierLetter);
            chip.text = "総合 " + c.TierLetter;
            chip.AddToClassList("tp-team-sub__rank");
            sub.Add(chip);
            if (!string.IsNullOrEmpty(c.SeedLabel))   // 全校が抽選の大会はシードの欄を出さない（issue #2549）
            {
                var seed = new Label(c.SeedLabel);
                seed.AddToClassList("tp-seed");
                sub.Add(seed);
            }
            body.Add(sub);

            var blurb = new Label(Kinsoku.Apply(c.Blurb));
            blurb.AddToClassList("tp-blurb");
            body.Add(blurb);

            team.Add(body);
            team.Add(Radar(c.Radar, c.TierLetter, "tp-radar--card"));
            return team;
        }

        /// <summary>案を見比べるための切り替え（0＝縦に4枚・右に6角形／1＝横に4校）。</summary>
        internal static int LayoutForCapture;
        internal static void SetLayoutForCapture(int n) => LayoutForCapture = n;
        internal void RenderForCapture() => Render();

        private static VisualElement Radar(System.Collections.Generic.List<KokoSim.Unity.Players.RadarAxis> axes, string grade, string cls)
        {
            var host = new VisualElement();
            host.AddToClassList("tp-radar");
            host.AddToClassList(cls);
            new RadarChartView(host, 0.37f, 1.20f, RadarLabelSize.Normal, cls == "tp-radar--col" ? 1.34f : 1.40f).SetData(axes, grade);
            return host;
        }

        /// <summary>横に4校を並べる形の1枚（印 → 校名 → 6角形 → 寸評）。</summary>
        private static VisualElement BuildColumnCard(TournamentPreviewState.ContenderRow c)
        {
            var team = new VisualElement();
            team.AddToClassList("tp-team");
            team.AddToClassList("tp-team--col");
            if (c.IsFavorite) team.AddToClassList("tp-team--fav");

            var top = new VisualElement();
            top.AddToClassList("tp-col__top");
            var sym = new Label(c.MarkSym);
            sym.AddToClassList("tp-mark__sym");
            sym.AddToClassList("tp-mark__sym--" + c.MarkClass);
            top.Add(sym);
            var mlabel = new Label(c.MarkLabel);
            mlabel.AddToClassList("tp-col__mark");
            top.Add(mlabel);
            var chip = UiComponents.RankChipLegacy(c.TierLetter);
            chip.text = "総合 " + c.TierLetter;
            chip.AddToClassList("tp-col__rank");
            top.Add(chip);
            team.Add(top);

            var school = UiComponents.SchoolName(c.Name);
            school.AddToClassList("tp-col__name");
            team.Add(school);
            var sub = new VisualElement();
            sub.AddToClassList("tp-col__sub");
            if (!string.IsNullOrEmpty(c.PrefectureName)) sub.Add(SeedLabel(c.PrefectureName));
            if (!string.IsNullOrEmpty(c.SeedLabel)) sub.Add(SeedLabel(c.SeedLabel));
            if (c.IsCentury) sub.Add(UiComponents.CenturyMark());
            team.Add(sub);

            team.Add(Radar(c.Radar, c.TierLetter, "tp-radar--col"));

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
            no.AddToClassList("f-num");   // 背番号は純数値＝コンデンス体（決定2-B）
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
            top.Add(sub);
            card.Add(top);

            var stat = new Label(n.StatLine);
            stat.AddToClassList("tp-pcard__stat");
            card.Add(stat);

            var blurb = new Label(Kinsoku.Apply(n.Blurb));
            blurb.AddToClassList("tp-pcard__blurb");
            card.Add(blurb);
            return card;
        }

        /// <summary>登録メンバー表の見出し行（背番号・選手・学年・投打・打撃3列・投手3列）。校別詳細ページの表で使う。</summary>
        // 成績は打撃3列（打率・本・点）と投手3列（防・回・奪）を別々に出す（issue #1849）。登板した選手の打撃成績も見える。
        private static VisualElement MemberHeader()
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

        private static VisualElement MemberRow(TournamentPreviewState.MemberRow m)
        {
            var row = new VisualElement();
            row.AddToClassList("tp-mrow");
            var no = Cell(m.Number, "tp-mc--no");
            no.AddToClassList("f-num");   // 背番号はコンデンス数字（UI原則③）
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

        /// <summary>成績の1セル（6列共通）。数字だけのセルなのでコンデンス数字（.f-num・UI原則③）。</summary>
        private static Label StatCell(string text)
        {
            var l = UiComponents.SetInnings(Cell("", "tp-mc--st"), text);
            l.AddToClassList("f-num");
            return l;
        }

        private static Label Cell(string text, string cls)
        {
            var l = new Label(text);
            l.AddToClassList(cls);
            return l;
        }

        private static VisualElement Bar(string label, int value, bool defense)
        {
            var bar = new VisualElement();
            bar.AddToClassList("tp-bar");

            var top = new VisualElement();
            top.AddToClassList("tp-bar__top");
            var l = new Label(label);
            l.AddToClassList("tp-bar__label");
            var val = new Label(value.ToString());
            val.AddToClassList("tp-bar__val");
            val.AddToClassList("f-num");   // 数値はコンデンス書体（UI原則③・設計書16 §2）
            top.Add(l);
            top.Add(val);
            bar.Add(top);

            var track = new VisualElement();
            track.AddToClassList("tp-track");
            var fill = new VisualElement();
            fill.AddToClassList("tp-fill");
            if (defense) fill.AddToClassList("tp-fill--def");
            fill.style.width = Length.Percent(Mathf.Clamp(value, 0, 100));
            track.Add(fill);
            bar.Add(track);

            return bar;
        }

        private void SetText(string name, string text)
        {
            var label = _root.Q<Label>(name);
            if (label != null) label.text = text;
        }
    }
}
