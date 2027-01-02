using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 真後ろへ上がってバックネットに当たるファウルの見せ方（issue #3675・オーナーが2案から選択 2027-01-02）。網の裏から本塁を見る絵へ切り替え、
    /// 球がこちらへ飛んできて目の前の網に当たる。どれも絵だけで、判定は変えない。
    /// <para>
    /// ネット裏の客席・壁・柱は球場ごとに形も部品の分け方も違うので、カメラが写し始める距離を本塁の少し手前まで延ばして、まとめて写さない
    /// （その間の地面は、もともと画面の下に外れている）。同じ距離にある網と球は、描き終えた絵の上から描き足す＝カメラは網の裏に居るので、
    /// 網は必ずいちばん手前になる。
    /// </para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>網を張る弧の、球が当たる所からの余り[m]・左右の広さ[度]・下端と上端の高さ[m]・目の大きさ[m]。</summary>
        private const float BnGapM = 0.15f, BnHalfDeg = 48f, BnBottomM = 0f, BnTopM = 9.6f, BnMeshM = 0.34f;
        /// <summary>網のたわみの深さ[m]・広がり[m]・揺れの速さ[回/秒]・収まる速さ[1/秒]・輪が広がる遅れ[秒/m]。</summary>
        private const float BnSagM = 1.0f, BnSagWidthM = 1.25f, BnWaveHz = 1.7f, BnDamp = 2.6f, BnSpread = 0.055f;
        /// <summary>カメラの、網からの距離[m]・目の高さ[m]。本塁の何m手前から写すか。</summary>
        private const float BnBehindM = 15f, BnEyeM = 3.0f, BnClearM = 8f;
        /// <summary>球審が、捕手の前から横へ外れて立つ幅[m]（真後ろから見ると、振り向く捕手が球審の陰に隠れる）。</summary>
        private const float BnUmpireAsideM = 1.05f;
        private static readonly Color BnLine = new(0.05f, 0.10f, 0.09f, 0.72f), BnBall = new(0.96f, 0.96f, 0.94f, 1f);

        private (float Hit, Vector3 At)? _bn; private float _bnNear;
        private Vector2 _bnUmpHome; private bool _bnUmpMoved;
        private Mesh _netMesh; private Vector3[] _netRest, _netNow;

        private void PlanBackstop(PlaybackPlay play)
        {
            EndBackstop(); if (play.FoulView != FoulViewKind.Backstop || play.BackstopHit is not { } h) return;
            _bn = ((float)h.T, new Vector3((float)h.At.X, (float)h.HeightM, (float)h.At.Y)); EnsureNet(); PlanLookBack(play);
            if (_batter?.Go != null) _batter.Go.SetActive(true);   // 打席の打者も写る
            if (_umpire?.Go == null) return;
            // 画面が切り替わる瞬間に、打者の反対側へよけておく
            float batter = _batter?.Go != null ? StagePos(_batter).x : -1f; _bnUmpHome = new Vector2(_umpire.BasePos.x, _umpire.BasePos.z); _bnUmpMoved = true;
            SetActorXZ(_umpire, batter < 0f ? BnUmpireAsideM : -BnUmpireAsideM, _bnUmpHome.y);
        }

        private void ApplyBackstopView(float t)
        {
            if (_bn is not { } b) return;
            WaveNet(t - b.Hit, b.At);
            // 上は球の当たる所の少し上、下は本塁の足元の少し下まで入れる
            float far = new Vector2(b.At.x, b.At.z).magnitude + BnBehindM;
            float up = Mathf.Atan2(b.At.y + 0.9f - BnEyeM, BnBehindM), down = Mathf.Atan2(BnEyeM + 0.5f, far);
            var eye = new Vector3(b.At.x * 0.75f, BnEyeM, -far); var look = new Vector3(b.At.x * 0.35f, BnEyeM + far * Mathf.Tan((up - down) * 0.5f), 0f);
            FramePreview(eye, look, 2f * Vector3.Distance(eye, look) * Mathf.Tan((up + down) * 0.5f));
            if (_bnNear <= 0f) _bnNear = _camera.nearClipPlane;
            _camera.nearClipPlane = far - BnClearM;
        }

        private void EndBackstop()
        {
            if (_bnNear > 0f) { _camera.nearClipPlane = _bnNear; _bnNear = 0f; }
            if (_bnUmpMoved) { _bnUmpMoved = false; if (_umpire?.Go != null) SetActorXZ(_umpire, _bnUmpHome.x, _bnUmpHome.y); }
            _bn = null; EndLookBack();
        }

        private void EnsureNet()
        {
            if (_netMesh != null) return;
            float r = (float)new FieldGeometry().BackstopM + BnGapM;
            int nx = Mathf.RoundToInt(2f * BnHalfDeg * Mathf.Deg2Rad * r / BnMeshM), ny = Mathf.RoundToInt((BnTopM - BnBottomM) / BnMeshM);
            _netRest = new Vector3[(nx + 1) * (ny + 1)]; var col = new Color[_netRest.Length]; var idx = new List<int>();
            for (int i = 0; i <= nx; i++)
                for (int j = 0; j <= ny; j++)
                {
                    float a = Mathf.Lerp(-BnHalfDeg, BnHalfDeg, i / (float)nx) * Mathf.Deg2Rad; int n = i * (ny + 1) + j;
                    _netRest[n] = new Vector3(Mathf.Sin(a) * r, Mathf.Lerp(BnBottomM, BnTopM, j / (float)ny), -Mathf.Cos(a) * r); col[n] = BnLine.linear;
                    if (i < nx) { idx.Add(n); idx.Add(n + ny + 1); }
                    if (j < ny) { idx.Add(n); idx.Add(n + 1); }
                }
            _netNow = (Vector3[])_netRest.Clone();
            _netMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, name = "backstop-net" }; _meshes.Add(_netMesh);   // 片付けはリグと一緒に
            _netMesh.SetVertices(_netNow); _netMesh.SetColors(col); _netMesh.SetIndices(idx, MeshTopology.Lines, 0);
        }

        /// <summary>網のたわみ。当たった所が後ろへへこみ、輪になって広がりながら収まる。</summary>
        private void WaveNet(float s, Vector3 at)
        {
            for (int i = 0; i < _netRest.Length; i++)
            {
                var p = _netRest[i]; float dist = Vector3.Distance(p, at), lag = s - dist * BnSpread, d = 0f;
                if (lag > 0f) d = BnSagM * Mathf.Exp(-dist * dist / (2f * BnSagWidthM * BnSagWidthM * (1f + 1.5f * s)) - BnDamp * lag) * Mathf.Sin(2f * Mathf.PI * BnWaveHz * lag);
                _netNow[i] = p + new Vector3(p.x, 0f, p.z).normalized * d;
            }
            _netMesh.SetVertices(_netNow);
        }

        /// <summary>網と、写し始める距離より手前へ来た球を、描き終えた絵の上から描く。</summary>
        private void DrawBackstopOverlay()
        {
            if (_bn == null || _netMesh == null || _fieldPlay == null || !EnsureZoneMat()) return;
            var prev = RenderTexture.active; RenderTexture.active = Target; GL.PushMatrix();
            GL.LoadProjectionMatrix(Matrix4x4.Perspective(_camera.fieldOfView, _camera.aspect, 1f, 300f)); GL.modelview = _camera.worldToCameraMatrix;
            _zoneMat.SetPass(0);
            if (_ball != null && _ball.activeSelf && _camera.WorldToScreenPoint(_ball.transform.position).z < _camera.nearClipPlane)
            {
                Vector3 c = _ball.transform.position, x = _camera.transform.right, y = _camera.transform.up; float r = _ball.transform.localScale.x * 0.5f; const int sides = 14;
                GL.Begin(GL.TRIANGLES); GL.Color(BnBall.linear);
                for (int i = 0; i < sides; i++)
                {
                    float a = 2f * Mathf.PI * i / sides, b = 2f * Mathf.PI * (i + 1) / sides;
                    GL.Vertex(c); GL.Vertex(c + (x * Mathf.Cos(a) + y * Mathf.Sin(a)) * r); GL.Vertex(c + (x * Mathf.Cos(b) + y * Mathf.Sin(b)) * r);
                }
                GL.End();
            }
            _zoneMat.SetPass(0); Graphics.DrawMeshNow(_netMesh, _root.transform.localToWorldMatrix);
            GL.PopMatrix(); RenderTexture.active = prev;
        }

        /// <summary>検査・撮影用: 網が出ているか・いちばん深いたわみ[m]・カメラが写し始める距離[m]。</summary>
        internal bool BackstopNetShownForTest => _bn != null && _netMesh != null;
        internal float BackstopNetSagForTest { get { float d = 0f; if (_netRest != null) for (int i = 0; i < _netRest.Length; i++) d = Mathf.Max(d, Vector3.Distance(_netRest[i], _netNow[i])); return d; } }
        internal Vector3 PlateUmpireForTest => StagePos(_umpire);
        internal Vector3 PlateUmpireHomeForTest => _umpire.BasePos;
        internal Vector3 PlateUmpireHipsForTest => _root.transform.InverseTransformPoint(_umpire.Animator.GetBoneTransform(HumanBodyBones.Hips).position);
        internal float CameraNearForTest => _camera.nearClipPlane;
        internal void NearForCapture(float m) => _camera.nearClipPlane = m;
    }
}
