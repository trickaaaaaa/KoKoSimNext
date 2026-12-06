using System.Collections.Generic;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Unity.Components;
using KokoSim.Unity.Players;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Analytics
{
    /// <summary>
    /// ［一覧］タブ（issue #2107・設計書24 §14.0）。部員全員×列の表。値は <see cref="RosterTable"/>（MetricCalculator の値）を並べるだけで、
    /// 並び順・規定の判定は engine に置く。左の3列は <c>.pa-lst__fix</c>、見出しの行は <c>.pa-lst__hrow</c> を ScrollView の
    /// scrollOffset に合わせて動かして固定して見せる。
    /// </summary>
    public sealed partial class PlayerAnalyticsController
    {
        private const float ListColWidth = 80f;
        private const float ListFixedWidth = 210f;
        private const float ListNumWidth = 38f;
        private const float ListNameWidth = 112f;
        private const float ListGradeWidth = 40f;
        private static readonly string[] ListKindLabels = { "打撃", "投手" };

        private RosterTableKind _listKind = RosterTableKind.Batting;
        private RosterSort _listSort = RosterTableColumns.DefaultSort(RosterTableKind.Batting);
        private PlayerAnalyticsListView _list;

        private VisualElement _lstBody;
        private VisualElement _lstHeadRow;
        private readonly List<VisualElement> _lstFixed = new List<VisualElement>();
        private readonly Dictionary<int, VisualElement> _lstRows = new Dictionary<int, VisualElement>();
        private readonly Dictionary<string, List<(VisualElement Cell, List<Label> Values)>> _lstCells = new Dictionary<string, List<(VisualElement, List<Label>)>>();
        private readonly Dictionary<string, (VisualElement Head, Label Text, SortArrow Arrow)> _lstHeads = new Dictionary<string, (VisualElement, Label, SortArrow)>();
        private string _lstSortedColumn;

        private void InitList()
        {
            var sv = _root.Q<ScrollView>("pa-lst-scroll");
            if (sv == null) return;
            sv.horizontalScroller.valueChanged += _ => StickList(sv);
            sv.verticalScroller.valueChanged += _ => StickList(sv);
        }

        private void ScrollList(float x, float y)
        {
            var sv = _root.Q<ScrollView>("pa-lst-scroll");
            if (sv == null) return;
            sv.scrollOffset = new Vector2(x, y);
            StickList(sv);
        }

        private void StickList(ScrollView sv)
        {
            var o = sv.scrollOffset;
            foreach (var f in _lstFixed) f.style.left = o.x;
            if (_lstHeadRow != null) _lstHeadRow.style.top = o.y;
        }

        /// <summary>表を作り直す（範囲・打撃／投手の切り替え・大会の選び直しのとき）。並べ替えは覚えたまま。</summary>
        private void RenderList()
        {
            var sv = _root.Q<ScrollView>("pa-lst-scroll");
            if (sv == null || _list == null) return;
            var table = _list.Table(_listKind);

            Fill("pa-lst-kind", UiComponents.SegTabs(ListKindLabels, (int)_listKind, i =>
            {
                _listKind = (RosterTableKind)i;
                _listSort = RosterTableColumns.DefaultSort(_listKind);
                RenderList();
            }));
            SetText("pa-lst-count", table.Rows.Count + "名");

            sv.Clear();
            _lstFixed.Clear();
            _lstRows.Clear();
            _lstCells.Clear();
            _lstHeads.Clear();
            _lstSortedColumn = null;

            var cols = RosterTableColumns.Of(_listKind);
            var width = ListFixedWidth + cols.Count * ListColWidth;

            _lstBody = new VisualElement();
            _lstBody.AddToClassList("pa-lst__body");
            _lstBody.style.width = width;
            foreach (var r in table.Rows) _lstRows[r.Key] = BuildListRow(table, r, cols);

            _lstHeadRow = BuildListHead(table, cols, width);
            sv.Add(_lstBody);
            sv.Add(_lstHeadRow);   // 後から描かれる＝縦にずれてきた行の上に重なる

            ApplyListSort();
            sv.scrollOffset = Vector2.zero;
            StickList(sv);
        }

        private VisualElement BuildListHead(RosterTable table, IReadOnlyList<string> cols, float width)
        {
            var head = new VisualElement();
            head.AddToClassList("pa-lst__hrow");
            head.style.width = width;
            head.Add(Spacer());
            foreach (var id in cols)
            {
                var def = Catalog[id];
                var h = new VisualElement();
                h.AddToClassList("pa-lst__h");
                h.style.width = ListColWidth;
                var text = new Label(def.Name);
                text.AddToClassList("pa-lst__hl");
                text.AddToClassList("f-body");
                var arrow = new SortArrow();
                h.Add(text);
                h.Add(arrow);
                var column = id;
                h.RegisterCallback<ClickEvent>(_ =>
                {
                    _listSort = table.Press(_listSort, column);
                    ApplyListSort();
                });
                Tip(h, def);
                head.Add(h);
                _lstHeads[id] = (h, text, arrow);
            }

            var fix = new VisualElement();
            fix.AddToClassList("pa-lst__fixh");
            fix.style.width = ListFixedWidth;
            fix.Add(FixedHeadLabel("背番号", ListNumWidth, 8f, true));
            fix.Add(FixedHeadLabel("選手名", ListNameWidth, 6f, false));
            fix.Add(FixedHeadLabel("学年", ListGradeWidth, 0f, false));
            head.Add(fix);
            _lstFixed.Add(fix);
            return head;
        }

        private static Label FixedHeadLabel(string text, float width, float marginRight, bool right)
        {
            var l = new Label(text);
            l.AddToClassList("pa-lst__hl");
            l.AddToClassList("f-body");
            l.style.width = width;
            l.style.marginRight = marginRight;
            if (right) l.style.unityTextAlign = TextAnchor.LowerRight;
            return l;
        }

        private static VisualElement Spacer()
        {
            var s = new VisualElement();
            s.AddToClassList("pa-lst__spacer");
            s.style.width = ListFixedWidth;
            return s;
        }

        private VisualElement BuildListRow(RosterTable table, RosterTableRow row, IReadOnlyList<string> cols)
        {
            var person = _list.People[row.Key];
            var el = new VisualElement();
            el.AddToClassList("pa-lst__row");
            el.Add(Spacer());
            foreach (var id in cols)
            {
                var def = Catalog[id];
                var val = row.Values.TryGetValue(id, out var v) ? v : null;
                var values = new List<Label>();
                var cell = new VisualElement();
                cell.AddToClassList("pa-lst__c");
                cell.style.width = ListColWidth;
                if (val?.State == MetricState.Insufficient) cell.AddToClassList("pa-lst__c--thin");
                if (def.Format == MetricFormat.Innings && val?.Value is { } outs)
                {
                    var whole = (int)outs / 3;
                    var frac = (int)outs % 3;
                    values.Add(ListValue(whole.ToString()));
                    cell.Add(values[0]);
                    if (frac != 0)
                    {
                        var f = new Label(frac + "/3");
                        f.AddToClassList("pa-lst__frac");
                        f.AddToClassList("f-num");
                        cell.Add(f);
                    }
                }
                else
                {
                    values.Add(ListValue(val is null ? "-" : def.Text(val)));
                    cell.Add(values[0]);
                }
                el.Add(cell);
                if (!_lstCells.TryGetValue(id, out var list)) _lstCells[id] = list = new List<(VisualElement, List<Label>)>();
                list.Add((cell, values));
            }

            var fix = new VisualElement();
            fix.AddToClassList("pa-lst__fix");
            fix.style.width = ListFixedWidth;
            var num = new Label(person.Number);
            num.AddToClassList("pa-lst__num");
            num.AddToClassList("f-num-bd");
            fix.Add(num);
            var name = new Label(person.Name);
            name.AddToClassList("pa-lst__name");
            name.AddToClassList("f-display");
            var key = row.Key;
            name.RegisterCallback<ClickEvent>(_ => OpenFromList(key));
            fix.Add(name);
            var grade = new VisualElement();
            grade.AddToClassList("pa-lst__grade");
            grade.Add(UiComponents.GradeChip(person.GradeYear, UiComponents.GradeChipSize.Sm));
            fix.Add(grade);
            el.Add(fix);
            _lstFixed.Add(fix);
            return el;
        }

        private static Label ListValue(string text)
        {
            var l = new Label(text);
            l.AddToClassList("pa-lst__v");
            l.AddToClassList("f-num");
            return l;
        }

        /// <summary>名前を押した選手の［打撃］（投手の表なら［投球］）へ。範囲はそのまま引き継ぐ。</summary>
        private void OpenFromList(int index)
        {
            PlayerSelection.Index = index;
            _tab = _listKind == RosterTableKind.Pitching ? PitchingTab : 0;
            Render();
        }

        /// <summary>行を並べ替え、並べている列（地の色・太字・見出しの矢印）と規定未満の行の薄さを付け直す。値は作り直さない。</summary>
        private void ApplyListSort()
        {
            if (_list == null || _lstBody == null) return;
            var table = _list.Table(_listKind);
            foreach (var line in table.Order(_listSort))
            {
                var el = _lstRows[line.Row.Key];
                _lstBody.Add(el);   // 子の付け直し＝並べ替え
                el.EnableInClassList("pa-lst__row--dim", line.Dimmed);
            }

            if (_lstSortedColumn != null) MarkColumn(_lstSortedColumn, false);
            _lstSortedColumn = _listSort.ColumnId;
            MarkColumn(_lstSortedColumn, true);
            foreach (var kv in _lstHeads)
                kv.Value.Arrow.Set(kv.Key == _listSort.ColumnId, _listSort.Descending);
        }

        private void MarkColumn(string id, bool on)
        {
            if (_lstHeads.TryGetValue(id, out var h))
            {
                h.Head.EnableInClassList("pa-lst__h--sort", on);
                h.Text.EnableInClassList("f-body", !on);
                h.Text.EnableInClassList("f-body-bd", on);
            }
            if (!_lstCells.TryGetValue(id, out var cells)) return;
            foreach (var (cell, values) in cells)
            {
                cell.EnableInClassList("pa-lst__c--sort", on);
                foreach (var v in values)
                {
                    v.EnableInClassList("f-num", !on);
                    v.EnableInClassList("f-num-bd", on);
                }
            }
        }

        /// <summary>見出しの上下の矢印。いま向いている側だけ墨、もう一方は淡い色（フォントに字形が無くても出るよう自分で描く）。</summary>
        private sealed class SortArrow : VisualElement
        {
            private static readonly Color Active = new Color32(0x1d, 0x1b, 0x18, 255);
            private static readonly Color Idle = new Color32(0xcf, 0xc8, 0xbb, 255);
            private bool _active;
            private bool _descending;

            public SortArrow()
            {
                AddToClassList("pa-lst__arrow");
                pickingMode = PickingMode.Ignore;
                generateVisualContent += OnGenerate;
            }

            public void Set(bool active, bool descending)
            {
                if (_active == active && _descending == descending) return;
                _active = active;
                _descending = descending;
                MarkDirtyRepaint();
            }

            private void OnGenerate(MeshGenerationContext mgc)
            {
                var r = contentRect;
                if (r.width <= 0f || r.height <= 0f) return;
                var p = mgc.painter2D;
                var half = r.width * 0.5f;
                var th = (r.height - 2f) * 0.5f;
                var cx = r.x + half;
                Triangle(p, cx, r.y, half, th, true, _active && !_descending ? Active : Idle);
                Triangle(p, cx, r.y + th + 2f, half, th, false, _active && _descending ? Active : Idle);
            }

            private static void Triangle(Painter2D p, float cx, float top, float half, float h, bool up, Color color)
            {
                p.fillColor = color;
                p.BeginPath();
                p.MoveTo(new Vector2(up ? cx : cx - half, up ? top : top));
                p.LineTo(new Vector2(up ? cx + half : cx + half, up ? top + h : top));
                p.LineTo(new Vector2(up ? cx - half : cx, up ? top + h : top + h));
                p.ClosePath();
                p.Fill();
            }
        }
    }
}
