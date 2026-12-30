using System;
using System.Collections.Generic;
using KokoSim.Unity.Management;
using KokoSim.Unity.Shell;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// 年契約の更新の画面（設計書04 §1.4a・2026-12-30 オーナー決定「A 1枚で全部決める」）。ホームの全画面の幕。
    /// 左＝全部の契約のカード（契約中のものだけ選べる）、右＝来年度の年額。選ぶとその場で右が動く。
    /// 状態は <see cref="ContractRenewalService"/>、ここは描画と入力の中継だけ。
    /// </summary>
    public sealed class ContractRenewalPage
    {
        private readonly VisualElement _host, _cards, _rows;
        private readonly Label _total, _net, _yearEnd;
        private readonly Button _ok;
        private readonly Action _onClosed;

        public ContractRenewalPage(VisualElement host, Action onClosed)
        {
            _host = host;
            _onClosed = onClosed;
            if (_host == null) return;
            _cards = _host.Q("cr-cards");
            _rows = _host.Q("cr-rows");
            _total = _host.Q<Label>("cr-total");
            _net = _host.Q<Label>("cr-net");
            _yearEnd = _host.Q<Label>("cr-year-end");
            _ok = _host.Q<Button>("cr-ok");
            _ok.clicked += Confirm;
        }

        /// <summary>画面を離れるときの後始末（多重登録の防止＝OnDisable から呼ぶ）。</summary>
        public void Dispose()
        {
            if (_ok != null) _ok.clicked -= Confirm;
        }

        /// <summary>待ちがあれば開く（無ければ何もしない）。開けたら true。</summary>
        public bool OpenIfPending()
        {
            if (_host == null || !ContractRenewalService.Pending) return false;
            Render();
            _host.style.display = DisplayStyle.Flex;
            return true;
        }

        private void Confirm()
        {
            if (!ContractRenewalService.Pending) return;
            ContractRenewalService.Confirm();
            _host.style.display = DisplayStyle.None;
            _onClosed?.Invoke();
        }

        internal void Select(string id, int level)
        {
            ContractRenewalService.Select(id, level);
            Render();
        }

        private void Render()
        {
            var v = ContractRenewalService.BuildView();
            _cards.Clear();
            _rows.Clear();
            foreach (var c in v.Cards)
            {
                _cards.Add(Card(c));
                var row = Box("cr-row");
                row.EnableInClassList("cr-row--none", c.NextYearCost <= 0);
                row.Add(Text(c.Name, "cr-row__k", "f-body-bd"));
                row.Add(Text(ManagementBoard.Man(c.NextYearCost), "cr-row__v", "f-num-bd"));
                _rows.Add(row);
            }
            _total.text = ManagementBoard.Man(v.NextYearTotal);
            _net.text = (v.NextYearNet < 0 ? "-" : "+") + ManagementBoard.Man(Math.Abs(v.NextYearNet));
            _net.EnableInClassList("cr-warn", v.NextYearNet < 0);   // 毎年部費が減っていくときだけ警告色
            _yearEnd.text = ManagementBoard.Man(v.YearEndFunds);
        }

        private VisualElement Card(ContractRenewalCard c)
        {
            var card = Box("cr-card");
            card.name = "cr-card-" + c.Id;
            card.EnableInClassList("cr-card--off", c.State == RenewalCardState.Unsigned);
            card.EnableInClassList("cr-card--wide", c.State == RenewalCardState.Locked);

            var head = Box("cr-card__head");
            head.Add(Text(c.Name, "cr-card__name", "f-display"));
            head.Add(Text(c.Status, "cr-card__status", "f-body-bd"));
            card.Add(head);

            var body = Box("cr-card__body");
            body.Add(Icon(ManagementBoard.PictureOf(c.Id, c.Level), c.Level == 0));
            body.Add(Text(c.Effect, "cr-card__effect", "f-body-bd"));
            card.Add(body);
            if (c.Options.Count == 0) return card;

            var options = Box("cr-card__options");
            foreach (var o in c.Options)
            {
                var level = o.Level;
                var b = new Button(() => Select(c.Id, level)) { name = "cr-" + c.Id + "-" + level };
                b.AddToClassList("cr-option");
                b.EnableInClassList("cr-option--on", o.Selected);
                b.Add(Text(o.Label, "cr-option__k", "f-body-bd"));
                if (o.Cost > 0) b.Add(Text("年" + ManagementBoard.Man(o.Cost) + "万円", "cr-option__v", "f-num-bd"));
                options.Add(b);
            }
            card.Add(options);
            return card;
        }

        private static VisualElement Icon(string picture, bool none)
        {
            var e = Box("mn-ic", "mn-ic--" + picture, "cr-card__ic");
            e.EnableInClassList("mn-ic--none", none);
            return e;
        }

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
