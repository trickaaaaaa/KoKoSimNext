using System.Collections.Generic;
using KokoSim.Unity.Match;
using UnityEditor;
using UnityEngine;

namespace KokoSim.EditorTools
{
    /// <summary>左の絵: 投手の3D・つかむ点・手の通り道・カメラ。</summary>
    public sealed partial class PitchingFormEditorWindow
    {
        internal enum Grip { Move, Turn, Swivel }

        /// <summary>絵の上でつかめる点。</summary>
        internal sealed class Handle
        {
            public PitchingFormPart Part;
            public Grip Grip;
            public string Label;
            /// <summary>点を置く骨。Tip が真なら、その骨の先（手の指先・つま先・頭のてっぺん・二の腕の中ほど）。</summary>
            public HumanBodyBones Bone;
            public bool Tip;
            /// <summary>回す中心の骨（Turn）／肩・股（Swivel）。</summary>
            public HumanBodyBones Pivot;
            /// <summary>手首・足首（Swivel のときの、線のもう一方の端）。</summary>
            public HumanBodyBones End;
        }

        internal static readonly Handle[] Handles3D =
        {
            new Handle { Part = PitchingFormPart.Hips, Grip = Grip.Move, Label = "腰の位置（Shift で回す）", Bone = HumanBodyBones.Hips },
            new Handle { Part = PitchingFormPart.Waist, Grip = Grip.Turn, Label = "腰の上の傾き", Bone = HumanBodyBones.Chest, Pivot = HumanBodyBones.Spine },
            new Handle { Part = PitchingFormPart.Chest, Grip = Grip.Turn, Label = "胸の傾き", Bone = HumanBodyBones.Neck, Pivot = HumanBodyBones.Chest },
            new Handle { Part = PitchingFormPart.Head, Grip = Grip.Turn, Label = "頭の傾き", Bone = HumanBodyBones.Head, Tip = true, Pivot = HumanBodyBones.Head },
            new Handle { Part = PitchingFormPart.ThrowShoulder, Grip = Grip.Turn, Label = "投げる肩", Bone = HumanBodyBones.RightUpperArm, Pivot = HumanBodyBones.RightShoulder },
            new Handle { Part = PitchingFormPart.ThrowSwing, Grip = Grip.Turn, Label = "投げる腕全体を振る", Bone = HumanBodyBones.RightUpperArm, Tip = true, Pivot = HumanBodyBones.RightUpperArm },
            new Handle { Part = PitchingFormPart.ThrowArm, Grip = Grip.Swivel, Label = "投げるひじ", Bone = HumanBodyBones.RightLowerArm, Pivot = HumanBodyBones.RightUpperArm, End = HumanBodyBones.RightHand },
            new Handle { Part = PitchingFormPart.ThrowArm, Grip = Grip.Move, Label = "投げる手の位置", Bone = HumanBodyBones.RightHand },
            new Handle { Part = PitchingFormPart.ThrowArm, Grip = Grip.Turn, Label = "投げる手首", Bone = HumanBodyBones.RightHand, Tip = true, Pivot = HumanBodyBones.RightHand },
            new Handle { Part = PitchingFormPart.GloveShoulder, Grip = Grip.Turn, Label = "グラブの肩", Bone = HumanBodyBones.LeftUpperArm, Pivot = HumanBodyBones.LeftShoulder },
            new Handle { Part = PitchingFormPart.GloveSwing, Grip = Grip.Turn, Label = "グラブの腕全体を振る", Bone = HumanBodyBones.LeftUpperArm, Tip = true, Pivot = HumanBodyBones.LeftUpperArm },
            new Handle { Part = PitchingFormPart.GloveArm, Grip = Grip.Swivel, Label = "グラブのひじ", Bone = HumanBodyBones.LeftLowerArm, Pivot = HumanBodyBones.LeftUpperArm, End = HumanBodyBones.LeftHand },
            new Handle { Part = PitchingFormPart.GloveArm, Grip = Grip.Move, Label = "グラブの手の位置", Bone = HumanBodyBones.LeftHand },
            new Handle { Part = PitchingFormPart.GloveArm, Grip = Grip.Turn, Label = "グラブの手首", Bone = HumanBodyBones.LeftHand, Tip = true, Pivot = HumanBodyBones.LeftHand },
            new Handle { Part = PitchingFormPart.PivotLeg, Grip = Grip.Swivel, Label = "軸足のひざ", Bone = HumanBodyBones.RightLowerLeg, Pivot = HumanBodyBones.RightUpperLeg, End = HumanBodyBones.RightFoot },
            new Handle { Part = PitchingFormPart.PivotLeg, Grip = Grip.Move, Label = "軸足の位置", Bone = HumanBodyBones.RightFoot },
            new Handle { Part = PitchingFormPart.PivotLeg, Grip = Grip.Turn, Label = "軸足のつま先", Bone = HumanBodyBones.RightFoot, Tip = true, Pivot = HumanBodyBones.RightFoot },
            new Handle { Part = PitchingFormPart.StrideLeg, Grip = Grip.Swivel, Label = "踏み出す足のひざ", Bone = HumanBodyBones.LeftLowerLeg, Pivot = HumanBodyBones.LeftUpperLeg, End = HumanBodyBones.LeftFoot },
            new Handle { Part = PitchingFormPart.StrideLeg, Grip = Grip.Move, Label = "踏み出す足の位置", Bone = HumanBodyBones.LeftFoot },
            new Handle { Part = PitchingFormPart.StrideLeg, Grip = Grip.Turn, Label = "踏み出す足のつま先", Bone = HumanBodyBones.LeftFoot, Tip = true, Pivot = HumanBodyBones.LeftFoot },
        };

