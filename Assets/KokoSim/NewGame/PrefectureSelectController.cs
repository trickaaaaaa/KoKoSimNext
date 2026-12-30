using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.NewGame
{
    /// <summary>
    /// 県選択画面（issue #1410・見た目は 2026-12-30 オーナー決定「A 地図と県の紹介」）。タイトルの「はじめから」→
    /// ここで日本地図から本拠地の県を選ぶ → 新規ゲーム設定画面。押した県が墨になり、右に紹介（<see cref="PrefectureProfile"/>）が出る。
    /// 右の赤いボタンで決定。ほかの県に乗せている間は、右がその県の紹介に替わる（外すと選んだ県へ戻る）。
    /// 北海道と東京は押すとその県だけの拡大図（北北海道/南北海道・東東京/西東京）に替わり、そこから区画を選ぶ。
    ///
    /// 決めるのは「県＋（北海道・東京なら）区画」だけ。校の作成と <c>SaveGameIO.StartNewSchool</c> は設定画面の1経路のまま
    /// （<see cref="NewGameSelection"/> で初期値を渡す）。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class PrefectureSelectController : MonoBehaviour
    {
        public const string ScreenName = "PrefectureSelect";

        private VisualElement _root;
        private JapanMapElement _map;
        private Label _title;
        private Button _back;
        private Button _zoomBack;
        private int? _zoomPrefecture;   // 拡大図の県（null＝全国図）
        private int _selected;          // 選んである県
        private Button _ok;
        private readonly Dictionary<string, Color> _regionColors = new Dictionary<string, Color>();

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;
            _title = _root.Q<Label>("pms-title");
            _back = _root.Q<Button>("pms-back");
            _zoomBack = _root.Q<Button>("pms-zoom-back");

            var host = _root.Q<VisualElement>("pms-map");
            host.Clear();
            _map = new JapanMapElement();
            _map.style.flexGrow = 1f;
            _map.AddToClassList("pms-regions");
            _map.RegisterCallback<CustomStyleResolvedEvent>(OnRegionColors);
            _map.FillOf = FillOf;
            host.Add(_map);
            _map.Picked += OnPicked;
            _map.HoverChanged += OnHover;
            _ok = _root.Q<Button>("pms-ok");
            if (_ok != null) _ok.clicked += OnOk;
            _selected = NewGameSelection.PrefectureId;

            if (_back != null)
            {
                _back.clicked += OnBack;
                _back.text = BackLabel(DemoGate.Enabled);
            }
            if (_zoomBack != null) _zoomBack.clicked += OnZoomBack;

            ShowNational();
        }

        private void OnDisable()
        {
            if (_map != null) { _map.Picked -= OnPicked; _map.HoverChanged -= OnHover; }
            if (_ok != null) _ok.clicked -= OnOk;
            if (_back != null) _back.clicked -= OnBack;
            if (_zoomBack != null) _zoomBack.clicked -= OnZoomBack;
        }

        private void ShowNational()
        {
            _zoomPrefecture = null;
            var map = JapanMapProvider.Map;
            if (map != null)
            {
                _map.SetView(map.National);
                _map.Selected = map.National.Features.FirstOrDefault(f => f.PrefectureId == _selected);
            }
            Render(_selected);
            if (_title != null) _title.text = "プレイする県を選ぶ";
            if (_zoomBack != null) _zoomBack.style.display = DisplayStyle.None;
            if (_back != null) _back.style.display = DisplayStyle.Flex;
        }

        private void ShowZoom(int prefectureId, MapView zoom)
        {
            _zoomPrefecture = prefectureId;
            _map.SetView(zoom);
            var split = NewGameSelection.PrefectureId == prefectureId ? NewGameSelection.DistrictChoice : 0;
            _map.Selected = zoom.Features.FirstOrDefault(f => (f.Split ?? 0) == split);
            Render(prefectureId);
            if (_title != null) _title.text = PrefectureNames.JapaneseOf(prefectureId);
            if (_zoomBack != null) _zoomBack.style.display = DisplayStyle.Flex;
            if (_back != null) _back.style.display = DisplayStyle.None;
        }

        private void OnPicked(MapFeature f)
        {
            if (_zoomPrefecture == null)
            {
                _selected = f.PrefectureId;
                var zoom = JapanMapProvider.Map?.ZoomOf(f.PrefectureId);
                if (zoom != null) { ShowZoom(f.PrefectureId, zoom); return; }
            }
            _map.Selected = f;
            Render(f.PrefectureId);
        }

        /// <summary>乗せている間はその県の紹介を出し、外れたら選んだ県へ戻す。</summary>
        private void OnHover(MapFeature f) => Render(f?.PrefectureId ?? _selected);

        /// <summary>決定。全国図のまま北海道・東京を決めようとしたら、先に区画を選ぶ拡大図を出す。</summary>
        private void OnOk()
        {
            var zoom = _zoomPrefecture == null ? JapanMapProvider.Map?.ZoomOf(_selected) : null;
            if (zoom != null) { ShowZoom(_selected, zoom); return; }
            Choose(_selected, _map.Selected?.Split ?? 0);
        }

        private void Render(int prefectureId)
        {
            var p = PrefectureProfile.Of(prefectureId);
            SetText("pms-region", p.Region);
            SetText("pms-name", p.Name);
            SetText("pms-schools", p.Schools.ToString());
            _root.Q("pms-bar-fill").style.width = Length.Percent(p.SchoolsRatio * 100f);
            var autumn = _root.Q("pms-autumn");
            autumn.Clear();
            foreach (var (label, text) in p.Autumn)
            {
                var row = new VisualElement();
                row.AddToClassList("pms-step");
                var k = new Label(label);
                k.AddToClassList("pms-step__k");
                k.AddToClassList("f-body");
                var v = new Label(text);
                v.AddToClassList("pms-step__v");
                v.AddToClassList("f-body-bd");
                row.Add(k);
                row.Add(v);
                autumn.Add(row);
            }
            SetText("pms-stadium", p.Stadium);
            _root.Q<Label>("pms-stadium").EnableInClassList("pms-stadium--long", p.Stadium.Length > 12);
            if (_ok != null) _ok.text = (_map.Selected != null ? JapanMapElement.LabelOf(_map.Selected) : p.Name) + "で始める";
        }

        private void SetText(string name, string text) => _root.Q<Label>(name).text = text;

        private Color? FillOf(MapFeature f)
            => _zoomPrefecture == null && _regionColors.TryGetValue(PrefectureNames.RegionOf(f.PrefectureId), out var c) ? c : (Color?)null;

        private void OnRegionColors(CustomStyleResolvedEvent e)
        {
            foreach (var region in Enumerable.Range(0, PrefectureNames.JisOrder.Count).Select(PrefectureNames.RegionOf).Distinct())
                if (e.customStyle.TryGetValue(new CustomStyleProperty<Color>("--pms-r-" + region), out var c)) _regionColors[region] = c;
            _map.Refresh();
        }

        /// <summary>選んだ県・区画を設定画面へ渡す（<see cref="NewGameSelection"/>）。</summary>
        internal void Choose(int prefectureId, int districtChoice)
        {
            NewGameSelection.Set(prefectureId, districtChoice);
            // クリック配信中に同期 Show すると UITK のイベント木が壊れる（ScreenRouter.cs 冒頭コメント）。
            ScreenRouter.Instance?.ShowDeferred("NewGameSetup");
        }

        // 体験版は強さ選択から来る＝そこへ戻る（issue #2288）。製品版は今までどおりタイトルへ。
        private static void OnBack() => ScreenRouter.Instance?.ShowDeferred(
            DemoGate.Enabled ? StartStrengthSelectController.ScreenName : "TitleScreen");

        /// <summary>戻るボタンの文字。体験版は強さ選択へ戻る（issue #2288）。</summary>
        internal static string BackLabel(bool demo) => demo ? "◀ 強さを選び直す" : "◀ タイトルへ";

        private void OnZoomBack() => ShowNational();

#if UNITY_EDITOR
        /// <summary>【スクショ・検証用】指定の県を押したのと同じ処理（座標を介さず、地図の当たり判定の結果を使う）。</summary>
        internal void PressOkForCapture() => OnOk();

        internal void PickForCapture(int prefectureId) => PickForCapture(prefectureId, null);

        internal void PickForCapture(int prefectureId, int split) => PickForCapture(prefectureId, (int?)split);

        private void PickForCapture(int prefectureId, int? split)
        {
            var view = _map.View;
            foreach (var f in view.Features)
            {
                if (f.PrefectureId != prefectureId) continue;
                if (split.HasValue && f.Split != split) continue;
                OnPicked(f);
                return;
            }
            Debug.LogError("[県選択] 見つからない: " + prefectureId + "/" + split);
        }

        /// <summary>【スクショ・検証用】区画の内側の点に乗せた状態にする（図の座標 → 要素のローカル座標へ直して通常の乗せる処理に流す）。</summary>
        internal void HoverForCapture(int prefectureId) => _map.HoverForCapture(prefectureId, null);

        internal void HoverForCapture(int prefectureId, int split) => _map.HoverForCapture(prefectureId, split);

        /// <summary>【スクショ・検証用】全国図へ戻す。</summary>
        internal void ResetForCapture() => ShowNational();
#endif
    }
}
