using KokoSim.Engine.Match.Field;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 走りながら一塁へ投げる（issue #3288）。ボテボテのゴロに突っ込んだ三塁手・遊撃手が、走る勢いのまま捕り、
    /// 走りながら投げる。対象は engine が決めた印（<see cref="KokoSim.Engine.Match.Timeline.Playback.PlaybackPlay.RunningThrowBy"/>）
    /// だけ＝画面側で別の条件を作らない。体の通り道は <see cref="RunningThrowPath"/> が作り直し、ここは芝居を受け持つ:
    /// <list type="bullet">
    /// <item>捕球は走りから入る収録（右90°へ走りながら捕る）。捕った後は短く切って走りへ返す</item>
    /// <item>走る脚の上に、投げる上半身を重ねる（<see cref="AvatarMask"/>）。胸は閉じた向きから一塁へ開く</item>
    /// <item>球はグラブから投げる手へ短く移す</item>
    /// <item>捕った低い姿勢のまま投げる: 腰は捕った高さを保ち（足は脚のIKで地面に残す）、上体の前傾は投げるまでに少しずつ戻す。
    /// 起き上がるのは投げた後（オーナー指摘 2026-12-28「腰を落として捕ったあと、そのまま低い姿勢で送球する」）</item>
    /// <item>投げて流れ終えたら、構えでなく立った待機へゆっくり戻る（試作は構えへ急にしゃがんだ）</item>
    /// </list>
    /// 捕る・投げる・一塁に着く時刻は engine の値のまま。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>このプレーの走りながら投げる予定（対象外は Active=false）。</summary>
        private RunningThrowPath.Plan _rt;

        private Actor _rtActor;
        private FieldThrowEvent _rtEvent;
        private static AvatarMask _rtUpperMask;
        private string _rtDiag = "";

        /// <summary>捕球に使う収録（走りから右90°へ向き直りながら捕る）。</summary>
        private const string RunningCatchClip = "AA_Baseball_Defender_Movement_Run_R90_To_Catching_Type02";

        /// <summary>試作の基準の握り替え[s]（守備50の平均に近い）。これより短い窓ほど捕球の尻尾・投げ始めを詰める。</summary>
        private const float RunningThrowRefHold = 0.79f;
        /// <summary>投げる上半身を重ね切るまでの秒（基準の窓のとき）。</summary>
        private const float RunningThrowBlendInSeconds = 0.16f;
        /// <summary>投げた後、上半身を投げる収録のまま見せる秒（オーナー確認の動画の値 0.28）。</summary>
        private const float RunningThrowFollowSeconds = 0.28f;
        /// <summary>上半身を走りへ戻す秒。</summary>
        private const float RunningThrowBlendOutSeconds = 0.35f;
        /// <summary>胸を閉じる角[度]（一塁から見て、グラブの側へ）。投げる瞬間に0（的）へ開く。</summary>
        private const float RunningThrowClosedChestDeg = 70f;
        /// <summary>胸のひねりの上限[度]（腰に対して）。</summary>
        private const float RunningThrowMaxTwistDeg = 55f;
        /// <summary>投げる瞬間の上体の前傾[度]（鉛直から。捕った瞬間の前傾からここまで、投げるまでに少しずつ戻す）。</summary>
        private const float RunningThrowReleaseLeanDeg = 42f;
        /// <summary>投げる瞬間の腰の高さ（脚の長さに対する割合）。立って走る腰は約1.0〜1.1。</summary>
        private const float RunningThrowReleaseHipsRatio = 0.84f;
        /// <summary>投げた後、低い姿勢から起き上がり切るまでの秒。</summary>
        private const float RunningThrowRiseSeconds = 0.95f;
        /// <summary>起き上がり切った腰の高さ（脚の長さに対する割合）。立った待機より少し高く取り、上限が絵に効かなくなる所まで上げる。</summary>
        private const float RunningThrowStandHipsRatio = 1.12f;
        /// <summary>捕る何秒前に捕球の収録へ入るか（ふつうの動いたまま捕るゴロは0.30秒）。早めに入って、収録の沈みを走りから続ける。</summary>
        private const float RunningCatchLeadSeconds = 0.55f;
        /// <summary>
        /// 捕りに入る前の走りで、腰の高さの上限（脚の長さに対する割合）を下げていく間[秒]（捕る何秒前から・何秒前まで）と、下げ切った高さ。走りで体がいちばん
        /// 高くなる瞬間が捕球の収録の入りに重なると、腰が0.08秒で9cm沈んだ（自由落下の3倍）。先に少しずつ低くして入る。
        /// </summary>
        private const float RunningCatchCrouchFrom = 0.85f, RunningCatchCrouchTo = 0.36f, RunningCatchCrouchHipsRatio = 0.85f;
        /// <summary>腕の振りかぶりを速回しする上限（窓が収録より短いとき）。</summary>
        private const float RunningThrowMaxRate = 1.6f;

        /// <summary>捕った瞬間に描かれていた腰の高さ[m]と上体の前傾[度]（低い姿勢の起点）。まだ捕っていなければ負。</summary>
        private float _rtCatchHipsY = -1f, _rtCatchLean;
        /// <summary>姿勢を直し終えたときの腰の位置と背骨の向き（ローカル）。骨がここから動いていれば、姿勢は書き直されている。</summary>
        private Vector3 _rtPosedHips;
        private Quaternion _rtPosedSpine;

        private float RunningThrowK => Mathf.Clamp01(_rt.Hold / RunningThrowRefHold);
        /// <summary>捕球の収録を流す秒（捕った後）。これを過ぎたら走りへ返す。</summary>
        private float RunningCatchTailSeconds => 0.22f * RunningThrowK;
        /// <summary>捕ってから投げる動作に入るまでの秒。</summary>
        private float RunningThrowDelaySeconds => 0.18f * RunningThrowK * RunningThrowK;

        private bool IsRunningCatch(FieldPosition who, float tCatch)
            => _rt.Active && who == _rt.Who && Mathf.Abs(tCatch - _rt.TCatch) < 0.05f;

        private bool IsRunningThrowEvent(FieldPosition who, float tRelease)
            => _rt.Active && who == _rt.Who && Mathf.Abs(tRelease - _rt.TRelease) < 1e-3f;

        /// <summary>
        /// 投げた後（止まったら構えでなく立った待機へ戻す）か。流れ終える前でも、減速して止まりかけた所で待機に切り替わるので
        /// リリースから見る（流れ終える時刻で見ると、止まりかけの0.25秒だけ構えの待機に入り腰が1コマで20cm落ちた）。
        /// </summary>
        private bool RunningThrowSettled(FieldPosition who, float t) => _rt.Active && who == _rt.Who && t >= _rt.TRelease;

        /// <summary>捕ってから先か（球は自分の手の中か、もう投げた）。走りの向きを球で選ばない区間。</summary>
        private bool RunningThrowInHand(FieldPosition who, float t) => _rt.Active && who == _rt.Who && t >= _rt.TCatch;

        /// <summary>捕球の収録の番号（走りから捕る収録）。無ければ -1。</summary>
        private int RunningCatchAnchor() => FieldCatchAnchorIndex(RunningCatchClip);

        /// <summary>送球の予定を、捕球の直後から上半身だけで投げる形へ直す（リリースの時刻は動かさない）。</summary>
        private void PlanRunningThrow(FieldThrowAnchor an, float tr, ref float tStart, ref float tFire, ref float rate)
        {
            float start = _rt.TCatch + RunningThrowDelaySeconds;
            tFire = _rt.BareHand ? _rt.TCatch : start;   // 素手は、つかんだ瞬間から球が投げる手にある（issue #3291）
            // 窓が収録より短いほど、腕の振りかぶりも速回しで収める（足りない分は頭を捨てる）
            float window = Mathf.Max(1e-3f, tr - start);
            rate = Mathf.Clamp((an.Release - 0.12f) / window, 1f, RunningThrowMaxRate);
            tStart = tr - an.Release / rate;
        }

        /// <summary>投げる上半身の層を作る（脚は今の走りのまま）。</summary>
        private void BeginRunningThrowOverlay(FieldThrowEvent e)
        {
            EndRunningThrowOverlay();
            var a = FielderActor(e.From);
            var clip = LoadClip(e.Anchor.Clip);
            if (a == null || clip == null || !a.Graph.IsValid()) return;
            if (_rtUpperMask == null)
            {
                _rtUpperMask = new AvatarMask();
                foreach (AvatarMaskBodyPart p in System.Enum.GetValues(typeof(AvatarMaskBodyPart)))
                {
                    if (p == AvatarMaskBodyPart.LastBodyPart) continue;
                    _rtUpperMask.SetHumanoidBodyPartActive(p, p == AvatarMaskBodyPart.Body || p == AvatarMaskBodyPart.Head
                        || p == AvatarMaskBodyPart.LeftArm || p == AvatarMaskBodyPart.RightArm
                        || p == AvatarMaskBodyPart.LeftFingers || p == AvatarMaskBodyPart.RightFingers);
                }
            }
            a.OverLayer = AnimationLayerMixerPlayable.Create(a.Graph, 2);
            a.OverClip = AnimationClipPlayable.Create(a.Graph, clip);
            a.OverClip.SetSpeed(0);   // 時刻はこちらで置く（球の時計で駆動）
            a.Output.SetSourcePlayable(a.OverLayer);
            a.OverLayer.ConnectInput(0, a.Mixer, 0);
            a.OverLayer.SetInputWeight(0, 1f);
            a.OverLayer.ConnectInput(1, a.OverClip, 0);
            a.OverLayer.SetInputWeight(1, 0f);
            a.OverLayer.SetLayerMaskFromAvatarMask(1, _rtUpperMask);
            _rtActor = a;
            _rtEvent = e;
        }

        /// <summary>上半身の層を外して、出力を元のミキサーへ戻す（プレーの途中で畳まれても残さない）。</summary>
        private void EndRunningThrowOverlay()
        {
            var a = _rtActor;
            _rtActor = null;
            if (a == null) return;
            if (a.OverLayer.IsValid())
            {
                a.OverLayer.DisconnectInput(0);
                if (a.Output.IsOutputValid()) a.Output.SetSourcePlayable(a.Mixer);
                a.OverLayer.Destroy();
            }
            if (a.OverClip.IsValid()) a.OverClip.Destroy();
            a.OverLayer = default;
            a.OverClip = default;
        }

        /// <summary>上半身の重み（重ね始め→投げた後しばらく→走りへ戻す）。</summary>
        private float RunningThrowWeight(float t)
        {
            float start = _rt.TCatch + RunningThrowDelaySeconds;
            float up = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, start + RunningThrowBlendInSeconds * RunningThrowK, t));
            float t1 = _rtEvent.TRelease + RunningThrowFollowSeconds;
            return up * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(t1, t1 + RunningThrowBlendOutSeconds, t)));
        }

        /// <summary>上半身の収録の時刻と重みを置く（次にポーズを評価する時刻で）。</summary>
        private void StepRunningThrowOverlay(float t)
        {
            var a = _rtActor;
            if (a == null) return;
            if (!a.OverLayer.IsValid()) { _rtActor = null; return; }
            float next = t + 0.5f / PoseFps;   // 骨は次のポーズ（12fps の格子）で評価される＝平均で半コマ先
            float w = RunningThrowWeight(next);
            if (next > _rtEvent.TRelease + RunningThrowFollowSeconds && w <= 0f)
            {
                EndRunningThrowOverlay();
                return;
            }
            var e = _rtEvent;
            float clipT = next < e.TRelease
                ? (next - e.TStart) * e.Rate                                   // 振りかぶりは速回し
                : e.Anchor.Release + (next - e.TRelease);                      // 投げた後は収録の速さ
            a.OverClip.SetTime(Mathf.Clamp(clipT, 0f, a.OverClip.GetAnimationClip().length - 0.01f));
            a.OverLayer.SetInputWeight(1, w);
        }

        /// <summary>
        /// 走りながら投げる野手の姿勢を直す（低い姿勢を保つ → 胸を閉じて開く）。毎コマ呼ぶ。
        /// ポーズの歩み（12fps）だけでなく、<b>収録の切り替えでも骨は書き直される</b>（捕球→走り・投げる瞬間・待機へ入る時）。
        /// 歩みだけで当てていると、その1コマだけ直立した。骨が前に直した形のままなら何もしない＝二度当てない。
        /// </summary>
        private void PoseRunningThrow(float t)
        {
            if (!_rt.Active || _root == null) return;
            var a = FielderActor(_rt.Who);
            if (a?.Animator == null) return;
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips);
            var spine = a.Animator.GetBoneTransform(HumanBodyBones.Spine);
            if (hips == null || spine == null) return;
            if (hips.localPosition == _rtPosedHips && Mathf.Abs(Quaternion.Dot(spine.localRotation, _rtPosedSpine)) > 0.9999999f) return;
            // 左投げ（鏡映）は、鏡を外した空間で骨を回す（負のスケールの下では回す向きが裏返る。EvaluateGraph と同じ扱い）
            var node = a.Mirrored ? a.MirrorNode : null;
            var mirrored = node != null ? node.localScale : Vector3.one;
            if (node != null) node.localScale = Vector3.one;
            try
            {
                if (_rt.BareHand) PoseBareHandBody(a, t);
                else LowerRunningThrowPose(a, t);
                TwistRunningThrowOverlay(t);
                if (_rt.BareHand) PoseBareHandArms(a, t);
                AimRunningThrowHead(a, t);
            }
            finally { if (node != null) node.localScale = mirrored; }
            _rtPosedHips = hips.localPosition;
            _rtPosedSpine = spine.localRotation;
        }

        /// <summary>
        /// 胸の向きを「閉じた構え→的へ開く」に合わせる（脚は走る向きのまま）。顔は <see cref="AimRunningThrowHead"/> が的へ向ける。
        /// 骨が書き直された直後だけ呼ぶ（二度当てると回りすぎる。<see cref="PoseRunningThrow"/>）。
        /// </summary>
        private void TwistRunningThrowOverlay(float t)
        {
            var a = _rtActor;
            if (a == null || _root == null) return;
            float w = RunningThrowWeight(t);
            if (w <= 0f) return;
            if (!DrawnBodyYaw(a, out float hips, out float chest)) return;
            var e = _rtEvent;
            float open = Mathf.Min(0.25f, _rt.Hold * 0.35f);
            float k = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(e.TRelease - open, e.TRelease, t));
            // 鏡を外した空間で呼ばれる＝左投げは的の向きだけ左右を返し、閉じる・開くは右投げと同じ式
            float target = e.Yaw * MirrorSign(a);
            float want = target + Mathf.Lerp(RunningThrowClosedChestDeg, 0f, k);
            if (t > e.TRelease) want -= 25f * Mathf.Clamp01((t - e.TRelease) / 0.2f);   // 振り切った後の流れ
            float d = Mathf.Clamp(Mathf.DeltaAngle(chest, want), -RunningThrowMaxTwistDeg, RunningThrowMaxTwistDeg) * w;
            var up = _root.transform.up;
            RotateBone(a, HumanBodyBones.Spine, up, d * 0.4f);
            RotateBone(a, HumanBodyBones.Chest, up, d * 0.6f);
            _rtDiag = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0:F2} hips={1:F0} chest={2:F0} want={3:F0} d={4:F0} w={5:F2}", t, hips, chest, want, d, w);
        }

        /// <summary>
        /// 捕った低い姿勢を投げ終わりまで保つ。投げる上半身も走りの脚も収録は立った姿勢なので、そのまま重ねると
        /// 捕った次の1コマで直立していた。<b>腰の高さに上限を掛け</b>（下げた分は膝を曲げて足を元の位置へ残す）、
        /// <b>上体の前傾を決めた値へ合わせる</b>。どちらも捕った瞬間の値から始めて滑らかに動かす＝収録の切り替わりで跳ばない。
        /// 骨が書き直された直後だけ呼ぶ（<see cref="PoseRunningThrow"/>）。
        /// </summary>
        private void LowerRunningThrowPose(Actor a, float t)
        {
            float rise = Mathf.InverseLerp(_rt.TRelease, _rt.TRelease + RunningThrowRiseSeconds, t);
            if (rise >= 1f) return;
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            var hips = B(HumanBodyBones.Hips);
            Transform lu = B(HumanBodyBones.LeftUpperLeg), ll = B(HumanBodyBones.LeftLowerLeg), lf = B(HumanBodyBones.LeftFoot);
            Transform ru = B(HumanBodyBones.RightUpperLeg), rl = B(HumanBodyBones.RightLowerLeg), rf = B(HumanBodyBones.RightFoot);
            if (hips == null || lu == null || ll == null || lf == null || ru == null || rl == null || rf == null) return;
            if (!TrunkLean(a, out float lean, out var side)) return;

            float leg = Vector3.Distance(lu.position, ll.position) + Vector3.Distance(ll.position, lf.position);
            float y = _root.transform.InverseTransformPoint(hips.position).y - a.GroundY;
            // 起点は**捕る直前**の姿勢。捕った後の1コマ目で測ると、捕球の収録がもう起き上がり始めていて、その分だけ1コマで跳ねた
            // （捕った直後に腰が最大6.5cm・上体が40度。135通り中17通り・issue #3291 で見つけた）
            // 捕る直前の高さはそのまま控える: 投げる瞬間の低さまで切り下げると、少し高い姿勢で捕ったプレーで捕った1コマに腰が落ちた
            // （左投げの遊撃手で3cm・issue #3434）。捕った後から見始めた場合だけ、立った高さを拾わないよう低さの上限を掛ける。
            void Lower(float by)   // 腰を下げ、膝を曲げて足を元の位置へ残す
            {
                if (by <= 0f) return;
                Vector3 lp = lf.position, rp = rf.position;
                Quaternion lr = lf.rotation, rr = rf.rotation;
                var fwd = hips.rotation * Vector3.forward;
                hips.position += _root.transform.up * -by;
                DuelIk.TwoBoneIk(lu, ll, lf, lp, 0f, null, fwd);
                DuelIk.TwoBoneIk(ru, rl, rf, rp, 0f, null, fwd);
                lf.rotation = lr;
                rf.rotation = rr;
            }
            if (t < _rt.TCatch)
            {
                float crouch = Mathf.InverseLerp(_rt.TCatch - RunningCatchCrouchFrom, _rt.TCatch - RunningCatchCrouchTo, t);
                if (crouch > 0f) { float top = leg * Mathf.Lerp(1f, RunningCatchCrouchHipsRatio, crouch); Lower(y - top); y = Mathf.Min(y, top); }
                _rtCatchHipsY = y; _rtCatchLean = lean;
            }
            else if (_rtCatchHipsY < 0f) { _rtCatchHipsY = Mathf.Min(y, leg * RunningThrowReleaseHipsRatio); _rtCatchLean = lean; }
            if (t < _rt.TCatch) return;

            // 腰: 捕った高さ → 投げる瞬間の低さ → 投げた後に起き上がる。今の姿勢がそれより高い分だけ下げる
            float hold = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_rt.TCatch, _rt.TRelease, t));
            float riseEase = Mathf.SmoothStep(0f, 1f, rise);
            float cap = Mathf.Lerp(Mathf.Lerp(_rtCatchHipsY, leg * RunningThrowReleaseHipsRatio, hold),
                leg * RunningThrowStandHipsRatio, riseEase);
            Lower(y - cap);

            // 上体: 捕った前傾 → 投げる瞬間の前傾 → 投げた後は収録の姿勢へ戻す
            float want = Mathf.Lerp(Mathf.Lerp(_rtCatchLean, RunningThrowReleaseLeanDeg, hold), lean, riseEase);
            float d = want - lean;
            RotateBone(a, HumanBodyBones.Spine, side, d * 0.5f);
            RotateBone(a, HumanBodyBones.Chest, side, d * 0.5f);
        }

        /// <summary>捕った球から目を離し、投げる先へ顔を上げ切るまでの秒（基準の窓のとき）。</summary>
        private const float RunningThrowLookUpSeconds = 0.26f;
        /// <summary>胸の正面から顔が振れる上限[度]（首の回る範囲）。</summary>
        private const float RunningThrowNeckMaxDeg = 80f;

        /// <summary>顔を投げる先へ向ける重み（捕る瞬間は球＝収録のまま → 投げる先 → 起き上がるにつれ収録へ戻す）。</summary>
        private float RunningThrowLookWeight(float t)
        {
            float up = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_rt.TCatch, _rt.TCatch + RunningThrowLookUpSeconds * RunningThrowK, t));
            float end = _rt.TRelease + RunningThrowRiseSeconds;
            return up * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(end - 0.4f, end, t)));
        }

        /// <summary>
        /// 顔を、送球が届く先（一塁で受ける高さ）へ向ける。<b>描かれている顔の向きを測って合わせる</b>＝胸のひねりや前傾から
        /// 首の角度を見積もると、うつむいたり（とくに左投げで）一塁から外れたりした（オーナー指摘 2026-12-28）。
        /// 鏡を外した空間で、腰・胸を直した後に呼ぶ（<see cref="PoseRunningThrow"/>）。
        /// </summary>
        private void AimRunningThrowHead(Actor a, float t)
        {
            float w = RunningThrowLookWeight(t);
            if (w <= 0f || !RunningThrowLook(a, out _, out _, out _, out var to)) return;
            TurnHeadTo(a, to, w);
        }

        /// <summary>顔を <paramref name="to"/>（ワールドの向き）へ、首の回る範囲で向ける。鏡を外した空間で、腰・胸を直した後に呼ぶ。</summary>
        private void TurnHeadTo(Actor a, Vector3 to, float w)
        {
            var head = a.Animator.GetBoneTransform(HumanBodyBones.Head);
            var neck = a.Animator.GetBoneTransform(HumanBodyBones.Neck);
            if (head == null || neck == null) return;
            var face = head.TransformDirection(a.HeadFwdLocal).normalized;
            // 首の回る範囲に収める（胸の正面＝肩の線×背骨）
            var ra = a.Animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var la = a.Animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips);
            if (ra != null && la != null && hips != null)
            {
                var chest = Vector3.Cross(ra.position - la.position, neck.position - hips.position);
                if (chest.sqrMagnitude > 1e-8f)
                    to = Vector3.RotateTowards(chest.normalized, to, RunningThrowNeckMaxDeg * Mathf.Deg2Rad, 0f);
            }
            var q = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(face, to), w);
            neck.rotation = Quaternion.Slerp(Quaternion.identity, q, 0.5f) * neck.rotation;
            var mid = head.TransformDirection(a.HeadFwdLocal);
            head.rotation = Quaternion.FromToRotation(mid, q * face) * head.rotation;
            // 目線を水平に: 顔の向きの軸まわりで、頭の傾きを半分戻す
            var fwd = head.TransformDirection(a.HeadFwdLocal);
            var up = Vector3.ProjectOnPlane(_root.transform.up, fwd);
            var now = Vector3.ProjectOnPlane(head.TransformDirection(a.HeadUpLocal), fwd);
            if (up.sqrMagnitude > 1e-6f && now.sqrMagnitude > 1e-6f)
                head.rotation = Quaternion.AngleAxis(Mathf.Clamp(Vector3.SignedAngle(now, up, fwd), -40f, 40f) * 0.5f * w, fwd) * head.rotation;
        }

        /// <summary>いま描かれている顔の向きと、頭から送球の届く先への向き（ワールド・鏡を外した空間）。</summary>
        private bool RunningThrowLook(Actor a, out Transform head, out Transform neck, out Vector3 face, out Vector3 to)
        {
            head = a.Animator.GetBoneTransform(HumanBodyBones.Head);
            neck = a.Animator.GetBoneTransform(HumanBodyBones.Neck);
            face = to = Vector3.forward;
            if (head == null || neck == null) return false;
            int i = _throwEvents.FindIndex(e => IsRunningThrowEvent(e.From, e.TRelease));
            if (i < 0) return false;
            var end = _throwEvents[i].SegEnd;
            end.x *= MirrorSign(a);
            to = (_root.transform.TransformPoint(end) - head.position).normalized;
            face = head.TransformDirection(a.HeadFwdLocal).normalized;
            return to.sqrMagnitude > 0.5f && face.sqrMagnitude > 0.5f;
        }

        /// <summary>描かれている上体の前傾[度]（腰→首の向きが鉛直から腰の前へ倒れた角）と、それを増やす回転軸（ワールド）。</summary>
        private bool TrunkLean(Actor a, out float deg, out Vector3 side)
        {
            deg = 0f;
            side = Vector3.right;
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips);
            var neck = a.Animator.GetBoneTransform(HumanBodyBones.Neck);
            if (hips == null || neck == null || !DrawnBodyYaw(a, out float yaw, out _)) return false;
            var rot = Quaternion.Euler(0f, yaw, 0f);
            side = _root.transform.TransformDirection(rot * Vector3.right);
            var v = _root.transform.InverseTransformVector(neck.position - hips.position);
            deg = Mathf.Atan2(Vector3.Dot(v, rot * Vector3.forward), v.y) * Mathf.Rad2Deg;
            return true;
        }

        private static void RotateBone(Actor a, HumanBodyBones b, Vector3 axis, float deg)
        {
            var x = a.Animator.GetBoneTransform(b);
            if (x != null) x.rotation = Quaternion.AngleAxis(deg, axis) * x.rotation;
        }

        /// <summary>グラブから投げる手へ、球を短く移す（捕って投げ始めるまでの間）。</summary>
        private Vector3 RunningThrowBallInHands(FieldThrowEvent e, float t, Vector3 hand)
        {
            var a = FielderActor(e.From);
            if (a?.Animator == null || _root == null) return hand;
            var mitt = GlovePocketNow(a);
            float span = Mathf.Min(0.16f, 0.4f * Mathf.Max(1e-3f, e.TRelease - e.TFire));
            return Vector3.Lerp(mitt, hand, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(e.TFire, e.TFire + span, t)));
        }

        // ── 実測（撮影・画面テスト用） ───────────────────────────

        /// <summary>【撮影用】走りながら投げる予定と上半身の層の状態。対象外は「-」。</summary>
        public string RunningThrowDiagForCapture() => !_rt.Active ? "-"
            : string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0} catch={1:F2} release={2:F2} end={3:F2} moved={4:F1}m overlay={5} {6} | {7}",
                _rt.Who, _rt.TCatch, _rt.TRelease, _rt.TEnd, _rt.MovedM, _rtActor != null ? "on" : "off", _rtDiag,
                RunningThrowPoseForTest(out float spread, out float hipsY, out float legLen)
                    ? $"spread={spread:F2}leg hipsY={hipsY:F3} leg={legLen:F3}" : "-");

        /// <summary>【テスト用】走りながら投げる野手の、いま描かれている上体の前傾[度]。</summary>
        public bool RunningThrowLeanForTest(out float deg)
        {
            deg = 0f;
            var a = _rt.Active && _root != null ? FielderActor(_rt.Who) : null;
            if (a?.Animator == null) return false;
            var node = a.Mirrored ? a.MirrorNode : null;   // 左投げは鏡を外して測る（骨の向きから腰の前を採るため）
            var mirrored = node != null ? node.localScale : Vector3.one;
            if (node != null) node.localScale = Vector3.one;
            try { return TrunkLean(a, out deg, out _); }
            finally { if (node != null) node.localScale = mirrored; }
        }

        /// <summary>【テスト用】走りながら投げる野手の、いま描かれている顔の向きと投げる先とのずれ[度]。</summary>
        public bool RunningThrowFaceErrorForTest(out float deg)
        {
            deg = 0f;
            var a = _rt.Active && _root != null ? FielderActor(_rt.Who) : null;
            if (a?.Animator == null) return false;
            var node = a.Mirrored ? a.MirrorNode : null;
            var mirrored = node != null ? node.localScale : Vector3.one;
            if (node != null) node.localScale = Vector3.one;
            try
            {
                if (!RunningThrowLook(a, out _, out _, out var face, out var to)) return false;
                deg = Vector3.Angle(face, to);
                return true;
            }
            finally { if (node != null) node.localScale = mirrored; }
        }

        /// <summary>【テスト用】このプレーの走りながら投げる予定（捕る・投げる時刻）。</summary>
        public bool RunningThrowPlanForTest(out FieldPosition who, out float tCatch, out float tRelease)
        {
            who = _rt.Who; tCatch = _rt.TCatch; tRelease = _rt.TRelease;
            return _rt.Active;
        }

        /// <summary>
        /// 【テスト用】走りながら投げる野手の、いま描かれている姿勢の実測。
        /// <paramref name="spreadRatio"/>＝足首どうしの前後の間隔（腰の向きに沿った水平距離）÷脚の長さ（股→膝→足首）、
        /// <paramref name="hipsY"/>＝腰（重心の代わり）の高さ[m・stage-local]。
        /// </summary>
        public bool RunningThrowPoseForTest(out float spreadRatio, out float hipsY, out float legLen)
        {
            spreadRatio = hipsY = legLen = 0f;
            if (!_rt.Active || _root == null) return false;
            var a = FielderActor(_rt.Who);
            if (a?.Animator == null) return false;
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips);
            var lu = a.Animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            var ll = a.Animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            var lf = a.Animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            var rf = a.Animator.GetBoneTransform(HumanBodyBones.RightFoot);
            if (hips == null || lu == null || ll == null || lf == null || rf == null) return false;
            legLen = (ll.position - lu.position).magnitude + (lf.position - ll.position).magnitude;
            if (legLen < 1e-3f) return false;
            var fwd = _root.transform.InverseTransformDirection(hips.rotation * Vector3.forward);
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-6f) return false;
            fwd.Normalize();
            var gap = _root.transform.InverseTransformVector(lf.position - rf.position);
            spreadRatio = Mathf.Abs(Vector3.Dot(new Vector3(gap.x, 0f, gap.z), fwd)) / legLen;
            hipsY = _root.transform.InverseTransformPoint(hips.position).y;
            return true;
        }
    }
}
