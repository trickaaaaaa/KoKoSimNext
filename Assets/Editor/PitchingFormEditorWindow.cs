using System.Collections.Generic;
using KokoSim.Unity.Match;
using UnityEditor;
using UnityEngine;

namespace KokoSim.EditorTools
{
    /// <summary>
    /// 投球フォームエディター（開発用・エディター限定・2026-12-31）。試合と同じ3Dの投手を見ながら、
    /// 体の点をマウスでつかんで動かし、上手投げ／サイドスローを土台にした新しい投げ方を作る窓。
    ///
    /// 作った物は <see cref="PitchingForm"/>（土台からのずれをキーで持つ）として <see cref="PitchingFormFiles.Folder"/> に保存する。
    /// 収録は変えない・球を離す時刻も変えない。対決ビュー本体（<see cref="DuelStageRig"/>）をそのまま組む＝窓と試合で絵が同じ。
    /// Play には入らない。ステージは HideAndDontSave なので、窓を閉じる・Play へ入る時に必ず捨てる（打撃フォーム確認と同じ）。
    /// </summary>
    public sealed partial class PitchingFormEditorWindow : EditorWindow
    {
        private const float PanelWidth = 330f;
        // 最初のキーの前後で、土台へ戻るまでの秒数。テンポは狭く効かせる（溜めは一瞬の間）
        private const float FadeIn = 0.4f, FadeOut = 0.5f, TempoFade = 0.15f;

        [SerializeField] private PitchingForm _form = new PitchingForm();
        [SerializeField] private PitchingFormPart _part = PitchingFormPart.ThrowSwing;
        [SerializeField] private float _time = PitchingForm.StartTime;
        [SerializeField] private float _speed = 0.5f;
        [SerializeField] private bool _left, _ghost = true, _trail = true;
        [SerializeField] private float _yaw = 90f, _pitch = 4f, _height = 2.5f;
        [SerializeField] private Vector3 _pan;
        [SerializeField] private bool _gameView;

        private DuelStageRig _rig;
        private RenderTexture _ghostRt;
        private bool _playing;
        private double _lastUpdate, _changedAt;
        private bool _samplesDirty = true;
        private List<PitchingFormSample> _formSamples = new List<PitchingFormSample>(), _baseSamples = new List<PitchingFormSample>();
        private List<PitchingFormChecks.Finding> _findings = new List<PitchingFormChecks.Finding>();
        private PitchingFormChecks.Release _release, _baseRelease;
        private float _landing;
        private Vector3 _rubber;
        private int _stageId, _timelineId;

        [MenuItem("KokoSim/投球フォームエディター")]
        private static void Open()
        {
            var w = GetWindow<PitchingFormEditorWindow>("投球フォームエディター");
            w.minSize = new Vector2(1080f, 700f);
        }

        internal PitchingForm Form => _form;
        internal DuelStageRig Rig => _rig;

        // ===== 立ち上げと後始末 =====

        private void OnEnable()
        {
            wantsMouseMove = true;
            saveChangesMessage = "作りかけの投球フォームがあります。保存しますか？";
            _lastUpdate = EditorApplication.timeSinceStartup;
            EditorApplication.update += Drive;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Undo.undoRedoPerformed += OnUndoRedo;
        }

        private void OnDisable()
        {
            EditorApplication.update -= Drive;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Undo.undoRedoPerformed -= OnUndoRedo;
            DisposeRig();
        }

        private void OnPlayModeChanged(PlayModeStateChange s)
        {
            if (s == PlayModeStateChange.ExitingEditMode) DisposeRig();
        }

        private void OnUndoRedo() { MarkChanged(); Repaint(); }

        private void DisposeRig()
        {
            _playing = false;
            _drag = null;
            if (_ghostRt != null) { _ghostRt.Release(); DestroyImmediate(_ghostRt); _ghostRt = null; }
            if (_rig == null) return;
            _rig.Dispose();
            _rig = null;
        }

        internal bool EnsureRig()
        {
            if (_rig != null) return true;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
            _rig = new DuelStageRig();
            if (!_rig.Available) { DisposeRig(); return false; }
            _rig.EnsureSize(960, 720);
            _rig.SetHandedness(false, _left);
            _rig.Tick(0.001f);
            _samplesDirty = true;
            return true;
        }

        // ===== 時計 =====

        private void Drive()
        {
            double now = EditorApplication.timeSinceStartup;
            float dt = Mathf.Clamp((float)(now - _lastUpdate), 0f, 0.1f);
            _lastUpdate = now;
            if (_rig == null) return;
            // つかんでいる間は点検を待つ（1回に0.1秒ほどかかる）。手が止まってから測り直す
            if (_samplesDirty && _drag == null && now - _changedAt > 0.2) { Measure(); Repaint(); }
            if (!_playing) return;
            _time = _form.Advance(_time, dt * _speed);   // テンポ込みで流れる
            if (_time > PitchingForm.EndTime) _time = PitchingForm.StartTime;
            Repaint();
        }

