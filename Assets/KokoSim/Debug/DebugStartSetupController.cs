using KokoSim.Unity.Shell;
using UnityEngine;
using UnityEngine.UIElements;
#if KOKOSIM_DEBUG || UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using KokoSim.Engine.Nation;
#endif

namespace KokoSim.Unity.Debugging
{
    /// <summary>
    /// デバッグ開始の選択画面（issue #2039）。大会の場面（秋の地区大会・明治神宮・センバツ・夏の甲子園）を選び、
    /// その直前まで本番と同じ経路で進めてホームへ渡す。進める手順は <c>DebugStartFlow</c>（開発用ビルドだけに入る）。
    ///
    /// <para>画面の GameObject は全ビルドのシーンに居るが、入口（タイトルのボタン）は開発用ビルドでしか出ない。
    /// 製品ビルドで万一開いても「開始」は何もしない（下の #if）。</para>
    ///
    /// <para><b>セーブ</b>: オートセーブは無い（監督決定 2026-08-09）ので、デバッグで始めた進行は、プレイヤーが
    /// システムタブから明示的にセーブするまでどの枠にも書かれない。</para>
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class DebugStartSetupController : MonoBehaviour
    {
        public const string ScreenName = "DebugStartSetup";

#if KOKOSIM_DEBUG || UNITY_EDITOR || DEVELOPMENT_BUILD
        private const string PrefScene = "kokosim.debugstart.scene";
        private const string PrefPrefecture = "kokosim.debugstart.prefecture";
        private const string PrefStrong = "kokosim.debugstart.strong";
        private const string PrefResult = "kokosim.debugstart.result";

        private static readonly (DebugStartScene Scene, string Name, string Before)[] Scenes =
        {
            (DebugStartScene.Regional, "秋の地区大会", "県大会 優勝のあと"),
            (DebugStartScene.Jingu, "明治神宮大会", "地区大会 優勝のあと"),
            (DebugStartScene.Senbatsu, "春のセンバツ", "選考発表の1週前"),
            (DebugStartScene.Koshien, "夏の甲子園", "県大会 優勝のあと"),
        };

        private static readonly (DebugSenbatsuResult Value, string Label)[] ResultOptions =
        {
            (DebugSenbatsuResult.Selected, "選ばれる"),
            (DebugSenbatsuResult.NotSelected, "選ばれない"),
            (DebugSenbatsuResult.Century, "21世紀枠"),
        };

        private static string _pendingError;

        private VisualElement _root;
        private VisualElement _list;
        private DropdownField _pref;
        private Label _error;
        private readonly List<VisualElement> _rows = new List<VisualElement>();

        private DebugStartScene _scene;
        private bool _strong;
        private DebugSenbatsuResult _result;

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;
            _list = _root.Q<VisualElement>("ds-list");
            _pref = _root.Q<DropdownField>("ds-pref");
            _error = _root.Q<Label>("ds-error");

            _scene = (DebugStartScene)PlayerPrefs.GetInt(PrefScene, (int)DebugStartScene.Regional);
            _strong = PlayerPrefs.GetInt(PrefStrong, 0) == 1;
            _result = (DebugSenbatsuResult)PlayerPrefs.GetInt(PrefResult, (int)DebugSenbatsuResult.Selected);

            BuildList();
            BuildPrefectures();

            var back = _root.Q<Button>("ds-back");
            if (back != null) { back.clicked -= OnBack; back.clicked += OnBack; }
            var start = _root.Q<Button>("ds-start");
            if (start != null) { start.clicked -= OnStart; start.clicked += OnStart; }

            if (_error != null) _error.text = _pendingError ?? "";
            _pendingError = null;
            Render();
        }

        private void BuildList()
        {
            if (_list == null) return;
            _list.Clear();
            _rows.Clear();
            for (var i = 0; i < Scenes.Length; i++)
            {
                var row = new VisualElement();
                row.AddToClassList("dm-row");
                row.Add(L(Scenes[i].Name, "dm-row__name", "f-display"));
                row.Add(L(Scenes[i].Before, "dm-row__num", "f-body", "ds-col-before"));
                var scene = Scenes[i].Scene;
                row.RegisterCallback<PointerDownEvent>(_ => { _scene = scene; Render(); });
                _rows.Add(row);
                _list.Add(row);
            }
        }

        private static Label L(string text, params string[] classes)
        {
            var l = new Label(text);
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }

        private void BuildPrefectures()
        {
            if (_pref == null) return;
            var labels = new List<string>();
            for (var id = 0; id < PrefectureNames.Japanese.Count; id++)
            {
                var name = PrefectureNames.JapaneseOf(id);
                var region = PrefectureNames.RegionDisplayName(PrefectureNames.RegionOf(id));
                labels.Add(region == name ? name : name + "（" + region + "）");
            }
            _pref.choices = labels;
            var saved = PlayerPrefs.GetInt(PrefPrefecture, PrefectureNames.IdOf("fukuoka"));
            if (saved < 0 || saved >= labels.Count) saved = 0;
            _pref.SetValueWithoutNotify(labels[saved]);
        }

