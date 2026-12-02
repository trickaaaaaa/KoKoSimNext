using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Unity.Components;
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
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PlayerAnalyticsController : MonoBehaviour
    {
        private static readonly string[] ScopeLabels = { "通算", "公式戦通算", "大会別" };
        private static readonly (string Page, string Label)[] Tabs =
        {
            ("pa-page-batting", "打撃"), ("pa-page-pitching", "投球"), ("pa-page-compare", "比較"),
        };
        private const int PitchingTab = 1;
        private const int CompareTab = 2;

        // タブ・範囲の選択は画面が持つ（選手を替えても留まる）。
        private int _tab;
        private int _scope;
        private int _tournIndex;
        /// <summary>比べる相手（名簿の添字。-1＝まだ選んでいない）。［比較］タブを開いている間に一覧で押すと決まる。</summary>
        private int _compareIndex = -1;
        private PlayerAnalyticsView _compareView;

        private readonly PlayerAnalyticsState _state = new PlayerAnalyticsState();
        private VisualElement _root;
        private PlayerAnalyticsView _view = new PlayerAnalyticsView();
        private readonly List<Label> _tabItems = new List<Label>();
        private readonly List<VisualElement> _rosterRows = new List<VisualElement>();

        private static MetricCatalog Catalog => MetricCatalog.Default;

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;

            var back = _root.Q<Label>("pa-back");
            if (back != null) back.RegisterCallback<ClickEvent>(_ => ScreenRouter.Instance?.ShowDeferred("PlayerList"));

            BuildTabs();

            var tourn = _root.Q<DropdownField>("pa-tourn");
            if (tourn != null) tourn.RegisterValueChangedCallback(e =>
            {
                _tournIndex = System.Math.Max(0, tourn.choices.IndexOf(e.newValue));
                Render();
            });

            KokoSim.Unity.Components.ScoreboardStrip.Fill(_root);
            TopBarMeters.Fill(_root);   // 部費残高・名声（ManagerService 単一ソース）

            BuildRoster();
            Render();
        }

        // ===== 枠（一覧・タブ・範囲） =====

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
                        _compareIndex = index == PlayerSelection.Index ? -1 : index;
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
                item.AddToClassList("f-body-md");
                item.RegisterCallback<ClickEvent>(_ => { _tab = index; ApplyTab(); RenderCompare(); });
                host.Add(item);
                _tabItems.Add(item);
            }
        }

        private void ApplyTab()
        {
            // 投球の記録が無い選手には［投球］を出さない（出し分けは記録の有無だけ）。
            if (_tab == PitchingTab && !_view.HasPitching) _tab = 0;
            for (var i = 0; i < Tabs.Length; i++)
            {
                _tabItems[i].EnableInClassList("pa-tab--on", i == _tab);
                _tabItems[i].style.display = i == PitchingTab && !_view.HasPitching ? DisplayStyle.None : DisplayStyle.Flex;
                Show(Tabs[i].Page, i == _tab);
            }
        }

        /// <summary>選手・範囲が変わったときだけ集計し直す。</summary>
        private void Render()
        {
            _view = _state.BuildView(PlayerSelection.Index, (AnalyticsScopeSelection)_scope, _tournIndex);

            for (var i = 0; i < _rosterRows.Count; i++) _rosterRows[i].EnableInClassList("pa-rrow--on", i == PlayerSelection.Index);

            SetText("pa-number", _view.Number);
            SetText("pa-name", _view.Name);
            SetText("pa-meta", _view.ThrowsBats + "　" + _view.SchoolName);
            Fill("pa-gradechip", UiComponents.GradeChip(_view.GradeYear, UiComponents.GradeChipSize.Sm));
            Fill("pa-overall", UiComponents.RankChip(_view.OverallGrade));

            FillKpis("pa-kpi-bat", _view.Batter, "A12", "A15", "A7", "A8");
            if (_view.HasPitching) FillKpis("pa-kpi-pit", _view.Pitcher, "D2", "D14", "D8");
            else Fill("pa-kpi-pit");
            Show("pa-kpi-sep", _view.HasPitching);
            Show("pa-kpi-pit", _view.HasPitching);

            Fill("pa-scope", UiComponents.SegTabs(ScopeLabels, _scope, i => { _scope = i; Render(); }));
            RenderTournamentDropdown();

            RenderBatting();
            if (_view.HasPitching) RenderPitching();
            RenderCompare();

            ApplyTab();
        }

        private void RenderTournamentDropdown()
        {
            var tourn = _root.Q<DropdownField>("pa-tourn");
            if (tourn == null) return;
            var hasOptions = _view.TournamentOptions.Count > 0;
            tourn.style.display = _scope == 2 && hasOptions ? DisplayStyle.Flex : DisplayStyle.None;
            if (!hasOptions) return;
            var labels = _view.TournamentOptions.Select(o => o.Label).ToList();
            tourn.choices = labels;
            _tournIndex = System.Math.Max(0, System.Math.Min(_tournIndex, labels.Count - 1));
            tourn.SetValueWithoutNotify(labels[_tournIndex]);
        }

        // ===== ［打撃］ =====

        private void RenderBatting()
        {
            var v = _view;
            var b = v.Batter;

            FillMetricRows("pa-bat-line-l", b, "A12", "A13", "A14", "A15", "A19", "A20", "A18");
            FillMetricRows("pa-bat-line-r", b, "A2", "A4", "A7", "A8", "A11", "A16", "A17");

            // 打球方向（点の図＋Pull／Center／Oppo）
            var dots = new SprayDotsView();
            dots.SetDots(v.SprayDots.Select(d => (d.X, d.Y, DotStyle(d.Kind))));
            Fill("pa-spray-chart", dots);
            SetText("pa-spray-n", b.TryGetValue("B6", out var gb) && gb.Denominator is { } n ? (long)System.Math.Round(n) + "打球" : "");
            FillMetricRows("pa-spray-dir", b, v.PullOnLeft ? new[] { "B10", "B11", "B12" } : new[] { "B12", "B11", "B10" });
            Fill("pa-spray-legend",
                Legend("本塁打", "pa-dot--hr"), Legend("長打", "pa-dot--xbh"), Legend("単打", "pa-dot--single"), Legend("アウト", "pa-dot--out"));

            // 打球の質（GB／LD／FB と Hard／Med／Soft の帯、その下に値）
            Fill("pa-quality-bars",
                ShareBar(b, ("B6", "pa-gb"), ("B8", "pa-ld"), ("B7", "pa-fb")),
                ShareLegend(b, ("B6", "pa-gb"), ("B8", "pa-ld"), ("B7", "pa-fb")),
                ShareBar(b, ("B1", "pa-hard"), ("B2", "pa-med"), ("B3", "pa-soft")),
                ShareLegend(b, ("B1", "pa-hard"), ("B2", "pa-med"), ("B3", "pa-soft")));
            FillMetricRows("pa-quality-l", b, "B4", "B13", "B15", "B9");
            FillMetricRows("pa-quality-r", b, "B5", "B14", "B16");

            // 能力（見える能力。弾道・選球眼は出さない）
            Fill("pa-abilities", v.Abilities.Select(a => UiComponents.AbilityRow(new AbilityRowData
            {
                Label = a.Label, Value = a.Value.ToString(), Pct = a.Pct, Grade = a.Grade, TypeLabel = a.TypeLabel,
                Size = AbilityRowSize.Compact,
            })).ToArray());

            RenderZone();

            Fill("pa-discipline", new[] { "C1", "C2", "C3", "C4", "C5", "C6", "C7", "C8", "C9" }
                .Where(b.ContainsKey).Select(id => BarRow(Catalog[id], b[id])).ToArray());

            RenderSplits();

            Fill("pa-best", new[] { "1試合安打", "1試合打点", "1試合本塁打", "最高初速" }
                .Select(k => KvRow(k, v.Legacy.TryGetValue(k, out var t) ? t : "-", false)).ToArray());
            FillMetricRows("pa-run", b, "A24SB", "A24CS", "A25", "A26");

            RenderGames();

            Fill("pa-extra",
                MetricRow(b, "A1", true), MetricRow(b, "A3", true), MetricRow(b, "A5", true), MetricRow(b, "A6", true),
                MetricRow(b, "A9", true), MetricRow(b, "A10", true),
                KvRow("犠打", v.Legacy.TryGetValue("犠打", out var sh) ? sh : "-", false, true),
                KvRow("犠飛", v.Legacy.TryGetValue("犠飛", out var sf) ? sf : "-", false, true));
        }

        private static SprayDotStyle DotStyle(SprayDotKind k) => k switch
        {
            SprayDotKind.HomeRun => SprayDotStyle.HomeRun,
            SprayDotKind.ExtraBase => SprayDotStyle.ExtraBase,
            SprayDotKind.Single => SprayDotStyle.Single,
            _ => SprayDotStyle.Out,
        };

        /// <summary>ゾーン別打率（3×3）。本人の打率より高いマスは臙脂、低いマスは青。20打数未満は薄く・地の色なし。</summary>
        private void RenderZone()
        {
            var avgDef = Catalog["A12"];
            var mine = _view.Batter.TryGetValue("A12", out var a) ? a.Value : null;
            var cells = new List<VisualElement>();
            foreach (var z in _view.ZoneAverage)
            {
                var cell = new VisualElement();
                cell.AddToClassList("pa-zcell");
                var val = new Label(avgDef.Text(z));
                val.AddToClassList("pa-zcell__v");
                val.AddToClassList("f-num-bd");
                cell.Add(val);
                var den = new Label(z.Denominator is { } d ? "(" + (long)System.Math.Round(d) + ")" : "");
                den.AddToClassList("pa-zcell__n");
                den.AddToClassList("f-num");
                cell.Add(den);
                if (z.State == MetricState.None) cell.AddToClassList("pa-zcell--none");
                else if (z.State == MetricState.Insufficient) cell.AddToClassList("pa-zcell--dim");
                else if (mine is { } m && z.Value is { } zv && zv != m) cell.AddToClassList(zv > m ? "pa-zcell--hi" : "pa-zcell--lo");
                cells.Add(cell);
            }
            Fill("pa-zone", cells.ToArray());
        }

        private void RenderSplits()
            => RenderSplitTable("pa-splits", _view.BattingSplits, "打数", "打率 AVG", "OPS", "A12", "A15");

        /// <summary>対戦・場面の表（切り口 × 分母・率・OPS）。分母は率の指標の分母（打数／被打数）。下限未満の行は薄く。</summary>
        private void RenderSplitTable(string host, List<PlayerAnalyticsSplitRow> splits, string denLabel, string avgLabel, string opsLabel,
            string avgId, string opsId)
        {
            var head = new VisualElement();
            head.AddToClassList("pa-table__head");
            head.Add(Cell("", "pa-th", "pa-c-label"));
            head.Add(Cell(denLabel, "pa-th", "pa-c-num-s"));
            head.Add(Cell(avgLabel, "pa-th", "pa-c-num"));
            head.Add(Cell(opsLabel, "pa-th", "pa-c-num"));
            var rows = new List<VisualElement> { head };
            foreach (var s in splits)
            {
                var row = new VisualElement();
                row.AddToClassList("pa-trow");
                row.Add(Cell(s.Name, "pa-td", "pa-c-label"));
                var dim = s.Average.State != MetricState.Normal;
                row.Add(Cell(s.Average.Denominator is { } d ? ((long)System.Math.Round(d)).ToString() : "0", "pa-td", "pa-c-num-s", "f-num"));
                row.Add(Cell(Catalog[avgId].Text(s.Average), "pa-td--num", "pa-c-num", "f-num-bd", dim ? "pa-td--dim" : null));
                row.Add(Cell(Catalog[opsId].Text(s.Ops), "pa-td--num", "pa-c-num", "f-num-bd", dim ? "pa-td--dim" : null));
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
                head.Add(Cell("日付", "pa-th", "pa-c-date"));
                head.Add(Cell("大会", "pa-th", "pa-c-tourn"));
                head.Add(Cell("回戦", "pa-th", "pa-c-round"));
                head.Add(Cell("相手", "pa-th", "pa-c-label"));
                head.Add(Cell("結果", "pa-th", "pa-c-res"));
                foreach (var h in new[] { "打数", "安打", "本塁打", "打点", "四死球", "三振" }) head.Add(Cell(h, "pa-th", "pa-c-num-s"));
            }
            var host = _root.Q<ScrollView>("pa-games");
            if (host == null) return;
            host.Clear();
            foreach (var g in _view.RecentGames)
            {
                var bat = g.Row.Batting;
                var row = new VisualElement();
                row.AddToClassList("pa-trow");
                row.Add(Cell(g.Date, "pa-td", "pa-c-date", "f-num"));
                row.Add(Cell(g.Tournament, "pa-td", "pa-c-tourn"));
                row.Add(Cell(g.Round, "pa-td", "pa-c-round"));
                row.Add(Cell(g.Opponent, "pa-td--name", "pa-c-label", "f-display"));
                row.Add(Cell(g.Result, "pa-td", "pa-c-res", "f-num"));
                foreach (var n in new[] { bat.AtBats, bat.Hits, bat.HomeRuns, bat.Rbi, bat.Walks + bat.HitByPitches, bat.StrikeOuts })
                    row.Add(Cell(n.ToString(), "pa-td--num", "pa-c-num-s", "f-num-bd"));
                host.Add(row);
            }
        }

        // ===== ［投球］（issue #1960） =====

        private void RenderPitching()
        {
            var v = _view;
            var p = v.Pitcher;

            Fill("pa-pit-line-a", new[] { "D2", "D14", "D18", "D10", "D17", "D9" }.Select(id => MetricRow(p, id, false)).Where(r => r != null)
                .Select(r => { r.AddToClassList("pa-kv--pit"); return r; }).ToArray());
            Fill("pa-pit-line-b", new[] { "D3", "D1", "D4", "D5", "D7", "D6" }.Select(id => MetricRow(p, id, false)).Where(r => r != null)
                .Select(r => { r.AddToClassList("pa-kv--pit"); return r; }).ToArray());
            Fill("pa-pit-line-c", new[] { "D8", "D15", "D16", "D13" }.Select(id => MetricRow(p, id, false)).Where(r => r != null)
                .Select(r => { r.AddToClassList("pa-kv--pit"); return r; }).ToArray());

            RenderPitchTypes();

            // 変化量（球種の順番で色を決める＝球種別の表の見本の色と同じ）
            var slot = v.PitchTypes.Select((t, i) => (t.Type, i)).ToDictionary(x => x.Type, x => x.i);
            var scatter = new MovementScatterView();
            scatter.SetDots(v.Movements.Select(m => (m.ArmSideCm, m.VerticalCm, slot.TryGetValue(m.Type, out var s) ? s : 5)));
            Fill("pa-move-chart", scatter);
            Fill("pa-move-legend", v.PitchTypes.Select((t, i) => Legend(t.Name, "pa-sw--t" + System.Math.Min(i, 5))).ToArray());

            var right = new LocationGridView();
            right.SetValues(v.PitchLocationRight);
            Fill("pa-loc-right", right);
            var left = new LocationGridView();
            left.SetValues(v.PitchLocationLeft);
            Fill("pa-loc-left", left);

            Fill("pa-reactions", new[] { "PC9", "PC8", "PC1", "PC2", "PC3", "PC4", "PC5", "PC6", "PC7" }
                .Where(p.ContainsKey).Select(id => BarRow(Catalog[id], p[id])).ToArray());

            RenderSplitTable("pa-pit-splits", v.PitchingSplits, "被打数", "被打率", "被OPS", "D10", "F13");

            RenderOutings();
        }

        private void RenderPitchTypes()
        {
            var v = _view;
            SetText("pa-ptype-n", v.AllPitches?.Denominator is { } n ? (long)System.Math.Round(n) + "球" : "");
            var head = new VisualElement();
            head.AddToClassList("pa-trow");
            head.AddToClassList("pa-pthead");
            head.Add(Cell("", "pa-th", "pa-c-type"));
            foreach (var id in PlayerAnalyticsState.PitchTypeColumns)
            {
                var h = Cell(Catalog[id].Name, "pa-th", "pa-c-pt");
                h.style.whiteSpace = WhiteSpace.Normal;
                h.tooltip = Catalog[id].Description;
                head.Add(h);
            }
            var rows = new List<VisualElement> { head };
            for (var i = 0; i < v.PitchTypes.Count; i++)
            {
                var t = v.PitchTypes[i];
                var row = new VisualElement();
                row.AddToClassList("pa-trow");
                row.AddToClassList("pa-ptrow");
                var name = new VisualElement();
                name.AddToClassList("pa-c-type");
                var sw = new VisualElement();
                sw.AddToClassList("pa-legend__sw");
                sw.AddToClassList("pa-legend__sw--sq");
                sw.AddToClassList("pa-sw--t" + System.Math.Min(i, 5));
                name.Add(sw);
                name.Add(Cell(t.Name, "pa-td--name"));
                row.Add(name);
                foreach (var id in PlayerAnalyticsState.PitchTypeColumns)
                {
                    var val = t.Values.TryGetValue(id, out var mv) ? mv : null;
                    var c = Cell(val is null ? "-" : Catalog[id].Text(val), "pa-td--num", "pa-c-pt", "f-num-bd",
                        val?.State == MetricState.Insufficient ? "pa-td--dim" : null);
                    row.Add(c);
                }
                rows.Add(row);
            }
            Fill("pa-ptype", rows.ToArray());
        }

        private void RenderOutings()
        {
            var head = _root.Q<VisualElement>("pa-outings-head");
            if (head != null)
            {
                head.Clear();
                head.Add(Cell("日付", "pa-th", "pa-c-date"));
                head.Add(Cell("大会", "pa-th", "pa-c-tourn"));
                head.Add(Cell("回戦", "pa-th", "pa-c-round"));
                head.Add(Cell("相手", "pa-th", "pa-c-label"));
                head.Add(Cell("結果", "pa-th", "pa-c-res"));
                head.Add(Cell("登板", "pa-th", "pa-c-num-s"));
                foreach (var h in new[] { "投球回", "球数", "被安打", "奪三振", "四死球", "失点", "自責点" }) head.Add(Cell(h, "pa-th", "pa-c-num"));
            }
            var host = _root.Q<ScrollView>("pa-outings");
            if (host == null) return;
            host.Clear();
            foreach (var g in _view.Outings)
            {
                var pit = g.Row.Pitching;
                var row = new VisualElement();
                row.AddToClassList("pa-trow");
                row.Add(Cell(g.Date, "pa-td", "pa-c-date", "f-num"));
                row.Add(Cell(g.Tournament, "pa-td", "pa-c-tourn"));
                row.Add(Cell(g.Round, "pa-td", "pa-c-round"));
                row.Add(Cell(g.Opponent, "pa-td--name", "pa-c-label", "f-display"));
                row.Add(Cell(g.Result, "pa-td", "pa-c-res", "f-num"));
                row.Add(Cell(pit.Started ? "先発" : "救援", "pa-td", "pa-c-num-s"));
                row.Add(Innings(pit.Outs));
                foreach (var n in new[] { pit.Pitches, pit.Hits, pit.StrikeOuts, pit.WalksAndHitBatters, pit.Runs, pit.EarnedRuns })
                    row.Add(Cell(n.ToString(), "pa-td--num", "pa-c-num", "f-num-bd"));
                host.Add(row);
            }
        }

        /// <summary>投球回（整数＋小さな「1/3」「2/3」。⅓ ⅔ の字形が無いため＝UI の書体ルール）。</summary>
        private static VisualElement Innings(int outs)
        {
            var box = new VisualElement();
            box.AddToClassList("pa-c-num");
            box.style.flexDirection = FlexDirection.Row;
            box.style.justifyContent = Justify.FlexEnd;
            box.style.alignItems = Align.FlexEnd;
            box.Add(Cell((outs / 3).ToString(), "pa-td--num", "f-num-bd"));
            if (outs % 3 != 0) box.Add(Cell(" " + outs % 3 + "/3", "pa-td", "f-num"));
            return box;
        }

        // ===== ［比較］（issue #1961） =====

        private void RenderCompare()
        {
            for (var i = 0; i < _rosterRows.Count; i++)
                _rosterRows[i].EnableInClassList("pa-rrow--cmp", _tab == CompareTab && i == _compareIndex);
            if (_tab != CompareTab) return;

            var has = _compareIndex >= 0 && _compareIndex < _state.Count && _compareIndex != PlayerSelection.Index;
            Show("pa-cmp-empty", !has);
            Show("pa-cmp-body", has);
            if (!has)
            {
                Fill("pa-cmp-empty", UiComponents.EmptyState("比べる選手を左の一覧で選ぶ。"));
                return;
            }

            _compareView = _state.BuildView(_compareIndex, (AnalyticsScopeSelection)_scope, _tournIndex);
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
                row.tooltip = def.Description;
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
            var i = name.IndexOf('\u3000');
            return i > 0 ? name.Substring(0, i) : name;
        }

        // ===== 部品の組み立て =====

        private void FillKpis(string host, Dictionary<string, MetricValue> dict, params string[] ids)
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
        }

        private void FillMetricRows(string host, Dictionary<string, MetricValue> dict, params string[] ids)
            => Fill(host, ids.Select(id => MetricRow(dict, id, false)).Where(r => r != null).ToArray());

        /// <summary>指標の行（名前＋値）。名前にカーソルを合わせると説明。サンプル不足は値を薄く。</summary>
        private static VisualElement MetricRow(Dictionary<string, MetricValue> dict, string id, bool tight)
        {
            if (!dict.TryGetValue(id, out var v)) return null;
            var def = Catalog[id];
            var row = KvRow(def.Name, def.Text(v), v.State == MetricState.Insufficient, tight);
            row.tooltip = def.Description;
            return row;
        }

        private static VisualElement KvRow(string key, string value, bool dim, bool tight = false)
        {
            var row = new VisualElement();
            row.AddToClassList("pa-kv");
            if (tight) row.AddToClassList("pa-kv--tight");
            if (dim) row.AddToClassList("pa-kv--dim");
            var k = new Label(key);
            k.AddToClassList("pa-kv__k");
            k.AddToClassList("f-body");
            row.Add(k);
            var v = new Label(value);
            v.AddToClassList("pa-kv__v");
            v.AddToClassList("f-num-bd");
            row.Add(v);
            return row;
        }

        /// <summary>横棒の行（割合の指標。棒の長さ＝値）。</summary>
        private static VisualElement BarRow(MetricDefinition def, MetricValue v)
        {
            var row = new VisualElement();
            row.AddToClassList("pa-bar");
            if (v.State == MetricState.Insufficient) row.AddToClassList("pa-bar--dim");
            row.tooltip = def.Description;
            var k = new Label(def.Name);
            k.AddToClassList("pa-bar__k");
            k.AddToClassList("f-body");
            row.Add(k);
            var track = new VisualElement();
            track.AddToClassList("pa-bar__track");
            var fill = new VisualElement();
            fill.AddToClassList("pa-bar__fill");
            fill.style.width = Length.Percent(Mathf.Clamp01((float)(v.Value ?? 0)) * 100f);
            track.Add(fill);
            row.Add(track);
            var val = new Label(def.Text(v));
            val.AddToClassList("pa-bar__v");
            val.AddToClassList("f-num-bd");
            row.Add(val);
            return row;
        }

        private static VisualElement ShareBar(Dictionary<string, MetricValue> dict, params (string Id, string Color)[] parts)
        {
            var segs = new List<UiComponents.StackedBarSegment>();
            foreach (var (id, color) in parts)
                if (dict.TryGetValue(id, out var v) && v.Value is { } f)
                    segs.Add(new UiComponents.StackedBarSegment { StyleClass = color, Fraction = (float)f, Tooltip = Catalog[id].Name });
            return UiComponents.StackedBar(segs);
        }

        private static VisualElement ShareLegend(Dictionary<string, MetricValue> dict, params (string Id, string Color)[] parts)
        {
            var row = new VisualElement();
            row.AddToClassList("pa-qrow");
            foreach (var (id, color) in parts)
            {
                if (!dict.TryGetValue(id, out var v)) continue;
                var def = Catalog[id];
                var item = new VisualElement();
                item.AddToClassList("pa-qrow__item");
                item.tooltip = def.Description;
                var sw = new VisualElement();
                sw.AddToClassList("pa-legend__sw");
                sw.AddToClassList("pa-legend__sw--sq");
                sw.AddToClassList("pa-sw--" + color.Substring(3));
                item.Add(sw);
                var k = new Label(def.Name);
                k.AddToClassList("pa-qrow__k");
                k.AddToClassList("f-body");
                item.Add(k);
                var val = new Label(def.Text(v));
                val.AddToClassList("pa-qrow__v");
                val.AddToClassList("f-num-bd");
                item.Add(val);
                if (v.State == MetricState.Insufficient) row.AddToClassList("pa-qrow--dim");
                row.Add(item);
            }
            return row;
        }

        private static VisualElement Legend(string label, string swatchClass)
        {
            var item = new VisualElement();
            item.AddToClassList("pa-legend__item");
            var sw = new VisualElement();
            sw.AddToClassList("pa-legend__sw");
            sw.AddToClassList(swatchClass);
            item.Add(sw);
            var l = new Label(label);
            l.AddToClassList("pa-legend__label");
            l.AddToClassList("f-body");
            item.Add(l);
            return item;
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