        /// <summary>つかんだ瞬間の形。ここからの差で毎回計算し直す＝少しずつ足して狂わない。</summary>
        private sealed class DragState
        {
            public Handle Handle;
            public PitchingFormPose Pose;
            public Vector3 Dot, Pivot, End;
            public PitchingFormFrame Frame;
            public Vector2 Mouse;
        }

        private DragState _drag;
        private Handle _hover;
        private Rect _stage;

        private void DrawStage(Rect r)
        {
            _stage = r;
            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                RenderStage(r);
                if (_ghost && Changed && _ghostRt != null)
                {
                    GUI.DrawTexture(r, _rig.Target, ScaleMode.StretchToFill, false);
                    var c = GUI.color; GUI.color = new Color(1f, 1f, 1f, 0.35f);
                    GUI.DrawTexture(r, _ghostRt, ScaleMode.StretchToFill, true);
                    GUI.color = c;
                }
                else if (_rig.Target != null) GUI.DrawTexture(r, _rig.Target, ScaleMode.StretchToFill, false);
                GUI.BeginClip(r, -r.position, Vector2.zero, false);   // 絵の外へは描かない（座標は窓のまま）
                DrawTrails();
                if (!_playing) DrawHandles();
                GUI.EndClip();
            }
            DrawViewButtons(new Rect(r.x + 6f, r.y + 6f, 460f, 22f));
            HandleMouse(r);
        }

        private void RenderStage(Rect r)
        {
            float px = EditorGUIUtility.pixelsPerPoint;
            _rig.EnsureSize(Mathf.RoundToInt(r.width * px), Mathf.RoundToInt(r.height * px));
            AimCamera();
            if (_ghost && Changed)
            {
                _rig.SetPitchingForm(new PitchingForm { Sidearm = _form.Sidearm });
                _rig.PosePitcherAt(_time);
                _rig.RenderNow();
                var t = _rig.Target;
                if (_ghostRt == null || _ghostRt.width != t.width || _ghostRt.height != t.height)
                {
                    if (_ghostRt != null) { _ghostRt.Release(); DestroyImmediate(_ghostRt); }
                    _ghostRt = new RenderTexture(t.descriptor) { hideFlags = HideFlags.HideAndDontSave };
                }
                Graphics.CopyTexture(t, _ghostRt);
            }
            PoseNow();
            _rig.RenderNow();
        }

        /// <summary>いまの時刻・いまのフォームの姿勢にする。</summary>
        internal void PoseNow()
        {
            _rig.SetPitchingForm(_form);
            _rig.PosePitcherAt(_time);
        }

        // ===== カメラ =====