        private int SelectedPrefecture()
        {
            var i = _pref == null ? -1 : _pref.choices.IndexOf(_pref.value);
            return i < 0 ? NationService.DefaultPrefectureId : i;
        }

        private void Render()
        {
            for (var i = 0; i < _rows.Count; i++) _rows[i].EnableInClassList("dm-row--selected", Scenes[i].Scene == _scene);

            var name = "";
            foreach (var s in Scenes) if (s.Scene == _scene) name = s.Name;
            SetText("ds-sel-name", name);

            Seg("ds-strong", new[] { "ふつう", "強くする" }, _strong ? 1 : 0, i => _strong = i == 1);

            var resultLine = _root.Q<VisualElement>("ds-result-line");
            if (resultLine != null) resultLine.style.display = _scene == DebugStartScene.Senbatsu ? DisplayStyle.Flex : DisplayStyle.None;
            var labels = new string[ResultOptions.Length];
            var on = 0;
            for (var i = 0; i < ResultOptions.Length; i++)
            {
                labels[i] = ResultOptions[i].Label;
                if (ResultOptions[i].Value == _result) on = i;
            }
            Seg("ds-result", labels, on, i => _result = ResultOptions[i].Value);
        }

        /// <summary>選択肢の切替（部品辞書の <c>.sbk-seg</c>）。押したら値を変えて描き直す。</summary>
        private void Seg(string name, string[] labels, int on, Action<int> pick)
        {
            var host = _root.Q<VisualElement>(name);
            if (host == null) return;
            host.Clear();
            for (var i = 0; i < labels.Length; i++)
            {
                var opt = new Label(labels[i]);
                opt.AddToClassList("sbk-seg__opt");
                opt.AddToClassList("f-body-bd");
                if (i == on) opt.AddToClassList("sbk-seg__opt--on");
                var index = i;
                opt.RegisterCallback<PointerDownEvent>(_ => { pick(index); Render(); });
                host.Add(opt);
            }
        }

        private void SetText(string name, string text)
        {
            var l = _root.Q<Label>(name);
            if (l != null) l.text = text;
        }

        private static void OnBack() => ScreenRouter.Instance?.ShowDeferred("TitleScreen");

        private void OnStart()
        {
            var req = new DebugStartRequest
            {
                Scene = _scene,
                PrefectureId = SelectedPrefecture(),
                StrongRoster = _strong,
                SenbatsuResult = _result,
            };
            if (_error != null) _error.text = "";
            var report = new DebugStartReport { OnStatus = LoadingPopup.SetMessage };
            if (!LoadingJob.Run("デバッグ開始", "準備しています", Drive(req, report)))
            {
                if (_error != null) _error.text = "別の処理が走っている。終わってからもう一度";
                return;
            }
            PlayerPrefs.SetInt(PrefScene, (int)_scene);
            PlayerPrefs.SetInt(PrefPrefecture, req.PrefectureId);
            PlayerPrefs.SetInt(PrefStrong, _strong ? 1 : 0);
            PlayerPrefs.SetInt(PrefResult, (int)_result);
            PlayerPrefs.Save();
        }

        /// <summary>手順を進め、終わったらホームへ（失敗なら理由をこの画面に出す）。例外はここで受ける＝幕が消えて黙って止まらない。</summary>
        private static IEnumerator Drive(DebugStartRequest req, DebugStartReport report)
        {
            var steps = DebugStartFlow.Run(req, report);
            while (true)
            {
                object current;
                try
                {
                    if (!steps.MoveNext()) break;
                    current = steps.Current;
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    report.Succeeded = false;
                    report.Error = e.GetType().Name + ": " + e.Message;
                    break;
                }
                yield return current;
            }

            if (report.Succeeded)
            {
                Debug.Log("[デバッグ開始] " + req.Scene + " " + PrefectureNames.JapaneseOf(req.PrefectureId)
                          + $" 試行{report.Attempts}回 第{GameClock.Week}週");
                ScreenRouter.Instance?.ShowDeferred("HomeDashboard");
                yield break;
            }
            _pendingError = report.Error ?? "失敗した";
            Debug.LogWarning("[デバッグ開始] 失敗: " + _pendingError);
            // 画面は開いたまま（遷移しない）。理由はこの場で出す
            var screen = GameObject.Find(ScreenName);
            if (screen != null)
            {
                var label = screen.GetComponent<UIDocument>()?.rootVisualElement?.Q<Label>("ds-error");
                if (label != null) { label.text = _pendingError; _pendingError = null; }
            }
        }
#endif
    }
}
