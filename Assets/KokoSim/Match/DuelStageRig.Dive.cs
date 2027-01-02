using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 内野手の横っ飛び（グラブの側へ飛ぶ・試作 2027-01-02）。逆シングルの側の滑り込み（<see cref="PoseSlideStop"/>）と対の動きで、
    /// 出す条件・道の作り方・engine の結果を変えないことは同じ。時刻の u は、球が横を通る（捕る）時刻からの秒。
    /// <list type="bullet">
    /// <item>飛び出し〜腹で滑る: 走者が頭から滑る収録（踏み切って約0.3秒低く飛び、約1m滑る）</item>
    /// <item>起き上がり: 守備の横っ飛びの収録の後半だけ（腹ばい→手とひざ→立つ）。前半は体が横へ伸びて浮き、丸まって転がるので使わない（#674）</item>
    /// <item>グラブを伸ばす腕・球を追う顔は、ここで作る</item>
    /// </list>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private const string DiveDownClip = "AA_Baseball_Offense_Base_Sliding_Type02_Succ", DiveUpClip = "AA_Baseball_Defender_Movement_Sprint_Diving_Catch";

        /// <summary>検査・見比べ用: 横っ飛びを出さない。</summary>
        internal static bool DiveOff;

        // ── 体の置き場所 ──
        /// <summary>腹ばいで伸ばし切ったとき、腰から見てグラブがどれだけ進む先・本塁側にあるか[m]と、届かない場面でグラブの先に空ける距離[m]。</summary>
        private const float DvReachM = 1.22f, DvSideM = 0.02f, DvMissM = 0.20f;
        /// <summary>置き場所を作り直し始める秒（球が来る前）・球が来てから滑る距離[m]・滑り終わる秒。</summary>
        private const float DvTrackSec = 0.72f, DvGlideM = 0.85f, DvStop = 0.46f;
        /// <summary>「あと何m足りなかった」の上限に足す量[m]。滑り込みより遠くへ体を投げ出す。</summary>
        private const float DvExtraLeftM = 0.35f;

        // ── 時刻[u] ──
        /// <summary>重ね始め・重ね切り・下の収録へ渡し始め・渡し切り。</summary>
        private const float DvInFrom = -0.72f, DvInFull = -0.46f, DvOutFrom = 1.52f, DvOutTo = 1.86f;
        /// <summary>飛び出し〜腹ばいの収録の時刻の割り当て（u, 収録の秒）。</summary>
        private static readonly Vector2[] DvDownKeys = { new(-0.72f, 0.24f), new(0f, 0.95f), new(0.46f, 1.42f), new(1.1f, 1.60f) };
        /// <summary>起き上がりの収録の時刻の割り当て。腹ばいのまま球を見送ってから起きる。</summary>
        private static readonly Vector2[] DvUpKeys = { new(0.56f, 1.42f), new(0.90f, 1.52f), new(1.60f, 2.24f), new(1.86f, 2.45f) };
        /// <summary>2本の収録をつなぐ間。</summary>
        private const float DvMixFrom = 0.58f, DvMixTo = 1.02f;
        /// <summary>沈んだぶん体を持ち上げる量が変わってよい速さ[m/秒]。姿勢をつなぐ間に一瞬だけ沈む足に合わせると、腰が1コマで8cm跳ねる。</summary>
        private const float DvLiftMps = 0.45f, DvLiftInMps = 3f;   // 飛び始めは、沈んだ足先にすぐ合わせる

        // ── 捕って、起き上がって投げる（遠い一塁へ。ひざ立ちではノーバウンドで届かない・オーナー指摘 2027-01-02） ──
        /// <summary>動きを作ってある長さ（捕ってから投げるまで）と、出せる下限[秒]。</summary>
        private const float DvGetUpHold = 1.34f, DvGetUpMinHold = 1.08f;
        private static readonly Vector2[] DvGetUpDownKeys = { new(-0.72f, 0.24f), new(0f, 0.95f), new(0.32f, 1.38f), new(1.0f, 1.50f) };
        private static readonly Vector2[] DvGetUpUpKeys = { new(0.20f, 1.42f), new(0.42f, 1.54f), new(0.96f, 2.18f), new(1.20f, 2.40f) };
        private const float DvGetUpMixFrom = 0.20f, DvGetUpMixTo = 0.58f;
        /// <summary>起きながら投げる向きへ体を回す間と割合、送球の収録へ渡す間。</summary>
        private const float DvGetUpTurnFrom = 0.50f, DvGetUpTurnTo = 0.96f, DvGetUpTurnShare = 0.75f, DvGetUpOutFrom = 0.92f, DvGetUpOutTo = 1.18f;

        // ── 捕って、ひざ立ちのまま投げる（一塁が近い二塁手と、肩がまれに強い選手） ──
        /// <summary>捕ってから投げるまでの下限[秒]と、動きを作ってある長さ[秒]（実際の長さに合わせて伸び縮みさせる）。</summary>
        private const float DvMinHold = 0.80f, DvCatchHold = 0.88f;
        /// <summary>捕るときの起き上がりの割り当てと、2本の収録をつなぐ間。腹で止まったらすぐ手をついて、片ひざ立ちまで。</summary>
        private static readonly Vector2[] DvCatchDownKeys = { new(-0.72f, 0.24f), new(0f, 0.95f), new(0.30f, 1.36f), new(0.9f, 1.50f) };
        private static readonly Vector2[] DvCatchUpKeys = { new(0.14f, 1.42f), new(0.34f, 1.56f), new(0.66f, 1.86f), new(0.90f, 1.94f), new(1.10f, 1.98f), new(1.60f, 2.45f) };
        private const float DvCatchMixFrom = 0.16f, DvCatchMixTo = 0.50f;
        /// <summary>上半身を送球の収録へ渡す間と、腰を投げる向きへ回す割合。</summary>
        private const float DvArmFrom = 0.50f, DvArmTo = 0.80f, DvTurnShare = 0.7f;

        // ── 持ち替え: 投げる手がグラブの中へ球を取りに行き、手の中に収めてから離れる（手が離れたまま球だけが渡ると、球が自分で動いて見える・オーナー指摘 2027-01-02） ──
        /// <summary>手がグラブへ向かい始める・届く u（起き上がる／ひざ立ち）。</summary>
        private const float DvGetUpMeetFrom = 0.52f, DvGetUpMeet = 0.82f, DvKneeMeetFrom = 0.20f, DvKneeMeet = 0.43f;
        /// <summary>手の中へ移し始める u と、移し切るまでの秒。両手が合わさっている間に終える。</summary>
        private const float DvGetUpTake = 0.85f, DvKneeTake = 0.45f, DvTakeSec = 0.05f;
        /// <summary>球を握る所（手首から中指の付け根までの割合・手のひら側へ出す量[m]）と、指を閉じる割合（1＝こぶし）。</summary>
        private const float DvGripAlong = 0.95f, DvGripPalmM = 0.042f, DvGripClose = 0.55f;
        /// <summary>投げた後、脚を下の収録へ渡す間[秒]（投げた時刻から）。</summary>
        private const float DvStandFrom = 0.16f, DvStandTo = 0.72f;

        /// <summary>横っ飛びの絵を出せるか（純関数）。どの打球で飛ぶかは engine が決める。ここで見るのは、捕ってから投げるまでに動きが収まるかだけ。</summary>
        internal static bool DiveCatchFits(InfieldDive dive, float hold) => dive != InfieldDive.None && hold >= (dive == InfieldDive.GetUp ? DvGetUpMinHold : DvMinHold);

        private const int DvDownFrames = 110, DvUpFrames = 160;
        private static string[] _dvPaths; private static Quaternion[][] _dvRot, _dvUpRot; private static Vector3[] _dvHipsPos, _dvUpHipsPos; private static Quaternion[] _dvHipsRot, _dvUpHipsRot; private static float[] _dvYaw, _dvUpYaw;

        private void BakeDive()
        {
            if (_dvRot != null && _dvUpRot != null) return;
            BakeSlideClip(DiveDownClip, DvDownFrames, out _dvPaths, out var down, out _dvHipsPos, out _dvHipsRot, out _dvYaw);
            BakeSlideClip(DiveUpClip, DvUpFrames, out _, out _dvUpRot, out _dvUpHipsPos, out _dvUpHipsRot, out _dvUpYaw);
            _dvRot = _dvUpRot != null ? down : null;
        }

        /// <summary>球が来る何秒前から飛ぶ動きに入るか: ふつうは <see cref="DvTrackSec"/>、反応してから間が無い速い打球では、走り出す時刻から（打った瞬間に飛び始めない）。</summary>
        private static float DvLead(PlaybackPlay play, FieldPosition who, float tc)
            => play.Moves != null && play.Moves.TryGetValue(who, out var legs) && legs.Count > 0 ? Mathf.Clamp(tc - (float)legs[0].T0, DvMinLead, DvTrackSec) : DvTrackSec;

        /// <summary>飛ぶ動きの長さの下限[秒]（これより短いと、構えから1コマで横になる）。</summary>
        private const float DvMinLead = 0.40f;

        private static float DvKey(Vector2[] keys, float u)
        {
            float c = keys[0].y; for (int i = 1; i < keys.Length; i++) if (u >= keys[i - 1].x) c = Mathf.Lerp(keys[i - 1].y, keys[i].y, Mathf.InverseLerp(keys[i - 1].x, keys[i].x, u)); return c;
        }

        private static (int K, float F) DvFrame(float clipSec, int frames) { float f = Mathf.Clamp(clipSec / SlBakeStep, 0f, frames - 1.001f); return ((int)f, f - (int)f); }

        private void PoseDiveBody(SlideTrack s, float t, float u)
        {
            var root = _root.transform; var hips = s.T[0]; var an = s.A.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            for (int i = 0; i < s.T.Length; i++) if (s.T[i] != null) s.Base[i] = s.T[i].localRotation;
            s.BaseHips = hips.localPosition; var baseRot = hips.rotation; var basePos = hips.position;
            Vector3 up = root.up, dir = root.TransformDirection(s.Ahead), side = root.TransformDirection(s.Home);
            bool caught = s.Result == SlideResult.Catch; float after = t - s.TRelease;
            float w = Ssr(s.InFrom, s.InFull, u) * (1f - (!caught ? Ssr(DvOutFrom, DvOutTo, u) : s.GetUp ? Ssr(DvGetUpOutFrom, DvGetUpOutTo, u) : Ssr(DvStandFrom, DvStandTo, after))), arm = caught && !s.GetUp ? Ssr(DvArmFrom, DvArmTo, u) : 0f;   // arm＝上半身を送球の収録へ渡した割合
            var spine = B(HumanBodyBones.Spine); var baseSpine = spine.rotation;
            if (w > 0f)
            {
                var (k, kf) = DvFrame(DvKey(!caught ? DvDownKeys : s.GetUp ? DvGetUpDownKeys : DvCatchDownKeys, u), DvDownFrames); var (j, jf) = DvFrame(DvKey(!caught ? DvUpKeys : s.GetUp ? DvGetUpUpKeys : DvCatchUpKeys, u), DvUpFrames); float g = !caught ? Ssr(DvMixFrom, DvMixTo, u) : s.GetUp ? Ssr(DvGetUpMixFrom, DvGetUpMixTo, u) : Ssr(DvCatchMixFrom, DvCatchMixTo, u);
                for (int i = 1; i < s.T.Length; i++) if (s.T[i] != null) s.T[i].localRotation = Quaternion.Slerp(Quaternion.Slerp(_dvRot[k][i], _dvRot[k + 1][i], kf), Quaternion.Slerp(_dvUpRot[j][i], _dvUpRot[j + 1][i], jf), g);
                // 2本の収録は腹ばいの向きが違う＝つなぐ所の頭の向きをそろえる。飛び出しの収録は、腹ばいの頭の向きを進む向きに合わせる
                int land = DvFrame(DvDownKeys[1].y, DvDownFrames).K, lie = DvFrame(DvUpKeys[0].y, DvUpFrames).K;
                var down = Quaternion.Euler(0f, s.Yaw - _dvYaw[land], 0f) * Quaternion.Slerp(_dvHipsRot[k], _dvHipsRot[k + 1], kf); var rise = Quaternion.Euler(0f, s.Yaw - _dvUpYaw[lie], 0f) * Quaternion.Slerp(_dvUpHipsRot[j], _dvUpHipsRot[j + 1], jf);
                float y = Mathf.Lerp(Mathf.Lerp(_dvHipsPos[k].y, _dvHipsPos[k + 1].y, kf), Mathf.Lerp(_dvUpHipsPos[j].y, _dvUpHipsPos[j + 1].y, jf), g);
                var place = s.A.Go.transform.localPosition; hips.rotation = root.rotation * Quaternion.Slerp(down, rise, g); hips.position = root.TransformPoint(new Vector3(place.x, s.A.GroundY + y, place.z));
                if (s.GetUp && u > DvGetUpTurnFrom)   // 起きながら、投げる向きへ体を回す
                {
                    float turn = Vector3.SignedAngle(Vector3.ProjectOnPlane(hips.rotation * Vector3.forward, up), Vector3.ProjectOnPlane(baseRot * Vector3.forward, up), up); hips.rotation = Quaternion.AngleAxis(turn * DvGetUpTurnShare * Ssr(DvGetUpTurnFrom, DvGetUpTurnTo, u), up) * hips.rotation;
                }
                if (arm > 0f)   // 腰は投げる向きへ回し、胸から上は送球の収録の向きのまま＝腕の振りと投げる先が合う
                {
                    float turn = Vector3.SignedAngle(Vector3.ProjectOnPlane(hips.rotation * Vector3.forward, up), Vector3.ProjectOnPlane(baseRot * Vector3.forward, up), up); hips.rotation = Quaternion.AngleAxis(turn * DvTurnShare * arm, up) * hips.rotation;
                }
                float floor = root.position.y + s.A.GroundY + 0.03f;
                DiveLegClear(B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg), B(HumanBodyBones.LeftFoot), B(HumanBodyBones.LeftToes), floor, up); DiveLegClear(B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg), B(HumanBodyBones.RightFoot), B(HumanBodyBones.RightToes), floor, up);
                DiveGlove(s, u, dir, side, up);
                if (caught) DiveTakeBall(s, u, dir, side, up);
                if (arm > 0f)
                {
                    var own = spine.rotation; for (int i = 1; i < s.T.Length; i++) if (s.T[i] != null && s.T[i] != spine && s.T[i].IsChildOf(spine)) s.T[i].localRotation = Quaternion.Slerp(s.T[i].localRotation, s.Base[i], arm);
                    spine.rotation = Quaternion.Slerp(own, baseSpine, arm);
                }
                if (w < 1f)   // 下で流れている収録と混ぜる
                {
                    hips.rotation = Quaternion.Slerp(baseRot, hips.rotation, w); hips.position = Vector3.Lerp(basePos, hips.position, w);
                    for (int i = 1; i < s.T.Length; i++) if (s.T[i] != null) s.T[i].localRotation = Quaternion.Slerp(s.Base[i], s.T[i].localRotation, w);
                }
            }
            if ((u < 0f || s.GetUp) && w < 1f)   // 構えから飛ぶ姿勢へ・起きて送球へ混ざる間に沈む足は、ひざを曲げて地面に乗せる（体を持ち上げると、腰が14cm跳ねる）
            {
                DiveFootUp(B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg), B(HumanBodyBones.LeftFoot), B(HumanBodyBones.LeftToes), root.position.y + s.A.GroundY - 0.01f, up, dir); DiveFootUp(B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg), B(HumanBodyBones.RightFoot), B(HumanBodyBones.RightToes), root.position.y + s.A.GroundY - 0.01f, up, dir);
            }
            {   // 足・ひざ・手が地面へ沈んだら、沈んだぶん体を持ち上げる
                float low = float.MaxValue; foreach (var b in DvLow) if (B(b) is { } j && j != null) low = Mathf.Min(low, j.position.y); low -= root.position.y + s.A.GroundY + Mathf.Lerp(SlToeSinkRunM, 0.02f, w * 2f);
                float lift = Mathf.Max(0f, -low); s.Lift = s.LiftT < t - 0.2f || s.LiftT > t ? lift : Mathf.MoveTowards(s.Lift, lift, (u < 0f ? DvLiftInMps : DvLiftMps) * (t - s.LiftT)); s.LiftT = t;
                hips.position += up * s.Lift;
            }
            if (caught) DiveFingers(s, u, after);
            DiveWatchBall(s, u, up);
        }

        /// <summary>ひざ・足が地面より沈んでいたら、脚の付け根（ひざより先だけ沈むなら、ひざ）を回して地面に沿わせる。</summary>
        private static void DiveLegClear(Transform hip, Transform knee, Transform foot, Transform toe, float floor, Vector3 up)
        {
            if (hip == null || knee == null || foot == null) return;
            void Raise(Transform pivot, Transform end)
            {
                if (end == null) return; for (int pass = 0; pass < 2; pass++)
                {
                    float sink = floor - end.position.y; var arm = end.position - pivot.position; var axis = Vector3.Cross(arm, up); if (sink <= 0f || axis.sqrMagnitude < 1e-5f) return;
                    pivot.rotation = Quaternion.AngleAxis(Mathf.Asin(Mathf.Clamp(sink / axis.magnitude, 0f, 0.7f)) * Mathf.Rad2Deg, axis.normalized) * pivot.rotation;
                }
            }
            Raise(hip, knee); Raise(knee, foot); Raise(knee, toe);
        }

        private static void DiveFootUp(Transform hip, Transform knee, Transform foot, Transform toe, float floor, Vector3 up, Vector3 ahead)
        {
            if (hip == null || knee == null || foot == null) return; float sink = floor - (toe != null ? Mathf.Min(toe.position.y, foot.position.y) : foot.position.y); if (sink <= 0f) return;
            var rot = foot.rotation; DuelIk.TwoBoneIk(hip, knee, foot, foot.position + up * sink, 0f, ahead); foot.rotation = rot;
        }

        private static readonly HumanBodyBones[] DvLow = { HumanBodyBones.LeftToes, HumanBodyBones.RightToes, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightHand };

        /// <summary>グラブの手: 飛びながら進む先へ伸ばし切り、地面すれすれで、面を本塁側（球の来る側）へ向ける。</summary>
        private void DiveGlove(SlideTrack s, float u, Vector3 dir, Vector3 side, Vector3 up)
        {
            var an = s.A.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b); var root = _root.transform; var hips = s.T[0];
            Transform la = B(HumanBodyBones.LeftUpperArm), le = B(HumanBodyBones.LeftLowerArm), lh = B(HumanBodyBones.LeftHand), lm = B(HumanBodyBones.LeftMiddleProximal), li = B(HumanBodyBones.LeftIndexProximal), ll = B(HumanBodyBones.LeftLittleProximal);
            if (la == null || le == null || lh == null || lm == null || li == null || ll == null) return;
            bool caught = s.Result == SlideResult.Catch; float take = caught ? Ssr(0.08f, 0.42f, u) : 0f; float reach = Ssr(-0.46f, -0.04f, u) * (1f - (!caught ? Ssr(0.55f, 0.95f, u) : 0f)); if (reach <= 0f) return;
            float ground = root.position.y + s.A.GroundY; var target = hips.position + dir * (DvReachM + 0.08f * Ssr(-0.12f, 0.02f, u)) + side * DvSideM; target.y = ground + Mathf.Lerp(0.45f, s.Ball.y, Ssr(-0.30f, -0.02f, u));
            if (caught)   // 球の所で捕り、捕ったら胸の前へ引き寄せる
            {
                var ball = root.TransformPoint(new Vector3(s.Ball.x, s.A.GroundY + s.Ball.y, s.Ball.z)); target = Vector3.Lerp(target, ball, Ssr(-0.12f, 0f, u) * (1f - Ssr(0.02f, 0.10f, u)));
                var ra = B(HumanBodyBones.RightUpperArm); float near = s.GetUp ? Ssr(0.50f, 0.80f, u) : 0f;   // 起き上がるときは、顔の前を横切らない高さまで下げながら、投げる手の届く右胸の前へ寄せる
                if (ra != null) target = Vector3.Lerp(target, Vector3.Lerp(la.position, ra.position, 0.5f + 0.2f * near) + (dir * 0.6f + side * 0.8f).normalized * Mathf.Lerp(0.30f, 0.24f, near) - up * Mathf.Lerp(0.08f, 0.30f, near), take);
            }
            var was = lh.rotation; var from = lh.position; var fingers = (dir * 0.95f - up * 0.25f).normalized; var palm = (side + up * 0.15f).normalized; var elbow = (-side * 0.7f + up * 0.5f).normalized;
            for (int pass = 0; pass < 3; pass++)   // 手の向きで手首からグラブの中心までのずれが変わる＝繰り返して合わせる
            {
                TurnHand(lh, lm, li, ll, fingers, Vector3.ProjectOnPlane(palm, fingers).normalized, 1f);
                var off = (lm.position - lh.position) * 0.5f; var keep = lh.rotation; DuelIk.TwoBoneIk(la, le, lh, Vector3.Lerp(from, target - off, reach), 0f, elbow); lh.rotation = keep;
            }
            lh.rotation = Quaternion.Slerp(was, lh.rotation, reach);
        }

        /// <summary>
        /// 投げる手: グラブの手のひら側から球を取りに入り、くぼみの球を握る。握った後は、送球の収録へ渡るにつれて両手が離れる。
        /// 甲の側から寄せると、手がグラブを突き抜ける（滑り込みの <see cref="PoseSlideHands"/> と同じ）。
        /// </summary>
        private void DiveTakeBall(SlideTrack s, float u, Vector3 dir, Vector3 side, Vector3 up)
        {
            float meet = s.GetUp ? Ssr(DvGetUpMeetFrom, DvGetUpMeet, u) : Ssr(DvKneeMeetFrom, DvKneeMeet, u); if (meet <= 0f) return; var an = s.A.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            Transform lh = B(HumanBodyBones.LeftHand), lm = B(HumanBodyBones.LeftMiddleProximal), li = B(HumanBodyBones.LeftIndexProximal), ll = B(HumanBodyBones.LeftLittleProximal);
            Transform ra = B(HumanBodyBones.RightUpperArm), re = B(HumanBodyBones.RightLowerArm), rh = B(HumanBodyBones.RightHand), rm = B(HumanBodyBones.RightMiddleProximal), ri = B(HumanBodyBones.RightIndexProximal), rl = B(HumanBodyBones.RightLittleProximal);
            if (lh == null || lm == null || li == null || ll == null || ra == null || re == null || rh == null || rm == null || ri == null || rl == null) return;
            var open = PalmNormal(lh, lm, li, ll); var ball = GlovePocketWorld(s.A) + open * 0.02f; var from = DiveGrip(rh, rm, ri, rl, 1f); var via = ball + open * 0.26f - up * 0.04f; var at = Vector3.Lerp(Vector3.Lerp(from, via, meet), Vector3.Lerp(via, ball, meet), meet);
            for (int pass = 0; pass < 3; pass++)   // 手の向きで、手首から握る所までのずれが変わる＝繰り返して合わせる
            {
                DuelIk.TwoBoneIk(ra, re, rh, at - (DiveGrip(rh, rm, ri, rl, 1f) - rh.position), 0f, (-side * 0.3f - dir * 0.5f - up * 0.6f).normalized);
                var arm = (rh.position - re.position).normalized; TurnHand(rh, rm, rl, ri, arm, Vector3.ProjectOnPlane(-open, arm).normalized, meet);   // 右手は人差し指と小指の並びが逆
            }
        }

        /// <summary>投げる手の、球を握る所: 手のひらの側の、指の付け根。手の中心に置くと、球が手首に埋まって見える。</summary>
        private static Vector3 DiveGrip(Transform hand, Transform middle, Transform index, Transform little, float mirror)
            => Vector3.Lerp(hand.position, middle.position, DvGripAlong) + PalmNormal(hand, middle, little, index) * (mirror * DvGripPalmM);

        private Vector3 DiveGripNow(Actor a)
        {
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b); return _root.transform.InverseTransformPoint(DiveGrip(B(HumanBodyBones.RightHand), B(HumanBodyBones.RightMiddleProximal), B(HumanBodyBones.RightIndexProximal), B(HumanBodyBones.RightLittleProximal), MirrorSign(a)));
        }

        /// <summary>投げる手の指: 開いて取りに行き、球を包んで、投げたら開く。</summary>
        private static void DiveFingers(SlideTrack s, float u, float after)
        {
            float take = s.GetUp ? DvGetUpTake : DvKneeTake; float w = Ssr(take - 0.25f, take - 0.08f, u) * (1f - Ssr(0f, 0.10f, after)); if (w > 0f) HbHand(s.A.Animator, false, HbMix(HandShapes.Open, HandShapes.Grip, DvGripClose * Ssr(take - 0.04f, take + DvTakeSec, u)), w);
        }

        private static Vector3 GlovePocketWorld(Actor a) => a.GloveProp != null ? a.GloveProp.TransformPoint(a.GlovePocketLocal) : DuelCatcherPose.MittCenter(a.Animator);

        /// <summary>顔: 飛ぶ前から球を追い、抜けた球を腹ばいのまま見送る。</summary>
        private void DiveWatchBall(SlideTrack s, float u, Vector3 up)
        {
            bool caught = s.Result == SlideResult.Catch; float w = Ssr(SlLookFrom, SlLookFrom + 0.22f, u) * (1f - (caught ? Ssr(0.30f, 0.56f, u) : Ssr(0.95f, 1.25f, u))); if (w <= 0.001f) return;
            var an = s.A.Animator; var head = an.GetBoneTransform(HumanBodyBones.Head); var neck = an.GetBoneTransform(HumanBodyBones.Neck); if (head == null) return;
            var b = PlaybackEvaluator.BallAt(_fieldPlay, caught ? s.TCatch + Mathf.Min(u, -0.02f) : s.StepT); var seen = s.Ball; if (b.HasValue) { seen = new Vector3((float)b.Value.X, (float)b.Value.H, (float)b.Value.Y); seen.x *= MirrorSign(s.A); }
            var look = Vector3.Lerp(_root.transform.TransformPoint(seen), DuelCatcherPose.MittCenter(an), caught ? Ssr(-0.05f, 0.05f, u) : 0f) - head.position; var flat = Vector3.ProjectOnPlane(look, up); if (flat.sqrMagnitude < 1e-4f) return;
            var front = _root.transform.TransformDirection(s.Ahead + s.Home * 0.35f).normalized; float off = Vector3.SignedAngle(front, flat, up); if (Mathf.Abs(off) > DvLookDeg) flat = Quaternion.AngleAxis(Mathf.Sign(off) * DvLookDeg, up) * front * flat.magnitude;
            float pitch = Mathf.Min(Mathf.Atan2(-Vector3.Dot(look, up), flat.magnitude) * Mathf.Rad2Deg, SlFaceDownDeg); var to = Quaternion.AngleAxis(pitch, Vector3.Cross(up, flat.normalized)) * flat.normalized;
            var goal = Quaternion.LookRotation(to, up) * Quaternion.Inverse(Quaternion.LookRotation(s.A.HeadFwdLocal, s.A.HeadUpLocal));
            var from = head.rotation; if (neck != null) neck.rotation = Quaternion.Slerp(Quaternion.identity, goal * Quaternion.Inverse(from), 0.5f * w) * neck.rotation;
            head.rotation = Quaternion.Slerp(from, goal, w);
        }

        // ── 検査用 ──
        internal bool IsDiveForTest => _sl is { Dive: true };
        /// <summary>飛ぶ向き（ステージの座標・水平）。</summary>
        internal Vector3 DiveDirForTest => _sl == null ? Vector3.forward : new Vector3(_sl.Dir.x, 0f, _sl.Dir.y);

        /// <summary>腹ばいで首を振り向ける角度の上限[度]（進む向きから）。</summary>
        private const float DvLookDeg = 70f;
    }
}
