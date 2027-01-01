using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>1コマぶんの投手の体（世界座標）。通り道の線と、フォームの点検に使う。</summary>
    public sealed class PitchingFormSample
    {
        /// <summary>収録の時刻と、投げ始めてからの実際の時刻[秒]。</summary>
        public float Time, Real;
        public Vector3 Hips, Chest, Neck, Head, ThrowShoulder, ThrowElbow, ThrowHand, GloveShoulder, GloveElbow, GloveHand,
            PivotHip, PivotKnee, PivotFoot, StrideHip, StrideKnee, StrideFoot;
        public PitchingFormReach Reach;
    }

    /// <summary>
    /// 投球フォーム（<see cref="KokoSim.Unity.Match.PitchingForm"/>）を投手へ当てる口。
    /// 当てる場所は投法の補正（<c>FixPitcherArmSlot</c>）の続き＝骨を書き直すたびに必ず通る所。
    /// 試合では <see cref="SetPitcherForm"/> で投手ごとの投げ方を渡す（誰がどれかは <see cref="PitcherForms"/>）。<see cref="SetPitchingForm"/> は開発用のエディターと検査の口。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private PitchingForm _pitchingForm;
        private PitchingFormReach _pitchingFormReach;

        /// <summary>
        /// 【開発用】作りかけのフォームを試合の画面で試すための差し込み口（投球フォームエディターの「試合で試す」）。
        /// エディターだけが入れる＝製品版では常に null。
        /// </summary>
        internal static PitchingForm FormOnTrial;

        internal PitchingForm ActivePitchingForm => _pitchingForm ?? FormOnTrial ?? _pitcherForm;

        private PitchingForm _pitcherForm;
        private (PitcherFormKind Kind, bool RunnersOn)? _pitcherFormOf;

        /// <summary>いまの投手の投げ方が、渡された物と違うか（MatchLive の食い違い検出用）。</summary>
        public bool PitcherFormDiffers(PitcherFormKind kind, bool runnersOn) => _pitcherFormOf != (kind, runnersOn);

        /// <summary>
        /// 投手の投げ方を決める。打席の始まり・継投・走者の出入りで、MatchLive 側から <see cref="SetHandedness"/> と並べて呼ぶ。
        /// 形が変わったときだけ投手をセット姿勢へ戻す＝投げている途中で体が跳ばない（<see cref="SetPitcherSidearm"/> と同じ作法）。
        /// </summary>
        public void SetPitcherForm(PitcherFormKind kind, bool runnersOn)
        {
            if (!Available || !PitcherFormDiffers(kind, runnersOn)) return;
            _pitcherFormOf = (kind, runnersOn);
            var form = PitcherForms.Load(kind, runnersOn);
            if (ReferenceEquals(form, _pitcherForm)) return;
            _pitcherForm = form;
            ResetPitcherToSet();
        }

        /// <summary>投手の投げ方を、収録のままへ戻す（新聞の写真は、収録の時刻と体の場所で構図を決めてある）。</summary>
        private void ClearPitcherForm() { _pitcherForm = null; _pitcherFormOf = null; }

        /// <summary>投手のフォームを差し替える（null＝いつもの投げ方）。次に骨を書き直すところから効く。</summary>
        public void SetPitchingForm(PitchingForm form) => _pitchingForm = form;

        internal float PitcherClipTime => _pitcher != null ? _pitcher.Time : 0f;
        internal bool PitcherMirrored => _pitcher != null && _pitcher.Mirrored;
        internal Camera StageCamera => _camera;

        /// <summary>投手の頭のてっぺんの向き（世界）。</summary>
        internal Vector3 PitcherHeadUp
        {
            get
            {
                var head = _pitcher?.Animator != null ? _pitcher.Animator.GetBoneTransform(HumanBodyBones.Head) : null;
                return head != null ? head.TransformDirection(_pitcher.HeadUpLocal).normalized : Vector3.up;
            }
        }

        /// <summary>球を離す瞬間[収録の秒]。フォームがずらしていればその分だけ動く。</summary>
        internal float BallReleaseClipTime => _cal.BallReleaseClipTime + (ActivePitchingForm?.ReleaseShift ?? 0f);

        /// <summary>フォームでずらす前の、いつもの球を離す瞬間[収録の秒]。</summary>
        internal float UsualBallReleaseClipTime => _cal.BallReleaseClipTime;

        /// <summary>試合の時計の0秒（球が出る瞬間）に投手が居る所[収録の秒]。フォームが無ければ <see cref="ReleaseTime"/>。</summary>
        private float PitcherAnchorTime => ActivePitchingForm?.AnchorTime ?? ReleaseTime;

        /// <summary>
        /// いまの投手が、投げ始めてから球を離すまでの長さ[秒]。フォームのテンポで変わる（無ければ <see cref="WindupSeconds"/>）。
        /// 試合の時計・打者の足上げ・次の球の予約は、必ずこの同じ値を使う（別々に決めると球と投手がずれる）。
        /// </summary>
        public float PitcherWindupSeconds => ActivePitchingForm?.WindupSeconds ?? WindupSeconds;

        /// <summary>球を離してから、フォロースルーが終わるまでの長さ[秒]。</summary>
        public float PitcherFollowSeconds => ActivePitchingForm?.FollowSeconds ?? FollowSeconds;

        /// <summary>
        /// いつもの投げ方より長くかかる分[秒]（短いときは0）。球と球の間に足す＝セットで待つ間を削らない。
        /// </summary>
        public float PitcherExtraSeconds => Mathf.Max(0f, PitcherWindupSeconds + PitcherFollowSeconds - WindupSeconds - FollowSeconds);

        /// <summary>球を離す <paramref name="seconds"/> 秒前に居る所[収録の秒]。</summary>
        private float PitcherClipBeforeRelease(float seconds)
        {
            var form = ActivePitchingForm;
            return form != null && form.ChangesTime ? form.ClipAt(form.WindupSeconds - seconds) : ReleaseTime - seconds;
        }

        /// <summary>投手の1コマで、収録を何秒進めるか（テンポが無ければ渡された秒のまま）。</summary>
        private float PitcherTempoStep(float seconds)
        {
            var form = ActivePitchingForm;
            if (form == null || seconds <= 0f || !form.ChangesTime || _pitcher.Clip != _pitchClip) return seconds;
            return form.Advance(_pitcher.Time, seconds) - _pitcher.Time;
        }

        internal PitchingFormFrame PitcherFrame
            => new PitchingFormFrame(_root.transform.position - PitcherBone(HumanBodyBones.Hips), PitcherMirrored);

        private Vector3 PitcherBone(HumanBodyBones b)
        {
            var t = _pitcher?.Animator != null ? _pitcher.Animator.GetBoneTransform(b) : null;
            return t != null ? t.position : Vector3.zero;
        }

        private void FixPitchingForm()
        {
            var form = ActivePitchingForm;
            _pitchingFormReach = default;
            if (form == null || _pitcher == null || _pitcher.Animator == null || _root == null || _pitcher.Clip != _pitchClip) return;
            _pitchingFormReach = PitchingFormBones.Apply(_pitcher.Animator, form, _pitcher.Time, _root.transform.position,
                _pitcher.Mirrored ? _pitcher.MirrorNode : null);
        }

        /// <summary>
        /// 【開発用】投手を収録の中のこの時刻の姿勢にする。接地・グラブ・首・投法・フォームの補正と球の持ち方を、
        /// 試合でその時刻に効いている強さで当てる＝試合と同じ形になる。少し先へ進むだけなら頭からやり直さない。
        /// </summary>
        internal void PosePitcherAt(float clipTime)
        {
            if (!Available || _pitcher == null || _pitcher.Clip == null) return;
            clipTime = Mathf.Clamp(clipTime, 0f, _pitcher.Clip.length - 0.001f);
            float ahead = clipTime - _pitcher.Time;
            if (_pitcherPosed && ahead >= 0f && ahead <= 0.1f) { EvaluateGraph(_pitcher, ahead); _pitcher.Time = clipTime; }
            else
            {
                // 途中の時刻から頭へ戻すと、巻き戻した後の最初の1回の評価に移動の差分が残り、立ち位置がずれる（実測 最大36cm）。
                // 先に頭（0秒）へ出して差分を使い切ってから、目的の時刻へ出し直す
                if (_pitcher.Time > 0f) SeekActor(_pitcher, 0f);
                SeekActor(_pitcher, clipTime);
            }
            _pitcherPosed = true;
            _pitcher.Holding = true;   // Tick では進めない
            _cutCountdown = -1f;
            GroundFix(_pitcher);
            _setHeadW = clipTime <= PitcherAnchorTime ? 1f : Mathf.Clamp01(1f - (clipTime - PitcherAnchorTime) / PostReleaseReturnSeconds);
            _headLookW = PitcherAtSet ? 0f : 1f;
            _setGloveW = PitcherAtSet ? 1f : Mathf.Clamp01(1f - (clipTime - DeliveryStartTime) / CrossfadeSeconds);
            FixPitcherPoseFixes();
            if (clipTime <= BallReleaseClipTime) HoldBallInHand();
            else if (_ball != null) _ball.SetActive(false);
        }

        private bool _pitcherPosed;

        /// <summary>
        /// 【開発用】投球を頭から終わりまで動かして、体の通り道を採る（<paramref name="step"/> は実際の秒＝テンポ込み）。
        /// 終わったら元の時刻の姿勢へ戻す。
        /// </summary>
        internal List<PitchingFormSample> SamplePitchingForm(PitchingForm form, float step = 1f / 60f)
        {
            var list = new List<PitchingFormSample>();
            if (!Available || _pitcher == null) return list;
            var keep = _pitchingForm;
            float at = _pitcher.Time;
            _pitchingForm = form;
            _pitcherPosed = false;
            for (int i = 0; ; i++)
            {
                float t = form != null ? form.ClipAt(step * i) : PitchingForm.StartTime + step * i;
                if (t > PitchingForm.EndTime + 1e-4f) break;
                PosePitcherAt(t);
                list.Add(new PitchingFormSample
                {
                    Time = t, Real = step * i, Reach = _pitchingFormReach, Hips = PitcherBone(HumanBodyBones.Hips), Chest = PitcherBone(HumanBodyBones.Chest),
                    Neck = PitcherBone(HumanBodyBones.Neck), Head = PitcherBone(HumanBodyBones.Head),
                    ThrowShoulder = PitcherBone(HumanBodyBones.RightUpperArm), ThrowElbow = PitcherBone(HumanBodyBones.RightLowerArm), ThrowHand = PitcherBone(HumanBodyBones.RightHand),
                    GloveShoulder = PitcherBone(HumanBodyBones.LeftUpperArm), GloveElbow = PitcherBone(HumanBodyBones.LeftLowerArm), GloveHand = PitcherBone(HumanBodyBones.LeftHand),
                    PivotHip = PitcherBone(HumanBodyBones.RightUpperLeg), PivotKnee = PitcherBone(HumanBodyBones.RightLowerLeg), PivotFoot = PitcherBone(HumanBodyBones.RightFoot),
                    StrideHip = PitcherBone(HumanBodyBones.LeftUpperLeg), StrideKnee = PitcherBone(HumanBodyBones.LeftLowerLeg), StrideFoot = PitcherBone(HumanBodyBones.LeftFoot),
                });
            }
            _pitchingForm = keep;
            _pitcherPosed = false;
            PosePitcherAt(at);
            return list;
        }
    }
}