        private static readonly (string Name, float Yaw, float Pitch)[] Views =
        {
            ("捕手から", 0f, 3f), ("三塁側", 90f, 4f), ("一塁側", -90f, 4f), ("センターから", 180f, 6f), ("真上", 0f, 89f),
        };

        private void DrawViewButtons(Rect r)
        {
            float w = r.width / (Views.Length + 1);
            for (int i = 0; i <= Views.Length; i++)
            {
                bool game = i == Views.Length;
                bool on = game ? _gameView : !_gameView && Mathf.Approximately(_yaw, Views[i].Yaw) && Mathf.Approximately(_pitch, Views[i].Pitch);
                if (!GUI.Toggle(new Rect(r.x + w * i, r.y, w, r.height), on, game ? "試合の画角" : Views[i].Name, EditorStyles.miniButton) || on) continue;
                SetView(game ? -1 : i);
            }
        }

        /// <summary>カメラを決まった向きへ（-1＝試合の画角）。</summary>
        internal void SetView(int index)
        {
            _gameView = index < 0;
            if (_gameView) return;
            _yaw = Views[index].Yaw; _pitch = Views[index].Pitch; _pan = Vector3.zero; _height = 2.5f;
        }

        private void AimCamera()
        {
            if (_gameView)
            {
                _rig.ClearPreviewFrame();
                _rig.ApplyCalibration(DuelStageRig.CalibrationOverride ?? DuelCalibration.Default);
                return;
            }
            // 注視点は投手板の少し前に固定する＝投手を追いかけて背景が流れると、踏み込みの大きさが見えない
            var look = new Vector3(0f, 1.05f, _rubber.z - 0.55f) + _pan;
            // 0度＝本塁の側・90度＝三塁側。世界の本塁は -z、三塁は -x
            var dir = Quaternion.Euler(0f, _yaw, 0f) * Vector3.back;
            dir = Vector3.Slerp(dir, Vector3.up, Mathf.Clamp(_pitch, -20f, 89f) / 90f);
            _rig.FramePreview(look + dir * 9f, look, _height);
        }

        internal Vector2 ToGui(Vector3 world)
        {
            var v = _rig.StageCamera.WorldToViewportPoint(world);
            return new Vector2(_stage.x + v.x * _stage.width, _stage.y + (1f - v.y) * _stage.height);
        }

        /// <summary>画面の動きを、その点の奥行きでの世界の動きに直す。</summary>
        private Vector3 WorldDelta(Vector3 at, Vector2 from, Vector2 to)
        {
            var cam = _rig.StageCamera;
            float depth = cam.WorldToViewportPoint(at).z;
            return Point(to) - Point(from);

            Vector3 Point(Vector2 p) => cam.ViewportToWorldPoint(new Vector3((p.x - _stage.x) / _stage.width, 1f - (p.y - _stage.y) / _stage.height, depth));
        }

        // ===== つかむ点 =====

        private Vector3 BonePos(HumanBodyBones b) => BonePos(_rig, b);

        private static Vector3 BonePos(DuelStageRig rig, HumanBodyBones b)
        {
            var t = rig.PitcherAnimator.GetBoneTransform(b);
            return t != null ? t.position : Vector3.zero;
        }

        /// <summary>つかむ点の場所（世界座標）。</summary>
        internal static Vector3 DotOf(DuelStageRig rig, Handle h)
        {
            var p = BonePos(rig, h.Bone);
            if (!h.Tip) return p;
            return h.Bone switch
            {
                HumanBodyBones.Head => p + rig.PitcherHeadUp * 0.24f,
                HumanBodyBones.RightUpperArm => Vector3.Lerp(p, BonePos(rig, HumanBodyBones.RightLowerArm), 0.55f),
                HumanBodyBones.LeftUpperArm => Vector3.Lerp(p, BonePos(rig, HumanBodyBones.LeftLowerArm), 0.55f),
                HumanBodyBones.RightHand => Beyond(HumanBodyBones.RightMiddleProximal, 0.19f),
                HumanBodyBones.LeftHand => Beyond(HumanBodyBones.LeftMiddleProximal, 0.19f),
                HumanBodyBones.RightFoot => Beyond(HumanBodyBones.RightToes, 0.24f),
                _ => Beyond(HumanBodyBones.LeftToes, 0.24f),
            };

            Vector3 Beyond(HumanBodyBones toward, float meters) => p + (BonePos(rig, toward) - p).normalized * meters;
        }

