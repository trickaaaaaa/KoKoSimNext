using System;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Components;
using KokoSim.Unity.MatchResult;
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Records
{
    /// <summary>記録の画面の操作（押されたら呼ぶ先）。</summary>
    public sealed class RecordsActions
    {
        public Action<int> SelectYear = _ => { };
        /// <summary>歩みの表を動かす（-1＝昔へ、+1＝新しいほうへ）。</summary>
        public Action<int> Turn = _ => { };
        public Action<int> SelectPage = _ => { };
        /// <summary>試合の結果を開く（内訳を持つ試合だけ）。</summary>
        public Action<RecordsMatch> OpenMatch = _ => { };
    }

    /// <summary>
    /// 記録の画面の組み立て（設計書06 §3.8・2026-12-30 オーナー決定「A+C」）。
    /// 上から、監督の帯・自慢の記録のカード8枚・歩みの表・その年の試合と個人記録。状態は持たない。
    /// </summary>
    public static class RecordsBoard
    {
        public static void Fill(VisualElement main, RecordsView v, RecordsActions on)
        {
            FillBand(main.Q("rc-band"), v);
            FillCards(main.Q("rc-cards"), v, on);
            FillGrid(main.Q("rc-grid"), v, on);
            FillYear(main.Q("rc-year"), v, on);
            FillPeople(main.Q("rc-people"), v, on);
        }

        // ── 監督の帯 ────────────────────────────────────────
        private static void FillBand(VisualElement band, RecordsView v)
        {
            band.Clear();
            var years = Item(band, "rc-career");
            years.Add(Icon("coach_batting", "band"));
            Number(years, v.CareerYears.ToString(), "年目", "rc-band__years");
            HoverTip.Attach(years, v.StatusTip);

            var games = Item(band, "rc-games");
            games.Add(Text("公式戦", "rc-band__key", "f-body-bd"));
            Number(games, v.Wins.ToString(), "勝");
            Number(games, v.Losses.ToString(), "敗");

            var rate = Item(band, "rc-rate");
            rate.Add(Text("勝率", "rc-band__key", "f-body-bd"));
            Number(rate, v.WinRate, "");

            var koshien = Item(band, "rc-koshien");
            koshien.Add(Icon("koshien", "band"));
            koshien.Add(Text("夏", "rc-band__key", "f-body-bd"));
            Number(koshien, v.Summer.ToString(), "回");
            koshien.Add(Text("春", "rc-band__key", "f-body-bd"));
            Number(koshien, v.Spring.ToString(), "回");
            HoverTip.Attach(koshien, v.KoshienTip);

            band.Add(Box("rc-spacer"));
            foreach (var (name, value) in v.Skills)
            {
                var skill = Box("rc-skill");
                skill.Add(Text(name, "rc-skill__name", "f-body-bd"));
                skill.Add(UiComponents.RankChipLegacy(Tiers.FromDisplayed(value).ToString()));
                HoverTip.Attach(skill, name + " " + Tiers.DisplayPoints(value));
                band.Add(skill);
            }
        }

        private static VisualElement Item(VisualElement band, string name)
        {
            var item = Box("rc-band__item");
            item.name = name;
            band.Add(item);
            return item;
        }

        private static void Number(VisualElement host, string value, string unit, string more = "")
        {
            host.Add(Text(value, ("rc-band__num " + more).TrimEnd(), "f-num-bd"));
            if (unit != "") host.Add(Text(unit, "rc-band__unit", "f-body-bd"));
        }

        // ── 自慢の記録 ───────────────────────────────────────
        private static void FillCards(VisualElement host, RecordsView v, RecordsActions on)
        {
            host.Clear();
            foreach (var c in v.Cards)
            {
                var card = Box("rc-card");
                card.name = "rc-card-" + c.Id;
                card.EnableInClassList("rc-card--last", host.childCount == v.Cards.Count - 1);
                card.Add(Text(c.Title, "rc-card__title", "f-body-bd"));
                var middle = Box("rc-card__middle");
                var icon = Icon(c.Icon, "card");
                icon.EnableInClassList("rc-ic--none", c.Empty);   // まだ無い記録は影だけ
                middle.Add(icon);
                var number = Box("rc-card__number rc-fit");
                var value = Text(c.Value, "rc-card__value", "f-num-bd");
                number.Add(value);
                if (c.Unit != "") number.Add(Text(c.Unit, "rc-card__unit", "f-body-bd"));
                middle.Add(number);
                UiComponents.ShrinkToFit(value, 20f);
                card.Add(middle);
                var who = Box("rc-card__whobox rc-fit");
                var name = Text(c.Who, "rc-card__who", "f-display");
                who.Add(name);
                UiComponents.ShrinkToFit(name);
                card.Add(who);
                card.Add(Text(c.When, "rc-card__when", "f-body-bd"));
                if (c.Year > 0)
                {
                    var year = c.Year;
                    card.AddToClassList("rc-card--open");
                    card.RegisterCallback<ClickEvent>(_ => on.SelectYear(year));
                }
                host.Add(card);
            }
        }

        // ── 歩みの表 ───────────────────────────────────────
        private static void FillGrid(VisualElement grid, RecordsView v, RecordsActions on)
        {
            grid.Clear();
            var schools = Row(grid, "rc-grid__schools");
            schools.Add(Turner("rc-older", "◀", v.CanGoOlder, () => on.Turn(-1), v));
            schools.Add(Turner("rc-newer", "▶", v.CanGoNewer, () => on.Turn(1), v));
            var bands = Box("rc-grid__bands");
            foreach (var s in v.Schools)
            {
                var band = Box("rc-school");
                band.name = "rc-school-" + bands.childCount;
                // 帯の幅は列の数で決まる（列の幅は全部同じ）
                band.style.width = Length.Percent(100f * s.Columns / v.Years.Count);
                var color = Box("rc-school__color rc-fit");
                color.style.backgroundColor = ColorOf(s.SchoolId);
                band.Add(color);
                // 1年だけ率いた学校は列1つぶんしか無い。「高校」を外し、それでも入らなければ「…」にする（全部の名前は乗せると出る）
                var narrow = s.Columns == 1 && v.Years.Count > RecordsState.MinColumns;
                var name = Text(narrow ? SchoolNames.Stem(s.Name) : s.Name, "rc-school__name", "f-display");
                name.EnableInClassList("rc-school__name--narrow", narrow);
                color.EnableInClassList("rc-school__color--narrow", narrow);
                color.Add(name);
                UiComponents.ShrinkToFit(name);
                HoverTip.Attach(band, s.Tip);
                bands.Add(band);
            }
            schools.Add(bands);

            var years = Row(grid, "rc-grid__years");
            years.Add(Text("", "rc-grid__head", "f-display"));
            foreach (var y in v.Years)
            {
                var year = Text(y.ToString(), "rc-year", "f-num-bd");
                year.name = "rc-year-" + y;
                year.EnableInClassList("rc-year--on", y == v.Year);
                year.EnableInClassList("rc-year--future", y > v.LastYear);
                Selectable(year, y, v, on);
                years.Add(year);
            }

            foreach (var r in v.Rows)
            {
                var row = Row(grid, "rc-grid__row");
                var head = Text(r.Name, "rc-grid__head", "f-display");
                head.EnableInClassList("rc-grid__head--long", r.Name.Length > 3);
                row.Add(head);
                for (var i = 0; i < r.Cells.Count; i++)
                {
                    var cell = Cell(r.Cells[i]);
                    cell.name = "rc-cell-" + r.Name + "-" + v.Years[i];
                    cell.EnableInClassList("rc-cell--on", v.Years[i] == v.Year);
                    Selectable(cell, v.Years[i], v, on);
                    row.Add(cell);
                }
            }
        }

        /// <summary>表を動かすボタン。1画面に収まる年数のうちは出さない。</summary>
        private static Button Turner(string name, string text, bool enabled, Action onClick, RecordsView v)
        {
            var b = new Button(onClick) { name = name, text = text };
            b.AddToClassList("rc-turn");
            b.AddToClassList("f-body");
            b.SetEnabled(enabled);
            b.EnableInClassList("rc-turn--none", !v.CanGoOlder && !v.CanGoNewer);
            return b;
        }

        private static void Selectable(VisualElement e, int year, RecordsView v, RecordsActions on)
        {
            if (year > v.LastYear) return;
            e.AddToClassList("rc-pick");
            e.RegisterCallback<ClickEvent>(_ => on.SelectYear(year));
        }

        private static VisualElement Cell(RecordsCell c)
        {
            var cell = Box("rc-cell");
            var body = Box("rc-cell__body rc-depth--" + c.Depth);
            if (c.Cup > 0) body.Add(Icon("cup-" + c.Cup, "cell"));
            else if (c.Flag) body.Add(Icon("koshien", "cell"));
            var text = Box("rc-cell__text");
            if (c.Stage != "") text.Add(Text(c.Stage, "rc-cell__stage", "f-body-bd"));
            if (c.Label != "")
            {
                var label = Text(c.Label, "rc-cell__label", "f-body-bd");
                label.EnableInClassList("rc-cell__label--small", c.Stage != "" || (body.childCount > 0 && c.Label.Length > 3));
                text.Add(label);
            }
            body.Add(text);
            cell.Add(body);
            HoverTip.Attach(cell, c.Tip);
            return cell;
        }

        private static Color ColorOf(int schoolId)
            => schoolId == RecordsState.OwnSchool ? SchoolAccent.ForManager()
                : schoolId == RecordsState.UnknownSchool ? SchoolAccent.Charcoal
                : SchoolAccent.Pick(TeamColorProvider.For(schoolId));

        // ── その年の試合 ─────────────────────────────────────
        private static void FillYear(VisualElement panel, RecordsView v, RecordsActions on)
        {
            panel.Clear();
            var head = Header(panel, v.YearTitle, v.YearSpan);
            var schoolBox = Box("rc-hd__school rc-fit");
            var school = Text(v.YearSchool, "rc-hd__title", "f-display");
            schoolBox.Add(school);
            UiComponents.ShrinkToFit(school);
            head.Add(schoolBox);
            head.Add(Text(v.YearResult, "rc-hd__side", "f-body-bd"));

            if (v.Matches.Count == 0)
            {
                panel.Add(UiComponents.EmptyState("まだ公式戦をしていない。"));
                return;
            }
            var list = Scroll(panel);
            foreach (var m in v.Matches)
            {
                var row = Box("rc-match");
                row.Add(Text(m.Date, "rc-match__date", "f-num-bd"));
                row.Add(Text(m.Cup, "rc-match__cup", "f-body-bd"));
                var opponentBox = Box("rc-match__opponent rc-fit");
                var opponent = Text(m.Opponent, "rc-match__name", "f-display");
                opponentBox.Add(opponent);
                UiComponents.ShrinkToFit(opponent);
                row.Add(opponentBox);
                row.Add(BoxChips.Outcome(m.Record.Won ? GameOutcome.Win : m.Record.Lost ? GameOutcome.Loss : GameOutcome.Draw));
                row.Add(Text(m.Score, "rc-match__score", "f-num-bd"));
                if (m.Record.HasDetail)
                {
                    var match = m;
                    row.AddToClassList("rc-match--open");
                    row.RegisterCallback<ClickEvent>(_ => on.OpenMatch(match));
                }
                list.Add(row);
            }
        }

        // ── 個人記録 ───────────────────────────────────────
        private static void FillPeople(VisualElement panel, RecordsView v, RecordsActions on)
        {
            panel.Clear();
            var head = Header(panel, "個人記録");
            head.Add(Box("rc-spacer"));
            for (var i = 0; i < RecordsState.PageLabels.Length; i++)
            {
                var page = i;
                var tab = new Button(() => on.SelectPage(page)) { name = "rc-page-" + i, text = RecordsState.PageLabels[i] };
                tab.AddToClassList("rc-tab");
                tab.AddToClassList("f-body-bd");
                tab.EnableInClassList("rc-tab--on", i == v.Page);
                head.Add(tab);
            }

            if (v.Page == RecordsState.AlumniPage)
            {
                if (v.Alumni.Count == 0) { panel.Add(UiComponents.EmptyState("まだプロへ送り出した教え子はいない。")); return; }
                var alumni = Scroll(panel);
                foreach (var a in v.Alumni)
                {
                    var row = Box("rc-person");
                    row.Add(Text(a.Year, "rc-alumnus__year", "f-num-bd"));
                    row.Add(Text(a.Name, "rc-alumnus__name", "f-display"));
                    row.Add(Text(a.Number, "rc-alumnus__number", "f-body-bd"));
                    row.Add(Text(a.Round, "rc-alumnus__round", "f-body-bd"));
                    alumni.Add(row);
                }
                return;
            }
            if (v.Categories.Count == 0)
            {
                panel.Add(UiComponents.EmptyState(v.Page == 0 ? "まだ試合をしていない。" : "まだ大会を終えていない。"));
                return;
            }
            var list = Scroll(panel);
            foreach (var c in v.Categories)
            {
                var row = Box("rc-person");
                row.Add(Text(c.Label, "rc-person__label", "f-body-bd"));
                for (var i = 0; i < RecordsState.TopCount; i++)
                {
                    var (value, name, year) = i < c.Top.Count ? c.Top[i] : (i == 0 ? RecordsState.None : "", "", "");   // 誰も載らない部門は1位に「―」
                    var holder = Box("rc-holder");
                    holder.EnableInClassList("rc-holder--first", i == 0);
                    holder.Add(UiComponents.SetInnings(Text("", "rc-holder__value", "f-num-bd"), value));
                    var nameBox = Box("rc-holder__namebox rc-fit");
                    var label = Text(name.Replace("　", " "), "rc-holder__name", "f-body-bd");
                    nameBox.Add(label);
                    if (year != "") nameBox.Add(Text(year, "rc-holder__year", "f-num"));
                    UiComponents.ShrinkToFit(label);
                    holder.Add(nameBox);
                    row.Add(holder);
                }
                list.Add(row);
            }
        }

        // ── 小道具 ─────────────────────────────────────────
        private static VisualElement Header(VisualElement panel, string title, string span = "")
        {
            var head = Box("rc-hd");
            var label = Text(title, "rc-hd__title", "f-display");
            if (span == "") head.Add(label);
            else
            {
                var stack = Box("rc-hd__stack");   // 長い校名に幅を譲るため、範囲は見出しの下の段に置く
                stack.Add(label);
                stack.Add(Text(span, "rc-hd__span", "f-body"));
                head.Add(stack);
            }
            panel.Add(head);
            return head;
        }

        private static ScrollView Scroll(VisualElement panel)
        {
            var list = new ScrollView();
            list.AddToClassList("rc-list");
            list.AddToClassList("scroll");
            panel.Add(list);
            return list;
        }

        private static VisualElement Row(VisualElement grid, string cls)
        {
            var row = Box("rc-grid__line " + cls);
            grid.Add(row);
            return row;
        }

        private static VisualElement Box(string classes)
        {
            var e = new VisualElement();
            foreach (var c in classes.Split(' ')) e.AddToClassList(c);
            return e;
        }

        /// <summary>この画面のアイコン。大きさは置き場所で決まる。</summary>
        private static VisualElement Icon(string name, string place) => Box("rc-ic rc-ic--" + name + " rc-ic--at-" + place);

        private static Label Text(string text, string classes, string font)
        {
            var l = new Label(text) { enableRichText = false };
            foreach (var c in classes.Split(' ')) l.AddToClassList(c);
            l.AddToClassList(font);
            return l;
        }
    }
}
