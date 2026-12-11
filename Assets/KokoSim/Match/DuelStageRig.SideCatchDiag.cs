using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;
using UnityEngine.Playables;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 左右へ動きながらゴロを捕るときの滑り・吸い込みの実測（issue #2243・#2247）。
    /// 球を捕る芝居（転がり・弾み）の予定ごとに、捕球の収録が流れている間（TStart→TCatch）の体と足の動き、
    /// 捕る 0.3 秒前〜直後の球の線からのずれ・速さの落ち方・グラブとの距離・捕球のコマでの飛びを毎コマ採り、
    /// 1予定1行にまとめる。表示専用・撮影専用（呼び出しは UNITY_EDITOR のときだけ残る）。決定論・engine には触れない。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private sealed class ScdTrack
        {
            public PlaybackPlay Play;
            public int Index;
            public FieldPosition Pos;
            public float TStart, TCatch;
            public string Clip;
            public float ClipSpeed;            // 収録の根の平均の速さ[m/s]（AnimationClip.averageSpeed の水平）
            public Vector2 LineDir;            // 球が捕球点へ来る向き（engine）
            public bool RunThrough, Outfield;
            public float Pulled, LineOff, Gap, BodyShift;
            // 収録の区間
            public bool HaveRoot;
            public Vector2 Root0, RootPrev, Eng0;
            public float RootPath, EngPath;
            public Vector2 EngPrev;
            public float FootSlip, FootSlipMaxStep;
            public int FootFrames;
            public int PrevLowFoot = -1;
            public Vector3 PrevLowFootPos;
            public float VEngMax;
            // 球（捕る 0.3 秒前〜）
            public bool HaveBall;
            public Vector3 BallPrev, EngBallPrev;
            public float BallPrevT;
            public float AcrossMax, AlongAtCatch = float.NaN, SpeedRatioMin = float.NaN, SpeedRatioLast = float.NaN;
            public float GloveBallAtBlend = float.NaN, GloveBallLast = float.NaN;
            public float StepBeforeCatch = float.NaN, StepAtCatch = float.NaN, EngStepAtCatch = float.NaN;
            public bool CatchFrameSeen;
            public Vector3 BallAtCatch;
            public float DragAcross, DragAlong, DragPath;
            public bool Done;
            // 毎コマの足の運び（いま流しているクリップの根の速さ×倍率×dt）と体の移動の比（走りの段も含む・issue #2243 の直し）
            public float FeetPath, PrevT = float.NaN;
            public int Frames, BandFrames;
            // 捕った後（TCatch→+0.3s）の体の移動と足の運び（走りながら掬う外野ゴロの運び）
            public float BodyAfterPath, FeetAfterPath;
            public Vector2 BodyAtCatch, BodyAtCatchPrev;
            public bool HaveBodyAtCatch;
            public float BodyDragAcross;
            // 区間の内訳（issue #2243 の続き）: 走りの段・捕球の収録へのクロスフェード・捕球の収録（フェード後）。
            // 体の移動と足の運び（いま流しているクリップの根の平均の速さ×倍率×dt）を区分ごとに溜める
            public AnimationClip CatchClip;
            public float LadBody, LadFeet, FadeBody, FadeFeet, CatBody, CatFeet, CatFeetLocal;
            public int LadFrames, FadeFrames, CatFrames;
            public float LadMulMax, LadMulMin = float.PositiveInfinity, LadSpeedMax;
            public float CatClip0 = float.NaN, CatClip1 = float.NaN;
        }

        private readonly List<ScdTrack> _scdTracks = new();
        private readonly List<string> _scdLines = new();
        private PlaybackPlay _scdPlay;
        private int _scdCount;

        /// <summary>捕球の後、球の追従を見る長さ[s]。</summary>
        private const float ScdAfterSeconds = 0.3f;

        /// <summary>捕る前を見る窓の長さ[s]の下限（前へ走り込む Type02 の Moment）。</summary>
        private const float ScdWindowSeconds = 0.76f;

        [Conditional("UNITY_EDITOR")]
        private void SideCatchDiagSample(float t, float dt)
        {
            if (_fieldPlay == null || _root == null) return;
            if (!ReferenceEquals(_scdPlay, _fieldPlay))
            {
                ScdFlushAll();
                _scdPlay = _fieldPlay;
            }
            for (int i = 0; i < _catchEvents.Count; i++)
            {
                var e = _catchEvents[i];
                if (!HoldsBall(e.Kind) || !e.Rolling) continue;
                var tr = _scdTracks.Find(x => ReferenceEquals(x.Play, _fieldPlay) && x.Index == i);
                if (tr == null)
                {
                    // 収録の区間は「捕る瞬間の Moment 秒前から」で揃える（捕る直前だけ収録を流す直しの後も同じ区間を測る）
                    var an = AnchorOf(e.Kind, e.Anchor);
                    // 窓は収録によらず同じ長さ（いちばん長い Type02 の Moment）＝収録を選び直した前後で同じ区間を比べる
                    float win0 = Mathf.Max(an.Moment, ScdWindowSeconds);
                    if (t < e.TCatch - win0 - 1e-4f) continue;
                    var clip = LoadClip(an.Clip);
                    var sp = clip != null ? clip.averageSpeed : Vector3.zero;
                    // 球が捕球点へ来る向き（engine の球）
                    var b1 = PlaybackEvaluator.BallAt(_fieldPlay, e.TCatch);
                    var b0 = PlaybackEvaluator.BallAt(_fieldPlay, Mathf.Max(0f, e.TCatch - 0.1f));
                    var dir = b1.HasValue && b0.HasValue
                        ? new Vector2((float)(b1.Value.X - b0.Value.X), (float)(b1.Value.Y - b0.Value.Y)) : Vector2.zero;
                    tr = new ScdTrack
                    {
                        Play = _fieldPlay, Index = i, Pos = e.Pos, TStart = e.TCatch - win0, TCatch = e.TCatch,
                        CatchClip = clip,
                        Clip = an.Clip.Replace("AA_Baseball_Defender_", "").Replace("Movement_", ""),
                        ClipSpeed = new Vector2(sp.x, sp.z).magnitude,
                        LineDir = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector2.zero,
                        RunThrough = e.RunThrough, Outfield = IsOutfield(e.Pos),
                        Pulled = e.PulledM, LineOff = e.LineOffM, Gap = e.FielderGapM, BodyShift = e.BodyShift.magnitude,
                    };
                    _scdTracks.Add(tr);
                }
                if (tr.Done) continue;
                ScdSampleOne(tr, t);
                if (t >= tr.TCatch + ScdAfterSeconds) ScdFinish(tr);
            }
        }

        private void ScdSampleOne(ScdTrack tr, float t)
        {
            var a = FielderActor(tr.Pos);
            if (a == null || a.Go == null) return;
            var root3 = StagePos(a);
            var root = new Vector2(root3.x, root3.z);
            var engP = PlaybackEvaluator.FielderAt(_fieldPlay, tr.Pos, t).Pos;
            var eng = new Vector2((float)engP.X, (float)engP.Y);

            // ── 毎コマの体の移動÷足の運び（いま流しているクリップの根の速さ×倍率） ──
            float fdt = float.IsNaN(tr.PrevT) ? 0f : t - tr.PrevT;
            if (fdt > 1e-5f && tr.HaveRoot)
            {
                bool fading = a.FadeRemaining > 0f && a.FadeDuration > 1e-4f;
                float feet = FeetSpeedOf(a, out float w, out float runV) * fdt;
                float runFeet = runV * fdt;
                float body = (root - (t <= tr.TCatch + 1e-4f ? tr.RootPrev : tr.BodyAtCatchPrev)).magnitude;
                if (t <= tr.TCatch + 1e-4f)
                {
                    tr.FeetPath += feet;
                    tr.Frames++;
                    if (a.Clip != null && a.Clip == tr.CatchClip)
                    {
                        if (fading) { tr.FadeBody += body; tr.FadeFeet += feet; tr.FadeFrames++; }
                        else { tr.CatBody += body; tr.CatFeet += feet; tr.CatFrames++; }
                        // 捕球の収録の根が実際に進んだ量（平均の速さでなく、いま流している区間の根の動き）＋退場する走りの足
                        tr.CatFeetLocal += w * ScdClipRootStep(a.Clip, tr.CatClip1, a.Time) + runFeet;
                        if (float.IsNaN(tr.CatClip0)) tr.CatClip0 = a.Time;
                        tr.CatClip1 = a.Time;
                    }
                    else
                    {
                        tr.LadBody += body; tr.LadFeet += feet; tr.LadFrames++;
                        tr.LadMulMax = Mathf.Max(tr.LadMulMax, Mathf.Abs(a.Speed));
                        tr.LadMulMin = Mathf.Min(tr.LadMulMin, Mathf.Abs(a.Speed));
                        tr.LadSpeedMax = Mathf.Max(tr.LadSpeedMax, body / fdt);
                    }
                    float r = feet > 1e-5f ? body / feet : (body < 1e-4f ? 1f : float.PositiveInfinity);
                    if (r >= 0.87f && r <= 1.15f) tr.BandFrames++;
                }
                else if (t <= tr.TCatch + ScdAfterSeconds + 1e-4f)
                {
                    tr.FeetAfterPath += feet;
                    tr.BodyAfterPath += body;
                }
            }
            tr.PrevT = t;
            if (t > tr.TCatch + 1e-4f)
            {
                if (!tr.HaveBodyAtCatch) { tr.HaveBodyAtCatch = true; tr.BodyAtCatch = root; }
                var db = root - tr.BodyAtCatch;
                var dl = tr.LineDir;
                if (t <= tr.TCatch + ScdAfterSeconds + 1e-4f)
                    tr.BodyDragAcross = Mathf.Max(tr.BodyDragAcross, Mathf.Abs(db.x * dl.y - db.y * dl.x));
            }
            tr.BodyAtCatchPrev = root;

            // ── 収録の区間（TStart→TCatch）: 体の根の道のり・engine の道のり・接地している足の滑り ──
            if (t <= tr.TCatch + 1e-4f)
            {
                if (!tr.HaveRoot)
                {
                    tr.HaveRoot = true;
                    tr.Root0 = tr.RootPrev = root;
                    tr.Eng0 = tr.EngPrev = eng;
                }
                else
                {
                    tr.RootPath += (root - tr.RootPrev).magnitude;
                    float de = (eng - tr.EngPrev).magnitude;
                    tr.EngPath += de;
                    tr.RootPrev = root;
                    tr.EngPrev = eng;
                }
                var engA = PlaybackEvaluator.FielderAt(_fieldPlay, tr.Pos, Mathf.Max(0f, t - 0.05f)).Pos;
                var engB = PlaybackEvaluator.FielderAt(_fieldPlay, tr.Pos, t + 0.05f).Pos;
                float v = new Vector2((float)(engB.X - engA.X), (float)(engB.Y - engA.Y)).magnitude / 0.1f;
                tr.VEngMax = Mathf.Max(tr.VEngMax, v);
                if (a.Animator != null)
                {
                    var lf = a.Animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    var rf = a.Animator.GetBoneTransform(HumanBodyBones.RightFoot);
                    if (lf != null && rf != null)
                    {
                        var l = _root.transform.InverseTransformPoint(lf.position);
                        var r = _root.transform.InverseTransformPoint(rf.position);
                        int low = l.y <= r.y ? 0 : 1;
                        var lp = low == 0 ? l : r;
                        // 低い方の足＝体重の乗っている足。同じ足が低いまま・高さがほぼ変わらない＝接地している
                        if (tr.PrevLowFoot == low && Mathf.Abs(lp.y - tr.PrevLowFootPos.y) < 0.02f)
                        {
                            float step = new Vector2(lp.x - tr.PrevLowFootPos.x, lp.z - tr.PrevLowFootPos.z).magnitude;
                            tr.FootSlip += step;
                            tr.FootSlipMaxStep = Mathf.Max(tr.FootSlipMaxStep, step);
                            tr.FootFrames++;
                        }
                        tr.PrevLowFoot = low;
                        tr.PrevLowFootPos = lp;
                    }
                }
            }

            // ── 球（捕る 0.3 秒前〜捕った後 0.3 秒） ──
            if (_ball == null || t < tr.TCatch - CatchBallBlendSeconds - 1e-4f) return;
            var p = _ball.transform.localPosition;
            var eb = PlaybackEvaluator.BallAt(_fieldPlay, t);
            var e3 = eb.HasValue ? new Vector3((float)eb.Value.X, (float)eb.Value.H, (float)eb.Value.Y) : p;
            var d = tr.LineDir;
            Vector3 mitt = Vector3.positiveInfinity;
            if (a.Animator != null) mitt = _root.transform.InverseTransformPoint(DuelCatcherPose.MittCenter(a.Animator));
            if (t < tr.TCatch - 1e-4f)
            {
                var off = new Vector2(p.x - e3.x, p.z - e3.z);
                float across = Mathf.Abs(off.x * d.y - off.y * d.x);
                tr.AcrossMax = Mathf.Max(tr.AcrossMax, across);
                tr.AlongAtCatch = Vector2.Dot(off, d);
                float gb = float.IsPositiveInfinity(mitt.x) ? float.NaN : (mitt - p).magnitude;
                if (float.IsNaN(tr.GloveBallAtBlend)) tr.GloveBallAtBlend = gb;
                tr.GloveBallLast = gb;
                if (tr.HaveBall && t > tr.BallPrevT + 1e-5f)
                {
                    float vr = Vector2.Dot(new Vector2(p.x - tr.BallPrev.x, p.z - tr.BallPrev.z), d);
                    float ve = Vector2.Dot(new Vector2(e3.x - tr.EngBallPrev.x, e3.z - tr.EngBallPrev.z), d);
                    if (ve > 1e-4f)
                    {
                        float ratio = vr / ve;
                        tr.SpeedRatioMin = float.IsNaN(tr.SpeedRatioMin) ? ratio : Mathf.Min(tr.SpeedRatioMin, ratio);
                        tr.SpeedRatioLast = ratio;
                    }
                    tr.StepBeforeCatch = (p - tr.BallPrev).magnitude;
                }
            }
            else
            {
                if (!tr.CatchFrameSeen)
                {
                    tr.CatchFrameSeen = true;
                    tr.BallAtCatch = p;
                    if (tr.HaveBall)
                    {
                        tr.StepAtCatch = (p - tr.BallPrev).magnitude;
                        tr.EngStepAtCatch = (e3 - tr.EngBallPrev).magnitude;
                    }
                }
                else
                {
                    tr.DragPath += new Vector2(p.x - tr.BallPrev.x, p.z - tr.BallPrev.z).magnitude;
                    var dd = new Vector2(p.x - tr.BallAtCatch.x, p.z - tr.BallAtCatch.z);
                    tr.DragAcross = Mathf.Max(tr.DragAcross, Mathf.Abs(dd.x * d.y - dd.y * d.x));
                    tr.DragAlong = Vector2.Dot(dd, d);
                }
            }
            tr.HaveBall = true;
            tr.BallPrev = p;
            tr.EngBallPrev = e3;
            tr.BallPrevT = t;
        }

        private void ScdFinish(ScdTrack tr)
        {
            if (tr.Done) return;
            tr.Done = true;
            _scdCount++;
            var ci = CultureInfo.InvariantCulture;
            float win = Mathf.Max(1e-3f, tr.TCatch - tr.TStart);
            float clipTravel = tr.ClipSpeed * win;
            // 体の流れ（根の道のり）を収録の足の運び（収録の根の速さ×区間）で割った比。1＝足と体が合う
            float ratio = clipTravel > 1e-3f ? tr.RootPath / clipTravel : float.NaN;
            // engine の野手の速さを球の線に対して横・縦に分ける（区間の頭）
            var e0 = PlaybackEvaluator.FielderAt(tr.Play, tr.Pos, Mathf.Max(0f, tr.TStart)).Pos;
            var e1 = PlaybackEvaluator.FielderAt(tr.Play, tr.Pos, tr.TCatch).Pos;
            var ve = new Vector2((float)(e1.X - e0.X), (float)(e1.Y - e0.Y)) / win;
            var d = tr.LineDir;
            float vAcross = Mathf.Abs(ve.x * d.y - ve.y * d.x);
            float vToward = -Vector2.Dot(ve, d);
            // 捕る直前 0.3 秒の体の流れ（engine）を、球の向き（球が来る向きの逆）からの角で（yaw の取り方・右が正）
            var eL = PlaybackEvaluator.FielderAt(tr.Play, tr.Pos, Mathf.Max(0f, tr.TCatch - 0.3f)).Pos;
            var vL = new Vector2((float)(e1.X - eL.X), (float)(e1.Y - eL.Y)) / 0.3f;
            float vLate = vL.magnitude;
            float flowDeg = d.sqrMagnitude > 1e-8f && vLate > 1e-3f
                ? Mathf.DeltaAngle(Mathf.Atan2(-d.x, -d.y) * Mathf.Rad2Deg, Mathf.Atan2(vL.x, vL.y) * Mathf.Rad2Deg) : float.NaN;
            // 捕った後の最初の送球（その野手の）。捕球と同時に送球の収録が始まると、球は投げる手へ移る
            float throwAfter = float.NaN;
            if (ReferenceEquals(tr.Play, _fieldPlay))
                foreach (var th in _throwEvents)
                    if (th.From == tr.Pos && th.TFire >= tr.TCatch - 0.05f && (float.IsNaN(throwAfter) || th.TFire - tr.TCatch < throwAfter))
                        throwAfter = th.TFire - tr.TCatch;
            _scdLines.Add(string.Format(ci,
                "SCD\t#{0}\t{1}\t{2}\tclip={3}\trunThrough={4}\twin={5:F2}s\tvEngAvg={6:F2}\tvAcross={7:F2}\tvToward={8:F2}\tvEngMax={9:F2}"
                + "\tbodyPath={10:F2}\tengPath={11:F2}\tclipV={12:F2}\tclipTravel={13:F2}\tslipRatio={14:F2}\tfootSlip={15:F3}m/{16}f\tfootSlipRate={17:F2}m/s\tfootStepMax={18:F3}"
                + "\tpulled={19:F2}\tbodyShift={20:F2}\tlineOff={21:F2}\tgap={22:F2}"
                + "\tballAcrossMax={23:F3}\tballAlongAtCatch={24:F3}\tspeedRatioMin={25:F2}\tspeedRatioLast={26:F2}"
                + "\tgloveBall@-0.3={27:F2}\tgloveBall@last={28:F3}\tstepBefore={29:F3}\tstepAtCatch={30:F3}\tengStepAtCatch={31:F3}"
                + "\tdragPath={32:F2}\tdragAcross={33:F2}\tdragAlong={34:F2}\ttc={35:F2}\tthrowFireAfterCatch={36:F3}"
                + "\tfeetPath={37:F2}\tfeetRatio={38:F2}\tbandFrames={39}/{40}\tbodyAfter={41:F2}\tfeetAfter={42:F2}\tafterRatio={43:F2}\tbodyDragAcross={44:F2}"
                + "\tladBody={45:F2}\tladFeet={46:F2}\tladRatio={47:F2}\tladFrames={48}\tladMul={49:F2}..{50:F2}"
                + "\tfadeBody={51:F2}\tfadeFeet={52:F2}\tfadeFrames={53}"
                + "\tcatBody={54:F2}\tcatFeet={55:F2}\tcatFeetLocal={56:F2}\tcatRatio={57:F2}\tcatLocalRatio={58:F2}\tcatFrames={59}\tcatClip={60:F2}..{61:F2}"
                + "\tflowDeg={62:F0}\tvLate={63:F2}",
                _scdCount, tr.Pos, tr.Outfield ? "OF" : "IF", tr.Clip, tr.RunThrough ? 1 : 0, win, ve.magnitude, vAcross, vToward, tr.VEngMax,
                tr.RootPath, tr.EngPath, tr.ClipSpeed, clipTravel, ratio, tr.FootSlip, tr.FootFrames,
                tr.FootSlip / win, tr.FootSlipMaxStep,
                tr.Pulled, tr.BodyShift, tr.LineOff, tr.Gap,
                tr.AcrossMax, tr.AlongAtCatch, tr.SpeedRatioMin, tr.SpeedRatioLast,
                tr.GloveBallAtBlend, tr.GloveBallLast, tr.StepBeforeCatch, tr.StepAtCatch, tr.EngStepAtCatch,
                tr.DragPath, tr.DragAcross, tr.DragAlong, tr.TCatch, throwAfter,
                tr.FeetPath, tr.FeetPath > 1e-3f ? tr.RootPath / tr.FeetPath : float.NaN, tr.BandFrames, tr.Frames,
                tr.BodyAfterPath, tr.FeetAfterPath, tr.FeetAfterPath > 1e-3f ? tr.BodyAfterPath / tr.FeetAfterPath : float.NaN,
                tr.BodyDragAcross,
                tr.LadBody, tr.LadFeet, tr.LadFeet > 1e-3f ? tr.LadBody / tr.LadFeet : float.NaN, tr.LadFrames,
                float.IsPositiveInfinity(tr.LadMulMin) ? 0f : tr.LadMulMin, tr.LadMulMax,
                tr.FadeBody, tr.FadeFeet, tr.FadeFrames,
                tr.CatBody, tr.CatFeet, tr.CatFeetLocal,
                tr.FadeFeet + tr.CatFeet > 1e-3f ? (tr.FadeBody + tr.CatBody) / (tr.FadeFeet + tr.CatFeet) : float.NaN,
                tr.CatFeetLocal > 1e-3f ? (tr.FadeBody + tr.CatBody) / tr.CatFeetLocal : float.NaN, tr.CatFrames,
                tr.CatClip0, tr.CatClip1,
                flowDeg, vLate));
        }

        /// <summary>
        /// いまの足の運びの速さ[m/s]＝流しているクリップの根の平均の速さ×倍率（issue #2243）。クロスフェード中は入場側を
        /// その重み <paramref name="w"/> ぶん、退場側（止めていれば 0）を残りの重みぶん足す（<paramref name="runV"/> が退場側の分）。
        /// 体の移動の速さと比べて 1 に近いほど足が地面に付いて見える。撮影の実測とテストが同じ式で見る。
        /// </summary>
        private static float FeetSpeedOf(Actor a, out float w, out float runV)
        {
            w = 1f;
            runV = 0f;
            if (a == null) return 0f;
            float cs = ClipRootMpsAt(a.Clip, a.Time);
            if (a.FadeRemaining > 0f && a.FadeDuration > 1e-4f)
            {
                float u = Mathf.Clamp01(1f - a.FadeRemaining / a.FadeDuration);
                w = u * u * (3f - 2f * u);
                float fromT = a.FadeFrom.IsValid() ? (float)a.FadeFrom.GetTime() : 0f;
                runV = (1f - w) * ClipRootMpsAt(a.FadeFromClip, fromT) * a.FadeFromSpeed;
            }
            return w * cs * Mathf.Abs(a.Speed) + runV;
        }

        /// <summary>
        /// クリップ内時刻 <paramref name="time"/> の前後 1/24 秒で収録の根が進む速さ[m/s]（issue #2243 の続き）。
        /// 収録全体の平均（<c>averageSpeed</c>）は捕った後の止まり際や向き直りまで含むので、捕る直前に足が運ばれる速さとずれる
        /// （横へ走りながら捕る収録は平均 1.3m/s・捕る直前 3m/s）。曲線が読めないとき（エディタ外）は平均で代える。
        /// </summary>
        private static float ClipRootMpsAt(AnimationClip clip, float time)
        {
            if (clip == null) return 0f;
            const float h = 1f / 24f;
            float len = clip.length;
            float t = clip.isLooping && len > 1e-3f ? Mathf.Repeat(time, len) : Mathf.Clamp(time, 0f, len);
            float t0 = Mathf.Max(0f, t - h), t1 = Mathf.Min(len, t + h);
            if (t1 - t0 < 1e-3f) { var av = clip.averageSpeed; return new Vector2(av.x, av.z).magnitude; }
            return ScdClipRootStep(clip, t0, t1) / (t1 - t0);
        }

        /// <summary>EditMode テスト用（issue #2243）: その野手のいまの足の運びの速さ[m/s]（<see cref="FeetSpeedOf"/>）と、体の位置（stage-local の水平）。</summary>
        internal (float FeetMps, Vector2 Body) FielderFeetForTest(FieldPosition pos)
        {
            var a = FielderActor(pos);
            if (a == null || a.Go == null) return (0f, Vector2.zero);
            var p = StagePos(a);
            return (FeetSpeedOf(a, out _, out _), new Vector2(p.x, p.z));
        }

        private static readonly Dictionary<AnimationClip, (AnimationCurve X, AnimationCurve Z, float Scale)> _scdRootCurves = new();

        /// <summary>
        /// 収録の根（Humanoid の RootT）が clip 秒 <paramref name="from"/>→<paramref name="to"/> で水平に進んだ量[m]。
        /// RootT の単位は体格で正規化されているので、収録全体の変位を <c>averageSpeed</c>×尺に合わせて換算する。
        /// 曲線が読めない（エディタ外・非 Humanoid）ときは平均の速さで代える。
        /// </summary>
        private static float ScdClipRootStep(AnimationClip clip, float from, float to)
        {
            if (clip == null || float.IsNaN(from) || to <= from) return 0f;
#if UNITY_EDITOR
            if (!_scdRootCurves.TryGetValue(clip, out var c))
            {
                AnimationCurve cx = null, cz = null;
                foreach (var b in UnityEditor.AnimationUtility.GetCurveBindings(clip))
                {
                    if (b.propertyName == "RootT.x") cx = UnityEditor.AnimationUtility.GetEditorCurve(clip, b);
                    else if (b.propertyName == "RootT.z") cz = UnityEditor.AnimationUtility.GetEditorCurve(clip, b);
                }
                float scale = 0f;
                if (cx != null && cz != null)
                {
                    var d = new Vector2(cx.Evaluate(clip.length) - cx.Evaluate(0f), cz.Evaluate(clip.length) - cz.Evaluate(0f));
                    var av = clip.averageSpeed;
                    float want = new Vector2(av.x, av.z).magnitude * clip.length;
                    scale = d.magnitude > 1e-4f ? want / d.magnitude : 1f;
                }
                c = (cx, cz, scale);
                _scdRootCurves[clip] = c;
            }
            if (c.X != null && c.Z != null)
                return new Vector2(c.X.Evaluate(to) - c.X.Evaluate(from), c.Z.Evaluate(to) - c.Z.Evaluate(from)).magnitude * c.Scale;
#endif
            var sp = clip.averageSpeed;
            return new Vector2(sp.x, sp.z).magnitude * (to - from);
        }

        private void ScdFlushAll()
        {
            foreach (var tr in _scdTracks) if (!tr.Done) ScdFinish(tr);
            _scdTracks.Clear();
        }

        /// <summary>
        /// 【撮影用】左右へ動きながらゴロを捕るときの滑り・吸い込み（issue #2243）。前回の呼び出しから増えた
        /// 1予定ぶんの行を返す（無いコマは件数だけ）。行は予定の捕球の 0.3 秒後（またはプレーが替わったとき）に出る。
        /// </summary>
        internal string SideCatchDiagForCapture()
        {
            if (_fieldPlay == null && _scdTracks.Count > 0) ScdFlushAll();
            var sb = new System.Text.StringBuilder();
            foreach (var l in _scdLines) sb.Append(l).Append('\n');
            _scdLines.Clear();
            sb.Append("SCDSUM\tn=").Append(_scdCount);
            return sb.ToString();
        }
    }
}
