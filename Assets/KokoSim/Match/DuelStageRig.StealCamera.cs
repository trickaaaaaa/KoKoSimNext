using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 二盗の見せ方（issue #3617・オーナー提案 2027-01-01）。二塁塁審のあたりから、捕手が投げる所 → こちらへ来る球 → 二塁のタッチと判定までを、
    /// 切らずに1つのカメラで追う。絵だけで、判定・時刻・球の道は変えない。成功と失敗で、判定の前のカメラは同じ。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>試作の切り替え: 0＝使わない・1＝塁審の目（塁審は写さない）・2＝塁審の肩ごし（判定の身ぶりも入る）。</summary>
        public static int StealCameraMode = 0;

        /// <summary>カメラの置き場所[m]・捕手を縦に収める高さ[m]・二塁を縦に収める高さ[m]。</summary>
        private static readonly Vector3 ScEyePos = new(4.5f, 1.75f, 43.5f), ScShoulderPos = new(7.6f, 2.9f, 51.5f);
        private const float ScCatcherFrameM = 3.3f, ScEyeBaseFrameM = 3.3f, ScShoulderBaseFrameM = 4.6f;
        /// <summary>飛んでいる球を、画面の中心からどれだけ上に置くか（縦の半分に対する割合）。中心に置くと、空と観客席ばかり写る。</summary>
        private const float ScBallUpShare = 0.5f;
        /// <summary>右打者を、捕手の前からよけて立たせる量[m]。画面が切り替わる瞬間から外に立っている（映っている間に横へ滑らせない）。</summary>
        private const float ScBatterClearM = 0.55f;
        private static readonly Vector3 ScCatcherLook = new(0f, 1.0f, -0.6f), ScBaseLook = new(0.8f, 0.75f, 38.5f);

        private (float Release, float Arrive)? _sc;

        /// <summary>このカメラで見せる盗塁か。二塁への単独の盗塁で、捕手が二塁へ投げたときだけ（三盗・重盗・打球のプレーは今のカメラ）。</summary>
        public static bool IsSoloStealOfSecond(PlaybackPlay play) => StealThrowOf(play) != null;

        private static PlaybackBallSegment StealThrowOf(PlaybackPlay play)
        {
            if (play?.Ball == null || play.Runners == null) return null;
            PlaybackBallSegment thrown = null;
            foreach (var b in play.Ball)
            {
                if (b is not EndpointBallSegment eb) return null;
                if (eb.Kind == BallSegmentKind.Pitch || eb.Kind == BallSegmentKind.Carry) continue;
                if (eb.Kind != BallSegmentKind.Throw || thrown != null || eb.FromRole != FieldPosition.Catcher || eb.ToBase != "second" || eb.MissedBy != null) return null;
                thrown = b;
            }
            if (thrown == null) return null;
            int slides = 0;
            foreach (var r in play.Runners)
                foreach (var s in r.Segs)
                {
                    if (PlaybackDisplaySync.IsStationaryLeg(s)) continue;
                    if (!s.Slide) return null;   // ほかの走者も動いている（重盗）
                    slides++;
                }
            return slides == 1 ? thrown : null;
        }

        private void PlanStealCamera(PlaybackPlay play)
        {
            _sc = null; if (StealCameraMode == 0 || StealThrowOf(play) is not { } b) return;
            _sc = ((float)b.T0, (float)b.T1); _scBatterX = float.NaN;
            if (_batter?.Go != null) _batter.Go.SetActive(true);   // 捕手のアップに、打席の打者も写る
        }

        private void ApplyStealCamera(float t)
        {
            if (_sc is not { } s) return;
            bool eye = StealCameraMode == 1; var cam = eye ? ScEyePos : ScShoulderPos;
            var ump = _baseUmps[1]; if (ump?.Go != null && ump.Go.activeSelf == eye) ump.Go.SetActive(!eye);

            // 画角: 捕手の望遠から、二塁の広さへ。倍率の変わり方が一定に見えるよう、対数でつなぐ
            float from = Mathf.Atan(ScCatcherFrameM * 0.5f / Vector3.Distance(cam, ScCatcherLook)), to = Mathf.Atan((eye ? ScEyeBaseFrameM : ScShoulderBaseFrameM) * 0.5f / Vector3.Distance(cam, ScBaseLook));
            float half = Mathf.Exp(Mathf.Lerp(Mathf.Log(from), Mathf.Log(to), Ssr(s.Release - 0.05f, s.Arrive - 0.15f, t)));

            // 見る所: 捕手 → 飛んでくる球 → 二塁
            var ball = PlaybackEvaluator.BallAt(_fieldPlay, Mathf.Clamp(t, s.Release, s.Arrive)); var look = ScCatcherLook;
            if (ball.HasValue)
            {
                var b = new Vector3((float)ball.Value.X, (float)ball.Value.H, (float)ball.Value.Y); float flat = new Vector2(b.x - cam.x, b.z - cam.z).magnitude;
                b.y = cam.y + flat * Mathf.Tan(Mathf.Atan2(b.y - cam.y, flat) - half * ScBallUpShare);
                look = Vector3.Lerp(look, b, Ssr(s.Release - 0.05f, s.Release + 0.35f, t));
            }
            look = Vector3.Lerp(look, ScBaseLook, Ssr(s.Arrive - 0.55f, s.Arrive - 0.05f, t));
            FramePreview(cam, look, 2f * Vector3.Distance(cam, look) * Mathf.Tan(half));
            ClearBatterForStealThrow();
        }

        private float _scBatterX = float.NaN;

        /// <summary>右打者は捕手の投げる側に立つので、一歩外に立たせる（左打者はもとから重ならない）。バットも一緒に運ぶ。</summary>
        private void ClearBatterForStealThrow()
        {
            if (_batter?.Go == null || _batterLeft) return;
            var tr = _batter.Go.transform; var p = tr.localPosition; if (float.IsNaN(_scBatterX)) _scBatterX = p.x;
            var was = tr.position; p.x = _scBatterX - ScBatterClearM; tr.localPosition = p;
            if (_bat == null) return;
            var moved = tr.position - was; _gripBatP += moved;   // 止まっているコマは、覚えた位置へ戻される
            if (!_bat.activeSelf && _gripHave) { _bat.SetActive(true); _bat.transform.SetPositionAndRotation(_gripBatP, _gripBatR); }   // 守備の場面へ入るとき、いったん消されている
            else _bat.transform.position += moved;
        }

        private void EndStealCamera()
        {
            if (_sc == null) return; _sc = null;
            if (!float.IsNaN(_scBatterX) && _batter?.Go != null) { var p = _batter.Go.transform.localPosition; p.x = _scBatterX; _batter.Go.transform.localPosition = p; }
            _scBatterX = float.NaN;
        }
    }
}
