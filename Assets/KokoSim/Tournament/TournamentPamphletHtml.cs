using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Tournament
{
    /// <summary>
    /// 大会展望の「大会パンフレット」HTML（issue #645・紙面は案B＝左に索引の2段）。
    /// ビューモデル→文字列の純関数。UI（VisualElement）にも IO にも触らない＝書き出しとブラウザ起動は Controller の薄い層。
    /// 単一ファイル完結（CSS インライン・JS/CDN/画像/フォント埋め込みなし）。書体は汎用 serif / sans-serif だけを指定する
    /// （フォントの同梱・指名は再配布問題＝2026-08-12 の件）。配色は design-19「デーゲーム・フルNB」の昼値。
    /// </summary>
    public static class TournamentPamphletHtml
    {
        /// <summary>出場校1校ぶん（登録メンバー表＋索引の1行）。</summary>
        public sealed class School
        {
            public TournamentPreviewState.RosterBlock Block;
            /// <summary>代表区画（甲子園「神奈川県」等）。県大会は空。</summary>
            public string Region = "";
            public bool IsManager;
        }

        /// <summary>紙面用の寸法（画面より文字が小さいぶん詰める）。</summary>
        public static readonly NewspaperBracketMetrics Metrics =
            new NewspaperBracketMetrics(NameWidth: 150, RoundWidth: 56, RowPitch: 22, HeaderHeight: 28, ChampionGap: 44);

        /// <summary>勝ち抜き戦のパンフレット（展望＋トーナメント表＋出場全校の登録メンバー）。</summary>
        public static string Render(TournamentPreviewState.View view, NewspaperBracket bracket, IReadOnlyList<School> schools)
            => RenderPage(view, schools, "bracket", "トーナメント表", sb =>
            {
                sb.Append("<section id=\"bracket\">\n<h2>トーナメント表</h2>\n<div class=\"bracket\">");
                AppendBracketSvg(sb, bracket, schools);
                sb.Append("</div>\n</section>\n");
            });

        /// <summary>
        /// リーグ戦（地区予選のブロック総当たり）のパンフレット（issue #783）。トーナメント表の代わりに
        /// **全ブロックの星取表＋順位**を載せる（自校ブロックが先頭、残りはブロック番号順）。
        /// 登録メンバー表と索引は <paramref name="schools"/>（＝自校ブロックの学校だけ）。
        /// </summary>
        public static string RenderLeague(TournamentPreviewState.View view, IReadOnlyList<LeagueCrossTableView> tables,
            IReadOnlyList<School> schools)
            => RenderPage(view, schools, "blocks", "ブロック戦績", sb =>
            {
                sb.Append("<section id=\"blocks\">\n<h2>ブロック戦績</h2>\n");
                var anchorOf = AnchorsOf(schools);
                var ordered = new List<LeagueCrossTableView>();
                foreach (var t in tables) if (t.IsManagerBlock) ordered.Add(t);
                var rest = new List<LeagueCrossTableView>();
                foreach (var t in tables) if (!t.IsManagerBlock) rest.Add(t);
                rest.Sort((a, b) => a.Block.CompareTo(b.Block));
                ordered.AddRange(rest);
                foreach (var t in ordered) AppendCrossTable(sb, t, anchorOf);
                sb.Append("</section>\n");
            });

        private static string RenderPage(TournamentPreviewState.View view, IReadOnlyList<School> schools,
            string drawId, string drawTitle, System.Action<StringBuilder> appendDraw)
        {
            var sb = new StringBuilder(64 * 1024);
            sb.Append("<!doctype html>\n<html lang=\"ja\">\n<head>\n<meta charset=\"utf-8\">\n")
              .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
              .Append("<title>").Append(Esc(view.Title)).Append(" 大会パンフレット</title>\n<style>")
              .Append(Css).Append("</style>\n</head>\n<body>\n<div class=\"layout\">\n");

            AppendIndex(sb, schools, view.ContendersHeading, drawId, drawTitle);

            sb.Append("<main>\n<header class=\"mast\" id=\"top\">\n<div class=\"kicker\">大会展望</div>\n")
              .Append("<h1>").Append(Esc(view.Title)).Append("</h1>\n")
              .Append("<div class=\"meta\">").Append(Esc(view.Meta)).Append("</div>\n</header>\n");
            sb.Append("<section id=\"lead\"><p class=\"lead\">").Append(Esc(view.Lead)).Append("</p></section>\n");

            AppendContenders(sb, view.Contenders, view.ContendersHeading);
            AppendNotables(sb, view.Notables);
            appendDraw(sb);
            AppendSchools(sb, schools);
            sb.Append("</main>\n</div>\n</body>\n</html>\n");
            return sb.ToString();
        }

        // ===== 左の索引（セクション＋出場校。印刷では隠す） =====

        private static void AppendIndex(StringBuilder sb, IReadOnlyList<School> schools, string contendersHeading,
            string drawId, string drawTitle)
        {
            // 格付け表の索引名は見出しから「の構図」を落とした短い形（勝ち抜き戦＝「優勝争い」・リーグ戦＝「有力校」）
            var contendersShort = contendersHeading.EndsWith("の構図")
                ? contendersHeading.Substring(0, contendersHeading.Length - 3) : contendersHeading;
            sb.Append("<nav class=\"index\">\n<div class=\"idx-h\">索引</div>\n<ul class=\"idx-sec\">")
              .Append("<li><a href=\"#lead\">展望</a></li><li><a href=\"#contenders\">").Append(Esc(contendersShort)).Append("</a></li>")
              .Append("<li><a href=\"#notables\">注目選手</a></li><li><a href=\"#").Append(drawId).Append("\">")
              .Append(Esc(drawTitle)).Append("</a></li>")
              .Append("<li><a href=\"#schools\">出場校</a></li></ul>\n<ol class=\"idx-schools\">\n");
            for (var i = 0; i < schools.Count; i++)
            {
                var s = schools[i];
                sb.Append("<li").Append(s.IsManager ? " class=\"own\"" : "").Append("><a href=\"#s-").Append(i).Append("\">");
                if (s.Region.Length > 0) sb.Append("<span class=\"rg\">").Append(Esc(s.Region)).Append("</span>");
                sb.Append("<span class=\"nm\">").Append(Esc(s.Block.SchoolName)).Append("</span>")
                  .Append(s.Block.IsCentury ? CenturyMark : "")
                  .Append(Rank(s.Block.TierLetter)).Append("</a></li>\n");
            }
            sb.Append("</ol>\n</nav>\n");
        }

        // ===== 本文 =====

        private static void AppendContenders(StringBuilder sb, List<TournamentPreviewState.ContenderRow> rows, string heading)
        {
            // シード欄の見出しはシード制の大会だけ「シード」。リーグ戦の欄は「戦力評価N位」なので「評価」。
            // 全校が抽選の大会（甲子園など）は欄ごと出さない（issue #2549）。
            var hasSeedCol = rows.Exists(r => !string.IsNullOrEmpty(r.SeedLabel));
            var seedHead = rows.Exists(r => r.SeedLabel != null && r.SeedLabel.Contains("シード")) || !hasSeedCol ? "シード" : "評価";
            sb.Append(MarkSymbols);
            sb.Append("<section id=\"contenders\">\n<h2>").Append(Esc(heading)).Append("</h2>\n<table class=\"grid\">\n<thead><tr>")
              .Append("<th>印</th><th class=\"l\">校名</th><th>総合</th>").Append(hasSeedCol ? "<th class=\"l\">" + seedHead + "</th>" : "")
              .Append("<th>戦力</th><th class=\"l\">寸評</th></tr></thead>\n<tbody>\n");
            foreach (var c in rows)
            {
                sb.Append("<tr><td class=\"mk mk-").Append(Esc(c.MarkClass)).Append("\"><svg class=\"mi\" role=\"img\" aria-label=\"").Append(Esc(c.MarkSym))
                  .Append("\"><use href=\"#mk-").Append(Esc(c.MarkClass)).Append("\"/></svg>")
                  .Append("<small>").Append(Esc(c.MarkLabel)).Append("</small></td>")
                  .Append("<td class=\"l sn\">").Append(Esc(TournamentPreviewState.SchoolWithPrefecture(c.Name, c.PrefectureName))).Append("</td>")
                  .Append("<td>").Append(Rank(c.TierLetter)).Append("</td>")
                  .Append(hasSeedCol ? "<td class=\"l sub\">" + Esc(c.SeedLabel) + "</td>" : "")
                  .Append("<td class=\"rc\">").Append(Radar(c.Radar, c.TierLetter)).Append("</td>")
                  .Append("<td class=\"l blurb\">").Append(Esc(c.Blurb)).Append("</td></tr>\n");
            }
            sb.Append("</tbody>\n</table>\n</section>\n");
        }

        private static void AppendNotables(StringBuilder sb, List<TournamentPreviewState.NotableRow> rows)
        {
            sb.Append("<section id=\"notables\">\n<h2>注目選手</h2>\n<table class=\"grid\">\n<thead><tr>")
              .Append("<th class=\"n\">背番号</th><th class=\"l\">氏名</th><th class=\"l\">所属</th>")
              .Append("<th class=\"l\">成績</th><th class=\"l\">寸評</th></tr></thead>\n<tbody>\n");
            foreach (var n in rows)
            {
                sb.Append("<tr><td class=\"n num\">").Append(Esc(n.Number)).Append("</td>")
                  .Append("<td class=\"l person\">").Append(Esc(n.Name)).Append("</td>")
                  .Append("<td class=\"l sub\">").Append(Esc(n.Sub)).Append("</td>")
                  .Append("<td class=\"l stat\">").Append(Esc(n.StatLine)).Append("</td>")
                  .Append("<td class=\"l blurb\">").Append(Esc(n.Blurb)).Append("</td></tr>\n");
            }
            sb.Append("</tbody>\n</table>\n</section>\n");
        }

        private static void AppendSchools(StringBuilder sb, IReadOnlyList<School> schools)
        {
            sb.Append("<section id=\"schools\">\n<h2>出場校の登録メンバー（").Append(schools.Count).Append("校）</h2>\n");
            for (var i = 0; i < schools.Count; i++)
            {
                var s = schools[i];
                var r = s.Block;
                // 自校は面で強調（画面の名簿と同じ扱い）。
                sb.Append("<article class=\"school").Append(s.IsManager ? " own" : "").Append("\" id=\"s-").Append(i).Append("\">\n")
                  .Append("<div class=\"sh\">");
                if (s.Region.Length > 0) sb.Append("<span class=\"rg\">").Append(Esc(s.Region)).Append("</span>");
                sb.Append("<h3>").Append(Esc(r.SchoolName)).Append("</h3>")
                  .Append(r.IsCentury ? CenturyMark : "").Append(Rank(r.TierLetter))
                  .Append("<span class=\"tag\">").Append(Esc(r.TagLine)).Append("</span></div>\n")
                  .Append("<div class=\"sb\"><p class=\"blurb\">").Append(Esc(r.Sub)).Append("</p>")
                  .Append(Radar(r.Radar, r.TierLetter)).Append("</div>\n")
                  .Append("<table class=\"grid roster\">\n<thead><tr><th class=\"n\">背番号</th><th class=\"l\">選手</th>")
                  .Append("<th class=\"l\">学年</th><th class=\"l\">投打</th><th class=\"n\">打率</th><th class=\"n\">本</th>")
                  .Append("<th class=\"n\">点</th><th class=\"n\">防</th><th class=\"n\">回</th><th class=\"n\">奪</th></tr></thead>\n<tbody>\n");
                foreach (var m in r.Members)
                {
                    sb.Append("<tr><td class=\"n num\">").Append(Esc(m.Number)).Append("</td>")
                      .Append("<td class=\"l person\">").Append(Esc(m.Name)).Append("</td>")
                      .Append("<td class=\"l\">").Append(Esc(m.Grade + "年")).Append("</td>")
                      .Append("<td class=\"l sub\">").Append(Esc(m.Hand)).Append("</td>")
                      .Append("<td class=\"n num\">").Append(Esc(m.Avg)).Append("</td>")
                      .Append("<td class=\"n num\">").Append(Esc(m.HomeRuns)).Append("</td>")
                      .Append("<td class=\"n num\">").Append(Esc(m.Rbi)).Append("</td>")
                      .Append("<td class=\"n num\">").Append(Esc(m.Era)).Append("</td>")
                      .Append("<td class=\"n num\">").Append(Esc(m.Innings)).Append("</td>")
                      .Append("<td class=\"n num\">").Append(Esc(m.StrikeOuts)).Append("</td></tr>\n");
                }
                sb.Append("</tbody>\n</table>\n<a class=\"totop\" href=\"#top\">▲ 先頭へ</a>\n</article>\n");
            }
            sb.Append("</section>\n");
        }

        // ===== ブロック戦績（星取表・issue #783） =====

        /// <summary>
        /// 1ブロックの星取表。行＝学校・列＝相手校（同じ並び）・対角は斜線。消化済みは ○/● とスコア
        /// （その行の学校から見た得点-失点）、コールドは「コ」、未消化は空欄。右端に勝・敗・得失・順位、
        /// 進出圏は「進出」の文字（色だけにしない）。自校の行・自校ブロックだけ強調する。
        /// </summary>
        private static void AppendCrossTable(StringBuilder sb, LeagueCrossTableView t, Dictionary<int, int> anchorOf)
        {
            sb.Append("<div class=\"blk").Append(t.IsManagerBlock ? " own" : "").Append("\">\n<h3>第").Append(t.Block + 1)
              .Append("ブロック").Append(t.IsManagerBlock ? "<span class=\"blk-own\">自校</span>" : "").Append("</h3>\n")
              .Append("<div class=\"xt-wrap\"><table class=\"grid xt\">\n<thead><tr><th class=\"l\">学校</th>");
            foreach (var r in t.Rows) sb.Append("<th class=\"xo\">").Append(Esc(r.SchoolName)).Append("</th>");
            sb.Append("<th class=\"n\">勝</th><th class=\"n\">敗</th><th class=\"n\">得失</th><th class=\"n\">順位</th><th></th></tr></thead>\n<tbody>\n");
            foreach (var r in t.Rows)
            {
                sb.Append("<tr").Append(r.IsManager ? " class=\"own\"" : "").Append("><td class=\"l sn\">");
                if (anchorOf.TryGetValue(r.SchoolId, out var idx)) sb.Append("<a href=\"#s-").Append(idx).Append("\">").Append(Esc(r.SchoolName)).Append("</a>");
                else sb.Append(Esc(r.SchoolName));
                sb.Append("</td>");
                foreach (var c in r.Cells)
                {
                    switch (c.Kind)
                    {
                        case CrossCellKind.Self: sb.Append("<td class=\"xs\">／</td>"); break;
                        case CrossCellKind.Unplayed: sb.Append("<td class=\"xc\"></td>"); break;
                        default:
                            var win = c.Kind == CrossCellKind.Win;
                            sb.Append("<td class=\"xc ").Append(win ? "w" : "lo").Append("\"><span class=\"mk2\">").Append(win ? "○" : "●")
                              .Append("</span><span class=\"num\">").Append(c.RunsFor).Append('-').Append(c.RunsAgainst).Append("</span>");
                            if (c.Mercy) sb.Append("<span class=\"mercy\">コ</span>");
                            sb.Append("</td>");
                            break;
                    }
                }
                var margin = r.RunMargin > 0 ? "+" + r.RunMargin : r.RunMargin.ToString(CultureInfo.InvariantCulture);
                sb.Append("<td class=\"n num\">").Append(r.Wins).Append("</td><td class=\"n num\">").Append(r.Losses)
                  .Append("</td><td class=\"n num\">").Append(margin).Append("</td><td class=\"n num\">").Append(r.Rank)
                  .Append("</td><td class=\"q\">").Append(t.Started && r.InQualifyingPlace ? "進出" : "").Append("</td></tr>\n");
            }
            sb.Append("</tbody>\n</table></div>\n</div>\n");
        }

        // ===== トーナメント表（画面と同じ座標を SVG に描く） =====

        private static void AppendBracketSvg(StringBuilder sb, NewspaperBracket b, IReadOnlyList<School> schools)
        {
            if (b.Leaves.Count == 0)
            {
                sb.Append("<p class=\"sub\">トーナメント表はまだ組まれていません。</p>");
                return;
            }
            var anchorOf = AnchorsOf(schools);

            sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"").Append(F(b.Width)).Append("\" height=\"")
              .Append(F(b.Height)).Append("\" viewBox=\"0 0 ").Append(F(b.Width)).Append(' ').Append(F(b.Height)).Append("\">\n");

            foreach (var h in b.Heads)
                sb.Append("<text class=\"hd\" x=\"").Append(F(h.X)).Append("\" y=\"").Append(F(Metrics.HeaderHeight / 2))
                  .Append("\">").Append(Esc(h.Name)).Append("</text>\n");

            // 細線→太線→自校の順に重ねる（画面と同じ）。
            for (var pass = 0; pass < 3; pass++)
                foreach (var p in b.Paths)
                {
                    var won = p.State == BracketLineState.Won;
                    if ((p.IsManager ? 2 : won ? 1 : 0) != pass) continue;
                    sb.Append("<path class=\"ln").Append(won ? " won" : "").Append(p.IsManager ? " fav" : "").Append("\" d=\"M");
                    for (var i = 0; i < p.Points.Count; i++)
                    {
                        if (i > 0) sb.Append(" L");
                        sb.Append(F(p.Points[i].X)).Append(' ').Append(F(p.Points[i].Y));
                    }
                    sb.Append("\"/>\n");
                }

            foreach (var l in b.Leaves)
            {
                var right = l.Side == BracketSide.Right;
                var cls = "leaf" + (l.IsManager ? " fav" : l.IsEliminated ? " out" : "");
                var text = "<text class=\"" + cls + "\" x=\"" + F(l.LineStart.X + (right ? 6 : -6)) + "\" y=\"" + F(l.LineStart.Y)
                           + "\" text-anchor=\"" + (right ? "start" : "end") + "\">" + Esc(l.Name) + "</text>";
                if (l.SchoolId is int id && anchorOf.TryGetValue(id, out var idx)) sb.Append("<a href=\"#s-").Append(idx).Append("\">").Append(text).Append("</a>\n");
                else sb.Append(text).Append('\n');
            }

            foreach (var s in b.Scores)
            {
                var toLeft = s.Side == BracketSide.Right;
                var cls = "sc" + (s.IsManager ? " fav" : !s.IsWinner ? " out" : "");
                sb.Append("<text class=\"").Append(cls).Append("\" x=\"").Append(F(s.Anchor.X)).Append("\" y=\"").Append(F(s.Anchor.Y))
                  .Append("\" text-anchor=\"").Append(toLeft ? "end" : "start").Append("\">").Append(Esc(s.Text));
                if (s.Mercy) sb.Append("<tspan class=\"mercy\">コ</tspan>");
                sb.Append("</text>\n");
            }

            // 優勝欄。優勝校が決まるまで名前は出さない。
            sb.Append("<text class=\"champ\" x=\"").Append(F(b.ChampionAnchor.X)).Append("\" y=\"").Append(F(b.ChampionAnchor.Y - 8))
              .Append("\"><tspan class=\"cap\">優勝</tspan>");
            if (b.ChampionName != null)
                sb.Append("<tspan class=\"nm").Append(b.ManagerIsChampion ? " fav" : "").Append("\" dx=\"6\">").Append(Esc(b.ChampionName)).Append("</tspan>");
            sb.Append("</text>\n</svg>");
        }

        /// <summary>学校ID→登録メンバー表の番号（<c>#s-N</c>）。同名の学校が並びうるので校名では引かない（issue #2489）。</summary>
        private static Dictionary<int, int> AnchorsOf(IReadOnlyList<School> schools)
        {
            var anchors = new Dictionary<int, int>();
            for (var i = 0; i < schools.Count; i++) anchors[schools[i].Block.SchoolId] = i;
            return anchors;
        }

        // ===== 小物 =====

        /// <summary>21世紀枠の印（issue #1937）。画面の <c>UiComponents.CenturyMark</c> と同じ形＝墨の1px枠で囲んだ文字。</summary>
        public const string CenturyMark = "<span class=\"cm\">21世紀枠</span>";

        /// <summary>ランクはレター＋色の併記（色だけに頼らない＝UI原則③）。</summary>
        private static string Rank(string letter)
            => "<span class=\"rk\"><i style=\"background:" + RankPalette.Hex(letter) + "\"></i>" + Esc(letter) + "</span>";

        /// <summary>
        /// 戦力の6角形（画面の <see cref="KokoSim.Unity.Components.RadarChart"/> と同じ形: 真上から時計回り・目盛り5段・ランクの色）。
        /// 数字は出さず、軸の名前だけ。軸が無ければ空。
        /// </summary>
        private static string Radar(List<KokoSim.Unity.Players.RadarAxis> axes, string grade)
        {
            if (axes == null || axes.Count < 3) return "";
            const double Cx = 110, Cy = 84, R = 62;
            var n = axes.Count;
            string Point(int i, double radius)
            {
                var a = -Math.PI / 2 + Math.PI * 2 * i / n;
                return F(Cx + Math.Cos(a) * radius) + "," + F(Cy + Math.Sin(a) * radius);
            }
            string Polygon(Func<int, double> radius)
            {
                var pts = new string[n];
                for (var i = 0; i < n; i++) pts[i] = Point(i, radius(i));
                return string.Join(" ", pts);
            }
            var color = RankPalette.Hex(grade);
            var sb = new StringBuilder("<svg class=\"radar\" viewBox=\"0 0 220 168\" role=\"img\">");
            for (var ring = 1; ring <= 5; ring++)
                sb.Append("<polygon class=\"").Append(ring == 5 ? "ro" : "ri").Append("\" points=\"").Append(Polygon(_ => R * ring / 5)).Append("\"/>");
            sb.Append("<polygon class=\"rv\" style=\"fill:").Append(color).Append(";stroke:").Append(color).Append("\" points=\"")
              .Append(Polygon(i => R * Math.Max(0.04, axes[i].Value01))).Append("\"/>");
            for (var i = 0; i < n; i++)
            {
                var a = -Math.PI / 2 + Math.PI * 2 * i / n;
                var dx = Math.Cos(a);
                var anchor = dx > 0.1 ? "start" : dx < -0.1 ? "end" : "middle";
                sb.Append("<text x=\"").Append(F(Cx + dx * (R + 8))).Append("\" y=\"").Append(F(Cy + Math.Sin(a) * (R + (anchor == "middle" ? 13 : 8))))
                  .Append("\" text-anchor=\"").Append(anchor).Append("\">").Append(Esc(axes[i].Label)).Append("</text>");
            }
            return sb.Append("</svg>").ToString();
        }

        private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>HTML エスケープ（校名・選手名・寸評は生成物だが、記号を含みうるので必ず通す）。</summary>
        public static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 8);
            foreach (var ch in s)
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    case '\'': sb.Append("&#39;"); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// ローカルファイルの file:// URL。パスの各要素を個別に URI エスケープする（空白・日本語）。
        /// macOS の persistentDataPath は「Application Support」を含む＝空白必須で通る道。
        /// Windows のドライブ（C:）はエスケープせず、区切りは / に揃える。
        /// </summary>
        public static string FileUrl(string path)
        {
            var parts = path.Replace('\\', '/').Split('/');
            var sb = new StringBuilder("file://");
            for (var i = 0; i < parts.Length; i++)
            {
                if (i == 0 && parts[0].Length == 0) continue;   // POSIX の先頭 / は区切りとして下で足す
                sb.Append('/');
                var seg = parts[i];
                var isDrive = i == 0 && seg.Length == 2 && seg[1] == ':';
                sb.Append(isDrive ? seg : Uri.EscapeDataString(seg));
            }
            return sb.ToString();
        }

        // 優勝争いの印（画面の UiComponents.ContenderMark と同じ絵・元は Assets/UI/Images/marks/src~）。1ファイルで完結させるので記号として埋め込む
        private const string MarkSymbols = "<svg width='0' height='0' style='position:absolute' aria-hidden='true'><defs>" +
            "<linearGradient id='mk-g-fav' x1='0' y1='0' x2='0' y2='1'><stop offset='.04' stop-color='#fff6cf'/><stop offset='.45' stop-color='#ffc928'/><stop offset='1' stop-color='#e08a00'/></linearGradient>" +
            "<symbol id='mk-fav' viewBox='0 0 128 128'><g><circle cx='64' cy='61' r='54' fill='url(#mk-g-fav)' stroke='#8a4f00' stroke-width='5'/><path d='M20 50 A46 46 0 0 1 108 50 Q64 66 20 50Z' fill='#fff' opacity='.28'/></g><g fill='#fff' stroke='#8a4f00' stroke-width='4' stroke-linejoin='round' stroke-linecap='round'><g transform='translate(9 9) scale(.86)'><path d='M30 84 L24 42 L45 57 L64 28 L83 57 L104 42 L98 84 Z'/><path d='M31 90 H97 V98 Q97 100 95 100 H33 Q31 100 31 98Z'/><circle cx='64' cy='27' r='6'/><circle cx='23' cy='41' r='5'/><circle cx='105' cy='41' r='5'/></g></g></symbol>" +
            "<linearGradient id='mk-g-cont' x1='0' y1='0' x2='0' y2='1'><stop offset='.04' stop-color='#e6f4ff'/><stop offset='.45' stop-color='#58aef0'/><stop offset='1' stop-color='#1c6fc4'/></linearGradient>" +
            "<symbol id='mk-cont' viewBox='0 0 128 128'><g><circle cx='64' cy='61' r='54' fill='url(#mk-g-cont)' stroke='#0d3f7d' stroke-width='5'/><path d='M20 50 A46 46 0 0 1 108 50 Q64 66 20 50Z' fill='#fff' opacity='.28'/></g><g fill='#fff' stroke='#0d3f7d' stroke-width='4' stroke-linejoin='round' stroke-linecap='round'><g transform='rotate(-42 64 62)'><path d='M60 102 Q64 106 68 102 L67.4 74 Q73 52 73 34 Q73 17 64 17 Q55 17 55 34 Q55 52 60.6 74 Z'/></g><g transform='rotate(42 64 62)'><path d='M60 102 Q64 106 68 102 L67.4 74 Q73 52 73 34 Q73 17 64 17 Q55 17 55 34 Q55 52 60.6 74 Z'/></g></g></symbol>" +
            "<linearGradient id='mk-g-dark' x1='0' y1='0' x2='0' y2='1'><stop offset='.04' stop-color='#e9e2f5'/><stop offset='.45' stop-color='#8a63c9'/><stop offset='1' stop-color='#4a2a86'/></linearGradient>" +
            "<symbol id='mk-dark' viewBox='0 0 128 128'><g><circle cx='64' cy='61' r='54' fill='url(#mk-g-dark)' stroke='#26124e' stroke-width='5'/><path d='M20 50 A46 46 0 0 1 108 50 Q64 66 20 50Z' fill='#fff' opacity='.28'/></g><g fill='#fff' stroke='#26124e' stroke-width='4' stroke-linejoin='round' stroke-linecap='round'><path d='M42 103 H92 C97 78 95 50 79 34 C74 29 68 26 62 25 L57 13 L50 27 C44 31 41 37 39 44 L22 66 C19 71 20 77 25 79 L31 81 C36 82 39 79 42 74 L56 68 C58 77 52 83 47 88 C43 92 42 97 42 103 Z'/><circle cx='54' cy='46' r='3.6' fill='#26124e' stroke='none'/><path d='M71 38 C82 50 85 68 83 90' fill='none'/></g></symbol>" +
            "</defs></svg>\n";

        private const string Css = @"
