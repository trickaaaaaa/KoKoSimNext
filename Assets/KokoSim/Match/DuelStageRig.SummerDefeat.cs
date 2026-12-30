using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 夏に負けた瞬間の場面（2026-12-30 オーナー依頼・試作2）。3年生にとって最後の試合の終わり。
    ///
    /// <para>① 主役（攻めて負けたら打者・守って負けたら前方の内野手）が膝から崩れ落ち、地面を叩いて突っ伏して泣く。仲間が駆け寄って
    /// 背中に手を置く。② ベンチの前で悔しがる仲間たち。相手校の喜びは見せない（ふつうの1勝で優勝のように喜ばせない）。</para>
    ///
    /// <para>崩れる動きは収録に無いので、立ち姿勢の収録に骨の後直しを重ねる。つま先は最初に立っていた所から動かさず、膝が前へ落ちて
    /// 地面に着き、かかとへ腰を下ろす。表示だけで、試合の結果には触れない。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>①の長さ[s]・②の長さ[s]。</summary>
        public const float SdCollapseSeconds = 7.6f, SdBenchSeconds = 4.4f;

        // ①の段取り（場面の頭からの秒）
        private const float SdDropAt = 0.95f, SdKneesDown = 1.45f, SdSitAt = 1.75f, SdSitDone = 2.55f;
        private const float SdPound1 = 3.0f, SdPound2 = 3.5f, SdWeepAt = 3.95f, SdWeepDone = 4.9f;
        private const float SdMateRunAt = 3.0f, SdMateArrive = 5.1f, SdMateDown = 5.85f;

        private bool _sdActive, _sdBench;
        private float _sdT;
        private Vector2 _sdSpot;
        private float _sdYaw;
        private TeamColors _sdOwn;
        private bool _sdOwn1B;
        private DuelActorSnapshot _sdBatterSnap;
        private readonly List<SdMember> _sdMembers = new List<SdMember>();
        /// <summary>主役から見て、カメラを置く側（＋＝右）。</summary>
        private const float SdCamSide = 1f;

        /// <summary>主役・駆け寄る仲間・（ベンチ前の）立ち尽くす・帽子で顔を覆う・背中に手を置く・しゃがみ込む・空を見上げる。</summary>
        private enum SdRole { Hero, Mate, Stand, Cover, Pat, Squat, LookUp }

        private sealed class SdMember
        {
            public Actor A;
            public SdRole Role;
            public float Phase, Yaw;
            public Vector2 From, To;
            public bool Settled;       // 走り終えて、その場の姿勢へ移った
            public Transform Cap;
            public Vector3 CapHomeP, CapCenter;
            public Quaternion CapHomeR, CapFrame;
            public bool CapInHand;
            public Vector3 HeadFwd, HeadUp;   // 頭の骨から見た、顔の前と上
        }

        /// <summary>場面を流しているか・見せ終わったか。</summary>
        public bool SummerDefeatActive => _sdActive;
        public bool SummerDefeatDone => _sdActive && _sdT >= SdCollapseSeconds + SdBenchSeconds;

        /// <summary>場面を始める。<paramref name="ownDefends"/>＝守っていて負けた（サヨナラ）・<paramref name="ownBench1B"/>＝自校のベンチが一塁側か。</summary>
        public bool BeginSummerDefeat(bool ownDefends, bool ownBench1B, TeamColors own)
        {
            if (!Available || _sdActive || !EnsureWalkoffPool()) return false;
            EnsureFieldCast();
            var hero = ownDefends ? SdBeatenFielder() : _batter;
            var p = StagePos(ownDefends ? hero : SdBeatenBatter());
            EndWalkoffScene();
            if (_fieldPlay != null) EndFieldPlay();

            _sdActive = true;
            _sdBench = false;
            _sdT = 0f;
            _sdOwn = own;
            _sdOwn1B = ownBench1B;
            _sdSpot = new Vector2(p.x, p.z);
            for (int n = 1; n <= 3; n++)   // ベースの上で膝をつくと、足や膝がベースにめり込む
                if (Vector2.Distance(_sdSpot, BaseBag(n)) < 1.5f) _sdSpot = BaseBag(n) + (new Vector2(0f, 18.4f) - BaseBag(n)).normalized * 1.9f;
            _sdYaw = YawToward(_sdSpot, ownDefends ? Vector2.zero : new Vector2(0f, 18.4f));   // 打者はマウンドを、野手は本塁を向いて立っている
            _sdBatterSnap = Snapshot(_batter);
            if (!ownDefends && _batter.Mirrored) SetHandedness(false, _pitcher.Mirrored);   // 骨を直に回すので、鏡映の体は使わない
            HideBall();
            foreach (var a in new[] { _pitcher, _catcher, _batter, _umpire }) Hide(a);
            foreach (var kv in _fieldCast) Hide(kv.Value);
            foreach (var r in _runnerCast) Hide(r);

            _sdMembers.Clear();
            AddSd(hero, SdRole.Hero, _sdSpot, _sdSpot, _sdYaw, repaint: false);
            // 仲間は、カメラと反対側の画面の外から走ってくる
            var fwd = Dir(_sdYaw);
            var side = new Vector2(fwd.y, -fwd.x) * SdCamSide;
            AddSd(_woPool[0], SdRole.Mate, _sdSpot - fwd * 0.8f - side * 8.2f, _sdSpot - fwd * 0.12f - side * 0.62f, _sdYaw, repaint: true);
            if (_bat != null) _bat.SetActive(!ownDefends);
            if (!ownDefends) SdLayBat(fwd, side);
            StepCollapseCamera();
            return true;

            static void Hide(Actor a)
            {
                if (a?.Go == null) return;
                a.Go.SetActive(false);
                a.Enabled = false;
            }
        }

        private static Vector2 Dir(float yaw) => new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad));

        /// <summary>打球が飛んだ後なら打者走者、そうでなければ打席の打者（場所だけ使う）。</summary>
        private Actor SdBeatenBatter()
        {
            if (_fieldPlay == null || _runnerCast.Count == 0) return _batter;
            var r = _runnerCast[_runnerCast.Count - 1];
            return r?.Go != null && r.Go.activeInHierarchy ? r : _batter;
        }

        /// <summary>本塁より前にいる内野手のうち、いちばん本塁に近い選手（投手は本塁の後ろへカバーに回っていることがある）。</summary>
        private Actor SdBeatenFielder()
        {
            Actor best = null;
            float near = float.PositiveInfinity;
            foreach (var pos in new[] { FieldPosition.Pitcher, FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.FirstBase, FieldPosition.SecondBase })
            {
                var a = FielderActor(pos);
                if (a?.Go == null || a.Mirrored) continue;
                var p = StagePos(a);
                float d = new Vector2(p.x, p.z).magnitude;
                if (p.z < 8f || d >= near) continue;
                (best, near) = (a, d);
            }
            return best ?? FielderActor(FieldPosition.Shortstop);
        }

        private SdMember AddSd(Actor a, SdRole role, Vector2 from, Vector2 to, float yaw, bool repaint)
        {
            a.Go.SetActive(true);
            a.Enabled = true;
            a.HoldAtEnd = false;
            a.Holding = false;
            a.HoldRemaining = 0f;
            a.HoldSeconds = 0f;
            a.DefaultEndAt = 0f;
            a.IdleEndAt = 0f;
            a.SpeedSwitchAt = -1f;
            if (repaint && _sdOwn != null) Repaint(a, UniformPalette.From(_sdOwn));
            SetRootMotion(a, false);
            var stand = LoadClip(WoStandClipName);
            var m = new SdMember { A = a, Role = role, From = from, To = to, Yaw = yaw, Phase = Mathf.Repeat(_sdMembers.Count * 0.37f, 1f), Settled = role != SdRole.Mate };
            SetActorClip(a, stand, m.Phase * stand.length, 0f);
            a.IdleClip = stand;
            a.Speed = 0.35f;
            PlaceFielder(a, from.x, from.y, yaw);
            StepActor(a, 0.001f);
            GroundFix(a);
            var head = a.Animator.GetBoneTransform(HumanBodyBones.Head);
            m.HeadFwd = head.InverseTransformDirection(FaceForward(a.Animator, a));
            m.HeadUp = head.InverseTransformDirection(Vector3.up);
            FindCap(m);
            _sdMembers.Add(m);
            return m;
        }

        /// <summary>場面を畳んで、役者を対決ビューの形へ戻す。</summary>
        public void EndSummerDefeat()
        {
            if (!_sdActive) return;
            _sdActive = false;
            ClearSdMembers();
            Restore(_batter, _sdBatterSnap);
            foreach (var a in new[] { _pitcher, _catcher, _batter, _umpire })
                if (a?.Go != null) { a.Go.SetActive(true); a.Enabled = true; }
            if (_bat != null) _bat.SetActive(true);
            ClearPreviewFrame();
            ApplyCalibration(_cal);
        }

        private void ClearSdMembers()
        {
            foreach (var m in _sdMembers)
            {
                if (m.Cap != null) { m.Cap.localPosition = m.CapHomeP; m.Cap.localRotation = m.CapHomeR; }
                if (m.A?.Go == null) continue;
                m.A.Go.SetActive(false);
                m.A.Enabled = false;
            }
            _sdMembers.Clear();
        }

        /// <summary>場面中の <see cref="Tick"/>。</summary>
        private void TickSummerDefeat(float dt)
        {
            _sdT += dt;
            if (!_sdBench && _sdT >= SdCollapseSeconds) BeginBench();
            foreach (var m in _sdMembers) if (m.Role == SdRole.Mate) StepMate(m);
            if (StepPoseQuantum(dt))   // 刻みが進まないコマにも PoseAdvanced は残っている＝見ないと後直しが二重にかかる
                foreach (var m in _sdMembers)
                    if (m.A.PoseAdvanced) PoseSd(m);
            if (_sdBench) StepBenchCamera(); else StepCollapseCamera();
        }

        /// <summary>手から離れたバットを、主役のわきの地面へ。</summary>
        private void SdLayBat(Vector2 fwd, Vector2 side)
        {
            if (_bat == null) return;
            var at = _sdSpot + fwd * 0.55f + side * 0.75f;
            var axis = new Vector3(fwd.x * 0.35f + side.x, 0f, fwd.y * 0.35f + side.y).normalized;
            _bat.transform.SetPositionAndRotation(_root.transform.TransformPoint(new Vector3(at.x, GroundBatHeightM, at.y)),
                Quaternion.FromToRotation(Vector3.up, _root.transform.TransformDirection(axis)));
        }

        // ---- ① 崩れ落ちる ------------------------------------------------------------------------

        /// <summary>主役の斜め前の低い所から。崩れるのに合わせてカメラも下がり、ゆっくり寄る。</summary>
        private void StepCollapseCamera()
        {
            var fwd = Dir(_sdYaw);
            var side = new Vector2(fwd.y, -fwd.x) * SdCamSide;
            float low = Mathf.SmoothStep(0f, 1f, (_sdT - SdDropAt) / 1.5f), u = Mathf.SmoothStep(0f, 1f, _sdT / SdCollapseSeconds);
            var at = _sdSpot + fwd * Mathf.Lerp(3.9f, 3.1f, u) + side * Mathf.Lerp(3.1f, 2.7f, u);
            var look = _sdSpot + fwd * 0.25f - side * 0.10f;
            FramePreview(new Vector3(at.x, Mathf.Lerp(1.30f, 0.75f, low), at.y), new Vector3(look.x, Mathf.Lerp(1.02f, 0.62f, low), look.y),
                Mathf.Lerp(2.45f, 1.75f, Mathf.Max(low * 0.8f, u)));
        }

        /// <summary>仲間が駆け寄る。着いたら、その場の姿勢へ。</summary>
        private void StepMate(SdMember m)
        {
            var a = m.A;
            if (m.Settled) return;
            float k = Mathf.Clamp01((_sdT - SdMateRunAt) / (SdMateArrive - SdMateRunAt));
            var p = Vector2.Lerp(m.From, m.To, 1f - Mathf.Pow(1f - k, 1.6f));   // 走ってきて、手前で緩める
            var clip = LoadClip(TimeoutRunClipName);
            if (k > 0f && a.Clip != clip && clip != null)
            {
                CrossfadeActorToClip(a, clip, 0f, 0f, 0.15f);
                a.IdleClip = clip;
            }
            float speed = Vector2.Distance(m.From, m.To) * 1.6f * Mathf.Pow(1f - k, 0.6f) / (SdMateArrive - SdMateRunAt);
            a.Speed = k > 0f ? Mathf.Clamp(speed / TimeoutRunVClip, LocoSpeedMin, LocoSpeedMax) : 0.35f;
            PlaceFielder(a, p.x, p.y, YawToward(m.From, m.To) - TimeoutRunMoveDir);
            if (k < 1f) return;
            m.Settled = true;
            m.Yaw = YawToward(m.To, _sdSpot + Dir(_sdYaw) * 0.25f);
            var stand = LoadClip(WoStandClipName);
            CrossfadeActorToClip(a, stand, 0f, 0f, 0.25f);
            a.IdleClip = stand;
            a.Speed = 0.35f;
            PlaceFielder(a, m.To.x, m.To.y, m.Yaw);
        }

        private static float Ease(float t, float from, float to) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t));

        private void PoseSd(SdMember m)
        {
            if (!m.Settled) return;   // 走っている間は収録のまま
            var an = m.A.Animator;
            var fwd = FaceForward(an, m.A);
            var right = Vector3.Cross(Vector3.up, fwd).normalized;
            switch (m.Role)
            {
                case SdRole.Hero: PoseHero(an, fwd, right, _sdT); break;
                case SdRole.Mate: PoseComfort(an, fwd, right, Ease(_sdT, SdMateArrive + 0.1f, SdMateDown)); break;
                default: PoseBench(m, an, fwd, right, _sdT - SdCollapseSeconds); break;
            }
        }

        /// <summary>立ち尽くす → 膝から落ちる → 地面を2回叩く → 突っ伏して泣く。</summary>
        private void PoseHero(Animator an, Vector3 fwd, Vector3 right, float t)
        {
            float drop = Mathf.Clamp01((t - SdDropAt) / (SdKneesDown - SdDropAt));
            drop *= drop;                                       // 力が抜けて落ちる＝だんだん速く
            float sit = Ease(t, SdSitAt, SdSitDone), weep = Ease(t, SdWeepAt, SdWeepDone);
            float sob = weep * Sobbing(t, 0f);
            float bow = 14f * Ease(t, 0f, SdDropAt) + 10f * drop + 34f * sit + 44f * weep + 2.8f * sob;
            float head = Mathf.Lerp(10f, 34f, Ease(t, 0.1f, SdDropAt)) + 8f * sit;
            Kneel(an, fwd, right, drop, sit, bothKnees: true, bow, head);

            // 腕: 落ちるまでは力なく下げ、手をついて、右のこぶしで叩き、最後は腕に顔をうずめる
            float ground = _root.transform.position.y;
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0;
                var outward = ArmOutward(an, left, right);
                var shoulder = an.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm).position;
                AimArm(an, left, fwd, right, 1f - sit, (Vector3.down + outward * 0.16f + fwd * 0.10f).normalized, (Vector3.down + outward * 0.05f + fwd * 0.22f).normalized, 0f);
                var prop = new Vector3(shoulder.x, ground + 0.075f, shoulder.z) + fwd * 0.16f + outward * 0.04f;
                if (!left) prop += Vector3.up * (0.30f * PoundLift(t));
                var fold = new Vector3(shoulder.x, ground + 0.07f, shoulder.z) + fwd * 0.24f - outward * 0.20f;
                ReachArm(an, left, fwd, right, Vector3.Lerp(prop, fold, weep), Vector3.Slerp(-fwd + outward * 0.6f, outward + Vector3.down * 0.5f, weep), sit);
                HbHand(an, left, HandShapes.Protect, left ? 0.35f + 0.4f * weep : 0.9f);
            }
        }

        /// <summary>こぶしを上げる量（叩く瞬間に0・その直前がいちばん高い）。</summary>
        private static float PoundLift(float t)
        {
            float One(float hit)
            {
                float u = t - (hit - 0.36f);
                if (u <= 0f || t >= hit) return 0f;
                return u < 0.24f ? Mathf.SmoothStep(0f, 1f, u / 0.24f) : 1f - Mathf.Pow((u - 0.24f) / 0.12f, 2f);
            }
            return Mathf.Max(One(SdPound1), One(SdPound2));
        }

        /// <summary>
        /// 膝をつく。つま先は立っていた所に残し、かかとが浮いて膝が前へ落ちる（<paramref name="drop"/>）。そのあと、かかとへ腰を下ろす
        /// （<paramref name="sit"/>）。<paramref name="bothKnees"/>＝false なら、左だけ膝をつき右足は前に立てる。上体は <paramref name="bow"/> 度倒す。
        /// </summary>
        private void Kneel(Animator an, Vector3 fwd, Vector3 right, float drop, float sit, bool bothKnees, float bow, float headDeg)
        {
            const float kneeY = 0.075f;
            var hips = an.GetBoneTransform(HumanBodyBones.Hips);
            float ground = _root.transform.position.y, thigh = 0f;
            var knees = Vector3.zero;
            var stand = Vector3.zero;
            var ankles = new Vector3[2];
            var feet = new Quaternion[2];
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0;
                var (up, lo, foot, toe) = LegBones(an, left);
                float b = Vector3.Distance(lo.position, foot.position);
                thigh = Mathf.Max(thigh, Vector3.Distance(up.position, lo.position));
                stand += up.position * 0.5f;
                if (left || bothKnees)
                {
                    var tip = toe != null ? toe.position : foot.position + fwd * 0.13f + Vector3.down * 0.06f;
                    var turn = Quaternion.AngleAxis(78f * drop, right);
                    ankles[s] = tip + turn * (foot.position - tip);
                    feet[s] = turn * foot.rotation;
                    float h = ankles[s].y - ground - kneeY;
                    knees += (new Vector3(ankles[s].x, ground + kneeY, ankles[s].z) + fwd * Mathf.Sqrt(Mathf.Max(0.01f, b * b - h * h))) * (bothKnees ? 0.5f : 1f);
                }
                else
                {
                    ankles[s] = foot.position + fwd * (0.42f * drop);
                    feet[s] = foot.rotation;
                }
            }
            var upright = new Vector3(knees.x, ground + kneeY + thigh * 0.985f, knees.z);
            if (!bothKnees) upright = Vector3.Lerp(upright, new Vector3(stand.x, upright.y, stand.z) + fwd * 0.30f, 0.5f);
            var seated = upright - fwd * 0.30f + Vector3.down * 0.13f;
            hips.position += Vector3.Lerp(Vector3.Lerp(stand, upright, drop), seated, sit) - stand;
            hips.rotation = Quaternion.AngleAxis(bow * 0.62f, right) * hips.rotation;
            for (int s = 0; s < 2; s++) SolveLeg(an, s == 0, ankles[s], feet[s], fwd);
            Tilt(HumanBodyBones.Spine, bow * 0.22f);
            Tilt(HumanBodyBones.Chest, bow * 0.16f);
            Tilt(HumanBodyBones.Neck, headDeg * 0.5f);
            Tilt(HumanBodyBones.Head, headDeg * 0.5f);

            void Tilt(HumanBodyBones bone, float deg)
            {
                var b = an.GetBoneTransform(bone);
                if (b != null) b.rotation = Quaternion.AngleAxis(deg, right) * b.rotation;
            }
        }

        private static (Transform Up, Transform Lo, Transform Foot, Transform Toe) LegBones(Animator an, bool left) => (
            an.GetBoneTransform(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg),
            an.GetBoneTransform(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg),
            an.GetBoneTransform(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot),
            an.GetBoneTransform(left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes));

        /// <summary>足首が <paramref name="ankle"/> に来るように、膝を前へ曲げる。</summary>
        private static void SolveLeg(Animator an, bool left, Vector3 ankle, Quaternion footRot, Vector3 fwd)
        {
            var (up, lo, foot, _) = LegBones(an, left);
            var knee = TwoBoneJoint(up.position, lo.position, foot.position, ankle, fwd + Vector3.down * 0.15f, out var end);
            RotateBoneWorld(up, lo.position - up.position, knee - up.position);
            RotateBoneWorld(lo, foot.position - lo.position, end - lo.position);
            foot.rotation = footRot;
        }

        /// <summary>
        /// 付け根 <paramref name="a"/>・関節 <paramref name="b"/>・先 <paramref name="c"/> の長さのまま、先を <paramref name="target"/> へ持っていく
        /// ときの関節の場所。<paramref name="pole"/>＝曲げる向き・<paramref name="end"/>＝実際に届く先（遠すぎれば手前）。
        /// </summary>
        private static Vector3 TwoBoneJoint(Vector3 a, Vector3 b, Vector3 c, Vector3 target, Vector3 pole, out Vector3 end)
        {
            float l1 = Vector3.Distance(a, b), l2 = Vector3.Distance(b, c);
            var to = target - a;
            float d = Mathf.Clamp(to.magnitude, Mathf.Abs(l1 - l2) + 0.01f, l1 + l2 - 0.003f);
            var dir = to.normalized;
            float cos = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
            end = a + dir * d;
            return a + dir * (l1 * cos) + Vector3.ProjectOnPlane(pole, dir).normalized * (l1 * Mathf.Sqrt(1f - cos * cos));
        }

        /// <summary>手首が <paramref name="wrist"/> に来るように、肘を <paramref name="pole"/> の側へ曲げる。</summary>
        private static void ReachArm(Animator an, bool left, Vector3 fwd, Vector3 right, Vector3 wrist, Vector3 pole, float w)
        {
            if (w <= 0f) return;
            var up = an.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var lo = an.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var hand = an.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (up == null || lo == null || hand == null) return;
            var elbow = TwoBoneJoint(up.position, lo.position, hand.position, wrist, pole, out var end);
            AimArm(an, left, fwd, right, w, (elbow - up.position).normalized, (end - elbow).normalized, 0f);
        }

        /// <summary>駆け寄った仲間: 片膝をついて、主役の背中に手を置く。</summary>
        private void PoseComfort(Animator an, Vector3 fwd, Vector3 right, float w)
        {
            Kneel(an, fwd, right, w, 0f, bothKnees: false, 8f + 20f * w, 12f + 14f * w);
            var hero = _sdMembers[0].A.Animator.GetBoneTransform(HumanBodyBones.Chest);
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0;
                var outward = ArmOutward(an, left, right);
                AimArm(an, left, fwd, right, 1f, (Vector3.down + outward * 0.18f + fwd * 0.15f).normalized, (Vector3.down * 0.7f + fwd * 0.6f).normalized, 0f);
                HbHand(an, left, HandShapes.Protect, 0.12f);
                if (hero == null) continue;
                var target = hero.position + Vector3.up * (0.135f + 0.012f * Mathf.Sin(_sdT * 4.4f)) + right * (left ? -0.06f : 0.06f) - fwd * (left ? 0.02f : 0.10f);
                ReachArm(an, left, fwd, right, target, outward + Vector3.down * 0.6f, w * (left ? 0.85f : 1f));
            }
        }

        /// <summary>しゃくり上げ: 短く震えては、息を継ぐ（−1〜1）。</summary>
        private static float Sobbing(float t, float phase)
        {
            float c = Mathf.Repeat(t + phase, 1.7f);
            return c < 1.0f ? Mathf.Sin(c * Mathf.PI * 2f * 3.4f) * (1f - c) : 0f;
        }

        // ---- ② ベンチの前 ------------------------------------------------------------------------

        /// <summary>並び（ベンチに沿った位置[m]・前へ出る量[m]・体の向きのずれ[度]）。</summary>
        private static readonly (SdRole Role, float Along, float Out, float Turn)[] SdBenchCast =
        {
            (SdRole.Cover, -1.05f, 0.05f, 6f), (SdRole.Pat, -0.28f, -0.10f, -10f), (SdRole.Squat, 0.70f, 0.35f, 4f),
            (SdRole.LookUp, 1.55f, -0.15f, 10f), (SdRole.Stand, 2.40f, 0.10f, -6f), (SdRole.Stand, -2.00f, -0.15f, 12f), (SdRole.Cover, 3.25f, -0.10f, -8f),
        };

        private void BeginBench()
        {
            ClearSdMembers();
            _sdBench = true;
            if (_bat != null) _bat.SetActive(false);
            var face = SdBenchFace;
            var along = new Vector2(face.y, -face.x);
            for (int i = 0; i < SdBenchCast.Length; i++)
            {
                var c = SdBenchCast[i];
                var at = SdBenchFront + along * c.Along + face * c.Out;
                var m = AddSd(_woPool[i], c.Role, at, at, YawToward(Vector2.zero, face) + c.Turn, repaint: true);
                m.CapInHand = c.Role is SdRole.Cover or SdRole.Pat;
                PoseSd(m);
            }
            StepBenchCamera();
        }

        private Vector2 SdBenchFront => _sdOwn1B ? WoBenchFront1B : new Vector2(-WoBenchFront1B.x, WoBenchFront1B.y);
        /// <summary>ベンチの前の選手が見ている向き（マウンドの少し手前）。</summary>
        private Vector2 SdBenchFace => (new Vector2(0f, 12f) - SdBenchFront).normalized;

        private void StepBenchCamera()
        {
            float u = Mathf.Clamp01((_sdT - SdCollapseSeconds) / SdBenchSeconds);
            var face = SdBenchFace;
            var along = new Vector2(face.y, -face.x);
            var at = SdBenchFront + face * Mathf.Lerp(5.2f, 4.7f, u) + along * Mathf.Lerp(-1.5f, -0.9f, u);
            var look = SdBenchFront + along * Mathf.Lerp(0.02f, 0.10f, u);
            FramePreview(new Vector3(at.x, 1.25f, at.y), new Vector3(look.x, 1.0f, look.y), 2.35f);
        }

        private void PoseBench(SdMember m, Animator an, Vector3 fwd, Vector3 right, float t)
        {
            float sob = Sobbing(t, m.Phase * 1.7f);
            bool squat = m.Role == SdRole.Squat;
            var (bow, head) = m.Role switch
            {
                SdRole.Cover => (12f + 3.0f * sob, 34f),
                SdRole.Pat => (6f, 16f),
                SdRole.LookUp => (-6f, -30f),
                SdRole.Squat => (58f + 2.6f * sob, 34f),
                _ => (7f + 1.6f * sob, 30f),
            };
            Kneel(an, fwd, right, squat ? 1f : 0f, squat ? 1f : 0f, bothKnees: true, bow, head);
            var hb = an.GetBoneTransform(HumanBodyBones.Head);
            Vector3 hf = hb.TransformDirection(m.HeadFwd), hu = hb.TransformDirection(m.HeadUp), eyes = hb.position + hu * 0.10f + hf * 0.10f;
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0;
                var outward = ArmOutward(an, left, right);
                AimArm(an, left, fwd, right, 1f, (Vector3.down + outward * 0.14f + fwd * 0.04f).normalized, (Vector3.down + outward * 0.02f + fwd * 0.14f).normalized, 0f);
                HbHand(an, left, HandShapes.Protect, squat ? 1f : 0.4f);
                if (squat)                          // 膝の上で腕を組み、顔をうずめる
                    ReachArm(an, left, fwd, right, eyes + hf * 0.06f - hu * 0.02f - outward * 0.05f, Vector3.down + outward * 0.5f, 1f);
                else if (m.Role == SdRole.LookUp)   // 両手を腰に当てて空を見る
                    ReachArm(an, left, fwd, right, LegBones(an, left).Up.position + Vector3.up * 0.13f + outward * 0.12f, outward - fwd * 0.4f, 1f);
                else if (m.Role == SdRole.Cover && left)
                    ReachArm(an, true, fwd, right, eyes + hf * 0.06f - hu * 0.175f + outward * 0.045f, Vector3.down + outward * 0.45f, 1f);
            }
            if (m.Role == SdRole.Pat)
            {
                var next = _sdMembers[0].A.Animator.GetBoneTransform(HumanBodyBones.Chest);
                bool left = Vector3.Dot(next.position - hb.position, right) < 0f;
                var outward = ArmOutward(an, left, right);
                ReachArm(an, left, fwd, right, next.position + Vector3.up * (0.10f + 0.012f * Mathf.Sin(_sdT * 4.2f)) - fwd * 0.17f - outward * 0.02f, Vector3.down * 0.6f - fwd, 1f);
                HbHand(an, left, HandShapes.Protect, 0.1f);
                if (m.CapInHand) HoldCap(m, an, !left, fwd, right, 0f);
            }
            else if (m.CapInHand) HoldCap(m, an, true, fwd, right, 1f);
        }

        // ---- 帽子 ----------------------------------------------------------------------------------

        /// <summary>頭の帽子を引く（帽子の模型は原点が体の側にあるので、模型の中心と、かぶっているときの前・上を控える）。</summary>
        private static void FindCap(SdMember m)
        {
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

        /// <summary>脱いだ帽子を手に。つばを握り、丸い側を外へ向けて下げる。<paramref name="cover"/>＝1で、顔に当てる（丸い側が外・つばは下）。</summary>
        private static void HoldCap(SdMember m, Animator an, bool left, Vector3 fwd, Vector3 right, float cover)
        {
            if (m.Cap == null) return;
            var hand = an.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var mid = an.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            var lower = an.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var head = an.GetBoneTransform(HumanBodyBones.Head);
            if (hand == null || mid == null || lower == null || head == null) return;
            var along = (hand.position - lower.position).normalized;
            var outward = ArmOutward(an, left, right);
            Vector3 hf = head.TransformDirection(m.HeadFwd), hu = head.TransformDirection(m.HeadUp);
            var rot = Quaternion.Slerp(Quaternion.LookRotation(-along, Vector3.Slerp(outward, fwd, 0.35f)), Quaternion.LookRotation(-hu, hf), cover);
            var center = Vector3.Lerp(mid.position + along * 0.13f + outward * 0.015f, head.position + hu * 0.075f + hf * 0.150f + outward * 0.02f, cover);
            m.Cap.rotation = rot * Quaternion.Inverse(m.CapFrame);
            m.Cap.position += center - m.Cap.TransformPoint(m.CapCenter);
        }
    }
}
