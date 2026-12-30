using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 夏に負けた瞬間の場面（2026-12-30 オーナー依頼・試作）。3年生にとって最後の試合の終わり。
    ///
    /// <para>① 立ち尽くす自校の選手を手前に、奥で喜ぶ相手校を1枚に収める（喜ぶ側は優勝の場面・サヨナラの場面と同じ物を使う）。
    /// ② 本塁をはさんで両校が並び、帽子を取って礼をする。自校は、相手が頭を上げたあとも少し長く下げている。</para>
    ///
    /// <para>礼の動きは収録に無いので、立ち姿勢の収録に骨の後直しを重ねる。表示だけで、試合の結果には触れない。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>①の長さ[s]。</summary>
        public const float SdLamentSeconds = 4.8f;
        /// <summary>②の長さ[s]（並んで立つ → 礼 → 頭を上げる → 自校の列へ寄る）。</summary>
        public const float SdLineupSeconds = 9.0f;
        /// <summary>②が始まってから礼を始めるまで[s]。</summary>
        public const float SdBowAt = 1.5f;

        private const int SdPerTeam = 10;
        /// <summary>向かい合う列の、本塁の線からの距離[m]・隣との間[m]・先頭の位置[m]。</summary>
        private const float SdLineX = 1.65f, SdGap = 0.82f, SdFirstZ = 0.9f;
        private const float SdBowDown = 0.75f, SdBowHold = 1.15f, SdBowUp = 0.95f, SdOwnExtraHold = 1.5f;

        private bool _sdActive, _sdLined;
        private float _sdT;
        private TeamColors _sdOwn, _sdOpp;
        private Vector2 _sdFocus;
        private float _sdSide;
        private float _sdOwnX = -1f;   // 整列で自校が並ぶ側（ベンチのある側。＋＝一塁側）

        private sealed class SdMember
        {
            public Actor A;
            public bool Own;
            public float Delay, Deg;
            public Transform Cap;
            public Vector3 CapHomeP;
            public Quaternion CapHomeR;
            /// <summary>帽子の模型の中心（模型の原点は体の側にある）と、かぶっているときの前・上（どれも模型の座標）。</summary>
            public Vector3 CapCenter;
            public Quaternion CapFrame;
            public bool CapLeft;       // 帽子を左手に持つ
            public bool NearLeft;      // カメラに近いのは左手の側か（泣く腕はこちらを使う＝顔が隠れる）
            public Vector3 HeadFwd, HeadUp;   // 頭の骨から見た、顔の前と上
            public SdGrief Grief;
            public Vector3 PatAt;      // 手を置く相手の背中（ワールド）
        }

        /// <summary>頭を上げたあとの様子: 肩を震わせる・帽子で顔を覆う・隣の背中に手を置く・袖で目をぬぐう。</summary>
        private enum SdGrief { None, Sob, Cover, Pat, Sleeve }

        private readonly List<SdMember> _sdMembers = new List<SdMember>();

        /// <summary>場面を流しているか・始まってからの秒数・見せ終わったか。</summary>
        public bool SummerDefeatActive => _sdActive;
        public float SummerDefeatSeconds => _sdActive ? _sdT : -1f;
        public bool SummerDefeatDone => _sdActive && _sdT >= SdLamentSeconds + SdLineupSeconds;

        /// <summary>
        /// 場面を始める。<paramref name="opponentBench"/>＝相手校のベンチ入りの人数・<paramref name="opponentBench1B"/>＝そのベンチが一塁側か。
        /// 相手の喜びの場面（守って勝った＝マウンドの輪・サヨナラ＝本塁の人だかり）が始まっていなければ、ここで始める。
        /// </summary>
        public bool BeginSummerDefeat(int opponentBench, bool opponentBench1B, TeamColors own, TeamColors opponent)
        {
            if (!Available || _sdActive) return false;
            if (!_woActive && !BeginChampionScene(opponentBench, opponentBench1B)) return false;
            (_sdOwn, _sdOpp) = (own, opponent);
            _sdOwnX = opponentBench1B ? -1f : 1f;
            _sdActive = true;
            _sdLined = false;
            _sdT = 0f;
            var focus = SdFocusActor();
            var p = focus?.Go != null ? StagePos(focus) : new Vector3(-0.9f, 0f, 0f);
            _sdFocus = new Vector2(p.x, p.z);
            _sdSide = p.x < 0f ? -1f : 1f;
            StepDefeatCamera();
            return true;
        }

        /// <summary>
        /// 手前に映す自校の選手。攻めて負けたら打者（打球が飛んだ後なら打者走者）。守って負けたら、本塁の人だかりの前にいる内野手のうち
        /// いちばん近い選手（投手は本塁の後ろへカバーに回っていることがある＝球審の背中越しになる）。
        /// </summary>
        private Actor SdFocusActor()
        {
            if (!_woChampion)
            {
                Actor best = null;
                float near = float.PositiveInfinity;
                foreach (var pos in new[] { FieldPosition.Pitcher, FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.FirstBase, FieldPosition.SecondBase })
                {
                    var a = FielderActor(pos);
                    if (a?.Go == null || !a.Go.activeInHierarchy) continue;
                    var p = StagePos(a);
                    float d = Vector2.Distance(new Vector2(p.x, p.z), WoCenter);
                    if (p.z < 5f || d < 8f || d >= near) continue;
                    (best, near) = (a, d);
                }
                return best ?? _pitcher;
            }
            if (_fieldPlay == null) return _batter;
            return _runnerCast.Count > 0 ? _runnerCast[_runnerCast.Count - 1] : _batter;
        }

        /// <summary>場面を畳んで、役者を対決ビューの形へ戻す。</summary>
        public void EndSummerDefeat()
        {
            if (!_sdActive) return;
            _sdActive = false;
            if (!_sdLined) { EndWalkoffScene(); return; }
            foreach (var m in _sdMembers)
            {
                if (m.Cap != null) { m.Cap.localPosition = m.CapHomeP; m.Cap.localRotation = m.CapHomeR; }
                if (m.A?.Go == null) continue;
                m.A.Go.SetActive(false);
                m.A.Enabled = false;
            }
            _sdMembers.Clear();
            _sdLined = false;
            foreach (var a in _baseUmps) if (a?.Go != null) { a.Go.SetActive(false); a.Enabled = false; }
            foreach (var a in new[] { _pitcher, _catcher, _batter, _umpire })
                if (a?.Go != null) { a.Go.SetActive(true); a.Enabled = true; }
            if (_bat != null) _bat.SetActive(true);
            ClearPreviewFrame();
            ApplyCalibration(_cal);
        }

        /// <summary>場面中の <see cref="Tick"/>。</summary>
        private void TickSummerDefeat(float dt)
        {
            _sdT += dt;
            if (!_sdLined && _sdT >= SdLamentSeconds) SdLineUp();
            if (!_sdLined)
            {
                TickWalkoffScene(dt);
                StepDefeatCamera();
                return;
            }
            bool posed = StepPoseQuantum(dt);
            float t = _sdT - SdLamentSeconds;
            if (posed)   // 刻みが進まないコマにも PoseAdvanced は残っている＝見ないと後直しが二重にかかる
                foreach (var m in _sdMembers)
                    if (m.A.PoseAdvanced) PoseBow(m, t);
            StepLineupCamera(t);
        }

        // ---- ① 立ち尽くす ------------------------------------------------------------------------

        /// <summary>自校の選手の斜め後ろから、その背中越しに喜ぶ相手校を映す。ゆっくり寄る。</summary>
        private void StepDefeatCamera()
        {
            var home = new Vector3(_sdFocus.x, 0f, _sdFocus.y);
            var crowd = new Vector3(WoCenter.x, 0f, WoCenter.y);
            var dir = (crowd - home).normalized;
            var side = Vector3.Cross(Vector3.up, dir) * -_sdSide;
            float u = Mathf.SmoothStep(0f, 1f, _sdT / SdLamentSeconds);
            var cam = home - dir * Mathf.Lerp(4.4f, 3.5f, u) + side * -0.95f + Vector3.up * 1.15f;
            FramePreview(cam, home + dir * 3.2f + side * -0.15f + Vector3.up * 1.12f, Mathf.Lerp(3.1f, 2.8f, u));
        }

        // ---- ② 整列して礼 ------------------------------------------------------------------------

        private void SdLineUp()
        {
            EndWalkoffScene();
            _sdLined = true;
            _sdMembers.Clear();
            HideBall();
            foreach (var a in new[] { _pitcher, _catcher, _batter })
                if (a?.Go != null) { a.Go.SetActive(false); a.Enabled = false; }
            if (_bat != null) _bat.SetActive(false);
            foreach (var r in _runnerCast) if (r?.Go != null) { r.Go.SetActive(false); r.Enabled = false; }
            var stand = LoadClip(WoStandClipName);
            for (int i = 0; i < SdPerTeam * 2 && i < _woPool.Count; i++)
            {
                bool own = i % 2 == 0;
                int row = i / 2;
                var a = _woPool[i];
                a.Go.SetActive(true);
                a.Enabled = true;
                a.HoldAtEnd = false;
                a.Holding = false;
                a.HoldRemaining = 0f;
                a.DefaultEndAt = 0f;
                a.IdleEndAt = 0f;
                var colors = own ? _sdOwn : _sdOpp;
                if (colors != null) Repaint(a, UniformPalette.From(colors));
                SetRootMotion(a, false);
                SetActorClip(a, stand, Mathf.Repeat(i * 0.37f, 1f) * stand.length, 0f);
                a.IdleClip = stand;
                a.Speed = 0.2f;   // ほぼ止まって立つ
                float x = (own ? _sdOwnX : -_sdOwnX) * SdLineX;
                PlaceFielder(a, x, SdFirstZ + row * SdGap, x < 0f ? 90f : -90f);
                var m = new SdMember { A = a, Own = own, Delay = 0.11f * Mathf.Repeat(i * 0.37f, 1f), Deg = 44f + 9f * Mathf.Repeat(i * 0.61f, 1f) };
                // カメラに近い（マウンド寄りの）端から。隣へ伸ばす手は、マウンドの側の手＝三塁側の列なら左手
                if (own) m.Grief = (SdPerTeam - 1 - row) switch { 0 => SdGrief.Cover, 1 => SdGrief.Pat, 3 => SdGrief.Sleeve, _ => SdGrief.Sob };
                m.NearLeft = x < 0f;
                m.CapLeft = m.Grief == SdGrief.Pat ? !m.NearLeft : m.Grief == SdGrief.Cover && m.NearLeft;
                _sdMembers.Add(m);
                StepActor(a, 0.001f);
                FindCap(m);
                PoseBow(m, 0f);
            }
            LineUpUmpires();
            StepLineupCamera(0f);
        }

        private static void FindCap(SdMember m)
        {
            var head = m.A.Animator.GetBoneTransform(HumanBodyBones.Head);
            if (head != null)
            {
                m.HeadFwd = head.InverseTransformDirection(FaceForward(m.A.Animator, m.A));
                m.HeadUp = head.InverseTransformDirection(Vector3.up);
            }
            foreach (var r in m.A.Go.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.name != VendorCapMeshName) continue;
                m.Cap = r.transform;
                m.CapHomeP = r.transform.localPosition;
                m.CapHomeR = r.transform.localRotation;
                var mesh = r.GetComponent<MeshFilter>();
                m.CapCenter = mesh != null && mesh.sharedMesh != null ? mesh.sharedMesh.bounds.center : Vector3.zero;
                var inv = Quaternion.Inverse(r.transform.rotation);
                m.CapFrame = Quaternion.LookRotation(inv * FaceForward(m.A.Animator, m.A), inv * Vector3.up);
            }
        }

        /// <summary>審判4人は、本塁の後ろに並んで両校のほうを向く。</summary>
        private void LineUpUmpires()
        {
            var idle = LoadClip(BaseUmpireIdleClipName);
            if (idle == null) return;
            EnsureFieldCast();
            var crew = new[] { _baseUmps[2], _umpire, _baseUmps[0], _baseUmps[1] };
            for (int i = 0; i < crew.Length; i++)
            {
                var a = crew[i];
                if (a?.Go == null) continue;
                a.Go.SetActive(true);
                a.Enabled = true;
                a.HoldAtEnd = false;
                a.Holding = false;
                a.HoldRemaining = 0f;
                a.DefaultEndAt = 0f;
                a.IdleEndAt = 0f;
                SetRootMotion(a, false);
                SetActorClip(a, idle, 0.3f * i, 0f);
                a.IdleClip = idle;
                a.Speed = 1f;
                PlaceFielder(a, (i - 1.5f) * 0.80f, -1.1f, 0f);
                StepActor(a, 0.001f);
                GroundFix(a);
            }
        }

        /// <summary>礼の深さ（0＝立つ・1＝いちばん深い）。</summary>
        private static float BowAt(float t, bool own, float delay)
        {
            t -= SdBowAt + delay;
            float hold = SdBowHold + (own ? SdOwnExtraHold : 0f);
            if (t <= 0f) return 0f;
            if (t < SdBowDown) return Mathf.SmoothStep(0f, 1f, t / SdBowDown);
            t -= SdBowDown;
            if (t < hold) return 1f;
            return 1f - Mathf.SmoothStep(0f, 1f, (t - hold) / SdBowUp);
        }

        /// <summary>
        /// 気をつけの姿勢から、股関節で上体を倒す。脚はほぼまっすぐのまま、腰が少し後ろへ引けて釣り合う。帽子は右手に持ち、ももの横へ。
        /// </summary>
        private void PoseBow(SdMember m, float t)
        {
            var an = m.A.Animator;
            var fwd = FaceForward(an, m.A);
            var right = Vector3.Cross(Vector3.up, fwd).normalized;
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0;
                var outward = ArmOutward(an, left, right);
                AimArm(an, left, fwd, right, 1f, (Vector3.down + outward * 0.13f + fwd * 0.02f).normalized, (Vector3.down + outward * 0.02f + fwd * 0.10f).normalized, 0f);
            }
            float w = BowAt(t, m.Own, m.Delay), droop = m.Own ? 17f * (1f - w) : 2f;   // 自校は、立っていてもうつむいている
            float g = m.Own ? Mathf.SmoothStep(0f, 1f, (t - (SdBowAt + SdBowDown + SdBowHold + SdOwnExtraHold + SdBowUp * 0.45f) - m.Delay * 4f) / 0.9f) : 0f;
            float sob = g * (m.Grief == SdGrief.Pat ? 0.2f : 1f) * Sobbing(t, m.Delay * 40f);
            if (m.Grief == SdGrief.Cover) droop += 15f * g;
            var hips = an.GetBoneTransform(HumanBodyBones.Hips);
            var legL = an.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            var legR = an.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            float deg = m.Deg * w;
            if (hips != null && legL != null && legR != null && deg > 0.01f)
            {
                var rl = legL.rotation;
                var rr = legR.rotation;
                hips.rotation = Quaternion.AngleAxis(deg * 0.66f, right) * hips.rotation;
                float back = 0.13f * Mathf.Sin(deg * Mathf.Deg2Rad) / 0.7f;
                hips.position -= fwd * back;
                var lean = Quaternion.AngleAxis(-Mathf.Atan(back / 0.88f) * Mathf.Rad2Deg, right);   // 足は元の場所に残す
                legL.rotation = lean * rl;
                legR.rotation = lean * rr;
                foreach (var b in new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot })
                {
                    var f = an.GetBoneTransform(b);
                    if (f != null) f.rotation = Quaternion.Inverse(lean) * f.rotation;
                }
            }
            Bend(HumanBodyBones.Spine, deg * 0.20f);
            Bend(HumanBodyBones.Chest, deg * 0.14f + droop * 0.25f + sob * 3.4f);
            Bend(HumanBodyBones.Neck, deg * 0.10f + droop * 0.7f);
            Bend(HumanBodyBones.Head, deg * 0.10f + droop * 0.8f);
            HbHand(an, false, HandShapes.Protect, 0.55f);
            HbHand(an, true, HandShapes.Protect, 0.25f);
            if (g > 0.001f && m.Grief != SdGrief.Sob) Grieve(m, an, fwd, right, g, sob);
            HoldCap(m, an, fwd, right, m.Grief == SdGrief.Cover ? g : 0f);
            GroundFix(m.A);

            void Bend(HumanBodyBones bone, float d)
            {
                var b = an.GetBoneTransform(bone);
                if (b != null && d > 0.01f) b.rotation = Quaternion.AngleAxis(d, right) * b.rotation;
            }
        }

        /// <summary>しゃくり上げ: 短く震えては、息を継ぐ（−1〜1）。</summary>
        private static float Sobbing(float t, float phase)
        {
            float c = Mathf.Repeat(t + phase, 1.7f);
            return c < 1.0f ? Mathf.Sin(c * Mathf.PI * 2f * 3.4f) * (1f - c) : 0f;
        }

        /// <summary>頭を上げたあとの腕（帽子で顔を覆う・隣の背中に手を置く・袖で目をぬぐう）。</summary>
        private void Grieve(SdMember m, Animator an, Vector3 fwd, Vector3 right, float g, float sob)
        {
            var head = an.GetBoneTransform(HumanBodyBones.Head);
            if (head == null) return;
            Vector3 hf = head.TransformDirection(m.HeadFwd), hu = head.TransformDirection(m.HeadUp), eyes = head.position + hu * 0.10f + hf * 0.10f;
            bool left = m.NearLeft;
            var outward = ArmOutward(an, left, right);
            Vector3 wrist, pole;
            switch (m.Grief)
            {
                case SdGrief.Cover:
                    wrist = eyes + hf * 0.06f - hu * (0.175f + 0.006f * sob) + outward * 0.045f;
                    pole = Vector3.down + outward * 0.45f;
                    break;
                case SdGrief.Sleeve:   // 前腕を目の高さで横に当てる
                    wrist = eyes + hf * 0.035f + outward * (0.055f + 0.02f * Mathf.Sin(_sdT * 5f)) - hu * 0.02f;
                    pole = outward + Vector3.down * 0.35f + fwd * 0.4f;
                    break;
                default:
                    var next = _sdMembers.Find(x => x.Own && x.Grief == SdGrief.Cover);
                    var chest = next?.A?.Animator.GetBoneTransform(HumanBodyBones.Chest);
                    if (chest == null) return;
                    wrist = chest.position + Vector3.up * (0.10f + 0.012f * Mathf.Sin(_sdT * 4.2f)) - fwd * 0.17f - outward * 0.02f;
                    pole = Vector3.down * 0.6f - fwd;
                    break;
            }
            ReachArm(an, left, fwd, right, wrist, pole, g);
            HbHand(an, left, HandShapes.Protect, m.Grief == SdGrief.Pat ? 0.1f : 0.6f);
        }

        /// <summary>手首が <paramref name="wrist"/> に来るように、肘を <paramref name="pole"/> の側へ曲げる。</summary>
        private static void ReachArm(Animator an, bool leftSide, Vector3 fwd, Vector3 right, Vector3 wrist, Vector3 pole, float w)
        {
            var up = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var lo = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var hand = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (up == null || lo == null || hand == null) return;
            float a = Vector3.Distance(up.position, lo.position), b = Vector3.Distance(lo.position, hand.position);
            var to = wrist - up.position;
            float d = Mathf.Clamp(to.magnitude, Mathf.Abs(a - b) + 0.01f, a + b - 0.005f);
            var dir = to.normalized;
            var bend = Vector3.ProjectOnPlane(pole, dir).normalized;
            float cos = Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f);
            var elbow = up.position + dir * (a * cos) + bend * (a * Mathf.Sqrt(1f - cos * cos));
            AimArm(an, leftSide, fwd, right, w, (elbow - up.position).normalized, (up.position + dir * d - elbow).normalized, 0f);
        }

        /// <summary>脱いだ帽子を手に。つばを握り、丸い側を外へ向けて下げる。<paramref name="cover"/>＝1で、顔を覆う向きになる。</summary>
        private static void HoldCap(SdMember m, Animator an, Vector3 fwd, Vector3 right, float cover)
        {
            if (m.Cap == null) return;
            var hand = an.GetBoneTransform(m.CapLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var mid = an.GetBoneTransform(m.CapLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            var lower = an.GetBoneTransform(m.CapLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            if (hand == null || mid == null || lower == null) return;
            var along = (hand.position - lower.position).normalized;   // 礼をしたときも、腕と一緒に傾く
            var outward = ArmOutward(an, m.CapLeft, right);
            var low = Quaternion.LookRotation(-along, Vector3.Slerp(outward, fwd, 0.35f));
            var rot = low;
            var center = mid.position + along * 0.13f + outward * 0.015f;
            var head = an.GetBoneTransform(HumanBodyBones.Head);
            if (cover > 0f && head != null)   // 顔に当てる: 丸い側が外・つばは下
            {
                Vector3 hf = head.TransformDirection(m.HeadFwd), hu = head.TransformDirection(m.HeadUp);
                rot = Quaternion.Slerp(low, Quaternion.LookRotation(-hu, hf), cover);
                center = Vector3.Lerp(center, head.position + hu * 0.075f + hf * 0.150f + outward * 0.02f, cover * cover);
            }
            m.Cap.rotation = rot * Quaternion.Inverse(m.CapFrame);
            m.Cap.position += center - m.Cap.TransformPoint(m.CapCenter);
        }

        /// <summary>マウンドの側から、奥の審判と本塁裏の客席を背に両校の列を見せ、礼のあと、まだ頭を下げている自校の列へ寄る。</summary>
        private void StepLineupCamera(float t)
        {
            float end = SdFirstZ + SdGap * (SdPerTeam - 1), cut = SdBowAt + SdBowDown + SdBowHold + 0.55f;
            if (t < cut)
            {
                float u = Mathf.SmoothStep(0f, 1f, t / cut);
                FramePreview(new Vector3(0f, Mathf.Lerp(2.3f, 2.0f, u), end + Mathf.Lerp(7.2f, 6.0f, u)), new Vector3(0f, 1.25f, end - 3f), Mathf.Lerp(4.6f, 4.0f, u));
                return;
            }
            float k = Mathf.Clamp01((t - cut) / (SdLineupSeconds - cut));
            FramePreview(new Vector3(-_sdOwnX * 2.4f, Mathf.Lerp(1.25f, 1.35f, k), end + Mathf.Lerp(3.1f, 2.5f, k)), new Vector3(_sdOwnX * SdLineX, 1.05f, end - SdGap * 1.4f), Mathf.Lerp(2.5f, 2.2f, k));
        }
    }
}
