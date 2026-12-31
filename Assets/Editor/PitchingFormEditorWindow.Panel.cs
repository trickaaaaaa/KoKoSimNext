using System.Diagnostics;
using System.IO;
using System.Linq;
using KokoSim.Unity.Match;
using UnityEditor;
using UnityEngine;

namespace KokoSim.EditorTools
{
    /// <summary>右のつまみと点検、下の時間の帯、動画の書き出し。</summary>
    public sealed partial class PitchingFormEditorWindow
    {
        private static PitchingFormPose? _copied;
        private Vector2 _panelScroll;

        // ===== 右: つまみと点検 =====

        private static readonly PitchingFormPart[][] PartRows =
        {
            new[] { PitchingFormPart.Head, PitchingFormPart.Chest },
            new[] { PitchingFormPart.Waist, PitchingFormPart.Hips },
            new[] { PitchingFormPart.ThrowShoulder, PitchingFormPart.GloveShoulder },
            new[] { PitchingFormPart.ThrowSwing, PitchingFormPart.GloveSwing },
            new[] { PitchingFormPart.ThrowArm, PitchingFormPart.GloveArm },
            new[] { PitchingFormPart.PivotLeg, PitchingFormPart.StrideLeg },
        };

        internal static bool Moves(PitchingFormPart p) => p is PitchingFormPart.Hips or PitchingFormPart.ThrowArm or PitchingFormPart.GloveArm
            or PitchingFormPart.PivotLeg or PitchingFormPart.StrideLeg;

        internal static bool Swivels(PitchingFormPart p) => Moves(p) && p != PitchingFormPart.Hips;

