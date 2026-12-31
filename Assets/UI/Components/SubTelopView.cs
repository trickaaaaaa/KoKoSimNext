using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using KokoSim.Engine.Match.Broadcast;

namespace KokoSim.Unity.Components
{
    /// <summary>
    /// 交代・伝令・負傷のテロップ（components.uss の .sub-telop）。球場の掲示板の形で、退く選手の名前の札がひっくり返って、
    /// 入る選手の名前になる（2026-12-31 オーナー決定・3案から選択）。1枚＝1チームの同じ間合いの交代。
    ///
    /// <para>中身（種類・打順・背番号・名前・いま就いた位置・退く選手）は engine の <see cref="SubstitutionTelop"/> が組み、
    /// ここは升目に並べて動かすだけ。升目は列ごとに組む＝何人いても、名前の長さが違っても、列がそろう。</para>
    ///
    /// <para>動きは呼び出し側の時計（<see cref="Tick"/> に渡す経過秒）で決まる＝倍速・中断にそのまま付いていく。</para>
    /// </summary>
    public sealed class SubTelopView
    {
        /// <summary>掲示板が降りてくる秒と、その高さ[px]。</summary>
        public const float DropSeconds = 0.30f;
        private const float DropPx = 60f;
        /// <summary>1人目の札が返り始める時刻・次の人との間・閉じる秒・開く秒。</summary>
        public const float FlipAtSeconds = 0.75f, FlipStaggerSeconds = 0.25f, FlipCloseSeconds = 0.22f, FlipOpenSeconds = 0.26f;
        /// <summary>最後の札が返ってから、少なくとも見せておく秒。</summary>
        private const float ReadSeconds = 1.2f;
        /// <summary>これより多い人数は、行を低くして盤面に収める。</summary>
        private const int DenseOver = 5;

        private readonly VisualElement _host, _frame, _table, _details;
        private readonly Label _team, _kind;
        private readonly List<(VisualElement Old, VisualElement New, float At)> _flips = new();

        /// <param name="host">UXML の .sub-telop（盤面いっぱい・既定非表示）。</param>
        public SubTelopView(VisualElement host)
        {
            _host = host;
            _host.Clear();
            _frame = Box("sub-telop__frame");
            var board = Box("sub-telop__board");
            var head = Box("sub-telop__head");
            _team = Text("", "sub-telop__team", "f-display");
            _kind = Text("", "sub-telop__kind", "f-body-bd");
            head.Add(_team);
            head.Add(_kind);
            _table = Box("sub-telop__table");
            _details = Box("sub-telop__details");
            board.Add(head);
            board.Add(_table);
            board.Add(_details);
            _frame.Add(board);
            _host.Add(_frame);
        }

        public VisualElement Host => _host;

        /// <summary>全部の札が返り、名前を読む間が取れる秒。退く選手がいなければ 0。</summary>
        public float MinSeconds => _flips.Count == 0
            ? 0f : _flips[_flips.Count - 1].At + FlipCloseSeconds + FlipOpenSeconds + ReadSeconds;

        /// <summary>
        /// 1枚を描いて出す。<paramref name="teamName"/> は交代したチームの校名。<paramref name="corner"/>＝左下に出す（伝令。
        /// マウンドや打席の横に集まる選手を隠さない）。既定は盤面の中央。
        /// </summary>
        public void Show(TelopCard card, string teamName, bool corner = false)
        {
            var rows = card.Rows;
            var many = rows.Count > 1;
            _host.EnableInClassList("sub-telop--corner", corner);
            _frame.EnableInClassList("sub-telop--many", many);
            _frame.EnableInClassList("sub-telop--dense", rows.Count > DenseOver);
            _team.text = teamName ?? "";
            _kind.text = many ? "選手交代" : rows[0].Kind;

            _table.Clear();
            _details.Clear();
            _flips.Clear();
            if (many) Column(rows, "sub-telop__cell--kind", "f-body-bd", r => r.Kind);
            if (Any(rows, r => r.OrderNumber > 0))
                OrderColumn(rows);
            if (Any(rows, r => r.PositionMark.Length > 0))
                Column(rows, "sub-telop__cell--pos", "f-display-lg", r => r.PositionMark);
            FlipColumn(rows, "sub-telop__cell--name", "sub-telop__col--name", r => Half(r.Name), r => Half(r.OutName));
            if (Any(rows, r => r.Number > 0))
                FlipColumn(rows, "sub-telop__cell--num", "sub-telop__col--num", r => Num(r.Number), r => Num(r.OutNumber), framed: true);
            foreach (var r in rows)
                if (r.Detail.Length > 0) _details.Add(Text(r.Detail, "sub-telop__detail", "f-body-bd"));

            Tick(0f);
            _host.style.display = DisplayStyle.Flex;
            _host.BringToFront();
        }

        public void Hide() => _host.style.display = DisplayStyle.None;

