using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Components;
using KokoSim.Unity.Practice;
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Tournament
{
    /// <summary>
    /// 大会・全国の画面の組み立て（設計書06 §3.5・2026-12-30 オーナー決定「大会の一年」）。
    /// 上の帯・大会の無い時期の欄・大会中の左の欄・学校の詳細を作る。状態は持たない。
    /// </summary>
    public static class TournamentHubBoard
    {
        // ── 上の帯 ─────────────────────────────────────────

        /// <summary>大会の無い時期の帯: 次の大会と、開幕までの週。</summary>
        public static void FillBand(VisualElement band, YearView v)
        {
            band.Clear();
            band.Add(Icon(v.NextPicture, "band"));
            band.Add(Text("次の大会", "tn-band__key", "f-body-bd"));
            band.Add(Text(v.NextName, "tn-band__title", "f-display"));
            if (v.NextDate != "") band.Add(Text(v.NextDate, "tn-band__text", "f-body-bd"));
            if (v.WeeksLeft > 0)
            {
                band.Add(Text("あと", "tn-band__key tn-band__key--far", "f-body-bd"));
                band.Add(Text(v.WeeksLeft.ToString(), "tn-band__num", "f-num-bd"));
                band.Add(Text("週", "tn-band__unit", "f-body-bd"));
            }
            else band.Add(Text("今週", "tn-band__text", "f-body-bd"));
            if (v.NextGoal != "") band.Add(Text(v.NextGoal, "tn-band__text tn-band__text--far", "f-body-bd"));
        }

        /// <summary>大会中の帯: 大会の名前・出場校の数・自校の勢い。右に画面の切り替え。</summary>
        public static void FillBand(VisualElement band, LiveView v, IReadOnlyList<(string Name, string Label, bool On, Action Click)> tabs)
        {
            band.Clear();
            band.Add(Icon(v.Picture, "band"));
            var title = Text(v.Title, "tn-band__title", "f-display");
            title.name = "tb-title";
            band.Add(title);
            band.Add(Text(v.FieldCount.ToString(), "tn-band__num tn-band__num--far", "f-num-bd"));
            band.Add(Text("校", "tn-band__unit", "f-body-bd"));
            if (v.Status != "") band.Add(Text(v.Status, "tn-band__text", "f-body-bd"));
            if (v.Momentum >= 0)
            {
                // 数字は出さず、光っている白球の数で見せる（UI原則③⑥）
                band.Add(Text("勢い", "tn-band__key tn-band__key--far", "f-body-bd"));
                for (var i = 0; i < MomentumCoeff.MaxLevel; i++) band.Add(Icon(i < v.Momentum ? "ball-on" : "ball-off", "momentum"));
            }
            if (v.Champion != "")
            {
                band.Add(Icon("cup-1", "champion"));
                band.Add(Text(v.Champion, "tn-band__text", "f-display"));
            }
            band.Add(Box("tn-spacer"));
            foreach (var (name, label, on, click) in tabs)
            {
                var tab = new Button(click) { name = name, text = label };
                tab.AddToClassList("tn-tab");
                tab.AddToClassList("f-body-bd");
                tab.EnableInClassList("tn-tab--on", on);
                band.Add(tab);
            }
        }

        private static readonly KokoSim.Engine.Match.Game.MomentumCoefficients MomentumCoeff = new KokoSim.Engine.Match.Game.MomentumCoefficients();

        // ── 大会の無い時期 ────────────────────────────────────

        public static void FillYear(VisualElement view, YearView v, Action<TournamentKind> select, Action<int> openSchool)
        {
            var road = view.Q("tn-road");
            road.Clear();
            foreach (var c in v.Cards) road.Add(Card(c, road.childCount == v.Cards.Count - 1, select));

            var past = view.Q("tn-past");
            past.Clear();
            Header(past, v.PastTitle == "" ? "前の大会" : v.PastTitle);
            if (v.Past.Count == 0) past.Add(UiComponents.EmptyState("まだ大会を終えていない。"));
            else
            {
                var list = Box("tn-past__list");
                for (var i = 0; i < v.Past.Count; i++) list.Add(PastRow(v.Past[i], i, openSchool));
                past.Add(list);
            }

            var strong = view.Q("tn-strong");
            strong.Clear();
            Header(strong, "県内の強い学校");
            var head = Box("tn-strong__row tn-strong__row--head");
            head.Add(Box("tn-strong__namecell"));
            foreach (var s in v.Seasons) head.Add(Text(s, "tn-strong__col", "f-body-bd"));
            head.Add(Text(DisplayNames.Current.Koshien, "tn-strong__count", "f-body-bd"));
            strong.Add(head);
            foreach (var s in v.Strong)
            {
                var row = Box("tn-strong__row tn-open");
                row.name = "tn-strong-" + s.SchoolId;
                row.Add(UiComponents.RankChipLegacy(s.Tier));
                row.Add(Fit(s.Name, "tn-strong__namecell", "tn-strong__name", "f-display"));
                foreach (var p in s.Placings) row.Add(Placing(p, "tn-strong__col"));
                row.Add(Dash(s.KoshienCount > 0 ? s.KoshienCount + "回" : "", "tn-strong__count"));
                OnClick(row, () => openSchool(s.SchoolId));
                strong.Add(row);
            }
        }

        private static VisualElement Card(YearCard c, bool last, Action<TournamentKind> select)
        {
            var card = Box("tn-card tn-card--" + c.State.ToString().ToLowerInvariant());
            card.name = "tn-card-" + c.Kind;
            card.EnableInClassList("tn-card--last", last);
            card.EnableInClassList("tn-card--selected", c.Selected);
            card.Add(Text(c.Date, "tn-card__date", "f-num-bd"));
            var picture = Icon(c.Picture, "card");
            picture.EnableInClassList("tn-ic--none", c.Absent);
            card.Add(picture);
            card.Add(Text(c.Name, "tn-card__name", "f-display"));
            var line = Box("tn-card__line");
            if (c.Cup > 0) line.Add(Icon("cup-" + c.Cup, "small"));
            line.Add(Text(c.Text, "tn-card__text", "f-body-bd"));
            card.Add(line);
            card.Add(Fit(c.Sub, "tn-card__subcell", "tn-card__sub", "f-body-bd"));
            if (!c.HasResult) return card;
            card.AddToClassList("tn-open");
            OnClick(card, () => select(c.Kind));
            return card;
        }

        private static VisualElement PastRow(PastSchool s, int index, Action<int> openSchool)
        {
            // 優勝・準優勝・ベスト4は絵を大きく、ベスト8は言葉で
            var row = Box("tn-past__row tn-open tn-past__row--" + (index == 0 ? "first" : index == 1 ? "second" : index < 4 ? "third" : "rest"));
            row.name = "tn-past-" + index;
            if (s.Placing.Cup > 0) row.Add(Icon("cup-" + s.Placing.Cup, "past"));
            else row.Add(Text(s.Placing.Label, "tn-past__label", "f-body-bd"));
            row.Add(Fit(s.Name, "tn-past__namecell", "tn-past__name", "f-display"));
            row.Add(UiComponents.RankChipLegacy(s.Tier));
            OnClick(row, () => openSchool(s.SchoolId));
            return row;
        }

        // ── 大会中の左の欄 ───────────────────────────────────

        public static void FillSide(VisualElement side, LiveView v, Action<int> openSchool)
        {
            side.Clear();
            side.EnableInClassList("tn-side--narrow", v.Next == null);   // 6角形が無いぶん、表に幅を渡す
            var top = Box("tn-panel tn-side__top");
            side.Add(top);
            if (v.Next != null) FillNext(top, v.Next, openSchool);
            else FillRecent(top, v);

            if (v.Favorites.Count == 0) return;
            var favorites = Box("tn-panel tn-side__favorites");
            Header(favorites, v.FavoritesTitle);
            foreach (var f in v.Favorites)
            {
                var row = Box("tn-favorite tn-open");
                row.name = "tn-favorite-" + f.SchoolId;
                row.Add(UiComponents.ContenderMark(f.MarkClass));
                row.Add(Fit(f.Name, "tn-favorite__namecell", "tn-favorite__name", "f-display"));
                // 県名と結果の両方は入らない。負けた後は結果のほうが大事
                var note = f.Result != "" ? f.Result : f.PrefectureName;
                if (note != "") row.Add(Text(note, "tn-favorite__note", "f-body-bd"));
                row.Add(UiComponents.RankChipLegacy(f.Tier));
                OnClick(row, () => openSchool(f.SchoolId));
                favorites.Add(row);
            }
            side.Add(favorites);
        }

        private static void FillNext(VisualElement panel, NextMatchView m, Action<int> openSchool)
        {
            panel.name = "tn-next";
            Header(panel, "次の試合").Add(Text(m.When, "tn-hd__side", "f-body-bd"));
            var name = Box("tn-next__head tn-open");
            name.Add(Fit(m.Name, "tn-next__namecell", "tn-next__name", "f-display"));
            if (m.PrefectureName != "") name.Add(Text(m.PrefectureName, "tn-favorite__note", "f-body-bd"));
            name.Add(UiComponents.RankChipLegacy(m.Tier));
            OnClick(name, () => openSchool(m.SchoolId));
            panel.Add(name);
            var body = Box("tn-next__body");
            body.Add(Radar(m.Strength, m.Tier, TournamentHubState.OwnStrength(), 84f));
            foreach (var p in m.KeyPlayers) body.Add(KeyPlayer(p));
            panel.Add(body);
        }

        private static void FillRecent(VisualElement panel, LiveView v)
        {
            panel.name = "tn-recent";
            Header(panel, "最近の試合");
            if (v.Recent.Count == 0) { panel.Add(UiComponents.EmptyState("まだ試合は行われていない。")); return; }
            foreach (var m in v.Recent)
            {
                var row = Box("tn-recent__row");
                row.Add(Text(m.RoundName, "tn-recent__round", "f-body-bd"));
                row.Add(Fit(SchoolNames.Stem(m.WinnerName), "tn-recent__cell", "tn-recent__name", "f-display"));
                row.Add(Text(m.WinnerScore + "-" + m.LoserScore, "tn-recent__score", "f-num-bd"));
                row.Add(Fit(SchoolNames.Stem(m.LoserName), "tn-recent__cell", "tn-recent__name tn-recent__name--lost", "f-display"));
                panel.Add(row);
            }
        }

        // ── 学校の詳細 ──────────────────────────────────────

        /// <summary>左＝学校の姿（6角形・注目の2人・成績）、右＝登録メンバー。</summary>
        public static void FillSchool(VisualElement view, SchoolPage p, Action back, Func<TournamentPreviewState.MemberRow, VisualElement> memberRow, VisualElement memberHeader)
        {
            var card = view.Q("tn-school-card");
            card.Clear();
            var head = Box("tn-hd tn-hd--school");
            head.style.backgroundColor = p.IsOwn ? SchoolAccent.ForManager() : SchoolAccent.Pick(TeamColorProvider.For(p.SchoolId));
            var name = Fit(p.Name, "tn-school__namecell", "tn-school__name", "f-display");
            name.name = "td-title";
            head.Add(name);
            if (p.IsCentury) head.Add(UiComponents.CenturyMark());
            head.Add(UiComponents.RankChipLegacy(p.Tier));
            card.Add(head);

            var body = Box("tn-school__body");
            // 寸評の無い時期と、注目の2人を出さない自校は、空くぶんだけ6角形を大きく見せる
            body.Add(Radar(p.Strength, p.Tier, p.IsOwn ? null : TournamentHubState.OwnStrength(), p.Blurb == "" || p.IsOwn ? 112f : 76f));
            foreach (var k in p.KeyPlayers) body.Add(KeyPlayer(k));
            if (p.Tag != "") body.Add(Fact("シード", Text(p.Tag, "tn-fact__value", "f-body-bd")));
            if (p.Placings.Count > 0)
            {
                // 直近の春・夏・秋の県大会を1行に並べる（古い順）
                var row = Box("tn-fact");
                foreach (var (season, placing) in p.Placings)
                {
                    var cell = Box("tn-fact__season");
                    cell.Add(Text(season, "tn-fact__seasonname", "f-body-bd"));
                    cell.Add(Placing(placing, "tn-fact__placing"));
                    row.Add(cell);
                }
                body.Add(row);
            }
            body.Add(Fact(DisplayNames.Current.Koshien, Text(p.Koshien, "tn-fact__value", "f-body-bd")));
            if (!p.IsOwn) body.Add(Fact("自校との対戦", Text(p.Meetings, "tn-fact__value", "f-body-bd")));
            if (p.Blurb != "")
            {
                var blurb = Text(Kinsoku.Apply(p.Blurb), "tn-school__blurb", "f-body-bd");
                blurb.enableRichText = true;   // 行頭に句読点を置かないための印を含む
                body.Add(blurb);
            }
            card.Add(body);

            var roster = view.Q("tn-school-roster");
            roster.Clear();
            var bar = Header(roster, "登録メンバー");
            bar.Add(Text(p.StatsCaption, "tn-hd__side", "f-body-bd"));
            var button = new Button(back) { name = "tp-detail-back", text = "◀ 戻る" };
            button.AddToClassList("tn-tab");
            button.AddToClassList("f-body-bd");
            bar.Add(button);
            roster.Add(memberHeader);
            foreach (var m in p.Members) roster.Add(memberRow(m));
        }

        private static VisualElement Fact(string key, VisualElement value)
        {
            var row = Box("tn-fact");
            row.Add(Text(key, "tn-fact__key", "f-body-bd"));
            row.Add(value);
            return row;
        }

        // ── 共通の部品 ──────────────────────────────────────

        /// <summary>学校の6角形（ランクの色）。<paramref name="own"/> があれば、自校の形をスクールカラーの線で重ねる。数字は出さない（#3428）。</summary>
        public static VisualElement Radar(TeamStrength strength, string tier, TeamStrength own, float radius)
            => Radar(TeamRadarAxes.WithoutNumbers(strength), tier, own, radius);

        public static VisualElement Radar(IReadOnlyList<KokoSim.Unity.Players.RadarAxis> axes, string tier, TeamStrength own, float radius)
        {
            var host = Box("tn-radar");
            host.style.width = radius * 2f + 116f;
            host.style.height = radius * 2f + 46f;
            host.Add(Shape(axes.Select(a => a.Value01).ToList(), RankPalette.Of(tier), 0.34f, radius));
            if (own != null)
            {
                var line = Shape(TeamRadarAxes.WithoutNumbers(own).Select(a => a.Value01).ToList(), SchoolAccent.ForManager(), 0f, radius);
                line.AddToClassList("tn-radar__shape--own");
                host.Add(line);
            }
            for (var i = 0; i < axes.Count; i++)
            {
                var label = Text(axes[i].Label, "tn-radar__label", "f-body-bd");
                var side = i % 3;   // 0＝上と下（中央ぞろえ）。ほかは左右の外側へ逃がす
                var at = RadarChart.AxisPoint(0f, 0f, radius + (side == 0 ? 12f : 8f), i, axes.Count);
                label.style.left = Length.Percent(50);
                label.style.top = Length.Percent(50);
                label.style.marginLeft = at.x;
                label.style.marginTop = at.y;
                label.style.translate = new Translate(Length.Percent(side == 0 ? -50 : i < 3 ? 0 : -100), Length.Percent(-50));
                host.Add(label);
            }
            return host;
        }

        private static TeamRadar Shape(IReadOnlyList<float> values, Color color, float fill, float radius)
        {
            var r = new TeamRadar { Radius = radius };
            r.AddToClassList("tn-radar__shape");
            r.SetData(values, color, fill);
            return r;
        }

        private static VisualElement KeyPlayer(PracticeKeyPlayer p)
        {
            var row = Box("tn-player");
            row.Add(UiComponents.GradeChip(p.Grade));
            row.Add(Fit(p.Name, "tn-player__namecell", "tn-player__name", "f-display"));
            row.Add(Text(p.Key, "tn-player__key", "f-body-bd"));
            if (p.RankLetter != "") { row.Add(UiComponents.RankChipLegacy(p.RankLetter)); return row; }
            row.Add(Text(p.Number, "tn-player__num", "f-num-bd"));
            if (p.Unit != "") row.Add(Text(p.Unit, "tn-player__unit", "f-body-bd"));
            return row;
        }

        private static VisualElement Placing(HubPlacing p, string cls)
        {
            var cell = Box("tn-placing " + cls);
            if (p.Cup > 0) cell.Add(Icon("cup-" + p.Cup, "small"));
            cell.Add(Dash(p.Label, "tn-placing__text"));
            return cell;
        }

        /// <summary>無いものは「―」を薄く。</summary>
        private static Label Dash(string text, string cls)
        {
            var l = Text(text == "" ? TournamentHubState.None : text, cls, "f-body-bd");
            l.EnableInClassList("tn-dash", text == "");
            return l;
        }

        private static VisualElement Header(VisualElement panel, string title)
        {
            var head = Box("tn-hd");
            head.Add(Text(title, "tn-hd__title", "f-display"));
            head.Add(Box("tn-spacer"));
            panel.Add(head);
            return head;
        }

        private static void OnClick(VisualElement e, Action run) => e.RegisterCallback<ClickEvent>(_ => run());

        /// <summary>入らない長さのときだけ字を縮める1行。</summary>
        private static VisualElement Fit(string text, string cellClasses, string classes, string font)
        {
            var cell = Box(cellClasses + " tn-fit");
            var label = Text(text, classes, font);
            cell.Add(label);
            UiComponents.ShrinkToFit(label);
            return cell;
        }

        private static VisualElement Box(string classes)
        {
            var e = new VisualElement();
            foreach (var c in classes.Split(' ')) e.AddToClassList(c);
            return e;
        }

        /// <summary>この画面のアイコン。大きさは置き場所で決まる。</summary>
        private static VisualElement Icon(string name, string place) => Box("tn-ic tn-ic--" + name + " tn-ic--at-" + place);

        private static Label Text(string text, string classes, string font)
        {
            var l = new Label(text) { enableRichText = false };
            foreach (var c in classes.Split(' ')) l.AddToClassList(c);
            l.AddToClassList(font);
            return l;
        }
    }
}