        private void DrawPanel()
        {
            _panelScroll = EditorGUILayout.BeginScrollView(_panelScroll);
            foreach (var row in PartRows)
                using (new EditorGUILayout.HorizontalScope())
                    foreach (var p in row)
                    {
                        var c = GUI.backgroundColor;
                        if (p == _part) GUI.backgroundColor = Color.Lerp(PartColor(p), Color.white, 0.2f);
                        if (GUILayout.Button(PartName(p) + (_form.Find(p)?.Keys.Count > 0 ? " ●" : ""), GUILayout.Height(24f), GUILayout.Width(PanelWidth * 0.5f - 14f))) _part = p;
                        GUI.backgroundColor = c;
                    }

            GUILayout.Space(6f);
            bool hasKey = _form.KeyAt(_part, _time) != null;
            EditorGUILayout.LabelField(PartName(_part) + "　" + _time.ToString("0.00") + "秒" + (hasKey ? "（キー）" : ""), EditorStyles.boldLabel);
            DrawPose();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("キーを打つ", "K"))) InsertKey();
                using (new EditorGUI.DisabledScope(!hasKey)) if (GUILayout.Button(new GUIContent("キーを消す", "Delete"))) DeleteKey();
                if (GUILayout.Button("土台に戻す")) SetPose(_part, default);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("形をコピー")) _copied = CurrentPose;
                using (new EditorGUI.DisabledScope(_copied == null)) if (GUILayout.Button("貼り付け")) SetPose(_part, _copied.Value);
                using (new EditorGUI.DisabledScope(!(_form.Find(_part)?.Keys.Count > 0)))
                    if (GUILayout.Button("この場所のキーを全部消す")) Edit("キーを全部消す", () => _form.Find(_part).Keys.Clear());
            }

            GUILayout.Space(10f);
            EditorGUILayout.LabelField("球を離す瞬間（かっこは土台）", EditorStyles.boldLabel);
            Number("高さ（地面から）", _release.Height * 100f, _baseRelease.Height * 100f, "cm");
            Number("利き腕側へ", _release.Side * 100f, _baseRelease.Side * 100f, "cm");
            Number("本塁側へ", _release.Forward * 100f, _baseRelease.Forward * 100f, "cm");
            Number("腕の角度（90＝真上）", _release.ArmAngle, _baseRelease.ArmAngle, "度");
            Number("手の速さの山", _release.PeakSpeed, _baseRelease.PeakSpeed, "m/s");
            Number("山の時刻", _release.PeakTime, _baseRelease.PeakTime, "秒", "0.00");

            GUILayout.Space(10f);
            EditorGUILayout.LabelField("点検", EditorStyles.boldLabel);
            if (_samplesDirty) EditorGUILayout.LabelField("測っています…", EditorStyles.miniLabel);
            else if (_findings.Count == 0) EditorGUILayout.LabelField("気になる所は無し");
            else
                foreach (var f in _findings)
                    if (GUILayout.Button(f.Time.ToString("0.00") + "秒　" + f.Text, EditorStyles.helpBox)) SeekTo(f.Time);
            EditorGUILayout.EndScrollView();
        }

        private static void Number(string label, float value, float basis, string unit, string format = "0")
            => EditorGUILayout.LabelField(label, value.ToString(format) + unit + "（" + basis.ToString(format) + "）");

        private void DrawPose()
        {
            var pose = CurrentPose;
            EditorGUI.BeginChangeCheck();
            if (Moves(_part))
            {
                pose.Move.x = Slide("利き腕側へ [cm]", pose.Move.x * 100f, 80f) / 100f;
                pose.Move.y = Slide("上へ [cm]", pose.Move.y * 100f, 80f) / 100f;
                pose.Move.z = Slide("本塁側へ [cm]", pose.Move.z * 100f, 80f) / 100f;
            }
            if (Swivels(_part)) pose.Swivel = Slide(_part is PitchingFormPart.PivotLeg or PitchingFormPart.StrideLeg ? "ひざの向き [度]" : "ひじの向き [度]", pose.Swivel, 180f);
            string end = _part switch
            {
                PitchingFormPart.ThrowArm or PitchingFormPart.GloveArm => "手首を", PitchingFormPart.PivotLeg or PitchingFormPart.StrideLeg => "足首を", _ => "",
            };
            pose.Turn.x = Slide(end + "前へ倒す [度]", pose.Turn.x, 120f);
            pose.Turn.y = Slide(end + "利き腕側へひねる [度]", pose.Turn.y, 120f);
            pose.Turn.z = Slide(end + "利き腕側へ倒す [度]", pose.Turn.z, 120f);
            if (EditorGUI.EndChangeCheck()) SetPose(_part, pose);

            static float Slide(string label, float v, float range) => EditorGUILayout.Slider(label, Mathf.Round(v * 10f) / 10f, -range, range);
        }

        // ===== 下: 時間の帯 =====

        private const float RowH = 14f, RulerH = 28f, LabelW = 104f;
        private static readonly int PartCount = System.Enum.GetValues(typeof(PitchingFormPart)).Length;
        private static float TimelineHeight => 26f + RulerH + RowH * PartCount + 4f;

        private PitchingFormKey _dragKey;
        private PitchingFormPart _dragKeyPart;
        private bool _scrubbing;

        /// <summary>時間の帯の、この場所・この時刻の点（窓の座標）。</summary>
        internal Vector2 TimelinePoint(PitchingFormPart part, float t)
            => new Vector2(_rows.x + (t - PitchingForm.StartTime) / (PitchingForm.EndTime - PitchingForm.StartTime) * _rows.width, _rows.y + RowH * ((int)part + 0.5f));

        private Rect _rows;

        private void DrawTimeline(Rect r)
        {
            GUILayout.BeginArea(new Rect(r.x, r.y, r.width, 24f));
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(_playing ? "停止" : "再生", GUILayout.Width(60f))) TogglePlay();
                if (GUILayout.Button("◀ 1コマ", GUILayout.Width(64f))) StepFrames(-1);
                if (GUILayout.Button("1コマ ▶", GUILayout.Width(64f))) StepFrames(1);
                GUILayout.Label("速さ", GUILayout.Width(28f));
                _speed = EditorGUILayout.Slider(_speed, 0.05f, 1f, GUILayout.Width(170f));
                GUILayout.Space(16f);
                GUILayout.Label(_time.ToString("0.00") + "秒（球を離すまで " + (_rig.BallReleaseClipTime - _time).ToString("0.00") + "秒）");
                GUILayout.FlexibleSpace();
                GUILayout.Label("点を引っぱる＝動かす　Shift＝ひねる　右ドラッグ＝見回す　ホイール＝寄る　Space＝再生　←→＝コマ送り", EditorStyles.miniLabel);
            }
            GUILayout.EndArea();

            var ruler = new Rect(r.x + LabelW, r.y + 26f, r.width - LabelW - 8f, RulerH);
            var rows = _rows = new Rect(ruler.x, ruler.yMax, ruler.width, RowH * PartCount);
            float X(float t) => ruler.x + (t - PitchingForm.StartTime) / (PitchingForm.EndTime - PitchingForm.StartTime) * ruler.width;
            float T(float x) => PitchingForm.StartTime + (x - ruler.x) / ruler.width * (PitchingForm.EndTime - PitchingForm.StartTime);
            var e = Event.current;

            if (e.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(ruler, new Color(0.16f, 0.16f, 0.16f));
                for (int i = Mathf.CeilToInt(PitchingForm.StartTime * 10f); i <= PitchingForm.EndTime * 10f; i++)
                {
                    float x = X(i / 10f);
                    EditorGUI.DrawRect(new Rect(x, ruler.yMax - (i % 5 == 0 ? 8f : 4f), 1f, i % 5 == 0 ? 8f : 4f), Color.gray);
                    if (i % 5 == 0) GUI.Label(new Rect(x + 2f, ruler.y - 1f, 40f, 14f), (i / 10f).ToString("0.0"), EditorStyles.miniLabel);
                }
            }
            for (int i = 0; i < PartCount; i++)
            {
                var part = (PitchingFormPart)i;
                var row = new Rect(rows.x, rows.y + RowH * i, rows.width, RowH);
                if (e.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(row, part == _part ? new Color(0.32f, 0.38f, 0.46f) : i % 2 == 0 ? new Color(0.22f, 0.22f, 0.22f) : new Color(0.25f, 0.25f, 0.25f));
                    GUI.Label(new Rect(r.x + 4f, row.y - 1f, LabelW - 6f, RowH + 2f), PartName(part), EditorStyles.miniLabel);
                    foreach (var k in _form.Find(part)?.Keys ?? Enumerable.Empty<PitchingFormKey>())
                    {
                        var c = new Vector2(X(k.Time), row.center.y);
                        float d = Mathf.Abs(k.Time - _time) < 0.004f && part == _part ? 7f : 5f;
                        UnityEditor.Handles.color = PartColor(part);
                        UnityEditor.Handles.DrawAAConvexPolygon(c + new Vector2(0f, -d), c + new Vector2(d, 0f), c + new Vector2(0f, d), c + new Vector2(-d, 0f));
                    }
                }
            }
            if (e.type == EventType.Repaint)
            {
                Mark(_landing, "足が着く", new Color(0.55f, 0.9f, 0.45f), false);
                Mark(_rig.BallReleaseClipTime, "球を離す", new Color(1f, 0.55f, 0.15f), true);
                foreach (var f in _findings) EditorGUI.DrawRect(new Rect(X(f.Time) - 1f, ruler.yMax - 5f, 3f, 5f), Color.red);
                EditorGUI.DrawRect(new Rect(X(_time) - 1f, ruler.y, 2f, rows.yMax - ruler.y), Color.white);
            }
            TimelineMouse(ruler, rows, T, X);

            void Mark(float t, string text, Color c, bool rightSide)
            {
                if (t <= PitchingForm.StartTime) return;
                c.a = 0.7f;
                EditorGUI.DrawRect(new Rect(X(t), ruler.y, 1f, rows.yMax - ruler.y), c);
                GUI.Label(new Rect(rightSide ? X(t) + 3f : X(t) - 58f, ruler.y + 10f, 56f, 14f), text, new GUIStyle(EditorStyles.miniLabel) { alignment = rightSide ? TextAnchor.UpperLeft : TextAnchor.UpperRight, normal = { textColor = c } });
            }
        }

        private void TimelineMouse(Rect ruler, Rect rows, System.Func<float, float> timeAt, System.Func<float, float> xAt)
        {
            var e = Event.current;
            int id = _timelineId;
            switch (e.type)
            {
                case EventType.MouseDown when ruler.Contains(e.mousePosition) || rows.Contains(e.mousePosition):
                    GUIUtility.hotControl = id;
                    GUI.FocusControl(null);
                    if (rows.Contains(e.mousePosition))
                    {
                        _part = (PitchingFormPart)Mathf.Clamp((int)((e.mousePosition.y - rows.y) / RowH), 0, PartCount - 1);
                        _dragKey = _form.Find(_part)?.Keys.FirstOrDefault(k => Mathf.Abs(xAt(k.Time) - e.mousePosition.x) < 8f);
                        _dragKeyPart = _part;
                    }
                    if (_dragKey != null) SeekTo(_dragKey.Time);
                    else { _scrubbing = true; SeekTo(timeAt(e.mousePosition.x)); }
                    if (e.clickCount == 2 && _dragKey == null && rows.Contains(e.mousePosition)) InsertKey();
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    if (_dragKey != null)
                    {
                        float t = _dragKey.Time;
                        Edit("キーを動かす", () => t = _form.MoveKey(_dragKeyPart, _dragKey, timeAt(e.mousePosition.x)));
                        SeekTo(t);
                    }
                    else if (_scrubbing) SeekTo(timeAt(e.mousePosition.x));
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    _dragKey = null;
                    _scrubbing = false;
                    e.Use();
                    break;
            }
        }

        // ===== 動画 =====

        private void ExportMovie()
        {
            var path = Export(_form.Name.Length > 0 ? _form.Name : "名前なし", 1280, 960);
            if (path != null) EditorUtility.RevealInFinder(path);
        }

        /// <summary>いまのカメラで、投げ始めから終わりまでを書き出す（30コマ/秒・等速と 1/4 の速さ）。出来た所を返す。</summary>
        internal string Export(string name, int width, int height)
        {
            var dir = "out/pitching-forms/" + PitchingFormFiles.CleanName(name);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir + "/frames");
            const int fps = 120;   // 1/4 の速さでも30コマ/秒になる細かさで撮る
            int count = Mathf.FloorToInt((PitchingForm.EndTime - PitchingForm.StartTime) * fps);
            float keep = _time;
            var tex = (Texture2D)null;
            try
            {
                _rig.EnsureSize(width, height);
                AimCamera();
                _rig.SetPitchingForm(_form);
                for (int i = 0; i <= count; i++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("動画に書き出す", name, i / (float)count)) return null;
                    _rig.PosePitcherAt(PitchingForm.StartTime + i / (float)fps);
                    _rig.RenderNow();
                    var rt = _rig.Target;
                    if (tex == null) tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    var was = RenderTexture.active;
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0f, 0f, rt.width, rt.height), 0, 0);
                    RenderTexture.active = was;
                    File.WriteAllBytes(dir + "/frames/f" + i.ToString("000") + ".jpg", tex.EncodeToJPG(92));
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (tex != null) DestroyImmediate(tex);
                _time = keep;
            }
            var ffmpeg = new[] { "/opt/homebrew/bin/ffmpeg", "/usr/local/bin/ffmpeg", "/usr/bin/ffmpeg" }.FirstOrDefault(File.Exists);
            if (ffmpeg == null) return dir + "/frames/f000.jpg";   // 連番だけ残す
            Encode(ffmpeg, dir, 120, dir + "/normal.mp4");
            Encode(ffmpeg, dir, 30, dir + "/slow.mp4");
            return dir + "/normal.mp4";
        }

        private static void Encode(string ffmpeg, string dir, int inputFps, string output)
        {
            var info = new ProcessStartInfo(ffmpeg,
                $"-v error -y -framerate {inputFps} -i \"{dir}/frames/f%03d.jpg\" -vf \"fps=30,scale=trunc(iw/2)*2:trunc(ih/2)*2\" -pix_fmt yuv420p -movflags +faststart \"{output}\"")
                { UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(info);
            p?.WaitForExit(30000);
        }
    }
}