        /// <summary>出してから <paramref name="elapsed"/> 秒の姿にする（毎フレーム呼ぶ）。</summary>
        public void Tick(float elapsed)
        {
            var drop = Ease(elapsed / DropSeconds);
            _frame.style.opacity = drop;
            _frame.style.translate = new Translate(0f, -DropPx * (1f - drop));
            foreach (var (old, now, at) in _flips)
            {
                // 札は上下の真ん中を軸に閉じ、閉じ切ったところで新しい名前に替わって開く
                var close = Mathf.Clamp01((elapsed - at) / FlipCloseSeconds);
                var open = Mathf.Clamp01((elapsed - at - FlipCloseSeconds) / FlipOpenSeconds);
                SetFlap(old, 1f - close * close);
                SetFlap(now, Ease(open));
            }
        }

        private static float Ease(float t)
        {
            t = 1f - Mathf.Clamp01(t);
            return 1f - t * t * t;
        }

        private static void SetFlap(VisualElement flap, float open)
        {
            flap.style.scale = new Scale(new Vector2(1f, open));
            flap.style.visibility = open > 0.001f ? Visibility.Visible : Visibility.Hidden;
        }

        private void Column(IReadOnlyList<TelopRow> rows, string cls, string font, Func<TelopRow, string> text)
        {
            var col = Box("sub-telop__col");
            foreach (var r in rows)
            {
                var cell = Cell(cls);
                cell.Add(Box("sub-telop__hinge"));   // 文字より先＝後ろ。前に出すと「一」「三」の横棒に重なって読めない
                cell.Add(Text(text(r), "sub-telop__text", font));
                col.Add(cell);
            }
            _table.Add(col);
        }

        /// <summary>打順の列。数字に小さく「番」を付ける＝背番号（枠付き）と見分ける（2026-12-31 オーナー指示）。</summary>
        private void OrderColumn(IReadOnlyList<TelopRow> rows)
        {
            var col = Box("sub-telop__col");
            foreach (var r in rows)
            {
                var cell = Cell("sub-telop__cell--order");
                cell.Add(Box("sub-telop__hinge"));
                var line = Box("sub-telop__order");
                line.Add(Text(Num(r.OrderNumber), "sub-telop__text", "f-display-lg"));
                if (r.OrderNumber > 0) line.Add(Text("番", "sub-telop__unit", "f-body-bd"));
                cell.Add(line);
                col.Add(cell);
            }
            _table.Add(col);
        }

        /// <summary>札の列（名前・背番号）。退く選手がいる行は、前の札と新しい札を重ねて、同じ行は同じ時刻に返す。</summary>
        private void FlipColumn(IReadOnlyList<TelopRow> rows, string cellClass, string colClass, Func<TelopRow, string> now, Func<TelopRow, string> before,
            bool framed = false)
        {
            var col = Box("sub-telop__col");
            col.AddToClassList(colClass);
            var at = FlipAtSeconds;
            foreach (var r in rows)
            {
                var cell = Cell(cellClass);
                var fresh = Flap(now(r), framed);
                fresh.AddToClassList("sub-telop__flap--new");
                if (r.OutName != null)
                {
                    // 前の札も幅を持つ（2枚を重ねる）＝どちらが長くても升目に収まる
                    var old = Flap(before(r), framed);
                    cell.Add(old);
                    fresh.AddToClassList("sub-telop__flap--over");
                    _flips.Add((old, fresh, at));
                    at += FlipStaggerSeconds;
                }
                cell.Add(fresh);
                col.Add(cell);
            }
            _table.Add(col);
        }

        private static string Num(int n) => n > 0 ? n.ToString() : "";

        /// <summary>姓と名の間は、名簿や投手の帯と同じ半角に詰める。</summary>
        private static string Half(string name) => (name ?? "").Replace('　', ' ');

        /// <summary>札1枚（地・合わせ目・文字）。<paramref name="framed"/>＝背番号。名簿や投手の帯と同じく枠で囲む。</summary>
        private static VisualElement Flap(string text, bool framed)
        {
            var f = Box("sub-telop__flap");
            f.Add(Box("sub-telop__hinge"));
            f.Add(framed && text.Length > 0
                ? Text(text, "sub-telop__no", "f-num-bd") : Text(text, "sub-telop__text", "f-display-lg"));
            return f;
        }

        private static VisualElement Cell(string cls)
        {
            var c = Box("sub-telop__cell");
            c.AddToClassList(cls);
            return c;
        }

        private static bool Any(IReadOnlyList<TelopRow> rows, Func<TelopRow, bool> f)
        {
            foreach (var r in rows)
                if (f(r)) return true;
            return false;
        }

        private static VisualElement Box(string cls)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.AddToClassList(cls);
            return e;
        }

        private static Label Text(string text, string cls, string font)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            l.AddToClassList(font);
            return l;
        }
    }
}
