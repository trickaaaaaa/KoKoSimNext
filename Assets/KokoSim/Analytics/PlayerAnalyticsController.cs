using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;       // AppearanceEntry
using KokoSim.Unity.Components;
using KokoSim.Unity.MatchResult;   // AppearanceView
using KokoSim.Unity.Players;
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Analytics
{
    /// <summary>
    /// 選手分析（1画面のダッシュボード。設計書24 §14・issue #1969／親 #1913 の 2026-12-02 夜のオーナー決定）。
    /// 選手詳細の「選手分析」ボタンから入る。共通トップバーは出したまま。左の部員の一覧で選手を替え、
    /// タブ（打撃／投球／比較）と範囲（通算／公式戦通算／大会別）を切り替える。
    /// 表示専用＝計算を持たない（<see cref="PlayerAnalyticsState"/> と MetricCatalog の式を並べるだけ）。
    /// 2026-12-02 のリデザイン（モック StatsBatting／StatsPitching）: カードに墨の見出しの帯とアイコン、
    /// 数字の並びを色分けの帯・棒・塗り分けたマス・図で見せる。項目・名前・値・薄く出す決まり（サンプル不足）は変えない。
    /// 棒の長さ・マスの色・勝敗の札など見せ方のための値だけをここで決める。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed partial class PlayerAnalyticsController : MonoBehaviour
    {
        private static readonly string[] ScopeLabels = { "通算", "公式戦通算", "大会別" };
        private static readonly (string Page, string Label)[] Tabs =
        {
            ("pa-page-batting", "打撃"), ("pa-page-pitching", "投球"), ("pa-page-compare", "比較"), ("pa-page-list", "一覧"),
        };
        private const int PitchingTab = 1;
        private const int CompareTab = 2;
        private const int ListTab = 3;

        // 表の行の高さ（行を均等に分けるときの下限。下回るほど行が多いと表の中だけスクロールする）。
        private const float GameRowMin = 22f;
        private const float PitchTypeRowMin = 34f;

        // ゾーン別打率のマスの色（.000 青 → .300 紙色 → 1.000 赤。2026-12-02 オーナー指示）。
        private static readonly Color ZoneLow = new Color32(74, 127, 208, 255);
        private static readonly Color ZoneMid = new Color32(243, 240, 232, 255);
        private static readonly Color ZoneHigh = new Color32(192, 69, 58, 255);
        private static readonly Color ZoneNoneBg = new Color32(0xec, 0xe8, 0xdf, 255);
        private static readonly Color ZoneNoneText = new Color32(0x8c, 0x86, 0x7b, 255);
        private static readonly Color Ink = new Color32(0x1d, 0x1b, 0x18, 255);

        // タブ・範囲の選択は画面が持つ（選手を替えても留まる）。
        private int _tab;
        private int _scope;
        /// <summary>大会別で選んでいる大会と、いま表示している大会。</summary>
        private readonly PlayerAnalyticsTournamentChoice _tourn = new PlayerAnalyticsTournamentChoice();
        /// <summary>比べる相手の選手 Id（-1＝まだ選んでいない）。［比較］タブを開いている間に一覧で押すと決まる。
        /// 添字で持つと、部員が入れ替わった後に別の選手との比較になる（#3094）ので Id で持つ。</summary>
        private int _compareId = -1;
        /// <summary>比べる相手の、いまの名簿での添字。居なければ -1。</summary>
        private int _compareIndex
        {
            get
            {
                return CompareIndexOf(RosterService.Active, _compareId);
            }
        }

        /// <summary>比較の相手 Id の、名簿での添字。未選択・居なくなった選手は -1（#3094）。</summary>
        internal static int CompareIndexOf(System.Collections.Generic.IReadOnlyList<DevelopingPlayer> roster, int id)
        {
            if (id < 0) return -1;
            for (var i = 0; i < roster.Count; i++) if (roster[i].Id == id) return i;
            return -1;
        }
        private PlayerAnalyticsView _compareView;

        private readonly PlayerAnalyticsState _state = new PlayerAnalyticsState();
        private VisualElement _root;
        private PlayerAnalyticsView _view = new PlayerAnalyticsView();
        private readonly List<Label> _tabItems = new List<Label>();
        private readonly List<VisualElement> _rosterRows = new List<VisualElement>();

        private static Texture2D _headerGradient;

        private static MetricCatalog Catalog => MetricCatalog.Default;

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;

            var back = _root.Q<Label>("pa-back");
            if (back != null) back.RegisterCallback<ClickEvent>(_ => ScreenRouter.Instance?.ShowDeferred("PlayerList"));

            DecorateCards();
            BuildTabs();
            InitList();

            var tourn = _root.Q<DropdownField>("pa-tourn");
            if (tourn != null) tourn.RegisterValueChangedCallback(e =>
            {
                var i = tourn.choices.IndexOf(e.newValue);
                var options = TournamentOptionsInUse();
                if (i >= 0 && i < options.Count) _tourn.Choose(options[i]);
                Render();
            });

            foreach (var (name, min) in new[] { ("pa-games", GameRowMin), ("pa-outings", GameRowMin), ("pa-ptype", PitchTypeRowMin) })
            {
                var sv = _root.Q<ScrollView>(name);
                if (sv != null) sv.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => FitRows(sv, min));
            }

            KokoSim.Unity.Components.ScoreboardStrip.Fill(_root);
            TopBarMeters.Fill(_root);   // 部費残高・名声（ManagerService 単一ソース）

            // 共通トップバーの「今週を進める」（issue #2580）。付け外しは OnDisable と対（多重登録＝多重進週の防止）。
            _advanceBtn = _root.Q<Button>("advance");
            if (_advanceBtn != null) _advanceBtn.clicked += OnAdvance;

            BuildRoster();
            Render();
        }

        private Button _advanceBtn;

        private void OnDisable()
        {
            if (_advanceBtn != null) _advanceBtn.clicked -= OnAdvance;
        }

        /// <summary>
        /// 全タブ共通の進週処理。週・部費・名声が動くのでトップバーから描き直す。部員が入れ替わりうるので一覧も作り直し、
        /// 見ていた選手を引き直す（引退などで居なくなったら先頭の選手）。比較の相手は外す。
        /// </summary>
        private void OnAdvance()
        {
            var before = RosterService.Active;
            var shown = before.Count == 0 ? (int?)null : before[Mathf.Clamp(PlayerSelection.Index, 0, before.Count - 1)].Id;
            WeekAdvance.FromSideScreen(() =>
            {
                var index = 0;
                var after = RosterService.Active;
                for (var i = 0; i < after.Count; i++) if (after[i].Id == shown) { index = i; break; }
                PlayerSelection.Index = index;
                _compareId = -1;
                KokoSim.Unity.Components.ScoreboardStrip.Fill(_root);
                TopBarMeters.Fill(_root);
                BuildRoster();
                Render();
            });
        }

        // ===== 枠（帯・一覧・タブ・範囲） =====

        /// <summary>見出しの帯に横のグラデーションとアイコンを入れ、各段の最後のカードの右の余白を消す。</summary>
        private void DecorateCards()
        {
            var bg = HeaderGradient();
            _root.Query<VisualElement>(className: "pa-hd").ForEach(hd =>
            {
                hd.style.backgroundImage = Background.FromTexture2D(bg);
                hd.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            });
            _root.Query<VisualElement>(className: "pa-hd__ic").ForEach(ic =>
            {
                ic.Clear();
                if (IconOf(ic.name) is { } kind) ic.Add(new CardIconView(kind));
            });
            _root.Query<VisualElement>(className: "pa-row").ForEach(row =>
            {
                var cards = row.Children().Where(c => c.ClassListContains("pa-card")).ToList();
                if (cards.Count > 0) cards[cards.Count - 1].AddToClassList("pa-card--last");
            });
        }

        private static CardIconView.Kind? IconOf(string name) => name switch
        {
            "ic-bat" => CardIconView.Kind.Bat,
            "ic-field" => CardIconView.Kind.Field,
            "ic-bolt" => CardIconView.Kind.Bolt,
            "ic-bars" => CardIconView.Kind.Bars,
            "ic-grid" => CardIconView.Kind.Grid,
            "ic-eye" => CardIconView.Kind.Eye,
            "ic-swap" => CardIconView.Kind.Swap,
            "ic-trophy" => CardIconView.Kind.Trophy,
            "ic-diamond" => CardIconView.Kind.Diamond,
            "ic-calendar" => CardIconView.Kind.Calendar,
            "ic-list" => CardIconView.Kind.List,
            "ic-ball" => CardIconView.Kind.Ball,
            "ic-pitch" => CardIconView.Kind.Pitch,
            "ic-move" => CardIconView.Kind.Move,
            "ic-target" => CardIconView.Kind.Target,
            "ic-wave" => CardIconView.Kind.Wave,
            _ => null,
        };

        /// <summary>帯の地（左 #2e2a25 → 右 #1d1b18）。USS で横のグラデーションを書けないので1行の画像を引き伸ばす。</summary>
        private static Texture2D HeaderGradient()
        {
            if (_headerGradient != null) return _headerGradient;
            const int w = 64;
            var tex = new Texture2D(w, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave,
            };
            var from = new Color32(0x2e, 0x2a, 0x25, 0xff);
            var to = new Color32(0x1d, 0x1b, 0x18, 0xff);
            for (var x = 0; x < w; x++) tex.SetPixel(x, 0, Color.Lerp(from, to, x / (float)(w - 1)));
            tex.Apply();
            _headerGradient = tex;
            return tex;
        }

        private void BuildRoster()
        {
            var host = _root.Q<ScrollView>("pa-roster");
            if (host == null) return;
            host.Clear();
            _rosterRows.Clear();
            var rows = _state.Roster();
            SetText("pa-roster-count", rows.Count + "名");
            for (var i = 0; i < rows.Count; i++)
            {
                var index = i;
                var r = rows[i];
                var row = new VisualElement();
                row.AddToClassList("pa-rrow");
                var num = new Label(r.Number);
                num.AddToClassList("pa-rrow__num");
                num.AddToClassList("f-num-bd");
                row.Add(num);
                var name = new Label(r.Name);
                name.AddToClassList("pa-rrow__name");
                name.AddToClassList("f-display");
                row.Add(name);
                row.Add(UiComponents.GradeChip(r.GradeYear, UiComponents.GradeChipSize.Sm));
                row.RegisterCallback<ClickEvent>(_ =>
                {
                    // ［比較］タブの間は、押した選手が比べる相手になる（1人目は替えない＝issue #1961）。
                    if (_tab == CompareTab)
                    {
                        var roster = RosterService.Active;
                        _compareId = index == PlayerSelection.Index || index >= roster.Count ? -1 : roster[index].Id;
                        RenderCompare();
                        return;
                    }
                    if (PlayerSelection.Index == index) return;
                    PlayerSelection.Index = index;
                    Render();
                });
                host.Add(row);
                _rosterRows.Add(row);
            }
        }

        private void BuildTabs()
        {
            var host = _root.Q<VisualElement>("pa-tabs");
            if (host == null) return;
            host.Clear();
            _tabItems.Clear();
            for (var i = 0; i < Tabs.Length; i++)
            {
                var index = i;
                var item = new Label(Tabs[i].Label);
                item.AddToClassList("pa-tab");
                item.AddToClassList("f-display");
                item.RegisterCallback<ClickEvent>(_ => OnTabClicked(index));
                host.Add(item);
                _tabItems.Add(item);
            }
        }

        private void OnTabClicked(int index)
        {
            // ［一覧］へ出入りするときは範囲の選び方（大会の選択肢）が変わるので、集計し直す。
            var crossing = (_tab == ListTab) != (index == ListTab);
            _tab = index;
            if (crossing) { Render(); return; }
            ApplyTab();
            RenderCompare();
        }

        private void ApplyTab()
        {
            // 投球の記録が無い選手には［投球］を出さない（出し分けは記録の有無だけ）。選んだタブ（_tab）は替えず、見せるタブだけ打撃へ寄せる。
            var shown = _tab == PitchingTab && !_view.HasPitching ? 0 : _tab;
            for (var i = 0; i < Tabs.Length; i++)
            {
                _tabItems[i].EnableInClassList("pa-tab--on", i == shown);
                _tabItems[i].style.display = i == PitchingTab && !_view.HasPitching ? DisplayStyle.None : DisplayStyle.Flex;
                Show(Tabs[i].Page, i == shown);
            }
            // ［一覧］の間は左の部員一覧と見出しを隠して表を全幅にする。
            Show("pa-side", shown != ListTab);
            Show("pa-head", shown != ListTab);
        }

        /// <summary>選手・範囲が変わったときだけ集計し直す。</summary>
        private void Render()
        {
            PlayerSelection.ClampTo(RosterService.Active.Count);   // 部員が減った後でも、出ている選手の行を選択色にする（#3094）
            _list = _tab == ListTab ? _state.BuildList((AnalyticsScopeSelection)_scope, _tourn.Chosen) : null;
            _view = _state.BuildView(PlayerSelection.Index, (AnalyticsScopeSelection)_scope, _tourn.Chosen);

            for (var i = 0; i < _rosterRows.Count; i++) _rosterRows[i].EnableInClassList("pa-rrow--on", i == PlayerSelection.Index);

            // 校名と「総合」は出さない（校名は上の帯で分かる＝2026-12-02 オーナー指示）。
            SetText("pa-number", _view.Number);
            SetText("pa-name", _view.Name);
            SetText("pa-meta", _view.ThrowsBats);
            Fill("pa-gradechip", UiComponents.GradeChip(_view.GradeYear, UiComponents.GradeChipSize.Sm));

            var batTiles = FillKpis("pa-kpi-bat", _view.Batter, "A12", "A15", "A7", "A8");
            var pitTiles = _view.HasPitching ? FillKpis("pa-kpi-pit", _view.Pitcher, "D2", "D14", "D8") : FillKpis("pa-kpi-pit", _view.Pitcher);
            var lastTiles = _view.HasPitching ? pitTiles : batTiles;
            if (lastTiles.Count > 0) lastTiles[lastTiles.Count - 1].style.marginRight = 0;
            Show("pa-kpi-sep", _view.HasPitching);
            Show("pa-kpi-pit", _view.HasPitching);

            Fill("pa-scope", UiComponents.SegTabs(ScopeLabels, _scope, i => { _scope = i; Render(); }));
            RenderTournamentDropdown();

            RenderBatting();
            if (_view.HasPitching) RenderPitching();
            RenderCompare();
            RenderList();

            ApplyTab();
        }

        /// <summary>大会別のドロップダウンの中身。［一覧］は部員のだれかが出た大会、ほかは見ている選手が出た大会。</summary>
        private List<PlayerAnalyticsTournamentOption> TournamentOptionsInUse()
            => _list != null ? _list.TournamentOptions : _view.TournamentOptions;

        private void RenderTournamentDropdown()
        {
            _tourn.Show(null);
            var tourn = _root.Q<DropdownField>("pa-tourn");
            if (tourn == null) return;
            var options = TournamentOptionsInUse();
            var selectedIndex = _list != null ? _list.SelectedTournamentIndex : _view.SelectedTournamentIndex;
            var hasOptions = options.Count > 0;
            tourn.style.display = _scope == 2 && hasOptions ? DisplayStyle.Flex : DisplayStyle.None;
            if (!hasOptions) return;
            var labels = options.Select(o => o.Label).ToList();
            tourn.choices = labels;
            if (_scope != 2) return;
            var sel = System.Math.Max(0, selectedIndex);
            _tourn.Show(options[sel]);
            tourn.SetValueWithoutNotify(labels[sel]);
        }

        // ===== ［打撃］ =====

        private void RenderBatting()
        {
            var v = _view;
            var b = v.Batter;

            // 打撃成績（3段: 大きな色の枠／中くらいの灰色の枠／枠なし）
            FillTiles("pa-bat-big", b, "pa-tile--big", new[] { "A12", "A15" }, "A12", "A13", "A14", "A15");
            FillTiles("pa-bat-mid", b, "pa-tile--mid", null, "A2", "A4", "A7", "A8", "A11");
            FillTiles("pa-bat-small", b, "pa-tile--small", null, "A19", "A20", "A18", "A16", "A17");

            // 打球方向（点の図＋Pull／Center／Oppo の棒＋凡例）
            var dots = new SprayDotsView();
            dots.SetDots(v.SprayDots.Select(d => (d.X, d.Y, DotStyle(d.Kind))));
            Fill("pa-spray-chart", dots);
            SetText("pa-spray-n", b.TryGetValue("B6", out var gb) && gb.Denominator is { } n ? (long)System.Math.Round(n) + "打球" : "");
            Fill("pa-spray-dir", (v.PullOnLeft ? new[] { "B10", "B11", "B12" } : new[] { "B12", "B11", "B10" })
                .Where(b.ContainsKey).Select(id => DirItem(Catalog[id], b[id])).ToArray());
            Fill("pa-spray-legend",
                Legend("本塁打", "pa-dot--hr"), Legend("長打", "pa-dot--xbh"), Legend("単打", "pa-dot--single"), Legend("アウト", "pa-dot--out"));

            // 打球の質（GB／LD／FB と Hard／Med／Soft の帯、その下に残りの6項目）。IFFB% は出さない（#1965 のオーナー指示）
            Fill("pa-quality-bb", Share(b, ("B6", "gb"), ("B8", "ld"), ("B7", "fb")));
            Fill("pa-quality-ev", Share(b, ("B1", "hard"), ("B2", "med"), ("B3", "soft")));
            Fill("pa-quality-rest",
                QualityColumn(b, true, ("B4", true), ("B13", false), ("B15", false)),
                QualityColumn(b, false, ("B5", true), ("B14", false), ("B16", true)));

            // 能力（見える能力。弾道・選球眼は出さない）。チップと棒の色はゲーム全体のランク色（2026-12-02 オーナー決定）
            Fill("pa-abilities", v.Abilities.Select((a, i) => AbilityRow(a, i < v.Abilities.Count - 1)).ToArray());

            RenderZone();

            Fill("pa-discipline", new[] { "C1", "C2", "C3", "C4", "C5", "C6", "C7", "C8", "C9" }
                .Where(b.ContainsKey).Select(id => BarRow(Catalog[id], b[id])).ToArray());

            RenderSplitTable("pa-splits", v.BattingSplits, "打数", "打率 AVG", "OPS", "A12", "A15");

            RenderBest();
            Fill("pa-run", new[] { "A24SB", "A24CS", "A25", "A26" }.Select((id, i) => MetricKv(b, id, i < 3)).Where(r => r != null).ToArray());

            RenderGames();

            Fill("pa-extra",
                Column("pa-extra__col pa-extra__col--gap",
                    MetricKv(b, "A1", true), MetricKv(b, "A5", true), MetricKv(b, "A9", true), LegacyKv("犠打", false)),
                Column("pa-extra__col",
                    MetricKv(b, "A3", true), MetricKv(b, "A6", true), MetricKv(b, "A10", true), LegacyKv("犠飛", false)));
        }

        private static SprayDotStyle DotStyle(SprayDotKind k) => k switch
        {
            SprayDotKind.HomeRun => SprayDotStyle.HomeRun,
            SprayDotKind.ExtraBase => SprayDotStyle.ExtraBase,
            SprayDotKind.Single => SprayDotStyle.Single,
            _ => SprayDotStyle.Out,
        };

        /// <summary>
        /// ゾーン別打率（3×3）。マスの地は打率で塗り分ける（.000 青 → .300 紙色 → 1.000 赤）。
        /// 20打数未満（サンプル不足）は色を付けたまま文字だけ薄く（2026-12-02 オーナー決定）。打数0は地 #ece8df に「-」。
        /// </summary>
        private void RenderZone()
        {
            var avgDef = Catalog["A12"];
            var cells = new List<VisualElement>();
            var i = 0;
            foreach (var z in _view.ZoneAverage)
            {
                var cell = new VisualElement();
                cell.AddToClassList("pa-zcell");
                if (i % 3 != 2) cell.style.marginRight = 3;
                if (i / 3 != 2) cell.style.marginBottom = 3;
                i++;
                HoverTip.Set(cell, avgDef.Description);
                var val = new Label(avgDef.Text(z));
                val.AddToClassList("pa-zcell__v");
                val.AddToClassList("f-num-bd");
                cell.Add(val);
                // 打数と安打（例「(22-10)」＝22打数10安打。2026-12-02 オーナー指示）
                var den = new Label(z.State != MetricState.None && z.Denominator is { } d
                    ? "(" + (long)System.Math.Round(d) + "-" + (long)System.Math.Round(z.Numerator ?? 0) + ")" : "");
                den.AddToClassList("pa-zcell__n");
                den.AddToClassList("f-num");
                cell.Add(den);

                Color bg, fg;
                if (z.Value is not { } avg)
                {
                    bg = ZoneNoneBg;
                    fg = ZoneNoneText;
                }
                else
                {
                    var a = (float)avg;
                    bg = a <= 0.3f ? Color.Lerp(ZoneLow, ZoneMid, a / 0.3f) : Color.Lerp(ZoneMid, ZoneHigh, (a - 0.3f) / 0.7f);
                    fg = Luminance(bg) < 0.6f ? Color.white : Ink;
                    if (z.State == MetricState.Insufficient) fg.a = 0.45f;
                }
                cell.style.backgroundColor = bg;
                val.style.color = fg;
                den.style.color = new Color(fg.r, fg.g, fg.b, fg.a * 0.8f);
                cells.Add(cell);
            }
            Fill("pa-zone", cells.ToArray());
        }

        private static float Luminance(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        /// <summary>自己ベスト（2×2 の金の枠。値の単位は小さく添える）。範囲が大会別のときは「-」（前からの仕様）。</summary>
        private void RenderBest()
        {
            var keys = new[] { "1試合安打", "1試合打点", "1試合本塁打", "最高初速" };
            var boxes = keys.Select((k, i) =>
            {
                var text = _view.Legacy.TryGetValue(k, out var t) ? t : "-";
                var cut = 0;
                while (cut < text.Length && (char.IsDigit(text[cut]) || text[cut] == '.' || text[cut] == '-')) cut++;
                var box = new VisualElement();
                box.AddToClassList("pa-best__box");
                if (i % 2 == 0) box.AddToClassList("pa-best__box--gap");
                var line = new VisualElement();
                line.AddToClassList("pa-best__vline");
                line.Add(Cell(cut > 0 ? text.Substring(0, cut) : text, "pa-best__v", "f-num-bd"));
                if (cut > 0 && cut < text.Length) line.Add(Cell(text.Substring(cut), "pa-best__u", "f-minor"));
                box.Add(line);
                box.Add(Cell(k, "pa-best__k", "f-body"));
                return box;
            }).ToList();
            var top = new VisualElement();
            top.AddToClassList("pa-best__row");
            top.AddToClassList("pa-best__row--gap");
            top.Add(boxes[0]); top.Add(boxes[1]);
            var bottom = new VisualElement();
            bottom.AddToClassList("pa-best__row");
            bottom.Add(boxes[2]); bottom.Add(boxes[3]);
            Fill("pa-best", top, bottom);
        }

        /// <summary>対戦・場面の表（切り口 × 分母・棒・率・OPS）。棒は率の値で伸ばす（1.000 で満タン）。下限未満の行は薄く。</summary>
        private void RenderSplitTable(string host, List<PlayerAnalyticsSplitRow> splits, string denLabel, string avgLabel, string opsLabel,
            string avgId, string opsId, bool allPitches = false)
        {
            var head = new VisualElement();
            head.AddToClassList("pa-shead");
            head.Add(Cell("", "pa-sth", "pa-s-label"));
            head.Add(Cell(denLabel, "pa-sth", "pa-s-den"));
            head.Add(new VisualElement { name = "spacer" });
            head[2].AddToClassList("pa-s-bar");
            var avgHead = Cell(avgLabel, "pa-sth", "pa-s-avg");
            Tip(avgHead, Catalog[avgId]);
            head.Add(avgHead);
            var opsHead = Cell(opsLabel, "pa-sth", "pa-s-ops");
            Tip(opsHead, Catalog[opsId], allPitches);
            head.Add(opsHead);
            var rows = new List<VisualElement> { head };
            for (var i = 0; i < splits.Count; i++)
            {
                var s = splits[i];
                var row = ERow(i < splits.Count - 1);
                var dim = s.Average.State != MetricState.Normal;
                if (dim) row.AddToClassList("pa-dim");
                row.Add(Cell(s.Name, "pa-std", "pa-s-label"));
                row.Add(Cell(s.Average.Denominator is { } d ? ((long)System.Math.Round(d)).ToString() : "0", "pa-std", "pa-s-den", "f-num"));
                var bar = Bar(s.Average.Value);
                bar.AddToClassList("pa-s-bar");
                row.Add(bar);
                row.Add(Cell(Catalog[avgId].Text(s.Average), "pa-stv", "pa-s-avg", "f-num-bd"));
                row.Add(Cell(Catalog[opsId].Text(s.Ops), "pa-stv", "pa-s-ops", "f-num-bd"));
                rows.Add(row);
            }
            Fill(host, rows.ToArray());
        }

        private void RenderGames()
        {
            var head = _root.Q<VisualElement>("pa-games-head");
            if (head != null)
            {
                head.Clear();
                GameHeadCells(head, "pa-c-entry");
                var names = new[] { "打数", "安打", "本塁打", "打点", "四死球", "三振" };
                for (var i = 0; i < names.Length; i++)
                    head.Add(Cell(names[i], "pa-th", "pa-c-n50", i == names.Length - 1 ? "pa-cell-last" : null));
            }
            var host = _root.Q<ScrollView>("pa-games");
            if (host == null) return;
            host.Clear();
            foreach (var g in _view.RecentGames)
            {
                var bat = g.Row.Batting;
                var row = GameRowCells(g, "pa-c-entry", withHow: true);
                var nums = new[] { bat.AtBats, bat.Hits, bat.HomeRuns, bat.Rbi, bat.Walks + bat.HitByPitches, bat.StrikeOuts };
                for (var i = 0; i < nums.Length; i++) row.Add(Count(nums[i], "pa-c-n50", i == nums.Length - 1));
                host.Add(row);
            }
            FitRows(host, GameRowMin);
        }

        private static void GameHeadCells(VisualElement head, string entryClass)
        {
            head.Add(Cell("日付", "pa-th", "pa-c-date"));
            head.Add(Cell("大会", "pa-th", "pa-c-tourn"));
            head.Add(Cell("回戦", "pa-th", "pa-c-round"));
            head.Add(Cell("相手", "pa-th", "pa-c-label"));
            head.Add(Cell("結果", "pa-th", "pa-c-res"));
            head.Add(Cell("打順", "pa-th", "pa-c-order"));
            head.Add(Cell("守備", "pa-th", entryClass));
        }

        /// <summary>
        /// 試合の行の前半（日付・大会・回戦・相手・結果＝勝敗の札とスコア・打順・出場のしかた）。
        /// <paramref name="withHow"/>＝false は途中出場の札を出さない（登板の記録は「登板」の列にリリーフと出る）。
        /// </summary>
        private static VisualElement GameRowCells(PlayerAnalyticsGameRow g, string entryClass, bool withHow)
        {
            var row = new VisualElement();
            row.AddToClassList("pa-trow");
            row.Add(Cell(g.Date, "pa-td", "pa-c-date", "f-num"));
            row.Add(Cell(g.Tournament, "pa-td", "pa-c-tourn"));
            row.Add(Cell(g.Round, "pa-td", "pa-c-round"));
            row.Add(Cell(g.Opponent, "pa-td--name", "pa-c-label", "f-display"));
            var res = new VisualElement();
            res.AddToClassList("pa-c-res");
            res.Add(BoxChips.Outcome(g.Outcome));
            res.Add(Cell(g.Score, "pa-res__score", "f-num-bd"));
            row.Add(res);
            row.Add(Cell(g.Appearance?.Order ?? "", "pa-td", "pa-c-order", "f-body-bd"));
            var entry = BoxChips.Appearance(g.Appearance, withHow);
            entry.AddToClassList(entryClass);
            row.Add(entry);
            return row;
        }

        /// <summary>表の数字（0は細字の淡色）。</summary>
        private static Label Count(int n, string widthClass, bool last)
            => n == 0
                ? Cell("0", "pa-td--num", widthClass, "f-num", "pa-td--zero", last ? "pa-cell-last" : null)
                : Cell(n.ToString(), "pa-td--num", widthClass, "f-num-bd", last ? "pa-cell-last" : null);

        // ===== ［投球］（issue #1960） =====

        private void RenderPitching()
        {
            var v = _view;
            var p = v.Pitcher;

            FillTiles("pa-pit-big", p, "pa-tile--big", new[] { "D2", "D14" }, "D2", "D14", "D18", "D10");
            FillTiles("pa-pit-mid", p, "pa-tile--mid", null, "D3", "D1", "D19", "D4", "D5", "D7", "D20", "D21");
            // 小さいタイル10枚を5枚×2段に。後ろの4枚は投げ方（回転の向き・エクステンション・リリースの高さ・横位置。issue #2109）。
            // 2段とも5枚にして、上下の区切り線をそろえる
            FillTiles("pa-pit-small-a", p, "pa-tile--small", null, "D17", "D9", "D8", "D15", "D16");
            FillTiles("pa-pit-small-b", p, "pa-tile--small", null, "D13", "E3", "E6", "E7", "E8");

            RenderPitchTypes();

            // 変化量（点の色は球種チャートと同じ球種の色）
            var scatter = new MovementScatterView();
            scatter.SetDots(v.Movements.Select(m => (m.ArmSideCm, m.VerticalCm, PitchTypeStyle.DotColor(m.Type))));
            Fill("pa-move-chart", scatter);
            Fill("pa-move-legend", v.PitchTypes.Select(t =>
            {
                var item = new VisualElement();
                item.AddToClassList("pa-mleg");
                var dot = new VisualElement();
                dot.AddToClassList("pa-mleg__dot");
                dot.style.backgroundColor = PitchTypeStyle.DotColor(t.Type);
                item.Add(dot);
                item.Add(Cell(t.Name, "pa-mleg__label", "f-body"));
                return item;
            }).ToArray());

            var right = new LocationGridView();
            right.SetValues(v.PitchLocationRight);
            Fill("pa-loc-right", right);
            var left = new LocationGridView();
            left.SetValues(v.PitchLocationLeft);
            Fill("pa-loc-left", left);

            Fill("pa-reactions", new[] { "PC9", "PC8", "PC1", "PC2", "PC3", "PC4", "PC5", "PC6", "PC7" }
                .Where(p.ContainsKey).Select(id => BarRow(Catalog[id], p[id])).ToArray());

            RenderSplitTable("pa-pit-splits", v.PitchingSplits, "被打数", "被打率", "被OPS", "D10", "F13", allPitches: true);

            RenderOutings();
        }

        /// <summary>球種別の表に付ける幅（モックの列幅）と、値の下に棒を付ける列（割合の4列）。</summary>
        private static readonly Dictionary<string, int> PitchColumnWidth = new Dictionary<string, int>
        {
            ["F1"] = 36, ["F2"] = 54, ["F3"] = 44, ["F4"] = 44, ["F5"] = 52, ["F6"] = 50, ["F7"] = 50, ["F8"] = 76,
            ["F9"] = 52, ["F10"] = 66, ["F11"] = 44, ["F12"] = 48, ["F13"] = 46, ["F14"] = 48,
        };
        /// <summary>球種別の列見出しの折り方（14px のまま1行では入らないので2行に折る・issue #2837）。無い列は1行。</summary>
        private static readonly Dictionary<string, string> PitchColumnHead = new Dictionary<string, string>
        {
            ["F1"] = "投球\n数", ["F2"] = "使用\n率", ["F3"] = "平均\n球速", ["F4"] = "最高\n球速", ["F5"] = "平均\n回転数",
            ["F6"] = "平均\n縦変化", ["F7"] = "平均\n横変化", ["F8"] = "ストライク\n率", ["F9"] = "空振り\n率", ["F10"] = "コンタクト\n率",
            ["F11"] = "被打\n率", ["F12"] = "被長打\n率", ["F14"] = "奪三振\n率",
        };
        private static readonly HashSet<string> PitchColumnBars = new HashSet<string> { "F2", "F8", "F9", "F10" };

        private void RenderPitchTypes()
        {
            var v = _view;
            SetText("pa-ptype-n", v.AllPitches?.Denominator is { } n ? (long)System.Math.Round(n) + "球" : "");

            // 使用率の帯（球種の色・区切りの間2px）
            var usage = new List<VisualElement>();
            var shares = v.PitchTypes.Select(t => (t, share: t.Values.TryGetValue("F2", out var u) ? u.Value ?? 0 : 0)).Where(x => x.share > 0).ToList();
            for (var i = 0; i < shares.Count; i++)
            {
                var seg = new VisualElement();
                seg.style.flexGrow = (float)shares[i].share;
                seg.style.flexBasis = 0;
                seg.style.backgroundColor = PitchTypeStyle.DotColor(shares[i].t.Type);
                if (i < shares.Count - 1) seg.style.marginRight = 2;
                usage.Add(seg);
            }
            Fill("pa-ptype-usage", usage.ToArray());

            var head = _root.Q<VisualElement>("pa-ptype-head");
            if (head != null)
            {
                head.Clear();
                head.Add(Cell("", "pa-th", "pa-pt-name"));
                var cols = PlayerAnalyticsState.PitchTypeColumns;
                for (var i = 0; i < cols.Length; i++)
                {
                    var h = Cell(PitchColumnHead.TryGetValue(cols[i], out var headText) ? headText : Catalog[cols[i]].Name, "pa-th", i == cols.Length - 1 ? "pa-cell-last" : null);
                    h.style.width = PitchColumnWidth[cols[i]];
                    Tip(h, Catalog[cols[i]]);
                    head.Add(h);
                }
            }

            var host = _root.Q<ScrollView>("pa-ptype");
            if (host == null) return;
            host.Clear();
            foreach (var t in v.PitchTypes)
            {
                var color = PitchTypeStyle.DotColor(t.Type);
                var row = new VisualElement();
                row.AddToClassList("pa-trow");
                var name = new VisualElement();
                name.AddToClassList("pa-pt-name");
                var dot = new VisualElement();
                dot.AddToClassList("pa-pt-dot");
                dot.style.backgroundColor = color;
                name.Add(dot);
                name.Add(Cell(t.Name, "pa-pt-name__label", "f-display"));
                row.Add(name);
                var cols = PlayerAnalyticsState.PitchTypeColumns;
                for (var i = 0; i < cols.Length; i++)
                {
                    var id = cols[i];
                    var val = t.Values.TryGetValue(id, out var mv) ? mv : null;
                    var cell = new VisualElement();
                    cell.AddToClassList("pa-pt-cell");
                    if (i == cols.Length - 1) cell.AddToClassList("pa-cell-last");
                    cell.style.width = PitchColumnWidth[id];
                    if (val?.State == MetricState.Insufficient) cell.AddToClassList("pa-pt-cell--dim");
                    cell.Add(Cell(val is null ? "-" : Catalog[id].Text(val), "pa-pt-v", "f-num-bd"));
                    if (PitchColumnBars.Contains(id))
                    {
                        var bar = Bar(val?.Value);
                        ((VisualElement)bar.Q(className: "pa-fill")).style.backgroundColor = color;
                        cell.Add(bar);
                    }
                    row.Add(cell);
                }
                host.Add(row);
            }
            FitRows(host, PitchTypeRowMin);
        }

        private void RenderOutings()
        {
            var head = _root.Q<VisualElement>("pa-outings-head");
            if (head != null)
            {
                head.Clear();
                GameHeadCells(head, "pa-c-pos");
                head.Add(Cell("登板", "pa-th", "pa-c-n60"));
                var names = new[] { "投球回", "球数", "被安打", "奪三振", "四死球", "失点", "自責点" };
                for (var i = 0; i < names.Length; i++)
                    head.Add(Cell(names[i], "pa-th", "pa-c-n66", i == names.Length - 1 ? "pa-cell-last" : null));
            }
            var host = _root.Q<ScrollView>("pa-outings");
            if (host == null) return;
            host.Clear();
            foreach (var g in _view.Outings)
            {
                var pit = g.Row.Pitching;
                var row = GameRowCells(g, "pa-c-pos", withHow: false);
                row.Add(Cell(pit.Started ? "先発" : AppearanceView.HowText(AppearanceEntry.Relief), "pa-td", "pa-c-n60"));
                row.Add(Innings(pit.Outs));
                var nums = new[] { pit.Pitches, pit.Hits, pit.StrikeOuts, pit.WalksAndHitBatters, pit.Runs, pit.EarnedRuns };
                for (var i = 0; i < nums.Length; i++) row.Add(Count(nums[i], "pa-c-n66", i == nums.Length - 1));
                host.Add(row);
            }
            FitRows(host, GameRowMin);
        }

        /// <summary>投球回（整数＋小さな「1/3」「2/3」。⅓ ⅔ の字形が無いため＝UI の書体ルール）。</summary>
        private static VisualElement Innings(int outs)
        {
            var box = new VisualElement();
            box.AddToClassList("pa-c-n66");
            box.AddToClassList("pa-inn");
            box.style.marginRight = 8;
            var whole = outs / 3;
            box.Add(whole == 0 && outs % 3 == 0
                ? Cell("0", "pa-td--num", "f-num", "pa-td--zero")
                : Cell(whole.ToString(), "pa-td--num", "f-num-bd"));
            ((VisualElement)box[0]).style.marginRight = 0;
            if (outs % 3 != 0) box.Add(Cell(outs % 3 + "/3", "pa-inn__frac", "f-num"));
            return box;
        }

        // ===== ［比較］（issue #1961。今回のリデザインの対象外） =====

        private void RenderCompare()
        {
            var cmp = _compareIndex;
            for (var i = 0; i < _rosterRows.Count; i++)
                _rosterRows[i].EnableInClassList("pa-rrow--cmp", _tab == CompareTab && i == cmp);
            if (_tab != CompareTab) return;


            var has = cmp >= 0 && cmp != PlayerSelection.Index;
            Show("pa-cmp-empty", !has);
            Show("pa-cmp-body", has);
            if (!has)
            {
                Fill("pa-cmp-empty", UiComponents.EmptyState("比べる選手を左の一覧で選ぶ。"));
                return;
            }

            _compareView = _state.BuildView(cmp, (AnalyticsScopeSelection)_scope, _tourn.ForCompare, strictTournament: true);
            var a = _view;
            var b = _compareView;
            CompareRows("pa-cmp-bat", PlayerAnalyticsState.CompareBatting, a.Batter, b.Batter, a.Name, b.Name);
            CompareRows("pa-cmp-quality", PlayerAnalyticsState.CompareQuality, a.Batter, b.Batter, a.Name, b.Name);
            CompareRows("pa-cmp-disc", PlayerAnalyticsState.CompareDiscipline, a.Batter, b.Batter, a.Name, b.Name);
            var bothPitch = a.HasPitching && b.HasPitching;
            Show("pa-cmp-pit-card", bothPitch);
            if (bothPitch) CompareRows("pa-cmp-pit", PlayerAnalyticsState.ComparePitching, a.Pitcher, b.Pitcher, a.Name, b.Name);
        }

        /// <summary>2人の値を並べた行（良い側を太字の墨、サンプル不足は薄く）。見出しに2人の姓。</summary>
        private void CompareRows(string host, string[] ids, Dictionary<string, MetricValue> a, Dictionary<string, MetricValue> b,
            string nameA, string nameB)
        {
            var head = new VisualElement();
            head.AddToClassList("pa-chead");
            var spacer = new VisualElement();
            spacer.style.flexGrow = 1;
            head.Add(spacer);
            head.Add(Cell(FamilyName(nameA), "pa-chead__name", "f-display"));
            head.Add(Cell(FamilyName(nameB), "pa-chead__name", "f-display"));
            var rows = new List<VisualElement> { head };
            foreach (var id in ids)
            {
                if (!a.TryGetValue(id, out var va) || !b.TryGetValue(id, out var vb)) continue;
                var def = Catalog[id];
                var better = PlayerAnalyticsState.Better(def, va, vb);
                var row = new VisualElement();
                row.AddToClassList("pa-crow");
                Tip(row, def);
                row.Add(Cell(def.Name, "pa-crow__k"));
                row.Add(CompareValue(def, va, better == -1));
                row.Add(CompareValue(def, vb, better == 1));
                rows.Add(row);
            }
            Fill(host, rows.ToArray());
        }

        private static Label CompareValue(MetricDefinition def, MetricValue v, bool win)
            => Cell(def.Text(v), "pa-crow__v", win ? "f-num-bd" : "f-num", win ? "pa-crow__v--win" : null,
                v.State == MetricState.Insufficient ? "pa-crow__v--dim" : null);

        /// <summary>見出しの名前は姓だけ（全角空白の前）。列が狭いため。</summary>
        private static string FamilyName(string name)
        {
            var i = name.IndexOf('　');
            return i > 0 ? name.Substring(0, i) : name;
        }

        // ===== 部品の組み立て =====

        private List<VisualElement> FillKpis(string host, Dictionary<string, MetricValue> dict, params string[] ids)
        {
            var tiles = new List<VisualElement>();
            foreach (var id in ids)
            {
                if (!dict.TryGetValue(id, out var v)) continue;
                var tile = new MetricTileView { ShowDenominator = false };
                tile.SetMetric(Catalog[id], v, _view.Coefficients);
                tiles.Add(tile);
            }
            Fill(host, tiles.ToArray());
            return tiles;
        }

        /// <summary>枠の名前。英単語2つ（Release Height など）は幅に入らないので名前だけ2行に折る（issue #2837）。「出塁率 OBP」は折らない。</summary>
        private static string TileName(string name)
        {
            var sp = name.IndexOf(' ');
            if (sp <= 0 || name.IndexOf(' ', sp + 1) >= 0) return name;
            for (var i = 0; i < name.Length; i++)
                if (name[i] != ' ' && !(name[i] >= 'A' && name[i] <= 'z')) return name;
            return name.Substring(0, sp) + "\n" + name.Substring(sp + 1);
        }

        /// <summary>打撃成績・投手成績の1段（同じ幅の枠を横に並べる）。サンプル不足は値を薄く。</summary>
        private void FillTiles(string host, Dictionary<string, MetricValue> dict, string tierClass, string[] strong, params string[] ids)
        {
            var tiles = new List<VisualElement>();
            var present = ids.Where(dict.ContainsKey).ToList();
            for (var i = 0; i < present.Count; i++)
            {
                var id = present[i];
                var v = dict[id];
                var def = Catalog[id];
                var tile = new VisualElement();
                tile.AddToClassList("pa-tile");
                tile.AddToClassList(tierClass);
                if (strong != null && strong.Contains(id)) tile.AddToClassList("pa-tile--strong");
                if (v.State == MetricState.Insufficient) tile.AddToClassList("pa-tile--dim");
                if (i == present.Count - 1) tile.style.marginRight = 0;
                Tip(tile, def);
                tile.Add(Cell(TileName(def.Name), "pa-tile__k", "f-body"));
                var value = Cell(def.Text(v), "pa-tile__v", "f-num-bd");
                // 投球回は端数だけ小さく組み（⅓ ⅔ の字形が無い＝書体ルール）（issue #2126）
                if (def.Format == MetricFormat.Innings)
                {
                    UiComponents.SetInnings(value, value.text);
                }
                // 投手成績の2段目は8枠の幅を名前の文字数に合わせて配分する（14px の名前が隣に食い込まない・issue #2837）
                if (host == "pa-pit-mid") tile.style.flexGrow = def.Name.Length + (def.Format == MetricFormat.Innings ? 1.2f : 0f);
                tile.Add(value);
                tiles.Add(tile);
            }
            Fill(host, tiles.ToArray());
        }

        /// <summary>Pull／Center／Oppo の1項目（見出しと値、その下に棒）。</summary>
        private static VisualElement DirItem(MetricDefinition def, MetricValue v)
        {
            var item = new VisualElement();
            Tip(item, def);
            if (v.State == MetricState.Insufficient) item.AddToClassList("pa-dim");
            var line = new VisualElement();
            line.AddToClassList("pa-dir__line");
            line.Add(Cell(def.Name, "pa-dir__k", "f-body"));
            line.Add(Cell(def.Text(v), "pa-dir__v", "f-num-bd"));
            item.Add(line);
            item.Add(Bar(v.Value));
            return item;
        }

        /// <summary>割合の帯（区切りを値の比で分け、間を2px あける）と、その下の凡例（色の四角・名前・値）。</summary>
        private static VisualElement[] Share(Dictionary<string, MetricValue> dict, params (string Id, string Seg)[] parts)
        {
            var bar = new VisualElement();
            bar.AddToClassList("pa-sharebar");
            var segs = parts.Where(p => dict.TryGetValue(p.Id, out var v) && v.Value is > 0).ToList();
            if (segs.Count == 0) bar.style.backgroundColor = (Color)new Color32(0xec, 0xe8, 0xdf, 0xff);
            for (var i = 0; i < segs.Count; i++)
            {
                var v = dict[segs[i].Id];
                var seg = new VisualElement();
                seg.AddToClassList("pa-sharebar__seg");
                seg.AddToClassList("pa-seg--" + segs[i].Seg);
                seg.style.flexGrow = (float)v.Value.Value;
                seg.style.flexBasis = 0;
                if (i < segs.Count - 1) seg.style.marginRight = 2;
                HoverTip.Set(seg, Catalog[segs[i].Id].Name);
                bar.Add(seg);
            }

            var legend = new VisualElement();
            legend.AddToClassList("pa-sharelegend");
            foreach (var (id, segClass) in parts)
            {
                if (!dict.TryGetValue(id, out var v)) continue;
                var def = Catalog[id];
                var item = new VisualElement();
                item.AddToClassList("pa-sharelegend__item");
                Tip(item, def);
                if (v.State == MetricState.Insufficient) legend.AddToClassList("pa-dim");
                var sq = new VisualElement();
                sq.AddToClassList("pa-sharelegend__sq");
                sq.AddToClassList("pa-seg--" + segClass);
                item.Add(sq);
                item.Add(Cell(def.Name, "pa-sharelegend__k", "f-body"));
                item.Add(Cell(def.Text(v), "pa-sharelegend__v", "f-num-bd"));
                legend.Add(item);
            }
            return new[] { bar, legend };
        }

        /// <summary>打球の質の残りの項目の1列（見出しと値を左右に。％の項目は下に橙の棒）。</summary>
        private static VisualElement QualityColumn(Dictionary<string, MetricValue> dict, bool gap, params (string Id, bool Bar)[] items)
        {
            var col = new VisualElement();
            col.AddToClassList("pa-qgrid__col");
            if (gap) col.AddToClassList("pa-qgrid__col--gap");
            foreach (var (id, withBar) in items)
            {
                if (!dict.TryGetValue(id, out var v)) continue;
                var def = Catalog[id];
                var item = new VisualElement();
                item.AddToClassList("pa-qitem");
                Tip(item, def);
                if (v.State == MetricState.Insufficient) item.AddToClassList("pa-dim");
                var line = new VisualElement();
                line.AddToClassList("pa-qitem__line");
                line.Add(Cell(def.Name, "pa-qitem__k", "f-body"));
                line.Add(Cell(def.Text(v), "pa-qitem__v", "f-num-bd"));
                item.Add(line);
                if (withBar) item.Add(Bar(v.Value));
                col.Add(item);
            }
            return col;
        }

        /// <summary>能力の1行（能力名・ランクのチップ・棒・数値）。色はゲーム全体のランク色（RankPalette）。</summary>
        private static VisualElement AbilityRow(AbilityBar a, bool line)
        {
            var row = ERow(line);
            row.AddToClassList("pa-arow");
            row.Add(Cell(a.Label, "pa-arow__k", "f-body"));
            var chip = new VisualElement();
            chip.AddToClassList("pa-arow__chip");
            if (!a.HideBar) chip.Add(UiComponents.RankChip(a.Grade));
            row.Add(chip);
            if (a.HideBar)
            {
                var spacer = new VisualElement();
                spacer.style.flexGrow = 1;
                row.Add(spacer);
            }
            else
            {
                var bar = Bar(a.Pct);
                ((VisualElement)bar.Q(className: "pa-fill")).style.backgroundColor = RankPalette.Of(a.Grade);
                row.Add(bar);
            }
            row.Add(Cell(a.HideBar && !string.IsNullOrEmpty(a.Unit) ? a.Value + a.Unit : a.Value.ToString(), "pa-arow__v", "f-num-bd"));
            return row;
        }

        /// <summary>指標の行（名前＋値・高さは均等）。名前にカーソルを合わせると説明。サンプル不足は値を薄く。</summary>
        private static VisualElement MetricKv(Dictionary<string, MetricValue> dict, string id, bool line)
        {
            if (!dict.TryGetValue(id, out var v)) return null;
            var def = Catalog[id];
            var row = Kv(def.Name, def.Text(v), v.State == MetricState.Insufficient, line);
            Tip(row, def);
            return row;
        }

        /// <summary>旧カウンタの行（犠打・犠飛）。大会別では「-」（前からの仕様）。</summary>
        private VisualElement LegacyKv(string key, bool line)
            => Kv(key, _view.Legacy.TryGetValue(key, out var t) ? t : "-", false, line);

        private static VisualElement Kv(string key, string value, bool dim, bool line)
        {
            var row = ERow(line);
            row.AddToClassList("pa-kv");
            if (dim) row.AddToClassList("pa-dim");
            row.Add(Cell(key, "pa-kv__k", "f-body"));
            row.Add(Cell(value, "pa-kv__v", "f-num-bd"));
            return row;
        }

        /// <summary>棒の行（選球眼・打者の反応。棒の長さ＝値、100% で満タン）。</summary>
        private static VisualElement BarRow(MetricDefinition def, MetricValue v)
        {
            var row = ERow(false);
            row.AddToClassList("pa-brow");
            if (v.State == MetricState.Insufficient) row.AddToClassList("pa-dim");
            Tip(row, def);
            row.Add(Cell(def.Name, "pa-brow__k", "f-body"));
            row.Add(Bar(v.Value));
            row.Add(Cell(def.Text(v), "pa-brow__v", "f-num-bd"));
            return row;
        }

        /// <summary>棒（地 #ece8df・塗りはカードの色）。値は 0〜1（null は空）。</summary>
        private static VisualElement Bar(double? value)
        {
            var track = new VisualElement();
            track.AddToClassList("pa-track");
            var fill = new VisualElement();
            fill.AddToClassList("pa-fill");
            fill.style.width = Length.Percent(Mathf.Clamp01((float)(value ?? 0)) * 100f);
            track.Add(fill);
            return track;
        }

        /// <summary>
        /// 英語の名前の指標に、マウスを乗せている間だけ日本語の説明を出す（2026-12-02 オーナー指示）。
        /// 名前が日本語だけの指標（打数・安打など）には付けない。
        /// </summary>
        private static void Tip(VisualElement el, MetricDefinition def, bool allPitches = false)
        {
            HoverTip.Attach(el, MetricTips.DescriptionFor(def, allPitches));
        }

        /// <summary>高さを均等に分ける行（line＝下に淡い1px線）。</summary>
        private static VisualElement ERow(bool line)
        {
            var row = new VisualElement();
            row.AddToClassList("pa-erow");
            if (line) row.AddToClassList("pa-erow--line");
            return row;
        }

        private static VisualElement Column(string classes, params VisualElement[] children)
        {
            var col = new VisualElement();
            foreach (var c in classes.Split(' ')) col.AddToClassList(c);
            col.AddToClassList("pa-even");
            foreach (var c in children) if (c != null) col.Add(c);
            return col;
        }

        private static VisualElement Legend(string label, string dotClass)
        {
            var item = new VisualElement();
            item.AddToClassList("pa-legend__item");
            var dot = new VisualElement();
            dot.AddToClassList("pa-legend__dot");
            dot.AddToClassList(dotClass);
            item.Add(dot);
            item.Add(Cell(label, "pa-legend__label", "f-body"));
            return item;
        }

        /// <summary>表の行を、表の高さを行数で割った高さにそろえる（下限より低くなる行数なら下限の高さで、表の中だけスクロール）。</summary>
        private static void FitRows(ScrollView sv, float minRow)
        {
            var rows = sv.contentContainer.Children().ToList();
            if (rows.Count == 0) return;
            var h = sv.contentViewport.layout.height;
            if (float.IsNaN(h) || h <= 0) return;
            var each = Mathf.Max(minRow, Mathf.Floor(h / rows.Count));
            foreach (var r in rows) r.style.height = each;
        }

        private static Label Cell(string text, params string[] classes)
        {
            var l = new Label(text);
            foreach (var c in classes) if (!string.IsNullOrEmpty(c)) l.AddToClassList(c);
            if (!classes.Any(c => c != null && c.StartsWith("f-"))) l.AddToClassList("f-body");
            return l;
        }

        // ===== 補助 =====

        private void SetText(string name, string text)
        {
            var l = _root.Q<Label>(name);
            if (l != null) l.text = text;
        }

        private void Show(string name, bool visible)
        {
            var el = _root.Q<VisualElement>(name);
            if (el != null) el.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void Fill(string hostName, params VisualElement[] children)
        {
            var host = _root.Q<VisualElement>(hostName);
            if (host == null) return;
            host.Clear();
            foreach (var c in children) if (c != null) host.Add(c);
        }
    }
}
