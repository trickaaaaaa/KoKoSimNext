using System;
using System.Linq;
using KokoSim.Unity.Components;
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// 監督オファーの画面（設計書04 §1.3・2026-12-30 オーナー決定「A 今の学校と並べる」）。ホームの全画面の幕。
    /// 左＝今の学校、右＝打診の来た学校。3校までは全部のカードを並べ、4校からは一覧と、選んだ1校のカードにする
    /// （フリー監督の候補は名声で最大10校）。中身は <see cref="ManagerTransferService"/>、ここは描画と入力の中継だけ。
    /// </summary>
    public sealed class TransferOfferPage
    {
        /// <summary>カードを全部並べられる数。</summary>
        public const int SideBySide = 3;

        private readonly VisualElement _host, _main;
        private readonly Label _title, _lead;
        private readonly Action<int?> _onDecide;
        private TransferOfferView _view;
        private int _picked;

        /// <param name="onDecide">行き先を決めた（null＝今の学校に残る）。</param>
        public TransferOfferPage(VisualElement host, Action<int?> onDecide)
        {
            _host = host;
            _onDecide = onDecide;
            if (_host == null) return;
            _title = _host.Q<Label>("xo-title");
            _lead = _host.Q<Label>("xo-lead");
            _main = _host.Q("xo-main");
        }

        /// <summary>打診の来た学校を並べて開く。1校も無ければ何もせず false。</summary>
        public bool Open(TransferOfferView view)
        {
            if (_host == null || view.Offers.Count == 0) return false;
            _view = view;
            _title.text = view.Headline;
            _lead.text = view.Lead;
            _host.style.display = DisplayStyle.Flex;
            Pick(0);
            return true;
        }

        public void Close()
        {
            if (_host != null) _host.style.display = DisplayStyle.None;
        }

        /// <summary>一覧でこの学校を選ぶ（まだ決めない）。</summary>
        internal void Pick(int index)
        {
            _picked = index;
            Render();
        }

        private void Render()
        {
            _main.Clear();
            _main.Add(Column(_view.Current, now: true));
            if (_view.Offers.Count <= SideBySide)
            {
                foreach (var o in _view.Offers) _main.Add(Column(o, now: false));
                return;
            }
            _main.Add(List());
            _main.Add(Column(_view.Offers[_picked], now: false));
        }

        // ===== 学校1校（カード＋決めるボタン） =====

        private VisualElement Column(TransferOfferRow s, bool now)
        {
            var column = Box("xo-column");
            column.EnableInClassList("xo-column--now", now);
            column.name = now ? "xo-now" : "xo-offer-" + s.SchoolId;

            var card = Box("xo-card");
            var head = Box("xo-card__head");
            head.Add(Text(now ? "今の学校" : s.PrefectureName, "xo-card__sub", "f-body-bd"));
            var name = Text(s.SchoolName, "xo-card__name", "f-display");
            name.EnableInClassList("xo-card__name--long", s.SchoolName.Length > 7);
            head.Add(name);
            card.Add(head);

            var overall = Box("xo-overall");
            overall.Add(UiComponents.RankChip(s.TierLetter, RankChipSize.XLarge));
            overall.Add(Text(s.Overall.ToString(), "xo-overall__v", "f-num-bd"));
            if (!now) overall.Add(Difference(s, "xo-overall__diff"));
            card.Add(overall);

            var hexagon = Box("xo-radar");
            card.Add(hexagon);
            var radar = new RadarChartView(hexagon, 0.36f, 1.20f);
            var axes = TeamRadarAxes.WithoutNumbers(s.Profile);
            radar.SetData(axes, s.TierLetter);
            if (!now) radar.SetCompare(TeamRadarAxes.WithoutNumbers(_view.Current.Profile).Select(a => a.Value01).ToList());

            if (s.SummerTarget != null) card.Add(Fact("夏の目標", s.SummerTarget, strong: true));
            if (s.SummerTarget != null) card.Add(Fact("毎年の部費", s.AnnualFunds.ToString("N0") + "万円", strong: true));
            card.Add(Fact("甲子園", s.Koshien));
            card.Add(Fact("最後の甲子園", s.LastKoshien));
            card.Add(Fact("部員", s.Players + "人"));
            column.Add(card);

            // 強制転任では残れない＝ボタンの場所だけ空ける（隣のカードと高さをそろえる）
            if (now && !_view.CanStay) { column.Add(Box("xo-gap")); return column; }
            var go = new Button(() => _onDecide?.Invoke(s.SchoolId)) { text = now ? _view.StayLabel : "この学校へ行く" };
            go.name = now ? "xo-stay" : "xo-go-" + s.SchoolId;
            go.AddToClassList("xo-go");
            go.AddToClassList("f-body-bd");
            column.Add(go);
            return column;
        }

        private Label Difference(TransferOfferRow s, string cls)
        {
            var d = s.Overall - _view.Current.Overall;
            var l = Text(d > 0 ? "+" + d : d.ToString(), cls, "f-num-bd");
            l.AddToClassList(d > 0 ? "xo-up" : d < 0 ? "xo-down" : "xo-same");
            return l;
        }

        private static VisualElement Fact(string key, string value, bool strong = false)
        {
            var row = Box("xo-fact");
            row.EnableInClassList("xo-fact--strong", strong);   // 契約の中身（夏の目標・毎年の部費）は大きく
            row.Add(Text(key, "xo-fact__k", "f-body-bd"));
            row.Add(Text(value, "xo-fact__v", "f-num-bd"));
            return row;
        }

        // ===== 4校以上のときの一覧 =====

        private VisualElement List()
        {
            var list = Box("xo-list");
            var head = Box("xo-row", "xo-row--head");
            head.Add(Text("学校", "xo-c-name", "f-body-bd"));
            head.Add(Text("県", "xo-c-pref", "f-body-bd"));
            head.Add(Text("総合", "xo-c-overall", "f-body-bd"));
            head.Add(Text("甲子園", "xo-c-koshien", "f-body-bd"));
            list.Add(head);
            for (var i = 0; i < _view.Offers.Count; i++)
            {
                var s = _view.Offers[i];
                var row = Box("xo-row");
                row.name = "xo-row-" + i;
                row.EnableInClassList("xo-row--on", i == _picked);
                row.Add(Text(s.SchoolName, "xo-c-name", "xo-row__name", "f-display"));
                row.Add(Text(s.PrefectureName, "xo-c-pref", "xo-row__text", "f-body"));
                var overall = Box("xo-c-overall", "xo-row__overall");
                overall.Add(UiComponents.RankChip(s.TierLetter));
                overall.Add(Text(s.Overall.ToString(), "xo-row__v", "f-num-bd"));
                overall.Add(Difference(s, "xo-row__diff"));
                row.Add(overall);
                row.Add(Text(s.Koshien, "xo-c-koshien", "xo-row__text", "f-body"));
                var index = i;
                row.RegisterCallback<ClickEvent>(_ => Pick(index));
                list.Add(row);
            }
            return list;
        }

        // ===== 補助 =====

        private static VisualElement Box(params string[] classes)
        {
            var e = new VisualElement();
            foreach (var c in classes) e.AddToClassList(c);
            return e;
        }

        private static Label Text(string text, params string[] classes)
        {
            var l = new Label(text ?? "") { pickingMode = PickingMode.Ignore };
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }
    }
}
