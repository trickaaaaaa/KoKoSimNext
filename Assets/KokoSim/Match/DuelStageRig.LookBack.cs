using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 真後ろへ上がったファウルで、捕手が後ろを振り向く（issue #3675・オーナー指摘 2027-01-02「反応が速すぎるので、後ろを向くくらいに」）。
    /// 球は追わない。打たれて少したってから、顔→体の順に回り、足は片方ずつ踏み替える（体だけ回すと、回転台に乗ったように見える）。絵だけで、判定は変えない。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>打たれてから回り始めるまで・回り切るまで[s]と、体を回す角度[度]（真後ろの少し手前で止め、残りは首で見る）。</summary>
        private const float LbStart = 0.50f, LbSeconds = 0.75f, LbTurnDeg = 150f;
        /// <summary>足の踏み替え（回る間の割合）: 回る側の足 → 反対の足。上げる高さ[m]。</summary>
        private const float LbLeadFrom = 0.04f, LbLeadTo = 0.50f, LbTrailFrom = 0.46f, LbTrailTo = 0.96f, LbLiftM = 0.07f;
        /// <summary>顔が先に回り始める秒・向け切るまでの秒。</summary>
        private const float LbHeadLead = 0.12f, LbHeadSeconds = 0.30f;

        private struct LookBack { public bool On, Feet; public float T0, Side; public Vector2 Root; public Vector3 ToeR, ToeL; public float YawR, YawL; }
        private LookBack _lb;
        private readonly Quaternion[] _lbRaw = new Quaternion[8], _lbShown = new Quaternion[8]; private bool _lbWritten;

        private void PlanLookBack(PlaybackPlay play)
        {
            _lb = default; if (play.BackstopHit is not { } h) return;
            _lb.On = true; _lb.T0 = (float)TimelineBuilder.ContactAt + LbStart; _lb.Side = h.At.X < 0 ? -1f : 1f;   // 球の行った側から回る
        }

        private void EndLookBack() { UndoLookBack(); _lb = default; }

        private static float LbEase(float u) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u));
        private float LbPhase(float t) => Mathf.Clamp01((t - _lb.T0) / LbSeconds);

        /// <summary>捕手の体の向き[度]。回り始めるまでは投手のほうを向いたまま。</summary>
        private bool LookBackYaw(FieldPosition pos, float t, out float yaw)
        {
            yaw = 0f; if (!_lb.On || pos != FieldPosition.Catcher) return false;
            yaw = _lb.Side * LbTurnDeg * LbEase(LbPhase(t)); return true;
        }

        private Transform[] LookBackBones(Actor a)
        {
            var leg = PivotLegs(a); var an = a.Animator;
            return new[] { leg[0], leg[1], leg[2], leg[3], leg[4], leg[5], an.GetBoneTransform(HumanBodyBones.Neck), an.GetBoneTransform(HumanBodyBones.Head) };
        }

        private void UndoLookBack()
        {
            if (!_lbWritten) return; _lbWritten = false; if (_catcher?.Animator == null) return; var b = LookBackBones(_catcher);
            for (int i = 0; i < b.Length; i++) if (b[i] != null && Quaternion.Angle(b[i].localRotation, _lbShown[i]) > 0.02f) return;   // 収録が書き直した
            for (int i = 0; i < b.Length; i++) if (b[i] != null) b[i].localRotation = _lbRaw[i];
        }

        private void PoseLookBack(float t)
        {
            var a = _catcher; if (!_lb.On || a?.Animator == null) return;
            var b = LookBackBones(a); for (int i = 0; i < b.Length; i++) if (b[i] != null) _lbRaw[i] = b[i].localRotation;
            if (!_lb.Feet)
            {   // 踏み替える前の足の場所と向き（構えのまま）を覚える
                _lb.Feet = true; var p = StagePos(a); _lb.Root = new Vector2(p.x, p.z);
                (_lb.ToeR, _lb.YawR) = LbFoot(a, HumanBodyBones.RightFoot, HumanBodyBones.RightToes); (_lb.ToeL, _lb.YawL) = LbFoot(a, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes);
            }
            if (t > _lb.T0)
            {
                float u = LbPhase(t), w = Mathf.Clamp01((t - _lb.T0) / 0.08f); bool right = _lb.Side > 0f;
                LbLeg(a, b[0], b[1], b[2], a.FootFlatR, a.ArchR, _lb.ToeR, _lb.YawR, right ? LbLeadFrom : LbTrailFrom, right ? LbLeadTo : LbTrailTo, u, w);
                LbLeg(a, b[3], b[4], b[5], a.FootFlatL, a.ArchL, _lb.ToeL, _lb.YawL, right ? LbTrailFrom : LbLeadFrom, right ? LbTrailTo : LbLeadTo, u, w);
            }
            float look = LbEase((t - _lb.T0 + LbHeadLead) / LbHeadSeconds);
            if (look > 0f && PlaybackEvaluator.BallAt(_fieldPlay, t) is { } ball)
                TurnHeadTo(a, (_root.transform.TransformPoint(new Vector3((float)ball.X, (float)ball.H, (float)ball.Y)) - b[7].position).normalized, look);
            for (int i = 0; i < b.Length; i++) if (b[i] != null) _lbShown[i] = b[i].localRotation;
            _lbWritten = true;
        }

        private (Vector3 Toe, float Yaw) LbFoot(Actor a, HumanBodyBones foot, HumanBodyBones toes)
        {
            Vector3 f = _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(foot).position), e = _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(toes).position);
            return (new Vector3(e.x, 0f, e.z), Mathf.Atan2(e.x - f.x, e.z - f.z) * Mathf.Rad2Deg);
        }

        /// <summary>片足を、元の場所から「体と同じだけ回した場所」へ1歩で踏み替える。それまでと、そのあとは地面に置いたまま。</summary>
        private void LbLeg(Actor a, Transform upper, Transform lower, Transform foot, Quaternion flat, Vector3 arch, Vector3 toe, float yaw, float from, float to, float u, float weight)
        {
            float k = Mathf.InverseLerp(from, to, u), turn = _lb.Side * LbTurnDeg * LbEase(k); var root = new Vector3(_lb.Root.x, 0f, _lb.Root.y);
            var at = root + Quaternion.Euler(0f, turn, 0f) * (toe - root); at.y = LbLiftM * Mathf.Sin(Mathf.PI * LbEase(k));
            PivotLeg(a, upper, lower, foot, flat, arch, at, yaw + turn, 0f, weight, 1f);
        }

        /// <summary>検査用: 捕手の体の向き[度]・顔の向き（stage）・両足のつま先（stage）。</summary>
        internal (float Yaw, Vector3 Face, Vector3 ToeR, Vector3 ToeL) CatcherLookBackForTest()
        {
            var a = _catcher; var an = a.Animator; Vector3 P(HumanBodyBones b) => _root.transform.InverseTransformPoint(an.GetBoneTransform(b).position);
            return (a.Go.transform.localEulerAngles.y, _root.transform.InverseTransformDirection(an.GetBoneTransform(HumanBodyBones.Head).TransformDirection(a.HeadFwdLocal)), P(HumanBodyBones.RightToes), P(HumanBodyBones.LeftToes));
        }
    }
}
