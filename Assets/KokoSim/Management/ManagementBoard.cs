using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KokoSim.Unity.Components;
using KokoSim.Unity.Shell;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Management
{
    /// <summary>経営画面の操作（押されたら呼ぶ先）。</summary>
    public sealed class ManagementActions
    {
        /// <summary>1段買う（施設・道具）。</summary>
        public Action<FacilityLedgerRow> Buy = _ => { };
        /// <summary>契約する・段を上げる（年契約）。</summary>
        public Action<FacilityLedgerRow> Sign = _ => { };
        /// <summary>年度末での解約を予約する。</summary>
        public Action<FacilityLedgerRow> Cancel = _ => { };
        /// <summary>解約の予約を取り消す。</summary>
        public Action<FacilityLedgerRow> Keep = _ => { };
    }

    /// <summary>
    /// 経営画面の組み立て（設計書06 §3.7・2026-12-30 オーナー決定「カードの棚」）。
    /// 上の帯と、施設・道具・年契約の3段の棚を作る。状態は持たない。
    /// </summary>
    public static class ManagementBoard
    {
        /// <summary>1段に並べるカードの数。足りない段も、カードの幅は変えない。</summary>
        private const int Columns = 5;

        // ── 上の帯 ─────────────────────────────────────────
        public static void FillBand(VisualElement band, ManagementView v)
        {
            if (band == null) return;
            band.Clear();
            band.Add(Icon("purse", "band"));
            band.Add(Text("部費", "mn-band__key", "f-body-bd"));
            band.Add(Text(Man(v.Funds), "mn-band__funds", "f-num-bd"));
            band.Add(Text("万円", "mn-band__unit", "f-body-bd"));
            // 部費＋年間収入−年間支出＝年度末の予測、と左から読める順に並べる
            band.Add(Item("mn-income", "年間収入", "+" + Man(v.Income), "", v.IncomeNote));
            band.Add(Item("mn-expense", "年間支出", "-" + Man(v.Expense), "", v.ExpenseNote));
            band.Add(Text("▶", "mn-band__arrow", "f-body"));

            var end = Box("mn-band__item");
            end.name = "mn-year-end";
            // 毎年部費が目減りするときだけ警告色（UI原則②: 本当の警告だけ）
            end.EnableInClassList("mn-band__item--warn", v.Net < 0);
            end.Add(Text("年度末の予測", "mn-band__key", "f-body-bd"));
            end.Add(Text(Man(v.Funds + v.Net), "mn-band__num", "f-num-bd"));
            end.Add(Text("万円", "mn-band__unit", "f-body-bd"));
            band.Add(end);
            band.Add(Box("mn-spacer"));
            band.Add(Item("mn-minutes", "1日の練習", v.MinutesNow.ToString(), "分", "最大 " + v.MinutesMax + "分"));
            band.Add(Item("mn-growth", "練習の伸び", "+" + v.GrowthNow, "%", "最大 +" + v.GrowthMax + "%"));
        }

        /// <summary>帯の1項目。内訳や上限は、乗せたときに出す（2026-12-30 オーナー決定）。</summary>
        private static VisualElement Item(string name, string key, string value, string unit, string tip)
        {
            var item = Box("mn-band__item");
            item.name = name;
            item.Add(Text(key, "mn-band__key", "f-body-bd"));
            item.Add(Text(value, "mn-band__num", "f-num-bd"));
            if (unit != "") item.Add(Text(unit, "mn-band__unit", "f-body-bd"));
            HoverTip.Attach(item, tip);
            return item;
        }

        // ── 棚 ────────────────────────────────────────────
        public static void FillShelves(VisualElement body, ManagementView v, ManagementActions on)
        {
            if (body == null) return;
            body.Clear();
            for (var g = 0; g < v.Groups.Count; g++)
            {
                var group = v.Groups[g];
                var shelf = Box(g == v.Groups.Count - 1 ? "mn-shelf mn-shelf--last" : "mn-shelf");
                var side = Box("mn-shelf__side");
                foreach (var c in group.Label) side.Add(Text(c.ToString(), "mn-shelf__letter", "f-display"));
                shelf.Add(side);
                for (var i = 0; i < Math.Max(Columns, group.Rows.Count); i++)
                {
                    var card = i < group.Rows.Count ? Card(group.Rows[i], on) : Box("mn-card mn-card--none");
                    card.EnableInClassList("mn-card--last", i == Math.Max(Columns, group.Rows.Count) - 1);
                    shelf.Add(card);
                }
                body.Add(shelf);
            }
        }

        private static VisualElement Card(FacilityLedgerRow r, ManagementActions on)
        {
            var card = Box("mn-card");
            card.name = "mn-card-" + r.Id;

            var top = Box("mn-card__top");
            var picture = Icon(PictureOf(r.Id, r.Level), "card");
            picture.EnableInClassList("mn-ic--none", r.Level == 0);   // まだ持っていないものは影だけ
            top.Add(picture);
            var title = Box("mn-card__title");
            var nameCell = Box("mn-card__namecell mn-fit");
            var name = Text(r.Name, "mn-card__name", "f-display");
            nameCell.Add(name);
            UiComponents.ShrinkToFit(name);
            title.Add(nameCell);
            var bases = Box("mn-card__bases");
            for (var i = 0; i < r.MaxLevel; i++) bases.Add(Icon(i < r.Level ? "base-on" : "base-off", "base"));
            title.Add(bases);
            top.Add(title);
            card.Add(top);

            foreach (var e in r.Effects) card.Add(Effect(e));
            card.Add(Box("mn-spacer"));
            card.Add(Foot(r, on));

            if (r.NextCost.HasValue && r.Affordable)
            {
                // 枠で中身の置き場所を動かさないよう、上に重ねる
                var frame = Box("mn-card__can");
                frame.pickingMode = PickingMode.Ignore;
                card.Add(frame);
            }
            return card;
        }

        /// <summary>絵の名前。スカウト網はスカウト画面と同じ双眼鏡のメダル（段で色が変わる）。</summary>
        internal static string PictureOf(string id, int level)
            => id == KokoSim.Engine.Season.ScoutPitch.ContractId ? "net-" + Math.Max(1, level) : id;

        private static VisualElement Effect(LedgerEffect e)
        {
            var line = Box("mn-effect");
            line.Add(Text(e.Label, "mn-effect__key", "f-body-bd"));
            line.Add(Box("mn-spacer"));
            if (e.Now != "") line.Add(Text(e.Now, "mn-effect__val", "f-num-bd"));
            if (e.Next != "")
            {
                if (e.Now != "") line.Add(Text("▶", "mn-effect__to", "f-body"));
                line.Add(Text(e.Next, "mn-effect__val", "f-num-bd"));
            }
            return line;
        }

        private static VisualElement Foot(FacilityLedgerRow r, ManagementActions on)
        {
            var foot = Box("mn-foot");
            if (r.Locked)
            {
                if (r.CurrentCost > 0) foot.Add(Text("年" + Man(r.CurrentCost) + "万円", "mn-foot__state", "f-body-bd"));
                if (r.CurrentCost > 0) foot.Add(Box("mn-spacer"));
                foot.Add(Text("夏の大会後に決める", "mn-foot__note", r.CurrentCost > 0 ? "f-body" : "f-body-bd"));
                return foot;
            }

            if (r.NextCost is { } cost)
            {
                var left = Box("mn-foot__cost");
                var price = Box("mn-foot__price");
                if (r.IsContract) price.Add(Text("年", "mn-foot__unit", "f-body-bd"));
                price.Add(Text(Man(cost), "mn-foot__num", "f-num-bd"));
                price.Add(Text("万円", "mn-foot__unit", "f-body-bd"));
                left.Add(price);
                if (!r.Affordable && !r.IsContract)
                {
                    var bar = Box("mn-bar");
                    var fill = Box("mn-bar__fill");
                    fill.style.width = Length.Percent((float)(r.Saved01 * 100));
                    bar.Add(fill);
                    left.Add(bar);
                }
                foot.Add(left);
                foot.Add(Box("mn-spacer"));
                var label = r.IsContract ? (r.Level == 0 ? "契約する" : "上げる") : r.Affordable ? "買う" : "あと" + Man(r.Short) + "万";
                var b = Button("mn-buy-" + r.Id, label, () => (r.IsContract ? on.Sign : on.Buy)(r));
                b.AddToClassList("mn-buy");
                b.EnableInClassList("mn-buy--off", !r.Affordable);
                b.SetEnabled(r.Affordable);
                foot.Add(b);
                if (r.CanCancel) foot.Add(CancelButton(r, on));
                return foot;
            }

            if (!r.IsContract)
            {
                foot.Add(Text("完成", "mn-foot__state", "f-body-bd"));
                return foot;
            }
            var state = Box("mn-foot__contract");
            state.Add(Text(r.CancelScheduled ? "年度末でやめる" : "契約中", "mn-foot__state", "f-body-bd"));
            state.Add(Text("年" + Man(r.CurrentCost) + "万円", "mn-foot__note", "f-body"));
            foot.Add(state);
            foot.Add(Box("mn-spacer"));
            foot.Add(CancelButton(r, on));
            return foot;
        }

        /// <summary>解約は年契約だけの操作。買い切りには戻す手段が無い（施設は学校の資産として残る）。</summary>
        private static VisualElement CancelButton(FacilityLedgerRow r, ManagementActions on)
        {
            var b = r.CancelScheduled
                ? Button("mn-cancel-" + r.Id, "続ける", () => on.Keep(r))
                : Button("mn-cancel-" + r.Id, "やめる", () => on.Cancel(r));
            b.AddToClassList("mn-cancel");
            return b;
        }

        // ── 小道具 ─────────────────────────────────────────
        /// <summary>万円の表記（切り捨て＝見える額が費用以上なら買える・#3094。千の位で区切る）。</summary>
        internal static string Man(double value)
            => double.Parse(FundsText.Floor(value), CultureInfo.InvariantCulture).ToString("#,0", CultureInfo.InvariantCulture);

        private static VisualElement Box(string classes)
        {
            var e = new VisualElement();
            foreach (var c in classes.Split(' ')) e.AddToClassList(c);
            return e;
        }

        /// <summary>この画面のアイコン（<c>Assets/UI/Images/manage/</c>。段＝ベース）。大きさは置き場所で決まる。</summary>
        private static VisualElement Icon(string name, string place) => Box("mn-ic mn-ic--" + name + " mn-ic--at-" + place);

        private static Label Text(string text, string classes, string font)
        {
            var l = new Label(text) { enableRichText = false };
            foreach (var c in classes.Split(' ')) l.AddToClassList(c);
            l.AddToClassList(font);
            return l;
        }

        private static Button Button(string name, string text, Action onClick)
        {
            var b = new Button(onClick) { name = name, text = text };
            b.AddToClassList("mn-btn");
            b.AddToClassList("f-body-bd");
            return b;
        }
    }
}