        /// <summary>フォームが変わった。点検は手が止まってから。</summary>
        private void MarkChanged()
        {
            _samplesDirty = true;
            _changedAt = EditorApplication.timeSinceStartup;
        }

        /// <summary>土台とフォームを頭から終わりまで動かして、通り道・点検・球を離す形を測り直す。</summary>
        internal void Measure()
        {
            _samplesDirty = false;
            _baseSamples = _rig.SamplePitchingForm(new PitchingForm { Sidearm = _form.Sidearm });
            _formSamples = Changed ? _rig.SamplePitchingForm(_form) : _baseSamples;
            if (_baseSamples.Count == 0) return;
            _rubber = _baseSamples[0].PivotFoot;
            _rubber.y = _rig.StageRoot.position.y;
            _landing = PitchingFormChecks.LandingTime(_baseSamples);
            _findings = Changed ? PitchingFormChecks.Run(_formSamples, _baseSamples, ReleaseAt, _rig.UsualBallReleaseClipTime) : new List<PitchingFormChecks.Finding>();
            _release = PitchingFormChecks.MeasureRelease(_formSamples, ReleaseAt, _rig.PitcherFrame, _rubber);
            _baseRelease = PitchingFormChecks.MeasureRelease(_baseSamples, _rig.UsualBallReleaseClipTime, _rig.PitcherFrame, _rubber);
        }

        internal IReadOnlyList<PitchingFormChecks.Finding> Findings => _findings;

        // ===== 画面 =====

        private void OnGUI()
        {
            if (!EnsureRig())
            {
                EditorGUILayout.HelpBox(EditorApplication.isPlaying ? "Play を止めると使えます" : "投手の素材が読めないため開けません", MessageType.Warning);
                return;
            }
            // 押した相手の番号は、つまみの数（選んだ場所で変わる）に左右されないよう先頭で決める。途中で決めると引っぱりが切れる
            _stageId = GUIUtility.GetControlID(FocusType.Passive);
            _timelineId = GUIUtility.GetControlID(FocusType.Passive);
            HandleKeys();
            DrawToolbar();
            float timelineH = TimelineHeight, top = EditorStyles.toolbar.fixedHeight + 2f;
            float areaH = position.height - top - timelineH - 6f, areaW = position.width - PanelWidth - 12f;
            float w = areaW, h = Mathf.Min(areaH, areaW * 0.75f);
            DrawStage(new Rect(4f, top, w, h));
            GUILayout.BeginArea(new Rect(position.width - PanelWidth - 4f, top, PanelWidth, areaH));
            DrawPanel();
            GUILayout.EndArea();
            DrawTimeline(new Rect(4f, position.height - timelineH - 2f, position.width - 8f, timelineH));
        }

