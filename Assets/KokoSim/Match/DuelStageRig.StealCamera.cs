using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 二盗の見せ方（issue #3617・オーナー提案 2027-01-01「二塁塁審の視点から」）。二塁の横に置いたカメラから、捕手が投げる所 → こちらへ来る球 → 二塁のタッチと判定までを、
    /// 切らずに1つのカメラで追う。絵だけで、判定・時刻・球の道は変えない。成功と失敗で、判定の前のカメラは同じ。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>撮影・検査用: 二盗のカメラを使わない。</summary>
        public static bool StealCameraOff;

        /// <summary>カメラの置き場所[m]・捕手を縦に収める高さ[m]・二塁を縦に収める高さ[m]。二塁のほぼ真横で、走者の来る側＝それた球を捕った
        /// 受け手の背中で、走者の足とタッチが隠れない（塁審そのものは写さない・オーナー決定 2027-01-01）。</summary>
        private static readonly Vector3 ScPos = new(7.2f, 1.75f, 39.2f);
        private const float ScCatcherFrameM = 3.3f, ScBaseFrameM = 3.3f;
        /// <summary>送球がそれたとき、捕る所へ振る割合と、画面を広げる割合（それた幅に対する）。</summary>
        private const float ScMissPanShare = 0.5f, ScMissWidenShare = 0.3f;
        /// <summary>飛んでいる球を、画面の中心からどれだけ上に置くか（縦の半分に対する割合）。中心に置くと、空と観客席ばかり写る。</summary>
        private const float ScBallUpShare = 0.5f;
        /// <summary>打者を、捕手の前からよけて立たせる量[m]。画面が切り替わる瞬間から外に立っている（映っている間に横へ滑らせない）。</summary>
        private const float ScBatterClearM = 0.55f;
        /// <summary>球から二塁へ目を移す区間（届く何秒前から・何秒後まで）。早く振ると、球が画面の左へ外れる。</summary>
        private const float ScToBaseFrom = 0.42f, ScToBaseTo = 0.04f;
        private static readonly Vector3 ScCatcherLook = new(0f, 1.0f, -0.6f), ScBaseLook = new(0.35f, 0.75f, 38.3f);

        private (float Release, float Arrive, float Tagged, Vector3 Miss)? _sc;   // 投げる・届く・触り終える時刻と、二塁から見た捕る所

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
            _sc = null; if (StealCameraOff || StealThrowOf(play) is not { } b) return;
            var end = b.At(b.T1 - b.T0); float tag = b is EndpointBallSegment { TagSeconds: { } sec } ? (float)sec : 0f;
            _sc = ((float)b.T0, (float)b.T1, (float)b.T1 + tag, new Vector3((float)end.X, 0f, (float)end.Y - (float)FieldGeometry.StandardBaseDistanceM * 1.41421f)); _scBatterX = float.NaN;
            if (_batter?.Go != null) _batter.Go.SetActive(true);   // 捕手のアップに、打席の打者も写る
        }

        private void ApplyStealCamera(float t)
        {
            if (_sc is not { } s) return;
            var cam = ScPos; var ump = _baseUmps[1]; if (ump?.Go != null && ump.Go.activeSelf) ump.Go.SetActive(false);
            // それた球は捕る所まで振って画面を広げ、受け手が戻るのに合わせて二塁へ戻す（成否には関係しない）
            float away = Ssr(s.Arrive - 0.55f, s.Arrive - 0.05f, t) * (1f - Ssr(s.Arrive + 0.05f, s.Tagged, t)); var aim = ScBaseLook + s.Miss * (ScMissPanShare * away); float frame = ScBaseFrameM + s.Miss.magnitude * ScMissWidenShare * away;

            // 画角: 捕手の望遠から、二塁の広さへ。倍率の変わり方が一定に見えるよう、対数でつなぐ
            float from = Mathf.Atan(ScCatcherFrameM * 0.5f / Vector3.Distance(cam, ScCatcherLook)), to = Mathf.Atan(frame * 0.5f / Vector3.Distance(cam, aim));
            float half = Mathf.Exp(Mathf.Lerp(Mathf.Log(from), Mathf.Log(to), Ssr(s.Release - 0.05f, s.Arrive - 0.15f, t)));

            // 見る所: 捕手 → 飛んでくる球 → 二塁
            var ball = PlaybackEvaluator.BallAt(_fieldPlay, Mathf.Clamp(t, s.Release, s.Arrive)); var look = ScCatcherLook;
            if (ball.HasValue)
            {
                var b = new Vector3((float)ball.Value.X, (float)ball.Value.H, (float)ball.Value.Y); float flat = new Vector2(b.x - cam.x, b.z - cam.z).magnitude;
                b.y = cam.y + flat * Mathf.Tan(Mathf.Atan2(b.y - cam.y, flat) - half * ScBallUpShare);
                look = Vector3.Lerp(look, b, Ssr(s.Release - 0.05f, s.Release + 0.35f, t));
            }
            look = Vector3.Lerp(look, aim, Ssr(s.Arrive - ScToBaseFrom, s.Arrive + ScToBaseTo, t));
            FramePreview(cam, look, 2f * Vector3.Distance(cam, look) * Mathf.Tan(half));
            ClearBatterForStealThrow();
        }

        private float _scBatterX = float.NaN;

        /// <summary>打者が投げる捕手に重なるので、一歩外に立たせる。バットも一緒に運ぶ。</summary>
        private void ClearBatterForStealThrow()
        {
            if (_batter?.Go == null) return;
            var tr = _batter.Go.transform; var p = tr.localPosition; if (float.IsNaN(_scBatterX)) _scBatterX = p.x;
            var was = tr.position; p.x = _scBatterX + Mathf.Sign(_scBatterX) * ScBatterClearM; tr.localPosition = p;
            if (_bat == null) return;
            var moved = tr.position - was; _gripBatP += moved;   // 止まっているコマは、覚えた位置へ戻される
            if (!_bat.activeSelf && _gripHave) { _bat.SetActive(true); _bat.transform.SetPositionAndRotation(_gripBatP, _gripBatR); }   // 守備の場面へ入るとき、いったん消されている
            else _bat.transform.position += moved;
        }

        /// <summary>検査用: このカメラを使っているか・カメラの位置と向きと画角・ステージの点が画面のどこに写るか（0〜1）・野手と走者の頭と足先・打者の横の位置・二塁塁審が出ているか。</summary>
        internal bool StealCameraOnForTest => _sc != null;
        internal Vector4 StealCameraPoseForTest { get { var e = _camera.transform.rotation.eulerAngles; return new Vector4(e.x, e.y, _camera.fieldOfView, _camera.transform.position.x); } }
        internal Vector3 ViewportForTest(Vector3 stage) => _camera.WorldToViewportPoint(_root.transform.TransformPoint(stage));
        internal (Vector3 Head, Vector3 Toe) FielderViewForTest(FieldPosition pos) => BodyView(FielderActor(pos));
        internal (Vector3 Head, Vector3 Toe) RunnerViewForTest(int i) => BodyView(_runnerCast[i]);
        private (Vector3, Vector3) BodyView(Actor a) => (_camera.WorldToViewportPoint(a.Animator.GetBoneTransform(HumanBodyBones.Head).position), _camera.WorldToViewportPoint(a.Animator.GetBoneTransform(HumanBodyBones.LeftToes).position));
        internal float BatterXForTest => _batter.Go.transform.localPosition.x;
        internal bool SecondUmpireShownForTest => _baseUmps[1]?.Go != null && _baseUmps[1].Go.activeInHierarchy;

        private void EndStealCamera()
        {
            if (_sc == null) return; _sc = null;
            if (!float.IsNaN(_scBatterX) && _batter?.Go != null) { var p = _batter.Go.transform.localPosition; p.x = _scBatterX; _batter.Go.transform.localPosition = p; }
            _scBatterX = float.NaN;
        }
    }
}
