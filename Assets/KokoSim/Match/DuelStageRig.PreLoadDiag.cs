using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 打者の足上げ（PreLoad）が投げた瞬間に合わせ直せず、構えからやり直す（2度上げ）回数の実測（issue #2246）。
    /// 1球ごとに「予約したリリース」と「実際のリリース」の差、PreLoad の状態、合わせ直しの成否と落ちた理由を1行で残す。
    /// 表示専用・撮影専用（呼び出しは UNITY_EDITOR のときだけ残る）。決定論・engine には触れない。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private float _pldClock;                       // 予約と同じ時計（Tick のプレー時間）
        private float _pldPred = float.NaN;            // 予約したリリースの時刻（予約の時点の見込み）
        private float _pldShiftPre, _pldShiftPost;     // ShiftNextRelease で動いた量（足上げの発火前／後）
        private bool _pldFromWindup;                   // 打席の頭（振りかぶりから）の予約か
        private float _pldFiredAt = float.NaN;         // PreLoad が始まった時刻
        private string _pldSkip;                       // PreLoad を始めなかった理由
        private float _pldFiredSeek;                   // PreLoad の頭出し位置[クリップ秒]
        private float _pldFiredSpeed;                  // PreLoad の倍率
        private string _pldFail;                       // TryRetimePreLoaded が false を返した理由
        private float _pldRetimeK = float.NaN;         // 合わせ直した倍率÷基準の倍率
        private string _pldFallback;                   // 頭出しへ落ちたときの中身
        private int _pldPitch;
        private bool _pldCur;                          // いまのリリースを記録中か
        // リリースの瞬間に読んだ状態（次球の予約で上書きされる前に控える）
        private float _pldCurPred, _pldCurShiftPre, _pldCurShiftPost, _pldCurFiredAt, _pldCurFiredSeek;
        private bool _pldCurFromWindup;
        private string _pldCurSkip, _pldCurState;
        private float _pldCurT, _pldCurHold;
        private readonly List<string> _pldLines = new();
        private readonly Dictionary<string, int> _pldCounts = new();

        [Conditional("UNITY_EDITOR")]
        private void PldTick(float dt) => _pldClock += dt;

        [Conditional("UNITY_EDITOR")]
        private void PldOnSchedule(float releaseIn, bool fromWindup)
        {
            _pldPred = releaseIn > 0f ? _pldClock + releaseIn : float.NaN;
            _pldShiftPre = _pldShiftPost = 0f;
            _pldFromWindup = fromWindup;
            _pldFiredAt = float.NaN;
            _pldSkip = null;
        }

        [Conditional("UNITY_EDITOR")]
        private void PldOnShift(float delta)
        {
            if (float.IsNaN(_pldPred)) return;
            if (float.IsNaN(_pldFiredAt)) _pldShiftPre += delta;
            else _pldShiftPost += delta;
        }

        [Conditional("UNITY_EDITOR")]
        private void PldOnPreLoadFire(string skipReason, float seek, float speed)
        {
            if (skipReason != null) { _pldSkip = skipReason; return; }
            _pldFiredAt = _pldClock;
            _pldFiredSeek = seek;
            _pldFiredSpeed = speed;
        }

        [Conditional("UNITY_EDITOR")]
        private void PldFail(string reason) => _pldFail = reason;

        [Conditional("UNITY_EDITOR")]
        private void PldRetimed(float k, float nominal) => _pldRetimeK = k / Mathf.Max(1e-4f, nominal);

        [Conditional("UNITY_EDITOR")]
        private void PldFallback(float seek, float countdown, float tBefore, bool wasIdle)
        {
            // 足上げの途中（または据え置き・戻り）から、頭出し位置が今より手前＝構えへ巻き戻して上げ直す
            float start = countdown >= 0f ? 0f : seek;
            bool rewind = !wasIdle && start < tBefore - 0.05f;
            _pldFallback = string.Format(CultureInfo.InvariantCulture,
                "seek={0:F3} wait={1:F3} from={2} rewind={3}",
                start, Mathf.Max(0f, countdown), wasIdle ? "idle" : tBefore.ToString("F3", CultureInfo.InvariantCulture),
                rewind ? 1 : 0);
        }

        /// <summary>リリースの頭。次球の予約で上書きされる前に、この球の予約と打者の状態を控える。</summary>
        [Conditional("UNITY_EDITOR")]
        private void PldOnReleaseBegin()
        {
            _pldCur = true;
            _pldPitch++;
            _pldCurPred = _pldPred;
            _pldCurShiftPre = _pldShiftPre;
            _pldCurShiftPost = _pldShiftPost;
            _pldCurFromWindup = _pldFromWindup;
            _pldCurFiredAt = _pldFiredAt;
            _pldCurFiredSeek = _pldFiredSeek;
            _pldCurSkip = _pldSkip;
            _pldFail = null;
            _pldRetimeK = float.NaN;
            _pldFallback = null;
            if (_batter == null) { _pldCurState = "nobatter"; return; }
            _pldCurT = _batter.Time;
            _pldCurHold = _batter.HoldRemaining;
            bool idle = _batter.Clip == _batter.IdleClip && Mathf.Approximately(_batter.EndAt, _batter.IdleEndAt)
                        && _batter.HoldRemaining <= 0f;
            _pldCurState = _batterPreLoaded
                ? (_batter.HoldRemaining > 0f ? "top-hold" : "loading")
                : !float.IsNaN(_pldFiredAt) ? (idle ? "back-to-stance" : "other")
                : _preLoadCountdown >= 0f ? "not-yet-fired"
                : _pldSkip != null ? "skipped"
                : "none";
        }

        /// <summary>リリースの終わり（打者の芝居が決まった後）。1球1行を書く。</summary>
        [Conditional("UNITY_EDITOR")]
        private void PldOnReleaseEnd(DuelPitchOutcome outcome, float flight)
        {
            if (!_pldCur) return;
            _pldCur = false;
            float late = float.IsNaN(_pldCurPred) ? float.NaN : _pldClock - _pldCurPred;
            float lateShifted = float.IsNaN(late) ? float.NaN : late - _pldCurShiftPre - _pldCurShiftPost;
            string result;
            if (!float.IsNaN(_pldRetimeK)) result = "retime";
            else if (_pldFallback != null) result = "fallback";
            else result = "other";
            string reason = result == "fallback" ? (_pldFail ?? "?") : "";
            // 理由の細分: 合わせ直しに入れなかった（_batterPreLoaded が偽）ときは状態で分ける
            if (result == "fallback" && _pldFail == "not-preloaded") reason = "not-preloaded:" + _pldCurState;
            bool rewind = _pldFallback != null && _pldFallback.Contains("rewind=1");
            bool relift = result == "fallback" && (rewind || _pldCurState == "back-to-stance");
            string key = result == "fallback" ? "fallback:" + reason : result;
            _pldCounts.TryGetValue(key, out int c);
            _pldCounts[key] = c + 1;
            if (relift)
            {
                _pldCounts.TryGetValue("relift", out int r);
                _pldCounts["relift"] = r + 1;
            }
            var ci = CultureInfo.InvariantCulture;
            _pldLines.Add(string.Format(ci,
                "PLD\t#{0}\tclock={1:F3}\twindup={2}\tout={3}\tflight={4:F3}\tlate={5:F3}\tlateAfterShift={6:F3}\tshiftPre={7:F3}\tshiftPost={8:F3}"
                + "\tstate={9}\tskip={10}\tfiredAgo={11:F3}\tfiredSeek={12:F3}\tT={13:F3}\thold={14:F3}\tresult={15}\treason={16}\tk={17:F3}\tfb={18}\trelift={19}",
                _pldPitch, _pldClock, _pldCurFromWindup ? 1 : 0, outcome, flight, late, lateShifted,
                _pldCurShiftPre, _pldCurShiftPost, _pldCurState, _pldCurSkip ?? "-",
                float.IsNaN(_pldCurFiredAt) ? float.NaN : _pldClock - _pldCurFiredAt, _pldCurFiredSeek,
                _pldCurT, _pldCurHold, result, reason, _pldRetimeK, _pldFallback ?? "-", relift ? 1 : 0));
        }

        /// <summary>
        /// 【撮影用】打者の足の高さとクリップの進み（issue #2246）。毎コマ1行:
        /// クリップ内時刻・倍率・据え置きの残り・左右の足首の高さ[m]（stage-local の y）・PreLoad 中か。
        /// 足が「上がって・下りて・また上がる」かを波形で見る。
        /// </summary>
        internal string BatterFootDiagForCapture()
        {
            if (_batter == null || _batter.Animator == null || _root == null) return "none";
            var an = _batter.Animator;
            var l = an.GetBoneTransform(HumanBodyBones.LeftFoot);
            var r = an.GetBoneTransform(HumanBodyBones.RightFoot);
            float ly = l != null ? _root.transform.InverseTransformPoint(l.position).y : float.NaN;
            float ry = r != null ? _root.transform.InverseTransformPoint(r.position).y : float.NaN;
            bool idle = _batter.Clip == _batter.IdleClip && Mathf.Approximately(_batter.EndAt, _batter.IdleEndAt);
            return string.Format(CultureInfo.InvariantCulture,
                "T={0:F3}\tspeed={1:F3}\thold={2:F3}\tlf={3:F3}\trf={4:F3}\tpre={5}\tidle={6}\ttake={7}\tmirror={8}\tclock={9:F3}",
                _batter.Time, _batter.Speed, _batter.HoldRemaining, ly, ry, _batterPreLoaded ? 1 : 0, idle ? 1 : 0,
                _batterTakeLoad ? 1 : 0, _batter.Mirrored ? 1 : 0, _pldClock);
        }

        /// <summary>
        /// 【撮影用】足上げの合わせ直しの記録（issue #2246）。前回の呼び出しから増えた1球ぶんの行と、累計の内訳を返す。
        /// 行が無いコマは累計だけ。
        /// </summary>
        internal string PreLoadDiagForCapture()
        {
            var sb = new StringBuilder();
            foreach (var l in _pldLines) sb.Append(l).Append('\n');
            _pldLines.Clear();
            sb.Append("SUM\tpitches=").Append(_pldPitch);
            foreach (var kv in _pldCounts) sb.Append('\t').Append(kv.Key).Append('=').Append(kv.Value);
            return sb.ToString();
        }
    }
}
