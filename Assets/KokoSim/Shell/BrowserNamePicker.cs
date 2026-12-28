using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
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
        /// <summary>Windows 版の候補ボタンの数（ブラウザ版は小窓に全部出す）。入りきらない候補は NewGameSetupController.FitSuggestions が隠す。</summary>
        public const int CandidateCount = 6;

        private const string Empty = "―";

        private readonly TextField _field;
        private readonly Label _shown;
        private readonly VisualElement _candidates;
        private readonly string _buttonClass;
        private int _prefectureId;
        private string _place;
        private string _suffix = "";
        private VisualElement _popup;
        private VisualElement _popupBody;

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

        /// <summary>
        /// 候補の置き場を作り直す。置くのは「地名と語を選ぶ」ボタン1つだけで、押すと小窓にその県の地名（全部）と
        /// 後ろの語が並ぶ（issue #2374・2026-12-18 オーナー決定）。地名は校名語彙 data/school-names.yaml、語は同 picker_suffixes。
        /// </summary>
        public void SetCandidates(int prefectureId)
        {
            if (!Active) return;
            _prefectureId = prefectureId;
            _place = null;
            _suffix = "";
            ClosePopup();
            _candidates.Clear();
            var open = new Button(OpenPopup) { text = "地名と語を選ぶ" };
            open.AddToClassList(_buttonClass);
            open.AddToClassList("name-open");   // 撮影レシピ・テストから引く目印（見た目は持たない）
            _candidates.Add(open);
            _candidates.style.display = DisplayStyle.Flex;
        }

        /// <summary>小窓を開く（画面の一番外の器に重ねる＝書体・ボタンの見た目がそのまま効く）。</summary>
        public void OpenPopup()
        {
            if (!Active || _popup != null) return;
            VisualElement root = _candidates;
            var top = _candidates.panel?.visualTree;
            while (root.parent != null && root.parent != top) root = root.parent;

            _popup = new VisualElement { name = "name-popup" };
            _popup.AddToClassList("ui-root");
            _popup.AddToClassList("modal-scrim");
            _popup.style.display = DisplayStyle.Flex;
            var card = new VisualElement();
            card.AddToClassList("modal-card");
            card.AddToClassList("name-pop");
            _popupBody = new VisualElement { name = "name-popup-body" };
            card.Add(_popupBody);
            var foot = new VisualElement();
            foot.AddToClassList("name-pop__foot");
            var ok = new Button(ClosePopup) { name = "name-popup-ok", text = "決定" };
            ok.AddToClassList("dlg-btn");
            ok.AddToClassList("dlg-btn--primary");
            foot.Add(ok);
            card.Add(foot);
            _popup.Add(card);
            root.Add(_popup);
            _popup.BringToFront();
            BuildPopupBody();
        }

        public void ClosePopup()
        {
            _popup?.RemoveFromHierarchy();
            _popup = null;
            _popupBody = null;
        }

        /// <summary>地名を選ぶ。いまの語と合わせて8字を超えるなら語は「なし」へ戻す。</summary>
        public void PickPlace(string place)
        {
            if (!Active) return;
            _place = place;
            if (!Fits(_place, _suffix)) _suffix = "";
            Apply();
        }

        /// <summary>後ろの語を選ぶ（""＝なし）。8字を超える組み合わせは受け付けない。</summary>
        public void PickSuffix(string suffix)
        {
            if (!Active) return;
            if (_place != null && !Fits(_place, suffix)) return;
            _suffix = suffix ?? "";
            Apply();
        }

        private void Apply()
        {
            if (_place != null) Choose(_place + _suffix);
            if (_popupBody != null) BuildPopupBody();
        }

        private void BuildPopupBody()
        {
            _popupBody.Clear();
            var placeRow = Row();
            foreach (var place in PlacesOf(_prefectureId))
            {
                var text = place;
                var b = Chip(text, text == _place, () => PickPlace(text));
                b.AddToClassList("name-cand");
                placeRow.Add(b);
            }
            _popupBody.Add(placeRow);

            var suffixRow = Row();
            suffixRow.AddToClassList("name-pop__suffixes");
            foreach (var suffix in SuffixesWithNone())
            {
                var text = suffix;
                var b = Chip(text.Length == 0 ? "なし" : text, text == _suffix, () => PickSuffix(text));
                b.AddToClassList("name-suffix");
                if (_place != null && !Fits(_place, text)) b.SetEnabled(false);
                suffixRow.Add(b);
            }
            _popupBody.Add(suffixRow);
        }

        private static VisualElement Row()
        {
            var r = new VisualElement();
            r.AddToClassList("name-pop__row");
            return r;
        }

        private static Button Chip(string text, bool on, System.Action click)
        {
            var b = new Button(click) { text = text };
            b.AddToClassList("name-chip");
            b.EnableInClassList("name-chip--on", on);
            return b;
        }

        /// <summary>地名＋語が校名の幹の上限（<see cref="SchoolNames.MaxStemLength"/>）に収まるか。</summary>
        public static bool Fits(string place, string suffix)
            => (place ?? "").Length + (suffix ?? "").Length <= SchoolNames.MaxStemLength;

        /// <summary>後ろの語の表（先頭は「なし」＝空文字。語は data/school-names.yaml の picker_suffixes）。</summary>
        public static IReadOnlyList<string> SuffixesWithNone()
        {
            var list = new List<string> { "" };
            list.AddRange(SchoolNameVocabProvider.Default.PickerSuffixes);
            return list;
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

        /// <summary>その県の校名候補（地名の先頭から <see cref="CandidateCount"/> 個。Windows 版の候補ボタン用）。</summary>
        public static IReadOnlyList<string> CandidatesOf(int prefectureId)
            => PlacesOf(prefectureId).Take(CandidateCount).ToList();

        /// <summary>その県の地名（校名語彙の全部）。</summary>
        public static IReadOnlyList<string> PlacesOf(int prefectureId)
        {
            var vocab = SchoolNameVocabProvider.Default;
            if (vocab.PlacesByPrefecture == null
                || !vocab.PlacesByPrefecture.TryGetValue(prefectureId, out var places)
                || places == null) return new string[0];
            return places;
        }
    }
}
