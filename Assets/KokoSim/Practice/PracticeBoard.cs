using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Practice;
using KokoSim.Unity.Components;
using KokoSim.Unity.MatchResult;
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Practice
{
    /// <summary>
    /// 練習試合画面の組み立て（設計書06 §3.3c・2026-12-30 オーナー決定「目的のカード」）。
    /// 上の帯・目的のタブ・相手校のカードを作る。状態は持たない。
    /// </summary>
    public static class PracticeBoard
    {
        private const int Columns = 4;
        private const int Rows = 2;
        /// <summary>帯に並べる今年度の勝敗の札の数（新しいほうから）。</summary>
        private const int SeasonMarks = 12;
        /// <summary>カードの6角形の半径[px]。</summary>
        internal const float RadarRadius = 46f;

        // ── 上の帯 ─────────────────────────────────────────
        public static void FillBand(VisualElement band, PracticeMatchView v)
        {
            if (band == null) return;
            band.Clear();
            band.Add(Text("練習試合", "pm-band__title", "f-display"));

            var week = Box("pm-band__item");
            week.Add(Text("今週", "pm-band__key", "f-body-bd"));
            for (var i = 0; i < v.WeekSlots; i++) week.Add(Icon(i < v.WeekRemaining ? "ball-on" : "ball-off", "band"));
            week.Add(Text(v.WeekText, "pm-band__val", "f-body-bd"));
            band.Add(week);

            var cost = Box("pm-band__item");
            cost.Add(Text("1試合", "pm-band__key", "f-body-bd"));
            cost.Add(Text(v.CostText, "pm-band__num", "f-num-bd"));
            cost.Add(Text("万円", "pm-band__unit", "f-body-bd"));
            if (v.FundsShort) cost.Add(Text("部費が足りない", "pm-band__val", "f-body-bd"));
            band.Add(cost);
            band.Add(Box("pm-spacer"));

            band.Add(Text("今年度", "pm-band__key", "f-body-bd"));
            Count(band, v.Season.Count(o => o == GameOutcome.Win), "勝");
            Count(band, v.Season.Count(o => o == GameOutcome.Loss), "敗");
            var draws = v.Season.Count(o => o == GameOutcome.Draw);
            if (draws > 0) Count(band, draws, "分");
            if (v.Season.Count == 0) return;
            var marks = Box("pm-band__marks");
            foreach (var o in v.Season.Skip(Math.Max(0, v.Season.Count - SeasonMarks))) marks.Add(BoxChips.Outcome(o));
            band.Add(marks);
        }

        private static void Count(VisualElement band, int n, string unit)
        {
            band.Add(Text(n.ToString(), "pm-band__num", "f-num-bd"));
            band.Add(Text(unit, "pm-band__unit", "f-body-bd"));
        }

        // ── 目的のタブ ──────────────────────────────────────
        public static void FillTabs(VisualElement host, PracticeMatchView v, Action<PracticeAim> select)
        {
            if (host == null) return;
            host.Clear();
            foreach (var t in v.Tabs)
            {
                var aim = t.Aim;
                var b = new Button(() => select(aim)) { text = t.Label, name = "pm-aim-" + aim.ToString().ToLowerInvariant() };
                b.AddToClassList("pm-tab");
                b.AddToClassList("f-body-bd");
                b.EnableInClassList("pm-tab--on", aim == v.Aim);
                b.EnableInClassList("pm-tab--last", ReferenceEquals(t, v.Tabs[v.Tabs.Count - 1]));
                host.Add(b);
            }
        }

        // ── 相手校のカード ────────────────────────────────────
        public static void FillCards(VisualElement body, PracticeMatchView v, Action<int> request)
        {
            if (body == null) return;
            body.Clear();
            if (v.Cards.Count == 0)
            {
                var empty = Box("pm-empty");
                empty.Add(UiComponents.EmptyState(v.EmptyText));
                body.Add(empty);
                return;
            }
            for (var r = 0; r < Rows; r++)
            {
                var row = Box(r == Rows - 1 ? "pm-cards pm-cards--last" : "pm-cards");
                for (var c = 0; c < Columns; c++)
                {
                    var i = r * Columns + c;
                    // 8校に足りないときも、カードの幅を変えない
                    var card = i < v.Cards.Count ? Card(v.Cards[i], i, v.OwnValues01, request) : Box("pm-card pm-card--none");
                    card.EnableInClassList("pm-card--last", c == Columns - 1);
                    row.Add(card);
                }
                body.Add(row);
            }
        }

        private static VisualElement Card(PracticeCard d, int index, IReadOnlyList<float> own, Action<int> request)
        {
            var card = Box("pm-card");
            card.name = "pm-card-" + index;

            var hd = Box("pm-card__hd");
            hd.Add(Fit(d.Name, "pm-card__namecell", "pm-card__name", "f-display"));
            if (!string.IsNullOrEmpty(d.PrefectureName)) hd.Add(Text(d.PrefectureName, "pm-card__pref", "f-body-bd"));
            hd.Add(Rank(d.TierLetter, 30));
            hd.Add(Text(d.Overall.ToString(), "pm-card__overall", "f-num-bd"));
            card.Add(hd);

            var mid = Box("pm-card__mid");
            mid.Add(Radar(d, own));
            var facts = Box("pm-card__facts");
            foreach (var (label, grade) in d.Highlights)
            {
                var line = Box("pm-fact");
                line.Add(Text(label, "pm-fact__key", "f-body-bd"));
                line.Add(Rank(grade, 26));
                facts.Add(line);
            }
            if (!string.IsNullOrEmpty(d.CupText))
            {
                var cup = Box("pm-fact");
                if (d.CupRank > 0) cup.Add(Icon("cup-" + d.CupRank, "cup"));
                cup.Add(Text(d.CupText, "pm-fact__cup", "f-body-bd"));
                facts.Add(cup);
            }
            if (d.LastOutcome is { } outcome)
            {
                var last = Box("pm-fact");
                last.Add(BoxChips.Outcome(outcome));
                last.Add(Text(d.LastScore, "pm-fact__score", "f-num-bd"));
                facts.Add(last);
            }
            mid.Add(facts);
            card.Add(mid);

            foreach (var p in d.KeyPlayers) card.Add(KeyPlayer(p));

            var ft = Box("pm-card__ft");
            ft.Add(Text("受けてくれる", "pm-card__acceptkey", "f-body-bd"));
            ft.Add(Text(d.AcceptPercent.ToString(), "pm-card__accept", "f-num-bd"));
            ft.Add(Text("%", "pm-card__acceptunit", "f-body-bd"));
            ft.Add(Box("pm-spacer"));
            var id = d.SchoolId;
            var b = new Button(() => request(id)) { text = d.Refused ? "断られた" : "申し込む", name = "pm-request-" + index };
            b.AddToClassList("pm-request");
            b.AddToClassList("f-body-bd");
            b.EnableInClassList("pm-request--off", !d.CanRequest);
            b.SetEnabled(d.CanRequest);
            ft.Add(b);
            card.Add(ft);
            return card;
        }

        private static VisualElement KeyPlayer(PracticeKeyPlayer p)
        {
            var row = Box("pm-player");
            row.Add(UiComponents.GradeChip(p.Grade));
            row.Add(Fit(p.Name, "pm-player__namecell", "pm-player__name", "f-display"));
            row.Add(Text(p.Key, "pm-player__key", "f-body-bd"));
            if (!string.IsNullOrEmpty(p.RankLetter))
            {
                row.Add(Rank(p.RankLetter, 24));
                return row;
            }
            row.Add(Text(p.Number, "pm-player__num", "f-num-bd"));
            if (!string.IsNullOrEmpty(p.Unit)) row.Add(Text(p.Unit, "pm-player__unit", "f-body-bd"));
            return row;
        }

        /// <summary>相手校の6角形（ランクの色）に、自校の形（スクールカラーの線）を重ねる。</summary>
        private static VisualElement Radar(PracticeCard d, IReadOnlyList<float> own)
        {
            var host = Box("pm-radar");
            host.Add(Shape("pm-radar__shape", d.Radar.Select(a => a.Value01).ToList(), RankPalette.Of(d.TierLetter), 0.34f));
            host.Add(Shape("pm-radar__shape pm-radar__shape--own", own, SchoolAccent.ForManager(), 0f));
            var n = d.Radar.Count;
            for (var i = 0; i < n; i++)
            {
                var label = Text(d.Radar[i].Label, "pm-radar__label", "f-body-bd");
                var side = i % 3;   // 0＝上と下（中央ぞろえ）。ほかは左右の外側へ逃がす
                var at = RadarChart.AxisPoint(0f, 0f, RadarRadius + (side == 0 ? 12f : 8f), i, n);
                label.style.left = Length.Percent(50);
                label.style.top = Length.Percent(50);
                label.style.marginLeft = at.x;
                label.style.marginTop = at.y;
                label.style.translate = new Translate(
                    Length.Percent(side == 0 ? -50 : i < 3 ? 0 : -100), Length.Percent(-50));
                host.Add(label);
            }
            return host;
        }

        private static TeamRadar Shape(string classes, IReadOnlyList<float> values, Color color, float fill)
        {
            var r = new TeamRadar { Radius = RadarRadius };
            foreach (var c in classes.Split(' ')) r.AddToClassList(c);
            r.SetData(values, color, fill);
            return r;
        }

        // ── 小道具 ─────────────────────────────────────────
        private static VisualElement Box(string classes)
        {
            var e = new VisualElement();
            foreach (var c in classes.Split(' ')) e.AddToClassList(c);
            return e;
        }

        /// <summary>この画面のアイコン（<c>Assets/UI/Images/practice/</c>。今週の試合＝白球／県大会＝カップ）。</summary>
        private static VisualElement Icon(string name, string place) => Box("pm-ic pm-ic--" + name + " pm-ic--at-" + place);

        private static Label Text(string text, string classes, string font)
        {
            var l = new Label(text) { enableRichText = false };
            foreach (var c in classes.Split(' ')) l.AddToClassList(c);
            l.AddToClassList(font);
            return l;
        }

        /// <summary>欄の幅に入らない長い名前だけ字を縮める（14px まで）。</summary>
        private static VisualElement Fit(string text, string cell, string cls, string font)
        {
            var box = Box(cell + " pm-fit");
            var l = Text(text, cls, font);
            box.Add(l);
            UiComponents.ShrinkToFit(l);
            return box;
        }

        private static Label Rank(string grade, int px)
        {
            var chip = UiComponents.RankChipLegacy(grade);
            chip.AddToClassList("pm-g");
            chip.AddToClassList("pm-g--" + px);
            return chip;
        }
    }
}
