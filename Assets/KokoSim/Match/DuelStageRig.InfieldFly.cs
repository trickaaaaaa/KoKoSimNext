using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// インフィールドフライの宣告（design-18 §4.5-53・issue #3531）。打球が上がり切ったころに、審判が球を見上げて右手の人差し指を真上へ上げる。
    /// 落下点に近い塁審が先に上げ、ほかの塁審が続く。宣告するか・時刻は engine の判定（<see cref="JudgementKind.InfieldFly"/>）の値＝絵が決めない。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private const float IfLookBefore = 1.0f;                                  // 宣告の何秒前から球を見上げるか
        private const float IfRaiseSeconds = 0.32f, IfLowerSeconds = 0.50f;       // 手を上げ切るまで・下ろし切るまで[s]
        private const float IfFollowSeconds = 0.22f;                              // ほかの塁審が続くまでの間[s]（1人ごと）
        private const float IfHoldAfterDrop = 0.35f;                              // 捕る・落ちる瞬間から、手を下ろし始めるまで[s]

        /// <summary>宣告の時刻と、手を下ろし始める時刻。宣告の無いプレーは NaN。</summary>
        private float _ifCallAt = float.NaN, _ifLowerAt;
        private readonly int[] _ifOrder = new int[3];                             // 塁審ごとの、手を上げる順（0=先）
        private readonly Quaternion[] _ifPosedArm = new Quaternion[3];
        private readonly float[] _ifPosedUp = new float[3];                       // 前に直したときの、手の上がり具合（0〜1）

        private void BuildInfieldFlyCall(PlaybackPlay play)
        {
            _ifCallAt = float.NaN; System.Array.Clear(_ifPosedUp, 0, 3);
            if (play?.Judgements == null) return;
            float end = float.NaN;
            foreach (var j in play.Judgements)
            {
                if (j.Kind == JudgementKind.InfieldFly) _ifCallAt = (float)j.T;
                else if (j.Kind == JudgementKind.Out && float.IsNaN(end)) end = (float)j.T;
            }
            if (float.IsNaN(_ifCallAt)) return;
            if (float.IsNaN(end)) end = _ifCallAt + 1f;
            _ifLowerAt = end + IfHoldAfterDrop;
            var drop = PlaybackEvaluator.BallAt(play, end) is { } b ? new Vector2((float)b.X, (float)b.Y) : Vector2.zero;
            for (int i = 0; i < 3; i++)
            {
                _ifOrder[i] = 0; float d = (BaseUmpireSpot(i) - drop).sqrMagnitude;
                for (int k = 0; k < 3; k++) if (k != i && (BaseUmpireSpot(k) - drop).sqrMagnitude < d) _ifOrder[i]++;
            }
        }

        /// <summary>塁審の顔と右手を、立ち姿の上から直す。骨が前に直した形のままなら何もしない（同じ姿勢に二度当てない）。</summary>
        private void PoseInfieldFlyCall(float t)
        {
            if (float.IsNaN(_ifCallAt) || t < _ifCallAt - IfLookBefore || t > _ifLowerAt + IfLowerSeconds + 0.6f) return;
            var ball = PlaybackEvaluator.BallAt(_fieldPlay, t); if (!ball.HasValue) return;
            for (int i = 0; i < _baseUmps.Length; i++)
            {
                var a = _baseUmps[i]; if (a == null || !a.Enabled || a.Animator == null) continue;
                var an = a.Animator; var arm = an.GetBoneTransform(HumanBodyBones.RightUpperArm); var head = an.GetBoneTransform(HumanBodyBones.Head); if (arm == null || head == null) continue;
                // 上げ始めは、直した形が立ち姿とほとんど同じ＝「もう直した」と取り違えて数コマ止まり、手が一気に跳ぶ（issue #3683 で見つけた）
                if (_ifPosedUp[i] > 0.05f && Mathf.Abs(Quaternion.Dot(arm.localRotation, _ifPosedArm[i])) > 0.9999999f) continue;

                float call = _ifCallAt + _ifOrder[i] * IfFollowSeconds;
                float up = Ease01(call - IfRaiseSeconds, call, t) * (1f - Ease01(_ifLowerAt, _ifLowerAt + IfLowerSeconds, t));
                float look = Ease01(_ifCallAt - IfLookBefore, _ifCallAt - IfLookBefore + 0.5f, t) * (1f - Ease01(_ifLowerAt, _ifLowerAt + IfLowerSeconds, t));
                foreach (var c in _baseCalls) if (c.Ump == i) { float free = 1f - Ease01(c.TStart - 0.25f, c.TStart, t); up *= free; look *= free; }   // 塁の判定が入ったら、そちらの動きに譲る
                var fwd = FaceForward(an, a); var right = Vector3.Cross(Vector3.up, fwd).normalized;
                var at = _root.transform.TransformPoint(new Vector3((float)ball.Value.X, a.GroundY + (float)ball.Value.H, (float)ball.Value.Y));
                FaceToward(a, at - head.position, look, fwd);
                if (up > 0f) { RaiseArm(an, false, fwd, right, up, 1f, 0f); HbHand(an, false, ChPoint, up); }
                _ifPosedArm[i] = arm.localRotation; _ifPosedUp[i] = up;
            }
        }
    }
}