        private void HandleKeys()
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown || EditorGUIUtility.editingTextField) return;
            switch (e.keyCode)
            {
                case KeyCode.Space: TogglePlay(); break;
                case KeyCode.LeftArrow: StepFrames(e.shift ? -6 : -1); break;
                case KeyCode.RightArrow: StepFrames(e.shift ? 6 : 1); break;
                case KeyCode.K: InsertKey(); break;
                case KeyCode.Delete: case KeyCode.Backspace: DeleteKey(); break;
                case KeyCode.S when e.command || e.control: SaveChanges(); break;
                default: return;
            }
            e.Use();
            Repaint();
        }

        private void TogglePlay()
        {
            _playing = !_playing;
            _lastUpdate = EditorApplication.timeSinceStartup;
            if (!_playing) SeekTo(_time);
        }

        /// <summary>このフォームが球を離す時刻[収録の秒]。</summary>
        private float ReleaseAt => _rig.UsualBallReleaseClipTime + _form.ReleaseShift;

        /// <summary>土台から何か変えているか。</summary>
        private bool Changed => _form.HasKeys || _form.ReleaseShift != 0f;

        /// <summary>球を離す時刻を変える（収録の秒で渡す）。</summary>
        internal void SetRelease(float clipTime)
        {
            float shift = Mathf.Round((clipTime - _rig.UsualBallReleaseClipTime) * 200f) / 200f;
            shift = Mathf.Clamp(shift, PitchingForm.MinReleaseShift, PitchingForm.MaxReleaseShift);
            if (shift != _form.ReleaseShift) Edit("球を離す時刻", () => _form.ReleaseShift = shift);
        }

        /// <summary>1/60秒のコマを送る・戻す。</summary>
        internal void StepFrames(int frames) => SeekTo(_time + frames / 60f);

        /// <summary>時刻を合わせる。コマの刻みにそろえるが、球を離す瞬間（刻みの間にある）だけはちょうどに合わせる。</summary>
        internal void SeekTo(float t)
        {
            _playing = false;
            float release = _rig != null ? ReleaseAt : -1f;
            _time = Mathf.Abs(t - release) < PitchingForm.MinGap * 0.5f ? release : PitchingForm.Snap(t);
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                string shown = _form.Name.Length > 0 ? _form.Name : "（まだ保存していない）";
                if (GUILayout.Button("フォーム: " + shown + (hasUnsavedChanges ? " *" : ""), EditorStyles.toolbarDropDown, GUILayout.MinWidth(200f))) OpenMenu();
                if (GUILayout.Button("新しく作る", EditorStyles.toolbarDropDown)) NewMenu();
                using (new EditorGUI.DisabledScope(!hasUnsavedChanges && _form.Name.Length > 0))
                    if (GUILayout.Button("保存", EditorStyles.toolbarButton)) SaveChanges();
                if (GUILayout.Button("別の名前で保存", EditorStyles.toolbarButton)) SaveAs();
                GUILayout.Space(12f);
                int side = GUILayout.Toolbar(_form.Sidearm ? 1 : 0, new[] { "土台: 上手投げ", "土台: サイドスロー" }, EditorStyles.toolbarButton);
                if (side == 1 != _form.Sidearm) Edit("土台の変更", () => _form.Sidearm = side == 1);
                GUILayout.Space(12f);
                int hand = GUILayout.Toolbar(_left ? 1 : 0, new[] { "右投げ", "左投げ" }, EditorStyles.toolbarButton);
                if (hand == 1 != _left) { _left = hand == 1; _rig.SetHandedness(false, _left); MarkChanged(); }
                GUILayout.Space(12f);
                _ghost = GUILayout.Toggle(_ghost, "土台を薄く重ねる", EditorStyles.toolbarButton);
                _trail = GUILayout.Toggle(_trail, "手の通り道", EditorStyles.toolbarButton);
                GUILayout.FlexibleSpace();
                bool trial = PitchingFormFiles.Trial.Length > 0 && PitchingFormFiles.Trial == _form.Name;
                bool want = GUILayout.Toggle(trial, new GUIContent("試合で試す", "Play して試合に入ると、全員の投手がこの投げ方になる（Unity を閉じるまで）"), EditorStyles.toolbarButton);
                if (want != trial) SetTrial(want);
                if (GUILayout.Button("動画に書き出す", EditorStyles.toolbarButton)) ExportMovie();
            }
        }

        // ===== ファイル =====

        private void OpenMenu()
        {
            var menu = new GenericMenu();
            foreach (var name in PitchingFormFiles.Names())
            {
                var n = name;
                menu.AddItem(new GUIContent(n), n == _form.Name, () => { if (ConfirmDiscard()) Use(PitchingFormFiles.Load(n)); });
            }
            if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("保存したフォームはまだ無い"));
            else if (_form.Name.Length > 0)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("「" + _form.Name + "」を消す"), false, () =>
                {
                    if (!EditorUtility.DisplayDialog("フォームを消す", "「" + _form.Name + "」のファイルを消します。", "消す", "やめる")) return;
                    PitchingFormFiles.Delete(_form.Name);
                    Use(new PitchingForm());
                });
            }
            menu.ShowAsContext();
        }

        private void NewMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("上手投げから"), false, () => { if (ConfirmDiscard()) Use(new PitchingForm()); });
            menu.AddItem(new GUIContent("サイドスローから"), false, () => { if (ConfirmDiscard()) Use(new PitchingForm { Sidearm = true }); });
            menu.ShowAsContext();
        }

        private bool ConfirmDiscard()
        {
            if (!hasUnsavedChanges) return true;
            int a = EditorUtility.DisplayDialogComplex("作りかけのフォーム", saveChangesMessage, "保存する", "やめる", "保存しない");
            if (a == 0) SaveChanges();
            return a == 2 || (a == 0 && !hasUnsavedChanges);
        }

        internal void Use(PitchingForm form)
        {
            if (form == null) return;
            Undo.RecordObject(this, "フォームを開く");
            _form = form;
            hasUnsavedChanges = false;
            MarkChanged();
            Repaint();
        }

        public override void SaveChanges()
        {
            if (_form.Name.Length == 0) { SaveAs(); return; }
            PitchingFormFiles.Save(_form);
            hasUnsavedChanges = false;
        }

        private void SaveAs() => PitchingFormNamePrompt.Ask(_form.Name.Length > 0 ? _form.Name : _form.Sidearm ? "サイドスロー改" : "新しい投げ方", name =>
        {
            _form.Name = PitchingFormFiles.FreeName(name);
            PitchingFormFiles.Save(_form);
            hasUnsavedChanges = false;
            Repaint();
        });

        private void SetTrial(bool on)
        {
            if (on)
            {
                SaveChanges();
                if (_form.Name.Length == 0) return;   // 名前を決めてから
            }
            PitchingFormFiles.Trial = on ? _form.Name : "";
        }

        // ===== 書き換え（元に戻せる） =====

        private void Edit(string what, System.Action change)
        {
            Undo.RecordObject(this, what);
            change();
            hasUnsavedChanges = true;
            MarkChanged();
        }

        internal PitchingFormPose CurrentPose => _form.Evaluate(_part, _time);

        /// <summary>選んでいる場所を、いまの時刻でこのずれにする（キーが無ければ打つ）。</summary>
        internal void SetPose(PitchingFormPart part, PitchingFormPose pose)
        {
            SeekTo(_time);
            _part = part;
            Edit("投球フォーム: " + PartName(part), () =>
            {
                bool first = !(_form.Find(part)?.Keys.Count > 0) && !pose.IsZero;
                _form.SetKey(part, _time, pose);
                if (!first) return;
                // 最初の1つだけだと、投げ始めから終わりまで広く効いてしまう＝前後に土台へ戻るキーを置く（動かしても消してもよい）
                float before = part == PitchingFormPart.Tempo ? TempoFade : FadeIn, after = part == PitchingFormPart.Tempo ? TempoFade : FadeOut;
                if (_time - before > PitchingForm.StartTime) _form.SetKey(part, _time - before, default);
                if (_time + after < PitchingForm.EndTime) _form.SetKey(part, _time + after, default);
            });
        }

        private void InsertKey() => SetPose(_part, CurrentPose);

        private void DeleteKey()
        {
            if (_form.KeyAt(_part, _time) != null) Edit("キーを消す", () => _form.RemoveKey(_part, _time));
        }

        internal static string PartName(PitchingFormPart p) => p switch
        {
            PitchingFormPart.Hips => "腰", PitchingFormPart.Waist => "腰の上", PitchingFormPart.Chest => "胸", PitchingFormPart.Head => "頭",
            PitchingFormPart.ThrowShoulder => "投げる肩", PitchingFormPart.ThrowSwing => "投げる腕の振り", PitchingFormPart.ThrowArm => "投げる手",
            PitchingFormPart.GloveShoulder => "グラブの肩", PitchingFormPart.GloveSwing => "グラブの腕の振り", PitchingFormPart.GloveArm => "グラブの手", PitchingFormPart.PivotLeg => "軸足", PitchingFormPart.StrideLeg => "踏み出す足", _ => "テンポ",
        };

        internal static Color PartColor(PitchingFormPart p) => p switch
        {
            PitchingFormPart.ThrowShoulder or PitchingFormPart.ThrowSwing or PitchingFormPart.ThrowArm => new Color(1f, 0.55f, 0.15f),
            PitchingFormPart.GloveShoulder or PitchingFormPart.GloveSwing or PitchingFormPart.GloveArm => new Color(0.35f, 0.75f, 1f),
            PitchingFormPart.PivotLeg => new Color(0.95f, 0.85f, 0.25f),
            PitchingFormPart.StrideLeg => new Color(0.55f, 0.9f, 0.45f),
            PitchingFormPart.Tempo => new Color(0.85f, 0.6f, 1f),
            _ => Color.white,
        };
    }

    /// <summary>名前を1つ聞く小さな窓。</summary>
    internal sealed class PitchingFormNamePrompt : EditorWindow
    {
        private string _name = "";
        private System.Action<string> _done;

        public static void Ask(string name, System.Action<string> done)
        {
            var w = CreateInstance<PitchingFormNamePrompt>();
            w.titleContent = new GUIContent("フォームの名前");
            w._name = name;
            w._done = done;
            w.minSize = w.maxSize = new Vector2(320f, 84f);
            w.ShowUtility();
        }

        private void OnGUI()
        {
            GUILayout.Space(8f);
            GUI.SetNextControlName("name");
            _name = EditorGUILayout.TextField("名前", _name);
            GUI.FocusControl("name");
            var clean = PitchingFormFiles.CleanName(_name);
            GUILayout.Space(6f);
            using (new EditorGUI.DisabledScope(clean.Length == 0))
                if (GUILayout.Button("保存") || (clean.Length > 0 && Event.current.type == EventType.KeyUp && Event.current.keyCode == KeyCode.Return))
                {
                    Close();
                    _done?.Invoke(clean);
                }
        }
    }
}
