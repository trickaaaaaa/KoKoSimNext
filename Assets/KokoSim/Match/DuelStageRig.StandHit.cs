using System.Collections.Generic;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 本塁打の球を外野スタンドに当てる（issue #704）。
    ///
    /// <para>engine の弾道は「地面 y=0 に落ちるまで」で、スタンドを知らない。そのまま描くと球は座席を
    /// すり抜けて地面まで沈み、着弾点が見えない（どの当たりも柵の向こうへ消えるだけ）。
    /// ここでは<b>描いているスタンドのメッシュそのもの</b>に当たり判定を付け、球が最初に当たった点で止めて
    /// 小さく跳ねさせる。形の単一ソースは <c>tools/stadium-gen.py</c> のまま（C# に段の寸法を持ち直さない）。</para>
    ///
    /// <para>表示だけの処理: engine の判定・飛距離・帯には一切触れない。当たり点は再生前に一度だけ求める
    /// （毎フレームのレイキャストにしない＝どの時刻から再生しても同じ絵）。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>球を当てる面（外野の座席・バックスクリーン・スコアボード）。BuildStadiumMesh が登録する。</summary>
        private readonly List<MeshCollider> _standColliders = new();

        /// <summary>当たり判定を付ける部位（OBJ の o グループ名）。</summary>
        private static bool IsBallStopPart(string name)
            => name.StartsWith("stand_outfield") || name == "backscreen" || name == "scoreboard";


        private HomeRunStyle _hrStyle = HomeRunStyle.Standard;
        private bool _hrFence;        // 柵を越えた瞬間が求まったか
        private float _hrFenceT;
        private Vector3 _hrFenceLocal; // 柵を越えた瞬間の球（_root 基準）

        // ── 当たりの種類ごとのカメラ（issue #704。監督決定: テロップは出さずカメラだけで見せ分ける） ──

        private bool _hrHit;
        private float _hrHitT;
        private Vector3 _hrHitPos;    // _root 基準
        private Vector3 _hrRestPos;   // _root 基準
        private float _hrHopH;

        /// <summary>直近の本塁打で球が当たった位置（観測用。柵からの奥行き[m]と高さ[m]。当たらなければ null）。</summary>
        public Vector2? LastStandHit { get; private set; }

        /// <summary>
        /// 本塁打なら、球が最初にスタンドへ当たる時刻と点を求める。再生前に一度だけ呼ぶ。
        /// 柵より手前（フェア地域）の点は見ない＝フェンスの当たり判定はここでは持たない。
        /// </summary>
        private void PlanHomeRunStandHit(PlaybackPlay play)
        {
            _hrHit = false;
            _hrFence = false;
            _hrStyle = play?.HomeRun ?? HomeRunStyle.Standard;
            LastStandHit = null;
            if (!IsHomeRun(play) || play.Ball == null) return;

            EndpointBallSegment flight = null;
            foreach (var s in play.Ball)
                if (s is EndpointBallSegment { Kind: BallSegmentKind.Flight } eb) { flight = eb; break; }
            if (flight == null) return;

            Physics.SyncTransforms();
            const float step = 1f / 240f;
            var root = _root.transform;
            Vector3 prev = BallLocal(play, (float)flight.T0);
            for (float t = (float)flight.T0 + step; t <= (float)flight.T1 + 1e-4f; t += step)
            {
                var cur = BallLocal(play, t);
                float th = Mathf.Atan2(cur.x, cur.z);
                bool beyondFence = new Vector2(cur.x, cur.z).magnitude > FenceR(th);
                if (beyondFence && !_hrFence)
                {
                    _hrFence = true;
                    _hrFenceT = t;
                    _hrFenceLocal = cur;
                }
                if (beyondFence && _standColliders.Count > 0)
                {
                    var a = root.TransformPoint(prev);
                    var b = root.TransformPoint(cur);
                    var ray = new Ray(a, b - a);
                    float len = (b - a).magnitude;
                    if (len > 1e-5f && RaycastStands(ray, len, out var hit))
                    {
                        float frac = hit.distance / len;
                        _hrHit = true;
                        _hrHitT = t - step + step * frac;
                        _hrHitPos = root.InverseTransformPoint(hit.point);
                        var vel = (cur - prev) / step;
                        _hrHopH = Mathf.Clamp(vel.magnitude * DuelTuning.StandHopHeightPerMps, 0.3f, 2.2f);
                        var horiz = new Vector3(vel.x, 0f, vel.z);
                        float run = Mathf.Clamp(horiz.magnitude * DuelTuning.StandHopRunPerMps, 0.4f, 3.0f);
                        _hrRestPos = ComputeStandRestPos(_hrHitPos, horiz, run, root.InverseTransformDirection(hit.normal));
                        float fenceR = FenceR(Mathf.Atan2(_hrHitPos.x, _hrHitPos.z));
                        LastStandHit = new Vector2(new Vector2(_hrHitPos.x, _hrHitPos.z).magnitude - fenceR, _hrHitPos.y);
                        return;
                    }
                }
                prev = cur;
            }
        }

        /// <summary>
        /// 打者を振り抜いた形のまま少なくとも <paramref name="seconds"/> 秒止める（「打った瞬間」の見送り・issue #704）。
        /// まだ振っている途中なら、振り終わりの据え置きを延ばす。既に据え置き中なら残りを延ばす。
        /// </summary>
        public void HoldBatterFinish(float seconds)
        {
            if (_batter == null) return;
            if (_batter.HoldRemaining > 0f) _batter.HoldRemaining = Mathf.Max(_batter.HoldRemaining, seconds);
            else if (_batter.HoldSeconds > 0f) _batter.HoldSeconds = Mathf.Max(_batter.HoldSeconds, seconds);
        }

        /// <summary>この打球のカメラの速度上限に掛ける倍率（弾丸ライナーだけ速く追う）。</summary>
        private float HomeRunCamSpeedScale
            => _fieldPlay != null && _hrStyle == HomeRunStyle.Liner ? DuelTuning.LinerCamSpeedScale : 1f;

        /// <summary>
        /// 当たりの種類ごとに守備カメラの枠を上書きする（<see cref="ComputeFieldFrame"/> の最後に呼ぶ）。
        /// ・ぎりぎり: 柵を越える瞬間へ寄り、柵の上をかすめるのを見せる（着弾後は抜けて走者の一周を追う）
        /// ・高々と: 落ちてくる間も頂点ぶんの縦枠を保つ（寄らずに弧の高さを見せる）
        /// 打った瞬間（対決ビューでの見送り）とライナー（追従の速さ）は別の場所で効かせる。
        /// </summary>
        private void ApplyHomeRunStyleFrame(float t, ref Vector3 aim, ref float frameH)
        {
            if (_fieldPlay == null) return;
            switch (_hrStyle)
            {
                case HomeRunStyle.Wall when _hrFence:
                {
                    float w = Mathf.InverseLerp(_hrFenceT - DuelTuning.WallBlendStartSeconds, _hrFenceT - DuelTuning.WallBlendFullSeconds, t);
                    w = w * w * (3f - 2f * w);
                    float releaseT = _hrHit ? _hrHitT : _hrFenceT + DuelTuning.WallNoHitHoldSeconds;
                    float r = Mathf.Clamp01((t - releaseT) / Mathf.Max(1e-3f, DuelTuning.WallReleaseSeconds));
                    w *= 1f - r * r * (3f - 2f * r);
                    if (w <= 0f) return;
                    var fenceAim = new Vector3(_hrFenceLocal.x, Mathf.Max(FieldAimYMin, FenceHeightM * 0.6f), _hrFenceLocal.z);
                    aim = Vector3.Lerp(aim, fenceAim, w);
                    frameH = Mathf.Lerp(frameH, DuelTuning.WallFrameH, w);
                    return;
                }
                case HomeRunStyle.Towering:
                {
                    if (_hrHit && t >= _hrHitT) return;
                    var flight = FieldFlightSegmentAt(t);
                    if (flight == null) return;
                    float apex = Mathf.Max(0f, (float)flight.At((flight.T1 - flight.T0) * 0.5).H);
                    aim.y = Mathf.Max(aim.y, apex * 0.5f);
                    frameH = Mathf.Max(frameH, apex + DuelTuning.FieldMarginM * 2f);
                    return;
                }
            }
        }

        /// <summary>撮影の実測用: 本塁打がスタンドに当たったか・当たり点・停止点（_root 基準）。</summary>
        public string StandHitDiagForCapture()
            => _hrHit
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "hit ({0:F1},{1:F1},{2:F1}) rest ({3:F1},{4:F1},{5:F1}) rise {6:F2}",
                    _hrHitPos.x, _hrHitPos.y, _hrHitPos.z, _hrRestPos.x, _hrRestPos.y, _hrRestPos.z, _hrRestPos.y - _hrHitPos.y)
                : "nohit";

        /// <summary>本塁打の球がスタンドに当たった後の位置（_root 基準）。当たる前・当たらない打球は null。</summary>
        private Vector3? StandHitBallPoint(float t)
        {
            if (!_hrHit || t < _hrHitT) return null;
            float u = Mathf.Clamp01((t - _hrHitT) / Mathf.Max(1e-3f, DuelTuning.StandHopSeconds));
            var p = Vector3.Lerp(_hrHitPos, _hrRestPos, u);
            p.y += _hrHopH * 4f * u * (1f - u);
            return p;
        }

        private Vector3 BallLocal(PlaybackPlay play, float t)
        {
            var b = PlaybackEvaluator.BallAt(play, t);
            return b.HasValue ? new Vector3((float)b.Value.X, (float)b.Value.H, (float)b.Value.Y) : Vector3.zero;
        }

        private bool RaycastStands(Ray ray, float maxDist, out RaycastHit best)
        {
            best = default;
            bool any = false;
            foreach (var c in _standColliders)
            {
                if (c == null) continue;
                if (c.Raycast(ray, out var h, maxDist) && (!any || h.distance < best.distance))
                {
                    best = h;
                    any = true;
                }
            }
            return any;
        }

        /// <summary>
        /// 当たった後の停止点（_root 基準）。バックスクリーン等の壁に当たったときは手前（フィールド側）へ跳ね返して落とす。
        /// それ以外（座席）は従来どおり、奥へ進めた先の面に止める（跳ね方は変えない）。ただし奥が壁で、進めた先が壁の頂上に
        /// なるときは、当たった座席に止める。
        /// 座席の段にも縦の面（蹴上げ・背もたれ）があるので、面の向きだけでは壁と決めない（issue #2924）。
        /// </summary>
        internal Vector3 ComputeStandRestPos(Vector3 hitPos, Vector3 horizVel, float run, Vector3 localNormal)
        {
            var dir = horizVel.sqrMagnitude > 1e-8f ? horizVel.normalized : Vector3.forward;
            var restXZ = hitPos + dir * run;
            var rest = SurfaceBelow(restXZ, hitPos.y + SeatRayRiseM, out var restY) ? new Vector3(restXZ.x, restY, restXZ.z) : hitPos;
            if (!HitTallWall(hitPos, localNormal, rest.y - hitPos.y, run))
                return rest.y - hitPos.y > run + WallTopMarginM ? hitPos : rest;
            // 当たり点より下の面（手前の座席・台）か、何も無ければ地面へ落ちる
            var back = hitPos - dir * Mathf.Min(run, 1.0f);
            return new Vector3(back.x, SurfaceBelow(back, hitPos.y, out var by) ? by : 0f, back.z);
        }

        /// <summary>
        /// 当たった所が、球の登れない壁か。縦の面で、しかも (a) 1m上にも同じ面が続いている（座席の段は1つ0.8m前後で、上の段は奥へ下がる）か、
        /// (b) 従来の停止点が座席の傾きではあり得ない高さ（壁の上のスコアボードの頂上など）になる。
        /// </summary>
        internal bool HitTallWall(Vector3 hitPos, Vector3 localNormal, float rise, float run)
        {
            if (Mathf.Abs(localNormal.y) >= 0.5f) return false;
            if (rise > run + WallTopMarginM) return true;
            var n = new Vector3(localNormal.x, 0f, localNormal.z).normalized;
            var root = _root.transform;
            var from = root.TransformPoint(hitPos + n * 0.5f + Vector3.up * WallTopMarginM);
            return RaycastStands(new Ray(from, root.TransformDirection(-n)), 0.8f, out var h)
                && Mathf.Abs(root.InverseTransformDirection(h.normal).y) < 0.5f;
        }

        /// <summary>壁の続きを確かめる高さ＝従来の停止点に許す、傾き（45度）を超えるぶんの余裕[m]。</summary>
        private const float WallTopMarginM = 1f;

        /// <summary>座席の斜面の停止点を探すレイの始点の高さ（従来値）。</summary>
        private const float SeatRayRiseM = 30f;

        /// <summary>_root 基準の点の真下にあるスタンド面の高さ（高さ <paramref name="fromY"/> から真下へ撃つ）。</summary>
        private bool SurfaceBelow(Vector3 local, float fromY, out float y)
        {
            var root = _root.transform;
            var from = root.TransformPoint(new Vector3(local.x, fromY, local.z));
            var down = root.TransformDirection(Vector3.down);
            if (RaycastStands(new Ray(from, down), 60f + SeatRayRiseM, out var h))
            {
                y = root.InverseTransformPoint(h.point).y;
                return true;
            }
            y = 0f;
            return false;
        }
    }
}
