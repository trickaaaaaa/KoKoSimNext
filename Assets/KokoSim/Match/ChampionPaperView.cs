using System;
using System.Collections.Generic;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Unity.Components;
using KokoSim.Unity.Match.Telops;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 優勝の号外（2026-12-30 オーナー決定）。喜びの場面のあと、結果画面の前に全画面で1枚見せる。紙が回りながら飛んできて、「つぎへ」で進む。
    /// 文字は <see cref="ChampionExtra"/>（試合の記録から組む）、写真は <see cref="DuelStageRig.ShootPitcherPhoto"/>／
    /// <see cref="DuelStageRig.ShootBatterPhoto"/> が撮る。ここは紙面へ割り付けるだけ。
    /// </summary>
    public sealed partial class ChampionPaperView
    {
        /// <summary>紙名（仮）。</summary>
        public const string PaperName = "白球スポーツ";
        /// <summary>主役の写真の大きさ[px]（紙面の枠 946×646 の2倍弱）。</summary>
        public const int PhotoWidth = 1720, PhotoHeight = 1174;
        public const int RingWidth = 588, RingHeight = 354;

        /// <summary>紙が飛んでくる長さ[s]・回る角度[度]・置いたときの傾き[度]。</summary>
        public const float SpinSeconds = 0.95f;
        private const float SpinDegrees = 740f, RestDegrees = -0.6f;

        private static readonly Color Ink = new Color32(17, 17, 17, 255), Red = new Color32(208, 16, 27, 255), Blue = new Color32(11, 78, 162, 255),
            Yellow = new Color32(255, 225, 0, 255);

        /// <summary>大見出しの色合わせ: 横の見出し・名前・活躍の、それぞれ文字と縁。帯の色は USS（cp--again／cp--streak）。</summary>
        private static (Color Side, Color SideEdge, Color Name, Color NameEdge, Color FeatEdge) Colors(ChampionTone tone) => tone switch
        {
            ChampionTone.Again => (Yellow, Ink, Red, Blue, Blue),       // 2度目から: 青い帯に赤い名前
            ChampionTone.Streak => (Red, Color.white, Red, Ink, Red),   // 連覇: 金の帯に赤い見出し
            _ => (Yellow, Ink, Blue, Red, Red),                         // 初めて: 赤い帯に青い名前
        };

        private readonly VisualElement _host;
        private VisualElement _paper;
        private readonly Action _onNext;
        private IReadOnlyList<RenderTexture> _shots;
        private RenderTexture _ring;
        private float _t = -1f;

        /// <param name="host">幕の器（<c>cp-host</c>）。</param>
        /// <param name="onNext">「つぎへ」。</param>
        public ChampionPaperView(VisualElement host, Action onNext)
        {
            _host = host;
            _onNext = onNext;
            foreach (ChampionLayout layout in Enum.GetValues(typeof(ChampionLayout))) host.Q(PageName(layout)).AddToClassList("cpp");
            host.Q<Button>("cp-next").clicked += () => { if (IsOpen) _onNext?.Invoke(); };
        }

        public bool IsOpen => _t >= 0f;

        /// <summary>
        /// 紙面を組んで見せる。<paramref name="shots"/>＝その紙面に使う写真・<paramref name="ring"/>＝喜びの輪の写し（紙の後ろにも敷く）。
        /// 写真は無くてもよい（3D を使えない端末では、写真の枠を空ける）。渡した写真は、閉じるときにここで捨てる。
        /// </summary>
        public void Open(ChampionExtraPage page, bool national, IReadOnlyList<RenderTexture> shots, RenderTexture ring)
        {
            ReleasePhotos();
            _shots = shots;
            _ring = ring;
            Picture(_host.Q("cp-bg"), ring);
            foreach (ChampionLayout layout in Enum.GetValues(typeof(ChampionLayout)))
                _host.Q(PageName(layout)).EnableInClassList("cpp--on", layout == page.Layout);
            _paper = _host.Q(PageName(page.Layout));
            if (page.Layout == ChampionLayout.Hero) FillHero(page, national);
            else FillPage(_paper, page, shots);

            _t = 0f;
            _host.style.display = DisplayStyle.Flex;
            _host.BringToFront();
            Pose(0f);
        }

        /// <summary>主役の一面。</summary>
        private void FillHero(ChampionExtraPage page, bool national)
        {
            Picture(_host.Q("cp-photo"), Shot(_shots, 0));
            Picture(_host.Q("cp-ring"), _ring);
            var ring = _ring;
            _host.Q("cp-ring").style.display = ring != null ? DisplayStyle.Flex : DisplayStyle.None;

            var root = _host.Q("cp-root");
            root.EnableInClassList("cp--again", page.Tone == ChampionTone.Again);
            root.EnableInClassList("cp--streak", page.Tone == ChampionTone.Streak);
            var c = Colors(page.Tone);

            Text("cp-lead", page.TopLead);
            Text("cp-accent", page.TopAccent);
            Text("cp-date", page.Date.Year + "年\n" + page.Date.Month + "月" + page.Date.Day + "日");
            float side = Mathf.Min(92f, 660f / NewspaperHeadline.LengthOf(page.SideHeadline));
            Headline("cp-side-h").SetVertical(page.SideHeadline, side, c.Side, new NewspaperHeadline.Edge(c.SideEdge, 7f));
            float name = Mathf.Min(224f, 450f / Mathf.Max(1f, NewspaperHeadline.LengthOf(page.Hero.Surname)));
            Headline("cp-name-h").SetVertical(page.Hero.Surname, name, c.Name,
                new NewspaperHeadline.Edge(c.NameEdge, name * 0.09f), new NewspaperHeadline.Edge(Color.white, name * 0.045f));
            float feat = Mathf.Min(112f, 500f / Mathf.Max(1f, NewspaperHeadline.LengthOf(page.Hero.Feat)));
            Headline("cp-feat-h").SetVertical(page.Hero.Feat, feat, Color.white,
                new NewspaperHeadline.Edge(Ink, feat * 0.15f), new NewspaperHeadline.Edge(c.FeatEdge, feat * 0.08f));
            Headline("cp-paper-name").SetVertical(PaperName, 29f, Blue);
            Headline("cp-main-t").SetVertical(page.MainTitle, 25f, Color.white);
            Headline("cp-sub-t").SetVertical(page.SubTitle, 25f, Color.white);
            Article("cp-main").SetText(page.MainText);
            Article("cp-sub").SetText(page.SubText);
            foreach (var part in new[] { "cp-sub-box", "cp-sub-t" })   // 書くことが無い試合は、空の枠を出さない
                _host.Q(part).style.display = page.SubText.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;

            FillScore(_host.Q("cp-score"), page);
            var battery = page.Batteries.Split('　');
            Text("cp-battery-1", battery.Length > 0 ? battery[0] : "");
            Text("cp-battery-2", battery.Length > 1 ? battery[1] : "");
            Text("cp-long", page.LongHits);
            FillRoad(page);
            Text("cp-ad-t", page.Congratulation);
            Text("cp-ad-school", KokoSim.Unity.Shell.NationService.ManagerSchoolDisplayName + "野球部");
            foreach (var cup in new[] { "cp-cup-l", "cp-cup-r" }) _host.Q(cup).EnableInClassList("cp-cup--national", national);
        }

        /// <summary>毎フレーム呼ぶ（紙が飛んでくる動き。実時間）。</summary>
        public void Tick(float deltaTime)
        {
            if (_t < 0f || _t >= SpinSeconds) return;
            _t += deltaTime;
            Pose(_t);
        }

        public void Close()
        {
            _t = -1f;
            _host.style.display = DisplayStyle.None;
            ReleasePhotos();
        }

        /// <summary>時刻から、紙の大きさ・回転・濃さを出す。</summary>
        public static void SpinAt(float t, out float scale, out float degrees, out float opacity)
        {
            float u = (float)TelopEasing.OutExpo(Mathf.Clamp01(t / SpinSeconds));
            scale = Mathf.Lerp(0.04f, 1f, u);
            degrees = Mathf.Lerp(-SpinDegrees, RestDegrees, u);
            opacity = Mathf.Clamp01(t / 0.12f);
        }

        private void Pose(float t)
        {
            SpinAt(t, out var scale, out var degrees, out var opacity);
            _paper.style.scale = new Scale(new Vector2(scale, scale));
            _paper.style.rotate = new Rotate(degrees);
            _paper.style.opacity = opacity;
        }

        private static void FillScore(VisualElement table, ChampionExtraPage page)
        {
            table.Clear();
            foreach (var line in new[] { page.Away, page.Home })
            {
                var row = new VisualElement();
                row.AddToClassList("cp-score__row");
                Cell(row, line.School, "cp-score__c--school").EnableInClassList("is-long", line.School.Length > 5);
                for (int i = 0; i < line.Innings.Count; i++)
                    Cell(row, line.Innings[i], page.Away.Innings[i].Length > 1 || page.Home.Innings[i].Length > 1 ? "cp-score__c--wide" : null);
                Cell(row, line.Total.ToString(), "cp-score__c--total");
                table.Add(row);
            }

            static Label Cell(VisualElement row, string text, string kind)
            {
                var c = new Label(text);
                c.AddToClassList("cp-score__c");
                c.AddToClassList("f-body-bd");
                if (kind != null) c.AddToClassList(kind);
                row.Add(c);
                return c;
            }
        }

        private void FillRoad(ChampionExtraPage page)
        {
            var row = _host.Q("cp-road");
            row.Clear();
            for (int i = 0; i < page.Road.Count; i++)
            {
                var g = page.Road[i];
                var cell = new VisualElement();
                cell.AddToClassList("cp-road__g");
                cell.EnableInClassList("cp-road__g--first", i == 0);
                cell.EnableInClassList("cp-road__g--final", i == page.Road.Count - 1);
                Add(cell, g.Round, "cp-road__s", false);
                Add(cell, g.Opponent, "cp-road__s", g.Opponent.Length > 6);
                Add(cell, g.OwnScore + "-" + g.OpponentScore, "cp-road__n", false);
                row.Add(cell);
            }

            static void Add(VisualElement cell, string text, string kind, bool isLong)
            {
                var l = new Label(text);
                l.AddToClassList(kind);
                l.AddToClassList("f-body-bd");
                l.EnableInClassList("is-long", isLong);
                cell.Add(l);
            }
        }

        private void Text(string name, string text) => _host.Q<Label>(name).text = text ?? "";

        private static void Picture(VisualElement box, RenderTexture rt)
            => box.style.backgroundImage = rt != null ? Background.FromRenderTexture(rt) : new StyleBackground(StyleKeyword.None);

        private NewspaperHeadline Headline(string name) => Child<NewspaperHeadline>(_host, name, null);
        private VerticalArticle Article(string name) => Child<VerticalArticle>(_host, name, "cp-article__in");

        /// <summary>UXML に置いた枠の中の部品（初回だけ作る）。</summary>
        private static T Child<T>(VisualElement root, string name, string kind) where T : VisualElement, new()
        {
            var box = root.Q(name);
            var e = box.Q<T>();
            if (e != null) return e;
            e = new T();
            if (kind != null) e.AddToClassList(kind);
            box.Add(e);
            return e;
        }

        private void ReleasePhotos()
        {
            if (_shots != null) foreach (var shot in _shots) Release(shot);
            Release(_ring);
            _shots = null;
            _ring = null;

            static void Release(RenderTexture rt)
            {
                if (rt == null) return;
                rt.Release();
                if (Application.isPlaying) UnityEngine.Object.Destroy(rt);
                else UnityEngine.Object.DestroyImmediate(rt);
            }
        }
    }
}
