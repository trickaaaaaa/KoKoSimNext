using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// ブラウザ版の校名の入力（Web 体験版 #1323・2026-11-24 オーナー決定「候補から選ぶだけにする」）。
    /// ブラウザ版には日本語入力（IME）が無く、入力欄では英数字しか打てない。そこでブラウザ版では入力欄を隠し、
    /// 同じ場所に今の値を出す表示ラベルを置いて、値は地名の候補ボタンから選ぶ。
    ///
    /// <b>値は隠した入力欄が持ち続ける</b>＝検証・確定など入力欄を読む既存の処理はそのまま動く。
    /// 入力欄を <c>SetValueWithoutNotify</c> で書き換えた呼び元は <see cref="Sync"/> で表示を合わせる。
    /// ブラウザ版でなければ何もしない（<see cref="Active"/>=false）。
    /// </summary>
    public sealed class BrowserNamePicker
    {
        /// <summary>候補の数（新規作成画面の候補と同じ）。</summary>
        public const int CandidateCount = 6;

        private const string Empty = "―";

        private readonly TextField _field;
        private readonly Label _shown;
        private readonly VisualElement _candidates;
        private readonly string _buttonClass;

        /// <summary>ブラウザ版として入力欄を置き換えたか。</summary>
        public bool Active => _shown != null;

        /// <param name="field">置き換える入力欄（隠す）。</param>
        /// <param name="candidateHost">候補ボタンを並べる器。</param>
        /// <param name="buttonClass">候補ボタンに付ける部品のクラス（画面の既存の候補・道具ボタンと揃える）。</param>
        /// <param name="shownClasses">表示ラベルに付けるクラス（同じ画面で値を出している欄と揃える）。</param>
        public BrowserNamePicker(TextField field, VisualElement candidateHost, string buttonClass, params string[] shownClasses)
        {
            _field = field;
            _candidates = candidateHost;
            _buttonClass = buttonClass;
            if (!BuildPlatform.IsBrowser || field == null || candidateHost == null) return;

            _shown = new Label { name = field.name + "-shown" };
            foreach (var c in shownClasses) _shown.AddToClassList(c);
            var parent = field.parent;
            parent.Insert(parent.IndexOf(field) + 1, _shown);
            field.style.display = DisplayStyle.None;
            field.RegisterValueChangedCallback(_ => Sync());
            Sync();
        }

        /// <summary>候補ボタンを作り直す（その県の地名から。校名語彙 data/school-names.yaml と同じ表）。</summary>
        public void SetCandidates(int prefectureId)
        {
            if (!Active) return;
            _prefectureId = prefectureId;
            _place = null;
            _suffix = "";
            _page = 0;
            Rebuild();
        }

        // ---- 試作（issue #2374・撮影で見比べる用。マージしない） ----------------------------
        /// <summary>A＝その場に全部／B＝その場に12個ずつ＋次へ／C＝ボタンで小窓を開いて全部。</summary>
        public static string ProtoLayout = "A";
        public static readonly string[] ProtoSuffixes = { "", "東", "西", "南", "北", "中央", "第一", "商業", "工業", "学園", "学院", "学館" };
        private const int PageSize = 12;
        private int _prefectureId;
        private string _place;
        private string _suffix = "";
        private int _page;
        private VisualElement _popup;

        private void Rebuild()
        {
            _candidates.Clear();
            _candidates.style.display = DisplayStyle.Flex;
            if (ProtoLayout == "C")
            {
                var open = new Button(OpenPopup) { text = "地名と語を選ぶ" };
                open.AddToClassList(_buttonClass);
                open.AddToClassList("name-open");
                _candidates.Add(open);
                return;
            }
            _candidates.style.flexDirection = FlexDirection.Column;
            _candidates.style.overflow = Overflow.Visible;
            BuildRows(_candidates, ProtoLayout == "B");
        }

        private void BuildRows(VisualElement host, bool paged)
        {
            var places = AllPlacesOf(_prefectureId);
            var shown = paged ? places.Skip(_page * PageSize).Take(PageSize).ToList() : places.ToList();
            var placeRow = Row(host);
            foreach (var p in shown)
            {
                var text = p;
                var b = Chip(placeRow, text, text == _place, () => { _place = text; Apply(); Redraw(); });
                b.AddToClassList("name-cand");
            }
            if (paged && places.Count > PageSize)
            {
                var pages = (places.Count + PageSize - 1) / PageSize;
                Chip(placeRow, "次へ（" + (_page + 1) + "/" + pages + "）", false, () => { _page = (_page + 1) % pages; Redraw(); })
                    .AddToClassList("name-next");
            }
            var suffixRow = Row(host);
            suffixRow.style.marginTop = 6;
            foreach (var s in ProtoSuffixes)
            {
                var text = s;
                var b = Chip(suffixRow, text.Length == 0 ? "なし" : text, text == _suffix, () => { _suffix = text; Apply(); Redraw(); });
                b.AddToClassList("name-suffix");
                if (_place != null && (_place + text).Length > KokoSim.Engine.Nation.SchoolNames.MaxStemLength) b.SetEnabled(false);
            }
        }

        private void Redraw()
        {
            if (_popup != null) { var body = _popup.Q("name-popup-body"); body.Clear(); BuildRows(body, false); return; }
            Rebuild();
        }

        private void Apply()
        {
            if (_place == null) return;
            Choose(_place + _suffix);
        }

        private void OpenPopup()
        {
            var top = _candidates.panel?.visualTree;
            if (top == null) return;
            // 画面の器（書体・ボタンの見た目が効く範囲）に付ける＝パネルの一番上の1つ下の要素。
            VisualElement root = _candidates;
            while (root.parent != null && root.parent != top) root = root.parent;
            _popup = new VisualElement { name = "name-popup" };
            _popup.style.position = Position.Absolute;
            _popup.style.left = 0; _popup.style.top = 0; _popup.style.right = 0; _popup.style.bottom = 0;
            _popup.style.backgroundColor = new UnityEngine.Color(0, 0, 0, 0.45f);
            _popup.style.justifyContent = Justify.Center;
            _popup.style.alignItems = Align.Center;
            var card = new VisualElement();
            card.AddToClassList("card");
            card.style.width = 1100;
            card.style.paddingLeft = 24; card.style.paddingRight = 24; card.style.paddingTop = 20; card.style.paddingBottom = 20;
            card.style.backgroundColor = new UnityEngine.Color(0.98f, 0.97f, 0.94f);
            var body = new VisualElement { name = "name-popup-body" };
            card.Add(body);
            var foot = new VisualElement();
            foot.style.flexDirection = FlexDirection.Row;
            foot.style.justifyContent = Justify.FlexEnd;
            foot.style.marginTop = 16;
            var close = new Button(() => { _popup.RemoveFromHierarchy(); _popup = null; }) { text = "決定", name = "name-popup-ok" };
            close.AddToClassList("dlg-btn");
            foot.Add(close);
            card.Add(foot);
            _popup.Add(card);
            root.Add(_popup);
            BuildRows(body, false);
        }

        private static VisualElement Row(VisualElement host)
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.flexWrap = Wrap.Wrap;
            host.Add(r);
            return r;
        }

        private Button Chip(VisualElement row, string text, bool on, System.Action click)
        {
            var b = new Button(click) { text = text };
            b.AddToClassList(_buttonClass);
            b.style.marginBottom = 6;
            if (on)
            {
                b.style.backgroundColor = new UnityEngine.Color(0.15f, 0.15f, 0.15f);
                b.style.color = UnityEngine.Color.white;
            }
            row.Add(b);
            return b;
        }

        private static IReadOnlyList<string> AllPlacesOf(int prefectureId)
        {
            var vocab = SchoolNameVocabProvider.Default;
            if (vocab.PlacesByPrefecture == null
                || !vocab.PlacesByPrefecture.TryGetValue(prefectureId, out var places)
                || places == null) return new string[0];
            return places;
        }

        /// <summary>候補を選ぶ（候補ボタンの処理）。値は入力欄へ入れ、入力欄の変更通知で画面の検証も走る。</summary>
        public void Choose(string name)
        {
            if (!Active) return;
            _field.value = name;
            Sync();   // 画面に載っていない（通知が配られない）ときも表示は合わせる
        }

        /// <summary>表示ラベルを入力欄の値に合わせる。</summary>
        public void Sync()
        {
            if (!Active) return;
            var v = _field.value;
            _shown.text = string.IsNullOrWhiteSpace(v) ? Empty : v.Trim();
        }

        /// <summary>その県の校名候補（地名の先頭から <see cref="CandidateCount"/> 個）。</summary>
        public static IReadOnlyList<string> CandidatesOf(int prefectureId)
        {
            var vocab = SchoolNameVocabProvider.Default;
            if (vocab.PlacesByPrefecture == null
                || !vocab.PlacesByPrefecture.TryGetValue(prefectureId, out var places)
                || places == null) return new string[0];
            return places.Take(CandidateCount).ToList();
        }
    }
}
