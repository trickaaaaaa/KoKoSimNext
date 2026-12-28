using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 止まりかけのゴロを素手でつかんで一塁へ投げる（issue #3291）。走りながら投げる場面（<see cref="RunningThrowPath"/>）のうち、
    /// engine が素手の印を付けたプレー（<see cref="PlaybackPlay.BareHandPickup"/>）だけ。画面側で別の条件は作らない。
    /// <list type="bullet">
    /// <item>捕球の収録は使わない。走る脚のまま腰を落とし、投げる手を地面の球へ運ぶ</item>
    /// <item>投げる手の側の足を踏み込んでつかみ、反対の足の着地で投げる。足の回りを少し変えてどの場面でも合わせる</item>
    /// <item>手を届かせるために足を開いたり膝を折ったりせず、投げる側の肩を下げる（オーナー指摘 2026-12-26）</item>
    /// <item>つかんだ低い姿勢のまま投げる。起き上がるのは投げた後（オーナー指摘 2026-12-28・グラブ版と同じ）</item>
    /// </list>
    /// 骨を回す計算はすべて鏡を外した空間で行う（<see cref="PoseRunningThrow"/>）。この中の座標は、左投げなら x を裏返したステージ座標。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>走りの収録で、右足・左足が前へ着く位相（実測: 走り・全力・見ながら走るの6本とも 0.025〜0.10／0.55〜0.625）。</summary>
        private const float RunRightPlantPhase = 0.05f, RunLeftPlantPhase = 0.55f;
        /// <summary>足の回りを変える倍率の範囲（捕る前／捕ってから投げるまで）。</summary>
        private const float BareHandGaitMin = 0.7f, BareHandGaitMax = 1.4f, BareHandGaitMaxAfter = 2.8f;
        /// <summary>1歩で進む距離の上限[m]。つかんでから投げるまでがこれより長ければ、1歩でなく3歩で投げる。</summary>
        private const float BareHandMaxStepM = 1.9f;

        /// <summary>つかむ瞬間の腰の高さ（脚の長さに対する割合。試作の 0.45m÷0.70m）。</summary>
        private const float BareHandHipsRatio = 0.64f;
        /// <summary>投げる瞬間の腰の高さ（脚の長さに対する割合）。グラブ版より低い所から起きるぶん、投げる所も低い。</summary>
        private const float BareHandReleaseHipsRatio = 0.80f;
        /// <summary>腰を落とし始めるのは捕る何秒前か・背中を倒し始めるのは何秒前か。</summary>
        private const float BareHandDownSeconds = 0.68f, BareHandBendSeconds = 0.85f;
        /// <summary>つかむときの前傾の足し分[度]（腰・背骨）と、投げる側の肩を下げる角[度]。</summary>
        private const float BareHandHipsLeanDeg = 12f, BareHandSpineLeanDeg = 20f, BareHandShoulderDropDeg = 30f;
        /// <summary>踏み込む足（投げる手の側＝つかむ瞬間）・投げる足（反対側＝投げる瞬間）を、体の前へ着く距離[m]。</summary>
        private const float BareHandGrabStepM = 0.30f, BareHandThrowStepM = 0.28f;
        /// <summary>着く足を運び始める秒・着いた足を地面に留める秒（つかむ足／投げる足）。</summary>
        private const float BareHandSwingSeconds = 0.22f, BareHandGrabStaySeconds = 0.16f, BareHandThrowStaySeconds = 0.12f;
        /// <summary>つかむ間、後ろへ伸ばす足の伸び（脚の長さに対する割合）。</summary>
        private const float BareHandRearLegRatio = 0.86f;
        /// <summary>つかんだ低さから投げる低さまで腰を戻す秒の上限（長く持つ野手も、踏み込んだ足の上を越える間に膝が潰れない）。</summary>
        private const float BareHandHipsSettleSeconds = 0.42f;
        /// <summary>膝を畳む下限（股から足首まで÷脚の長さ）。</summary>
        private const float BareHandMinLegRatio = 0.5f;
        /// <summary>投げる腕を、上から投げる収録より下げる角[度]（横手に近い低い振り）。</summary>
        private const float BareHandArmSlotDeg = 35f;
        /// <summary>つかんだ後に手が上がる量[m]。</summary>
        private const float BareHandLiftM = 0.35f;

        /// <summary>a から b の間に 0→1 へ滑らかに上がる重み。</summary>
        private static float Ease01(float a, float b, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));

        /// <summary>つかんでから投げるまでに脚を回す周期の数（0.5＝1歩・1.5＝3歩）と、それを決めた時刻。決めていなければ負。</summary>
        private float _bareGaitCycles = -1f, _bareGaitFrom;

        /// <summary>
        /// 足の回りの倍率。つかむ瞬間に投げる手の側の足、投げる瞬間に反対の足が前へ着くよう、残りの距離から決める
        /// （毎コマ測り直すので、途中で走りの段が替わっても合う）。投げた後は 1。
        /// つかんでから投げるまでの歩数は、つかんだ所で1回だけ決める（毎コマ選ぶと、1歩と3歩の境目の長さで途中から入れ替わる）。
        /// </summary>
        private float BareHandGaitRate(Actor a, float t, float mul)
        {
            if (a.Clip == null || a.Clip.length < 0.01f || _fieldPlay == null || mul <= 0f) return 1f;
            float now = t - _acc;   // いまの脚の位相は、直前にポーズが進んだ時刻のもの
            bool before = now < _rt.TCatch - 1e-3f;
            // 投げる足は半コマ早く着ける: 骨は12fpsの切れ目で固まるので、投げる瞬間に描かれているのは最大1コマ前の足
            float until = before ? _rt.TCatch : _rt.TRelease - 0.5f / PoseFps;
            if (until - now < 1e-3f) return 1f;
            var p0 = PlaybackEvaluator.FielderAt(_fieldPlay, _rt.Who, now).Pos;
            var p1 = PlaybackEvaluator.FielderAt(_fieldPlay, _rt.Who, until).Pos;
            float dist = new Vector2((float)(p1.X - p0.X), (float)(p1.Y - p0.Y)).magnitude;
            float speed = LocoSpeedNow(now);
            float stride = speed / mul * a.Clip.length;   // 収録1周で進む距離
            if (stride < 0.05f || dist < 0.05f) return 1f;
            float natural = dist / stride;
            float need = Mathf.Repeat((before ? RunRightPlantPhase : RunLeftPlantPhase) - a.Time / a.Clip.length, 1f);
            if (natural < 0.2f && (need < 0.05f || need > 0.9f)) return 1f;   // もう着いている
            if (before) _bareGaitCycles = -1f;
            else if (_bareGaitCycles > 0f)
            {
                // 決めた歩数の残り（時間の割合ぶん）にいちばん近い周回を採る
                float left = _bareGaitCycles * (until - now) / Mathf.Max(1e-3f, until - _bareGaitFrom);
                float c = need + Mathf.Round(left - need);
                return c <= 0f ? BareHandGaitMin : Mathf.Clamp(c / natural, BareHandGaitMin, BareHandGaitMaxAfter);
            }
            float best = -1f, bestErr = float.MaxValue;
            for (int k = 0; k <= 8; k++)
            {
                float c = need + k;
                if (c < 0.02f) continue;
                if (!before && dist / (2f * c) > BareHandMaxStepM) continue;   // 1歩が長すぎる
                float err = Mathf.Abs(Mathf.Log(c / natural));
                if (err < bestErr) { bestErr = err; best = c; }
            }
            if (!before) { _bareGaitCycles = best; _bareGaitFrom = now; }
            return best < 0f ? 1f : Mathf.Clamp(best / natural, BareHandGaitMin, before ? BareHandGaitMax : BareHandGaitMaxAfter);
        }

        /// <summary>この時刻の engine の体の速さ[m/s]（走りの段が倍率を決めるのと同じ、前後のコマの差）。</summary>
        private float LocoSpeedNow(float t)
        {
            const float d = 1f / 30f;
            var p0 = PlaybackEvaluator.FielderAt(_fieldPlay, _rt.Who, Mathf.Max(0f, t)).Pos;
            var p1 = PlaybackEvaluator.FielderAt(_fieldPlay, _rt.Who, Mathf.Max(0f, t) + d).Pos;
            return new Vector2((float)(p1.X - p0.X), (float)(p1.Y - p0.Y)).magnitude / d;
        }

        /// <summary>その時刻の体の位置（鏡を外したステージ座標・高さ0）。</summary>
        private Vector3 BareHandBodyAt(float t, float sign)
        {
            var p = PlaybackEvaluator.FielderAt(_fieldPlay, _rt.Who, t).Pos;
            return new Vector3((float)p.X * sign, 0f, (float)p.Y);
        }

        /// <summary>体の前・投げる手の側の向き（ワールド・鏡を外した空間）。</summary>
        private void BareHandAxes(Actor a, out Vector3 fwd, out Vector3 right)
        {
            float yaw = (_loco.TryGetValue(_rt.Who, out var st) ? st.Yaw : 0f) * MirrorSign(a);
            fwd = _root.transform.TransformDirection(Quaternion.Euler(0f, yaw, 0f) * Vector3.forward);
            right = Vector3.Cross(_root.transform.up, fwd);
        }

        /// <summary>
        /// 腰・足・背中。つかむ瞬間へ向けて腰を落とし、投げる手の側の足を踏み込む → 低いまま反対の足を着いて投げる → 起き上がる。
        /// 足は脚のIKで置き直す＝腰を下げても地面から離れない。
        /// </summary>
        private void PoseBareHandBody(Actor a, float t)
        {
            float tc = _rt.TCatch, tr = _rt.TRelease;
            if (t < tc - BareHandBendSeconds) { _rtCatchLean = 70f; return; }
            float rise = Mathf.InverseLerp(tr, tr + RunningThrowRiseSeconds, t);
            if (rise >= 1f) return;
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            var hips = B(HumanBodyBones.Hips);
            // 0=反対側（投げる足）、1=投げる手の側（つかむ足）
            var ul = new[] { B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.RightUpperLeg) };
            var ll = new[] { B(HumanBodyBones.LeftLowerLeg), B(HumanBodyBones.RightLowerLeg) };
            var ft = new[] { B(HumanBodyBones.LeftFoot), B(HumanBodyBones.RightFoot) };
            var toe = new[] { B(HumanBodyBones.LeftToes), B(HumanBodyBones.RightToes) };
            if (hips == null) return;
            for (int k = 0; k < 2; k++) if (ul[k] == null || ll[k] == null || ft[k] == null || toe[k] == null) return;

            // 接地は1コマ前の姿勢のまま来る。先に今の収録の足で合わせてから直す（合わせ直しが後から来ると、腰も手も上下に跳ぶ）
            GroundFix(a);
            var up = _root.transform.up;
            BareHandAxes(a, out var fwd, out var right);
            float ground = _root.transform.position.y + a.GroundY, ankle = ground + a.AnkleOffset;
            float leg = Vector3.Distance(ul[0].position, ll[0].position) + Vector3.Distance(ll[0].position, ft[0].position);
            var fp = new[] { ft[0].position, ft[1].position };
            var fr = new[] { ft[0].rotation, ft[1].rotation };

            bool before = t < tc;
            float hold = Ease01(tc, tr, t), riseEase = Mathf.SmoothStep(0f, 1f, rise);
            float settle = Ease01(tc - 0.04f, tc + Mathf.Min(_rt.Hold, BareHandHipsSettleSeconds), t);
            float down = before ? Ease01(tc - BareHandDownSeconds, tc - 0.03f, t) : 1f - riseEase;
            float bend = before ? Ease01(tc - BareHandBendSeconds, tc - 0.05f, t) : 1f - hold;
            float roll = before ? bend : 1f - Ease01(tc + 0.02f, tr + 0.05f, t);

            // 腰: 走りの高さ → つかむ低さ → 投げる瞬間の低さ → 投げた後に起き上がる
            float y = hips.position.y - ground;
            float hy = before
                ? Mathf.Lerp(y, leg * BareHandHipsRatio, down)
                : Mathf.Min(y, Mathf.Lerp(Mathf.Lerp(leg * BareHandHipsRatio, leg * BareHandReleaseHipsRatio, settle), leg * RunningThrowStandHipsRatio, riseEase));
            hips.position += up * (hy - y);

            // 背中: 前へ倒し、投げる側の肩を下げる。つかんだ後は、投げる瞬間の前傾へ少しずつ戻す
            RotateBone(a, HumanBodyBones.Hips, right, BareHandHipsLeanDeg * bend);
            if (before) RotateBone(a, HumanBodyBones.Spine, right, BareHandSpineLeanDeg * bend);
            RotateBone(a, HumanBodyBones.Spine, fwd, -BareHandShoulderDropDeg * roll);
            if (!before && TrunkLean(a, out float lean, out var side))
            {
                float want = Mathf.Lerp(Mathf.Lerp(_rtCatchLean, RunningThrowReleaseLeanDeg, hold), lean, riseEase);
                RotateBone(a, HumanBodyBones.Spine, side, (want - lean) * 0.5f);
                RotateBone(a, HumanBodyBones.Chest, side, (want - lean) * 0.5f);
            }

            // 足: 投げる手の側はつかむ瞬間、反対側は投げる瞬間に、体の前へ着いて留まる
            float sign = MirrorSign(a);
            var here = _root.transform.InverseTransformPoint(a.Animator.transform.position);
            here.y = 0f;
            var drift = here - BareHandBodyAt(t, sign);
            for (int k = 0; k < 2; k++)
            {
                bool grab = k == 1;
                float when = grab ? tc : tr, at = grab ? tc - 0.05f : tr - 0.02f, stay = grab ? BareHandGrabStaySeconds : BareHandThrowStaySeconds;
                float inW = Ease01(at - BareHandSwingSeconds, at, t), w = inW * (1f - Ease01(at + stay, at + stay + 0.14f, t));
                if (w <= 0f) continue;
                var d = (BareHandBodyAt(when + 0.03f, sign) - BareHandBodyAt(when - 0.03f, sign)).normalized;
                var plant = BareHandBodyAt(Mathf.Min(t, when), sign) + drift + d * (grab ? BareHandGrabStepM : BareHandThrowStepM)
                    + new Vector3(d.z, 0f, -d.x) * (grab ? 0.07f : -0.09f);
                plant.y = a.GroundY + a.AnkleOffset;
                fp[k] = Vector3.Lerp(fp[k], _root.transform.TransformPoint(plant), w)
                    + up * (t < at ? 0.10f * 4f * inW * (1f - inW) : 0f);
                var to = _root.transform.TransformDirection(d) - up * 0.45f;
                fr[k] = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(toe[k].position - ft[k].position, to), w) * fr[k];
            }
            // つかむ間、後ろの足は膝を折らずに後ろへ伸ばす
            float rear = Ease01(tc - 0.30f, tc - 0.10f, t) * (1f - Ease01(tc + 0.02f, tc + 0.14f, t));
            if (rear > 0f)
            {
                float h = ul[0].position.y - ground - 0.13f, reach = leg * BareHandRearLegRatio;
                var back = ul[0].position - fwd * Mathf.Sqrt(Mathf.Max(0.01f, reach * reach - h * h));
                back.y = ground + 0.13f;
                fp[0] = Vector3.Lerp(fp[0], back, rear);
            }
            // 低い方の足は必ず地面に着ける（走りの宙に浮く間も、腰の高さは上で決めた値のまま）
            float lift = Mathf.Min(fp[0].y, fp[1].y) - ankle;
            for (int k = 0; k < 2; k++)
            {
                fp[k] -= up * lift;
                var v = fp[k] - ul[k].position;
                float min = leg * BareHandMinLegRatio;
                if (v.magnitude < min) fp[k] = ul[k].position + v.normalized * Mathf.Lerp(v.magnitude, min, down);
                fp[k].y = Mathf.Max(fp[k].y, ankle);
                v = fp[k] - ul[k].position;
                if (v.magnitude > leg * 0.98f) fp[k] = ul[k].position + v.normalized * leg * 0.98f;
                DuelIk.TwoBoneIk(ul[k], ll[k], ft[k], fp[k], 0f, fwd + up * 0.15f);
                ft[k].rotation = fr[k];
            }
            GroundFix(a);   // 脚が届き切らずに残った分（数mm）もこのコマのうちに消す
        }

        /// <summary>
        /// 腕。投げる手を地面の球へ運び（届かない分だけ背中をさらに倒す）、つかんだら握ったまま低い振りで投げる。
        /// グラブの腕は横へ逃がす＝素手でつかんだと一目で分かる。胸を開いた後に呼ぶ。
        /// </summary>
        private void PoseBareHandArms(Actor a, float t)
        {
            float tc = _rt.TCatch, tr = _rt.TRelease;
            if (t < tc - BareHandBendSeconds || t > tr + RunningThrowFollowSeconds) return;
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            Transform hand = B(HumanBodyBones.RightHand), mid = B(HumanBodyBones.RightMiddleProximal), ip = B(HumanBodyBones.RightIndexProximal),
                lp = B(HumanBodyBones.RightLittleProximal), ua = B(HumanBodyBones.RightUpperArm), la = B(HumanBodyBones.RightLowerArm),
                spine = B(HumanBodyBones.Spine), gu = B(HumanBodyBones.LeftUpperArm), gl = B(HumanBodyBones.LeftLowerArm), gh = B(HumanBodyBones.LeftHand);
            if (hand == null || mid == null || ip == null || lp == null || ua == null || la == null || spine == null || gu == null || gl == null || gh == null) return;
            var up = _root.transform.up;
            BareHandAxes(a, out var fwd, out var right);
            float sign = MirrorSign(a);

            // 投げる腕を低い振りにする（投げる向きを軸に、肩から先を倒す）
            float slot = RunningThrowWeight(t) * (1f - Mathf.InverseLerp(tr + 0.05f, tr + 0.25f, t));
            if (_rtActor != null && slot > 0f)
                RotateBone(a, HumanBodyBones.RightUpperArm,
                    _root.transform.TransformDirection(Quaternion.Euler(0f, _rtEvent.Yaw * sign, 0f) * Vector3.forward), -BareHandArmSlotDeg * slot);

            float outEnd = tc + Mathf.Min(0.16f, 0.45f * _rt.Hold);
            float arm = Ease01(tc - 0.46f, tc - 0.09f, t) * (1f - Ease01(tc + 0.02f, outEnd, t));
            if (arm > 0f)
            {
                // つかむ前: 捕る瞬間に球の所へ来る位置（骨はこのコマで固まり、体だけが進む）。つかんだ後: 体と一緒に進みながら上がる
                var ball = new Vector3(_rt.BallAt.x * sign, _rt.BallHeight + BareHandLiftM * Ease01(tc, outEnd, t), _rt.BallAt.y)
                    + BareHandBodyAt(t, sign) - BareHandBodyAt(tc, sign);
                var goal = _root.transform.TransformPoint(ball);
                // 指を下、掌を前へ
                var cur = Quaternion.LookRotation(mid.position - hand.position, ip.position - lp.position);
                var rot = Quaternion.Slerp(Quaternion.identity, Quaternion.LookRotation(-up + fwd * 0.35f, right) * Quaternion.Inverse(cur), arm) * hand.rotation;
                for (int pass = 0; pass < 3; pass++)
                {
                    hand.rotation = rot;
                    var wrist = goal - (HandCenter(hand, mid) - hand.position);
                    float len = Vector3.Distance(ua.position, la.position) + Vector3.Distance(la.position, hand.position);
                    float lack = (wrist - ua.position).magnitude - len * 0.97f;
                    if (lack <= 0f) break;
                    var s0 = ua.position - spine.position;
                    var q = Quaternion.FromToRotation(s0, s0 + (wrist - ua.position).normalized * (lack * arm));
                    spine.rotation = Quaternion.RotateTowards(Quaternion.identity, q, 40f) * spine.rotation;
                }
                hand.rotation = rot;
                var to = goal - (HandCenter(hand, mid) - hand.position);
                DuelIk.TwoBoneIk(ua, la, hand, Vector3.Lerp(hand.position, to, arm), 0f, right * 0.8f - fwd * 0.6f + up * 0.3f);
                hand.rotation = rot;
            }
            if (t < tc && TrunkLean(a, out float lean, out _)) _rtCatchLean = lean;   // つかんだ瞬間の前傾＝ここから戻し始める

            // 指: 拾う直前に開き、つかんだら投げるまで握る
            float curl = t < tc - 0.02f ? 0.12f * arm : t < tr ? 0.5f : 0f;
            DuelBatterPose.FixFingers(a.Animator, false, curl);

            PoseBareHandGloveArm(a, gu, gl, gh, fwd, right, up, Ease01(tc - 0.5f, tc - 0.09f, t) * (1f - Ease01(tc + 0.02f, tc + 0.24f, t)));
        }

        /// <summary>
        /// グラブの腕を横の後ろへ軽く伸ばし、グラブを力を抜いて垂らす。行き先だけでなく<b>肘の向きと手首の向きも決める</b>＝行き先だけだと、肘が下・前腕が真上に折れて
        /// グラブが空を向いた（オーナー指摘 2026-12-28）。
        /// </summary>
        private static void PoseBareHandGloveArm(Actor a, Transform gu, Transform gl, Transform gh, Vector3 fwd, Vector3 right, Vector3 up, float w)
        {
            if (w <= 0f) return;
            Transform mid = a.Animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal), ip = a.Animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal),
                lp = a.Animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
            if (mid == null || ip == null || lp == null) return;
            float len = Vector3.Distance(gu.position, gl.position) + Vector3.Distance(gl.position, gh.position);
            var dir = (-right * 0.80f - fwd * 0.45f - up * 0.38f).normalized;
            DuelIk.TwoBoneIk(gu, gl, gh, Vector3.Lerp(gh.position, gu.position + dir * (len * 0.93f), w), 0f, -fwd * 0.8f + up * 0.3f);
            // 手首: 指は前腕の先へ力を抜いて垂らし、掌（グラブの口）は下・体の側へ向ける
            var fore = (gh.position - gl.position).normalized;
            var fingers = (fore - up * 0.5f).normalized;
            var palm = right * 0.25f + fwd * 0.55f - up * 0.6f;
            var now = mid.position - gh.position;
            var palmNow = -Vector3.Cross(now, ip.position - lp.position);   // 左手の掌の向き
            var q = Quaternion.LookRotation(fingers, palm) * Quaternion.Inverse(Quaternion.LookRotation(now, palmNow));
            gh.rotation = Quaternion.Slerp(Quaternion.identity, q, w) * gh.rotation;
        }

        // ── 実測（撮影・画面テスト用） ───────────────────────────

        /// <summary>【テスト用】素手でつかむ場面の、いま描かれている姿勢の実測（対象外は false）。</summary>
        /// <param name="handBallM">投げる手の中心と、描かれている球の距離[m]。</param>
        /// <param name="grabKneeDeg">踏み込む足（投げる手の側）の膝の角度[度]（180＝伸び切り）。</param>
        /// <param name="throwKneeDeg">反対の足の膝の角度[度]。</param>
        /// <param name="comY">重心の高さ[m]（腰0.45・胸0.40・頭0.15）。</param>
        /// <param name="grabFootAheadM">踏み込む足の足首が、腰より前にある距離[m]（後ろなら負）。</param>
        public bool BareHandPoseForTest(out float handBallM, out float grabKneeDeg, out float throwKneeDeg, out float comY, out float grabFootAheadM)
        {
            handBallM = grabKneeDeg = throwKneeDeg = comY = grabFootAheadM = 0f;
            var a = _rt.Active && _rt.BareHand && _root != null ? FielderActor(_rt.Who) : null;
            if (a?.Animator == null || _ball == null) return false;
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            handBallM = Vector3.Distance(HandCenter(B(HumanBodyBones.RightHand), B(HumanBodyBones.RightMiddleProximal)), _ball.transform.position);
            float Knee(HumanBodyBones u, HumanBodyBones l, HumanBodyBones f) => Vector3.Angle(B(u).position - B(l).position, B(f).position - B(l).position);
            grabKneeDeg = Knee(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
            throwKneeDeg = Knee(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
            float Y(HumanBodyBones b) => _root.transform.InverseTransformPoint(B(b).position).y - a.GroundY;
            comY = Y(HumanBodyBones.Hips) * 0.45f + Y(HumanBodyBones.Chest) * 0.40f + Y(HumanBodyBones.Head) * 0.15f;
            float yaw = _loco.TryGetValue(_rt.Who, out var st) ? st.Yaw : 0f;
            var fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            grabFootAheadM = Vector3.Dot(_root.transform.InverseTransformPoint(B(HumanBodyBones.RightFoot).position)
                - _root.transform.InverseTransformPoint(B(HumanBodyBones.Hips).position), fwd);
            return true;
        }

        /// <summary>【テスト用】素手でつかむ野手のグラブの腕。肘の角度[度]（180＝伸び切り）と、グラブが肩より上にある量[m]（下なら負）。</summary>
        public bool BareHandGloveForTest(out float elbowDeg, out float aboveShoulderM)
        {
            elbowDeg = aboveShoulderM = 0f;
            var a = _rt.Active && _rt.BareHand && _root != null ? FielderActor(_rt.Who) : null;
            if (a?.Animator == null) return false;
            Vector3 P(HumanBodyBones b) => a.Animator.GetBoneTransform(b).position;
            elbowDeg = Vector3.Angle(P(HumanBodyBones.LeftUpperArm) - P(HumanBodyBones.LeftLowerArm), P(HumanBodyBones.LeftHand) - P(HumanBodyBones.LeftLowerArm));
            aboveShoulderM = DuelCatcherPose.MittCenter(a.Animator).y - P(HumanBodyBones.LeftUpperArm).y;
            return true;
        }
    }
}