        private void DrawHandles()
        {
            foreach (var h in Handles3D)
            {
                bool selected = h.Part == _part, hot = h == _hover || h == _drag?.Handle;
                var p = ToGui(DotOf(_rig, h));
                float size = h.Grip == Grip.Move ? 8f : 6f;
                if (hot) size += 2f;
                var c = PartColor(h.Part);
                c.a = selected || hot ? 1f : 0.55f;
                UnityEditor.Handles.color = new Color(0f, 0f, 0f, c.a);
                Dot(h.Grip, p, size + 1.8f);
                UnityEditor.Handles.color = c;
                Dot(h.Grip, p, size);
                if (!hot) continue;
                var text = new GUIContent(h.Label);
                var s = EditorStyles.whiteLabel.CalcSize(text);
                var box = new Rect(p.x + 14f, p.y - 10f, s.x + 8f, 20f);
                EditorGUI.DrawRect(box, new Color(0f, 0f, 0f, 0.75f));
                GUI.Label(new Rect(box.x + 4f, box.y + 1f, s.x, 18f), text, EditorStyles.whiteLabel);
            }

            // 丸＝位置・ひし形＝傾き・四角＝ひじとひざの向き
            static void Dot(Grip grip, Vector2 p, float r)
            {
                if (grip == Grip.Move) { UnityEditor.Handles.DrawSolidDisc(p, Vector3.forward, r); return; }
                float d = grip == Grip.Turn ? r * 1.25f : r * 0.9f;
                var v = grip == Grip.Turn
                    ? new Vector3[] { p + new Vector2(0f, -d), p + new Vector2(d, 0f), p + new Vector2(0f, d), p + new Vector2(-d, 0f) }
                    : new Vector3[] { p + new Vector2(-d, -d), p + new Vector2(d, -d), p + new Vector2(d, d), p + new Vector2(-d, d) };
                UnityEditor.Handles.DrawAAConvexPolygon(v);
            }
        }

        private Handle HandleAt(Vector2 mouse)
        {
            Handle best = null;
            float near = 15f;
            foreach (var h in Handles3D)
            {
                var p = ToGui(DotOf(_rig, h));
                if (!_stage.Contains(p)) continue;
                float d = Vector2.Distance(p, mouse) - (h.Part == _part ? 3f : 0f);   // 重なったら選んでいる場所を優先
                if (d < near) { near = d; best = h; }
            }
            return best;
        }

        private void DrawTrails()
        {
            if (!_trail || _formSamples.Count == 0) return;
            Line(_baseSamples, new Color(1f, 1f, 1f, 0.55f), 2f);
            if (Changed) Line(_formSamples, PartColor(PitchingFormPart.ThrowArm), 3f);

            void Line(List<PitchingFormSample> s, Color c, float width)
            {
                var pts = new List<Vector3>();
                for (float t = PitchingForm.StartTime; t <= DuelStageRig.ReleaseTime + 0.35f; t += 1f / 240f) pts.Add(ToGui(PitchingFormChecks.PathAt(s, x => x.ThrowHand, t)));
                UnityEditor.Handles.color = c;
                UnityEditor.Handles.DrawAAPolyLine(width, pts.ToArray());
                // 球を離す瞬間
                UnityEditor.Handles.DrawSolidDisc(ToGui(PitchingFormChecks.PathAt(s, x => x.ThrowHand, s == _baseSamples ? _rig.UsualBallReleaseClipTime : ReleaseAt)), Vector3.forward, width + 1.5f);
            }
        }

