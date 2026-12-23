using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Components;   // 部品辞書（UniformColorPicker）
using KokoSim.Unity.Shell;
using KokoSim.Unity.Squad;        // 模式図プレビュー（UniformPreviewElement）
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.Unity.NewGame
{
    /// <summary>
    /// 新規ゲーム設定画面（issue #585・B案「上下2段」2026-08-11 監督選定）。
    /// タイトルの「はじめから」から来て、**新設校を作って**ホームへ渡す唯一の入口。
    ///
    /// 決めるのは4つ: 都道府県 / 県内地区（採用県のみ） / 校名 / ユニフォーム配色。
    /// 都道府県は直前の県選択画面（日本地図・issue #1410）で選んだもの（<see cref="NewGameSelection"/>）を表示し、
    /// 「地図に戻る」で選び直せる。北海道・東京は地図の拡大図で選んだ南北・東西が地区欄の初期値になる。
    /// 配色UIは部品辞書の <see cref="UniformColorPicker"/>（チーム設定画面と共有＝同じ実装を2つ作らない）。
    /// 確定は <see cref="SaveGameIO.StartNewSchool"/> の1経路だけを通す（開始手順を画面に散らさない）。
    ///
    /// <para><b>県は全国生成に影響しない</b>（seed=2026 固定・不変条件#2）。選ぶのは「どの県を本拠にするか」だけで、
    /// 全国4000校の顔ぶれ・強さはどの県を選んでも同じ。</para>
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class NewGameSetupController : MonoBehaviour
    {
        /// <summary>
        /// 校名の上限文字数。校名の編集（issue #946）と同じ上限＝全国生成の校名の幹の最長
        /// （<see cref="KokoSim.Engine.Nation.SchoolNames.MaxStemLength"/>）を参照する。入力欄の max-length もここから入れる。
        /// 既存の12字のセーブはそのまま読める（改名するときに8字まで）。
        /// </summary>
        private const int MaxNameLength = KokoSim.Engine.Nation.SchoolNames.MaxStemLength;

        /// <summary>
        /// 校名候補として並べる数。校名と同じ行に置くので**折り返さない本数**に抑える
        /// （独立行にすると下段の配色カードから最終2行が溢れて切れる）。
        /// </summary>

        // プレビューの構図はチーム設定画面と同じ（直立の投手を正面から。数値は実測で詰めたもの）。
        private static readonly Vector3 PreviewCamPos = new(-2.35f, 1.30f, 16.85f);
        private static readonly Vector3 PreviewLookAt = new(0f, 1.10f, (float)KokoSim.Engine.Match.Field.FieldGeometry.MoundM);
        private const float PreviewFrameHeightM = 1.95f;

        private VisualElement _root;
        private readonly UniformColorPicker _picker = new UniformColorPicker();
        private Label _prefName;
        private Button _prefBack;
        private DropdownField _district;
        private Label _districtLabel;
        private TextField _name;
        private BrowserNamePicker _browserName;   // ブラウザ版だけ入力欄を候補選択に置き換える（#1323）
        private VisualElement _suggestHost;
        private Label _summary;
        private Label _error;
        private Button _start;
        private bool _rerollOnLoad = true;   // ロードのたびに自校の試合の展開を変えるか（issue #1855・このセーブの間は固定）

        private Match.DuelStageRig _rig;
        private Match.DuelViewElement _rigView;
        private UniformPreviewElement _preview;

        private int _prefectureId = NationService.DefaultPrefectureId;
        private int? _districtId;
        private int? _districtChoice;

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;

            _prefName = _root.Q<Label>("ngs-pref-name");
            _prefBack = _root.Q<Button>("ngs-pref-back");
            _district = _root.Q<DropdownField>("ngs-district");
            _districtLabel = _root.Q<Label>("ngs-district-lbl");
            _name = _root.Q<TextField>("ngs-name");
            if (_name != null) _name.maxLength = MaxNameLength;
            _suggestHost = _root.Q<VisualElement>("ngs-suggest");
            _suggestHost?.RegisterCallback<GeometryChangedEvent>(_ => FitSuggestions());
            _summary = _root.Q<Label>("ngs-summary-text");
            _error = _root.Q<Label>("ngs-error");
            _start = _root.Q<Button>("ngs-start");

            BuildPreview(_root.Q<VisualElement>("ngs-preview"));

            _root.Q<Label>("ngs-reroll-on")?.RegisterCallback<ClickEvent>(_ => SetReroll(true));
            _root.Q<Label>("ngs-reroll-off")?.RegisterCallback<ClickEvent>(_ => SetReroll(false));
            SetReroll(true);

            _picker.Bind(_root.Q<VisualElement>("ngs-rows"));
            _picker.Changed -= OnColorsChanged;
            _picker.Changed += OnColorsChanged;
            // 初期配色は自校IDから自動割り当てされる色（＝何も選ばなくても破綻しない状態から始める）。
            _picker.SetColors(TeamColorProvider.ManagerColors);

            if (_name != null)
            {
                _name.value = "";
                _name.RegisterValueChangedCallback(_ => Render());
            }
            // ブラウザ版は日本語を打てないので、入力欄を隠して下の候補ボタンから選ぶ（値は入力欄が持つ）。
            // 選んだ名前は都道府県と同じ書き方で出す。候補ボタンは Windows 版と共通（BuildSuggestions）
            _browserName = new BrowserNamePicker(_name, _suggestHost, "ngs-sug", "ngs-pref-name", "f-display");
            if (_start != null) _start.clicked += OnStart;
            if (_prefBack != null) _prefBack.clicked += OnBackToMap;

            var hint = _root.Q<Label>("ngs-hint");
            if (hint != null) hint.text = "初年度は1年生 " + RosterService.NewSchoolIntake + " 人だけで始まります";

            ApplyPrefecture(NewGameSelection.PrefectureId, NewGameSelection.DistrictChoice);
        }

        private void SetReroll(bool on)
        {
            _rerollOnLoad = on;
            _root.Q<Label>("ngs-reroll-on")?.EnableInClassList("seg__cell--on", on);
            _root.Q<Label>("ngs-reroll-off")?.EnableInClassList("seg__cell--on", !on);
        }

        internal void SetRerollForCapture(bool on) => SetReroll(on);

        private void OnDisable()
        {
            _picker.Changed -= OnColorsChanged;
            if (_start != null) _start.clicked -= OnStart;
            if (_prefBack != null) _prefBack.clicked -= OnBackToMap;
            _rig?.Dispose();
            _rig = null;
            _rigView = null;
            _preview = null;
        }

        /// <summary>実物プレビューはポーズを進める（止めるとTポーズ直後の硬い絵で固まる）。</summary>
        private void Update()
        {
            if (_rig != null && _rig.Available) _rig.Tick(Time.deltaTime);
        }

        // ---- 都道府県・県内地区 --------------------------------------------------

        // クリック配信中に同期 Show すると UITK のイベント木が壊れる（ScreenRouter.cs 冒頭コメント）。
        private static void OnBackToMap() => ScreenRouter.Instance?.ShowDeferred(PrefectureSelectController.ScreenName);

        /// <summary>県を切り替える。地区欄の出し入れ・校名候補の入れ替えがここにぶら下がる。</summary>
        private void ApplyPrefecture(int prefectureId, int districtChoice = 0)
        {
            if (prefectureId < 0 || prefectureId >= PrefectureNames.Japanese.Count) return;
            _prefectureId = prefectureId;
            if (_prefName != null) _prefName.text = PrefectureNames.JapaneseOf(prefectureId);

            // 県内地区は地区予選のある県（pref-formats に districts: を持つ県）か夏が2分割の県（東京・北海道は南北の2択）。それ以外は欄ごと出さない。
            // 地区が1つだけの県（京都）は選ぶものが無いので欄を出さない（自校の地区は0番・issue #2362）。
            var districts = DistrictPlanProvider.DistrictsOf(prefectureId);
            var has = districts > 0;
            var showField = districts > 1;
            if (districtChoice < 0 || districtChoice >= districts) districtChoice = 0;
            _districtChoice = has ? districtChoice : (int?)null;
            _districtId = has ? DistrictPlanProvider.NewGameDistrictId(prefectureId, districtChoice) : (int?)null;
            if (_district != null)
            {
                _district.style.display = showField ? DisplayStyle.Flex : DisplayStyle.None;
                if (showField)
                {
                    _district.choices = Enumerable.Range(0, districts)
                        .Select(d => DistrictPlanProvider.NewGameChoiceLabel(prefectureId, d)).ToList();
                    _district.index = districtChoice;
                    _district.UnregisterValueChangedCallback(OnDistrictChanged);
                    _district.RegisterValueChangedCallback(OnDistrictChanged);
                }
            }
            if (_districtLabel != null)
                _districtLabel.style.display = showField ? DisplayStyle.Flex : DisplayStyle.None;

            BuildSuggestions();
            Render();
        }

        private void OnDistrictChanged(ChangeEvent<string> e)
        {
            _districtChoice = _district?.index ?? 0;
            _districtId = DistrictPlanProvider.NewGameDistrictId(_prefectureId, _districtChoice ?? 0);
            Render();
        }

        // ---- 校名 ---------------------------------------------------------------

        /// <summary>
        /// 候補は行に入りきる分だけ出す（issue #2586）。右端で途中まで切れたボタンは押せる場所が欠けるので、丸ごと出さない。
        /// 場所の計算を変えないよう、畳まずに見えなくするだけにする（幅が変わったらまた測り直せる）。
        /// </summary>
        private void FitSuggestions()
        {
            if (_suggestHost == null) return;
            var width = _suggestHost.contentRect.width;
            if (float.IsNaN(width) || width <= 0f) return;
            foreach (var b in _suggestHost.Children())
            {
                var fits = b.layout.xMax <= width + 0.5f;
                b.style.visibility = fits ? Visibility.Visible : Visibility.Hidden;
                b.focusable = fits;
            }
        }

        /// <summary>その県の地名から校名候補を出す（校名語彙 data/school-names.yaml と同じ表）。</summary>
        private void BuildSuggestions()
        {
            if (_suggestHost == null) return;
            if (_browserName != null && _browserName.Active) { _browserName.SetCandidates(_prefectureId); return; }
            _suggestHost.Clear();
            foreach (var place in BrowserNamePicker.CandidatesOf(_prefectureId))
            {
                var text = place;
                var b = new Button(() => { if (_name != null) _name.value = text; }) { text = text };
                b.AddToClassList("ngs-sug");
                b.RegisterCallback<GeometryChangedEvent>(_ => FitSuggestions());
                _suggestHost.Add(b);
            }
        }

        /// <summary>入力を改名と同じ規則で幹へ整えたもの（末尾の「高校」・前後の空白は落とす）。空・上限超えは入力そのまま。</summary>
        private string TypedName
        {
            get
            {
                var raw = _name?.value ?? "";
                return SchoolNames.TryNormalizeStem(raw, out var stem) && stem != null ? stem : raw.Trim();
            }
        }

        /// <summary>入力が通らない理由（通るなら空文字）。</summary>
        private string Validate()
        {
            var name = TypedName;
            if (name.Length == 0) return _browserName != null && _browserName.Active ? "候補から校名を選んでください" : "校名を入力してください";
            if (name.Length > MaxNameLength) return "校名は " + MaxNameLength + " 文字までです";
            // 同じ県に同名の生成校が居ると大会表で見分けが付かない。県内だけ見れば足りる
            // （対戦相手として並ぶのは県内校だから）。新規ゲームは全国を作り直すので、前の進行の差分が
            // 乗った Nation ではなく生成時の名前と照合する。
            if (NationService.IsNewGameStemTaken(_prefectureId, name)) return "その校名は県内の学校と重複しています";
            return "";
        }

        // ---- 描画 ---------------------------------------------------------------

        private void OnColorsChanged() => Render();

        private void Render()
        {
            var error = Validate();
            if (_error != null) _error.text = error;
            if (_summary != null)
            {
                var name = TypedName.Length == 0 ? "―" : TypedName + "高校";
                var line = PrefectureNames.JapaneseOf(_prefectureId) + "　" + name;
                if (_districtChoice is { } c && DistrictPlanProvider.DistrictsOf(_prefectureId) > 1) line += "　／　" + DistrictPlanProvider.NewGameChoiceLabel(_prefectureId, c);
                _summary.text = line;
            }
            _start?.SetEnabled(error.Length == 0);

            // 実物は守備側・攻撃側の両方へ同じ配色を流す（どの選手が映っても自校の色になる）
            if (_picker.Colors != null)
            {
                _rig?.SetTeamColors(_picker.Colors, _picker.Colors);
                _preview?.SetColors(_picker.Colors);
            }
        }

        /// <summary>
        /// 実物（対決ビューと同じ <see cref="Match.DuelStageRig"/>）を組む。組めなければ模式図へ落ちる。
        /// <b>rig は画面を離れるときに必ず捨てる</b>＝HideAndDontSave の残骸が Play 終了・
        /// ドメインリロードを跨いで生き残るため。
        /// </summary>
        private void BuildPreview(VisualElement host)
        {
            if (host == null) return;
            host.Clear();

            _rig = new Match.DuelStageRig();
            if (_rig.Available)
            {
                _rig.PosePreviewStanding();
                _rig.FramePreview(PreviewCamPos, PreviewLookAt, PreviewFrameHeightM);
                _rigView = new Match.DuelViewElement();
                _rigView.BindRig(_rig);
                host.Add(_rigView);
                SetPreviewKind("対決ビュー");
                return;
            }

            _rig.Dispose();
            _rig = null;
            _preview = new UniformPreviewElement();
            _preview.style.flexGrow = 1f;
            host.Add(_preview);
            SetPreviewKind("模式図");
        }

        private void SetPreviewKind(string kind)
        {
            var k = _root?.Q<Label>("ngs-preview-kind");
            if (k != null) k.text = kind;
        }

        // ---- 確定 ---------------------------------------------------------------

        private void OnStart()
        {
            if (Validate().Length > 0) return;

            // 開始手順は SaveGameIO の1経路だけ（リセット → 同定を据える → 新設校ロスター）。
            SaveGameIO.StartNewSchool(TypedName, _prefectureId, _districtId, _rerollOnLoad,
                NewGameSelection.EffectiveStartStrength);
            // 配色はリセットで消えるので、同定を据えたあとに確定する（順序が逆だと選んだ色が消える）。
            TeamColorProvider.ManagerOverride = _picker.Colors;
            KokoSim.Unity.Home.HomeState.Reset();   // 前セッションの通知フィードを持ち越さない
            // 赴任イベント（マネージャーの出迎え）→最初の説明をホームのノベルへ積む（issue #1496）。
            // 開始手順（StartNewSchool）には入れない＝撮影レシピ・ベンチマークの new_game は会話なしでホームに着く。
            TutorialService.OnNewSchoolStarted();
            // 1年目の主将は始めに選ぶ（オーナー判断 2026-11-24）。赴任の会話を読み終えた後にホームで出す。
            NewTeamService.OpenAtGameStart();

            Debug.Log($"[新規ゲーム] {PrefectureNames.JapaneseOf(_prefectureId)} {TypedName}高校"
                      + $" 地区={(_districtId.HasValue ? _districtId.Value.ToString() : "なし")}"
                      + $" 部員={RosterService.Active.Count}人"
                      + $" 開始の強さ={NewGameSelection.EffectiveStartStrength}");

            // クリック配信中に同期 Show すると UITK のイベント木が壊れる（ScreenRouter.cs 冒頭コメント）。
            ScreenRouter.Instance?.ShowDeferred("HomeDashboard");
        }

#if UNITY_EDITOR
        /// <summary>【スクショ用】県・地区・校名を機械的に据える（人手の入力なしで絵を撮るため）。</summary>
        internal void SetForCapture(int prefectureId, string name)
        {
            NewGameSelection.Set(prefectureId, 0);
            ApplyPrefecture(prefectureId);
            if (_name != null) _name.value = name;
            Render();
        }

        /// <summary>【スクショ用】配色の行を機械的に送る。</summary>
        internal void StepColorForCapture(int rowIndex, int delta) => _picker.StepRow(rowIndex, delta);
#endif
    }
}
