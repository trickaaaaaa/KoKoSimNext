using System.Collections.Generic;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Unity.Components;
using UnityEngine;
using UnityEngine.UIElements;
using Edge = KokoSim.Unity.Components.NewspaperHeadline.Edge;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 号外の、勝ち方で形の変わる紙面（2026-12-30 オーナー決定の11種類のうち、主役の一面を除く10枚）。どの紙面を出すかと文字は
    /// <see cref="ChampionExtra"/> が決め、ここは紙面ごとの割り付けと大見出しの色だけを持つ。
    /// </summary>
    public sealed partial class ChampionPaperView
    {
        /// <summary>地元紙・昔の新聞の紙名（仮）。</summary>
        public const string LocalPaperName = "ふるさと新報", VintagePaperName = "白球新聞";

        private static readonly Color Green = new Color32(11, 138, 72, 255), DarkGreen = new Color32(10, 63, 36, 255), Lemon = new Color32(255, 233, 51, 255),
            Navy = new Color32(18, 58, 140, 255), DeepNavy = new Color32(16, 38, 79, 255), Orange = new Color32(242, 106, 0, 255), Gold = new Color32(233, 185, 58, 255),
            Black = new Color32(14, 14, 16, 255), Wine = new Color32(122, 31, 43, 255), Cream = new Color32(255, 233, 168, 255), Sepia = new Color32(42, 30, 16, 255),
            SepiaPaper = new Color32(220, 203, 163, 255);

        /// <summary>紙面の要素の名前（<c>ChampionPapers.uxml</c>）。</summary>
        internal static string PageName(ChampionLayout layout) => layout == ChampionLayout.Hero ? "cp-paper" : "cpp-" + layout.ToString().ToLowerInvariant();

        /// <summary>選ばれた紙面だけを見せて、中身を組む。</summary>
        private void FillPage(VisualElement root, ChampionExtraPage page, IReadOnlyList<RenderTexture> shots)
        {
            var f = page.Feature;
            FillCommon(root, page);
            if (root.Q("photo") is { } photo) Picture(photo, Shot(shots, 0));
            switch (page.Layout)
            {
                case ChampionLayout.Team: FillTeam(root, page, f); break;
                case ChampionLayout.Stadium: FillStadium(root, page, f); break;
                case ChampionLayout.Local: FillLocal(root, page, f); break;
                case ChampionLayout.Walkoff: FillWalkoff(root, f, shots); break;
                case ChampionLayout.Comeback: FillComeback(root, page, f); break;
                case ChampionLayout.Shutout: FillShutout(root, page, f); break;
                case ChampionLayout.Rout: FillRout(root, page, f, shots); break;
                case ChampionLayout.Members: FillMembers(root, f); break;
                case ChampionLayout.Streak: FillStreak(root, f, shots); break;
                case ChampionLayout.Vintage: FillVintage(root, page, f); break;
            }
        }

        private static RenderTexture Shot(IReadOnlyList<RenderTexture> shots, int i) => shots != null && i < shots.Count ? shots[i] : null;

        /// <summary>どの紙面にもある物: 題字の帯・記事・得点表・得点表の下の2行。</summary>
        private static void FillCommon(VisualElement root, ChampionExtraPage page)
        {
            var d = page.Date;
            Set(root, "mast", "号外　" + PaperName + (page.Layout == ChampionLayout.Members ? "" : "　" + d.Year + "年" + d.Month + "月" + d.Day + "日"));
            if (root.Q("score") is { } score) FillScore(score, page);
            Set(root, "battery", page.Batteries);
            Set(root, "long", page.LongHits);
            if (root.Q("main") != null) Child<VerticalArticle>(root, "main", "cp-article__in").SetText(root.Q("sub") != null ? page.MainText : Joined(page));
            if (root.Q("sub") != null) Child<VerticalArticle>(root, "sub", "cp-article__in").SetText(page.SubText);
            foreach (var (name, text) in new[] { ("main-t", page.MainTitle), ("sub-t", page.SubTitle) })
                if (root.Q(name) != null) Vertical(root, name, text, 22f, 172f, Color.white);
            if (root.Q("sub-t") is { } tag) tag.style.display = page.SubText.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;   // 書くことが無い試合
        }

        /// <summary>記事の枠が1つの紙面: 2つの記事をつなげる（入りきらない文は後ろから落ちる）。</summary>
        private static List<string> Joined(ChampionExtraPage page)
        {
            var all = new List<string>(page.MainText);
            all.AddRange(page.SubText);
            return all;
        }

        private static void FillTeam(VisualElement root, ChampionExtraPage page, ChampionFeature f)
        {
            Horizontal(root, "big", f.Big, 226f, 700f, TextAnchor.MiddleRight, Lemon, new Edge(DarkGreen, 22f), new Edge(Color.white, 13f), new Edge(Green, 6f));
            Horizontal(root, "name", f.Name, 146f, f.Big.Length > 2 ? 620f : 840f, TextAnchor.MiddleLeft, Green, new Edge(DarkGreen, 17f), new Edge(Color.white, 9f));
            Set(root, "lead", f.Lead);
            Set(root, "accent", f.Accent);
            Set(root, "road-t", f.Name + " 戦いの跡");
            var road = root.Q("road");
            road.Clear();
            foreach (var g in page.Road)
            {
                var row = Box(road, "cpp-team__row");
                Text(row, g.Round, "cpp-team__c cpp-team__c--round f-body-bd");
                Text(row, g.OwnScore + "-" + g.OpponentScore, "cpp-team__c cpp-team__c--runs f-body-bd");
                Text(row, g.Opponent, "cpp-team__c cpp-team__c--school f-body-bd").EnableInClassList("is-long", g.Opponent.Length > 7);
            }
        }

        private static void FillStadium(VisualElement root, ChampionExtraPage page, ChampionFeature f)
        {
            Child<PaperShape>(root, "sky", null).SetShade(null, 1, 1, (x, y) => Color.Lerp(new Color32(191, 224, 245, 255), new Color32(243, 248, 252, 255), y));
            Set(root, "paper-name", PaperName);
            Set(root, "date", page.Date.Year + "年" + page.Date.Month + "月" + page.Date.Day + "日");
            bool wide = f.Big.Length < 3;   // 数字が短い（延長の回）: 空いた左を、添える言葉で埋める
            root.Q("lead").EnableInClassList("cpp-stadium__lead--big", wide);
            Horizontal(root, "lead", f.Lead, wide ? 134f : 58f, wide ? 330f : 280f, TextAnchor.MiddleLeft, Yellow, new Edge(Red, wide ? 14f : 10f));
            Horizontal(root, "big", f.Big, 200f, 440f, TextAnchor.MiddleRight, Yellow, new Edge(Navy, 20f), new Edge(Color.white, 14f), new Edge(Red, 8f));
            Horizontal(root, "unit", f.Unit, 76f, 80f, TextAnchor.MiddleLeft, Red, new Edge(Color.white, 10f));
            Vertical(root, "accent", f.Accent, 66f, 620f, Yellow);
            Vertical(root, "name", f.Name, 160f, 420f, Navy, new Edge(Red, 17f), new Edge(Color.white, 11f));
            for (int i = 0; i < 2; i++)
            {
                root.Q("tag-" + i).style.display = i < f.Tags.Count ? DisplayStyle.Flex : DisplayStyle.None;
                if (i < f.Tags.Count) Vertical(root, "tag-" + i, f.Tags[i], 32f, 350f, i == 0 ? Color.white : Red);
            }
            var road = root.Q("road");
            road.Clear();
            foreach (var g in page.Road) Text(road, g.Round + " " + g.OwnScore + "-" + g.OpponentScore + " " + g.Opponent, "cpp-stadium__game f-body-bd");
        }

        private static void FillLocal(VisualElement root, ChampionExtraPage page, ChampionFeature f)
        {
            var d = page.Date;
            string week = d.Day > 0 ? "（" + "日月火水木金土"[(int)new System.DateTime(d.Year, d.Month, d.Day).DayOfWeek] + "）" : "";
            Set(root, "date", d.Year + "年" + d.Month + "月" + d.Day + "日" + week);
            Set(root, "paper-name", LocalPaperName);
            Set(root, "edition", f.Edition);
            Set(root, "season", f.Season);
            Set(root, "place", f.Place);
            Set(root, "caption", f.Caption);
            Horizontal(root, "big", f.Big, 98f, 616f, TextAnchor.MiddleCenter, Ink);
            Vertical(root, "accent", f.Accent, 44f, 392f, Ink);
            var tate = root.Q("tate");
            tate.Clear();
            foreach (var line in new[] { page.Away, page.Home })
            {
                var text = new System.Text.StringBuilder(line.School).Append('　');
                foreach (var c in line.Innings) text.Append(KanjiCell(c));
                text.Append('　').Append(ChampionExtra.Kanji(line.Total));
                var h = new NewspaperHeadline();
                h.SetVertical(text.ToString(), Mathf.Clamp(288f / NewspaperHeadline.LengthOf(text.ToString()), 14f, 18f), Color.white);
                tate.Add(h);
            }
        }

        private static void FillWalkoff(VisualElement root, ChampionFeature f, IReadOnlyList<RenderTexture> shots)
        {
            for (int i = 0; i < 4; i++)
            {
                root.Q("photo-" + i).style.left = i * 300f - 60f;
                Child<PaperShape>(root, "photo-" + i, null).SetPhoto(Shot(shots, i), new Vector2(i == 0 ? 0f : 100f, 0f), new Vector2(0f, 100f));
            }
            Child<PaperShape>(root, "band", null).SetColor(Orange, new Vector2(60f, 0f), Vector2.zero);
            Vertical(root, "name", f.Name, 138f, 300f, Color.white, new Edge(Ink, 13f));
            Vertical(root, "lead", f.Lead, 74f, 310f, Yellow, new Edge(Ink, 9f));
            Horizontal(root, "big", f.Big, 240f, 1010f, TextAnchor.MiddleLeft, Color.white, new Edge(Ink, 28f), new Edge(Orange, 18f));
        }

        private static void FillComeback(VisualElement root, ChampionExtraPage page, ChampionFeature f)
        {
            Set(root, "lead", f.Lead);
            Set(root, "accent", f.Accent);
            bool away = page.OwnIsAway;
            Child<ComebackChart>(root, "chart", null).Set(f.OwnProgress, f.OpponentProgress, f.WorstInning, f.GoAheadInning,
                (away ? page.Away : page.Home).School, (away ? page.Home : page.Away).School);
            Vertical(root, "big", f.Big, 206f, 630f, Color.white, new Edge(DeepNavy, 20f), new Edge(Red, 9f));
        }

        private static void FillShutout(VisualElement root, ChampionExtraPage page, ChampionFeature f)
        {
            Vertical(root, "big", f.Big, 250f, 610f, Color.white);
            Vertical(root, "name", f.Name, 128f, 400f, Gold, new Edge(Black, 13f));
            var stats = root.Q("stats");
            stats.Clear();
            foreach (var (label, n) in new[] { ("許した安打", f.Pitching.Hits), ("三振", f.Pitching.StrikeOuts), ("投球", f.Pitching.Pitches) })
            {
                Text(stats, label, "cpp-shutout__label f-display-lg");
                Text(stats, n.ToString(), "cpp-shutout__number cp-dela");
            }
            var zeros = root.Q("zeros");
            zeros.Clear();
            var opponent = page.OwnIsAway ? page.Home : page.Away;
            for (int i = 0; i < opponent.Innings.Count; i++)
            {
                var box = Box(zeros, "cpp-shutout__zero");
                Text(box, (i + 1) + "回", "cpp-shutout__inning f-body-bd");
                Text(box, opponent.Innings[i], "cpp-shutout__runs cp-dela");
            }
            Set(root, "prose", Prose(page.MainText, 108));
        }

        private static void FillRout(VisualElement root, ChampionExtraPage page, ChampionFeature f, IReadOnlyList<RenderTexture> shots)
        {
            Child<PaperShape>(root, "photo-0", null).SetPhoto(Shot(shots, 0), Vector2.zero, new Vector2(0f, 64f));
            Horizontal(root, "big", f.Big, 136f, 580f, TextAnchor.MiddleLeft, Red, new Edge(Color.white, 15f));
            var (own, opponent) = page.OwnIsAway ? (page.Away, page.Home) : (page.Home, page.Away);
            Set(root, "own", own.Total.ToString());
            Set(root, "opp", "-" + opponent.Total);
            Set(root, "lead", f.Lead);
            Set(root, "prose", Prose(page.MainText, 150));
            Set(root, "lineup-t", own.School + "の打線");
            var rows = root.Q("lineup");
            rows.Clear();
            Row("cpp-rout__row--head", "", "", "選手", "打数", "安打", "打点");
            int atBats = 0, hits = 0, rbi = 0;
            foreach (var b in f.Lineup)
            {
                Row(b.Star ? "cpp-rout__row--star" : null, b.Order > 0 ? b.Order.ToString() : "", b.Position, b.Name, b.AtBats.ToString(), b.Hits.ToString(), b.Rbi.ToString());
                (atBats, hits, rbi) = (atBats + b.AtBats, hits + b.Hits, rbi + b.Rbi);
            }
            Row("cpp-rout__row--total", "", "", "計", atBats.ToString(), hits.ToString(), rbi.ToString());
            Set(root, "line-0", Line(page.Away));
            Set(root, "line-1", Line(page.Home));

            void Row(string kind, string order, string position, string name, string ab, string h, string r)
            {
                var row = Box(rows, "cpp-rout__row");
                if (kind != null) row.AddToClassList(kind);
                Text(row, order, "cpp-rout__c cpp-rout__c--order f-body-bd");
                Text(row, position, "cpp-rout__c cpp-rout__c--pos f-body-bd");
                Text(row, name, "cpp-rout__c cpp-rout__c--name f-body-bd");
                Text(row, ab, "cpp-rout__c cpp-rout__c--n f-body-bd");
                Text(row, h, "cpp-rout__c cpp-rout__c--n cpp-rout__c--hits " + (kind == "cpp-rout__row--head" ? "f-body-bd" : "cp-dela"));
                Text(row, r, "cpp-rout__c cpp-rout__c--n f-body-bd");
            }

            static string Line(ChampionLine line)
            {
                var s = new System.Text.StringBuilder(line.School).Append('　');
                bool wide = false;   // 2桁の回があると、つなげて書くと読めない
                foreach (var c in line.Innings) wide |= c.TrimEnd('×').Length > 1;
                for (int i = 0; i < line.Innings.Count; i++) s.Append(i == 0 ? "" : wide || i % 3 == 0 ? " " : "").Append(line.Innings[i]);
                return s.Append('　').Append(line.Total).ToString();
            }
        }

        private static void FillMembers(VisualElement root, ChampionFeature f)
        {
            Horizontal(root, "big", f.Big, 74f, 1110f, TextAnchor.MiddleLeft, Cream);
            Set(root, "lead", f.Lead);
            Set(root, "name", f.Name);
            int half = (f.Members.Count + 1) / 2;
            foreach (var (list, from, to) in new[] { ("list-l", 0, half), ("list-r", half, f.Members.Count) })
            {
                var box = root.Q(list);
                box.Clear();
                for (int i = from; i < to; i++)
                {
                    var m = f.Members[i];
                    var row = Box(box, "cpp-members__row");
                    Text(row, m.Number.ToString(), "cpp-members__n cp-dela");
                    Text(row, m.Name.Replace('　', ' '), "cpp-members__name f-display");
                    Text(row, m.Grade + "年", "cpp-members__y f-body-bd");
                }
            }
        }

        private static void FillStreak(VisualElement root, ChampionFeature f, IReadOnlyList<RenderTexture> shots)
        {
            Color top = new Color32(255, 243, 196, 255), middle = new Color32(255, 196, 0, 255), bottom = new Color32(227, 154, 0, 255);
            Child<PaperShape>(root, "ground", null).SetShade(null, 1, 20, (x, y) => y < 0.55f ? Color.Lerp(top, middle, y / 0.55f) : Color.Lerp(middle, bottom, (y - 0.55f) / 0.45f));
            var photo = Shot(shots, 0);
            if (photo != null) Child<PaperShape>(root, "fade", null).SetShade(photo, 1, 25, (x, y) => new Color(1f, 1f, 1f, Mathf.Clamp01(y / 0.34f)));
            root.Q("fade").style.display = photo != null ? DisplayStyle.Flex : DisplayStyle.None;
            int n = f.TitleYears.Count;
            Horizontal(root, "big", f.Big, 218f, n > 3 ? 690f : 880f, TextAnchor.MiddleLeft, Red, new Edge(Wine, 24f), new Edge(Color.white, 17f));
            Set(root, "lead", f.Lead);
            var flags = root.Q("flags");
            flags.Clear();
            for (int i = 0; i < n; i++)
            {
                float size = n > 1 ? Mathf.Lerp(n > 3 ? 74f : 92f, n > 3 ? 132f : 164f, i / (n - 1f)) : 164f;   // 今回の旗がいちばん大きい
                var box = Box(flags, "cpp-streak__flag");
                var flag = Box(box, "cpp-flag");
                flag.style.width = flag.style.height = size;
                Text(box, f.TitleYears[i].ToString(), "cpp-streak__year cp-dela").style.fontSize = Mathf.Max(18f, size / 5f + 4f);
            }
        }

        private static void FillVintage(VisualElement root, ChampionExtraPage page, ChampionFeature f)
        {
            Vertical(root, "big", f.Big, 118f, 640f, Sepia);
            Vertical(root, "name", f.Name, 94f, 600f, Sepia);
            Vertical(root, "paper-name", VintagePaperName, 80f, 400f, Sepia);
            Vertical(root, "extra", "號外", 72f, 170f, SepiaPaper);
            Set(root, "caption", f.Caption);
            string year = "";
            foreach (char c in page.Date.Year.ToString()) year += ChampionExtra.Kanji(c - '0');
            Vertical(root, "year", year + "年", 20f, 170f, Sepia);
            Vertical(root, "day", ChampionExtra.Kanji(page.Date.Month) + "月" + ChampionExtra.Kanji(page.Date.Day) + "日", 20f, 170f, Sepia);
            root.Q("year").style.marginLeft = 16f;
            int k = 0;
            foreach (var line in new[] { page.Away, page.Home })
            {
                var row = root.Q("old-" + k++);
                row.Clear();
                Text(row, line.School.Substring(0, Mathf.Min(2, line.School.Length)), "cpp-vintage__c cpp-vintage__c--school f-display");
                foreach (var c in line.Innings) Text(row, KanjiCell(c), "cpp-vintage__c f-display").EnableInClassList("is-small", line.Innings.Count > 10 || KanjiCell(c).Length > 1);
                Text(row, ChampionExtra.Kanji(line.Total), "cpp-vintage__c cpp-vintage__c--total f-display");
            }
            // 周りが焼けて濃くなった紙
            Child<PaperShape>(root, "ground", null).SetShade(null, 24, 20, (x, y) =>
            {
                float d = new Vector2((x - 0.5f) / 0.5f, (y - 0.45f) / 0.55f).magnitude / 1.414f;
                return new Color(95 / 255f, 62 / 255f, 20 / 255f, 0.42f * Mathf.Clamp01((d - 0.45f) / 0.55f));
            });
        }

        /// <summary>得点表の1マスを漢数字に（「3×」→「三×」）。</summary>
        private static string KanjiCell(string cell)
            => cell == "×" ? cell : ChampionExtra.Kanji(int.Parse(cell.TrimEnd('×'))) + (cell.EndsWith("×") ? "×" : "");

        // ── 部品 ──

        private static void Set(VisualElement root, string name, string text)
        {
            if (root.Q<Label>(name) is { } l) l.text = text ?? "";
        }

        /// <summary>
        /// 横書きの記事。<paramref name="max"/> 字に収まる文までつなぐ（最初の文は必ず入れる）。句読点と閉じ括弧は、行の頭へ送られないように前の1字とつなぐ。
        /// </summary>
        internal static string Prose(IReadOnlyList<string> sentences, int max)
        {
            var s = new System.Text.StringBuilder();
            for (int i = 0; i < sentences.Count && (i == 0 || s.Length + sentences[i].Length <= max); i++) s.Append(sentences[i]);
            return System.Text.RegularExpressions.Regex.Replace(s.ToString(), "[^。、）][。、）]+", m => "<nobr>" + m.Value + "</nobr>");
        }

        private static VisualElement Box(VisualElement parent, string kind)
        {
            var e = new VisualElement();
            e.AddToClassList(kind);
            parent.Add(e);
            return e;
        }

        private static Label Text(VisualElement parent, string text, string kinds)
        {
            var l = new Label(text);
            foreach (var kind in kinds.Split(' ')) l.AddToClassList(kind);
            parent.Add(l);
            return l;
        }

        /// <summary>縦の見出し。<paramref name="height"/> に収まらないときは字を小さくする。</summary>
        private static void Vertical(VisualElement root, string name, string text, float size, float height, Color fill, params Edge[] edges)
        {
            float fit = Mathf.Min(size, height / Mathf.Max(1f, NewspaperHeadline.LengthOf(text)));
            Child<NewspaperHeadline>(root, name, null).SetVertical(text, fit, fill, Scaled(edges, fit / size));
        }

        /// <summary>横の見出し。<paramref name="width"/> に収まらないときは字を小さくする。</summary>
        private static void Horizontal(VisualElement root, string name, string text, float size, float width, TextAnchor align, Color fill, params Edge[] edges)
            => Child<NewspaperHeadline>(root, name, null).SetHorizontal(text, size, width, align, fill, edges);

        private static Edge[] Scaled(Edge[] edges, float k)
        {
            var scaled = new Edge[edges.Length];
            for (int i = 0; i < edges.Length; i++) scaled[i] = new Edge(edges[i].Color, edges[i].Radius * k);
            return scaled;
        }
    }
}
