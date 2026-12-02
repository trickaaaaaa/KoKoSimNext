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
    /// 選手分析（別画面・全幅・縦レール。設計書24 §14・issue #1959／親 #1913 オーナー決定・案B）。
    /// 選手詳細（PlayerList の右ペイン）から入る。レールは 概要／打撃／打球／選球眼 の4つだけ
    /// （投球・球種・推移・比較は P5-3・P5-4 で中身ができるまで出さない）。
    /// 表示専用＝計算を持たない（<see cref="PlayerAnalyticsState"/> と MetricCatalog の式を並べるだけ）。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PlayerAnalyticsController : MonoBehaviour
    {
        private static readonly (string Page, string Label)[] Rail =
        {
            ("pa-page-overview", "概要"), ("pa-page-batting", "打撃"),
            ("pa-page-battedball", "打球"), ("pa-page-discipline", "選球眼"),
        };
        private static readonly string[] ScopeLabels = { "通算", "公式戦通算", "大会別" };

        // レール・範囲の選択は画面が持つ（選手を替えても留まる＝案Bの要件）。
        private int _tab;
        private int _scope;
        private int _tournIndex;

        private readonly PlayerAnalyticsState _state = new PlayerAnalyticsState();
        private VisualElement _root;
        private RadarChartView _radar;
        private PlayerAnalyticsView _view = new PlayerAnalyticsView();
        private readonly List<Label> _railItems = new List<Label>();

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;

            var back = _root.Q<Label>("pa-back");
            if (back != null) back.RegisterCallback<ClickEvent>(_ => ScreenRouter.Instance?.ShowDeferred("PlayerList"));

            _radar = new RadarChartView(_root.Q<VisualElement>("pa-ov-radar"), 0.34f, 1.3f, RadarLabelSize.Normal);

            BuildRail();

            var tourn = _root.Q<DropdownField>("pa-tourn");
            if (tourn != null) tourn.RegisterValueChangedCallback(e =>
            {
                _tournIndex = System.Math.Max(0, tourn.choices.IndexOf(e.newValue));
                Render();
            });

            Render();
        }

        private void BuildRail()
        {
            var host = _root.Q<VisualElement>("pa-rail");
            if (host == null) return;
            host.Clear();
            _railItems.Clear();
            for (var i = 0; i < Rail.Length; i++)
            {
                var index = i;
                var item = new Label(Rail[i].Label);
                item.AddToClassList("pa-rail__item");
                item.AddToClassList("f-body-md");
                item.RegisterCallback<ClickEvent>(_ => { _tab = index; ApplyTab(); });
                host.Add(item);
                _railItems.Add(item);
            }
        }

        /// <summary>選手・範囲が変わったときだけ集計し直す（issue #1959 完了条件）。</summary>
        private void Render()
        {
            _view = _state.BuildView(PlayerSelection.Index, (AnalyticsScopeSelection)_scope, _tournIndex);

            SetText("pa-number", _view.Number);
            SetText("pa-name", _view.Name);
            SetText("pa-school", _view.SchoolName);
            var gradeHost = _root.Q<VisualElement>("pa-gradechip");
            if (gradeHost != null) { gradeHost.Clear(); gradeHost.Add(UiComponents.GradeChip(_view.GradeYear, UiComponents.GradeChipSize.Sm)); }

            var abils = _root.Q<VisualElement>("pa-head-abils");
            if (abils != null)
            {
                abils.Clear();
                foreach (var a in _view.HeaderAbilities)
                {
                    var chip = new VisualElement();
                    chip.style.flexDirection = FlexDirection.Row;
                    chip.style.alignItems = Align.Center;
                    var lab = new Label(a.Label);
                    lab.AddToClassList("f-body");
                    lab.style.marginRight = 4;
                    chip.Add(lab);
                    chip.Add(string.IsNullOrEmpty(a.TypeLabel) ? UiComponents.RankChip(a.Grade) : UiComponents.TypeChip(a.TypeLabel));
                    abils.Add(chip);
                }
            }

            FillRows("pa-scope", UiComponents.SegTabs(ScopeLabels, _scope, i => { _scope = i; Render(); }));
            RenderTournamentDropdown();

            _radar.SetData(_view.Radar, _view.OverallGrade);

            RenderOverview();
            RenderBatting();
            RenderBattedBall();
            RenderDiscipline();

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

        private void ApplyTab()
        {
            for (var i = 0; i < Rail.Length; i++)
            {
                _railItems[i].EnableInClassList("pa-rail__item--on", i == _tab);
                Show(Rail[i].Page, i == _tab);
            }
        }

        // ===== 概要 =====

        private void RenderOverview()
        {
            var v = _view;
            var hasResults = v.HasBatting || v.HasPitching;
            Show("pa-ov-empty", !hasResults);
            FillRows("pa-ov-empty", hasResults
                ? System.Array.Empty<VisualElement>()
                : new[] { UiComponents.EmptyState("まだ試合に出ていない。", "公式戦・練習試合を終えるたびに増える。") });

            FillTiles("pa-ov-bat-tiles", v.Batter, v.HasBatting ? new[] { "A12", "A15", "A7", "A8" } : System.Array.Empty<string>());
            FillTiles("pa-ov-pit-tiles", v.Pitcher, v.HasPitching ? new[] { "D2", "D14", "D8" } : System.Array.Empty<string>());

            var preview = _root.Q<VisualElement>("pa-ov-preview");
            if (preview != null)
            {
                preview.Clear();
                if (v.HasBatting)
                {
                    preview.Add(PreviewRow("打球", 2, MetricText(v.Batter, "B6"), MetricText(v.Batter, "B8"), MetricText(v.Batter, "B7")));
                    preview.Add(PreviewRow("選球眼", 3, MetricText(v.Batter, "C1"), MetricText(v.Batter, "C3")));
                    preview.Add(PreviewRow("打球品質", 2, MetricText(v.Batter, "B1"), MetricText(v.Batter, "B5")));
                    preview.Add(PreviewRow("対戦", 1, SplitText("対右", "G3"), SplitText("対左", "G4")));
                }
            }

            var selfBest = _root.Q<VisualElement>("pa-ov-selfbest");
            if (selfBest != null)
            {
                selfBest.Clear();
                if (v.HasBatting)
                    foreach (var k in new[] { "1試合安打", "1試合打点", "1試合本塁打", "最高初速" })
                        selfBest.Add(KvRow(k, v.Legacy.TryGetValue(k, out var t) ? t : "-"));
            }

            FillTiles("pa-ov-baserun", v.Batter, "A24SB", "A24CS", "A25", "A26");
        }

        // ===== 打撃 =====

        private void RenderBatting()
        {
            var v = _view;
            Show("pa-bat-empty", !v.HasBatting);
            FillRows("pa-bat-empty", v.HasBatting
                ? System.Array.Empty<VisualElement>()
                : new[] { UiComponents.EmptyState("まだ打席に立っていない。") });
            var tilesHost = _root.Q<VisualElement>("pa-bat-tiles");
            if (tilesHost != null)
            {
                tilesHost.Clear();
                if (v.HasBatting)
                {
                    foreach (var id in new[]
                    {
                        "A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8", "A9", "A10", "A11",
                        "A12", "A13", "A14", "A15", "A16", "A17", "A18", "A19", "A20", "A21", "A22", "A23",
                    })
                    {
                        var t = Tile(v.Batter, id);
                        if (t != null) tilesHost.Add(t);
                    }
                    foreach (var k in new[] { "犠打", "犠飛" })
                        tilesHost.Add(KvRow(k, v.Legacy.TryGetValue(k, out var t2) ? t2 : "-"));
                }
            }

            var splitHost = _root.Q<VisualElement>("pa-bat-split");
            if (splitHost != null)
            {
                splitHost.Clear();
                if (v.HasBatting)
                    foreach (var (id, label) in new[] { ("G3", "対右"), ("G4", "対左"), ("G8", "得点圏"), ("G1", "対強豪"), ("G2", "対弱小") })
                    {
                        if (!v.SplitAverage.TryGetValue(id, out var val)) continue;
                        var baseDef = MetricCatalog.Default["A12"];
                        var def = new MetricDefinition(baseDef.Id, label, baseDef.Description, baseDef.Subject,
                            baseDef.Format, baseDef.Baseline, baseDef.Compute, baseDef.Minimum);
                        var tile = new MetricTileView();
                        tile.SetMetric(def, val, v.Coefficients);
                        splitHost.Add(tile);
                    }
            }
        }

        // ===== 打球 =====

        private void RenderBattedBall()
        {
            var v = _view;
            Show("pa-bb-empty", !v.HasBatting);
            FillRows("pa-bb-empty", v.HasBatting
                ? System.Array.Empty<VisualElement>()
                : new[] { UiComponents.EmptyState("まだ打席に立っていない。") });

            var donutType = _root.Q<VisualElement>("pa-bb-donut-type");
            if (donutType != null)
            {
                donutType.Clear();
                if (v.HasBatting) donutType.Add(Donut(v.Batter, new[] { "B6", "B8", "B7" }));
            }

            var spray = _root.Q<VisualElement>("pa-bb-spray");
            if (spray != null)
            {
                spray.Clear();
                if (v.HasBatting) spray.Add(Spray(v.Batter));
            }

            var donutQuality = _root.Q<VisualElement>("pa-bb-donut-quality");
            if (donutQuality != null)
            {
                donutQuality.Clear();
                if (v.HasBatting) donutQuality.Add(Donut(v.Batter, new[] { "B1", "B2", "B3" }));
            }

            FillTiles("pa-bb-tiles", v.Batter, v.HasBatting ? new[] { "B4", "B5", "B9", "B13", "B14", "B15", "B16" } : System.Array.Empty<string>());
        }

        // ===== 選球眼 =====

        private void RenderDiscipline()
        {
            var v = _view;
            Show("pa-disc-empty", !v.HasBatting);
            FillRows("pa-disc-empty", v.HasBatting
                ? System.Array.Empty<VisualElement>()
                : new[] { UiComponents.EmptyState("まだ打席に立っていない。") });
            FillTiles("pa-disc-swing", v.Batter, v.HasBatting ? new[] { "C1", "C2", "C3" } : System.Array.Empty<string>());
            FillTiles("pa-disc-contact", v.Batter, v.HasBatting ? new[] { "C4", "C5", "C6", "C7" } : System.Array.Empty<string>());
            FillTiles("pa-disc-other", v.Batter, v.HasBatting ? new[] { "C8", "C9" } : System.Array.Empty<string>());
        }

        // ===== 部品組み立て =====

        private VisualElement Tile(Dictionary<string, MetricValue> dict, string id)
        {
            if (!dict.TryGetValue(id, out var v)) return null;
            var tile = new MetricTileView();
            tile.SetMetric(MetricCatalog.Default[id], v, _view.Coefficients);
            return tile;
        }

        private void FillTiles(string host, Dictionary<string, MetricValue> dict, params string[] ids)
        {
            var box = _root.Q<VisualElement>(host);
            if (box == null) return;
            box.Clear();
            foreach (var id in ids)
            {
                var t = Tile(dict, id);
                if (t != null) box.Add(t);
            }
        }

        private VisualElement Donut(Dictionary<string, MetricValue> dict, string[] ids)
        {
            var shares = new List<MetricShare>();
            foreach (var id in ids)
                if (dict.TryGetValue(id, out var v)) shares.Add(MetricShare.From(MetricCatalog.Default[id], v));
            var donut = new DonutChartView();
            donut.SetData(shares, new[] { "cat-1", "cat-2", "cat-3" });
            return donut;
        }

        private VisualElement Spray(Dictionary<string, MetricValue> dict)
        {
            MetricShare S(string id) => dict.TryGetValue(id, out var v) ? MetricShare.From(MetricCatalog.Default[id], v) : default;
            var roster = RosterService.Active;
            var index = System.Math.Max(0, System.Math.Min(PlayerSelection.Index, roster.Count - 1));
            var pullOnLeft = roster.Count > 0 && roster[index].Bats != KokoSim.Engine.Players.Handedness.Left;
            var chart = new SprayChartView();
            chart.SetData(S("B10"), S("B11"), S("B12"), pullOnLeft, (float)_view.Coefficients.CenterHalfWidthDeg);
            return chart;
        }

        private string MetricText(Dictionary<string, MetricValue> dict, string id)
        {
            if (!dict.TryGetValue(id, out var v)) return "-";
            var def = MetricCatalog.Default[id];
            return def.Name + " " + def.Text(v);
        }

        private string SplitText(string label, string splitId)
        {
            if (!_view.SplitAverage.TryGetValue(splitId, out var v)) return label + " -";
            var den = v.Denominator is { } d ? "(" + (long)System.Math.Round(d) + ")" : "";
            return label + " " + MetricCatalog.Default["A12"].Text(v) + den;
        }

        private VisualElement PreviewRow(string label, int targetTab, params string[] valueTexts)
        {
            var row = new VisualElement();
            row.AddToClassList("pa-ov-row");
            var lab = new Label(label);
            lab.AddToClassList("pa-ov-row__label");
            lab.AddToClassList("f-body-bd");
            row.Add(lab);
            var vals = new VisualElement();
            vals.AddToClassList("pa-ov-row__vals");
            foreach (var t in valueTexts)
            {
                var l = new Label(t);
                l.AddToClassList("f-num");
                vals.Add(l);
            }
            row.Add(vals);
            row.RegisterCallback<ClickEvent>(_ => { _tab = targetTab; ApplyTab(); });
            return row;
        }

        private static VisualElement KvRow(string key, string value)
        {
            var row = new VisualElement();
            row.AddToClassList("pa-kv-row");
            var k = new Label(key);
            k.AddToClassList("pa-kv-row__k");
            k.AddToClassList("f-body");
            row.Add(k);
            var v = new Label(value);
            v.AddToClassList("pa-kv-row__v");
            v.AddToClassList("f-num");
            row.Add(v);
            return row;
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

        private void FillRows(string hostName, params VisualElement[] rows)
        {
            var host = _root.Q<VisualElement>(hostName);
            if (host == null) return;
            host.Clear();
            foreach (var row in rows) host.Add(row);
        }
    }
}