        private void HandleMouse(Rect r)
        {
            var e = Event.current;
            int id = _stageId;
            switch (e.type)
            {
                case EventType.MouseMove:
                    var over = !_playing && r.Contains(e.mousePosition) ? HandleAt(e.mousePosition) : null;
                    if (over != _hover) { _hover = over; Repaint(); }
                    break;
                case EventType.MouseDown when r.Contains(e.mousePosition):
                    GUI.FocusControl(null);
                    GUIUtility.hotControl = id;
                    if (e.button == 0 && !e.alt && !_playing) BeginDrag(HandleAt(e.mousePosition), e.mousePosition);
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    if (_drag != null) DragTo(e.mousePosition, e.shift);
                    else if (e.button == 2 || (e.button == 1 && e.shift)) { _gameView = false; Pan(e.delta); }
                    else { _gameView = false; _yaw = Mathf.Repeat(_yaw + e.delta.x * 0.4f + 180f, 360f) - 180f; _pitch = Mathf.Clamp(_pitch + e.delta.y * 0.3f, -20f, 89f); }
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    EndDrag();
                    e.Use();
                    break;
                case EventType.ScrollWheel when r.Contains(e.mousePosition):
                    _gameView = false;
                    _height = Mathf.Clamp(_height * (1f + e.delta.y * 0.04f), 0.35f, 8f);
                    e.Use();
                    Repaint();
                    break;
            }
        }

        private void Pan(Vector2 delta)
        {
            var cam = _rig.StageCamera.transform;
            float m = _height / _stage.height;
            _pan += (-cam.right * delta.x + cam.up * delta.y) * m;
        }

        internal void BeginDrag(Handle h, Vector2 mouse)
        {
            if (h == null) return;
            SeekTo(_time);
            PoseNow();
            _part = h.Part;
            _drag = new DragState
            {
                Handle = h, Mouse = mouse, Pose = CurrentPose, Dot = DotOf(_rig, h), Frame = _rig.PitcherFrame,
                Pivot = BonePos(h.Grip == Grip.Move ? h.Bone : h.Pivot), End = h.Grip == Grip.Swivel ? BonePos(h.End) : Vector3.zero,
            };
            Undo.IncrementCurrentGroup();
        }

        private void DragTo(Vector2 mouse, bool twist)
        {
            var d = _drag;
            SetPose(d.Handle.Part, Dragged(d.Handle, d.Pose, d.Frame, d.Dot, d.Pivot, d.End, WorldDelta(d.Dot, d.Mouse, mouse), twist ? (mouse.x - d.Mouse.x) * 0.5f : (float?)null));
        }

        internal void EndDrag() { _drag = null; MarkChanged(); }

        /// <summary>
        /// 点を <paramref name="delta"/>（世界）だけ引っぱったときの、新しいずれ。投手から見た向きで計算する＝左投手でも同じ式。
        /// <paramref name="twistDeg"/> を渡したら、引っぱる代わりに、付け根から点へ向かう線のまわりに回す。
        /// </summary>
        internal static PitchingFormPose Dragged(Handle h, PitchingFormPose pose, PitchingFormFrame frame,
            Vector3 dot, Vector3 pivot, Vector3 end, Vector3 delta, float? twistDeg)
        {
            Vector3 move = frame.ToForm(delta), arm = frame.ToForm(dot - pivot);
            switch (h.Grip)
            {
                case Grip.Move when twistDeg.HasValue && h.Part == PitchingFormPart.Hips:
                    pose.Turn = PitchingFormPose.ToTurn(Quaternion.AngleAxis(-twistDeg.Value, Vector3.up) * PitchingFormPose.ToRotation(pose.Turn));
                    break;
                case Grip.Move:
                    pose.Move += move;
                    break;
                case Grip.Turn:
                    if (arm.sqrMagnitude < 1e-6f) break;
                    var q = twistDeg.HasValue ? Quaternion.AngleAxis(-twistDeg.Value, arm.normalized) : Quaternion.FromToRotation(arm, arm + move);
                    pose.Turn = PitchingFormPose.ToTurn(q * PitchingFormPose.ToRotation(pose.Turn));
                    break;
                case Grip.Swivel:
                    var axis = frame.ToForm(end - pivot).normalized;
                    Vector3 from = Vector3.ProjectOnPlane(arm, axis), to = Vector3.ProjectOnPlane(arm + move, axis);
                    if (from.sqrMagnitude > 1e-6f && to.sqrMagnitude > 1e-6f) pose.Swivel += Vector3.SignedAngle(from, to, axis);
                    pose.Swivel = Mathf.Repeat(pose.Swivel + 180f, 360f) - 180f;
                    break;
            }
            return pose;
        }
    }
}
