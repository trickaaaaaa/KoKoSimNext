using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 【試作】対決の構図の背景を一枚絵にする。
    ///
    /// <para>対決のカメラは動かない（<see cref="ApplyCalibration"/> で一度決まるだけ）ので、本塁の後ろ
    /// （壁・網・ネット裏の客席）は立体でも一枚絵でも画面上は同じに見える。絵は同じカメラ位置から別に描き
    /// （Blender）、カメラの前に板として立てる。地面の所は透明＝3Dの地面と選手はそのまま。</para>
    ///
    /// <para>出すのは対決の構図のときだけ。守備カメラ・伝令・サヨナラ・プレビュー枠
    /// （<see cref="FramePreview"/>）の間は隠す＝3Dの球場がそのまま映る。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>
        /// 一枚絵の名前（<c>Resources/DuelBackdrop_&lt;名前&gt;_&lt;入り&gt;</c>）。空＝使わない（従来どおり3Dの球場）。
        /// 入りは観客の入り（<see cref="CrowdLayersShown"/>）で選ぶ（sparse／half／full＝3Dの観客層と同じ3段・issue #705）。
        /// <c>standard</c>（既定）は「球場に合わせる」の意味で、専用モデルを持つ球場ではそのモデルの名前の絵
        /// （<c>tools/duel-backdrop-all.py</c> が球場モデルから描いたもの）を使う。絵が無ければ3Dの球場のまま。
        /// 撮影レシピの <c>overrides</c> からも切り替えられる。
        /// </summary>
        public static string BackdropName = "standard";

        /// <summary>観客の入り（見せる層の数）から一枚絵の入りの名前。無人（0）の絵は無いのでまばらで代える。</summary>
        private static string BackdropTurnoutSuffix(int layersShown) =>
            layersShown >= 3 ? "full" : layersShown == 2 ? "half" : "sparse";

        /// <summary>板を立てる距離[m]（カメラの正面方向）。球審（約80m）より奥・本塁後方の壁（約98m）より手前。</summary>
        private const float BackdropDistM = 97.0f;
        /// <summary>専用モデルの球場で板を立てる距離[m]。本塁後方の壁がいちばん近い球場（14.2m＝カメラから約92m）より手前。</summary>
        private const float ModelBackdropDistM = 91.0f;
        /// <summary>球場ごとの絵（4:3 の絵の上の帯だけ）の上端の高さ（絵の幅の半分に対する割合）。</summary>
        private const float BandTop = 0.75f;

        private GameObject _backdrop;
        private Material _backdropMat;   // 板が先に消えても素材を消せるようにフィールドで持つ（#3153）
        private Texture2D _backdropTex;
        private string _backdropBuilt;

        /// <summary>カメラの画角を引き直すたびに呼ぶ（対決の構図か、それ以外かがここで分かる）。</summary>
        private void UpdateBackdrop()
        {
            if (_camera == null) return;
            // 標準球場のモデルなら標準の絵、専用モデルを持つ球場ならその球場の絵
            string name = string.IsNullOrEmpty(BackdropName) ? ""
                : (UsesStandardStadiumModel() ? BackdropName : StadiumModelName())
                  + "_" + BackdropTurnoutSuffix(CrowdLayersShown);
            if (_backdropBuilt != name)
            {
                DestroyOwnedMaterial(ref _backdropMat);
                if (_backdrop != null) Object.DestroyImmediate(_backdrop);
                _backdrop = null;
                _backdropBuilt = name;
                if (!string.IsNullOrEmpty(name)) BuildBackdrop(name);
            }
            if (_backdrop == null) return;

            bool duel = _previewFrameH <= 0f;
            _backdrop.SetActive(duel);
            if (!duel) return;
            // 標準の絵は正方形（横の画角ぶんの幅。上下は 4:3 の絵に透明の余白を足してある）、
            // 球場ごとの絵は 4:3 の絵の上の帯だけ（下は地面で透明なので捨ててある）＝上端を揃えて置く。
            // 横の画角は欄の縦横比によらず一定なので、板の大きさも一定でよい
            bool square = _backdropTex.width == _backdropTex.height;
            float dist = square ? BackdropDistM : ModelBackdropDistM;
            float halfW = dist * Mathf.Tan(_cal.FovDeg * 0.5f * Mathf.Deg2Rad) * (16f / 9f);
            float h = 2f * halfW * _backdropTex.height / _backdropTex.width;
            _backdrop.transform.localPosition = new Vector3(0f, square ? 0f : BandTop * halfW - h * 0.5f, dist);
            _backdrop.transform.localRotation = Quaternion.identity;
            _backdrop.transform.localScale = new Vector3(2f * halfW, h, 1f);
        }

        private void BuildBackdrop(string name)
        {
            var tex = Resources.Load<Texture2D>("DuelBackdrop_" + name);
            var shader = Shader.Find("KokoSim/DuelBackdrop");
            if (tex == null || shader == null)
            {
                Debug.LogWarning("一枚絵の背景が見つからない: DuelBackdrop_" + name
                                 + (shader == null ? "（シェーダ KokoSim/DuelBackdrop も無い）" : ""));
                return;
            }
            _backdropTex = tex;
            _backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _backdrop.name = "duel-backdrop";
            Object.DestroyImmediate(_backdrop.GetComponent<Collider>());
            _backdrop.transform.SetParent(_camera.transform, false);
            _backdrop.layer = LayerMask.NameToLayer(LayerName);
            var mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            mat.mainTexture = tex;
            _backdropMat = mat;
            _materials.Add(mat);   // Dispose でまとめて消す（#3153）。この shader は _Ambient 等を持たず光の調整は空振り＝見た目は変わらない
            var mr = _backdrop.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
    }
}
