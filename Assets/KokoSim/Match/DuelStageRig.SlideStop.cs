using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 内野手の逆シングルのスライディング捕球（design-18 §4.5-㊵・横っ飛びではない）。グラブと反対の側へ全力に近い速さで走ってきた
    /// 内野手が、グラブの側のすねをたたんで滑り込みながら逆シングルで捕り、前に出した投げる手の側の足で地面をつかんで立ち上がり、
    /// 来た方へ投げ返す（近い塁へは、進む先へもそのままトスする）。
    ///
    /// <list type="bullet">
    /// <item>下半身は、走者の足からのスライディングの収録（座って滑る → 前の足で立つ）。守備用のスライディング捕球の収録は、
    /// 捕った後に仰向けへ転がるので使わない（#674 で廃止）</item>
    /// <item>上半身・グラブ・顔・持ち替えはここで作る</item>
    /// <item>下で流れている走り・捕球・送球の収録には触らず、滑っている間だけ上から重ねる。捕る・投げる時刻は engine のまま</item>
    /// <item>体の置き場所は、捕る瞬間も滑り続けて少し先で止まるように、減速の仕方だけを変える</item>
    /// </list>
    /// 時刻の「u」は捕る時刻からの秒（<see cref="SlideTrack.U"/>）。骨を回す計算は、左投げでも鏡を外した空間で行う（<see cref="PoseRunningThrow"/> と同じ）。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private const string SlideStopClip = "AA_Baseball_Offense_Base_Sliding_Type01_Succ";

        // ── 出す場面 ──
        /// <summary>
        /// 守備範囲の端まであと何m余っていた打球までを対象にするか（<see cref="PlaybackPlay.ReachLeftM"/>。0＝あと少しで抜けていた）。
        /// 普通に走っていては届かない打球だけを滑って捕る（オーナー指摘 2026-12-29）。失敗も合わせて、200試合の実測で約3試合に1回。
        /// 二塁へ送る場面は、もともと少ないので緩める。
        /// </summary>
        private const float SlMaxLeftM = 0.5f, SlMaxLeftToSecondM = 0.75f;
        /// <summary>逆シングルの側へ走る速さの下限[m/s]（捕る直前0.3秒の平均。前後の動きが主なら滑らない）。</summary>
        private const float SlMinSpeed = 3.0f;
        /// <summary>弾いた球を起き上がって追う速さ（平均）の上限[m/s]。足の運びが追いつく遅さに。</summary>
        private const float SlChaseMaxMps = 1.8f;
        /// <summary>捕ってから投げるまでの下限[秒]（これより短いと、立ち上がって投げるのが間に合わない）と、捕る球の高さの上限[m]。</summary>
        private const float SlMinHold = 0.78f, SlMaxBallM = 0.45f;
        /// <summary>二塁へ送る（併殺を狙う）ときの下限[秒]。engine は捕って約0.6秒で投げるので、捕ってから先の動きを速めて間に合わせる。</summary>
        private const float SlMinHoldToSecond = 0.55f;
        /// <summary>
        /// 投げる向きと進む向きの内積の上限（負＝来た方へ投げ返す）。先へ強く投げるには体を半回転させることになる。
        /// トスの距離（<see cref="FieldThrowTossMaxDistM"/>）なら胸を向けて渡すだけなので、先へでもよい（二塁手が二塁へ）。
        /// </summary>
        private const float SlThrowBackMax = -0.2f;

        /// <summary>弾いてから拾い直すまでの下限[秒]（これより短いと起き上がれない）。</summary>
        private const float SlMinPickUp = 0.66f;
        /// <summary>弾いた後、片ひざのまま球を目で探す秒の上限。</summary>
        private const float SlSearchSec = 0.5f;
        /// <summary>抜ける場面: あと何m足りなかった打球までを対象にするか・グラブの先に空ける距離[m]・滑った後の動きの速さの倍率（急いで投げないので、ゆっくり起きる）。</summary>
        private const float SlMissLeftM = 0.25f, SlMissM = 0.22f, SlMissPace = 0.7f;
        /// <summary>同・走る速さ（平均）の上限[m/s]と、走りのうち真横の割合の下限。前へ斜めに詰めていると、抜けた球が足元に紛れる。</summary>
        private const float SlMissMaxMps = 6.3f, SlMissSideways = 0.8f;
        /// <summary>
        /// 抜ける場面の「あと何m足りなかった」の上限。三塁手・一塁手の線の側は、判定の守備範囲をそのぶん縮めてある（issue #3665）ので、
        /// 縮めた量を足す＝体は球のすぐそばまで行けている打球。走って間に合うか・真横へ動いているかは、ほかの場面と同じ条件で見る。
        /// </summary>
        private static float SlideMissLimitM(FieldPosition who, Vector2 from, PlaybackPlay play)
        {
            float cut = who == FieldPosition.ThirdBase ? (float)SlCoeff.ThirdBaseLineSideReachCutM : who == FieldPosition.FirstBase ? (float)SlCoeff.FirstBaseLineSideReachCutM : 0f;
            if (cut <= 0f || PlaybackEvaluator.BallAt(play, play.Ball[0].T0 + 0.5) is not { } b) return SlMissLeftM;
            bool lineSide = b.X * from.x > 0.0 && Mathf.Abs((float)b.X) * from.y > Mathf.Abs(from.x) * (float)b.Y;
            return lineSide ? SlMissLeftM + cut : SlMissLeftM;
        }

        private static readonly KokoSim.Engine.Match.Fielding.FieldingCoefficients SlCoeff = new();

        /// <summary>抜ける場面を探す範囲（本塁からの距離[m]）。</summary>
        private const float SlInfieldM = 46f;

        // ── 時刻[u] ──
        /// <summary>重ね始め・重ね切り・滑り終わり・送球の収録へ渡し始め・渡し切り。</summary>
        private const float SlInFrom = -0.54f, SlInFull = -0.34f, SlStop = 0.32f, SlOutFrom = 0.34f, SlOutTo = 0.72f;
        /// <summary>球を目で追い始める。</summary>
        private const float SlLookFrom = -1.05f;
        /// <summary>走者の収録の時刻の割り当て（u, 収録の秒）。捕るまでは収録の速さ、立ち上がりは送球に間に合うよう速回し。</summary>
        private static readonly Vector2[] SlClipKeys = { new(-0.54f, 0.04f), new(0f, 0.58f), new(0.24f, 1.16f), new(0.72f, 1.96f) };

        // ── 体の置き場所 ──
        /// <summary>置き場所を作り直し始める秒（捕る前）と、捕った後に滑る距離[m]。</summary>
        private const float SlTrackSec = 0.60f, SlGlideM = 0.68f;
        /// <summary>捕る瞬間に、腰から見てグラブがどれだけ進む先・本塁側にあるか[m]。</summary>
        private const float SlReachM = 0.92f, SlSideM = 0.24f;

        // ── 形 ──
        /// <summary>腰を本塁側へ向ける角度と、脚を進む向きへ戻す角度[度]。</summary>
        private const float SlHipsOpenDeg = 34f, SlLegsBackDeg = 36f;
        /// <summary>捕る瞬間の上体の前傾（進む向き）と、本塁側への傾き[度]。</summary>
        private const float SlLeanDeg = 52f, SlLeanSideDeg = 26f;
        /// <summary>そのうち骨盤ごと傾ける角度（進む向き・本塁側）[度]。背骨だけで倒すと体が丸まる。</summary>
        private const float SlPelvisDeg = 40f, SlPelvisSideDeg = 24f;
        /// <summary>グラブの側の肩を進む先へ出す量と、下げる量（本塁側への出を1として）。</summary>
        private const float SlShoulderAhead = 0.55f, SlShoulderDown = 0.4f;
        /// <summary>つま先の骨が地面より下がってよい高さ[m]（負）。滑っている間と、走りの収録に近い間（走りの収録でも6cmほど下がる）。</summary>
        private const float SlToeSinkM = -0.03f, SlToeSinkRunM = -0.07f;
        private static readonly HumanBodyBones[] SlToes = { HumanBodyBones.LeftToes, HumanBodyBones.RightToes, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot };
        /// <summary>顔を下げる角度の上限[度]。</summary>
        private const float SlFaceDownDeg = 58f;
        /// <summary>弾いた球の、1回目と2回目の跳ねの高さ[m]と長さ[秒]（長さは高さの自由落下で決まる）。</summary>
        private const float SlPopM = 0.42f, SlPopSec = 0.585f, SlPopM2 = 0.07f, SlPopSec2 = 0.239f;
        /// <summary>弾いた球が手前へこぼれる量（本塁側・進む先）[m]。</summary>
        private const float SlPopSideM = 0.35f, SlPopAheadM = 0.80f;
        /// <summary>抜けた球を振り返る角度の上限[度]（体の正面から）。</summary>
        private const float SlLookBackDeg = 85f;

        /// <summary>検査・見比べ用: このプレーを出さない。</summary>
        internal static bool SlideStopOff;

        /// <summary>結末。捕る・グラブで弾く・グラブの先を抜ける（どれも engine が決めた結果の写しで、ここでは決めない）。</summary>
        internal enum SlideResult { Catch, Fumble, Miss }

        private sealed class SlideTrack
        {
            public Actor A; public FieldPosition Who; public SlideResult Result;
            /// <summary>捕る（弾く・球が横を通る）時刻と、捕ったときの投げる時刻・弾いたときの拾い直す時刻。</summary>
            public float TCatch, TRelease, TPickUp;
            /// <summary>姿勢を重ね終える時刻・軸足を放し始める／放し切る時刻・体の置き場所を engine へ返し始める／返し切る時刻。</summary>
            public float PoseEnd, FootFrom, FootTo, BackFrom, BackTo;
            /// <summary>滑り終わってから先の動きの速さの倍率（1＝そのまま）。速めるときは、滑り終わりまでも同じだけ速める。</summary>
            public float Pace;
            /// <summary>滑り終わって、片ひざのまま球を目で探す秒。</summary>
            public float Hold;
            /// <summary>横っ飛び（グラブの側・DuelStageRig.Dive）か。下の寸法は、滑り込みと横っ飛びで違う。</summary>
            public bool Dive;
            /// <summary>横っ飛びで捕った後、起き上がってから投げるか（false＝ひざ立ちのまま）。engine の <see cref="InfieldDive"/> の写し。</summary>
            public bool GetUp;
            public float Stop = SlStop, Glide = SlGlideM, TrackSec = SlTrackSec;
            public float InFrom = DvInFrom, InFull = DvInFull;   // 横っ飛び: 姿勢を重ね始める・重ね切る u。速い打球では、走り出す時刻まで遅らせる
            public float Lift, LiftT = float.PositiveInfinity;   // 横っ飛び: 沈んだぶん持ち上げている量と、その時刻
            public float GlidePace => Mathf.Max(1f, Pace);
            /// <summary>捕る時刻からの秒 u。捕った後は、投げる・拾い直す時刻に合わせて伸び縮みする。</summary>
            public float U(float t) { float u = (t - TCatch) * (t > TCatch ? GlidePace : 1f); return u <= Stop ? u : Stop + Mathf.Max(0f, (u - Stop) / GlidePace - Hold) * Pace; }
            /// <summary>u（滑り終わりより後）になる時刻。</summary>
            public float TimeOf(float u) => TCatch + Stop / GlidePace + Hold + (u - Stop) / Pace;
            // 置き場所（ステージの座標 x,z）: 作り直し始めの位置と速度・捕る瞬間の位置・進む向き・捕る瞬間の速さ
            public Vector2 P0, V0, Pc, Dir; public float Vc;
            // 形（鏡を外した空間）: 進む向き・本塁側・捕る球・進む向きの yaw・本塁側へ回す符号
            public Vector3 Ahead, Home, Ball; public float Yaw, HomeSign;
            public bool Step; public int StepGen = -1; public AnimationClip StepClip; public float StepT = float.NegativeInfinity;   // 姿勢の刻み
            public Transform[] T; public Quaternion[] Base, Wrote; public Vector3 BaseHips; public bool Written;   // 重ねる前の姿勢（次のフレームの頭で戻す）
            public float Turn;
            public bool Planted; public Vector3 Foot, HeldHips; public Quaternion HeldRot;   // 軸足を留める（控えた腰はステージの座標）
        }
        private SlideTrack _sl;

        // ── 走者の収録の姿勢。隠した体で1回だけ焼き、以後は使い回す ──
        private const float SlBakeStep = 1f / 60f; private const int SlBakeFrames = 125;
        private static string[] _slPaths; private static Quaternion[][] _slRot; private static Vector3[] _slHipsPos; private static Quaternion[] _slHipsRot;

        private static string PathUnder(Transform root, Transform t) { string s = t.name; while (t != root && t.parent != null) { t = t.parent; s = t.name + "/" + s; } return s; }

        private void BakeSlideStop()
        {
            if (_slRot == null) BakeSlideClip(SlideStopClip, SlBakeFrames, out _slPaths, out _slRot, out _slHipsPos, out _slHipsRot);
        }

        /// <summary>収録を1本、隠した体で毎秒60コマに流して、骨の向きと腰の場所・向きを控える。</summary>
        private void BakeSlideClip(string clipName, int frames, out string[] paths, out Quaternion[][] rot, out Vector3[] hipsPos, out Quaternion[] hipsRot)
            => BakeSlideClip(clipName, frames, out paths, out rot, out hipsPos, out hipsRot, out _);

        private void BakeSlideClip(string clipName, int frames, out string[] paths, out Quaternion[][] rot, out Vector3[] hipsPos, out Quaternion[] hipsRot, out float[] trunkYaw)
        {
            paths = null; rot = null; hipsPos = null; hipsRot = null; trunkYaw = null;
            var clip = LoadClip(clipName); var vendor = LoadVendorBody(); var body = vendor != null ? vendor : LoadBody(); int layer = LayerMask.NameToLayer(LayerName); if (clip == null || body == null || layer < 0) return;
            var p = SpawnActor(body, clip, Vector3.zero, 0f, _defenseColors, 0f, layer, vendor != null, rootMotion: true, tightBounds: true);
            try
            {
                var hips = p.Animator.GetBoneTransform(HumanBodyBones.Hips); var ts = hips.GetComponentsInChildren<Transform>(true); var names = new string[ts.Length]; for (int i = 0; i < ts.Length; i++) names[i] = PathUnder(hips, ts[i]);
                SetActorClip(p, clip, 0f, 0f); p.Animator.applyRootMotion = true; p.Go.transform.localPosition = Vector3.zero; p.Go.transform.localRotation = Quaternion.identity; EvaluateGraph(p, 0f);
                var r = new Quaternion[frames][]; var pos = new Vector3[frames]; var hr = new Quaternion[frames]; var yaw = new float[frames]; var neck = p.Animator.GetBoneTransform(HumanBodyBones.Neck) ?? p.Animator.GetBoneTransform(HumanBodyBones.Head);
                for (int k = 0; k < frames; k++)
                {
                    if (k > 0) EvaluateGraph(p, SlBakeStep);
                    r[k] = new Quaternion[ts.Length]; for (int i = 0; i < ts.Length; i++) r[k][i] = ts[i].localRotation;
                    pos[k] = _root.transform.InverseTransformPoint(hips.position); hr[k] = Quaternion.Inverse(_root.transform.rotation) * hips.rotation;
                    var trunk = _root.transform.InverseTransformVector(neck.position - hips.position); yaw[k] = Mathf.Atan2(trunk.x, trunk.z) * Mathf.Rad2Deg;
                }
                trunkYaw = yaw; paths = names; rot = r; hipsPos = pos; hipsRot = hr;
            }
            finally { if (p.Graph.IsValid()) p.Graph.Destroy(); Object.DestroyImmediate(p.Go); }
        }

        /// <summary>出す場面か（純関数）。reachLeft＝守備範囲の端までの余り、lateral＝逆シングルの側へ走る速さ、throwBack＝投げる向きと進む向きの内積、throwDist＝送球の距離。</summary>
        internal static bool SlideStopFits(float reachLeft, float lateral, float hold, float ballHeight, float throwBack, float throwDist, bool toSecond)
            => reachLeft <= (toSecond ? SlMaxLeftToSecondM : SlMaxLeftM) && lateral >= SlMinSpeed && hold >= (toSecond ? SlMinHoldToSecond : SlMinHold) && ballHeight <= SlMaxBallM && (throwBack <= SlThrowBackMax || throwDist <= FieldThrowTossMaxDistM);

        /// <summary>このプレーで滑って捕る内野手を決める（捕球・送球の予定の後）。</summary>
        private void PlanSlideStop(PlaybackPlay play)
        {
            _sl = null; if (SlideStopOff || _catchEvents.Count == 0 || _rt.Active) return;
            if (!PlanSlideCatch(play)) PlanSlideMiss(play);
        }

        private static Vector2 SlFielderAt(PlaybackPlay play, FieldPosition who, float t) { var q = PlaybackEvaluator.FielderAt(play, who, Mathf.Max(0f, t)).Pos; return new Vector2((float)q.X, (float)q.Y); }

        /// <summary>時刻 t の直前0.3秒の走りの向きと、逆シングルの側（本塁を向いて投げる手の側）への速さ[m/s]。止まっていれば false。</summary>
        private static bool SlRun(PlaybackPlay play, FieldPosition who, float t, float flip, out Vector2 here, out Vector2 dir, out float lateral)
        {
            here = SlFielderAt(play, who, t); var v = (here - SlFielderAt(play, who, t - 0.3f)) / 0.3f; dir = v.normalized; lateral = 0f; if (v.sqrMagnitude < 1e-4f || here.sqrMagnitude < 1e-4f) return false;
            var home = -here.normalized; lateral = Vector2.Dot(v, new Vector2(home.y, -home.x) * flip); return true;
        }

        /// <summary>最初に触る内野手が、捕って投げる／弾いて拾い直す場面。</summary>
        private bool PlanSlideCatch(PlaybackPlay play)
        {
            var e = _catchEvents[0]; var who = e.Pos; bool fumble = e.Kind == FieldCatchKind.Fumble; if (e.Kind != FieldCatchKind.Catch && !fumble || IsOutfield(who) || who is FieldPosition.Pitcher or FieldPosition.Catcher) return false;
            bool dived = !DiveOff && !fumble && play.Dive != InfieldDive.None;   // 横っ飛びは、起き上がる間が長い＝その間を埋める横歩きは出さない
            if (!fumble && _bobble.Kind != HandleBobbleKind.None || !dived && _sideStep.T1 > 0f && _sideStep.Fielder == who) return false;   // 握り直し・送球の前に横へ歩く場面（長く持つ）とは重ねない
            if (CarriesItself(play, who, e.TCatch)) return false;   // 自分で塁を踏む
            var a = FielderActor(who); if (a?.Animator == null || play.ReachLeftM is not { } reachLeft) return false; float left = (float)reachLeft;
            float tc = e.TCatch; if (!SlRun(play, who, tc, MirrorSign(a), out var here, out var dir, out float lateral)) return false;
            var ball = PlaybackEvaluator.BallAt(play, tc - 0.01f); if (!ball.HasValue) return false; float h = (float)ball.Value.H;
            if (fumble)
            {
                int n = _catchEvents.FindIndex(1, x => x.Pos == who && x.Kind == FieldCatchKind.Catch); if (n < 0) return false; float again = _catchEvents[n].TCatch - tc;
                if (left > SlMaxLeftM || lateral < SlMinSpeed || h > SlMaxBallM || again < SlMinPickUp) return false;
                var f = StartSlide(play, a, who, SlideResult.Fumble, tc, new Vector2(e.Point.x, e.Point.z), dir, h, 0f, Mathf.Max(1f, SlOutTo / (again - 0.12f))); if (f == null) return false;
                f.TPickUp = tc + again; f.BackTo = f.TPickUp - 0.06f; var stop = f.Pc + dir * SlGlideM; var pick = SlFielderAt(play, who, f.BackTo);
                // 間があるときは、片ひざのまま球を探してから起きる。遠くへこぼれるほど早く起きる
                for (f.Hold = Mathf.Clamp(again - 0.15f - SlOutTo, 0f, SlSearchSec); ; f.Hold -= 0.05f)
                {
                    f.BackFrom = f.TimeOf(0.40f); if ((pick - stop).magnitude / (f.BackTo - f.BackFrom) < SlChaseMaxMps) break;
                    if (f.Hold <= 0f) { _sl = null; return false; }   // 起き上がってからでは追いつけない
                }
                f.PoseEnd = f.TimeOf(SlOutTo); f.FootFrom = f.TimeOf(0.45f); f.FootTo = f.PoseEnd; return true;
            }
            int k = _throwEvents.FindIndex(x => x.From == who && x.TRelease > e.TCatch); if (k < 0) return false;
            float tr = _throwEvents[k].TRelease; var end = _throwEvents[k].SegEnd; var to = new Vector2(end.x, end.z); var second = new Vector2(0f, (float)FieldGeometry.StandardBaseDistanceM * 1.41421356f);
            if (!DiveOff && play.Dive != InfieldDive.None && DiveCatchFits(play.Dive, tr - tc))
            {
                bool getUp = play.Dive == InfieldDive.GetUp; var d = StartSlide(play, a, who, SlideResult.Catch, tc, new Vector2(e.Point.x, e.Point.z), dir, h, 0f, Mathf.Clamp((getUp ? DvGetUpHold : DvCatchHold) / (tr - tc), 0.75f, 1.15f), dive: true); if (d == null) return false;
                if (_sideStep.Fielder == who) _sideStep = (FieldPosition.Pitcher, -1f, -1f); d.GetUp = getUp; d.TRelease = tr; d.PoseEnd = getUp ? tr : tr + 0.75f; d.BackFrom = tr + 0.30f; d.BackTo = tr + 0.95f; return true;
            }
            if (!SlideStopFits(left, lateral, tr - tc, h, Vector2.Dot((to - here).normalized, dir), _throwEvents[k].DistM, (to - second).magnitude < 3f)) return false;
            var s = StartSlide(play, a, who, SlideResult.Catch, tc, new Vector2(e.Point.x, e.Point.z), dir, h, 0f, Mathf.Max(1f, SlMinHold / (tr - tc))); if (s == null) return false;
            s.TRelease = tr; s.PoseEnd = tr + 0.30f; s.FootFrom = tr - 0.20f; s.FootTo = tr + 0.30f; s.BackFrom = tr + 0.35f; s.BackTo = tr + 0.95f; return true;
        }

        /// <summary>捕った野手が、球を持ったまま塁へ走って自分で踏むか。</summary>
        private static bool CarriesItself(PlaybackPlay play, FieldPosition who, float tc)
        {
            foreach (var b in play.Ball) if (b is EndpointBallSegment { Kind: BallSegmentKind.Carry } c && c.FromRole == who && c.T1 > tc) return true;
            return false;
        }

        /// <summary>届かない場面の、球が横を通る時刻と場所・走りの向き。<see cref="SlideMissPath"/> が決める。</summary>
        private (FieldPosition Who, float T, Vector2 Ball, float BallH, Vector2 Dir, bool Dive)? _slMiss;

        /// <summary>
        /// あと一歩で抜けた打球を、最も惜しかった内野手が滑り込んで追う道に差し替える（engine の判定・球・時刻は変えない）。engine の道は、
        /// 球が抜けるときまだ3〜4m手前を走っている。届いた打球では同じ距離を飛びつきで詰めた扱いなので、あと少しの打球も球のすぐ手前まで行かせる。
        /// </summary>
        private PlaybackPlay SlideMissPath(PlaybackPlay play)
        {
            _slMiss = null; if (SlideStopOff || play.ReachLeftM is not { } left || left >= 0.0 || play.NearMissBy is not { } who || IsOutfield(who) || who is FieldPosition.Pitcher or FieldPosition.Catcher) return play;
            if (play.Moves == null || !play.Moves.TryGetValue(who, out var legs) || legs.Count == 0) return play;
            return MissPath(play, who, (float)left, legs, dive: false) ?? (DiveOff ? null : MissPath(play, who, (float)left, legs, dive: true)) ?? play;
        }

        /// <summary>届かない道を1通り試す。逆シングルの側なら滑り込み、グラブの側なら横っ飛び。合わなければ null。</summary>
        private PlaybackPlay MissPath(PlaybackPlay play, FieldPosition who, float left, IReadOnlyList<PlaybackMove> legs, bool dive)
        {
            float reach = dive ? DvReachM : SlReachM, missM = dive ? DvMissM : SlMissM, sideM = dive ? DvSideM : SlSideM, glide = dive ? DvGlideM : SlGlideM, stopU = dive ? DvStop : SlStop;
            float t0 = (float)legs[0].T0, flip = ThrowsLeftNow(who) ? -1f : 1f; var from = SlFielderAt(play, who, t0); if (left < -SlideMissLimitM(who, from, play) - (dive ? DvExtraLeftM : 0f)) return null;
            float need = float.MaxValue, tb = 0f, h = 0f; var at = Vector2.zero;
            for (float t = t0 + 0.4f; t < t0 + 3f; t += 1f / 60f)   // いちばん遅い足で間に合う所＝いちばん惜しい所
            {
                var b = PlaybackEvaluator.BallAt(play, t); if (!b.HasValue || b.Value.H > SlMaxBallM) continue; var q = new Vector2((float)b.Value.X, (float)b.Value.Y); if (q.magnitude > SlInfieldM) break;
                float v = ((q - from).magnitude - reach - missM) / (t - t0); if (v < need) { need = v; tb = t; at = q; h = (float)b.Value.H; }
            }
            if (tb <= 0f || need > SlMissMaxMps) return null;
            var dir = (at - from).normalized; var home = -at.normalized; if (Vector2.Dot(dir, new Vector2(home.y, -home.x)) * (dive ? -flip : flip) < SlMissSideways) return null;
            var side = (home - dir * Vector2.Dot(home, dir)).normalized; var pc = at - dir * (reach + missM) - side * sideM; var stop = pc + dir * glide;
            var path = new List<PlaybackMove> { new(t0, tb, new PlaybackVec(pc.x, pc.y), MoveProfile.RunIn), new(tb, tb + stopU, new PlaybackVec(stop.x, stop.y), MoveProfile.RunOut) };
            float free = tb + (dive ? DvOutTo : SlStop + (SlOutTo - SlStop) / SlMissPace); var last = stop;
            for (int i = 1; i < legs.Count; i++)   // その後の動きは、起き上がってから
            {
                float a = Mathf.Max((float)legs[i].T0, free), z = (float)legs[i].T1; var to = new Vector2((float)legs[i].To.X, (float)legs[i].To.Y); bool late = z - a < 0.2f || (to - last).magnitude / (z - a) > SlMissMaxMps;
                if (late && (SlAtBase(to) || SlBallComesTo(play, who, tb))) return null;   // 塁に入る・球を受ける役に間に合わないなら、滑らせない
                if (late) break;   // 球の来ない中継やカバーに間に合わないだけなら、起き上がってその場で見送る
                path.Add(legs[i] with { T0 = a }); free = z; last = to;
            }
            var moves = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>(); foreach (var kv in play.Moves) moves[kv.Key] = kv.Value; moves[who] = path;
            _slMiss = (who, tb, at, h, dir, dive); return play with { Moves = moves };
        }

        private static readonly KokoSim.Engine.Core.Vector3D[] SlBases = { new FieldGeometry().FirstBase, new FieldGeometry().SecondBase, new FieldGeometry().ThirdBase, default };

        private static bool SlAtBase(Vector2 p) { foreach (var b in SlBases) if ((new Vector2((float)b.X, (float)b.Z) - p).magnitude < 2f) return true; return false; }

        /// <summary>この時刻より後に、その野手が球を受けるか投げるか。</summary>
        private static bool SlBallComesTo(PlaybackPlay play, FieldPosition who, float after)
        {
            foreach (var b in play.Ball) if (b is EndpointBallSegment e && e.T1 > after && (e.ToRole == who || e.FromRole == who)) return true;
            return false;
        }

        /// <summary>届かない場面: 伸ばしたグラブのすぐ先を、ゴロが抜けていく。</summary>
        private void PlanSlideMiss(PlaybackPlay play)
        {
            if (_slMiss is not { } m) return; var a = FielderActor(m.Who); if (a?.Animator == null) return;
            if (m.Dive)
            {
                var d = StartSlide(play, a, m.Who, SlideResult.Miss, m.T, m.Ball, m.Dir, m.BallH, DvMissM, 1f, dive: true); if (d == null) return;
                d.BackFrom = d.TimeOf(DvOutFrom); d.BackTo = d.TimeOf(DvOutTo); d.PoseEnd = d.TimeOf(DvOutTo); return;
            }
            var s = StartSlide(play, a, m.Who, SlideResult.Miss, m.T, m.Ball, m.Dir, m.BallH, SlMissM, SlMissPace); if (s == null) return;
            s.BackFrom = s.TimeOf(0.45f); s.BackTo = s.BackFrom + 0.4f; s.PoseEnd = s.TimeOf(SlOutTo); s.FootFrom = s.BackFrom; s.FootTo = s.BackFrom + 0.3f;
        }

        /// <summary>滑る体と通り道を用意して <see cref="_sl"/> に置く。at＝球の場所、shortM＝グラブの先に空ける距離。</summary>
        private SlideTrack StartSlide(PlaybackPlay play, Actor a, FieldPosition who, SlideResult result, float tc, Vector2 at, Vector2 dir, float ballH, float shortM, float pace, bool dive = false)
        {
            if (dive) BakeDive(); else BakeSlideStop(); if ((dive ? _dvRot : _slRot) == null) return null; var paths = dive ? _dvPaths : _slPaths;
            float reach = dive ? DvReachM : SlReachM, sideM = dive ? DvSideM : SlSideM, glide = dive ? DvGlideM : SlGlideM, stopU = dive ? DvStop : SlStop, trackSec = dive ? DvLead(play, who, tc) : SlTrackSec;
            float flip = MirrorSign(a), t0 = tc - trackSec; var home = -at.normalized; var side = (home - dir * Vector2.Dot(home, dir)).normalized; var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips);
            var s = new SlideTrack
            {
                A = a, Who = who, Result = result, TCatch = tc, TRelease = float.PositiveInfinity, Pace = pace, Dir = dir, Dive = dive, Stop = stopU, Glide = glide, TrackSec = trackSec,
                P0 = SlFielderAt(play, who, t0), V0 = (SlFielderAt(play, who, t0 + 0.05f) - SlFielderAt(play, who, t0 - 0.05f)) / 0.1f, Pc = at - dir * (reach + shortM) - side * sideM, Vc = 2f * glide / stopU,
                Ahead = new Vector3(dir.x * flip, 0f, dir.y), Home = new Vector3(side.x * flip, 0f, side.y),
                // グラブの中心の高さは球に合わせ、下の縁が地面に着く低さまで
                Ball = new Vector3(at.x * flip, Mathf.Clamp(ballH, 0.12f, SlMaxBallM), at.y),
                T = new Transform[paths.Length], Base = new Quaternion[paths.Length], Wrote = new Quaternion[paths.Length],
            };
            if (dive) { s.InFrom = -trackSec; s.InFull = s.InFrom + Mathf.Min(DvInFull - DvInFrom, trackSec * 0.5f); }
            s.Yaw = Mathf.Atan2(s.Ahead.x, s.Ahead.z) * Mathf.Rad2Deg; s.HomeSign = Mathf.Sign(Vector3.SignedAngle(s.Ahead, s.Home, Vector3.up));
            var map = new Dictionary<string, Transform>(); foreach (var t in hips.GetComponentsInChildren<Transform>(true)) map[PathUnder(hips, t)] = t;
            for (int i = 0; i < paths.Length; i++) map.TryGetValue(paths[i], out s.T[i]);
            _sl = s; return s;
        }

        private static float SlWeight(float u) => Ssr(SlInFrom, SlInFull, u) * (1f - Ssr(SlOutFrom, SlOutTo, u));

        /// <summary>体の置き場所: 走りから減速しながら捕る点へ入り、滑って止まる。投げた後に engine の位置へ返す。</summary>
        private void SlidePlace(Actor a, ref float x, ref float z)
        {
            var s = _sl; if (s == null || a != s.A) return; float u = s.U(_fieldT); if (u < -s.TrackSec) return;
            Vector2 p;
            if (u < 0f)
            {
                float k = 1f + u / s.TrackSec, k2 = k * k, k3 = k2 * k;   // 両端の位置と速度を合わせる3次曲線
                p = s.P0 * (2f * k3 - 3f * k2 + 1f) + s.V0 * (s.TrackSec * (k3 - 2f * k2 + k)) + s.Pc * (3f * k2 - 2f * k3) + s.Dir * (s.Vc * s.TrackSec * (k3 - k2));
            }
            else { float k = Mathf.Clamp01(u / s.Stop); p = s.Pc + s.Dir * (s.Glide / s.GlidePace * (2f * k - k * k)); }
            float back = Ssr(s.BackFrom, s.BackTo, _fieldT); x = Mathf.Lerp(p.x, x, back); z = Mathf.Lerp(p.y, z, back);
        }

        /// <summary>前のフレームで重ねた姿勢を外す（収録が骨を書き直していれば、何もしない）。</summary>
        private void UndoSlideStop()
        {
            var s = _sl; if (s == null || !s.Written) return; s.Written = false;
            for (int i = 1; i < s.T.Length; i += 5) if (s.T[i] != null && Quaternion.Angle(s.T[i].localRotation, s.Wrote[i]) > 0.02f) return;
            for (int i = 0; i < s.T.Length; i++) if (s.T[i] != null) s.T[i].localRotation = s.Base[i];
            s.T[0].localPosition = s.BaseHips;
        }

        private void PoseSlideStop(float t)
        {
            var s = _sl; if (s == null) return;
            // 姿勢は、下の収録が進んだコマ（30コマの刻み）と収録が切り替わったコマだけ進める。別の時計で刻むと、1コマおきに違う形になって震える
            s.Step = _poseGen != s.StepGen || s.A.Clip != s.StepClip || Mathf.Abs(t - s.StepT) > 1f / PoseFps + 1e-3f;
            if (s.Step) { s.StepGen = _poseGen; s.StepClip = s.A.Clip; s.StepT = t; }
            t = s.StepT; float u = s.U(t); if (u < SlLookFrom || t > s.PoseEnd) return;
            var node = s.A.Mirrored ? s.A.MirrorNode : null; var mirrored = node != null ? node.localScale : Vector3.one; if (node != null) node.localScale = Vector3.one;
            try { PoseSlideBody(s, t, u); }
            finally { if (node != null) node.localScale = mirrored; }
            for (int i = 0; i < s.T.Length; i++) if (s.T[i] != null) s.Wrote[i] = s.T[i].localRotation;
            s.Written = true;
        }

        private void PoseSlideBody(SlideTrack s, float t, float u)
        {
            if (s.Dive) { PoseDiveBody(s, t, u); return; }
            var root = _root.transform; var hips = s.T[0]; var an = s.A.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            for (int i = 0; i < s.T.Length; i++) if (s.T[i] != null) s.Base[i] = s.T[i].localRotation;
            s.BaseHips = hips.localPosition; var baseRot = hips.rotation; var basePos = hips.position;
            Vector3 up = root.up, dir = root.TransformDirection(s.Ahead), side = root.TransformDirection(s.Home); float w = SlWeight(u);
            if (w > 0f)
            {
                float ct = SlClipKeys[0].y; for (int i = 1; i < SlClipKeys.Length; i++) if (u >= SlClipKeys[i - 1].x) ct = Mathf.Lerp(SlClipKeys[i - 1].y, SlClipKeys[i].y, Mathf.InverseLerp(SlClipKeys[i - 1].x, SlClipKeys[i].x, u));
                float fk = Mathf.Clamp(ct / SlBakeStep, 0f, SlBakeFrames - 1.001f); int k0 = (int)fk; float kf = fk - k0;
                for (int i = 1; i < s.T.Length; i++) if (s.T[i] != null) s.T[i].localRotation = Quaternion.Slerp(_slRot[k0][i], _slRot[k0 + 1][i], kf);
                float open = Ssr(-0.44f, -0.06f, u), rise = Ssr(0.12f, 0.52f, u), ground = s.A.GroundY; var place = s.A.Go.transform.localPosition;
                hips.rotation = root.rotation * Quaternion.Euler(0f, s.Yaw + s.HomeSign * SlHipsOpenDeg * open, 0f) * Quaternion.Slerp(_slHipsRot[k0], _slHipsRot[k0 + 1], kf);
                hips.position = root.TransformPoint(new Vector3(place.x, ground + Mathf.Lerp(_slHipsPos[k0].y, _slHipsPos[k0 + 1].y, kf), place.z));

                // 骨盤ごと傾け、脚は元の向きに残してから進む向きへ戻す
                float tip = open * (1f - Ssr(0.12f, 0.45f, u)); var ul = B(HumanBodyBones.LeftUpperLeg); var ur = B(HumanBodyBones.RightUpperLeg); var (kl, kr) = (ul.rotation, ur.rotation); var legs = Quaternion.AngleAxis(-s.HomeSign * SlLegsBackDeg * open, up);
                hips.rotation = Quaternion.AngleAxis(SlPelvisDeg * tip, Vector3.Cross(up, dir)) * Quaternion.AngleAxis(SlPelvisSideDeg * tip, Vector3.Cross(up, side)) * hips.rotation; ul.rotation = legs * kl; ur.rotation = legs * kr;
                if (u < -0.2f)   // 滑り出しで跳ね上がらない
                {
                    float low = Mathf.Min(Mathf.Min(B(HumanBodyBones.LeftFoot).position.y, B(HumanBodyBones.RightFoot).position.y), B(HumanBodyBones.LeftLowerLeg).position.y) - (root.position.y + ground) - 0.05f; if (low > 0f) hips.position -= up * (low * 0.8f);
                }
                LeanSlideTrunk(s, open * (1f - rise), dir, side, up);
                PoseSlideHands(s, u, open, dir, side, up);
                // 下の収録の体の向きまで、どちら回りに何度か。ちょうど後ろを向く前後で回る向きが入れ替わると腰が裏返るので、続きの角度で数える
                float turn = Vector3.SignedAngle(root.rotation * Quaternion.Euler(0f, s.Yaw + s.HomeSign * SlHipsOpenDeg * open, 0f) * Vector3.forward, Vector3.ProjectOnPlane(baseRot * Vector3.forward, up), up);
                if (u > 0f && u <= SlOutFrom) turn = SlideTurnViaHome(turn, s.HomeSign);   // 立ち上がる前に、回る向きを決める
                else turn += 360f * Mathf.Round((s.Turn - turn) / 360f);
                s.Turn = turn;
                if (w < 1f)   // 下で流れている収録と混ぜる（腰は場所と向き、ほかは向き）
                {
                    var full = Quaternion.AngleAxis(turn, up) * hips.rotation; hips.rotation = Quaternion.Slerp(Quaternion.identity, baseRot * Quaternion.Inverse(full), 1f - w) * Quaternion.AngleAxis(turn * (1f - w), up) * hips.rotation; hips.position = Vector3.Lerp(basePos, hips.position, w);
                    for (int i = 1; i < s.T.Length; i++) if (s.T[i] != null) s.T[i].localRotation = Quaternion.Slerp(s.Base[i], s.T[i].localRotation, w);
                }
            }
            // 走り→滑り・立ち上がり→送球と混ざる途中で、つま先が地面へ沈む＝沈んだぶん体を持ち上げる
            {
                float low = float.MaxValue; foreach (var b in SlToes) if (B(b) is { } toe && toe != null) low = Mathf.Min(low, toe.position.y); low -= root.position.y + s.A.GroundY + Mathf.Lerp(SlToeSinkRunM, SlToeSinkM, w * 2f);
                if (low < 0f) hips.position -= up * low;
            }
            SlideWatchBall(s, u, up);

            // 滑り終えた前の足で地面をつかむ＝投げ終わる手前まで、体の側を動かして同じ所に留める
            if (u < SlStop - 0.04f) { s.Planted = false; return; }
            var foot = B(HumanBodyBones.RightFoot).position; bool step = s.Step || !s.Planted; if (!s.Planted) { s.Planted = true; s.Foot = foot; }
            // 体の向きは毎フレーム回るが、姿勢は30コマの刻み。間のフレームで測り直すと、腰が1コマおきに5〜9cm前後に震える＝前のコマの腰をそのまま使う
            if (step)
            {
                hips.position += Vector3.ProjectOnPlane(s.Foot - foot, up) * (1f - Ssr(s.FootFrom, s.FootTo, t));
                s.HeldHips = root.InverseTransformPoint(hips.position); s.HeldRot = Quaternion.Inverse(root.rotation) * hips.rotation;
            }
            else { hips.position = root.TransformPoint(s.HeldHips); hips.rotation = root.rotation * s.HeldRot; }
        }

        /// <summary>
        /// 滑った向きから投げる向きまで回す角度を、必ず本塁側（胸の側）を通る方へ揃える（純関数・−90〜270度。homeSign＝本塁側へ回す符号）。
        /// ほぼ真後ろへ投げる場面で背中側を選ぶと、軸足のまわりを体が1周しかけ、腰が0.4秒で2mほど動く。
        /// </summary>
        internal static float SlideTurnViaHome(float turn, float homeSign) => (Mathf.Repeat(turn * homeSign + 90f, 360f) - 90f) * homeSign;

        /// <summary>上体を、グラブを出す側（進む先・本塁側）へ倒し、グラブの側の肩を下げる。収録は後ろへ反って手を突く。</summary>
        private static void LeanSlideTrunk(SlideTrack s, float w, Vector3 dir, Vector3 side, Vector3 up)
        {
            if (w <= 0.001f) return; var an = s.A.Animator; var hips = s.T[0]; var neck = an.GetBoneTransform(HumanBodyBones.Neck) ?? an.GetBoneTransform(HumanBodyBones.Head); var la = an.GetBoneTransform(HumanBodyBones.LeftUpperArm); var ra = an.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var chain = new List<Transform>(3); foreach (var b in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest }) if (an.GetBoneTransform(b) is { } c && c != null) chain.Add(c);
            if (chain.Count == 0 || neck == null) return;
            var want = (up + dir * Mathf.Tan(SlLeanDeg * Mathf.Deg2Rad) + side * Mathf.Tan(SlLeanSideDeg * Mathf.Deg2Rad)).normalized; var goal = Vector3.Slerp((neck.position - hips.position).normalized, want, w);
            for (int pass = 0; pass < 4; pass++)   // 分けて回すので1回では届かない
            {
                var part = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation((neck.position - hips.position).normalized, goal), 1f / chain.Count); foreach (var c in chain) c.rotation = part * c.rotation;
            }
            for (int pass = 0; pass < 3; pass++)
            {
                var axis = (neck.position - hips.position).normalized; var line = Vector3.ProjectOnPlane(la.position - ra.position, axis); var to = Vector3.ProjectOnPlane(side + dir * SlShoulderAhead - up * SlShoulderDown, axis); if (line.sqrMagnitude < 1e-6f || to.sqrMagnitude < 1e-6f) return;
                var twist = Quaternion.AngleAxis(Vector3.SignedAngle(line, to, axis) * w / chain.Count, axis); foreach (var c in chain) c.rotation = twist * c.rotation;
            }
        }

        /// <summary>
        /// 両手。グラブは球の通り道に逆シングルの面（本塁側）で待ち、捕ったら面を上から自分の方へ返しながら胸の前へ引く。
        /// 投げる手は後ろで釣り合いを取り、グラブの<b>手のひら側から</b>球を取りに入る（甲の側から寄せると突き抜ける・オーナー指摘 2026-12-29）。
        /// </summary>
        private void PoseSlideHands(SlideTrack s, float u, float open, Vector3 dir, Vector3 side, Vector3 up)
        {
            var an = s.A.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b); var root = _root.transform; var hips = s.T[0];
            Transform la = B(HumanBodyBones.LeftUpperArm), le = B(HumanBodyBones.LeftLowerArm), lh = B(HumanBodyBones.LeftHand), lm = B(HumanBodyBones.LeftMiddleProximal), li = B(HumanBodyBones.LeftIndexProximal), ll = B(HumanBodyBones.LeftLittleProximal);
            Transform ra = B(HumanBodyBones.RightUpperArm), re = B(HumanBodyBones.RightLowerArm), rh = B(HumanBodyBones.RightHand), rm = B(HumanBodyBones.RightMiddleProximal), ri = B(HumanBodyBones.RightIndexProximal), rl = B(HumanBodyBones.RightLittleProximal);
            if (la == null || le == null || lh == null || ra == null || re == null || rh == null || lm == null || li == null || ll == null || rm == null || ri == null || rl == null) return;

            var ball = root.TransformPoint(new Vector3(s.Ball.x, s.A.GroundY + s.Ball.y, s.Ball.z)); bool caught = s.Result == SlideResult.Catch; float take = caught ? Ssr(0.05f, 0.34f, u) : 0f, reach = Ssr(-0.40f, -0.03f, u) * (caught ? 1f : 1f - Ssr(0.22f, 0.50f, u));
            var ready = hips.position + dir * SlReachM + side * SlSideM; ready.y = ball.y; var chest = (la.position + ra.position) * 0.5f + (dir + side).normalized * 0.26f - up * 0.16f;
            var target = Vector3.Lerp(Vector3.Lerp(ready, ball, s.Result == SlideResult.Miss ? 0f : Ssr(-0.12f, 0f, u) * (1f - Ssr(0f, 0.05f, u))), chest, take);
            if (s.Result == SlideResult.Fumble) target += (up * 0.10f - dir * 0.12f) * (Ssr(0f, 0.07f, u) * (1f - Ssr(0.10f, 0.26f, u)));   // 球に弾かれて、グラブが戻される
            if (s.Result == SlideResult.Miss) target += dir * (0.10f * Ssr(-0.12f, 0f, u));   // 届かない球へ、腕を伸ばし切る
            var palmUp = (up + dir * 0.25f).normalized; var palmIn = (up * 0.55f - side * 0.55f - dir * 0.45f).normalized; var palm = take < 0.5f ? Vector3.Slerp(side, palmUp, take * 2f) : Vector3.Slerp(palmUp, palmIn, take * 2f - 1f);
            var down = (dir * 0.75f - up * 0.65f).normalized; var elbow = Vector3.Slerp((up * 0.7f + side * 0.6f - dir * 0.3f).normalized, (side * 0.8f - up * 0.6f).normalized, take); var was = lh.rotation; var from = lh.position;
            for (int pass = 0; pass < 3; pass++)   // 手の向きで手首からグラブの中心までのずれが変わる＝繰り返して合わせる
            {
                var arm = (lh.position - le.position).normalized; TurnHand(lh, lm, li, ll, Vector3.Slerp(down, (arm + up * 0.25f).normalized, Mathf.Clamp01(take * 1.6f)), Vector3.ProjectOnPlane(palm, arm).normalized, 1f);
                var off = (lm.position - lh.position) * 0.5f; var keep = lh.rotation; DuelIk.TwoBoneIk(la, le, lh, Vector3.Lerp(from, target - off, reach), 0f, elbow); lh.rotation = keep;
            }
            lh.rotation = Quaternion.Slerp(was, lh.rotation, reach);

            { var rot = rh.rotation; DuelIk.TwoBoneIk(ra, re, rh, Vector3.Lerp(rh.position, ra.position - dir * 0.30f - side * 0.22f + up * 0.05f, open), 0f, -side * 0.5f - dir * 0.6f + up * 0.2f); rh.rotation = rot; }
            float meet = Ssr(0.10f, 0.35f, u); if (!caught || meet <= 0f) return;
            var mitt = lh.position + (lm.position - lh.position) * 0.5f; var pocket = PalmNormal(lh, lm, li, ll); var p0 = rh.position; var via = mitt + pocket * 0.34f - side * 0.10f; var end = mitt + pocket * 0.07f;
            var at = Vector3.Lerp(Vector3.Lerp(p0, via, meet), Vector3.Lerp(via, end, meet), meet);
            for (int pass = 0; pass < 2; pass++)
            {
                DuelIk.TwoBoneIk(ra, re, rh, at - (rm.position - rh.position) * (0.5f * meet), 0f, -side * 0.8f - dir * 0.3f - up * 0.2f);
                var arm = (rh.position - re.position).normalized; TurnHand(rh, rm, rl, ri, arm, Vector3.ProjectOnPlane(-pocket, arm).normalized, meet);   // 右手は人差し指と小指の並びが逆
            }
        }

        /// <summary>
        /// 顔: 滑り出す前から捕るまで球を追い、捕ったら持ち替えるまでグラブの中の球を見る。頭はほぼ水平に保つ
        /// （体の傾きのまま横へかしぐと、球の方を向いていても目を切ったように見える・オーナー指摘 2026-12-29）。首と頭で半分ずつ回す。
        /// </summary>
        private void SlideWatchBall(SlideTrack s, float u, Vector3 up)
        {
            bool caught = s.Result == SlideResult.Catch; float w = Ssr(SlLookFrom, SlLookFrom + 0.22f, u) * (1f - (caught ? Ssr(0.36f, 0.56f, u) : Ssr(0.56f, SlOutTo, u))); if (w <= 0.001f) return;
            var an = s.A.Animator; var head = an.GetBoneTransform(HumanBodyBones.Head); var neck = an.GetBoneTransform(HumanBodyBones.Neck); if (head == null) return;
            var b = PlaybackEvaluator.BallAt(_fieldPlay, caught ? s.TCatch + Mathf.Min(u, -0.02f) : s.StepT); var seen = s.Ball; if (b.HasValue) { seen = SlideBouncedBall(new Vector3((float)b.Value.X, (float)b.Value.H, (float)b.Value.Y), s.StepT); seen.x *= MirrorSign(s.A); }
            var look = Vector3.Lerp(_root.transform.TransformPoint(seen), DuelCatcherPose.MittCenter(an), caught ? Ssr(-0.05f, 0.03f, u) : 0f) - head.position; var flat = Vector3.ProjectOnPlane(look, up); if (flat.sqrMagnitude < 1e-4f) return;
            if (!caught) { var front = _root.transform.TransformDirection(s.Ahead + s.Home * 0.6f).normalized; float off = Vector3.SignedAngle(front, flat, up); if (Mathf.Abs(off) > SlLookBackDeg) flat = Quaternion.AngleAxis(Mathf.Sign(off) * SlLookBackDeg, up) * front * flat.magnitude; }   // 後ろへ抜けた球は、首の回る所まで
            float pitch = Mathf.Min(Mathf.Atan2(-Vector3.Dot(look, up), flat.magnitude) * Mathf.Rad2Deg, SlFaceDownDeg); var to = Quaternion.AngleAxis(pitch, Vector3.Cross(up, flat.normalized)) * flat.normalized;
            var trunk = (head.position - s.T[0].position).normalized; var goal = Quaternion.LookRotation(to, Vector3.Slerp(up, trunk, 0.2f)) * Quaternion.Inverse(Quaternion.LookRotation(s.A.HeadFwdLocal, s.A.HeadUpLocal));
            var from = head.rotation; if (neck != null) neck.rotation = Quaternion.Slerp(Quaternion.identity, goal * Quaternion.Inverse(from), 0.5f * w) * neck.rotation;
            head.rotation = Quaternion.Slerp(from, goal, w);
        }

        // ── 球 ──

        /// <summary>
        /// 弾いた球: グラブに当たって手前（本塁側・進む先）へ浮き、小さくもう一度弾んで、engine の拾い直す場所へ転がる。
        /// engine のこぼれ方のままだと、滑った体の真下を転がって見えない。
        /// </summary>
        private Vector3 SlideBouncedBall(Vector3 p, float t)
        {
            if (_sl == null || _sl.Result != SlideResult.Fumble || t <= _sl.TCatch || t >= _sl.TPickUp) return p; float u = t - _sl.TCatch, left = _sl.TPickUp - t, flip = MirrorSign(_sl.A);
            var side = new Vector3(_sl.Home.x * flip, 0f, _sl.Home.z); var dir = new Vector3(_sl.Ahead.x * flip, 0f, _sl.Ahead.z);
            p += (side * SlPopSideM + dir * SlPopAheadM) * (Ssr(0f, 0.36f, u) * Ssr(0.04f, Mathf.Max(0.4f, _sl.TPickUp - _sl.TCatch - 0.45f), left));
            float x = u < SlPopSec ? u / SlPopSec : Mathf.Min(1f, (u - SlPopSec) / SlPopSec2); p.y += (u < SlPopSec ? SlPopM : SlPopM2) * 4f * x * (1f - x) * Ssr(0.02f, 0.15f, left); return p;
        }

        /// <summary>送球の予定に入ってからの球: しばらくはグラブの中、立ちながら投げる手へ。</summary>
        private Vector3 SlideBallInHands(FieldThrowEvent e, float t, Vector3 hand)
            => _sl == null || _sl.Result != SlideResult.Catch || e.From != _sl.Who || Mathf.Abs(e.TRelease - _sl.TRelease) > 1e-3f ? hand : Vector3.Lerp(GlovePocketNow(_sl.A), _sl.Dive ? DiveGripNow(_sl.A) : hand, _sl.Dive ? (_sl.GetUp ? Ssr(DvGetUpTake, DvGetUpTake + DvTakeSec, _sl.U(t)) : Ssr(DvKneeTake, DvKneeTake + DvTakeSec, _sl.U(t))) : Ssr(0.33f, 0.42f, _sl.U(t)));

        // ── 検査用 ──

        /// <summary>このプレーで滑って捕る野手と、捕る・投げる時刻。無ければ false。</summary>
        internal bool SlideStopForTest(out FieldPosition who, out float tCatch, out float tRelease, out SlideResult result) { var s = _sl; who = s?.Who ?? default; tCatch = s?.TCatch ?? 0f; tRelease = s?.TRelease ?? 0f; result = s?.Result ?? default; return s != null; }

        /// <summary>滑って捕る野手の、いま描かれている姿（ステージの座標）。</summary>
        internal SlideStopPose SlideStopPoseForTest()
        {
            var a = _sl.A; Vector3 W(HumanBodyBones b) => a.Animator.GetBoneTransform(b).position; Vector3 P(Vector3 w) => _root.transform.InverseTransformPoint(w); var head = a.Animator.GetBoneTransform(HumanBodyBones.Head); var fwd = head.TransformDirection(a.HeadFwdLocal); var mitt = DuelCatcherPose.MittCenter(a.Animator); var ball = _ball.transform.position;
            var n = Vector3.Cross((W(HumanBodyBones.LeftIndexProximal) - W(HumanBodyBones.LeftLittleProximal)).normalized, (W(HumanBodyBones.LeftMiddleProximal) - W(HumanBodyBones.LeftHand)).normalized).normalized * MirrorSign(a); var hand = (W(HumanBodyBones.RightHand) + W(HumanBodyBones.RightMiddleProximal)) * 0.5f;
            return new SlideStopPose
            {
                Pocket = GlovePocketNow(a), Hand = _sl.Dive ? DiveGripNow(a) : P(hand),
                Hips = P(W(HumanBodyBones.Hips)), Head = P(head.position), FrontFoot = P(W(HumanBodyBones.RightFoot)), Mitt = P(mitt), Ball = P(ball), LowestM = LowestBoneY(a.Animator) - _root.transform.position.y - a.GroundY,
                FaceOffDeg = Vector3.Angle(fwd, ball - head.position), HeadRollDeg = Vector3.Angle(Vector3.ProjectOnPlane(head.TransformDirection(a.HeadUpLocal), fwd), Vector3.ProjectOnPlane(Vector3.up, fwd)),
                PalmHomeDot = Vector3.Dot(n, -P(mitt).normalized), HandToMittM = Vector3.Distance(hand, mitt), HandPocketM = Vector3.Dot(hand - mitt, n), BallPocketM = Vector3.Dot(ball - mitt, n),
            };
        }

        internal struct SlideStopPose
        {
            /// <summary>Pocket＝グラブのくぼみ、Hand＝投げる手の、球を握る所。</summary>
            public Vector3 Pocket, Hand;
            public Vector3 Hips, Head, FrontFoot, Mitt, Ball; public float LowestM, FaceOffDeg, HeadRollDeg;
            /// <summary>グラブの面が本塁を向く度合い（1＝真っすぐ本塁）。</summary>
            public float PalmHomeDot;
            /// <summary>投げる手とグラブの中心の距離、グラブの手のひら側へ出ている量（負＝甲の側）、球が手のひら側へ出ている量[m]。</summary>
            public float HandToMittM, HandPocketM, BallPocketM;
        }
    }
}