:root{--base:#F7F5EF;--card:#FFFFFF;--inset:#EFEBDD;--ink:#131512;--tx2:#5B5A50;--tx3:#8A887B;--div:#E4E0D2;--sky:#3E8ED0}
*{box-sizing:border-box}
html{scroll-behavior:smooth}
body{margin:0;background:var(--base);color:var(--ink);font-family:sans-serif;font-size:14px;line-height:1.5}
a{color:inherit}
.layout{display:flex;align-items:flex-start}
nav.index{position:sticky;top:0;flex:none;width:230px;height:100vh;overflow-y:auto;background:var(--card);border-right:2px solid var(--ink);padding:12px 0}
.idx-h{font-family:serif;font-weight:700;font-size:16px;padding:0 14px 6px;border-bottom:2px solid var(--ink)}
.idx-sec,.idx-schools{list-style:none;margin:0;padding:0}
.idx-sec{padding:6px 0;border-bottom:1px solid var(--div)}
.idx-sec a,.idx-schools a{display:flex;align-items:center;gap:6px;padding:3px 14px;text-decoration:none;min-height:26px}
.idx-sec a:hover,.idx-schools a:hover{background:var(--inset)}
.idx-schools .rg{width:64px;flex:none;color:var(--tx2);font-size:12px}
.idx-schools .nm{flex:1;min-width:0;font-family:serif;font-weight:700;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.idx-schools .own a,.school.own{background:var(--inset)}
.idx-schools .own .nm,.school.own h3{color:var(--sky)}
main{flex:1;min-width:0;padding:20px 28px 60px}
.mast{border-bottom:3px solid var(--ink);padding-bottom:10px;margin-bottom:12px}
.kicker{display:inline-block;background:var(--ink);color:var(--card);font-family:serif;font-weight:700;padding:2px 10px;font-size:13px}
h1{font-family:serif;font-weight:900;font-size:30px;margin:6px 0 2px}
.meta{color:var(--tx2)}
h2{font-family:serif;font-weight:700;font-size:20px;margin:28px 0 8px;padding-bottom:4px;border-bottom:2px solid var(--ink)}
.lead{font-size:15px;margin:8px 0}
table.grid{border-collapse:collapse;width:100%;background:var(--card)}
.grid th{font-weight:400;font-size:12px;color:var(--tx2);text-align:center;padding:4px 8px;border-bottom:2px solid var(--ink);white-space:nowrap}
.grid td{padding:0 8px;height:30px;border-bottom:1px solid var(--div);text-align:center;vertical-align:middle}
.grid .l{text-align:left}
.grid .n{text-align:right}
.num{font-variant-numeric:tabular-nums;font-family:sans-serif;font-stretch:condensed}
.sn,.person{font-family:serif;font-weight:700;white-space:nowrap}
.sub{color:var(--tx2);white-space:nowrap}
.blurb{color:var(--tx2);font-size:13px}
.stat{white-space:nowrap}
.mk{font-size:18px;white-space:nowrap}
.mk .mi{width:34px;height:34px;vertical-align:middle}
.mk small{font-size:14px;font-weight:700;margin-left:6px}
.cm{flex:none;display:inline-block;font-family:sans-serif;font-weight:400;font-size:12px;line-height:1.4;color:var(--ink);border:1px solid var(--ink);padding:0 6px;white-space:nowrap}
.rk{display:inline-flex;align-items:center;gap:3px;font-weight:700;font-size:12px}
.rk i{display:inline-block;width:10px;height:10px}
.bracket{overflow-x:auto;background:var(--card);padding:8px}
.bracket svg{display:block}
.bracket text{dominant-baseline:central}
.bracket .hd{font-size:12px;fill:var(--tx2);text-anchor:middle}
.bracket .ln{fill:none;stroke:var(--tx3);stroke-width:1.2}
.bracket .ln.won{stroke:var(--ink);stroke-width:3}
.bracket .ln.fav{stroke:var(--sky)}
.bracket .leaf{font-family:serif;font-weight:700;font-size:13px;fill:var(--ink)}
.bracket a:hover .leaf{fill:var(--sky)}
.bracket .leaf.out,.bracket .sc.out{fill:var(--tx3)}
.bracket .leaf.fav,.bracket .sc.fav,.bracket .nm.fav{fill:var(--sky)}
.bracket .sc{font-size:13px;font-variant-numeric:tabular-nums;fill:var(--ink)}
.bracket .mercy{font-size:10px;fill:var(--tx2)}
.bracket .champ{text-anchor:middle;font-size:14px}
.bracket .champ .cap{font-size:11px;fill:var(--tx2)}
.bracket .champ .nm{font-family:serif;font-weight:700;fill:var(--ink)}
.school{display:block;margin:0 0 18px;padding:10px 12px;background:var(--card)}
.sh{display:flex;align-items:center;flex-wrap:wrap;gap:10px}
.sh .rg{color:var(--tx2);font-size:12px}
.sh h3{font-family:serif;font-weight:700;font-size:18px;margin:0}
.sh .tag{color:var(--tx2);font-size:12px}
.sb{display:flex;gap:16px;align-items:flex-start}
.sb .blurb{flex:1;min-width:0}
.radar{flex:none;width:220px;height:168px;display:block}
.radar .ri{fill:none;stroke:#D9D4C8}
.radar .ro{fill:none;stroke:var(--tx3);stroke-width:1.4}
.radar .rv{fill-opacity:.32;stroke-width:2.2}
.radar text{font-size:12px;fill:var(--tx2);dominant-baseline:central}
.grid td.rc{padding:4px 8px}
.school .blurb{margin:4px 0 6px}
.totop{display:inline-block;margin-top:4px;font-size:12px;color:var(--tx2)}
.blk{margin:0 0 18px;padding:10px 12px;background:var(--card)}
.blk h3{font-family:serif;font-weight:700;font-size:17px;margin:0 0 6px;display:flex;align-items:center;gap:8px}
.blk.own h3{color:var(--sky)}
.blk-own{font-family:sans-serif;font-weight:400;font-size:12px;color:var(--card);background:var(--sky);padding:0 6px}
.xt-wrap{overflow-x:auto}
.xt{width:auto;min-width:100%}
.xt th.xo{font-family:serif;font-weight:700;color:var(--ink);font-size:13px}
.xt td.xc{min-width:72px;white-space:nowrap}
.xt td.xs{background:var(--inset);color:var(--tx3);min-width:72px}
.xt .mk2{font-size:15px;margin-right:3px}
.xt td.lo .mk2,.xt td.lo .num{color:var(--tx2)}
.xt .mercy{font-size:10px;color:var(--tx2);margin-left:2px}
.xt tr.own td{background:var(--inset)}
.xt tr.own .sn,.xt tr.own .sn a{color:var(--sky)}
.xt .sn a{text-decoration:none}
.xt td.q{font-size:12px;font-weight:700;white-space:nowrap;text-align:left}
@media (max-width:760px){.layout{display:block}nav.index{position:static;width:auto;height:auto;border-right:0;border-bottom:2px solid var(--ink)}main{padding:12px 16px}}
@media print{nav.index{display:none}.totop{display:none}body{background:#fff}.school{break-inside:avoid}}
";
    }
}
